namespace AppStart.Probes;

/// <summary>
/// Command line of the probe mode, the same for all three test applications:
/// <c>[--probe all|&lt;name&gt;[,&lt;name&gt;...]] [--out &lt;file&gt; | --out-dir &lt;folder&gt;]</c>.
/// The TestApp switches to the headless mode only when <c>--probe</c> is given; the helpers always probe.
/// </summary>
public sealed record ProbeCommandLine(IReadOnlyList<string> Probes, string? OutFile, string? OutDirectory)
{
    public const string ProbeOption = "--probe";
    public const string OutOption = "--out";
    public const string OutDirOption = "--out-dir";
    public const string All = "all";

    /// <summary>True when the arguments ask the TestApp for the headless probe mode.</summary>
    public static bool IsProbeRequest(IReadOnlyList<string> args) =>
        args.Any(a => string.Equals(a, ProbeOption, StringComparison.OrdinalIgnoreCase));

    public static bool TryParse(IReadOnlyList<string> args, ProbeProgramInfo program, out ProbeCommandLine commandLine, out string error)
    {
        commandLine = new ProbeCommandLine(program.Probes, null, null);
        error = string.Empty;
        string? probe = null, outFile = null, outDir = null;

        for (var i = 0; i < args.Count; i++)
        {
            var option = args[i];
            if (!(option.Equals(ProbeOption, StringComparison.OrdinalIgnoreCase)
                  || option.Equals(OutOption, StringComparison.OrdinalIgnoreCase)
                  || option.Equals(OutDirOption, StringComparison.OrdinalIgnoreCase)))
            {
                error = $"Unknown argument '{option}'. Usage: {Usage}";
                return false;
            }

            if (i + 1 >= args.Count || string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                error = $"{option} needs a value. Usage: {Usage}";
                return false;
            }

            var value = args[++i];
            if (option.Equals(ProbeOption, StringComparison.OrdinalIgnoreCase))
            {
                probe = value;
            }
            else if (option.Equals(OutOption, StringComparison.OrdinalIgnoreCase))
            {
                outFile = value;
            }
            else
            {
                outDir = value;
            }
        }

        if (outFile is not null && outDir is not null)
        {
            error = $"{OutOption} and {OutDirOption} exclude each other.";
            return false;
        }

        var probes = program.Probes;
        if (probe is not null && !probe.Equals(All, StringComparison.OrdinalIgnoreCase))
        {
            var requested = probe.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(p => p.ToLowerInvariant()).Distinct().ToList();
            var unknown = requested.Where(p => !program.Probes.Contains(p)).ToList();
            if (requested.Count == 0 || unknown.Count > 0)
            {
                error = $"Unknown probe '{string.Join(",", unknown)}' for {program.Name}. Probes: {All}, {string.Join(", ", program.Probes)}.";
                return false;
            }

            // Always in the documented order, whatever order was asked for.
            probes = program.Probes.Where(requested.Contains).ToList();
        }

        commandLine = new ProbeCommandLine(probes, outFile, outDir);
        return true;
    }

    public static string Usage => $"[{ProbeOption} {All}|<name>[,<name>...]] [{OutOption} <file> | {OutDirOption} <folder>]";
}
