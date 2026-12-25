using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;
using WpfPath = System.Windows.Shapes.Path;

namespace MinminCountdown.WindowVerification;

// #404：删除确认、单项列表完成动效与跨窗唯一最近一次撤销全链路验证
// （PRD #377 · 故事 13、14、17、31 · 稿 12、15、27、33）。
internal static class CrossWindowDeleteCompleteAndUndoScenario
{
    private const double CaptureDpi = 144.0;
    private const uint WmMouseMove = 0x0200;
    private const uint WmLButtonDown = 0x0201;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmMouseLeave = 0x02A3;
    private static readonly IntPtr MkLButton = new(0x0001);
    private static readonly DateTimeOffset BaseUtc = new(2026, 7, 17, 8, 30, 0, TimeSpan.Zero); // 2026-07-17 16:30:00 +08:00

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SetCapture(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetCapture();

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern bool GetKeyboardState(byte[] lpKeyState);

    [DllImport("user32.dll")]
    private static extern bool SetKeyboardState(byte[] lpKeyState);

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme, string? assetRoot = null)
    {
        var path = Path.Combine(Path.GetTempPath(), $"cross-undo-404-{Guid.NewGuid():N}.settings.json");
        var output = Directory.CreateDirectory(Path.Combine(
            "logs",
            "ui-captures",
            $"{DateTime.UtcNow:yyyyMMddTHHmmssfffffffZ}-cross-window-undo-404"));
        var effectiveAssetRoot = assetRoot ?? AppContext.BaseDirectory;
        MainWindow? main = null;
        FloatingWindow? floating = null;
        ReminderDeliveryCoordinator? coordinator = null;
        IDisposable? animationsEnabled = null;
        StreamWriter? report = null;
        try
        {
            report = File.CreateText(Path.Combine(output.FullName, "measurements.txt"));
            animationsEnabled = ApplicationTheme.OverrideAnimationPreferenceForValidation(true);
            theme.Apply();

            var clock = new MutableClock(BaseUtc);
            var files = new RecordingFaultFileOperations(path);
            var store = new SettingsStore(fileOperations: files, clock: clock);
            var workspace = DesktopWorkspace.Load(path, store);
            using var calendar = new HolidayCalendar(effectiveAssetRoot);
            using var monitor = MonitorWorkAreaResolver.OverrideForValidation(
                new MonitorWorkArea(new Rect(0, 0, 1920, 1032), 1, 1));

            var failures = new List<string>();
            void Check(bool condition, string message)
            {
                if (!condition)
                {
                    failures.Add(message);
                }
            }

            // 1. 构建夹具：标签、同刻倒计时×2 + 带提醒倒计时×1、同日便签×3 + 带提醒未来日便签×1 + 无日期便签×1 + 已完成便签×1
            var tagWork = CreateTag(workspace, "工作", "#E0DAF1");
            var tagLife = CreateTag(workspace, "生活", "#FEF5DC");
            var tagTrip = CreateTag(workspace, "旅行", "#F9DFDB");

            var sameTargetUtc = BaseUtc.AddDays(5);
            var cdRule = new AbsoluteOnceReminderRule("c404-cd-rule", BaseUtc.AddHours(2));
            Check(workspace.Apply(new SaveCountdownChange(null, "海滨插画展闭幕", sameTargetUtc, [tagTrip.Id], [cdRule])).Succeeded, "seed cd1");
            Check(workspace.Apply(new SaveCountdownChange(null, "秋日海风明信片截止", sameTargetUtc, [tagWork.Id])).Succeeded, "seed cd2");
            Check(workspace.Apply(new SaveCountdownChange(null, "年度体检预约", BaseUtc.AddDays(12), [tagLife.Id])).Succeeded, "seed cd3");

            var repeatRule = new FixedIntervalReminderRule("c404-repeat", BaseUtc.AddMinutes(5), new ReminderInterval(15));
            var calendarRule = new CalendarReminderRule(
                "c404-cal",
                CalendarFrequency.Daily,
                1,
                new DateOnly(2026, 7, 17),
                new TimeOnly(16, 40),
                new DailyCalendarSelector());
            var futureOnceRule = new AbsoluteOnceReminderRule("c404-once", BaseUtc.AddHours(4));
            var raceRule = new FixedIntervalReminderRule("c404-race", BaseUtc.AddMinutes(5), new ReminderInterval(20));

            var seedNotes = new (string Text, DateTime? Date, bool Completed, string[] Tags, ReminderRule[] Rules)[]
            {
                ("同日甲：整理布展工具与胶片清单", new DateTime(2026, 7, 17), false, [tagWork.Id, tagTrip.Id], [repeatRule, calendarRule, futureOnceRule]),
                ("同日乙：核对海边小屋导览页码", new DateTime(2026, 7, 17), false, [tagWork.Id], [raceRule]),
                ("同日丙：给志愿者准备矿泉水与纸巾", new DateTime(2026, 7, 17), false, [tagLife.Id], Array.Empty<ReminderRule>()),
                ("未来日：领取冲洗好的海湾照片", new DateTime(2026, 7, 19), false, [tagTrip.Id], Array.Empty<ReminderRule>()),
                ("无日期：把海浪采样剪成开场白", null, false, [tagLife.Id], Array.Empty<ReminderRule>()),
                ("已完成：寄出夏日展览邀请函", new DateTime(2026, 7, 17), true, [tagTrip.Id], Array.Empty<ReminderRule>())
            };
            foreach (var item in seedNotes)
            {
                var seeded = workspace.Apply(new SaveNoteChange(null, item.Text, item.Date, item.Completed, item.Tags, item.Rules));
                Check(seeded.Succeeded, $"初始化便签失败：{item.Text}/{seeded.Error}");
            }

            string NoteId(string prefix) =>
                workspace.Snapshot.Settings.Notes.Single(n => n.Text.StartsWith(prefix, StringComparison.Ordinal)).Id;
            string CountdownId(string name) =>
                workspace.Snapshot.Settings.Countdowns.Single(c => c.Name == name).Id;

            var cd1Id = CountdownId("海滨插画展闭幕");
            var cd2Id = CountdownId("秋日海风明信片截止");
            var idTodayA = NoteId("同日甲");
            var idTodayB = NoteId("同日乙");
            var idTodayC = NoteId("同日丙");
            var idFuture = NoteId("未来日");
            var idUndated = NoteId("无日期");

            var logger = new DiagnosticLogger(path + ".jsonl");
            var paletteBefore = CountPaletteChangedSubscribers();
            coordinator = new ReminderDeliveryCoordinator(
                workspace,
                () => new ReminderCenterWindow(logger: logger)
                {
                    ShowInTaskbar = false,
                    ShowActivated = false,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20_000,
                    Top = -20_000,
                    Opacity = 0
                },
                logError: logger.Error);
            main = CreateMainWindow(workspace, calendar, logger, effectiveAssetRoot);
            floating = CreateFloatingWindow(workspace, calendar, effectiveAssetRoot);
            using var tracking = ValidationExercises.OverrideWindowTrackingCapacityForValidation(main, new Size(3840, 2160));
            main.Width = 864;
            main.Height = 1000;
            main.Show();
            floating.Show();
            main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            floating.ShowWorkspace(WorkspaceKind.Notes);
            main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
            floating.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
            SettleLayout(main);
            SettleWindow(floating);

            var mainRoot = (FrameworkElement)main.Content;
            var floatingRoot = floating.TaskWrap;
            T MainCtrl<T>(string name) where T : FrameworkElement => (T)main.FindName(name);
            var activeNoteRows = MainCtrl<StackPanel>("ActiveNoteRows");
            var completedSegment = MainCtrl<ToggleButton>("CompletedNotesSegment");
            var activeSegment = MainCtrl<ToggleButton>("ActiveNotesSegment");
            var completeSelectedBtn = MainCtrl<Button>("CompleteSelectedNotesButton");
            var deleteSelectedBtn = MainCtrl<Button>("DeleteSelectedNotesButton");
            var mainStatusText = MainCtrl<TextBlock>("StatusText");
            var mainUndoBtn = MainCtrl<Button>("MainStatusUndoButton");
            var mainNoteText = MainCtrl<TextBox>("NoteText");
            var mainNoteSearch = MainCtrl<TextBox>("NoteSearch");
            var mainCountdownName = MainCtrl<TextBox>("CountdownName");
            var mainCountdownRows = MainCtrl<StackPanel>("CountdownRows");
            var floatingUndoBtn = floating.FloatingDeleteUndoButton;
            var floatingUndoLine = floating.FloatingDeleteUndoLine;
            var floatingUndoText = floating.FloatingDeleteUndoText;

            // =========================================================================
            // AC1-A：删除确认（稿 33 悬浮窗便签菜单 + 稿 27 确认框 + 管理窗倒计时/便签列表）
            //        默认聚焦取消、写明对象与 10 秒内可撤销、Esc 与取消无副作用并返焦
            // =========================================================================
            floating.Activate();
            SettleWindow(floating);
            var floatingTriggerFuture = FindFloatingOverflowTrigger(floating, idFuture);
            Keyboard.Focus(floatingTriggerFuture);
            SettleWindow(floating);
            WindowValidationInput.RaiseKey(floatingTriggerFuture, Key.Enter);
            SettleWindow(floating);

            var overflowMenu = floating.FindActiveNoteOverflowMenu();
            Check(overflowMenu is { IsOpen: true }, "AC1: 悬浮窗便签「…」菜单未打开");
            if (overflowMenu is { IsOpen: true })
            {
                var menuItems = overflowMenu.Items.OfType<MenuItem>().ToArray();
                Check(menuItems.Length == 2 &&
                      Equals(menuItems[0].Header, "编辑") &&
                      Equals(menuItems[1].Header, "删除"),
                    $"AC1/稿33: 悬浮窗便签菜单必须只留「编辑」与「删除」（actual={menuItems.Length}）");
                // 144 DPI 实拍 #1：稿 33 悬浮窗便签溢出菜单
                CaptureElementAtDpi(overflowMenu, output.FullName, "01-plate33-floating-note-menu-144dpi", CaptureDpi);

                // 从菜单点删除 -> 弹稿 27 确认框 -> 拍 144 DPI 实拍 #2 -> 按 Esc 退出并校验返焦与 0 写盘
                var writesBeforeEsc = files.CommitCount;
                string? dialogTitle = null;
                string? dialogBody = null;
                bool cancelDefaultAndFocused = false;
                ObserveConfirmationDialog(floating, dialog =>
                {
                    SettleWindow(dialog);
                    dialogTitle = dialog.Title;
                    dialogBody = dialog.BodyText.Text;
                    cancelDefaultAndFocused = dialog.CancelButton.IsDefault &&
                                              dialog.CancelButton.IsCancel &&
                                              !dialog.ConfirmButton.IsDefault &&
                                              dialog.CancelButton.IsKeyboardFocused;
                    CaptureWindowAtDpi(dialog, output.FullName, "02-plate27-delete-note-confirm-144dpi", CaptureDpi);
                    PressKeyOnDialog(dialog, dialog.CancelButton, Key.Escape);
                }, () =>
                {
                    using (WindowValidationInput.AcquireContextMenuInputForValidation(overflowMenu))
                    {
                        menuItems[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, menuItems[1]));
                    }
                });
                SettleWindow(floating);
                Check(dialogTitle == "删除便签" &&
                      dialogBody is not null &&
                      dialogBody.Contains("「未来日：领取冲洗好的海湾照片」", StringComparison.Ordinal) &&
                      dialogBody.Contains("10 秒内可撤销", StringComparison.Ordinal) &&
                      cancelDefaultAndFocused &&
                      files.CommitCount == writesBeforeEsc &&
                      workspace.Snapshot.Settings.Notes.Any(n => n.Id == idFuture) &&
                      workspace.UndoOffer is null &&
                      ReferenceEquals(Keyboard.FocusedElement, floatingTriggerFuture),
                    $"AC1/稿27: 悬浮窗菜单删除确认框须写明对象与10秒可撤销、默认聚焦取消，Esc退出0写入且返焦原触发器（title={dialogTitle}, safeFocus={cancelDefaultAndFocused}, focus={Keyboard.FocusedElement?.GetType().Name}）");
            }

            // 管理窗便签列表删除确认：取消按钮安全退出并返焦
            main.Activate();
            main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            SettleLayout(main);
            var mainNoteDelBtn = FindMainDeleteButton(activeNoteRows, idFuture);
            Keyboard.Focus(mainNoteDelBtn);
            SettleLayout(main);
            var writesBeforeMainNoteCancel = files.CommitCount;
            bool mainNoteConfirmValid = false;
            ObserveConfirmationDialog(main, dialog =>
            {
                SettleWindow(dialog);
                mainNoteConfirmValid = dialog.Title == "删除便签" &&
                                       dialog.BodyText.Text.Contains("「未来日：领取冲洗好的海湾照片」", StringComparison.Ordinal) &&
                                       dialog.BodyText.Text.Contains("10 秒内可撤销", StringComparison.Ordinal) &&
                                       dialog.CancelButton.IsDefault && dialog.CancelButton.IsCancel &&
                                       !dialog.ConfirmButton.IsDefault && dialog.CancelButton.IsKeyboardFocused;
                WindowValidationInput.InvokeButton(dialog.CancelButton);
            }, () => WindowValidationInput.InvokeButton(mainNoteDelBtn));
            SettleLayout(main);
            Check(mainNoteConfirmValid &&
                  files.CommitCount == writesBeforeMainNoteCancel &&
                  workspace.Snapshot.Settings.Notes.Any(n => n.Id == idFuture) &&
                  workspace.UndoOffer is null &&
                  ReferenceEquals(Keyboard.FocusedElement, mainNoteDelBtn),
                "AC1: 管理窗便签删除确认框取消后必须 0 写入、保留记录且返焦到删除按钮");

            // 管理窗倒计时列表删除确认：Esc 安全退出并返焦
            main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
            SettleLayout(main);
            var mainCdDelBtn = FindMainDeleteButton(mainCountdownRows, cd1Id);
            Keyboard.Focus(mainCdDelBtn);
            SettleLayout(main);
            var writesBeforeMainCdEsc = files.CommitCount;
            bool mainCdConfirmValid = false;
            ObserveConfirmationDialog(main, dialog =>
            {
                SettleWindow(dialog);
                mainCdConfirmValid = dialog.Title == "删除倒计时" &&
                                     dialog.BodyText.Text.Contains("「海滨插画展闭幕」", StringComparison.Ordinal) &&
                                     dialog.BodyText.Text.Contains("10 秒内可撤销", StringComparison.Ordinal) &&
                                     dialog.CancelButton.IsDefault && dialog.CancelButton.IsCancel &&
                                     !dialog.ConfirmButton.IsDefault && dialog.CancelButton.IsKeyboardFocused;
                PressKeyOnDialog(dialog, dialog.CancelButton, Key.Escape);
            }, () => WindowValidationInput.InvokeButton(mainCdDelBtn));
            SettleLayout(main);
            Check(mainCdConfirmValid &&
                  files.CommitCount == writesBeforeMainCdEsc &&
                  workspace.Snapshot.Settings.Countdowns.Any(c => c.Id == cd1Id) &&
                  workspace.UndoOffer is null &&
                  ReferenceEquals(Keyboard.FocusedElement, mainCdDelBtn),
                "AC1: 管理窗倒计时删除确认框按 Esc 后必须 0 写入、保留记录且返焦到删除按钮");

            // =========================================================================
            // AC1-B：单项列表勾选完成动效（对勾 100ms + 邻项补位 160ms 中间帧；
            //        键盘 Space/Enter 即时无离场延迟；关闭动画即时；写入失败不离场且不覆盖已有撤销）
            // =========================================================================
            main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            SettleLayout(main);
            SettleWindow(floating);

            var tickMs = ((Duration)Application.Current.FindResource("MotionCheckTickDuration")).TimeSpan.TotalMilliseconds;
            var exitMs = ((Duration)Application.Current.FindResource("MotionNoteCompletionExitDuration")).TimeSpan.TotalMilliseconds;
            Check(Math.Abs(tickMs - 100.0) < 0.1 && Math.Abs(exitMs - 160.0) < 0.1,
                $"AC1: 开启动效时勾选/补位 token 必须为 100ms/160ms（actual={tickMs}/{exitMs}）");

            foreach (var onFloating in new[] { true, false })
            {
                Window source = onFloating ? floating : main;
                ScrollViewer viewport = onFloating ? floating.FloatingBodyScroller : main.NotesListRegion;
                Button undoBtn = onFloating ? floatingUndoBtn : mainUndoBtn;
                var surfaceLabel = onFloating ? "悬浮窗" : "管理窗";

                source.Activate();
                SettleWindow(source);

                // 1) 指针点击勾选完成：写盘成功后同时观测 100ms 对勾缩放中间帧 + 160ms 邻项补位中间帧
                var check = FindNoteCheckBox(source, idTodayC); // 位于同日顶部，其下方有同日乙与同日甲补位
                var neighborCheckBefore = FindNoteCheckBox(source, idTodayB);
                var neighborCardBefore = FindContainingCard(source, neighborCheckBefore);
                var neighborOldTop = Bounds(neighborCardBefore, viewport).Top;
                check.BringIntoView();
                SettleWindow(source);
                var tickGeometry = ((WpfPath)check.Template.FindName("Tick", check)).Data;
                var writesBeforePointerComp = files.CommitCount;
                var clicked = WindowValidationInput.ClickForFocusValidation(check, pumpAfterRelease: false);
                viewport.UpdateLayout();
                var persistedImmediately = workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayC).IsCompleted &&
                                           files.CommitCount == writesBeforePointerComp + 1;
                var exit = FindExitAdorner(viewport);
                var neighborAfter = FindContainingCard(source, FindNoteCheckBox(source, idTodayB));
                var startDisplacement = DisplacementY(neighborAfter, viewport);
                var sawTickMid = false;
                var sawFlipMid = false;
                var settled = WindowValidationInput.PumpRenderedFrames(source.Dispatcher, 600, () =>
                {
                    var curExit = FindExitAdorner(viewport);
                    if (curExit is not null)
                    {
                        var tick = VisualDescendants<WpfPath>(curExit).SingleOrDefault(p => ReferenceEquals(p.Data, tickGeometry));
                        var scale = tick is null ? null : FindScale(tick);
                        if (scale is { HasAnimatedProperties: true, ScaleX: > 0.65 and < 1, ScaleY: > 0.65 and < 1 })
                        {
                            sawTickMid = true;
                        }

                        var disp = DisplacementY(neighborAfter, viewport);
                        if (curExit.Opacity is > 0 and < 1 && disp > 0.05 && disp < startDisplacement)
                        {
                            sawFlipMid = true;
                        }
                    }

                    return curExit is null && Math.Abs(DisplacementY(neighborAfter, viewport)) <= 0.01;
                });
                report.WriteLine($"AC1 pointer complete ({surfaceLabel}): clicked={clicked} persisted={persistedImmediately} startDisp={startDisplacement:F2} sawTickMid={sawTickMid} sawFlipMid={sawFlipMid} settled={settled.Completed} oldTop={neighborOldTop:F2}");
                Check(clicked && persistedImmediately && exit is not null && startDisplacement > 1 &&
                      sawTickMid && sawFlipMid && settled.Completed,
                    $"AC1: {surfaceLabel}指针勾选完成必须在写入成功后同时观测 100ms 对勾与 160ms 邻项补位中间帧并自然归零（clicked={clicked}, persisted={persistedImmediately}, disp={startDisplacement:F1}, tick={sawTickMid}, flip={sawFlipMid}, settled={settled.Completed}）");

                if (onFloating)
                {
                    // 144 DPI 实拍 #4：悬浮窗发起单项完成后的悬浮窗内撤销入口（清晰可读、不压玩偶）
                    SettleWindow(floating);
                    var undoBounds = Bounds(floatingUndoLine, floatingRoot);
                    var undoBtnBounds = Bounds(floatingUndoBtn, floatingRoot);
                    Check(floatingUndoLine.IsVisible && floatingUndoBtn.IsVisible &&
                          !mainUndoBtn.IsVisible &&
                          undoBounds.Left >= 88.5 && undoBounds.Right <= 431.5 &&
                          undoBtnBounds.Height >= 27.5 &&
                          IsHitReachable(floatingRoot, floatingUndoBtn) &&
                          ApplicationTheme.MeetsContrast(floatingUndoLine.Background, floatingUndoText.Foreground, 4.5),
                        $"AC1/AC2: 悬浮窗撤销行须清晰可读、对比度>=4.5、可命中且另一窗无撤销入口（undo={undoBounds}, btn={undoBtnBounds}, mainUndo={mainUndoBtn.IsVisible}）");
                    // 确认撤销条与按钮不压住左右两只毛绒玩偶（DuskFlowers=MyMelody, DuskStation=Kuromi 像素 alpha 检查）
                    var avoidsLeftDoll = AlphaAvoidsLayer(floating.DuskFlowers, floatingRoot, undoBounds, 32) &&
                                         AlphaAvoidsLayer(floating.DuskFlowers, floatingRoot, undoBtnBounds, 32);
                    var avoidsRightDoll = AlphaAvoidsLayer(floating.DuskStation, floatingRoot, undoBounds, 32) &&
                                          AlphaAvoidsLayer(floating.DuskStation, floatingRoot, undoBtnBounds, 32);
                    report.WriteLine($"AC2 floating undo layout: undo={undoBounds} btn={undoBtnBounds} leftDoll={Bounds(floating.DuskFlowers, floatingRoot)} rightDoll={Bounds(floating.DuskStation, floatingRoot)} avoidsLeft={avoidsLeftDoll} avoidsRight={avoidsRightDoll}");
                    Check(avoidsLeftDoll && avoidsRightDoll,
                        $"AC2: 悬浮窗撤销入口不得压住左右两只玩偶（undo={undoBounds}, btn={undoBtnBounds}, avoidsLeft={avoidsLeftDoll}, avoidsRight={avoidsRightDoll}）");
                    CaptureAtDpi(floatingRoot, output.FullName, "04-floating-single-complete-undo-144dpi", CaptureDpi);
                }

                // 撤销恢复以测键盘 Space/Enter 即时完成
                Click(source, undoBtn);
                SettleWindow(source);

                // 2) 键盘 Space 触发（动画开启态仍必须即时到位、无离场 Adorner 与延迟！）
                check = FindNoteCheckBox(source, idTodayC);
                check.BringIntoView();
                Keyboard.Focus(check);
                SettleWindow(source);
                var writesBeforeSpace = files.CommitCount;
                WindowValidationInput.RaisePreviewKey(check, Key.Space);
                WindowValidationInput.RaiseKey(check, Key.Space);
                viewport.UpdateLayout();
                var spaceExit = FindExitAdorner(viewport);
                var spaceNeighbor = FindContainingCard(source, FindNoteCheckBox(source, idTodayB));
                Check(files.CommitCount == writesBeforeSpace + 1 &&
                      workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayC).IsCompleted &&
                      spaceExit is null &&
                      Math.Abs(DisplacementY(spaceNeighbor, viewport)) <= 0.001,
                    $"AC1: {surfaceLabel}键盘 Space 完成必须即时到位无离场延迟（exit={spaceExit is not null}, disp={DisplacementY(spaceNeighbor, viewport):F2}）");
                Click(source, undoBtn);
                SettleWindow(source);

                // 3) 键盘 Enter 触发（动画开启态仍必须即时到位、无离场 Adorner 与延迟！）
                check = FindNoteCheckBox(source, idTodayC);
                check.BringIntoView();
                Keyboard.Focus(check);
                SettleWindow(source);
                var writesBeforeEnter = files.CommitCount;
                WindowValidationInput.RaisePreviewKey(check, Key.Enter);
                viewport.UpdateLayout();
                var enterExit = FindExitAdorner(viewport);
                var enterNeighbor = FindContainingCard(source, FindNoteCheckBox(source, idTodayB));
                Check(files.CommitCount == writesBeforeEnter + 1 &&
                      workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayC).IsCompleted &&
                      enterExit is null &&
                      Math.Abs(DisplacementY(enterNeighbor, viewport)) <= 0.001,
                    $"AC1: {surfaceLabel}键盘 Enter 完成必须即时到位无离场延迟（exit={enterExit is not null}, disp={DisplacementY(enterNeighbor, viewport):F2}）");

                // 4) 保持当前活动撤销入口，注入写失败尝试完成另一条便签 -> 不播离场动效、保留原条目与报错、绝不覆盖或清空已有撤销！
                var activeOfferBeforeFail = workspace.UndoOffer;
                var checkFail = FindNoteCheckBox(source, idTodayB);
                checkFail.BringIntoView();
                SettleWindow(source);
                var writesBeforeFailComp = files.CommitCount;
                files.FailNextWrite = true;
                WindowValidationInput.ClickForFocusValidation(checkFail, pumpAfterRelease: false);
                files.FailNextWrite = false;
                viewport.UpdateLayout();
                var failExit = FindExitAdorner(viewport);
                SettleWindow(source);
                Check(files.CommitCount == writesBeforeFailComp &&
                      failExit is null &&
                      !workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayB).IsCompleted &&
                      checkFail.IsChecked == false &&
                      workspace.UndoOffer == activeOfferBeforeFail &&
                      undoBtn.IsVisible &&
                      (onFloating
                          ? !string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(checkFail))
                          : mainStatusText.Text.StartsWith("便签状态保存失败：", StringComparison.Ordinal)),
                    $"AC1: {surfaceLabel}完成写入失败不得播放离场、须保留原条目与错误，且绝不覆盖或清空已有活动撤销（exit={failExit is not null}, sameOffer={workspace.UndoOffer == activeOfferBeforeFail}, undoVisible={undoBtn.IsVisible}）");

                // 校验保留下来的旧撤销仍可正常点击恢复 idTodayC
                Click(source, undoBtn);
                SettleWindow(source);
                Check(!workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayC).IsCompleted,
                    $"AC1: {surfaceLabel}写失败保留的活动撤销必须仍可正常撤销恢复原记录");
            }

            // 5) 系统关闭动画时，指针勾选也即时到位无离场（先释放外层开启动效作用域，避免嵌套作用域异常）
            animationsEnabled.Dispose();
            animationsEnabled = null;
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                var checkReduced = FindNoteCheckBox(main, idTodayC);
                checkReduced.BringIntoView();
                SettleLayout(main);
                WindowValidationInput.ClickForFocusValidation(checkReduced, pumpAfterRelease: false);
                main.NotesListRegion.UpdateLayout();
                Check(FindExitAdorner(main.NotesListRegion) is null &&
                      workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayC).IsCompleted,
                    "AC1: 关闭系统动画时指针勾选完成必须即时到位无离场");
                Click(main, mainUndoBtn);
                SettleLayout(main);
            }
            animationsEnabled = ApplicationTheme.OverrideAnimationPreferenceForValidation(true);
            theme.Apply();

            // =========================================================================
            // AC1-C / 故事 17：按钮按压无邻字位移、指针移出释放不提交、连续快速激活不重复写入
            // =========================================================================
            // 建立管理窗活动撤销，验证 MainStatusUndoButton 按压无邻字位移 & 指针移出释放不提交 & IsRepeat 不提交
            var checkForStory17 = FindNoteCheckBox(main, idTodayC);
            WindowValidationInput.RaisePreviewKey(checkForStory17, Key.Enter);
            SettleLayout(main);
            SettleWindow(floating);
            Check(mainUndoBtn.IsVisible && !floatingUndoBtn.IsVisible, "故事17 前置：管理窗撤销可见、悬浮窗不可见");

            // 144 DPI 实拍 #3：稿 15 管理窗已完成便签列表 + 发起窗活动撤销入口（另一窗无撤销入口）
            Click(main, completedSegment);
            var indicatorSettled = WindowValidationInput.PumpRenderedFrames(main.Dispatcher, 350, () =>
            {
                var indicator = MainCtrl<Border>("NotesSegmentIndicator");
                return indicator.RenderTransform is TranslateTransform t && !t.HasAnimatedProperties && t.X > 10;
            });
            SettleLayout(main);
            Check(mainUndoBtn.IsVisible && !floatingUndoBtn.IsVisible,
                $"AC2/稿15: 切到已完成分段时管理窗活动撤销仍在且悬浮窗无撤销（indicatorSettled={indicatorSettled.Completed}）");
            CaptureAtDpi(mainRoot, output.FullName, "03-plate15-main-completed-and-undo-144dpi", CaptureDpi);
            Click(main, activeSegment);
            SettleLayout(main);

            // 按钮按压无邻字位移（MainStatusUndoButton vs StatusText）
            var statusBoundsBeforePress = Bounds(mainStatusText, mainRoot);
            var undoBoundsBeforePress = Bounds(mainUndoBtn, mainRoot);
            Keyboard.Focus(mainUndoBtn);
            mainUndoBtn.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(mainUndoBtn), Environment.TickCount, Key.Space)
            {
                RoutedEvent = Keyboard.KeyDownEvent
            });
            SettleLayout(main);
            var statusBoundsDuringPress = Bounds(mainStatusText, mainRoot);
            var undoBoundsDuringPress = Bounds(mainUndoBtn, mainRoot);
            Check(mainUndoBtn.IsPressed &&
                  RectClose(statusBoundsBeforePress, statusBoundsDuringPress) &&
                  RectClose(undoBoundsBeforePress, undoBoundsDuringPress),
                $"AC1/故事17: 按下管理窗撤销按钮不得位移相邻文字或命中框（status={statusBoundsBeforePress}->{statusBoundsDuringPress}, btn={undoBoundsBeforePress}->{undoBoundsDuringPress}）");
            Keyboard.Focus(mainStatusText);
            SettleLayout(main);

            // 指针按下 -> 移出 -> 释放不提交（MainStatusUndoButton + 行内删除按钮）
            var writesBeforeMoveOut = files.CommitCount;
            PressAndReleaseOutside(main, mainUndoBtn, mainRoot);
            SettleLayout(main);
            Check(files.CommitCount == writesBeforeMoveOut && mainUndoBtn.IsVisible && workspace.UndoOffer is not null,
                "AC1/故事17: 指针在管理窗撤销按钮按下后移出再释放不得提交撤销");

            var rowDeleteForMoveOut = FindMainDeleteButton(activeNoteRows, idFuture);
            var rowOwnedBefore = main.OwnedWindows.Count;
            PressAndReleaseOutside(main, rowDeleteForMoveOut, mainRoot);
            SettleLayout(main);
            Check(files.CommitCount == writesBeforeMoveOut && main.OwnedWindows.Count == rowOwnedBefore,
                "AC1/故事17: 指针在行内删除按钮按下后移出再释放不得触发删除确认或写盘");

            // 连续重复按键（IsRepeat=true）不重复写入：撤销按钮 Space/Enter、Ctrl+Z、行内删除按钮、复选框 Space
            Keyboard.Focus(mainUndoBtn);
            RaiseRepeatKey(mainUndoBtn, Key.Space);
            RaiseRepeatKey(mainUndoBtn, Key.Enter);
            RaiseRepeatKey(main, Key.Z, ModifierKeys.Control);
            var repeatCheck = FindNoteCheckBox(main, idTodayB);
            Keyboard.Focus(repeatCheck);
            RaiseRepeatKey(repeatCheck, Key.Space);
            RaiseRepeatKey(repeatCheck, Key.Enter);
            var repeatDelBtn = FindMainDeleteButton(activeNoteRows, idFuture);
            Keyboard.Focus(repeatDelBtn);
            RaiseRepeatKey(repeatDelBtn, Key.Enter);
            SettleLayout(main);
            Check(files.CommitCount == writesBeforeMoveOut &&
                  mainUndoBtn.IsVisible &&
                  !workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayB).IsCompleted,
                "AC1/故事17: 连续重复按键（IsRepeat=true）不得触发重复写入或误撤销");

            // 复原 idTodayC
            Click(main, mainUndoBtn);
            SettleLayout(main);

            // =========================================================================
            // AC2：跨窗唯一最近一次撤销、10 秒悬停/聚焦暂停精确剩余计时、Ctrl+Z 文本框边界、
            //      真实交替序列（单项 ↔ 批量 ↔ 管理窗 ↔ 悬浮窗）
            // =========================================================================
            // 1) 管理窗悬停/聚焦暂停 + 另一窗无干扰 + 精确剩余时间继续 + 超时失效
            clock.UtcNow = BaseUtc;
            WindowValidationInput.RaisePreviewKey(FindNoteCheckBox(main, idTodayC), Key.Enter);
            SettleLayout(main);
            SettleWindow(floating);
            Check(mainUndoBtn.IsVisible && !floatingUndoBtn.IsVisible, "AC2: 管理窗发起撤销仅管理窗可见");

            // 非发起窗（悬浮窗）Ctrl+Z 不得触发管理窗撤销
            floating.Activate();
            Keyboard.Focus(floating.FloatingNotesButton);
            WindowValidationInput.RaisePreviewKey(floating, Key.Z, ModifierKeys.Control);
            SettleWindow(floating);
            Check(workspace.UndoOffer is { Surface: WorkspaceUndoSurface.Main } && mainUndoBtn.IsVisible,
                "AC2: 非发起窗按 Ctrl+Z 不得误触发另一窗口的活动撤销");

            // 走 4 秒 -> 剩 6 秒；另一窗悬停不暂停 -> 再走 2 秒 -> 剩 4 秒
            clock.UtcNow = clock.UtcNow.AddSeconds(4);
            workspace.ExpireUndoIfDue();
            workspace.SetUndoHovered(WorkspaceUndoSurface.Floating, true); // 另一窗干扰反例
            clock.UtcNow = clock.UtcNow.AddSeconds(2);
            workspace.ExpireUndoIfDue();
            workspace.SetUndoHovered(WorkspaceUndoSurface.Floating, false);
            Check(mainUndoBtn.IsVisible && workspace.UndoOffer is { Surface: WorkspaceUndoSurface.Main },
                "AC2: 已过 6 秒（剩余 4 秒）时撤销入口必须仍在");

            // 发起窗鼠标悬停暂停 -> 推进 25 秒仍在 -> 聚焦接棒并移开鼠标 -> 再推进 25 秒仍在
            RaiseMouseEvent(mainUndoBtn, Mouse.MouseEnterEvent);
            clock.UtcNow = clock.UtcNow.AddSeconds(25);
            workspace.ExpireUndoIfDue();
            Check(mainUndoBtn.IsVisible && workspace.UndoOffer is not null, "AC2: 鼠标悬停管理窗撤销按钮时必须暂停 10 秒计时");
            main.Activate();
            mainUndoBtn.Focus();
            SettleLayout(main);
            RaiseMouseEvent(mainUndoBtn, Mouse.MouseLeaveEvent);
            clock.UtcNow = clock.UtcNow.AddSeconds(25);
            workspace.ExpireUndoIfDue();
            Check(mainUndoBtn.IsVisible && workspace.UndoOffer is not null, "AC2: 键盘聚焦管理窗撤销按钮时必须继续暂停计时");

            // 移开焦点 -> 按精确剩余 4 秒继续：3.9s 仍在，满 4.0s 自动失效清除
            mainStatusText.Focus();
            SettleLayout(main);
            clock.UtcNow = clock.UtcNow.AddMilliseconds(3900);
            workspace.ExpireUndoIfDue();
            Check(mainUndoBtn.IsVisible && workspace.UndoOffer is not null, "AC2: 失焦后走 3.9s（剩余 0.1s）撤销仍须有效");
            clock.UtcNow = clock.UtcNow.AddMilliseconds(100);
            workspace.ExpireUndoIfDue();
            SettleLayout(main);
            Check(!mainUndoBtn.IsVisible && workspace.UndoOffer is null &&
                  workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayC).IsCompleted,
                "AC2: 剩余时间精确走满后撤销必须自动失效清除且保持已完成态");

            // 恢复 idTodayC 以便后续测悬浮窗计时与 Ctrl+Z
            Check(workspace.Apply(new SetNoteCompletionChange(idTodayC, false)).Succeeded, "restore idTodayC");
            SettleLayout(main);
            SettleWindow(floating);

            // 2) 悬浮窗悬停/聚焦暂停 + 精确剩余时间 + 指针移出不提交
            clock.UtcNow = BaseUtc.AddMinutes(1);
            floating.Activate();
            var fCheckC = FindNoteCheckBox(floating, idTodayC);
            Keyboard.Focus(fCheckC);
            WindowValidationInput.RaisePreviewKey(fCheckC, Key.Space);
            WindowValidationInput.RaiseKey(fCheckC, Key.Space);
            SettleWindow(floating);
            SettleLayout(main);
            Check(floatingUndoBtn.IsVisible && !mainUndoBtn.IsVisible, "AC2: 悬浮窗发起撤销仅悬浮窗可见");

            // 指针移出悬浮窗撤销按钮不提交
            var writesBeforeFloatMoveOut = files.CommitCount;
            PressAndReleaseOutside(floating, floatingUndoBtn, floatingRoot);
            SettleWindow(floating);
            Check(files.CommitCount == writesBeforeFloatMoveOut && floatingUndoBtn.IsVisible,
                "AC1/故事17: 指针在悬浮窗撤销按钮按下后移出再释放不得提交撤销");

            clock.UtcNow = clock.UtcNow.AddSeconds(6); // 剩余 4s
            workspace.ExpireUndoIfDue();
            RaiseMouseEvent(floatingUndoBtn, Mouse.MouseEnterEvent);
            clock.UtcNow = clock.UtcNow.AddSeconds(20);
            workspace.ExpireUndoIfDue();
            Check(floatingUndoBtn.IsVisible, "AC2: 悬停悬浮窗撤销按钮时必须暂停计时");
            RaiseMouseEvent(floatingUndoBtn, Mouse.MouseLeaveEvent);
            clock.UtcNow = clock.UtcNow.AddMilliseconds(3900);
            workspace.ExpireUndoIfDue();
            Check(floatingUndoBtn.IsVisible, "AC2: 移开悬浮窗撤销按钮 3.9s（剩 0.1s）仍须有效");

            // 3) 悬浮窗文本框 Ctrl+Z 边界：FloatingNoteText、FloatingNoteSearch、FloatingNoteDate 不触发记录撤销，非文本焦点才触发
            floating.SetQuickAddExpanded(true, immediate: true);
            SettleWindow(floating);
            floating.FloatingNoteText.Focus();
            Keyboard.Focus(floating.FloatingNoteText);
            floating.FloatingNoteText.Text = "草稿原文";
            floating.FloatingNoteText.CaretIndex = floating.FloatingNoteText.Text.Length;
            floating.FloatingNoteText.SelectedText = "追加片段";
            var floatNoteCtrlZPassedToText = SendRealCtrlZ(floating.FloatingNoteText);
            SettleWindow(floating);
            Check(floatNoteCtrlZPassedToText &&
                  floating.FloatingNoteText.Text == "草稿原文" &&
                  workspace.UndoOffer is { Surface: WorkspaceUndoSurface.Floating } &&
                  floatingUndoBtn.IsVisible,
                $"AC2: 悬浮窗便签录入框按 Ctrl+Z 必须执行文本撤销且不触发记录撤销（passed={floatNoteCtrlZPassedToText}, text='{floating.FloatingNoteText.Text}'）");
            floating.FloatingNoteText.Clear();
            floating.SetQuickAddExpanded(false, immediate: true);
            SettleWindow(floating);

            Click(floating, floating.FloatingSearchNotes);
            _ = WindowValidationInput.WaitUntil(floating.Dispatcher, () => floating.FloatingNoteSearch.IsVisible, 400);
            SettleWindow(floating);
            floating.FloatingNoteSearch.Focus();
            Keyboard.Focus(floating.FloatingNoteSearch);
            floating.FloatingNoteSearch.Text = "搜词甲";
            floating.FloatingNoteSearch.CaretIndex = floating.FloatingNoteSearch.Text.Length;
            floating.FloatingNoteSearch.SelectedText = "乙";
            var floatSearchCtrlZPassedToText = SendRealCtrlZ(floating.FloatingNoteSearch);
            SettleWindow(floating);
            Check(floatSearchCtrlZPassedToText &&
                  floating.FloatingNoteSearch.Text == "搜词甲" &&
                  workspace.UndoOffer is { Surface: WorkspaceUndoSurface.Floating } &&
                  floatingUndoBtn.IsVisible,
                $"AC2: 悬浮窗搜索框按 Ctrl+Z 必须执行文本撤销且不触发记录撤销（passed={floatSearchCtrlZPassedToText}, search='{floating.FloatingNoteSearch.Text}'）");
            WindowValidationInput.RaisePreviewKey(floating, Key.Escape);
            SettleWindow(floating);
            if (!string.IsNullOrEmpty(workspace.Snapshot.Filter.NoteSearch))
            {
                workspace.ApplyFilter(workspace.Snapshot.Filter with { NoteSearch = string.Empty });
                SettleWindow(floating);
                SettleLayout(main);
            }

            // 非文本输入焦点下悬浮窗按 Ctrl+Z 触发记录撤销
            floating.Activate();
            floating.FloatingNotesButton.Focus();
            Keyboard.Focus(floating.FloatingNotesButton);
            SettleWindow(floating);
            report.WriteLine($"before floating Ctrl+Z: focused={Keyboard.FocusedElement?.GetType().Name} offer={workspace.UndoOffer} search='{workspace.Snapshot.Filter.NoteSearch}' idCCompleted={workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayC).IsCompleted}");
            WindowValidationInput.RaisePreviewKey(floating, Key.Z, ModifierKeys.Control);
            SettleWindow(floating);
            report.WriteLine($"after floating Ctrl+Z: focused={Keyboard.FocusedElement?.GetType().Name} offer={workspace.UndoOffer} idCCompleted={workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayC).IsCompleted}");
            Check(workspace.UndoOffer is null &&
                  !floatingUndoBtn.IsVisible &&
                  !workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayC).IsCompleted,
                "AC2: 悬浮窗非文本焦点按 Ctrl+Z 必须触发记录撤销");
            if (workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayC).IsCompleted)
            {
                workspace.Apply(new SetNoteCompletionChange(idTodayC, false));
                SettleWindow(floating);
                SettleLayout(main);
            }

            // 4) 管理窗文本框 Ctrl+Z 边界：NoteText、NoteSearch、CountdownName、TagManager 行内编辑框均做文本撤销，非文本焦点才做记录撤销
            main.Activate();
            main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            SettleLayout(main);
            WindowValidationInput.RaisePreviewKey(FindNoteCheckBox(main, idTodayC), Key.Enter);
            SettleLayout(main);
            Check(workspace.UndoOffer is { Surface: WorkspaceUndoSurface.Main }, "AC2: 管理窗 Ctrl+Z 边界测试前置撤销");

            void AssertTextBoxCtrlZDoesTextUndo(TextBox box, string label)
            {
                box.Focus();
                Keyboard.Focus(box);
                SettleLayout(main);
                box.Text = "初稿";
                box.CaretIndex = box.Text.Length;
                box.SelectedText = "补充";
                var passedToText = SendRealCtrlZ(box);
                SettleLayout(main);
                Check(passedToText &&
                      box.Text == "初稿" &&
                      workspace.UndoOffer is { Surface: WorkspaceUndoSurface.Main } &&
                      mainUndoBtn.IsVisible,
                    $"AC2: 管理窗「{label}」内按 Ctrl+Z 必须执行文本撤销而不误触发记录撤销（passed={passedToText}, text='{box.Text}'）");
                box.Clear();
                SettleLayout(main);
            }

            AssertTextBoxCtrlZDoesTextUndo(mainNoteText, "便签录入框 NoteText");
            AssertTextBoxCtrlZDoesTextUndo(mainNoteSearch, "便签搜索框 NoteSearch");
            if (!string.IsNullOrEmpty(workspace.Snapshot.Filter.NoteSearch))
            {
                workspace.ApplyFilter(workspace.Snapshot.Filter with { NoteSearch = string.Empty });
                SettleLayout(main);
            }
            main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
            SettleLayout(main);
            AssertTextBoxCtrlZDoesTextUndo(mainCountdownName, "倒计时名称框 CountdownName");

            // 标签管理行内编辑框按 Ctrl+Z 同样执行文本撤销，不触发记录撤销
            Click(main, main.TagManagerButton);
            _ = WindowValidationInput.WaitUntil(main.Dispatcher, () => main.TagManagerPopup.IsOpen && main.TagManagerRows.Children.Count > 0, 500);
            main.TagManagerRows.UpdateLayout();
            SettleLayout(main);
            var tagInput = VisualDescendants<TextBox>(main.TagManagerRows).First(t => t.Text == "工作");
            tagInput.Focus();
            Keyboard.Focus(tagInput);
            tagInput.CaretIndex = tagInput.Text.Length;
            tagInput.SelectedText = "改";
            var tagCtrlZPassedToText = SendRealCtrlZ(tagInput);
            SettleLayout(main);
            Check(tagCtrlZPassedToText &&
                  tagInput.Text == "工作" &&
                  workspace.UndoOffer is { Surface: WorkspaceUndoSurface.Main } &&
                  mainUndoBtn.IsVisible,
                $"AC2: 标签行内编辑框按 Ctrl+Z 必须执行文本撤销而不触发记录撤销（passed={tagCtrlZPassedToText}, text='{tagInput.Text}'）");
            PopupMotionBehavior.Close(main.TagManagerPopup, immediate: true);
            _ = WindowValidationInput.WaitUntil(main.Dispatcher, () => !main.TagManagerPopup.IsOpen, 500);
            SettleLayout(main);

            // 非文本焦点下管理窗按 Ctrl+Z 触发记录撤销
            main.Activate();
            mainStatusText.Focus();
            Keyboard.Focus(mainStatusText);
            SettleLayout(main);
            WindowValidationInput.RaisePreviewKey(main, Key.Z, ModifierKeys.Control);
            SettleLayout(main);
            Check(workspace.UndoOffer is null &&
                  !mainUndoBtn.IsVisible &&
                  !workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayC).IsCompleted,
                "AC2: 管理窗非文本焦点按 Ctrl+Z 必须触发记录撤销");
            if (workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayC).IsCompleted)
            {
                workspace.Apply(new SetNoteCompletionChange(idTodayC, false));
                SettleLayout(main);
                SettleWindow(floating);
            }

            // 5) 真实交替序列验证旧入口即时失效：悬浮单项完成 → 管理单项删倒计时 → 管理批量完成 → 悬浮单项删便签 → 管理批量删便签
            main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            SettleLayout(main);
            SettleWindow(floating);

            // Step 1: 悬浮窗单项完成 (丙)
            WindowValidationInput.RaisePreviewKey(FindNoteCheckBox(floating, idTodayC), Key.Enter);
            SettleWindow(floating);
            SettleLayout(main);
            Check(floatingUndoBtn.IsVisible && !mainUndoBtn.IsVisible &&
                  workspace.UndoOffer is { Surface: WorkspaceUndoSurface.Floating, Payload: CompletedNoteUndo },
                "AC2 交替步骤1: 悬浮窗单项完成应仅在悬浮窗显示撤销");

            // Step 2: 管理窗单项删除倒计时 (cd1) -> 悬浮窗旧撤销立即失效
            main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
            SettleLayout(main);
            var cdOrderBeforeDel = workspace.Snapshot.Settings.Countdowns.Select(c => c.Id).ToArray();
            ValidationExercises.QueueConfirmationDialogResponse(main, confirm: true);
            WindowValidationInput.InvokeButton(FindMainDeleteButton(mainCountdownRows, cd1Id));
            SettleLayout(main);
            SettleWindow(floating);
            Check(mainUndoBtn.IsVisible && !floatingUndoBtn.IsVisible &&
                  floatingUndoLine.Visibility == Visibility.Collapsed &&
                  workspace.UndoOffer is { Surface: WorkspaceUndoSurface.Main, Payload: DeletedRecordUndo { Countdown.Id: var dcd } } &&
                  dcd == cd1Id &&
                  !workspace.Undo(WorkspaceUndoSurface.Floating).Succeeded,
                "AC2 交替步骤2: 管理窗单项删除倒计时必须立即让悬浮窗旧撤销失效");

            // 先顺带验证单项倒计时撤销恢复精确原序（含等截止时刻 cd1/cd2 顺序），再继续交替序列
            Click(main, mainUndoBtn);
            SettleLayout(main);
            Check(workspace.Snapshot.Settings.Countdowns.Select(c => c.Id).SequenceEqual(cdOrderBeforeDel),
                "AC3: 管理窗单项倒计时删除撤销必须严格恢复原列表顺序（含相同截止时刻顺序）");

            // 重新删除 cd1 进入交替步骤 2 -> 步骤 3
            ValidationExercises.QueueConfirmationDialogResponse(main, confirm: true);
            WindowValidationInput.InvokeButton(FindMainDeleteButton(mainCountdownRows, cd1Id));
            SettleLayout(main);

            // Step 3: 管理窗批量完成 (同日甲 + 未来日) -> 替换管理窗单项删倒计时
            main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            SettleLayout(main);
            SelectMainNoteRow(main, activeNoteRows, idTodayA);
            SelectMainNoteRow(main, activeNoteRows, idFuture);
            Click(main, completeSelectedBtn);
            SettleLayout(main);
            SettleWindow(floating);
            Check(mainUndoBtn.IsVisible && !floatingUndoBtn.IsVisible &&
                  workspace.UndoOffer is { Surface: WorkspaceUndoSurface.Main, Payload: CompletedNotesUndo { Ids.Count: 2 } } &&
                  mainStatusText.Text == "已完成 2 条便签 ·",
                "AC2 交替步骤3: 管理窗批量完成必须立即接替管理窗旧单项删除撤销");

            // Step 4: 悬浮窗溢出菜单单项删除 (无日期) -> 立即让管理窗批量完成撤销失效
            floating.Activate();
            SettleWindow(floating);
            DriveFloatingOverflowDelete(floating, idUndated, confirm: true);
            SettleWindow(floating);
            SettleLayout(main);
            Check(floatingUndoBtn.IsVisible && !mainUndoBtn.IsVisible &&
                  workspace.UndoOffer is { Surface: WorkspaceUndoSurface.Floating, Payload: DeletedRecordUndo { Note.Id: var fDelId } } &&
                  fDelId == idUndated,
                "AC2 交替步骤4: 悬浮窗单项删除必须立即接替管理窗批量完成撤销并收起管理窗按钮");

            // Step 5: 恢复同日甲/未来日未完成，管理窗批量删除 (同日乙 + 未来日) -> 立即让悬浮窗单项删除撤销失效
            Check(workspace.Apply(new SetNoteCompletionChange(idTodayA, false)).Succeeded &&
                  workspace.Apply(new SetNoteCompletionChange(idFuture, false)).Succeeded, "reopen for batch delete");
            SettleLayout(main);
            main.Activate();
            SelectMainNoteRow(main, activeNoteRows, idTodayB);
            SelectMainNoteRow(main, activeNoteRows, idFuture);
            ValidationExercises.QueueConfirmationDialogResponse(main, confirm: true);
            Click(main, deleteSelectedBtn);
            SettleLayout(main);
            SettleWindow(floating);
            Check(mainUndoBtn.IsVisible && !floatingUndoBtn.IsVisible &&
                  floatingUndoLine.Visibility == Visibility.Collapsed &&
                  workspace.UndoOffer is { Surface: WorkspaceUndoSurface.Main, Payload: DeletedNotesUndo { Records.Count: 2 } } &&
                  mainStatusText.Text == "已删除 2 条便签。",
                "AC2 交替步骤5: 管理窗批量删除必须立即让悬浮窗单项删除撤销失效并接管唯一撤销槽");

            // 144 DPI 实拍 #5：管理窗批量/跨窗交替后新撤销入口接替旧入口态（稿 12/15 联动）
            CaptureAtDpi(mainRoot, output.FullName, "05-plate12-15-cross-window-superseded-undo-144dpi", CaptureDpi);

            // 撤销 Step 5：仅恢复同日乙与未来日，Step 4 的无日期便签与 Step 2 的 cd1 不得复活
            Click(main, mainUndoBtn);
            SettleLayout(main);
            SettleWindow(floating);
            Check(workspace.Snapshot.Settings.Notes.Any(n => n.Id == idTodayB) &&
                  workspace.Snapshot.Settings.Notes.Any(n => n.Id == idFuture) &&
                  !workspace.Snapshot.Settings.Notes.Any(n => n.Id == idUndated) &&
                  !workspace.Snapshot.Settings.Countdowns.Any(c => c.Id == cd1Id) &&
                  workspace.UndoOffer is null,
                "AC2: 撤销最新批量删除只能恢复该次操作，绝不得复活更早被替换的删除记录");

            // =========================================================================
            // AC3：提交时快照恢复顺序与规则、确认期间提醒变化竞态、外部删除竞态、
            //      单项完成撤销不补发历史周期、恢复写盘失败不耗用载荷与再次成功
            // =========================================================================
            // 先确保同日丙也恢复未完成，使 2026-07-17 有 3 条同日便签（原始顺序：甲[0], 乙[1], 丙[2]；显示顺序：丙, 乙, 甲）
            Check(workspace.Apply(new SetNoteCompletionChange(idTodayC, false)).Succeeded, "reopen C for AC3");
            SettleLayout(main);
            SettleWindow(floating);

            var rawOrderBeforeRace = workspace.Snapshot.Settings.Notes.Select(n => n.Id).ToArray();
            var displayOrderBeforeRace = workspace.Snapshot.AllNotes.Select(n => n.Id).ToArray();
            var noteBBeforeRace = workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayB);
            Check(!workspace.Snapshot.Settings.ReminderStates.ContainsKey(raceRule.Id),
                "AC3 前置：弹窗打开前同日乙的提醒规则尚未送达");

            // 1) 确认框打开期间：真实提醒到点送达并设置稍后（改变 ReminderRuleState）-> 确认提交 -> 写失败重试撤销 -> 精确恢复提交时刻快照与原顺序！
            ReminderRuleState? commitTimeRaceState = null;
            main.Activate();
            var delBtnTodayB = FindMainDeleteButton(activeNoteRows, idTodayB);
            ObserveConfirmationDialog(main, dialog =>
            {
                SettleWindow(dialog);
                // 确认框打开期间推进时钟到 16:35 并真实派发提醒 + 稍后 10 分钟，改变 ReminderRuleState
                clock.UtcNow = BaseUtc.AddMinutes(5);
                coordinator.Tick(clock.UtcNow);
                var deliveredInModal = WindowValidationInput.WaitUntil(
                    dialog.Dispatcher,
                    () => workspace.Snapshot.Settings.ReminderStates.ContainsKey(raceRule.Id),
                    1000);
                Check(deliveredInModal, "AC3: 确认框打开期间真实派发提醒未写入 ReminderStates");
                var snoozeRes = workspace.SnoozeReminder(
                    ReminderSourceKind.Note,
                    idTodayB,
                    raceRule.Id,
                    raceRule.FirstDueUtc,
                    ReminderSnoozeOption.TenMinutes,
                    null);
                Check(snoozeRes.Succeeded, $"AC3: 确认期间设置稍后失败：{snoozeRes.Error}");
                commitTimeRaceState = workspace.Snapshot.Settings.ReminderStates.GetValueOrDefault(raceRule.Id);
                WindowValidationInput.InvokeButton(dialog.ConfirmButton);
            }, () => WindowValidationInput.InvokeButton(delBtnTodayB));
            SettleLayout(main);
            SettleWindow(floating);
            Check(commitTimeRaceState is { LastDeliveredOccurrenceKey: not null, ActiveSnooze: not null } &&
                  !workspace.Snapshot.Settings.Notes.Any(n => n.Id == idTodayB) &&
                  !workspace.Snapshot.Settings.ReminderStates.ContainsKey(raceRule.Id) &&
                  mainUndoBtn.IsVisible,
                "AC3: 确认提交删除后须移除记录与提醒状态并在管理窗呈现撤销");

            // 注入磁盘写失败：撤销提交失败 -> 不耗用撤销载荷、保留计时语义、显示错误提示
            clock.UtcNow = clock.UtcNow.AddSeconds(4); // 剩余 6s
            var writesBeforeUndoFail = files.CommitCount;
            files.FailNextWrite = true;
            Click(main, mainUndoBtn);
            files.FailNextWrite = false;
            SettleLayout(main);
            Check(files.CommitCount == writesBeforeUndoFail &&
                  workspace.UndoOffer is { Surface: WorkspaceUndoSurface.Main } &&
                  mainUndoBtn.IsVisible &&
                  mainStatusText.Text.StartsWith("撤销失败：", StringComparison.Ordinal) &&
                  !workspace.Snapshot.Settings.Notes.Any(n => n.Id == idTodayB),
                $"AC3: 撤销写盘失败必须保留原撤销载荷与入口并显示错误（status='{mainStatusText.Text}', visible={mainUndoBtn.IsVisible}）");

            // 解除故障后在剩余时间内再次点击撤销 -> 成功恢复原顺序、标签、规则、提交时刻 ReminderRuleState 及下一次提醒时刻
            clock.UtcNow = clock.UtcNow.AddSeconds(5); // 共走 9s，仍在 10s 窗内
            workspace.ExpireUndoIfDue();
            Check(mainUndoBtn.IsVisible, "AC3: 撤销失败后计时语义保持，第 9 秒仍可重试");
            var writesBeforeUndoRetry = files.CommitCount;
            Click(main, mainUndoBtn);
            SettleLayout(main);
            SettleWindow(floating);
            var restoredNoteB = workspace.Snapshot.Settings.Notes.FirstOrDefault(n => n.Id == idTodayB);
            var restoredRaceState = workspace.Snapshot.Settings.ReminderStates.GetValueOrDefault(raceRule.Id);
            var nextDueAfterRestore = ReminderSchedule.GetNextDueUtc(
                workspace.Snapshot.Settings,
                restoredNoteB!,
                clock.UtcNow);
            var snoozeUntil = commitTimeRaceState!.ActiveSnooze!.SnoozeUntilUtc;
            var dueBeforeSnooze = workspace.GetDueReminderOccurrences(snoozeUntil.AddSeconds(-1))
                .Any(o => o.Rule.Id == raceRule.Id);
            var dueAtSnooze = workspace.GetDueReminderOccurrences(snoozeUntil)
                .Any(o => o.Rule.Id == raceRule.Id && o.ScheduledUtc == raceRule.FirstDueUtc);
            report.WriteLine($"AC3 race restore: rawMatch={workspace.Snapshot.Settings.Notes.Select(n => n.Id).SequenceEqual(rawOrderBeforeRace)} displayMatch={workspace.Snapshot.AllNotes.Select(n => n.Id).SequenceEqual(displayOrderBeforeRace)} snoozeRestored={restoredRaceState?.ActiveSnooze is not null} nextDue={nextDueAfterRestore:O} dueBeforeSnooze={dueBeforeSnooze} dueAtSnooze={dueAtSnooze}");
            Check(files.CommitCount == writesBeforeUndoRetry + 1 &&
                  restoredNoteB is not null &&
                  restoredNoteB.TagIds.SequenceEqual(noteBBeforeRace.TagIds) &&
                  restoredNoteB.ReminderRules.Select(r => r.Id).SequenceEqual(noteBBeforeRace.ReminderRules.Select(r => r.Id)) &&
                  workspace.Snapshot.Settings.Notes.Select(n => n.Id).SequenceEqual(rawOrderBeforeRace) &&
                  workspace.Snapshot.AllNotes.Select(n => n.Id).SequenceEqual(displayOrderBeforeRace) &&
                  restoredRaceState == commitTimeRaceState &&
                  nextDueAfterRestore == BaseUtc.AddMinutes(25) &&
                  !dueBeforeSnooze &&
                  dueAtSnooze &&
                  workspace.UndoOffer is null &&
                  !mainUndoBtn.IsVisible,
                "AC3: 解除写故障重试撤销必须按提交时刻快照精确恢复顺序、数量、标签、全部提醒规则与最新 ReminderRuleState 及下一次提醒时刻");

            // 2) 确认框打开期间目标已被外部删除：点击确认不复活、不产生无效撤销、保留失败提示
            var delBtnFuture = FindMainDeleteButton(activeNoteRows, idFuture);
            ObserveConfirmationDialog(main, dialog =>
            {
                SettleWindow(dialog);
                var extDeleted = workspace.Apply(new DeleteNoteChange(idFuture));
                Check(extDeleted.Succeeded, "AC3: 模拟确认框打开期间外部删除失败");
                WindowValidationInput.InvokeButton(dialog.ConfirmButton);
            }, () => WindowValidationInput.InvokeButton(delBtnFuture));
            SettleLayout(main);
            Check(!workspace.Snapshot.Settings.Notes.Any(n => n.Id == idFuture) &&
                  workspace.UndoOffer is null &&
                  !mainUndoBtn.IsVisible &&
                  mainStatusText.Text.StartsWith("删除失败：", StringComparison.Ordinal),
                $"AC3: 确认框打开期间目标被外部删除后，确认不得复活记录或产生无效撤销（status='{mainStatusText.Text}', offer={workspace.UndoOffer is not null}）");

            // 3) 单项列表完成撤销不补发过去遗漏周期（真实悬浮窗完成 + 暂停计时 + 跨多周期推进 + 撤销重开）
            clock.UtcNow = BaseUtc.AddMinutes(6); // 16:36:00 +08:00
            floating.Activate();
            SettleWindow(floating);
            var fCheckA = FindNoteCheckBox(floating, idTodayA);
            WindowValidationInput.RaisePreviewKey(fCheckA, Key.Enter);
            SettleWindow(floating);
            Check(workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayA).IsCompleted &&
                  floatingUndoBtn.IsVisible,
                "AC3: 悬浮窗完成同日甲前置成功");

            // 聚焦悬浮窗撤销按钮暂停 10 秒倒计时，并跨越 16:40(日历)、16:50(周期)、17:05(周期)
            floatingUndoBtn.Focus();
            SettleWindow(floating);
            clock.UtcNow = BaseUtc.AddMinutes(37); // 17:07:00 +08:00
            workspace.ExpireUndoIfDue();
            Check(floatingUndoBtn.IsVisible, "AC3: 聚焦悬浮窗撤销按钮跨越 31 分钟仍暂停有效");

            Click(floating, floatingUndoBtn);
            SettleWindow(floating);
            SettleLayout(main);
            var dueNowAfterSingleUndo = workspace.GetDueReminderOccurrences(clock.UtcNow)
                .Where(o => o.Rule.Id is "c404-repeat" or "c404-cal" or "c404-once")
                .ToArray();
            var nextRepeatAfterSingleUndo = ReminderSchedule.GetNextDueUtc(
                workspace.Snapshot.Settings,
                workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayA) with { ReminderRules = [repeatRule] },
                clock.UtcNow);
            var nextOnceAfterSingleUndo = ReminderSchedule.GetNextDueUtc(
                workspace.Snapshot.Settings,
                workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayA) with { ReminderRules = [futureOnceRule] },
                clock.UtcNow);
            report.WriteLine($"AC3 single complete undo: dueNow={dueNowAfterSingleUndo.Length} nextRepeat={nextRepeatAfterSingleUndo:O} nextOnce={nextOnceAfterSingleUndo:O}");
            Check(!workspace.Snapshot.Settings.Notes.Single(n => n.Id == idTodayA).IsCompleted &&
                  dueNowAfterSingleUndo.Length == 0 &&
                  workspace.Snapshot.Settings.ReminderStates[repeatRule.Id].HandledThroughUtc == BaseUtc.AddMinutes(35) &&
                  workspace.Snapshot.Settings.ReminderStates[calendarRule.Id].HandledThroughUtc == BaseUtc.AddMinutes(10) &&
                  nextRepeatAfterSingleUndo == BaseUtc.AddMinutes(50) &&
                  nextOnceAfterSingleUndo == futureOnceRule.ScheduledUtc,
                $"AC3: 单项列表完成撤销只能重开便签并保留严格未来发生，绝不得补发历史遗漏周期（dueNow={dueNowAfterSingleUndo.Length}, nextRepeat={nextRepeatAfterSingleUndo}）");

            report.WriteLine($"paletteBefore={paletteBefore} failures={failures.Count}");
            foreach (var failure in failures)
            {
                report.WriteLine("FAIL: " + failure);
            }
            report.Flush();

            return failures.Count == 0
                ? (true, $"404 passed; captures={output.FullName}")
                : (false, string.Join(" | ", failures));
        }
        catch (Exception ex)
        {
            report?.WriteLine($"EXCEPTION: {ex}");
            report?.Flush();
            return (false, $"exception: {ex.GetType().Name}: {ex.Message} | {ex.StackTrace}");
        }
        finally
        {
            Mouse.Capture(null);
            Keyboard.ClearFocus();
            animationsEnabled?.Dispose();
            coordinator?.Dispose();
            if (floating is not null)
            {
                floating.Close();
                WindowValidationInput.Pump(floating.Dispatcher);
            }

            if (main is not null)
            {
                PopupMotionBehavior.Close(main.TagManagerPopup, immediate: true);
                PopupMotionBehavior.Close(main.PreferencesPopup, immediate: true);
                PopupMotionBehavior.Close(main.FilterPopup, immediate: true);
                main.Close();
                WindowValidationInput.Pump(main.Dispatcher);
            }

            theme.Apply();
            report?.WriteLine($"paletteAfter={CountPaletteChangedSubscribers()}");
            report?.Flush();
            report?.Dispose();
            DeleteSettingsFiles(path);
            if (File.Exists(path + ".jsonl"))
            {
                File.Delete(path + ".jsonl");
            }
        }
    }

    private static NoteCompletionExit? FindExitAdorner(FrameworkElement viewport) =>
        AdornerLayer.GetAdornerLayer(viewport)?.GetAdorners(viewport)?.OfType<NoteCompletionExit>().SingleOrDefault();

    private static CheckBox FindNoteCheckBox(Window window, string noteId)
    {
        var matches = VisualDescendants<CheckBox>(window)
            .Where(c => c.IsVisible && string.Equals(c.Tag as string, noteId, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (matches.Length == 1)
        {
            return matches[0];
        }

        var visibleIds = string.Join(",", VisualDescendants<CheckBox>(window)
            .Where(c => c.IsVisible && c.Tag is string)
            .Select(c => (string)c.Tag));
        throw new InvalidOperationException(
            $"FindNoteCheckBox({window.GetType().Name}, {noteId}) matched {matches.Length}; visibleTags=[{visibleIds}]; focused={Keyboard.FocusedElement?.GetType().Name}");
    }

    private static FrameworkElement FindContainingCard(Window window, CheckBox check) =>
        VisualDescendants<Border>(window).First(b =>
            b.Child is Grid grid && grid.Children.Contains(check));

    private static Button FindMainDeleteButton(StackPanel rows, string recordId) =>
        VisualDescendants<Button>(rows).Single(b =>
            b.IsVisible &&
            string.Equals(b.Content?.ToString(), "删除", StringComparison.Ordinal) &&
            string.Equals(b.Tag as string, recordId, StringComparison.OrdinalIgnoreCase));

    private static Button FindFloatingOverflowTrigger(FloatingWindow floating, string noteId) =>
        VisualDescendants<Button>(floating.FloatingRows).Single(b =>
            b.IsVisible &&
            string.Equals(b.Tag as string, noteId, StringComparison.OrdinalIgnoreCase));

    private static void SelectMainNoteRow(MainWindow main, StackPanel activeRows, string noteId)
    {
        var card = VisualDescendants<NoteSelectionCard>(activeRows).Single(c =>
            c.IsVisible && string.Equals(c.Tag as string, noteId, StringComparison.OrdinalIgnoreCase));
        main.Activate();
        Keyboard.Focus(card);
        WindowValidationInput.RaisePreviewKey(card, Key.Space, ModifierKeys.Control);
        SettleLayout(main);
    }

    private static void DriveFloatingOverflowDelete(FloatingWindow floating, string noteId, bool confirm)
    {
        var trigger = FindFloatingOverflowTrigger(floating, noteId);
        Keyboard.Focus(trigger);
        SettleWindow(floating);
        WindowValidationInput.RaiseKey(trigger, Key.Enter);
        SettleWindow(floating);
        var menu = floating.FindActiveNoteOverflowMenu()
            ?? throw new InvalidOperationException("悬浮窗溢出菜单未打开。");
        var deleteItem = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "删除"));
        ValidationExercises.QueueConfirmationDialogResponse(floating, confirm);
        using (WindowValidationInput.AcquireContextMenuInputForValidation(menu))
        {
            deleteItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, deleteItem));
        }

        SettleWindow(floating);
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
                    if (dialog.IsVisible)
                    {
                        dialog.Close();
                    }
                }

                return;
            }

            if (attempts >= 120)
            {
                timer.Stop();
                capturedError = new TimeoutException("等待删除确认框打开超时。");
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

        if (capturedError is not null)
        {
            throw capturedError;
        }

        if (!inspected)
        {
            throw new InvalidOperationException("触发删除后未弹出确认框。");
        }
    }

    private static void PressKeyOnDialog(Window dialog, Button button, Key key)
    {
        var source = PresentationSource.FromVisual(button)
            ?? throw new InvalidOperationException("确认框按钮缺少 PresentationSource。");
        foreach (var routed in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.PreviewKeyUpEvent })
        {
            InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
            {
                RoutedEvent = routed,
                Source = button
            });
            WindowValidationInput.Pump(dialog.Dispatcher);
            if (!dialog.IsVisible)
            {
                break;
            }
        }
    }

    private static bool SendRealCtrlZ(TextBox box)
    {
        if (WindowValidationInput.RaisePreviewKey(box, Key.Z, ModifierKeys.Control))
        {
            return false;
        }

        if (!box.CanUndo ||
            !ApplicationCommands.Undo.InputGestures.OfType<KeyGesture>()
                .Any(g => g.Key == Key.Z && g.Modifiers == ModifierKeys.Control) ||
            !ApplicationCommands.Undo.CanExecute(null, box))
        {
            return false;
        }

        ApplicationCommands.Undo.Execute(null, box);
        WindowValidationInput.Pump(box.Dispatcher);
        return true;
    }

    private static void PressAndReleaseOutside(Window window, FrameworkElement button, FrameworkElement root)
    {
        var source = PresentationSource.FromVisual(button) as HwndSource
            ?? throw new InvalidOperationException("指针移出验证缺少 HwndSource。");
        var inside = ToClientPoint(source, button, root, button.RenderSize.Width / 2, button.RenderSize.Height / 2);
        var outside = ToClientPoint(source, button, root, -36, -36);
        var saved = new byte[256];
        var hasSaved = GetKeyboardState(saved);
        var keys = hasSaved ? (byte[])saved.Clone() : new byte[256];
        SetCapture(source.Handle);
        try
        {
            SendMessage(source.Handle, WmMouseMove, IntPtr.Zero, PackPoint(inside));
            keys[1] = 0x80;
            SetKeyboardState(keys);
            SendMessage(source.Handle, WmLButtonDown, MkLButton, PackPoint(inside));
            WindowValidationInput.Pump(window.Dispatcher);
            SendMessage(source.Handle, WmMouseMove, MkLButton, PackPoint(outside));
            keys[1] = 0;
            SetKeyboardState(keys);
            SendMessage(source.Handle, WmLButtonUp, IntPtr.Zero, PackPoint(outside));
            WindowValidationInput.Pump(window.Dispatcher);
        }
        finally
        {
            Mouse.Capture(null);
            if (hasSaved)
            {
                SetKeyboardState(saved);
            }

            if (GetCapture() == source.Handle)
            {
                ReleaseCapture();
            }

            SendMessage(source.Handle, WmMouseLeave, IntPtr.Zero, IntPtr.Zero);
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    private static (int X, int Y) ToClientPoint(HwndSource source, FrameworkElement element, FrameworkElement root, double localX, double localY)
    {
        var dip = element.TransformToAncestor(root).Transform(new Point(localX, localY));
        var matrix = source.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
        var device = matrix.Transform(dip);
        return ((int)Math.Round(device.X), (int)Math.Round(device.Y));
    }

    private static IntPtr PackPoint((int X, int Y) p) =>
        new((p.Y << 16) | (p.X & 0xFFFF));

    private static void RaiseRepeatKey(UIElement target, Key key, ModifierKeys modifiers = ModifierKeys.None)
    {
        var source = PresentationSource.FromVisual(target);
        if (source is null)
        {
            return;
        }

        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
            Source = target
        };
        typeof(KeyEventArgs).GetField("_isRepeat", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(args, true);
        using (MainShortcutInput.InjectModifiers(args, modifiers))
        {
            target.RaiseEvent(args);
        }
    }

    private static void RaiseMouseEvent(UIElement element, RoutedEvent routedEvent)
    {
        element.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
        {
            RoutedEvent = routedEvent,
            Source = element
        });
    }

    private static double DisplacementY(FrameworkElement element, ScrollViewer viewport)
    {
        var total = 0d;
        for (DependencyObject? current = element;
             current is not null && !ReferenceEquals(current, viewport);
             current = VisualTreeHelper.GetParent(current))
        {
            if (current is FrameworkElement { RenderTransform: TranslateTransform translate })
            {
                total += translate.Y;
            }
        }

        return total;
    }

    private static ScaleTransform? FindScale(FrameworkElement element) =>
        element.RenderTransform is ScaleTransform direct
            ? direct
            : element.RenderTransform is TransformGroup group
                ? group.Children.OfType<ScaleTransform>().LastOrDefault()
                : null;

    private static bool RectClose(Rect a, Rect b) =>
        Math.Abs(a.Left - b.Left) <= 0.05 &&
        Math.Abs(a.Top - b.Top) <= 0.05 &&
        Math.Abs(a.Width - b.Width) <= 0.05 &&
        Math.Abs(a.Height - b.Height) <= 0.05;

    private static bool IsHitReachable(FrameworkElement root, FrameworkElement target)
    {
        var box = Bounds(target, root);
        if (box.Width <= 0 || box.Height <= 0)
        {
            return false;
        }

        var hit = root.InputHitTest(new Point(box.Left + box.Width / 2, box.Top + box.Height / 2)) as DependencyObject;
        return hit is not null && (ReferenceEquals(hit, target) || target.IsAncestorOf(hit));
    }

    private static bool AlphaAvoidsLayer(SilentDecorativeImage layer, FrameworkElement root, Rect rectInRoot, byte threshold)
    {
        if (!layer.IsVisible)
        {
            return true;
        }

        var layerBounds = Bounds(layer, root);
        var overlap = Rect.Intersect(layerBounds, rectInRoot);
        if (overlap.IsEmpty || overlap.Width <= 0 || overlap.Height <= 0)
        {
            return true;
        }

        if (layer.Source is not BitmapSource source || source.PixelWidth <= 0 || source.PixelHeight <= 0)
        {
            return false;
        }

        var converted = source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var stride = converted.PixelWidth * 4;
        var pixels = new byte[stride * converted.PixelHeight];
        converted.CopyPixels(pixels, stride, 0);

        var scaleX = converted.PixelWidth / Math.Max(1.0, layerBounds.Width);
        var scaleY = converted.PixelHeight / Math.Max(1.0, layerBounds.Height);
        var x0 = Math.Clamp((int)Math.Floor((overlap.Left - layerBounds.Left) * scaleX), 0, converted.PixelWidth);
        var x1 = Math.Clamp((int)Math.Ceiling((overlap.Right - layerBounds.Left) * scaleX), 0, converted.PixelWidth);
        var y0 = Math.Clamp((int)Math.Floor((overlap.Top - layerBounds.Top) * scaleY), 0, converted.PixelHeight);
        var y1 = Math.Clamp((int)Math.Ceiling((overlap.Bottom - layerBounds.Top) * scaleY), 0, converted.PixelHeight);
        for (var y = y0; y < y1; y++)
        {
            for (var x = x0; x < x1; x++)
            {
                if (pixels[y * stride + x * 4 + 3] >= threshold)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static int CountPaletteChangedSubscribers()
    {
        var field = typeof(ApplicationTheme).GetField(
            nameof(ApplicationTheme.PaletteChanged),
            BindingFlags.Static | BindingFlags.NonPublic);
        return field?.GetValue(null) is Delegate multicast
            ? multicast.GetInvocationList().Length
            : 0;
    }

    private static void Click(Window window, ButtonBase button)
    {
        if (button is Button b)
        {
            WindowValidationInput.InvokeButton(b);
        }
        else
        {
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        SettleWindow(window);
    }

    private static void SettleWindow(Window window)
    {
        window.UpdateLayout();
        WindowValidationInput.Pump(window.Dispatcher);
        window.UpdateLayout();
    }

    private static void CaptureAtDpi(FrameworkElement root, string directory, string id, double dpi)
    {
        if (!ValidationReport.ShouldCaptureAuxiliaryEvidence()) return;
        var scale = dpi / 96.0;
        var shot = new RenderTargetBitmap(
            Math.Max(1, (int)Math.Round(root.ActualWidth * scale)),
            Math.Max(1, (int)Math.Round(root.ActualHeight * scale)),
            dpi,
            dpi,
            PixelFormats.Pbgra32);
        shot.Render(root);
        using var file = File.Create(Path.Combine(directory, id + ".png"));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(shot));
        encoder.Save(file);
    }

    private static void CaptureElementAtDpi(FrameworkElement element, string directory, string id, double dpi)
    {
        if (!ValidationReport.ShouldCaptureAuxiliaryEvidence()) return;
        element.UpdateLayout();
        var scale = dpi / 96.0;
        var w = Math.Max(1, (int)Math.Round(element.ActualWidth * scale));
        var h = Math.Max(1, (int)Math.Round(element.ActualHeight * scale));
        var shot = new RenderTargetBitmap(w, h, dpi, dpi, PixelFormats.Pbgra32);
        shot.Render(element);
        using var file = File.Create(Path.Combine(directory, id + ".png"));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(shot));
        encoder.Save(file);
    }

    private static void CaptureWindowAtDpi(Window window, string directory, string id, double dpi)
    {
        if (!ValidationReport.ShouldCaptureAuxiliaryEvidence()) return;
        var visualRoot = VisualTreeHelper.GetChildrenCount(window) > 0
            ? VisualTreeHelper.GetChild(window, 0) as FrameworkElement ?? window
            : window;
        var width = Math.Max(1, visualRoot.ActualWidth > 0 ? visualRoot.ActualWidth : window.ActualWidth);
        var height = Math.Max(1, visualRoot.ActualHeight > 0 ? visualRoot.ActualHeight : window.ActualHeight);
        var scale = dpi / 96.0;
        var shot = new RenderTargetBitmap(
            Math.Max(1, (int)Math.Round(width * scale)),
            Math.Max(1, (int)Math.Round(height * scale)),
            dpi,
            dpi,
            PixelFormats.Pbgra32);
        shot.Render(visualRoot);
        using var file = File.Create(Path.Combine(directory, id + ".png"));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(shot));
        encoder.Save(file);
    }

    private static TagRecord CreateTag(DesktopWorkspace workspace, string name, string color)
    {
        var result = workspace.Apply(new CreateTagChange(name, color));
        if (!result.Succeeded || result.CreatedTag is null)
        {
            throw new InvalidOperationException($"创建测试标签 {name} 失败：{result.Error}");
        }

        return result.CreatedTag;
    }

    private static MainWindow CreateMainWindow(
        DesktopWorkspace workspace,
        HolidayCalendar calendar,
        DiagnosticLogger logger,
        string assetRoot) =>
        new(workspace, logger, assetRoot)
        {
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20_000,
            Top = -20_000,
            Opacity = 0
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
            Left = -20_000,
            Top = -20_000,
            Opacity = 0
        };

    private sealed class NoopManagerHost : IManagerWorkspaceHost
    {
        public void Reveal(WorkspaceKind workspace) { }
        public void RevealPreferences(WorkspaceKind workspace) { }
        public bool RevealNoteEditor(string noteId) => false;
    }

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }

    private sealed class RecordingFaultFileOperations(string settingsPath) : ISettingsFileOperations
    {
        private static readonly UTF8Encoding Utf8NoBom = new(false);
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
