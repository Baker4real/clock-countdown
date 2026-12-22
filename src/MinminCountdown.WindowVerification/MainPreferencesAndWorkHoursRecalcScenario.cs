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

namespace MinminCountdown.WindowVerification;

// #396：显示设置保存、收起与工时重算（故事 2、7、8、23 · 稿 22、38）。
// 覆盖：海岸仅留标题区与暮蓝珠光表面（含高对比往返）、四档精度/月薪/上下班工时可见字段名与纯键盘操作、
// 四档精度仅改悬浮倒计时格式（截止/到期判断/排序不变）、工作日工时重算立即更新电车与收入且不补播到站、
// 零薪无伪造金额、隐私遮罩跨设置保存与切页保持、负薪/无效时刻/顺序错误/写盘失败零污染并保留草稿指向首错、
// 取消回滚 vs Esc/外部点击收起保留草稿、退出草稿提醒（DescribeUnsavedExitWork）、置顶即时且不随取消回滚、
// 720x560 窄窗全可达与四态 144 DPI 实拍。
internal static class MainPreferencesAndWorkHoursRecalcScenario
{
    private const double GeometryTolerance = 0.5;
    private const double CaptureDpi = 144.0;
    private const string HiddenEarningsText = FloatingBottomStatus.HiddenEarningsText;

    // 2026-07-17 16:31:24 +08:00（北京时间，2026 年 7 月共 23 个工作日，当天为有效工作日）
    private static readonly DateTimeOffset BaseUtc = new(2026, 7, 17, 8, 31, 24, TimeSpan.Zero);

    private static readonly ApplicationTheme.SystemContrastPalette DarkHighContrast = new(
        Window: Color.FromRgb(8, 12, 20),
        WindowText: Colors.White,
        Control: Color.FromRgb(22, 32, 48),
        ControlText: Colors.White,
        Highlight: Colors.Yellow,
        HighlightText: Colors.Black,
        GrayText: Colors.Silver);

    private static readonly ApplicationTheme.SystemContrastPalette LightHighContrast = new(
        Window: Colors.White,
        WindowText: Colors.Black,
        Control: Color.FromRgb(235, 238, 244),
        ControlText: Colors.Black,
        Highlight: Color.FromRgb(0x37, 0x00, 0x6E),
        HighlightText: Colors.White,
        GrayText: Color.FromRgb(0x60, 0x00, 0x00));

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme, string? assetRoot = null)
    {
        var settingsPath = Path.Combine(Path.GetTempPath(), $"main-preferences-396-{Guid.NewGuid():N}.settings.json");
        var output = Directory.CreateDirectory(Path.Combine(
            "logs",
            "ui-captures",
            $"{DateTime.UtcNow:yyyyMMddTHHmmssfffffffZ}-main-preferences-396"));
        var effectiveAssetRoot = assetRoot ?? AppContext.BaseDirectory;
        var failures = new List<string>();
        var measurements = new List<string>();
        var capturedPaths = new List<string>();
        var announcements = new List<(string Id, string Text, AutomationLiveSetting Live)>();

        void ObserveAnnouncement(TextBlock block) => announcements.Add((
            AutomationProperties.GetAutomationId(block) ?? string.Empty,
            AutomationProperties.GetName(block) ?? string.Empty,
            AutomationProperties.GetLiveSetting(block)));

        void Check(bool condition, string message)
        {
            if (!condition)
            {
                failures.Add(message);
            }
        }

        MainWindow? main = null;
        FloatingWindow? floating = null;
        UiAccessibility.Announced += ObserveAnnouncement;
        try
        {
            var clock = new MutableClock(BaseUtc);
            var files = new RecordingFaultFileOperations(settingsPath);
            var store = new SettingsStore(fileOperations: files, clock: clock);
            var workspace = DesktopWorkspace.Load(settingsPath, store);

            // 预置工作日初始设置：秒级精度、月薪 4600.00（23 个工作日 -> 日薪 200.00）、09:00-18:00
            var seededPrefs = workspace.Apply(new SavePreferencesChange(
                "Second",
                4600.00m,
                new TimeSpan(9, 0, 0),
                new TimeSpan(18, 0, 0)));
            Check(seededPrefs.Succeeded, $"初始化偏好夹具失败：{seededPrefs.Error}");

            using var calendar = new HolidayCalendar(effectiveAssetRoot);
            using var monitor = MonitorWorkAreaResolver.OverrideForValidation(
                new MonitorWorkArea(new Rect(0, 0, 1920, 1032), 1, 1));

            main = CreateMainWindow(workspace, calendar, settingsPath + ".jsonl", effectiveAssetRoot);
            floating = CreateFloatingWindow(workspace, calendar, effectiveAssetRoot);
            using var tracking = ValidationExercises.OverrideWindowTrackingCapacityForValidation(main, new Size(3840, 2160));
            main.Width = 864;
            main.Height = 1000;
            main.Show();
            main.Activate();
            floating.Show();

            var calendarLoad = calendar.RefreshAsync(clock.UtcNow, CancellationToken.None);
            Check(WindowValidationInput.WaitUntil(main.Dispatcher, () => calendarLoad.IsCompletedSuccessfully && calendar.State == "Ready", 5000),
                $"2026 随包节假日日历应就绪（state={calendar.State}）");

            main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
            main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
            floating.ShowWorkspace(WorkspaceKind.Countdowns);
            floating.UpdateTime(clock.UtcNow);
            SettleLayout(main);
            SettleFloating(floating);

            var root = (FrameworkElement)main.Content;
            string Capture(string id, Popup? openPopup = null)
            {
                var file = CaptureFrame(root, openPopup, output.FullName, id, CaptureDpi, Check);
                capturedPaths.Add(file);
                return file;
            }

            // =========================================================================
            // AC1：海岸仅留标题区与暮蓝珠光表面（含高对比往返）、四档精度/薪资/工时可见字段名、
            //      纯键盘输入/步进/保存/取消与防重入、四档精度仅改变悬浮倒计时格式
            // =========================================================================
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                VerifyAc1CoastSurfaceKeyboardAndFourPrecisions(
                    main,
                    floating,
                    workspace,
                    clock,
                    files,
                    theme,
                    root,
                    Check,
                    measurements,
                    Capture);
            }

            // =========================================================================
            // AC2：工作日工时重算电车与收入且绝不补播到站、零薪无伪造金额、隐私遮罩跨页与保存保持、
            //      负薪/无效时刻/顺序错误/写失败零污染、保留草稿、就近报错、聚焦首错与单次恢复保存
            // =========================================================================
            VerifyAc2WorkHoursRecalcZeroSalaryPrivacyAndFaults(
                main,
                floating,
                workspace,
                settingsPath,
                clock,
                files,
                theme,
                root,
                announcements,
                Check,
                measurements,
                Capture);

            // =========================================================================
            // AC3：取消回滚 vs Esc/外部点击收起保留草稿、退出草稿提醒（DescribeUnsavedExitWork）、
            //      窗口置顶即时且不随取消回滚、720x560 窄窗无越界全可达与实拍
            // =========================================================================
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                VerifyAc3CancelVsDismissExitDraftTopmostAndNarrow(
                    main,
                    floating,
                    workspace,
                    files,
                    root,
                    Check,
                    measurements,
                    Capture);
            }

            File.WriteAllLines(Path.Combine(output.FullName, "measurements.txt"), measurements);
            File.WriteAllLines(Path.Combine(output.FullName, "captures.txt"), capturedPaths);
            File.WriteAllLines(
                Path.Combine(output.FullName, "summary.txt"),
                failures.Count == 0 ? ["PASS"] : failures);
            Console.Error.WriteLine($"MAIN_PREFERENCES_396_DIR={output.FullName}");
            return (failures.Count == 0, string.Join(" | ", failures));
        }
        catch (Exception ex)
        {
            var detail = $"显示设置与工时重算场景异常：{ex.GetType().Name}: {ex.Message} | {ex.StackTrace}";
            failures.Add(detail);
            File.WriteAllLines(Path.Combine(output.FullName, "measurements.txt"), measurements);
            File.WriteAllLines(Path.Combine(output.FullName, "captures.txt"), capturedPaths);
            File.WriteAllLines(Path.Combine(output.FullName, "summary.txt"), failures);
            Console.Error.WriteLine($"MAIN_PREFERENCES_396_DIR={output.FullName}");
            Console.Error.WriteLine(detail);
            return (false, string.Join(" | ", failures));
        }
        finally
        {
            UiAccessibility.Announced -= ObserveAnnouncement;
            if (floating is not null)
            {
                floating.Close();
                WindowValidationInput.Pump(floating.Dispatcher);
            }

            if (main is not null)
            {
                WindowValidationInput.ClosePopupForCleanup(Required<Popup>(main, "PreferencesPopup"));
                main.Close();
                WindowValidationInput.Pump(main.Dispatcher);
            }

            theme.Apply();
            DeleteSettingsFiles(settingsPath);
            if (File.Exists(settingsPath + ".jsonl"))
            {
                File.Delete(settingsPath + ".jsonl");
            }
        }
    }

    private static void VerifyAc1CoastSurfaceKeyboardAndFourPrecisions(
        MainWindow main,
        FloatingWindow floating,
        DesktopWorkspace workspace,
        MutableClock clock,
        RecordingFaultFileOperations files,
        ApplicationTheme theme,
        FrameworkElement root,
        Action<bool, string> check,
        List<string> measurements,
        Func<string, Popup?, string> capture)
    {
        var trigger = Required<Button>(main, "PreferencesButton");
        var popup = Required<Popup>(main, "PreferencesPopup");
        var surface = Required<Border>(main, "CountdownPreferencesSurface");
        var title = Required<TextBlock>(main, "CountdownPreferencesTitle");
        var commandBar = Required<Grid>(main, "MainCommandBarZone");
        var precision = Required<ComboBox>(main, "DisplayPrecision");
        var precisionLabel = Required<TextBlock>(main, "DisplayPrecisionLabel");
        var salary = Required<TextBox>(main, "MonthlySalary");
        var salaryLabel = Required<TextBlock>(main, "MonthlySalaryLabel");
        var workStart = Required<TextBox>(main, "WorkStart");
        var workStartLabel = Required<TextBlock>(main, "WorkStartLabel");
        var workEnd = Required<TextBox>(main, "WorkEnd");
        var workEndLabel = Required<TextBlock>(main, "WorkEndLabel");
        var cancel = Required<Button>(main, "CancelPreferencesButton");
        var save = Required<Button>(main, "SavePreferencesButton");

        // 1) 海岸仅留管理窗标题区，设置弹层本身无任何海岸图像、呈现干净珠光暮蓝表面
        var coastDecoration = Required<Image>(main, "CountdownReferenceDecoration");
        var coastBounds = Bounds(coastDecoration, root);
        check(coastDecoration.IsVisible &&
              coastBounds.Bottom <= 182.5 &&
              main.MainReferenceDecorationsAreNonInteractive,
            $"AC1: 海岸场景必须仅留在标题区（bottom={coastBounds.Bottom:0.##}）");

        // 通过纯键盘触发（聚焦设置齿轮 + Click）打开显示设置弹层
        OpenPreferencesPopupViaKeyboard(main, trigger, popup, precision, check, "AC1-默认打开");
        check(VisualDescendants<Image>(surface).Count() == 0,
            "AC1: 显示设置弹层内部不得包含任何海岸或装饰图像");

        // 核对表面材质、宽度、右轴对齐与对比度
        var surfaceBg = BrushColor(surface.Background);
        var titleFg = BrushColor(title.Foreground);
        var labelFg = BrushColor(precisionLabel.Foreground);
        var titleCr = ContrastRatio(titleFg, surfaceBg);
        var labelCr = ContrastRatio(labelFg, surfaceBg);
        var surfaceScreenRight = ScreenRightPixels(surface);
        var commandScreenRight = ScreenRightPixels(commandBar);
        var surfaceInRoot = SurfaceRectInRoot(root, surface);
        measurements.Add($"AC1 864x1000 surface={surfaceInRoot} width={surface.ActualWidth:0.##} rightPx={surfaceScreenRight:0.#} cmdRightPx={commandScreenRight:0.#} titleCR={titleCr:F2} labelCR={labelCr:F2}");
        check(Math.Abs(surface.ActualWidth - 444.0) <= GeometryTolerance &&
              surfaceBg == Color.FromRgb(0xFF, 0xFE, 0xFD) &&
              titleFg == Color.FromRgb(0x31, 0x34, 0x56) &&
              labelFg == Color.FromRgb(0x48, 0x43, 0x71) &&
              titleCr >= 4.5 &&
              labelCr >= 4.5 &&
              surfaceInRoot.Left >= -1.0 &&
              surfaceInRoot.Right <= 865.0 &&
              Math.Abs(surfaceScreenRight - commandScreenRight) <= 1.5,
            $"AC1: 默认尺寸显示设置弹层须为 444 DIP 干净珠光暮蓝表面并右对齐命令栏（surface={surfaceInRoot}, rightPx={surfaceScreenRight:0.#}, cmdRightPx={commandScreenRight:0.#}, bg={surfaceBg}, titleFg={titleFg}）");

        // 稿 22：默认 864x1000 设置弹层 144 DPI 实拍
        capture("01-default-864x1000-preferences-144dpi", popup);

        // 2) 高对比度往返：切入系统高对比后映射系统色并去投影，退出后恢复暮蓝珠光色且不丢打开状态
        foreach (var palette in new[] { DarkHighContrast, LightHighContrast })
        {
            using var hc = ApplicationTheme.OverrideHighContrastForValidation(true);
            hc.ChangeColors(palette);
            theme.Apply();
            SettleLayout(main);
            surface.UpdateLayout();
            check(popup.IsOpen &&
                  BrushColor(surface.Background) == palette.Window &&
                  BrushColor(surface.BorderBrush) == palette.WindowText &&
                  BrushColor(title.Foreground) == palette.WindowText &&
                  surface.Effect is null,
                $"AC1: 高对比模式（Window={palette.Window}）下设置弹层应切为系统色、去除投影并保持打开");
        }

        theme.Apply();
        SettleLayout(main);
        surface.UpdateLayout();
        check(popup.IsOpen &&
              BrushColor(surface.Background) == Color.FromRgb(0xFF, 0xFE, 0xFD) &&
              BrushColor(title.Foreground) == Color.FromRgb(0x31, 0x34, 0x56) &&
              surface.Effect is not null,
            "AC1: 退出系统高对比后显示设置弹层应完整恢复暮蓝珠光表面与弥散投影");

        // 3) 四档精度、月薪与上下班工时可见字段名 + LabeledBy 关系
        var expectedLabels = new (TextBlock Label, Control Target, string ExpectedText)[]
        {
            (precisionLabel, precision, "显示精度"),
            (salaryLabel, salary, "月薪（元）"),
            (workStartLabel, workStart, "上班时间"),
            (workEndLabel, workEnd, "下班时间")
        };
        foreach (var (label, target, expectedText) in expectedLabels)
        {
            var labelPeer = FrameworkElementAutomationPeer.CreatePeerForElement(label);
            var peerLabel = FrameworkElementAutomationPeer.CreatePeerForElement(target)?.GetLabeledBy();
            check(label.IsVisible &&
                  string.Equals(label.Text, expectedText, StringComparison.Ordinal) &&
                  ReferenceEquals(AutomationProperties.GetLabeledBy(target), label) &&
                  labelPeer is not null &&
                  ReferenceEquals(peerLabel, labelPeer) &&
                  string.Equals(peerLabel?.GetName(), expectedText, StringComparison.Ordinal),
                $"AC1: 字段 {target.Name} 必须有可见字段名「{expectedText}」且 LabeledBy 对齐（actual={label.Text}/{peerLabel?.GetName()}）");
        }

        var precisionItems = precision.Items.Cast<object>().Select(item => item?.ToString() ?? string.Empty).ToArray();
        check(precisionItems.SequenceEqual(["天", "小时", "分钟", "秒"]),
            $"AC1: 显示精度必须提供精确四档选项（actual={string.Join(",", precisionItems)}）");

        // 4) 纯键盘操作流：完整 Tab 循环、嵌套下拉 F4/方向键/Esc、薪资与时刻步进、防重入保存
        var expectedTabCycle = new Control[] { precision, salary, workStart, workEnd, cancel, save };
        Keyboard.Focus(precision);
        SettleLayout(main);
        for (var i = 0; i < expectedTabCycle.Length; i++)
        {
            var current = expectedTabCycle[i];
            check(current.IsKeyboardFocusWithin,
                $"AC1: Tab 循环第 {i} 步焦点应位于 {current.Name}（actual={DescribeElement(Keyboard.FocusedElement)}）");
            current.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            SettleLayout(main);
        }

        check(precision.IsKeyboardFocusWithin,
            $"AC1: 完整 Tab 循环应从 SavePreferencesButton 回到 DisplayPrecision（actual={DescribeElement(Keyboard.FocusedElement)}）");

        // 嵌套下拉 F4 打开 + Esc 仅关下拉不关弹层
        if (!WindowValidationInput.RaisePreviewKey(precision, Key.F4))
        {
            WindowValidationInput.RaiseKey(precision, Key.F4);
        }

        SettleLayout(main);
        check(precision.IsDropDownOpen && popup.IsOpen, "AC1: 显示精度 F4 应打开嵌套下拉");
        if (!WindowValidationInput.RaisePreviewKey(precision, Key.Escape))
        {
            WindowValidationInput.RaiseKey(precision, Key.Escape);
        }

        var nestedPopup = precision.Template?.FindName("PART_Popup", precision) as Popup;
        check(nestedPopup is not null &&
              WindowValidationInput.WaitForPopupClosed(nestedPopup) &&
              !precision.IsDropDownOpen &&
              popup.IsOpen &&
              precision.IsKeyboardFocusWithin,
            "AC1: 显示精度下拉按 Esc 仅收起下拉，设置弹层保持打开且焦点留于显示精度");

        // 月薪键盘 Up/Down 步进 + 上下班时刻键盘光标分段步进
        Keyboard.Focus(salary);
        SettleLayout(main);
        var salaryBeforeStep = salary.Text;
        _ = WindowValidationInput.RaisePreviewKey(salary, Key.Up);
        SettleLayout(main);
        check(salary.Text == 4601.00m.ToString("N2", CultureInfo.CurrentCulture),
            $"AC1: 月薪键盘 Up 步进应增 1（actual={salary.Text}）");
        _ = WindowValidationInput.RaisePreviewKey(salary, Key.Down);
        SettleLayout(main);
        check(salary.Text == salaryBeforeStep,
            $"AC1: 月薪键盘 Down 步进应还原（actual={salary.Text}）");

        Keyboard.Focus(workStart);
        SettleLayout(main);
        workStart.CaretIndex = 0;
        _ = WindowValidationInput.RaisePreviewKey(workStart, Key.Up);
        SettleLayout(main);
        check(workStart.Text == "10:00", $"AC1: 上班时间小时段 Up 步进应为 10:00（actual={workStart.Text}）");
        workStart.CaretIndex = 4;
        _ = WindowValidationInput.RaisePreviewKey(workStart, Key.Up);
        SettleLayout(main);
        check(workStart.Text == "10:01", $"AC1: 上班时间分钟段 Up 步进应为 10:01（actual={workStart.Text}）");
        // 通过键盘取消按钮恢复原状并返焦
        Keyboard.Focus(cancel);
        SettleLayout(main);
        ActivateButtonViaKeyboard(cancel, Key.Space);
        check(WindowValidationInput.WaitUntil(main.Dispatcher, () => !popup.IsOpen && trigger.IsKeyboardFocusWithin, 1000) &&
              workStart.Text == "09:00",
            "AC1: 纯键盘激活取消按钮应回滚步进改动、收起弹层并返焦齿轮");

        // 防重入验证：按住 Enter/Space 的 repeat 按键在 SavePreferencesButton 上被拦截，不产生多余写盘
        OpenPreferencesPopupViaKeyboard(main, trigger, popup, precision, check, "AC1-防重入");
        Keyboard.Focus(save);
        SettleLayout(main);
        var writesBeforeRepeat = files.CommitCount;
        var repeatEnterHandled = RaiseRepeatedKeyDown(save, Key.Enter);
        var repeatSpaceHandled = RaiseRepeatedKeyDown(save, Key.Space);
        SettleLayout(main);
        check(repeatEnterHandled && repeatSpaceHandled && files.CommitCount == writesBeforeRepeat,
            $"AC1: SavePreferencesButton 重复 Enter/Space 按键必须被拦截且 0 次写盘（enter={repeatEnterHandled}, space={repeatSpaceHandled}, writes={files.CommitCount - writesBeforeRepeat}）");

        // 5) 四档精度保存：仅改变悬浮倒计时文字格式；截止时间、到期判断与排序顺序完全不变
        var nearTargetUtc = clock.UtcNow.AddSeconds(30);                        // 剩余 30 秒（< 1 天，临界未到期）
        var farTargetUtc = clock.UtcNow.AddDays(3).AddHours(3).AddMinutes(13).AddSeconds(46); // 3 天 03 时 13 分 46 秒
        var expiredTargetUtc = clock.UtcNow.AddSeconds(-1);                     // 已到期 1 秒
        Apply(workspace, new SaveCountdownChange(null, "临界近目标", nearTargetUtc, []), main.Dispatcher);
        Apply(workspace, new SaveCountdownChange(null, "海边远目标", farTargetUtc, []), main.Dispatcher);
        Apply(workspace, new SaveCountdownChange(null, "已过期目标", expiredTargetUtc, []), main.Dispatcher);
        main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
        floating.UpdateTime(clock.UtcNow);
        SettleLayout(main);
        SettleFloating(floating);

        var baselineOrder = workspace.Snapshot.VisibleCountdowns.Select(c => (c.Name, c.TargetUtc)).ToArray();
        check(baselineOrder.Select(x => x.Name).SequenceEqual(["临界近目标", "海边远目标", "已过期目标"]),
            $"AC1: 初始倒计时排序异常（actual={string.Join(",", baselineOrder.Select(x => x.Name))}）");

        var precisionCases = new (int Index, string Key, string ExpectedWorkdayDisplay, string ExpectedNearDisplay, string ExpectedFarDisplay, string ExpectedNearRaw, string ExpectedFarRaw)[]
        {
            (0, "Day",    "少于 1 天",         "少于 1 天",         "3 天",               "0 天",                        "3 天"),
            (1, "Hour",   "01 时",             "00 时",             "3 天 03 时",         "0 天 00 小时",                 "3 天 03 小时"),
            (2, "Minute", "01 时 28 分",        "00 时 00 分",       "3 天 03 时 13 分",    "0 天 00 小时 00 分钟",          "3 天 03 小时 13 分钟"),
            (3, "Second", "01 时 28 分 36 秒",   "00 时 00 分 30 秒", "3 天 03 时 13 分 46 秒", "0 天 00 小时 00 分钟 30 秒", "3 天 03 小时 13 分钟 46 秒")
        };

        foreach (var item in precisionCases)
        {
            precision.SelectedIndex = item.Index;
            Keyboard.Focus(salary);
            SettleLayout(main);
            // 经输入框 Enter 纯键盘保存
            _ = WindowValidationInput.RaisePreviewKey(salary, Key.Enter);
            SettleLayout(main);
            SettleFloating(floating);

            check(workspace.Snapshot.Settings.Preferences.DisplayPrecision == item.Key,
                $"AC1: 精度 {item.Key} 保存失败（actual={workspace.Snapshot.Settings.Preferences.DisplayPrecision}）");

            // 核对截止时刻、到期判断与排序顺序完全不变
            var currentOrder = workspace.Snapshot.VisibleCountdowns.Select(c => (c.Name, c.TargetUtc)).ToArray();
            check(currentOrder.SequenceEqual(baselineOrder),
                $"AC1: 切换精度 {item.Key} 不得改变倒计时截止时刻或排序顺序");
            check(floating.FloatingCountdownCount == 2 &&
                  floating.FloatingCountdownTexts.SequenceEqual([item.ExpectedNearRaw, item.ExpectedFarRaw]),
                $"AC1: 精度 {item.Key} 下悬浮窗应仅展示 2 条未到期用户倒计时且排除已过期项（count={floating.FloatingCountdownCount}, texts={string.Join(" | ", floating.FloatingCountdownTexts)}）");

            // 核对悬浮窗真实渲染行顺序与文本格式（含「距离下班」与两条用户倒计时）
            var floatingRowCount = floating.FloatingRows.Children.Count;
            check(floatingRowCount == 3,
                $"AC1: 精度 {item.Key} 下悬浮窗应呈现 距离下班 + 2 条用户倒计时（rows={floatingRowCount}）");
            var row0Text = CollectVisibleRowText(floating.FloatingRows.Children[0]);
            var row1Text = CollectVisibleRowText(floating.FloatingRows.Children[1]);
            var row2Text = CollectVisibleRowText(floating.FloatingRows.Children[2]);
            var row0Matches = item.Key == "Day"
                ? row0Text.Contains("距离下班", StringComparison.Ordinal) && row0Text.Contains(item.ExpectedWorkdayDisplay, StringComparison.Ordinal)
                : row0Text.Contains("距离下班", StringComparison.Ordinal) && CompactDigitsMatch(row0Text, item.ExpectedWorkdayDisplay);
            var row1Matches = row1Text.Contains("临界近目标", StringComparison.Ordinal) &&
                (item.Key == "Day" ? row1Text.Contains(item.ExpectedNearDisplay, StringComparison.Ordinal) : CompactDigitsMatch(row1Text, item.ExpectedNearDisplay));
            var row2Matches = row2Text.Contains("海边远目标", StringComparison.Ordinal) &&
                CompactDigitsMatch(row2Text, item.ExpectedFarDisplay);
            measurements.Add($"AC1 precision={item.Key}: row0=「{row0Text}」 row1=「{row1Text}」 row2=「{row2Text}」");
            check(row0Matches && row1Matches && row2Matches &&
                  !row0Text.Contains("已过期目标", StringComparison.Ordinal) &&
                  !row1Text.Contains("已过期目标", StringComparison.Ordinal) &&
                  !row2Text.Contains("已过期目标", StringComparison.Ordinal),
                $"AC1: 精度 {item.Key} 悬浮窗渲染格式或排序不符（row0=「{row0Text}」, row1=「{row1Text}」, row2=「{row2Text}」）");

            // 核对管理窗内已过期目标仍判定为已到期且排在最后
            var mainRows = Required<StackPanel>(main, "CountdownRows");
            check(mainRows.Children.Count == 3 &&
                  VisualDescendants<TextBlock>(mainRows.Children[2]).Any(t => t.Text == "已到期"),
                $"AC1: 精度 {item.Key} 下管理窗已过期目标必须保持在末尾并显示已到期");
        }

        // 清理临时临界与已过期记录，仅保留 1 条远目标，使悬浮窗处于海湾电车全景模式（<=2 行）供 AC2 验收电车位置
        foreach (var record in workspace.Snapshot.Settings.Countdowns.Where(c => c.Name is "临界近目标" or "已过期目标").ToArray())
        {
            Apply(workspace, new DeleteCountdownChange(record.Id), main.Dispatcher);
        }

        SettleLayout(main);
        SettleFloating(floating);
    }

    private static void VerifyAc2WorkHoursRecalcZeroSalaryPrivacyAndFaults(
        MainWindow main,
        FloatingWindow floating,
        DesktopWorkspace workspace,
        string settingsPath,
        MutableClock clock,
        RecordingFaultFileOperations files,
        ApplicationTheme theme,
        FrameworkElement root,
        List<(string Id, string Text, AutomationLiveSetting Live)> announcements,
        Action<bool, string> check,
        List<string> measurements,
        Func<string, Popup?, string> capture)
    {
        var trigger = Required<Button>(main, "PreferencesButton");
        var popup = Required<Popup>(main, "PreferencesPopup");
        var surface = Required<Border>(main, "CountdownPreferencesSurface");
        var precision = Required<ComboBox>(main, "DisplayPrecision");
        var salary = Required<TextBox>(main, "MonthlySalary");
        var workStart = Required<TextBox>(main, "WorkStart");
        var workEnd = Required<TextBox>(main, "WorkEnd");
        var salaryError = Required<TextBlock>(main, "MonthlySalaryError");
        var workStartError = Required<TextBlock>(main, "WorkStartError");
        var workEndError = Required<TextBlock>(main, "WorkEndError");
        var saveError = main.FindName("PreferencesSaveError") as TextBlock;
        var save = Required<Button>(main, "SavePreferencesButton");
        var statusText = Required<TextBlock>(main, "StatusText");

        // -------------------------------------------------------------------------
        // 1) 真实工作日工时重算：开启动画验证电车与收入按新区间重算且绝不补播到站收尾演出
        // -------------------------------------------------------------------------
        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
        {
            theme.Apply();
            floating.UpdateTime(clock.UtcNow);
            SettleLayout(main);
            SettleFloating(floating);

            check(floating.DuskTram.IsVisible,
                "AC2: 悬浮窗工作日全景模式下电车图层必须可见以实测位置重算");

            // 初始 09:00-18:00 @ 4600.00（2026-07 23 工作日，16:31:24）-> ¥167.19, left=206.125
            var initialLeft = Bounds(floating.DuskTram, floating.TaskWrap).Left;
            var initialIncome = floating.FloatingIncome.Text;
            measurements.Add($"AC2 initial 09:00-18:00: tramLeft={initialLeft:0.###}, income=「{initialIncome}」");
            check(Math.Abs(initialLeft - 206.125) <= GeometryTolerance &&
                  initialIncome == "今日已赚 ¥167.19" &&
                  floating.ArrivalClock is null &&
                  floating.ArrivalLights.Opacity == 0,
                $"AC2: 初始 09:00-18:00 电车或收入不符（left={initialLeft:0.###}, income=「{initialIncome}」）");

            // 1a) 仅调整上班时间 11:00-18:00（覆盖就地签名分支）-> ¥157.81, left=201.625
            if (!popup.IsOpen)
            {
                OpenPreferencesPopupViaKeyboard(main, trigger, popup, precision, check, "AC2-工时重算");
            }

            workStart.Text = "11:00";
            workEnd.Text = "18:00";
            ClickButton(save, main);
            SettleFloating(floating);
            var startOnlyLeft = Bounds(floating.DuskTram, floating.TaskWrap).Left;
            var startOnlyIncome = floating.FloatingIncome.Text;
            measurements.Add($"AC2 shift-start 11:00-18:00: tramLeft={startOnlyLeft:0.###}, income=「{startOnlyIncome}」");
            check(Math.Abs(startOnlyLeft - 201.625) <= GeometryTolerance &&
                  startOnlyIncome == "今日已赚 ¥157.81" &&
                  floating.ArrivalClock is null &&
                  floating.ArrivalLights.Opacity == 0,
                $"AC2: 仅调上班至 11:00 后电车或收入未立即重算（left={startOnlyLeft:0.###}, income=「{startOnlyIncome}」）");

            // 1b) 前后调整为 10:00-20:00（覆盖重建分支）-> ¥130.47, left=188.500
            workStart.Text = "10:00";
            workEnd.Text = "20:00";
            ClickButton(save, main);
            SettleFloating(floating);
            var shiftedLeft = Bounds(floating.DuskTram, floating.TaskWrap).Left;
            var shiftedIncome = floating.FloatingIncome.Text;
            var shiftedWorkdayText = CollectVisibleRowText(floating.FloatingRows.Children[0]);
            measurements.Add($"AC2 shift-both 10:00-20:00: tramLeft={shiftedLeft:0.###}, income=「{shiftedIncome}」, row0=「{shiftedWorkdayText}」");
            check(Math.Abs(shiftedLeft - 188.500) <= GeometryTolerance &&
                  shiftedIncome == "今日已赚 ¥130.47" &&
                  shiftedWorkdayText.Contains("20:00", StringComparison.Ordinal) &&
                  floating.ArrivalClock is null &&
                  floating.ArrivalLights.Opacity == 0,
                $"AC2: 改工时 10:00-20:00 后电车、收入或截止时刻未按新区间重算（left={shiftedLeft:0.###}, income=「{shiftedIncome}」, row0=「{shiftedWorkdayText}」）");

            // 1c) 将下班时刻提前至 16:00，使当前时刻 16:31:24 跨过新下班时刻 -> 立即切静态收尾，绝不补播亮灯演出！
            workStart.Text = "08:30";
            workEnd.Text = "16:00";
            ClickButton(save, main);
            var sawCeremonyLight = false;
            _ = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 260, () =>
            {
                if (floating.ArrivalClock is not null ||
                    floating.ArrivalLights.HasAnimatedProperties ||
                    floating.ArrivalLights.Opacity > 0)
                {
                    sawCeremonyLight = true;
                    return true;
                }

                return false;
            });
            SettleFloating(floating);
            var arrivedLeft = Bounds(floating.DuskTram, floating.TaskWrap).Left;
            var arrivalRowText = CollectVisibleRowText(floating.FloatingRows.Children[0]);
            measurements.Add($"AC2 cross-workend 08:30-16:00: tramLeft={arrivedLeft:0.###}, sawCeremony={sawCeremonyLight}, row0=「{arrivalRowText}」");
            check(!sawCeremonyLight &&
                  floating.ArrivalClock is null &&
                  floating.ArrivalLights.Opacity == 0 &&
                  !floating.ArrivalLights.HasAnimatedProperties &&
                  Math.Abs(arrivedLeft - 222.0) <= GeometryTolerance &&
                  arrivalRowText.Contains("16:00 · 小屋站到了", StringComparison.Ordinal) &&
                  arrivalRowText.Contains("下班啦", StringComparison.Ordinal) &&
                  arrivalRowText.Contains("今日已赚 ¥200.00", StringComparison.Ordinal),
                $"AC2: 修改下班时间使当前时刻越过下班后应直接静态收尾且绝不补播到站演出（ceremony={sawCeremonyLight}, left={arrivedLeft:0.###}, row0=「{arrivalRowText}」）");

            // 推进真实节拍 250ms 也不得补播到站演出
            floating.UpdateTime(clock.UtcNow.AddMilliseconds(250));
            SettleFloating(floating);
            check(floating.ArrivalClock is null && floating.ArrivalLights.Opacity == 0,
                "AC2: 工时改早进入静态收尾后的下一节拍仍不得补播到站演出");

            // 调回 09:00-18:00 恢复工作日倒计时
            workStart.Text = "09:00";
            workEnd.Text = "18:00";
            ClickButton(save, main);
            floating.UpdateTime(clock.UtcNow);
            SettleFloating(floating);
            check(floating.FloatingIncome.Text == "今日已赚 ¥167.19" &&
                  Math.Abs(Bounds(floating.DuskTram, floating.TaskWrap).Left - 206.125) <= GeometryTolerance,
                "AC2: 将工时调回 09:00-18:00 后电车与收入应即时回到工作日进度");
        }

        // -------------------------------------------------------------------------
        // 2) 隐私遮罩跨设置保存与切页（倒计时 <-> 便签）完整保持（非动画部分关闭动效以稳定结算）
        // -------------------------------------------------------------------------
        using var reducedAfterCeremony = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
        theme.Apply();
        SettleLayout(main);
        SettleFloating(floating);
        WindowValidationInput.RaiseKey(floating.FloatingIncome, Key.Space);
        SettleFloating(floating);
        check(floating.FloatingIncome.Text == HiddenEarningsText,
            $"AC2: 切换收入隐私遮罩后应显示 {HiddenEarningsText}（actual=「{floating.FloatingIncome.Text}」）");

        // 修改月薪至 6900.00、工时至 09:30-18:30 并保存 -> 遮罩必须保持，不泄露新明文金额 ¥234.11
        salary.Text = "6900.00";
        workStart.Text = "09:30";
        workEnd.Text = "18:30";
        ClickButton(save, main);
        SettleFloating(floating);
        VerifyFloatingMaskedNoLeak(floating, "234.11", "AC2-保存设置后倒计时页", check);

        floating.ShowWorkspace(WorkspaceKind.Notes);
        SettleFloating(floating);
        VerifyFloatingMaskedNoLeak(floating, "234.11", "AC2-切至便签页", check);

        floating.ShowWorkspace(WorkspaceKind.Countdowns);
        SettleFloating(floating);
        VerifyFloatingMaskedNoLeak(floating, "234.11", "AC2-切回倒计时页", check);

        // 改下班为 16:00 进入收尾卡 -> 收尾卡金额仍保持遮罩，不泄露日薪封顶 ¥300.00
        workEnd.Text = "16:00";
        ClickButton(save, main);
        SettleFloating(floating);
        VerifyFloatingMaskedNoLeak(floating, "300.00", "AC2-进入收尾卡", check);

        // 取消遮罩 -> 立即读到新重算的日薪封顶 ¥300.00
        var arrivalIncomeControl = VisualDescendants<InteractiveStatusTextBlock>(floating.FloatingRows).Single(t => t.IsVisible);
        WindowValidationInput.RaiseKey(arrivalIncomeControl, Key.Space);
        SettleFloating(floating);
        check(arrivalIncomeControl.Text == "今日已赚 ¥300.00",
            $"AC2: 解除遮罩后应显示按新月薪重算的封顶金额 ¥300.00（actual=「{arrivalIncomeControl.Text}」）");

        // 调回 09:00-18:00 便于后续零薪验证
        workStart.Text = "09:00";
        workEnd.Text = "18:00";
        ClickButton(save, main);
        SettleFloating(floating);

        // -------------------------------------------------------------------------
        // 3) 零薪（0 元）：悬浮窗底栏与便签页绝无伪造金额
        // -------------------------------------------------------------------------
        salary.Text = "0";
        ClickButton(save, main);
        SettleFloating(floating);
        check(workspace.Snapshot.Settings.Preferences.MonthlySalary == 0m &&
              floating.FloatingIncome.Visibility != Visibility.Visible &&
              !floating.FloatingIncome.IsInvokable &&
              floating.FloatingEncouragement.Visibility == Visibility.Visible &&
              floating.FloatingEncouragement.Text == FloatingBottomStatus.CountdownEncouragementText &&
              !AnyVisibleCurrencySymbol(floating),
            $"AC2: 月薪为 0 时悬浮倒计时底栏不得显示伪造金额（incomeVis={floating.FloatingIncome.Visibility}, enc=「{floating.FloatingEncouragement.Text}」）");

        floating.ShowWorkspace(WorkspaceKind.Notes);
        SettleFloating(floating);
        check(floating.FloatingIncome.Visibility != Visibility.Visible &&
              !floating.FloatingIncome.IsInvokable &&
              floating.FloatingEncouragement.Visibility == Visibility.Visible &&
              floating.FloatingEncouragement.Text == FloatingBottomStatus.NotesEncouragementText &&
              !AnyVisibleCurrencySymbol(floating),
            $"AC2: 月薪为 0 时悬浮便签页底栏不得显示伪造金额（incomeVis={floating.FloatingIncome.Visibility}, enc=「{floating.FloatingEncouragement.Text}」）");

        floating.ShowWorkspace(WorkspaceKind.Countdowns);
        salary.Text = "4600.00";
        ClickButton(save, main);
        SettleFloating(floating);
        check(floating.FloatingIncome.Visibility == Visibility.Visible &&
              floating.FloatingIncome.Text == "今日已赚 ¥167.19",
            "AC2: 零薪改回正薪后今日已赚应立即恢复");

        // -------------------------------------------------------------------------
        // 4) 非法输入（负薪、无效时刻 25:99、顺序错误 下班 <= 上班）与模拟写盘失败
        // -------------------------------------------------------------------------
        var persistedBeforeFaults = workspace.Snapshot.Settings.Preferences;
        var persistedBytesBeforeFaults = File.ReadAllBytes(settingsPath);
        var commitsBeforeFaults = files.CommitCount;

        // 4a) 同时触发负薪 + 无效上班时刻 25:99 + 无效下班时刻 25:99
        announcements.Clear();
        salary.Text = "-500";
        workStart.Text = "25:99";
        workEnd.Text = "25:99";
        Keyboard.Focus(save);
        SettleLayout(main);
        ClickButton(save, main);

        check(files.CommitCount == commitsBeforeFaults &&
              workspace.Snapshot.Settings.Preferences == persistedBeforeFaults &&
              File.ReadAllBytes(settingsPath).SequenceEqual(persistedBytesBeforeFaults) &&
              popup.IsOpen &&
              salary.Text == "-500" &&
              workStart.Text == "25:99" &&
              workEnd.Text == "25:99" &&
              salaryError.IsVisible &&
              salaryError.Text == "月薪不能小于 0。" &&
              workStartError.IsVisible &&
              workStartError.Text == "上班时间请使用 HH:mm。" &&
              workEndError.IsVisible &&
              workEndError.Text == "下班时间请使用 HH:mm。" &&
              InputErrorState.GetHasError(salary) &&
              InputErrorState.GetHasError(workStart) &&
              InputErrorState.GetHasError(workEnd) &&
              salary.IsKeyboardFocusWithin,
            $"AC2: 负薪与 25:99 无效时刻提交须零写盘、保留草稿、全部就近报错并聚焦首错月薪（commits={files.CommitCount - commitsBeforeFaults}, focused={DescribeElement(Keyboard.FocusedElement)}）");

        // 实拍 2：非法输入错误态（144 DPI）
        capture("02-invalid-input-errors-144dpi", popup);

        // 4b) 修正月薪 -> 再提交应保留上班 25:99 报错并自动聚焦首错 WorkStart
        salary.Text = "5520.00";
        workEnd.Text = "18:00";
        SettleLayout(main);
        ClickButton(save, main);
        check(files.CommitCount == commitsBeforeFaults &&
              !salaryError.IsVisible &&
              workStartError.IsVisible &&
              workStart.Text == "25:99" &&
              workStart.IsKeyboardFocusWithin,
            $"AC2: 修正月薪后再次提交须聚焦首错上班时间并保留 25:99 草稿（focused={DescribeElement(Keyboard.FocusedElement)}）");

        // 4c) 修正上班时间为 18:00（等于下班）与 19:00（晚于下班）-> 工时顺序错误并聚焦 WorkEnd
        foreach (var badStart in new[] { "18:00", "19:00" })
        {
            workStart.Text = badStart;
            workEnd.Text = "18:00";
            SettleLayout(main);
            ClickButton(save, main);
            check(files.CommitCount == commitsBeforeFaults &&
                  workspace.Snapshot.Settings.Preferences == persistedBeforeFaults &&
                  !workStartError.IsVisible &&
                  workEndError.IsVisible &&
                  workEndError.Text == "下班时间必须晚于上班时间。" &&
                  InputErrorState.GetHasError(workEnd) &&
                  workStart.Text == badStart &&
                  workEnd.Text == "18:00" &&
                  workEnd.IsKeyboardFocusWithin,
                $"AC2: 上班 {badStart} / 下班 18:00 须报顺序错误并聚焦下班时间（focused={DescribeElement(Keyboard.FocusedElement)}）");
        }

        // 4d) 修正为合法草稿（09:30-18:30, 5520.00）但注入模拟磁盘写入失败 -> 零污染、保留草稿、弹层内就近报错、故障恢复后单次成功保存
        workStart.Text = "09:30";
        workEnd.Text = "18:30";
        SettleLayout(main);
        announcements.Clear();
        files.FailNextWrite = true;
        ClickButton(save, main);
        files.FailNextWrite = false;

        var expectedFormattedDraftSalary = 5520.00m.ToString("N2", CultureInfo.CurrentCulture);
        check(saveError is not null,
            "AC2: 显示设置弹层必须提供就近写失败错误区 PreferencesSaveError");
        check(files.CommitCount == commitsBeforeFaults &&
              workspace.Snapshot.Settings.Preferences == persistedBeforeFaults &&
              File.ReadAllBytes(settingsPath).SequenceEqual(persistedBytesBeforeFaults) &&
              popup.IsOpen &&
              (salary.Text == "5520.00" || salary.Text == expectedFormattedDraftSalary) &&
              workStart.Text == "09:30" &&
              workEnd.Text == "18:30" &&
              saveError is { IsVisible: true } &&
              saveError.Text.StartsWith("设置保存失败：", StringComparison.Ordinal) &&
              statusText.Text.StartsWith("设置保存失败：", StringComparison.Ordinal) &&
              announcements.Any(a => a.Id == "PreferencesSaveError" && a.Live == AutomationLiveSetting.Polite) &&
              popup.IsKeyboardFocusWithin,
            $"AC2: 磁盘写失败必须零污染、保留全部草稿并在弹层内就近报错（commits={files.CommitCount - commitsBeforeFaults}, salary=「{salary.Text}」, saveErr=「{saveError?.Text}」, status=「{statusText.Text}」, focusInPopup={popup.IsKeyboardFocusWithin}）");

        // 实拍 2b：写失败错误态（144 DPI）
        capture("02b-write-failure-error-144dpi", popup);

        // 磁盘恢复后无需重输，单次保存成功并同步悬浮窗（5520.00 @ 09:30-18:30 -> ¥187.29, left=200.875）
        ClickButton(save, main);
        SettleFloating(floating);
        check(files.CommitCount == commitsBeforeFaults + 1 &&
              workspace.Snapshot.Settings.Preferences.MonthlySalary == 5520.00m &&
              workspace.Snapshot.Settings.Preferences.WorkStart == new TimeSpan(9, 30, 0) &&
              workspace.Snapshot.Settings.Preferences.WorkEnd == new TimeSpan(18, 30, 0) &&
              saveError is { IsVisible: false } &&
              statusText.Text == "设置已保存" &&
              floating.FloatingIncome.Text == "今日已赚 ¥187.29" &&
              Math.Abs(Bounds(floating.DuskTram, floating.TaskWrap).Left - 200.875) <= GeometryTolerance,
            $"AC2: 磁盘恢复后应单次成功保存并同步悬浮窗（commits={files.CommitCount - commitsBeforeFaults}, saveErrVis={saveError?.IsVisible}, income=「{floating.FloatingIncome.Text}」）");
    }

    private static void VerifyAc3CancelVsDismissExitDraftTopmostAndNarrow(
        MainWindow main,
        FloatingWindow floating,
        DesktopWorkspace workspace,
        RecordingFaultFileOperations files,
        FrameworkElement root,
        Action<bool, string> check,
        List<string> measurements,
        Func<string, Popup?, string> capture)
    {
        var trigger = Required<Button>(main, "PreferencesButton");
        var popup = Required<Popup>(main, "PreferencesPopup");
        var surface = Required<Border>(main, "CountdownPreferencesSurface");
        var commandBar = Required<Grid>(main, "MainCommandBarZone");
        var topmostCheck = Required<CheckBox>(main, "TopmostCheck");
        var precision = Required<ComboBox>(main, "DisplayPrecision");
        var salary = Required<TextBox>(main, "MonthlySalary");
        var workStart = Required<TextBox>(main, "WorkStart");
        var workEnd = Required<TextBox>(main, "WorkEnd");
        var salaryError = Required<TextBlock>(main, "MonthlySalaryError");
        var workStartError = Required<TextBlock>(main, "WorkStartError");
        var workEndError = Required<TextBlock>(main, "WorkEndError");
        var saveError = main.FindName("PreferencesSaveError") as TextBlock;
        var cancel = Required<Button>(main, "CancelPreferencesButton");
        var save = Required<Button>(main, "SavePreferencesButton");
        var statusText = Required<TextBlock>(main, "StatusText");

        var persisted = workspace.Snapshot.Settings.Preferences;
        var expectedFormattedSalary = persisted.MonthlySalary.ToString("N2", CultureInfo.CurrentCulture);

        // 1) 窗口置顶即时生效、0 写盘、不计入退出草稿，且绝不随设置「取消」回滚
        check(topmostCheck.IsChecked == true && main.Topmost,
            "AC3: 初始窗口置顶应与勾选态同步为 true");
        var commitsBeforeTopmost = files.CommitCount;
        var topmostToggle = UIElementAutomationPeer.CreatePeerForElement(topmostCheck)?
            .GetPattern(PatternInterface.Toggle) as IToggleProvider;
        check(topmostToggle is not null, "AC3: 窗口置顶复选框必须支持 Toggle 自动化模式");
        topmostToggle?.Toggle();
        SettleLayout(main);
        check(topmostCheck.IsChecked == false &&
              !main.Topmost &&
              files.CommitCount == commitsBeforeTopmost &&
              main.DescribeUnsavedExitWork() is null,
            $"AC3: 取消勾选置顶须即时取消 Topmost 且不写盘、不计入脏退出（checked={topmostCheck.IsChecked}, topmost={main.Topmost}）");

        // 2) 点击「取消」：彻底回滚四项草稿、清除全部字段/状态栏错误、退出提醒清零、返焦齿轮，但置顶绝不回滚
        if (!popup.IsOpen)
        {
            OpenPreferencesPopupViaKeyboard(main, trigger, popup, precision, check, "AC3-取消回滚");
        }

        precision.SelectedIndex = 0;
        salary.Text = "-999";
        workStart.Text = "25:99";
        workEnd.Text = "16:00";
        ClickButton(save, main);
        check(salaryError.IsVisible &&
              workStartError.IsVisible &&
              main.DescribeUnsavedExitWork()?.Contains("显示设置", StringComparison.Ordinal) == true,
            "AC3: 取消前置状态应存在未保存设置草稿与字段错误");

        ClickButton(cancel, main);
        check(WindowValidationInput.WaitUntil(main.Dispatcher, () => !popup.IsOpen && trigger.IsKeyboardFocusWithin, 1000) &&
              precision.SelectedIndex == 3 &&
              salary.Text == expectedFormattedSalary &&
              workStart.Text == "09:30" &&
              workEnd.Text == "18:30" &&
              !salaryError.IsVisible &&
              !workStartError.IsVisible &&
              !workEndError.IsVisible &&
              saveError is not { IsVisible: true } &&
              !InputErrorState.GetHasError(salary) &&
              !InputErrorState.GetHasError(workStart) &&
              !InputErrorState.GetHasError(workEnd) &&
              string.IsNullOrEmpty(statusText.Text) &&
              main.DescribeUnsavedExitWork() is null &&
              topmostCheck.IsChecked == false &&
              !main.Topmost,
            $"AC3: 取消必须彻底回滚草稿与错误、清除退出提醒、返焦齿轮，同时保持置顶为 false 不回滚（topmost={main.Topmost}, dirty=「{main.DescribeUnsavedExitWork()}」）");

        // 反向验证：勾选回置顶为 true -> 改草稿后点取消 -> 置顶仍保持 true
        topmostToggle?.Toggle();
        SettleLayout(main);
        check(topmostCheck.IsChecked == true && main.Topmost, "AC3: 重新勾选置顶应即时生效为 true");
        OpenPreferencesPopupViaKeyboard(main, trigger, popup, precision, check, "AC3-置顶反向验证");
        salary.Text = "9876";
        ClickButton(cancel, main);
        check(WindowValidationInput.WaitUntil(main.Dispatcher, () => !popup.IsOpen, 1000) &&
              topmostCheck.IsChecked == true &&
              main.Topmost &&
              salary.Text == expectedFormattedSalary,
            "AC3: 置顶勾选为 true 后点显示设置取消，置顶不得被回滚");

        // 3) 按 Esc 仅收起弹层：绝不清空草稿，参与 DescribeUnsavedExitWork 退出提醒，重开保留草稿
        OpenPreferencesPopupViaKeyboard(main, trigger, popup, precision, check, "AC3-Esc收起");
        var commitsBeforeEsc = files.CommitCount;
        precision.SelectedIndex = 2; // 分钟
        salary.Text = "7777";
        workStart.Text = "08:45";
        workEnd.Text = "17:45";
        Keyboard.Focus(workEnd);
        SettleLayout(main);
        WindowValidationInput.RaisePreviewKey(workEnd, Key.Escape);
        check(WindowValidationInput.WaitUntil(main.Dispatcher, () => !popup.IsOpen && trigger.IsKeyboardFocusWithin, 1000) &&
              files.CommitCount == commitsBeforeEsc &&
              workspace.Snapshot.Settings.Preferences == persisted &&
              main.DescribeUnsavedExitWork()?.Contains("显示设置有未保存的更改。", StringComparison.Ordinal) == true,
            $"AC3: Esc 仅收起弹层、返焦齿轮、不提交且未保存设置草稿参与退出提醒（dirty=「{main.DescribeUnsavedExitWork()}」）");

        // 重开弹层：全部草稿仍原样保留
        OpenPreferencesPopupViaKeyboard(main, trigger, popup, precision, check, "AC3-Esc后重开");
        var salaryDraftMatches = salary.Text is "7777" or "7,777.00";
        check(precision.SelectedIndex == 2 &&
              salaryDraftMatches &&
              workStart.Text == "08:45" &&
              workEnd.Text == "17:45" &&
              main.DescribeUnsavedExitWork()?.Contains("显示设置有未保存的更改。", StringComparison.Ordinal) == true,
            $"AC3: Esc 收起后重开必须保留全部未保存草稿（precision={precision.SelectedIndex}, salary=「{salary.Text}」, start=「{workStart.Text}」, end=「{workEnd.Text}」）");

        // 实拍 3：Esc 收起后重开仍保留草稿态（144 DPI）
        capture("03-reopen-preserved-draft-144dpi", popup);

        // 4) 点击弹层外部（真实点击悬浮窗便签页签）同样仅收起、不清空草稿、仍参与退出提醒
        var outsideClick = WindowValidationInput.ClickForFocusValidation(floating.FloatingNotesButton);
        var outsideClosed = WindowValidationInput.WaitUntil(main.Dispatcher, () => !popup.IsOpen, 1000);
        check(outsideClick && outsideClosed &&
              workspace.Snapshot.Settings.Preferences == persisted &&
              main.DescribeUnsavedExitWork()?.Contains("显示设置有未保存的更改。", StringComparison.Ordinal) == true,
            $"AC3: 点击弹层外部应收起弹层且保留未保存草稿参与退出提醒（click={outsideClick}, closed={outsideClosed}, dirty=「{main.DescribeUnsavedExitWork()}」）");

        // 重开后可继续修改并单次成功保存，保存后退出提醒清零
        OpenPreferencesPopupViaKeyboard(main, trigger, popup, precision, check, "AC3-外部点击后重开续填");
        check(precision.SelectedIndex == 2 &&
              (salary.Text is "7777" or "7,777.00") &&
              workStart.Text == "08:45" &&
              workEnd.Text == "17:45",
            "AC3: 点击外部收起后重开必须保留同一份未保存草稿");
        workEnd.Text = "17:30";
        ClickButton(save, main);
        check(workspace.Snapshot.Settings.Preferences.DisplayPrecision == "Minute" &&
              workspace.Snapshot.Settings.Preferences.MonthlySalary == 7777m &&
              workspace.Snapshot.Settings.Preferences.WorkStart == new TimeSpan(8, 45, 0) &&
              workspace.Snapshot.Settings.Preferences.WorkEnd == new TimeSpan(17, 30, 0) &&
              main.DescribeUnsavedExitWork() is null,
            $"AC3: 重开续填后保存须一次性提交并清除退出草稿提醒（dirty=「{main.DescribeUnsavedExitWork()}」）");
        WindowValidationInput.ClosePopupForCleanup(popup);
        SettleLayout(main);

        // 5) 稿 38：窄窗（720x560）设置弹层无越界、右轴对齐命令栏、全部控件及错误态可达
        main.Width = 720;
        main.Height = 560;
        SettleLayout(main);
        OpenPreferencesPopupViaKeyboard(main, trigger, popup, precision, check, "AC3-720窄窗");
        var narrowSurfaceRect = SurfaceRectInRoot(root, surface);
        var narrowRightPx = ScreenRightPixels(surface);
        var narrowCommandRightPx = ScreenRightPixels(commandBar);
        var narrowCoastBounds = Bounds(Required<Image>(main, "CountdownReferenceDecoration"), root);
        var narrowControlsReachable = new FrameworkElement[] { precision, salary, workStart, workEnd, cancel, save }
            .All(control => IsControlInsideRect(root, control, new Rect(0, 0, 720, 560)) && control.IsVisible && control.IsEnabled);
        measurements.Add($"AC3 720x560 surface={narrowSurfaceRect} rightPx={narrowRightPx:0.#} cmdRightPx={narrowCommandRightPx:0.#} coastBottom={narrowCoastBounds.Bottom:0.##} allReachable={narrowControlsReachable}");
        check(narrowCoastBounds.Bottom <= 104.5 &&
              narrowSurfaceRect.Left >= -1.0 &&
              narrowSurfaceRect.Top >= -1.0 &&
              narrowSurfaceRect.Right <= 721.0 &&
              narrowSurfaceRect.Bottom <= 561.0 &&
              Math.Abs(narrowRightPx - narrowCommandRightPx) <= 1.5 &&
              narrowControlsReachable,
            $"AC3: 720x560 窄窗设置弹层不得越界且全部字段/按钮须可达（surface={narrowSurfaceRect}, rightPx={narrowRightPx:0.#}, cmdRightPx={narrowCommandRightPx:0.#}, reachable={narrowControlsReachable}）");

        // 实拍 4：窄窗 720x560 设置弹层（稿 38，144 DPI）
        capture("04-narrow-720x560-preferences-144dpi", popup);

        // 720x560 窄窗下触发字段校验错误后弹层仍完整落于 560 高度内，取消/保存按钮仍完全可达
        salary.Text = "-10";
        workStart.Text = "25:99";
        ClickButton(save, main);
        var narrowErrorRect = SurfaceRectInRoot(root, surface);
        var narrowErrorActionsReachable =
            IsControlInsideRect(root, cancel, new Rect(0, 0, 720, 560)) &&
            IsControlInsideRect(root, save, new Rect(0, 0, 720, 560));
        measurements.Add($"AC3 720x560 error-surface={narrowErrorRect} actionsReachable={narrowErrorActionsReachable}");
        check(narrowErrorRect.Bottom <= 561.0 && narrowErrorActionsReachable,
            $"AC3: 720x560 窄窗错误态下设置弹层不得裁出底边且按钮须可达（errorSurface={narrowErrorRect}）");

        ClickButton(cancel, main);
        WindowValidationInput.WaitUntil(main.Dispatcher, () => !popup.IsOpen, 1000);
        main.Width = 864;
        main.Height = 1000;
        SettleLayout(main);
    }

    private static void VerifyFloatingMaskedNoLeak(
        FloatingWindow floating,
        string forbiddenDigits,
        string label,
        Action<bool, string> check)
    {
        var visibleIncomes = VisualDescendants<InteractiveStatusTextBlock>(floating)
            .Where(t => t.IsVisible)
            .ToArray();
        var leaked = false;
        foreach (var element in VisualDescendants<FrameworkElement>(floating))
        {
            if (ContainsForbidden(AutomationProperties.GetName(element), forbiddenDigits) ||
                ContainsForbidden(AutomationProperties.GetHelpText(element), forbiddenDigits) ||
                ContainsForbidden((element.ToolTip as ToolTip)?.Content?.ToString() ?? element.ToolTip?.ToString(), forbiddenDigits) ||
                (element is TextBlock tb && ContainsForbidden(tb.Text, forbiddenDigits)))
            {
                leaked = true;
                break;
            }
        }

        check(visibleIncomes.Length == 1 &&
              visibleIncomes[0].Text == HiddenEarningsText &&
              AutomationProperties.GetName(visibleIncomes[0]) == HiddenEarningsText &&
              !leaked,
            $"{label}: 隐私遮罩必须保持为 {HiddenEarningsText} 且不得泄露明文 {forbiddenDigits}（count={visibleIncomes.Length}, text=「{visibleIncomes.FirstOrDefault()?.Text}」, leaked={leaked}）");
    }

    private static bool ContainsForbidden(string? text, string forbiddenDigits)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        if (text.Contains(forbiddenDigits, StringComparison.Ordinal))
        {
            return true;
        }

        return text.Contains('¥', StringComparison.Ordinal) &&
               !string.Equals(text, HiddenEarningsText, StringComparison.Ordinal);
    }

    private static bool AnyVisibleCurrencySymbol(DependencyObject root) =>
        VisualDescendants<TextBlock>(root).Any(t => t.IsVisible && t.Text.Contains('¥', StringComparison.Ordinal)) ||
        VisualDescendants<FrameworkElement>(root).Any(e =>
            e.IsVisible && (
                (AutomationProperties.GetName(e)?.Contains('¥', StringComparison.Ordinal) == true) ||
                (AutomationProperties.GetHelpText(e)?.Contains('¥', StringComparison.Ordinal) == true)));

    private static string CollectVisibleRowText(DependencyObject row) =>
        string.Join(" ", VisualDescendants<TextBlock>(row)
            .Where(t => t.IsVisible && !string.IsNullOrWhiteSpace(t.Text))
            .Select(t => t.Text.Trim()));

    private static bool CompactDigitsMatch(string haystack, string expectedSpaced)
    {
        var normActual = string.Concat(haystack.Where(c => !char.IsWhiteSpace(c)));
        var normExpected = string.Concat(expectedSpaced.Where(c => !char.IsWhiteSpace(c)));
        return normActual.Contains(normExpected, StringComparison.Ordinal);
    }

    private static void OpenPreferencesPopupViaKeyboard(
        MainWindow main,
        Button trigger,
        Popup popup,
        ComboBox precision,
        Action<bool, string> check,
        string label)
    {
        WindowValidationInput.ClosePopupForCleanup(popup);
        main.Activate();
        Keyboard.Focus(trigger);
        SettleLayout(main);
        ActivateButtonViaKeyboard(trigger, Key.Space);
        var opened = WindowValidationInput.WaitUntil(
            main.Dispatcher,
            () => popup.IsOpen && precision.IsKeyboardFocusWithin,
            1000);
        SettleLayout(main);
        popup.Child?.UpdateLayout();
        check(opened, $"{label}: 键盘打开显示设置弹层并聚焦 DisplayPrecision 失败（open={popup.IsOpen}, focus={DescribeElement(Keyboard.FocusedElement)}）");
    }

    private static void ActivateButtonViaKeyboard(ButtonBase button, Key key)
    {
        WindowValidationInput.RaisePreviewKey(button, key);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.Pump(button.Dispatcher);
    }

    private static void ClickButton(ButtonBase button, MainWindow main)
    {
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
    }

    private static bool RaiseRepeatedKeyDown(UIElement target, Key key)
    {
        var source = PresentationSource.FromVisual(target);
        if (source is null)
        {
            return false;
        }

        var args = new RepeatedKeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        };
        target.RaiseEvent(args);
        return args.Handled;
    }

    private sealed class RepeatedKeyEventArgs : KeyEventArgs
    {
        public RepeatedKeyEventArgs(KeyboardDevice keyboard, PresentationSource inputSource, int timestamp, Key key)
            : base(keyboard, inputSource, timestamp, key)
        {
            var isRepeatField = typeof(KeyEventArgs).GetField("_isRepeat",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            isRepeatField?.SetValue(this, true);
        }
    }

    private static Rect SurfaceRectInRoot(FrameworkElement root, FrameworkElement element)
    {
        element.UpdateLayout();
        var topLeft = root.PointFromScreen(element.PointToScreen(new Point(0, 0)));
        var bottomRight = root.PointFromScreen(element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight)));
        return new Rect(topLeft, bottomRight);
    }

    private static bool IsControlInsideRect(FrameworkElement root, FrameworkElement control, Rect bounds)
    {
        var rect = SurfaceRectInRoot(root, control);
        return rect.Width > 0 &&
               rect.Height > 0 &&
               rect.Left >= bounds.Left - 1.0 &&
               rect.Top >= bounds.Top - 1.0 &&
               rect.Right <= bounds.Right + 1.0 &&
               rect.Bottom <= bounds.Bottom + 1.0;
    }

    private static double ScreenRightPixels(FrameworkElement element) =>
        element.PointToScreen(new Point(element.ActualWidth, 0)).X;

    private static Color BrushColor(Brush? brush) =>
        brush is SolidColorBrush solid ? solid.Color : Colors.Transparent;

    private static double ChannelLuminance(byte b)
    {
        var c = b / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    private static double Luminance(Color c) =>
        0.2126 * ChannelLuminance(c.R) + 0.7152 * ChannelLuminance(c.G) + 0.0722 * ChannelLuminance(c.B);

    private static double ContrastRatio(Color a, Color b)
    {
        var l1 = Luminance(a);
        var l2 = Luminance(b);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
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

        check(File.Exists(fullPath) && new FileInfo(fullPath).Length > 0, $"实拍写入失败：{fullPath}");
        return fullPath;
    }

    private static void SettleFloating(FloatingWindow floating)
    {
        for (var i = 0; i < 2; i++)
        {
            WindowValidationInput.Pump(floating.Dispatcher);
            floating.UpdateLayout();
        }
    }

    private static T Required<T>(FrameworkElement window, string name) where T : class =>
        window.FindName(name) as T
        ?? throw new InvalidOperationException($"窗口缺少控件 {name}（{typeof(T).Name}）。");

    private static string DescribeElement(IInputElement? element) =>
        element switch
        {
            null => "null",
            FrameworkElement fe => $"{fe.GetType().Name}(Name={fe.Name}, AutomationName={AutomationProperties.GetName(fe)})",
            _ => element.GetType().Name
        };

    private static MainWindow CreateMainWindow(
        DesktopWorkspace workspace,
        HolidayCalendar calendar,
        string diagnosticPath,
        string assetRoot) =>
        new(workspace, calendar, new DiagnosticLogger(diagnosticPath), assetRoot)
        {
            ShowInTaskbar = false,
            ShowActivated = true,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = 24,
            Top = 16,
            Opacity = 1
        };

    private static FloatingWindow CreateFloatingWindow(
        DesktopWorkspace workspace,
        HolidayCalendar calendar,
        string assetRoot) =>
        new(workspace, calendar, new NoopManagerHost(), assetRoot)
        {
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = 920,
            Top = 120,
            Opacity = 1
        };

    private sealed class NoopManagerHost : IManagerWorkspaceHost
    {
        public void Reveal(WorkspaceKind workspace) { }
        public void RevealPreferences(WorkspaceKind workspace) { }
    }

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }

    private sealed class RecordingFaultFileOperations(string settingsPath) : ISettingsFileOperations
    {
        private static readonly System.Text.UTF8Encoding Utf8NoBom = new(false);
        private readonly string _settingsFullPath = Path.GetFullPath(settingsPath);

        public bool FailNextWrite { get; set; }
        public int CommitCount { get; private set; }

        private bool IsPrimarySettingsTarget(string path) =>
            string.Equals(Path.GetFullPath(path), _settingsFullPath, StringComparison.OrdinalIgnoreCase);

        public SettingsPathState GetPathState(string path)
        {
            try
            {
                var attributes = File.GetAttributes(path);
                return (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0
                    ? SettingsPathState.Occupied
                    : SettingsPathState.RegularFile;
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
            {
                return SettingsPathState.Absent;
            }
        }

        public bool FileExists(string path) => File.Exists(path);
        public string ReadUtf8Text(string path) => File.ReadAllText(path, Utf8NoBom);
        public byte[] ReadFileBytes(string path) => File.ReadAllBytes(path);
        public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);

        public void WriteUtf8NoBomText(string path, string content)
        {
            if (FailNextWrite)
            {
                throw new IOException("模拟磁盘写入失败");
            }

            File.WriteAllText(path, content, Utf8NoBom);
        }

        public void CopyFile(string sourcePath, string destinationPath, bool overwrite) =>
            File.Copy(sourcePath, destinationPath, overwrite);

        public void MoveFile(string sourcePath, string destinationPath, bool overwrite)
        {
            if (FailNextWrite)
            {
                throw new IOException("模拟磁盘写入失败");
            }

            File.Move(sourcePath, destinationPath, overwrite);
            if (IsPrimarySettingsTarget(destinationPath))
            {
                CommitCount++;
            }
        }

        public void ReplaceFile(string sourcePath, string destinationPath, string? backupPath, bool ignoreMetadataErrors)
        {
            if (FailNextWrite)
            {
                throw new IOException("模拟磁盘写入失败");
            }

            File.Replace(sourcePath, destinationPath, backupPath, ignoreMetadataErrors);
            if (IsPrimarySettingsTarget(destinationPath))
            {
                CommitCount++;
            }
        }

        public void DeleteFile(string path) => File.Delete(path);
        public void CreateDirectory(string path) => Directory.CreateDirectory(path);

        public void WriteNewFileAndFlush(string path, ReadOnlySpan<byte> content)
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(content);
            stream.Flush(flushToDisk: true);
        }
    }
}
