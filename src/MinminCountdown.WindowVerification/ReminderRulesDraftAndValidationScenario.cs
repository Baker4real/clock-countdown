using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #398：21 共享提醒规则从草稿编辑到随记录保存（暮蓝站台页头与局部配色、全类型规则与日历语义、
// 草稿三层边界与单/整窗取消返焦、全面校验与倒计时改目标提前提醒失效/身份语义保留、560x300 滚达与 144 DPI 实拍）。
internal static class ReminderRulesDraftAndValidationScenario
{
    private const double CaptureDpi = 144.0;
    private const double GeometryTolerance = 0.5;
    private static readonly DateTimeOffset BaseUtc = new(2038, 7, 17, 1, 0, 0, TimeSpan.Zero); // 北京 09:00

    private static readonly ApplicationTheme.SystemContrastPalette ContrastPalette = new(
        Window: Color.FromRgb(8, 12, 20),
        WindowText: Colors.White,
        Control: Color.FromRgb(22, 28, 40),
        ControlText: Colors.White,
        Highlight: Colors.Yellow,
        HighlightText: Colors.Black,
        GrayText: Colors.Silver);

    internal static void RunAll(List<string> failures)
    {
        var captureDirectory = CreateCaptureDirectory();
        var measurements = new List<string>();
        var capturedPaths = new List<string>();
        var localFailures = new List<string>();

        void Check(bool condition, string message)
        {
            if (!condition)
            {
                localFailures.Add(message);
                failures.Add($"#398: {message}");
            }
        }

        try
        {
            VerifyAc1CoastHeaderPaletteContrastFallbackAndCalendarSemantics(
                captureDirectory, Check, measurements, capturedPaths);
            VerifyAc2DraftBoundariesCancelFocusAndPersistenceLayers(
                captureDirectory, Check, measurements, capturedPaths);
            VerifyAc3ValidationRecoveryTargetChangeAndIdentitySemantics(
                captureDirectory, Check, measurements, capturedPaths);
            VerifyAc4MinimumSize560x300ReachabilityAndFixedChrome(
                captureDirectory, Check, measurements, capturedPaths);
        }
        catch (Exception exception)
        {
            Check(false, $"场景异常：{exception}");
        }
        finally
        {
            File.WriteAllLines(Path.Combine(captureDirectory, "measurements.txt"), measurements);
            File.WriteAllLines(Path.Combine(captureDirectory, "captures.txt"), capturedPaths);
            File.WriteAllLines(
                Path.Combine(captureDirectory, "summary.txt"),
                localFailures.Count == 0 ? ["PASS"] : localFailures);

            Console.Error.WriteLine($"RULES_EDITOR_398_DIR={captureDirectory}");
            foreach (var metric in measurements)
            {
                Console.Error.WriteLine($"RULES_EDITOR_398_METRIC: {metric}");
            }
        }
    }

    private static void VerifyAc1CoastHeaderPaletteContrastFallbackAndCalendarSemantics(
        string captureDirectory,
        Action<bool, string> check,
        List<string> measurements,
        List<string> capturedPaths)
    {
        var subscribersBefore = CountPaletteChangedSubscribers();
        var clock = new FixedClock(BaseUtc);
        var editor = CreateEditor(Array.Empty<ReminderRule>(), clock, countdownTargetUtc: BaseUtc.AddDays(10));
        try
        {
            ShowAndSettle(editor);

            // 1. 暮蓝站台页头：存在、可见、零命中、零朗读、不压标题与计数胶囊
            var coast = editor.CoastHeaderImage;
            var coastId = AutomationProperties.GetAutomationId(coast);
            var coastPeer = UIElementAutomationPeer.CreatePeerForElement(coast);
            var countBadge = FindByAutomationId<Border>(editor, "ReminderRulesCountBadge");
            var countText = FindByAutomationId<TextBlock>(editor, "ReminderRulesCount");
            var closeButton = FindByAutomationId<Button>(editor, "CloseReminderRulesEditorButton");
            var root = (Border)editor.Content;
            var badgeBounds = Bounds(countBadge, root);
            var coastBounds = Bounds(coast, root);
            check(
                coastId == ReminderRulesCoast.CoastHeaderAutomationId &&
                coast.IsVisible &&
                coast.Source is DrawingImage &&
                Math.Abs(coast.Width - ReminderCoast.SceneWidth) <= 0.1 &&
                Math.Abs(coast.Height - ReminderCoast.SceneHeight) <= 0.1 &&
                !coast.IsHitTestVisible &&
                !coast.Focusable &&
                coastPeer is null,
                $"AC1: 站台页头属性不符（id={coastId}, visible={coast.IsVisible}, source={coast.Source?.GetType().Name}, hit={coast.IsHitTestVisible}, focusable={coast.Focusable}, peer={coastPeer?.GetType().Name ?? "null"}）");
            check(
                badgeBounds.Right + 8 < coastBounds.Left,
                $"AC1: 站台页头与计数胶囊重叠或过近（badgeRight={badgeBounds.Right:0.##}, coastLeft={coastBounds.Left:0.##}）");
            check(
                countText.Text == "0 / 8 条" &&
                countText.FontWeight == FontWeights.SemiBold &&
                countBadge.BorderThickness == new Thickness(1) &&
                BrushEquals(countBadge.Background, editor.FindResource("MainCoastCeramicBrush")) &&
                BrushEquals(countBadge.BorderBrush, editor.FindResource("MainCoastEdgeBrush")) &&
                BrushEquals(countText.Foreground, editor.FindResource("DuskInkBrush")),
                $"AC1: 计数胶囊未使用暮蓝轻瓷底+冷紫边+浓墨数字（text=「{countText.Text}」, bg={countBadge.Background}, fg={countText.Foreground}）");

            // 2. 局部暮蓝配色生效，且全局 Application.Current.Resources 暖粉不被污染
            var formCard = FindByAutomationId<Border>(editor, "ReminderRuleFormCard");
            var emptyCard = FindByAutomationId<Border>(editor, "ReminderRulesEmptyState");
            var previewSurface = FindByAutomationId<Border>(editor, "ReminderRulePreviewSurface");
            var accept = FindByAutomationId<Button>(editor, "AcceptReminderRulesButton");
            var saveRule = FindByAutomationId<Button>(editor, "SaveReminderRuleButton");
            accept.ApplyTemplate();
            saveRule.ApplyTemplate();
            var acceptSurface = (Border?)accept.Template?.FindName("Surface", accept);
            var saveSurface = (Border?)saveRule.Template?.FindName("Surface", saveRule);
            check(
                BrushEquals(root.Background, Application.Current.FindResource("LavenderMistBrush")) &&
                BrushEquals(emptyCard.Background, Application.Current.FindResource("PearlBrush")) &&
                BrushEquals(formCard.Background, Application.Current.FindResource("PearlBrush")) &&
                BrushEquals(formCard.BorderBrush, Application.Current.FindResource("MainCoastEdgeBrush")) &&
                BrushEquals(previewSurface.Background, Application.Current.FindResource("MainCoastCeramicBrush")) &&
                BrushEquals(accept.Foreground, Application.Current.FindResource("PearlBrush")) &&
                acceptSurface?.Background is LinearGradientBrush enamel &&
                enamel.GradientStops.Count == 2 &&
                enamel.GradientStops[0].Color == ApplicationTheme.DayColorFor("EnamelTopBrush") &&
                enamel.GradientStops[1].Color == ApplicationTheme.DayColorFor("EnamelBaseBrush") &&
                BrushEquals(saveSurface?.Background, Application.Current.FindResource("MainCoastCeramicBrush")) &&
                BrushEquals(saveSurface?.BorderBrush, Application.Current.FindResource("MainCoastFieldBrush")),
                "AC1: 规则编辑器局部暮蓝珠光卡片或靛蓝主/轻瓷次按钮配色不符");
            check(
                BrushEquals(Application.Current.FindResource("CanvasBrush"), new SolidColorBrush(ApplicationTheme.DayColorFor("CanvasBrush"))) &&
                BrushEquals(Application.Current.FindResource("MainActionBrush"), new SolidColorBrush(ApplicationTheme.DayColorFor("MainActionBrush"))) &&
                BrushEquals(Application.Current.FindResource("SecondaryCapsuleBrush"), new SolidColorBrush(ApplicationTheme.DayColorFor("SecondaryCapsuleBrush"))),
                "AC1: 规则编辑器局部配色污染了全局 Application.Current.Resources 暖粉资源");

            // 144 DPI 实拍：默认空态
            capturedPaths.Add(CaptureAt144Dpi(editor, captureDirectory, "01-default-empty-dusk-144dpi", check));
            measurements.Add(FormattableString.Invariant(
                $"ac1-default:size={editor.ActualWidth:0.##}x{editor.ActualHeight:0.##};badgeRight={badgeBounds.Right:0.##};coastLeft={coastBounds.Left:0.##};close={Bounds(closeButton, root).Left:0.##}"));

            // 3. 系统高对比度往返：隐藏海岸装饰 + 恢复系统色 + 退出后恢复暮蓝海岸与配色
            using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
            {
                contrast.ChangeColors(ContrastPalette);
                SettleWindow(editor);
                check(
                    coast.Visibility == Visibility.Collapsed &&
                    BrushEquals(root.Background, new SolidColorBrush(ContrastPalette.Window)) &&
                    BrushEquals(formCard.BorderBrush, new SolidColorBrush(ContrastPalette.WindowText)) &&
                    BrushEquals(accept.Foreground, new SolidColorBrush(ContrastPalette.HighlightText)),
                    $"AC1: 高对比度下未隐藏海岸页头或未切换系统色（coastVis={coast.Visibility}, bg={root.Background}）");
                capturedPaths.Add(CaptureAt144Dpi(editor, captureDirectory, "05-high-contrast-144dpi", check));
            }
            SettleWindow(editor);
            check(
                coast.Visibility == Visibility.Visible &&
                coast.Source is DrawingImage &&
                BrushEquals(root.Background, Application.Current.FindResource("LavenderMistBrush")) &&
                BrushEquals(formCard.Background, Application.Current.FindResource("PearlBrush")) &&
                BrushEquals(formCard.BorderBrush, Application.Current.FindResource("MainCoastEdgeBrush")),
                $"AC1: 退出高对比度后未恢复暮蓝海岸页头与配色（coastVis={coast.Visibility}, bg={root.Background}）");
        }
        finally
        {
            CloseWindow(editor);
        }

        var subscribersAfter = CountPaletteChangedSubscribers();
        check(
            subscribersAfter == subscribersBefore,
            $"AC1: 关闭规则编辑器后 PaletteChanged 订阅泄漏（before={subscribersBefore}, after={subscribersAfter}）");

        // 4. 缺图安全降级：不抛异常、隐藏海岸装饰、记录 ReminderCoastUnavailable 警告、功能仍可用
        var missingAssetDir = Path.Combine(Path.GetTempPath(), $"rules-coast-missing-{Guid.NewGuid():N}");
        var fallbackLogPath = Path.Combine(missingAssetDir, "fallback.jsonl");
        Directory.CreateDirectory(missingAssetDir);
        ReminderRulesEditorWindow? fallbackEditor = null;
        try
        {
            var logger = new DiagnosticLogger(fallbackLogPath);
            fallbackEditor = CreateEditor(
                Array.Empty<ReminderRule>(),
                clock,
                logger: logger,
                assetRoot: missingAssetDir);
            ShowAndSettle(fallbackEditor);
            var logText = File.Exists(fallbackLogPath) ? File.ReadAllText(fallbackLogPath) : string.Empty;
            var saveButton = FindByAutomationId<Button>(fallbackEditor, "SaveReminderRuleButton");
            InvokeButton(fallbackEditor, saveButton);
            check(
                fallbackEditor.CoastHeaderImage.Visibility == Visibility.Collapsed &&
                logText.Contains("ReminderCoastUnavailable", StringComparison.Ordinal) &&
                FindByAutomationId<TextBlock>(fallbackEditor, "ReminderRulesCount").Text == "1 / 8 条",
                $"AC1: 缺图降级失败（coastVis={fallbackEditor.CoastHeaderImage.Visibility}, hasLog={logText.Contains("ReminderCoastUnavailable", StringComparison.Ordinal)}, count={FindByAutomationId<TextBlock>(fallbackEditor, "ReminderRulesCount").Text}）");
        }
        finally
        {
            if (fallbackEditor is not null)
            {
                CloseWindow(fallbackEditor);
            }
            if (Directory.Exists(missingAssetDir))
            {
                Directory.Delete(missingAssetDir, recursive: true);
            }
        }

        // 5. 全类型规则 + 按天/周/月/年 + 月末最后一天 + 不存在日期跳过语义
        var monthly31 = new CalendarReminderRule(
            "ac1-m31",
            CalendarFrequency.Monthly,
            1,
            new DateOnly(2038, 1, 1),
            new TimeOnly(9, 0),
            new MonthlyCalendarSelector(31, LastDay: false));
        var jan31 = CalendarOccurrenceCalculator.GetNextOccurrenceUtc(
            monthly31, new DateTimeOffset(2038, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var mar31 = CalendarOccurrenceCalculator.GetNextOccurrenceUtc(monthly31, jan31!.Value);
        var may31 = CalendarOccurrenceCalculator.GetNextOccurrenceUtc(monthly31, mar31!.Value);
        check(
            ToBeijingDate(jan31) == new DateOnly(2038, 1, 31) &&
            ToBeijingDate(mar31) == new DateOnly(2038, 3, 31) &&
            ToBeijingDate(may31) == new DateOnly(2038, 5, 31),
            $"AC1: 每月 31 日未跳过无 31 日月份（jan={jan31}, mar={mar31}, may={may31}）");

        var monthlyLast = new CalendarReminderRule(
            "ac1-mlast",
            CalendarFrequency.Monthly,
            1,
            new DateOnly(2036, 1, 1),
            new TimeOnly(18, 0),
            new MonthlyCalendarSelector(null, LastDay: true));
        var leapFeb = CalendarOccurrenceCalculator.GetNextOccurrenceUtc(
            monthlyLast, new DateTimeOffset(2036, 2, 1, 0, 0, 0, TimeSpan.Zero));
        var commonFeb = CalendarOccurrenceCalculator.GetNextOccurrenceUtc(
            monthlyLast, new DateTimeOffset(2038, 2, 1, 0, 0, 0, TimeSpan.Zero));
        var commonApr = CalendarOccurrenceCalculator.GetNextOccurrenceUtc(
            monthlyLast, new DateTimeOffset(2038, 4, 1, 0, 0, 0, TimeSpan.Zero));
        check(
            ToBeijingDate(leapFeb) == new DateOnly(2036, 2, 29) &&
            ToBeijingDate(commonFeb) == new DateOnly(2038, 2, 28) &&
            ToBeijingDate(commonApr) == new DateOnly(2038, 4, 30),
            $"AC1: 每月最后一天闰平年计算不符（leapFeb={leapFeb}, commonFeb={commonFeb}, commonApr={commonApr}）");

        var yearlyFeb29 = new CalendarReminderRule(
            "ac1-yfeb29",
            CalendarFrequency.Yearly,
            1,
            new DateOnly(2036, 1, 1),
            new TimeOnly(10, 0),
            new YearlyCalendarSelector(2, 29, LastDay: false));
        var leap2036 = CalendarOccurrenceCalculator.GetNextOccurrenceUtc(
            yearlyFeb29, new DateTimeOffset(2036, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var leap2040 = CalendarOccurrenceCalculator.GetNextOccurrenceUtc(yearlyFeb29, leap2036!.Value);
        check(
            ToBeijingDate(leap2036) == new DateOnly(2036, 2, 29) &&
            ToBeijingDate(leap2040) == new DateOnly(2040, 2, 29),
            $"AC1: 每年 2 月 29 日未跳过平年（2036={leap2036}, 2040={leap2040}）");

        var yearlyFebLast = new CalendarReminderRule(
            "ac1-yfeblast",
            CalendarFrequency.Yearly,
            1,
            new DateOnly(2036, 1, 1),
            new TimeOnly(10, 0),
            new YearlyCalendarSelector(2, null, LastDay: true));
        var y2036 = CalendarOccurrenceCalculator.GetNextOccurrenceUtc(
            yearlyFebLast, new DateTimeOffset(2036, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var y2037 = CalendarOccurrenceCalculator.GetNextOccurrenceUtc(yearlyFebLast, y2036!.Value);
        check(
            ToBeijingDate(y2036) == new DateOnly(2036, 2, 29) &&
            ToBeijingDate(y2037) == new DateOnly(2037, 2, 28),
            $"AC1: 每年 2 月最后一天计算不符（2036={y2036}, 2037={y2037}）");

        // 0 分钟截止前提醒 = 到点
        check(
            ReminderSchedule.TryGetCountdownRelativeScheduledUtc(BaseUtc.AddHours(2), 0, out var atDeadlineUtc) &&
            atDeadlineUtc == BaseUtc.AddHours(2) &&
            ReminderRulesEditorViewModel.Describe(new CountdownRelativeReminderRule("at0", 0)) == "截止前提醒 · 截止时提醒",
            "AC1: 倒计时 0 分钟截止前提醒未表示到点");
    }

    private static void VerifyAc2DraftBoundariesCancelFocusAndPersistenceLayers(
        string captureDirectory,
        Action<bool, string> check,
        List<string> measurements,
        List<string> capturedPaths)
    {
        var settingsPath = Path.Combine(Path.GetTempPath(), $"rules-398-ac2-{Guid.NewGuid():N}.settings.json");
        var logPath = settingsPath + ".log";
        var clock = new MutableClock(BaseUtc);
        var store = new SettingsStore(clock: clock);
        var workspace = DesktopWorkspace.Load(settingsPath, store);
        using var calendar = new HolidayCalendar(AppContext.BaseDirectory);
        MainWindow? main = null;
        try
        {
            main = new MainWindow(workspace, calendar, new DiagnosticLogger(logPath), AppContext.BaseDirectory)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20_000,
                Top = -20_000,
                Opacity = 0
            };
            main.Show();
            main.Activate();
            main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            SettleWindow(main);

            var noteText = (TextBox)main.FindName("NoteText");
            var manageRulesButton = (Button)main.FindName("ManageNoteReminderRulesButton");
            var noteSummary = (TextBlock)main.FindName("NoteReminderRulesSummary");
            var saveNoteButton = (Button)main.FindName("SaveNoteButton");

            noteText.Text = "验证草稿三层边界便签";
            SettleWindow(main);

            var due1 = ChinaStandardTime.ToBeijingTime(BaseUtc.AddDays(1));
            var due2 = due1.AddHours(2);
            var due1Edited = due1.AddHours(1);
            var dueCopied = due1.AddHours(4);
            var dueDirtyThird = due1.AddHours(6);

            string? rule1Id = null;
            string? copiedId = null;
            var layer1PersistedBeforeAccept = true;
            var singleCancelKeptOtherRules = false;
            var singleCancelRestoredFocus = false;
            var deleteRestoredFocus = false;
            var repeatKeyBlockedDuplicate = false;

            // 从真实管理窗便签入口打开规则编辑器（同步触发 Click 进入 ShowDialog 嵌套消息循环）
            Keyboard.Focus(manageRulesButton);
            SettleWindow(main);
            RunOwnedRulesEditor(main, () => manageRulesButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)), editor =>
            {
                editor.Activate();
                SettleWindow(editor);
                var saveRule = FindByAutomationId<Button>(editor, "SaveReminderRuleButton");
                var cancelEdit = FindByAutomationId<Button>(editor, "CancelReminderRuleEditButton");
                var accept = FindByAutomationId<Button>(editor, "AcceptReminderRulesButton");
                var countText = FindByAutomationId<TextBlock>(editor, "ReminderRulesCount");
                var mode = FindByAutomationId<ComboBox>(editor, "ReminderRuleMode");

                // 便签入口只允许 3 种类型（无截止前提醒）
                check(
                    mode.Items.Cast<string>().SequenceEqual(["提醒一次", "每隔一段时间", "按日历重复"]),
                    $"AC2: 便签入口规则类型不符（{string.Join(",", mode.Items.Cast<string>())}）");

                // 空列表添加 2 条规则
                SetSchedule(editor, modeIndex: 0, due1, intervalIndex: 1, customInterval: string.Empty);
                InvokeButton(editor, saveRule);
                SetSchedule(editor, modeIndex: 1, due2, intervalIndex: 1, customInterval: string.Empty);
                InvokeButton(editor, saveRule);
                check(countText.Text == "2 / 8 条", $"AC2: 添加两条规则后计数应为 2 / 8 条，实际「{countText.Text}」");

                // 重复按键防重：在 SaveReminderRuleButton 上投递 IsRepeat=true 的 Enter 不应重复添加规则
                var countBeforeRepeat = VisualDescendants<Button>(editor).Count(b => Equals(b.Content, "编辑"));
                Keyboard.Focus(saveRule);
                SettleWindow(editor);
                var repeatEnter = CreateRepeatedKeyEvent(saveRule, Key.Enter);
                saveRule.RaiseEvent(repeatEnter);
                SettleWindow(editor);
                repeatKeyBlockedDuplicate = repeatEnter.Handled &&
                    VisualDescendants<Button>(editor).Count(b => Equals(b.Content, "编辑")) == countBeforeRepeat;

                // 编辑第 1 条 -> 改动表单 -> 聚焦「取消编辑」并取消 -> 仅退出当前条、保留其余规则、焦点回表单
                var editButtons = VisualDescendants<Button>(editor).Where(b => Equals(b.Content, "编辑")).ToArray();
                rule1Id = editButtons[0].Tag as string;
                InvokeButton(editor, editButtons[0]);
                SetSchedule(editor, modeIndex: 0, due1.AddHours(5), intervalIndex: 1, customInterval: string.Empty);
                Keyboard.Focus(cancelEdit);
                SettleWindow(editor);
                InvokeButton(editor, cancelEdit);
                singleCancelKeptOtherRules = !cancelEdit.IsVisible &&
                    Equals(saveRule.Content, "添加规则") &&
                    countText.Text == "2 / 8 条" &&
                    VisualDescendants<TextBlock>(editor).Any(t => t.Text == ReminderRulesEditorViewModel.Describe(
                        new AbsoluteOnceReminderRule("chk", due1.ToUniversalTime())));
                singleCancelRestoredFocus = Keyboard.FocusedElement is not null &&
                    (ReferenceEquals(Keyboard.FocusedElement, mode) || mode.IsKeyboardFocusWithin);

                // 原位编辑第 1 条并保存 -> 保留同一 rule.Id
                var editRule1 = VisualDescendants<Button>(editor).Single(b =>
                    Equals(b.Content, "编辑") && string.Equals(b.Tag as string, rule1Id, StringComparison.Ordinal));
                InvokeButton(editor, editRule1);
                SetSchedule(editor, modeIndex: 0, due1Edited, intervalIndex: 1, customInterval: string.Empty);
                InvokeButton(editor, saveRule);
                var rule1AfterEdit = VisualDescendants<Button>(editor).Any(b =>
                    Equals(b.Content, "编辑") && string.Equals(b.Tag as string, rule1Id, StringComparison.Ordinal));
                check(rule1AfterEdit && countText.Text == "2 / 8 条", "AC2: 原位编辑未保留规则 ID 或改变了条数");

                // 复制第 1 条 -> 改时间 -> 保存副本（新 ID，共 3 条）
                var copyRule1 = VisualDescendants<Button>(editor).Single(b =>
                    Equals(b.Content, "复制") && string.Equals(b.Tag as string, rule1Id, StringComparison.Ordinal));
                InvokeButton(editor, copyRule1);
                check(Equals(saveRule.Content, "保存副本"), "AC2: 复制态提交按钮文案不是「保存副本」");
                SetSchedule(editor, modeIndex: 0, dueCopied, intervalIndex: 1, customInterval: string.Empty);
                InvokeButton(editor, saveRule);
                check(countText.Text == "3 / 8 条", $"AC2: 保存副本后计数应为 3 / 8 条，实际「{countText.Text}」");
                var idsAfterCopy = VisualDescendants<Button>(editor)
                    .Where(b => Equals(b.Content, "编辑"))
                    .Select(b => b.Tag as string)
                    .ToArray();
                copiedId = idsAfterCopy[2];
                check(!string.IsNullOrEmpty(copiedId) && copiedId != rule1Id, "AC2: 复制规则未生成新 ID");

                // 键盘聚焦第 2 条删除按钮 -> 删除 -> 剩 2 条且键盘焦点落回存活行（不丢焦点）
                var deleteButtons = VisualDescendants<Button>(editor).Where(b => Equals(b.Content, "删除")).ToArray();
                Keyboard.Focus(deleteButtons[1]);
                SettleWindow(editor);
                InvokeButton(editor, deleteButtons[1]);
                deleteRestoredFocus = countText.Text == "2 / 8 条" &&
                    Keyboard.FocusedElement is Control focusedAfterDelete &&
                    editor.IsAncestorOf(focusedAfterDelete);

                // 切入编辑第 1 条并选按周日历以便实拍编辑态（随后取消编辑，避免改掉第 1 条）
                var editForCapture = VisualDescendants<Button>(editor).First(b => Equals(b.Content, "编辑"));
                InvokeButton(editor, editForCapture);
                mode.SelectedIndex = 2; // 便签模式下按日历重复
                FindByAutomationId<ComboBox>(editor, "ReminderRuleCalendarFrequency").SelectedIndex = 1;
                SettleWindow(editor);
                capturedPaths.Add(CaptureAt144Dpi(editor, captureDirectory, "02-edit-mode-calendar-dusk-144dpi", check));
                InvokeButton(editor, cancelEdit);

                // 第 1 层边界检查：规则编辑器内已改动草稿，但磁盘与工作区记录数仍为 0
                layer1PersistedBeforeAccept = workspace.Snapshot.Settings.Notes.Count == 0 && !File.Exists(settingsPath);

                // 表单填入有效第 3 条未点「添加规则」，直接点「完成」-> 自动校验并接纳第 3 条，回传调用方
                SetSchedule(editor, modeIndex: 0, dueDirtyThird, intervalIndex: 1, customInterval: string.Empty);
                InvokeButton(editor, accept);
            });

            check(singleCancelKeptOtherRules, "AC2: 单条取消编辑未保留其余规则草稿或未退出当前条编辑");
            check(singleCancelRestoredFocus, "AC2: 键盘触发「取消编辑」后焦点丢失");
            check(deleteRestoredFocus, "AC2: 键盘删除规则行后焦点丢失");
            check(repeatKeyBlockedDuplicate, "AC2: 长按重复 Enter 未被单次提交守卫拦截");
            check(layer1PersistedBeforeAccept, "AC2: 第 1 层边界失守——仅在编辑器内保存规则时提前写盘");

            // 第 2 层边界检查：「完成」回传到主窗便签表单（摘要显示 3 条），但尚未提交记录，磁盘仍未落盘
            check(
                noteSummary.Text.Contains("3", StringComparison.Ordinal) &&
                workspace.Snapshot.Settings.Notes.Count == 0 &&
                !File.Exists(settingsPath),
                $"AC2: 第 2 层边界失守——点「完成」后摘要未更新或提前落盘（summary=「{noteSummary.Text}」, notes={workspace.Snapshot.Settings.Notes.Count}, exists={File.Exists(settingsPath)}）");

            // 验证整窗放弃三种路径（弹窗消费 Esc vs 未消费 Esc、关闭钮、底部取消钮）+ 返焦到 manageRulesButton
            foreach (var discardMode in new[] { "Esc", "CloseButton", "CancelButton" })
            {
                Keyboard.Focus(manageRulesButton);
                SettleWindow(main);
                RunOwnedRulesEditor(main, () => manageRulesButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)), editor =>
                {
                    editor.Activate();
                    SettleWindow(editor);
                    var firstDelete = VisualDescendants<Button>(editor).First(b => Equals(b.Content, "删除"));
                    InvokeButton(editor, firstDelete);
                    check(FindByAutomationId<TextBlock>(editor, "ReminderRulesCount").Text == "2 / 8 条",
                        $"AC2-{discardMode}: 删掉一条后草稿未变为 2 / 8 条");

                    if (discardMode == "Esc")
                    {
                        var mode = FindByAutomationId<ComboBox>(editor, "ReminderRuleMode");
                        mode.Focus();
                        mode.IsDropDownOpen = true;
                        SettleWindow(editor);
                        SendEscape(mode);
                        SettleWindow(editor);
                        check(editor.IsVisible && !mode.IsDropDownOpen,
                            "AC2-Esc: 下拉打开时 Esc 应只收起下拉而不关闭编辑器");
                        if (editor.IsVisible)
                        {
                            SendEscape(mode);
                            SettleWindow(editor);
                        }
                    }
                    else if (discardMode == "CloseButton")
                    {
                        InvokeButton(editor, FindByAutomationId<Button>(editor, "CloseReminderRulesEditorButton"));
                    }
                    else
                    {
                        InvokeButton(editor, FindByAutomationId<Button>(editor, "CancelReminderRulesButton"));
                    }
                });

                SettleWindow(main);
                check(
                    noteSummary.Text.Contains("3", StringComparison.Ordinal) &&
                    (manageRulesButton.IsKeyboardFocused || manageRulesButton.IsKeyboardFocusWithin),
                    $"AC2-{discardMode}: 整窗放弃后未保留原 3 条规则或焦点未归还管理规则按钮（summary=「{noteSummary.Text}」, focused={Keyboard.FocusedElement?.GetType().Name ?? "null"}）");
            }

            // 第 3 层边界检查：在主窗点击「保存便签」后才真正落盘，重开工作区核对 3 条规则与 ID
            InvokeButton(main, saveNoteButton);
            SettleWindow(main);
            var reloaded = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            var savedNote = reloaded.Snapshot.Settings.Notes.SingleOrDefault();
            check(
                savedNote is not null &&
                savedNote.ReminderRules.Count == 3 &&
                savedNote.ReminderRules.Any(r => r.Id == rule1Id) &&
                savedNote.ReminderRules.Any(r => r.Id == copiedId),
                $"AC2: 第 3 层边界失守——提交便签并重开后未持久化精确 3 条规则与 ID（count={savedNote?.ReminderRules.Count ?? -1}）");
            measurements.Add($"ac2-layers:savedRules={savedNote?.ReminderRules.Count ?? 0};rule1Kept={savedNote?.ReminderRules.Any(r => r.Id == rule1Id)};copyKept={savedNote?.ReminderRules.Any(r => r.Id == copiedId)}");
        }
        finally
        {
            if (main is not null)
            {
                CloseWindow(main);
            }
            DeleteSettingsArtifacts(settingsPath);
            if (File.Exists(logPath)) File.Delete(logPath);
        }
    }

    private static void VerifyAc3ValidationRecoveryTargetChangeAndIdentitySemantics(
        string captureDirectory,
        Action<bool, string> check,
        List<string> measurements,
        List<string> capturedPaths)
    {
        var clock = new MutableClock(BaseUtc);
        var futureBeijing = ChinaStandardTime.ToBeijingTime(BaseUtc.AddDays(2));
        var due1 = new DateTimeOffset(futureBeijing.Year, futureBeijing.Month, futureBeijing.Day, 10, 0, 0, futureBeijing.Offset);

        // 1. 直接编辑器：过去时刻、固定间隔越界、四类重复规则、第 9 条上限（+ 8/8 原位编辑允许）
        var validationEditor = CreateEditor(
            Array.Empty<ReminderRule>(),
            clock,
            countdownTargetUtc: BaseUtc.AddDays(5));
        try
        {
            ShowAndSettle(validationEditor);
            validationEditor.Activate();
            SettleWindow(validationEditor);

            var mode = FindByAutomationId<ComboBox>(validationEditor, "ReminderRuleMode");
            var firstDueDate = FindByAutomationId<DatePicker>(validationEditor, "ReminderRuleFirstDueDate");
            var firstDueTime = FindByAutomationId<TextBox>(validationEditor, "ReminderRuleFirstDueTime");
            var interval = FindByAutomationId<ComboBox>(validationEditor, "ReminderRuleInterval");
            var customInterval = FindByAutomationId<TextBox>(validationEditor, "ReminderRuleCustomInterval");
            var relativeOffset = FindByAutomationId<TextBox>(validationEditor, "ReminderRuleRelativeOffsetMinutes");
            var calFreq = FindByAutomationId<ComboBox>(validationEditor, "ReminderRuleCalendarFrequency");
            var calInterval = FindByAutomationId<TextBox>(validationEditor, "ReminderRuleCalendarInterval");
            var saveRule = FindByAutomationId<Button>(validationEditor, "SaveReminderRuleButton");
            var firstDueError = FindByAutomationId<TextBlock>(validationEditor, "ReminderRuleFirstDueError");
            var intervalError = FindByAutomationId<TextBlock>(validationEditor, "ReminderRuleIntervalError");
            var relativeError = FindByAutomationId<TextBlock>(validationEditor, "ReminderRuleRelativeOffsetError");
            var selectorError = FindByAutomationId<TextBlock>(validationEditor, "ReminderRuleCalendarSelectorError");
            var countText = FindByAutomationId<TextBlock>(validationEditor, "ReminderRulesCount");

            // a) 过去时刻拒绝 -> 保留用户输入、聚焦可修正字段、修正后只提交一次
            var past = ChinaStandardTime.ToBeijingTime(BaseUtc.AddMinutes(-15));
            SetSchedule(validationEditor, modeIndex: 0, past, intervalIndex: 1, customInterval: string.Empty);
            InvokeButton(validationEditor, saveRule);
            check(
                firstDueError.IsVisible &&
                firstDueError.Text == "首次提醒时间必须晚于当前北京时间。" &&
                firstDueTime.Text == past.ToString("HH:mm", CultureInfo.InvariantCulture) &&
                countText.Text == "0 / 8 条" &&
                (firstDueDate.IsKeyboardFocusWithin || firstDueTime.IsKeyboardFocusWithin),
                $"AC3: 过去时刻拒绝未保留输入或未聚焦字段（err=「{firstDueError.Text}」, time=「{firstDueTime.Text}」）");
            SetSchedule(validationEditor, modeIndex: 0, due1, intervalIndex: 1, customInterval: string.Empty);
            InvokeButton(validationEditor, saveRule);
            check(countText.Text == "1 / 8 条", "AC3: 修正过去时刻后未只提交一次");

            // b) 重复提醒一次规则拒绝 -> 保留输入与原规则 -> 改时间提交成功
            SetSchedule(validationEditor, modeIndex: 0, due1, intervalIndex: 1, customInterval: string.Empty);
            InvokeButton(validationEditor, saveRule);
            check(
                firstDueError.IsVisible &&
                firstDueError.Text == "不能添加重复的提醒日程。" &&
                countText.Text == "1 / 8 条",
                $"AC3: 重复绝对一次规则未被拒绝（err=「{firstDueError.Text}」, count=「{countText.Text}」）");

            // c) 固定间隔越界（1441）拒绝 -> 保留 1441 输入并聚焦 -> 改为 45 提交一次
            SetSchedule(validationEditor, modeIndex: 1, due1.AddHours(1), intervalIndex: 3, customInterval: "1441");
            InvokeButton(validationEditor, saveRule);
            check(
                intervalError.IsVisible &&
                intervalError.Text == "自定义提醒必须是 1 到 1440 分钟。" &&
                customInterval.Text == "1441" &&
                customInterval.IsKeyboardFocusWithin &&
                countText.Text == "1 / 8 条",
                $"AC3: 固定间隔越界 1441 未保留输入或未聚焦（err=「{intervalError.Text}」, val=「{customInterval.Text}」）");
            customInterval.Text = "45";
            SettleWindow(validationEditor);
            InvokeButton(validationEditor, saveRule);
            check(countText.Text == "2 / 8 条", "AC3: 修正固定间隔后未只提交一次");

            // d) 倒计时相对提醒（0 分钟）+ 重复 0 分钟拒绝
            mode.SelectedIndex = 2;
            relativeOffset.Text = "0";
            SettleWindow(validationEditor);
            InvokeButton(validationEditor, saveRule);
            check(countText.Text == "3 / 8 条", "AC3: 0 分钟截止前提醒添加失败");
            mode.SelectedIndex = 2;
            relativeOffset.Text = "0";
            SettleWindow(validationEditor);
            InvokeButton(validationEditor, saveRule);
            check(
                relativeError.IsVisible &&
                relativeError.Text == "不能添加重复的提醒日程。" &&
                relativeOffset.Text == "0" &&
                relativeOffset.IsKeyboardFocusWithin &&
                countText.Text == "3 / 8 条",
                $"AC3: 重复截止前提醒未被拒绝或未聚焦（err=「{relativeError.Text}」）");

            // e) 按日历重复（每日）+ 重复每日规则拒绝并聚焦重复周期
            mode.SelectedIndex = 3;
            calFreq.SelectedIndex = 0;
            calInterval.Text = "1";
            firstDueDate.SelectedDate = due1.Date;
            firstDueTime.Text = "09:15";
            SettleWindow(validationEditor);
            InvokeButton(validationEditor, saveRule);
            check(countText.Text == "4 / 8 条", "AC3: 日历每日规则添加失败");
            mode.SelectedIndex = 3;
            calFreq.SelectedIndex = 0;
            calInterval.Text = "1";
            firstDueDate.SelectedDate = due1.Date;
            firstDueTime.Text = "09:15";
            SettleWindow(validationEditor);
            InvokeButton(validationEditor, saveRule);
            check(
                selectorError.IsVisible &&
                selectorError.Text == "不能添加重复的提醒日程。" &&
                calFreq.IsKeyboardFocusWithin &&
                countText.Text == "4 / 8 条",
                $"AC3: 重复日历每日规则未被拒绝或未聚焦（err=「{selectorError.Text}」）");
        }
        finally
        {
            CloseWindow(validationEditor);
        }

        // 2. 第 9 条上限（含直接添加、复制与 8/8 原位编辑允许保留 ID）+ 144 DPI 错误态实拍
        var eightRules = CreateEightMixedRules(BaseUtc);
        var capEditor = CreateEditor(eightRules, clock, countdownTargetUtc: BaseUtc.AddDays(20));
        try
        {
            ShowAndSettle(capEditor);
            capEditor.Activate();
            SettleWindow(capEditor);

            var saveRule = FindByAutomationId<Button>(capEditor, "SaveReminderRuleButton");
            var collectionError = FindByAutomationId<TextBlock>(capEditor, "ReminderRuleCollectionError");
            var countText = FindByAutomationId<TextBlock>(capEditor, "ReminderRulesCount");
            var ninthDue = due1.AddDays(9);

            // 直接添加第 9 条拒绝，保留输入、保留 8 条、聚焦提交按钮
            SetSchedule(capEditor, modeIndex: 0, ninthDue, intervalIndex: 1, customInterval: string.Empty);
            InvokeButton(capEditor, saveRule);
            check(
                collectionError.IsVisible &&
                collectionError.Text == "每条记录最多只能包含 8 条提醒规则。" &&
                countText.Text == "8 / 8 条" &&
                FindByAutomationId<TextBox>(capEditor, "ReminderRuleFirstDueTime").Text == ninthDue.ToString("HH:mm", CultureInfo.InvariantCulture) &&
                saveRule.IsKeyboardFocusWithin,
                $"AC3: 第 9 条上限未拒绝、未保留输入或未聚焦（err=「{collectionError.Text}」, count=「{countText.Text}」）");
            capturedPaths.Add(CaptureAt144Dpi(capEditor, captureDirectory, "03-ninth-rule-error-dusk-144dpi", check));

            // 8/8 状态下复制第 1 条再保存副本也应被第 9 条上限拒绝
            var copyFirst = VisualDescendants<Button>(capEditor).First(b => Equals(b.Content, "复制"));
            InvokeButton(capEditor, copyFirst);
            SetSchedule(capEditor, modeIndex: 0, ninthDue.AddHours(1), intervalIndex: 1, customInterval: string.Empty);
            InvokeButton(capEditor, saveRule);
            check(
                collectionError.IsVisible &&
                collectionError.Text == "每条记录最多只能包含 8 条提醒规则。" &&
                countText.Text == "8 / 8 条",
                "AC3: 8/8 状态下复制保存第 9 条未被拒绝");

            // 8/8 状态下原位编辑第 1 条允许成功并保留原 ID
            InvokeButton(capEditor, FindByAutomationId<Button>(capEditor, "CancelReminderRuleEditButton"));
            var editFirst = VisualDescendants<Button>(capEditor).First(b => Equals(b.Content, "编辑"));
            var firstId = editFirst.Tag as string;
            InvokeButton(capEditor, editFirst);
            SetSchedule(capEditor, modeIndex: 0, ninthDue.AddHours(2), intervalIndex: 1, customInterval: string.Empty);
            InvokeButton(capEditor, saveRule);
            check(
                !collectionError.IsVisible &&
                countText.Text == "8 / 8 条" &&
                VisualDescendants<Button>(capEditor).Any(b => Equals(b.Content, "编辑") && Equals(b.Tag, firstId)),
                "AC3: 8/8 状态下原位编辑已有规则失败或篡改了规则 ID");
        }
        finally
        {
            CloseWindow(capEditor);
        }

        // 3. 真实管理窗倒计时入口：修改目标时刻导致已有提前提醒失效 -> 拒绝并保留输入/原记录/原规则/历史语义 -> 修正后只提交一次 -> 重开核对下一次计划与身份
        var settingsPath = Path.Combine(Path.GetTempPath(), $"rules-398-ac3-{Guid.NewGuid():N}.settings.json");
        var logPath = settingsPath + ".log";
        var originalTargetUtc = BaseUtc.AddHours(2); // 11:00 北京
        const string relRuleId = "cd-398-rel-id";
        const string absRuleId = "cd-398-abs-id";
        var fixedFirstDueUtc = BaseUtc.AddMinutes(-30); // 08:30 北京（已送达并确认的历史周期，下一周期 09:30）
        var preservedHandledUtc = fixedFirstDueUtc;
        var preservedOccurrenceKey = new ReminderOccurrenceKey(absRuleId, preservedHandledUtc).ToString();
        var preservedState = new ReminderRuleState(
            absRuleId,
            preservedHandledUtc,
            preservedOccurrenceKey,
            preservedOccurrenceKey);
        var initialSettings = CountdownSettings.Empty with
        {
            Countdowns =
            [
                new CountdownRecord(
                    "cd-398-target",
                    "目标改早提前提醒校验",
                    originalTargetUtc,
                    Array.Empty<string>(),
                    [
                        new CountdownRelativeReminderRule(relRuleId, 90),
                        new FixedIntervalReminderRule(absRuleId, fixedFirstDueUtc, new ReminderInterval(60))
                    ])
            ],
            ReminderStates = new Dictionary<string, ReminderRuleState>(StringComparer.OrdinalIgnoreCase)
            {
                [absRuleId] = preservedState
            }
        };
        var store = new SettingsStore(clock: clock);
        store.Save(settingsPath, initialSettings);
        var workspace = DesktopWorkspace.Load(settingsPath, store);
        using var calendar = new HolidayCalendar(AppContext.BaseDirectory);
        MainWindow? main = null;
        try
        {
            main = new MainWindow(workspace, calendar, new DiagnosticLogger(logPath), AppContext.BaseDirectory)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20_000,
                Top = -20_000,
                Opacity = 0
            };
            main.Show();
            main.Activate();
            main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
            SettleWindow(main);

            var editCountdown = VisualDescendants<Button>(main).Single(button =>
                Equals(button.Content, "编辑") && Equals(button.Tag, "cd-398-target"));
            InvokeButton(main, editCountdown);
            SettleWindow(main);

            // 先从倒计时入口「自定义提醒」单选打开规则编辑器 -> 改草稿后 Esc 取消 -> 原规则不变且返焦单选
            var customRadio = (RadioButton)main.FindName("CountdownReminderCustomRadio");
            Keyboard.Focus(customRadio);
            SettleWindow(main);
            RunOwnedRulesEditor(main, () => customRadio.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)), editor =>
            {
                editor.Activate();
                SettleWindow(editor);
                var mode = FindByAutomationId<ComboBox>(editor, "ReminderRuleMode");
                check(
                    mode.Items.Cast<string>().SequenceEqual(["提醒一次", "每隔一段时间", "截止前提醒", "按日历重复"]),
                    $"AC3: 倒计时入口规则类型不符（{string.Join(",", mode.Items.Cast<string>())}）");
                InvokeButton(editor, VisualDescendants<Button>(editor).First(b => Equals(b.Content, "删除")));
                SendEscape(mode);
                SettleWindow(editor);
            });
            SettleWindow(main);
            check(
                customRadio.IsKeyboardFocused || customRadio.IsKeyboardFocusWithin,
                $"AC3: 倒计时入口取消规则编辑器后焦点未归还自定义提醒单选（focused={Keyboard.FocusedElement?.GetType().Name ?? "null"}）");

            // 把倒计时目标改早到 now + 60m（10:00 北京，目标本身合法未来，但提前 90 分钟 = 08:30 <= 09:00 失效）
            var countdownTime = (TextBox)main.FindName("CountdownTime");
            var countdownTimeError = (TextBlock)main.FindName("CountdownTimeError");
            var countdownMessage = (TextBlock)main.FindName("CountdownMessage");
            var saveCountdown = (Button)main.FindName("SaveCountdownButton");
            countdownTime.Text = ChinaStandardTime.ToBeijingTime(BaseUtc.AddMinutes(60))
                .ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            SettleWindow(main);
            InvokeButton(main, saveCountdown);
            SettleWindow(main);

            var afterRejectMemory = workspace.Snapshot.Settings.Countdowns.Single(c => c.Id == "cd-398-target");
            var afterRejectDisk = store.Load(settingsPath).Settings;
            var diskAfterReject = afterRejectDisk.Countdowns.Single(c => c.Id == "cd-398-target");
            check(
                countdownTimeError.IsVisible &&
                countdownTimeError.Text.Contains("倒计时相对提醒时间必须晚于当前北京时间", StringComparison.Ordinal) &&
                countdownMessage.Text.Contains("倒计时相对提醒时间必须晚于当前北京时间", StringComparison.Ordinal) &&
                countdownTime.IsKeyboardFocusWithin &&
                countdownTime.Text == "10:00:00" &&
                afterRejectMemory.TargetUtc == originalTargetUtc &&
                diskAfterReject.TargetUtc == originalTargetUtc &&
                diskAfterReject.ReminderRules.Select(r => r.Id).SequenceEqual([relRuleId, absRuleId]) &&
                Equals(afterRejectDisk.ReminderStates[absRuleId], preservedState),
                $"AC3: 改目标致提前提醒失效时未按合同拒绝并保留输入/原记录/原规则/历史状态（err=「{countdownTimeError.Text}」, time=「{countdownTime.Text}」, focused={countdownTime.IsKeyboardFocusWithin}）");

            // 修正目标到 now + 3h（12:00 北京，派生提前 90 分钟 = 10:30 北京 > 09:00）-> 只提交一次
            var correctedTargetUtc = BaseUtc.AddHours(3);
            countdownTime.Text = ChinaStandardTime.ToBeijingTime(correctedTargetUtc)
                .ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            SettleWindow(main);
            InvokeButton(main, saveCountdown);
            SettleWindow(main);

            // 重开加载核对下一次计划时刻、稳定规则 ID 与未动规则历史语义
            var reloaded = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            var savedCountdown = reloaded.Snapshot.Settings.Countdowns.Single(c => c.Id == "cd-398-target");
            var derivedOk = ReminderSchedule.TryGetCountdownRelativeScheduledUtc(
                savedCountdown.TargetUtc, 90, out var derivedNextUtc);
            var preservedAfterSave = reloaded.Snapshot.Settings.ReminderStates.TryGetValue(absRuleId, out var finalAbsState) &&
                Equals(finalAbsState, preservedState);
            check(
                savedCountdown.TargetUtc == correctedTargetUtc &&
                savedCountdown.ReminderRules.Count == 2 &&
                savedCountdown.ReminderRules.Select(r => r.Id).SequenceEqual([relRuleId, absRuleId]) &&
                derivedOk &&
                derivedNextUtc == BaseUtc.AddMinutes(90) &&
                preservedAfterSave,
                $"AC3: 修正保存并重开后目标/规则ID/下一次计划/历史状态不符（target={savedCountdown.TargetUtc}, derived={derivedNextUtc}, preserved={preservedAfterSave}）");
            measurements.Add($"ac3-target-recovery:target={savedCountdown.TargetUtc:O};nextRel={derivedNextUtc:O};idsPreserved=true;historyPreserved={preservedAfterSave}");
        }
        finally
        {
            if (main is not null)
            {
                CloseWindow(main);
            }
            DeleteSettingsArtifacts(settingsPath);
            if (File.Exists(logPath)) File.Delete(logPath);
        }
    }

    private static void VerifyAc4MinimumSize560x300ReachabilityAndFixedChrome(
        string captureDirectory,
        Action<bool, string> check,
        List<string> measurements,
        List<string> capturedPaths)
    {
        var clock = new FixedClock(BaseUtc);
        var eightRules = CreateEightMixedRules(BaseUtc);
        var editor = CreateEditor(eightRules, clock, countdownTargetUtc: BaseUtc.AddDays(20));
        try
        {
            ShowAndSettle(editor);
            var editWeekly = VisualDescendants<Button>(editor).Single(button =>
                Equals(button.Content, "编辑") && Equals(button.Tag, "rule-398-6"));
            InvokeButton(editor, editWeekly);

            editor.SizeToContent = SizeToContent.Manual;
            editor.Width = 560;
            editor.Height = 300;
            SettleWindow(editor);

            check(
                Math.Abs(editor.ActualWidth - 560) <= GeometryTolerance &&
                Math.Abs(editor.ActualHeight - 300) <= GeometryTolerance,
                $"AC4: 最小尺寸未精确到达 560x300（actual={editor.ActualWidth:0.##}x{editor.ActualHeight:0.##}）");

            var header = editor.DragHeader;
            var countBadge = FindByAutomationId<Border>(editor, "ReminderRulesCountBadge");
            var closeButton = FindByAutomationId<Button>(editor, "CloseReminderRulesEditorButton");
            var accept = FindByAutomationId<Button>(editor, "AcceptReminderRulesButton");
            var cancel = FindByAutomationId<Button>(editor, "CancelReminderRulesButton");
            var listScroller = FindScrollerByName(editor, "已配置提醒规则");
            var formScroller = FindScrollerByName(editor, "提醒规则表单");

            var headerRect0 = Bounds(header, editor);
            var badgeRect0 = Bounds(countBadge, editor);
            var closeRect0 = Bounds(closeButton, editor);
            var acceptRect0 = Bounds(accept, editor);
            var cancelRect0 = Bounds(cancel, editor);

            check(
                listScroller.ScrollableHeight > 0.5 && formScroller.ScrollableHeight > 0.5,
                $"AC4: 560x300 下列表与表单未各自进入纵向滚动（listScroll={listScroller.ScrollableHeight:0.##}, formScroll={formScroller.ScrollableHeight:0.##}）");

            capturedPaths.Add(CaptureAt144Dpi(editor, captureDirectory, "04-min-size-560x300-dusk-144dpi", check));

            // 滚动列表首末条 + 表单全部关键输入与按钮，核对顶栏和底栏绝对固定且所有项可见可命中
            var ruleEdits = VisualDescendants<Button>(listScroller)
                .Where(b => Equals(b.Content, "编辑"))
                .ToArray();
            var targets = new List<(string Label, Control Control)>
            {
                ("首条规则编辑", ruleEdits.First()),
                ("末条规则编辑", ruleEdits.Last()),
                ("规则类型", FindByAutomationId<ComboBox>(editor, "ReminderRuleMode")),
                ("开始日期", FindByAutomationId<DatePicker>(editor, "ReminderRuleFirstDueDate")),
                ("本地时刻", FindByAutomationId<TextBox>(editor, "ReminderRuleFirstDueTime")),
                ("重复周期", FindByAutomationId<ComboBox>(editor, "ReminderRuleCalendarFrequency")),
                ("每隔几个周期", FindByAutomationId<TextBox>(editor, "ReminderRuleCalendarInterval")),
                ("星期一", FindByAutomationId<CheckBox>(editor, "ReminderRuleCalendarWeekdayMonday")),
                ("星期日", FindByAutomationId<CheckBox>(editor, "ReminderRuleCalendarWeekdaySunday")),
                ("保存修改", FindByAutomationId<Button>(editor, "SaveReminderRuleButton")),
                ("取消编辑", FindByAutomationId<Button>(editor, "CancelReminderRuleEditButton"))
            };

            foreach (var (label, control) in targets)
            {
                control.BringIntoView();
                SettleWindow(editor);
                check(
                    RectClose(Bounds(header, editor), headerRect0) &&
                    RectClose(Bounds(countBadge, editor), badgeRect0) &&
                    RectClose(Bounds(closeButton, editor), closeRect0) &&
                    RectClose(Bounds(accept, editor), acceptRect0) &&
                    RectClose(Bounds(cancel, editor), cancelRect0),
                    $"AC4: 560x300 滚到「{label}」时顶栏或底栏发生漂移");
                check(
                    IsVisibleAndHittableInsideClips(editor, control),
                    $"AC4: 560x300 滚到「{label}」后被裁切或不可命中（bounds={Bounds(control, editor)}）");
            }

            measurements.Add(FormattableString.Invariant(
                $"ac4-min-560x300:size={editor.ActualWidth:0.##}x{editor.ActualHeight:0.##};header={headerRect0.Top:0.##}..{headerRect0.Bottom:0.##};footer={acceptRect0.Top:0.##}..{acceptRect0.Bottom:0.##};listScroll={listScroller.ScrollableHeight:0.##};formScroll={formScroller.ScrollableHeight:0.##}"));
        }
        finally
        {
            CloseWindow(editor);
        }
    }

    private static ReminderRule[] CreateEightMixedRules(DateTimeOffset nowUtc)
    {
        var startDate = DateOnly.FromDateTime(ChinaStandardTime.ToBeijingTime(nowUtc).Date).AddDays(1);
        return
        [
            new AbsoluteOnceReminderRule("rule-398-1", nowUtc.AddDays(1)),
            new AbsoluteOnceReminderRule("rule-398-2", nowUtc.AddDays(2).AddHours(1)),
            new FixedIntervalReminderRule("rule-398-3", nowUtc.AddHours(2), new ReminderInterval(30)),
            new CountdownRelativeReminderRule("rule-398-4", 0),
            new CountdownRelativeReminderRule("rule-398-5", 30),
            new CalendarReminderRule(
                "rule-398-6",
                CalendarFrequency.Weekly,
                1,
                startDate,
                new TimeOnly(9, 0),
                new WeeklyCalendarSelector([DayOfWeek.Monday, DayOfWeek.Thursday])),
            new CalendarReminderRule(
                "rule-398-7",
                CalendarFrequency.Monthly,
                1,
                startDate,
                new TimeOnly(18, 0),
                new MonthlyCalendarSelector(null, true)),
            new CalendarReminderRule(
                "rule-398-8",
                CalendarFrequency.Yearly,
                1,
                startDate,
                new TimeOnly(9, 30),
                new YearlyCalendarSelector(8, 15, false))
        ];
    }

    private static ReminderRulesEditorWindow CreateEditor(
        IReadOnlyList<ReminderRule> rules,
        IClock clock,
        DateTimeOffset? countdownTargetUtc = null,
        DiagnosticLogger? logger = null,
        string? assetRoot = null)
    {
        return new ReminderRulesEditorWindow(
            rules,
            clock,
            countdownTargetUtc: countdownTargetUtc,
            logger: logger,
            assetRoot: assetRoot)
        {
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20_000,
            Top = -20_000,
            Opacity = 0,
            Topmost = false
        };
    }

    private static void RunOwnedRulesEditor(
        Window owner,
        Action triggerOpen,
        Action<ReminderRulesEditorWindow> interact)
    {
        Exception? modalException = null;
        owner.Dispatcher.BeginInvoke(new Action(() =>
        {
            var editor = Application.Current.Windows
                .OfType<ReminderRulesEditorWindow>()
                .Single(window => ReferenceEquals(window.Owner, owner));
            try
            {
                SettleWindow(editor);
                interact(editor);
            }
            catch (Exception exception)
            {
                modalException = exception;
                if (editor.IsVisible)
                {
                    editor.Close();
                }
            }
        }));
        triggerOpen();
        if (modalException is not null)
        {
            throw new InvalidOperationException("管理窗入口规则编辑器交互异常。", modalException);
        }
    }

    private static string CaptureAt144Dpi(
        Window window,
        string directory,
        string name,
        Action<bool, string> check)
    {
        if (!MinminCountdown.ValidationReport.ShouldCaptureAuxiliaryEvidence()) return string.Empty;
        var originalOpacity = window.Opacity;
        try
        {
            window.Opacity = 1;
            SettleWindow(window);
            var root = (FrameworkElement)window.Content;
            var scale = CaptureDpi / 96.0;
            var widthPx = Math.Max(1, (int)Math.Ceiling(root.ActualWidth * scale));
            var heightPx = Math.Max(1, (int)Math.Ceiling(root.ActualHeight * scale));
            var bitmap = new RenderTargetBitmap(widthPx, heightPx, CaptureDpi, CaptureDpi, PixelFormats.Pbgra32);
            bitmap.Render(root);
            bitmap.Freeze();
            var fullPath = Path.Combine(directory, $"{name}.png");
            using var stream = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.None);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            encoder.Save(stream);
            check(File.Exists(fullPath) && new FileInfo(fullPath).Length > 0, $"实拍输出失败：{fullPath}");
            return fullPath;
        }
        finally
        {
            window.Opacity = originalOpacity;
            SettleWindow(window);
        }
    }

    private static string CreateCaptureDirectory()
    {
        var root = Environment.GetEnvironmentVariable("MINMIN_COUNTDOWN_VISUAL_SOURCE_ROOT");
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            root = Directory.GetCurrentDirectory();
        }

        var directory = Path.Combine(
            Path.GetFullPath(root),
            "logs",
            "ui-captures",
            $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfff}-rules-editor-398");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static bool IsVisibleAndHittableInsideClips(Window window, Control control)
    {
        var bounds = Bounds(control, window);
        var viewport = new Rect(window.RenderSize);
        for (var parent = VisualTreeHelper.GetParent(control); parent is not null && parent != window;
             parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is FrameworkElement clip && (clip is ScrollContentPresenter || clip.ClipToBounds))
            {
                viewport.Intersect(Bounds(clip, window));
            }
        }

        if (!viewport.IsEmpty)
        {
            viewport.Inflate(GeometryTolerance, GeometryTolerance);
        }

        var center = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
        return control.IsVisible &&
            control.IsEnabled &&
            bounds.Width > 0 &&
            bounds.Height > 0 &&
            viewport.Contains(bounds) &&
            window.InputHitTest(center) is Visual hit &&
            (hit == control || control.IsAncestorOf(hit));
    }

    private static bool RectClose(Rect a, Rect b) =>
        Math.Abs(a.Left - b.Left) <= GeometryTolerance &&
        Math.Abs(a.Top - b.Top) <= GeometryTolerance &&
        Math.Abs(a.Right - b.Right) <= GeometryTolerance &&
        Math.Abs(a.Bottom - b.Bottom) <= GeometryTolerance;

    private static bool BrushEquals(object? actual, object? expected) =>
        ReferenceEquals(actual, expected) ||
        (actual is SolidColorBrush a && expected is SolidColorBrush b && a.Color == b.Color);

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }

    private static DateOnly ToBeijingDate(DateTimeOffset? utc) =>
        DateOnly.FromDateTime(ChinaStandardTime.ToBeijingTime(utc!.Value).Date);

    private static void SetSchedule(
        ReminderRulesEditorWindow editor,
        int modeIndex,
        DateTimeOffset dueBeijing,
        int intervalIndex,
        string customInterval)
    {
        FindByAutomationId<ComboBox>(editor, "ReminderRuleMode").SelectedIndex = modeIndex;
        FindByAutomationId<DatePicker>(editor, "ReminderRuleFirstDueDate").SelectedDate = dueBeijing.Date;
        FindByAutomationId<TextBox>(editor, "ReminderRuleFirstDueTime").Text =
            dueBeijing.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (modeIndex == 1)
        {
            FindByAutomationId<ComboBox>(editor, "ReminderRuleInterval").SelectedIndex = intervalIndex;
            FindByAutomationId<TextBox>(editor, "ReminderRuleCustomInterval").Text = customInterval;
        }

        SettleWindow(editor);
    }

    private static void SendEscape(UIElement target) => InputManager.Current.ProcessInput(new KeyEventArgs(
        Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, Environment.TickCount, Key.Escape)
    {
        RoutedEvent = Keyboard.PreviewKeyDownEvent,
        Source = target
    });

    private static KeyEventArgs CreateRepeatedKeyEvent(UIElement target, Key key)
    {
        var args = new KeyEventArgs(
            Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(target)!,
            Environment.TickCount,
            key)
        {
            RoutedEvent = UIElement.PreviewKeyDownEvent,
            Source = target
        };
        var field = typeof(KeyEventArgs).GetField("_isRepeat", BindingFlags.Instance | BindingFlags.NonPublic);
        field?.SetValue(args, true);
        return args;
    }

    private static ScrollViewer FindScrollerByName(Window window, string name) =>
        VisualDescendants<ScrollViewer>(window)
            .Single(scroll => string.Equals(AutomationProperties.GetName(scroll), name, StringComparison.Ordinal));

    private static T FindByAutomationId<T>(DependencyObject root, string automationId)
        where T : DependencyObject =>
        VisualDescendants<T>(root)
            .Single(element => string.Equals(
                AutomationProperties.GetAutomationId(element),
                automationId,
                StringComparison.Ordinal));

    private static int CountPaletteChangedSubscribers()
    {
        var field = typeof(ApplicationTheme).GetField(
            nameof(ApplicationTheme.PaletteChanged),
            BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("找不到 ApplicationTheme.PaletteChanged 事件字段。");
        return field.GetValue(null) is Delegate multicast
            ? multicast.GetInvocationList().Length
            : 0;
    }

    private static void ShowAndSettle(Window window)
    {
        window.Show();
        SettleWindow(window);
    }

    private static void SettleWindow(Window window)
    {
        for (var pass = 0; pass < 3; pass++)
        {
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
        }
    }

    private static void CloseWindow(Window window)
    {
        window.Close();
        WindowValidationInput.Pump(window.Dispatcher);
    }

    private static void InvokeButton(Window window, Button button)
    {
        if (!WindowValidationInput.InvokeButton(button))
        {
            throw new InvalidOperationException(
                $"按钮「{AutomationProperties.GetAutomationId(button)}/{button.Content}」不支持真实 Invoke。");
        }

        SettleWindow(window);
    }

    private static void DeleteSettingsArtifacts(string settingsPath)
    {
        foreach (var suffix in new[] { "", ".tmp", ".backup1", ".backup1.tmp", ".backup2", ".backup2.tmp" })
        {
            var file = settingsPath + suffix;
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
    }
}
