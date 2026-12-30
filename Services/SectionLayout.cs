namespace MpcHcVideoEditor.Services;

/// <summary>The saved order of the window's full-width sections.</summary>
public static class SectionLayout
{
    public const string Default = "Toolbar, Seekbar, TaskList, StatusBar, Console";

    /// <summary>
    /// The five names in the order given. Unknown and repeated names are
    /// dropped, and any missing one goes to the end.
    /// </summary>
    public static string[] Parse(string? order)
    {
        var all = Default.Split(", ");
        return (order ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(n => all.FirstOrDefault(a => a.Equals(n, StringComparison.OrdinalIgnoreCase)))
            .OfType<string>()
            .Concat(all)
            .Distinct()
            .ToArray();
    }
}
