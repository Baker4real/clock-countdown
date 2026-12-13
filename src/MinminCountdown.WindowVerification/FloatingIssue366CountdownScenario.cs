using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using WpfPath = System.Windows.Shapes.Path;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #366：从真实悬浮窗观察下班系统卡、主次导轨与金额显示/遮罩的稳定几何和隐私边界。
internal static class FloatingIssue366CountdownScenario
{
    private static readonly TimeSpan BeijingOffset = TimeSpan.FromHours(8);
    private static readonly DateTimeOffset WorkEndUtc =
        new DateTimeOffset(2030, 7, 15, 18, 0, 0, BeijingOffset).ToUniversalTime();
    private static readonly DateTimeOffset BeforeWorkEndUtc = WorkEndUtc.AddSeconds(-1);
    private static readonly DateTimeOffset FutureTargetUtc =
        new DateTimeOffset(2030, 7, 20, 12, 0, 0, BeijingOffset).ToUniversalTime();

    internal static (bool Passed, string Explanation) Run(string meaning)
    {
        var failures = new List<string>();
        try
        {
            DualWindowValidationFixture.Run<bool>(
                "issue-366-countdown-closure",
                fixture =>
                {
                    var workspace = fixture.Workspace;
                    Apply(workspace, new SavePreferencesChange(
                        "Second", 4910.04m, new TimeSpan(9, 0, 0), new TimeSpan(18, 0, 0)));
                    Apply(workspace, new SaveCountdownChange(
                        null, "收尾后的用户倒计时", FutureTargetUtc, Array.Empty<string>()));
                    fixture.WriteTemporaryFile("holiday-cache/2030.json", BuildWeekdayCalendarJson(2030));
                    var refresh = fixture.Calendar.RefreshAsync(WorkEndUtc, CancellationToken.None);
                    if (!WindowValidationInput.WaitUntil(
                            System.Windows.Threading.Dispatcher.CurrentDispatcher,
                            () => refresh.IsCompleted,
                            5000))
                    {
                        throw new InvalidOperationException("下班卡夹具日历未及时就绪。");
                    }
                    if (refresh.IsFaulted || refresh.IsCanceled)
                    {
                        throw new InvalidOperationException("下班卡夹具日历加载失败。");
                    }

                    fixture.ShowWindows();
                    var floating = fixture.Floating;
                    var rows = Named<StackPanel>(floating, "FloatingRows");
                    floating.UpdateTime(BeforeWorkEndUtc);
                    Settle(floating);
                    Check(failures, "距离下班秒位与次项导轨保留独立语义",
                        VisualDescendants<TextBlock>(rows.Children[0]).Any(text => text.Text == "01" &&
                            BrushMatches(text.Foreground, floating.FindResource("FloatingClockSecondsBrush") as Brush)) &&
                        VisualDescendants<System.Windows.Shapes.Path>(rows.Children[1]).Any(map => !map.IsHitTestVisible &&
                            BrushMatches(map.Stroke, floating.FindResource("PlatformIndigoBrush") as Brush) &&
                            !BrushMatches(map.Stroke, floating.FindResource("FloatingClockSecondsBrush") as Brush)));

                    floating.UpdateTime(WorkEndUtc);
                    Settle(floating);
                    Capture(floating, "workday-completion-day.png");
                    Check(failures, "系统卡与用户次项各一行且不计入用户记录",
                        rows.Children.Count == 2 && floating.FloatingCountdownCount == 1 &&
                        workspace.Snapshot.Settings.Countdowns.Count == 1);
                    if (rows.Children.Count < 2 || rows.Children[0] is not Border card ||
                        rows.Children[1] is not Border secondary)
                    {
                        return false;
                    }

                    VerifyCompletionCard(card, floating, failures);
                    VerifySecondaryRail(secondary, floating, failures);
                    VerifyIncomeStableWidthHoverAndPrivacy(card, floating, failures);

                    var savedBytes = File.ReadAllBytes(fixture.SettingsPath);
                    workspace.ApplyFilter(workspace.Snapshot.Filter with { UntaggedOnly = true });
                    floating.UpdateTime(WorkEndUtc);
                    Settle(floating);
                    Check(failures, "任意筛选激活时系统卡退出",
                        !VisualDescendants<TextBlock>(rows).Any(text => text.Text == "下班啦"));
                    workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
                    floating.UpdateTime(WorkEndUtc);
                    Settle(floating);
                    Check(failures, "系统卡出现、筛选往返与遮罩均不改持久化记录",
                        File.ReadAllBytes(fixture.SettingsPath).SequenceEqual(savedBytes) &&
                        workspace.Snapshot.Settings.Countdowns.Count == 1);

                    // 筛选会重建行，配色切换则应就地更新当前可见的导轨。
                    var dayRail = Named<System.Windows.Shapes.Rectangle>(floating, "FloatingSecondaryCountdownRail");
                    var dayColor = ApplicationTheme.DayColorFor("MutedBrush");
                    void CheckRail(string stage, Color color, double opacity)
                    {
                        var rail = Named<System.Windows.Shapes.Rectangle>(floating, "FloatingSecondaryCountdownRail");
                        Check(failures, $"{stage}次级导轨保持原节点且可见",
                            ReferenceEquals(rail, dayRail) && rail.IsVisible);
                        Check(failures, $"{stage}次级导轨颜色应为 {color}，实为 {rail.Fill}",
                            rail.Fill is SolidColorBrush fill && fill.Color == color);
                        Check(failures, $"{stage}次级导轨不透明度应为 {opacity}，实为 {rail.Opacity}",
                            rail.Opacity == opacity);
                    }

                    CheckRail("日间", dayColor, 0.55);
                    using (ApplicationTheme.OverrideHighContrastForValidation(true))
                    {
                        Settle(floating);
                        CheckRail("系统对比度下", SystemColors.WindowTextColor, 1);
                        var glow = VisualDescendants<Border>(rows).FirstOrDefault(item => item.Name == "FloatingWorkdayCompletionGlow");
                        var badge = VisualDescendants<Border>(rows).FirstOrDefault(item => item.Name == "FloatingWorkdayCompletionBadge");
                        Check(failures, "系统对比度隐藏微光与蜜桃徽章",
                            glow?.Visibility == Visibility.Collapsed && badge?.Visibility == Visibility.Collapsed);
                    }
                    Settle(floating);
                    CheckRail("关闭系统对比度后", dayColor, 0.55);
                    Check(failures, "关闭系统对比度后恢复微光与徽章",
                        VisualDescendants<Border>(rows).Any(item => item.Name == "FloatingWorkdayCompletionGlow" && item.IsVisible) &&
                        VisualDescendants<Border>(rows).Any(item => item.Name == "FloatingWorkdayCompletionBadge" && item.IsVisible));
                    workspace.ApplyFilter(workspace.Snapshot.Filter with { UntaggedOnly = true });
                    Apply(workspace, new SaveCountdownChange(null, "导轨对照", FutureTargetUtc.AddDays(1), []));
                    Settle(floating);
                    Check(failures, "普通主项突出玫红秒位，次项右对齐且装饰不命中", PrimaryAndSecondaryRailsAreDistinct(rows, floating));
                    return true;
                },
                store: new SettingsStore(clock: new FixedClock(WorkEndUtc)));
        }
        catch (Exception exception)
        {
            failures.Add($"#366 倒计时场景异常：{exception.Message}");
        }

        return failures.Count == 0
            ? (true, meaning)
            : (false, $"{meaning}；失败项：{string.Join("；", failures)}");
    }

    private static void VerifyCompletionCard(Border card, FloatingWindow floating, ICollection<string> failures)
    {
        var content = VisualDescendants<Grid>(card).FirstOrDefault(item => item.Name == "FloatingWorkdayCompletionContent");
        var title = VisualDescendants<TextBlock>(card).FirstOrDefault(item => item.Name == "FloatingWorkdayCompletionTitle");
        var badge = VisualDescendants<Border>(card).FirstOrDefault(item => item.Name == "FloatingWorkdayCompletionBadge");
        var badgeText = VisualDescendants<TextBlock>(card).FirstOrDefault(item => item.Text == "辛苦啦 ♡");
        var time = VisualDescendants<TextBlock>(card).FirstOrDefault(item => item.Name == "FloatingWorkdayCompletionTime");
        var spark = VisualDescendants<WpfPath>(card).FirstOrDefault(item => item.Name == "FloatingWorkdayCompletionSpark");
        var glow = VisualDescendants<Border>(card).FirstOrDefault(item => item.Name == "FloatingWorkdayCompletionGlow");
        Check(failures, "下班卡内容左右各 30 DIP，标题 24、徽章 15、固定下班时刻与休息副文案 13",
            content is not null && content.Margin.Left == 30 && content.Margin.Right == 30 &&
            title is not null && title.FontSize == 24 && title.FontWeight == FontWeights.SemiBold &&
            badgeText?.FontSize == 15 && time?.FontSize == 13 &&
            time.Text == "今天 18:00 已下班 · 好好休息一下吧");
        Check(failures, "蜜桃徽章在标题右侧同占首行高且不可命中/聚焦",
            badge is not null && badgeText is not null && title is not null &&
            badge.Parent is Grid titleRow && ReferenceEquals(title.Parent, titleRow) &&
            Grid.GetRow(titleRow) == 0 && Grid.GetColumn(title) == 0 && Grid.GetColumn(badge) == 1 &&
            badge.VerticalAlignment == VerticalAlignment.Stretch &&
            Math.Abs(badge.ActualHeight - titleRow.ActualHeight) <= 0.5 &&
            Bounds(badge, card).Left >= Bounds(title, card).Right + 7.5 &&
            !badge.IsHitTestVisible && !badge.Focusable && !badgeText.IsHitTestVisible);
        Check(failures, "下班时刻副文案沿左阅读轴对齐且三行内容结构保持完整",
            time?.Parent is Grid timeRow && Grid.GetRow(timeRow) == 1 &&
            time.HorizontalAlignment == HorizontalAlignment.Left && content?.RowDefinitions.Count == 3);
        Check(failures, "徽章包含真实 10x10 共享凹弧四芒星矢量而非旋转加号或字体图标",
            spark is not null && spark.ActualWidth == 10 && spark.ActualHeight == 10 &&
            ReferenceEquals(spark.Data, IconGeometries.Resolve(IconGeometries.Sparkle)) &&
            spark.Fill is not null && spark.Stroke is not null &&
            spark.RenderTransform == Transform.Identity && !spark.IsHitTestVisible);
        Check(failures, "标题、徽章与副文案均保留在角色安全区内",
            title is not null && badge is not null && time is not null &&
            Bounds(title, floating).Right <= 396.5 && Bounds(badge, floating).Right <= 396.5 &&
            Bounds(time, floating).Right <= 396.5);
        Check(failures, "微光使用指定暖金奶油渐变且不可命中",
            glow?.Background is LinearGradientBrush gradient &&
            gradient.GradientStops.Select(stop => stop.Color).SequenceEqual(
                new[] { ColorConverter.ConvertFromString("#FFFFFBF0"), ColorConverter.ConvertFromString("#FFFEF4DC") }.Cast<Color>()) &&
            !glow.IsHitTestVisible);
    }

    private static void VerifySecondaryRail(Border secondary, FloatingWindow floating, ICollection<string> failures)
    {
        var rail = VisualDescendants<System.Windows.Shapes.Rectangle>(secondary)
            .FirstOrDefault(item => item.Name == "FloatingSecondaryCountdownRail");
        var remaining = VisualDescendants<Grid>(secondary)
            .FirstOrDefault(item => Equals(item.Tag, FloatingWindow.RemainingBlocksTag));
        Check(failures, "次倒计时左轨为 2.5x20 DIP 圆角暖棕、55% 且卡内顶底 8 DIP",
            rail is not null && rail.Width == 2.5 && rail.Height == 20 &&
            rail.RadiusX == 1.25 && rail.RadiusY == 1.25 && rail.Opacity == 0.55 &&
            rail.Margin.Top == 8 && rail.Margin.Bottom == 8 && !rail.IsHitTestVisible &&
            BrushMatches(rail.Fill, floating.FindResource("FloatingDayMutedBrush") as Brush));
        Check(failures, "次项固定 194 DIP 剩余时间列不变",
            remaining is not null && remaining.Width == 194 && Math.Abs(remaining.ActualWidth - 194) <= 0.5);
    }

    private static void VerifyIncomeStableWidthHoverAndPrivacy(
        Border card,
        FloatingWindow floating,
        ICollection<string> failures)
    {
        var income = VisualDescendants<InteractiveStatusTextBlock>(card).Single();
        var normalBrush = floating.FindResource("FloatingDayMutedBrush") as Brush;
        var hoverBrush = floating.FindResource("FloatingDayTextBrush") as Brush;
        var family = income.FontFamily;
        var weight = income.FontWeight;
        var visibleText = income.Text;
        var visibleWidth = income.ActualWidth;
        var zero = Measure(income, "0");
        var prefix = Measure(income, "今日已赚 ¥");
        Check(failures, "金额使用半角 ¥、同字族字重并预留至少 3ch 数字槽",
            visibleText == "今日已赚 ¥213.48" && income.MinWidth + 0.01 >= prefix + 3 * zero &&
            income.Parent is FrameworkElement host && host.ActualWidth > income.ActualWidth);

        income.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
        {
            RoutedEvent = UIElement.MouseEnterEvent,
            Source = income
        });
        WindowValidationInput.Pump(floating.Dispatcher);
        Check(failures, "可点击金额指针 hover 加深为正文墨色",
            BrushMatches(income.Foreground, hoverBrush) && !BrushMatches(income.Foreground, normalBrush));
        income.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonDownEvent
        });
        income.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonUpEvent
        });
        Settle(floating);
        var maskedWidth = income.ActualWidth;
        var peer = UIElementAutomationPeer.CreatePeerForElement(income);
        Check(failures, "显示/遮罩切换同宽且只读半角 ¥，hover 与字族字重不漂移",
            income.Text == FloatingBottomStatus.HiddenEarningsText &&
            maskedWidth == visibleWidth && income.FontFamily == family && income.FontWeight == weight &&
            BrushMatches(income.Foreground, hoverBrush));
        Check(failures, "遮罩 Automation 名称不含真实金额",
            peer is not null && peer.GetName() == FloatingBottomStatus.HiddenEarningsText &&
            !peer.GetName().Contains("213.48", StringComparison.Ordinal));

        income.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
        {
            RoutedEvent = UIElement.MouseLeaveEvent,
            Source = income
        });
        WindowValidationInput.Pump(floating.Dispatcher);
        Check(failures, "指针离开后金额恢复常态正文色",
            BrushMatches(income.Foreground, normalBrush));
    }

    private static bool PrimaryAndSecondaryRailsAreDistinct(StackPanel rows, FloatingWindow floating)
    {
        if (rows.Children.Count < 2 || rows.Children[0] is not Border primary ||
            rows.Children[1] is not Border secondary)
        {
            return false;
        }
        var rose = (Brush)floating.FindResource("FloatingClockSecondsBrush");
        var ink = (Brush)floating.FindResource("FloatingClockInkBrush");
        var values = VisualDescendants<TextBlock>(primary).Where(text => text.Parent is Border).ToArray();
        var reading = VisualDescendants<Grid>(secondary).Single(grid => Equals(grid.Tag, FloatingWindow.RemainingBlocksTag));
        var decoration = VisualDescendants<System.Windows.Shapes.Path>(secondary).Single();
        return values.Length == 4 && values.All(text => text.FontSize == 46 && text.IsVisible) &&
            values.Take(3).All(t => BrushMatches(t.Foreground, ink)) && BrushMatches(values[^1].Foreground, rose) &&
            !BrushMatches(rose, ink) && !decoration.IsHitTestVisible && !decoration.Focusable &&
            BrushMatches(decoration.Stroke, floating.FindResource("PlatformIndigoBrush") as Brush) &&
            Math.Abs(Bounds(reading, secondary).Right - secondary.ActualWidth) < .5 &&
            VisualDescendants<TextBlock>(reading).All(t => t.IsVisible && t.FontSize < values[^1].FontSize && BrushMatches(t.Foreground, ink));
    }

    private static double Measure(TextBlock text, string value)
    {
        var formatted = new FormattedText(
            value,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch),
            text.FontSize,
            Brushes.Black,
            VisualTreeHelper.GetDpi(text).PixelsPerDip);
        return formatted.WidthIncludingTrailingWhitespace;
    }

    private static void Apply(DesktopWorkspace workspace, DesktopWorkspaceChange change)
    {
        var result = workspace.Apply(change);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(result.Error);
        }
    }

    private static T Named<T>(DependencyObject root, string name) where T : FrameworkElement =>
        VisualDescendants<T>(root).FirstOrDefault(item => item.Name == name)
        ?? throw new InvalidOperationException($"找不到 {name}。");

    private static Rect Bounds(FrameworkElement element, Visual relativeTo) =>
        element.TransformToVisual(relativeTo).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    private static bool BrushMatches(Brush? actual, Brush? expected) =>
        actual is SolidColorBrush left && expected is SolidColorBrush right && left.Color == right.Color;

    private static void Settle(FloatingWindow floating)
    {
        WindowValidationInput.Pump(floating.Dispatcher);
        floating.UpdateLayout();
        WindowValidationInput.Pump(floating.Dispatcher);
    }

    internal static string BuildWeekdayCalendarJson(int year)
    {
        var json = new StringBuilder("{\"year\":").Append(year).Append(",\"days\":[");
        var first = true;
        for (var date = new DateTime(year, 1, 1); date.Year == year; date = date.AddDays(1))
        {
            if (!first) json.Append(',');
            first = false;
            json.Append("{\"date\":\"").Append(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                .Append("\",\"is_workday\":")
                .Append(date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? "false" : "true")
                .Append('}');
        }
        return json.Append("]}").ToString();
    }

    private static void Capture(FloatingWindow floating, string fileName)
    {
        var sourceRoot = Environment.GetEnvironmentVariable("MINMIN_COUNTDOWN_VISUAL_SOURCE_ROOT");
        if (string.IsNullOrWhiteSpace(sourceRoot) || !Directory.Exists(sourceRoot) ||
            floating.Content is not FrameworkElement root)
        {
            return;
        }

        var directory = System.IO.Path.Combine(
            System.IO.Path.GetFullPath(sourceRoot),
            "logs",
            "ui-captures",
            $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfff}-issue366-countdown");
        Directory.CreateDirectory(directory);
        var dpi = VisualTreeHelper.GetDpi(root);
        var bitmap = new RenderTargetBitmap(
            Math.Max(1, (int)Math.Ceiling(root.ActualWidth * dpi.PixelsPerInchX / 96.0)),
            Math.Max(1, (int)Math.Ceiling(root.ActualHeight * dpi.PixelsPerInchY / 96.0)),
            dpi.PixelsPerInchX,
            dpi.PixelsPerInchY,
            PixelFormats.Pbgra32);
        bitmap.Render(root);
        bitmap.Freeze();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new FileStream(
            System.IO.Path.Combine(directory, fileName),
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None);
        encoder.Save(stream);
    }

    private static void Check(ICollection<string> failures, string description, bool passed)
    {
        if (!passed) failures.Add(description);
    }
}
