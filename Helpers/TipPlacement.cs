using System.Windows;
using System.Windows.Controls.Primitives;

namespace MpcHcVideoEditor.Helpers;

/// <summary>
/// Where a footnote mark's tooltip opens.
/// </summary>
/// <remarks>
/// Above and to the right of the mark, rather than the default below-left.
/// The mark is a few pixels across and the pointer is sitting on it, so a
/// panel opening downward lands under the hand that went looking for it and
/// covers the entries below — which in a menu are the next things being read.
///
/// Measured from the mark rather than from the cursor: a mark is small enough
/// that the two are the same place, and the mark does not move while the
/// panel is up.
/// </remarks>
public static class TipPlacement
{
    /// <summary>Bottom-left of the panel at the top-right corner of the mark.</summary>
    public static CustomPopupPlacementCallback AboveRight { get; } =
        (popupSize, targetSize, _) => new[]
        {
            new CustomPopupPlacement(
                new Point(targetSize.Width + 2, -popupSize.Height - 2),
                PopupPrimaryAxis.Horizontal)
        };
}
