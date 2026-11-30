using AppStart.Setup.Engine.Accounts;
using AppStart.Setup.Tests.Orchestration;

namespace AppStart.Setup.Tests.Accounts;

/// <summary>spec fix-admin-password-lockout, verification "Administrators with password without account lockout".</summary>
public class AdminPasswordChecksTests : IDisposable
{
    private const uint HasPassword = 1326;
    private const uint Empty = 1327;
    private const uint LockedOut = 1909;

    private static readonly DateTime Set = new(2026, 11, 30, 21, 0, 0, DateTimeKind.Utc);
    private static readonly AdminCandidate App = new("S-1-5-21-1-2-3-1001", @"PC\appstart-app", "appstart-app", Set);
    private static readonly AdminCandidate Admin = new("S-1-5-21-1-2-3-500", @"PC\admin", "admin", Set);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"appstart-adminpw-{Guid.NewGuid():N}");

    public AdminPasswordChecksTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    // Scenario "Repeated verify": the stored results of one run feed the next.
    [Fact]
    public void Repeated_verify_logs_on_at_most_once_per_account()
    {
        var logons = new List<string>();
        IReadOnlyList<AdminPasswordCheck> stored = [];
        for (var run = 0; run < 20; run++)
        {
            // Password age in whole seconds: the derived time jitters by up to a second between runs.
            var jitter = TimeSpan.FromMilliseconds(run % 2 == 0 ? 0 : 900);
            var (findings, checks) = AdminPasswordEvaluation.Evaluate(
                [App with { PasswordLastSetUtc = Set + jitter }, Admin], stored, a => { logons.Add(a.SamName); return HasPassword; });
            Assert.Empty(findings);
            stored = checks;
        }

        Assert.Equal(["appstart-app", "admin"], logons);
    }

    // Scenario "Password reset to empty"
    [Fact]
    public void Password_change_checks_the_account_again()
    {
        IReadOnlyList<AdminPasswordCheck> stored = [new(App.Sid, Set)];
        var reset = App with { PasswordLastSetUtc = Set.AddMinutes(5) };

        var (findings, checks) = AdminPasswordEvaluation.Evaluate([reset], stored, _ => Empty);

        var finding = Assert.Single(findings);
        Assert.Equal(@"PC\appstart-app", finding.Account);
        Assert.Null(finding.Win32Error);
        Assert.Empty(checks);
    }

    [Fact]
    public void Change_just_beyond_the_tolerance_is_checked_again()
    {
        IReadOnlyList<AdminPasswordCheck> stored = [new(App.Sid, Set)];
        var calls = 0;
        AdminPasswordEvaluation.Evaluate([App with { PasswordLastSetUtc = Set.AddSeconds(3) }], stored, _ => { calls++; return HasPassword; });
        Assert.Equal(1, calls);
    }

    // Scenario "Result not determinable"
    [Fact]
    public void Undeterminable_result_is_reported_and_not_stored()
    {
        var (findings, checks) = AdminPasswordEvaluation.Evaluate([App], [], _ => LockedOut);

        Assert.Equal(LockedOut, Assert.Single(findings).Win32Error);
        Assert.Empty(checks);
    }

    [Fact]
    public void Unknown_password_time_is_checked_every_time_and_not_stored()
    {
        var unknown = App with { PasswordLastSetUtc = null };
        var calls = 0;
        IReadOnlyList<AdminPasswordCheck> stored = [new(App.Sid, Set)];

        var (_, checks) = AdminPasswordEvaluation.Evaluate([unknown], stored, _ => { calls++; return HasPassword; });

        Assert.Equal(1, calls);
        Assert.Empty(checks);
    }

    [Fact]
    public void Entries_of_accounts_no_longer_admin_are_dropped()
    {
        IReadOnlyList<AdminPasswordCheck> stored = [new(App.Sid, Set), new("S-1-5-21-1-2-3-2000", Set)];

        var (_, checks) = AdminPasswordEvaluation.Evaluate([App], stored, _ => HasPassword);

        Assert.Equal([new AdminPasswordCheck(App.Sid, Set)], checks);
    }

    [Fact]
    public void Store_round_trips_through_the_protected_write()
    {
        var store = new AdminPasswordCheckStore(new FakeProtection(), _dir, _ => true);
        store.Save([new(App.Sid, Set)]);

        Assert.Equal([new AdminPasswordCheck(App.Sid, Set)], store.Load());
        Assert.True(File.Exists(Path.Combine(_dir, AdminPasswordCheckStore.FileName)));
    }

    // Scenario "Stored results writable by others"
    [Fact]
    public void Store_ignores_a_file_others_can_change()
    {
        new AdminPasswordCheckStore(new FakeProtection(), _dir, _ => true).Save([new(App.Sid, Set)]);

        Assert.Empty(new AdminPasswordCheckStore(new FakeProtection(), _dir, p => p != Path.Combine(_dir, AdminPasswordCheckStore.FileName)).Load());
        Assert.Empty(new AdminPasswordCheckStore(new FakeProtection(), _dir, p => p != _dir).Load());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{"version":2,"checks":[]}""")]
    [InlineData("""{"version":1,"checks":[{"sid":"","passwordLastSetUtc":"2026-11-30T21:00:00Z"}]}""")]
    [InlineData("""{"version":1,"checks":[],"extra":1}""")]
    public void Invalid_content_means_no_stored_results(string json) =>
        Assert.Empty(AdminPasswordCheckStore.Parse(json));

    [Fact]
    public void Missing_file_means_no_stored_results() =>
        Assert.Empty(new AdminPasswordCheckStore(new FakeProtection(), _dir, _ => true).Load());

    [Fact]
    public void Failed_write_is_ignored()
    {
        var store = new AdminPasswordCheckStore(new FakeProtection(), Path.Combine(_dir, "missing"), _ => true);
        store.Save([new(App.Sid, Set)]);
        Assert.Empty(store.Load());
    }
}
