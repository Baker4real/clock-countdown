using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;
using WpfCalendar = System.Windows.Controls.Calendar;

namespace MinminCountdown.WindowVerification;

// #397：日历选日与时间键入跨编辑入口一致验收（稿 11、16、25 · 故事 12、18、19、33）。
// 覆盖：倒计时与便签（底部新增与原位编辑）双入口文本/箭头展开同一日历、选日收起返焦、
// 月 7×6 / 年与十年 3×4 网格、今天细圈/选中实底/悬停有别与高对比往返、跨年/闰日/最长日期不截字、
// 月份与视图导航可朗读、HH:mm:ss 键入与逐段步进、便签日期独立于提醒与无日期不伪造、
// 无效日期/时间原位报错与清除、Esc 优先收日历返焦、864/720/144 DPI 实拍与 ≥ 32×30 DIP 实测、全交互不丢草稿。
internal static class MainCalendarAndTimeInputScenario
{
    private const double GeometryTolerance = 0.5;
    private const double MinDayCellWidth = 32.0;
    private const double MinDayCellHeight = 30.0;

    // 2026-07-17 16:31:24 +08:00（北京时间），对齐稿 11 / 16 / 25
    private static readonly DateTimeOffset BaseUtc = new(2026, 7, 17, 8, 31, 24, TimeSpan.Zero);

    private static readonly ApplicationTheme.SystemContrastPalette HighContrastPalette = new(
        Window: Color.FromRgb(8, 12, 20),
        WindowText: Colors.White,
        Control: Color.FromRgb(22, 28, 40),
        ControlText: Colors.White,
        Highlight: Colors.Yellow,
        HighlightText: Colors.Black,
        GrayText: Colors.Silver);

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme, string? assetRoot = null)
    {
        var path = Path.Combine(Path.GetTempPath(), $"calendar-time-input-{Guid.NewGuid():N}.settings.json");
        var output = Directory.CreateDirectory(Path.Combine(
            "logs",
            "ui-captures",
            $"{DateTime.UtcNow:yyyyMMddTHHmmssfffffffZ}-main-calendar-time-input"));
        var effectiveAssetRoot = assetRoot ?? AppContext.BaseDirectory;
        var failures = new List<string>();
        var measurements = new List<string>();
        var capturedPaths = new List<string>();

        void Check(bool condition, string message)
        {
            if (!condition)
            {
                failures.Add(message);
            }
        }

        MainWindow? main = null;
        try
        {
            var clock = new MutableClock(BaseUtc);
            var store = new SettingsStore(clock: clock);
            var workspace = DesktopWorkspace.Load(path, store);

            var lifeTag = CreateTag(workspace, "生活", "#FEF5DC");
            var workTag = CreateTag(workspace, "工作", "#E0DAF1");

            // 预置倒计时与便签（含带双提醒规则便签与历史无日期便签）
            Apply(workspace, new SaveCountdownChange(
                null,
                "周末去看海",
                CountdownFormatting.ToUtc(new DateTime(2026, 7, 19), 9, 0, 0),
                [lifeTag.Id],
                [new AbsoluteOnceReminderRule("r397-cd-1", CountdownFormatting.ToUtc(new DateTime(2026, 7, 19), 9, 0, 0))]),
                Application.Current.Dispatcher);
            Apply(workspace, new SaveCountdownChange(
                null,
                "插画展闭幕",
                CountdownFormatting.ToUtc(new DateTime(2026, 7, 26), 18, 0, 0),
                [workTag.Id],
                Array.Empty<ReminderRule>()),
                Application.Current.Dispatcher);

            var noteOnceUtc = new DateTimeOffset(2026, 7, 17, 9, 45, 0, TimeSpan.Zero); // 17:45 北京时间
            var noteOnceRule = new AbsoluteOnceReminderRule("r397-note-once", noteOnceUtc);
            var noteCalRule = new CalendarReminderRule(
                "r397-note-cal",
                CalendarFrequency.Daily,
                1,
                new DateOnly(2026, 7, 18),
                new TimeOnly(9, 30),
                new DailyCalendarSelector());

            Apply(workspace, new SaveNoteChange(
                null,
                "回家路上取冲洗好的照片。",
                new DateTime(2026, 7, 17),
                false,
                [lifeTag.Id],
                [noteOnceRule, noteCalRule]),
                Application.Current.Dispatcher);
            Apply(workspace, new SaveNoteChange(
                null,
                "把海边的录音整理成一个夏日歌单。",
                null,
                false,
                [workTag.Id],
                Array.Empty<ReminderRule>()),
                Application.Current.Dispatcher);

            using var calendar = new HolidayCalendar(effectiveAssetRoot);
            using var monitor = MonitorWorkAreaResolver.OverrideForValidation(
                new MonitorWorkArea(new Rect(0, 0, 1920, 1032), 1, 1));

            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                main = CreateMainWindow(workspace, calendar, path + ".jsonl", effectiveAssetRoot);
                using var tracking = ValidationExercises.OverrideWindowTrackingCapacityForValidation(main, new Size(3840, 2160));
                main.Width = 864;
                main.Height = 1000;
                main.Show();
                main.Activate();
                main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
                SettleLayout(main);

                var root = (FrameworkElement)main.Content;
                string Capture(string id, Popup? openPopup = null, double dpi = 96.0)
                {
                    var file = CaptureFrame(root, openPopup, output.FullName, id, dpi, Check);
                    capturedPaths.Add(file);
                    return file;
                }

                VerifyCalendarPopupPlacementMath(Check, measurements);

                VerifyAc1CalendarOpenThreeViewsThreeStatesAndNavigation(
                    main,
                    workspace,
                    theme,
                    root,
                    Check,
                    measurements,
                    Capture);

                VerifyAc2TimeInputNoteIndependenceErrorsAndEscape(
                    main,
                    workspace,
                    path,
                    clock,
                    noteOnceUtc,
                    root,
                    Check,
                    measurements,
                    Capture);

                VerifyAc3CrossSizeAndDraftPreservation(
                    main,
                    workspace,
                    theme,
                    clock,
                    lifeTag,
                    workTag,
                    root,
                    Check,
                    measurements,
                    Capture);

                main.Close();
                WindowValidationInput.Pump(main.Dispatcher);
                main = null;

                // 独立 144 DPI（WM_DPICHANGED 1.5x）验证与实拍
                VerifyAc3HighDpiWindow(
                    theme,
                    workspace,
                    calendar,
                    clock,
                    path + ".dpi.jsonl",
                    effectiveAssetRoot,
                    output.FullName,
                    Check,
                    measurements,
                    capturedPaths);
            }

            File.WriteAllLines(Path.Combine(output.FullName, "measurements.txt"), measurements);
            File.WriteAllLines(Path.Combine(output.FullName, "captures.txt"), capturedPaths);
            File.WriteAllLines(
                Path.Combine(output.FullName, "summary.txt"),
                failures.Count == 0 ? ["PASS"] : failures);

            Console.Error.WriteLine($"MAIN_CALENDAR_TIME_INPUT_DIR={output.FullName}");
            foreach (var line in measurements)
            {
                Console.Error.WriteLine($"MAIN_CALENDAR_TIME_INPUT_METRIC: {line}");
            }

            return (failures.Count == 0, string.Join(" | ", failures));
        }
        finally
        {
            if (main is not null)
            {
                main.Close();
                WindowValidationInput.Pump(main.Dispatcher);
            }

            theme.Apply();
            DeleteSettingsFiles(path);
            foreach (var log in new[] { path + ".jsonl", path + ".dpi.jsonl" })
            {
                if (File.Exists(log))
                {
                    File.Delete(log);
                }
            }
        }
    }

    private static void VerifyAc1CalendarOpenThreeViewsThreeStatesAndNavigation(
        MainWindow main,
        DesktopWorkspace workspace,
        ApplicationTheme theme,
        FrameworkElement root,
        Action<bool, string> check,
        List<string> measurements,
        Func<string, Popup?, double, string> capture)
    {
        var countdownDate = Required<WpfUiDatePicker>(main, "CountdownDate");
        var countdownRows = Required<StackPanel>(main, "CountdownRows");
        var cancelCountdown = Required<Button>(main, "CancelCountdownEdit");
        var noteDate = Required<WpfUiDatePicker>(main, "NoteDate");
        var activeNoteRows = Required<StackPanel>(main, "ActiveNoteRows");
        var cancelNote = Required<Button>(main, "CancelNoteEdit");

        // 1) 四个编辑入口（倒计时底部新增、倒计时原位编辑、便签底部新增、便签原位编辑）均支持文本区与下拉按钮打开同一日历，选日后收起并返焦
        main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
        SettleLayout(main);
        VerifyDualTriggerAndFocusReturn(main, countdownDate, "倒计时-底部新增", new DateTime(2026, 7, 19), check);

        var cdEditButton = VisualDescendants<Button>(countdownRows).First(b => Equals(b.Content, "编辑"));
        cdEditButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        VerifyDualTriggerAndFocusReturn(main, countdownDate, "倒计时-原位编辑", new DateTime(2026, 7, 19), check);
        cancelCountdown.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);

        main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
        SettleLayout(main);
        VerifyDualTriggerAndFocusReturn(main, noteDate, "便签-底部新增", new DateTime(2026, 7, 17), check);

        var noteEditButton = VisualDescendants<Button>(activeNoteRows).First(b => Equals(b.Content, "编辑"));
        noteEditButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        VerifyDualTriggerAndFocusReturn(main, noteDate, "便签-原位编辑", new DateTime(2026, 7, 17), check);
        cancelNote.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);

        // 2) 回到倒计时原位编辑，全面检查月(7x6)/年(3x4)/十年(3x4)三视图、三态区分与对比度、高对比往返、跨年、闰日、最长日期与导航可朗读
        main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
        SettleLayout(main);
        VisualDescendants<Button>(countdownRows).First(b => Equals(b.Content, "编辑"))
            .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);

        var today = DateTime.Today;
        var distinctSelected = today.AddDays(today.Day <= 25 ? 2 : -2);
        countdownDate.SelectedDate = distinctSelected;
        countdownDate.DisplayDate = today;
        SettleLayout(main);

        var (popup, calendar, item) = OpenCalendarViaButton(main, countdownDate, "AC1-倒计时三态", check);
        if (popup is not null && calendar is not null && item is not null)
        {
            calendar.DisplayDate = today;
            calendar.SelectedDate = distinctSelected;
            SettleLayout(main);
            calendar.UpdateLayout();

            // 月视图 7 列 x 6 行 + 日期格 >= 32 x 30 DIP
            VerifyMonthGrid(calendar, item, "864-倒计时月视图", check, measurements);
            VerifyPopupInsideWindow(root, popup, "864-倒计时月视图", check, measurements);

            // 拍摄干净月视图（含今天细圈与选中实底）
            capture("01-864-countdown-calendar-month", popup, 96.0);

            // 三态视觉与对比度（今天细圈、选中实底、悬停有别）及高对比往返，并实拍悬停态
            VerifyThreeStatesAndContrast(main, theme, popup, calendar, check, measurements, capture);
            // 将测试指针移回设置按钮，避免后续年/十年视图残余悬停高亮
            MainWindowAlignmentAndPolishScenario.WithPointerHover(main, Required<Button>(main, "PreferencesButton"), () => { });
            SettleLayout(main);

            // 月份导航可朗读 + 跨年（2026-12 -> 2027-01 -> 2026-12）不截字
            var prevBtn = item.Template.FindName("PART_PreviousButton", item) as Button;
            var nextBtn = item.Template.FindName("PART_NextButton", item) as Button;
            var headerBtn = item.Template.FindName("PART_HeaderButton", item) as Button;
            check(prevBtn is not null && nextBtn is not null && headerBtn is not null,
                "AC1: 日历必须包含 PART_PreviousButton / PART_HeaderButton / PART_NextButton");

            if (prevBtn is not null && nextBtn is not null && headerBtn is not null)
            {
                check(AutomationProperties.GetName(prevBtn) == "上一个月" &&
                      AutomationProperties.GetName(nextBtn) == "下一个月" &&
                      !string.IsNullOrWhiteSpace(AutomationProperties.GetName(headerBtn)) &&
                      AutomationProperties.GetName(headerBtn).Contains("视图", StringComparison.Ordinal),
                    $"AC1: 月视图导航可访问名异常（prev='{AutomationProperties.GetName(prevBtn)}', next='{AutomationProperties.GetName(nextBtn)}', header='{AutomationProperties.GetName(headerBtn)}'）");

                // 跨年：2026-12 -> 下一个月 -> 2027-01 -> 上一个月 -> 2026-12
                calendar.DisplayDate = new DateTime(2026, 12, 15);
                SettleLayout(main);
                VerifyHeaderTextFits(headerBtn, "2026-12", check);
                nextBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                SettleLayout(main);
                check(calendar.DisplayDate.Year == 2027 && calendar.DisplayDate.Month == 1,
                    $"AC1: 2026-12 点击下一月应跨年到 2027-01（actual={calendar.DisplayDate:yyyy-MM}）");
                VerifyHeaderTextFits(headerBtn, "2027-01", check);
                prevBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                SettleLayout(main);
                check(calendar.DisplayDate.Year == 2026 && calendar.DisplayDate.Month == 12,
                    $"AC1: 2027-01 点击上一月应回跨年到 2026-12（actual={calendar.DisplayDate:yyyy-MM}）");

                // 年视图：点击标题按钮切入年视图，严格 3 列 x 4 行，上/下方向键按 3 步进，导航可朗读
                headerBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                SettleLayout(main);
                calendar.UpdateLayout();
                check(calendar.DisplayMode == CalendarMode.Year,
                    $"AC1: 点击日历标题应切换到年视图（actual={calendar.DisplayMode}）");
                VerifyYearOrDecadeGrid(calendar, item, CalendarMode.Year, "864-年视图", check, measurements);
                check(AutomationProperties.GetName(prevBtn) == "上一年" &&
                      AutomationProperties.GetName(nextBtn) == "下一年" &&
                      !string.IsNullOrWhiteSpace(AutomationProperties.GetName(headerBtn)),
                    $"AC1: 年视图导航可访问名异常（prev='{AutomationProperties.GetName(prevBtn)}', next='{AutomationProperties.GetName(nextBtn)}', header='{AutomationProperties.GetName(headerBtn)}'）");
                VerifyYearOrDecadeVerticalKeyboardStep(main, calendar, CalendarMode.Year, check);
                capture("02-864-countdown-calendar-year", popup, 96.0);

                // 十年视图：再点击标题按钮切入十年视图，严格 3 列 x 4 行，上/下方向键按 3 年步进，导航可朗读
                headerBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                SettleLayout(main);
                calendar.UpdateLayout();
                check(calendar.DisplayMode == CalendarMode.Decade,
                    $"AC1: 再次点击日历标题应切换到十年视图（actual={calendar.DisplayMode}）");
                VerifyYearOrDecadeGrid(calendar, item, CalendarMode.Decade, "864-十年视图", check, measurements);
                check(AutomationProperties.GetName(prevBtn) == "上一个十年" &&
                      AutomationProperties.GetName(nextBtn) == "下一个十年" &&
                      !string.IsNullOrWhiteSpace(AutomationProperties.GetName(headerBtn)),
                    $"AC1: 十年视图导航可访问名异常（prev='{AutomationProperties.GetName(prevBtn)}', next='{AutomationProperties.GetName(nextBtn)}', header='{AutomationProperties.GetName(headerBtn)}'）");
                VerifyYearOrDecadeVerticalKeyboardStep(main, calendar, CalendarMode.Decade, check);
                capture("03-864-countdown-calendar-decade", popup, 96.0);
            }

            // 从十年视图关闭后再打开应自动回到月视图
            countdownDate.IsDropDownOpen = false;
            SettleLayout(main);
            var (reopenPopup, reopenCal, _) = OpenCalendarViaButton(main, countdownDate, "AC1-重开回月视图", check);
            check(reopenCal is { DisplayMode: CalendarMode.Month },
                $"AC1: 从十年视图关闭后重新展开应回到月视图（actual={reopenCal?.DisplayMode}）");

            // 闰日（2028-02-29）实测与实拍
            if (reopenCal is not null && reopenPopup is not null)
            {
                reopenCal.DisplayDate = new DateTime(2028, 2, 1);
                reopenCal.SelectedDate = new DateTime(2028, 2, 29);
                SettleLayout(main);
                reopenCal.UpdateLayout();
                var leapDayButton = VisualDescendants<CalendarDayButton>(reopenCal)
                    .FirstOrDefault(d => d.DataContext is DateTime dt && dt.Date == new DateTime(2028, 2, 29));
                check(leapDayButton is { IsVisible: true, IsSelected: true },
                    "AC1: 2028 年 2 月日历必须完整呈现并可选中闰日 2028-02-29");
                capture("04-864-countdown-calendar-leap-2028-02", reopenPopup, 96.0);

                if (leapDayButton is not null)
                {
                    ClickCalendarDayButton(main, leapDayButton);
                    SettleLayout(main);
                }

                check(countdownDate.SelectedDate == new DateTime(2028, 2, 29) &&
                      !countdownDate.IsDropDownOpen,
                    $"AC1: 点击 2028-02-29 应选中闰日并收起日历（date={countdownDate.SelectedDate:yyyy-MM-dd}, open={countdownDate.IsDropDownOpen}）");
                VerifyDateTextFits(main, countdownDate, "2028 年 2 月 29 日", "864-倒计时闰日", check);
            }
        }

        // 最长日期文案在倒计时与便签入口均不截字
        countdownDate.SelectedDate = new DateTime(2026, 12, 31);
        SettleLayout(main);
        VerifyDateTextFits(main, countdownDate, "2026 年 12 月 31 日", "864-倒计时2026最长日期", check);
        countdownDate.SelectedDate = new DateTime(2031, 12, 31);
        SettleLayout(main);
        VerifyDateTextFits(main, countdownDate, "2031 年 12 月 31 日", "864-倒计时2031最长日期", check);

        cancelCountdown.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);

        // 便签原位编辑：展开日历实拍（864x1000）+ 最长日期核验
        main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
        SettleLayout(main);
        VisualDescendants<Button>(activeNoteRows).First(b => Equals(b.Content, "编辑"))
            .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        noteDate.SelectedDate = new DateTime(2026, 12, 31);
        noteDate.DisplayDate = new DateTime(2026, 12, 31);
        SettleLayout(main);
        VerifyDateTextFits(main, noteDate, "2026 年 12 月 31 日", "864-便签2026最长日期", check);
        var (notePopup, noteCal, noteCalItem) = OpenCalendarViaButton(main, noteDate, "AC1-便签月视图", check);
        if (notePopup is not null && noteCal is not null && noteCalItem is not null)
        {
            VerifyMonthGrid(noteCal, noteCalItem, "864-便签月视图", check, measurements);
            VerifyPopupInsideWindow(root, notePopup, "864-便签月视图", check, measurements);
            capture("07-864-note-calendar-month", notePopup, 96.0);
            noteDate.IsDropDownOpen = false;
            SettleLayout(main);
        }

        cancelNote.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
    }

    private static void VerifyAc2TimeInputNoteIndependenceErrorsAndEscape(
        MainWindow main,
        DesktopWorkspace workspace,
        string settingsPath,
        MutableClock clock,
        DateTimeOffset originalNoteOnceUtc,
        FrameworkElement root,
        Action<bool, string> check,
        List<string> measurements,
        Func<string, Popup?, double, string> capture)
    {
        var countdownName = Required<TextBox>(main, "CountdownName");
        var countdownDate = Required<WpfUiDatePicker>(main, "CountdownDate");
        var countdownTime = Required<TextBox>(main, "CountdownTime");
        var countdownDateError = Required<TextBlock>(main, "CountdownDateError");
        var countdownTimeError = Required<TextBlock>(main, "CountdownTimeError");
        var countdownRows = Required<StackPanel>(main, "CountdownRows");
        var saveCountdown = Required<Button>(main, "SaveCountdownButton");
        var cancelCountdown = Required<Button>(main, "CancelCountdownEdit");
        var expandCountdown = Required<Button>(main, "CountdownEditorExpandButton");

        // 1) 倒计时截止时刻：直接键入 HH:mm:ss 与方向键按光标段（时/分/秒）逐段调整及回绕（底部新增与原位编辑均验证）
        main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
        SettleLayout(main);
        expandCountdown.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        VerifyTimeTypingAndSegmentStepping(main, countdownTime, "倒计时-底部新增", check);
        expandCountdown.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);

        // 原位编辑倒计时（选「插画展闭幕」：无提醒规则，提交过去日期仅走原位字段校验不弹规则窗）
        VisualDescendants<Button>(countdownRows)
            .Where(b => Equals(b.Content, "编辑"))
            .Skip(1)
            .First()
            .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        var editingCountdownId = main.EditingCountdownId;
        VerifyTimeTypingAndSegmentStepping(main, countdownTime, "倒计时-原位编辑", check);
        check(main.EditingCountdownId == editingCountdownId,
            "AC2: 倒计时截止时刻键入与步进不得打断当前原位编辑状态");

        // 2) 无效时间与无效日期原位报错、保留原输入、修正后自动清除
        Keyboard.Focus(countdownTime);
        SettleLayout(main);
        countdownTime.Text = "25:99:88";
        SettleLayout(main);
        Keyboard.Focus(countdownName);
        SettleLayout(main);
        check(countdownTimeError.IsVisible &&
              InputErrorState.GetHasError(countdownTime) &&
              countdownTime.Text == "25:99:88" &&
              Bounds(countdownTimeError, root).Top >= Bounds(countdownTime, root).Bottom - GeometryTolerance,
            $"AC2: 无效时间失焦后应原位就近显示错误并保留输入（visible={countdownTimeError.IsVisible}, text='{countdownTime.Text}'）");
        capture("05-864-countdown-time-error", null, 96.0);

        countdownTime.Text = "20:30:45";
        SettleLayout(main);
        check(!countdownTimeError.IsVisible &&
              !InputErrorState.GetHasError(countdownTime) &&
              TimeInputBehavior.GetValue(countdownTime) == new TimeSpan(20, 30, 45),
            "AC2: 修正为合法 HH:mm:ss 后错误与红框必须自动清除");
        capture("06-864-countdown-time-fixed", null, 96.0);

        // 无效日期（过去日期）原位报错并保留草稿 -> 选合法未来日期后自动清除
        var savedDraftName = countdownName.Text;
        countdownDate.SelectedDate = new DateTime(2026, 7, 10);
        SettleLayout(main);
        saveCountdown.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        check(countdownDateError.IsVisible &&
              InputErrorState.GetHasError(countdownDate) &&
              countdownName.Text == savedDraftName &&
              countdownTime.Text == "20:30:45" &&
              Bounds(countdownDateError, root).Top >= Bounds(countdownDate, root).Bottom - GeometryTolerance,
            $"AC2: 过去日期提交应在日期字段原位报错并保留草稿（errVis={countdownDateError.IsVisible}）");
        countdownDate.SelectedDate = new DateTime(2026, 7, 25);
        SettleLayout(main);
        check(!countdownDateError.IsVisible && !InputErrorState.GetHasError(countdownDate),
            "AC2: 修正为合法截止日期后错误必须立即清除");

        // 3) 日历展开时 Esc 优先只收日历并返焦原日期控件，不关闭窗口、不退出原位编辑、不丢草稿
        VerifyEscapePriority(main, countdownDate, "倒计时-原位编辑", () =>
            main.IsVisible && main.EditingCountdownId == editingCountdownId &&
            countdownName.Text == savedDraftName && countdownTime.Text == "20:30:45", check);

        cancelCountdown.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);

        // 4) 便签日期独立于提醒时刻 & 未设置日期不伪造 & 无效日期报错清除 & 便签 Esc 优先
        main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
        SettleLayout(main);
        var noteText = Required<TextBox>(main, "NoteText");
        var noteDate = Required<WpfUiDatePicker>(main, "NoteDate");
        var noteDateError = Required<TextBlock>(main, "NoteDateError");
        var saveNote = Required<Button>(main, "SaveNoteButton");
        var cancelNote = Required<Button>(main, "CancelNoteEdit");
        var activeNoteRows = Required<StackPanel>(main, "ActiveNoteRows");

        // 4a. 修改带双提醒规则便签的日期：仅改便签日期，不改写任何提醒时刻
        var photoNote = workspace.Snapshot.Settings.Notes.Single(n => n.Text == "回家路上取冲洗好的照片。");
        var photoRow = VisualDescendants<NoteSelectionCard>(activeNoteRows).Single(c => Equals(c.Tag, photoNote.Id));
        VisualDescendants<Button>(photoRow).Single(b => Equals(b.Content, "编辑"))
            .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);

        // 便签原位编辑态下测试 Esc 优先收日历不退编辑
        var editingNoteId = main.CaptureInstanceActivationState().EditingNoteId;
        VerifyEscapePriority(main, noteDate, "便签-原位编辑", () =>
            main.IsVisible && main.CaptureInstanceActivationState().EditingNoteId == editingNoteId &&
            noteText.Text == photoNote.Text, check);

        // 清空已有日期便签的日期 -> 原位报错并保留正文 -> 选闰日 2028-02-29 后清除并保存
        noteDate.SelectedDate = null;
        SettleLayout(main);
        saveNote.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        check(noteDateError.IsVisible &&
              InputErrorState.GetHasError(noteDate) &&
              noteText.Text == photoNote.Text &&
              Bounds(noteDateError, root).Top >= Bounds(noteDate, root).Bottom - GeometryTolerance,
            "AC2: 便签无效空日期应原位报错并保留正文草稿");

        noteDate.SelectedDate = new DateTime(2028, 2, 29);
        SettleLayout(main);
        check(!noteDateError.IsVisible && !InputErrorState.GetHasError(noteDate),
            "AC2: 便签日期修正后原位错误应自动清除");

        saveNote.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);

        var reloaded = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
        var updatedPhoto = reloaded.Snapshot.Settings.Notes.Single(n => n.Id == photoNote.Id);
        var savedOnce = updatedPhoto.ReminderRules.OfType<AbsoluteOnceReminderRule>().SingleOrDefault();
        var savedCal = updatedPhoto.ReminderRules.OfType<CalendarReminderRule>().SingleOrDefault();
        check(updatedPhoto.Date == "2028-02-29" &&
              savedOnce is not null && savedOnce.ScheduledUtc == originalNoteOnceUtc &&
              savedCal is not null && savedCal.StartDate == new DateOnly(2026, 7, 18) && savedCal.LocalTime == new TimeOnly(9, 30),
            $"AC2: 修改便签日期绝不能影响提醒规则时刻（date={updatedPhoto.Date}, once={savedOnce?.ScheduledUtc:O}, cal={savedCal?.StartDate}/{savedCal?.LocalTime}）");

        // 4b. 历史未设置日期的便签：打开不伪造默认日期，跨日刷新仍不伪造，留空保存成功且保持未设置日期
        var undatedNote = workspace.Snapshot.Settings.Notes.Single(n => n.Date is null);
        var undatedRow = VisualDescendants<NoteSelectionCard>(activeNoteRows).Single(c => Equals(c.Tag, undatedNote.Id));
        VisualDescendants<Button>(undatedRow).Single(b => Equals(b.Content, "编辑"))
            .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        var noteTextBox = noteDate.Template.FindName("PART_TextBox", noteDate) as DatePickerTextBox;
        check(noteDate.SelectedDate is null && string.IsNullOrEmpty(noteTextBox?.Text),
            $"AC2: 未设置日期的便签进入编辑后不得伪造默认日期（date={noteDate.SelectedDate}, text='{noteTextBox?.Text}'）");

        // 推进时钟跨日刷新仍不伪造
        clock.UtcNow = BaseUtc.AddDays(1);
        main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
        SettleLayout(main);
        check(noteDate.SelectedDate is null && string.IsNullOrEmpty(noteTextBox?.Text),
            "AC2: 跨日时间刷新不得为未设置日期的便签伪造默认日期");
        clock.UtcNow = BaseUtc;
        main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));

        noteText.Text = undatedNote.Text + "（无日期复核）";
        saveNote.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);

        var reloadedUndated = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock))
            .Snapshot.Settings.Notes.Single(n => n.Id == undatedNote.Id);
        check(reloadedUndated.Date is null && reloadedUndated.Text.EndsWith("（无日期复核）", StringComparison.Ordinal),
            $"AC2: 未设置日期便签留空保存后必须仍保持无日期（date='{reloadedUndated.Date}'）");

        measurements.Add("AC2=typing+stepping+note-date-independence+undated-no-forge+errors+esc-priority:PASS");
    }

    private static void VerifyAc3CrossSizeAndDraftPreservation(
        MainWindow main,
        DesktopWorkspace workspace,
        ApplicationTheme theme,
        MutableClock clock,
        TagRecord lifeTag,
        TagRecord workTag,
        FrameworkElement root,
        Action<bool, string> check,
        List<string> measurements,
        Func<string, Popup?, double, string> capture)
    {
        var countdownName = Required<TextBox>(main, "CountdownName");
        var countdownDate = Required<WpfUiDatePicker>(main, "CountdownDate");
        var countdownTime = Required<TextBox>(main, "CountdownTime");
        var countdownTags = Required<TagSelector>(main, "CountdownTags");
        var expandCountdown = Required<Button>(main, "CountdownEditorExpandButton");
        var countdownTimeRadio = Required<RadioButton>(main, "CountdownReminderTimeRadio");
        var saveCountdown = Required<Button>(main, "SaveCountdownButton");

        var noteText = Required<TextBox>(main, "NoteText");
        var noteDate = Required<WpfUiDatePicker>(main, "NoteDate");
        var noteTags = Required<TagSelector>(main, "NoteTags");
        var noteRulesSummary = Required<TextBlock>(main, "NoteReminderRulesSummary");
        var saveNote = Required<Button>(main, "SaveNoteButton");

        // 1) 最小尺寸 720x560 下倒计时与便签入口展开日历：不越界、不截字、日期格 >= 32 x 30 DIP 且命中可达
        main.Width = 720;
        main.Height = 560;
        main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
        SettleLayout(main);

        countdownDate.SelectedDate = new DateTime(2026, 12, 31);
        countdownDate.DisplayDate = new DateTime(2026, 12, 31);
        SettleLayout(main);
        VerifyDateTextFits(main, countdownDate, "2026 年 12 月 31 日", "720-倒计时最长日期", check);
        var (cd720Popup, cd720Cal, cd720Item) = OpenCalendarViaButton(main, countdownDate, "720-倒计时月视图", check);
        if (cd720Popup is not null && cd720Cal is not null && cd720Item is not null)
        {
            VerifyMonthGrid(cd720Cal, cd720Item, "720-倒计时月视图", check, measurements);
            VerifyPopupInsideWindow(root, cd720Popup, "720-倒计时月视图", check, measurements);
            capture("08-720-countdown-calendar-month", cd720Popup, 96.0);
            countdownDate.IsDropDownOpen = false;
            SettleLayout(main);
        }

        main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
        SettleLayout(main);
        noteDate.SelectedDate = new DateTime(2026, 12, 31);
        noteDate.DisplayDate = new DateTime(2026, 12, 31);
        SettleLayout(main);
        VerifyDateTextFits(main, noteDate, "2026 年 12 月 31 日", "720-便签最长日期", check);
        var (note720Popup, note720Cal, note720Item) = OpenCalendarViaButton(main, noteDate, "720-便签月视图", check);
        if (note720Popup is not null && note720Cal is not null && note720Item is not null)
        {
            VerifyMonthGrid(note720Cal, note720Item, "720-便签月视图", check, measurements);
            VerifyPopupInsideWindow(root, note720Popup, "720-便签月视图", check, measurements);
            capture("09-720-note-calendar-month", note720Popup, 96.0);
            noteDate.IsDropDownOpen = false;
            SettleLayout(main);
        }

        // 恢复 864x1000 做全交互草稿保留测试（点击日历、纯键盘导航选日、焦点移动、禁用/启用、高对比度往返）
        main.Width = 864;
        main.Height = 1000;
        SettleLayout(main);

        // 2) 倒计时草稿全交互保留
        main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
        SettleLayout(main);
        if (!countdownTime.IsVisible)
        {
            expandCountdown.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);
        }

        countdownName.Text = "全交互不丢草稿倒计时";
        countdownDate.SelectedDate = new DateTime(2026, 8, 15);
        countdownTime.Text = "19:45:30";
        countdownTags.SetSelection([lifeTag.Id, workTag.Id]);
        countdownTimeRadio.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);

        void AssertCountdownDraft(DateTime expectedDate, string step)
        {
            check(countdownName.Text == "全交互不丢草稿倒计时" &&
                  countdownDate.SelectedDate == expectedDate &&
                  countdownTime.Text == "19:45:30" &&
                  countdownTags.SelectedTagIds.Contains(lifeTag.Id) &&
                  countdownTags.SelectedTagIds.Contains(workTag.Id) &&
                  countdownTimeRadio.IsChecked == true,
                $"AC3: 倒计时草稿在【{step}】后发生丢失（name='{countdownName.Text}', date={countdownDate.SelectedDate:yyyy-MM-dd}, time='{countdownTime.Text}', tags={countdownTags.SelectedTagIds.Count}, radio={countdownTimeRadio.IsChecked}）");
        }

        // 2a. 点击日历选 2026-08-16
        var (_, cdDraftCal, _) = OpenCalendarViaButton(main, countdownDate, "AC3-倒计时点击选日", check);
        var aug16 = cdDraftCal is null ? null : VisualDescendants<CalendarDayButton>(cdDraftCal)
            .FirstOrDefault(d => d.DataContext is DateTime dt && dt.Date == new DateTime(2026, 8, 16));
        check(aug16 is not null, "AC3: 倒计时日历未找到 2026-08-16");
        if (aug16 is not null) ClickCalendarDayButton(main, aug16);
        SettleLayout(main);
        AssertCountdownDraft(new DateTime(2026, 8, 16), "点击日历选日");

        // 2b. 纯键盘打开日历、右方向键选 2026-08-17 并 Enter 确认
        SelectDayByKeyboard(main, countdownDate, new DateTime(2026, 8, 16), Key.Right, new DateTime(2026, 8, 17), "倒计时", check);
        AssertCountdownDraft(new DateTime(2026, 8, 17), "纯键盘导航选日");

        // 2c. 焦点在各控件间移动
        foreach (IInputElement focusTarget in new IInputElement[] { countdownName, countdownDate, countdownTime, saveCountdown })
        {
            Keyboard.Focus(focusTarget);
            SettleLayout(main);
        }
        AssertCountdownDraft(new DateTime(2026, 8, 17), "焦点移动");

        // 2d. 控件禁用/启用往返
        countdownDate.IsEnabled = false;
        countdownTime.IsEnabled = false;
        SettleLayout(main);
        countdownDate.IsEnabled = true;
        countdownTime.IsEnabled = true;
        SettleLayout(main);
        AssertCountdownDraft(new DateTime(2026, 8, 17), "禁用启用往返");

        // 2e. 高对比度开关往返
        using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
        {
            contrast.ChangeColors(HighContrastPalette);
            SettleLayout(main);
            AssertCountdownDraft(new DateTime(2026, 8, 17), "开启高对比度");
        }
        theme.Apply();
        SettleLayout(main);
        AssertCountdownDraft(new DateTime(2026, 8, 17), "关闭高对比度恢复");

        // 3) 便签草稿全交互保留
        main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
        SettleLayout(main);
        var draftNoteRule = new AbsoluteOnceReminderRule("r397-draft-note", clock.UtcNow.AddHours(6));
        noteText.Text = "全交互不丢草稿便签第一行\r\n第二行内容";
        noteDate.SelectedDate = new DateTime(2026, 8, 18);
        noteTags.SetSelection([lifeTag.Id, workTag.Id]);
        WindowScenarioAccess.SetMainNoteReminderRules(main, [draftNoteRule]);
        SettleLayout(main);

        void AssertNoteDraft(DateTime expectedDate, string step)
        {
            check(noteText.Text == "全交互不丢草稿便签第一行\r\n第二行内容" &&
                  noteDate.SelectedDate == expectedDate &&
                  noteTags.SelectedTagIds.Contains(lifeTag.Id) &&
                  noteTags.SelectedTagIds.Contains(workTag.Id) &&
                  noteRulesSummary.Text.Contains("1 条提醒规则", StringComparison.Ordinal),
                $"AC3: 便签草稿在【{step}】后发生丢失（text='{noteText.Text}', date={noteDate.SelectedDate:yyyy-MM-dd}, tags={noteTags.SelectedTagIds.Count}, rules='{noteRulesSummary.Text}'）");
        }

        // 3a. 点击日历选 2026-08-19
        var (_, noteDraftCal, _) = OpenCalendarViaButton(main, noteDate, "AC3-便签点击选日", check);
        var aug19 = noteDraftCal is null ? null : VisualDescendants<CalendarDayButton>(noteDraftCal)
            .FirstOrDefault(d => d.DataContext is DateTime dt && dt.Date == new DateTime(2026, 8, 19));
        check(aug19 is not null, "AC3: 便签日历未找到 2026-08-19");
        if (aug19 is not null) ClickCalendarDayButton(main, aug19);
        SettleLayout(main);
        AssertNoteDraft(new DateTime(2026, 8, 19), "点击日历选日");

        // 3b. 纯键盘选 2026-08-20
        SelectDayByKeyboard(main, noteDate, new DateTime(2026, 8, 19), Key.Right, new DateTime(2026, 8, 20), "便签", check);
        AssertNoteDraft(new DateTime(2026, 8, 20), "纯键盘导航选日");

        // 3c. 焦点移动
        foreach (IInputElement focusTarget in new IInputElement[] { noteText, noteDate, saveNote })
        {
            Keyboard.Focus(focusTarget);
            SettleLayout(main);
        }
        AssertNoteDraft(new DateTime(2026, 8, 20), "焦点移动");

        // 3d. 禁用启用往返
        noteDate.IsEnabled = false;
        noteText.IsEnabled = false;
        SettleLayout(main);
        noteDate.IsEnabled = true;
        noteText.IsEnabled = true;
        SettleLayout(main);
        AssertNoteDraft(new DateTime(2026, 8, 20), "禁用启用往返");

        // 3e. 高对比度往返
        using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
        {
            contrast.ChangeColors(HighContrastPalette);
            SettleLayout(main);
            AssertNoteDraft(new DateTime(2026, 8, 20), "开启高对比度");
        }
        theme.Apply();
        SettleLayout(main);
        AssertNoteDraft(new DateTime(2026, 8, 20), "关闭高对比度恢复");
    }

    private static void VerifyAc3HighDpiWindow(
        ApplicationTheme theme,
        DesktopWorkspace workspace,
        HolidayCalendar calendar,
        MutableClock clock,
        string diagnosticPath,
        string assetRoot,
        string outputDirectory,
        Action<bool, string> check,
        List<string> measurements,
        List<string> capturedPaths)
    {
        var previousDpiContext = MonitorGeometryValidation.EnterPerMonitorV2ThreadDpiContextForValidation();
        MainWindow? dpiMain = null;
        try
        {
            theme.Apply();
            using var monitor = MonitorWorkAreaResolver.OverrideForValidation(
                new MonitorWorkArea(new Rect(0, 0, 1280, 1080), 1.5, 1.5));
            dpiMain = CreateMainWindow(workspace, calendar, diagnosticPath, assetRoot);
            using var tracking = ValidationExercises.OverrideWindowTrackingCapacityForValidation(dpiMain, new Size(3840, 2160));
            dpiMain.Width = 864;
            dpiMain.Height = 1000;
            dpiMain.Show();
            dpiMain.Activate();
            dpiMain.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
            SettleLayout(dpiMain);

            var nativeDpi = VisualTreeHelper.GetDpi(dpiMain).PixelsPerInchX;
            if (Math.Abs(nativeDpi - 144.0) <= 1.0)
            {
                measurements.Add($"144dpi-native:dpi={nativeDpi:0.##}");
            }
            else if (previousDpiContext != IntPtr.Zero)
            {
                var factor = 144.0 / Math.Max(96.0, nativeDpi);
                var injection = MonitorGeometryValidation.InjectDpiChangeForValidation(dpiMain, factor);
                SettleLayout(dpiMain);
                measurements.Add($"144dpi-injection:before={injection?.BeforePixelsPerInch},after={injection?.AfterPixelsPerInch},target={injection?.Target},reached={injection?.Reached}");
                check(injection is { Reached: true }, $"AC3-144DPI: WM_DPICHANGED 144 DPI 未生效（{injection?.ToString() ?? "null"}）");
            }

            var effectiveDpi = VisualTreeHelper.GetDpi(dpiMain).PixelsPerInchX;
            check(Math.Abs(effectiveDpi - 144.0) <= 1.5,
                $"AC3-144DPI: 高缩放窗口实际 DPI 应为 144（150%），actual={effectiveDpi:0.##}");

            var root = (FrameworkElement)dpiMain.Content;
            var countdownDate = Required<WpfUiDatePicker>(dpiMain, "CountdownDate");
            var noteDate = Required<WpfUiDatePicker>(dpiMain, "NoteDate");
            var today = DateTime.Today;
            var distinctSelected = today.AddDays(today.Day <= 25 ? 2 : -2);

            // 864x1000 @ 144 DPI 倒计时月视图与年视图
            dpiMain.Width = 864;
            dpiMain.Height = 1000;
            dpiMain.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
            SettleLayout(dpiMain);
            countdownDate.SelectedDate = distinctSelected;
            countdownDate.DisplayDate = today;
            SettleLayout(dpiMain);
            var (cd864Popup, cd864Cal, cd864Item) = OpenCalendarViaButton(dpiMain, countdownDate, "144DPI-864-倒计时", check);
            if (cd864Popup is not null && cd864Cal is not null && cd864Item is not null)
            {
                VerifyMonthGrid(cd864Cal, cd864Item, "144DPI-864-倒计时月视图", check, measurements);
                VerifyPopupInsideWindow(root, cd864Popup, "144DPI-864-倒计时月视图", check, measurements);
                capturedPaths.Add(CaptureFrame(root, cd864Popup, outputDirectory, "10-144dpi-864-countdown-calendar-month", 144.0, check));

                if (cd864Item.Template.FindName("PART_HeaderButton", cd864Item) is Button header)
                {
                    header.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    SettleLayout(dpiMain);
                    cd864Cal.UpdateLayout();
                    VerifyYearOrDecadeGrid(cd864Cal, cd864Item, CalendarMode.Year, "144DPI-864-年视图", check, measurements);
                    capturedPaths.Add(CaptureFrame(root, cd864Popup, outputDirectory, "11-144dpi-864-countdown-calendar-year", 144.0, check));
                }

                countdownDate.IsDropDownOpen = false;
                SettleLayout(dpiMain);
            }

            // 864x1000 @ 144 DPI 便签月视图
            dpiMain.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            SettleLayout(dpiMain);
            noteDate.SelectedDate = new DateTime(2026, 12, 31);
            noteDate.DisplayDate = new DateTime(2026, 12, 31);
            SettleLayout(dpiMain);
            VerifyDateTextFits(dpiMain, noteDate, "2026 年 12 月 31 日", "144DPI-864-便签最长日期", check);
            var (note864Popup, note864Cal, note864Item) = OpenCalendarViaButton(dpiMain, noteDate, "144DPI-864-便签", check);
            if (note864Popup is not null && note864Cal is not null && note864Item is not null)
            {
                VerifyMonthGrid(note864Cal, note864Item, "144DPI-864-便签月视图", check, measurements);
                VerifyPopupInsideWindow(root, note864Popup, "144DPI-864-便签月视图", check, measurements);
                capturedPaths.Add(CaptureFrame(root, note864Popup, outputDirectory, "13-144dpi-864-note-calendar-month", 144.0, check));
                noteDate.IsDropDownOpen = false;
                SettleLayout(dpiMain);
            }

            // 720x560 @ 144 DPI 倒计时与便签月视图
            dpiMain.Width = 720;
            dpiMain.Height = 560;
            dpiMain.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
            SettleLayout(dpiMain);
            countdownDate.SelectedDate = new DateTime(2026, 12, 31);
            countdownDate.DisplayDate = new DateTime(2026, 12, 31);
            SettleLayout(dpiMain);
            VerifyDateTextFits(dpiMain, countdownDate, "2026 年 12 月 31 日", "144DPI-720-倒计时最长日期", check);
            var (cd720Popup, cd720Cal, cd720Item) = OpenCalendarViaButton(dpiMain, countdownDate, "144DPI-720-倒计时", check);
            if (cd720Popup is not null && cd720Cal is not null && cd720Item is not null)
            {
                VerifyMonthGrid(cd720Cal, cd720Item, "144DPI-720-倒计时月视图", check, measurements);
                VerifyPopupInsideWindow(root, cd720Popup, "144DPI-720-倒计时月视图", check, measurements);
                capturedPaths.Add(CaptureFrame(root, cd720Popup, outputDirectory, "12-144dpi-720-countdown-calendar-month", 144.0, check));
                countdownDate.IsDropDownOpen = false;
                SettleLayout(dpiMain);
            }

            dpiMain.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            SettleLayout(dpiMain);
            noteDate.SelectedDate = new DateTime(2026, 12, 31);
            noteDate.DisplayDate = new DateTime(2026, 12, 31);
            SettleLayout(dpiMain);
            var (note720Popup, note720Cal, note720Item) = OpenCalendarViaButton(dpiMain, noteDate, "144DPI-720-便签", check);
            if (note720Popup is not null && note720Cal is not null && note720Item is not null)
            {
                VerifyMonthGrid(note720Cal, note720Item, "144DPI-720-便签月视图", check, measurements);
                VerifyPopupInsideWindow(root, note720Popup, "144DPI-720-便签月视图", check, measurements);
                capturedPaths.Add(CaptureFrame(root, note720Popup, outputDirectory, "14-144dpi-720-note-calendar-month", 144.0, check));
                noteDate.IsDropDownOpen = false;
                SettleLayout(dpiMain);
            }
        }
        finally
        {
            if (dpiMain is not null)
            {
                dpiMain.Close();
                WindowValidationInput.Pump(dpiMain.Dispatcher);
            }

            MonitorGeometryValidation.RestoreThreadDpiContextForValidation(previousDpiContext);
        }
    }

    private static void VerifyDualTriggerAndFocusReturn(
        MainWindow main,
        WpfUiDatePicker picker,
        string label,
        DateTime seedDate,
        Action<bool, string> check)
    {
        picker.SelectedDate = seedDate;
        picker.DisplayDate = seedDate;
        SettleLayout(main);
        picker.ApplyTemplate();

        var button = picker.Template.FindName("PART_Button", picker) as Button;
        var textToggle = PickerTemplateParts.GetTextToggle(picker);
        check(button is not null && textToggle is not null, $"{label}: 缺少 PART_Button 或 PART_TextToggle");
        if (button is null || textToggle is null)
        {
            return;
        }

        // A) 点击日期文本区释放打开日历
        var textPointer = WindowValidationInput.ExerciseDatePickerTextPointer(picker);
        check(textPointer.PressDidNotOpen && textPointer.ReleaseOpened && textPointer.ThemedPopupOpened,
            $"{label}: 点击日期文本区应释放打开日历（pressNotOpen={textPointer.PressDidNotOpen}, release={textPointer.ReleaseOpened}, themed={textPointer.ThemedPopupOpened}）");

        // 打开文本区拿日历实例并点击选日 -> 选日后收起并返焦到原输入 PART_Button
        var textTogglePeer = UIElementAutomationPeer.CreatePeerForElement(textToggle)
            ?? new ToggleButtonAutomationPeer(textToggle);
        if (textTogglePeer.GetPattern(PatternInterface.Toggle) is IToggleProvider toggleProvider)
        {
            toggleProvider.Toggle();
        }
        else
        {
            textToggle.IsChecked = true;
        }
        SettleLayout(main);
        var calFromText = PickerTemplateParts.GetCalendar(picker);
        check(picker.IsDropDownOpen && calFromText is not null, $"{label}: 点击文本区后日历未展开");
        if (calFromText is not null)
        {
            var nextDay = seedDate.AddDays(1);
            var dayBtn = VisualDescendants<CalendarDayButton>(calFromText)
                .FirstOrDefault(d => d.DataContext is DateTime dt && dt.Date == nextDay.Date);
            check(dayBtn is not null, $"{label}: 文本区打开的日历中找不到 {nextDay:yyyy-MM-dd}");
            if (dayBtn is not null)
            {
                ClickCalendarDayButton(main, dayBtn);
                SettleLayout(main);
                var returned = picker.IsKeyboardFocusWithin && ReferenceEquals(Keyboard.FocusedElement, button);
                check(!picker.IsDropDownOpen && picker.SelectedDate?.Date == nextDay.Date && returned,
                    $"{label}: 文本区打开选日后应收起并返焦原输入（open={picker.IsDropDownOpen}, date={picker.SelectedDate:yyyy-MM-dd}, focusReturned={returned}, focused={Keyboard.FocusedElement}）");
            }
        }

        // B) 点击右侧下拉按钮打开同一个日历实例，用键盘导航选日后收起并返焦
        Keyboard.Focus(button);
        SettleLayout(main);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        var calFromButton = PickerTemplateParts.GetCalendar(picker);
        check(picker.IsDropDownOpen && calFromButton is not null && ReferenceEquals(calFromText, calFromButton),
            $"{label}: 点击文本区与下拉按钮必须展开同一个日历弹层实例");
        if (calFromButton is not null)
        {
            var currentDate = picker.SelectedDate ?? seedDate;
            var currentDayBtn = VisualDescendants<CalendarDayButton>(calFromButton)
                .FirstOrDefault(d => d.DataContext is DateTime dt && dt.Date == currentDate.Date);
            if (currentDayBtn is not null)
            {
                Keyboard.Focus(currentDayBtn);
                SettleLayout(main);
                WindowValidationInput.RaiseKey(currentDayBtn, Key.Right);
                SettleLayout(main);
                var movedDay = Keyboard.FocusedElement as CalendarDayButton;
                check(movedDay?.DataContext is DateTime dt && dt.Date == currentDate.AddDays(1).Date,
                    $"{label}: 日历方向键未移到次日");
                if (movedDay is not null)
                {
                    WindowValidationInput.RaisePreviewKey(movedDay, Key.Enter);
                    WindowValidationInput.RaiseKey(movedDay, Key.Enter);
                    SettleLayout(main);
                }
            }

            var returned = picker.IsKeyboardFocusWithin && ReferenceEquals(Keyboard.FocusedElement, button);
            check(!picker.IsDropDownOpen && picker.SelectedDate?.Date == currentDate.AddDays(1).Date && returned,
                $"{label}: 键盘选日后应收起并返焦原输入（open={picker.IsDropDownOpen}, date={picker.SelectedDate:yyyy-MM-dd}, focusReturned={returned}, focused={Keyboard.FocusedElement}）");
        }

        picker.SelectedDate = seedDate;
        SettleLayout(main);
    }

    private static (Popup? Popup, WpfCalendar? Calendar, CalendarItem? Item) OpenCalendarViaButton(
        MainWindow main,
        WpfUiDatePicker picker,
        string label,
        Action<bool, string> check)
    {
        picker.ApplyTemplate();
        var button = picker.Template.FindName("PART_Button", picker) as Button;
        var popup = picker.Template.FindName("PART_Popup", picker) as Popup;
        if (button is null || popup is null)
        {
            check(false, $"{label}: 缺少 PART_Button 或 PART_Popup");
            return (null, null, null);
        }

        main.Activate();
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        var calendar = PickerTemplateParts.GetCalendar(picker);
        calendar?.ApplyTemplate();
        calendar?.UpdateLayout();
        SettleLayout(main);
        var item = calendar?.Template.FindName("PART_CalendarItem", calendar) as CalendarItem;
        item?.ApplyTemplate();
        item?.UpdateLayout();
        SettleLayout(main);
        check(picker.IsDropDownOpen && popup.IsOpen && calendar is not null && item is not null,
            $"{label}: 点击按钮未能展开主题日历");
        return (popup, calendar, item);
    }

    private static void VerifyMonthGrid(
        WpfCalendar calendar,
        CalendarItem item,
        string label,
        Action<bool, string> check,
        List<string> measurements)
    {
        var monthView = item.Template.FindName("PART_MonthView", item) as Grid;
        check(monthView is { IsVisible: true }, $"{label}: 缺少可见 PART_MonthView");
        if (monthView is null)
        {
            return;
        }

        var days = monthView.Children.OfType<CalendarDayButton>().ToArray();
        var bounds = days.Select(d => Bounds(d, monthView)).ToArray();
        var titles = monthView.Children.OfType<TextBlock>()
            .Where(t => Grid.GetRow(t) == 0 && !string.IsNullOrWhiteSpace(t.Text))
            .ToArray();
        var cols = bounds.Select(r => Math.Round(r.Left)).Distinct().Count();
        var rows = bounds.Select(r => Math.Round(r.Top)).Distinct().Count();
        var overlapping = HasOverlap(bounds);
        var minW = bounds.Length > 0 ? bounds.Min(r => r.Width) : 0;
        var minH = bounds.Length > 0 ? bounds.Min(r => r.Height) : 0;
        var allHitReachable = days.All(day =>
        {
            var rect = Bounds(day, calendar);
            var hit = calendar.InputHitTest(new Point(rect.Left + (rect.Width / 2), rect.Top + (rect.Height / 2))) as DependencyObject;
            return hit is not null && (ReferenceEquals(hit, day) || day.IsAncestorOf(hit));
        });

        measurements.Add($"{label}:monthGrid={cols}x{rows},days={days.Length},titles={titles.Length},minCell={minW:0.##}x{minH:0.##}DIP,overlap={overlapping},hitReachable={allHitReachable}");
        check(days.Length == 42 && titles.Length == 7 && cols == 7 && rows == 6 && !overlapping &&
              minW >= MinDayCellWidth - GeometryTolerance && minH >= MinDayCellHeight - GeometryTolerance &&
              allHitReachable,
            $"{label}: 月视图须严格 7 列 × 6 行、无重叠、命中可达且每格 >= 32×30 DIP（grid={cols}x{rows}, days={days.Length}, titles={titles.Length}, min={minW:0.##}x{minH:0.##}, overlap={overlapping}, hit={allHitReachable}）");
    }

    private static void VerifyYearOrDecadeGrid(
        WpfCalendar calendar,
        CalendarItem item,
        CalendarMode expectedMode,
        string label,
        Action<bool, string> check,
        List<string> measurements)
    {
        var yearView = item.Template.FindName("PART_YearView", item) as Grid;
        check(yearView is { IsVisible: true } && calendar.DisplayMode == expectedMode,
            $"{label}: 缺少可见 PART_YearView 或模式不符（mode={calendar.DisplayMode}）");
        if (yearView is null)
        {
            return;
        }

        var buttons = yearView.Children.OfType<CalendarButton>().Where(b => b.IsVisible).ToArray();
        var bounds = buttons.Select(b => Bounds(b, yearView)).ToArray();
        var cols = bounds.Select(r => Math.Round(r.Left)).Distinct().Count();
        var rows = bounds.Select(r => Math.Round(r.Top)).Distinct().Count();
        var overlapping = HasOverlap(bounds);
        var minW = bounds.Length > 0 ? bounds.Min(r => r.Width) : 0;
        var minH = bounds.Length > 0 ? bounds.Min(r => r.Height) : 0;
        var allLabeled = buttons.All(b => !string.IsNullOrWhiteSpace(b.Content?.ToString()));
        var allHitReachable = buttons.All(btn =>
        {
            var rect = Bounds(btn, calendar);
            var hit = calendar.InputHitTest(new Point(rect.Left + (rect.Width / 2), rect.Top + (rect.Height / 2))) as DependencyObject;
            return hit is not null && (ReferenceEquals(hit, btn) || btn.IsAncestorOf(hit));
        });

        measurements.Add($"{label}:{expectedMode}Grid={cols}x{rows},cells={buttons.Length},minCell={minW:0.##}x{minH:0.##}DIP,overlap={overlapping},hitReachable={allHitReachable}");
        check(buttons.Length == 12 && cols == 3 && rows == 4 && !overlapping && allLabeled &&
              minW >= MinDayCellWidth - GeometryTolerance && minH >= MinDayCellHeight - GeometryTolerance &&
              allHitReachable,
            $"{label}: {expectedMode} 视图须严格 3 列 × 4 行、12 项完整可见、无重叠且每格 >= 32×30 DIP（grid={cols}x{rows}, cells={buttons.Length}, min={minW:0.##}x{minH:0.##}, overlap={overlapping}, hit={allHitReachable}）");
    }

    private static void VerifyYearOrDecadeVerticalKeyboardStep(
        MainWindow main,
        WpfCalendar calendar,
        CalendarMode mode,
        Action<bool, string> check)
    {
        var startDate = mode == CalendarMode.Year ? new DateTime(2026, 2, 1) : new DateTime(2022, 1, 1);
        calendar.DisplayDate = startDate;
        SettleLayout(main);
        calendar.UpdateLayout();

        var startButton = VisualDescendants<CalendarButton>(calendar)
            .FirstOrDefault(b => b.IsVisible && b.DataContext is DateTime d &&
                (mode == CalendarMode.Year ? d.Year == startDate.Year && d.Month == startDate.Month : d.Year == startDate.Year));
        check(startButton is not null, $"AC1: {mode} 视图未找到基准格 {startDate:yyyy-MM}");
        if (startButton is null)
        {
            return;
        }

        Keyboard.Focus(startButton);
        SettleLayout(main);
        WindowValidationInput.RaisePreviewKey(startButton, Key.Down);
        SettleLayout(main);
        var expectedDown = mode == CalendarMode.Year ? startDate.AddMonths(3) : startDate.AddYears(3);
        var afterDown = (Keyboard.FocusedElement as CalendarButton)?.DataContext as DateTime?;
        check(afterDown is DateTime dDown &&
              (mode == CalendarMode.Year ? dDown.Year == expectedDown.Year && dDown.Month == expectedDown.Month : dDown.Year == expectedDown.Year),
            $"AC1: {mode} 视图 3 列网格按 Down 应下移 3 格到 {expectedDown:yyyy-MM}（actual={afterDown:yyyy-MM}）");

        if (Keyboard.FocusedElement is UIElement focusedDown)
        {
            WindowValidationInput.RaisePreviewKey(focusedDown, Key.Up);
            SettleLayout(main);
            var afterUp = (Keyboard.FocusedElement as CalendarButton)?.DataContext as DateTime?;
            check(afterUp is DateTime dUp &&
                  (mode == CalendarMode.Year ? dUp.Year == startDate.Year && dUp.Month == startDate.Month : dUp.Year == startDate.Year),
                $"AC1: {mode} 视图 3 列网格按 Up 应上移回 {startDate:yyyy-MM}（actual={afterUp:yyyy-MM}）");
        }
    }

    private static void VerifyCalendarPopupPlacementMath(Action<bool, string> check, List<string> measurements)
    {
        var slot = new Thickness(10, 6, 10, 14);
        var surface = new Size(256, 275);

        // 1) 上方编辑区有充足下空间 -> Bottom，左缘齐平，下留 4 DIP 间隙
        var below = CalendarPopupPlacement.Compute(new Rect(340, 260, 242, 40), surface, slot, new Size(864, 1000));
        check(below.Placement == PlacementMode.Bottom &&
              Math.Abs(below.HorizontalOffset - (-1)) < 0.01 &&
              Math.Abs(below.VerticalOffset - 3) < 0.01,
            $"Placement-Below 异常：{below}");

        // 2) 864x1000 底部快速录入 -> 自动翻至 Top，底缘与输入框上缘保持间隙且在 [8, 992] 内
        var bottom864 = CalendarPopupPlacement.Compute(new Rect(340, 890, 242, 40), surface, slot, new Size(864, 1000));
        var surfaceBottom864 = 890 + bottom864.VerticalOffset - 1;
        var surfaceTop864 = surfaceBottom864 - surface.Height;
        check(bottom864.Placement == PlacementMode.Top && surfaceTop864 >= 8 && surfaceBottom864 <= 890 - 3,
            $"Placement-864Bottom 异常：{bottom864}, surfaceTop={surfaceTop864:0.##}, surfaceBottom={surfaceBottom864:0.##}");

        // 3) 720x560 底部快速录入 -> 自动翻至 Top 且严格在 [8, 552] 内
        var bottom720 = CalendarPopupPlacement.Compute(new Rect(300, 450, 242, 40), surface, slot, new Size(720, 560));
        var surfaceBottom720 = 450 + bottom720.VerticalOffset - 1;
        var surfaceTop720 = surfaceBottom720 - surface.Height;
        check(bottom720.Placement == PlacementMode.Top && surfaceTop720 >= 8 && surfaceBottom720 <= 450 - 3,
            $"Placement-720Bottom 异常：{bottom720}, surfaceTop={surfaceTop720:0.##}, surfaceBottom={surfaceBottom720:0.##}");

        // 4) 720x560 中部极紧空间（上下单侧均 < 280）-> 夹回 [8, 552] 不越界
        var mid720 = CalendarPopupPlacement.Compute(new Rect(300, 250, 242, 40), surface, slot, new Size(720, 560));
        var midTop = mid720.Placement == PlacementMode.Bottom
            ? 290 + mid720.VerticalOffset + 1
            : 250 + mid720.VerticalOffset - 1 - surface.Height;
        check(midTop >= 8 - 0.01 && midTop + surface.Height <= 552 + 0.01,
            $"Placement-720Mid 异常：{mid720}, midTop={midTop:0.##}");

        // 5) 靠右边缘 -> 左移夹回 [8, 712]
        var right720 = CalendarPopupPlacement.Compute(new Rect(500, 120, 200, 40), surface, slot, new Size(720, 560));
        var rightSurfaceLeft = 500 + right720.HorizontalOffset + 1;
        check(rightSurfaceLeft >= 8 - 0.01 && rightSurfaceLeft + surface.Width <= 712 + 0.01,
            $"Placement-720Right 异常：{right720}, left={rightSurfaceLeft:0.##}");

        measurements.Add("CalendarPopupPlacement=5/5-cases:PASS");
    }

    private static void VerifyThreeStatesAndContrast(
        MainWindow main,
        ApplicationTheme theme,
        Popup popup,
        WpfCalendar calendar,
        Action<bool, string> check,
        List<string> measurements,
        Func<string, Popup?, double, string> capture)
    {
        var days = VisualDescendants<CalendarDayButton>(calendar)
            .Where(d => d.IsVisible && !d.IsInactive && !d.IsBlackedOut)
            .ToArray();
        var todayBtn = days.SingleOrDefault(d => d.IsToday);
        var selectedBtn = days.SingleOrDefault(d => d.IsSelected);
        var ordinaryBtn = days.FirstOrDefault(d => !d.IsToday && !d.IsSelected && !d.IsMouseOver);
        check(todayBtn is not null && selectedBtn is not null && ordinaryBtn is not null,
            $"AC1: 月视图缺少今天/选中/普通三态格（today={todayBtn is not null}, selected={selectedBtn is not null}, ordinary={ordinaryBtn is not null}）");
        if (todayBtn is null || selectedBtn is null || ordinaryBtn is null)
        {
            return;
        }

        Border SurfaceOf(CalendarDayButton b)
        {
            b.ApplyTemplate();
            return (Border)b.Template.FindName("Surface", b);
        }

        var todaySurface = SurfaceOf(todayBtn);
        var selectedSurface = SurfaceOf(selectedBtn);
        var ordinarySurface = SurfaceOf(ordinaryBtn);

        var calendarBg = ((SolidColorBrush)calendar.Background).Color;
        var todayBorder = ((SolidColorBrush)todaySurface.BorderBrush).Color;
        var todayFg = ((SolidColorBrush)todayBtn.Foreground).Color;
        var selectedBg = ((SolidColorBrush)selectedSurface.Background).Color;
        var selectedFg = ((SolidColorBrush)selectedBtn.Foreground).Color;

        var todayRingContrast = ContrastRatio(todayBorder, calendarBg);
        var todayTextContrast = ContrastRatio(todayFg, calendarBg);
        var selectedTextContrast = ContrastRatio(selectedFg, selectedBg);

        check(todaySurface.BorderThickness == new Thickness(1) &&
              todayBorder == Color.FromRgb(0x40, 0x39, 0x69) &&
              todayRingContrast >= 3.0 &&
              todayTextContrast >= 4.5 &&
              todayBtn.FontWeight == FontWeights.SemiBold &&
              todaySurface.Background is SolidColorBrush { Color.A: 0 },
            $"AC1: 今天格必须为暮蓝细圈（border={todayBorder}, thickness={todaySurface.BorderThickness}, ringContrast={todayRingContrast:F2}, textContrast={todayTextContrast:F2}）");

        check(selectedBg == Color.FromRgb(0x40, 0x39, 0x69) &&
              selectedFg == Color.FromRgb(0xFF, 0xFE, 0xFD) &&
              selectedTextContrast >= 4.5 &&
              selectedBtn.FontWeight == FontWeights.SemiBold,
            $"AC1: 选中格必须为靛蓝实底配珍珠白字（bg={selectedBg}, fg={selectedFg}, contrast={selectedTextContrast:F2}）");

        Color hoveredOrdinaryBg = default;
        Color hoveredTodayBg = default;
        Color hoveredTodayBorder = default;
        Color hoveredSelectedBg = default;

        MainWindowAlignmentAndPolishScenario.WithPointerHover(main, ordinaryBtn, () =>
        {
            hoveredOrdinaryBg = ((SolidColorBrush)ordinarySurface.Background).Color;
            capture("01b-864-countdown-calendar-hover", popup, 96.0);
        });
        MainWindowAlignmentAndPolishScenario.WithPointerHover(main, todayBtn, () =>
        {
            hoveredTodayBg = ((SolidColorBrush)todaySurface.Background).Color;
            hoveredTodayBorder = ((SolidColorBrush)todaySurface.BorderBrush).Color;
        });
        MainWindowAlignmentAndPolishScenario.WithPointerHover(main, selectedBtn, () =>
        {
            hoveredSelectedBg = ((SolidColorBrush)selectedSurface.Background).Color;
        });

        var hoverTextContrast = ContrastRatio(todayFg, hoveredOrdinaryBg);
        var hoverTodayRingContrast = ContrastRatio(hoveredTodayBorder, hoveredTodayBg);

        check(hoveredOrdinaryBg.A == 255 &&
              hoveredOrdinaryBg != calendarBg &&
              hoveredOrdinaryBg != selectedBg &&
              hoverTextContrast >= 4.5 &&
              hoveredTodayBg == hoveredOrdinaryBg &&
              hoveredTodayBorder == todayBorder &&
              hoverTodayRingContrast >= 3.0 &&
              hoveredSelectedBg == selectedBg,
            $"AC1: 悬停态须与常态和选中实底清晰区分且保留今天细圈（hoverBg={hoveredOrdinaryBg}, hoverTextContrast={hoverTextContrast:F2}, hoverTodayRing={hoverTodayRingContrast:F2}, selectedHoverBg={hoveredSelectedBg}）");

        // 高对比度往返验证
        using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
        {
            contrast.ChangeColors(HighContrastPalette);
            SettleLayout(main);
            var hcSurfaceBg = ((SolidColorBrush)calendar.Background).Color;
            var hcTodayBorder = ((SolidColorBrush)todaySurface.BorderBrush).Color;
            var hcSelectedBg = ((SolidColorBrush)selectedSurface.Background).Color;
            var hcSelectedFg = ((SolidColorBrush)selectedBtn.Foreground).Color;
            Color hcHoverBg = default;
            MainWindowAlignmentAndPolishScenario.WithPointerHover(main, ordinaryBtn, () =>
            {
                hcHoverBg = ((SolidColorBrush)ordinarySurface.Background).Color;
            });
            check(hcSurfaceBg == HighContrastPalette.Window &&
                  hcTodayBorder == HighContrastPalette.Highlight &&
                  hcSelectedBg == HighContrastPalette.Highlight &&
                  hcSelectedFg == HighContrastPalette.HighlightText &&
                  hcHoverBg == HighContrastPalette.Highlight,
                $"AC1: 高对比度下日历三态映射异常（bg={hcSurfaceBg}, today={hcTodayBorder}, sel={hcSelectedBg}/{hcSelectedFg}, hover={hcHoverBg}）");
        }

        theme.Apply();
        SettleLayout(main);
        check(((SolidColorBrush)selectedSurface.Background).Color == selectedBg &&
              ((SolidColorBrush)todaySurface.BorderBrush).Color == todayBorder,
            "AC1: 高对比度往返后日历未恢复暮蓝海岸配色");

        measurements.Add(
            $"contrast:todayRing={todayRingContrast:F2},todayText={todayTextContrast:F2},selectedText={selectedTextContrast:F2},hoverText={hoverTextContrast:F2},hoverTodayRing={hoverTodayRingContrast:F2}");
    }

    private static void VerifyTimeTypingAndSegmentStepping(
        MainWindow main,
        TextBox timeBox,
        string label,
        Action<bool, string> check)
    {
        Keyboard.Focus(timeBox);
        SettleLayout(main);

        timeBox.Text = "09:15:42";
        SettleLayout(main);
        check(TimeInputBehavior.GetValue(timeBox) == new TimeSpan(9, 15, 42) &&
              !TimeInputBehavior.GetHasInvalidText(timeBox),
            $"{label}: 直接键入 09:15:42 解析异常");

        // 逐段步进与回绕：时 / 分 / 秒
        timeBox.Text = "23:59:59";
        SettleLayout(main);

        timeBox.CaretIndex = 1;
        check(WindowValidationInput.RaisePreviewKey(timeBox, Key.Up) &&
              timeBox.Text == "00:59:59" && timeBox.SelectionStart == 0 && timeBox.SelectionLength == 2,
            $"{label}: 小时段 23 上步进回绕异常（text='{timeBox.Text}', sel={timeBox.SelectionStart}/{timeBox.SelectionLength}）");
        check(WindowValidationInput.RaisePreviewKey(timeBox, Key.Down) &&
              timeBox.Text == "23:59:59" && timeBox.SelectionStart == 0 && timeBox.SelectionLength == 2,
            $"{label}: 小时段 00 下步进回绕异常（text='{timeBox.Text}'）");

        timeBox.CaretIndex = 4;
        check(WindowValidationInput.RaisePreviewKey(timeBox, Key.Up) &&
              timeBox.Text == "23:00:59" && timeBox.SelectionStart == 3 && timeBox.SelectionLength == 2,
            $"{label}: 分钟段 59 上步进回绕异常（text='{timeBox.Text}'）");
        check(WindowValidationInput.RaisePreviewKey(timeBox, Key.Down) &&
              timeBox.Text == "23:59:59" && timeBox.SelectionStart == 3 && timeBox.SelectionLength == 2,
            $"{label}: 分钟段 00 下步进回绕异常（text='{timeBox.Text}'）");

        timeBox.CaretIndex = 7;
        check(WindowValidationInput.RaisePreviewKey(timeBox, Key.Up) &&
              timeBox.Text == "23:59:00" && timeBox.SelectionStart == 6 && timeBox.SelectionLength == 2,
            $"{label}: 秒段 59 上步进回绕异常（text='{timeBox.Text}'）");
        check(WindowValidationInput.RaisePreviewKey(timeBox, Key.Down) &&
              timeBox.Text == "23:59:59" && timeBox.SelectionStart == 6 && timeBox.SelectionLength == 2,
            $"{label}: 秒段 00 下步进回绕异常（text='{timeBox.Text}'）");
    }

    private static void VerifyEscapePriority(
        MainWindow main,
        WpfUiDatePicker picker,
        string label,
        Func<bool> editStateIntact,
        Action<bool, string> check)
    {
        var originalDate = picker.SelectedDate ?? new DateTime(2026, 7, 19);
        picker.SelectedDate = originalDate;
        picker.DisplayDate = originalDate;
        SettleLayout(main);
        picker.ApplyTemplate();
        var button = picker.Template.FindName("PART_Button", picker) as Button;
        var popup = picker.Template.FindName("PART_Popup", picker) as Popup;
        if (button is null || popup is null)
        {
            check(false, $"{label}: Esc 检验缺少 PART_Button/PART_Popup");
            return;
        }

        // 月视图下改变选中再按 Esc
        var (_, cal, item) = OpenCalendarViaButton(main, picker, $"{label}-Esc月视图", check);
        if (cal is not null)
        {
            cal.SelectedDate = originalDate.AddDays(3);
            SettleLayout(main);
            var handled = WindowValidationInput.RaisePreviewKey(cal, Key.Escape);
            var closed = WindowValidationInput.WaitForPopupClosed(popup);
            SettleLayout(main);
            var focusReturned = picker.IsKeyboardFocusWithin && ReferenceEquals(Keyboard.FocusedElement, button);
            check(handled && closed && !picker.IsDropDownOpen &&
                  picker.SelectedDate?.Date == originalDate.Date &&
                  focusReturned && editStateIntact(),
                $"{label}: 月视图 Esc 须先收日历、还原旧日期、返焦原控件且不退出编辑（handled={handled}, closed={closed}, date={picker.SelectedDate:yyyy-MM-dd}, focus={focusReturned}, intact={editStateIntact()}）");
        }

        // 年视图下按 Esc（即使焦点停留在 PART_Button 也须优先收日历）
        var (_, calYear, itemYear) = OpenCalendarViaButton(main, picker, $"{label}-Esc年视图", check);
        if (calYear is not null && itemYear?.Template.FindName("PART_HeaderButton", itemYear) is Button header)
        {
            header.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);
            Keyboard.Focus(button);
            SettleLayout(main);
            var handledOnButton = WindowValidationInput.RaisePreviewKey(button, Key.Escape);
            var closedOnButton = WindowValidationInput.WaitForPopupClosed(popup);
            SettleLayout(main);
            var focusReturned = picker.IsKeyboardFocusWithin && ReferenceEquals(Keyboard.FocusedElement, button);
            check(handledOnButton && closedOnButton && !picker.IsDropDownOpen &&
                  picker.SelectedDate?.Date == originalDate.Date &&
                  focusReturned && editStateIntact(),
                $"{label}: 年视图/按钮焦点 Esc 须先收日历并返焦原控件且不退出编辑（handled={handledOnButton}, closed={closedOnButton}, focus={focusReturned}, intact={editStateIntact()}）");
        }
    }

    private static void SelectDayByKeyboard(
        MainWindow main,
        WpfUiDatePicker picker,
        DateTime startDate,
        Key moveKey,
        DateTime expectedDate,
        string label,
        Action<bool, string> check)
    {
        var (_, cal, _) = OpenCalendarViaButton(main, picker, $"AC3-{label}-键盘选日", check);
        if (cal is null)
        {
            return;
        }

        var startBtn = VisualDescendants<CalendarDayButton>(cal)
            .FirstOrDefault(d => d.DataContext is DateTime dt && dt.Date == startDate.Date);
        check(startBtn is not null, $"AC3-{label}: 键盘选日未找到起始日 {startDate:yyyy-MM-dd}");
        if (startBtn is not null)
        {
            Keyboard.Focus(startBtn);
            SettleLayout(main);
            WindowValidationInput.RaiseKey(startBtn, moveKey);
            SettleLayout(main);
            if (Keyboard.FocusedElement is CalendarDayButton moved)
            {
                WindowValidationInput.RaisePreviewKey(moved, Key.Enter);
                WindowValidationInput.RaiseKey(moved, Key.Enter);
                SettleLayout(main);
            }
        }

        check(!picker.IsDropDownOpen && picker.SelectedDate?.Date == expectedDate.Date,
            $"AC3-{label}: 纯键盘选日结果异常（open={picker.IsDropDownOpen}, date={picker.SelectedDate:yyyy-MM-dd}, expected={expectedDate:yyyy-MM-dd}）");
    }

    private static void VerifyDateTextFits(
        MainWindow main,
        WpfUiDatePicker picker,
        string expectedText,
        string label,
        Action<bool, string> check)
    {
        picker.ApplyTemplate();
        SettleLayout(main);
        var textBox = picker.Template.FindName("PART_TextBox", picker) as DatePickerTextBox;
        textBox?.ApplyTemplate();
        var host = textBox?.Template.FindName("PART_ContentHost", textBox) as ScrollViewer;
        check(textBox is not null && host is not null &&
              string.Equals(textBox.Text, expectedText, StringComparison.Ordinal) &&
              host.ViewportWidth > 0 &&
              host.ExtentWidth <= host.ViewportWidth + GeometryTolerance,
            $"{label}: 日期文案「{expectedText}」显示不完整或截字（actual='{textBox?.Text}', extent={host?.ExtentWidth:0.##}, viewport={host?.ViewportWidth:0.##}）");
    }

    private static void VerifyHeaderTextFits(Button headerBtn, string label, Action<bool, string> check)
    {
        var text = headerBtn.Content?.ToString() ?? string.Empty;
        var dpi = VisualTreeHelper.GetDpi(headerBtn).PixelsPerDip;
        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface(headerBtn.FontFamily, headerBtn.FontStyle, headerBtn.FontWeight, headerBtn.FontStretch),
            headerBtn.FontSize,
            Brushes.Black,
            dpi > 0 ? dpi : 1.0);
        var available = headerBtn.ActualWidth - headerBtn.Padding.Left - headerBtn.Padding.Right;
        check(!string.IsNullOrWhiteSpace(text) && formatted.Width <= available + 1.0,
            $"AC1: 日历标题「{text}」（{label}）被裁切（textWidth={formatted.Width:0.##}, available={available:0.##}, buttonW={headerBtn.ActualWidth:0.##}）");
    }

    private static void VerifyPopupInsideWindow(
        FrameworkElement root,
        Popup popup,
        string label,
        Action<bool, string> check,
        List<string> measurements)
    {
        var surface = OverlaySurfaceMaterial.ResolveVisibleSurface(popup);
        surface.UpdateLayout();
        var topLeft = root.PointFromScreen(surface.PointToScreen(new Point(0, 0)));
        var bottomRight = root.PointFromScreen(surface.PointToScreen(new Point(surface.ActualWidth, surface.ActualHeight)));
        var surfaceRect = new Rect(topLeft, bottomRight);
        var windowRect = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
        var inside = surfaceRect.Left >= -1.0 &&
                     surfaceRect.Top >= -1.0 &&
                     surfaceRect.Right <= windowRect.Right + 1.0 &&
                     surfaceRect.Bottom <= windowRect.Bottom + 1.0;
        measurements.Add($"{label}:popupSurface={surfaceRect.Left:0.#},{surfaceRect.Top:0.#},{surfaceRect.Width:0.#}x{surfaceRect.Height:0.#},window={windowRect.Width:0.#}x{windowRect.Height:0.#},inside={inside}");
        check(inside,
            $"{label}: 日历弹层越出窗口边界（surface={surfaceRect}, window={windowRect}）");
    }

    private static string CaptureFrame(
        FrameworkElement root,
        Popup? openPopup,
        string directory,
        string id,
        double dpi,
        Action<bool, string> check)
    {
        if (!MinminCountdown.ValidationReport.ShouldCaptureAuxiliaryEvidence()) return string.Empty;
        var scale = dpi / 96.0;
        var widthDip = root.ActualWidth;
        var heightDip = root.ActualHeight;
        var pixelWidth = Math.Max(1, (int)Math.Round(widthDip * scale));
        var pixelHeight = Math.Max(1, (int)Math.Round(heightDip * scale));

        var baseShot = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);
        baseShot.Render(root);

        BitmapSource finalShot = baseShot;
        if (openPopup is { IsOpen: true, Child: FrameworkElement popupChild })
        {
            popupChild.UpdateLayout();
            var slot = popupChild.Margin;
            var outerSlot = OverlaySurfaceMaterial.MeasureOuterSlot(popupChild);
            var outerDipW = Math.Max(1.0, outerSlot.Width);
            var outerDipH = Math.Max(1.0, outerSlot.Height);
            var outerPxW = Math.Max(1, (int)Math.Ceiling(outerDipW * scale));
            var outerPxH = Math.Max(1, (int)Math.Ceiling(outerDipH * scale));
            var popupShot = new RenderTargetBitmap(outerPxW, outerPxH, dpi, dpi, PixelFormats.Pbgra32);
            popupShot.Render(popupChild);

            var childTopLeftDip = root.PointFromScreen(popupChild.PointToScreen(new Point(0, 0)));
            var outerTopLeftDip = new Point(childTopLeftDip.X - slot.Left, childTopLeftDip.Y - slot.Top);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawImage(baseShot, new Rect(0, 0, widthDip, heightDip));
                dc.DrawImage(popupShot, new Rect(outerTopLeftDip.X, outerTopLeftDip.Y, outerDipW, outerDipH));
            }

            var composited = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);
            composited.Render(visual);
            finalShot = composited;
        }

        var fullPath = Path.Combine(directory, id + ".png");
        using (var file = File.Create(fullPath))
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(finalShot));
            encoder.Save(file);
        }

        check(File.Exists(fullPath) && new FileInfo(fullPath).Length > 0, $"实拍文件写入失败：{fullPath}");
        return fullPath;
    }

    private static void ClickCalendarDayButton(MainWindow main, CalendarDayButton dayButton)
    {
        var down = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent,
            Source = dayButton
        };
        dayButton.RaiseEvent(down);
        dayButton.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonDownEvent,
            Source = dayButton
        });
        dayButton.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent,
            Source = dayButton
        });
        dayButton.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonUpEvent,
            Source = dayButton
        });
        WindowValidationInput.Pump(main.Dispatcher);
    }

    private static bool HasOverlap(Rect[] rects) =>
        rects.Where((rect, index) => rects.Skip(index + 1).Any(other =>
        {
            var shared = Rect.Intersect(rect, other);
            return !shared.IsEmpty && shared.Width > GeometryTolerance && shared.Height > GeometryTolerance;
        })).Any();

    private static double ContrastRatio(Color a, Color b)
    {
        var l1 = RelativeLuminance(a);
        var l2 = RelativeLuminance(b);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    private static double RelativeLuminance(Color c)
    {
        static double Channel(byte b)
        {
            var v = b / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(c.R)) + (0.7152 * Channel(c.G)) + (0.0722 * Channel(c.B));
    }

    private static MainWindow CreateMainWindow(
        DesktopWorkspace workspace,
        HolidayCalendar calendar,
        string diagnosticPath,
        string assetRoot) =>
        new(workspace, calendar, new DiagnosticLogger(diagnosticPath), assetRoot)
        {
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = 24,
            Top = 16,
            Opacity = 0
        };

    private static TagRecord CreateTag(DesktopWorkspace workspace, string name, string color)
    {
        Apply(workspace, new CreateTagChange(name, color), Application.Current.Dispatcher);
        return workspace.Snapshot.Settings.Tags.Single(t => t.Name == name);
    }

    private static T Required<T>(MainWindow main, string name) where T : FrameworkElement =>
        main.FindName(name) as T
        ?? throw new InvalidOperationException($"管理窗口缺少控件 {name}（{typeof(T).Name}）。");

    private sealed class MutableClock(DateTimeOffset initialUtc) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = initialUtc.ToUniversalTime();
    }
}
