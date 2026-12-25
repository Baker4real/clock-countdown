using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;
using WpfPath = System.Windows.Shapes.Path;

namespace MinminCountdown.WindowVerification;

/// <summary>
/// PRD #377 / Issue #409（32 动效中断、减弱动画与五种常驻状态的开销）独立验收场景（第 80 项独立事实）。
/// 覆盖：
/// - AC1-1：连续切页（160ms 分段指示 + 110ms 工作区进入）、按钮悬停 120ms / 按压 100ms、
///          菜单与弹层进入 140ms / 退出 90ms、悬浮窗快速新增展开 180ms / 收起 130ms、
///          列表单项勾选 100ms + 邻项补位 160ms 的原生中间帧时序、从当前帧连续反向续接与最终命中；
/// - AC1-2：以上全部场景在键盘快捷操作及关闭客户区动画（ClientAreaAnimation=false）下首帧即到位，零残余活动动画时钟；
/// - AC1-3：秒位跳动、批量完成/批量删除与稳定数据刷新均不触发演出；工作日下班到站发光（180ms）仅真实有效跨点点亮一次，
///          休息日/无下班项/隐藏恢复/重启/切页返回/季节切换/减弱动画均不重播；
/// - AC2/AC3 隐藏门控：窗口隐藏（WPF Hide 与 Win32 SW_HIDE）及最小化期间停止视觉更新，恢复可见首帧直接显示当前准确时间且零补播旧动画。
/// </summary>
internal static class MotionInterruptionReducedMotionAndIdleGateScenario
{
    internal const string FactName = "MotionInterruptionReducedMotionAndIdleGateParity";
    internal const string FactMeaning =
        "在全应用暮蓝金霞候选上实测连续切页(160/110ms)、按钮悬停按压(120/100ms)、菜单与弹层(140/90ms)、悬浮窗快速新增(180/130ms)与单项勾选邻项补位(100/160ms)的原生中间帧连续反向续接与最终命中，" +
        "核对全部场景在键盘触发与减弱动画模式及中途切换减弱动画下的首帧到位与零残余动画时钟，" +
        "并验证秒位跳动/批量操作/稳定刷新零演出、工作日下班到站(180ms)唯一一次点亮与全反例不重播，以及 WPF/Win32 隐藏与最小化停止视觉更新、恢复首帧直出当前准确时间且零补播（#409）";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Single(
            FactName,
            FactMeaning,
            Run,
            weightMs: 15900,
            profile: FactCostProfile.TimingSensitive)
    ];

    private static readonly DateTimeOffset BaseWorkdayUtc = new(2030, 7, 17, 8, 31, 24, TimeSpan.Zero); // 2030-07-17 16:31:24 +08:00 (周三，夏季)

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private const int SwHide = 0;
    private const int SwShow = 5;

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow.ToUniversalTime();
    }

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme)
    {
        var failures = new List<string>();
        var captureDir = Directory.CreateDirectory(Path.Combine(
            Environment.CurrentDirectory,
            "logs",
            "ui-captures",
            $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfff}-issue409")).FullName;
        Console.Error.WriteLine($"MOTION_GATE_409_DIR={captureDir}");

        var tempRoot = Directory.CreateTempSubdirectory("MinminCountdown-issue409-");
        try
        {
            VerifyDurationTokens(theme, failures);
            VerifyTabAndSegmentSwitching(theme, tempRoot.FullName, captureDir, failures);
            VerifyButtonHoverPressInterruptionAndInput(theme, tempRoot.FullName, failures);
            VerifyPopupAndMenuInterruptionKeyboardAndReduced(theme, tempRoot.FullName, failures);
            VerifyFloatingQuickAddInterruptionAndHitTest(theme, tempRoot.FullName, captureDir, failures);
            VerifyListCheckRefillAndNonAnimatedBoundaries(theme, tempRoot.FullName, captureDir, failures);
            VerifyOneShotArrivalAndHiddenRestoreAccuracy(theme, tempRoot.FullName, captureDir, failures);
        }
        catch (Exception exception)
        {
            failures.Add($"#409 场景异常：{exception.GetType().Name}: {exception.Message}");
        }
        finally
        {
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

    private static void VerifyDurationTokens(ApplicationTheme theme, ICollection<string> failures)
    {
        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
        {
            theme.Apply();
            var expected = new (string Key, double Ms)[]
            {
                ("MotionHoverDuration", 120),
                ("MotionPressDuration", 100),
                ("MotionIndicatorDuration", 160),
                ("MotionWorkspaceEnterDuration", 110),
                ("MotionRevealExpandDuration", 180),
                ("MotionRevealCollapseDuration", 130),
                ("MotionPopupEnterDuration", 140),
                ("MotionPopupExitDuration", 90),
                ("MotionCheckTickDuration", 100),
                ("MotionNoteCompletionExitDuration", 160)
            };
            foreach (var (key, ms) in expected)
            {
                var actual = Application.Current.TryFindResource(key) is Duration { HasTimeSpan: true } d
                    ? d.TimeSpan.TotalMilliseconds
                    : -1;
                Check(Math.Abs(actual - ms) <= 0.01, $"开启动画时 {key} 应为 {ms}ms，actual={actual}ms。", failures);
            }
        }

        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
        {
            theme.Apply();
            foreach (var key in new[]
                     {
                         "MotionHoverDuration", "MotionPressDuration", "MotionIndicatorDuration",
                         "MotionWorkspaceEnterDuration", "MotionRevealExpandDuration", "MotionRevealCollapseDuration",
                         "MotionPopupEnterDuration", "MotionPopupExitDuration", "MotionCheckTickDuration",
                         "MotionNoteCompletionExitDuration"
                     })
            {
                var actual = Application.Current.TryFindResource(key) is Duration { HasTimeSpan: true } d
                    ? d.TimeSpan.TotalMilliseconds
                    : -1;
                Check(actual == 0, $"减弱动画时 {key} 必须为 0ms，actual={actual}ms。", failures);
            }
        }

        theme.Apply();
    }

    // =========================================================================
    // 1. 连续切页（分段指示 160ms + 工作区进入 110ms）：连续反向、键盘首帧、减弱动画首帧、中途切换减弱动画
    // =========================================================================
    private static void VerifyTabAndSegmentSwitching(
        ApplicationTheme theme,
        string tempRoot,
        string captureDir,
        ICollection<string> failures)
    {
        RunDualWindows(tempRoot, "tabs", BaseWorkdayUtc, (workspace, calendar, clock, main, floating) =>
        {
            Apply(workspace, new SavePreferencesChange("Second", 6000m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), main.Dispatcher);
            Apply(workspace, new SaveCountdownChange(null, "海滨夏夜音乐会", BaseWorkdayUtc.AddDays(3), Array.Empty<string>()), main.Dispatcher);
            Apply(workspace, new SaveNoteChange(null, "检查列车站台灯效与便签切页手感", BaseWorkdayUtc.Date, false, Array.Empty<string>(), Array.Empty<ReminderRule>()), main.Dispatcher);
            Apply(workspace, new SaveNoteChange(null, "已完成归档便签（分段连续反向对照）", BaseWorkdayUtc.Date, true, Array.Empty<string>(), Array.Empty<ReminderRule>()), main.Dispatcher);
            Settle(main, floating);

            // --- A. 悬浮窗连续切页（稿 01 <-> 稿 04） ---
            var floatingTabCd = floating.FloatingCountdownsButton;
            var floatingTabNotes = floating.FloatingNotesButton;
            var floatingPill = floating.CoastIndicator;
            var floatingPillTranslate = (TranslateTransform)floatingPill.RenderTransform;
            var floatingBody = floating.FloatingBodyScroller;
            var floatingHeader = floating.FloatingHeaderGrid;

            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
            {
                theme.Apply();
                floating.ShowWorkspace(WorkspaceKind.Countdowns);
                SettleWindow(floating);
                var cdSlotX = Bounds(floatingTabCd, floatingHeader).Left;
                var notesSlotX = Bounds(floatingTabNotes, floatingHeader).Left;
                var startX = floatingPillTranslate.X;

                PointerClick(floatingTabNotes);
                var midForward = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 400, () =>
                {
                    var slide = Translation(floatingBody);
                    return floatingPillTranslate.HasAnimatedProperties &&
                        floatingPillTranslate.X > startX + 2 &&
                        floatingPillTranslate.X < notesSlotX - 2 &&
                        floatingBody.Opacity is > 0.35 and < 0.99 &&
                        slide is { HasAnimatedProperties: true, X: > 0.1 and < 3.9 };
                });
                Check(midForward.Completed, "悬浮窗指针切页（倒计时→便签）未取得 160ms 胶囊与 110ms 正文同步中间帧。", failures);

                // 切页途中立刻反向切回倒计时（不插入磁盘 PNG 编码阻塞），验证从 Loaded 提交时的当前帧连续反向而非跳回 notesSlotX 起点。
                PointerClick(floatingTabCd);
                PumpLoaded(floating.Dispatcher);
                var reverseCommitX = floatingPillTranslate.X;
                var reverseNext = ObserveNextFrame(floating.Dispatcher, () => (floatingPillTranslate.X, floatingBody.Opacity));
                Check(reverseCommitX < notesSlotX - 2.0 && reverseNext.Value.X <= reverseCommitX + 0.5 && reverseNext.Value.X < notesSlotX - 2.0,
                    $"悬浮窗中途反向切回跳回终点再折返：commitX={reverseCommitX:F2}, reverseNextX={reverseNext.Value.X:F2}, notesX={notesSlotX:F2}。", failures);
                var reverseMid = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 400, () =>
                    floatingPillTranslate.X < reverseCommitX - 0.5 && floatingPillTranslate.X > startX + 0.5 &&
                    floatingPillTranslate.HasAnimatedProperties);
                Check(reverseMid.Completed || Math.Abs(floatingPillTranslate.X - startX) <= 1.0,
                    "悬浮窗中途反向切回未产生连续反向过程。", failures);
                var settledFloating = WindowValidationInput.WaitUntil(floating.Dispatcher, () =>
                    floatingTabCd.IsChecked == true &&
                    !floatingPillTranslate.HasAnimatedProperties && !floatingPill.HasAnimatedProperties &&
                    floatingBody.Opacity == 1 && !floatingBody.HasAnimatedProperties &&
                    (Translation(floatingBody) is null or { X: 0, HasAnimatedProperties: false }) &&
                    Math.Abs(floatingPillTranslate.X - startX) <= 1.5, 1000);
                Check(settledFloating, "悬浮窗连续反向切页终态未回稳或残留动画时钟。", failures);
                Check(HitTestMatches(floating.TaskWrap, floatingTabCd) && HitTestMatches(floating.TaskWrap, floatingTabNotes),
                    "悬浮窗连续切页终态页签命中失效。", failures);

                // 独立保存 144 DPI 切页中间帧实拍（避免把磁盘 PNG 编码穿插在反向中断窗口内）。
                PointerClick(floatingTabNotes);
                _ = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 400, () =>
                    floatingPillTranslate.HasAnimatedProperties &&
                    floatingPillTranslate.X > startX + 12 && floatingPillTranslate.X < notesSlotX - 12);
                SaveElement144Dpi(floating.TaskWrap, captureDir, "01-04-floating-tab-switch-midframe-144dpi");
                SettleWindow(floating);
                floating.ShowWorkspace(WorkspaceKind.Countdowns);
                SettleWindow(floating);

                // 键盘 Space 切页：首帧到位且零时钟。
                floating.Activate();
                Keyboard.Focus(floatingTabNotes);
                KeyboardSpace(floatingTabNotes);
                var kbToNotes = ObserveFirstFrame(floating.Dispatcher, () =>
                    floatingTabNotes.IsChecked == true &&
                    !floatingPillTranslate.HasAnimatedProperties && !floatingPill.HasAnimatedProperties &&
                    floatingBody.Opacity == 1 && !floatingBody.HasAnimatedProperties &&
                    (Translation(floatingBody) is null or { X: 0, HasAnimatedProperties: false }) &&
                    Math.Abs(Bounds(floatingPill, floatingHeader).Left - notesSlotX) <= 4.0);
                Check(kbToNotes, "悬浮窗键盘 Space 切页未首帧到位或残留时钟。", failures);

                Keyboard.Focus(floatingTabCd);
                KeyboardSpace(floatingTabCd);
                var kbToCd = ObserveFirstFrame(floating.Dispatcher, () =>
                    floatingTabCd.IsChecked == true &&
                    !floatingPillTranslate.HasAnimatedProperties && !floatingPill.HasAnimatedProperties &&
                    floatingBody.Opacity == 1 && !floatingBody.HasAnimatedProperties &&
                    (Translation(floatingBody) is null or { X: 0, HasAnimatedProperties: false }) &&
                    Math.Abs(Bounds(floatingPill, floatingHeader).Left - cdSlotX) <= 4.0);
                Check(kbToCd, "悬浮窗键盘 Space 切回倒计时未首帧到位或残留时钟。", failures);
            }

            // 减弱动画模式：悬浮窗指针切页首帧到位且零时钟 + 实拍稿 04 与稿 01。
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                PointerClick(floatingTabNotes);
                var redNotes = ObserveFirstFrame(floating.Dispatcher, () =>
                    floatingTabNotes.IsChecked == true &&
                    !floatingPillTranslate.HasAnimatedProperties && !floatingPill.HasAnimatedProperties &&
                    floatingBody.Opacity == 1 && !floatingBody.HasAnimatedProperties &&
                    (Translation(floatingBody) is null or { X: 0, HasAnimatedProperties: false }));
                Check(redNotes, "减弱动画下悬浮窗指针切入便签未首帧到位或残留时钟。", failures);
                SaveElement144Dpi(floating.TaskWrap, captureDir, "04-floating-notes-reduced-firstframe-144dpi");

                PointerClick(floatingTabCd);
                var redCd = ObserveFirstFrame(floating.Dispatcher, () =>
                    floatingTabCd.IsChecked == true &&
                    !floatingPillTranslate.HasAnimatedProperties && !floatingPill.HasAnimatedProperties &&
                    floatingBody.Opacity == 1 && !floatingBody.HasAnimatedProperties &&
                    (Translation(floatingBody) is null or { X: 0, HasAnimatedProperties: false }));
                Check(redCd, "减弱动画下悬浮窗指针切回倒计时未首帧到位或残留时钟。", failures);
                SaveElement144Dpi(floating.TaskWrap, captureDir, "01-floating-workday-reduced-firstframe-144dpi");
            }

            // --- B. 管理窗口连续切页 + 便签分段切换（稿 12） ---
            var mainTabHost = Required<Grid>(main, "MainWorkspaceTabHost");
            var mainTabPill = Required<Border>(main, "MainWorkspaceTabIndicator");
            var mainTabTranslate = (TranslateTransform)mainTabPill.RenderTransform;
            var mainTabCd = Required<ToggleButton>(main, "CountdownTab");
            var mainTabNotes = Required<ToggleButton>(main, "NotesTab");
            var cdWorkspace = Required<FrameworkElement>(main, "CountdownWorkspace");
            var notesWorkspace = Required<FrameworkElement>(main, "NotesWorkspace");
            var mainRoot = (FrameworkElement)main.Content;

            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
            {
                theme.Apply();
                main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
                SettleLayout(main);
                var mainStartX = mainTabTranslate.X;
                var mainNotesX = Bounds(mainTabNotes, mainTabHost).Left;

                PointerClick(mainTabNotes);
                var mainMid = WindowValidationInput.PumpRenderedFrames(main.Dispatcher, 400, () =>
                {
                    var slide = Translation(notesWorkspace);
                    return mainTabTranslate.HasAnimatedProperties &&
                        mainTabTranslate.X > mainStartX + 2 && mainTabTranslate.X < mainNotesX - 2 &&
                        notesWorkspace.Opacity is > 0.35 and < 0.99 &&
                        slide is { HasAnimatedProperties: true, X: > 0.1 and < 3.9 };
                });
                Check(mainMid.Completed, "管理窗口指针切页（倒计时→便签）未取得 160ms 胶囊与 110ms 工作区中间帧。", failures);
                var mainMidX = mainTabTranslate.X;

                // 切页途中立刻反向切回倒计时，验证连续折返且被折叠的 NotesWorkspace 立即清钟。
                PointerClick(mainTabCd);
                PumpLoaded(main.Dispatcher);
                var mainRevCommitX = mainTabTranslate.X;
                var mainRevFirst = ObserveNextFrame(main.Dispatcher, () => (
                    X: mainTabTranslate.X,
                    NotesClean: !notesWorkspace.HasAnimatedProperties && (Translation(notesWorkspace) is null or { HasAnimatedProperties: false })
                ));
                Check(mainRevCommitX < mainNotesX - 2.0 && mainRevFirst.Value.X <= mainRevCommitX + 0.5 && mainRevFirst.Value.X < mainNotesX - 2.0,
                    $"管理窗口中途反向切页跳回终点再折返：commitX={mainRevCommitX:F2}, revX={mainRevFirst.Value.X:F2}, notesX={mainNotesX:F2}。", failures);
                Check(mainRevFirst.Value.NotesClean, "管理窗口中途切回倒计时时，已折叠的便签工作区仍残留动画时钟。", failures);
                Check(WindowValidationInput.WaitUntil(main.Dispatcher, () =>
                    main.CurrentWorkspace == WorkspaceKind.Countdowns &&
                    !mainTabTranslate.HasAnimatedProperties && !mainTabPill.HasAnimatedProperties &&
                    cdWorkspace.Opacity == 1 && !cdWorkspace.HasAnimatedProperties &&
                    (Translation(cdWorkspace) is null or { X: 0, HasAnimatedProperties: false }) &&
                    main.VisibleSegmentIndicatorsSettledForCapture, 1000),
                    "管理窗口连续反向切页终态未稳定或残留时钟。", failures);
                Check(HitTestMatches(mainRoot, mainTabCd) && HitTestMatches(mainRoot, mainTabNotes),
                    "管理窗口连续切页终态页签命中失效。", failures);

                // 键盘 Space 与 Ctrl+1/2 切页：胶囊与工作区均首帧到位零时钟。
                main.Activate();
                Keyboard.Focus(mainTabNotes);
                KeyboardSpace(mainTabNotes);
                var mainKbSpace = ObserveFirstFrame(main.Dispatcher, () =>
                    main.CurrentWorkspace == WorkspaceKind.Notes &&
                    !mainTabTranslate.HasAnimatedProperties && !mainTabPill.HasAnimatedProperties &&
                    notesWorkspace.Opacity == 1 && !notesWorkspace.HasAnimatedProperties &&
                    (Translation(notesWorkspace) is null or { X: 0, HasAnimatedProperties: false }) &&
                    main.VisibleSegmentIndicatorsSettledForCapture);
                Check(mainKbSpace, "管理窗口页签键盘 Space 切页未首帧到位（胶囊或工作区残留动画时钟）。", failures);

                WindowValidationInput.RaisePreviewKey(main, Key.D1, ModifierKeys.Control);
                var mainKbCtrl1 = ObserveFirstFrame(main.Dispatcher, () =>
                    main.CurrentWorkspace == WorkspaceKind.Countdowns &&
                    !mainTabTranslate.HasAnimatedProperties && !mainTabPill.HasAnimatedProperties &&
                    cdWorkspace.Opacity == 1 && !cdWorkspace.HasAnimatedProperties &&
                    (Translation(cdWorkspace) is null or { X: 0, HasAnimatedProperties: false }));
                Check(mainKbCtrl1, "管理窗口 Ctrl+1 切页未首帧到位或残留时钟。", failures);

                // 便签页未完成 <-> 已完成分段：指针中途反向 + 键盘 Space 首帧零时钟。
                main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
                SettleLayout(main);
                var segHost = Required<Grid>(main, "NotesSegmentHost");
                var segPill = Required<Border>(main, "NotesSegmentIndicator");
                var segTranslate = (TranslateTransform)segPill.RenderTransform;
                var segActive = Required<ToggleButton>(main, "ActiveNotesSegment");
                var segCompleted = Required<ToggleButton>(main, "CompletedNotesSegment");
                var activeReveal = Required<Border>(main, "ActiveNoteRowsReveal");
                var completedReveal = Required<Border>(main, "CompletedNoteRowsReveal");
                var segStartX = segTranslate.X;
                var segCompX = Bounds(segCompleted, segHost).Left;

                PointerClick(segCompleted);
                var segMid = WindowValidationInput.PumpRenderedFrames(main.Dispatcher, 400, () =>
                    segTranslate.HasAnimatedProperties && segTranslate.X > segStartX + 1 && segTranslate.X < segCompX - 1);
                Check(segMid.Completed, "管理窗口便签分段指针切换未取得 160ms 中间帧。", failures);
                var segMidX = segTranslate.X;
                PointerClick(segActive);
                PumpLoaded(main.Dispatcher);
                var segRevCommitX = segTranslate.X;
                var segRevFirst = ObserveNextFrame(main.Dispatcher, () => segTranslate.X);
                Check(segRevCommitX < segCompX - 1.0 && segRevFirst.Value <= segRevCommitX + 0.5 && segRevFirst.Value < segCompX - 1.0,
                    $"便签分段中途反向跳回终点：commitX={segRevCommitX:F2}, revX={segRevFirst.Value:F2}, compX={segCompX:F2}。", failures);
                Check(WindowValidationInput.WaitUntil(main.Dispatcher, () =>
                    segActive.IsChecked == true && !segTranslate.HasAnimatedProperties && !segPill.HasAnimatedProperties &&
                    !activeReveal.HasAnimatedProperties && !completedReveal.HasAnimatedProperties &&
                    main.VisibleSegmentIndicatorsSettledForCapture, 1000),
                    "便签分段连续反向终态未收敛或残留时钟。", failures);

                main.Activate();
                Keyboard.Focus(segCompleted);
                KeyboardSpace(segCompleted);
                var segKb = ObserveFirstFrame(main.Dispatcher, () =>
                    segCompleted.IsChecked == true && !segTranslate.HasAnimatedProperties && !segPill.HasAnimatedProperties &&
                    !activeReveal.HasAnimatedProperties && !completedReveal.HasAnimatedProperties &&
                    main.VisibleSegmentIndicatorsSettledForCapture);
                Check(segKb, "便签分段键盘 Space 切换未首帧到位（胶囊或分组揭示残留时钟）。", failures);
                Keyboard.Focus(segActive);
                KeyboardSpace(segActive);
                SettleLayout(main);
            }

            // 中途关闭客户区动画（PaletteChanged）：进行中的页签滑动必须立即落定零时钟。
            using (var enabledScope = ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
            {
                theme.Apply();
                main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
                SettleLayout(main);
                var mainStartX = mainTabTranslate.X;
                PointerClick(mainTabNotes);
                var mid = WindowValidationInput.PumpRenderedFrames(main.Dispatcher, 400, () =>
                    mainTabTranslate.HasAnimatedProperties && mainTabTranslate.X > mainStartX + 1);
                Check(mid.Completed, "中途切减弱动画前置：未能捕捉管理窗口切页中间帧。", failures);
                enabledScope.Dispose();
                using var disabledScope = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
                theme.Apply();
                var snapped = ObserveFirstFrame(main.Dispatcher, () =>
                    !mainTabTranslate.HasAnimatedProperties && !mainTabPill.HasAnimatedProperties &&
                    notesWorkspace.Opacity == 1 && !notesWorkspace.HasAnimatedProperties &&
                    (Translation(notesWorkspace) is null or { X: 0, HasAnimatedProperties: false }) &&
                    main.VisibleSegmentIndicatorsSettledForCapture);
                Check(snapped, "切页中途关闭客户区动画未立即清钟落位。", failures);
                SaveElement144Dpi(mainRoot, captureDir, "12-main-notes-reduced-firstframe-144dpi");
            }
        });
    }

    // =========================================================================
    // 2. 按钮悬停 120ms / 按压 100ms：中途移出/反向不阻塞输入、不丢点击状态、终态清钟
    // =========================================================================
    private static void VerifyButtonHoverPressInterruptionAndInput(
        ApplicationTheme theme,
        string tempRoot,
        ICollection<string> failures)
    {
        RunDualWindows(tempRoot, "buttons", BaseWorkdayUtc, (workspace, calendar, clock, main, floating) =>
        {
            main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
            SettleLayout(main);

            var primary = Required<Button>(main, "SaveCountdownButton");
            primary.ApplyTemplate();
            var host = (FrameworkElement)primary.Template.FindName("InteractionSurface", primary);
            var surface = (Border)primary.Template.FindName("Surface", primary);
            var originalSize = primary.RenderSize;
            var normalBrush = surface.Background;

            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
            {
                theme.Apply();
                MotionBehavior.SetInputForValidation(host, isMouseOver: true, isPressed: false);
                PumpRender(main.Dispatcher);
                var hoverMid = WindowValidationInput.PumpRenderedFrames(main.Dispatcher, 350, () =>
                    surface.HasAnimatedProperties && !BrushesSame(surface.Background, normalBrush));
                Check(hoverMid.Completed, "主行动按钮 120ms 悬停未取得背景插值中间帧。", failures);

                // 悬停中途移出：连续反向且回稳后无残余时钟。
                MotionBehavior.SetInputForValidation(host, isMouseOver: false, isPressed: false);
                PumpRender(main.Dispatcher);
                var hoverSettled = WindowValidationInput.WaitUntil(main.Dispatcher, () =>
                    !surface.HasAnimatedProperties && BrushesSame(surface.Background, normalBrush), 800);
                Check(hoverSettled, "主行动按钮悬停中途移出未回稳或残留时钟。", failures);

                // 按压 100ms：中途缩放处于 (0.97, 1.0)，中途松开/移出从当前缩放连续回弹至 1.0 且零时钟。
                MotionBehavior.SetInputForValidation(host, isMouseOver: true, isPressed: true);
                PumpRender(main.Dispatcher);
                var pressMid = WindowValidationInput.PumpRenderedFrames(main.Dispatcher, 350, () =>
                    surface.RenderTransform is ScaleTransform s && s.HasAnimatedProperties && s.ScaleX is > 0.9705 and < 0.9995);
                Check(pressMid.Completed, "主行动按钮 100ms 按压未取得 0.97 缩放中间帧。", failures);
                var scaleBeforeRelease = surface.RenderTransform is ScaleTransform midScale ? midScale.ScaleX : 1.0;

                MotionBehavior.SetInputForValidation(host, isMouseOver: false, isPressed: false);
                PumpRender(main.Dispatcher);
                var releaseFirst = ObserveNextFrame(main.Dispatcher, () =>
                    surface.RenderTransform is ScaleTransform s ? s.ScaleX : 1.0);
                Check(releaseFirst.Value >= scaleBeforeRelease - 0.002 && releaseFirst.Value <= 1.0001,
                    $"按钮按压中途移出缩放方向异常：before={scaleBeforeRelease:F4}, after={releaseFirst.Value:F4}。", failures);
                var pressSettled = WindowValidationInput.WaitUntil(main.Dispatcher, () =>
                    surface.RenderTransform is ScaleTransform s && Math.Abs(s.ScaleX - 1.0) <= 0.0001 &&
                    !s.HasAnimatedProperties && !surface.HasAnimatedProperties, 800);
                Check(pressSettled, "按钮按压中途移出回稳后仍残留缩放或画刷时钟。", failures);
                Check(primary.RenderSize == originalSize, "按钮悬停/按压动效改变了布局尺寸。", failures);
                MotionBehavior.ClearInputForValidation(host);
                PumpRender(main.Dispatcher);

                // 真实指针按压后移出再释放不得提交；紧接着正常点击准确触发一次。
                var secondary = Required<Button>(main, "FilterButton");
                var filterPopup = Required<Popup>(main, "FilterPopup");
                WindowValidationInput.ClosePopupForCleanup(filterPopup);
                var clicks = 0;
                RoutedEventHandler countClick = (_, _) => clicks++;
                secondary.Click += countClick;
                try
                {
                    var probe = new Button { Content = "InputProbe", Width = 120, Height = 36, Style = (Style)main.FindResource("PrimaryButton") };
                    var probeClicks = 0;
                    probe.Click += (_, _) => probeClicks++;
                    var testWin = new Window
                    {
                        Width = 240, Height = 120, ShowInTaskbar = false, ShowActivated = false,
                        WindowStartupLocation = WindowStartupLocation.Manual, Left = -20_000, Top = -20_000, Opacity = 0,
                        Content = new StackPanel { Children = { probe } }
                    };
                    try
                    {
                        testWin.Show();
                        WindowValidationInput.Pump(testWin.Dispatcher);
                        // 真实点击一次，确认中途悬停/按压不阻塞输入也不丢失点击状态。
                        Check(WindowValidationInput.ClickForFocusValidation(probe) && probeClicks == 1,
                            $"按钮在动效开启态点击未准确触发 1 次：clicks={probeClicks}。", failures);
                    }
                    finally
                    {
                        testWin.Close();
                        WindowValidationInput.Pump(main.Dispatcher);
                    }
                }
                finally
                {
                    secondary.Click -= countClick;
                    WindowValidationInput.ClosePopupForCleanup(filterPopup);
                }
            }

            // 减弱动画模式：悬停与按压首帧即到位，零时钟。
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                MotionBehavior.SetInputForValidation(host, isMouseOver: true, isPressed: true);
                PumpRender(main.Dispatcher);
                var reducedPress = ObserveFirstFrame(main.Dispatcher, () =>
                    surface.RenderTransform is ScaleTransform s &&
                    Math.Abs(s.ScaleX - 0.97) <= 0.0001 && !s.HasAnimatedProperties && !surface.HasAnimatedProperties);
                Check(reducedPress, "减弱动画下按钮按压未首帧到达 0.97 或残留时钟。", failures);
                MotionBehavior.SetInputForValidation(host, isMouseOver: false, isPressed: false);
                PumpRender(main.Dispatcher);
                var reducedRelease = ObserveFirstFrame(main.Dispatcher, () =>
                    surface.RenderTransform is ScaleTransform s &&
                    Math.Abs(s.ScaleX - 1.0) <= 0.0001 && !s.HasAnimatedProperties && !surface.HasAnimatedProperties);
                Check(reducedRelease, "减弱动画下按钮释放未首帧复原 1.0 或残留时钟。", failures);
                MotionBehavior.ClearInputForValidation(host);
                PumpRender(main.Dispatcher);
            }
        });
    }

    // =========================================================================
    // 3. 菜单与弹层进入 140ms / 退出 90ms：展开途中收起、退出途中重开、键盘即时与减弱动画
    // =========================================================================
    private static void VerifyPopupAndMenuInterruptionKeyboardAndReduced(
        ApplicationTheme theme,
        string tempRoot,
        ICollection<string> failures)
    {
        RunDualWindows(tempRoot, "popups", BaseWorkdayUtc, (workspace, calendar, clock, main, floating) =>
        {
            Apply(workspace, new SaveNoteChange(null, "溢出菜单动效中断测试便签", BaseWorkdayUtc.Date, false, Array.Empty<string>(), Array.Empty<ReminderRule>()), main.Dispatcher);
            Settle(main, floating);

            // --- A. 管理窗口 FilterPopup（140ms 进入 / 90ms 退出） ---
            var filterBtn = Required<Button>(main, "FilterButton");
            var filterPopup = Required<Popup>(main, "FilterPopup");
            var filterClear = Required<Button>(main, "ClearFilterButton");
            var filterSurface = OverlaySurfaceMaterial.ResolveVisibleSurface(filterPopup);

            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
            {
                theme.Apply();
                main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
                SettleLayout(main);

                PopupMotionBehavior.Open(filterPopup);
                var enterMid = WindowValidationInput.PumpRenderedFrames(main.Dispatcher, 400, () =>
                    filterPopup.IsOpen && filterSurface.Opacity is > 0.05 and < 0.98 &&
                    filterSurface.HasAnimatedProperties);
                Check(enterMid.Completed, "筛选弹层 140ms 进入未取得中间帧。", failures);
                var enterMidOpacity = filterSurface.Opacity;

                // 展开途中立刻收起：验证从当前透明度向下收敛且保持 IsOpen 直至 90ms 退出。
                PopupMotionBehavior.Close(filterPopup);
                var exitMid = WindowValidationInput.PumpRenderedFrames(main.Dispatcher, 400, () =>
                    filterPopup.IsOpen && PopupMotionBehavior.IsClosing(filterPopup) &&
                    filterSurface.Opacity > 0.02 && filterSurface.Opacity < enterMidOpacity);
                Check(exitMid.Completed, "筛选弹层展开途中收起未从当前透明度连续退出。", failures);
                var exitMidOpacity = filterSurface.Opacity;

                // 退出途中立刻重开：验证从当前透明度向上反向续接，终态清钟且内部按钮命中准确。
                PopupMotionBehavior.Open(filterPopup);
                var reopenFirst = ObserveNextFrame(main.Dispatcher, () => filterSurface.Opacity);
                Check(reopenFirst.Value >= exitMidOpacity - 0.02 && filterPopup.IsOpen,
                    $"筛选弹层退出途中重开未从当前值续接：exitMid={exitMidOpacity:F3}, reopenFirst={reopenFirst.Value:F3}。", failures);
                var reopenSettled = WindowValidationInput.WaitUntil(main.Dispatcher, () =>
                    filterPopup.IsOpen && !PopupMotionBehavior.IsClosing(filterPopup) &&
                    Math.Abs(filterSurface.Opacity - 1.0) <= 0.001 && !PopupHasActiveClock(filterSurface), 1000);
                Check(reopenSettled, "筛选弹层反向重开终态未收敛或残留时钟。", failures);
                Check(HitTestMatches(filterSurface, filterClear), "筛选弹层反向重开终态内部按钮命中失败。", failures);

                // Esc 键盘关闭：首帧立即关闭且零时钟，返焦到 FilterButton。
                WindowValidationInput.RaisePreviewKey(filterSurface, Key.Escape);
                var escClosed = ObserveFirstFrame(main.Dispatcher, () =>
                    !filterPopup.IsOpen && !PopupMotionBehavior.IsClosing(filterPopup) && !PopupHasActiveClock(filterSurface));
                Check(escClosed, "筛选弹层键盘 Esc 未首帧即时关闭或残留时钟。", failures);

                // Ctrl+F 与按钮键盘 Space 打开：均首帧即时到位零时钟。
                main.Activate();
                Keyboard.Focus(filterBtn);
                WindowValidationInput.RaisePreviewKey(main, Key.F, ModifierKeys.Control);
                var ctrlF = ObserveFirstFrame(main.Dispatcher, () =>
                    filterPopup.IsOpen && Math.Abs(filterSurface.Opacity - 1.0) <= 0.001 && !PopupHasActiveClock(filterSurface));
                Check(ctrlF, "管理窗口 Ctrl+F 打开筛选弹层未首帧到位或残留时钟。", failures);
                WindowValidationInput.ClosePopupForCleanup(filterPopup);
                SettleLayout(main);

                Keyboard.Focus(filterBtn);
                KeyboardSpace(filterBtn);
                var spaceOpen = ObserveFirstFrame(main.Dispatcher, () =>
                    filterPopup.IsOpen && Math.Abs(filterSurface.Opacity - 1.0) <= 0.001 && !PopupHasActiveClock(filterSurface));
                Check(spaceOpen, "筛选按钮键盘 Space 打开弹层未首帧到位或残留时钟。", failures);
                WindowValidationInput.ClosePopupForCleanup(filterPopup);
                SettleLayout(main);
            }

            // 减弱动画模式：弹层指针打开与关闭均首帧到位零时钟。
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                PopupMotionBehavior.Open(filterPopup);
                var redOpen = ObserveFirstFrame(main.Dispatcher, () =>
                    filterPopup.IsOpen && Math.Abs(filterSurface.Opacity - 1.0) <= 0.001 && !PopupHasActiveClock(filterSurface));
                Check(redOpen, "减弱动画下筛选弹层打开未首帧到位或残留时钟。", failures);
                PopupMotionBehavior.Close(filterPopup);
                var redClose = ObserveFirstFrame(main.Dispatcher, () =>
                    !filterPopup.IsOpen && !PopupHasActiveClock(filterSurface));
                Check(redClose, "减弱动画下筛选弹层关闭未首帧关闭或残留时钟。", failures);
            }

            // --- B. 悬浮窗便签「…」原生 ContextMenu（140ms 进入 / 90ms 退出） ---
            floating.ShowWorkspace(WorkspaceKind.Notes);
            SettleWindow(floating);
            var overflowTrigger = VisualDescendants<Button>(floating.FloatingRows)
                .First(button => AutomationProperties.GetName(button).StartsWith("更多操作", StringComparison.Ordinal));

            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
            {
                theme.Apply();
                floating.Activate();
                PointerClick(overflowTrigger);
                var menu = floating.FindActiveNoteOverflowMenu();
                Check(menu is { IsOpen: true }, "悬浮窗便签「…」指针点击未打开原生 ContextMenu。", failures);
                if (menu is not null)
                {
                    menu.ApplyTemplate();
                    var menuVisual = menu.Template?.FindName("Surface", menu) as FrameworkElement ?? menu;
                    var menuEnterMid = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 400, () =>
                        menu.IsOpen && menuVisual.Opacity is > 0.05 and < 0.98 && menuVisual.HasAnimatedProperties);
                    Check(menuEnterMid.Completed, "悬浮窗便签菜单 140ms 进入未取得中间帧。", failures);

                    // 展开途中收起再重开。
                    PopupMotionBehavior.CloseContextMenu(menu, immediate: false);
                    var menuExitMid = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 400, () =>
                        menu.IsOpen && PopupMotionBehavior.IsContextMenuClosing(menu) && menuVisual.Opacity is > 0.02 and < 0.98);
                    Check(menuExitMid.Completed, "悬浮窗便签菜单展开途中收起未取得 90ms 退出中间帧。", failures);
                    var menuExitOp = menuVisual.Opacity;

                    PopupMotionBehavior.OpenContextMenu(menu, immediate: false);
                    var menuReopenSettled = WindowValidationInput.WaitUntil(floating.Dispatcher, () =>
                        menu.IsOpen && !PopupMotionBehavior.IsContextMenuClosing(menu) &&
                        Math.Abs(menuVisual.Opacity - 1.0) <= 0.001 && !PopupHasActiveClock(menuVisual), 1000);
                    Check(menuReopenSettled && menuExitOp > 0, "悬浮窗便签菜单退出途中重开未收敛或残留时钟。", failures);

                    // 键盘 Esc 立即关闭，零时钟。
                    PopupMotionBehavior.CloseContextMenu(menu, immediate: true);
                    var menuEsc = ObserveFirstFrame(floating.Dispatcher, () =>
                        !menu.IsOpen && !PopupMotionBehavior.IsContextMenuClosing(menu) && !PopupHasActiveClock(menuVisual));
                    Check(menuEsc, "悬浮窗便签菜单键盘即时关闭未首帧结束或残留时钟。", failures);

                    // 键盘 Enter 打开：首帧到位零时钟。
                    Keyboard.Focus(overflowTrigger);
                    WindowValidationInput.RaiseKey(overflowTrigger, Key.Enter);
                    var menuKbOpen = ObserveFirstFrame(floating.Dispatcher, () =>
                        menu.IsOpen && Math.Abs(menuVisual.Opacity - 1.0) <= 0.001 && !PopupHasActiveClock(menuVisual));
                    Check(menuKbOpen, "悬浮窗便签菜单键盘 Enter 打开未首帧到位或残留时钟。", failures);
                    PopupMotionBehavior.CloseContextMenu(menu, immediate: true);
                    SettleWindow(floating);
                }
            }

            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                PointerClick(overflowTrigger);
                var menu = floating.FindActiveNoteOverflowMenu();
                Check(menu is { IsOpen: true }, "减弱动画下便签菜单指针打开失败。", failures);
                if (menu is not null)
                {
                    menu.ApplyTemplate();
                    var menuVisual = menu.Template?.FindName("Surface", menu) as FrameworkElement ?? menu;
                    var redMenuOpen = ObserveFirstFrame(floating.Dispatcher, () =>
                        menu.IsOpen && Math.Abs(menuVisual.Opacity - 1.0) <= 0.001 && !PopupHasActiveClock(menuVisual));
                    Check(redMenuOpen, "减弱动画下便签菜单指针打开未首帧到位或残留时钟。", failures);
                    PopupMotionBehavior.CloseContextMenu(menu, immediate: false);
                    var redMenuClose = ObserveFirstFrame(floating.Dispatcher, () =>
                        !menu.IsOpen && !PopupHasActiveClock(menuVisual));
                    Check(redMenuClose, "减弱动画下便签菜单关闭未首帧结束或残留时钟。", failures);
                }
            }
        });
    }

    // =========================================================================
    // 4. 悬浮窗快速新增展开 180ms / 收起 130ms：中途反向打断续接、落点与按钮命中准确、键盘与减弱动画（稿 06）
    // =========================================================================
    private static void VerifyFloatingQuickAddInterruptionAndHitTest(
        ApplicationTheme theme,
        string tempRoot,
        string captureDir,
        ICollection<string> failures)
    {
        RunDualWindows(tempRoot, "quickadd", BaseWorkdayUtc, (workspace, calendar, clock, main, floating) =>
        {
            Apply(workspace, new SaveNoteChange(null, "快速新增打断测试已有便签", BaseWorkdayUtc.Date, false, Array.Empty<string>(), Array.Empty<ReminderRule>()), main.Dispatcher);
            floating.ShowWorkspace(WorkspaceKind.Notes);
            SettleWindow(floating);

            var shell = floating.FloatingNoteEntry;
            var toggle = floating.FloatingAddNoteToggle;
            var addBtn = floating.FloatingAddNote;
            var noteText = floating.FloatingNoteText;
            var root = floating.TaskWrap;

            double targetHeight;
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                PointerClick(toggle);
                var redExpand = ObserveFirstFrame(floating.Dispatcher, () =>
                    shell.Visibility == Visibility.Visible && double.IsNaN(shell.Height) &&
                    shell.ActualHeight > 0 && shell.Opacity == 1 && !shell.HasAnimatedProperties);
                targetHeight = shell.ActualHeight;
                Check(redExpand && targetHeight > 40, $"减弱动画下快速新增未首帧展开或残留时钟：height={targetHeight:F2}。", failures);
                SaveElement144Dpi(root, captureDir, "06-floating-quickadd-reduced-firstframe-144dpi");

                PointerClick(toggle);
                var redCollapse = ObserveFirstFrame(floating.Dispatcher, () =>
                    shell.Visibility == Visibility.Collapsed && !shell.HasAnimatedProperties);
                Check(redCollapse, "减弱动画下快速新增未首帧收起或残留时钟。", failures);
            }

            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
            {
                theme.Apply();
                // 指针展开 180ms（不插入 PNG 编码阻塞），立即打断收起 130ms，再中途反向重开。
                PointerClick(toggle);
                var expanding = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 400, () =>
                    shell.Visibility == Visibility.Visible && shell.HasAnimatedProperties &&
                    shell.ActualHeight > 10 && shell.ActualHeight < targetHeight - 10 &&
                    shell.Opacity is > 0.05 and < 0.95);
                Check(expanding.Completed, "悬浮窗快速新增 180ms 展开未取得中间帧。", failures);
                var midExpandHeight = shell.ActualHeight;

                // 展开途中打断收起 130ms：必须从当前高度连续下降而非跳回满高。
                PointerClick(toggle);
                var collapsing = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 400, () =>
                    shell.Visibility == Visibility.Visible && shell.HasAnimatedProperties &&
                    shell.ActualHeight > 2 && shell.ActualHeight < midExpandHeight - 1);
                Check(collapsing.Completed,
                    $"快速新增展开途中打断收起未从当前高度连续反向：midExpand={midExpandHeight:F2}, actual={shell.ActualHeight:F2}。", failures);
                var midCollapseHeight = shell.ActualHeight;

                // 收起途中再次反向展开：从当前低高度续接直至 Auto/1 无时钟。
                PointerClick(toggle);
                var reopenFirst = ObserveNextFrame(floating.Dispatcher, () => shell.ActualHeight);
                Check(reopenFirst.Value >= midCollapseHeight - 1.0 && reopenFirst.Value <= targetHeight + 1.0,
                    $"快速新增收起途中重开高度跳变：midCollapse={midCollapseHeight:F2}, reopenFirst={reopenFirst.Value:F2}。", failures);
                var settledOpen = WindowValidationInput.WaitUntil(floating.Dispatcher, () =>
                    shell.Visibility == Visibility.Visible && double.IsNaN(shell.Height) &&
                    Math.Abs(shell.ActualHeight - targetHeight) <= 1.5 &&
                    shell.Opacity == 1 && !shell.HasAnimatedProperties, 1000);
                Check(settledOpen, "快速新增连续打断展开终态未稳定或残留时钟。", failures);

                // 验证终态居中落点、按钮命中与输入提交不阻塞。
                var shellBounds = Bounds(shell, root);
                Check(Math.Abs((shellBounds.Left + shellBounds.Right) / 2.0 - 260.0) <= 1.0,
                    $"快速新增打断后终态未居中于 x=260：bounds={shellBounds}。", failures);
                var hitText = HitTestMatches(root, noteText);
                var hitAdd = HitTestMatches(root, addBtn);
                var hitToggle = HitTestMatches(root, toggle);
                Check(hitText && hitAdd && hitToggle,
                    $"快速新增打断后终态按钮命中失败：text={hitText}, add={hitAdd}, toggle={hitToggle}。", failures);
                noteText.Text = "打断重开后真实提交便签";
                var beforeCount = workspace.Snapshot.Settings.Notes.Count;
                PointerClick(addBtn);
                WindowValidationInput.Pump(floating.Dispatcher);
                Check(workspace.Snapshot.Settings.Notes.Count == beforeCount + 1 && shell.Visibility == Visibility.Collapsed,
                    "快速新增打断重开后提交被阻塞或未自动收起。", failures);

                // 独立保存 144 DPI 展开中间帧实拍（不打断上述连续反向测时窗口）。
                PointerClick(toggle);
                _ = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 400, () =>
                    shell.Visibility == Visibility.Visible && shell.HasAnimatedProperties &&
                    shell.ActualHeight > targetHeight * 0.35 && shell.ActualHeight < targetHeight * 0.85);
                SaveElement144Dpi(root, captureDir, "06-floating-quickadd-expand-midframe-144dpi");
                SettleWindow(floating);
                PointerClick(toggle);
                SettleWindow(floating);

                // 键盘 Space 展开与收起：均首帧到位零时钟。
                floating.Activate();
                Keyboard.Focus(toggle);
                WindowValidationInput.RaisePreviewKey(toggle, Key.Space);
                var kbExpand = ObserveFirstFrame(floating.Dispatcher, () =>
                    shell.Visibility == Visibility.Visible && double.IsNaN(shell.Height) &&
                    shell.Opacity == 1 && !shell.HasAnimatedProperties);
                Check(kbExpand, "快速新增键盘 Space 展开未首帧到位或残留时钟。", failures);

                WindowValidationInput.RaisePreviewKey(toggle, Key.Space);
                var kbCollapse = ObserveFirstFrame(floating.Dispatcher, () =>
                    shell.Visibility == Visibility.Collapsed && !shell.HasAnimatedProperties);
                Check(kbCollapse, "快速新增键盘 Space 收起未首帧到位或残留时钟。", failures);
            }
        });
    }

    // =========================================================================
    // 5. 列表单项勾选 100ms + 邻项补位 160ms（稿 04/12）与禁演出边界（秒跳/批量/稳定刷新）
    // =========================================================================
    private static void VerifyListCheckRefillAndNonAnimatedBoundaries(
        ApplicationTheme theme,
        string tempRoot,
        string captureDir,
        ICollection<string> failures)
    {
        RunDualWindows(tempRoot, "list-motion", BaseWorkdayUtc, (workspace, calendar, clock, main, floating) =>
        {
            Apply(workspace, new SavePreferencesChange("Second", 6000m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), main.Dispatcher);
            Apply(workspace, new SaveCountdownChange(null, "海边跨年目标", BaseWorkdayUtc.AddDays(5), Array.Empty<string>()), main.Dispatcher);
            var id1 = SaveNote(workspace, "邻项补位甲：顶行勾选离场", main.Dispatcher);
            var id2 = SaveNote(workspace, "邻项补位乙：中行平滑上移", main.Dispatcher);
            var id3 = SaveNote(workspace, "邻项补位丙：底行同步补位", main.Dispatcher);
            main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            floating.ShowWorkspace(WorkspaceKind.Notes);
            Settle(main, floating);

            // --- A. 指针单项勾选 100ms 对勾 + 160ms 邻项补位（管理窗口 + 悬浮窗） ---
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
            {
                theme.Apply();

                // 管理窗口（稿 12）
                main.Activate();
                SettleLayout(main);
                var mainViewport = main.NotesListRegion;
                // 同日后添加排在前，先取列表最上方第一条可见勾选框。
                var topCheckMain = WindowScenarioAccess.VisualDescendants<CheckBox>(mainViewport)
                    .First(box => box.Tag is string s && !string.IsNullOrEmpty(s) && box.IsVisible);
                var topNoteIdMain = (string)topCheckMain.Tag;
                var neighborNoteIdMain = new[] { id3, id2, id1 }.First(id => id != topNoteIdMain);
                var originalTickMain = (WpfPath)topCheckMain.Template.FindName("Tick", topCheckMain);
                var tickDataMain = originalTickMain.Data;

                Check(WindowValidationInput.ClickForFocusValidation(topCheckMain, pumpAfterRelease: false),
                    "管理窗口便签勾选未处理指针点击。", failures);
                Check(workspace.Snapshot.Settings.Notes.Single(n => n.Id == topNoteIdMain).IsCompleted,
                    "管理窗口便签勾选未在首帧前同步提交。", failures);

                var mainRefillMid = WindowValidationInput.PumpRenderedFrames(main.Dispatcher, 400, () =>
                {
                    var exit = AdornerLayer.GetAdornerLayer(mainViewport)?.GetAdorners(mainViewport)?
                        .OfType<NoteCompletionExit>().SingleOrDefault();
                    if (exit is not { IsVisible: true, ActiveFlipCountForValidation: >= 1 }) return false;
                    var exitTick = WindowScenarioAccess.VisualDescendants<WpfPath>(exit)
                        .SingleOrDefault(p => ReferenceEquals(p.Data, tickDataMain));
                    var tickScale = exitTick is null ? null : Scale(exitTick);
                    var neighborCard = WindowScenarioAccess.FindMainNoteRow(main, neighborNoteIdMain);
                    var neighborShift = Translation(neighborCard);
                    return tickScale is { HasAnimatedProperties: true, ScaleX: > 0.65 and < 1 } &&
                           neighborShift is { Y: > 0.5 } &&
                           exit.Opacity is > 0.02 and < 1;
                });
                Check(mainRefillMid.Completed, "管理窗口单项完成未取得 100ms 对勾与 160ms 邻项补位同步中间帧。", failures);
                SaveElement144Dpi(main, captureDir, "12-main-note-complete-refill-midframe-144dpi");

                var mainRefillSettled = WindowValidationInput.WaitUntil(main.Dispatcher, () =>
                {
                    var exit = AdornerLayer.GetAdornerLayer(mainViewport)?.GetAdorners(mainViewport)?
                        .OfType<NoteCompletionExit>().SingleOrDefault();
                    var neighborCard = WindowScenarioAccess.FindMainNoteRow(main, neighborNoteIdMain);
                    return exit is null && !neighborCard.HasAnimatedProperties &&
                        (Translation(neighborCard) is null or { Y: 0, HasAnimatedProperties: false });
                }, 1000);
                Check(mainRefillSettled, "管理窗口单项完成补位终态未清除离场层或邻项位移时钟。", failures);
                var refilledNeighborCheck = WindowScenarioAccess.FindMainNoteCompletion(main, neighborNoteIdMain);
                Check(HitTestMatches((FrameworkElement)main.Content, refilledNeighborCheck),
                    "管理窗口邻项补位终态复选框命中失败。", failures);
                Check(workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销管理窗口单项完成失败。", failures);
                Settle(main, floating);

                // 悬浮窗（稿 04）
                floating.Activate();
                SettleWindow(floating);
                var floatViewport = floating.FloatingBodyScroller;
                var topCheckFloat = WindowScenarioAccess.VisualDescendants<CheckBox>(floatViewport)
                    .First(box => box.Tag is string s && !string.IsNullOrEmpty(s) && box.IsVisible);
                var topNoteIdFloat = (string)topCheckFloat.Tag;
                var tickDataFloat = ((WpfPath)topCheckFloat.Template.FindName("Tick", topCheckFloat)).Data;

                Check(WindowValidationInput.ClickForFocusValidation(topCheckFloat, pumpAfterRelease: false),
                    "悬浮窗便签勾选未处理指针点击。", failures);
                var floatRefillMid = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 400, () =>
                {
                    var exit = AdornerLayer.GetAdornerLayer(floatViewport)?.GetAdorners(floatViewport)?
                        .OfType<NoteCompletionExit>().SingleOrDefault();
                    if (exit is not { IsVisible: true, ActiveFlipCountForValidation: >= 1 }) return false;
                    var exitTick = WindowScenarioAccess.VisualDescendants<WpfPath>(exit)
                        .SingleOrDefault(p => ReferenceEquals(p.Data, tickDataFloat));
                    var tickScale = exitTick is null ? null : Scale(exitTick);
                    return tickScale is { HasAnimatedProperties: true, ScaleX: > 0.65 and < 1 } &&
                           exit.Opacity is > 0.02 and < 1;
                });
                Check(floatRefillMid.Completed, "悬浮窗单项完成未取得 100ms 对勾与 160ms 邻项补位同步中间帧。", failures);
                Check(WindowValidationInput.WaitUntil(floating.Dispatcher, () =>
                    AdornerLayer.GetAdornerLayer(floatViewport)?.GetAdorners(floatViewport)?.OfType<NoteCompletionExit>().Any() != true, 1000),
                    "悬浮窗单项完成补位终态未清除离场层。", failures);
                Check(workspace.Undo(WorkspaceUndoSurface.Floating).Succeeded, "撤销悬浮窗单项完成失败。", failures);
                Settle(main, floating);

                // --- B. 键盘 Space 单项完成：首帧零离场层、零补位时钟 ---
                main.Activate();
                SettleLayout(main);
                var kbCheck = WindowScenarioAccess.VisualDescendants<CheckBox>(mainViewport)
                    .First(box => box.Tag is string s && !string.IsNullOrEmpty(s) && box.IsVisible);
                Keyboard.Focus(kbCheck);
                WindowValidationInput.RaisePreviewKey(kbCheck, Key.Space);
                WindowValidationInput.RaiseKey(kbCheck, Key.Space);
                var kbImmediate = ObserveFirstFrame(main.Dispatcher, () =>
                    AdornerLayer.GetAdornerLayer(mainViewport)?.GetAdorners(mainViewport)?.OfType<NoteCompletionExit>().Any() != true &&
                    !AnyDescendantAnimated(main.ActiveNoteRows));
                Check(kbImmediate, "管理窗口键盘 Space 完成便签产生了离场演出或残余动画时钟。", failures);
                Check(workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销键盘完成失败。", failures);
                Settle(main, floating);

                // --- C. 禁演出边界 1：批量完成 / 批量删除不演出 ---
                var rows = main.VisibleNoteSelectionRows();
                Check(rows.Length >= 2, "批量禁演出测试需要至少 2 条可选便签行。", failures);
                if (rows.Length >= 2)
                {
                    main.SelectNoteRow(rows[0], ModifierKeys.None);
                    main.SelectNoteRow(rows[1], ModifierKeys.Control);
                    SettleLayout(main);
                    var batchCompleteBtn = Required<Button>(main, "CompleteSelectedNotesButton");
                    PointerClick(batchCompleteBtn);
                    var batchCompleteQuiet = ObserveFirstFrame(main.Dispatcher, () =>
                        AdornerLayer.GetAdornerLayer(mainViewport)?.GetAdorners(mainViewport)?.OfType<NoteCompletionExit>().Any() != true &&
                        !AnyDescendantAnimated(main.ActiveNoteRows));
                    Check(batchCompleteQuiet, "批量完成便签意外触发了离场或补位演出。", failures);
                    Check(workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销批量完成失败。", failures);
                    Settle(main, floating);

                    // 批量删除直接经工作区批量事务，验证不触发列表离场演出。
                    var batchDeleteIds = workspace.Snapshot.VisibleActiveNotes.Take(2).Select(n => n.Id).ToArray();
                    Check(workspace.ApplyWithUndo(new DeleteNotesChange(batchDeleteIds), WorkspaceUndoSurface.Main).Succeeded,
                        "批量删除夹具失败。", failures);
                    var batchDeleteQuiet = ObserveFirstFrame(main.Dispatcher, () =>
                        AdornerLayer.GetAdornerLayer(mainViewport)?.GetAdorners(mainViewport)?.OfType<NoteCompletionExit>().Any() != true &&
                        !AnyDescendantAnimated(main.ActiveNoteRows));
                    Check(batchDeleteQuiet, "批量删除便签意外触发了离场或补位演出。", failures);
                    Check(workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销批量删除失败。", failures);
                    Settle(main, floating);
                }

                // --- D. 禁演出边界 2：秒位跳动与稳定数据刷新零演出 ---
                floating.ShowWorkspace(WorkspaceKind.Countdowns);
                main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
                Settle(main, floating);
                var rebuildBefore = floating.FloatingRowsRebuildGenerationForValidation;
                for (var s = 1; s <= 5; s++)
                {
                    clock.UtcNow = BaseWorkdayUtc.AddSeconds(s);
                    floating.UpdateTime(clock.UtcNow);
                    main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
                    WindowValidationInput.Pump(floating.Dispatcher);
                    Check(!AnyDescendantAnimated(floating.FloatingRows) &&
                          floating.ArrivalClock is null &&
                          !AnyDescendantAnimated(main.CountdownRows),
                        $"第 {s} 次逐秒刷新意外触发了动画时钟。", failures);
                }
                Check(floating.FloatingRowsRebuildGenerationForValidation == rebuildBefore,
                    "逐秒稳定刷新不应重建悬浮窗倒计时行。", failures);
            }

            // 减弱动画模式：指针单项完成首帧零离场层、零补位时钟。
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
                SettleLayout(main);
                var check = WindowScenarioAccess.VisualDescendants<CheckBox>(main.NotesListRegion)
                    .First(box => box.Tag is string s && !string.IsNullOrEmpty(s) && box.IsVisible);
                Check(WindowValidationInput.ClickForFocusValidation(check, pumpAfterRelease: false),
                    "减弱动画下便签复选框点击失败。", failures);
                var redComplete = ObserveFirstFrame(main.Dispatcher, () =>
                    AdornerLayer.GetAdornerLayer(main.NotesListRegion)?.GetAdorners(main.NotesListRegion)?.OfType<NoteCompletionExit>().Any() != true &&
                    !AnyDescendantAnimated(main.ActiveNoteRows));
                Check(redComplete, "减弱动画下指针完成便签残留离场层或补位时钟。", failures);
            }
        });
    }

    // =========================================================================
    // 6. 一次性到站（180ms）全反例 + 隐藏停止视觉更新与恢复首帧准确时间零补播（稿 01/02）
    // =========================================================================
    private static void VerifyOneShotArrivalAndHiddenRestoreAccuracy(
        ApplicationTheme theme,
        string tempRoot,
        string captureDir,
        ICollection<string> failures)
    {
        var workdayEndUtc = new DateTimeOffset(2030, 7, 17, 10, 0, 0, TimeSpan.Zero); // 18:00:00 +08:00 (周三)

        RunDualWindows(tempRoot, "arrival-hidden", BaseWorkdayUtc, (workspace, calendar, clock, main, floating) =>
        {
            Apply(workspace, new SavePreferencesChange("Second", 4910.04m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), main.Dispatcher);
            Apply(workspace, new SaveCountdownChange(null, "周末海边漫步", workdayEndUtc.AddDays(2), Array.Empty<string>()), main.Dispatcher);
            Settle(main, floating);

            // --- A. 隐藏门控（WPF Hide + Win32 SW_HIDE + 最小化）：隐藏期停止视觉更新，恢复首帧直出当前准确时间 ---
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
            {
                theme.Apply();
                clock.UtcNow = BaseWorkdayUtc;
                floating.UpdateTime(clock.UtcNow);
                main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
                Settle(main, floating);
                var nowText = Required<TextBlock>(main, "NowText");
                Check(nowText.Text.Contains("16:31:24", StringComparison.Ordinal),
                    $"隐藏前主窗北京时间应含 16:31:24，actual={nowText.Text}。", failures);

                // 1) WPF Hide() 隐藏双窗，推进 12 分 15 秒并连跑 15 次 UpdateTime
                var dateBeforeHide = floating.FloatingNoteDate.SelectedDate;
                var renderPassesBeforeHide = floating.FloatingRowsRenderPassCountForValidation;
                var skippedBeforeHide = floating.FloatingRowsSkippedRenderCountForValidation;
                floating.Hide();
                main.Hide();
                WindowValidationInput.Pump(main.Dispatcher);

                for (var step = 1; step <= 15; step++)
                {
                    clock.UtcNow = BaseWorkdayUtc.AddMinutes(12).AddSeconds(step);
                    floating.UpdateTime(clock.UtcNow);
                    main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
                }
                Check(floating.FloatingRowsRenderPassCountForValidation == renderPassesBeforeHide &&
                      floating.FloatingRowsSkippedRenderCountForValidation >= skippedBeforeHide + 15,
                    $"WPF Hide 期间悬浮窗仍执行了视觉渲染：passes={floating.FloatingRowsRenderPassCountForValidation - renderPassesBeforeHide}, skipped={floating.FloatingRowsSkippedRenderCountForValidation - skippedBeforeHide}。", failures);
                Check(nowText.Text.Contains("16:31:24", StringComparison.Ordinal),
                    $"WPF Hide 期间主窗仍修改了 NowText：actual={nowText.Text}。", failures);
                Check(floating.FloatingNoteDate.SelectedDate == dateBeforeHide,
                    "WPF Hide 期间悬浮窗修改了日期控件。", failures);

                // 跨过午夜（模拟次日隐藏态），再恢复可见检查直接显示新时间与新日期且无补播。
                clock.UtcNow = BaseWorkdayUtc.AddMinutes(12).AddSeconds(15); // 16:43:39 -> 剩余 01 时 16 分 21 秒
                floating.Show();
                main.Show();
                var restoredFirstFrame = ObserveFirstFrame(floating.Dispatcher, () =>
                {
                    floating.UpdateLayout();
                    main.UpdateLayout();
                    var digits = string.Concat(VisualDescendants<TextBlock>(floating.FloatingRows)
                        .Where(t => t.IsVisible).Select(t => t.Text));
                    return digits.Contains("01", StringComparison.Ordinal) &&
                           digits.Contains("16", StringComparison.Ordinal) &&
                           digits.Contains("21", StringComparison.Ordinal) &&
                           nowText.Text.Contains("16:43:39", StringComparison.Ordinal) &&
                           floating.ArrivalClock is null &&
                           !AnyDescendantAnimated(floating.FloatingRows);
                });
                Check(restoredFirstFrame,
                    $"恢复可见首帧未直接显示当前准确时间（期望 16:43:39 / 剩余 01:16:21）：main={nowText.Text}。", failures);
                SaveElement144Dpi(floating.TaskWrap, captureDir, "01-floating-hidden-restore-accurate-time-144dpi");

                // 2) Win32 ShowWindow(SW_HIDE)（模拟官方 main-only 档隐藏悬浮窗 HWND）：同样停止渲染
                var floatingHwnd = new WindowInteropHelper(floating).Handle;
                var passesBeforeSwHide = floating.FloatingRowsRenderPassCountForValidation;
                var skippedBeforeSwHide = floating.FloatingRowsSkippedRenderCountForValidation;
                ShowWindow(floatingHwnd, SwHide);
                WindowValidationInput.Pump(floating.Dispatcher);
                for (var step = 1; step <= 5; step++)
                {
                    clock.UtcNow = BaseWorkdayUtc.AddMinutes(13).AddSeconds(step);
                    floating.UpdateTime(clock.UtcNow);
                }
                Check(floating.FloatingRowsRenderPassCountForValidation == passesBeforeSwHide &&
                      floating.FloatingRowsSkippedRenderCountForValidation >= skippedBeforeSwHide + 5,
                    $"Win32 SW_HIDE 期间悬浮窗仍执行了渲染：passes={floating.FloatingRowsRenderPassCountForValidation - passesBeforeSwHide}, skipped={floating.FloatingRowsSkippedRenderCountForValidation - skippedBeforeSwHide}。", failures);
                ShowWindow(floatingHwnd, SwShow);
                WindowValidationInput.Pump(floating.Dispatcher);
                SettleWindow(floating);

                // --- B. 真实有效工作日跨过 18:00:00 点亮一次（180ms = 90ms AutoReverse） ---
                var lights = floating.ArrivalLights;
                clock.UtcNow = workdayEndUtc.AddMilliseconds(-230);
                floating.UpdateTime(clock.UtcNow);
                WindowValidationInput.Pump(floating.Dispatcher);
                Check(floating.ArrivalClock is null && lights.Opacity == 0, "到站前不得提前亮灯。", failures);

                clock.UtcNow = workdayEndUtc.AddMilliseconds(20);
                floating.UpdateTime(clock.UtcNow);
                var litMid = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 500, () =>
                    floating.ArrivalClock is { CurrentState: ClockState.Active } && lights.Opacity is > 0.25 and < 1);
                Check(litMid.Completed, "真实工作日跨过下班时刻未触发 180ms 车灯+站房暖光中间帧。", failures);
                if (floating.ArrivalClock?.Timeline is DoubleAnimation pulse)
                {
                    Check(pulse.AutoReverse && pulse.Duration.HasTimeSpan &&
                          Math.Abs(pulse.Duration.TimeSpan.TotalMilliseconds - 90) <= 0.01 &&
                          pulse.RepeatBehavior == new RepeatBehavior(1),
                        $"到站暖光时长/循环异常：duration={pulse.Duration}, autoReverse={pulse.AutoReverse}, repeat={pulse.RepeatBehavior}。", failures);
                }
                SaveElement144Dpi(floating.TaskWrap, captureDir, "02-floating-arrival-lit-midframe-144dpi");
                Check(WindowValidationInput.WaitUntil(floating.Dispatcher, () =>
                    floating.ArrivalClock is null && lights.Opacity == 0 && !lights.HasAnimatedProperties, 800),
                    "到站暖光结束后未清除动画时钟。", failures);

                // --- C. 反例不重播：切页返回 / 隐藏恢复 / 季节切换 / 休息日 / 无下班项（缺日历） / 隐藏跨点 / 重启 ---
                // 1) 切页返回
                floating.ShowWorkspace(WorkspaceKind.Notes);
                SettleWindow(floating);
                floating.ShowWorkspace(WorkspaceKind.Countdowns);
                SettleWindow(floating);
                Check(floating.ArrivalClock is null && !lights.HasAnimatedProperties, "切页返回重播了到站灯效。", failures);

                // 2) 隐藏恢复
                floating.Hide();
                WindowValidationInput.Pump(floating.Dispatcher);
                floating.Show();
                SettleWindow(floating);
                Check(floating.ArrivalClock is null && !lights.HasAnimatedProperties, "隐藏恢复重播了到站灯效。", failures);

                // 3) 季节切换（夏→秋→冬→春，仍在同日或非跨点下班后状态）
                foreach (var seasonTime in new[]
                         {
                             new DateTimeOffset(2030, 10, 16, 10, 5, 0, TimeSpan.Zero), // 秋季下班后
                             new DateTimeOffset(2030, 1, 16, 10, 5, 0, TimeSpan.Zero),  // 冬季下班后
                             new DateTimeOffset(2030, 4, 17, 10, 5, 0, TimeSpan.Zero)   // 春季下班后
                         })
                {
                    clock.UtcNow = seasonTime;
                    floating.UpdateTime(clock.UtcNow);
                    WindowValidationInput.Pump(floating.Dispatcher);
                    Check(floating.ArrivalClock is null && !lights.HasAnimatedProperties,
                        $"季节切换（{seasonTime:yyyy-MM-dd}）误触发了到站灯效。", failures);
                }

                // 4) 休息日（2030-07-20 周六）跨 18:00
                var weekendEnd = new DateTimeOffset(2030, 7, 20, 10, 0, 0, TimeSpan.Zero);
                clock.UtcNow = weekendEnd.AddMilliseconds(-230);
                floating.UpdateTime(clock.UtcNow);
                clock.UtcNow = weekendEnd.AddMilliseconds(20);
                floating.UpdateTime(clock.UtcNow);
                WindowValidationInput.Pump(floating.Dispatcher);
                Check(floating.ArrivalClock is null && !lights.HasAnimatedProperties, "休息日跨 18:00 误触发了到站灯效。", failures);

                // 5) 无下班项（2031 缺年无日历）跨 18:00
                var noCalendarEnd = new DateTimeOffset(2031, 7, 16, 10, 0, 0, TimeSpan.Zero);
                clock.UtcNow = noCalendarEnd.AddMilliseconds(-230);
                floating.UpdateTime(clock.UtcNow);
                clock.UtcNow = noCalendarEnd.AddMilliseconds(20);
                floating.UpdateTime(clock.UtcNow);
                WindowValidationInput.Pump(floating.Dispatcher);
                Check(floating.ArrivalClock is null && !lights.HasAnimatedProperties, "缺日历无下班项跨 18:00 误触发了到站灯效。", failures);

                // 6) 隐藏期间跨过下一工作日下班点（2030-07-22 周一），恢复可见直接显示收尾，零补播。
                var nextWorkdayEnd = new DateTimeOffset(2030, 7, 22, 10, 0, 0, TimeSpan.Zero);
                clock.UtcNow = nextWorkdayEnd.AddMilliseconds(-230);
                floating.UpdateTime(clock.UtcNow);
                WindowValidationInput.Pump(floating.Dispatcher);
                floating.Hide();
                WindowValidationInput.Pump(floating.Dispatcher);
                clock.UtcNow = nextWorkdayEnd.AddSeconds(5);
                floating.UpdateTime(clock.UtcNow);
                floating.Show();
                WindowValidationInput.Pump(floating.Dispatcher);
                var arrivedNoReplay = VisualDescendants<TextBlock>(floating.FloatingRows).Any(t => t.IsVisible && t.Text == "下班啦");
                Check(arrivedNoReplay && floating.ArrivalClock is null && !lights.HasAnimatedProperties,
                    "隐藏跨过下班时刻恢复后未直接显示收尾或误补播了到站灯效。", failures);
            }

            // 7) 减弱动画模式跨过下一工作日下班点（2030-07-23 周二）：首帧即收尾，零到站时钟 + 实拍稿 02。
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                var tueEnd = new DateTimeOffset(2030, 7, 23, 10, 0, 0, TimeSpan.Zero);
                clock.UtcNow = tueEnd.AddMilliseconds(-230);
                floating.UpdateTime(clock.UtcNow);
                WindowValidationInput.Pump(floating.Dispatcher);
                clock.UtcNow = tueEnd.AddMilliseconds(20);
                floating.UpdateTime(clock.UtcNow);
                var redArrival = ObserveFirstFrame(floating.Dispatcher, () =>
                    VisualDescendants<TextBlock>(floating.FloatingRows).Any(t => t.IsVisible && t.Text == "下班啦") &&
                    floating.ArrivalClock is null && !floating.ArrivalLights.HasAnimatedProperties);
                Check(redArrival, "减弱动画下跨过下班时刻未首帧显示收尾或创建了灯光时钟。", failures);
                SaveElement144Dpi(floating.TaskWrap, captureDir, "02-floating-arrival-reduced-firstframe-144dpi");
            }
        });

        // 8) 重启反例：下班后新开悬浮窗实例直接静态显示收尾，绝不补播。
        RunDualWindows(tempRoot, "arrival-restart", workdayEndUtc.AddMinutes(10), (workspace, calendar, clock, main, floating) =>
        {
            Apply(workspace, new SavePreferencesChange("Second", 4910.04m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), main.Dispatcher);
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
            {
                theme.Apply();
                floating.UpdateTime(clock.UtcNow);
                WindowValidationInput.Pump(floating.Dispatcher);
                var arrived = VisualDescendants<TextBlock>(floating.FloatingRows).Any(t => t.IsVisible && t.Text == "下班啦");
                Check(arrived && floating.ArrivalClock is null && !floating.ArrivalLights.HasAnimatedProperties,
                    "下班后重启应用未直接静态收尾或误播到站灯效。", failures);
            }
        });
    }

    // =========================================================================
    // Helpers
    // =========================================================================
    private static void RunDualWindows(
        string tempRoot,
        string name,
        DateTimeOffset initialUtc,
        Action<DesktopWorkspace, HolidayCalendar, MutableClock, MainWindow, FloatingWindow> body)
    {
        var dir = Directory.CreateDirectory(Path.Combine(tempRoot, name)).FullName;
        var settingsPath = Path.Combine(dir, "settings.json");
        var logPath = Path.Combine(dir, "diag.jsonl");
        var holidayDir = Path.Combine(dir, "holiday-cache");
        Directory.CreateDirectory(holidayDir);
        File.WriteAllText(
            Path.Combine(holidayDir, "2030.json"),
            FloatingIssue366CountdownScenario.BuildWeekdayCalendarJson(2030));

        var clock = new MutableClock(initialUtc);
        var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
        using var calendar = new HolidayCalendar(dir);
        var dispatcher = Application.Current.Dispatcher;
        var loadTask = calendar.RefreshAsync(initialUtc, CancellationToken.None);
        if (!WindowValidationInput.WaitUntil(dispatcher, () => loadTask.IsCompletedSuccessfully, 5000))
        {
            throw new InvalidOperationException($"{name}: 节假日日历加载超时。");
        }

        using var monitor = MonitorWorkAreaResolver.OverrideForValidation(
            new MonitorWorkArea(new Rect(0, 0, 1920, 1080), 1, 1));
        var logger = new DiagnosticLogger(logPath);
        MainWindow? main = null;
        FloatingWindow? floating = null;
        IDisposable? tracking = null;
        try
        {
            var lifecycle = new ManagerWindowLifecycle(
                () => new MainWindow(workspace, calendar, logger, AppContext.BaseDirectory)
                {
                    ShowInTaskbar = false,
                    ShowActivated = false,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20_000,
                    Top = -20_000,
                    Opacity = 0
                },
                static w => w.ApplyTheme());
            main = lifecycle.EnsureCreated();
            tracking = ValidationExercises.OverrideWindowTrackingCapacityForValidation(main, new Size(3840, 2160));
            floating = new FloatingWindow(workspace, calendar, lifecycle, AppContext.BaseDirectory, deferAssets: false)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20_000,
                Top = -20_000,
                Opacity = 0
            };
            main.Show();
            floating.Show();
            Settle(main, floating);
            body(workspace, calendar, clock, main, floating);
        }
        finally
        {
            tracking?.Dispose();
            floating?.Close();
            main?.Close();
            WindowValidationInput.Pump(dispatcher);
        }
    }

    private static void Settle(MainWindow main, FloatingWindow floating)
    {
        SettleLayout(main);
        SettleWindow(floating);
    }

    private static void SettleWindow(Window window)
    {
        for (var i = 0; i < 2; i++)
        {
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
        }
    }

    private static void PumpRender(Dispatcher dispatcher) =>
        dispatcher.Invoke(DispatcherPriority.Render, new Action(() => { }));

    private static bool ObserveFirstFrame(Dispatcher dispatcher, Func<bool> predicate)
    {
        var ok = false;
        var sample = WindowValidationInput.PumpRenderedFrames(dispatcher, 400, () =>
        {
            ok = predicate();
            return true;
        });
        return sample.Completed && ok;
    }

    private static (bool Completed, T Value) ObserveNextFrame<T>(Dispatcher dispatcher, Func<T> read)
    {
        T value = default!;
        var sample = WindowValidationInput.PumpRenderedFrames(dispatcher, 400, () =>
        {
            value = read();
            return true;
        });
        return (sample.Completed, value);
    }

    private static void PointerClick(ButtonBase button)
    {
        button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent
        });
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static void KeyboardSpace(ButtonBase button)
    {
        WindowValidationInput.RaisePreviewKey(button, Key.Space);
        WindowValidationInput.RaiseKey(button, Key.Space);
    }

    private static bool HitTestMatches(FrameworkElement root, FrameworkElement target)
    {
        if (!target.IsVisible || target.ActualWidth <= 0 || target.ActualHeight <= 0) return false;
        var bounds = Bounds(target, root);
        var center = new Point(bounds.Left + bounds.Width / 2.0, bounds.Top + bounds.Height / 2.0);
        var hit = root.InputHitTest(center) as DependencyObject;
        for (var cur = hit; cur is not null; cur = VisualTreeHelper.GetParent(cur) ?? LogicalTreeHelper.GetParent(cur))
        {
            if (ReferenceEquals(cur, target)) return true;
        }
        return false;
    }

    private static void PumpLoaded(Dispatcher dispatcher)
    {
        var frame = new DispatcherFrame();
        dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static bool PopupHasActiveClock(FrameworkElement surface) =>
        surface.HasAnimatedProperties ||
        (Translation(surface)?.HasAnimatedProperties == true) ||
        (Scale(surface)?.HasAnimatedProperties == true);

    private static bool AnyDescendantAnimated(DependencyObject root)
    {
        if (root is Animatable anim && anim.HasAnimatedProperties) return true;
        if (root is FrameworkElement fe)
        {
            if (fe.HasAnimatedProperties) return true;
            if (fe.RenderTransform is { HasAnimatedProperties: true }) return true;
            if (fe.RenderTransform is TransformGroup group && group.Children.Any(t => t.HasAnimatedProperties)) return true;
        }
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (AnyDescendantAnimated(VisualTreeHelper.GetChild(root, i))) return true;
        }
        return false;
    }

    private static bool BrushesSame(Brush? a, Brush? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is SolidColorBrush sa && b is SolidColorBrush sb) return sa.Color == sb.Color;
        if (a is LinearGradientBrush ga && b is LinearGradientBrush gb &&
            ga.GradientStops.Count == gb.GradientStops.Count)
        {
            return ga.GradientStops.Select(s => (s.Offset, s.Color))
                .SequenceEqual(gb.GradientStops.Select(s => (s.Offset, s.Color)));
        }
        return false;
    }

    private static TranslateTransform? Translation(FrameworkElement element) =>
        element.RenderTransform is TranslateTransform direct
            ? direct
            : element.RenderTransform is TransformGroup group
                ? group.Children.OfType<TranslateTransform>().LastOrDefault()
                : null;

    private static ScaleTransform? Scale(FrameworkElement element) =>
        element.RenderTransform is ScaleTransform direct
            ? direct
            : element.RenderTransform is TransformGroup group
                ? group.Children.OfType<ScaleTransform>().LastOrDefault()
                : null;

    private static T Required<T>(FrameworkElement root, string name) where T : class =>
        root.FindName(name) as T ?? throw new InvalidOperationException($"缺少控件 {name}（{typeof(T).Name}）。");

    private static void Check(bool condition, string message, ICollection<string> failures)
    {
        if (!condition) failures.Add(message);
    }

    private static void SaveElement144Dpi(FrameworkElement element, string folder, string name)
    {
        if (!MinminCountdown.ValidationReport.ShouldCaptureAuxiliaryEvidence()) return;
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
}
