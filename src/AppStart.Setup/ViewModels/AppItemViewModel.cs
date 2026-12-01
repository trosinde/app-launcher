using System.IO;
using AppStart.Core.Configuration;
using AppStart.Setup.Engine;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AppStart.Setup.ViewModels;

/// <summary>One application row of wizard step 1 with its protection settings.</summary>
public sealed partial class AppItemViewModel : ObservableObject
{
    private bool _allowAll;
    private IReadOnlyList<AllowedChild> _allowedChildren;

    public AppItemViewModel(AppCandidate candidate, bool isSelected, bool isReleased)
    {
        Candidate = candidate;
        _isSelected = isSelected;
        _isReleased = isReleased;
        _dataDir = candidate.DataDir ?? string.Empty;
        _registryKey = candidate.RegistryKey ?? string.Empty;
        _allowAll = candidate.ChildProcesses == ChildProcessMode.All;
        _allowedChildren = candidate.ChildProcesses == ChildProcessMode.Allowlist ? candidate.AllowedChildren ?? [] : [];
    }

    public static AppItemViewModel FromEntry(AppEntry entry) => new(
        new AppCandidate(entry.Exe, entry.Name, entry.Id, entry.Check, entry.SignerThumbprint, entry.Sha256,
            entry.DataDir, entry.RegistryKey, entry.ChildProcessMode, entry.AllowedChildren),
        isSelected: true,
        isReleased: true);

    public AppCandidate Candidate { get; }

    /// <summary>Already released in apps.json (pre-filled from LoadCurrent, or saved by "Learn…").</summary>
    [ObservableProperty]
    private bool _isReleased;

    /// <summary>"Learn…" saved the application (design D2); it is approved from now on.</summary>
    public void MarkReleased() => IsReleased = true;

    public string Id => Candidate.Id;

    public string Name => Candidate.Name;

    public string ExePath => Candidate.ExePath;

    public string CheckText => SetupTexts.CheckText(Candidate.Check);

    public string ProtectionHeading => SetupTexts.Format(SetupTexts.ProtectionHeadingFormat, Name);

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DataDirError), nameof(DataDirInProgramFolder), nameof(IsValid))]
    private string _dataDir;

    // A new folder needs a new confirmation.
    partial void OnDataDirChanged(string value) => DataDirRiskAccepted = false;

    /// <summary>spec fix-wizard-findings "Warning about data folder in the program folder".</summary>
    public bool DataDirInProgramFolder => IsValidDataDir(DataDir) && DataDirPolicy.OverlapsProgramFolder(DataDir, ExePath);

    /// <summary>Checkbox "I understand the risk …"; "Next" stays disabled while the warning is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValid))]
    private bool _dataDirRiskAccepted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RegistryKeyError), nameof(IsValid))]
    private string _registryKey;

    // ------------------------------------------------------------------ helper programs (simplify-helper-programs-ui)

    /// <summary>Asked before "All other programs allowed" is taken (wizard sets it; false keeps the check box off).</summary>
    public Func<AppItemViewModel, bool>? ConfirmAllowAll { get; set; }

    /// <summary>The inline list "Helper programs" (set by the wizard, which knows engine and dialogs).</summary>
    [ObservableProperty]
    private HelperListViewModel? _helpers;

    /// <summary>Check box "All other programs allowed (unsafe)" below the list; needs a confirmation (spec "All allowed").</summary>
    public bool AllowAllChildren
    {
        get => _allowAll;
        set
        {
            if (value == _allowAll)
            {
                return;
            }

            if (value && ConfirmAllowAll is { } confirm && !confirm(this))
            {
                OnPropertyChanged(); // the check box shows the old state again
                return;
            }

            _allowAll = value;
            OnChildrenChanged();
        }
    }

    /// <summary>Design D1: the mode follows the list. Empty list = blocked, entries = allowlist, check box = all.</summary>
    public ChildProcessMode ChildMode => _allowAll ? ChildProcessMode.All
        : _allowedChildren.Count > 0 ? ChildProcessMode.Allowlist
        : ChildProcessMode.Blocked;

    public IReadOnlyList<AllowedChild> AllowedChildren
    {
        get => _allowedChildren;
        set
        {
            _allowedChildren = value;
            OnChildrenChanged();
        }
    }

    public bool HasAllowedChildren => _allowedChildren.Count > 0;

    /// <summary>Column "Helper programs" of the application list.</summary>
    public string ChildSummary => ChildMode switch
    {
        ChildProcessMode.Allowlist => SetupTexts.Format(SetupTexts.ChildSummaryAllowlistFormat, AllowedChildren.Count),
        ChildProcessMode.All => SetupTexts.ChildSummaryAll,
        _ => SetupTexts.ChildSummaryBlocked,
    };

    /// <summary>One line of explanation under the heading "Helper programs" (design D3).</summary>
    public string HelpersExplanation => SetupTexts.Format(SetupTexts.HelpersExplanationFormat, Name);

    public string ChildHint => ChildMode switch
    {
        ChildProcessMode.Allowlist => SetupTexts.Format(SetupTexts.ChildHintAllowlistFormat, Name),
        ChildProcessMode.All => SetupTexts.Format(SetupTexts.ChildHintAllFormat, Name),
        _ => SetupTexts.Format(SetupTexts.ChildHintBlockedFormat, Name),
    };

    private void OnChildrenChanged()
    {
        OnPropertyChanged(nameof(AllowAllChildren));
        OnPropertyChanged(nameof(ChildMode));
        OnPropertyChanged(nameof(AllowedChildren));
        OnPropertyChanged(nameof(HasAllowedChildren));
        OnPropertyChanged(nameof(ChildSummary));
        OnPropertyChanged(nameof(ChildHint));
        OnPropertyChanged(nameof(IsValid));
    }

    // ------------------------------------------------------------------ validation

    /// <summary>Validation message for the data folder, null when valid (empty is allowed: no folder to protect).</summary>
    public string? DataDirError => IsValidDataDir(DataDir) ? null : SetupTexts.DataDirInvalid;

    /// <summary>Validation message for the registry key, null when valid (empty is allowed).</summary>
    public string? RegistryKeyError => IsValidRegistryKey(RegistryKey) ? null : SetupTexts.RegistryKeyInvalid;

    public bool IsValid => DataDirError is null && RegistryKeyError is null
        && (!DataDirInProgramFolder || DataDirRiskAccepted);

    public static bool IsValidRegistryKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return true;
        }

        key = key.Trim();
        return key.StartsWith(@"HKLM\", StringComparison.OrdinalIgnoreCase)
            && key.Length > 5
            && !key.Contains(@"\\", StringComparison.Ordinal);
    }

    public static bool IsValidDataDir(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return true;
        }

        path = path.Trim();
        return Path.IsPathFullyQualified(path)
            && path.IndexOfAny(Path.GetInvalidPathChars()) < 0
            && !path.StartsWith(@"\\", StringComparison.Ordinal);
    }

    /// <summary>The candidate with the edited protection settings (empty → null).</summary>
    public AppCandidate ToCandidate() => Candidate with
    {
        DataDir = string.IsNullOrWhiteSpace(DataDir) ? null : DataDir.Trim(),
        RegistryKey = string.IsNullOrWhiteSpace(RegistryKey) ? null : RegistryKey.Trim(),
        ChildProcesses = ChildMode,
        AllowedChildren = ChildMode == ChildProcessMode.Allowlist ? AllowedChildren : null,
    };
}
