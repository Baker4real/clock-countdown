using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

internal static class FloatingDuskScenario
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2030, 7, 17, 16, 31, 24, TimeSpan.FromHours(8)).ToUniversalTime();

    internal static (bool Passed, string Explanation) Run() => DualWindowValidationFixture.Run(
        "floating-dusk", Exercise, store: new SettingsStore(clock: new FixedClock(Now)));

    private static (bool, string) Exercise(DualWindowValidationFixture fixture)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        Apply(fixture.Workspace, new SavePreferencesChange("Second", 4910.04m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), dispatcher);
        Apply(fixture.Workspace, new SaveCountdownChange(null, "周末去看海", Now.AddDays(1).AddHours(16).AddMinutes(28).AddSeconds(36), []), dispatcher);
        fixture.WriteTemporaryFile("holiday-cache/2030.json", FloatingIssue366CountdownScenario.BuildWeekdayCalendarJson(2030));
        var refresh = fixture.Calendar.RefreshAsync(Now, CancellationToken.None);
        Require(WindowValidationInput.WaitUntil(dispatcher, () => refresh.IsCompletedSuccessfully, 5000), "夏季日历未加载");
        fixture.ShowWindows();
        var window = fixture.Floating;
        var root = (FrameworkElement)window.Content;
        var rows = window.FloatingRows;
        var folder = Path.Combine(Environment.CurrentDirectory, "logs", "ui-captures", $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfff}-issue382");
        window.UpdateTime(Now);
        window.UpdateLayout();
        WindowValidationInput.RaiseKey(window.FloatingIncome, System.Windows.Input.Key.Space);
        window.UpdateLayout();
        Require(window.IncomeText == "今日已赚 ¥••••", "原生收入隐私操作未生效");
        VerifySelection(window, Capture(root, folder, "01-workday"), false);
        Require(root.RenderSize == new Size(520, 390) && rows.Children.Count == 2 &&
            window.FloatingCountdownsButton.IsChecked == true && window.FloatingNotesButton.IsChecked == false, "工作日首帧、选中或尺寸错误");
        var first = rows.Children[0];
        var texts = VisualDescendants<TextBlock>(first).Where(t => t.IsVisible).ToArray();
        var numbers = texts.Where(t => t.FontSize == 62).ToArray();
        Require(numbers.Select(t => t.Text).SequenceEqual(new[] { "01", "28", "36" }) &&
            texts.Any(t => t.Text.Contains("距离下班")) && texts.Any(t => t.Text.Contains("18:00")) &&
            texts.Where(t => t.Text is "时" or "分" or "秒").Select(t => t.Text).SequenceEqual(new[] { "时", "分", "秒" }),
            "工作日应有 62 DIP 原生时分秒与截止，实际 " + string.Join(",", texts.Select(t => $"{t.Text}@{t.FontSize}")));
        Require(numbers.All(t => t.Typography.NumeralAlignment == FontNumeralAlignment.Tabular) &&
            numbers.Select(t => t.Foreground.ToString()).SequenceEqual(new[] { "#FF313456", "#FF313456", "#FFAD304B" }), "读数字体或前景色错误");
        var before = numbers.Select(t => Bounds(t, root)).ToArray();
        window.UpdateTime(Now.AddSeconds(1));
        window.UpdateLayout();
        Require(rows.Children[0] == first && numbers[2].Text == "35" && numbers.All(t => t.IsVisible && !t.HasAnimatedProperties) &&
            numbers.Select(t => Bounds(t, root)).SequenceEqual(before) &&
            VisualDescendants<FrameworkElement>(first).Any(e => AutomationProperties.GetName(e).Contains("35 秒")), "秒位未原位切换或朗读仍为旧值");
        window.UpdateTime(Now);
        window.UpdateLayout();
        var layers = VisualDescendants<Image>(root).Where(i => i.IsVisible).ToArray();
        Require(layers.Length == 6 && layers.All(i => i.Source is BitmapSource pixels && pixels.IsFrozen &&
            System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(i) is null &&
            !i.IsHitTestVisible && !i.Focusable && pixels.PixelWidth == (int)Math.Ceiling(i.ActualWidth * VisualTreeHelper.GetDpi(root).DpiScaleX)),
            "缺少可独立解码的海湾、列车或三只玩偶，或装饰层截获输入");
        var samples = ValidationReport.MeasureClockContrast(root, texts.Append(window.FloatingTitle));
        File.WriteAllLines(Path.Combine(folder, "contrast.txt"), samples.Select(s => $"{s.Text} {s.Ink} {s.Background} {s.Ratio:F4} {s.Count}"));
        var position = new Point(window.Left, window.Top);
        window.Activate();
        window.FloatingIncome.Focus();
        KeyboardFocusPolicy.ShowForKeyboardInput(window.FloatingIncome);
        using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
        {
            contrast.ChangeColors(new ApplicationTheme.SystemContrastPalette(Colors.Black, Colors.White, Colors.Black,
                Colors.White, Colors.Yellow, Colors.Black, Colors.Silver));
            window.UpdateLayout();
            VerifySelection(window, Capture(root, folder, "34-contrast"), true);
            Require(!layers.Any(i => i.IsVisible) && numbers.All(t => t.Foreground.ToString() == "#FFFFFFFF" && t.FontSize == 40) &&
                window.FloatingIncomeFocusRing.ActualWidth <= 170 &&
                Bounds((FrameworkElement)rows.Children[1], root).Top <= 218 && window.FloatingCountdownsButton.IsChecked == true,
                "对比度首帧未收回装饰或颜色未映射");
            Require(window.FloatingCountdownsButton.Foreground.ToString() == "#FF000000" &&
                window.CoastIndicator.IsVisible && window.CoastIndicator.Background.ToString() == "#FFFFFF00", "对比度首帧选中页未即时切换");
        }
        window.UpdateLayout();
        Capture(root, folder, "34-restored");
        Require(new Point(window.Left, window.Top) == position && layers.All(i => i.IsVisible) &&
            numbers.Select(t => Bounds(t, root)).SequenceEqual(before), "关闭对比度未原位恢复");
        Require(VisualDescendants<TextBlock>(rows.Children[1]).Single(t => t.Text == "周末去看海").FontSize == 16 &&
            VisualDescendants<TextBlock>(rows.Children[1]).All(t => t.Foreground.ToString() == "#FF313456"), "下一目标应沿用工作日暮蓝层级");
        Require(VisualDescendants<Border>(window.FloatingHeaderSurface).Any(b => b.Background is LinearGradientBrush gradient &&
            gradient.GradientStops[0].Color.ToString() == "#FF585383" && gradient.GradientStops[1].Color.ToString() == "#FF403969"),
            "首帧选中页缺珐琅面");
        VerifyInput(window, folder);
        VerifyList(fixture, folder);
        return DualWindowValidationFixture.Run("floating-dusk-missing", missing =>
        {
            Apply(missing.Workspace, new SavePreferencesChange("Second", 4910.04m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), dispatcher);
            missing.WriteTemporaryFile("holiday-cache/2030.json", FloatingIssue366CountdownScenario.BuildWeekdayCalendarJson(2030));
            var refreshCalendar = missing.Calendar.RefreshAsync(Now, CancellationToken.None);
            Require(WindowValidationInput.WaitUntil(dispatcher, () => refreshCalendar.IsCompletedSuccessfully, 5000), "缺图日历未加载");
            missing.ShowWindows(assetRoot: missing.RootPath);
            var fallback = missing.Floating;
            fallback.UpdateTime(Now);
            fallback.UpdateLayout();
            Capture(fallback.TaskWrap, folder, "missing");
            Require(fallback.FloatingThemeBackdrop.Background is SolidColorBrush { Color.A: 255 } &&
                !VisualDescendants<Image>(fallback).Any(i => i.IsVisible) &&
                VisualDescendants<TextBlock>(fallback.FloatingRows).Any(t => t.Text == "36" && t.IsVisible && t.FontSize == 62), "缺图底色或读数不可用");
            var warnings = File.ReadAllLines(missing.Logger.Path).Where(line => line.Contains("FloatingCoastAssetMissing-")).ToArray();
            Require(new[] { "bay", "tram", "cinnamoroll", "mymelody", "kuromi", "petals" }.All(part =>
                warnings.Any(line => line.Contains($"FloatingCoastAssetMissing-{part}"))), "缺图未逐层记录");
            File.WriteAllLines(Path.Combine(folder, "missing.txt"), warnings);
            var drag = fallback.DragProbe.Capture();
            try
            {
                fallback.FloatingDragHandle.RaiseEvent(WindowScenarioAccess.CreateMouseLeftButtonDownGesture());
                Require(fallback.DragProbe.Capture().NativeWindowDragRequestCount == drag.NativeWindowDragRequestCount + 1, "缺图窗口无法发起拖动");
            }
            finally { fallback.DragProbe.Restore(drag, -20000, -20000); }
            var tray = false;
            fallback.MinimizeToTrayRequested += (_, _) => tray = true;
            fallback.MinimizeToTrayButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Require(tray, "缺图时托盘不可用");
            return (true, "工作日暮色");
        }, store: new SettingsStore(clock: new FixedClock(Now)));
    }

    private static void VerifyList(DualWindowValidationFixture fixture, string folder)
    {
        var window = fixture.Floating;
        Apply(fixture.Workspace, new SaveCountdownChange(null, "插画展闭幕", Now.AddDays(9).AddHours(1).AddMinutes(28).AddSeconds(36), []), window.Dispatcher);
        using var contrast = ApplicationTheme.OverrideHighContrastForValidation(true);
        contrast.ChangeColors(new ApplicationTheme.SystemContrastPalette(Colors.Black, Colors.White, Colors.Black,
            Colors.White, Colors.Yellow, Colors.Black, Colors.Silver));
        window.Activate();
        window.FloatingIncome.Focus();
        KeyboardFocusPolicy.ShowForKeyboardInput(window.FloatingIncome);
        WindowValidationInput.Pump(window.Dispatcher);
        window.UpdateLayout();
        Capture(window.TaskWrap, folder, "34-list-focus");
        Require(window.FloatingIncome.IsKeyboardFocused && window.FloatingIncomeFocusRing.BorderBrush.ToString() == "#FFFFFF00" &&
            window.FloatingRows.Children.Count == 3 && window.FloatingBodyScroller.ScrollableHeight == 0 &&
            new[] { "周末去看海", "插画展闭幕" }.All(label => VisualDescendants<TextBlock>(window.FloatingRows).Any(t =>
                t.Text == label && t.IsVisible && t.Foreground.ToString() == "#FFFFFFFF")), "系统对比度未展示完整列表或键盘焦点");
    }

    private static void VerifyInput(FloatingWindow window, string folder)
    {
        var root = window.TaskWrap;
        var tab = window.FloatingCountdownsButton;
        var notes = window.FloatingNotesButton;
        foreach (var command in new Control[] { tab, notes, window.MinimizeToTrayButton, window.OpenManagerButton, window.CloseFloatingButton })
        {
            var center = command.TranslatePoint(new Point(command.ActualWidth / 2, command.ActualHeight / 2), root);
            Require(root.InputHitTest(center) is DependencyObject hit && WindowScenarioAccess.IsVisualDescendantOf(hit, command),
                $"{command.Name} 命中区被遮挡");
        }
        var button = window.OpenManagerButton;
        var hitBounds = Bounds(button, root);
        var host = (FrameworkElement)button.Template.FindName("InteractionSurface", button);
        var surface = (Border)button.Template.FindName("Surface", button);
        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
        {
            try
            {
                MotionBehavior.SetInputForValidation(host, true, false);
                WindowValidationInput.Pump(window.Dispatcher);
                Capture(root, folder, "hover");
                Require(surface.Background.ToString() == "#FFEEEAF9", $"管理悬停缺薄雾紫底 {surface.Background}");
                MotionBehavior.SetInputForValidation(host, true, true);
                WindowValidationInput.Pump(window.Dispatcher);
                Capture(root, folder, "pressed");
                Require(Math.Abs(surface.RenderTransform.Value.M11 - 0.97) < .001 && Bounds(button, root) == hitBounds, "按压改变了命中区或缩放未到位");
            }
            finally { MotionBehavior.ClearInputForValidation(host); }
        }
        window.Activate();
        tab.Focus();
        KeyboardFocusPolicy.ShowForKeyboardInput(tab);
        WindowValidationInput.Pump(window.Dispatcher);
        Capture(root, folder, "focus");
        Require(tab.IsKeyboardFocused && KeyboardFocusPolicy.KeyboardFocusDrawnOnce(tab) &&
            tab.Template.FindName("FocusRing", tab) is Border { BorderThickness.Left: 2 } ring &&
            ring.BorderBrush.ToString() == "#FFFFE2A4", "选中页焦点环未采用单层霞金");
        window.ShowWorkspaceFromPointer(WorkspaceKind.Notes);
        WindowValidationInput.Pump(window.Dispatcher);
        window.UpdateLayout();
        Capture(root, folder, "pointer");
        if (ApplicationTheme.ClientAreaAnimationEnabled)
        {
            Require(((Duration)window.FindResource("MotionIndicatorDuration")).TimeSpan.TotalMilliseconds == 160 &&
                ((Duration)window.FindResource("MotionWorkspaceEnterDuration")).TimeSpan.TotalMilliseconds == 110 &&
                window.CoastIndicator.RenderTransform.HasAnimatedProperties && window.FloatingBodyScroller.HasAnimatedProperties,
                "指针切页未同时驱动指示器与内容");
        }
        Require(WindowValidationInput.WaitUntil(window.Dispatcher, () => !window.CoastIndicator.RenderTransform.HasAnimatedProperties &&
            window.FloatingBodyScroller.Opacity == 1, 1000), "切页未收敛到便签");
        var selected = window.CoastIndicator.TransformToVisual(notes).TransformBounds(new Rect(window.CoastIndicator.RenderSize));
        Require(notes.IsChecked == true && tab.IsChecked == false && window.FloatingNotesCommandArea.IsVisible &&
            selected.Contains(new Point(notes.ActualWidth / 2, notes.ActualHeight / 2)) &&
            VisualDescendants<TextBlock>(window.FloatingRows).Any(t => t.IsVisible && t.Text == "还没有待办便签。"),
            "指针切页终态与正文不一致");
        WindowValidationInput.RaiseKey(tab, System.Windows.Input.Key.Space);
        window.UpdateLayout();
        VerifySelection(window, Capture(root, folder, "keyboard"), false);
        Require(tab.IsChecked == true && notes.IsChecked != true && !window.CoastIndicator.RenderTransform.HasAnimatedProperties &&
            window.FloatingBodyScroller.Opacity == 1, "键盘切回未立即就位");
    }

    private static void VerifySelection(FloatingWindow window, RenderTargetBitmap bitmap, bool contrast)
    {
        var selected = window.FloatingCountdownsButton;
        var pill = Bounds(window.CoastIndicator, window.TaskWrap);
        var tab = Bounds(selected, window.TaskWrap);
        Require(pill.Height >= 30 && Math.Abs(pill.Left + pill.Width / 2 - tab.Left - tab.Width / 2) <= 1 &&
            pill.Width >= tab.Width - 5, $"指示未对齐选中页 {pill} 与 {tab}");
        var pixel = new byte[4];
        bitmap.CopyPixels(new Int32Rect((int)pill.Left + 9, (int)(pill.Top + pill.Height / 2), 1, 1), pixel, 4, 0);
        var color = Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
        Require(color.A == 255 && (contrast ? color == Colors.Yellow : color.B > color.R && color.R < 100) &&
            ApplicationTheme.MeetsContrast(color, ((SolidColorBrush)selected.Foreground).Color, 5.1), $"选中底未显色或反差不足 {color}");
    }

    private static RenderTargetBitmap Capture(FrameworkElement root, string folder, string name)
    {
        var bitmap = new RenderTargetBitmap(520, 390, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        bitmap.Freeze();
        Directory.CreateDirectory(folder);
        using var file = new FileStream(Path.Combine(folder, name + ".png"), FileMode.CreateNew, FileAccess.Write);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(file);
        return bitmap;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
