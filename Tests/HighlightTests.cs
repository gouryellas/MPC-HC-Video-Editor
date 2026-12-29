using System.IO;
using MpcHcVideoEditor.Models;
using MpcHcVideoEditor.Services;
using Xunit;

namespace MpcHcVideoEditor.Tests;

public class HighlightTests
{
    [Fact]
    public void Highlight_survives_the_bookmark_file_and_older_rows_load_without_it()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var path = Path.Combine(folder, "clip.csv");
        try
        {
            var service = new BookmarkService();
            service.SaveToCsv(path, new[]
            {
                new Bookmark { StartSeconds = 1, EndSeconds = 5, IsHighlighted = true },
                new Bookmark { StartSeconds = 8, EndSeconds = 9 }
            });

            var loaded = service.LoadFromCsv(path);
            Assert.True(loaded[0].IsHighlighted);
            Assert.False(loaded[1].IsHighlighted);

            File.WriteAllText(path, "1,5,,1,0,None,0,0,0,0,0,1,1\n");
            Assert.False(service.LoadFromCsv(path)[0].IsHighlighted);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Undo_snapshot_keeps_the_highlight()
    {
        var bookmark = new Bookmark { StartSeconds = 1, EndSeconds = 5, IsHighlighted = true };

        Assert.True(BookmarkState.From(bookmark).ToBookmark(1).ShowsHighlight);
    }
}
