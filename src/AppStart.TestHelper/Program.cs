using AppStart.Probes;

// AppStart TestHelper: the allowed helper program of the TestApp (spec test-applications, design D5).
// Runs the access probes and a grandchild cmd.exe (must be ended by AppStart), writes its JSON result file
// (--out, --out-dir or %ProgramData%\AppStartProbes) and prints one line, which the TestApp shows under
// "Helper program (TestHelper)". Command line: [--probe all|<name>,...] [--out <file> | --out-dir <folder>].
Console.OutputEncoding = System.Text.Encoding.UTF8; // read by the TestApp as UTF-8, not the OEM code page
var result = ProbeProgram.Run(ProbePrograms.TestHelper, args, ProbeEnvironment.ForSystem(AppContext.BaseDirectory));
if (result.Run is { } run)
{
    Console.WriteLine(ProbeProgram.HelperSummary(run));
}

if (result.Error is { } error)
{
    Console.Error.WriteLine(error);
}

return result.ExitCode;
