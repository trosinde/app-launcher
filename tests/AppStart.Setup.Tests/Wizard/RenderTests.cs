using System.IO;
using System.Windows;
using System.Windows.Controls;
using AppStart.Core.Configuration;
using AppStart.Setup.Engine;
using AppStart.Setup.ViewModels;
using AppStart.Setup.Views;

namespace AppStart.Setup.Tests.Wizard;

/// <summary>
/// Renders the wizard steps and the verify view with a fake engine to PNG (%USERPROFILE%\AppStartTests\wizard-*.png)
/// for the visual comparison with docs/ui-designs. Windows are shown off-screen, never activated.
/// </summary>
public sealed class RenderTests
{
    private const string Skip = TestPlatform.WindowsOnly;

    private static void Offscreen(Window window, FrameworkElement content, double width, double height)
    {
        content.Width = width;
        content.Height = height;
        window.SizeToContent = SizeToContent.WidthAndHeight;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20000;
        window.Top = -20000;
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
    }

    private static FakeSetupEngine DesignEngine()
    {
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        return new FakeSetupEngine
        {
            Snapshot = new SetupSnapshot(
                [
                    FakeSetupEngine.Entry("Application A", Path.Combine(system, "notepad.exe"), IntegrityCheck.Signature,
                        @"C:\ProgramData\Hersteller\AppA", @"HKLM\SOFTWARE\Hersteller\AppA"),
                    FakeSetupEngine.Entry("Application B", Path.Combine(system, "calc.exe"), IntegrityCheck.Sha256),
                ],
                [@"LABOR\bediener01", @"LABOR\bediener02"],
                AppAccountExists: false,
                OperatorAccountExists: false,
                ServiceRunning: false),
        };
    }

    private static async Task<(WizardWindow Window, WizardView View, WizardViewModel Vm)> OpenWizardAsync(FakeSetupEngine engine)
    {
        var vm = new WizardViewModel(engine, new FakeUi());
        var window = new WizardWindow(vm);
        var view = (WizardView)window.Content;
        Offscreen(window, view, 960, 600);
        window.Show();
        // InitializeAsync runs on Loaded and loads on the thread pool: wait for it, do not count on a few yields.
        await WpfHost.WaitUntilAsync(() => vm.Apps.Count == 2 && !vm.IsBusy);
        vm.Apps.Add(new AppItemViewModel(
            new AppCandidate(@"C:\Program Files\AppStart\TestApp\AppStart.TestApp.exe", "AppStart TestApp", "appstart-testapp",
                IntegrityCheck.Signature, new string('C', 40), null, null, null),
            isSelected: false,
            isReleased: false));
        await WpfHost.SettleAsync();
        return (window, view, vm);
    }

    private static async Task FillPasswordsAsync(WizardView view)
    {
        ((PasswordBox)view.FindName("PasswordBox1")).Password = "Bediener-2026";
        ((PasswordBox)view.FindName("PasswordBox2")).Password = "Bediener-2026";
        await WpfHost.SettleAsync();
    }

    [Fact(SkipUnless = nameof(TestPlatform.IsWindows), SkipType = typeof(TestPlatform), Skip = Skip)]
    public Task Wizard_AllStepsRender() => WpfHost.RunAsync(async () =>
    {
        var engine = DesignEngine();
        var (window, view, vm) = await OpenWizardAsync(engine);
        try
        {
            Assert.True(vm.IsAppsStep);
            var next = FindButton(view, SetupTexts.ButtonNext);
            Assert.True(next.IsEnabled);
            WpfHost.SavePng(view, "wizard-1-apps.png");

            // Invalid registry key disables "Next" in the real view as well.
            vm.SelectedApp!.RegistryKey = @"HKCU\Software";
            await WpfHost.SettleAsync();
            Assert.False(next.IsEnabled);
            WpfHost.SavePng(view, "wizard-1-apps-invalid.png");
            vm.SelectedApp.RegistryKey = @"HKLM\SOFTWARE\Hersteller\AppA";
            await WpfHost.SettleAsync();
            Assert.True(next.IsEnabled);

            await vm.NextCommand.ExecuteAsync(null);
            vm.CreateOperatorAccount = true;
            await WpfHost.SettleAsync();
            Assert.False(next.IsEnabled); // password missing
            await FillPasswordsAsync(view);
            Assert.True(next.IsEnabled);
            WpfHost.SavePng(view, "wizard-2-accounts.png");

            await vm.NextCommand.ExecuteAsync(null);
            await WpfHost.SettleAsync();
            Assert.True(vm.IsFinished);
            Assert.Equal("Bediener-2026", engine.LastPassword);
            WpfHost.SavePng(view, "wizard-3-summary.png");
        }
        finally
        {
            window.Close();
        }
    });

    [Fact(SkipUnless = nameof(TestPlatform.IsWindows), SkipType = typeof(TestPlatform), Skip = Skip)]
    public Task Wizard_SummaryWithDeviationRenders() => WpfHost.RunAsync(async () =>
    {
        var engine = DesignEngine();
        engine.Snapshot = engine.Snapshot with { OperatorAccountExists = true, AppAccountExists = true };
        engine.Report = FakeSetupEngine.CreateReport(deviations: 1);
        engine.ApplyResults[3] = new SetupStepResult("Create shortcuts", false, "Access to C:\\Users\\Public\\Desktop denied");
        var (window, view, vm) = await OpenWizardAsync(engine);
        try
        {
            await vm.NextCommand.ExecuteAsync(null);
            await WpfHost.SettleAsync();
            Assert.False(vm.ShowCreateOperator);
            WpfHost.SavePng(view, "wizard-2-accounts-existing.png");
            await vm.NextCommand.ExecuteAsync(null);
            await WpfHost.SettleAsync();
            Assert.Equal(WizardViewModel.ExitFailed, vm.ExitCode);
            WpfHost.SavePng(view, "wizard-3-summary-deviation.png");
        }
        finally
        {
            window.Close();
        }
    });

    [Fact(SkipUnless = nameof(TestPlatform.IsWindows), SkipType = typeof(TestPlatform), Skip = Skip)]
    public Task Verify_Renders() => WpfHost.RunAsync(async () =>
    {
        var engine = new FakeSetupEngine { Report = FakeSetupEngine.CreateReport(deviations: 1) };
        var vm = new VerifyViewModel(engine, new FakeUi());
        var window = new VerifyWindow(vm);
        var view = (VerifyView)window.Content;
        Offscreen(window, view, 960, 780);
        window.Show();
        try
        {
            await WpfHost.WaitUntilAsync(() => vm.HasReport);
            Assert.True(vm.HasReport);
            Assert.Equal(8, vm.Rows.Count);
            await WpfHost.SettleAsync();
            var programs = FindByAutomationId<ItemsControl>(view, "VerifyProgramList");
            Assert.True(programs.IsVisible);
            Assert.Equal(5, programs.Items.Count);
            WpfHost.SavePng(view, "wizard-verify.png");

            engine.Report = FakeSetupEngine.CreateReport(deviations: 0);
            await vm.RepeatCommand.ExecuteAsync(null);
            await WpfHost.SettleAsync();
            WpfHost.SavePng(view, "wizard-verify-passed.png");
        }
        finally
        {
            window.Close();
        }
    });

    // ------------------------------------------------ add-allowed-child-processes (docs/ui-designs Main, Helpers, Learn, LearnResult)

    private const string Export = @"C:\Program Files\Hersteller\AppA\Export.exe";
    private const string Updater = @"C:\Program Files\Hersteller\AppA\Updater.exe";

    private static AllowedChild[] DesignHelpers() =>
    [
        new() { Exe = Export, Check = IntegrityCheck.Signature, SignerThumbprint = new string('B', 40) },
        new() { Exe = Updater, Check = IntegrityCheck.Sha256, Sha256 = new string('c', 64) },
    ];

    [Fact(SkipUnless = nameof(TestPlatform.IsWindows), SkipType = typeof(TestPlatform), Skip = Skip)]
    public Task Wizard_ChildProgramsRender() => WpfHost.RunAsync(async () =>
    {
        var engine = DesignEngine();
        engine.Snapshot = engine.Snapshot with
        {
            Apps = [engine.Snapshot.Apps[0] with { ChildProcesses = ChildProcessMode.Allowlist, AllowedChildren = DesignHelpers() }, engine.Snapshot.Apps[1]],
        };
        var (window, view, vm) = await OpenWizardAsync(engine);
        try
        {
            // simplify-helper-programs-ui (docs/ui-designs/Main): the list is inline, no mode box, no extra window.
            Assert.Equal("2 allowed", vm.Apps[0].ChildSummary);
            Assert.Equal("none (all blocked)", vm.Apps[1].ChildSummary);
            Assert.Null(view.FindName("ChildModeBox"));
            Assert.Null(view.FindName("HelpersButton"));
            Assert.True(((Border)view.FindName("HelperListCard")).IsVisible);
            Assert.Equal(2, ((ItemsControl)view.FindName("HelperList")).Items.Count);
            Assert.True(((Button)view.FindName("HelperAddButton")).IsVisible);
            Assert.True(((Button)view.FindName("HelperLearnButton")).IsVisible);
            Assert.Equal("Application A may start only these programs. The service ends all others immediately.",
                ((TextBlock)view.FindName("HelpersExplanation")).Text);
            Assert.False(((CheckBox)view.FindName("AllowAllBox")).IsChecked);
            WpfHost.SavePng(view, "wizard-1-apps-children.png");
            ((ScrollViewer)view.FindName("AppsScroll")).ScrollToBottom();
            await WpfHost.SettleAsync();
            WpfHost.SavePng(view, "wizard-1-apps-children-list.png");

            // Empty list: one line, the buttons stay
            vm.SelectedApp = vm.Apps[1];
            await WpfHost.SettleAsync();
            Assert.False(((Border)view.FindName("HelperListCard")).IsVisible);
            Assert.True(((TextBlock)view.FindName("HelpersEmptyText")).IsVisible);
            Assert.True(((Button)view.FindName("HelperAddButton")).IsVisible);
            Assert.True(((Button)view.FindName("HelperLearnButton")).IsVisible);
            WpfHost.SavePng(view, "wizard-1-apps-children-empty.png");
        }
        finally
        {
            window.Close();
        }
    });

    [Fact(SkipUnless = nameof(TestPlatform.IsWindows), SkipType = typeof(TestPlatform), Skip = Skip)]
    public Task Wizard_HelperWarningsRenderInline() => WpfHost.RunAsync(async () =>
    {
        var engine = DesignEngine();
        engine.Changed.Add(Updater);
        engine.Snapshot = engine.Snapshot with
        {
            Apps = [engine.Snapshot.Apps[0] with { ChildProcesses = ChildProcessMode.Allowlist, AllowedChildren = DesignHelpers() }, engine.Snapshot.Apps[1]],
        };
        var (window, view, vm) = await OpenWizardAsync(engine);
        try
        {
            var helpers = vm.Apps[0].Helpers!;
            Assert.Equal(SetupTexts.HelperStateRenew, helpers.Items[1].State);
            Assert.Equal("Updater.exe is not signed", helpers.UnsignedWarning);
            helpers.ErrorMessage = "Export2.exe cannot be allowed: operators can write to its folder. Install the program in a protected folder.";
            await WpfHost.SettleAsync();
            Assert.True(((TextBlock)view.FindName("HelperError")).IsVisible);
            ((ScrollViewer)view.FindName("AppsScroll")).ScrollToBottom();
            await WpfHost.SettleAsync();
            WpfHost.SavePng(view, "wizard-1-apps-children-warnings.png");
        }
        finally
        {
            window.Close();
        }
    });

    [Fact(SkipUnless = nameof(TestPlatform.IsWindows), SkipType = typeof(TestPlatform), Skip = Skip)]
    public Task Learn_Render() => WpfHost.RunAsync(async () =>
    {
        var t = DateTimeOffset.UtcNow;
        var engine = new FakeSetupEngine
        {
            Recording = new Core.Learning.LearnRecording { AppId = "appa" }
                .Record(Export, new string('B', 40), new string('1', 64), null, t)
                .Record(Export, new string('B', 40), new string('1', 64), null, t.AddSeconds(5))
                .Record(Updater, null, new string('2', 64), null, t.AddSeconds(9))
                .Record(@"C:\Program Files\Adobe\Reader\AcroRd32.exe", new string('E', 40), new string('3', 64), null, t.AddSeconds(12))
                .Record(@"C:\Windows\System32\cmd.exe", new string('F', 40), new string('4', 64), null, t.AddSeconds(15)),
        };
        var learn = new LearnViewModel(engine, "appa", "Application A", TimeProvider.System);
        Assert.True(learn.Start(25));
        var window = new LearnWindow(learn);
        Offscreen(window, (FrameworkElement)window.Content, 960, 640);
        window.Show();
        await WpfHost.SettleAsync();
        WpfHost.SavePng((FrameworkElement)window.Content, "wizard-learn.png");
        learn.FinishCommand.Execute(null);

        var result = new LearnResultViewModel(engine, "appa", "Application A", engine.Recording);
        var resultWindow = new LearnResultWindow(result);
        Offscreen(resultWindow, (FrameworkElement)resultWindow.Content, 960, 640);
        resultWindow.Show();
        try
        {
            await WpfHost.SettleAsync();
            Assert.Equal("Apply 2 programs", result.TakeOverText);
            WpfHost.SavePng((FrameworkElement)resultWindow.Content, "wizard-learn-result.png");
        }
        finally
        {
            resultWindow.Close();
        }
    });

    [Fact(SkipUnless = nameof(TestPlatform.IsWindows), SkipType = typeof(TestPlatform), Skip = Skip)]
    public Task PrintDocument_Builds() => WpfHost.RunAsync(() =>
    {
        var doc = ReportDocument.Build(FakeSetupEngine.CreateReport(deviations: 2));
        Assert.True(doc.Blocks.Count >= 5);
        return Task.CompletedTask;
    });

    [Fact(SkipUnless = nameof(TestPlatform.IsWindows), SkipType = typeof(TestPlatform), Skip = Skip)]
    public Task ExeIcon_IsExtracted() => WpfHost.RunAsync(() =>
    {
        var notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe");
        Assert.NotNull(ExeIconConverter.Load(notepad));
        Assert.Null(ExeIconConverter.Load(@"C:\does\not\exist.exe"));
        return Task.CompletedTask;
    });

    private static T FindByAutomationId<T>(DependencyObject root, string id)
        where T : DependencyObject =>
        TryFindByAutomationId<T>(root, id) ?? throw new InvalidOperationException($"Element with AutomationId \"{id}\" not found");

    private static T? TryFindByAutomationId<T>(DependencyObject root, string id)
        where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match && System.Windows.Automation.AutomationProperties.GetAutomationId(child) == id)
            {
                return match;
            }

            if (TryFindByAutomationId<T>(child, id) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static Button FindButton(DependencyObject root, string content) =>
        TryFind(root, content) ?? throw new InvalidOperationException($"Button \"{content}\" not found");

    private static Button? TryFind(DependencyObject root, string content)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is Button { Content: string text, IsVisible: true } button && text == content)
            {
                return button;
            }

            if (TryFind(child, content) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
