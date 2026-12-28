using MpcHcVideoEditor.Models;

namespace MpcHcVideoEditor.Services;

/// <summary>Where a bookmark can be inserted, worked out from the list alone.</summary>
public static class InsertGaps
{
    /// <summary>
    /// Everywhere a pair can go, in time order: before the first, between each
    /// two neighbouring numbers, and inside each one. Rows with no room are
    /// listed too, and say so.
    /// </summary>
    /// <remarks>
    /// "Between A and B" runs from the end of A to the start of B, even where A
    /// sits inside another pair and that stretch crosses the outer one. Where B
    /// is inside A there is no such stretch, so it runs from A's start.
    /// </remarks>
    public static List<InsertGap> For(IEnumerable<Bookmark> bookmarks)
    {
        var pairs = bookmarks.Where(b => b.IsValid).OrderBy(b => b.StartSeconds).ToList();
        var gaps = new List<InsertGap>();

        for (var i = 0; i < pairs.Count; i++)
        {
            var next = pairs[i];

            if (i == 0)
            {
                gaps.Add(Row("before " + next.Index, 0, next.StartSeconds));
            }
            else
            {
                var last = pairs[i - 1];
                var from = next.StartSeconds >= last.EndSeconds ? last.EndSeconds : last.StartSeconds;
                gaps.Add(Row($"between {last.Index} and {next.Index}", from, next.StartSeconds));
            }

            gaps.Add(Inside(next, pairs));
        }

        return gaps;
    }

    /// <summary>
    /// The pair already there that [start, end] would run into, if any; a
    /// single time is asked about with start and end equal. A pair around the
    /// place being inserted into is not in the way.
    /// </summary>
    public static Bookmark? InTheWay(IEnumerable<Bookmark> bookmarks, InsertGap gap, double start, double end) =>
        bookmarks.FirstOrDefault(b =>
            b.IsValid
            && !(b.StartSeconds <= gap.From && b.EndSeconds >= gap.To)
            && !(b.StartSeconds < gap.From && b.EndSeconds > gap.From)
            && (start == end ? start >= b.StartSeconds && start < b.EndSeconds
                             : start < b.EndSeconds && b.StartSeconds < end));

    /// <summary>
    /// The pairs a new one starting at <paramref name="start"/> lands inside.
    /// Each of them is to end there instead.
    /// </summary>
    public static List<Bookmark> Covering(IEnumerable<Bookmark> bookmarks, double start) =>
        bookmarks.Where(b => b.IsValid && b.StartSeconds <= start && start < b.EndSeconds).ToList();

    private static InsertGap Row(string where, double from, double to) => new(where, from, to, from + 1);

    /// <summary>The inside of one pair, jumping to the first stretch of it still free.</summary>
    private static InsertGap Inside(Bookmark outer, IReadOnlyList<Bookmark> pairs)
    {
        var held = pairs.Where(p => !ReferenceEquals(p, outer)
                                    && p.StartSeconds >= outer.StartSeconds
                                    && p.EndSeconds <= outer.EndSeconds);

        var free = outer.StartSeconds;
        foreach (var inner in held)
        {
            if (inner.StartSeconds - free >= 2) break;
            free = Math.Max(free, inner.EndSeconds);
        }

        var jump = outer.EndSeconds - free >= 2 ? free + 1 : outer.EndSeconds;

        return new InsertGap("inside " + outer.Index, outer.StartSeconds, outer.EndSeconds, jump);
    }
}
