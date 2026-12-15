using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MinminCountdown.Core;

namespace MinminCountdown;

// #251/#365：悬浮列表继续排除首尾固定留白；实际遮罩、延迟、系统对比度和 sticky 豁免由共享控制器负责。
public sealed partial class FloatingWindow
{
    private ScrollContextHint? _scrollContextHintController;
    private ScrollContextHint? _quickAddScrollContextHintController;

    private void UpdateQuickAddScrollContextHint()
    {
        _quickAddScrollContextHintController ??= new ScrollContextHint(FloatingNotesCommandScroller, presenter =>
        {
            var fields = (FrameworkElement)FloatingNoteFields.Child;
            return ScrollContextHint.LayoutSpan(presenter, fields, fields);
        });
        _quickAddScrollContextHintController.Refresh();
    }

    private void UpdateScrollContextHint()
    {
        _scrollContextHintController ??= new ScrollContextHint(
            FloatingBodyScroller,
            ScrollContextContentSpan,
            StickyDateStampViewportRect);
        _scrollContextHintController.Refresh();
    }

    // 内容的纵向范围（呈现器坐标）：第一项有意义内容的上沿到最后一项的下沿。列表首尾的固定留白（行区上边距、
    // 便签末尾的 FrameworkElement 内边距、底部状态下方的外边距）不算内容。按布局位置计算，不含完成补位的过渡变换。
    private (double Top, double Bottom)? ScrollContextContentSpan(Visual presenter)
    {
        FrameworkElement? first = null;
        FrameworkElement? last = null;
        void Consider(FrameworkElement element)
        {
            if (!element.IsVisible || element.ActualHeight <= 0)
            {
                return;
            }

            first ??= element;
            last = element;
        }

        if (_compact)
        {
            return ScrollContextHint.RowSpan(presenter, FloatingRows);
        }

        Consider(SettingsRecoveryCompletedStatus);
        foreach (var row in FloatingRows.Children.OfType<FrameworkElement>())
        {
            if (row.GetType() != typeof(FrameworkElement))
            {
                Consider(row);
            }
        }

        if (ReferenceEquals(FloatingStatusLine.Parent, FloatingBodyContentStack))
        {
            if (!string.IsNullOrEmpty(FloatingIncome.Text))
            {
                Consider(FloatingIncome);
            }
            else if (!string.IsNullOrEmpty(FloatingEncouragement.Text))
            {
                Consider(FloatingEncouragement);
            }
        }

        return ScrollContextHint.LayoutSpan(presenter, first, last);
    }

    private Rect? StickyDateStampViewportRect(Visual presenter)
    {
        if (_workspace != WorkspaceKind.Notes)
        {
            return null;
        }

        return _noteDateStampStickyEntries
            .Where(entry => entry.Translate.Y > 0.5 && entry.StampBorder.IsVisible)
            .Select(entry => entry.StampBorder.TransformToVisual(presenter).TransformBounds(
                new Rect(new Point(0, 0), entry.StampBorder.RenderSize)))
            .Where(rect => rect.Top < 18 && rect.Bottom > 0)
            .OrderBy(rect => rect.Top)
            .Cast<Rect?>()
            .FirstOrDefault();
    }
}
