using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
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
    }

    private static void VerifyCalendarIncomeRecovery(string folder)
    {
        var failures = new List<string>();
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
                    Capture(root, folder, $"recovery-{mode}-{stage}");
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
        InteractiveStatusTextBlock Hit()
        {
            var point = income.TranslatePoint(new Point(income.ActualWidth - 12, income.ActualHeight / 2), root);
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
        void Painted(string suffix)
        {
            var point = income.TranslatePoint(new Point(income.ActualWidth - 12, income.ActualHeight / 2), root);
            var image = Capture(root, folder, name + "-eye-" + suffix);
            var ink = 0;
            for (var y = (int)point.Y - 7; y <= (int)point.Y + 7; y++)
            for (var x = (int)point.X - 9; x <= (int)point.X + 9; x++)
                if (Pixel(image, x, y) is { R: < 145, G: < 145, B: < 175 }) ink++;
            Require(ink >= 16, $"眼睛区域无足够可见笔画，实测 {ink}");
        }
        income.Invoked += Count;
        try
        {
            Click(true);
            Require(invocations == 0 && income.Text == FloatingBottomStatus.HiddenEarningsText, "眼睛移出未取消");
            Painted("masked");
            var original = income.Background;
            try
            {
                income.Background = null;
                ExpectFailure(folder, name + "-missing-eye", "眼睛区域", () => Painted("negative"));
            }
            finally { income.Background = original; }
            Click();
            Require(invocations == 1 && income.Text == visible, "眼睛点击未恰好显示一次金额");
            Painted("plain");
            Click();
            Require(invocations == 2 && income.Text == FloatingBottomStatus.HiddenEarningsText, "眼睛点击未恢复遮罩");
            VerifyMaskedTree(window);
        }
        finally { income.Invoked -= Count; }
    }

    private static void VerifyMaskedTree(FloatingWindow window)
    {
        const string hidden = "今日已赚 ¥••••";
        static void Safe(string? value)
        {
            Require(value is null || !value.Contains("106.74", StringComparison.Ordinal) && !value.Contains("213.48", StringComparison.Ordinal) &&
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
