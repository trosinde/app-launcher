using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;

namespace AppStart.Setup.Engine.Accounts;

/// <summary>
/// complete-uninstall task 4.8 ("Profile held only by Windows"): a one-time startup task running as SYSTEM deletes a
/// profile that Windows itself kept loaded, at the next restart (then the hive is not loaded), and removes itself.
/// If the profile still cannot be deleted, the task stays and tries again at the next restart.
/// </summary>
internal static class ProfileCleanupAtRestart
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    public static string TaskName(SecurityIdentifier sid) => $"AppStart profile cleanup {sid.Value}";

    public static void Schedule(SecurityIdentifier sid)
    {
        // %SystemRoot%\Temp: only SYSTEM and Administrators can change files there.
        var xmlFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp", $"appstart-profile-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(xmlFile, TaskXml(sid), Encoding.Unicode);
            var schtasks = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
            var info = new ProcessStartInfo(schtasks)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Environment.SystemDirectory,
            };
            foreach (var arg in new[] { "/Create", "/TN", TaskName(sid), "/XML", xmlFile, "/F" })
            {
                info.ArgumentList.Add(arg);
            }

            using var process = Process.Start(info) ?? throw new InvalidOperationException("schtasks.exe could not be started.");
            var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException($"Startup task for the profile of {sid} could not be created (schtasks {process.ExitCode}): {output.Trim()}");
            }
        }
        finally
        {
            File.Delete(xmlFile);
        }
    }

    /// <summary>The cleanup command: delete the profile via Win32_UserProfile, then the task itself (only on success).</summary>
    internal static string Script(SecurityIdentifier sid) =>
        $"$ErrorActionPreference = 'Stop'; " +
        $"$p = Get-CimInstance Win32_UserProfile -Filter \"SID='{sid.Value}'\"; " +
        $"if ($p) {{ Remove-CimInstance -InputObject $p }}; " +
        $"& \"$env:SystemRoot\\System32\\schtasks.exe\" /Delete /TN '{TaskName(sid)}' /F";

    internal static string TaskXml(SecurityIdentifier sid)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(Script(sid)));
        var task = new XElement(Ns + "Task", new XAttribute("version", "1.2"),
            new XElement(Ns + "RegistrationInfo",
                new XElement(Ns + "Description", "AppStart uninstall: deletes the profile Windows kept loaded, then itself.")),
            new XElement(Ns + "Triggers", new XElement(Ns + "BootTrigger", new XElement(Ns + "Enabled", "true"))),
            new XElement(Ns + "Principals", new XElement(Ns + "Principal", new XAttribute("id", "System"),
                new XElement(Ns + "UserId", "S-1-5-18"), new XElement(Ns + "RunLevel", "HighestAvailable"))),
            new XElement(Ns + "Settings",
                new XElement(Ns + "DisallowStartIfOnBatteries", "false"),
                new XElement(Ns + "StopIfGoingOnBatteries", "false"),
                new XElement(Ns + "ExecutionTimeLimit", "PT10M"),
                new XElement(Ns + "Enabled", "true")),
            new XElement(Ns + "Actions", new XAttribute("Context", "System"),
                new XElement(Ns + "Exec",
                    new XElement(Ns + "Command", @"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"),
                    new XElement(Ns + "Arguments", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}"))));
        // XDocument.ToString() leaves out the declaration; schtasks wants it with the encoding of the file (UTF-16).
        var document = new XDocument(new XDeclaration("1.0", "UTF-16", null), task);
        return document.Declaration + Environment.NewLine + document;
    }
}
