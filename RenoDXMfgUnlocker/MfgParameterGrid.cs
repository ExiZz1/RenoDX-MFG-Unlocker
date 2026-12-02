using System.Windows;
using System.Windows.Controls;

namespace RenoDXMfgUnlocker;

/// <summary>Keep the editor beside the saved value when the description needs its own line.</summary>
internal sealed class MfgParameterGrid : Grid
{
    protected override Size MeasureOverride(Size constraint)
    {
        if (Children.Count == 4)
        {
            var narrow = constraint.Width < 470 * TextBlock.GetFontSize(this) / 13;
            var description = Children[0];
            var saved = Children[1];
            var editor = Children[2];
            var details = Children[3];
            if ((GetColumnSpan(description) == 3) != narrow)
            {
                SetColumnSpan(description, narrow ? 3 : 1);
                SetRow(saved, narrow ? 1 : 0);
                SetColumn(saved, narrow ? 0 : 1);
                SetRow(editor, narrow ? 1 : 0);
                SetColumn(editor, narrow ? 1 : 2);
                SetColumnSpan(editor, narrow ? 2 : 1);
                SetRow(details, narrow ? 2 : 1);
            }
        }
        return base.MeasureOverride(constraint);
    }
}

