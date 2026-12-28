namespace MpcHcVideoEditor.Models;

/// <summary>A stretch of video a bookmark can be inserted into.</summary>
/// <param name="Position">The list index the new pair takes.</param>
/// <param name="Where">"before 1", "between 1 and 2".</param>
/// <param name="From">The end of the pair before, or the start of the video.</param>
/// <param name="To">The start of the pair after.</param>
public sealed record InsertGap(int Position, string Where, double From, double To)
{
    /// <summary>Room for the one-second jump and a pair after it.</summary>
    public bool Fits => To - From >= 2;
}
