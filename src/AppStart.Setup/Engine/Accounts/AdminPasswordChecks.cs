using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using AppStart.Core;
using AppStart.Core.Security;

namespace AppStart.Setup.Engine.Accounts;

/// <summary>An enabled local administrator to check (<see cref="Account"/> = COMPUTER\name). <see cref="PasswordLastSetUtc"/> null = unknown.</summary>
public sealed record AdminCandidate(string Sid, string Account, string SamName, DateTime? PasswordLastSetUtc);

/// <summary>Stored result "has a password" of one account at the time its password was last set.</summary>
public sealed record AdminPasswordCheck(string Sid, DateTime PasswordLastSetUtc);

/// <summary>
/// spec fix-admin-password-lockout, verification "Administrators with password without account lockout":
/// the empty-password logon runs at most once per password change; only "has a password" is stored.
/// </summary>
public static class AdminPasswordEvaluation
{
    /// <summary>Windows reports the password age of local accounts in whole seconds.</summary>
    public static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(2);

    public static (IReadOnlyList<AdminPasswordFinding> Findings, IReadOnlyList<AdminPasswordCheck> Checks) Evaluate(
        IEnumerable<AdminCandidate> admins, IReadOnlyList<AdminPasswordCheck> stored, Func<AdminCandidate, uint> logonWithEmptyPassword)
    {
        ArgumentNullException.ThrowIfNull(admins);
        ArgumentNullException.ThrowIfNull(stored);
        ArgumentNullException.ThrowIfNull(logonWithEmptyPassword);

        var findings = new List<AdminPasswordFinding>();
        var checks = new List<AdminPasswordCheck>();
        foreach (var admin in admins)
        {
            if (admin.PasswordLastSetUtc is { } lastSet)
            {
                var known = stored.FirstOrDefault(c => string.Equals(c.Sid, admin.Sid, StringComparison.OrdinalIgnoreCase)
                                                       && (c.PasswordLastSetUtc - lastSet).Duration() <= Tolerance);
                if (known is not null)
                {
                    checks.Add(known);
                    continue;
                }
            }

            var error = logonWithEmptyPassword(admin);
            switch (AccountService.ClassifyEmptyPasswordLogon(error))
            {
                case AccountService.EmptyPasswordLogon.HasPassword:
                    if (admin.PasswordLastSetUtc is { } set)
                    {
                        checks.Add(new AdminPasswordCheck(admin.Sid, set));
                    }

                    break;
                case AccountService.EmptyPasswordLogon.Empty:
                    findings.Add(new AdminPasswordFinding(admin.Account, null));
                    break;
                default:
                    findings.Add(new AdminPasswordFinding(admin.Account, error));
                    break;
            }
        }

        return (findings, checks);
    }
}

/// <summary>Stored results of the check "Administrators with password".</summary>
public interface IAdminPasswordCheckStore
{
    /// <summary>Empty when the file is missing, invalid, of unknown version or changeable by others.</summary>
    IReadOnlyList<AdminPasswordCheck> Load();

    /// <summary>Writes the results with the protected ACL; failures are ignored (the next run checks again).</summary>
    void Save(IReadOnlyList<AdminPasswordCheck> checks);
}

/// <summary>C:\ProgramData\AppStart\admin-password-checks.json, written like apps.json.</summary>
public sealed class AdminPasswordCheckStore : IAdminPasswordCheckStore
{
    public const string FileName = "admin-password-checks.json";

    private readonly IProtectionService protection;
    private readonly Func<string, bool> onlyTrustedCanWrite;

    public AdminPasswordCheckStore(IProtectionService protection, string? baseDirectory = null)
        : this(protection, baseDirectory, OnlyTrustedCanWrite)
    {
    }

    internal AdminPasswordCheckStore(IProtectionService protection, string? baseDirectory, Func<string, bool> onlyTrustedCanWrite)
    {
        this.protection = protection ?? throw new ArgumentNullException(nameof(protection));
        this.onlyTrustedCanWrite = onlyTrustedCanWrite ?? throw new ArgumentNullException(nameof(onlyTrustedCanWrite));
        Path = System.IO.Path.Combine(baseDirectory ?? AppStartConstants.DataDirectory, FileName);
    }

    public string Path { get; }

    public IReadOnlyList<AdminPasswordCheck> Load()
    {
        try
        {
            if (!File.Exists(Path) || !onlyTrustedCanWrite(Path) || !onlyTrustedCanWrite(System.IO.Path.GetDirectoryName(Path)!))
            {
                return [];
            }

            return Parse(File.ReadAllText(Path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return [];
        }
    }

    public void Save(IReadOnlyList<AdminPasswordCheck> checks)
    {
        ArgumentNullException.ThrowIfNull(checks);
        try
        {
            protection.WriteProtectedFile(Path, Serialize(checks));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Not stored: the next verify checks every account again (fail closed, only costs one logon each).
        }
    }

    internal static string Serialize(IReadOnlyList<AdminPasswordCheck> checks) =>
        JsonSerializer.Serialize(new AdminPasswordCheckFile(1, [.. checks]), AdminPasswordCheckJsonContext.Default.AdminPasswordCheckFile);

    /// <summary>Empty for invalid content or an unknown version.</summary>
    internal static IReadOnlyList<AdminPasswordCheck> Parse(string json)
    {
        try
        {
            var file = JsonSerializer.Deserialize(json, AdminPasswordCheckJsonContext.Default.AdminPasswordCheckFile);
            if (file is not { Version: 1 } || file.Checks.Any(c => string.IsNullOrWhiteSpace(c.Sid)))
            {
                return [];
            }

            return file.Checks;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static bool OnlyTrustedCanWrite(string path) => WriteAccessPolicy.FindViolations(path).Count == 0;
}

internal sealed record AdminPasswordCheckFile(int Version, List<AdminPasswordCheck> Checks);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    WriteIndented = true)]
[JsonSerializable(typeof(AdminPasswordCheckFile))]
internal sealed partial class AdminPasswordCheckJsonContext : JsonSerializerContext;
