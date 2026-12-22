using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

internal static partial class FloatingDuskScenario
{
    private static void VerifyPrivacyAcrossPresentations(string folder)
    {
        VerifyCalendarIncomeRecovery(folder);
        var end = Start.AddHours(9);
        var clock = new JourneyClock { UtcNow = Start.AddHours(4.5) };
        DualWindowValidationFixture.Run("floating-income-privacy", fixture =>
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            var workspace = fixture.Workspace;
            Apply(workspace, new SavePreferencesChange("Second", 4910.04m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), dispatcher);
            Apply(workspace, new SaveCountdownChange(null, "周末去看海", end.AddDays(1).AddHours(15), []), dispatcher);
            fixture.WriteTemporaryFile("holiday-cache/2030.json", FloatingIssue366CountdownScenario.BuildWeekdayCalendarJson(2030));
            var refresh = fixture.Calendar.RefreshAsync(clock.UtcNow, CancellationToken.None);
            Require(WindowValidationInput.WaitUntil(dispatcher, () => refresh.IsCompletedSuccessfully, 5000), "隐私日历未加载");
            fixture.ShowWindows();
            var window = fixture.Floating;
            var bottom = window.FloatingIncome;
            var bytes = File.ReadAllBytes(fixture.SettingsPath);
            const string masked = "今日已赚 ¥••••";
            IInvokeProvider Provider(UIElement target) => UIElementAutomationPeer.CreatePeerForElement(target)?.GetPattern(PatternInterface.Invoke)
                as IInvokeProvider ?? throw new InvalidOperationException("金额必须支持 Invoke");
            void Check(string state, string expected = masked)
            {
                WindowValidationInput.Pump(dispatcher);
                window.UpdateLayout();
                var readable = VisualDescendants<InteractiveStatusTextBlock>(window).Single(t => t.IsVisible);
                File.AppendAllText(Path.Combine(folder, "privacy.txt"), $"{state} {readable.Text}{Environment.NewLine}");
                Require(readable.Text == expected && AutomationProperties.GetName(readable) == expected,
                    $"{state} 收入文字或辅助技术错误：{readable.Text}");
                if (expected == masked) VerifyMaskedTree(window);
            }

            Check("half day", "今日已赚 ¥106.74");
            WindowValidationInput.RaiseKey(bottom, Key.Space);
            Check("masked");
            VerifyEyeInput(window, bottom, folder, "01", "今日已赚 ¥106.74");
            try
            {
                bottom.ToolTip = "今日已赚 ¥106.74";
                ExpectFailure(folder, "masked-tooltip", "明文金额", () => VerifyMaskedTree(window));
            }
            finally { bottom.ToolTip = masked; }
            Provider(bottom).Invoke();
            window.ShowWorkspace(WorkspaceKind.Notes);
            Check("queued invoke before switch");
            Provider(bottom).Invoke();
            window.Hide();
            window.Show();
            Check("queued invoke before hide");
            Provider(bottom).Invoke();
            window.WindowState = WindowState.Minimized;
            Require(UIElementAutomationPeer.CreatePeerForElement(bottom)?.GetPattern(PatternInterface.Invoke) is null,
                "最小化时底栏不应继续接受金额操作");
            window.WindowState = WindowState.Normal;
            Check("queued invoke before minimize");
            Provider(bottom).Invoke();
            Check("valid invoke on notes", "今日已赚 ¥106.74");
            WindowValidationInput.RaiseKey(bottom, Key.Enter);
            window.ShowWorkspace(WorkspaceKind.Countdowns);
            window.UpdateTime(clock.UtcNow = end.AddMilliseconds(-250));
            Check("before arrival");
            window.UpdateTime(clock.UtcNow = end);
            Check("arrival");
            var card = VisualDescendants<InteractiveStatusTextBlock>(window.FloatingRows).Single();
            Provider(card).Invoke();
            window.ShowWorkspace(WorkspaceKind.Notes);
            Check("queued invoke before row rebuild");
            Require(!card.IsInvokable && card.Text.Length == 0 && AutomationProperties.GetName(card).Length == 0 &&
                AutomationProperties.GetHelpText(card).Length == 0, "重建后遗留了可访问的旧卡片金额");
            window.ShowWorkspace(WorkspaceKind.Countdowns);
            Check("back to arrival");
            var rebuilt = VisualDescendants<InteractiveStatusTextBlock>(window.FloatingRows).Single();
            VerifyEyeInput(window, rebuilt, folder, "02", "今日已赚 ¥213.48");
            Provider(rebuilt).Invoke();
            window.WindowState = WindowState.Minimized;
            Require(UIElementAutomationPeer.CreatePeerForElement(rebuilt)?.GetPattern(PatternInterface.Invoke) is null,
                "最小化时收尾不应接受金额操作");
            window.WindowState = WindowState.Normal;
            Check("queued card invoke before minimize");
            Provider(rebuilt).Invoke();
            Check("day cap", "今日已赚 ¥213.48");
            var former = VisualDescendants<InteractiveStatusTextBlock>(window.FloatingRows).Single();
            var formerPeer = UIElementAutomationPeer.CreatePeerForElement(former)!;
            window.ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.RaiseKey(bottom, Key.Enter);
            Check("masked on notes");
            Require(former.Text.Length == 0 && formerPeer.GetName().Length == 0 && formerPeer.GetHelpText().Length == 0 &&
                formerPeer.GetPattern(PatternInterface.Invoke) is null, "离树的旧收尾金额仍能被读到或激活");
            Require(File.ReadAllBytes(fixture.SettingsPath).SequenceEqual(bytes), "遮罩写入了夹具设置");
            window.ShowWorkspace(WorkspaceKind.Countdowns);
            window.UpdateTime(clock.UtcNow = Now);
            Check("masked in workday");
            Require(bottom.Padding.Right >= 20 && bottom.ToolTip as string == masked &&
                AutomationProperties.GetHelpText(bottom) == masked, "稿 01 金额入口缺少可点击眼睛或遮罩提示");
            return true;
        }, store: new SettingsStore(clock: clock));
        VerifyGroupedAmountsAndSoloArrival(folder);
    }

    private static void VerifyCalendarIncomeRecovery(string folder)
    {
        var failures = new List<string>();
        (Rect Box, Thickness Padding, double MinWidth, Point Eye)? plainNormal = null;
        foreach (var hidden in new[] { false, true })
        {
            var mode = hidden ? "masked" : "plain";
            var expected = hidden ? FloatingBottomStatus.HiddenEarningsText : "今日已赚 ¥106.74";
            var clock = new JourneyClock { UtcNow = Start.AddHours(4.5) };
            DualWindowValidationFixture.Run("calendar-income-" + mode, fixture =>
            {
                var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
                Apply(fixture.Workspace, new SavePreferencesChange("Second", 4910.04m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), dispatcher);
                Apply(fixture.Workspace, new SaveCountdownChange(null, "海边散步", Start.AddYears(1), []), dispatcher);
                void Load(string state)
                {
                    var refresh = fixture.Calendar.RefreshAsync(clock.UtcNow, CancellationToken.None);
                    Require(WindowValidationInput.WaitUntil(dispatcher, () => refresh.IsCompletedSuccessfully, 5000) &&
                        fixture.Calendar.State == state, "日历未进入 " + state);
                }
                fixture.WriteTemporaryFile("holiday-cache/2030.json", FloatingIssue366CountdownScenario.BuildWeekdayCalendarJson(2030));
                Load("Ready");
                fixture.ShowWindows();
                var window = fixture.Floating;
                var income = window.FloatingIncome;
                var root = window.TaskWrap;
                void Tick(DateTimeOffset at) => window.UpdateTime(clock.UtcNow = at);
                (Rect Box, Thickness Padding, double MinWidth, Point Eye) Measure(string stage)
                {
                    window.UpdateLayout();
                    var box = Bounds(income, root);
                    var eye = new Point(box.Right - 12, box.Top + box.Height / 2);
                    var hint = hidden ? expected : "按 Enter 或空格切换金额显示";
                    var peer = UIElementAutomationPeer.CreatePeerForElement(income);
                    Require(income.IsVisible && income.IsInvokable && income.Focusable && income.Text == expected &&
                        income.ToolTip as string == hint && peer?.GetName() == expected && peer.GetHelpText() == hint &&
                        peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider && root.InputHitTest(eye) == income,
                        $"{mode} {stage} 金额、帮助或眼睛命中错误");
                    if (hidden) VerifyMaskedTree(window);
                    CaptureEvidence(root, folder, $"recovery-{mode}-{stage}");
                    File.AppendAllText(Path.Combine(folder, "income-recovery.txt"),
                        $"{mode} {stage} x={box.Left + income.Padding.Left:F2} padding={income.Padding} min={income.MinWidth:F2} eye={eye} {income.Text}{Environment.NewLine}");
                    return (box, income.Padding, income.MinWidth, eye);
                }

                if (hidden) WindowValidationInput.RaiseKey(income, Key.Space);
                // 先在同一状态从收尾返回底栏，得到不含历史槽宽的正常对照。
                Tick(Start.AddHours(9));
                window.UpdateLayout();
                var card = VisualDescendants<InteractiveStatusTextBlock>(window.FloatingRows).Single();
                Require(card.IsVisible && card.TextAlignment == TextAlignment.Center && card.Padding == new Thickness(26, 0, 26, 0),
                    "收尾金额应保留对称留白");
                Tick(Start.AddHours(4.5));
                var normal = Measure("normal");
                Require(normal.Padding == new Thickness(0, 0, 26, 0), "正常底栏留白错误");
                if (!hidden) plainNormal = normal;
                else if (plainNormal is { } expectedNormal && normal != expectedNormal)
                    failures.Add($"masked 常态与明文槽宽不同：{normal.MinWidth:F2} vs {expectedNormal.MinWidth:F2}");
                var missing = new DateTimeOffset(2031, 1, 1, 0, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime();
                Tick(missing);
                Load("Unavailable");
                window.UpdateLayout();
                Require(!income.IsInvokable && income.Text == FloatingBottomStatus.CalendarUnavailableText &&
                    income.TextAlignment == TextAlignment.Center, "未出现缺年日历说明");
                fixture.WriteTemporaryFile("holiday-cache/2031.json", FloatingIssue366CountdownScenario.BuildWeekdayCalendarJson(2031));
                Tick(missing.AddHours(13.5));
                Load("Ready");
                if (Measure("first") != normal) failures.Add(mode + " 首帧偏移");
                Tick(clock.UtcNow.AddMilliseconds(250));
                if (Measure("next") != normal) failures.Add(mode + " 下一拍偏移");
                if (hidden)
                {
                    WindowValidationInput.RaiseKey(income, Key.Space);
                    window.UpdateLayout();
                    var revealedBox = Bounds(income, root);
                    var revealedEye = new Point(revealedBox.Right - 12, revealedBox.Top + revealedBox.Height / 2);
                    if (income.Text != "今日已赚 ¥106.74" || revealedBox != normal.Box ||
                        income.MinWidth != normal.MinWidth || revealedEye != normal.Eye)
                        failures.Add($"masked 恢复后首次显示发生偏移：{normal.Box} -> {revealedBox}");
                }
                return true;
            }, store: new SettingsStore(clock: clock));
        }
        Require(failures.Count == 0, "日历恢复后收入布局改变：" + string.Join("，", failures));
    }

    private static void VerifyEyeInput(FloatingWindow window, InteractiveStatusTextBlock income, string folder, string name, string visible)
    {
        var root = window.TaskWrap;
        var invocations = 0;
        void Count(object? sender, EventArgs args) => invocations++;
        Point EyeCenter() => income.TranslatePoint(new Point(income.ActualWidth - 12, income.ActualHeight / 2), root);
        InteractiveStatusTextBlock Hit()
        {
            var point = EyeCenter();
            Require(root.InputHitTest(point) == income, "眼睛图标命中其他元素");
            return income;
        }
        void Click(bool cancel = false)
        {
            var target = Hit();
            target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
            if (cancel) target.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = UIElement.MouseLeaveEvent });
            target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
        }
        RenderTargetBitmap Painted(string suffix)
        {
            var point = EyeCenter();
            var image = Capture(root, folder, name + "-eye-" + suffix);
            var ink = 0;
            for (var y = (int)point.Y - 7; y <= (int)point.Y + 7; y++)
            for (var x = (int)point.X - 9; x <= (int)point.X + 9; x++)
                if (Pixel(image, x, y) is { R: < 145, G: < 145, B: < 175 }) ink++;
            Require(ink >= 16, $"眼睛区域无足够可见笔画，实测 {ink}");
            return image;
        }
        income.Invoked += Count;
        try
        {
            Click(true);
            Require(invocations == 0 && income.Text == FloatingBottomStatus.HiddenEarningsText, "眼睛移出未取消");
            var maskedBox = Bounds(income, root);
            var maskedWidth = income.ActualWidth;
            var maskedMinWidth = income.MinWidth;
            var maskedEye = EyeCenter();
            var maskedFrame = Painted("masked");
            var original = income.Background;
            try
            {
                income.Background = null;
                window.UpdateLayout();
                ExpectFailure(folder, name + "-missing-eye", "眼睛区域", () => Painted("negative"));
            }
            finally
            {
                income.Background = original;
                window.UpdateLayout();
            }
            Click();
            Require(invocations == 1 && income.Text == visible, "眼睛点击未恰好显示一次金额");
            var plainBox = Bounds(income, root);
            var plainEye = EyeCenter();
            Require(plainBox == maskedBox && income.ActualWidth == maskedWidth &&
                income.MinWidth == maskedMinWidth && plainEye == maskedEye,
                $"{name} 首次显示金额后控件或眼睛移位：{maskedBox} -> {plainBox}");
            var plainFrame = Painted("plain");
            var left = name == "01" ? 35 : 155;
            var right = name == "01" ? 215 : 365;
            var maskedRight = RightIncomeInk(maskedFrame, maskedEye.Y, left, right);
            var plainRight = RightIncomeInk(plainFrame, plainEye.Y, left, right);
            Require(maskedRight == plainRight, $"{name} 首次显示金额后眼睛像素右沿移位：{maskedRight} -> {plainRight}");
            Click();
            Require(invocations == 2 && income.Text == FloatingBottomStatus.HiddenEarningsText, "眼睛点击未恢复遮罩");
            Require(Bounds(income, root) == maskedBox && income.ActualWidth == maskedWidth &&
                income.MinWidth == maskedMinWidth && EyeCenter() == maskedEye,
                $"{name} 恢复遮罩后控件或眼睛移位：{maskedBox} -> {Bounds(income, root)}");
            VerifyMaskedTree(window);
        }
        finally { income.Invoked -= Count; }
    }

    private static void VerifyGroupedAmountsAndSoloArrival(string folder)
    {
        var end = Start.AddHours(9);
        var clock = new JourneyClock { UtcNow = Start.AddHours(4.5) };
        DualWindowValidationFixture.Run("floating-income-grouped-and-solo", fixture =>
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            var workspace = fixture.Workspace;
            // 2030-07 有 23 个工作日：283950.64 / 23 = 12,345.68（半日 6,172.84）；28394.88 / 23 = 1,234.56。
            Apply(workspace, new SavePreferencesChange("Second", 283950.64m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), dispatcher);
            fixture.WriteTemporaryFile("holiday-cache/2030.json", FloatingIssue366CountdownScenario.BuildWeekdayCalendarJson(2030));
            var refresh = fixture.Calendar.RefreshAsync(clock.UtcNow, CancellationToken.None);
            Require(WindowValidationInput.WaitUntil(dispatcher, () => refresh.IsCompletedSuccessfully, 5000), "千分位测试日历未加载");
            fixture.ShowWindows();
            var window = fixture.Floating;
            var root = window.TaskWrap;
            var bottom = window.FloatingIncome;

            void ClickEye(InteractiveStatusTextBlock target)
            {
                var eye = target.TranslatePoint(new Point(target.ActualWidth - 12, target.ActualHeight / 2), root);
                Require(root.InputHitTest(eye) == target, "千分位金额眼睛未命中自身");
                target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
                target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
                WindowValidationInput.Pump(dispatcher);
                window.UpdateLayout();
            }

            RenderTargetBitmap Snapshot(string? captureName)
            {
                if (captureName is not null) return Capture(root, folder, captureName);
                var bitmap = new RenderTargetBitmap(520, 390, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                bitmap.Render(root);
                bitmap.Freeze();
                return bitmap;
            }

            void AssertStableEyeToggle(
                InteractiveStatusTextBlock target,
                string expectedPlain,
                int bandLeft,
                int bandRight,
                string label,
                string? capturePrefix = null)
            {
                window.UpdateLayout();
                var digits = expectedPlain["今日已赚 ¥".Length..];
                Require(target.IsVisible && target.IsInvokable && target.Text == FloatingBottomStatus.HiddenEarningsText,
                    $"{label} 初始应处于遮罩状态，实为 {target.Text}");
                VerifyMaskedTree(window, digits);
                var maskedBox = Bounds(target, root);
                var maskedWidth = target.ActualWidth;
                var maskedMinWidth = target.MinWidth;
                var maskedEye = target.TranslatePoint(new Point(target.ActualWidth - 12, target.ActualHeight / 2), root);
                var maskedFrame = Snapshot(capturePrefix is null ? null : capturePrefix + "-masked");
                var maskedRight = RightIncomeInk(maskedFrame, maskedEye.Y, bandLeft, bandRight);
                Require(Math.Abs(maskedRight - (int)Math.Round(maskedEye.X) - 8) <= 2,
                    $"{label} 遮罩眼睛右沿异常：right={maskedRight} eyeX={maskedEye.X:F2}");

                ClickEye(target);
                var plainBox = Bounds(target, root);
                var plainEye = target.TranslatePoint(new Point(target.ActualWidth - 12, target.ActualHeight / 2), root);
                Require(target.Text == expectedPlain && plainBox == maskedBox && target.ActualWidth == maskedWidth &&
                    target.MinWidth == maskedMinWidth && plainEye == maskedEye,
                    $"{label} 首次显示后发生移位或文案不符：{target.Text} {maskedBox} -> {plainBox}");
                var plainFrame = Snapshot(capturePrefix is null ? null : capturePrefix + "-plain");
                var plainRight = RightIncomeInk(plainFrame, plainEye.Y, bandLeft, bandRight);
                Require(plainRight == maskedRight,
                    $"{label} 首次显示后像素右沿移位：{maskedRight} -> {plainRight}");

                ClickEye(target);
                Require(target.Text == FloatingBottomStatus.HiddenEarningsText &&
                    Bounds(target, root) == maskedBox && target.ActualWidth == maskedWidth &&
                    target.MinWidth == maskedMinWidth &&
                    target.TranslatePoint(new Point(target.ActualWidth - 12, target.ActualHeight / 2), root) == maskedEye,
                    $"{label} 恢复遮罩后发生移位");
                VerifyMaskedTree(window, digits);
            }

            void AssertArrivalLayout(int expectedRows, int expectedCountdowns, string label)
            {
                window.UpdateLayout();
                Require(window.FloatingRows.Children.Count == expectedRows && window.FloatingCountdownCount == expectedCountdowns,
                    $"{label} 行数或用户倒计时数不符：rows={window.FloatingRows.Children.Count} count={window.FloatingCountdownCount}");
                var labels = VisualDescendants<TextBlock>(window.FloatingRows.Children[0]).Where(t => t.IsVisible).ToArray();
                Require(labels.Select(t => t.Text).SequenceEqual(new[] { "18:00 · 小屋站到了", "下班啦", FloatingBottomStatus.HiddenEarningsText }),
                    $"{label} 收尾文案不符：" + string.Join("/", labels.Select(t => t.Text)));
                var boxes = labels.Select(t => Bounds(t, root)).ToArray();
                Require(boxes.All(b => Math.Abs(b.Left + b.Width / 2 - 260) < 1 && b.Top >= 104 && b.Bottom <= 200 && b.Right <= 396.5) &&
                    boxes[0].Bottom <= boxes[1].Top && boxes[1].Bottom <= boxes[2].Top,
                    $"{label} 收尾三行几何异常：" + string.Join(" / ", boxes));
                Require(window.FloatingEncouragement is { IsVisible: true, IsHitTestVisible: false, Text: FloatingBottomStatus.ArrivalEncouragementText } &&
                    !window.FloatingIncome.IsVisible && !window.CoastSignature.IsVisible &&
                    ValidationReport.MeasureClockContrast(root, labels.Append(window.FloatingEncouragement)).Count == 4,
                    $"{label} 收尾底栏或对比度不符");
            }

            // 1. 无次项工作日底栏：经收尾清空 MinWidth 后回到遮罩态，验证千位分隔符 6,172.84 零移位。
            WindowValidationInput.RaiseKey(bottom, Key.Space);
            window.UpdateTime(clock.UtcNow = end);
            window.UpdateTime(clock.UtcNow = Start.AddHours(4.5));
            window.UpdateLayout();
            Require(window.FloatingRows.Children.Count == 1 && window.FloatingCountdownCount == 0, "无次项工作日行数错误");
            var bottomBandRight = Math.Min(350, (int)Math.Ceiling(Bounds(bottom, root).Right) + 28);
            AssertStableEyeToggle(bottom, "今日已赚 ¥6,172.84", 35, bottomBandRight, "无次项千位底栏");

            // 2. 无次项收尾卡：遮罩态经切页重建，验证 12,345.68 零移位与无次项布局。
            window.UpdateTime(clock.UtcNow = end);
            window.ShowWorkspace(WorkspaceKind.Notes);
            window.ShowWorkspace(WorkspaceKind.Countdowns);
            AssertArrivalLayout(expectedRows: 1, expectedCountdowns: 0, "无次项千位收尾");
            var soloCard = (Border)window.FloatingRows.Children[0];
            var soloCardBounds = Bounds(soloCard, root);
            var soloIncome = VisualDescendants<InteractiveStatusTextBlock>(soloCard).Single();
            var soloLargeWidth = soloIncome.ActualWidth;
            AssertStableEyeToggle(soloIncome, "今日已赚 ¥12,345.68", 130, 396, "无次项五位千分收尾", "02-solo-grouped");

            // 3. 同一无次项收尾卡下调月薪至 1,234.56：宽度同步收敛且仍保持零移位。
            Apply(workspace, new SavePreferencesChange("Second", 28394.88m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), dispatcher);
            AssertArrivalLayout(expectedRows: 1, expectedCountdowns: 0, "无次项四位千分收尾");
            Require(soloIncome.ActualWidth < soloLargeWidth,
                $"月薪下调后槽宽未同步收敛：{soloIncome.ActualWidth:F2} >= {soloLargeWidth:F2}");
            AssertStableEyeToggle(soloIncome, "今日已赚 ¥1,234.56", 130, 396, "无次项四位千分收尾");

            // 4. 加入次项后遮罩重建：保持带次项布局、与无次项同收尾卡位置且 1,234.56 零移位。
            Apply(workspace, new SaveCountdownChange(null, "周末去看海", end.AddDays(1).AddHours(15), []), dispatcher);
            window.ShowWorkspace(WorkspaceKind.Notes);
            window.ShowWorkspace(WorkspaceKind.Countdowns);
            AssertArrivalLayout(expectedRows: 2, expectedCountdowns: 1, "带次项千位收尾");
            var withSecondaryCard = (Border)window.FloatingRows.Children[0];
            Require(Bounds(withSecondaryCard, root) == soloCardBounds,
                $"带次项与无次项收尾卡位置不一致：{Bounds(withSecondaryCard, root)} vs {soloCardBounds}");
            var withSecondaryIncome = VisualDescendants<InteractiveStatusTextBlock>(withSecondaryCard).Single();
            AssertStableEyeToggle(withSecondaryIncome, "今日已赚 ¥1,234.56", 130, 396, "带次项四位千分收尾", "02-secondary-grouped");
            return true;
        }, store: new SettingsStore(clock: clock));
    }

    private static int RightIncomeInk(RenderTargetBitmap image, double eyeY, int left, int right)
    {
        var centerY = (int)Math.Round(eyeY);
        var max = -1;
        for (var y = Math.Max(0, centerY - 8); y <= Math.Min(389, centerY + 8); y++)
        for (var x = left; x < right; x++)
            if (Pixel(image, x, y) is { R: < 145, G: < 145, B: < 175, A: > 222 } && x > max) max = x;
        Require(max >= left, $"收入文字或眼睛缺失（band x={left}..{right}, y={centerY}）");
        return max;
    }

    private static void VerifyMaskedTree(FloatingWindow window, params string[] extraForbidden)
    {
        const string hidden = "今日已赚 ¥••••";
        void Safe(string? value)
        {
            Require(value is null || !value.Contains("106.74", StringComparison.Ordinal) && !value.Contains("213.48", StringComparison.Ordinal) &&
                !extraForbidden.Any(digits => value.Contains(digits, StringComparison.Ordinal)) &&
                (!value.Contains('¥') || value == hidden), "遮罩后仍含明文金额");
        }
        foreach (var element in VisualDescendants<FrameworkElement>(window))
        {
            Safe(AutomationProperties.GetName(element));
            Safe(AutomationProperties.GetHelpText(element));
            Safe((element.ToolTip as ToolTip)?.Content?.ToString() ?? element.ToolTip?.ToString());
            if (element is TextBlock text) Safe(text.Text);
            if (element is InteractiveStatusTextBlock { IsVisible: true } income)
            {
                Require(income.ToolTip as string == hidden && AutomationProperties.GetHelpText(income) == hidden,
                    "金额提示与帮助没有同步遮罩");
                var center = income.TranslatePoint(new Point(income.ActualWidth - 12, income.ActualHeight / 2), window.TaskWrap);
                Require(ReferenceEquals(window.TaskWrap.InputHitTest(center), income), "图标没有命中金额入口");
            }
        }
        Require(VisualDescendants<TextBlock>(window).Count(t => t.IsVisible && t.Text == hidden) == 1 &&
            (window.FloatingIncome.IsVisible || window.FloatingIncome.Text.Length == 0 &&
             AutomationProperties.GetName(window.FloatingIncome).Length == 0 && AutomationProperties.GetHelpText(window.FloatingIncome).Length == 0),
            "金额不唯一或折叠底栏残留金额");
        var pending = new Queue<AutomationPeer>();
        var seen = new HashSet<AutomationPeer>();
        pending.Enqueue(UIElementAutomationPeer.CreatePeerForElement(window)!);
        var masked = 0;
        while (pending.TryDequeue(out var peer))
        {
            if (!seen.Add(peer)) continue;
            if (peer.GetName() == hidden) masked++;
            Safe(peer.GetName());
            Safe(peer.GetHelpText());
            Safe(peer.GetItemStatus());
            if (peer.GetPattern(PatternInterface.Text) is ITextProvider text) Safe(text.DocumentRange.GetText(-1));
            if (peer.GetPattern(PatternInterface.Value) is IValueProvider value) Safe(value.Value);
            foreach (var child in peer.GetChildren() ?? []) pending.Enqueue(child);
        }
        Require(masked == 1, $"自动化树中应恰有一条已遮罩的金额，实际 {masked}");
    }
}
