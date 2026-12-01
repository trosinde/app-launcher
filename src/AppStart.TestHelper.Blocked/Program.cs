using AppStart.Probes;

// AppStart TestHelper.Blocked: never on the list of allowed helper programs (spec test-applications,
// "Never-allowed helper program"). ProbeProgram writes the probe marker (result file) before anything else;
// through AppStart the service must end this process before the marker exists.
// Command line: [--probe all|<name>,...] [--out <file> | --out-dir <folder>].
var result = ProbeProgram.Run(ProbePrograms.TestHelperBlocked, args, ProbeEnvironment.ForSystem(AppContext.BaseDirectory));
if (result.Error is { } error)
{
    Console.Error.WriteLine(error);
}

return result.ExitCode;
