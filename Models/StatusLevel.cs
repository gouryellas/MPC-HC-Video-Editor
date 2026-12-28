namespace MpcHcVideoEditor.Models;

/// <summary>
/// How the last thing said in the status bar went.
/// </summary>
/// <remarks>
/// Levels rather than a bool, because most of what the bar says is
/// neither. "Seeked to 1:04" and "Naming tag: none" are the ordinary traffic of
/// a session, and colouring them either way would make the colour mean nothing
/// by the time something actually succeeded or failed.
/// </remarks>
public enum StatusLevel
{
    /// <summary>Ordinary reporting. The strip keeps its theme colour.</summary>
    Normal,

    /// <summary>An operation finished and produced what it said it would.</summary>
    Ok,

    /// <summary>
    /// Something is under way. Kept for reading back older log files.
    /// </summary>
    /// <remarks>
    /// The status bar does not flash for it — flashes mark the end of
    /// something, and this is the middle of it.
    /// </remarks>
    Working,

    /// <summary>An operation failed. Yellow in the console.</summary>
    Failed,

    /// <summary>The first line of an operation.</summary>
    Title,

    /// <summary>
    /// A warning, or a problem the operation carried on past. Yellow in the
    /// console.
    /// </summary>
    Warning,

    /// <summary>Something was deleted or removed. Red in the console.</summary>
    Deleted,

    /// <summary>Red in the console, for a line that is not a deletion.</summary>
    Alert,

    /// <summary>Pink in the console.</summary>
    Pink,

    /// <summary>Blue in the console.</summary>
    Blue
}
