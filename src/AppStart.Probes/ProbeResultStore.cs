using System.Text.Json;
using System.Text.Json.Serialization;

namespace AppStart.Probes;

/// <summary>Reads and writes result files (JSON, UTF-8, camelCase, schema <see cref="ProbeRun.CurrentSchema"/>).</summary>
public static class ProbeResultStore
{
    /// <summary>Folder below ProgramData for result files without --out or --out-dir.</summary>
    public const string DefaultFolderName = "AppStartProbes";

    /// <summary>
    /// <c>%ProgramData%\AppStartProbes</c>. ProgramData lets members of Users create files in subfolders
    /// (inherited "create files" right), so the application account and the operator can both write their own,
    /// uniquely named result file there, and administrators read all of them. Nothing in it is a secret.
    /// </summary>
    public static string DefaultDirectory(string programData) => Path.Combine(programData, DefaultFolderName);

    /// <summary><c>&lt;program&gt;-&lt;yyyyMMddTHHmmssfff&gt;-&lt;pid&gt;.json</c>: one new file per run.</summary>
    public static string DefaultFileName(string program, DateTimeOffset startedAt, int processId) =>
        $"{program}-{startedAt:yyyyMMdd'T'HHmmssfff}-{processId}.json";

    /// <summary>Result file a started helper is told to write: next to the parent's file, named after both.</summary>
    public static string ChildResultFile(string parentResultFile, string childProgram)
    {
        var directory = Path.GetDirectoryName(parentResultFile) ?? string.Empty;
        return Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(parentResultFile)}.{childProgram}.json");
    }

    public static string Serialize(ProbeRun run) => JsonSerializer.Serialize(run, ProbeJsonContext.Default.ProbeRun);

    public static ProbeRun? Deserialize(string json) => JsonSerializer.Deserialize(json, ProbeJsonContext.Default.ProbeRun);

    public static void Write(IProbeFileSystem fileSystem, ProbeRun run)
    {
        var directory = Path.GetDirectoryName(run.ResultFile);
        if (!string.IsNullOrEmpty(directory))
        {
            fileSystem.CreateDirectory(directory);
        }

        fileSystem.WriteAllText(run.ResultFile, Serialize(run));
    }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never)]
[JsonSerializable(typeof(ProbeRun))]
internal sealed partial class ProbeJsonContext : JsonSerializerContext;
