using AppStart.Core.Configuration;
using AppStart.Core.Learning;
using AppStart.Setup.Engine;
using AppStart.Setup.ViewModels;

namespace AppStart.Setup.Tests.Wizard;

// simplify-helper-programs-ui, task 2.4: spec installation "Other programs in the wizard" (inline helper list, D1, D2).
public sealed class HelperListViewModelTests
{
    private const string AppA = @"C:\Program Files\Hersteller\AppA\AppA.exe";
    private const string Export = @"C:\Program Files\Hersteller\AppA\Export.exe";
    private const string Updater = @"C:\Program Files\Hersteller\AppA\Updater.exe";
    private const string Reader = @"C:\Program Files\Adobe\Reader\AcroRd32.exe";
    private const string Cmd = @"C:\Windows\System32\cmd.exe";

    private readonly FakeSetupEngine _engine = new();
    private readonly FakeUi _ui = new();

    private static AppItemViewModel App(bool released = true, ChildProcessMode mode = ChildProcessMode.Blocked, params AllowedChild[] children) => new(
        new AppCandidate(AppA, "Application A", "appa", IntegrityCheck.Signature, new string('A', 40), null, null, null, mode, children),
        isSelected: true,
        isReleased: released);

    private HelperListViewModel List(AppItemViewModel app) => new(_engine, _ui, app, _ => Task.FromResult<string?>(null));

    private static AllowedChild Sha(string exe) => new() { Exe = exe, Check = IntegrityCheck.Sha256, Sha256 = new string('c', 64) };

    /// <summary>Wizard with application A added through "Add EXE…" (not yet approved).</summary>
    private async Task<WizardViewModel> WizardWithNewAppAsync()
    {
        var wizard = new WizardViewModel(_engine, _ui);
        await wizard.InitializeAsync();
        _ui.ExeAnswers.Enqueue([AppA]);
        await wizard.AddExeCommand.ExecuteAsync(null);
        Assert.False(wizard.SelectedApp!.IsReleased);
        return wizard;
    }

    private async Task FinishAsync(WizardViewModel wizard)
    {
        await wizard.NextCommand.ExecuteAsync(null); // step 2
        await wizard.NextCommand.ExecuteAsync(null); // apply
    }

    private void FinishLearningWith(params string[] programs)
    {
        var t = DateTimeOffset.UtcNow;
        var recording = new LearnRecording { AppId = "appa" };
        foreach (var (exe, i) in programs.Select((p, i) => (p, i)))
        {
            recording = recording.Record(exe, exe == Updater ? null : new string('B', 40), new string((char)('1' + i), 64), null, t.AddSeconds(i));
        }

        _engine.Recording = recording;
        _ui.OnLearn = learn => learn.FinishCommand.Execute(null);
        _ui.OnLearnResult = result =>
        {
            result.TakeOverCommand.Execute(null);
            return true;
        };
    }

    // ------------------------------------------------ wizard step 1: the list is inline (D1)

    [Fact]
    public async Task Every_application_row_has_its_inline_helper_list()
    {
        var wizard = await WizardWithNewAppAsync();

        Assert.NotNull(wizard.SelectedApp!.Helpers);
        Assert.False(wizard.SelectedApp.Helpers.HasItems);
        Assert.Equal(ChildProcessMode.Blocked, wizard.SelectedApp.ChildMode);
        Assert.Equal("none (all blocked)", wizard.SelectedApp.ChildSummary);
    }

    // Spec scenario "Allow helper program via file dialog": allowlist + Export.exe; only A is an application (shortcut).
    [Fact]
    public async Task Helper_added_by_file_dialog_reaches_apply_as_allowlist()
    {
        var wizard = await WizardWithNewAppAsync();
        _ui.ExeAnswers.Enqueue([Export]);

        wizard.SelectedApp!.Helpers!.AddExeCommand.Execute(null);
        await FinishAsync(wizard);

        var app = Assert.Single(_engine.LastRequest!.Apps); // the helper is no application of its own: no shortcut
        Assert.Equal(AppA, app.ExePath);
        Assert.Equal(ChildProcessMode.Allowlist, app.ChildProcesses);
        Assert.Equal(Export, Assert.Single(app.AllowedChildren!).Exe);
        Assert.Empty(_engine.SavedApps); // nothing saved before "Next"
    }

    // Spec scenario "No helper programs": empty list = blocked.
    [Fact]
    public async Task Empty_list_means_blocked()
    {
        var wizard = await WizardWithNewAppAsync();

        await FinishAsync(wizard);

        var app = Assert.Single(_engine.LastRequest!.Apps);
        Assert.Equal(ChildProcessMode.Blocked, app.ChildProcesses);
        Assert.Null(app.AllowedChildren);
    }

    [Fact]
    public void Removing_the_last_helper_switches_back_to_blocked()
    {
        var app = App(mode: ChildProcessMode.Allowlist, children: Sha(Export));
        var list = List(app);
        Assert.Equal(ChildProcessMode.Allowlist, app.ChildMode);

        list.Items[0].IsChecked = true;
        list.RemoveCommand.Execute(null);

        Assert.Equal(ChildProcessMode.Blocked, app.ChildMode);
        Assert.Null(app.ToCandidate().AllowedChildren);
        Assert.True(app.IsValid);
    }

    [Fact]
    public void Allowlist_without_entries_from_apps_json_opens_as_blocked()
    {
        var app = App(mode: ChildProcessMode.Allowlist);

        Assert.Equal(ChildProcessMode.Blocked, app.ChildMode);
        Assert.True(app.IsValid);
    }

    // Spec scenario "All allowed": confirmation first.
    [Theory]
    [InlineData(false, ChildProcessMode.Blocked)]
    [InlineData(true, ChildProcessMode.All)]
    public async Task All_allowed_needs_a_confirmation(bool answer, ChildProcessMode expected)
    {
        var wizard = await WizardWithNewAppAsync();
        _ui.ConfirmAnswers.Enqueue(answer);

        wizard.SelectedApp!.AllowAllChildren = true;

        Assert.Equal(SetupTexts.ConfirmAllHeading, Assert.Single(_ui.Confirmations));
        Assert.Equal(answer, wizard.SelectedApp.AllowAllChildren);
        Assert.Equal(expected, wizard.SelectedApp.ChildMode);
    }

    [Fact]
    public void All_allowed_overrides_the_list_and_unchecking_restores_it()
    {
        var app = App(mode: ChildProcessMode.Allowlist, children: Sha(Export));
        app.AllowAllChildren = true; // no wizard: no confirmation hook

        Assert.Equal(ChildProcessMode.All, app.ToCandidate().ChildProcesses);
        Assert.Null(app.ToCandidate().AllowedChildren);

        app.AllowAllChildren = false;
        Assert.Equal(Export, Assert.Single(app.ToCandidate().AllowedChildren!).Exe);
    }

    // ------------------------------------------------ Learn… (D2)

    // Spec scenario "Learning mode in the first pass": save, learn, suggestions land in the inline list.
    [Fact]
    public async Task Learn_saves_the_new_application_first_and_fills_the_list()
    {
        var wizard = await WizardWithNewAppAsync();
        FinishLearningWith(Export, Updater);

        await wizard.SelectedApp!.Helpers!.LearnCommand.ExecuteAsync(null);

        Assert.Equal(["save:appa", "start:appa", "stop:appa", "discard:appa"], _engine.LearnCalls);
        Assert.Equal(AppA, Assert.Single(_engine.SavedApps).ExePath);
        Assert.True(wizard.SelectedApp.IsReleased);
        Assert.Equal([Export, Updater], wizard.SelectedApp.Helpers.Items.Select(i => i.Exe));
        Assert.Equal(ChildProcessMode.Allowlist, wizard.SelectedApp.ChildMode);
        Assert.NotNull(wizard.SelectedApp.Helpers.SavedNote);
        Assert.Contains("AppA", wizard.SavedByLearnHint, StringComparison.Ordinal);
        Assert.False(wizard.IsBusy);

        await FinishAsync(wizard); // no second pass needed: the applied programs go into apps.json
        var app = Assert.Single(_engine.LastRequest!.Apps);
        Assert.Equal([Export, Updater], app.AllowedChildren!.Select(c => c.Exe));
    }

    [Fact]
    public async Task Learn_saves_the_current_settings_of_the_application()
    {
        var wizard = await WizardWithNewAppAsync();
        wizard.SelectedApp!.DataDir = @"C:\ProgramData\Hersteller\AppA";
        _ui.ExeAnswers.Enqueue([Export]);
        wizard.SelectedApp.Helpers!.AddExeCommand.Execute(null);

        await wizard.SelectedApp.Helpers.LearnCommand.ExecuteAsync(null); // the user cancels the learn dialog

        var saved = Assert.Single(_engine.SavedApps);
        Assert.Equal(@"C:\ProgramData\Hersteller\AppA", saved.DataDir);
        Assert.Equal(ChildProcessMode.Allowlist, saved.ChildProcesses);
        Assert.Equal(["save:appa", "start:appa", "stop:appa", "discard:appa"], _engine.LearnCalls);
    }

    [Fact]
    public async Task Learn_does_not_start_when_saving_fails()
    {
        var wizard = await WizardWithNewAppAsync();
        _engine.SaveAppResults.Clear();
        _engine.SaveAppResults.Add(new SetupStepResult("Configuration could not be written", false, "access denied"));

        await wizard.SelectedApp!.Helpers!.LearnCommand.ExecuteAsync(null);

        Assert.Equal(["save:appa"], _engine.LearnCalls);
        Assert.False(wizard.SelectedApp.IsReleased);
        Assert.Contains("access denied", wizard.SelectedApp.Helpers.ErrorMessage, StringComparison.Ordinal);
        Assert.Null(wizard.SavedByLearnHint);
    }

    [Fact]
    public async Task Learn_does_not_save_an_invalid_application()
    {
        var wizard = await WizardWithNewAppAsync();
        wizard.SelectedApp!.RegistryKey = @"HKCU\Software\AppA";

        await wizard.SelectedApp.Helpers!.LearnCommand.ExecuteAsync(null);

        Assert.Empty(_engine.LearnCalls);
        Assert.Equal(SetupTexts.Format(SetupTexts.LearnSaveInvalidFormat, "AppA"), wizard.SelectedApp.Helpers.ErrorMessage);
    }

    [Fact]
    public async Task Cancelled_learn_mode_stops_and_discards()
    {
        var list = List(App());

        await list.LearnCommand.ExecuteAsync(null);

        Assert.Equal(["start:appa", "stop:appa", "discard:appa"], _engine.LearnCalls);
        Assert.Empty(list.Items);
    }

    // Spec scenario "Shell in the learning result": marked and not selectable; the rest is taken.
    [Fact]
    public async Task Learn_result_proposals_are_taken_except_shells_and_viewers()
    {
        var t = DateTimeOffset.UtcNow;
        _engine.Recording = new LearnRecording { AppId = "appa" }
            .Record(Export, new string('B', 40), new string('1', 64), null, t)
            .Record(Updater, null, new string('2', 64), null, t.AddSeconds(1))
            .Record(Reader, new string('E', 40), new string('3', 64), null, t.AddSeconds(2))
            .Record(Cmd, new string('F', 40), new string('4', 64), null, t.AddSeconds(3));
        LearnResultViewModel? seen = null;
        _ui.OnLearn = learn => learn.FinishCommand.Execute(null);
        _ui.OnLearnResult = result =>
        {
            seen = result;
            result.TakeOverCommand.Execute(null);
            return true;
        };
        var list = List(App());

        await list.LearnCommand.ExecuteAsync(null);

        Assert.NotNull(seen);
        var cmd = seen.Proposals.Single(p => p.FileName == "cmd.exe");
        Assert.False(cmd.IsSelectable);
        Assert.False(cmd.IsChecked);
        Assert.Equal(SetupTexts.LearnHintCmd, cmd.Hint);
        Assert.False(seen.Proposals.Single(p => p.FileName == "AcroRd32.exe").IsChecked); // "consider carefully"
        Assert.Equal(SetupTexts.LearnHintUnsigned, seen.Proposals.Single(p => p.FileName == "Updater.exe").Hint);
        Assert.Equal([Export, Updater], list.Items.Select(i => i.Exe));
        Assert.Equal(IntegrityCheck.Signature, list.Items[0].Entry.Check);
        Assert.Equal(IntegrityCheck.Sha256, list.Items[1].Entry.Check);
    }

    // ------------------------------------------------ list actions (moved from the former dialog)

    [Fact]
    public void States_and_unsigned_warning_follow_the_design()
    {
        _engine.Changed.Add(Updater);
        var list = List(App(mode: ChildProcessMode.Allowlist,
            children: [new AllowedChild { Exe = Export, Check = IntegrityCheck.Signature, SignerThumbprint = new string('B', 40) }, Sha(Updater), Sha(Reader)]));

        Assert.Equal(SetupTexts.HelperStateOk, list.Items[0].State);
        Assert.Equal(SetupTexts.HelperStateRenew, list.Items[1].State);
        Assert.Equal(SetupTexts.HelperStateNotSigned, list.Items[2].State);
        Assert.Equal("Updater.exe is not signed", list.UnsignedWarning);
    }

    [Fact]
    public void Rehash_renews_the_checked_sha256_entry()
    {
        _engine.Changed.Add(Updater);
        var app = App(mode: ChildProcessMode.Allowlist, children: Sha(Updater));
        var list = List(app);
        list.Items[0].IsChecked = true;

        list.RehashCommand.Execute(null);

        Assert.Equal(SetupTexts.HelperStateNotSigned, list.Items[0].State);
        Assert.True(list.Items[0].StateOk);
        Assert.Equal(new string('d', 64), Assert.Single(app.AllowedChildren).Sha256);
    }

    [Fact]
    public void Remove_deletes_checked_entries_from_the_application()
    {
        var app = App(mode: ChildProcessMode.Allowlist, children: [Sha(Export), Sha(Updater)]);
        var list = List(app);
        list.Items[0].IsChecked = true;

        list.RemoveCommand.Execute(null);

        Assert.Equal(Updater, Assert.Single(app.AllowedChildren).Exe);
        Assert.Equal("1 allowed", app.ChildSummary);
    }

    [Fact]
    public void Adding_the_same_program_twice_keeps_one_entry()
    {
        var app = App();
        var list = List(app);
        _ui.ExeAnswers.Enqueue([Export]);
        _ui.ExeAnswers.Enqueue([Export]);

        list.AddExeCommand.Execute(null);
        list.AddExeCommand.Execute(null);

        Assert.Single(app.AllowedChildren);
    }

    [Fact]
    public void Helper_in_writable_folder_is_not_added()
    {
        _engine.Writable.Add(Export);
        var list = List(App());
        _ui.ExeAnswers.Enqueue([Export]);

        list.AddExeCommand.Execute(null);

        Assert.Empty(list.Items);
        Assert.Contains("can write", list.ErrorMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void Shell_needs_confirmation(bool answer, int expected)
    {
        var list = List(App());
        _ui.ExeAnswers.Enqueue([Cmd]);
        _ui.ConfirmAnswers.Enqueue(answer);

        list.AddExeCommand.Execute(null);

        Assert.Equal("Allow cmd.exe?", Assert.Single(_ui.Confirmations));
        Assert.Equal(expected, list.Items.Count);
        if (expected == 1)
        {
            Assert.True(list.Items[0].Entry.AllowShell);
        }
    }

    // ------------------------------------------------ learn dialogs (unchanged)

    [Fact]
    public void Take_over_button_counts_the_checked_proposals()
    {
        var rec = new LearnRecording { AppId = "appa" }.Record(Export, new string('B', 40), new string('1', 64), null, DateTimeOffset.UtcNow);
        var vm = new LearnResultViewModel(_engine, "appa", "Application A", rec);

        Assert.Equal("Apply 1 program", vm.TakeOverText);
        vm.Proposals[0].IsChecked = false;
        Assert.Equal("Apply 0 programs", vm.TakeOverText);
    }

    [Fact]
    public void Learn_countdown_ends_by_itself()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(DateTimeOffset.UtcNow);
        var vm = new LearnViewModel(_engine, "appa", "Application A", time);
        Assert.True(vm.Start(5));
        Assert.Equal(LearnOutcome.Running, vm.Outcome);

        time.Advance(TimeSpan.FromMinutes(6));
        vm.Refresh();

        Assert.Equal(LearnOutcome.Finished, vm.Outcome);
        Assert.Contains("stop:appa", _engine.LearnCalls);
    }

    [Fact]
    public void Failed_start_shows_the_reason()
    {
        _engine.StartLearningFails = true;
        var vm = new LearnViewModel(_engine, "appa", "Application A", TimeProvider.System);

        Assert.False(vm.Start());
        Assert.Contains("not approved", vm.ErrorMessage, StringComparison.Ordinal);
    }
}
