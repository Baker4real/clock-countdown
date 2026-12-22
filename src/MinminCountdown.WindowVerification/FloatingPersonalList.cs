using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

internal static partial class FloatingDuskScenario
{
    private static void VerifyPersonalList(FloatingWindow window, string folder, DateTimeOffset start,
        Action<DesktopWorkspaceChange> save, Action<DateTimeOffset> at)
    {
        var root = window.TaskWrap;
        var body = window.FloatingBodyScroller;
        string[] names = ["晚间渡轮", "海边音乐会", "灯光节开幕", "摄影展", "露营", "看日出",
            "沙滩排球", "环岛骑行", "看灯塔", "港口集市", "远行", LongTarget];
        // 极长目标从上一帧的主项变为末条。逆序添加，其余十一个目标的顺序均不能沿用写入顺序。
        var departure = start.AddHours(1).AddMinutes(28).AddSeconds(36);
        for (var i = 10; i >= 0; i--)
            save(new SaveCountdownChange($"personal-{i}", names[i], departure.AddDays(i == 10 ? 999 : i), []));
        window.SettleScrollContextForValidation();
        VerifyPersonalOrder(window, names);
        var rows = PersonalRows(window).Select(r => r.Root).ToArray();
        var initial = Bounds(rows[0], root);
        var initialStatus = Bounds(window.FloatingStatusLine, root);
        var position = new Point(window.Left, window.Top);
        var dpi = VisualTreeHelper.GetDpi(root);
        Require(Math.Abs(root.ActualWidth - 520) * dpi.DpiScaleX <= .501 &&
            Math.Abs(root.ActualHeight - 390) * dpi.DpiScaleY <= .501 &&
            window.DuskBay.IsVisible && window.DuskCloud.IsVisible && !window.DuskTram.IsVisible &&
            window.DuskFlowers.IsVisible && window.DuskStation.IsVisible && window.DuskPetals.IsVisible &&
            window.FloatingIncome.IsVisible && initialStatus.Top >= 335 && initialStatus.Bottom <= 366 &&
            body.ScrollableHeight > 0 && body.ComputedVerticalScrollBarVisibility == Visibility.Visible,
            $"十二条目标未切换到可滚动的紧凑布局 {root.RenderSize} {dpi.PixelsPerInchX} DPI，滚动范围 {body.ScrollableHeight}，" +
            $"轨道 {body.ComputedVerticalScrollBarVisibility}，底栏 {initialStatus}，海湾、列车 {window.DuskBay.IsVisible}/{window.DuskTram.IsVisible}");
        window.Activate();
        Keyboard.Focus(body);
        void CheckFocus() => Require(Keyboard.FocusedElement == body, "滚动或秒更新丢失实际键盘焦点");
        CheckFocus();
        var middle = body.ScrollableHeight / 2;
        var reached = new HashSet<int>();
        foreach (var (frame, target, expectedRow) in new[] { ("top", 0d, 1), ("middle", middle, 6), ("bottom", body.ScrollableHeight, 11) })
        {
            window.ScrollBodyForValidation(target);
            var state = window.ScrollContextStateForValidation();
            var viewport = state.PresenterBounds;
            var rail = state.ScrollBarBounds.Right - state.RailWidth;
            var visible = new List<TextBlock>();
            var indices = new List<int>();
            var status = Bounds(window.FloatingStatusLine, root);
            CaptureEvidence(root, folder, $"08-personal-{frame}");
            Require(Math.Abs(state.Offset - target) <= .5 && state.RailWidth >= 10 && !state.ScrollBarBounds.IsEmpty &&
                initial == Bounds(rows[0], root) && status == initialStatus && window.FloatingIncome.IsVisible &&
                new Point(window.Left, window.Top) == position,
                $"{frame} 滚动未到位、主项/底栏或窗口位移 {state.Offset}/{target} status={status}/{initialStatus}");
            var list = Rect.Intersect(viewport, new Rect(0, initial.Bottom, root.ActualWidth, status.Top - initial.Bottom));
            for (var i = 1; i < rows.Length; i++)
            {
                var row = rows[i];
                var card = (Border)row.Parent;
                if (VisualTreeHelper.GetClip(card)?.Bounds.IsEmpty == true)
                {
                    Require(!list.Contains(Bounds(card, root)), $"{frame} 完整可见的第 {i + 1} 项被隐藏");
                    continue;
                }
                var texts = VisualDescendants<TextBlock>(row).Where(t => t.IsVisible).ToArray();
                var bounds = texts.Select(text => text.TransformToAncestor(root).TransformBounds(
                    VisualTreeHelper.GetDrawing(text)?.Bounds ?? Rect.Empty)).ToArray();
                if (!bounds.Any(b => b.Bottom > list.Top && b.Top < list.Bottom)) continue;
                Require(bounds.All(b => !b.IsEmpty && list.Contains(b) && b.Right <= rail - 8),
                    $"{frame} 第 {i + 1} 项有残字或遮挡 {string.Join(" / ", bounds)}，视口 {viewport}，轨道 {rail}");
                indices.Add(i);
                reached.Add(i);
                visible.AddRange(texts.Where(t => t.Text != LongTarget));
            }
            Require(indices.Count >= 3 && indices.Contains(expectedRow) && indices[^1] - indices[0] + 1 == indices.Count,
                $"{frame} 没有显示 {names[expectedRow]} 或列表不连续 {string.Join(",", indices)}");
            if (frame == "bottom")
            {
                string Text(int index) => string.Join(" ", VisualDescendants<TextBlock>(Reading(rows[index])).Select(t => t.Text));
                Require(indices.Contains(10) && Text(10) == "999 天 01 时 28 分 36 秒" && Text(11) == "2000000 天 00 时 00 分 00 秒",
                    "末屏长天数次项未完整显示");
            }
            ValidationReport.MeasureClockContrast(root, visible.Append(window.FloatingIncome));
            var shown = string.Join(",", indices.Select(i => names[i]));
            File.AppendAllText(Path.Combine(folder, "personal-scroll.txt"),
                $"{frame} offset={state.Offset}/{state.Scrollable} visible={shown} viewport={viewport} rail={rail}{Environment.NewLine}");
            CheckFocus();
        }
        window.ScrollBodyForValidation(middle);
        var middleState = window.ScrollContextStateForValidation();
        var groups = rows.Select(Reading).ToArray();
        var values = groups.SelectMany(VisualDescendants<TextBlock>).ToArray();
        var before = values.Select(t => Bounds(t, root)).ToArray();
        var builds = window.FloatingRemainingBlocksBuildCountForValidation;
        var seconds = values.Where(t => t.Text == "36").ToArray();
        at(start.AddSeconds(1));
        window.SettleScrollContextForValidation();
        Require(window.FloatingLastRenderWasInPlaceForValidation && groups.SequenceEqual(rows.Select(Reading)) &&
            builds == window.FloatingRemainingBlocksBuildCountForValidation && seconds.Length == 11 && seconds.All(t => t.Text == "35") &&
            values.All(t => t.IsVisible && !t.HasAnimatedProperties) && before.SequenceEqual(values.Select(t => Bounds(t, root))) &&
            middleState.Offset == body.VerticalOffset && new Point(window.Left, window.Top) == position,
            "稳定秒刷新重建了读数、改变了位置或未直接切换秒位");
        CheckFocus();
        CaptureEvidence(root, folder, "08-personal-next");
        VerifyPersonalReading(window, "7 月 27 日 19:28", "0 天 01 小时 28 分钟 35 秒", "01 时 28 分 35 秒");
        window.ScrollBodyForValidation(body.ScrollableHeight);
        string BottomText(int index) => string.Join(" ", VisualDescendants<TextBlock>(Reading(rows[index])).Select(t => t.Text));
        Require(BottomText(10) == "999 天 01 时 28 分 35 秒" && BottomText(11) == "1999999 天 23 时 59 分 59 秒",
            "秒更新后末屏长天数次项未完整同步");
        for (var step = 1; step < 6; step++)
        {
            window.ScrollBodyForValidation(body.ScrollableHeight * step / 6);
            var status = Bounds(window.FloatingStatusLine, root);
            var viewport = window.ScrollContextStateForValidation().PresenterBounds;
            var list = Rect.Intersect(viewport, new Rect(0, initial.Bottom, root.ActualWidth, status.Top - initial.Bottom));
            Require(initial == Bounds(rows[0], root) && status == initialStatus && new Point(window.Left, window.Top) == position,
                $"步进滚动 {step}/6 引起主项、底栏或窗口位移");
            for (var i = 1; i < rows.Length; i++)
            {
                var card = (Border)rows[i].Parent;
                if (VisualTreeHelper.GetClip(card)?.Bounds.IsEmpty == true) continue;
                if (list.Contains(Bounds(card, root))) reached.Add(i);
            }
        }
        Require(reached.Count == rows.Length - 1,
            $"十二条个人紧凑页未能滚达全部次项，仅到达 {string.Join(",", reached.OrderBy(i => i))}");
        window.ScrollBodyForValidation(body.ScrollableHeight);
        try
        {
            Keyboard.Focus(window.FloatingNotesButton);
            ExpectFailure(folder, "personal-focus", "丢失实际键盘焦点", CheckFocus);
        }
        finally { Keyboard.Focus(body); }
        CheckFocus();
        VerifyPersonalContrast(window, folder, rows);
        CheckFocus();
    }

    private static void VerifyPersonalContrast(FloatingWindow window, string folder, FrameworkElement[] rows)
    {
        var colors = new ApplicationTheme.SystemContrastPalette(Colors.Black, Colors.White, Colors.Black,
            Colors.White, Colors.Yellow, Colors.Black, Colors.Silver);
        using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
        {
            contrast.ChangeColors(colors);
            window.SettleScrollContextForValidation();
            window.ScrollBodyForValidation(window.FloatingBodyScroller.ScrollableHeight);
            CaptureEvidence(window.TaskWrap, folder, "08-personal-contrast");
            var title = VisualDescendants<TextBlock>(rows[0]).Single(t => t.Text == "晚间渡轮");
            var reading = VisualDescendants<TextBlock>(Reading(rows[0])).ToArray();
            Require(!window.DuskCloud.IsVisible && reading.Append(title).All(t => t.Foreground.ToString() == "#FFFFFFFF") &&
                rows.Skip(1).All(row => VisualDescendants<Border>(row).Any(b => !b.IsHitTestVisible && b.IsVisible &&
                    b.BorderThickness == new Thickness(1) && b.CornerRadius == new CornerRadius(0) &&
                    b.Background?.ToString() == "#FF000000" && b.BorderBrush?.ToString() == "#FFFFFFFF")),
                "高对比度下主项文字或次项矢量边界未映射系统色");
            ValidationReport.MeasureClockContrast(window.TaskWrap, reading.Append(title));
        }
        window.SettleScrollContextForValidation();
        Require(window.DuskCloud.IsVisible && VisualDescendants<TextBlock>(Reading(rows[0])).Any(t => t.Foreground.ToString() == "#FFAD304B"),
            "关闭对比度后未恢复普通主项秒色和装饰");
    }
}
