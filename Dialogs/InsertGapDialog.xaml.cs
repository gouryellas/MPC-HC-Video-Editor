using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using MpcHcVideoEditor.Models;

namespace MpcHcVideoEditor.Dialogs;

/// <summary>Asks which gap a bookmark is to be inserted into.</summary>
public partial class InsertGapDialog : Window
{
    public InsertGap? Gap { get; private set; }

    public InsertGapDialog(IReadOnlyList<InsertGap> gaps)
    {
        InitializeComponent();

        foreach (var gap in gaps)
        {
            var name = char.ToUpper(gap.Where[0]) + gap.Where[1..];
            var button = new Button { Content = gap.Fits ? name : name + " (too short)" };

            // Unclickable rather than disabled, so it keeps its colour.
            if (!gap.Fits)
            {
                button.IsHitTestVisible = false;
                button.Focusable = false;
            }
            else
            {
                button.Click += (_, _) =>
                {
                    Gap = gap;
                    DialogResult = true;
                };
            }

            GapList.Children.Add(button);
        }

        Loaded += (_, _) => Activate();
    }
}
