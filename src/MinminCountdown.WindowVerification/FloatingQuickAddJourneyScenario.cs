using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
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
using WpfCalendar = System.Windows.Controls.Calendar;

namespace MinminCountdown.WindowVerification;

// #399（22 悬浮窗快速新增与错误后继续填写）+ #394（浮窗同页实时改名/改色渲染签名刷新）独立行为与 144 DPI 实拍验收场景。
internal static class FloatingQuickAddJourneyScenario
{
    private static readonly DateTimeOffset DuskNowUtc = new(2030, 7, 17, 8, 31, 0, TimeSpan.Zero);

    internal static void Run(ApplicationTheme theme)
    {
        var failures = new List<string>();
        var rootDir = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), $"MinminCountdown-floating-quickadd-399-{Guid.NewGuid():N}")).FullName;
        var settingsPath = Path.Combine(rootDir, "settings.json");
        var diagnosticPath = Path.Combine(rootDir, "application.jsonl");
        var captureFolder = Directory.CreateDirectory(Path.Combine(
            Environment.CurrentDirectory,
            "logs",
            "ui-captures",
            $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfff}-issue399")).FullName;

        MainWindow? main = null;
        FloatingWindow? floating = null;
        HolidayCalendar? calendar = null;
        try
        {
            var clock = new MutableClock(DuskNowUtc);
            var files = new RecordingFaultFileOperations(settingsPath);
            var store = new SettingsStore(fileOperations: files, clock: clock);

            var lifeTag = new TagRecord("tag-life", "生活", "#FEF5DC");
            var workTag = new TagRecord("tag-work", "工作", "#FBAE90");
            var tripTag = new TagRecord("tag-trip", "旅行", "#F9DFDB");
            var musicTag = new TagRecord("tag-music", "音乐", "#FFF7E8");

            var seed = new CountdownSettings(
                Array.Empty<CountdownRecord>(),
                [
                    new NoteRecord(
                        "seed-sea",
                        "去看海，记得带上胶片相机。",
                        "2030-07-19",
                        false,
                        [lifeTag.Id],
                        [new AbsoluteOnceReminderRule("seed-rem", DuskNowUtc.AddDays(1))]),
                    new NoteRecord(
                        "seed-photo",
                        "回家路上取冲洗好的照片。",
                        "2030-07-17",
                        false,
                        [workTag.Id],
                        Array.Empty<ReminderRule>())
                ],
                [lifeTag, workTag, tripTag, musicTag],
                new CountdownPreferences("Second", 4910.04m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)));
            store.Save(settingsPath, seed);

            var workspace = DesktopWorkspace.Load(settingsPath, store);
            var cacheDir = Directory.CreateDirectory(Path.Combine(rootDir, "holiday-cache"));
            File.WriteAllText(
                Path.Combine(cacheDir.FullName, "2030.json"),
                FloatingIssue366CountdownScenario.BuildWeekdayCalendarJson(2030));

            calendar = new HolidayCalendar(
                rootDir,
                static (_, _) => Task.FromException<string>(new System.Net.Http.HttpRequestException("fixture offline")));
            var calLoad = calendar.RefreshAsync(DuskNowUtc, CancellationToken.None);
            Check(failures, "隔离日历加载完成",
                WindowValidationInput.WaitUntil(Application.Current.Dispatcher, () => calLoad.IsCompletedSuccessfully, 5000) &&
                calendar.State == "Ready");

            var logger = new DiagnosticLogger(diagnosticPath);
            main = new MainWindow(workspace, calendar, logger, AppContext.BaseDirectory);
            floating = new FloatingWindow(workspace, calendar, main, AppContext.BaseDirectory, deferAssets: false, diagnostics: logger);
            PrepareOffscreen(main);
            PrepareOffscreen(floating);
            main.Show();
            ShowAndWaitFirstFrame(floating);
            floating.UpdateTime(DuskNowUtc);
            floating.ShowWorkspace(WorkspaceKind.Notes);
            Settle(floating);

            // 遮罩底栏收入以匹配稿 06 视觉口径。
            ActivateForKeyboard(floating);
            WindowValidationInput.RaiseKey(floating.FloatingIncome, Key.Space);
            Settle(floating);

            VerifyLiveTagRenameAndRecolorOnSameNotesTab(floating, workspace, lifeTag, failures);
            VerifyAc1DuskPaletteFilterInitSubFlowsAndMotion(
                floating, workspace, theme, clock, lifeTag, workTag, tripTag, captureFolder, failures);
            VerifyAc2PinnedControlsScrollShortcutsAndErrorRetention(
                floating, workspace, files, clock, lifeTag, workTag, tripTag, captureFolder, failures);
            VerifyAc3CancelSingleSubmitCrossWindowAndFilterRetention(
                floating, main, workspace, files, store, settingsPath, clock, lifeTag, workTag, tripTag, captureFolder, failures);

            File.WriteAllLines(
                Path.Combine(captureFolder, "issue399-captures.txt"),
                [
                    $"dpi={VisualTreeHelper.GetDpi(floating.TaskWrap).PixelsPerInchX}x{VisualTreeHelper.GetDpi(floating.TaskWrap).PixelsPerInchY}",
                    "06-quick-add-initial.png",
                    "06-quick-add-long-scrolled.png",
                    "06-quick-add-error-pinned.png",
                    "06-quick-add-reopened-clean.png",
                    "06-quick-add-high-contrast.png"
                ]);

            if (failures.Count > 0)
            {
                throw new InvalidOperationException("#399 悬浮快速新增旅程验收失败：" + string.Join(" | ", failures));
            }
        }
        finally
        {
            if (floating is not null)
            {
                floating.FloatingTags.IsPopupOpen = false;
                floating.FloatingNoteDate.IsDropDownOpen = false;
                floating.SetQuickAddExpanded(false, immediate: true);
                floating.Close();
                WindowValidationInput.Pump(floating.Dispatcher);
            }

            if (main is not null)
            {
                main.Close();
                WindowValidationInput.Pump(main.Dispatcher);
            }

            calendar?.Dispose();
            theme.Apply();
            try
            {
                if (Directory.Exists(rootDir))
                {
                    Directory.Delete(rootDir, recursive: true);
                }
            }
            catch
            {
            }
        }
    }

    // #394 附带修复：悬浮窗停留在便签页时，主窗实时改名或改色必须立即刷新悬浮窗便签芯片（无需切页或重开）。
    private static void VerifyLiveTagRenameAndRecolorOnSameNotesTab(
        FloatingWindow floating,
        DesktopWorkspace workspace,
        TagRecord lifeTag,
        ICollection<string> failures)
    {
        var rows = floating.FloatingRows;
        var chipBefore = FindTagChip(rows, lifeTag.Id);
        Check(failures, "#394 同页改名改色前浮窗便签芯片显示原名与原色",
            chipBefore is not null &&
            ReadChipText(chipBefore) == "# 生活" &&
            BrushColorEquals(chipBefore.Background, ParseColor("#FEF5DC")));

        var renameRes = workspace.Apply(new RenameTagChange(lifeTag.Id, "海边日常", "#FBAE90"));
        Settle(floating);
        var chipRenamed = FindTagChip(rows, lifeTag.Id);
        Check(failures, $"#394 停留在浮窗便签页时改名+改色必须立即刷新芯片（无需切页/重开）：text='{ReadChipText(chipRenamed)}', bg={chipRenamed?.Background}",
            renameRes.Succeeded &&
            floating.FloatingNotesButton.IsChecked == true &&
            chipRenamed is not null &&
            ReadChipText(chipRenamed) == "# 海边日常" &&
            BrushColorEquals(chipRenamed.Background, ParseColor("#FBAE90")));

        // 单独仅改色（不改名）同样必须立即刷新芯片颜色。
        var recolorOnlyRes = workspace.Apply(new RenameTagChange(lifeTag.Id, "海边日常", "#F9DFDB"));
        Settle(floating);
        var chipRecolored = FindTagChip(rows, lifeTag.Id);
        Check(failures, $"#394 停留在浮窗便签页时仅改色必须立即刷新芯片颜色：bg={chipRecolored?.Background}",
            recolorOnlyRes.Succeeded &&
            chipRecolored is not null &&
            BrushColorEquals(chipRecolored.Background, ParseColor("#F9DFDB")));

        // 还原标签名与颜色，确认再次实时生效。
        var restoreRes = workspace.Apply(new RenameTagChange(lifeTag.Id, lifeTag.Name, lifeTag.Color));
        Settle(floating);
        var chipRestored = FindTagChip(rows, lifeTag.Id);
        Check(failures, "#394 还原标签名色后浮窗同页立即恢复",
            restoreRes.Succeeded &&
            chipRestored is not null &&
            ReadChipText(chipRestored) == "# 生活" &&
            BrushColorEquals(chipRestored.Background, ParseColor("#FEF5DC")));
    }

    private static void VerifyAc1DuskPaletteFilterInitSubFlowsAndMotion(
        FloatingWindow floating,
        DesktopWorkspace workspace,
        ApplicationTheme theme,
        MutableClock clock,
        TagRecord lifeTag,
        TagRecord workTag,
        TagRecord tripTag,
        string captureFolder,
        ICollection<string> failures)
    {
        var root = floating.TaskWrap;
        var noteEntry = floating.FloatingNoteEntry;
        var topShell = floating.FloatingQuickAddTopShell;
        var shortMarker = floating.FloatingQuickAddShortMarker;
        var scroller = floating.FloatingNotesCommandScroller;
        var noteText = floating.FloatingNoteText;
        var notePlaceholder = floating.FloatingNoteTextPlaceholder;
        var noteDate = floating.FloatingNoteDate;
        var manageRules = floating.FloatingManageReminderRules;
        var manageRulesText = floating.FloatingManageReminderRulesText;
        var rulesSummary = floating.FloatingReminderRulesSummary;
        var tags = floating.FloatingTags;
        var addButton = floating.FloatingAddNote;
        var addToggle = floating.FloatingAddNoteToggle;

        // 1. 以「生活」筛选进入快速新增：应自动按当前筛选标签初始化。
        workspace.ApplyFilter(workspace.Snapshot.Filter with
        {
            SelectedTagIds = Array.AsReadOnly([lifeTag.Id])
        });
        Settle(floating);

        Click(addToggle, floating);
        Settle(floating);

        var expectedPearl = RequiredColor("PearlBrush");
        var expectedRule = RequiredColor("FloatingCoastRuleBrush");
        var expectedEnamelBase = RequiredColor("EnamelBaseBrush");
        var expectedDuskInk = RequiredColor("DuskInkBrush");
        var expectedMuted = RequiredColor("MainCoastMutedBrush");
        var expectedLavender = RequiredColor("LavenderMistBrush");
        var expectedField = RequiredColor("MainCoastFieldBrush");

        Check(failures, $"AC1: 暮蓝珠光外壳与短标接入暮蓝语义（bg={noteEntry.Background}, border={noteEntry.BorderBrush}, top={topShell.Background}, marker={shortMarker.Background}）",
            noteEntry.IsVisible &&
            BrushColorEquals(noteEntry.Background, expectedPearl) &&
            BrushColorEquals(noteEntry.BorderBrush, expectedRule) &&
            BrushColorEquals(topShell.Background, expectedPearl) &&
            BrushColorEquals(shortMarker.Background, expectedEnamelBase));

        Check(failures, $"AC1: 暮蓝输入、占位、次级按钮与靛蓝主按钮配色及对比度达标（textFg={noteText.Foreground}, addBg={addButton.Background}, rulesBg={manageRules.Background}, tagsBg={tags.PopupTrigger.Background}）",
            BrushColorEquals(noteText.Background, expectedPearl) &&
            BrushColorEquals(noteText.BorderBrush, expectedField) &&
            BrushColorEquals(noteText.Foreground, expectedDuskInk) &&
            BrushColorEquals(notePlaceholder.Foreground, expectedMuted) &&
            BrushColorEquals(noteDate.Background, expectedPearl) &&
            BrushColorEquals(noteDate.Foreground, expectedDuskInk) &&
            BrushColorEquals(manageRules.Background, expectedLavender) &&
            BrushColorEquals(manageRules.Foreground, expectedDuskInk) &&
            BrushColorEquals(tags.PopupTrigger.Background, expectedLavender) &&
            BrushColorEquals(tags.PopupTrigger.Foreground, expectedDuskInk) &&
            addButton.Background is LinearGradientBrush &&
            BrushColorEquals(addButton.BorderBrush, expectedEnamelBase) &&
            ApplicationTheme.MeetsContrast(addButton.Background, addButton.Foreground, 5.1) &&
            ApplicationTheme.MeetsContrast(noteText.Background, noteText.Foreground, 4.5) &&
            ApplicationTheme.MeetsContrast(manageRules.Background, manageRules.Foreground, 4.5));

        var entryBounds = Bounds(noteEntry, root);
        var headerBounds = Bounds(floating.FloatingHeaderSurface, root);
        var cinnamorollBounds = new Rect(202, 3, 115.5, 62.5);
        var kuromiFaceBounds = new Rect(424, 225, 76, 68);
        var melodyFaceBounds = new Rect(24, 225, 72, 68);
        var entryCenter = (entryBounds.Left + entryBounds.Right) / 2.0;
        Check(failures, $"AC1: 快速新增在 520x390 壳内相对 x=260 居中、不越界且不遮挡页头/玉桂狗/玩偶脸部（entry={entryBounds}, center={entryCenter:F2}, header={headerBounds}）",
            Math.Abs(entryCenter - 260.0) <= 1.0 &&
            entryBounds.Left >= 99.0 &&
            entryBounds.Right <= 421.5 &&
            entryBounds.Top >= headerBounds.Bottom - 0.5 &&
            entryBounds.Bottom <= 366 &&
            !entryBounds.IntersectsWith(kuromiFaceBounds) &&
            !entryBounds.IntersectsWith(melodyFaceBounds) &&
            !entryBounds.IntersectsWith(cinnamorollBounds));

        Check(failures, $"AC1: 打开新增时自动按当前筛选标签初始化（selected=[{string.Join(",", tags.SelectedTagIds)}], summary='{tags.SummaryText}'）",
            tags.SelectedTagIds.SetEquals([lifeTag.Id]) &&
            tags.SummaryText == "生活");

        Capture144Dpi(floating, noteText, captureFolder, "06-quick-add-initial");

        // 2. Enter 换行 + 7x6 日历改日期 + 标签多选 0/1/2/3+ 摘要 + 独立 ReminderRulesEditorWindow 返填，全程保留原草稿。
        ActivateForKeyboard(floating);
        Keyboard.Focus(noteText);
        noteText.Text = "记得给相机电池充电。";
        noteText.CaretIndex = noteText.Text.Length;
        Settle(floating);
        var countBeforeEnter = workspace.Snapshot.Settings.Notes.Count;
        var enterConsumedByWindow = WindowValidationInput.RaisePreviewKey(noteText, Key.Enter, ModifierKeys.None);
        EditingCommands.EnterLineBreak.Execute(null, noteText);
        noteText.SelectedText = "顺路取回冲洗好的胶卷。";
        Settle(floating);
        var expectedDraftBody = noteText.Text;
        Check(failures, "AC1/AC2: 正文按 Enter 换行不提交",
            !enterConsumedByWindow &&
            expectedDraftBody.Contains('\n', StringComparison.Ordinal) &&
            workspace.Snapshot.Settings.Notes.Count == countBeforeEnter);

        // 打开 7x6 日历选择明天日期，返回后正文与标签完整保留。
        var chosenDate = workspace.Snapshot.BeijingNow.Date.AddDays(1);
        noteDate.IsDropDownOpen = true;
        Settle(floating);
        var calendarPopup = PickerTemplateParts.GetCalendar(noteDate);
        var dayButtons = calendarPopup is null
            ? Array.Empty<CalendarDayButton>()
            : VisualDescendants<CalendarDayButton>(calendarPopup).ToArray();
        Check(failures, $"AC1: 浮窗日期选择复用 7x6 日历（days={dayButtons.Length}）",
            calendarPopup is not null && dayButtons.Length == 42);
        noteDate.SelectedDate = chosenDate;
        noteDate.IsDropDownOpen = false;
        Settle(floating);
        Check(failures, "AC1: 从日历返回后正文与筛选标签完整保留",
            noteText.Text == expectedDraftBody &&
            noteDate.SelectedDate?.Date == chosenDate &&
            tags.SelectedTagIds.SetEquals([lifeTag.Id]));

        // 打开标签多选器验证 0/1/2/3+ 摘要规则并选择 3 个标签，返回后正文与日期完整保留。
        tags.IsPopupOpen = true;
        Settle(floating);
        Check(failures, "AC1: 标签多选器正常打开", tags.IsPopupOpen && tags.Popup.Child is Border);
        tags.SetSelection(Array.Empty<string>());
        var summary0 = tags.SummaryText;
        tags.SetSelection([lifeTag.Id]);
        var summary1 = tags.SummaryText;
        tags.SetSelection([lifeTag.Id, workTag.Id]);
        var summary2 = tags.SummaryText;
        tags.SetSelection([lifeTag.Id, workTag.Id, tripTag.Id]);
        var summary3 = tags.SummaryText;
        tags.IsPopupOpen = false;
        Settle(floating);
        Check(failures, $"AC1: 标签多选遵循 0/1/2/3+ 摘要规则且返回保留草稿（0='{summary0}', 1='{summary1}', 2='{summary2}', 3='{summary3}'）",
            summary0 == "选择标签" &&
            summary1 == "生活" &&
            summary2 == "生活、工作" &&
            summary3 == "生活 +2" &&
            noteText.Text == expectedDraftBody &&
            noteDate.SelectedDate?.Date == chosenDate);

        // 点击「提醒规则」：必须弹出独立子窗 ReminderRulesEditorWindow，绝不铺进 520x390 悬浮窗表面！
        var observedOwnedEditorWindow = false;
        var editorNotInsideFloatingTree = false;
        var ruleDue1 = clock.UtcNow.AddHours(3);
        var ruleDue2 = clock.UtcNow.AddDays(2);
        RunModalRuleEditor(floating, () => Click(manageRules, floating), editor =>
        {
            observedOwnedEditorWindow = ReferenceEquals(editor.Owner, floating) && editor.IsVisible;
            editorNotInsideFloatingTree = !VisualDescendants<DependencyObject>(floating.TaskWrap).Contains(editor);
            AddRuleInEditor(editor, ruleDue1);
            AddRuleInEditor(editor, ruleDue2);
            WindowValidationInput.InvokeButton(FindByAutomationId<Button>(editor, "AcceptReminderRulesButton"));
        }, failures, "AC1 新增两条提醒规则");
        Settle(floating);
        Check(failures, $"AC1: 提醒规则编辑器作为独立子窗弹出且返填 2 条规则同时保留正文/日期/标签（owned={observedOwnedEditorWindow}, separate={editorNotInsideFloatingTree}, btn='{manageRulesText.Text}', summary='{rulesSummary.Text}'）",
            observedOwnedEditorWindow &&
            editorNotInsideFloatingTree &&
            manageRulesText.Text == "提醒规则 2" &&
            rulesSummary.IsVisible &&
            rulesSummary.Text == "已配置 2 条提醒规则" &&
            noteText.Text == expectedDraftBody &&
            noteDate.SelectedDate?.Date == chosenDate &&
            tags.SelectedTagIds.SetEquals([lifeTag.Id, workTag.Id, tripTag.Id]));

        // 再次打开规则编辑器追加临时草稿后点「取消」，原 2 条待提交规则与正文/日期/标签保持不变。
        RunModalRuleEditor(floating, () => Click(manageRules, floating), editor =>
        {
            AddRuleInEditor(editor, clock.UtcNow.AddDays(5));
            WindowValidationInput.InvokeButton(FindByAutomationId<Button>(editor, "CancelReminderRulesButton"));
        }, failures, "AC1 规则编辑器取消草稿");
        Settle(floating);
        Check(failures, "AC1: 规则编辑器取消不改变原待提交规则且保留草稿",
            manageRulesText.Text == "提醒规则 2" &&
            rulesSummary.Text == "已配置 2 条提醒规则" &&
            noteText.Text == expectedDraftBody &&
            noteDate.SelectedDate?.Date == chosenDate &&
            tags.SelectedTagIds.SetEquals([lifeTag.Id, workTag.Id, tripTag.Id]));

        // 3. 系统高对比度往返：映射系统色、保留全部草稿，退出后恢复暮蓝珠光。
        var hcPalette = new ApplicationTheme.SystemContrastPalette(
            Colors.Black, Colors.White, Color.FromRgb(18, 22, 30), Colors.White, Colors.Yellow, Colors.Black, Colors.Silver);
        using (var hc = ApplicationTheme.OverrideHighContrastForValidation(true))
        {
            hc.ChangeColors(hcPalette);
            Settle(floating);
            Check(failures, "AC1: 系统高对比度下快速新增映射系统色且保留全部草稿",
                BrushColorEquals(noteEntry.Background, hcPalette.Window) &&
                BrushColorEquals(noteEntry.BorderBrush, hcPalette.WindowText) &&
                BrushColorEquals(noteText.Foreground, hcPalette.WindowText) &&
                BrushColorEquals(addButton.Background, hcPalette.Highlight) &&
                noteText.Text == expectedDraftBody &&
                noteDate.SelectedDate?.Date == chosenDate &&
                tags.SelectedTagIds.SetEquals([lifeTag.Id, workTag.Id, tripTag.Id]) &&
                manageRulesText.Text == "提醒规则 2");
            Capture144Dpi(floating, noteText, captureFolder, "06-quick-add-high-contrast");
        }
        theme.Apply();
        Settle(floating);
        Check(failures, "AC1: 退出高对比度后恢复暮蓝珠光与靛蓝主按钮且保留全部草稿",
            BrushColorEquals(noteEntry.Background, expectedPearl) &&
            BrushColorEquals(noteEntry.BorderBrush, expectedRule) &&
            BrushColorEquals(noteText.Foreground, expectedDuskInk) &&
            addButton.Background is LinearGradientBrush &&
            BrushColorEquals(addButton.BorderBrush, expectedEnamelBase) &&
            noteText.Text == expectedDraftBody &&
            manageRulesText.Text == "提醒规则 2");

        // 长正文 + 多标签 + 2 条规则滚动态：拍摄 144 DPI 实拍并核对仅字段区滚动、底栏固定不动。
        noteText.Text = "记得给相机电池充电，出发前再核对一轮海边行程清单：\r\n" + new string('胶', 45) + "\r\n顺路取回冲洗好的照片。";
        Settle(floating);
        var addBeforeScroll = Bounds(addButton, root);
        var cancelBeforeScroll = Bounds(addToggle, root);
        scroller.ScrollToBottom();
        Settle(floating);
        var addAfterScroll = Bounds(addButton, root);
        var cancelAfterScroll = Bounds(addToggle, root);
        Check(failures, "AC2: 长正文+多标签+多条规则滚到底时仅字段区滚动，底部添加与取消纹丝不动",
            scroller.ScrollableHeight > 0.5 &&
            scroller.VerticalOffset > 0.5 &&
            RectNear(addBeforeScroll, addAfterScroll) &&
            RectNear(cancelBeforeScroll, cancelAfterScroll));
        Capture144Dpi(floating, noteText, captureFolder, "06-quick-add-long-scrolled");

        // 4. 动效时序验收：180 ms 展开 / 130 ms 收起、可中断反向无跳变、键盘与减弱动画首帧直接到位且无活动时钟。
        Click(addToggle, floating);
        Settle(floating);

        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
        {
            theme.Apply();
            var expandDur = Application.Current.TryFindResource("MotionRevealExpandDuration") as Duration?;
            var collapseDur = Application.Current.TryFindResource("MotionRevealCollapseDuration") as Duration?;
            Check(failures, $"AC1: 展开/收起动效 token 必须为 180ms / 130ms（actual={expandDur}/{collapseDur}）",
                expandDur?.HasTimeSpan == true && Math.Abs(expandDur.Value.TimeSpan.TotalMilliseconds - 180) <= 0.01 &&
                collapseDur?.HasTimeSpan == true && Math.Abs(collapseDur.Value.TimeSpan.TotalMilliseconds - 130) <= 0.01);

            // 先直接以键盘 immediate 测目标高度与首帧直达。
            double targetHeight;
            ActivateForKeyboard(floating);
            Keyboard.Focus(addToggle);
            RaisePreviewKeyWithRepeat(addToggle, Key.Enter, ModifierKeys.None, isRepeat: false);
            var enterImmediate = false;
            _ = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 300, () =>
            {
                enterImmediate = IsExpandedFinal(noteEntry);
                return true;
            });
            targetHeight = noteEntry.ActualHeight;
            Check(failures, "AC1: 键盘 Enter 触发展开首帧立即到位且无活动时钟", enterImmediate && targetHeight > 0);

            // 键盘 Esc 收起同样首帧立即到位且无活动时钟。
            var escHandled = WindowValidationInput.RaisePreviewKey(floating, Key.Escape);
            var escImmediate = false;
            _ = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 300, () =>
            {
                escImmediate = noteEntry.Visibility == Visibility.Collapsed && !noteEntry.HasAnimatedProperties;
                return true;
            });
            Check(failures, "AC1/AC3: 键盘 Esc 收起首帧立即到位且无活动时钟", escHandled && escImmediate);

            // 指针展开 180ms -> 中途反向收起 130ms -> 中途再次展开 -> 最终收起。
            double expandMidHeight = 0;
            PointerClick(addToggle);
            var expandedMid = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 350, () =>
            {
                if (IsRevealMidframe(noteEntry, targetHeight))
                {
                    expandMidHeight = noteEntry.ActualHeight;
                    return true;
                }
                return false;
            });
            PointerClick(addToggle);
            double reverseFirstHeight = -1;
            var collapsedMid = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 350, () =>
            {
                if (reverseFirstHeight < 0 && noteEntry.Visibility == Visibility.Visible)
                {
                    reverseFirstHeight = noteEntry.ActualHeight;
                }
                return IsRevealMidframe(noteEntry, targetHeight) && noteEntry.ActualHeight < targetHeight;
            });
            PointerClick(addToggle);
            var resumedToFull = WindowValidationInput.WaitUntil(floating.Dispatcher, () => IsExpandedFinal(noteEntry), 1000);
            PointerClick(addToggle);
            var collapsedClean = WindowValidationInput.WaitUntil(
                floating.Dispatcher,
                () => noteEntry.Visibility == Visibility.Collapsed && !noteEntry.HasAnimatedProperties,
                1000);
            Check(failures, $"AC1: 指针 180ms 展开 / 130ms 收起可中断反向无跳变残锁（expMid={expandedMid.Completed}@{expandMidHeight:0.#}, revFirst={reverseFirstHeight:0.#}, colMid={collapsedMid.Completed}, resume={resumedToFull}, close={collapsedClean}）",
                expandedMid.Completed &&
                collapsedMid.Completed &&
                reverseFirstHeight > 0 &&
                reverseFirstHeight <= targetHeight + 0.5 &&
                resumedToFull &&
                collapsedClean);
        }

        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
        {
            theme.Apply();
            PointerClick(addToggle);
            var reducedOpen = IsExpandedFinal(noteEntry);
            PointerClick(addToggle);
            var reducedClose = noteEntry.Visibility == Visibility.Collapsed && !noteEntry.HasAnimatedProperties;
            Check(failures, "AC1: 减弱动画（ClientAreaAnimationEnabled=false）展开与收起均首帧直达无时钟",
                reducedOpen && reducedClose);
        }

        theme.Apply();
        Settle(floating);
    }

    private static void VerifyAc2PinnedControlsScrollShortcutsAndErrorRetention(
        FloatingWindow floating,
        DesktopWorkspace workspace,
        RecordingFaultFileOperations files,
        MutableClock clock,
        TagRecord lifeTag,
        TagRecord workTag,
        TagRecord tripTag,
        string captureFolder,
        ICollection<string> failures)
    {
        var root = floating.TaskWrap;
        var scroller = floating.FloatingNotesCommandScroller;
        var noteText = floating.FloatingNoteText;
        var noteTextError = floating.FloatingNoteTextError;
        var noteDate = floating.FloatingNoteDate;
        var noteDateError = floating.FloatingNoteDateError;
        var manageRules = floating.FloatingManageReminderRules;
        var reminderMessage = floating.FloatingReminderMessage;
        var noteMessage = floating.FloatingNoteMessage;
        var tags = floating.FloatingTags;
        var addButton = floating.FloatingAddNote;
        var addToggle = floating.FloatingAddNoteToggle;

        workspace.ApplyFilter(workspace.Snapshot.Filter with
        {
            SelectedTagIds = Array.AsReadOnly([lifeTag.Id])
        });
        Settle(floating);

        Click(addToggle, floating);
        Settle(floating);
        ActivateForKeyboard(floating);

        // 1. 空正文失败：报错、聚焦正文框、固定按钮仍在场可点。
        noteText.Text = string.Empty;
        Settle(floating);
        Click(addButton, floating);
        Settle(floating);
        Check(failures, "AC2: 空正文提交就近报错、自动聚焦正文框且固定按钮可达",
            noteTextError.IsVisible &&
            noteTextError.Text == "请先写下便签内容。" &&
            noteText.IsKeyboardFocusWithin &&
            IsButtonPinnedAndClickable(addButton, root) &&
            IsButtonPinnedAndClickable(addToggle, root));

        // 2. 填完整正文+3标签+2规则后把日期清空：报错、聚焦日期框、保留正文/标签/规则、固定按钮可达。
        var draftText = "错误保留验证正文第一行\r\n第二行详细内容" + new string('留', 32);
        var validDate = workspace.Snapshot.BeijingNow.Date.AddDays(3);
        noteText.Text = draftText;
        tags.SetSelection([lifeTag.Id, workTag.Id, tripTag.Id]);
        var validRules = new DateTimeOffset[]
        {
            clock.UtcNow.AddHours(4),
            clock.UtcNow.AddDays(2)
        };
        ReplaceRulesInEditor(floating, manageRules, validRules, failures, "AC2 设置两条合法规则");
        noteDate.SelectedDate = null;
        Settle(floating);
        Click(addButton, floating);
        Settle(floating);
        Check(failures, "AC2: 日期校验失败聚焦日期框并完整保留正文/标签/规则，固定按钮仍可达",
            noteDateError.IsVisible &&
            noteDateError.Text == "请选择便签日期。" &&
            noteDate.IsKeyboardFocusWithin &&
            noteText.Text == draftText &&
            tags.SelectedTagIds.SetEquals([lifeTag.Id, workTag.Id, tripTag.Id]) &&
            floating.FloatingManageReminderRulesText.Text == "提醒规则 2" &&
            IsButtonPinnedAndClickable(addButton, root) &&
            IsButtonPinnedAndClickable(addToggle, root));

        // 3. 规则校验失败（规则时间已过期）：补回合法日期、时钟前进越过第一条规则，提交后规则弹窗取消，
        //    仍保留全部草稿、在提醒规则入口就近报错并聚焦提醒规则按钮，固定按钮仍可达。
        noteDate.SelectedDate = validDate;
        Settle(floating);
        var originalNow = clock.UtcNow;
        clock.UtcNow = originalNow.AddHours(5);
        var ruleEditorCancelled = false;
        RunModalRuleEditor(floating, () => Click(addButton, floating), editor =>
        {
            ruleEditorCancelled = true;
            WindowValidationInput.InvokeButton(FindByAutomationId<Button>(editor, "CancelReminderRulesButton"));
        }, failures, "AC2 规则校验失败后取消规则窗");
        Settle(floating);
        Check(failures, $"AC2: 规则校验失败后保留正文/日期/标签/规则，就近报错并聚焦提醒规则按钮，固定按钮可达（editorOpened={ruleEditorCancelled}, remMsgVis={reminderMessage.IsVisible}, remMsg='{reminderMessage.Text}', hasErr={InputErrorState.GetHasError(manageRules)}, focused={manageRules.IsKeyboardFocusWithin}）",
            ruleEditorCancelled &&
            reminderMessage.IsVisible &&
            !string.IsNullOrWhiteSpace(reminderMessage.Text) &&
            InputErrorState.GetHasError(manageRules) &&
            manageRules.IsKeyboardFocusWithin &&
            noteText.Text == draftText &&
            noteDate.SelectedDate?.Date == validDate &&
            tags.SelectedTagIds.SetEquals([lifeTag.Id, workTag.Id, tripTag.Id]) &&
            floating.FloatingManageReminderRulesText.Text == "提醒规则 2" &&
            IsButtonPinnedAndClickable(addButton, root) &&
            IsButtonPinnedAndClickable(addToggle, root));

        // 修正规则（恢复时钟并重新经规则编辑器确认）后清除规则错误。
        clock.UtcNow = originalNow;
        ReplaceRulesInEditor(floating, manageRules, validRules, failures, "AC2 修正规则");
        Settle(floating);
        Check(failures, "AC2: 修正规则后清除提醒规则错误",
            !reminderMessage.IsVisible && !InputErrorState.GetHasError(manageRules));

        // 4. 模拟磁盘写入失败：保留全部正文/日期/标签/规则、报错滚入视口、聚焦可修正字段、固定按钮仍可点。
        var notesBeforeFail = workspace.Snapshot.Settings.Notes.Count;
        files.FailNextWrite = true;
        try
        {
            Click(addButton, floating);
            Settle(floating);
        }
        finally
        {
            files.FailNextWrite = false;
        }

        var msgBounds = Bounds(noteMessage, root);
        var scrollerBounds = Bounds(scroller, root);
        Check(failures, $"AC2: 模拟磁盘写入失败保留全部草稿、就近报错可见、聚焦可修正字段且固定按钮可达（msgVis={noteMessage.IsVisible}, msg='{noteMessage.Text}', msgBounds={msgBounds}, scroller={scrollerBounds}, textFocused={noteText.IsKeyboardFocusWithin}）",
            workspace.Snapshot.Settings.Notes.Count == notesBeforeFail &&
            floating.FloatingNoteEntry.IsVisible &&
            noteMessage.IsVisible &&
            noteMessage.Text.Contains("保存失败", StringComparison.Ordinal) &&
            msgBounds.Top >= scrollerBounds.Top - 0.5 &&
            msgBounds.Bottom <= scrollerBounds.Bottom + 0.5 &&
            noteText.IsKeyboardFocusWithin &&
            noteText.Text == draftText &&
            noteDate.SelectedDate?.Date == validDate &&
            tags.SelectedTagIds.SetEquals([lifeTag.Id, workTag.Id, tripTag.Id]) &&
            floating.FloatingManageReminderRulesText.Text == "提醒规则 2" &&
            IsButtonPinnedAndClickable(addButton, root) &&
            IsButtonPinnedAndClickable(addToggle, root));

        Capture144Dpi(floating, noteText, captureFolder, "06-quick-add-error-pinned");

        // 解除写入失败后，原样直接用 Ctrl+Enter 继续提交成功！
        ActivateForKeyboard(floating);
        Keyboard.Focus(noteText);
        var ctrlEnterAfterFix = RaisePreviewKeyWithRepeat(noteText, Key.Enter, ModifierKeys.Control, isRepeat: false);
        Settle(floating);
        var saved = workspace.Snapshot.Settings.Notes.FirstOrDefault(n => n.Text == draftText);
        Check(failures, "AC2: 写入失败恢复后无需重填即可继续成功提交并保留完整字段",
            ctrlEnterAfterFix &&
            saved is not null &&
            saved.Date == validDate.ToString("yyyy-MM-dd") &&
            saved.TagIds.OrderBy(x => x).SequenceEqual(new[] { lifeTag.Id, workTag.Id, tripTag.Id }.OrderBy(x => x)) &&
            saved.ReminderRules.Count == 2 &&
            floating.FloatingNoteEntry.Visibility == Visibility.Collapsed);
    }

    private static void VerifyAc3CancelSingleSubmitCrossWindowAndFilterRetention(
        FloatingWindow floating,
        MainWindow main,
        DesktopWorkspace workspace,
        RecordingFaultFileOperations files,
        SettingsStore store,
        string settingsPath,
        MutableClock clock,
        TagRecord lifeTag,
        TagRecord workTag,
        TagRecord tripTag,
        string captureFolder,
        ICollection<string> failures)
    {
        var noteEntry = floating.FloatingNoteEntry;
        var noteText = floating.FloatingNoteText;
        var noteDate = floating.FloatingNoteDate;
        var tags = floating.FloatingTags;
        var addButton = floating.FloatingAddNote;
        var addToggle = floating.FloatingAddNoteToggle;

        // 1. 取消（点击收起按钮）：零副作用、安全返焦、再次展开为洁净新表单（按当前筛选标签重新初始化）。
        workspace.ApplyFilter(workspace.Snapshot.Filter with
        {
            SelectedTagIds = Array.AsReadOnly([lifeTag.Id])
        });
        Settle(floating);

        var notesCountBeforeCancel = workspace.Snapshot.Settings.Notes.Count;
        var commitsBeforeCancel = files.CommitCount;
        Click(addToggle, floating);
        Settle(floating);
        ActivateForKeyboard(floating);
        noteText.Text = "这段将被取消的草稿不应保存";
        noteDate.SelectedDate = workspace.Snapshot.BeijingNow.Date.AddDays(5);
        tags.SetSelection([workTag.Id, tripTag.Id]);
        ReplaceRulesInEditor(floating, floating.FloatingManageReminderRules, [clock.UtcNow.AddHours(2)], failures, "AC3 取消前规则");
        Keyboard.Focus(noteText);
        Settle(floating);

        // 指针在「添加」按下后移出再释放（无 Click），不提交。
        var commitsBeforeAbortedPress = files.CommitCount;
        addButton.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonDownEvent
        });
        floating.FloatingHeaderSurface.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonUpEvent
        });
        Settle(floating);
        Check(failures, "AC3/故事17: 指针按下「添加」后移出释放不提交",
            files.CommitCount == commitsBeforeAbortedPress && noteEntry.IsVisible);

        Click(addToggle, floating);
        Settle(floating);
        Check(failures, $"AC3: 点击收起取消零副作用且安全返焦（notes={workspace.Snapshot.Settings.Notes.Count}/{notesCountBeforeCancel}, commits={files.CommitCount}/{commitsBeforeCancel}, focus={DescribeFocused(Keyboard.FocusedElement)}）",
            noteEntry.Visibility == Visibility.Collapsed &&
            workspace.Snapshot.Settings.Notes.Count == notesCountBeforeCancel &&
            files.CommitCount == commitsBeforeCancel &&
            floating.DescribeUnsavedExitWork() is null &&
            ReferenceEquals(Keyboard.FocusedElement, addToggle));

        // 再次展开：必须是干净新表单并按当前筛选标签「生活」重新初始化！
        Click(addToggle, floating);
        Settle(floating);
        Check(failures, $"AC3: 取消后再次展开为洁净新表单并重新继承当前筛选标签（text='{noteText.Text}', date={noteDate.SelectedDate:yyyy-MM-dd}, rules='{floating.FloatingManageReminderRulesText.Text}', tags=[{string.Join(",", tags.SelectedTagIds)}]）",
            noteEntry.IsVisible &&
            string.IsNullOrEmpty(noteText.Text) &&
            noteDate.SelectedDate?.Date == workspace.Snapshot.BeijingNow.Date &&
            floating.FloatingManageReminderRulesText.Text == "提醒规则" &&
            !floating.FloatingReminderRulesSummary.IsVisible &&
            !floating.FloatingNoteTextError.IsVisible &&
            !floating.FloatingNoteDateError.IsVisible &&
            !floating.FloatingReminderMessage.IsVisible &&
            !floating.FloatingNoteMessage.IsVisible &&
            tags.SelectedTagIds.SetEquals([lifeTag.Id]));
        Capture144Dpi(floating, noteText, captureFolder, "06-quick-add-reopened-clean");

        // 2. 内部弹层（标签多选、日历）优先消费 Esc，未被内部弹层消费的 Esc 才取消快速新增并安全返焦。
        noteText.Text = "Esc分层取消测试草稿";
        tags.IsPopupOpen = true;
        Settle(floating);
        WindowValidationInput.RaisePreviewKey(tags.PopupInitialFocus, Key.Escape);
        WindowValidationInput.WaitForPopupClosed(tags.Popup);
        Settle(floating);
        Check(failures, "AC3: 标签弹层打开时 Esc 仅关闭标签弹层而不收起快速新增",
            !tags.IsPopupOpen && noteEntry.IsVisible && noteText.Text == "Esc分层取消测试草稿");

        noteDate.IsDropDownOpen = true;
        Settle(floating);
        var cal = PickerTemplateParts.GetCalendar(noteDate);
        if (cal is not null)
        {
            WindowValidationInput.RaisePreviewKey(cal, Key.Escape);
        }
        else
        {
            noteDate.IsDropDownOpen = false;
        }
        Settle(floating);
        Check(failures, "AC3: 日历弹层打开时 Esc 仅关闭日历而不收起快速新增",
            !noteDate.IsDropDownOpen && noteEntry.IsVisible && noteText.Text == "Esc分层取消测试草稿");

        ActivateForKeyboard(floating);
        Keyboard.Focus(noteText);
        var escCancelledQuickAdd = WindowValidationInput.RaisePreviewKey(noteText, Key.Escape);
        Settle(floating);
        Check(failures, $"AC3: 无内部弹层时 Esc 立即取消快速新增、清草稿、零副作用并返焦（handled={escCancelledQuickAdd}, focus={DescribeFocused(Keyboard.FocusedElement)}）",
            escCancelledQuickAdd &&
            noteEntry.Visibility == Visibility.Collapsed &&
            string.IsNullOrEmpty(noteText.Text) &&
            workspace.Snapshot.Settings.Notes.Count == notesCountBeforeCancel &&
            ReferenceEquals(Keyboard.FocusedElement, addToggle));

        // 3. 活动筛选隐藏新项 + IsRepeat 防重入 + 快速连点仅新增一次 + 保留真实筛选 + 跨窗管理窗与磁盘重载 100% 一致。
        workspace.ApplyFilter(workspace.Snapshot.Filter with
        {
            SelectedTagIds = Array.AsReadOnly([workTag.Id])
        });
        Settle(floating);

        Click(addToggle, floating);
        Settle(floating);
        Check(failures, "AC1/AC3: 切换筛选为「工作」后展开新增自动预选「工作」",
            tags.SelectedTagIds.SetEquals([workTag.Id]));

        // 用户改选为「生活 + 旅行」（不包含当前筛选「工作」），确保新便签会被活动筛选隐藏。
        var finalBody = "跨窗与筛选保留验证第一行\r\n第二行：完整正文、日期、标签与提醒规则。";
        var finalDate = workspace.Snapshot.BeijingNow.Date.AddDays(4);
        var finalRule1Due = clock.UtcNow.AddHours(6);
        var finalRule2Due = clock.UtcNow.AddDays(3);
        noteText.Text = finalBody;
        noteDate.SelectedDate = finalDate;
        tags.SetSelection([lifeTag.Id, tripTag.Id]);
        ReplaceRulesInEditor(floating, floating.FloatingManageReminderRules, [finalRule1Due, finalRule2Due], failures, "AC3 最终双规则");
        Settle(floating);

        // 先测按住 Ctrl+Enter (IsRepeat=true) 与添加按钮 Enter/Space (IsRepeat=true) 均被拦截且 0 次提交。
        var commitsBeforeBurst = files.CommitCount;
        ActivateForKeyboard(floating);
        Keyboard.Focus(noteText);
        var repeatCtrlEnterHandled = RaisePreviewKeyWithRepeat(noteText, Key.Enter, ModifierKeys.Control, isRepeat: true);
        Keyboard.Focus(addButton);
        var repeatBtnEnterHandled = RaisePreviewKeyWithRepeat(addButton, Key.Enter, ModifierKeys.None, isRepeat: true);
        var repeatBtnSpaceHandled = RaisePreviewKeyWithRepeat(addButton, Key.Space, ModifierKeys.None, isRepeat: true);
        Settle(floating);
        Check(failures, "AC2/AC3: IsRepeat 的 Ctrl+Enter 与按钮 Enter/Space 必须拦截且 0 次提交",
            repeatCtrlEnterHandled &&
            repeatBtnEnterHandled &&
            repeatBtnSpaceHandled &&
            files.CommitCount == commitsBeforeBurst &&
            noteEntry.IsVisible);

        // 连发：Ctrl+Enter (IsRepeat=false) + Ctrl+Enter (IsRepeat=true) + 快速连点两次「添加」 -> 仅新增一次！
        Keyboard.Focus(noteText);
        RaisePreviewKeyWithRepeat(noteText, Key.Enter, ModifierKeys.Control, isRepeat: false);
        RaisePreviewKeyWithRepeat(noteText, Key.Enter, ModifierKeys.Control, isRepeat: true);
        addButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        addButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Settle(floating);

        var matchingNotes = workspace.Snapshot.Settings.Notes.Where(n => n.Text == finalBody).ToArray();
        var visibleIdsAfterSubmit = workspace.Snapshot.VisibleActiveNotes.Select(n => n.Id).ToArray();
        Check(failures, $"AC3: 快速连点与重复快捷键只新增一次、回到列表且保留会隐藏新项的真实筛选（commits={files.CommitCount - commitsBeforeBurst}, matches={matchingNotes.Length}, filterTags=[{string.Join(",", workspace.Snapshot.Filter.SelectedTagIds)}]）",
            files.CommitCount == commitsBeforeBurst + 1 &&
            matchingNotes.Length == 1 &&
            noteEntry.Visibility == Visibility.Collapsed &&
            workspace.Snapshot.Filter.SelectedTagIds.SequenceEqual([workTag.Id]) &&
            !visibleIdsAfterSubmit.Contains(matchingNotes[0].Id) &&
            !floating.FloatingNoteTextError.IsVisible);

        // 正向对照（TDD）：紧接着再次展开快速新增提交另一条不同正文，验证防重入锁已彻底复位。
        Click(addToggle, floating);
        Settle(floating);
        noteText.Text = "防重入正向对照便签";
        var commitsBeforePositive = files.CommitCount;
        Click(addButton, floating);
        Settle(floating);
        Check(failures, "AC3 正向对照: 单次提交连发保护后可立即再次正常新增一条不同便签",
            files.CommitCount == commitsBeforePositive + 1 &&
            workspace.Snapshot.Settings.Notes.Count(n => n.Text == "防重入正向对照便签") == 1 &&
            noteEntry.Visibility == Visibility.Collapsed);

        // 重载磁盘核对 100% 字段一致。
        var reloaded = store.Load(settingsPath).Settings;
        var persisted = reloaded.Notes.SingleOrDefault(n => n.Text == finalBody);
        var persistedRules = persisted is null
            ? Array.Empty<DateTimeOffset>()
            : persisted.ReminderRules.OfType<AbsoluteOnceReminderRule>().Select(r => r.ScheduledUtc).OrderBy(t => t).ToArray();
        var expectedRules = new[] { finalRule1Due, finalRule2Due }.OrderBy(t => t).ToArray();
        Check(failures, $"AC3: 磁盘重载后正文、日期、标签和提醒规则 100% 一致（persisted={persisted is not null}, date={persisted?.Date}, tags=[{string.Join(",", persisted?.TagIds ?? [])}], rules=[{string.Join(",", persistedRules.Select(t => t.ToString("O")))}], expected=[{string.Join(",", expectedRules.Select(t => t.ToString("O")))}]）",
            persisted is not null &&
            persisted.Date == finalDate.ToString("yyyy-MM-dd") &&
            persisted.TagIds.OrderBy(x => x).SequenceEqual(new[] { lifeTag.Id, tripTag.Id }.OrderBy(x => x)) &&
            persisted.ReminderRules.Count == 2 &&
            persistedRules.SequenceEqual(expectedRules));

        // 在管理窗口清除筛选后核对完整正文、日期分组、双标签芯片与提醒规则摘要 100% 一致。
        workspace.ApplyFilter(workspace.Snapshot.Filter with { SelectedTagIds = Array.Empty<string>() });
        main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
        WindowValidationInput.Pump(main.Dispatcher);
        main.UpdateLayout();
        var activeRows = main.FindName("ActiveNoteRows") as Panel
            ?? throw new InvalidOperationException("找不到管理窗口 ActiveNoteRows。");
        var bodyTextBlock = VisualDescendants<TextBlock>(activeRows)
            .FirstOrDefault(t => t.Uid == "NoteRowBodyText" && t.Text == finalBody);
        var mainHasBody = bodyTextBlock is not null;
        var mainHasDateGroup = VisualDescendants<TextBlock>(activeRows)
            .Any(t => t.Text.Contains($"{finalDate.Month} 月 {finalDate.Day} 日", StringComparison.Ordinal));
        var cardRoot = bodyTextBlock is null ? null : FindAncestor<NoteSelectionCard>(bodyTextBlock);
        var mainChipNames = cardRoot is null
            ? Array.Empty<string>()
            : VisualDescendants<Border>(cardRoot)
                .Where(b => AutomationProperties.GetAutomationId(b) == "SharedTagChip")
                .Select(ReadChipText)
                .OrderBy(s => s)
                .ToArray();
        var reminderSummaryText = cardRoot is null
            ? string.Empty
            : VisualDescendants<TextBlock>(cardRoot)
                .FirstOrDefault(t => AutomationProperties.GetAutomationId(t) == MainWindow.NoteCardReminderSummaryAutomationId)
                ?.Text ?? string.Empty;
        var mainHasReminderText = !string.IsNullOrWhiteSpace(reminderSummaryText) &&
            reminderSummaryText.Contains("2 条提醒", StringComparison.Ordinal);
        Check(failures, $"AC3: 管理窗口完整呈现新便签的正文、日期、双标签与提醒（body={mainHasBody}, date={mainHasDateGroup}, card={cardRoot is not null}, chips=[{string.Join(",", mainChipNames)}], rem='{reminderSummaryText}'）",
            mainHasBody &&
            mainHasDateGroup &&
            mainChipNames.SequenceEqual(["# 旅行", "# 生活"]) &&
            mainHasReminderText);
    }

    private static void ReplaceRulesInEditor(
        FloatingWindow floating,
        Button manageRules,
        IReadOnlyList<DateTimeOffset> scheduledUtcs,
        ICollection<string> failures,
        string label)
    {
        RunModalRuleEditor(floating, () => Click(manageRules, floating), editor =>
        {
            while (VisualDescendants<Button>(editor)
                   .FirstOrDefault(button => AutomationProperties.GetName(button)
                       .StartsWith("删除规则 ", StringComparison.Ordinal)) is { } delete)
            {
                WindowValidationInput.InvokeButton(delete);
                WindowValidationInput.Pump(editor.Dispatcher);
            }

            foreach (var due in scheduledUtcs)
            {
                AddRuleInEditor(editor, due);
            }

            WindowValidationInput.InvokeButton(FindByAutomationId<Button>(editor, "AcceptReminderRulesButton"));
        }, failures, label);
    }

    private static void RunModalRuleEditor(
        FloatingWindow owner,
        Action openAction,
        Action<ReminderRulesEditorWindow> interact,
        ICollection<string> failures,
        string label)
    {
        var completed = false;
        var watchdog = new DispatcherTimer(DispatcherPriority.Send, owner.Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        watchdog.Tick += (_, _) =>
        {
            watchdog.Stop();
            foreach (var stuck in owner.OwnedWindows.OfType<ReminderRulesEditorWindow>().ToArray())
            {
                failures.Add($"{label}：模态提醒规则窗超时未关闭，已强制退出防挂死。");
                stuck.Close();
            }
        };
        owner.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            var editor = owner.OwnedWindows.OfType<ReminderRulesEditorWindow>().SingleOrDefault();
            if (editor is null)
            {
                return;
            }
            try
            {
                interact(editor);
                completed = true;
            }
            catch (Exception ex)
            {
                failures.Add($"{label}：规则窗交互异常：{ex.Message}");
                if (editor.IsVisible)
                {
                    editor.Close();
                }
            }
        }));
        watchdog.Start();
        try
        {
            openAction();
        }
        finally
        {
            watchdog.Stop();
            _ = completed;
        }
    }

    private static void AddRuleInEditor(ReminderRulesEditorWindow editor, DateTimeOffset scheduledUtc)
    {
        var beijing = ChinaStandardTime.ToBeijingTime(scheduledUtc);
        var mode = FindByAutomationId<ComboBox>(editor, "ReminderRuleMode");
        var date = FindByAutomationId<DatePicker>(editor, "ReminderRuleFirstDueDate");
        var time = FindByAutomationId<TextBox>(editor, "ReminderRuleFirstDueTime");
        mode.SelectedIndex = 0;
        date.SelectedDate = beijing.Date;
        time.Text = beijing.ToString("HH:mm");
        WindowValidationInput.Pump(editor.Dispatcher);
        WindowValidationInput.InvokeButton(FindByAutomationId<Button>(editor, "SaveReminderRuleButton"));
        WindowValidationInput.Pump(editor.Dispatcher);
    }

    private static Border? FindTagChip(DependencyObject root, string tagId) =>
        VisualDescendants<Border>(root).FirstOrDefault(b =>
            AutomationProperties.GetAutomationId(b) == "SharedTagChip" &&
            string.Equals(b.Uid, tagId, StringComparison.OrdinalIgnoreCase));

    private static string ReadChipText(Border? chip) =>
        chip is null ? string.Empty : VisualDescendants<TextBlock>(chip).FirstOrDefault()?.Text ?? string.Empty;

    private static T? FindAncestor<T>(DependencyObject element) where T : DependencyObject
    {
        for (var cur = element; cur is not null; cur = VisualTreeHelper.GetParent(cur))
        {
            if (cur is T match)
            {
                return match;
            }
        }
        return null;
    }

    private static bool IsButtonPinnedAndClickable(Button button, FrameworkElement root)
    {
        if (!button.IsVisible || !button.IsEnabled)
        {
            return false;
        }
        var b = Bounds(button, root);
        if (b.Width < 37.5 || b.Height < 37.5 || b.Right > 421.5 || b.Bottom > root.ActualHeight + 0.5)
        {
            return false;
        }
        var center = new Point(b.Left + b.Width / 2, b.Top + b.Height / 2);
        return root.InputHitTest(center) is DependencyObject hit && IsSameOrDescendant(hit, button);
    }

    private static bool IsSameOrDescendant(DependencyObject candidate, DependencyObject ancestor)
    {
        for (var cur = candidate; cur is not null; cur = VisualTreeHelper.GetParent(cur))
        {
            if (ReferenceEquals(cur, ancestor))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsRevealMidframe(FrameworkElement host, double target) =>
        host.Visibility == Visibility.Visible &&
        host.HasAnimatedProperties &&
        host.ActualHeight > 0 &&
        host.ActualHeight < target &&
        host.Opacity > 0 &&
        host.Opacity < 1;

    private static bool IsExpandedFinal(FrameworkElement host) =>
        host.Visibility == Visibility.Visible &&
        double.IsNaN(host.Height) &&
        host.ActualHeight > 0 &&
        host.Opacity == 1 &&
        !host.HasAnimatedProperties;

    private static void PointerClick(ButtonBase button)
    {
        button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent
        });
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static void Click(ButtonBase button, Window window)
    {
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Settle(window);
    }

    private static bool RaisePreviewKeyWithRepeat(UIElement target, Key key, ModifierKeys modifiers, bool isRepeat)
    {
        var source = PresentationSource.FromVisual(target);
        if (source is null)
        {
            return false;
        }
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        };
        if (isRepeat)
        {
            var setRepeat = typeof(KeyEventArgs).GetMethod("SetRepeat", BindingFlags.Instance | BindingFlags.NonPublic);
            if (setRepeat is not null)
            {
                setRepeat.Invoke(args, [true]);
            }
            else
            {
                var field = typeof(KeyEventArgs).GetField("_isRepeat", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new InvalidOperationException("无法设置 KeyEventArgs.IsRepeat。");
                field.SetValue(args, true);
            }
        }
        using (MainShortcutInput.InjectModifiers(args, modifiers))
        {
            target.RaiseEvent(args);
        }
        return args.Handled;
    }

    private static void Capture144Dpi(FloatingWindow floating, TextBox caretTarget, string folder, string name)
    {
        if (!MinminCountdown.ValidationReport.ShouldCaptureAuxiliaryEvidence()) return;
        var originalCaret = caretTarget.CaretBrush;
        try
        {
            caretTarget.CaretBrush = Brushes.Transparent;
            floating.UpdateLayout();
            WindowValidationInput.Pump(floating.Dispatcher);
            var root = floating.TaskWrap;
            var bitmap = new RenderTargetBitmap(780, 585, 144, 144, PixelFormats.Pbgra32);
            bitmap.Render(root);
            bitmap.Freeze();
            Directory.CreateDirectory(folder);
            using var file = new FileStream(Path.Combine(folder, name + ".png"), FileMode.Create, FileAccess.Write);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            encoder.Save(file);
        }
        finally
        {
            caretTarget.CaretBrush = originalCaret;
        }
    }

    private static T FindByAutomationId<T>(DependencyObject root, string automationId) where T : FrameworkElement =>
        VisualDescendants<T>(root).Single(el =>
            string.Equals(AutomationProperties.GetAutomationId(el), automationId, StringComparison.Ordinal) ||
            string.Equals(el.Name, automationId, StringComparison.Ordinal));

    private static Color RequiredColor(string brushKey) =>
        Application.Current.TryFindResource(brushKey) is SolidColorBrush brush
            ? brush.Color
            : throw new InvalidOperationException($"找不到画刷资源：{brushKey}");

    private static Color ParseColor(string hex) =>
        ColorConverter.ConvertFromString(hex) is Color color
            ? color
            : throw new InvalidOperationException($"无法解析颜色：{hex}");

    private static bool BrushColorEquals(Brush? actual, Color expected) =>
        actual is SolidColorBrush solid && solid.Color == expected;

    private static Rect Bounds(FrameworkElement element, FrameworkElement relativeTo) =>
        element.TransformToVisual(relativeTo).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    private static bool RectNear(Rect a, Rect b) =>
        Math.Abs(a.X - b.X) <= 0.5 &&
        Math.Abs(a.Y - b.Y) <= 0.5 &&
        Math.Abs(a.Width - b.Width) <= 0.5 &&
        Math.Abs(a.Height - b.Height) <= 0.5;

    private static string DescribeFocused(IInputElement? element) => element switch
    {
        FrameworkElement fe when !string.IsNullOrEmpty(fe.Name) => $"{fe.GetType().Name}({fe.Name})",
        FrameworkElement fe => fe.GetType().Name,
        null => "<null>",
        _ => element.GetType().Name
    };

    private static void Check(ICollection<string> failures, string message, bool condition)
    {
        if (!condition)
        {
            failures.Add(message);
        }
    }

    private static void PrepareOffscreen(Window window)
    {
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20_000;
        window.Top = -20_000;
        window.Opacity = 0;
        window.Topmost = false;
    }

    private static void ShowAndWaitFirstFrame(Window window)
    {
        var contentRendered = false;
        EventHandler rendered = (_, _) => contentRendered = true;
        window.ContentRendered += rendered;
        try
        {
            window.Show();
            var frame = WindowValidationInput.PumpRenderedFrames(window.Dispatcher, 2000, () => contentRendered);
            Settle(window);
            if (!contentRendered || !frame.Completed)
            {
                throw new InvalidOperationException($"窗口首帧未完成：contentRendered={contentRendered}, frame={frame.Completed}");
            }
        }
        finally
        {
            window.ContentRendered -= rendered;
        }
    }

    private static void ActivateForKeyboard(Window window)
    {
        window.Activate();
        var handle = new WindowInteropHelper(window).Handle;
        if (handle != IntPtr.Zero)
        {
            SetActiveWindow(handle);
        }
        Settle(window);
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr SetActiveWindow(IntPtr windowHandle);

    private static void Settle(Window window)
    {
        for (var pass = 0; pass < 3; pass++)
        {
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
        }
        if (window.FindName("FloatingNoteEntry") is FrameworkElement shell)
        {
            _ = WindowValidationInput.WaitUntil(window.Dispatcher, () => !shell.HasAnimatedProperties, 1000);
            window.UpdateLayout();
        }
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
