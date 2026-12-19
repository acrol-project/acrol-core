using System.Text.Json;
using System.Text.Json.Serialization;

namespace Acrol.Backends;

// What backends print for programs: see docs/backend-protocol.md.

/// <summary>What "games --json" prints.</summary>
public sealed record GamesReport(IReadOnlyList<GameInfo> Games)
{
    public int Protocol => 1;
}

/// <param name="Folder">Null when the game was not found.</param>
public sealed record GameInfo(string Id, string Name, string? Folder);

/// <summary>What "status --json" prints.</summary>
public sealed record StatusReport(
    string GameName, string Warning, string? GameFolder, string StationsFolder, bool Installed, bool NeedsSync,
    IReadOnlyList<StationStatus> Stations, IReadOnlyList<BrokenPack> BrokenPacks, IReadOnlyList<SetupCheck> Checks, IReadOnlyList<SetupProblem> Problems)
{
    public int Protocol => 1;
}

public enum StationState { Current, Changed, New, Removed, Unknown }

/// <param name="File">The pack, or null when it is no longer in the stations folder.</param>
public sealed record StationStatus(string Id, string Name, StationState State, int? Place, string? File);

public sealed record BrokenPack(string File, string Message);

/// <param name="Ok">Null when only the player can tell.</param>
/// <param name="BlocksSync">Whether sync cannot work without it. The others matter only for playing.</param>
/// <param name="Message">One short sentence: what it is for, or what was found.</param>
/// <param name="Detail">How to do it, when there is more to say. Shown only when asked for, or while the check is not met.</param>
public sealed record SetupCheck(string Code, string Title, bool? Ok, bool BlocksSync, string Message, SetupOption? Choose, IReadOnlyList<SetupLink> Links, string? Detail = null);

/// <summary>Something the player can point to. The app passes it as this option from then on.</summary>
/// <param name="File">The name of the file to choose, or null for a folder.</param>
/// <param name="Shared">Whether the choice holds for every game of the backend.</param>
public sealed record SetupOption(string Option, string Label, string? File, bool Shared = false);

public sealed record SetupLink(string Text, string Url);

/// <param name="SyncOption">The option with which sync solves it, after asking; null when plain sync does.</param>
public sealed record SetupProblem(string Code, string Message, string? SyncOption);

/// <summary>Something sync is about to do to the game.</summary>
public sealed record PlannedChange(string Path, string Text);

/// <param name="Name">"install" or "remove".</param>
/// <param name="Permission">Null, or the arguments to start this program with as administrator before saying yes.</param>
public sealed record Question([property: JsonPropertyName("question")] string Name, IReadOnlyList<PlannedChange> Changes, IReadOnlyList<string> Warnings, IReadOnlyList<string>? Permission)
{
    public string Type => "question";
}

/// <summary>Writes one JSON object per line, for programs. Text meant for people goes out as "log" lines.</summary>
public sealed class JsonOutput(TextWriter output)
{
    // Everything beyond ASCII is escaped, so the console's encoding does not matter.
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public void Write(object message)
    {
        output.WriteLine(JsonSerializer.Serialize(message, Options));
        output.Flush();
    }

    public void Error(Exception e) => Write(new
    {
        type = "error",
        code = e switch { BackendException b => b.Code, UnauthorizedAccessException => "access-denied", _ => "file-error" },
        message = e.Message
    });

    public TextWriter Log() => new LogWriter(this);

    private sealed class LogWriter(JsonOutput json) : StringWriter
    {
        public override void WriteLine(string? text) => json.Write(new { type = "log", text });
        public override void WriteLine() { }
    }
}
