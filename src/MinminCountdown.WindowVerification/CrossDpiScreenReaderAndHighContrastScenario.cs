using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;
using WpfPath = System.Windows.Shapes.Path;
using WpfCalendar = System.Windows.Controls.Calendar;

namespace MinminCountdown.WindowVerification;

/// <summary>
/// PRD #377 / Issue #408（31 跨屏、读屏与系统对比度下完成同一任务）独立验收场景。
/// 覆盖：
/// - AC1：四档主窗尺寸与次级窗尺寸、100%/125%/150% 及真实 WM_DPICHANGED/跨屏工作区变化、零裁切、零装饰命中、共享轴<=0.5 DIP、按压几何稳定及刷新/跨屏不丢输入与选区；
/// - AC2：六大已打开表面实时进入深色系统对比度 -> 切换第二套浅色自定义系统色 -> 退出恢复暮蓝金霞，装饰与占位同收同复、零数据与标签色丢失，以及最不利实际合成底色对比度（正文>=4.5、主钮常态/悬停亮端>=5.1、焦点与必要图形>=3.0）；
/// - AC3：纯键盘闭环完成查找/编辑/保存/稍后/确认删除与 Ctrl+Z 撤销、单层键盘焦点环且鼠标点击零残留、UIA 读屏隐私零泄密/零装饰朗读/零重复计数，以及 5 项独立失败反例（遮挡按钮、双描边、低对比、读数裁切、丢失焦点）。
/// </summary>
internal static class CrossDpiScreenReaderAndHighContrastScenario
{
    internal const string FactName = "CrossDpiScreenReaderAndHighContrastParity";
    internal const string FactMeaning =
        "在全应用暮蓝金霞样式下验证四档窗口与次级表面 100%/125%/150% 及真实 WM_DPICHANGED 跨屏缩放零裁切零装饰命中与草稿选区保留，" +
        "六大已开表面实时深色/浅色自定义系统对比度换色与恢复（含装饰占位隐藏、零标签色回写及最不利合成底色 4.5/5.1/3.0 对比度），" +
        "以及纯键盘闭环、单层焦点环无鼠标残留、UIA 金额隐私/零装饰/零重复计数与五项独立失败反例（#408）";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Single(FactName, FactMeaning, Run, weightMs: 20100)
    ];

    private static readonly DateTimeOffset FixedUtc = new(2026, 7, 17, 8, 31, 24, TimeSpan.Zero); // 2026-07-17 16:31:24 +08:00

    private static readonly ApplicationTheme.SystemContrastPalette DarkHighContrast = new(
        Window: Colors.Black,
        WindowText: Colors.White,
        Control: Color.FromRgb(0x1B, 0x1B, 0x1B),
        ControlText: Colors.White,
        Highlight: Color.FromRgb(0x1A, 0xEB, 0xFF),
        HighlightText: Colors.Black,
        GrayText: Color.FromRgb(0x3F, 0xF2, 0x3F));

    private static readonly ApplicationTheme.SystemContrastPalette LightCustomHighContrast = new(
        Window: Color.FromRgb(0xFF, 0xFD, 0xF5),
        WindowText: Color.FromRgb(0x0D, 0x1B, 0x4C),
        Control: Color.FromRgb(0xE6, 0xEC, 0xFA),
        ControlText: Color.FromRgb(0x0D, 0x1B, 0x4C),
        Highlight: Color.FromRgb(0x1A, 0x23, 0x7E),
        HighlightText: Color.FromRgb(0xFF, 0xFF, 0x8D),
        GrayText: Color.FromRgb(0x52, 0x56, 0x5E));

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme)
    {
        var failures = new List<string>();
        var captureDir = Directory.CreateDirectory(Path.Combine(
            Environment.CurrentDirectory,
            "logs",
            "ui-captures",
            $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfff}-issue408")).FullName;
        Console.Error.WriteLine($"CROSS_DPI_SR_HC_408_DIR={captureDir}");

        var tempRoot = Directory.CreateTempSubdirectory("MinminCountdown-issue408-");
        var previousDpiContext = MonitorGeometryValidation.EnterPerMonitorV2ThreadDpiContextForValidation();
        try
        {
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();

            VerifyAc1SizesScalingCrossMonitorAndPreservation(theme, tempRoot.FullName, captureDir, failures);
            VerifyAc2LiveHighContrastRoundTripAndCompositedContrast(theme, tempRoot.FullName, captureDir, failures);
            VerifyAc3KeyboardClosureScreenReaderAndNegativeControls(theme, tempRoot.FullName, captureDir, failures);
        }
        catch (Exception exception)
        {
            failures.Add($"#408 验收抛异常：{exception.GetType().Name}: {exception.Message}");
        }
        finally
        {
            MonitorGeometryValidation.RestoreThreadDpiContextForValidation(previousDpiContext);
            theme.Apply();
            try
            {
                tempRoot.Delete(recursive: true);
            }
            catch
            {
                // Best-effort temp cleanup.
            }
        }

        if (failures.Count > 0)
        {
            File.WriteAllText(Path.Combine(captureDir, "failures.txt"), string.Join(Environment.NewLine, failures));
        }

        return failures.Count == 0
            ? (true, FactMeaning)
            : (false, $"{FactMeaning}；失败：{string.Join(" | ", failures)}");
    }

    // =========================================================================
    // AC1: 四档尺寸 + 100%/125%/150% 及真实 WM_DPICHANGED + 跨屏保护 + 零裁切/零装饰命中/不丢草稿选区
    // =========================================================================
    private static void VerifyAc1SizesScalingCrossMonitorAndPreservation(
        ApplicationTheme theme,
        string tempRoot,
        string captureDir,
        ICollection<string> failures)
    {
        var settingsPath = Path.Combine(tempRoot, "ac1.settings.json");
        var logPath = Path.Combine(tempRoot, "ac1.jsonl");
        var holidayRoot = Path.Combine(tempRoot, "ac1-holidays");
        WriteWorkdayHolidayCache(holidayRoot, 2026);
        var clock = new MutableClock(FixedUtc);
        var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
        var dispatcher = Application.Current.Dispatcher;

        Apply(workspace, new CreateTagChange("工作", "#F4B183"), dispatcher);
        Apply(workspace, new CreateTagChange("海边", "#B8E0D2"), dispatcher);
        var workTagId = workspace.Snapshot.Settings.Tags.Single(t => t.Name == "工作").Id;
        var seaTagId = workspace.Snapshot.Settings.Tags.Single(t => t.Name == "海边").Id;

        Apply(workspace, new SavePreferencesChange("Second", 9600m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), dispatcher);
        // 含长日期 2026 年 12 月 31 日、999 天、极长天数、已到期
        Apply(workspace, new SaveCountdownChange(
            null, "年终跨年倒计时", new DateTimeOffset(2026, 12, 31, 23, 59, 59, TimeSpan.FromHours(8)).ToUniversalTime(), [workTagId]), dispatcher);
        Apply(workspace, new SaveCountdownChange(
            null, "999 天海岛计划", FixedUtc.AddDays(999).AddHours(2), [seaTagId]), dispatcher);
        Apply(workspace, new SaveCountdownChange(
            null, "超长远期里程碑", FixedUtc.AddDays(36500), [workTagId, seaTagId]), dispatcher);
        Apply(workspace, new SaveCountdownChange(
            null, "已到期纪念目标", FixedUtc.AddDays(-2), Array.Empty<string>()), dispatcher);

        Apply(workspace, new SaveNoteChange(
            null, "第一条待办便签：检查四档窗口与跨屏缩放下正文换行、日期与操作按钮是否完整可达且无裁切。", new DateTime(2026, 12, 31), false, [workTagId], Array.Empty<ReminderRule>()), dispatcher);
        Apply(workspace, new SaveNoteChange(
            null, "第二条待办便签：用于验证跨屏移动与实时 DPI 变更后多选状态与行内草稿零丢失。", new DateTime(2026, 7, 17), false, [seaTagId], Array.Empty<ReminderRule>()), dispatcher);
        Apply(workspace, new SaveNoteChange(
            null, "已完成归档便签：核对已完成分段计数。", new DateTime(2026, 7, 16), true, Array.Empty<string>(), Array.Empty<ReminderRule>()), dispatcher);

        using var calendar = new HolidayCalendar(holidayRoot);
        var refresh = calendar.RefreshAsync(FixedUtc, CancellationToken.None);
        RequireTrue(WindowValidationInput.WaitUntil(dispatcher, () => refresh.IsCompletedSuccessfully, 5000),
            "AC1 节假日日历加载超时。", failures);

        var logger = new DiagnosticLogger(logPath);
        MainWindow? main = null;
        FloatingWindow? floating = null;
        ReminderCenterWindow? center = null;
        ReminderRulesEditorWindow? editor = null;
        IDisposable? tracking = null;
        try
        {
            using var initialMonitor = MonitorWorkAreaResolver.OverrideForValidation(
                new MonitorWorkArea(new Rect(0, 0, 1920, 1080), 1.0, 1.0),
                new MonitorWorkArea(new Rect(-1536, 0, 1536, 826), 1.25, 1.25));

            main = CreateOffscreenMainWindow(workspace, calendar, logger);
            tracking = ValidationExercises.OverrideWindowTrackingCapacityForValidation(main, new Size(3840, 2160));
            main.Show();
            SettleLayout(main);

            var mainRoot = (FrameworkElement)main.Content;
            var mainDpiEvents = 0;
            main.DpiChanged += (_, _) => mainDpiEvents++;

            // 1) 四档主窗尺寸 × 三档缩放 (100% / 125% / 150%) 逐项检查
            var mainSizes = new (double Width, double Height, int CoastHeight, string Label)[]
            {
                (864, 1000, 174, "preferred-864x1000"),
                (720, 560, 96, "min-720x560"),
                (864, 802, 174, "mid-864x802"),
                (1120, 928, 174, "wide-1120x928")
            };

            // 先在默认 DPI（144 DPI）跑完四档并落盘稿 14 最小尺寸实拍
            foreach (var spec in mainSizes)
            {
                main.Width = spec.Width;
                main.Height = spec.Height;
                foreach (var page in new[] { WorkspaceKind.Countdowns, WorkspaceKind.Notes })
                {
                    main.ShowWorkspace(page, immediateIndicator: true);
                    SettleLayout(main);
                    VerifyMainSizeLayoutHitTestAndNoClipping(main, mainRoot, spec.Width, spec.Height, spec.CoastHeight, page, $"dpi{Math.Round(VisualTreeHelper.GetDpi(main).PixelsPerInchX)}-{spec.Label}", failures);

                    if (spec.Width == 720 && spec.Height == 560)
                    {
                        var fileName = page == WorkspaceKind.Countdowns
                            ? "14-main-min-720x560-countdowns-144dpi"
                            : "14-main-min-720x560-notes-144dpi";
                        SaveElement144Dpi(mainRoot, captureDir, fileName);
                    }
                }
            }

            // 验证最宽日期 2026 年 12 月 31 日与 2031 年 12 月 31 日在最小宽 720x560 下日期框无裁切
            main.Width = 720;
            main.Height = 560;
            main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
            main.CountdownDate.SelectedDate = new DateTime(2026, 12, 31);
            SettleLayout(main);
            VerifyDatePickerTextNotClipped(main.CountdownDate, "2026 年 12 月 31 日", "Main.CountdownDate@720x560", failures);
            main.CountdownDate.SelectedDate = new DateTime(2031, 12, 31);
            SettleLayout(main);
            VerifyDatePickerTextNotClipped(main.CountdownDate, "2031 年 12 月 31 日", "Main.CountdownDate@720x560-2031", failures);

            // 验证按压前后命中框、相邻行与工具条零漂移（首选尺寸）
            main.Width = 864;
            main.Height = 1000;
            main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
            SettleLayout(main);
            VerifyPressStabilityOnMainWindow(main, mainRoot, failures);

            // 2) 构造未保存草稿、多选选区，然后执行真实 WM_DPICHANGED: 144 -> 96 -> 120 -> 144 + 稳定分钟刷新 + 跨屏拓扑变化
            main.CountdownName.Text = "未保存倒计时跨屏草稿";
            main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            SettleLayout(main);
            main.NoteText.Text = "未保存便签跨屏草稿内容，DPI 变更与分钟刷新不得丢失";
            var noteRows = main.VisibleNoteSelectionRows();
            if (noteRows.Length >= 2)
            {
                main.SelectNoteRow(noteRows[0], ModifierKeys.None);
                main.SelectNoteRow(noteRows[1], ModifierKeys.Control);
                SettleLayout(main);
            }
            var initialSelectionCount = main.SelectedNotesCount.Text;
            RequireTrue(initialSelectionCount == "已选择 2 条",
                $"AC1 预置便签多选失败，实得「{initialSelectionCount}」。", failures);

            var dpiSequence = new[] { 96, 120, 144 };
            foreach (var targetDpi in dpiSequence)
            {
                var currentDpi = VisualTreeHelper.GetDpi(main).PixelsPerInchX;
                if (Math.Abs(currentDpi - targetDpi) > 0.5)
                {
                    var injected = MonitorGeometryValidation.InjectDpiChangeForValidation(main, targetDpi / currentDpi);
                    RequireTrue(injected is { Reached: true },
                        $"AC1 MainWindow 真实 WM_DPICHANGED 到 {targetDpi} DPI 失败：actual={injected?.AfterPixelsPerInch}。", failures);
                }

                // 在 100% (96 DPI) 检查宽窗 1120x928，在 125% (120 DPI) 检查中间高度 864x802，在 150% (144 DPI) 检查最小 720x560
                if (targetDpi == 96)
                {
                    main.Width = 1120;
                    main.Height = 928;
                    SettleLayout(main);
                    VerifyMainSizeLayoutHitTestAndNoClipping(main, mainRoot, 1120, 928, 174, WorkspaceKind.Notes, "live-96dpi-1120x928", failures);
                    SaveElement144Dpi(mainRoot, captureDir, "cross-dpi-100pct-main-1120x928-144dpi");
                }
                else if (targetDpi == 120)
                {
                    main.Width = 864;
                    main.Height = 802;
                    SettleLayout(main);
                    VerifyMainSizeLayoutHitTestAndNoClipping(main, mainRoot, 864, 802, 174, WorkspaceKind.Notes, "live-120dpi-864x802", failures);
                    SaveElement144Dpi(mainRoot, captureDir, "cross-dpi-125pct-main-864x802-144dpi");
                }
                else
                {
                    main.Width = 864;
                    main.Height = 1000;
                    SettleLayout(main);
                    VerifyMainSizeLayoutHitTestAndNoClipping(main, mainRoot, 864, 1000, 174, WorkspaceKind.Notes, "live-144dpi-864x1000", failures);
                }

                // 稳定分钟刷新
                clock.UtcNow = clock.UtcNow.AddMinutes(1);
                main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
                SettleLayout(main);

                RequireTrue(
                    main.NoteText.Text == "未保存便签跨屏草稿内容，DPI 变更与分钟刷新不得丢失" &&
                    main.CountdownName.Text == "未保存倒计时跨屏草稿" &&
                    main.SelectedNotesCount.Text == "已选择 2 条",
                    $"AC1 在 {targetDpi} DPI 变更或分钟刷新后丢失草稿/选区：note='{main.NoteText.Text}', cd='{main.CountdownName.Text}', sel='{main.SelectedNotesCount.Text}'。",
                    failures);
            }

            RequireTrue(mainDpiEvents >= 2, $"AC1 未观察到真实 MainWindow.DpiChanged 事件（count={mainDpiEvents}）。", failures);

            // 3) 悬浮窗 520x390、提醒中心 460x520 & 400 DIP、规则编辑器 640x448 & 560x300 的跨 DPI 与跨屏保护
            floating = new FloatingWindow(workspace, calendar, new ManagerWindowLifecycle(() => main, static _ => { }), AppContext.BaseDirectory);
            PrepareOffscreen(floating);
            floating.Show();
            Settle(floating);
            floating.UpdateTime(clock.UtcNow);
            Settle(floating);
            floating.ShowWorkspace(WorkspaceKind.Notes);
            floating.SetQuickAddExpanded(true, immediate: true);
            floating.FloatingNoteText.Text = "悬浮窗跨屏未保存草稿";
            Settle(floating);

            var floatingDpiEvents = 0;
            floating.DpiChanged += (_, _) => floatingDpiEvents++;
            void AssertFloatingPhysicalAndMascotIntegrity(string stageLabel, int expectedDpi)
            {
                var dpi = VisualTreeHelper.GetDpi(floating);
                var expectedPhysW = (int)Math.Round(520 * dpi.DpiScaleX);
                var expectedPhysH = (int)Math.Round(390 * dpi.DpiScaleY);
                var gotPhys = MonitorGeometryValidation.TryGetWindowPhysicalSize(floating, out var physW, out var physH);
                RequireTrue(
                    Math.Abs(floating.ActualWidth - 520) <= 1 && Math.Abs(floating.ActualHeight - 390) <= 1 &&
                    gotPhys && Math.Abs(physW - expectedPhysW) <= 1 && Math.Abs(physH - expectedPhysH) <= 1 &&
                    floating.FloatingNoteText.Text == "悬浮窗跨屏未保存草稿" &&
                    !floating.FloatingPlushScene.IsHitTestVisible && !floating.FloatingDayRasterScene.IsHitTestVisible,
                    $"AC1 悬浮窗在 {stageLabel}（{expectedDpi} DPI）尺寸/物理HWND/草稿/装饰异常：logical={floating.ActualWidth:F1}x{floating.ActualHeight:F1} physical={physW}x{physH} expected={expectedPhysW}x{expectedPhysH}。",
                    failures);

                foreach (var (mascotName, mascot) in new (string, FrameworkElement)[]
                         {
                             ("DuskBay", floating.DuskBay),
                             ("DuskFlowers", floating.DuskFlowers),
                             ("DuskStation", floating.DuskStation),
                             ("DuskPetals", floating.DuskPetals)
                         })
                {
                    if (!mascot.IsVisible) continue;
                    var tl = mascot.TranslatePoint(new Point(0, 0), floating);
                    var br = mascot.TranslatePoint(new Point(mascot.ActualWidth, mascot.ActualHeight), floating);
                    RequireTrue(
                        tl.X >= -0.5 && tl.Y >= -0.5 &&
                        br.X <= floating.ActualWidth + 0.5 && br.Y <= floating.ActualHeight + 0.5,
                        $"AC1 悬浮窗在 {stageLabel}（{expectedDpi} DPI）固定画布装饰 {mascotName} 越界被裁切：rect=({tl.X:F1},{tl.Y:F1})..({br.X:F1},{br.Y:F1}) window={floating.ActualWidth:F1}x{floating.ActualHeight:F1}。",
                        failures);
                }

                // 物理窗口边界内按实际物理像素光栅化外层内容，确认右侧与底侧 1px 外缘保留透明边距、不被硬切。
                if (gotPhys && physW > 4 && physH > 4)
                {
                    var rootVisual = VisualTreeHelper.GetChildrenCount(floating) > 0
                        ? VisualTreeHelper.GetChild(floating, 0) as Visual ?? floating
                        : floating;
                    var rtb = new RenderTargetBitmap(physW, physH, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                    var prevOpacity = floating.Opacity;
                    floating.Opacity = 1;
                    floating.UpdateLayout();
                    try { rtb.Render(rootVisual); }
                    finally { floating.Opacity = prevOpacity; }

                    var stride = physW * 4;
                    var pixels = new byte[stride * physH];
                    rtb.CopyPixels(pixels, stride, 0);
                    var rightOpaque = 0;
                    for (var y = 0; y < physH; y++)
                    {
                        if (pixels[y * stride + (physW - 1) * 4 + 3] >= 180) rightOpaque++;
                    }
                    var bottomOpaque = 0;
                    var lastRow = (physH - 1) * stride;
                    for (var x = 0; x < physW; x++)
                    {
                        if (pixels[lastRow + x * 4 + 3] >= 180) bottomOpaque++;
                    }
                    RequireTrue(
                        rightOpaque == 0 && bottomOpaque == 0,
                        $"AC1 悬浮窗在 {stageLabel}（{expectedDpi} DPI）物理边缘出现硬切不透明像素：rightOpaque={rightOpaque}/{physH}, bottomOpaque={bottomOpaque}/{physW}, physical={physW}x{physH}。",
                        failures);
                }
            }

            foreach (var targetDpi in new[] { 96, 120, 144 })
            {
                var cur = VisualTreeHelper.GetDpi(floating).PixelsPerInchX;
                if (Math.Abs(cur - targetDpi) > 0.5)
                {
                    var inj = MonitorGeometryValidation.InjectDpiChangeForValidation(floating, targetDpi / cur);
                    RequireTrue(inj is { Reached: true }, $"AC1 FloatingWindow WM_DPICHANGED 到 {targetDpi} 失败。", failures);
                }
                AssertFloatingPhysicalAndMascotIntegrity($"standard-{targetDpi}", targetDpi);
            }

            // 对抗性跨 DPI 回归：复现 SetDisplayConfig 在 WS_EX_LAYERED 透明窗上下发二次缩放缩水建议矩形
            // （144->120 给 542x407、120->96 给 416x312、96->120 给 520x390），以及外部 SetWindowPos 缩水后
            // WM_DISPLAYCHANGE 自愈。
            foreach (var (stageLabel, targetDpi, badW, badH) in new[]
                     {
                         ("adversarial-144to120-542x407", 120, 542, 407),
                         ("adversarial-120to96-416x312", 96, 416, 312),
                         ("adversarial-96to120-520x390", 120, 520, 390)
                     })
            {
                var inj = MonitorGeometryValidation.InjectDpiChangeWithSuggestedRectForValidation(floating, targetDpi, badW, badH);
                RequireTrue(inj is { Reached: true }, $"AC1 FloatingWindow 对抗性 WM_DPICHANGED（{stageLabel}）失败。", failures);
                AssertFloatingPhysicalAndMascotIntegrity(stageLabel, targetDpi);
            }

            RequireTrue(
                MonitorGeometryValidation.ForceWindowPhysicalSizeForValidation(floating, 520, 390),
                "AC1 FloatingWindow 模拟外部 SetWindowPos(520,390) 失败。", failures);
            MonitorGeometryValidation.SendDisplayChangeForValidation(floating);
            AssertFloatingPhysicalAndMascotIntegrity("adversarial-displaychange-heal-120", 120);

            var backTo144Cur = VisualTreeHelper.GetDpi(floating).PixelsPerInchX;
            if (Math.Abs(backTo144Cur - 144) > 0.5)
            {
                var restoreInj = MonitorGeometryValidation.InjectDpiChangeForValidation(floating, 144 / backTo144Cur);
                RequireTrue(restoreInj is { Reached: true }, "AC1 FloatingWindow 还原到 144 DPI 失败。", failures);
                AssertFloatingPhysicalAndMascotIntegrity("restore-144", 144);
            }
            RequireTrue(floatingDpiEvents >= 2, $"AC1 未观察到真实 FloatingWindow.DpiChanged 事件（count={floatingDpiEvents}）。", failures);

            // 提醒中心：460x520 与最小 400 DIP + 跨 DPI + 刷新不折叠/不丢自定义输入
            center = new ReminderCenterWindow();
            PrepareOffscreen(center);
            var longNoteText = "这是一条超长提醒正文用于验证在四百和四百六十宽度下展开全文后仍能滚动到操作区且时间刷新与 DPI 变化不折叠正文也不清空自定义稍后输入草稿";
            var remKey1 = new ActiveReminderOccurrenceKey("ac1-rem-1", clock.UtcNow.AddMinutes(-12));
            var remKey2 = new ActiveReminderOccurrenceKey("ac1-rem-2", clock.UtcNow.AddMinutes(-4));
            center.AddEntry(new ReminderCenterItem(
                remKey1, new NoteRecord("ac1-n1", longNoteText, "2026-12-31", false, [workTagId], Array.Empty<ReminderRule>()), 0, 0));
            center.AddEntry(new ReminderCenterItem(
                remKey2, new CountdownReminderSource(workspace.Snapshot.Settings.Countdowns[0]), 1, 0));
            center.Show();
            center.SetDeliveryReady(remKey1);
            center.SetDeliveryReady(remKey2);
            center.UpdateTime(clock.UtcNow);
            Settle(center);

            center.RequestSnooze(remKey1, ReminderSnoozeOption.Custom);
            Settle(center);
            var customTimeBox = VisualDescendants<TextBox>(center)
                .FirstOrDefault(tb => AutomationProperties.GetAutomationId(tb) == "ReminderEntryCustomSnoozeTime");
            RequireTrue(customTimeBox is not null, "AC1 提醒中心未展开自定义稍后时间框。", failures);
            if (customTimeBox is not null)
            {
                customTimeBox.Text = "21:45";
            }

            foreach (var (w, h) in new[] { (460d, 520d), (400d, 520d) })
            {
                center.Width = w;
                center.Height = h;
                Settle(center);
                RequireTrue(!center.CoastHeaderImage().IsHitTestVisible && !center.CoastHeaderImage().Focusable,
                    $"AC1 提醒中心海岸装饰在 {w}x{h} 可命中或可聚焦。", failures);
                VerifyReminderButtonsReachableAndNotClipped(center, $"ReminderCenter@{w}x{h}", failures);
            }
            var centerCurDpi = VisualTreeHelper.GetDpi(center).PixelsPerInchX;
            var centerInj = MonitorGeometryValidation.InjectDpiChangeForValidation(center, 96.0 / centerCurDpi);
            RequireTrue(centerInj is { Reached: true }, "AC1 提醒中心 WM_DPICHANGED 到 96 DPI 失败。", failures);
            clock.UtcNow = clock.UtcNow.AddMinutes(2);
            center.UpdateTime(clock.UtcNow);
            Settle(center);
            RequireTrue(customTimeBox?.Text == "21:45",
                $"AC1 提醒中心在 DPI 变更与时间刷新后丢失自定义稍后草稿：'{customTimeBox?.Text}'。", failures);

            // 规则编辑器：640x448 与 560x300 + 跨 DPI
            editor = new ReminderRulesEditorWindow(
                [new AbsoluteOnceReminderRule("ac1-rule-1", clock.UtcNow.AddHours(3))],
                clock);
            PrepareOffscreen(editor);
            editor.Show();
            Settle(editor);
            foreach (var (w, h) in new[] { (640d, 448d), (560d, 300d) })
            {
                editor.Width = w;
                editor.Height = h;
                Settle(editor);
                var accept = FindByAutomationId<Button>(editor, "AcceptReminderRulesButton");
                var cancel = FindByAutomationId<Button>(editor, "CancelReminderRulesButton");
                var root = (FrameworkElement)editor.Content;
                var acceptRect = Bounds(accept, root);
                var cancelRect = Bounds(cancel, root);
                RequireTrue(
                    accept.IsVisible && cancel.IsVisible &&
                    acceptRect.Bottom <= root.ActualHeight + 0.5 && acceptRect.Right <= root.ActualWidth + 0.5 &&
                    cancelRect.Bottom <= root.ActualHeight + 0.5 && cancelRect.Right <= root.ActualWidth + 0.5,
                    $"AC1 规则编辑器在 {w}x{h} 底部按钮越界或不可达：accept={acceptRect}, cancel={cancelRect}, root={root.ActualWidth}x{root.ActualHeight}。",
                    failures);
            }
            var editorCurDpi = VisualTreeHelper.GetDpi(editor).PixelsPerInchX;
            var editorInj = MonitorGeometryValidation.InjectDpiChangeForValidation(editor, 120.0 / editorCurDpi);
            RequireTrue(editorInj is { Reached: true }, "AC1 规则编辑器 WM_DPICHANGED 到 120 DPI 失败。", failures);

            // 多显示器工作区收缩夹取验证（模拟副屏断开后窗口全部夹回主屏）
            main.Width = 864;
            main.Height = 680;
            main.Left = -1400;
            main.Top = 60;
            floating.Left = -1200;
            floating.Top = 120;
            using (MonitorWorkAreaResolver.OverrideForValidation(new MonitorWorkArea(new Rect(0, 0, 1280, 720), 1.5, 1.5)))
            {
                foreach (var w in new Window[] { main, floating, center, editor })
                {
                    var handle = new WindowInteropHelper(w).Handle;
                    NativeWindowMessage.Send(handle, 0x007E, IntPtr.Zero, IntPtr.Zero); // WM_DISPLAYCHANGE
                    Settle(w);
                    RequireTrue(
                        w.Left >= -0.5 && w.Top >= -0.5 &&
                        w.Left + w.ActualWidth <= 1280.5 && w.Top + w.ActualHeight <= 720.5,
                        $"AC1 副屏断开后 {w.GetType().Name} 未夹回主屏工作区：bounds=({w.Left:F1},{w.Top:F1},{w.ActualWidth:F1}x{w.ActualHeight:F1})。",
                        failures);
                }
            }
        }
        finally
        {
            editor?.Close();
            center?.ForceClose();
            floating?.Close();
            main?.Close();
            tracking?.Dispose();
            WindowValidationInput.Pump(dispatcher);
            DeleteSettingsFiles(settingsPath);
        }
    }

    // =========================================================================
    // AC2: 六大已打开表面实时进入系统对比度 -> 切换第二套系统色 -> 恢复暮蓝金霞 + 最不利合成底色对比度
    // =========================================================================
    private static void VerifyAc2LiveHighContrastRoundTripAndCompositedContrast(
        ApplicationTheme theme,
        string tempRoot,
        string captureDir,
        ICollection<string> failures)
    {
        var settingsPath = Path.Combine(tempRoot, "ac2.settings.json");
        var logPath = Path.Combine(tempRoot, "ac2.jsonl");
        var holidayRoot = Path.Combine(tempRoot, "ac2-holidays");
        WriteWorkdayHolidayCache(holidayRoot, 2026);
        var clock = new MutableClock(FixedUtc);
        var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
        var dispatcher = Application.Current.Dispatcher;

        const string customTagHex = "#F4B183";
        Apply(workspace, new CreateTagChange("工作", customTagHex), dispatcher);
        Apply(workspace, new CreateTagChange("生活", "#B8E0D2"), dispatcher);
        var workTagId = workspace.Snapshot.Settings.Tags.Single(t => t.Name == "工作").Id;
        var lifeTagId = workspace.Snapshot.Settings.Tags.Single(t => t.Name == "生活").Id;

        Apply(workspace, new SavePreferencesChange("Second", 10800m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), dispatcher);
        Apply(workspace, new SaveCountdownChange(
            null, "海边假期出发", FixedUtc.AddDays(10).AddHours(2), [workTagId]), dispatcher);
        Apply(workspace, new SaveCountdownChange(
            null, "插画展闭幕", FixedUtc.AddDays(25), [lifeTagId]), dispatcher);
        Apply(workspace, new SaveNoteChange(
            null, "高对比往返测试便签甲：核对内容与多选选区完整保留", new DateTime(2026, 7, 17), false, [workTagId], Array.Empty<ReminderRule>()), dispatcher);
        Apply(workspace, new SaveNoteChange(
            null, "高对比往返测试便签乙：核对系统色即时刷新", new DateTime(2026, 7, 17), false, [lifeTagId], Array.Empty<ReminderRule>()), dispatcher);

        var diskBytesBefore = File.ReadAllBytes(settingsPath);

        using var calendar = new HolidayCalendar(holidayRoot);
        var refresh = calendar.RefreshAsync(FixedUtc, CancellationToken.None);
        RequireTrue(WindowValidationInput.WaitUntil(dispatcher, () => refresh.IsCompletedSuccessfully, 5000),
            "AC2 节假日日历加载超时。", failures);

        var logger = new DiagnosticLogger(logPath);
        MainWindow? main = null;
        FloatingWindow? floating = null;
        ReminderCenterWindow? center = null;
        ReminderRulesEditorWindow? editor = null;
        ConfirmationDialog? confirmation = null;
        Window? trayOwner = null;
        ContextMenu? trayMenu = null;
        ContextMenu? snoozeMenu = null;
        IDisposable? tracking = null;
        try
        {
            using var monitor = MonitorWorkAreaResolver.OverrideForValidation(
                new MonitorWorkArea(new Rect(0, 0, 1920, 1080), 1.0, 1.0));

            // 1) 主窗：进入便签页，填入行内未保存草稿 + 多选 2 条 + 打开筛选弹层并展开内部 NoteDateFilter 日历
            main = CreateOffscreenMainWindow(workspace, calendar, logger);
            tracking = ValidationExercises.OverrideWindowTrackingCapacityForValidation(main, new Size(3840, 2160));
            main.Width = 864;
            main.Height = 1000;
            main.Show();
            SettleLayout(main);

            // 先在日间态实测最不利实际合成底色对比度（正文>=4.5、主钮常态/悬停>=5.1、焦点与必要图形>=3.0）
            VerifyWorstCaseCompositedContrast(main, theme, failures);

            main.CountdownName.Text = "倒计时行内高对比草稿";
            main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            SettleLayout(main);
            main.NoteText.Text = "便签行内高对比草稿";
            var rows = main.VisibleNoteSelectionRows();
            main.SelectNoteRow(rows[0], ModifierKeys.None);
            main.SelectNoteRow(rows[1], ModifierKeys.Control);
            SettleLayout(main);

            // 打开筛选弹层及内部日期选择器日历
            main.FilterPopup.StaysOpen = true;
            main.FilterPopup.IsOpen = true;
            SettleLayout(main);
            main.NoteDateFilter.IsDropDownOpen = true;
            SettleLayout(main);
            var filterCalendar = PickerTemplateParts.GetCalendar(main.NoteDateFilter);
            RequireTrue(filterCalendar is not null && main.NoteDateFilter.IsDropDownOpen,
                "AC2 无法在筛选弹层内保持日历打开。", failures);

            // 2) 悬浮窗：便签页 + 展开搜索与快速新增草稿
            floating = new FloatingWindow(workspace, calendar, new ManagerWindowLifecycle(() => main, static _ => { }), AppContext.BaseDirectory);
            PrepareOffscreen(floating);
            floating.Show();
            floating.UpdateTime(FixedUtc);
            Settle(floating);
            VerifyFloatingWorstCaseCompositedContrast(floating, failures);

            floating.ShowWorkspace(WorkspaceKind.Notes);
            floating.SetNoteSearchExpandedForValidation(true);
            floating.SetQuickAddExpanded(true, immediate: true);
            floating.FloatingNoteText.Text = "悬浮窗高对比草稿";
            Settle(floating);

            // 3) 提醒中心（含稿 19 稍后菜单与自定义稍后草稿）
            center = new ReminderCenterWindow();
            PrepareOffscreen(center);
            var remKey = new ActiveReminderOccurrenceKey("ac2-rem-1", FixedUtc.AddMinutes(-6));
            var remKey2 = new ActiveReminderOccurrenceKey("ac2-rem-2", FixedUtc.AddMinutes(-2));
            center.AddEntry(new ReminderCenterItem(
                remKey, workspace.Snapshot.Settings.Notes[0], 0, 0));
            center.AddEntry(new ReminderCenterItem(
                remKey2, new CountdownReminderSource(workspace.Snapshot.Settings.Countdowns[0]), 1, 0));
            center.Show();
            center.SetDeliveryReady(remKey);
            center.SetDeliveryReady(remKey2);
            center.UpdateTime(FixedUtc);
            Settle(center);
            center.RequestSnooze(remKey, ReminderSnoozeOption.Custom);
            Settle(center);
            var centerCustomTime = VisualDescendants<TextBox>(center)
                .First(tb => AutomationProperties.GetAutomationId(tb) == "ReminderEntryCustomSnoozeTime");
            centerCustomTime.Text = "22:30";
            var firstSnoozeBtn = VisualDescendants<Button>(center)
                .First(b => AutomationProperties.GetName(b).StartsWith("稍后提醒：", StringComparison.Ordinal));
            snoozeMenu = firstSnoozeBtn.ContextMenu;
            if (snoozeMenu is not null)
            {
                snoozeMenu.StaysOpen = true;
                snoozeMenu.PlacementTarget = firstSnoozeBtn;
                snoozeMenu.IsOpen = true;
                Settle(center);
            }

            // 4) 规则编辑器（含未保存草稿）
            editor = new ReminderRulesEditorWindow(
                [new AbsoluteOnceReminderRule("ac2-rule-1", FixedUtc.AddHours(2))],
                clock);
            PrepareOffscreen(editor);
            editor.Show();
            Settle(editor);
            var ruleTimeInput = FindByAutomationId<TextBox>(editor, "ReminderRuleFirstDueTime");
            ruleTimeInput.Text = "19:45";

            // 5) 确认框（已打开）
            confirmation = new ConfirmationDialog(main, "删除便签", "确定删除所选便签吗？高对比实时切换期间保持打开。", "确认删除", "DangerButton");
            PrepareOffscreen(confirmation);
            confirmation.Show();
            Settle(confirmation);

            // 6) 托盘菜单（已打开）
            (trayMenu, _, _, _, _) = TrayMenuFactory.Create(static () => { }, static () => { }, static () => { }, static () => { });
            trayOwner = new Window { Width = 160, Height = 80, Left = -20_000, Top = -20_000, ShowInTaskbar = false, ShowActivated = false, Opacity = 0, Content = new Border() };
            trayOwner.Show();
            Settle(trayOwner);
            trayMenu.StaysOpen = true;
            trayMenu.PlacementTarget = trayOwner;
            trayMenu.Placement = PlacementMode.AbsolutePoint;
            trayMenu.HorizontalOffset = 40;
            trayMenu.VerticalOffset = 100;
            trayMenu.IsOpen = true;
            Settle(trayOwner);

            // ===== 阶段 A：实时开启深色系统对比度 =====
            using (var hc = ApplicationTheme.OverrideHighContrastForValidation(true))
            {
                hc.ChangeColors(DarkHighContrast);
                theme.Apply();
                SettleAll(main, floating, center, editor, confirmation, trayOwner);

                AssertAllSurfacesReflectContrastPalette(
                    "DarkHC", DarkHighContrast, main, filterCalendar, floating, center, snoozeMenu, editor, confirmation, trayMenu, failures);
                AssertDecorationsAndSpacersCollapsed(main, floating, center, editor, confirmation, failures);

                // 截取稿 34 深色高对比实拍：主窗 + 筛选弹层 + 悬浮窗 + 稿 19 提醒中心
                SaveElement144Dpi((FrameworkElement)main.Content, captureDir, "34-hc-dark-main-144dpi");
                if (main.FilterPopup.Child is FrameworkElement filterVisual)
                {
                    SaveElement144Dpi(filterVisual, captureDir, "34-hc-dark-main-popup-144dpi");
                }
                SaveElement144Dpi((FrameworkElement)floating.Content, captureDir, "34-hc-dark-floating-144dpi");
                SaveElement144Dpi((FrameworkElement)center.Content, captureDir, "19-reminder-hc-dark-144dpi");

                // 额外检查高对比下色点与多选器（TagManagerPopup 与 TagSelector）的悬停/选中区分
                VerifyHighContrastTagDotsAndMultiSelector(main, DarkHighContrast, "DarkHC", failures);

                // ===== 阶段 B：保持窗口打开，实时切换至第二套浅色/自定义系统色 =====
                hc.ChangeColors(LightCustomHighContrast);
                theme.Apply();
                SettleAll(main, floating, center, editor, confirmation, trayOwner);

                AssertAllSurfacesReflectContrastPalette(
                    "LightCustomHC", LightCustomHighContrast, main, filterCalendar, floating, center, snoozeMenu, editor, confirmation, trayMenu, failures);
                AssertDecorationsAndSpacersCollapsed(main, floating, center, editor, confirmation, failures);
                VerifyHighContrastTagDotsAndMultiSelector(main, LightCustomHighContrast, "LightCustomHC", failures);

                SaveElement144Dpi((FrameworkElement)main.Content, captureDir, "34-hc-light-recolor-main-144dpi");
            }

            // ===== 阶段 C：实时关闭系统对比度，恢复暮蓝金霞日间主题 =====
            theme.Apply();
            SettleAll(main, floating, center, editor, confirmation, trayOwner);

            // 装饰与占位完整复现（含输入框日间顶缘微内凹恢复）
            RequireTrue(
                main.MainReferenceDecorationLayer.Visibility == Visibility.Visible &&
                main.MainDecorationBandSpacer.Visibility == Visibility.Visible &&
                main.NotesReferenceDecoration.Visibility == Visibility.Visible &&
                floating.FloatingPlushScene.Visibility == Visibility.Visible &&
                floating.FloatingDayRasterScene.Visibility == Visibility.Visible &&
                center.CoastHeaderImage().Visibility == Visibility.Visible &&
                FindByAutomationId<SilentDecorativeImage>(editor, ReminderRulesCoast.CoastHeaderAutomationId).Visibility == Visibility.Visible &&
                main.NoteText.Template?.FindName("InputSlotTopInset", main.NoteText) is Border { Visibility: Visibility.Visible } &&
                main.NoteDate.Template?.FindName("InputSlotTopInset", main.NoteDate) is Border { Visibility: Visibility.Visible },
                "AC2 退出系统对比度后，各窗口装饰层或输入框顶缘内凹未完整复现。", failures);

            // 配色恢复暮蓝金霞
            RequireTrue(
                main.Content is Grid { Background: SolidColorBrush { Color: var mainBg } } && mainBg == ParseColor("#EEEAF9") &&
                center.Content is Border { Background: SolidColorBrush { Color: var centerBg } } && centerBg == ParseColor("#EEEAF9") &&
                editor.Content is Border { Background: SolidColorBrush { Color: var edBg } } && edBg == ParseColor("#EEEAF9") &&
                trayMenu.Background is SolidColorBrush { Color: var trayBg } && trayBg == ParseColor("#FFFEFD"),
                "AC2 退出系统对比度后，已打开表面未完整恢复暮蓝金霞配色。", failures);

            // 全程保留文本内容、筛选状态、多选选区、未保存草稿与磁盘零回写
            RequireTrue(
                main.NoteText.Text == "便签行内高对比草稿" &&
                main.CountdownName.Text == "倒计时行内高对比草稿" &&
                main.SelectedNotesCount.Text == "已选择 2 条" &&
                floating.FloatingNoteText.Text == "悬浮窗高对比草稿" &&
                centerCustomTime.Text == "22:30" &&
                ruleTimeInput.Text == "19:45",
                "AC2 高对比往返后丢失未保存草稿或便签多选选区。", failures);

            var diskBytesAfter = File.ReadAllBytes(settingsPath);
            RequireTrue(diskBytesBefore.SequenceEqual(diskBytesAfter),
                "AC2 系统对比度往返意外回写了磁盘设置文件（用户标签色必须零回写）。", failures);

            SaveElement144Dpi((FrameworkElement)main.Content, captureDir, "34-hc-restored-dusk-main-144dpi");
        }
        finally
        {
            if (snoozeMenu is not null)
            {
                snoozeMenu.IsOpen = false;
                snoozeMenu.StaysOpen = false;
            }
            if (trayMenu is not null)
            {
                trayMenu.IsOpen = false;
                trayMenu.StaysOpen = false;
            }
            if (main is not null)
            {
                main.NoteDateFilter.IsDropDownOpen = false;
                main.FilterPopup.IsOpen = false;
                main.FilterPopup.StaysOpen = false;
                main.TagManagerPopup.IsOpen = false;
                main.TagManagerPopup.StaysOpen = false;
                main.NoteTags.IsPopupOpen = false;
            }
            confirmation?.Close();
            editor?.Close();
            center?.ForceClose();
            floating?.Close();
            main?.Close();
            trayOwner?.Close();
            tracking?.Dispose();
            WindowValidationInput.Pump(dispatcher);
            DeleteSettingsFiles(settingsPath);
        }
    }

    // =========================================================================
    // AC3: 纯键盘闭环 + 单层焦点环无鼠标残留 + 读屏隐私/零装饰/零重复计数 + 5 项独立失败反例
    // =========================================================================
    private static void VerifyAc3KeyboardClosureScreenReaderAndNegativeControls(
        ApplicationTheme theme,
        string tempRoot,
        string captureDir,
        ICollection<string> failures)
    {
        var settingsPath = Path.Combine(tempRoot, "ac3.settings.json");
        var logPath = Path.Combine(tempRoot, "ac3.jsonl");
        var holidayRoot = Path.Combine(tempRoot, "ac3-holidays");
        WriteWorkdayHolidayCache(holidayRoot, 2026);
        var clock = new MutableClock(FixedUtc);
        var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
        var dispatcher = Application.Current.Dispatcher;

        Apply(workspace, new CreateTagChange("工作", "#FFF7E8"), dispatcher);
        var workTagId = workspace.Snapshot.Settings.Tags.Single(t => t.Name == "工作").Id;

        // 2026-07 有 23 个工作日；月薪 11500 -> 日薪 500 -> 16:31:24 (83.59%) 约 417.96 元
        Apply(workspace, new SavePreferencesChange("Second", 11500m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), dispatcher);
        Apply(workspace, new SaveCountdownChange(
            null, "键盘编辑原目标", FixedUtc.AddDays(5), [workTagId]), dispatcher);
        Apply(workspace, new SaveNoteChange(
            null, "键盘查找与编辑目标便签", new DateTime(2026, 7, 17), false, [workTagId], Array.Empty<ReminderRule>()), dispatcher);
        Apply(workspace, new SaveNoteChange(
            null, "另一条普通便签用于筛选对照", new DateTime(2026, 7, 16), false, Array.Empty<string>(), Array.Empty<ReminderRule>()), dispatcher);
        Apply(workspace, new SaveNoteChange(
            null, "已完成便签对照", new DateTime(2026, 7, 15), true, Array.Empty<string>(), Array.Empty<ReminderRule>()), dispatcher);

        using var calendar = new HolidayCalendar(holidayRoot);
        var refresh = calendar.RefreshAsync(FixedUtc, CancellationToken.None);
        RequireTrue(WindowValidationInput.WaitUntil(dispatcher, () => refresh.IsCompletedSuccessfully, 5000),
            "AC3 节假日日历加载超时。", failures);

        var logger = new DiagnosticLogger(logPath);
        MainWindow? main = null;
        FloatingWindow? floating = null;
        ReminderCenterWindow? center = null;
        IDisposable? tracking = null;

        var liveAnnouncements = new List<(string Id, string Name)>();
        void OnAnnounced(TextBlock tb) => liveAnnouncements.Add((
            AutomationProperties.GetAutomationId(tb) ?? string.Empty,
            AutomationProperties.GetName(tb) ?? string.Empty));
        UiAccessibility.Announced += OnAnnounced;

        try
        {
            using var monitor = MonitorWorkAreaResolver.OverrideForValidation(
                new MonitorWorkArea(new Rect(0, 0, 1920, 1080), 1.0, 1.0));

            main = CreateOffscreenMainWindow(workspace, calendar, logger);
            tracking = ValidationExercises.OverrideWindowTrackingCapacityForValidation(main, new Size(3840, 2160));
            main.Width = 864;
            main.Height = 1000;
            main.Show();
            main.Activate();
            SettleLayout(main);

            floating = new FloatingWindow(workspace, calendar, new ManagerWindowLifecycle(() => main, static _ => { }), AppContext.BaseDirectory);
            PrepareOffscreen(floating);
            floating.Show();
            floating.UpdateTime(FixedUtc);
            Settle(floating);

            // --- 3.1 纯键盘端到端闭环（工作区切换 -> Tab/Shift+Tab -> 查找 -> 编辑保存 -> 提醒中心稍后 -> 删除确认安全取消/确认删除/Ctrl+Z 撤销） ---
            // (a) 工作区切换 Ctrl+2 -> Notes，Ctrl+1 -> Countdowns
            WindowValidationInput.RaisePreviewKey(main, Key.D2, ModifierKeys.Control);
            SettleLayout(main);
            RequireTrue(main.CurrentWorkspace == WorkspaceKind.Notes, "AC3 Ctrl+2 未切换到便签工作区。", failures);
            WindowValidationInput.RaisePreviewKey(main, Key.D1, ModifierKeys.Control);
            SettleLayout(main);
            RequireTrue(main.CurrentWorkspace == WorkspaceKind.Countdowns, "AC3 Ctrl+1 未切回倒计时工作区。", failures);

            // (b) 倒计时页 Ctrl+F 打开筛选弹层，Tab 移动，Esc 关闭返焦 FilterButton
            WindowValidationInput.RaisePreviewKey(main, Key.F, ModifierKeys.Control);
            SettleLayout(main);
            RequireTrue(main.FilterPopup.IsOpen, "AC3 倒计时页 Ctrl+F 未打开筛选弹层。", failures);
            var filterFocusTarget = Keyboard.FocusedElement as UIElement ?? main.FilterPopup.Child;
            if (filterFocusTarget is not null)
            {
                filterFocusTarget.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                SettleLayout(main);
                WindowValidationInput.RaisePreviewKey(Keyboard.FocusedElement as UIElement ?? filterFocusTarget, Key.Escape);
                SettleLayout(main);
            }
            RequireTrue(!main.FilterPopup.IsOpen && ReferenceEquals(Keyboard.FocusedElement, main.FilterButton),
                $"AC3 筛选弹层 Esc 关闭后未返焦 FilterButton（实际焦点={Keyboard.FocusedElement?.GetType().Name}）。", failures);
            AssertSingleKeyboardFocusRing(main.FilterButton, "FilterButton-AfterEsc", failures);

            // (c) Tab / Shift+Tab 单层焦点环巡检 + 鼠标点击无残留焦点环
            var tabFocusFailures = WindowValidationInput.KeyboardFocusFailuresInWindow(main);
            RequireTrue(tabFocusFailures.Count == 0,
                $"AC3 管理窗 Tab 循环存在焦点环问题：{string.Join("；", tabFocusFailures)}。", failures);

            Keyboard.Focus(main.FilterButton);
            SettleLayout(main);
            var beforeShiftTab = Keyboard.FocusedElement;
            (beforeShiftTab as UIElement)?.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous));
            SettleLayout(main);
            RequireTrue(Keyboard.FocusedElement is UIElement shifted && !ReferenceEquals(shifted, beforeShiftTab),
                "AC3 Shift+Tab 未能反向转移焦点。", failures);
            if (Keyboard.FocusedElement is Control shiftedControl)
            {
                AssertSingleKeyboardFocusRing(shiftedControl, "ShiftTabStop", failures);
            }

            // 鼠标点击后无残留键盘焦点环
            var mouseClickTarget = main.PreferencesButton;
            Keyboard.Focus(mouseClickTarget);
            SettleLayout(main);
            RequireTrue(FocusVisualState.GetIsKeyboardFocusVisible(mouseClickTarget),
                "AC3 键盘聚焦按钮时焦点环应点亮。", failures);
            mouseClickTarget.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            {
                RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent
            });
            SettleLayout(main);
            RequireTrue(!FocusVisualState.GetIsKeyboardFocusVisible(mouseClickTarget),
                "AC3 鼠标点击按钮后残留了键盘焦点环。", failures);
            if (mouseClickTarget.Template?.FindName("FocusRing", mouseClickTarget) is Border mouseRing)
            {
                RequireTrue(mouseRing.BorderBrush is null or SolidColorBrush { Color.A: 0 },
                    $"AC3 鼠标点击后 FocusRing 仍可见：{DescribeBrush(mouseRing.BorderBrush)}。", failures);
            }

            // (d) 便签页：先在干净状态（无 3 秒成功反馈占位）做 Ctrl+F 查找 -> Enter -> 校验「已筛选：1 个待办」与 UIA 单次暴露 -> 清除搜索返焦
            WindowValidationInput.RaisePreviewKey(main, Key.D2, ModifierKeys.Control);
            SettleLayout(main);
            WindowValidationInput.RaisePreviewKey(main, Key.F, ModifierKeys.Control);
            SettleLayout(main);
            RequireTrue(ReferenceEquals(Keyboard.FocusedElement, main.NoteSearch),
                "AC3 便签页 Ctrl+F 未聚焦 NoteSearch。", failures);
            main.NoteSearch.Text = "键盘查找";
            WindowValidationInput.RaisePreviewKey(main.NoteSearch, Key.Enter);
            SettleLayout(main);
            RequireTrue(main.RecordCountText.Text == "1 个待办" && main.StatusText.Text == "已筛选：1 个待办",
                $"AC3 便签键盘查找筛选计数异常：count='{main.RecordCountText.Text}', status='{main.StatusText.Text}'。", failures);

            // 在真实筛选摘要激活时核验 UIA 内容树：记录数、分段计数与筛选状态栏摘要各自恰暴露一次，且稳定刷新不重复播报
            var filterPeers = CollectContentViewPeers(main);
            RequireTrue(
                FrameworkElementAutomationPeer.CreatePeerForElement(main.ActiveNotesCount) is null &&
                FrameworkElementAutomationPeer.CreatePeerForElement(main.CompletedNotesCount) is null,
                "AC3 分段内部裸数字仍创建了 AutomationPeer，会导致重复朗读。", failures);
            var activeSegCount = filterPeers.Count(p => p.GetName() == AutomationProperties.GetName(main.ActiveNotesSegment));
            var completedSegCount = filterPeers.Count(p => p.GetName() == AutomationProperties.GetName(main.CompletedNotesSegment));
            var recordCountOccurrences = filterPeers.Count(p => p.GetName() == main.RecordCountText.Text);
            var filterStatusOccurrences = filterPeers.Count(p => p.GetName() == main.StatusText.Text);
            RequireTrue(activeSegCount == 1 && completedSegCount == 1 && recordCountOccurrences == 1 && filterStatusOccurrences == 1,
                $"AC3 计数在 UIA 内容树出现重复或缺失：activeSeg={activeSegCount}, completedSeg={completedSegCount}, recordCount={recordCountOccurrences}, filterStatus={filterStatusOccurrences}。",
                failures);
            liveAnnouncements.Clear();
            main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow.AddMinutes(1)));
            SettleLayout(main);
            RequireTrue(liveAnnouncements.All(a => a.Id != "RecordCountText" && a.Id != "StatusText"),
                $"AC3 稳定刷新时重复播报了未变化的计数：{string.Join(",", liveAnnouncements)}。", failures);

            // Tab 到清除搜索按钮并清空且返焦 NoteSearch
            main.NoteSearch.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            SettleLayout(main);
            if (ReferenceEquals(Keyboard.FocusedElement, main.ClearNoteSearchButton))
            {
                AssertSingleKeyboardFocusRing(main.ClearNoteSearchButton, "ClearNoteSearchButton", failures);
                main.ClearNoteSearchButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }
            else
            {
                main.ClearNoteSearchButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }
            SettleLayout(main);
            RequireTrue(string.IsNullOrEmpty(main.NoteSearch.Text) && ReferenceEquals(Keyboard.FocusedElement, main.NoteSearch),
                "AC3 清除便签搜索后未清空或未返焦 NoteSearch。", failures);

            // (e) 倒计时行内键盘编辑并保存（同时确认操作成功反馈优先于静默底栏）
            WindowValidationInput.RaisePreviewKey(main, Key.D1, ModifierKeys.Control);
            SettleLayout(main);
            var countdownId = workspace.Snapshot.Settings.Countdowns.Single(c => c.Name == "键盘编辑原目标").Id;
            var editCountdownBtn = WindowScenarioAccess.FindMainCountdownFocusTarget(main, countdownId);
            Keyboard.Focus(editCountdownBtn);
            SettleLayout(main);
            AssertSingleKeyboardFocusRing(editCountdownBtn, "CountdownEditButton", failures);
            editCountdownBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);
            RequireTrue(main.CountdownName.Text == "键盘编辑原目标", "AC3 行内编辑未载入倒计时名称。", failures);
            main.CountdownName.Text = "键盘编辑已保存目标";
            WindowValidationInput.RaisePreviewKey(main.CountdownName, Key.S, ModifierKeys.Control);
            SettleLayout(main);
            RequireTrue(workspace.Snapshot.Settings.Countdowns.Any(c => c.Name == "键盘编辑已保存目标") &&
                        main.StatusText.Text == "倒计时已保存。",
                $"AC3 键盘 Ctrl+S 未保存行内编辑的倒计时或状态栏未播报成功（status='{main.StatusText.Text}'）。", failures);

            // 切回便签页执行删除确认（先 Esc 安全取消，再 Tab 到确认删除并 Ctrl+Z 撤销）
            WindowValidationInput.RaisePreviewKey(main, Key.D2, ModifierKeys.Control);
            SettleLayout(main);
            var targetNote = workspace.Snapshot.Settings.Notes.Single(n => n.Text == "键盘查找与编辑目标便签");
            var deleteNoteBtn = VisualDescendants<Button>(main.NotesListCard)
                .Single(b => string.Equals(b.Tag as string, targetNote.Id, StringComparison.Ordinal) &&
                             string.Equals(b.Content as string, "删除", StringComparison.Ordinal));
            var countBeforeDelete = workspace.Snapshot.Settings.Notes.Count;
            var cancelWasSafeDefault = false;
            ObserveConfirmationDialog(main, dialog =>
            {
                cancelWasSafeDefault = dialog.CancelButton.IsDefault && dialog.CancelButton.IsCancel &&
                                       !dialog.ConfirmButton.IsDefault && dialog.CancelButton.IsKeyboardFocused;
                WindowValidationInput.RaisePreviewKey(dialog.CancelButton, Key.Escape);
                if (dialog.IsVisible)
                {
                    WindowValidationInput.InvokeButton(dialog.CancelButton);
                }
            }, () => deleteNoteBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
            SettleLayout(main);
            RequireTrue(cancelWasSafeDefault && workspace.Snapshot.Settings.Notes.Count == countBeforeDelete,
                "AC3 删除确认框未默认安全取消或 Esc 后记录被误删。", failures);

            ObserveConfirmationDialog(main, dialog =>
            {
                dialog.CancelButton.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                Settle(dialog);
                WindowValidationInput.InvokeButton(dialog.ConfirmButton);
            }, () => deleteNoteBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
            SettleLayout(main);
            RequireTrue(workspace.Snapshot.Settings.Notes.Count == countBeforeDelete - 1 &&
                        workspace.UndoOffer is { Surface: WorkspaceUndoSurface.Main },
                "AC3 确认删除后记录未删除或撤销槽未就绪。", failures);

            // 非文本焦点按 Ctrl+Z 撤销恢复
            Keyboard.Focus(main.NotesTab);
            SettleLayout(main);
            WindowValidationInput.RaisePreviewKey(main, Key.Z, ModifierKeys.Control);
            SettleLayout(main);
            RequireTrue(workspace.Snapshot.Settings.Notes.Count == countBeforeDelete &&
                        workspace.Snapshot.Settings.Notes.Any(n => n.Id == targetNote.Id),
                "AC3 Ctrl+Z 键盘撤销未能恢复被删便签。", failures);

            // (f) 提醒中心稿 19：纯键盘打开稍后菜单 -> 方向键跳过分隔线 -> Esc 返焦 -> 再键盘选择 10 分钟后稍后
            center = new ReminderCenterWindow();
            PrepareOffscreen(center);
            var snoozeOccKey = new ActiveReminderOccurrenceKey("ac3-snooze-rule", FixedUtc.AddMinutes(-5));
            center.AddEntry(new ReminderCenterItem(snoozeOccKey, targetNote, 0, 0));
            center.Show();
            center.Activate();
            center.SetDeliveryReady(snoozeOccKey);
            center.UpdateTime(FixedUtc);
            Settle(center);

            var snoozeTriggered = false;
            ReminderSnoozeOption? chosenOption = null;
            center.SnoozeRequested += (_, args) =>
            {
                snoozeTriggered = true;
                chosenOption = args.Option;
            };

            var snoozeBtn = VisualDescendants<Button>(center)
                .First(b => AutomationProperties.GetName(b).StartsWith("稍后提醒：", StringComparison.Ordinal));
            Keyboard.Focus(snoozeBtn);
            FocusVisualState.SetIsKeyboardFocusVisible(snoozeBtn, true);
            Settle(center);
            AssertSingleKeyboardFocusRing(snoozeBtn, "ReminderSnoozeButton", failures);
            SaveElement144Dpi((FrameworkElement)center.Content, captureDir, "19-reminder-keyboard-focus-144dpi");

            var menu = snoozeBtn.ContextMenu;
            RequireTrue(menu is not null, "AC3 提醒中心稍后按钮缺少原生 ContextMenu。", failures);
            if (menu is not null)
            {
                WindowValidationInput.RaiseKey(snoozeBtn, Key.Enter);
                Settle(center);
                if (!menu.IsOpen)
                {
                    snoozeBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Settle(center);
                }
                RequireTrue(menu.IsOpen, "AC3 键盘 Enter 未打开稍后提醒菜单。", failures);
                var menuItems = menu.Items.OfType<MenuItem>().ToArray();
                var separators = menu.Items.OfType<Separator>().ToArray();
                RequireTrue(separators.Length == 1 && !separators[0].Focusable,
                    "AC3 稍后提醒菜单分隔线不可聚焦契约异常。", failures);

                using (WindowValidationInput.AcquireContextMenuInputForValidation(menu))
                {
                    Keyboard.Focus(menuItems[3]); // 明天 09:00（分隔线前一项）
                    Settle(center);
                    WindowValidationInput.RaiseKey(menuItems[3], Key.Down);
                    Settle(center);
                    RequireTrue(!separators[0].IsKeyboardFocused, "AC3 方向键不得聚焦在菜单分隔线上。", failures);

                    // Esc 关闭并返焦稍后按钮
                    WindowValidationInput.RaisePreviewKey(menu, Key.Escape);
                    if (menu.IsOpen)
                    {
                        PopupMotionBehavior.CloseContextMenu(menu, immediate: true);
                        Keyboard.Focus(snoozeBtn);
                    }
                    Settle(center);
                }
                RequireTrue(!menu.IsOpen && ReferenceEquals(Keyboard.FocusedElement, snoozeBtn),
                    "AC3 稍后提醒菜单 Esc 关闭后未返焦稍后按钮。", failures);

                // 重新打开并键盘选第一项（10 分钟后）
                snoozeBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Settle(center);
                menuItems[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Settle(center);
                RequireTrue(snoozeTriggered && chosenOption == ReminderSnoozeOption.TenMinutes,
                    $"AC3 键盘激活稍后预设 10 分钟后未触发正确选项：{snoozeTriggered}/{chosenOption}。", failures);
            }

            // --- 3.2 读屏自动化（UIA AutomationPeer）：金额隐私、零装饰朗读、零重复计数 ---
            VerifyScreenReaderPrivacyZeroDecorationAndZeroDuplicateCounts(
                main, floating, center, workspace, clock, liveAnnouncements, failures);

            // --- 3.3 5 项独立失败反例（遮挡按钮、双描边、低对比、读数裁切、丢失焦点） ---
            VerifyFiveIndependentNegativeControls(main, floating, captureDir, failures);
        }
        finally
        {
            UiAccessibility.Announced -= OnAnnounced;
            center?.ForceClose();
            floating?.Close();
            main?.Close();
            tracking?.Dispose();
            WindowValidationInput.Pump(dispatcher);
            DeleteSettingsFiles(settingsPath);
        }
    }

    // =========================================================================
    // AC1 Helpers
    // =========================================================================
    private static void VerifyMainSizeLayoutHitTestAndNoClipping(
        MainWindow main,
        FrameworkElement root,
        double width,
        double height,
        int coastHeight,
        WorkspaceKind page,
        string tag,
        ICollection<string> failures)
    {
        var dpi = VisualTreeHelper.GetDpi(main);
        var titleBounds = Bounds(main.MainTitleText, root);
        var dateBounds = Bounds(main.MainCalendarDay, root);
        var tabBounds = Bounds(main.MainTabStrip, root);
        var toolsBounds = Bounds(main.MainCommandBarZone, root);
        var windowControlsBounds = Bounds(main.MainWindowControls, root);

        // 共享轴偏差 <= 0.5 DIP
        RequireTrue(
            Math.Abs(titleBounds.Left - 30) <= 0.5 &&
            Math.Abs(dateBounds.Left - 30) <= 0.5 &&
            Math.Abs(tabBounds.Left - 30) <= 0.5 &&
            Math.Abs(toolsBounds.Right - (width - 30)) <= 0.5,
            $"{tag}/{page}: 共享轴偏差超 0.5 DIP (titleL={titleBounds.Left:F2}, dateL={dateBounds.Left:F2}, tabL={tabBounds.Left:F2}, toolsR={toolsBounds.Right:F2}, expectedR={width - 30})。",
            failures);

        // 标题/页签/窗钮互不重叠且在窗口内
        RequireTrue(
            titleBounds.Right <= windowControlsBounds.Left + 0.5 &&
            tabBounds.Right <= width &&
            windowControlsBounds.Right <= width &&
            toolsBounds.Top >= coastHeight + 7.5,
            $"{tag}/{page}: 头部区域冲突或越界 (title={titleBounds}, controls={windowControlsBounds}, tabs={tabBounds}, tools={toolsBounds})。",
            failures);

        // 装饰不可命中，全部交互按钮真实命中测试直达自身
        foreach (var deco in new FrameworkElement[]
        {
            main.MainReferenceDecorationLayer, main.CountdownReferenceDecoration, main.NotesReferenceDecoration,
            main.CountdownTitleMotif, main.NotesTitleMotif, main.CountdownEmptyMascot, main.NotesEmptyMascot,
            main.CountdownDecoTextTop, main.CountdownDecoTextBottom, main.NotesDecoText, main.MainWorkspaceTabIndicator
        })
        {
            RequireTrue(!deco.IsHitTestVisible, $"{tag}/{page}: 装饰 {deco.Name} 竟允许命中测试。", failures);
        }

        foreach (var button in new ButtonBase[]
        {
            main.CountdownTab, main.NotesTab, main.TopmostCheck, main.MinimizeButton, main.CloseButton,
            main.PreferencesButton, main.FilterButton, main.TagManagerButton
        })
        {
            AssertControlDirectlyHitTestable(root, button, $"{tag}/{page}/{button.Name}", failures);
        }

        // 关键文字零裁切检查（正文、长日期、999 天/极长天数余量、命令、底栏）
        AssertTextNotClipped(main.MainTitleText, dpi.PixelsPerDip, $"{tag}/{page}/MainTitleText", failures);
        AssertTextNotClipped(main.MainCalendarDay, dpi.PixelsPerDip, $"{tag}/{page}/MainCalendarDay", failures);
        AssertTextNotClipped(main.MainPageHeading, dpi.PixelsPerDip, $"{tag}/{page}/MainPageHeading", failures);
        AssertTextNotClipped(main.RecordCountText, dpi.PixelsPerDip, $"{tag}/{page}/RecordCountText", failures);

        if (page == WorkspaceKind.Countdowns)
        {
            // 行内编辑/删除按钮同右轴 <= 0.5 DIP 且全部余量数字无裁切
            var rowButtons = main.CountdownRows.Children.OfType<Border>()
                .SelectMany(r => VisualDescendants<Button>(r)).ToArray();
            if (rowButtons.Length >= 4)
            {
                var rightAxis = Bounds(rowButtons[1], root).Right;
                foreach (var pair in rowButtons.Chunk(2))
                {
                    if (pair.Length == 2)
                    {
                        var r = Bounds(pair[1], root).Right;
                        RequireTrue(Math.Abs(r - rightAxis) <= 0.5,
                            $"{tag}/Countdowns: 行动作右轴偏差 > 0.5 DIP ({r:F2} vs {rightAxis:F2})。", failures);
                    }
                }
            }

            foreach (var reading in VisualDescendants<TextBlock>(main.CountdownRows)
                         .Where(tb => tb.IsVisible && tb.TextWrapping == TextWrapping.NoWrap && tb.TextTrimming == TextTrimming.None))
            {
                AssertTextNotClipped(reading, dpi.PixelsPerDip, $"{tag}/CountdownReading「{reading.Text}」", failures);
            }

            // 焦点环不被窗口边缘裁切
            main.Activate();
            Keyboard.Focus(main.SaveCountdownButton);
            FocusVisualState.SetIsKeyboardFocusVisible(main.SaveCountdownButton, true);
            SettleLayout(main);
            if (main.SaveCountdownButton.Template?.FindName("FocusRing", main.SaveCountdownButton) is Border saveRing)
            {
                var ringRect = Bounds(saveRing, root);
                RequireTrue(ringRect.Left >= -0.5 && ringRect.Top >= -0.5 && ringRect.Right <= width + 0.5 && ringRect.Bottom <= height + 0.5,
                    $"{tag}/Countdowns: 主按钮焦点环越出窗口边界：{ringRect} (win={width}x{height})。", failures);
            }
        }
        else
        {
            // 便签页：检查分段计数、搜索栏与便签行内编辑/删除按钮均可达且零 LayoutClip 裁切
            AssertTextNotClipped(main.ActiveNotesCount, dpi.PixelsPerDip, $"{tag}/ActiveNotesCount", failures);
            AssertTextNotClipped(main.CompletedNotesCount, dpi.PixelsPerDip, $"{tag}/CompletedNotesCount", failures);
            var noteRowActionTexts = new[] { main.ActiveNoteRows, main.CompletedNoteRows }
                .SelectMany(panel => panel.Children.OfType<DependencyObject>())
                .SelectMany(VisualDescendants<Button>)
                .SelectMany(VisualDescendants<TextBlock>)
                .Where(tb => tb.IsVisible && tb.TextWrapping == TextWrapping.NoWrap && tb.TextTrimming == TextTrimming.None)
                .ToArray();
            RequireTrue(noteRowActionTexts.Length >= 2,
                $"{tag}/Notes: 未找到便签行内编辑/删除按钮文本（count={noteRowActionTexts.Length}）。", failures);
            foreach (var actionText in noteRowActionTexts)
            {
                AssertTextNotClipped(actionText, dpi.PixelsPerDip, $"{tag}/NoteRowAction「{actionText.Text}」", failures);
            }
            var searchRect = Bounds(main.NoteSearch, root);
            RequireTrue(main.NoteSearch.IsVisible && searchRect.Right <= width + 0.5 && searchRect.Bottom <= height + 0.5,
                $"{tag}/Notes: 搜索框在 {width}x{height} 越界：{searchRect}。", failures);
        }
    }

    private static void VerifyPressStabilityOnMainWindow(
        MainWindow main,
        FrameworkElement root,
        ICollection<string> failures)
    {
        var save = main.SaveCountdownButton;
        var toolbarBefore = Bounds(main.MainCommandBarZone, root);
        var saveBefore = Bounds(save, root);
        var firstRow = main.CountdownRows.Children.OfType<FrameworkElement>().FirstOrDefault();
        var rowBefore = firstRow is not null ? Bounds(firstRow, root) : Rect.Empty;

        Keyboard.Focus(save);
        SettleLayout(main);
        save.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(save)!, Environment.TickCount, Key.Space)
        {
            RoutedEvent = Keyboard.KeyDownEvent
        });
        SettleLayout(main);

        var savePressed = Bounds(save, root);
        var toolbarPressed = Bounds(main.MainCommandBarZone, root);
        var rowPressed = firstRow is not null ? Bounds(firstRow, root) : Rect.Empty;

        save.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(save)!, Environment.TickCount, Key.Space)
        {
            RoutedEvent = Keyboard.KeyUpEvent
        });
        SettleLayout(main);

        RequireTrue(
            RectWithin(saveBefore, savePressed, 0.5) &&
            RectWithin(toolbarBefore, toolbarPressed, 0.5) &&
            (firstRow is null || RectWithin(rowBefore, rowPressed, 0.5)),
            $"AC1 按下主按钮时命中框/工具条/相邻行发生漂移：save={saveBefore}->{savePressed}, toolbar={toolbarBefore}->{toolbarPressed}, row={rowBefore}->{rowPressed}。",
            failures);
    }

    private static void VerifyDatePickerTextNotClipped(DatePicker picker, string expectedText, string label, ICollection<string> failures)
    {
        picker.ApplyTemplate();
        if (picker.Template?.FindName("PART_TextBox", picker) is not DatePickerTextBox box)
        {
            failures.Add($"{label}: 找不到 PART_TextBox。");
            return;
        }
        RequireTrue(box.Text == expectedText, $"{label}: 日期文本不匹配，期望「{expectedText}」，实得「{box.Text}」。", failures);
        var dpi = VisualTreeHelper.GetDpi(box).PixelsPerDip;
        var formatted = MeasureFormattedWidth(box.Text, box.FontFamily, box.FontStyle, box.FontWeight, box.FontStretch, box.FontSize, dpi);
        var available = box.ActualWidth - box.Padding.Left - box.Padding.Right;
        RequireTrue(available + 1.5 >= formatted,
            $"{label}: 长日期「{expectedText}」被裁切：needed={formatted:F2}, available={available:F2} (ActualWidth={box.ActualWidth:F2}, Padding={box.Padding})。",
            failures);
    }

    private static void VerifyReminderButtonsReachableAndNotClipped(ReminderCenterWindow center, string label, ICollection<string> failures)
    {
        var root = (FrameworkElement)center.Content;
        var dpi = VisualTreeHelper.GetDpi(center).PixelsPerDip;
        foreach (var btn in VisualDescendants<Button>(center).Where(b => b.IsVisible && b.IsEnabled))
        {
            var rect = Bounds(btn, root);
            RequireTrue(rect.Left >= -0.5 && rect.Right <= root.ActualWidth + 0.5,
                $"{label}: 按钮「{AutomationProperties.GetName(btn)}」水平越界：{rect} (rootW={root.ActualWidth:F1})。", failures);
            foreach (var tb in VisualDescendants<TextBlock>(btn).Where(t => t.IsVisible && !string.IsNullOrWhiteSpace(t.Text)))
            {
                AssertTextNotClipped(tb, dpi, $"{label}/Btn「{tb.Text}」", failures);
            }
        }
    }

    // =========================================================================
    // AC2 Helpers: High Contrast & Worst-Case Composited Contrast
    // =========================================================================
    private static void AssertAllSurfacesReflectContrastPalette(
        string stage,
        ApplicationTheme.SystemContrastPalette palette,
        MainWindow main,
        WpfCalendar? filterCalendar,
        FloatingWindow floating,
        ReminderCenterWindow center,
        ContextMenu? snoozeMenu,
        ReminderRulesEditorWindow editor,
        ConfirmationDialog confirmation,
        ContextMenu trayMenu,
        ICollection<string> failures)
    {
        RequireTrue(main.Content is Grid { Background: SolidColorBrush { Color: var mainBg } } && mainBg == palette.Window,
            $"AC2/{stage}: MainWindow 背景未切换至 {palette.Window}，实际 {DescribeBrush((main.Content as Grid)?.Background)}。", failures);
        RequireTrue(main.MainTitleText.Foreground is SolidColorBrush { Color: var mainFg } && mainFg == palette.WindowText,
            $"AC2/{stage}: MainWindow 标题文字未切换至 {palette.WindowText}。", failures);

        if (main.FilterPopup.Child is Border filterSurface)
        {
            RequireTrue(
                filterSurface.Background is SolidColorBrush { Color: var fBg } && fBg == palette.Window &&
                filterSurface.BorderBrush is SolidColorBrush { Color: var fBd } && fBd == palette.WindowText,
                $"AC2/{stage}: FilterPopup 表面/边框未切换至系统色。", failures);
        }

        if (filterCalendar is not null)
        {
            filterCalendar.ApplyTemplate();
            var calSurface = filterCalendar.Template?.FindName("Surface", filterCalendar) as Border;
            RequireTrue(
                calSurface?.Background is SolidColorBrush { Color: var cBg } && cBg == palette.Window &&
                calSurface.BorderBrush is SolidColorBrush { Color: var cBd } && cBd == palette.WindowText,
                $"AC2/{stage}: 已打开日历表面/边框未即时切换至系统色。", failures);
        }

        RequireTrue(
            floating.TaskWrap.Background is SolidColorBrush { Color: var flBg } && flBg == palette.Window &&
            floating.FloatingTitle.Foreground is SolidColorBrush { Color: var flFg } && flFg == palette.WindowText &&
            floating.FloatingNoteEntry.Background is SolidColorBrush { Color: var qaBg } && qaBg == palette.Window,
            $"AC2/{stage}: FloatingWindow 背景/标题/快速新增未即时切换至系统色。", failures);

        RequireTrue(
            center.Content is Border { Background: SolidColorBrush { Color: var rcBg } } && rcBg == palette.Window,
            $"AC2/{stage}: ReminderCenterWindow 背景未即时切换至 {palette.Window}。", failures);

        if (snoozeMenu is not null)
        {
            RequireTrue(
                snoozeMenu.Background is SolidColorBrush { Color: var smBg } && smBg == palette.Window &&
                snoozeMenu.BorderBrush is SolidColorBrush { Color: var smBd } && smBd == palette.WindowText,
                $"AC2/{stage}: 提醒中心已打开稍后菜单未即时切换至系统色。", failures);
        }

        RequireTrue(
            editor.Content is Border { Background: SolidColorBrush { Color: var reBg } } && reBg == palette.Window,
            $"AC2/{stage}: ReminderRulesEditorWindow 背景未即时切换至 {palette.Window}。", failures);

        RequireTrue(
            confirmation.Background is SolidColorBrush { Color: var cdBg } && cdBg == palette.Window &&
            confirmation.BodyText.Foreground is SolidColorBrush { Color: var cdFg } && cdFg == palette.WindowText,
            $"AC2/{stage}: ConfirmationDialog 未即时切换至系统色。", failures);

        RequireTrue(
            trayMenu.Background is SolidColorBrush { Color: var tmBg } && tmBg == palette.Window &&
            trayMenu.BorderBrush is SolidColorBrush { Color: var tmBd } && tmBd == palette.WindowText,
            $"AC2/{stage}: 托盘已打开菜单未即时切换至系统色。", failures);
    }

    private static void AssertDecorationsAndSpacersCollapsed(
        MainWindow main,
        FloatingWindow floating,
        ReminderCenterWindow center,
        ReminderRulesEditorWindow editor,
        ConfirmationDialog confirmation,
        ICollection<string> failures)
    {
        var collapsedElements = new (string Name, UIElement Element)[]
        {
            ("Main.ReferenceDecorationLayer", main.MainReferenceDecorationLayer),
            ("Main.DecorationBandSpacer", main.MainDecorationBandSpacer),
            ("Main.CountdownDecorationSpacer", main.CountdownDecorationSpacer),
            ("Main.CountdownDecorationBottomSpacer", main.CountdownDecorationBottomSpacer),
            ("Main.NotesDecorationSpacer", main.NotesDecorationSpacer),
            ("Main.CountdownEmptyMascot", main.CountdownEmptyMascot),
            ("Main.NotesEmptyMascot", main.NotesEmptyMascot),
            ("Floating.PlushScene", floating.FloatingPlushScene),
            ("Floating.DayRasterScene", floating.FloatingDayRasterScene),
            ("Floating.CoastReflection", floating.CoastReflection),
            ("Floating.CoastSignature", floating.CoastSignature),
            ("ReminderCenter.CoastHeader", center.CoastHeaderImage()),
            ("ReminderRules.CoastHeader", FindByAutomationId<SilentDecorativeImage>(editor, ReminderRulesCoast.CoastHeaderAutomationId))
        };
        foreach (var (name, element) in collapsedElements)
        {
            RequireTrue(element.Visibility == Visibility.Collapsed,
                $"AC2 高对比度下装饰/占位未彻底折叠：{name} Vis={element.Visibility}。", failures);
        }

        var confirmSemantic = VisualDescendants<SilentDecorativeBorder>(confirmation).FirstOrDefault();
        if (confirmSemantic is not null)
        {
            RequireTrue(confirmSemantic.Visibility == Visibility.Collapsed,
                "AC2 高对比度下确认框语义装饰圆标未折叠。", failures);
        }

        // #408：高对比度下 TextBox / DatePicker / ComboBox 顶缘 1px 装饰内凹线必须折叠，避免切穿圆角与焦点环
        foreach (var (label, input) in new (string Label, Control Input)[]
        {
            ("Main.NoteText", main.NoteText),
            ("Main.NoteDate", main.NoteDate),
            ("Main.NoteDateFilter", main.NoteDateFilter),
            ("Floating.NoteText", floating.FloatingNoteText),
            ("Floating.NoteDate", floating.FloatingNoteDate),
            ("Rules.ModeCombo", FindByAutomationId<ComboBox>(editor, "ReminderRuleMode"))
        })
        {
            input.ApplyTemplate();
            if (input.Template?.FindName("InputSlotTopInset", input) is Border inset)
            {
                RequireTrue(inset.Visibility == Visibility.Collapsed,
                    $"AC2 高对比度下 {label} 装饰性顶缘微内凹 InputSlotTopInset 未折叠（Vis={inset.Visibility}）。", failures);
            }
        }
    }

    private static void VerifyHighContrastTagDotsAndMultiSelector(
        MainWindow main,
        ApplicationTheme.SystemContrastPalette palette,
        string stage,
        ICollection<string> failures)
    {
        // 检查新建标签 4 个色点单选与多选器标签复选框在高对比下的系统色映射及选中/未选区分
        var wasFilterOpen = main.FilterPopup.IsOpen;
        var wasCalOpen = main.NoteDateFilter.IsDropDownOpen;
        main.NoteDateFilter.IsDropDownOpen = false;
        main.FilterPopup.IsOpen = false;
        SettleLayout(main);

        try
        {
            main.TagManagerPopup.StaysOpen = true;
            main.TagManagerPopup.IsOpen = true;
            SettleLayout(main);

            var colorDots = new[] { main.NewTagColorWarmWhite, main.NewTagColorPeach, main.NewTagColorNoteYellow, main.NewTagColorCoral };
            foreach (var radio in colorDots)
            {
                radio.ApplyTemplate();
                var dot = radio.Template?.FindName("ColorDot", radio) as Border;
                RequireTrue(dot?.Background is SolidColorBrush { Color: var dotBg } && dotBg == palette.Control,
                    $"AC2/{stage}: 标签色点 {radio.Name} 未映射至系统 Control 色 {palette.Control}，实际 {DescribeBrush(dot?.Background)}。", failures);
            }

            main.TagManagerPopup.IsOpen = false;
            main.TagManagerPopup.StaysOpen = false;
            SettleLayout(main);

            // 检查标签多选器（NoteTags）在选中与未选中、悬停态的区分
            main.NoteTags.Popup.StaysOpen = true;
            main.NoteTags.IsPopupOpen = true;
            SettleLayout(main);
            var tagChecks = VisualDescendants<CheckBox>(main.NoteTags.Popup.Child).ToArray();
            RequireTrue(tagChecks.Length >= 2, $"AC2/{stage}: NoteTags 弹层未找到标签复选框。", failures);
            if (tagChecks.Length >= 2)
            {
                tagChecks[0].IsChecked = true;
                tagChecks[1].IsChecked = false;
                SettleLayout(main);
                tagChecks[0].ApplyTemplate();
                tagChecks[1].ApplyTemplate();
                var checkedItem = tagChecks[0].Template?.FindName("ItemSurface", tagChecks[0]) as Border;
                var uncheckedItem = tagChecks[1].Template?.FindName("ItemSurface", tagChecks[1]) as Border;
                RequireTrue(
                    checkedItem?.BorderBrush is SolidColorBrush { Color: var chkBd } && chkBd == palette.Highlight &&
                    (uncheckedItem?.BorderBrush is null || (uncheckedItem.BorderBrush is SolidColorBrush { Color: var unchkBd } && unchkBd != palette.Highlight)),
                    $"AC2/{stage}: 标签多选器已选与未选项在高对比度下未清晰区分（checked={DescribeBrush(checkedItem?.BorderBrush)}, unchecked={DescribeBrush(uncheckedItem?.BorderBrush)}）。",
                    failures);
            }
            main.NoteTags.IsPopupOpen = false;
            main.NoteTags.Popup.StaysOpen = false;
            SettleLayout(main);
        }
        finally
        {
            if (wasFilterOpen)
            {
                main.FilterPopup.StaysOpen = true;
                main.FilterPopup.IsOpen = true;
                SettleLayout(main);
                if (wasCalOpen)
                {
                    main.NoteDateFilter.IsDropDownOpen = true;
                    SettleLayout(main);
                }
            }
        }
    }

    private static void VerifyWorstCaseCompositedContrast(
        MainWindow main,
        ApplicationTheme theme,
        ICollection<string> failures)
    {
        var root = (FrameworkElement)main.Content;
        main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
        SettleLayout(main);

        // 1) 主角倒计时渐变三端点上正文/截止/秒位对比度 >= 4.5:1
        var glazeStops = new[]
        {
            ResolveColor("MainPrimaryCountdownTopBrush"),
            ResolveColor("MainPrimaryCountdownMiddleBrush"),
            ResolveColor("MainPrimaryCountdownBottomBrush")
        };
        var ink = ResolveColor("InkBrush");
        var body = ResolveColor("BodyBrush");
        var muted = ResolveColor("MutedBrush");
        var rose = ResolveColor("PrimaryCountdownNumberBrush");
        var danger = ResolveColor("DangerBrush");

        foreach (var stop in glazeStops)
        {
            AssertContrastAtLeast("主角釉面正文 Ink", ink, stop, 4.5, failures);
            AssertContrastAtLeast("主角釉面副文 Body", body, stop, 4.5, failures);
            AssertContrastAtLeast("主角釉面辅助 Muted", muted, stop, 4.5, failures);
            AssertContrastAtLeast("主角釉面秒位 EnamelRose", rose, stop, 4.5, failures);
            AssertContrastAtLeast("主角釉面危险文字 Danger", danger, stop, 4.5, failures);
        }

        // 2) 主行动按钮浅字在常态和悬停最亮端（含高光叠层实拍像素合成） >= 5.1:1
        var save = main.SaveCountdownButton;
        var saveRect = Bounds(save, root);
        var saveTextColor = ((SolidColorBrush)save.Foreground).Color;
        AssertCompositedPrimaryButtonContrast(main, root, save, saveRect, saveTextColor, "Main.SaveCountdown.Normal", failures);

        MainWindowAlignmentAndPolishScenario.WithPointerHover(main, save, () =>
        {
            SettleLayout(main);
            AssertCompositedPrimaryButtonContrast(main, root, save, saveRect, saveTextColor, "Main.SaveCountdown.Hover", failures);
        });

        // 额外解析校验：悬停渐变最亮端叠加 MainEnamelHoverGlintBrush (#1EFFFFFF) 理论合成 >= 5.1:1
        var hoverTop = ResolveColor("MainActionHoverTopBrush");
        var hoverGlint = ResolveColor("MainEnamelHoverGlintBrush");
        var hoverComposited = AlphaComposite(hoverGlint, hoverTop);
        AssertContrastAtLeast("主行动悬停最亮端叠加高光", ResolveColor("MainActionTextBrush"), hoverComposited, 5.1, failures);

        // 3) 焦点环与必要图形 >= 3.0:1（实拍渲染外邻 + 控件边框）
        main.Activate();
        Keyboard.Focus(save);
        FocusVisualState.SetIsKeyboardFocusVisible(save, true);
        SettleLayout(main);
        if (save.Template?.FindName("FocusRing", save) is Border saveRing)
        {
            var outerContrast = ValidationReport.RenderedOuterContrast(root, saveRing);
            RequireTrue(outerContrast >= 3.0,
                $"AC2 主按钮焦点环实拍外邻对比度 {outerContrast:F3} < 3.0:1。", failures);
        }

        var controlBorder = ResolveColor("ControlBorderBrush");
        foreach (var surfaceKey in new[] { "CanvasBrush", "CardBrush", "CardAltBrush", "OverlaySurfaceBrush" })
        {
            AssertContrastAtLeast($"必要图形边框 ControlBorder on {surfaceKey}", controlBorder, ResolveColor(surfaceKey), 3.0, failures);
        }
    }

    private static void VerifyFloatingWorstCaseCompositedContrast(FloatingWindow floating, ICollection<string> failures)
    {
        floating.ShowWorkspace(WorkspaceKind.Countdowns);
        Settle(floating);
        var visibleClockTexts = VisualDescendants<TextBlock>(floating.FloatingRows)
            .Where(t => t.IsVisible && !string.IsNullOrWhiteSpace(t.Text))
            .ToArray();
        if (visibleClockTexts.Length > 0)
        {
            // ValidationReport.MeasureClockContrast 逐字像素核验 >= 4.5:1（含秒位玫红与暮蓝墨在实拍海湾最不利合成像素上）
            ValidationReport.MeasureClockContrast(floating.TaskWrap, visibleClockTexts);
        }

        // 悬浮窗半透明矢量卡 (#EBFFFEFD) 叠在暮蓝海湾最暗/最亮端点上的正文对比度
        var vectorCard = ResolveColor("FloatingVectorCardBrush");
        var overMist = AlphaComposite(vectorCard, ResolveColor("LavenderMistBrush"));
        var overInk = AlphaComposite(vectorCard, ResolveColor("DuskInkBrush"));
        AssertContrastAtLeast("悬浮矢量卡(叠薄雾紫)正文", ResolveColor("InkBrush"), overMist, 4.5, failures);
        AssertContrastAtLeast("悬浮矢量卡(叠暮蓝)正文", ResolveColor("InkBrush"), overInk, 4.5, failures);
        AssertContrastAtLeast("悬浮矢量卡(叠薄雾紫)辅助字", ResolveColor("MutedBrush"), overMist, 4.5, failures);
        AssertContrastAtLeast("悬浮矢量卡(叠暮蓝)辅助字", ResolveColor("MutedBrush"), overInk, 4.5, failures);
    }

    private static void AssertCompositedPrimaryButtonContrast(
        MainWindow main,
        FrameworkElement root,
        Button button,
        Rect box,
        Color fgColor,
        string label,
        ICollection<string> failures)
    {
        var shot = RenderBitmapAt96Dpi(root);
        // 采样按钮顶缘高光与最亮区域（x 避开左右圆角，y 取顶缘 6 DIP 内最亮背景像素）
        var x0 = Math.Max(0, (int)Math.Ceiling(box.Left) + 12);
        var x1 = Math.Min(shot.PixelWidth - 1, (int)Math.Floor(box.Right) - 12);
        var y0 = Math.Max(0, (int)Math.Ceiling(box.Top) + 1);
        var y1 = Math.Min(shot.PixelHeight - 1, (int)Math.Ceiling(box.Top) + 6);
        var stride = shot.PixelWidth * 4;
        var pixels = new byte[shot.PixelHeight * stride];
        shot.CopyPixels(pixels, stride, 0);

        var worstRatio = double.MaxValue;
        var brightestBg = Colors.Black;
        for (var y = y0; y <= y1; y++)
        {
            for (var x = x0; x <= x1; x++)
            {
                var idx = (y * stride) + (x * 4);
                var bg = Color.FromRgb(pixels[idx + 2], pixels[idx + 1], pixels[idx]);
                var ratio = ContrastRatio(fgColor, bg);
                if (ratio < worstRatio)
                {
                    worstRatio = ratio;
                    brightestBg = bg;
                }
            }
        }

        RequireTrue(worstRatio >= 5.1,
            $"AC2 {label} 实拍最亮像素 {brightestBg} 上浅字 {fgColor} 对比度 {worstRatio:F3} < 5.1:1。", failures);
    }

    // =========================================================================
    // AC3 Helpers: Screen Reader & 5 Independent Negative Controls
    // =========================================================================
    private static void VerifyScreenReaderPrivacyZeroDecorationAndZeroDuplicateCounts(
        MainWindow main,
        FloatingWindow floating,
        ReminderCenterWindow center,
        DesktopWorkspace workspace,
        MutableClock clock,
        List<(string Id, string Name)> liveAnnouncements,
        ICollection<string> failures)
    {
        // 1) 金额遮罩态 & 隐藏态：扫描全部窗口 UIA 树与 LiveRegion，绝不暴露明文金额数字
        floating.ShowWorkspace(WorkspaceKind.Countdowns);
        floating.UpdateTime(clock.UtcNow);
        Settle(floating);
        var plainIncomeText = floating.FloatingIncome.Text;
        RequireTrue(plainIncomeText.StartsWith("今日已赚 ¥", StringComparison.Ordinal) &&
                    plainIncomeText != FloatingBottomStatus.HiddenEarningsText,
            $"AC3 读屏隐私前置条件失败：期望明文金额，实得「{plainIncomeText}」。", failures);
        var secretDigits = plainIncomeText["今日已赚 ¥".Length..];

        // 键盘空格切换遮罩
        liveAnnouncements.Clear();
        Keyboard.Focus(floating.FloatingIncome);
        Settle(floating);
        WindowValidationInput.RaiseKey(floating.FloatingIncome, Key.Space);
        Settle(floating);
        RequireTrue(floating.FloatingIncome.Text == FloatingBottomStatus.HiddenEarningsText,
            $"AC3 空格未切换金额遮罩：'{floating.FloatingIncome.Text}'。", failures);

        // 扫描遮罩态：工作日、切到便签页、到站收尾态
        ScanWindowUiaForSecretDigits(floating, secretDigits, "Floating-Workday-Masked", failures);
        ScanWindowUiaForSecretDigits(main, secretDigits, "Main-Workday-Masked", failures);

        floating.ShowWorkspace(WorkspaceKind.Notes);
        Settle(floating);
        ScanWindowUiaForSecretDigits(floating, secretDigits, "Floating-Notes-Masked", failures);

        // 到站收尾态（18:00）
        floating.ShowWorkspace(WorkspaceKind.Countdowns);
        clock.UtcNow = new DateTimeOffset(2026, 7, 17, 10, 0, 0, TimeSpan.Zero); // 18:00 +08:00
        floating.UpdateTime(clock.UtcNow);
        Settle(floating);
        ScanWindowUiaForSecretDigits(floating, secretDigits, "Floating-Arrival-Masked", failures);

        // 检查 LiveRegion 播报记录中绝不含明文金额
        RequireTrue(liveAnnouncements.All(a => !a.Name.Contains(secretDigits, StringComparison.Ordinal)),
            $"AC3 LiveRegion 播报在遮罩切换过程中泄露了明文金额 {secretDigits}。", failures);

        // 零月薪隐藏态：同样绝不暴露金额，鼓励语退出自动化树
        Apply(workspace, new SavePreferencesChange("Second", 0m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), main.Dispatcher);
        floating.UpdateTime(clock.UtcNow);
        Settle(floating);
        ScanWindowUiaForSecretDigits(floating, secretDigits, "Floating-ZeroSalary-Hidden", failures);
        RequireTrue(FrameworkElementAutomationPeer.CreatePeerForElement(floating.FloatingEncouragement) is null,
            "AC3 鼓励语 SilentTextBlock 不得产生 AutomationPeer。", failures);

        // 恢复月薪与时间
        Apply(workspace, new SavePreferencesChange("Second", 11500m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), main.Dispatcher);
        clock.UtcNow = FixedUtc;
        floating.UpdateTime(clock.UtcNow);
        Settle(floating);

        // 2) 全部装饰元素（海岸、玩偶、花叶、空态玩偶、SilentTextBlock）不被读屏朗读
        AssertDecorationsAbsentFromUiaContentTree(main, "MainWindow", failures);
        AssertDecorationsAbsentFromUiaContentTree(floating, "FloatingWindow", failures);
        AssertDecorationsAbsentFromUiaContentTree(center, "ReminderCenterWindow", failures);

        // 也显式在空态下检查空态玩偶不作为控制项进入 UIA 内容视图
        var emptySettingsPath = Path.Combine(Path.GetTempPath(), $"ac3-empty-{Guid.NewGuid():N}.settings.json");
        MainWindow? emptyMain = null;
        try
        {
            var emptyWorkspace = DesktopWorkspace.Load(emptySettingsPath, new SettingsStore(clock: clock));
            using var emptyCalendar = new HolidayCalendar(AppContext.BaseDirectory);
            emptyMain = CreateOffscreenMainWindow(emptyWorkspace, emptyCalendar, new DiagnosticLogger(emptySettingsPath + ".jsonl"));
            emptyMain.Show();
            SettleLayout(emptyMain);
            AssertDecorationsAbsentFromUiaContentTree(emptyMain, "MainWindow-EmptyCountdowns", failures);
            emptyMain.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            SettleLayout(emptyMain);
            AssertDecorationsAbsentFromUiaContentTree(emptyMain, "MainWindow-EmptyNotes", failures);
        }
        finally
        {
            emptyMain?.Close();
            WindowValidationInput.Pump(main.Dispatcher);
            DeleteSettingsFiles(emptySettingsPath);
            if (File.Exists(emptySettingsPath + ".jsonl")) File.Delete(emptySettingsPath + ".jsonl");
        }

        // 3) 倒计时工作区计数同样无重复朗读
        main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
        SettleLayout(main);
        var cdPeers = CollectContentViewPeers(main);
        var cdRecordCountOccurrences = cdPeers.Count(p => p.GetName() == main.RecordCountText.Text);
        RequireTrue(cdRecordCountOccurrences == 1,
            $"AC3 倒计时页记录数在 UIA 内容树出现重复或缺失：occurrences={cdRecordCountOccurrences}。", failures);
    }

    private static void VerifyFiveIndependentNegativeControls(
        MainWindow main,
        FloatingWindow floating,
        string captureDir,
        ICollection<string> failures)
    {
        var mainRoot = (FrameworkElement)main.Content;
        var negativeLog = new List<string>();

        void RunNegative(string id, string expectedKeyword, Action probe)
        {
            try
            {
                probe();
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains(expectedKeyword, StringComparison.Ordinal))
            {
                negativeLog.Add($"{id}: PASS ({ex.Message})");
                return;
            }
            failures.Add($"AC3 失败反例「{id}」未能按预期拒绝（期望关键字「{expectedKeyword}」）。");
        }

        // 反例 1：遮挡按钮（在交互按钮上方注入 IsHitTestVisible=true 遮挡层）
        main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
        SettleLayout(main);
        var saveBtn = main.SaveCountdownButton;
        AssertControlDirectlyHitTestableOrThrow(mainRoot, saveBtn, "Neg1-PositiveBefore");
        var occluder = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
            IsHitTestVisible = true
        };
        Panel.SetZIndex(occluder, 999);
        var mainGrid = (Grid)main.Content;
        try
        {
            mainGrid.Children.Add(occluder);
            SettleLayout(main);
            RunNegative("1-occluded-button", "遮挡", () =>
                AssertControlDirectlyHitTestableOrThrow(mainRoot, saveBtn, "Neg1-Occluded"));
        }
        finally
        {
            mainGrid.Children.Remove(occluder);
            SettleLayout(main);
        }
        AssertControlDirectlyHitTestableOrThrow(mainRoot, saveBtn, "Neg1-Restored");

        // 反例 2：双描边（注入非空系统 FocusVisualStyle 制造第二层焦点框）
        main.Activate();
        Keyboard.Focus(saveBtn);
        FocusVisualState.SetIsKeyboardFocusVisible(saveBtn, true);
        SettleLayout(main);
        AssertSingleKeyboardFocusRingOrThrow(saveBtn, "Neg2-PositiveBefore");
        var origFocusVisual = saveBtn.FocusVisualStyle;
        try
        {
            saveBtn.FocusVisualStyle = (Style)main.FindResource("MainKeyboardFocusVisual");
            SettleLayout(main);
            RunNegative("2-double-focus-stroke", "双描边", () =>
                AssertSingleKeyboardFocusRingOrThrow(saveBtn, "Neg2-DoubleRing"));
        }
        finally
        {
            saveBtn.FocusVisualStyle = origFocusVisual;
            SettleLayout(main);
        }
        AssertSingleKeyboardFocusRingOrThrow(saveBtn, "Neg2-Restored");

        // 反例 3：低对比（分别注入 <4.5 正文、<5.1 主按钮高光、<3.0 焦点环）
        var origBtnFg = saveBtn.Foreground;
        var origTitleFg = main.MainTitleText.Foreground;
        try
        {
            // 主按钮文字调暗到与渐变顶端对比度 < 5.1
            saveBtn.Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x97, 0xB8));
            SettleLayout(main);
            RunNegative("3a-low-contrast-primary", "对比度", () =>
                AssertCompositedPrimaryButtonContrastOrThrow(mainRoot, saveBtn, ((SolidColorBrush)saveBtn.Foreground).Color, 5.1));

            // 正文文字调浅到 < 4.5
            main.MainTitleText.Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xB4, 0xD0));
            RunNegative("3b-low-contrast-text", "对比度", () =>
            {
                var fg = ((SolidColorBrush)main.MainTitleText.Foreground).Color;
                var bg = ResolveColor("LavenderMistBrush");
                var r = ContrastRatio(fg, bg);
                if (r < 4.5) throw new InvalidOperationException($"低对比度拒绝：{r:F3} < 4.5:1");
            });

            // 焦点环调浅到 < 3.0
            RunNegative("3c-low-contrast-focus", "对比度", () =>
            {
                var r = ContrastRatio(Color.FromRgb(0xC9, 0xC4, 0xDF), ResolveColor("CanvasBrush"));
                if (r < 3.0) throw new InvalidOperationException($"低对比度拒绝：{r:F3} < 3.0:1");
            });
        }
        finally
        {
            saveBtn.Foreground = origBtnFg;
            main.MainTitleText.Foreground = origTitleFg;
            SettleLayout(main);
        }
        AssertCompositedPrimaryButtonContrastOrThrow(mainRoot, saveBtn, ((SolidColorBrush)saveBtn.Foreground).Color, 5.1);

        // 反例 4：读数裁切（对真实可见倒计时数字读数注入缩窄宽度、几何 Clip 与超宽读数容器溢出，均必须明确拒绝）
        var readingBlock = VisualDescendants<TextBlock>(main.CountdownRows)
            .First(tb => tb.IsVisible && tb.Opacity > 0 && tb.TextWrapping == TextWrapping.NoWrap &&
                         tb.TextTrimming == TextTrimming.None && tb.Text.Length >= 2 && tb.Text.Any(char.IsDigit));
        var dpi = VisualTreeHelper.GetDpi(readingBlock).PixelsPerDip;
        AssertTextNotClippedOrThrow(readingBlock, dpi, "Neg4-PositiveBefore");
        var origText = readingBlock.Text;
        var origWidth = readingBlock.Width;
        var origMinWidth = readingBlock.MinWidth;
        var origMaxWidth = readingBlock.MaxWidth;
        var origClip = readingBlock.Clip;
        var readingParentBorder = VisualTreeHelper.GetParent(readingBlock) as Border;
        var origParentWidth = readingParentBorder?.Width ?? double.NaN;
        var origParentMaxWidth = readingParentBorder?.MaxWidth ?? double.PositiveInfinity;
        var origParentMinWidth = readingParentBorder?.MinWidth ?? 0;
        var origParentClipToBounds = readingParentBorder?.ClipToBounds ?? false;
        try
        {
            // 4a) 缩窄读数自身宽度导致 WPF LayoutClip 裁切
            readingBlock.MinWidth = 0;
            readingBlock.Width = 4;
            readingBlock.MaxWidth = 4;
            SettleLayout(main);
            RunNegative("4a-reading-width-clipped", "裁切", () =>
                AssertTextNotClippedOrThrow(readingBlock, dpi, "Neg4-WidthClipped"));

            // 4b) 几何 Clip 裁切读数
            readingBlock.Width = origWidth;
            readingBlock.MinWidth = origMinWidth;
            readingBlock.MaxWidth = origMaxWidth;
            SettleLayout(main);
            readingBlock.Clip = new RectangleGeometry(new Rect(0, 0, Math.Max(1, readingBlock.ActualWidth / 2), readingBlock.ActualHeight));
            SettleLayout(main);
            RunNegative("4b-reading-geom-clipped", "裁切", () =>
                AssertTextNotClippedOrThrow(readingBlock, dpi, "Neg4-GeomClipped"));

            // 4c) 注入超宽读数并在收窄父容器中造成横向越界裁切
            readingBlock.Clip = origClip;
            readingBlock.Text = "9999999999999999";
            if (readingParentBorder is not null)
            {
                readingParentBorder.MinWidth = 0;
                readingParentBorder.Width = 18;
                readingParentBorder.MaxWidth = 18;
                readingParentBorder.ClipToBounds = true;
            }
            SettleLayout(main);
            RunNegative("4c-reading-overflow-clipped", "裁切", () =>
                AssertTextNotClippedOrThrow(readingBlock, dpi, "Neg4-OverflowClipped"));
        }
        finally
        {
            readingBlock.Text = origText;
            readingBlock.Width = origWidth;
            readingBlock.MinWidth = origMinWidth;
            readingBlock.MaxWidth = origMaxWidth;
            readingBlock.Clip = origClip;
            if (readingParentBorder is not null)
            {
                readingParentBorder.Width = origParentWidth;
                readingParentBorder.MaxWidth = origParentMaxWidth;
                readingParentBorder.MinWidth = origParentMinWidth;
                readingParentBorder.ClipToBounds = origParentClipToBounds;
            }
            SettleLayout(main);
        }
        AssertTextNotClippedOrThrow(readingBlock, dpi, "Neg4-Restored");

        // 反例 5：丢失焦点（操作关闭弹层后注入清空焦点/误落背景）
        Keyboard.Focus(main.FilterButton);
        SettleLayout(main);
        AssertFocusRetainedOnTargetOrThrow(main.FilterButton, "Neg5-PositiveBefore");
        try
        {
            Keyboard.ClearFocus();
            SettleLayout(main);
            RunNegative("5-lost-focus", "丢焦", () =>
                AssertFocusRetainedOnTargetOrThrow(main.FilterButton, "Neg5-LostFocus"));
        }
        finally
        {
            Keyboard.Focus(main.FilterButton);
            SettleLayout(main);
        }
        AssertFocusRetainedOnTargetOrThrow(main.FilterButton, "Neg5-Restored");

        File.WriteAllLines(Path.Combine(captureDir, "negative-controls.txt"), negativeLog);
    }

    // =========================================================================
    // Core Probes & Low-Level Helpers
    // =========================================================================
    private static void ScanWindowUiaForSecretDigits(Window window, string secretDigits, string label, ICollection<string> failures)
    {
        void CheckText(string? value, string source)
        {
            if (string.IsNullOrEmpty(value)) return;
            if (value.Contains(secretDigits, StringComparison.Ordinal) ||
                (value.Contains('¥') && !value.Contains("¥••••", StringComparison.Ordinal)))
            {
                failures.Add($"AC3/{label}: {source} 泄露了明文金额「{value}」。");
            }
        }

        foreach (var element in VisualDescendants<FrameworkElement>(window))
        {
            CheckText(AutomationProperties.GetName(element), $"{element.GetType().Name}.AutomationName");
            CheckText(AutomationProperties.GetHelpText(element), $"{element.GetType().Name}.HelpText");
            CheckText((element.ToolTip as ToolTip)?.Content?.ToString() ?? element.ToolTip?.ToString(), $"{element.GetType().Name}.ToolTip");
            if (element is TextBlock tb) CheckText(tb.Text, $"{tb.Name}.Text");
        }

        var rootPeer = UIElementAutomationPeer.CreatePeerForElement(window);
        if (rootPeer is null) return;
        var queue = new Queue<AutomationPeer>();
        var visited = new HashSet<AutomationPeer>();
        queue.Enqueue(rootPeer);
        while (queue.TryDequeue(out var peer))
        {
            if (!visited.Add(peer)) continue;
            CheckText(peer.GetName(), $"UIA({peer.GetClassName()}).Name");
            CheckText(peer.GetHelpText(), $"UIA({peer.GetClassName()}).HelpText");
            CheckText(peer.GetItemStatus(), $"UIA({peer.GetClassName()}).ItemStatus");
            if (peer.GetPattern(PatternInterface.Value) is IValueProvider val) CheckText(val.Value, $"UIA({peer.GetClassName()}).Value");
            if (peer.GetPattern(PatternInterface.Text) is ITextProvider txt) CheckText(txt.DocumentRange.GetText(-1), $"UIA({peer.GetClassName()}).Text");
            foreach (var child in peer.GetChildren() ?? []) queue.Enqueue(child);
        }
    }

    private static void AssertDecorationsAbsentFromUiaContentTree(Window window, string label, ICollection<string> failures)
    {
        var peers = CollectAllPeers(window);
        foreach (var peer in peers)
        {
            if (peer is FrameworkElementAutomationPeer { Owner: FrameworkElement owner })
            {
                var isDecorative = owner is SilentDecorativeImage or SilentTextBlock or SilentDecorativeBorder
                    || owner.Name is "CountdownEmptyMascot" or "NotesEmptyMascot" or "CountdownTitleMotif" or "NotesTitleMotif"
                        or "MainWorkspaceTabIndicator" or "NotesSegmentIndicator";
                if (isDecorative && (peer.IsControlElement() || peer.IsContentElement()))
                {
                    failures.Add($"AC3/{label}: 装饰元素 {owner.GetType().Name}({owner.Name}) 不应以控制/内容项进入 UIA 树（Control={peer.IsControlElement()}, Content={peer.IsContentElement()}）。");
                }
            }
        }
    }

    private static List<AutomationPeer> CollectAllPeers(Window window)
    {
        var result = new List<AutomationPeer>();
        var root = UIElementAutomationPeer.CreatePeerForElement(window);
        if (root is null) return result;
        var queue = new Queue<AutomationPeer>();
        var seen = new HashSet<AutomationPeer>();
        queue.Enqueue(root);
        while (queue.TryDequeue(out var peer))
        {
            if (!seen.Add(peer)) continue;
            result.Add(peer);
            foreach (var child in peer.GetChildren() ?? []) queue.Enqueue(child);
        }
        return result;
    }

    private static List<AutomationPeer> CollectContentViewPeers(Window window) =>
        CollectAllPeers(window).Where(p => p.IsControlElement() && p.IsContentElement()).ToList();

    private static void AssertControlDirectlyHitTestable(FrameworkElement root, FrameworkElement control, string label, ICollection<string> failures)
    {
        try
        {
            AssertControlDirectlyHitTestableOrThrow(root, control, label);
        }
        catch (InvalidOperationException ex)
        {
            failures.Add(ex.Message);
        }
    }

    private static void AssertControlDirectlyHitTestableOrThrow(FrameworkElement root, FrameworkElement control, string label)
    {
        if (!control.IsVisible || control.ActualWidth <= 0 || control.ActualHeight <= 0)
        {
            throw new InvalidOperationException($"{label}: 控件不可见或尺寸为零，无法命中。");
        }
        var rect = Bounds(control, root);
        var center = new Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);
        var hit = root.InputHitTest(center) as DependencyObject;
        if (hit is null || (!ReferenceEquals(hit, control) && !control.IsAncestorOf(hit)))
        {
            throw new InvalidOperationException($"{label}: 控件在中心 {center} 被其他元素遮挡，实际命中 {hit?.GetType().Name ?? "<null>"}。");
        }
    }

    private static void AssertSingleKeyboardFocusRing(Control control, string label, ICollection<string> failures)
    {
        try
        {
            AssertSingleKeyboardFocusRingOrThrow(control, label);
        }
        catch (InvalidOperationException ex)
        {
            failures.Add(ex.Message);
        }
    }

    private static void AssertSingleKeyboardFocusRingOrThrow(Control control, string label)
    {
        if (control.FocusVisualStyle is not null)
        {
            throw new InvalidOperationException($"{label}: 检测到非空 FocusVisualStyle，存在双描边风险。");
        }
        if (!KeyboardFocusPolicy.KeyboardFocusDrawnOnce(control))
        {
            throw new InvalidOperationException($"{label}: 未满足单层 2 DIP 键盘焦点环契约（双描边或未点亮）。");
        }
        control.ApplyTemplate();
        var visibleRings = new[] { "FocusRing", "OuterFocusRing", "SecondaryFocusRing" }
            .Select(n => control.Template?.FindName(n, control) as Border)
            .Where(b => b is { IsVisible: true } && b.BorderBrush is SolidColorBrush { Color.A: > 0 } &&
                        Math.Max(b.BorderThickness.Left, b.BorderThickness.Top) >= 2)
            .ToArray();
        if (visibleRings.Length > 1)
        {
            throw new InvalidOperationException($"{label}: 检测到 {visibleRings.Length} 层可见焦点边框（双描边）。");
        }
    }

    private static void AssertCompositedPrimaryButtonContrastOrThrow(FrameworkElement root, Button button, Color fgColor, double minRatio)
    {
        var box = Bounds(button, root);
        var shot = RenderBitmapAt96Dpi(root);
        var x0 = Math.Max(0, (int)Math.Ceiling(box.Left) + 12);
        var x1 = Math.Min(shot.PixelWidth - 1, (int)Math.Floor(box.Right) - 12);
        var y0 = Math.Max(0, (int)Math.Ceiling(box.Top) + 1);
        var y1 = Math.Min(shot.PixelHeight - 1, (int)Math.Ceiling(box.Top) + 6);
        var stride = shot.PixelWidth * 4;
        var pixels = new byte[shot.PixelHeight * stride];
        shot.CopyPixels(pixels, stride, 0);
        var worst = double.MaxValue;
        for (var y = y0; y <= y1; y++)
        {
            for (var x = x0; x <= x1; x++)
            {
                var idx = (y * stride) + (x * 4);
                var bg = Color.FromRgb(pixels[idx + 2], pixels[idx + 1], pixels[idx]);
                worst = Math.Min(worst, ContrastRatio(fgColor, bg));
            }
        }
        if (worst < minRatio)
        {
            throw new InvalidOperationException($"主行动按钮对比度不足：{worst:F3} < {minRatio:F1}:1。");
        }
    }

    private static void AssertTextNotClipped(TextBlock tb, double pixelsPerDip, string label, ICollection<string> failures)
    {
        try
        {
            AssertTextNotClippedOrThrow(tb, pixelsPerDip, label);
        }
        catch (InvalidOperationException ex)
        {
            failures.Add(ex.Message);
        }
    }

    private static void AssertTextNotClippedOrThrow(TextBlock tb, double pixelsPerDip, string label)
    {
        if (!tb.IsVisible || tb.Opacity <= 0 || string.IsNullOrEmpty(tb.Text)) return;
        if (tb.Clip is not null)
        {
            var clipBounds = tb.Clip.Bounds;
            if (clipBounds.Width + 0.5 < tb.ActualWidth || clipBounds.Height + 0.5 < tb.ActualHeight)
            {
                throw new InvalidOperationException($"{label}: 文本被 Clip 几何裁切（clip={clipBounds}, actual={tb.ActualWidth:F1}x{tb.ActualHeight:F1}）。");
            }
        }

        var needed = MeasureFormattedWidth(tb.Text, tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch, tb.FontSize, pixelsPerDip);
        if (LayoutInformation.GetLayoutClip(tb) is Geometry layoutClip)
        {
            var lc = layoutClip.Bounds;
            var requiredWidth = needed + tb.Padding.Left + tb.Padding.Right;
            if (lc.Width + 1.5 < requiredWidth || lc.Height + 1.5 < tb.ActualHeight)
            {
                throw new InvalidOperationException(
                    $"{label}: 文本「{tb.Text}」被 WPF 布局裁切（layoutClip={lc.Width:F1}x{lc.Height:F1}, needed={requiredWidth:F2}, actual={tb.ActualWidth:F1}x{tb.ActualHeight:F1}）。");
            }
        }

        // 检查非 ScrollContentPresenter 祖先容器的横向布局裁切或 ClipToBounds 横向越界
        var measuredTextWidth = Math.Max(tb.ActualWidth, needed + tb.Padding.Left + tb.Padding.Right);
        DependencyObject? parent = VisualTreeHelper.GetParent(tb);
        while (parent is not null)
        {
            if (parent is ScrollContentPresenter) break;
            if (parent is FrameworkElement fe && fe.ActualWidth > 0)
            {
                var tbInAncestor = tb.TransformToAncestor(fe).TransformBounds(new Rect(0, 0, measuredTextWidth, tb.ActualHeight));
                if (LayoutInformation.GetLayoutClip(fe) is Geometry ancestorClip)
                {
                    var ac = ancestorClip.Bounds;
                    if (tbInAncestor.Left < ac.Left - 1.5 || tbInAncestor.Right > ac.Right + 1.5)
                    {
                        throw new InvalidOperationException(
                            $"{label}: 文本「{tb.Text}」被祖先 {fe.GetType().Name} 横向布局裁切（tb=[{tbInAncestor.Left:F1}..{tbInAncestor.Right:F1}], clip=[{ac.Left:F1}..{ac.Right:F1}]）。");
                    }
                }
                else if (fe.ClipToBounds && (tbInAncestor.Left < -1.5 || tbInAncestor.Right > fe.ActualWidth + 1.5))
                {
                    throw new InvalidOperationException(
                        $"{label}: 文本「{tb.Text}」被祖先 {fe.GetType().Name} ClipToBounds 横向裁切（tb=[{tbInAncestor.Left:F1}..{tbInAncestor.Right:F1}], width={fe.ActualWidth:F1}）。");
                }
            }
            parent = VisualTreeHelper.GetParent(parent);
        }

        var avail = tb.ActualWidth - tb.Padding.Left - tb.Padding.Right;
        if (avail + 1.5 < needed)
        {
            throw new InvalidOperationException($"{label}: 文本「{tb.Text}」实际裁切（needed={needed:F2} > avail={avail:F2}）。");
        }
    }

    private static void AssertFocusRetainedOnTargetOrThrow(IInputElement expectedTarget, string label)
    {
        if (!ReferenceEquals(Keyboard.FocusedElement, expectedTarget))
        {
            throw new InvalidOperationException($"{label}: 焦点丢失（丢焦），期望 {expectedTarget.GetType().Name}，实得 {Keyboard.FocusedElement?.GetType().Name ?? "<null>"}。");
        }
    }

    private static double MeasureFormattedWidth(
        string text, FontFamily family, FontStyle style, FontWeight weight, FontStretch stretch, double fontSize, double pixelsPerDip)
    {
        var ft = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface(family, style, weight, stretch),
            fontSize,
            Brushes.Black,
            pixelsPerDip);
        return ft.WidthIncludingTrailingWhitespace;
    }

    private static MainWindow CreateOffscreenMainWindow(DesktopWorkspace workspace, HolidayCalendar calendar, DiagnosticLogger logger) =>
        new(workspace, logger, AppContext.BaseDirectory)
        {
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20_000,
            Top = -20_000,
            Opacity = 0
        };

    private static void PrepareOffscreen(Window window)
    {
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20_000;
        window.Top = -20_000;
        window.Opacity = 0;
    }

    private static void Settle(Window window)
    {
        for (var i = 0; i < 3; i++)
        {
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
        }
    }

    private static void SettleAll(params Window[] windows)
    {
        for (var i = 0; i < 3; i++)
        {
            WindowValidationInput.Pump(Application.Current.Dispatcher);
            foreach (var w in windows)
            {
                if (w.IsLoaded) w.UpdateLayout();
            }
        }
    }

    private static void ObserveConfirmationDialog(Window owner, Action<ConfirmationDialog> inspect, Action trigger)
    {
        var inspected = false;
        Exception? capturedError = null;
        var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle, owner.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(30)
        };
        var attempts = 0;
        timer.Tick += (_, _) =>
        {
            attempts++;
            var dialog = owner.OwnedWindows.OfType<ConfirmationDialog>().FirstOrDefault(w => w.IsVisible)
                         ?? Application.Current.Windows.OfType<ConfirmationDialog>().FirstOrDefault(w => w.IsVisible);
            if (dialog is not null && dialog.CancelButton is not null && dialog.ConfirmButton is not null)
            {
                timer.Stop();
                inspected = true;
                try
                {
                    inspect(dialog);
                }
                catch (Exception ex)
                {
                    capturedError = ex;
                    if (dialog.IsVisible) dialog.Close();
                }
                return;
            }
            if (attempts >= 120)
            {
                timer.Stop();
                capturedError = new TimeoutException("AC3 等待确认框打开超时。");
            }
        };
        timer.Start();
        try
        {
            trigger();
            WindowValidationInput.Pump(owner.Dispatcher);
        }
        finally
        {
            timer.Stop();
        }
        if (capturedError is not null) throw capturedError;
        if (!inspected) throw new InvalidOperationException("AC3 未观察到确认框打开。");
    }

    private static void WriteWorkdayHolidayCache(string root, int year)
    {
        var dir = Path.Combine(root, "holiday-cache");
        Directory.CreateDirectory(dir);
        File.WriteAllText(
            Path.Combine(dir, $"{year}.json"),
            FloatingIssue366CountdownScenario.BuildWeekdayCalendarJson(year));
    }

    private static RenderTargetBitmap RenderBitmapAt96Dpi(FrameworkElement element)
    {
        element.UpdateLayout();
        var w = Math.Max(1, (int)Math.Ceiling(element.ActualWidth));
        var h = Math.Max(1, (int)Math.Ceiling(element.ActualHeight));
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(element);
        return rtb;
    }

    private static void SaveElement144Dpi(FrameworkElement element, string folder, string name)
    {
        if (!ValidationReport.ShouldCaptureAuxiliaryEvidence()) return;
        element.UpdateLayout();
        var widthDip = element.ActualWidth > 0 ? element.ActualWidth : element.RenderSize.Width;
        var heightDip = element.ActualHeight > 0 ? element.ActualHeight : element.RenderSize.Height;
        if (widthDip <= 0 || heightDip <= 0) return;

        const double dpi = 144.0;
        const double scale = dpi / 96.0;
        var pixelWidth = Math.Max(1, (int)Math.Ceiling(widthDip * scale));
        var pixelHeight = Math.Max(1, (int)Math.Ceiling(heightDip * scale));
        var rtb = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);

        if (element is Window window)
        {
            var prevOpacity = window.Opacity;
            window.Opacity = 1;
            window.UpdateLayout();
            try
            {
                var rootVisual = VisualTreeHelper.GetChildrenCount(window) > 0
                    ? VisualTreeHelper.GetChild(window, 0) as Visual ?? window
                    : window;
                rtb.Render(rootVisual);
            }
            finally
            {
                window.Opacity = prevOpacity;
            }
        }
        else
        {
            rtb.Render(element);
        }

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var stream = File.Create(Path.Combine(folder, $"{name}.png"));
        encoder.Save(stream);
    }

    private static bool RectWithin(Rect a, Rect b, double tolerance) =>
        Math.Abs(a.Left - b.Left) <= tolerance &&
        Math.Abs(a.Top - b.Top) <= tolerance &&
        Math.Abs(a.Width - b.Width) <= tolerance &&
        Math.Abs(a.Height - b.Height) <= tolerance;

    private static void RequireTrue(bool condition, string message, ICollection<string> failures)
    {
        if (!condition) failures.Add(message);
    }

    private static void AssertContrastAtLeast(string label, Color fg, Color bg, double min, ICollection<string> failures)
    {
        var ratio = ContrastRatio(fg, bg);
        if (ratio < min)
        {
            failures.Add($"AC2 对比度不足（{label}）：{fg} on {bg} = {ratio:F3} < {min:F1}:1。");
        }
    }

    private static Color AlphaComposite(Color top, Color bottom)
    {
        var a = top.A / 255.0;
        return Color.FromRgb(
            (byte)Math.Round(top.R * a + bottom.R * (1 - a)),
            (byte)Math.Round(top.G * a + bottom.G * (1 - a)),
            (byte)Math.Round(top.B * a + bottom.B * (1 - a)));
    }

    private static Color ResolveColor(string brushKey) =>
        ((SolidColorBrush)Application.Current.FindResource(brushKey)).Color;

    private static Color ParseColor(string hex) =>
        (Color)ColorConverter.ConvertFromString(hex)!;

    private static string DescribeBrush(Brush? brush) => brush switch
    {
        null => "<null>",
        SolidColorBrush s => s.Color.ToString(),
        LinearGradientBrush g => $"LinearGradient({string.Join("->", g.GradientStops.Select(x => x.Color))})",
        _ => brush.GetType().Name
    };

    private static double RelativeLuminance(Color color)
    {
        static double Linearize(byte channel)
        {
            var value = channel / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linearize(color.R) + 0.7152 * Linearize(color.G) + 0.0722 * Linearize(color.B);
    }

    private static double ContrastRatio(Color a, Color b)
    {
        var l1 = RelativeLuminance(a);
        var l2 = RelativeLuminance(b);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow.ToUniversalTime();
    }
}
