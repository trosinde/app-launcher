using AppStart.Setup.Engine.Accounts;
using AppStart.Setup.Engine.Removal;

namespace AppStart.Setup.Tests.Orchestration;

// spec: complete-uninstall/installation "Uninstall via the command line" (product found), "Complete uninstallation in one step"
public sealed class UninstallCleanupTests
{
    private const string Code = "{0A1B2C3D-1111-2222-3333-444455556666}";

    [Fact]
    public void Finds_the_appstart_msi_among_the_uninstall_entries()
    {
        UninstallEntry[] entries =
        [
            new("MSI:AppStart", "AppStart", "AppStart", null, "0.3.1"),        // Velopack's visible entry, not the product
            new("{99999999-1111-2222-3333-444455556666}", "AppStart", "Other Vendor", 1, "9.0"), // foreign product
            new("{88888888-1111-2222-3333-444455556666}", "AppStart", "AppStart", null, "1.0"),  // not a Windows Installer entry
            new(Code.ToLowerInvariant(), "AppStart", "AppStart", 1, "0.3.1.0"),
        ];

        Assert.Equal(Code, UninstallCleanup.SelectProductCode(entries));
    }

    [Fact]
    public void Several_products_the_highest_version_wins()
    {
        UninstallEntry[] entries =
        [
            new("{00000000-1111-2222-3333-444455556666}", "AppStart", "AppStart", 1, "0.2.0.0"),
            new(Code, "AppStart", "AppStart", 1, "0.10.0.0"),
        ];

        Assert.Equal(Code, UninstallCleanup.SelectProductCode(entries));
    }

    [Fact]
    public void No_product_gives_null() =>
        Assert.Null(UninstallCleanup.SelectProductCode([new("AppStart", "AppStart", "AppStart", 1, "1.0")]));

    [Theory]
    [InlineData(@"C:\Program Files\AppStart", true)]
    [InlineData(@"C:\Program Files\AppStart\", true)]
    [InlineData(@"c:\program files\appstart\current", true)]
    [InlineData(@"C:\Program Files\AppStartTestApp", false)]
    [InlineData(@"C:\Users\x\AppData\Local\AppStart", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    public void Stale_uninstall_entry_only_when_it_points_to_the_program_folder(string? location, bool expected) =>
        Assert.Equal(expected, UninstallCleanup.IsOwnInstallLocation(location, @"C:\Program Files\AppStart"));

    [Fact]
    public void Velopack_fallback_folder_only_with_nothing_but_packages()
    {
        Assert.True(UninstallCleanup.IsVelopackFallback([]));
        Assert.True(UninstallCleanup.IsVelopackFallback(["packages"]));
        Assert.False(UninstallCleanup.IsVelopackFallback(["packages", "settings.ini"]));
    }

    [Fact]
    public void Product_removal_refuses_anything_but_a_product_code() =>
        Assert.Throws<ArgumentException>(() => new UninstallCleanup().StartProductRemoval("{x} & calc.exe"));

    [Fact]
    public void Profile_deletion_is_retried_while_the_hive_is_loaded()
    {
        var calls = 0;
        var slept = TimeSpan.Zero;

        AccountService.RetryWhileInUse(() =>
        {
            if (++calls < 3)
            {
                throw new System.ComponentModel.Win32Exception(32, "in use");
            }
        }, AccountService.ProfileDeleteAttempts, t => slept += t);

        Assert.Equal(3, calls);
        Assert.Equal(TimeSpan.FromSeconds(2), slept);
    }

    [Fact]
    public void Profile_deletion_gives_up_after_the_last_attempt()
    {
        var calls = 0;

        Assert.Throws<System.ComponentModel.Win32Exception>(() => AccountService.RetryWhileInUse(
            () => { calls++; throw new System.ComponentModel.Win32Exception(32, "in use"); }, 4, _ => { }));

        Assert.Equal(4, calls);
    }

    // complete-uninstall 4.5, read-only against the real system: enumerates the sessions and resolves their users,
    // but signs nobody out, because no session belongs to an account that does not exist.
    [Fact]
    public void Signing_out_an_account_without_sessions_changes_nothing()
    {
        var nobody = new System.Security.Principal.SecurityIdentifier("S-1-5-21-1-2-3-999999");

        Assert.Equal(0, new UninstallCleanup().SignOutSessionsOf(nobody));
    }
}
