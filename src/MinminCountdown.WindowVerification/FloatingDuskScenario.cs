using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

internal static partial class FloatingDuskScenario
{
    internal const string FactName = "FloatingDuskWorkdayReadingAndContrast";
    internal const string FactMeaning =
        "夏季工作日 16:31:24 显示 01 时 28 分 36 秒，下一秒原位更新。核对实际工时车位、分段光照、补班与休息日、跨年日历恢复、焦点和系统对比度（#382/#383）";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Single(
            FactName,
            FactMeaning,
            Run,
            weightMs: 38400,
            profile: FactCostProfile.TimingSensitive)
    ];

    private static readonly DateTimeOffset Now = new DateTimeOffset(2030, 7, 17, 16, 31, 24, TimeSpan.FromHours(8)).ToUniversalTime();

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme)
    {
        try
        {
            return DualWindowValidationFixture.Run("floating-dusk", fixture => Exercise(fixture, theme),
                store: new SettingsStore(clock: new FixedClock(Now)));
        }
        finally { theme.Apply(); }
    }

    private static (bool, string) Exercise(DualWindowValidationFixture fixture, ApplicationTheme theme)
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
        Directory.CreateDirectory(folder);
        var failures = new List<Exception>();
        void Check(Action action)
        {
            try { action(); }
            catch (InvalidOperationException failure)
            {
                failures.Add(failure);
                File.AppendAllText(Path.Combine(folder, "failures.txt"), failure + Environment.NewLine);
            }
        }
        // 到站灯光 200ms 动画脉冲在独立夹具中运行，提前至场景最前执行以独享分片开局低负载帧窗口。
        Check(() => VerifyArrival(folder, theme));
        window.UpdateTime(Now);
        window.UpdateLayout();
        WindowValidationInput.RaiseKey(window.FloatingIncome, System.Windows.Input.Key.Space);
        window.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(root);
        var firstFrame = $"窗口 {window.RenderSize}，内容 {root.RenderSize}，DPI {dpi.PixelsPerInchX}×{dpi.PixelsPerInchY}，" +
            $"行数 {rows.Children.Count}，倒计时选中={window.FloatingCountdownsButton.IsChecked}，便签选中={window.FloatingNotesButton.IsChecked}，" +
            $"收入可见={window.FloatingIncome.IsVisible}，已遮罩={window.IncomeText == FloatingBottomStatus.HiddenEarningsText}";
        Require(window.IncomeText == "今日已赚 ¥••••", "原生收入隐私操作未生效。" + firstFrame);
        VerifySelection(window, Capture(root, folder, "01-workday"), false);
        Require(root.RenderSize == new Size(520, 390), "工作日首帧尺寸错误。" + firstFrame);
        Require(rows.Children.Count == 2, "工作日首帧条目错误。" + firstFrame);
        Require(window.FloatingCountdownsButton.IsChecked == true && window.FloatingNotesButton.IsChecked == false,
            "工作日首帧选中状态错误。" + firstFrame);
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
        var rowRoot = (FrameworkElement)((Border)first).Child;
        var reading = VisualDescendants<Grid>(rowRoot).Single(g => Equals(g.Tag, FloatingWindow.RemainingBlocksTag));
        VerifySpokenTime("36");
        window.UpdateTime(Now.AddSeconds(1));
        window.UpdateLayout();
        Require(rows.Children[0] == first && numbers[2].Text == "35" && numbers.All(t => t.IsVisible && !t.HasAnimatedProperties) &&
            numbers.Select(t => Bounds(t, root)).SequenceEqual(before), "秒位未原位切换");
        VerifySpokenTime("35");
        CaptureEvidence(root, folder, "01-next");
        void VerifySpokenTime(string seconds)
        {
            var group = AutomationProperties.GetName(reading);
            var name = AutomationProperties.GetName(rowRoot);
            Require(reading.IsVisible && group.EndsWith($"{seconds} 秒", StringComparison.Ordinal) &&
                name == $"主要倒计时 距离下班，{group}", $"行和读数组朗读未同步 {name} / {group}");
        }
        window.UpdateTime(Now);
        window.UpdateLayout();
        var layers = VisualDescendants<Image>(root).Where(i => i.IsVisible).ToArray();
        Require(layers.Length == 6 && layers.All(i => i.Source is BitmapSource pixels && pixels.IsFrozen &&
            System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(i) is null &&
            !i.IsHitTestVisible && !i.Focusable && pixels.PixelWidth == (int)Math.Ceiling(i.ActualWidth * VisualTreeHelper.GetDpi(root).DpiScaleX)),
            "缺少可独立解码的海湾、列车或三只玩偶，或装饰层截获输入");
        var labels = VisualDescendants<TextBlock>(rows).Where(t => t.IsVisible).Append(window.FloatingTitle)
            .Append(window.FloatingIncome).Append(window.CoastSignature).ToArray();
        Check(() =>
        {
            var samples = ValidationReport.MeasureClockContrast(root, labels);
            File.WriteAllLines(Path.Combine(folder, "contrast.txt"), samples.Select(s => $"{s.Text} {s.Ink} {s.Background} {s.Ratio:F4} {s.Count}"));
        });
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
        CaptureEvidence(root, folder, "34-restored");
        Require(window.FloatingIncome.IsKeyboardFocused && new Point(window.Left, window.Top) == position && layers.All(i => i.IsVisible) &&
            numbers.Select(t => Bounds(t, root)).SequenceEqual(before), "关闭对比度未原位恢复");
        Require(VisualDescendants<TextBlock>(rows.Children[1]).Single(t => t.Text == "周末去看海").FontSize == 16 &&
            VisualDescendants<TextBlock>(rows.Children[1]).All(t => t.Foreground.ToString() == "#FF313456"), "下一目标应沿用工作日暮蓝层级");
        Require(VisualDescendants<Border>(window.FloatingHeaderSurface).Any(b => b.Background is LinearGradientBrush gradient &&
            gradient.GradientStops[0].Color.ToString() == "#FF585383" && gradient.GradientStops[1].Color.ToString() == "#FF403969"),
            "首帧选中页缺珐琅面");
        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
        {
            theme.Apply();
            Check(() => VerifySceneSensitivity(window, folder));
            Check(() => VerifyFallbacks(folder));
            Check(() => VerifyGlyphSensitivity(root, numbers[2], folder));
            Check(() => VerifyInput(window, folder));
            Check(() => VerifyCustomContrast(window, folder));
            Check(() => OpenManager(fixture));
            Check(() => VerifyLegacyRails(folder));
        }
        Check(() => VerifySwitching(window, folder, theme));
        Check(() => VerifyTramJourney(fixture, folder));
        Check(() => VerifyCoastLight(fixture, folder));
        Check(() => VerifyCalendarJourney(folder));
        Check(() => VerifyCalendarFooter(folder));
        Check(() => VerifyPrivacyAcrossPresentations(folder));
        Check(() => VerifySeasons(folder, theme, w => w.ArrivalClock is null &&
            !w.ArrivalLights.HasAnimatedProperties && w.ArrivalLights.Opacity == 0));
        if (failures.Count != 0) throw new AggregateException(failures);
        VerifyList(fixture, folder);
        return (true, "工作日暮色");
    }

    private static void VerifyList(DualWindowValidationFixture fixture, string folder)
    {
        var window = fixture.Floating;
        Apply(fixture.Workspace, new SaveCountdownChange(null, "插画展闭幕", Now.AddDays(9).AddHours(1).AddMinutes(28).AddSeconds(36), []), window.Dispatcher);
        VerifyCompactHeader(window, folder, true);
        VerifyWorkdayCompactList(fixture, folder);
        using var contrast = ApplicationTheme.OverrideHighContrastForValidation(true);
        contrast.ChangeColors(new ApplicationTheme.SystemContrastPalette(Colors.Black, Colors.White, Colors.Black,
            Colors.White, Colors.Yellow, Colors.Black, Colors.Silver));
        window.Activate();
        window.FloatingIncome.Focus();
        KeyboardFocusPolicy.ShowForKeyboardInput(window.FloatingIncome);
        WindowValidationInput.Pump(window.Dispatcher);
        window.UpdateLayout();
        CaptureEvidence(window.TaskWrap, folder, "34-list-focus");
        Require(window.FloatingIncome.IsKeyboardFocused && window.FloatingIncomeFocusRing.BorderBrush.ToString() == "#FFFFFF00" &&
            window.FloatingRows.Children.Count == 3 && window.FloatingBodyScroller.ScrollableHeight == 0 &&
            new[] { "周末去看海", "插画展闭幕" }.All(label => VisualDescendants<TextBlock>(window.FloatingRows).Any(t =>
                t.Text == label && t.IsVisible && t.Foreground.ToString() == "#FFFFFFFF")), "系统对比度未展示完整列表或键盘焦点");
    }

    private static void VerifyWorkdayCompactList(DualWindowValidationFixture fixture, string folder)
    {
        var window = fixture.Floating;
        var root = window.TaskWrap;
        var body = window.FloatingBodyScroller;
        var added = new List<string>();
        string[] extra = ["摄影展", "露营", "看日出", "沙滩排球", "环岛骑行", "看灯塔", "港口集市", "远行", "海风市集"];
        try
        {
            for (var i = 0; i < extra.Length; i++)
            {
                var id = $"workday-compact-{i}";
                added.Add(id);
                Apply(fixture.Workspace, new SaveCountdownChange(id, extra[i], Now.AddDays(12 + i).AddHours(1).AddMinutes(28).AddSeconds(36), []), window.Dispatcher);
            }
            window.SettleScrollContextForValidation();
            var rows = window.FloatingRows.Children.OfType<Border>().Select(card => (FrameworkElement)card.Child).ToArray();
            var initial = Bounds(rows[0], root);
            var initialStatus = Bounds(window.FloatingStatusLine, root);
            var position = new Point(window.Left, window.Top);
            Require(rows.Length == 12 && !window.ExpectsPanorama() &&
                window.FloatingDayRasterScene.IsVisible &&
                Panel.GetZIndex(window.FloatingPlushScene) < Panel.GetZIndex(window.TaskCard) &&
                window.DuskBay.IsVisible && window.DuskCloud.IsVisible && !window.DuskTram.IsVisible &&
                window.DuskFlowers.IsVisible && window.DuskStation.IsVisible && window.DuskPetals.IsVisible &&
                window.DayRasterDecorationsAreNonInteractive &&
                window.FloatingIncome.IsVisible && initialStatus.Top >= 335 && initialStatus.Bottom <= 366 &&
                body.ScrollableHeight > 0 && body.ComputedVerticalScrollBarVisibility == Visibility.Visible &&
                VisualDescendants<TextBlock>(rows[0]).Any(t => t.IsVisible && t.Text == "距离下班"),
                $"工作日十二条紧凑页缺少海岸、固定主项或底栏 rows={rows.Length} scroll={body.ScrollableHeight} status={initialStatus}");
            var reached = new HashSet<int>();
            foreach (var (frame, target) in new[] { ("top", 0d), ("middle", body.ScrollableHeight / 2), ("bottom", body.ScrollableHeight) })
            {
                window.ScrollBodyForValidation(target);
                var state = window.ScrollContextStateForValidation();
                var viewport = state.PresenterBounds;
                var rail = state.ScrollBarBounds.Right - state.RailWidth;
                var status = Bounds(window.FloatingStatusLine, root);
                CaptureEvidence(root, folder, $"08-workday-{frame}");
                Require(Math.Abs(state.Offset - target) <= .5 && initial == Bounds(rows[0], root) &&
                    status == initialStatus && new Point(window.Left, window.Top) == position,
                    $"工作日紧凑页 {frame} 主项、底栏或窗口位移");
                var list = Rect.Intersect(viewport, new Rect(0, initial.Bottom, root.ActualWidth, status.Top - initial.Bottom));
                var visible = new List<TextBlock>();
                for (var i = 1; i < rows.Length; i++)
                {
                    var card = (Border)rows[i].Parent;
                    if (VisualTreeHelper.GetClip(card)?.Bounds.IsEmpty == true)
                    {
                        Require(!list.Contains(Bounds(card, root)), $"工作日紧凑页 {frame} 完整可见的第 {i + 1} 项被隐藏");
                        continue;
                    }
                    var texts = VisualDescendants<TextBlock>(rows[i]).Where(t => t.IsVisible).ToArray();
                    var bounds = texts.Select(text => text.TransformToAncestor(root).TransformBounds(
                        VisualTreeHelper.GetDrawing(text)?.Bounds ?? Rect.Empty)).ToArray();
                    if (!bounds.Any(b => b.Bottom > list.Top && b.Top < list.Bottom)) continue;
                    Require(bounds.All(b => !b.IsEmpty && list.Contains(b) && b.Right <= rail - 8),
                        $"工作日紧凑页 {frame} 第 {i + 1} 项有残字或遮挡 {string.Join(" / ", bounds)}");
                    reached.Add(i);
                    visible.AddRange(texts);
                }
                Require(visible.Count > 0, $"工作日紧凑页 {frame} 无可见次项");
                ValidationReport.MeasureClockContrast(root, visible.Append(window.FloatingIncome));
            }
            for (var step = 1; step < 6; step++)
            {
                window.ScrollBodyForValidation(body.ScrollableHeight * step / 6);
                var status = Bounds(window.FloatingStatusLine, root);
                var list = Rect.Intersect(window.ScrollContextStateForValidation().PresenterBounds,
                    new Rect(0, initial.Bottom, root.ActualWidth, status.Top - initial.Bottom));
                for (var i = 1; i < rows.Length; i++)
                {
                    var card = (Border)rows[i].Parent;
                    if (VisualTreeHelper.GetClip(card)?.Bounds.IsEmpty == true) continue;
                    if (list.Contains(Bounds(card, root))) reached.Add(i);
                }
            }
            Require(reached.Count == rows.Length - 1,
                $"工作日十二条紧凑页未能滚达全部次项，仅到达 {string.Join(",", reached.OrderBy(i => i))}");
        }
        finally
        {
            foreach (var id in added) Apply(fixture.Workspace, new DeleteCountdownChange(id), window.Dispatcher);
            window.ScrollBodyForValidation(0);
            window.SettleScrollContextForValidation();
        }
    }

    private static void VerifyCompactHeader(FloatingWindow window, string folder, bool workday)
    {
        window.Activate();
        var tab = window.FloatingCountdownsButton;
        Keyboard.Focus(window.FloatingNotesButton);
        Require(window.FloatingNotesButton.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous)), "未回到紧凑倒计时页签");
        WindowValidationInput.Pump(window.Dispatcher);
        window.UpdateLayout();
        var frame = Capture(window.TaskWrap, folder, workday ? "compact-workday" : "compact-personal");
        var ring = (Border)tab.Template.FindName("FocusRing", tab);
        Require(window.FloatingRows.Children.Count == 3 && !window.ExpectsPanorama() &&
            window.SurfacesFollowActiveTheme() && window.PlushSceneFollowsActiveTheme() && window.UsesDedicatedThemePalette &&
            window.FloatingDayRasterScene.IsVisible &&
            Panel.GetZIndex(window.FloatingPlushScene) < Panel.GetZIndex(window.TaskCard) &&
            window.DuskBay.IsVisible && window.DuskCloud.IsVisible && window.DuskFlowers.IsVisible &&
            window.DuskStation.IsVisible && window.DuskPetals.IsVisible && !window.DuskTram.IsVisible &&
            window.DayRasterDecorationsAreNonInteractive &&
            tab.IsKeyboardFocused && ReferenceEquals(ring.BorderBrush, Application.Current.FindResource("EnamelBaseBrush")) &&
            ValidationReport.RenderedOuterContrast(window.TaskWrap, ring) >= 3,
            $"紧凑页的角色、实际邻色或场景有误 workday={workday} ring={ring.BorderBrush}");
        VerifyFocusGap(window, frame, Color.FromRgb(255, 254, 253));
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
        try
        {
            MotionBehavior.SetInputForValidation(host, true, false);
            WindowValidationInput.Pump(window.Dispatcher);
            CaptureEvidence(root, folder, "hover");
            Require(surface.Background.ToString() == "#FFEEEAF9", $"管理悬停缺薄雾紫底 {surface.Background}");
            MotionBehavior.SetInputForValidation(host, true, true);
            WindowValidationInput.Pump(window.Dispatcher);
            CaptureEvidence(root, folder, "pressed");
            Require(Math.Abs(surface.RenderTransform.Value.M11 - 0.97) < .001 && Bounds(button, root) == hitBounds, "按压改变了命中区或缩放未到位");
        }
        finally { MotionBehavior.ClearInputForValidation(host); }
        window.Activate();
        Keyboard.Focus(notes);
        Require(notes.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous)) && Keyboard.FocusedElement == tab,
            "从便签 Shift+Tab 未进入选中页签");
        WindowValidationInput.Pump(window.Dispatcher);
        var frame = Capture(root, folder, "focus");
        var ring = (Border)tab.Template.FindName("FocusRing", tab);
        var ratio = ValidationReport.RenderedOuterContrast(root, ring);
        File.WriteAllText(Path.Combine(folder, "focus.txt"), $"{ring.BorderBrush} {ratio:F3}");
        Require(tab.IsKeyboardFocused && KeyboardFocusPolicy.KeyboardFocusDrawnOnce(tab) &&
            ring.BorderThickness == new Thickness(2) && ratio >= 3, $"工作日选中页焦点环实际外邻对比 {ratio:F3}:1");
        Require(tab.FontSize == 16 && notes.FontSize == 16 && tab.FontWeight == FontWeights.SemiBold,
            "工作日页签须使用 16 DIP 正文和选中半粗体");
        VerifyFocusGap(window, frame, Color.FromRgb(255, 254, 253));
        var original = ring.BorderBrush;
        try
        {
            ring.SetCurrentValue(Border.BorderBrushProperty, tab.FindResource("SunsetGoldBrush"));
            ExpectFailure(folder, "gold-focus", "低对比", () => Require(ValidationReport.RenderedOuterContrast(root, ring) >= 3,
                "霞金焦点环低对比"));
        }
        finally { ring.SetCurrentValue(Border.BorderBrushProperty, original); }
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

    private static void CaptureEvidence(FrameworkElement root, string folder, string name)
    {
        if (MinminCountdown.ValidationReport.ShouldCaptureAuxiliaryEvidence())
        {
            _ = Capture(root, folder, name);
        }
    }

    private static RenderTargetBitmap Capture(FrameworkElement root, string folder, string name)
    {
        var bitmap = new RenderTargetBitmap(520, 390, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        bitmap.Freeze();
        Directory.CreateDirectory(folder);
        if (MinminCountdown.ValidationReport.ShouldCaptureAuxiliaryEvidence())
        {
            using var file = new FileStream(Path.Combine(folder, name + ".png"), FileMode.CreateNew, FileAccess.Write);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            encoder.Save(file);
        }
        return bitmap;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
