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
    internal const string FactName = "FloatingWorkdayCompletionCeremonySecondaryRailsAndStableEarnings";
    internal const string FactMeaning =
        "下班系统卡使用指定暖金微光与柔边、30 DIP 内容边距与 24/15/13 排版，标题右侧蜜桃满行高徽章含 10x10 共享凹弧四芒星矢量，下班时刻与休息副文案沿左阅读轴对齐；" +
        "主次导轨分色，次项 2.5x20/55%/顶底 8 DIP 且剩余列保持 194；今日已赚显示与遮罩同为半角 ¥、同字族字重、" +
        "至少 3ch 数字槽加空白区且切换同宽，真实 hover 加深；系统卡不持久化、筛选退出且高对比隐藏装饰（#366）";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Single(FactName, FactMeaning, () => Run(FactMeaning), weightMs: 4000)
    ];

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
                    var coastMap = VisualDescendants<WpfPath>(secondary).Single();
                    var separator = VisualDescendants<Border>(secondary).Single(b => b.Height == 1);
                    var duration = VisualDescendants<Grid>(secondary).Single(g => Equals(g.Tag, FloatingWindow.RemainingBlocksTag));
                    Check(failures, $"收尾次项用独立靛蓝地图矢量、单行定宽余量与细分线。图标 {coastMap.RenderSize}/{coastMap.Stroke} 细线 {separator.RenderSize}/{separator.Background} 余量 {duration.Width}/{duration.ActualWidth}",
                        coastMap.IsVisible && coastMap.Data is not null && coastMap.ActualWidth == 20 && coastMap.ActualHeight == 19 &&
                        !coastMap.IsHitTestVisible && !coastMap.Focusable && coastMap.StrokeThickness == 1.4 &&
                        BrushMatches(coastMap.Stroke, floating.FindResource("PlatformIndigoBrush") as Brush) &&
                        separator.IsVisible && !separator.IsHitTestVisible && separator.ActualHeight == 1 &&
                        BrushMatches(separator.Background, floating.FindResource("FloatingCoastRuleBrush") as Brush) &&
                        duration.Width == 194 && Math.Abs(duration.ActualWidth - 194) <= .5);
                    VerifyIncomeStableWidthHoverAndPrivacy(card, floating, failures);
                    using (ApplicationTheme.OverrideHighContrastForValidation(true))
                    {
                        Settle(floating);
                        Check(failures, "系统对比度收回海岸、次项地图与分隔线并保留原行及可读文字",
                            !floating.DuskBay.IsVisible && !floating.DuskTram.IsVisible && !coastMap.IsVisible && !separator.IsVisible &&
                            card.IsVisible && secondary.IsVisible && card.ActualHeight == 145 &&
                            VisualDescendants<TextBlock>(card).All(t => t.IsVisible && t.Foreground is SolidColorBrush ink && ink.Color == SystemColors.WindowTextColor));
                    }
                    Settle(floating);
                    Check(failures, "关闭系统对比度后原位恢复海湾、列车、次项装饰及字号",
                        floating.DuskBay.IsVisible && floating.DuskTram.IsVisible && coastMap.IsVisible && separator.IsVisible &&
                        card.IsVisible && secondary.IsVisible && card.ActualHeight == 193);
                    VerifyCompletionCard(card, floating, failures);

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

                    workspace.ApplyFilter(workspace.Snapshot.Filter with { UntaggedOnly = true });
                    Apply(workspace, new SaveCountdownChange(null, "导轨对照", FutureTargetUtc.AddDays(1), []));
                    Settle(floating);
                    Check(failures, "普通主项突出玫红秒位，次项右对齐且装饰不命中", PrimaryAndSecondaryRailsAreDistinct(rows, floating));
                    var personalPrimary = (Border)rows.Children[0];
                    var personalSecondary = (Border)rows.Children[1];
                    var personalMap = VisualDescendants<WpfPath>(personalSecondary).Single();
                    var personalDuration = VisualDescendants<Grid>(personalSecondary).Single(g => Equals(g.Tag, FloatingWindow.RemainingBlocksTag));
                    Check(failures, "普通次项保留固定 194 DIP 余量列",
                        personalDuration.Width == 194 && Math.Abs(personalDuration.ActualWidth - 194) <= .5);
                    using (ApplicationTheme.OverrideHighContrastForValidation(true))
                    {
                        Settle(floating);
                        Check(failures, "系统对比度下普通主次保持原行并映射系统文字色、隐藏次项地图",
                            ReferenceEquals(rows.Children[0], personalPrimary) && ReferenceEquals(rows.Children[1], personalSecondary) &&
                            !floating.DuskBay.IsVisible && !personalMap.IsVisible && personalPrimary.IsVisible && personalSecondary.IsVisible &&
                            VisualDescendants<TextBlock>(personalPrimary).All(t => t.IsVisible && t.Foreground is SolidColorBrush ink && ink.Color == SystemColors.WindowTextColor) &&
                            VisualDescendants<TextBlock>(personalSecondary).All(t => t.IsVisible && t.Foreground is SolidColorBrush ink && ink.Color == SystemColors.WindowTextColor));
                    }
                    Settle(floating);
                    Check(failures, "关闭系统对比度后原位恢复普通主次装饰与语义",
                        ReferenceEquals(rows.Children[0], personalPrimary) && ReferenceEquals(rows.Children[1], personalSecondary) &&
                        floating.DuskBay.IsVisible && personalMap.IsVisible && PrimaryAndSecondaryRailsAreDistinct(rows, floating));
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
        var time = VisualDescendants<TextBlock>(card).FirstOrDefault(item => item.Name == "FloatingWorkdayCompletionTime");
        var amount = VisualDescendants<InteractiveStatusTextBlock>(card).Single();
        Check(failures, "收尾三行时刻、标题与金额使用 16/41/15 DIP 层级且无装饰色块",
            content?.RowDefinitions.Count == 3 && card.ActualHeight == 193 &&
            title is { Text: "下班啦", FontSize: 41, IsHitTestVisible: false, Focusable: false } && title.FontWeight == FontWeights.SemiBold &&
            time is { Text: "18:00 · 小屋站到了", FontSize: 16, IsHitTestVisible: false, Focusable: false } &&
            time.Typography.NumeralAlignment == FontNumeralAlignment.Tabular && amount.FontSize == 15 &&
            VisualDescendants<Border>(card).All(b => b.Background is null || b.Background == Brushes.Transparent));
        var labels = VisualDescendants<TextBlock>(card).Where(t => t.IsVisible).ToArray();
        var bounds = labels.Select(t => Bounds(t, floating.TaskWrap)).ToArray();
        Check(failures, "三行信息沿窗口中线依次显示，无重叠，远离角色与前景 " + string.Join(" / ", bounds),
            bounds.Length == 3 && bounds.All(b => b.Right <= 396.5 && b.Top >= 104 && b.Bottom <= 200 &&
                Math.Abs(b.Left + b.Width / 2 - 260) < 1) &&
            bounds[0].Bottom <= bounds[1].Top && bounds[1].Bottom <= bounds[2].Top);
        Check(failures, "收尾前景与实拍底色对比度合格，底栏只留一句离站文案",
            floating.FloatingEncouragement is { IsVisible: true, IsHitTestVisible: false, Text: "辛苦啦，今晚好好休息。" } &&
            !floating.CoastSignature.IsVisible && !floating.FloatingIncome.IsVisible &&
            ValidationReport.MeasureClockContrast(floating.TaskWrap, labels.Append(floating.FloatingEncouragement)).Count == 4);
    }

    private static void VerifyIncomeStableWidthHoverAndPrivacy(
        Border card,
        FloatingWindow floating,
        ICollection<string> failures)
    {
        var income = VisualDescendants<InteractiveStatusTextBlock>(card).Single();
        var normalBrush = floating.FindResource("PlatformIndigoBrush") as Brush;
        var hoverBrush = floating.FindResource("FloatingClockInkBrush") as Brush;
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
        if (!MinminCountdown.ValidationReport.ShouldCaptureAuxiliaryEvidence())
        {
            return;
        }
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
