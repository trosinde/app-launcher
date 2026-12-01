using System.ServiceProcess;
using AppStart.Core;
using AppStart.Core.Configuration;
using AppStart.Core.Learning;

namespace AppStart.Setup.Engine;

/// <summary>Events of the setup in the AppStart event log (learn mode start/end, design D3).</summary>
public static class SetupEvents
{
    public static void Write(int id, string text)
    {
        try
        {
            System.Diagnostics.EventLog.WriteEntry(AppStartConstants.EventSource, text, System.Diagnostics.EventLogEntryType.Information, id);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or System.Security.SecurityException or ArgumentException)
        {
            // Source not registered yet (service not installed) or no rights: the change itself must not fail.
        }
    }
}

/// <summary>Persistence of <see cref="SetupState"/> (implemented in Engine/Protection).</summary>
public interface ISetupStateStore
{
    SetupState Load();

    void Save(SetupState state);
}

/// <summary>Installation paths, injectable for tests.</summary>
public sealed record SetupPaths(string InstallDir, string ConfigPath, string ReportDir)
{
    /// <summary>learn.json next to apps.json (design D3).</summary>
    public string LearnStatePath => Path.Combine(Path.GetDirectoryName(ConfigPath)!, "learn.json");

    /// <summary>Stored results of "Administrators with password" next to apps.json (fix-admin-password-lockout).</summary>
    public string AdminPasswordChecksPath => Path.Combine(Path.GetDirectoryName(ConfigPath)!, Accounts.AdminPasswordCheckStore.FileName);

    /// <summary>Learn\ next to apps.json: recordings of the service.</summary>
    public string LearnDirectory => Path.Combine(Path.GetDirectoryName(ConfigPath)!, "Learn");

    /// <summary>Velopack layout: C:\Program Files\AppStart\current\ next to the running Setup EXE.</summary>
    public static SetupPaths Default { get; } = new(
        AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar),
        AppStartConstants.ConfigPath,
        AppStartConstants.ReportDirectory);

    public string LauncherPath => Path.Combine(InstallDir, "AppStart.Launcher.exe");
}

/// <summary>
/// Orchestration of section 6: accounts, configuration, protection, shortcuts and service, plus the
/// command line operations (add, remove, rehash, add-user, uninstall). Records every change in the
/// setup state so that uninstall and "app removed" can restore the original state.
/// </summary>
public sealed class SetupEngine(
    IAccountService accounts,
    IProtectionService protection,
    IShortcutService shortcuts,
    IVerifier verifier,
    ISetupStateStore stateStore,
    SetupPaths paths,
    Func<string, IReadOnlyList<string>>? writeViolationsOf = null,
    TimeProvider? clock = null,
    Action<int, string>? eventWriter = null,
    Func<SetupStepResult>? serviceCheck = null,
    Removal.IUninstallCleanup? uninstallCleanup = null) : ISetupEngine
{
    private readonly Func<SetupStepResult> ensureService = serviceCheck ?? EnsureServiceRunning;

    // The composition root passes the real one; tests without it change nothing outside their temp folder.
    private readonly Removal.IUninstallCleanup cleanup = uninstallCleanup ?? new Removal.NoUninstallCleanup();

    // Folder/file of a helper writable for operators (injectable: temp folders in tests are user-writable).
    private readonly Func<string, IReadOnlyList<string>> writeViolations = writeViolationsOf ?? ChildPrograms.WriteViolations;
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private readonly Action<int, string> writeEvent = eventWriter ?? SetupEvents.Write;

    public SetupSnapshot LoadCurrent()
    {
        var config = ReadConfig();
        var app = accounts.GetFacts(AppStartConstants.AppAccountName);
        var op = accounts.GetFacts(AppStartConstants.OperatorAccountName);
        return new SetupSnapshot(
            config.Apps,
            app.Exists ? accounts.GetOperators() : [],
            app.Exists,
            op.Exists,
            ServiceRunning(),
            AdminsWithoutPassword());
    }

    internal static bool IsOperatorAccountName(string account) =>
        account.Equals(AppStartConstants.OperatorAccountName, StringComparison.OrdinalIgnoreCase)
        || account.EndsWith(@"\" + AppStartConstants.OperatorAccountName, StringComparison.OrdinalIgnoreCase);

    // Best effort for the wizard warning; verify reports a failing check as a deviation.
    private IReadOnlyList<string> AdminsWithoutPassword()
    {
        try
        {
            return [.. accounts.FindAdministratorsWithoutPassword().Select(f => f.Account)];
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return [];
        }
    }

    public AppCandidate Inspect(string exePath)
    {
        var config = ReadConfig();
        var existing = config.Apps.FirstOrDefault(a => string.Equals(a.Exe, Path.GetFullPath(exePath), StringComparison.OrdinalIgnoreCase));
        return AppCandidates.Inspect(exePath, config.Apps.Select(a => a.Id), existing);
    }

    public IReadOnlyList<SetupStepResult> Apply(SetupRequest request, IProgress<string>? progress = null)
    {
        var results = new List<SetupStepResult>();
        try
        {
            // C:\ProgramData\AppStart must exist and be protected before the state can be written.
            protection.ProtectConfigDirectory();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            results.Add(new(SetupEngineTexts.ConfigFailed, false, ex.Message));
            return results;
        }

        var state = stateStore.Load();

        // 1. Accounts and group
        progress?.Report(SetupEngineTexts.ProgressAccounts);
        System.Security.Principal.SecurityIdentifier appSid;
        try
        {
            appSid = accounts.EnsureAppAccount();
            accounts.EnsureOperatorGroup();
            var created = request.CreateOperatorAccount && request.OperatorPassword is not null
                          && accounts.EnsureOperatorAccount(request.OperatorPassword);
            var added = state.AddedGroupMembers.ToList();
            foreach (var member in request.AdditionalOperators.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (accounts.AddOperator(member))
                {
                    added.Add(member);
                }
            }

            // Members setup added that are no longer requested, plus members the wizard removed explicitly
            // (spec fix-wizard-findings "Removing operators": also from earlier runs or added by hand).
            // appstart-user is controlled by its own option only and never removed here.
            var removals = state.AddedGroupMembers
                .Where(m => !request.AdditionalOperators.Contains(m, StringComparer.OrdinalIgnoreCase))
                .Concat(request.RemovedOperatorsOrEmpty)
                .Where(m => !IsOperatorAccountName(m))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var former in removals)
            {
                accounts.RemoveOperator(former);
                added.RemoveAll(m => string.Equals(m, former, StringComparison.OrdinalIgnoreCase));
            }

            state = state with { OperatorAccountCreatedBySetup = state.OperatorAccountCreatedBySetup || created, AddedGroupMembers = added };
            stateStore.Save(state);
            results.Add(new(request.CreateOperatorAccount ? SetupEngineTexts.AccountsWithOperator : SetupEngineTexts.AccountsOnly, true));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            results.Add(new(SetupEngineTexts.AccountsFailed, false, ex.Message));
            return results; // nothing else makes sense without the app account
        }

        // 2. Configuration and protection
        progress?.Report(SetupEngineTexts.ProgressConfig);
        var previous = ReadConfig();
        var entries = request.Apps.Select(AppCandidates.ToEntry).ToList();
        var config = new AppsConfig { Version = AppsConfig.CurrentVersion, Apps = entries };
        var configError = AppsConfigSerializer.Validate(config);
        if (configError is not null)
        {
            results.Add(new(SetupEngineTexts.ConfigFailed, false, configError));
            return results;
        }

        try
        {
            foreach (var removed in previous.Apps.Where(p => entries.All(e => e.Id != p.Id)))
            {
                state = Unregister(removed.Id, state);
            }

            protection.WriteProtectedFile(paths.ConfigPath, AppsConfigSerializer.Serialize(config));
            stateStore.Save(state);
            results.Add(new(entries.Count == 1 ? SetupEngineTexts.AppReleasedOne : string.Format(SetupEngineTexts.AppsReleased, entries.Count), true));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            results.Add(new(SetupEngineTexts.ConfigFailed, false, ex.Message));
            return results;
        }

        // 3. Data folders and registry keys
        progress?.Report(SetupEngineTexts.ProgressProtection);
        foreach (var app in entries.Where(a => DataDirPolicy.OverlapsProgramFolder(a.DataDir, a.Exe)))
        {
            results.Add(new(string.Format(SetupEngineTexts.DataDirInProgramFolder, app.Id, app.DataDir), true));
        }

        try
        {
            var backups = state.AclBackups.ToList();
            foreach (var app in entries)
            {
                if (app.DataDir is { } dir && !backups.Any(b => b.Target == AclTarget.Directory && SamePath(b.Path, dir)))
                {
                    backups.Add(protection.ProtectDataDirectory(dir, appSid, app.Id));
                }
                else if (app.DataDir is { } again)
                {
                    protection.ProtectDataDirectory(again, appSid, app.Id); // re-apply, keep the first backup
                }

                if (app.RegistryKey is { } key && !backups.Any(b => b.Target == AclTarget.RegistryKey && SamePath(b.Path, key)))
                {
                    backups.Add(protection.ProtectRegistryKey(key, appSid, app.Id));
                }
                else if (app.RegistryKey is { } keyAgain)
                {
                    protection.ProtectRegistryKey(keyAgain, appSid, app.Id);
                }
            }

            state = state with { AclBackups = backups };
            stateStore.Save(state);
            results.Add(new(SetupEngineTexts.DataProtected, true));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            stateStore.Save(state);
            results.Add(new(SetupEngineTexts.DataProtectionFailed, false, ex.Message));
        }

        // 4. Shortcuts
        progress?.Report(SetupEngineTexts.ProgressShortcuts);
        try
        {
            var created = state.CreatedShortcuts.ToList();
            var backedUp = state.ShortcutBackups.ToList();
            var moved = 0;
            foreach (var app in entries)
            {
                foreach (var direct in shortcuts.FindDirectShortcuts(app.Exe))
                {
                    backedUp.Add(shortcuts.BackupAndRemove(direct, app.Id));
                    moved++;
                }

                foreach (var path in shortcuts.CreateAppShortcuts(app, paths.LauncherPath))
                {
                    if (!created.Contains(path, StringComparer.OrdinalIgnoreCase))
                    {
                        created.Add(path);
                    }
                }
            }

            state = state with { CreatedShortcuts = created, ShortcutBackups = backedUp };
            stateStore.Save(state);
            results.Add(new(string.Format(SetupEngineTexts.ShortcutsCreated, moved), true));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            stateStore.Save(state);
            results.Add(new(SetupEngineTexts.ShortcutsFailed, false, ex.Message));
        }

        // 5. Service
        progress?.Report(SetupEngineTexts.ProgressService);
        results.Add(ensureService());
        return results;
    }

    /// <inheritdoc />
    public IReadOnlyList<SetupStepResult> SaveApp(AppCandidate app)
    {
        var current = ReadConfig().Apps.Select(ToCandidate).ToList();
        var index = current.FindIndex(a => a.Id == app.Id);
        if (index >= 0)
        {
            current[index] = app;
        }
        else
        {
            current.Add(app);
        }

        // Operators: exactly what setup added so far (nothing is created, nothing removed).
        return Apply(new SetupRequest(current, false, null, stateStore.Load().AddedGroupMembers));
    }

    public VerifyReport Verify() => verifier.Run();

    public string WriteReport(VerifyReport report)
    {
        // Reports may be the first thing written (automatic check right after the MSI installation), and
        // operators may create folders in C:\ProgramData: protect C:\ProgramData\AppStart before writing.
        protection.ProtectConfigDirectory();
        return verifier.WriteReport(report, paths.ReportDir);
    }

    // ------------------------------------------------------------------ command line operations

    /// <summary>add: releases one EXE (or updates it when already released) and applies everything.</summary>
    public IReadOnlyList<SetupStepResult> Add(string exePath, string? dataDir, string? registryKey, string? name,
        string? id = null, ChildProcessMode? childProcesses = null)
    {
        var current = LoadCurrent();
        var candidate = Inspect(exePath);
        var released = current.Apps.Any(a => a.Id == candidate.Id && string.Equals(a.Exe, candidate.ExePath, StringComparison.OrdinalIgnoreCase));

        // design D4: --id sets the AppId of a new release; an existing release keeps its AppId (shortcuts use it).
        if (id is not null)
        {
            if (!AppId.IsValid(id))
            {
                throw new SetupInputException(string.Format(SetupEngineTexts.IdInvalid, id, AppId.MaxLength));
            }

            if (released && id != candidate.Id)
            {
                throw new SetupInputException(string.Format(SetupEngineTexts.IdFixed, candidate.Id));
            }

            if (!released && current.Apps.Any(a => a.Id == id))
            {
                throw new SetupInputException(string.Format(SetupEngineTexts.IdTaken, id));
            }
        }

        var mode = childProcesses ?? candidate.ChildProcesses;
        if (mode == ChildProcessMode.Allowlist && candidate.AllowedChildren is not { Count: > 0 })
        {
            throw new SetupInputException(SetupEngineTexts.AllowlistNeedsEntries);
        }

        candidate = candidate with
        {
            Id = id ?? candidate.Id,
            Name = string.IsNullOrWhiteSpace(name) ? candidate.Name : name.Trim(),
            DataDir = dataDir ?? candidate.DataDir,
            RegistryKey = registryKey ?? candidate.RegistryKey,
            ChildProcesses = mode,
            AllowedChildren = mode == ChildProcessMode.Allowlist ? candidate.AllowedChildren : null,
        };

        var apps = current.Apps.Where(a => a.Id != candidate.Id).Select(ToCandidate).Append(candidate).ToList();
        return Apply(new SetupRequest(apps, false, null, stateStore.Load().AddedGroupMembers));
    }

    /// <summary>remove: withdraws the release of one app and restores its shortcuts and ACLs.</summary>
    public IReadOnlyList<SetupStepResult> Remove(string appId)
    {
        var current = LoadCurrent();
        if (current.Apps.All(a => a.Id != appId))
        {
            return [new(string.Format(SetupEngineTexts.UnknownApp, appId), false)];
        }

        var apps = current.Apps.Where(a => a.Id != appId).Select(ToCandidate).ToList();
        return Apply(new SetupRequest(apps, false, null, stateStore.Load().AddedGroupMembers));
    }

    /// <summary>rehash: after an update of the application, record its new signature or SHA-256.</summary>
    public IReadOnlyList<SetupStepResult> Rehash(string appId)
    {
        var current = LoadCurrent();
        var app = current.Apps.FirstOrDefault(a => a.Id == appId);
        if (app is null)
        {
            return [new(string.Format(SetupEngineTexts.UnknownApp, appId), false)];
        }

        // design D4: rehash also renews the SHA-256 entries of the helper programs.
        var fresh = AppCandidates.Inspect(app.Exe, [], app);
        var rehashed = fresh.AllowedChildren?.Count(c => c.Check == IntegrityCheck.Sha256) ?? 0;
        fresh = fresh with { AllowedChildren = fresh.AllowedChildren?.Select(ChildPrograms.Rehash).ToList() };
        var apps = current.Apps.Select(a => a.Id == appId ? fresh : ToCandidate(a)).ToList();
        IReadOnlyList<SetupStepResult> notes = rehashed > 0 ? [new(string.Format(SetupEngineTexts.ChildrenRehashed, appId, rehashed), true)] : [];
        return [.. notes, .. Apply(new SetupRequest(apps, false, null, stateStore.Load().AddedGroupMembers))];
    }

    // ------------------------------------------------------------------ helper programs (add-allowed-child-processes D4)

    /// <summary>set-children: mode of one app. allowlist without entries is invalid input.</summary>
    public IReadOnlyList<SetupStepResult> SetChildMode(string appId, ChildProcessMode mode) =>
        ChangeApp(appId, app =>
        {
            if (mode == ChildProcessMode.Allowlist && app.AllowedChildren is not { Count: > 0 })
            {
                throw new SetupInputException(SetupEngineTexts.AllowlistNeedsEntries);
            }

            return (app with
            {
                ChildProcesses = mode,
                AllowedChildren = mode == ChildProcessMode.Allowlist ? app.AllowedChildren : null,
            }, [new(string.Format(SetupEngineTexts.ModeSet, appId, ModeText(mode)), true)]);
        });

    /// <summary>
    /// allow-child: adds (or replaces) a helper and sets the mode to allowlist. A helper in a folder operators can
    /// write is refused (exit code 1); shells need <paramref name="allowShell"/> (else invalid input, exit code 2).
    /// </summary>
    public IReadOnlyList<SetupStepResult> AllowChild(string appId, string exePath, IntegrityCheck? check, bool allowShell)
    {
        if (LoadCurrent().Apps.All(a => a.Id != appId))
        {
            return [new(string.Format(SetupEngineTexts.UnknownApp, appId), false)];
        }

        var entry = ChildPrograms.Inspect(exePath, check, allowShell);
        var violations = writeViolations(entry.Exe);
        if (violations.Count > 0)
        {
            return [new(string.Format(SetupEngineTexts.ChildFolderWritable, entry.Exe), false, string.Join(" ", violations))];
        }

        return ChangeApp(appId, app =>
        {
            var children = (app.AllowedChildren ?? []).Where(c => !ChildPrograms.SamePath(c.Exe, entry.Exe)).Append(entry).ToList();
            var checkText = entry.Check == IntegrityCheck.Signature ? "Signature" : "SHA-256";
            return (app with { ChildProcesses = ChildProcessMode.Allowlist, AllowedChildren = children },
            [
                new(string.Format(SetupEngineTexts.ChildAllowed, entry.Exe, appId, checkText), true),
                new(string.Format(SetupEngineTexts.ModeSet, appId, ModeText(ChildProcessMode.Allowlist)), true),
            ]);
        });
    }

    /// <summary>deny-child: removes a helper; the last one sets the mode back to blocked.</summary>
    public IReadOnlyList<SetupStepResult> DenyChild(string appId, string exePath) =>
        ChangeApp(appId, app =>
        {
            var children = app.AllowedChildren ?? [];
            if (!children.Any(c => ChildPrograms.SamePath(c.Exe, exePath)))
            {
                throw new SetupInputException(string.Format(SetupEngineTexts.ChildUnknown, exePath, appId));
            }

            var rest = children.Where(c => !ChildPrograms.SamePath(c.Exe, exePath)).ToList();
            List<SetupStepResult> notes = [new(string.Format(SetupEngineTexts.ChildDenied, Path.GetFullPath(exePath), appId), true)];
            if (rest.Count == 0)
            {
                notes.Add(new(string.Format(SetupEngineTexts.LastChildRemoved, appId), true));
                return (app with { ChildProcesses = ChildProcessMode.Blocked, AllowedChildren = null }, notes);
            }

            return (app with { AllowedChildren = rest }, notes);
        });

    /// <summary>rehash --child: only the SHA-256 of one helper (signature entries need no rehash).</summary>
    public IReadOnlyList<SetupStepResult> RehashChild(string appId, string exePath) =>
        ChangeApp(appId, app =>
        {
            var children = app.AllowedChildren ?? [];
            if (!children.Any(c => ChildPrograms.SamePath(c.Exe, exePath)))
            {
                throw new SetupInputException(string.Format(SetupEngineTexts.ChildUnknown, exePath, appId));
            }

            var updated = children.Select(c => ChildPrograms.SamePath(c.Exe, exePath) ? ChildPrograms.Rehash(c) : c).ToList();
            return (app with { AllowedChildren = updated }, [new(string.Format(SetupEngineTexts.ChildrenRehashed, appId, 1), true)]);
        });

    /// <summary>Reads a helper EXE for the wizard (same rules as allow-child).</summary>
    public AllowedChild InspectChild(string exePath, bool allowShell) => ChildPrograms.Inspect(exePath, null, allowShell);

    /// <summary>Why operators could change the helper or its folder; empty when protected.</summary>
    public IReadOnlyList<string> WriteViolations(string exePath) => writeViolations(Path.GetFullPath(exePath));

    public AllowedChild RehashChild(AllowedChild entry) => ChildPrograms.Rehash(entry);

    public Core.Integrity.IntegrityResult VerifyChild(AllowedChild entry)
    {
        if (!File.Exists(entry.Exe))
        {
            return Core.Integrity.IntegrityResult.Fail(string.Format(SetupEngineTexts.ChildMissing, entry.Exe));
        }

        using var exe = Core.Integrity.LockedExecutable.Open(entry.Exe);
        return Core.Integrity.ExecutableVerifier.Verify(entry, exe);
    }

    // ------------------------------------------------------------------ answer file (design D5)

    /// <summary>
    /// apply --config: sets up apps, protection, modes, helpers and operators as the file describes, idempotent.
    /// Everything is checked first: invalid input (format, missing files, shells without confirmation, signature
    /// for unsigned files) raises <see cref="SetupInputException"/> with all findings; a helper operators could
    /// replace is refused (exit code 1). Apps not in the file stay unless <paramref name="replace"/>.
    /// </summary>
    public IReadOnlyList<SetupStepResult> ApplyAnswerFile(string path, bool replace)
    {
        if (!File.Exists(path))
        {
            throw new SetupInputException(string.Format(SetupEngineTexts.AnswerFileMissing, path));
        }

        var (file, errors) = AnswerFileSerializer.Parse(File.ReadAllText(path));
        if (file is null)
        {
            throw new SetupInputException(string.Join(Environment.NewLine, errors));
        }

        var current = LoadCurrent();
        var problems = new List<string>();
        var refused = new List<string>();
        var candidates = new List<AppCandidate>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < file.Apps.Count; i++)
        {
            var at = $"apps[{i}]";
            var answer = file.Apps[i];
            try
            {
                var candidate = FromAnswer(answer, current, ids, at, problems, refused);
                if (candidate is not null)
                {
                    candidates.Add(candidate);
                    ids.Add(candidate.Id);
                }
            }
            catch (SetupInputException ex)
            {
                problems.Add($"{at}: {ex.Message}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add($"{at}.exe: {ex.Message}");
            }
        }

        if (problems.Count > 0)
        {
            throw new SetupInputException(string.Join(Environment.NewLine, problems));
        }

        if (refused.Count > 0)
        {
            return [.. refused.Select(r => new SetupStepResult(r, false))];
        }

        // Apps of the release that are not in the file stay (with their settings), unless --replace.
        var kept = replace
            ? []
            : current.Apps.Where(a => candidates.All(c => c.Id != a.Id && !string.Equals(c.ExePath, a.Exe, StringComparison.OrdinalIgnoreCase))).Select(ToCandidate);
        var operators = (file.Operators ?? []).Concat(replace ? [] : stateStore.Load().AddedGroupMembers).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return Apply(new SetupRequest([.. kept, .. candidates], false, null, operators));
    }

    private AppCandidate? FromAnswer(AnswerApp answer, SetupSnapshot current, HashSet<string> idsInFile, string at, List<string> problems, List<string> refused)
    {
        var exe = Path.GetFullPath(answer.Exe);
        if (!File.Exists(exe))
        {
            problems.Add($"{at}.exe: {string.Format(SetupEngineTexts.ChildMissing, exe)}");
            return null;
        }

        var existing = current.Apps.FirstOrDefault(a => string.Equals(a.Exe, exe, StringComparison.OrdinalIgnoreCase));
        if (answer.Id is { } wanted && existing is not null && existing.Id != wanted)
        {
            problems.Add($"{at}.id: {string.Format(SetupEngineTexts.IdFixed, existing.Id)}");
            return null;
        }

        var taken = current.Apps.Where(a => a != existing).Select(a => a.Id).Concat(idsInFile);
        if (answer.Id is { } id && taken.Contains(id))
        {
            problems.Add($"{at}.id: {string.Format(SetupEngineTexts.IdTaken, id)}");
            return null;
        }

        var candidate = AppCandidates.Inspect(exe, taken, existing);
        if (answer.Check == IntegrityCheck.Signature && candidate.Check != IntegrityCheck.Signature)
        {
            problems.Add($"{at}.check: {string.Format(SetupEngineTexts.ChildNotSigned, exe)}");
            return null;
        }

        if (answer.Check == IntegrityCheck.Sha256 && candidate.Check != IntegrityCheck.Sha256)
        {
            candidate = candidate with { Check = IntegrityCheck.Sha256, SignerThumbprint = null, Sha256 = ChildPrograms.Rehash(new AllowedChild { Exe = exe, Check = IntegrityCheck.Sha256 }).Sha256 };
        }

        var children = new List<AllowedChild>();
        for (var j = 0; j < (answer.AllowedChildren?.Count ?? 0); j++)
        {
            var child = answer.AllowedChildren![j];
            var cat = $"{at}.allowedChildren[{j}]";
            try
            {
                var entry = ChildPrograms.Inspect(child.Exe, child.Check, child.AllowShell);
                var violations = writeViolations(entry.Exe);
                if (violations.Count > 0)
                {
                    refused.Add($"{cat}: {string.Format(SetupEngineTexts.ChildFolderWritable, entry.Exe)}");
                }

                children.Add(entry);
            }
            catch (SetupInputException ex)
            {
                problems.Add($"{cat}.exe: {ex.Message}");
            }
        }

        var mode = answer.ChildProcesses ?? ChildProcessMode.Blocked;
        return candidate with
        {
            Id = answer.Id ?? candidate.Id,
            Name = answer.Name?.Trim() ?? candidate.Name,
            DataDir = answer.DataDir,
            RegistryKey = answer.RegistryKey,
            ChildProcesses = mode,
            AllowedChildren = mode == ChildProcessMode.Allowlist ? children : null,
        };
    }

    // ------------------------------------------------------------------ learn mode (design D3)

    public LearnSession? GetLearnSession(string appId) => ReadLearnState().ActiveFor(appId, time.GetUtcNow());

    /// <summary>All learn sessions still running (verify).</summary>
    public IReadOnlyList<LearnSession> ActiveLearnSessions() =>
        [.. ReadLearnState().Apps.Where(s => s.IsActive(time.GetUtcNow()))];

    /// <summary>learn start: writes learn.json (protected like apps.json) for one released app.</summary>
    public IReadOnlyList<SetupStepResult> StartLearning(string appId, int minutes)
    {
        if (minutes is < LearnState.MinMinutes or > LearnState.MaxMinutes)
        {
            throw new SetupInputException(string.Format(SetupEngineTexts.LearnMinutesInvalid, LearnState.MinMinutes, LearnState.MaxMinutes));
        }

        if (ReadConfig().Find(appId) is null)
        {
            return [new(string.Format(SetupEngineTexts.UnknownApp, appId), false)];
        }

        protection.ProtectConfigDirectory();
        var state = ReadLearnState().Start(appId, minutes, time.GetUtcNow());
        protection.WriteProtectedFile(paths.LearnStatePath, LearnStateSerializer.Serialize(state));
        var session = state.ActiveFor(appId, time.GetUtcNow())!;
        var text = string.Format(SetupEngineTexts.LearnStarted, appId, session.ExpiresUtc.ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture));
        writeEvent(1400, text);
        return [new(text, true)];
    }

    /// <summary>learn stop: ends learn mode for one app at once; the recording stays for learn show/apply.</summary>
    public IReadOnlyList<SetupStepResult> StopLearning(string appId)
    {
        var state = ReadLearnState();
        if (state.Apps.All(s => s.AppId != appId))
        {
            return [new(string.Format(SetupEngineTexts.LearnNotActive, appId), true)];
        }

        protection.ProtectConfigDirectory();
        protection.WriteProtectedFile(paths.LearnStatePath, LearnStateSerializer.Serialize(state.Stop(appId)));
        var text = string.Format(SetupEngineTexts.LearnStopped, appId);
        writeEvent(1401, text);
        return [new(text, true)];
    }

    /// <summary>The recording of the service; null when nothing was recorded. Refuses a recording operators could change.</summary>
    public LearnRecording? GetRecording(string appId)
    {
        var (recording, error) = LearnRecordingStore.Load(appId, paths.LearnDirectory, writeViolations);
        return error is null ? recording : throw new InvalidOperationException(error);
    }

    public void DiscardRecording(string appId) => File.Delete(LearnRecordingStore.PathFor(appId, paths.LearnDirectory));

    /// <summary>
    /// learn apply: takes the proposals of the recording into the allowlist (all except shells, or the given
    /// EXEs), sets mode allowlist, ends learn mode and deletes the recording.
    /// </summary>
    public IReadOnlyList<SetupStepResult> ApplyLearned(string appId, IReadOnlyList<string>? exes)
    {
        if (ReadConfig().Find(appId) is null)
        {
            return [new(string.Format(SetupEngineTexts.UnknownApp, appId), false)];
        }

        var recording = GetRecording(appId);
        if (recording is not { Programs.Count: > 0 })
        {
            throw new SetupInputException(string.Format(SetupEngineTexts.LearnNothingRecorded, appId));
        }

        List<RecordedProgram> chosen;
        if (exes is null)
        {
            chosen = [.. recording.Programs.Where(p => !p.IsShellOrScriptHost)];
        }
        else
        {
            chosen = [];
            foreach (var exe in exes)
            {
                var program = recording.Programs.FirstOrDefault(p => ChildPrograms.SamePath(p.Exe, exe))
                              ?? throw new SetupInputException(string.Format(SetupEngineTexts.LearnNotRecorded, exe));
                if (program.IsShellOrScriptHost)
                {
                    throw new SetupInputException(string.Format(SetupEngineTexts.LearnShellNotSelectable, Path.GetFileName(program.Exe)));
                }

                chosen.Add(program);
            }
        }

        if (chosen.Count == 0)
        {
            throw new SetupInputException(string.Format(SetupEngineTexts.LearnNothingToApply, appId));
        }

        foreach (var program in chosen)
        {
            var violations = writeViolations(program.Exe);
            if (violations.Count > 0)
            {
                return [new(string.Format(SetupEngineTexts.ChildFolderWritable, program.Exe), false, string.Join(" ", violations))];
            }
        }

        var results = ChangeApp(appId, app =>
        {
            var children = (app.AllowedChildren ?? [])
                .Where(c => chosen.All(p => !ChildPrograms.SamePath(p.Exe, c.Exe)))
                .Concat(chosen.Select(p => p.ToAllowedChild()))
                .ToList();
            return (app with { ChildProcesses = ChildProcessMode.Allowlist, AllowedChildren = children },
            [
                new(string.Format(SetupEngineTexts.LearnApplied, chosen.Count, appId), true),
                new(string.Format(SetupEngineTexts.ModeSet, appId, ModeText(ChildProcessMode.Allowlist)), true),
            ]);
        });

        // Learn mode ends once the list is in apps.json, even if a later step (e.g. the service) failed.
        var saved = ReadConfig().Find(appId);
        if (saved is { ChildProcessMode: ChildProcessMode.Allowlist }
            && chosen.All(p => saved.AllowedChildren!.Any(c => ChildPrograms.SamePath(c.Exe, p.Exe))))
        {
            StopLearning(appId);
            DiscardRecording(appId);
        }

        return results;
    }

    private LearnState ReadLearnState()
    {
        if (!File.Exists(paths.LearnStatePath))
        {
            return LearnStateSerializer.Empty;
        }

        var (state, error) = LearnStateSerializer.Parse(File.ReadAllText(paths.LearnStatePath));
        return state ?? throw new InvalidOperationException(error);
    }

    // Changes one app and applies everything (apps.json is written as version 2: migration on first write).
    private IReadOnlyList<SetupStepResult> ChangeApp(string appId, Func<AppCandidate, (AppCandidate App, IReadOnlyList<SetupStepResult> Notes)> change)
    {
        var current = LoadCurrent();
        if (current.Apps.All(a => a.Id != appId))
        {
            return [new(string.Format(SetupEngineTexts.UnknownApp, appId), false)];
        }

        IReadOnlyList<SetupStepResult> notes = [];
        var apps = current.Apps.Select(a =>
        {
            if (a.Id != appId)
            {
                return ToCandidate(a);
            }

            (var changed, notes) = change(ToCandidate(a));
            return changed;
        }).ToList();

        return [.. notes, .. Apply(new SetupRequest(apps, false, null, stateStore.Load().AddedGroupMembers))];
    }

    private static string ModeText(ChildProcessMode mode) => mode switch
    {
        ChildProcessMode.Allowlist => SetupEngineTexts.ModeAllowlist,
        ChildProcessMode.All => SetupEngineTexts.ModeAll,
        _ => SetupEngineTexts.ModeBlocked,
    };

    /// <summary>
    /// Complete removal of the setup and all data (complete-uninstall design D3; "uninstall --from-installer", called
    /// by the uninstall hook): close the applications, restore shortcuts and permissions, delete accounts with their
    /// profiles and rights, delete C:\ProgramData\AppStart, the Start menu folder, Velopack's leftovers and the event
    /// source. Data needed for a second attempt is deleted only when restoring succeeded (event 1501 otherwise).
    /// </summary>
    public IReadOnlyList<SetupStepResult> Uninstall()
    {
        var results = new List<SetupStepResult>();

        // 1. Applications still running as appstart-app keep its profile loaded.
        var appAccount = accounts.GetFacts(AppStartConstants.AppAccountName);
        if (appAccount is { Exists: true, Sid: { } appSid })
        {
            Try(results, SetupEngineTexts.UninstallAppsClosed, () => cleanup.StopProcessesOf(appSid));
        }

        // complete-uninstall 4.5: appstart-user is deleted too if setup created it; a session or a running program
        // keeps its profile loaded. Accounts setup did not create stay untouched. Without a readable state, step 2
        // stops anyway.
        var operatorCreated = false;
        try
        {
            operatorCreated = stateStore.Load().OperatorAccountCreatedBySetup;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
        }

        var operatorAccount = operatorCreated ? accounts.GetFacts(AppStartConstants.OperatorAccountName) : null;
        if (operatorAccount is { Exists: true, Sid: { } operatorSid })
        {
            Try(results, SetupEngineTexts.UninstallOperatorClosed, () =>
            {
                cleanup.SignOutSessionsOf(operatorSid);
                cleanup.StopProcessesOf(operatorSid);
            });
        }

        // 2. Shortcuts and permissions back to the state before AppStart.
        SetupState state;
        try
        {
            state = stateStore.Load();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Without the state nothing can be restored: keep everything for a second attempt.
            results.Add(new(SetupEngineTexts.UninstallShortcuts, false, ex.Message));
            return Incomplete(results);
        }

        var restoreErrors = new List<string>();
        var appIds = ReadConfigOrEmpty().Apps.Select(a => a.Id)
            .Concat(state.AclBackups.Select(b => b.AppId))
            .Concat(state.ShortcutBackups.Select(b => b.AppId))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        foreach (var id in appIds)
        {
            try
            {
                state = Unregister(id, state);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                restoreErrors.Add($"{id}: {ex.Message}");
            }
        }

        if (restoreErrors.Count == 0)
        {
            try
            {
                shortcuts.Delete(state.CreatedShortcuts);
                state = state with { CreatedShortcuts = [] };
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                restoreErrors.Add(ex.Message);
            }
        }

        results.Add(new(SetupEngineTexts.UninstallShortcuts, restoreErrors.Count == 0, restoreErrors.Count == 0 ? null : string.Join("; ", restoreErrors)));

        // 3. Accounts, group, user rights and profiles.
        var notes = new List<string>();
        var accountsRemoved = Try(results, SetupEngineTexts.UninstallAccounts, () =>
        {
            if (state.OperatorAccountCreatedBySetup)
            {
                notes.Add(accounts.RemoveOperatorAccount() ?? string.Empty);
                state = state with { OperatorAccountCreatedBySetup = false };
            }

            accounts.RemoveOperatorGroup();
            state = state with { AddedGroupMembers = [] };
            notes.Add(accounts.RemoveAppAccount() ?? string.Empty);
        });

        // complete-uninstall "Profile held only by Windows": successful, with the note that the profile goes at the next restart.
        notes.RemoveAll(string.IsNullOrEmpty);
        if (accountsRemoved && notes.Count > 0)
        {
            results[^1] = results[^1] with { Detail = string.Join(" ", notes) };
        }

        // 4. Data: only when nothing has to be restored any more; otherwise keep what a second attempt needs.
        var dataDir = Path.GetDirectoryName(paths.ConfigPath)!;
        if (restoreErrors.Count > 0 || !accountsRemoved)
        {
            try
            {
                stateStore.Save(state);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // The previous state file stays; it still lists everything not yet restored.
            }

            results.Add(new(string.Format(SetupEngineTexts.UninstallDataKept, dataDir), false));
            return Incomplete(results);
        }

        // The whole folder: apps.json, setup-state.json, learn.json, reports, logs, shortcut backups and
        // admin-password-checks.json (spec fix-admin-password-lockout "Uninstall").
        Try(results, string.Format(SetupEngineTexts.UninstallData, dataDir), () =>
        {
            if (Directory.Exists(dataDir))
            {
                Directory.Delete(dataDir, recursive: true);
            }
        });

        // 5. and 6. Start menu folder, Velopack's leftovers (best effort, no result line).
        Try(results, SetupEngineTexts.UninstallStartMenu, cleanup.DeleteStartMenuFolder);
        cleanup.RemoveVelopackLeftovers();

        // 7. The event source last, and only when everything worked: otherwise event 1501 must stay readable.
        if (results.Any(r => !r.Success))
        {
            return Incomplete(results);
        }

        Try(results, SetupEngineTexts.UninstallEventSource, cleanup.DeleteEventSource);
        return results;
    }

    /// <summary>
    /// "uninstall" on the command line (complete-uninstall design D4): service, then <see cref="Uninstall"/>, then the
    /// Windows Installer uninstallation of the program, which this process cannot wait for.
    /// </summary>
    public IReadOnlyList<SetupStepResult> UninstallCompletely()
    {
        var results = new List<SetupStepResult>();

        // First: a running service would re-create the event source when it logs.
        if (!Try(results, SetupEngineTexts.UninstallService, cleanup.StopAndDeleteService))
        {
            return results;
        }

        results.AddRange(Uninstall());
        if (results.Any(r => !r.Success))
        {
            results.Add(new(SetupEngineTexts.UninstallProgramKept, false));
            return results;
        }

        string? productCode = null;
        Try(results, SetupEngineTexts.UninstallProgram, () =>
        {
            productCode = cleanup.FindInstalledProductCode();
            if (productCode is not null)
            {
                cleanup.StartProductRemoval(productCode);
            }
        });

        if (results[^1].Success && productCode is null)
        {
            results[^1] = new(SetupEngineTexts.UninstallProgramNotRegistered, true);
        }

        return results;
    }

    // Event 1501 (complete-uninstall D5): which steps failed and that the data was kept.
    private List<SetupStepResult> Incomplete(List<SetupStepResult> results)
    {
        var failed = string.Join("; ", results.Where(r => !r.Success).Select(r => r.Detail is null ? r.Text : $"{r.Text}: {r.Detail}"));
        writeEvent(1501, string.Format(SetupEngineTexts.UninstallIncompleteEvent, failed, Path.GetDirectoryName(paths.ConfigPath)));
        return results;
    }

    private AppsConfig ReadConfigOrEmpty()
    {
        try
        {
            return ReadConfig();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // An unreadable apps.json must not prevent the uninstallation; the state lists what to restore.
            return new AppsConfig { Version = AppsConfig.CurrentVersion, Apps = [] };
        }
    }

    // Restores ACLs and shortcuts of one app and deletes its launcher shortcuts.
    private SetupState Unregister(string appId, SetupState state)
    {
        foreach (var backup in state.AclBackups.Where(b => b.AppId == appId))
        {
            protection.Restore(backup);
        }

        var app = ReadConfigOrEmpty().Find(appId);
        var own = app is null
            ? []
            : state.CreatedShortcuts.Where(p => string.Equals(Path.GetFileNameWithoutExtension(p), app.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        shortcuts.Delete(own);

        foreach (var backup in state.ShortcutBackups.Where(b => b.AppId == appId))
        {
            shortcuts.Restore(backup);
        }

        return state with
        {
            AclBackups = state.AclBackups.Where(b => b.AppId != appId).ToList(),
            ShortcutBackups = state.ShortcutBackups.Where(b => b.AppId != appId).ToList(),
            CreatedShortcuts = state.CreatedShortcuts.Except(own, StringComparer.OrdinalIgnoreCase).ToList(),
        };
    }

    private AppsConfig ReadConfig()
    {
        if (!File.Exists(paths.ConfigPath))
        {
            return new AppsConfig { Version = AppsConfig.CurrentVersion, Apps = [] };
        }

        var parsed = AppsConfigSerializer.Parse(File.ReadAllText(paths.ConfigPath));
        return parsed.Config ?? throw new InvalidOperationException(string.Format(SetupEngineTexts.ConfigUnreadable, parsed.Error));
    }

    private static AppCandidate ToCandidate(AppEntry a) => new(
        a.Exe, a.Name, a.Id, a.Check, a.SignerThumbprint, a.Sha256, a.DataDir, a.RegistryKey, a.ChildProcessMode, a.AllowedChildren);

    private static bool SamePath(string a, string b) =>
        string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    private static bool Try(List<SetupStepResult> results, string text, Action action)
    {
        try
        {
            action();
            results.Add(new(text, true));
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            results.Add(new(text, false, ex.Message));
            return false;
        }
    }

    private static bool ServiceRunning()
    {
        try
        {
            using var sc = new ServiceController(AppStartConstants.ServiceName);
            return sc.Status == ServiceControllerStatus.Running;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static SetupStepResult EnsureServiceRunning()
    {
        try
        {
            using var sc = new ServiceController(AppStartConstants.ServiceName);
            if (sc.Status != ServiceControllerStatus.Running)
            {
                sc.Start();
                sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
            }

            // Right after setup created "AppStart Users" the service may still be waiting for the group
            // (it retries every 10 s). Wait for the pipe; restart the service once if it does not appear.
            if (!WaitForPipe(TimeSpan.FromSeconds(12)))
            {
                sc.Stop();
                sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
                sc.Start();
                sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
                if (!WaitForPipe(TimeSpan.FromSeconds(10)))
                {
                    return new(SetupEngineTexts.ServiceFailed, false, SetupEngineTexts.PipeMissing);
                }
            }

            return new(SetupEngineTexts.ServiceRunning, true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ServiceProcess.TimeoutException or System.ComponentModel.Win32Exception)
        {
            return new(SetupEngineTexts.ServiceFailed, false, ex.Message);
        }
    }

    private static bool WaitForPipe(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        do
        {
            if (Directory.GetFiles(@"\\.\pipe\").Any(p => string.Equals(Path.GetFileName(p), AppStartConstants.PipeName, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            Thread.Sleep(500);
        }
        while (DateTime.UtcNow < deadline);
        return false;
    }
}
