using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Soffritto.Core.Configuration;

namespace Soffritto.Core.Docker;

public enum LifecyclePhase
{
    Creating,
    Destroying,
}

public enum LifecycleCondition
{
    /// <summary>The process doing the work is alive and writing steps.</summary>
    Running,

    /// <summary>The operation stopped at an error: the error says where.</summary>
    Failed,

    /// <summary>The process doing the work ended without writing an outcome (killed, machine restarted).</summary>
    Interrupted,
}

/// <summary>The creation or destruction of a Docker environment as the next reader sees it.</summary>
public sealed record LifecycleView(
    int Environment,
    LifecyclePhase Phase,
    LifecycleCondition Condition,
    int Step,
    int Of,
    string Label,
    string? Path,
    string? Error,
    DateTimeOffset Updated,
    IReadOnlyList<string> Done)
{
    public string PhaseName => Phase == LifecyclePhase.Creating ? "creating" : "destroying";

    /// <summary>“Destroying · step 4 of 7”.</summary>
    public string Title => $"{(Phase == LifecyclePhase.Creating ? "Creating" : "Destroying")} · step {Step} of {Of}";

    /// <summary>What a failed or interrupted operation leaves, and the action that finishes it.</summary>
    public string? Problem => Condition switch
    {
        LifecycleCondition.Failed => $"{Verb} stopped at step {Step} of {Of} ({Label}): {Error}. {Remedy}",
        LifecycleCondition.Interrupted => $"{Verb} interrupted at step {Step} of {Of} ({Label}). {Remedy}",
        _ => null,
    };

    private string Verb => Phase == LifecyclePhase.Creating ? "Creation" : "Destroy";

    private static string Remedy => "Destroy removes what is left.";
}

/// <summary>
/// The progress of the creation or destruction of a Docker environment, in a file per environment in the
/// data folder (lifecycle\environment-N.json): whoever runs the operation (the app, the MCP worker)
/// writes each step, and any process reads it. The file disappears when the operation ends well; after an
/// error it stays with the error, after a crash the dead writer marks it as interrupted.
/// </summary>
public static class EnvironmentLifecycle
{
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Folder => System.IO.Path.Combine(ConfigurationFiles.DataFolder, "lifecycle");

    public static string FileOf(int number) => System.IO.Path.Combine(Folder, $"environment-{number}.json");

    /// <summary>The environment number of a lifecycle file name, null for any other file.</summary>
    public static int? NumberOf(string fileName)
        => fileName.StartsWith("environment-", StringComparison.OrdinalIgnoreCase)
           && fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
           && int.TryParse(fileName["environment-".Length..^".json".Length], out var n)
            ? n
            : null;

    /// <summary>The state of environment N, or null when nothing is being (or was left half) created or destroyed.</summary>
    public static LifecycleView? Read(int number)
    {
        if (ConfigurationFiles.DataFolderProblem is not null || !File.Exists(FileOf(number)))
        {
            return null;
        }

        Record? record;
        try
        {
            using var stream = new FileStream(FileOf(number), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            record = JsonSerializer.Deserialize<Record>(stream, Json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }

        if (record is null)
        {
            return null;
        }

        var condition = record.Error is not null ? LifecycleCondition.Failed
            : IsAlive(record.Pid, record.ProcessStart) ? LifecycleCondition.Running
            : LifecycleCondition.Interrupted;
        return new LifecycleView(number, record.Phase, condition, record.Step, record.Of, record.Label, record.Path, record.Error, record.Updated, record.Done ?? []);
    }

    /// <summary>Starts recording an operation on environment N: nothing is written until <see cref="Tracker.Begin"/>.</summary>
    public static Tracker Track(int number, LifecyclePhase phase) => new(number, phase);

    private static bool IsAlive(int pid, DateTime processStart)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited && Math.Abs((process.StartTime - processStart).TotalSeconds) < 2;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private sealed record Record(LifecyclePhase Phase, int Step, int Of, string Label, string? Path, string? Error, int Pid, DateTime ProcessStart, DateTimeOffset Updated, List<string>? Done);

    /// <summary>
    /// The writer of one operation. Write failures are swallowed: the progress is an aid for whoever
    /// watches, never a reason to stop the operation.
    /// </summary>
    public sealed class Tracker
    {
        private readonly int number;
        private readonly LifecyclePhase phase;
        private int of;
        private int step;
        private string label = string.Empty;
        private string? path;
        private readonly List<string> done = [];

        internal Tracker(int number, LifecyclePhase phase)
        {
            this.number = number;
            this.phase = phase;
        }

        public bool Started { get; private set; }

        /// <summary>Sets the number of steps and writes the first one.</summary>
        public void Begin(int steps, string firstLabel, string? firstPath = null)
        {
            of = steps;
            Started = true;
            Next(firstLabel, firstPath);
        }

        /// <summary>Moves to the next step; <paramref name="stepPath"/> is the folder the step works on, if any.</summary>
        public void Next(string stepLabel, string? stepPath = null)
        {
            if (!Started)
            {
                return;
            }

            if (path is not null)
            {
                done.Add(path);
            }

            step = Math.Min(step + 1, of);
            label = stepLabel;
            path = stepPath;
            Write(error: null);
        }

        /// <summary>Leaves the file with the error: the operation stopped halfway.</summary>
        public void Fail(string error)
        {
            if (Started)
            {
                Write(error);
            }
        }

        /// <summary>Removes the file: the operation ended well, or stopped before changing anything.</summary>
        public void Clear()
        {
            try
            {
                File.Delete(FileOf(number));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
            }
        }

        private void Write(string? error)
        {
            try
            {
                using var self = Process.GetCurrentProcess();
                var record = new Record(phase, step, of, label, path, error, Environment.ProcessId, self.StartTime, DateTimeOffset.Now, done);
                Directory.CreateDirectory(Folder);
                var target = FileOf(number);
                var temporary = target + ".tmp";
                File.WriteAllText(temporary, JsonSerializer.Serialize(record, Json));
                File.Move(temporary, target, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
            }
        }
    }
}
