namespace MpcHcVideoEditor.Models;

/// <summary>A stretch of video a bookmark can be inserted into.</summary>
/// <param name="Where">"before 1", "between 1 and 2", "inside 1".</param>
/// <param name="From">The earliest the new pair may start.</param>
/// <param name="To">The latest it may end.</param>
/// <param name="Jump">Where the player is sent, a second into the free stretch.</param>
public sealed record InsertGap(string Where, double From, double To, double Jump)
{
    /// <summary>Room for a pair after the jump.</summary>
    public bool Fits => To - Jump >= 1;
}
