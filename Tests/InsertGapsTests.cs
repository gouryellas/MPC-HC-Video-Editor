using MpcHcVideoEditor.Models;
using MpcHcVideoEditor.Services;
using Xunit;

namespace MpcHcVideoEditor.Tests;

public class InsertGapsTests
{
    private static List<Bookmark> Pairs(params (double Start, double End)[] times) =>
        times.Select((t, i) => new Bookmark { Index = i + 1, StartSeconds = t.Start, EndSeconds = t.End }).ToList();

    private static InsertGap Row(List<Bookmark> pairs, string where) =>
        InsertGaps.For(pairs).Single(g => g.Where == where);

    private static void Is(InsertGap gap, double from, double to, double jump)
    {
        Assert.Equal((from, to, jump), (gap.From, gap.To, gap.Jump));
        Assert.True(gap.Fits);
    }

    [Fact]
    public void Separate_pairs()
    {
        var pairs = Pairs((10, 20), (40, 60));

        Is(Row(pairs, "before 1"), 0, 10, 1);
        Is(Row(pairs, "between 1 and 2"), 20, 40, 21);
        Is(Row(pairs, "inside 1"), 10, 20, 11);
        Is(Row(pairs, "inside 2"), 40, 60, 41);
    }

    // 2 sits inside 1; 3 comes shortly after 1 ends.
    private static List<Bookmark> Nested() => Pairs((1, 562), (85, 109), (572, 595));

    [Fact]
    public void Between_runs_from_the_end_of_the_first_named_pair()
    {
        Is(Row(Nested(), "between 2 and 3"), 109, 572, 110);
    }

    [Fact]
    public void Between_a_pair_and_one_inside_it_runs_from_its_start()
    {
        Is(Row(Nested(), "between 1 and 2"), 1, 85, 2);
        Is(Row(Nested(), "inside 2"), 85, 109, 86);
    }

    [Fact]
    public void Several_pairs_inside_one()
    {
        var pairs = Pairs((1, 100), (10, 20), (30, 40), (150, 160));

        Is(Row(pairs, "between 1 and 2"), 1, 10, 2);
        Is(Row(pairs, "between 2 and 3"), 20, 30, 21);
        Is(Row(pairs, "between 3 and 4"), 40, 150, 41);
    }

    [Fact]
    public void No_room_is_listed_as_too_short()
    {
        var pairs = Pairs((1, 20), (20, 30), (31, 32));

        Assert.False(Row(pairs, "before 1").Fits);
        Assert.False(Row(pairs, "between 1 and 2").Fits);
        Assert.False(Row(pairs, "between 2 and 3").Fits);
        Assert.False(Row(pairs, "inside 3").Fits);
    }

    [Fact]
    public void An_outer_pair_is_not_in_the_way_of_a_row_crossing_its_end()
    {
        var pairs = Nested();
        var gap = Row(pairs, "between 2 and 3");

        Assert.Null(InsertGaps.InTheWay(pairs, gap, 110, 110));
        Assert.Null(InsertGaps.InTheWay(pairs, gap, 110, 572));
    }

    [Fact]
    public void Only_pairs_the_new_one_starts_inside_are_cut_short()
    {
        var pairs = Pairs((1, 100), (150, 200));

        Assert.Equal(new[] { pairs[0] }, InsertGaps.Covering(pairs, 40));
        Assert.Empty(InsertGaps.Covering(pairs, 100));
        Assert.Empty(InsertGaps.Covering(pairs, 120));
    }

    [Fact]
    public void A_pair_already_inside_is_in_the_way()
    {
        var pairs = Nested();
        var gap = Row(pairs, "inside 1");

        Assert.Same(pairs[1], InsertGaps.InTheWay(pairs, gap, 90, 90));
        Assert.Same(pairs[1], InsertGaps.InTheWay(pairs, gap, 50, 120));
        Assert.Null(InsertGaps.InTheWay(pairs, gap, 200, 300));
    }
}
