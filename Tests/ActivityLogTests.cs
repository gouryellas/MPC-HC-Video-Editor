using System.IO;
using MpcHcVideoEditor.Services;
using Xunit;

namespace MpcHcVideoEditor.Tests;

public sealed class ActivityLogTests : IDisposable
{
    private readonly string _folder =
        Directory.CreateTempSubdirectory("mve-log-").FullName;

    private static readonly DateTime Today = new(2026, 12, 22);

    private string Log => Path.Combine(_folder, ActivityLog.FileName);

    private void Put(string name, params string[] lines) =>
        File.WriteAllLines(Path.Combine(_folder, name), lines);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Daily_files_become_one_file_in_date_order()
    {
        Put("2026-12-21.log", "12/21/2026 9:00 AM  ok   second");
        Put("2026-12-20.log", "12/20/2026 9:00 AM  ok   first");
        Put(ActivityLog.FileName, "12/22/2026 9:00 AM  ok   third");

        ActivityLog.Tidy(_folder, Today);

        Assert.Equal(
            new[]
            {
                "12/20/2026 9:00 AM  ok   first",
                "12/21/2026 9:00 AM  ok   second",
                "12/22/2026 9:00 AM  ok   third"
            },
            File.ReadAllLines(Log));
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void Old_entries_go_with_all_their_lines()
    {
        Put(ActivityLog.FileName,
            "11/21/2026 9:00 AM  err  too old",
            "    its reason",
            "11/22/2026 9:00 AM  err  just inside",
            "    its reason");

        ActivityLog.Tidy(_folder, Today);

        Assert.Equal(
            new[] { "11/22/2026 9:00 AM  err  just inside", "    its reason" },
            File.ReadAllLines(Log));
    }

    [Fact]
    public void A_daily_file_already_taken_in_is_not_repeated()
    {
        Put("2026-12-21.log", "12/21/2026 9:00 AM  ok   once");
        Put(ActivityLog.FileName, "12/21/2026 9:00 AM  ok   once");

        ActivityLog.Tidy(_folder, Today);

        Assert.Single(File.ReadAllLines(Log));
    }
}
