namespace MpcHcVideoEditor.Services;

/// <summary>The saved order of the window's sections, top to bottom.</summary>
public static class SectionLayout
{
    public const string Default = "Toolbar, Seekbar, Panels, TaskList, StatusBar, Console";

    /// <summary>
    /// The six names in the order given. Unknown and repeated names are
    /// dropped, and any missing one goes to the end, except the panels, which
    /// go third: orders saved before they were listed had them there.
    /// </summary>
    public static string[] Parse(string? order)
    {
        var all = Default.Split(", ");
        var names = (order ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(n => all.FirstOrDefault(a => a.Equals(n, StringComparison.OrdinalIgnoreCase)))
            .OfType<string>()
            .Distinct()
            .ToList();

        if (!names.Contains("Panels")) names.Insert(Math.Min(2, names.Count), "Panels");
        return names.Concat(all).Distinct().ToArray();
    }
}
