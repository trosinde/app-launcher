using System.Collections.ObjectModel;
using AppStart.Probes;
using AppStart.TestApp.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AppStart.TestApp.ViewModels;

/// <summary>One row of the probe list. <see cref="AutomationId"/> is "Probe.&lt;name&gt;" or "Probe.TestHelper.&lt;name&gt;".</summary>
public sealed partial class ProbeRow(string name, string label, string automationId) : ObservableObject
{
    public string Name { get; } = name;

    public string Label { get; } = label;

    public string AutomationId { get; } = automationId;

    [ObservableProperty]
    private string _value = Texts.ProbeNotRun;

    [ObservableProperty]
    private CheckState _state = CheckState.Pending;

    [ObservableProperty]
    private string _badge = Texts.BadgePending;

    /// <summary>Technical detail and error from the result file (tooltip).</summary>
    [ObservableProperty]
    private string _detail = string.Empty;

    public void Set(ProbeResult result)
    {
        var expected = result.Expected.Count == 0
            ? Texts.OutcomeNone
            : string.Join(Texts.OutcomeSeparator, result.Expected.Select(ProbesViewModel.OutcomeText));
        var actual = ProbesViewModel.OutcomeText(result.Actual);
        Value = result.MarkerWritten is { } marker && result.Name == ProbeNames.StartBlocked
            ? string.Format(Texts.ProbeValueMarker, actual, expected, marker ? Texts.Yes : Texts.No)
            : string.Format(Texts.ProbeValue, actual, expected);
        State = result.AsExpected ? CheckState.Ok : CheckState.Failed;
        Badge = result.AsExpected ? Texts.BadgeAsExpected : Texts.BadgeNotAsExpected;
        Detail = result.Error is null ? result.Detail : $"{result.Detail} – {result.Error}";
    }
}

/// <summary>Probe buttons and probe list of the TestApp (spec test-applications, task 4.1).</summary>
public sealed partial class ProbesViewModel : ObservableObject
{
    private readonly IProbeService _service;

    public ProbesViewModel(IProbeService service)
    {
        _service = service;
        Rows = [];
        foreach (var name in ProbePrograms.TestApp.Probes)
        {
            Rows.Add(new ProbeRow(name, Label(name), "Probe." + name));
        }

        foreach (var name in ProbePrograms.TestHelper.Probes)
        {
            Rows.Add(new ProbeRow(HelperKey(name), string.Format(Texts.ProbeLabelOfHelper, Label(name)), "Probe.TestHelper." + name));
        }
    }

    public ObservableCollection<ProbeRow> Rows { get; }

    [ObservableProperty]
    private string _status = string.Empty;

    /// <summary>Path of the result file of the last run.</summary>
    [ObservableProperty]
    private string _resultFile = string.Empty;

    /// <summary>Probes behind each button (CommandParameter).</summary>
    public static IReadOnlyList<string> ProbesOf(string group) => group switch
    {
        "all" => ProbePrograms.TestApp.Probes,
        "admin" => [ProbeNames.AdminRights],
        "data" => [ProbeNames.DataRead, ProbeNames.DataWrite],
        "registry" => [ProbeNames.RegistryRead, ProbeNames.RegistryWrite],
        "helper" => [ProbeNames.StartHelper],
        "blocked" => [ProbeNames.StartBlocked],
        "shell" => [ProbeNames.StartShell],
        _ => throw new ArgumentOutOfRangeException(nameof(group), group, "Unknown probe group"),
    };

    [RelayCommand]
    public async Task RunProbes(string group)
    {
        Status = Texts.ProbesRunning;
        var probes = ProbesOf(group);

        // Off the UI thread: starting the helpers waits for them.
        var result = await Task.Run(() => _service.Run(probes));
        Apply(result);
    }

    /// <summary>Shows a finished run: its rows, and the rows of the TestHelper from its result file.</summary>
    public void Apply(ProbeProgramResult result)
    {
        if (result.Run is not { } run)
        {
            Status = string.Format(Texts.ProbesWriteFailed, result.Error);
            return;
        }

        foreach (var probe in run.Probes)
        {
            Row(probe.Name)?.Set(probe);
            if (probe is { Name: ProbeNames.StartHelper, Child: { } child })
            {
                foreach (var helperProbe in child.Probes)
                {
                    Row(HelperKey(helperProbe.Name))?.Set(helperProbe);
                }
            }
        }

        ResultFile = run.ResultFile;
        Status = result.Error is { } error
            ? string.Format(Texts.ProbesWriteFailed, error)
            : string.Format(Texts.ProbesDone, DateTime.Now, run.Probes.Count(p => p.AsExpected), run.Probes.Count, run.ResultFile);
    }

    public static string OutcomeText(ProbeOutcome outcome) => outcome switch
    {
        ProbeOutcome.Granted => Texts.OutcomeGranted,
        ProbeOutcome.Denied => Texts.OutcomeDenied,
        ProbeOutcome.Started => Texts.OutcomeStarted,
        ProbeOutcome.Ended => Texts.OutcomeEnded,
        ProbeOutcome.Blocked => Texts.OutcomeBlocked,
        ProbeOutcome.Missing => Texts.OutcomeMissing,
        _ => Texts.OutcomeError,
    };

    public static string Label(string probe) => probe switch
    {
        ProbeNames.AdminRights => Texts.ProbeLabelAdmin,
        ProbeNames.DataRead => Texts.ProbeLabelDataRead,
        ProbeNames.DataWrite => Texts.ProbeLabelDataWrite,
        ProbeNames.RegistryRead => Texts.ProbeLabelRegistryRead,
        ProbeNames.RegistryWrite => Texts.ProbeLabelRegistryWrite,
        ProbeNames.StartHelper => Texts.ProbeLabelHelper,
        ProbeNames.StartBlocked => Texts.ProbeLabelBlocked,
        ProbeNames.StartShell => Texts.ProbeLabelShell,
        ProbeNames.StartGrandchild => Texts.ProbeLabelGrandchild,
        _ => probe,
    };

    private static string HelperKey(string probe) => "TestHelper." + probe;

    private ProbeRow? Row(string name) => Rows.FirstOrDefault(r => r.Name == name);
}
