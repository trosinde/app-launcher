using System.Text.Json;
using AppStart.Core.Configuration;
using AppStart.Core.Integrity;
using AppStart.Setup.Engine;
using AppStart.Setup.Engine.Verification;
using AppStart.Setup.ViewModels;

namespace AppStart.Setup.Tests.Verification;

// simplify-helper-programs-ui, task 3.2: spec verification "Applications and helper programs in the report"
// and "Applications and helper programs in the JSON report" (design.md D4).
public sealed class ApplicationsReportTests
{
    private const string Export = @"C:\Program Files\Hersteller\AppA\Export.exe";
    private const string Updater = @"C:\Program Files\Hersteller\AppA\Updater.exe";
    private const string ExeB = @"C:\Program Files\Hersteller\AppB\AppB.exe";
    private const string ExeC = @"C:\Program Files\Hersteller\AppC\AppC.exe";

    private static readonly AppEntry AppA = Machine.AppA with
    {
        Check = IntegrityCheck.Signature,
        SignerThumbprint = new string('A', 40),
        Sha256 = null,
        ChildProcesses = ChildProcessMode.Allowlist,
        AllowedChildren =
        [
            new AllowedChild { Exe = Export, Check = IntegrityCheck.Signature, SignerThumbprint = new string('B', 40) },
            new AllowedChild { Exe = Updater, Check = IntegrityCheck.Sha256, Sha256 = new string('C', 64) },
        ],
    };

    private static readonly AppEntry AppB = new()
    {
        Id = "app-b",
        Name = "App B",
        Exe = ExeB,
        WorkingDir = @"C:\Program Files\Hersteller\AppB",
        Check = IntegrityCheck.Sha256,
        Sha256 = new string('D', 64),
        ChildProcesses = ChildProcessMode.Blocked,
    };

    private static readonly AppEntry AppC = AppB with
    {
        Id = "app-c",
        Name = "App C",
        Exe = ExeC,
        WorkingDir = @"C:\Program Files\Hersteller\AppC",
        ChildProcesses = ChildProcessMode.All,
    };

    private static Machine With(params AppEntry[] apps)
    {
        var machine = new Machine();
        machine.Probe.Config = ConfigLoadResult.Ok(new AppsConfig { Version = 2, Apps = apps });
        machine.Probe.Files.Add(Export);
        machine.Probe.Files.Add(Updater);
        return machine;
    }

    private static ApprovedApplication App(VerifyReport report, string appId) =>
        Assert.Single(report.Applications!, a => a.AppId == appId);

    // Scenario "Passed report with helper programs".
    [Fact]
    public void Passed_report_lists_the_main_application_and_its_helper_programs()
    {
        var report = With(AppA).Run();

        Assert.Equal(CheckOutcome.Passed, report.Checks.Single(c => c.Id == Verifier.HelpersCheckId).Outcome);
        var app = App(report, "app-a");
        Assert.Equal(("App A", Machine.Exe, IntegrityCheck.Signature, ProgramState.Ok, ChildProcessMode.Allowlist),
            (app.Name, app.Exe, app.Check, app.State, app.ChildProcesses));
        Assert.Equal(
            [new ApprovedHelper(Export, IntegrityCheck.Signature, ProgramState.Ok), new ApprovedHelper(Updater, IntegrityCheck.Sha256, ProgramState.Ok)],
            app.Helpers);

        var html = VerifyReportWriter.RenderHtml(report);
        var section = Section(html);
        Assert.Contains("<h2>Approved applications and helper programs</h2>", section, StringComparison.Ordinal);
        Assert.Contains("<th>Program</th><th>Role</th><th>Verification</th><th class=\"state\">State</th>", section, StringComparison.Ordinal);
        Assert.Contains("<tr><td><strong>App A</strong> (app-a)<br><span class=\"muted\">" + Machine.Exe + "</span></td><td>Main application, shortcut</td><td>Signature</td><td><span class=\"pill pill-ok\">OK</span></td></tr>", section, StringComparison.Ordinal);
        Assert.Contains("<tr><td class=\"indent\">Export.exe<br><span class=\"muted\">" + Export + "</span></td><td>Helper program</td><td>Signature</td><td><span class=\"pill pill-ok\">OK</span></td></tr>", section, StringComparison.Ordinal);
        Assert.Contains("<tr><td class=\"indent\">Updater.exe<br><span class=\"muted\">" + Updater + "</span></td><td>Helper program</td><td>SHA-256</td><td><span class=\"pill pill-ok\">OK</span></td></tr>", section, StringComparison.Ordinal);
        Assert.DoesNotContain("pill-fail", section, StringComparison.Ordinal);
        Assert.DoesNotContain("No helper programs", section, StringComparison.Ordinal);

        // Order as in the design: check table, then the list, then the verdict.
        Assert.True(html.IndexOf("</table>", StringComparison.Ordinal) < html.IndexOf("id=\"applications\"", StringComparison.Ordinal));
        Assert.True(html.IndexOf("id=\"applications\"", StringComparison.Ordinal) < html.IndexOf("class=\"box", StringComparison.Ordinal));
    }

    // Scenario "Application without helper programs".
    [Fact]
    public void Application_without_helper_programs_gets_the_blocked_note()
    {
        var report = With(AppA, AppB).Run();

        var app = App(report, "app-b");
        Assert.Empty(app.Helpers);
        Assert.Equal((ProgramState.Ok, IntegrityCheck.Sha256, ChildProcessMode.Blocked), (app.State, app.Check, app.ChildProcesses));
        var section = Section(VerifyReportWriter.RenderHtml(report));
        var rowB = section[section.IndexOf("<strong>App B</strong> (app-b)", StringComparison.Ordinal)..];
        Assert.Contains("<td>SHA-256</td>", rowB, StringComparison.Ordinal);
        Assert.Contains("<tr class=\"note\"><td class=\"indent muted\" colspan=\"4\">No helper programs: all other programs blocked</td></tr>", rowB, StringComparison.Ordinal);
        Assert.Equal(1, Count(section, "No helper programs: all other programs blocked")); // not for app A
    }

    [Fact]
    public void Allowlist_with_an_empty_list_gets_the_blocked_note()
    {
        var report = With(AppB with { ChildProcesses = ChildProcessMode.Allowlist, AllowedChildren = [] }).Run();

        Assert.Empty(App(report, "app-b").Helpers);
        Assert.Contains("No helper programs: all other programs blocked", VerifyReportWriter.RenderHtml(report), StringComparison.Ordinal);
    }

    // Scenario "All other programs allowed".
    [Fact]
    public void Mode_all_gets_the_all_allowed_note()
    {
        var report = With(AppC with { AllowedChildren = [new AllowedChild { Exe = Export, Check = IntegrityCheck.Sha256, Sha256 = new string('E', 64) }] }).Run();

        var app = App(report, "app-c");
        Assert.Equal(ChildProcessMode.All, app.ChildProcesses);
        Assert.Empty(app.Helpers); // a stale list is not in force in mode all
        var section = Section(VerifyReportWriter.RenderHtml(report));
        Assert.Contains("<tr class=\"note\"><td class=\"indent muted\" colspan=\"4\">All other programs allowed</td></tr>", section, StringComparison.Ordinal);
        Assert.DoesNotContain("No helper programs", section, StringComparison.Ordinal);
        Assert.DoesNotContain("Export.exe", section, StringComparison.Ordinal);
    }

    // Scenario "Modified helper program in the list".
    [Fact]
    public void Modified_helper_program_is_a_deviation_in_the_list_and_in_the_check()
    {
        var machine = With(AppA);
        machine.Probe.Integrity[Updater] = IntegrityResult.Fail("SHA-256 differs.");

        var report = machine.Run();

        var app = App(report, "app-a");
        Assert.Equal(ProgramState.Ok, app.State);
        Assert.Equal(ProgramState.Ok, app.Helpers.Single(h => h.Path == Export).State);
        Assert.Equal(ProgramState.Deviation, app.Helpers.Single(h => h.Path == Updater).State);

        // The check reports the deviation as today.
        var check = report.Checks.Single(c => c.Id == Verifier.HelpersCheckId);
        Assert.Equal(CheckOutcome.Deviation, check.Outcome);
        Assert.Contains($"rehash --app app-a --child \"{Updater}\"", Assert.Single(check.Findings), StringComparison.Ordinal);
        Assert.Equal(1, report.ExitCode);

        var section = Section(VerifyReportWriter.RenderHtml(report));
        Assert.Contains("<tr class=\"fail\"><td class=\"indent\">Updater.exe<br><span class=\"muted\">" + Updater + "</span></td><td>Helper program</td><td>SHA-256</td><td><span class=\"pill pill-fail\">Deviation</span></td></tr>", section, StringComparison.Ordinal);
        Assert.Equal(1, Count(section, "pill-fail"));
    }

    [Fact]
    public void Missing_or_writable_helper_and_failing_main_exe_are_deviations_in_the_list()
    {
        var machine = With(AppA, AppB);
        machine.Probe.Files.Remove(Export);
        machine.Probe.WriteViolations[Updater] = ["Users has write permissions."];
        machine.Probe.Integrity[ExeB] = IntegrityResult.Fail("SHA-256 differs.");

        var report = machine.Run();

        Assert.All(App(report, "app-a").Helpers, h => Assert.Equal(ProgramState.Deviation, h.State));
        Assert.Equal(ProgramState.Ok, App(report, "app-a").State);
        Assert.Equal(ProgramState.Deviation, App(report, "app-b").State);
        Assert.Equal(CheckOutcome.Deviation, report.Checks.Single(c => c.Id == Verifier.AppsJsonCheckId).Outcome);
    }

    [Fact]
    public void Failing_probe_is_a_deviation_and_does_not_abort_the_list()
    {
        var machine = With(AppA);
        var probe = new ThrowingChildProbe(machine.Probe);
        var verifier = new Verifier(machine.Accounts, machine.Protection, machine.Shortcuts, probe,
            Machine.InstallFolder, Machine.Launcher, Machine.ConfigPath, "1.2.3", new FixedTime(Machine.Now));

        var report = verifier.Run();

        Assert.All(App(report, "app-a").Helpers, h => Assert.Equal(ProgramState.Deviation, h.State));
        Assert.Equal(CheckOutcome.Deviation, report.Checks.Single(c => c.Id == Verifier.HelpersCheckId).Outcome);
    }

    [Fact]
    public void Unreadable_apps_json_gives_an_empty_list_and_no_section()
    {
        var machine = new Machine();
        machine.Probe.Config = ConfigLoadResult.Fail("apps.json is missing.");

        var report = machine.Run();

        Assert.Empty(report.Applications!);
        Assert.DoesNotContain("id=\"applications\"", VerifyReportWriter.RenderHtml(report), StringComparison.Ordinal);
    }

    [Fact]
    public void Values_in_the_list_are_html_encoded()
    {
        var report = With(AppB with { Name = "<b>B & Co</b>", Id = "a\"b" }).Run();

        var section = Section(VerifyReportWriter.RenderHtml(report));
        Assert.Contains("<strong>&lt;b&gt;B &amp; Co&lt;/b&gt;</strong> (a&quot;b)", section, StringComparison.Ordinal);
    }

    // Scenario "JSON report".
    [Fact]
    public void Json_report_has_applications_and_keeps_every_previous_key()
    {
        var machine = With(AppA, AppB, AppC);
        machine.Probe.Integrity[Updater] = IntegrityResult.Fail("SHA-256 differs.");
        var report = machine.Run();

        using var json = JsonDocument.Parse(VerifyReportWriter.RenderJson(report));
        using var before = JsonDocument.Parse(VerifyReportWriter.RenderJson(report with { Applications = null }));
        var root = json.RootElement;

        string[] previousKeys = ["createdAt", "computer", "technician", "version", "checks", "deviations", "exitCode"];
        Assert.Equal([.. previousKeys, "applications"], root.EnumerateObject().Select(p => p.Name));
        foreach (var key in previousKeys)
        {
            Assert.Equal(before.RootElement.GetProperty(key).GetRawText(), root.GetProperty(key).GetRawText());
        }

        var apps = root.GetProperty("applications").EnumerateArray().ToList();
        Assert.Equal(["app-a", "app-b", "app-c"], apps.Select(a => a.GetProperty("appId").GetString()));
        var a = apps[0];
        Assert.Equal("App A", a.GetProperty("name").GetString());
        Assert.Equal(Machine.Exe, a.GetProperty("exe").GetString());
        Assert.Equal("signature", a.GetProperty("check").GetString());
        Assert.Equal("Ok", a.GetProperty("state").GetString());
        Assert.Equal("allowlist", a.GetProperty("childProcesses").GetString());
        var helpers = a.GetProperty("helpers").EnumerateArray().ToList();
        Assert.Equal([Export, Updater], helpers.Select(h => h.GetProperty("path").GetString()));
        Assert.Equal(["signature", "sha256"], helpers.Select(h => h.GetProperty("check").GetString()));
        Assert.Equal(["Ok", "Deviation"], helpers.Select(h => h.GetProperty("state").GetString()));
        Assert.Equal(0, apps[1].GetProperty("helpers").GetArrayLength());
        Assert.Equal("blocked", apps[1].GetProperty("childProcesses").GetString());
        Assert.Equal("all", apps[2].GetProperty("childProcesses").GetString());

        var back = VerifyReportWriter.ParseJson(root.GetRawText())!;
        Assert.Equal(report.Applications!.Count, back.Applications!.Count);
        for (var i = 0; i < report.Applications.Count; i++)
        {
            var (x, y) = (report.Applications[i], back.Applications[i]);
            Assert.Equal((x.AppId, x.Name, x.Exe, x.Check, x.State, x.ChildProcesses), (y.AppId, y.Name, y.Exe, y.Check, y.State, y.ChildProcesses));
            Assert.Equal(x.Helpers, y.Helpers);
        }
    }

    [Fact]
    public void Report_without_applications_keeps_its_previous_html()
    {
        var report = new Machine().Run();
        Assert.DoesNotContain("id=\"applications\"", VerifyReportWriter.RenderHtml(report with { Applications = null }), StringComparison.Ordinal);
        Assert.Contains("id=\"applications\"", VerifyReportWriter.RenderHtml(report), StringComparison.Ordinal);
    }

    // The verify view and the printed report show the same list (docs/ui-designs/Verify).
    [Fact]
    public void Program_rows_for_the_verify_view()
    {
        var machine = With(AppA, AppB, AppC);
        machine.Probe.Integrity[Updater] = IntegrityResult.Fail("SHA-256 differs.");

        var rows = ProgramRow.From(machine.Run());

        Assert.Equal(
        [
            new ProgramRow(ProgramRowKind.Main, "App A (app-a)", Machine.Exe, "Main application, shortcut", "Signature", false),
            new ProgramRow(ProgramRowKind.Helper, "Export.exe", Export, "Helper program", "Signature", false),
            new ProgramRow(ProgramRowKind.Helper, "Updater.exe", Updater, "Helper program", "SHA-256", true),
            new ProgramRow(ProgramRowKind.Main, "App B (app-b)", ExeB, "Main application, shortcut", "SHA-256", false),
            new ProgramRow(ProgramRowKind.Note, "No helper programs: all other programs blocked", string.Empty, string.Empty, string.Empty, false),
            new ProgramRow(ProgramRowKind.Main, "App C (app-c)", ExeC, "Main application, shortcut", "SHA-256", false),
            new ProgramRow(ProgramRowKind.Note, "All other programs allowed", string.Empty, string.Empty, string.Empty, false),
        ],
            rows);
        Assert.Equal(["OK", "OK", "Deviation", "OK", "", "OK", ""], rows.Select(r => r.StateText));
        Assert.Empty(ProgramRow.From(machine.Run() with { Applications = null }));
    }

    private static string Section(string html)
    {
        var start = html.IndexOf("<section class=\"programs\" id=\"applications\">", StringComparison.Ordinal);
        Assert.True(start >= 0, "Section \"Approved applications and helper programs\" missing");
        var end = html.IndexOf("</section>", start, StringComparison.Ordinal);
        return html[start..end];
    }

    private static int Count(string text, string value)
    {
        var count = 0;
        for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + 1, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    /// <summary>The probe of <see cref="Machine"/>, but verifying a helper program throws.</summary>
    private sealed class ThrowingChildProbe(FakeProbe inner) : ISystemProbe
    {
        public string MachineName => inner.MachineName;

        public string CurrentUser => inner.CurrentUser;

        public string CommonStartMenuPrograms => inner.CommonStartMenuPrograms;

        public string CommonDesktop => inner.CommonDesktop;

        public ServiceFacts GetService(string serviceName) => inner.GetService(serviceName);

        public PipeFacts GetPipe(string pipeName) => inner.GetPipe(pipeName);

        public System.Security.Principal.SecurityIdentifier? TryResolveSid(string accountName) => inner.TryResolveSid(accountName);

        public string? TryTranslateSid(System.Security.Principal.SecurityIdentifier sid) => inner.TryTranslateSid(sid);

        public bool DirectoryExists(string path) => inner.DirectoryExists(path);

        public bool FileExists(string path) => inner.FileExists(path);

        public bool RegistryKeyExists(string key) => inner.RegistryKeyExists(key);

        public IReadOnlyList<string> FindWriteViolations(string path) => inner.FindWriteViolations(path);

        public ConfigLoadResult LoadConfig(string path) => inner.LoadConfig(path);

        public ConfigLoadResult ParseConfigWithoutAclCheck(string path) => inner.ParseConfigWithoutAclCheck(path);

        public IntegrityResult VerifyExecutable(AppEntry app) => inner.VerifyExecutable(app);

        public IntegrityResult VerifyChild(AllowedChild child) => throw new IOException("file locked");

        public AppStart.Core.Learning.LearnStateLoadResult LoadLearnState(string path) => inner.LoadLearnState(path);
    }
}
