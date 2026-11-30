using AppStart.Probes;

namespace AppStart.TestApp.Services;

/// <summary>Runs probes of the TestApp from its buttons (spec test-applications, task 4.1); one result file per click.</summary>
public interface IProbeService
{
    ProbeProgramResult Run(IReadOnlyList<string> probes);
}

/// <summary>Real implementation on the machine; helpers are looked for next to the TestApp.</summary>
public sealed class ProbeService : IProbeService
{
    public ProbeProgramResult Run(IReadOnlyList<string> probes) =>
        ProbeProgram.Run(
            ProbePrograms.TestApp,
            [ProbeCommandLine.ProbeOption, string.Join(",", probes)],
            ProbeEnvironment.ForSystem(AppContext.BaseDirectory),
            ProbeModes.Ui);
}
