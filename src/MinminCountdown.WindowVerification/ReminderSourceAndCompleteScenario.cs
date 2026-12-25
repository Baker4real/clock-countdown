using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #403（PRD #377 · 故事 13、25、27、28、31 · 稿 11、16、17、31）：
// 1. 管理窗最小化 + 活跃筛选 + 未保存草稿下，从提醒中心打开倒计时/便签双来源：
//    恢复窗口、切至对应工作区、临时揭示被遮住记录、整卡滚入视口并聚焦编辑入口；
//    跨秒/分钟 UpdateTime 刷新保持可见与焦点稳定，绝不改写筛选条件、计数/摘要、草稿或提醒状态；
//    显式退出（改筛选/切页/取消或保存编辑/记录删除）干净还原；来源失效不跳相邻、不复活。
// 2. 仅便签提供经确认的「完成便签」（稿 31 写明对象与停止后续提醒、默认焦点安全在取消，Esc/取消零副作用且返焦发起项）；
//    模态确认期间外部删除/完成竞态不复活也不重复写盘；成功单次原子提交、清同源稍后与全部同源条目、停后续提醒；
//    写盘失败保原状且「打开来源」仍可用，退避重试不重弹确认且只生效一次。
// 3. 三路径对照（知道了 / 稍后提醒 / 完成便签）：前两条不完成便签，仅第三条完成并停提醒；
//    验证取消返焦、多条完成移焦剩余项、最后一条自动关闭、送达与完成失败重试期间来源仍可达。
internal static class ReminderSourceAndCompleteScenario
{
    private const string Draft17CountdownTitle = "插画展闭幕";
    private const string Draft17NoteTitle = "回家路上取冲洗好的照片。";
    // 2026-07-17 16:30:00 +08:00（与稿 11/16/17/31 一致）
    private static readonly DateTimeOffset BaseDueUtc = new(2026, 7, 17, 8, 30, 0, TimeSpan.Zero);

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow.ToUniversalTime();
    }

    private sealed class RecordingFaultFileOperations(string settingsPath) : ISettingsFileOperations
    {
        private static readonly System.Text.UTF8Encoding Utf8NoBom = new(false);
        private readonly string _settingsFullPath = Path.GetFullPath(settingsPath);

        public bool FailWrites { get; set; }
        public int WriteAttemptCount { get; private set; }
        public int CommitCount { get; private set; }

        public void ResetCounts()
        {
            WriteAttemptCount = 0;
            CommitCount = 0;
        }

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
            WriteAttemptCount++;
            if (FailWrites)
            {
                throw new IOException("模拟磁盘写入失败");
            }

            File.WriteAllText(path, content, Utf8NoBom);
        }

        public void CopyFile(string sourcePath, string destinationPath, bool overwrite) =>
            File.Copy(sourcePath, destinationPath, overwrite);

        public void MoveFile(string sourcePath, string destinationPath, bool overwrite)
        {
            if (FailWrites)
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
            if (FailWrites)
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

    internal static void Run(ApplicationTheme theme, ICollection<string> failures)
    {
        var captureDir = CreateCaptureDirectory();
        VerifyDualSourceReturnUnderMinimizedFilterDraftAndStaleSource(theme, captureDir, failures);
        VerifyCompleteConfirmationModalRaceAtomicityAndFailureRetry(theme, captureDir, failures);
        VerifyThreePathComparisonAndDeliveryFailureSourceAccess(theme, failures);
    }

    // AC1：双来源在管理窗最小化 + 活跃筛选 + 未保存草稿下返回准确来源，跨定时刷新稳定，显式退出还原；失效来源不跳相邻、不复活。
    private static void VerifyDualSourceReturnUnderMinimizedFilterDraftAndStaleSource(
        ApplicationTheme theme,
        string captureDir,
        ICollection<string> failures)
    {
        var baselineSubscribers = CountPaletteChangedSubscribers();
        var settingsPath = CreateTempSettingsPath("ac1-dual-source");
        var logPath = settingsPath + ".jsonl";
        HolidayCalendar? calendar = null;
        MainWindow? main = null;
        ReminderDeliveryCoordinator? coordinator = null;

        try
        {
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();

            var clock = new MutableClock(BaseDueUtc.AddMinutes(-5));
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));

            var tagWork = RequireApply(workspace, new CreateTagChange("工作", "#E4D3F8"), "建工作标签", failures).CreatedTag!;
            var tagLife = RequireApply(workspace, new CreateTagChange("生活", "#FFE5B4"), "建生活标签", failures).CreatedTag!;

            // 种入足够的倒计时使目标位于列表下方，验证整张卡滚动进视口。
            for (var index = 1; index <= 5; index++)
            {
                RequireApply(workspace, new SaveCountdownChange(
                    null,
                    $"已到期前置目标 {index}",
                    BaseDueUtc.AddDays(-index),
                    [tagWork.Id],
                    []), $"前置到期倒计时 {index}", failures);
            }

            RequireApply(workspace, new SaveCountdownChange(
                null,
                "行内编辑中的目标",
                BaseDueUtc.AddDays(-10),
                [tagWork.Id],
                []), "行内编辑倒计时", failures);

            var countdownRule = new AbsoluteOnceReminderRule("prd403-cd-due", BaseDueUtc);
            RequireApply(workspace, new SaveCountdownChange(
                null,
                Draft17CountdownTitle,
                BaseDueUtc.AddDays(4),
                [tagLife.Id],
                [countdownRule]), "目标提醒倒计时", failures);

            // 种入便签：含已完成便签、前置未完成便签与目标提醒便签。
            RequireApply(workspace, new SaveNoteChange(
                null,
                "已归档完成便签",
                new DateTime(2026, 7, 16),
                true,
                [tagWork.Id],
                []), "已完成便签", failures);

            for (var index = 1; index <= 4; index++)
            {
                RequireApply(workspace, new SaveNoteChange(
                    null,
                    $"其他待办便签 {index}",
                    new DateTime(2026, 7, 17),
                    false,
                    [tagWork.Id],
                    []), $"前置便签 {index}", failures);
            }

            var noteRule = new AbsoluteOnceReminderRule("prd403-note-due", BaseDueUtc);
            RequireApply(workspace, new SaveNoteChange(
                null,
                Draft17NoteTitle,
                new DateTime(2026, 7, 15),
                false,
                [tagLife.Id],
                [noteRule]), "目标提醒便签", failures);

            var targetCountdown = workspace.Snapshot.Settings.Countdowns.Single(c => c.Name == Draft17CountdownTitle);
            var editingCountdown = workspace.Snapshot.Settings.Countdowns.Single(c => c.Name == "行内编辑中的目标");
            var targetNote = workspace.Snapshot.Settings.Notes.Single(n => n.Text == Draft17NoteTitle);

            var countdownKey = new ActiveReminderOccurrenceKey(countdownRule.Id, BaseDueUtc);
            var noteKey = new ActiveReminderOccurrenceKey(noteRule.Id, BaseDueUtc);

            calendar = new HolidayCalendar(AppContext.BaseDirectory);
            var logger = new DiagnosticLogger(logPath);
            main = new MainWindow(workspace, calendar, logger, AppContext.BaseDirectory);
            PrepareOffscreen(main);
            main.Width = 864;
            main.Height = 1000;
            main.Show();
            Settle(main);

            // 1. 建立便签页「已完成」分段 + 折叠目标便签日期组 + 未保存便签草稿。
            main.ShowWorkspace(WorkspaceKind.Notes);
            Settle(main);
            var targetDateDisclosure = VisualDescendants<Button>(main).Single(button =>
                button.Uid == "NoteDateDisclosure" &&
                string.Equals(button.Tag as string, targetNote.Date, StringComparison.Ordinal) &&
                (AutomationProperties.GetName(button) ?? string.Empty).Contains("未完成便签", StringComparison.Ordinal));
            targetDateDisclosure.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle(main);
            var completedSegment = FindByName<ToggleButton>(main, "CompletedNotesSegment");
            completedSegment.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle(main);
            var noteTextDraft = FindByName<TextBox>(main, "NoteText");
            noteTextDraft.Text = "必须保留的便签草稿内容";
            Settle(main);

            // 2. 切回倒计时页，打开另一条倒计时的行内编辑草稿。
            main.ShowWorkspace(WorkspaceKind.Countdowns);
            Settle(main);
            var editingBtn = VisualDescendants<Button>(main).Single(button =>
                string.Equals(button.Tag as string, editingCountdown.Id, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(button.Content as string, "编辑", StringComparison.Ordinal));
            editingBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle(main);
            var countdownNameDraft = FindByName<TextBox>(main, "CountdownName");
            var countdownTimeDraft = FindByName<TextBox>(main, "CountdownTime");
            countdownNameDraft.Text = "未保存的倒计时行内草稿";
            countdownTimeDraft.Text = "11:22:33";
            Settle(main);

            // 3. 应用强力筛选：同时遮住目标倒计时（未到期+生活标签 vs 仅已到期+工作标签）与目标便签（未完成+生活 vs 已完成+工作+不匹配搜索词）。
            var activeFilter = DesktopWorkspaceFilter.Empty with
            {
                SelectedTagIds = [tagWork.Id],
                CountdownStatus = CountdownStatusFilter.Expired,
                NoteStatus = NoteStatusFilter.Completed,
                NoteSearch = "绝不会命中的筛选词"
            };
            workspace.ApplyFilter(activeFilter);
            Settle(main);

            var filterButtonText = FindByName<TextBlock>(main, "FilterButtonText");
            var recordCountText = FindByName<TextBlock>(main, "RecordCountText");
            var statusText = FindByName<TextBlock>(main, "StatusText");
            var activeNotesCount = FindByName<TextBlock>(main, "ActiveNotesCount");
            var completedNotesCount = FindByName<TextBlock>(main, "CompletedNotesCount");
            var countdownListRegion = FindByName<ScrollViewer>(main, "CountdownListRegion");
            var notesListRegion = FindByName<ScrollViewer>(main, "NotesListRegion");

            var baselineFilterButtonText = filterButtonText.Text;
            var baselineCountdownRecordCount = recordCountText.Text;
            var baselineCountdownStatus = statusText.Text;
            var baselineAppliedFilterCount = workspace.Snapshot.AppliedFilterCount;

            Check(
                baselineAppliedFilterCount == 4 &&
                baselineFilterButtonText == "筛选 · 4" &&
                !VisualDescendants<Border>(main).Any(b =>
                    (AutomationProperties.GetName(b) ?? string.Empty).Contains(Draft17CountdownTitle, StringComparison.Ordinal)),
                $"#403 AC1：前置筛选未正确遮住目标倒计时：count={baselineAppliedFilterCount}, btn='{baselineFilterButtonText}'",
                failures);

            // 4. 到点触发双来源提醒并确认送达。
            coordinator = CreateCoordinator(workspace, logger, (kind, id) => main.OpenReminderSource(kind, id));
            clock.UtcNow = BaseDueUtc;
            coordinator.Tick(clock.UtcNow);
            var center = coordinator.ActiveSurface as ReminderCenterWindow
                ?? throw new InvalidOperationException("#403 AC1：提醒中心未打开。");
            Settle(center);
            WindowValidationInput.WaitUntil(
                center.Dispatcher,
                () => center.IsAcknowledgeEnabled(countdownKey) && center.IsAcknowledgeEnabled(noteKey),
                2000);
            Settle(center);

            var canonicalBeforeOpen = SettingsContract.SerializeCanonical(workspace.Snapshot.Settings);

            // 5. 最小化管理窗口后，从提醒中心点击倒计时「打开来源」！
            main.WindowState = WindowState.Minimized;
            Settle(main);
            Check(main.WindowState == WindowState.Minimized, "#403 AC1：管理窗未进入最小化。", failures);

            var openCountdownBtn = FindEntryButton(FindRow(center, countdownKey), "打开倒计时来源：");
            Check(WindowValidationInput.InvokeButton(openCountdownBtn), "#403 AC1：无法点击倒计时打开来源。", failures);
            Settle(main);

            var revealedCountdownCard = VisualDescendants<Border>(main).SingleOrDefault(border =>
                string.Equals(
                    AutomationProperties.GetName(border),
                    $"当前提醒来源倒计时：{Draft17CountdownTitle}",
                    StringComparison.Ordinal));
            var countdownViewport = (FrameworkElement)countdownListRegion;
            var countdownCardRect = revealedCountdownCard is not null
                ? BoundsIn(revealedCountdownCard, countdownViewport)
                : Rect.Empty;
            var focusedCountdownBtn = Keyboard.FocusedElement as Button;

            Check(
                main.IsVisible &&
                main.WindowState == WindowState.Normal &&
                main.CurrentWorkspace == WorkspaceKind.Countdowns &&
                revealedCountdownCard is { IsVisible: true } &&
                revealedCountdownCard.BorderThickness.Left >= 1.9 &&
                countdownCardRect.Top >= -0.5 &&
                countdownCardRect.Bottom <= countdownViewport.ActualHeight + 0.5 &&
                focusedCountdownBtn is not null &&
                string.Equals(focusedCountdownBtn.Tag as string, targetCountdown.Id, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(focusedCountdownBtn.Content as string, "编辑", StringComparison.Ordinal) &&
                FiltersEqual(workspace.Snapshot.Filter, activeFilter) &&
                workspace.Snapshot.AppliedFilterCount == baselineAppliedFilterCount &&
                filterButtonText.Text == baselineFilterButtonText &&
                recordCountText.Text == baselineCountdownRecordCount &&
                statusText.Text == baselineCountdownStatus &&
                main.EditingCountdownId == editingCountdown.Id &&
                countdownNameDraft.Text == "未保存的倒计时行内草稿" &&
                countdownTimeDraft.Text == "11:22:33" &&
                noteTextDraft.Text == "必须保留的便签草稿内容" &&
                SettingsContract.SerializeCanonical(workspace.Snapshot.Settings) == canonicalBeforeOpen &&
                coordinator.ActiveEntryCount == 2 &&
                center.IsAcknowledgeEnabled(countdownKey) &&
                center.IsAcknowledgeEnabled(noteKey),
                $"#403 AC1：打开倒计时来源失败或污染筛选/草稿/视口：state={main.WindowState}, ws={main.CurrentWorkspace}, " +
                $"card={revealedCountdownCard is not null}, rect={countdownCardRect}, vpH={countdownViewport.ActualHeight:0.#}, " +
                $"focused={focusedCountdownBtn?.Tag}, recCount='{recordCountText.Text}' vs '{baselineCountdownRecordCount}', " +
                $"status='{statusText.Text}' vs '{baselineCountdownStatus}'",
                failures);

            // 144 DPI 实拍：管理窗打开被筛选遮住的倒计时来源（稿 11 对照）
            CaptureAt144Dpi(main, captureDir, "403-draft11-countdown-source-revealed", failures);

            // 6. 核心防退化：连续定时刷新（+1s, +10s, +1m）绝不把被临时揭示的过滤外倒计时刷没，不重建行、不丢编辑焦点与滚动位！
            var rebuildGenBeforeTicks = main.CountdownRowRebuildGenerationForValidation;
            var scrollOffsetBeforeTicks = countdownListRegion.VerticalOffset;
            foreach (var deltaSeconds in new[] { 1, 10, 60 })
            {
                clock.UtcNow = BaseDueUtc.AddSeconds(deltaSeconds);
                main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
                Settle(main);
                Check(
                    main.CountdownRowRebuildGenerationForValidation == rebuildGenBeforeTicks &&
                    ReferenceEquals(Keyboard.FocusedElement, focusedCountdownBtn) &&
                    Math.Abs(countdownListRegion.VerticalOffset - scrollOffsetBeforeTicks) <= 0.5 &&
                    VisualDescendants<Border>(main).Any(border =>
                        string.Equals(
                            AutomationProperties.GetName(border),
                            $"当前提醒来源倒计时：{Draft17CountdownTitle}",
                            StringComparison.Ordinal)),
                    $"#403 AC1：倒计时来源揭示在 +{deltaSeconds}s 定时刷新中退化或丢失焦点：gen={main.CountdownRowRebuildGenerationForValidation} vs {rebuildGenBeforeTicks}, " +
                    $"sameFocus={ReferenceEquals(Keyboard.FocusedElement, focusedCountdownBtn)}",
                    failures);
            }

            // 7. 再次最小化管理窗口，从提醒中心点击便签「打开来源」！
            main.WindowState = WindowState.Minimized;
            Settle(main);

            var openNoteBtn = FindEntryButton(FindRow(center, noteKey), "打开便签来源：");
            Check(WindowValidationInput.InvokeButton(openNoteBtn), "#403 AC1：无法点击便签打开来源。", failures);
            Settle(main);

            var revealedNoteCard = VisualDescendants<NoteSelectionCard>(main).SingleOrDefault(card =>
                card.IsVisible &&
                string.Equals(card.Tag as string, targetNote.Id, StringComparison.OrdinalIgnoreCase));
            var notesViewport = (FrameworkElement)notesListRegion;
            var noteCardRect = revealedNoteCard is not null
                ? BoundsIn(revealedNoteCard, notesViewport)
                : Rect.Empty;
            var focusedNoteBtn = Keyboard.FocusedElement as Button;

            Check(
                main.IsVisible &&
                main.WindowState == WindowState.Normal &&
                main.CurrentWorkspace == WorkspaceKind.Notes &&
                revealedNoteCard is { IsVisible: true } &&
                revealedNoteCard.BorderThickness.Left >= 1.9 &&
                (AutomationProperties.GetName(revealedNoteCard) ?? string.Empty).StartsWith(
                    $"当前提醒来源便签：{Draft17NoteTitle}",
                    StringComparison.Ordinal) &&
                noteCardRect.Top >= -0.5 &&
                noteCardRect.Bottom <= notesViewport.ActualHeight + 0.5 &&
                focusedNoteBtn is not null &&
                string.Equals(focusedNoteBtn.Tag as string, targetNote.Id, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(focusedNoteBtn.Content as string, "编辑", StringComparison.Ordinal) &&
                FiltersEqual(workspace.Snapshot.Filter, activeFilter) &&
                workspace.Snapshot.AppliedFilterCount == baselineAppliedFilterCount &&
                filterButtonText.Text == baselineFilterButtonText &&
                recordCountText.Text == "0 个待办" &&
                statusText.Text == "已筛选：0 个待办" &&
                activeNotesCount.Text == "0" &&
                completedNotesCount.Text == "0" &&
                main.EditingCountdownId == editingCountdown.Id &&
                countdownNameDraft.Text == "未保存的倒计时行内草稿" &&
                noteTextDraft.Text == "必须保留的便签草稿内容" &&
                SettingsContract.SerializeCanonical(workspace.Snapshot.Settings) == canonicalBeforeOpen &&
                coordinator.ActiveEntryCount == 2,
                $"#403 AC1：打开便签来源失败或污染筛选/草稿/计数：state={main.WindowState}, ws={main.CurrentWorkspace}, " +
                $"card={revealedNoteCard is not null}, rect={noteCardRect}, vpH={notesViewport.ActualHeight:0.#}, " +
                $"focused={focusedNoteBtn?.Tag}, recCount='{recordCountText.Text}', status='{statusText.Text}', " +
                $"segCounts={activeNotesCount.Text}/{completedNotesCount.Text}",
                failures);

            // 144 DPI 实拍：管理窗打开被筛选+已完成分段+折叠日期组遮住的便签来源（稿 16 对照）
            CaptureAt144Dpi(main, captureDir, "403-draft16-note-source-revealed", failures);

            // 8. 便签来源跨分钟定时刷新同样保持稳定、不重建卡、不丢焦点与滚动位！
            var noteScrollBeforeTicks = notesListRegion.VerticalOffset;
            foreach (var deltaSeconds in new[] { 15, 75, 135 })
            {
                clock.UtcNow = BaseDueUtc.AddSeconds(deltaSeconds);
                main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
                Settle(main);
                var currentNoteCard = VisualDescendants<NoteSelectionCard>(main).SingleOrDefault(card =>
                    card.IsVisible &&
                    string.Equals(card.Tag as string, targetNote.Id, StringComparison.OrdinalIgnoreCase));
                Check(
                    ReferenceEquals(currentNoteCard, revealedNoteCard) &&
                    ReferenceEquals(Keyboard.FocusedElement, focusedNoteBtn) &&
                    Math.Abs(notesListRegion.VerticalOffset - noteScrollBeforeTicks) <= 0.5,
                    $"#403 AC1：便签来源揭示在 +{deltaSeconds}s 稳定刷新中退化：sameCard={ReferenceEquals(currentNoteCard, revealedNoteCard)}, " +
                    $"sameFocus={ReferenceEquals(Keyboard.FocusedElement, focusedNoteBtn)}",
                    failures);
            }

            // 9. 点击聚焦中的编辑入口进入行内编辑 -> 保持揭示不丢卡片 -> 取消编辑干净退出揭示并还原原分段/筛选！
            focusedNoteBtn!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle(main);
            Check(
                main.EditingNoteId == targetNote.Id &&
                VisualDescendants<NoteSelectionCard>(main).Any(c =>
                    c.IsVisible && string.Equals(c.Tag as string, targetNote.Id, StringComparison.OrdinalIgnoreCase)),
                "#403 AC1：点击揭示便签的编辑按钮后来源卡不应消失。",
                failures);
            var cancelNoteEdit = FindByName<Button>(main, "CancelNoteEdit");
            cancelNoteEdit.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle(main);
            Check(
                main.EditingNoteId is null &&
                !VisualDescendants<NoteSelectionCard>(main).Any(c =>
                    c.IsVisible && string.Equals(c.Tag as string, targetNote.Id, StringComparison.OrdinalIgnoreCase)) &&
                completedSegment.IsChecked == true &&
                FiltersEqual(workspace.Snapshot.Filter, activeFilter),
                "#403 AC1：取消编辑后未干净退出便签临时揭示或破坏了原分段/筛选。",
                failures);

            // 10. 更改筛选也必须干净退出倒计时临时揭示。
            Check(WindowValidationInput.InvokeButton(openCountdownBtn), "#403 AC1：重开倒计时来源失败。", failures);
            Settle(main);
            Check(
                VisualDescendants<Border>(main).Any(b =>
                    string.Equals(AutomationProperties.GetName(b), $"当前提醒来源倒计时：{Draft17CountdownTitle}", StringComparison.Ordinal)),
                "#403 AC1：重开倒计时来源未再次揭示。",
                failures);
            workspace.ApplyFilter(activeFilter with { CountdownStatus = CountdownStatusFilter.Expired, NoteSearch = "新筛选词" });
            Settle(main);
            Check(
                !VisualDescendants<Border>(main).Any(b =>
                    string.Equals(AutomationProperties.GetName(b), $"当前提醒来源倒计时：{Draft17CountdownTitle}", StringComparison.Ordinal)),
                "#403 AC1：更改筛选后倒计时临时揭示未干净退出。",
                failures);

            // 11. 失效/已删除来源：绝不跳到相邻记录、绝不复活已删除内容、不扰动最小化管理窗的筛选与草稿。
            var staleCountdownId = targetCountdown.Id;
            var staleNoteId = targetNote.Id;
            RequireApply(workspace, new DeleteCountdownChange(staleCountdownId), "删除目标倒计时", failures);
            RequireApply(workspace, new DeleteNoteChange(staleNoteId), "删除目标便签", failures);
            Settle(main);
            // 提醒中心在来源删除后已自动清理全部失效条目并关闭。
            Check(
                coordinator.ActiveEntryCount == 0 &&
                coordinator.ActiveSurfaceCount == 0,
                "#403 AC1：来源记录被删除后，提醒中心应自动收敛失效条目。",
                failures);

            var filterBeforeStale = workspace.Snapshot.Filter;
            var canonicalBeforeStale = SettingsContract.SerializeCanonical(workspace.Snapshot.Settings);
            var diskBeforeStale = File.ReadAllText(settingsPath);
            main.ShowWorkspace(WorkspaceKind.Countdowns);
            noteTextDraft.Text = "失效来源测试草稿";
            main.WindowState = WindowState.Minimized;
            Settle(main);

            var staleCountdownOpened = main.OpenReminderSource(ReminderSourceKind.Countdown, staleCountdownId);
            var staleNoteOpened = main.OpenReminderSource(ReminderSourceKind.Note, staleNoteId);
            Settle(main);

            Check(
                !staleCountdownOpened &&
                !staleNoteOpened &&
                main.WindowState == WindowState.Minimized &&
                main.CurrentWorkspace == WorkspaceKind.Countdowns &&
                FiltersEqual(workspace.Snapshot.Filter, filterBeforeStale) &&
                noteTextDraft.Text == "失效来源测试草稿" &&
                !workspace.Snapshot.Settings.Countdowns.Any(c => c.Id == staleCountdownId) &&
                !workspace.Snapshot.Settings.Notes.Any(n => n.Id == staleNoteId) &&
                SettingsContract.SerializeCanonical(workspace.Snapshot.Settings) == canonicalBeforeStale &&
                File.ReadAllText(settingsPath) == diskBeforeStale,
                $"#403 AC1：失效来源打开触发了副作用、跳到了相邻记录或复活了内容：cd={staleCountdownOpened}, note={staleNoteOpened}, state={main.WindowState}",
                failures);

            // 可见态下触发失效来源同样不得跳到相邻倒计时/便签，焦点与筛选草稿保持原样。
            main.WindowState = WindowState.Normal;
            ActivateForKeyboard(main);
            Keyboard.Focus(countdownNameDraft);
            Settle(main);
            Check(
                !main.OpenReminderSource(ReminderSourceKind.Countdown, staleCountdownId) &&
                !main.OpenReminderSource(ReminderSourceKind.Note, staleNoteId) &&
                ReferenceEquals(Keyboard.FocusedElement, countdownNameDraft) &&
                main.CurrentWorkspace == WorkspaceKind.Countdowns &&
                !VisualDescendants<Border>(main).Any(b =>
                    (AutomationProperties.GetName(b) ?? string.Empty).StartsWith("当前提醒来源", StringComparison.Ordinal)),
                "#403 AC1：可见态打开失效来源误跳到相邻记录或抢走了焦点。",
                failures);
        }
        finally
        {
            coordinator?.Dispose();
            if (main is not null) CloseWindow(main);
            calendar?.Dispose();
            WindowValidationInput.Pump(System.Windows.Threading.Dispatcher.CurrentDispatcher);
            DeleteSettingsFiles(settingsPath);
            DeleteFileIfPresent(logPath);
            Check(
                CountPaletteChangedSubscribers() == baselineSubscribers,
                "#403 AC1：双来源返回场景关闭后泄漏 PaletteChanged 订阅。",
                failures);
        }
    }

    // AC2：仅便签支持经确认完成（稿 31 + 默认焦点在取消 + Esc/取消零副作用且返焦发起按钮）；
    // 模态确认期间外部删除/完成竞态不复活/不重复写盘；原子完成清同源稍后与全部同源条目、停后续提醒；
    // 写盘失败保原状、打开来源仍可用，自动退避重试不重弹确认且只生效一次。
    private static void VerifyCompleteConfirmationModalRaceAtomicityAndFailureRetry(
        ApplicationTheme theme,
        string captureDir,
        ICollection<string> failures)
    {
        var baselineSubscribers = CountPaletteChangedSubscribers();
        var settingsPath = CreateTempSettingsPath("ac2-complete-confirm");
        var logPath = settingsPath + ".jsonl";
        var files = new RecordingFaultFileOperations(settingsPath);
        HolidayCalendar? calendar = null;
        MainWindow? main = null;
        ReminderDeliveryCoordinator? coordinator = null;

        try
        {
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();

            var clock = new MutableClock(BaseDueUtc.AddMinutes(-5));
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock, fileOperations: files));

            var countdownRule = new AbsoluteOnceReminderRule("prd403-ac2-cd", BaseDueUtc);
            var noteRule1 = new FixedIntervalReminderRule("prd403-ac2-note-r1", BaseDueUtc, new ReminderInterval(30));
            var noteRule2 = new FixedIntervalReminderRule("prd403-ac2-note-r2", BaseDueUtc, new ReminderInterval(45));
            var noteRule3 = new FixedIntervalReminderRule("prd403-ac2-note-r3", BaseDueUtc, new ReminderInterval(60));
            var raceDeleteRule = new AbsoluteOnceReminderRule("prd403-ac2-race-del", BaseDueUtc);
            var raceCompleteRule = new AbsoluteOnceReminderRule("prd403-ac2-race-done", BaseDueUtc);

            RequireApply(workspace, new SaveCountdownChange(
                null,
                Draft17CountdownTitle,
                BaseDueUtc.AddDays(3),
                [],
                [countdownRule]), "AC2 倒计时", failures);
            RequireApply(workspace, new SaveNoteChange(
                null,
                Draft17NoteTitle,
                new DateTime(2026, 7, 17),
                false,
                [],
                [noteRule1, noteRule2, noteRule3]), "AC2 多规则便签", failures);
            RequireApply(workspace, new SaveNoteChange(
                null,
                "模态竞态-外部删除便签",
                new DateTime(2026, 7, 17),
                false,
                [],
                [raceDeleteRule]), "AC2 竞态删除便签", failures);
            RequireApply(workspace, new SaveNoteChange(
                null,
                "模态竞态-外部完成便签",
                new DateTime(2026, 7, 17),
                false,
                [],
                [raceCompleteRule]), "AC2 竞态完成便签", failures);

            var targetNote = workspace.Snapshot.Settings.Notes.Single(n => n.Text == Draft17NoteTitle);
            var raceDeleteNote = workspace.Snapshot.Settings.Notes.Single(n => n.Text == "模态竞态-外部删除便签");
            var raceCompleteNote = workspace.Snapshot.Settings.Notes.Single(n => n.Text == "模态竞态-外部完成便签");

            var cdKey = new ActiveReminderOccurrenceKey(countdownRule.Id, BaseDueUtc);
            var noteKey1 = new ActiveReminderOccurrenceKey(noteRule1.Id, BaseDueUtc);
            var noteKey2 = new ActiveReminderOccurrenceKey(noteRule2.Id, BaseDueUtc);
            var noteKey3 = new ActiveReminderOccurrenceKey(noteRule3.Id, BaseDueUtc);
            var raceDelKey = new ActiveReminderOccurrenceKey(raceDeleteRule.Id, BaseDueUtc);
            var raceDoneKey = new ActiveReminderOccurrenceKey(raceCompleteRule.Id, BaseDueUtc);

            calendar = new HolidayCalendar(AppContext.BaseDirectory);
            var logger = new DiagnosticLogger(logPath);
            main = new MainWindow(workspace, calendar, logger, AppContext.BaseDirectory);
            PrepareOffscreen(main);
            main.Width = 864;
            main.Height = 1000;
            main.Show();
            main.ShowWorkspace(WorkspaceKind.Notes);
            Settle(main);

            coordinator = CreateCoordinator(workspace, logger, (kind, id) => main.OpenReminderSource(kind, id));
            clock.UtcNow = BaseDueUtc;
            coordinator.Tick(clock.UtcNow);
            var center = coordinator.ActiveSurface as ReminderCenterWindow
                ?? throw new InvalidOperationException("#403 AC2：提醒中心未打开。");
            Settle(center);
            WindowValidationInput.WaitUntil(
                center.Dispatcher,
                () => center.IsAcknowledgeEnabled(cdKey) &&
                      center.IsAcknowledgeEnabled(noteKey1) &&
                      center.IsAcknowledgeEnabled(noteKey2) &&
                      center.IsAcknowledgeEnabled(noteKey3) &&
                      center.IsAcknowledgeEnabled(raceDelKey) &&
                      center.IsAcknowledgeEnabled(raceDoneKey),
                2000);
            Settle(center);

            // 先将同源 noteRule2 设为稍后提醒，验证后续完成 targetNote 时会一并清掉该同源活动稍后！
            Check(center.RequestSnooze(noteKey2, ReminderSnoozeOption.TenMinutes), "#403 AC2：预设同源稍后失败。", failures);
            Settle(center);
            Check(
                workspace.Snapshot.Settings.ReminderStates[noteRule2.Id].ActiveSnooze is not null &&
                coordinator.ActiveEntryCount == 5,
                "#403 AC2：同源规则 2 未进入活动稍后态。",
                failures);

            // 1. 倒计时来源绝不显示也不可触发「完成便签」。
            var cdRow = FindRow(center, cdKey);
            Check(
                !VisualDescendants<Button>(cdRow).Any(b =>
                    (AutomationProperties.GetName(b) ?? string.Empty).StartsWith("完成便签：", StringComparison.Ordinal)) &&
                !center.IsCompleteEnabled(cdKey) &&
                !center.RequestComplete(cdKey),
                "#403 AC2：倒计时提醒不得提供或触发「完成便签」。",
                failures);

            // 2. 点击「完成便签」弹确认框（稿 31）：核对对象名+停止后续提醒文案+默认焦点安全在取消，按 Esc 零副作用且焦点回到发起按钮！
            var noteRow1 = FindRow(center, noteKey1);
            var completeBtn1 = FindEntryButton(noteRow1, "完成便签：");
            ActivateForKeyboard(center);
            Keyboard.Focus(completeBtn1);
            Settle(center);

            var canonicalBeforeCancel = SettingsContract.SerializeCanonical(workspace.Snapshot.Settings);
            var diskBeforeCancel = File.ReadAllText(settingsPath);
            files.ResetCounts();

            var draft31Checked = false;
            ValidationExercises.QueueConfirmationDialogAction(center, dialog =>
            {
                ActivateForKeyboard(dialog);
                Settle(dialog);
                draft31Checked =
                    string.Equals(dialog.Title, "完成便签", StringComparison.Ordinal) &&
                    string.Equals(
                        dialog.BodyText.Text,
                        ConfirmationCopy.Complete(Draft17NoteTitle),
                        StringComparison.Ordinal) &&
                    dialog.BodyText.Text.Contains($"「{Draft17NoteTitle}」", StringComparison.Ordinal) &&
                    dialog.BodyText.Text.Contains("停止后续提醒", StringComparison.Ordinal) &&
                    dialog.CancelButton.IsDefault &&
                    dialog.CancelButton.IsCancel &&
                    !dialog.ConfirmButton.IsDefault &&
                    ReferenceEquals(Keyboard.FocusedElement, dialog.CancelButton) &&
                    string.Equals(dialog.ConfirmButton.Content?.ToString(), "确认完成", StringComparison.Ordinal);

                // 144 DPI 实拍稿 31 完成便签确认框（完整窗体含取消/确认按钮与取消焦点环）
                CaptureConfirmationAt144Dpi(dialog, captureDir, "403-draft31-complete-confirm-dialog", failures);

                // 发真实 Esc 取消
                var handle = new WindowInteropHelper(dialog).Handle;
                if (handle != IntPtr.Zero)
                {
                    PostMessage(handle, 0x0100, new IntPtr(0x1B), IntPtr.Zero);
                    PostMessage(handle, 0x0101, new IntPtr(0x1B), IntPtr.Zero);
                    return true;
                }

                return WindowValidationInput.InvokeButton(dialog.CancelButton);
            });
            Check(WindowValidationInput.InvokeButton(completeBtn1), "#403 AC2：无法点击完成便签（Esc 取消）。", failures);
            Settle(center);

            Check(
                draft31Checked &&
                files.WriteAttemptCount == 0 &&
                files.CommitCount == 0 &&
                !workspace.Snapshot.Settings.Notes.Single(n => n.Id == targetNote.Id).IsCompleted &&
                coordinator.ActiveEntryCount == 5 &&
                center.IsCompleteEnabled(noteKey1) &&
                ReferenceEquals(Keyboard.FocusedElement, completeBtn1) &&
                SettingsContract.SerializeCanonical(workspace.Snapshot.Settings) == canonicalBeforeCancel &&
                File.ReadAllText(settingsPath) == diskBeforeCancel,
                $"#403 AC2：稿 31 确认框校验或 Esc 取消返焦失败：draft31={draft31Checked}, writes={files.WriteAttemptCount}, " +
                $"focused={Keyboard.FocusedElement} (expected CompleteBtn), entries={coordinator.ActiveEntryCount}",
                failures);

            // 点击「取消」按钮同样零副作用且返焦发起按钮。
            files.ResetCounts();
            ValidationExercises.QueueConfirmationDialogResponse(center, confirm: false);
            Check(WindowValidationInput.InvokeButton(completeBtn1), "#403 AC2：无法点击完成便签（按钮取消）。", failures);
            Settle(center);
            Check(
                files.WriteAttemptCount == 0 &&
                !workspace.Snapshot.Settings.Notes.Single(n => n.Id == targetNote.Id).IsCompleted &&
                ReferenceEquals(Keyboard.FocusedElement, completeBtn1),
                "#403 AC2：点击取消按钮后未零副作用或未返焦发起按钮。",
                failures);

            // 3. 模态确认框竞态 A：打开确认框期间目标便签被外部删除 -> 点击确认不得复活记录、不得写盘或报假重试错误！
            var raceDelBtn = FindEntryButton(FindRow(center, raceDelKey), "完成便签：");
            var raceDelDialogConfirmed = false;
            ValidationExercises.QueueConfirmationDialogAction(center, dialog =>
            {
                Settle(dialog);
                RequireApply(workspace, new DeleteNoteChange(raceDeleteNote.Id), "模态期外部删除便签", failures);
                files.ResetCounts();
                raceDelDialogConfirmed = true;
                if (dialog.IsVisible)
                {
                    return WindowValidationInput.InvokeButton(dialog.ConfirmButton);
                }

                return true;
            });
            Check(WindowValidationInput.InvokeButton(raceDelBtn), "#403 AC2：无法触发删除竞态确认。", failures);
            Settle(center);
            Check(
                raceDelDialogConfirmed &&
                files.WriteAttemptCount == 0 &&
                files.CommitCount == 0 &&
                !workspace.Snapshot.Settings.Notes.Any(n => n.Id == raceDeleteNote.Id) &&
                !new SettingsStore(clock: clock).Load(settingsPath).Settings.Notes.Any(n => n.Id == raceDeleteNote.Id) &&
                !center.OrderedKeys.Contains(raceDelKey),
                $"#403 AC2：模态期外部删除竞态复活了记录或发生多余写盘：writes={files.WriteAttemptCount}, entries={coordinator.ActiveEntryCount}",
                failures);

            // 4. 模态确认框竞态 B：打开确认框期间目标便签已被外部完成 -> 点击确认不得重复写盘或报假重试错误！
            var raceDoneBtn = FindEntryButton(FindRow(center, raceDoneKey), "完成便签：");
            var raceDoneDialogConfirmed = false;
            ValidationExercises.QueueConfirmationDialogAction(center, dialog =>
            {
                Settle(dialog);
                RequireApply(workspace, new SetNoteCompletionChange(raceCompleteNote.Id, true), "模态期外部完成便签", failures);
                files.ResetCounts();
                raceDoneDialogConfirmed = true;
                if (dialog.IsVisible)
                {
                    return WindowValidationInput.InvokeButton(dialog.ConfirmButton);
                }

                return true;
            });
            Check(WindowValidationInput.InvokeButton(raceDoneBtn), "#403 AC2：无法触发完成竞态确认。", failures);
            Settle(center);
            Check(
                raceDoneDialogConfirmed &&
                files.WriteAttemptCount == 0 &&
                files.CommitCount == 0 &&
                workspace.Snapshot.Settings.Notes.Single(n => n.Id == raceCompleteNote.Id).IsCompleted &&
                !center.OrderedKeys.Contains(raceDoneKey),
                $"#403 AC2：模态期外部完成竞态触发了重复写盘：writes={files.WriteAttemptCount}, entries={coordinator.ActiveEntryCount}",
                failures);

            // 此时提醒中心剩 3 条：cdKey、noteKey1、noteKey3（后两条同源 targetNote，且 noteRule2 有同源活动稍后）。
            Check(coordinator.ActiveEntryCount == 3, $"#403 AC2：期望剩余 3 条，实际 {coordinator.ActiveEntryCount}。", failures);

            // 5. 确认完成时写盘失败：保留卡片与磁盘原状、进入退避重试，且失败重试期间「打开来源」仍可用并准确聚焦来源！
            files.FailWrites = true;
            files.ResetCounts();
            var canonicalBeforeFail = SettingsContract.SerializeCanonical(workspace.Snapshot.Settings);
            var diskBeforeFail = File.ReadAllText(settingsPath);
            ValidationExercises.QueueConfirmationDialogResponse(center, confirm: true);
            Check(WindowValidationInput.InvokeButton(completeBtn1), "#403 AC2：无法点击完成便签（注入写盘失败）。", failures);
            Settle(center);

            var openSourceDuringRetry = FindEntryButton(noteRow1, "打开便签来源：");
            Check(
                files.WriteAttemptCount == 1 &&
                files.CommitCount == 0 &&
                coordinator.ActiveEntryCount == 3 &&
                center.IsFailureVisible(noteKey1) &&
                !center.IsCompleteEnabled(noteKey1) &&
                openSourceDuringRetry.IsEnabled &&
                !workspace.Snapshot.Settings.Notes.Single(n => n.Id == targetNote.Id).IsCompleted &&
                workspace.Snapshot.Settings.ReminderStates[noteRule2.Id].ActiveSnooze is not null &&
                SettingsContract.SerializeCanonical(workspace.Snapshot.Settings) == canonicalBeforeFail &&
                File.ReadAllText(settingsPath) == diskBeforeFail,
                "#403 AC2：完成写盘失败未完整保留卡片/磁盘/同源稍后状态或禁用了打开来源。",
                failures);

            // 失败重试期间点击「打开来源」真实聚焦到管理窗准确来源！
            main.WindowState = WindowState.Minimized;
            Settle(main);
            Check(WindowValidationInput.InvokeButton(openSourceDuringRetry), "#403 AC2：完成失败重试期点击打开来源失败。", failures);
            Settle(main);
            Check(
                main.WindowState == WindowState.Normal &&
                main.CurrentWorkspace == WorkspaceKind.Notes &&
                Keyboard.FocusedElement is Button { Tag: string retryOpenId } &&
                string.Equals(retryOpenId, targetNote.Id, StringComparison.OrdinalIgnoreCase),
                $"#403 AC2：完成失败重试期点击打开来源未准确聚焦来源便签：focused={Keyboard.FocusedElement}",
                failures);

            // 6. 恢复写盘并走自动退避重试（+5s）：不重弹确认框、单次原子写入完成便签、清同源稍后、
            //    一次性清除提醒中心全部同源条目（noteKey1 与 noteKey3），剩余 cdKey 仍在且平滑获焦！
            ActivateForKeyboard(center);
            var retryBtn1 = FindByAutomationId<Button>(noteRow1, "ReminderEntryRetryButton");
            Keyboard.Focus(retryBtn1);
            Settle(center);

            files.FailWrites = false;
            files.ResetCounts();
            clock.UtcNow = clock.UtcNow.AddSeconds(5);
            coordinator.Tick(clock.UtcNow);
            Settle(center);
            Settle(main);

            var reloaded = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            var reloadedNote = reloaded.Snapshot.Settings.Notes.Single(n => n.Id == targetNote.Id);
            var remainingCdAckBtn = FindEntryButton(FindRow(center, cdKey), "知道了：");
            var futureDueAfterComplete = workspace.GetDueReminderOccurrences(BaseDueUtc.AddHours(3));

            Check(
                files.CommitCount == 1 &&
                reloadedNote.IsCompleted &&
                reloaded.Snapshot.Settings.ReminderStates[noteRule1.Id].ActiveSnooze is null &&
                reloaded.Snapshot.Settings.ReminderStates[noteRule2.Id].ActiveSnooze is null &&
                reloaded.Snapshot.Settings.ReminderStates[noteRule3.Id].ActiveSnooze is null &&
                !futureDueAfterComplete.Any(o => o.Source.Kind == ReminderSourceKind.Note && o.Source.Id == targetNote.Id) &&
                coordinator.ActiveEntryCount == 1 &&
                center.OrderedKeys.SequenceEqual([cdKey]) &&
                center.IsVisible &&
                !Application.Current.Windows.OfType<ConfirmationDialog>().Any(w => w.IsVisible) &&
                ReferenceEquals(Keyboard.FocusedElement, remainingCdAckBtn),
                $"#403 AC2：退避重试完成结果、同源清理或剩余项移焦异常：commits={files.CommitCount}, completed={reloadedNote.IsCompleted}, " +
                $"entries={coordinator.ActiveEntryCount}, focused={Keyboard.FocusedElement}",
                failures);

            // 144 DPI 实拍：多条提醒完成便签后，提醒中心剩余倒计时项获焦 + 管理窗口联动更新态！
            CaptureAt144Dpi(center, captureDir, "403-draft17-after-complete-remaining-focus", failures);
            CaptureAt144Dpi(main, captureDir, "403-main-after-complete-synced", failures);
        }
        finally
        {
            coordinator?.Dispose();
            if (main is not null) CloseWindow(main);
            calendar?.Dispose();
            WindowValidationInput.Pump(System.Windows.Threading.Dispatcher.CurrentDispatcher);
            DeleteSettingsFiles(settingsPath);
            DeleteFileIfPresent(logPath);
            Check(
                CountPaletteChangedSubscribers() == baselineSubscribers,
                "#403 AC2：完成确认与竞态场景关闭后泄漏 PaletteChanged 订阅。",
                failures);
        }
    }

    // AC3：同场景实测对照「知道了」「稍后提醒」「完成便签」三条路径；验证多条移焦、最后一条自动关闭、送达失败期间打开来源仍可达。
    private static void VerifyThreePathComparisonAndDeliveryFailureSourceAccess(
        ApplicationTheme theme,
        ICollection<string> failures)
    {
        var baselineSubscribers = CountPaletteChangedSubscribers();
        var settingsPath = CreateTempSettingsPath("ac3-three-paths");
        var logPath = settingsPath + ".jsonl";
        var files = new RecordingFaultFileOperations(settingsPath);
        HolidayCalendar? calendar = null;
        MainWindow? main = null;
        ReminderDeliveryCoordinator? coordinator = null;

        try
        {
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();

            var clock = new MutableClock(BaseDueUtc.AddMinutes(-5));
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock, fileOperations: files));

            var ruleAck = new FixedIntervalReminderRule("prd403-ac3-ack", BaseDueUtc, new ReminderInterval(30));
            var ruleSnooze = new FixedIntervalReminderRule("prd403-ac3-snooze", BaseDueUtc, new ReminderInterval(30));
            var ruleComplete = new FixedIntervalReminderRule("prd403-ac3-complete", BaseDueUtc, new ReminderInterval(30));

            RequireApply(workspace, new SaveNoteChange(
                null, "三路径对照-知道了", new DateTime(2026, 7, 17), false, [], [ruleAck]), "知道了便签", failures);
            RequireApply(workspace, new SaveNoteChange(
                null, "三路径对照-稍后提醒", new DateTime(2026, 7, 17), false, [], [ruleSnooze]), "稍后便签", failures);
            RequireApply(workspace, new SaveNoteChange(
                null, "三路径对照-完成便签", new DateTime(2026, 7, 17), false, [], [ruleComplete]), "完成便签", failures);

            var noteAck = workspace.Snapshot.Settings.Notes.Single(n => n.Text == "三路径对照-知道了");
            var noteSnooze = workspace.Snapshot.Settings.Notes.Single(n => n.Text == "三路径对照-稍后提醒");
            var noteComplete = workspace.Snapshot.Settings.Notes.Single(n => n.Text == "三路径对照-完成便签");

            var keyAck = new ActiveReminderOccurrenceKey(ruleAck.Id, BaseDueUtc);
            var keySnooze = new ActiveReminderOccurrenceKey(ruleSnooze.Id, BaseDueUtc);
            var keyComplete = new ActiveReminderOccurrenceKey(ruleComplete.Id, BaseDueUtc);

            calendar = new HolidayCalendar(AppContext.BaseDirectory);
            var logger = new DiagnosticLogger(logPath);
            main = new MainWindow(workspace, calendar, logger, AppContext.BaseDirectory);
            PrepareOffscreen(main);
            main.Show();
            main.ShowWorkspace(WorkspaceKind.Countdowns);
            Settle(main);

            // 1. 送达失败期间「打开来源」依然可用并准确打开且聚焦来源！
            files.FailWrites = true;
            coordinator = CreateCoordinator(workspace, logger, (kind, id) => main.OpenReminderSource(kind, id));
            clock.UtcNow = BaseDueUtc;
            coordinator.Tick(clock.UtcNow);
            var center = coordinator.ActiveSurface as ReminderCenterWindow
                ?? throw new InvalidOperationException("#403 AC3：三路径提醒中心未打开。");
            Settle(center);
            WindowValidationInput.WaitUntil(center.Dispatcher, () => center.IsFailureVisible(keyAck), 2000);
            Settle(center);

            var ackOpenSourceBtn = FindEntryButton(FindRow(center, keyAck), "打开便签来源：");
            main.WindowState = WindowState.Minimized;
            Settle(main);
            Check(
                center.IsFailureVisible(keyAck) &&
                !center.IsAcknowledgeEnabled(keyAck) &&
                ackOpenSourceBtn.IsEnabled &&
                WindowValidationInput.InvokeButton(ackOpenSourceBtn),
                "#403 AC3：送达失败期间打开来源按钮应保持可用。",
                failures);
            Settle(main);
            Check(
                main.WindowState == WindowState.Normal &&
                main.CurrentWorkspace == WorkspaceKind.Notes &&
                Keyboard.FocusedElement is Button { Tag: string deliveryFailOpenId } &&
                string.Equals(deliveryFailOpenId, noteAck.Id, StringComparison.OrdinalIgnoreCase),
                $"#403 AC3：送达失败期间点击打开来源未准确揭示并聚焦便签：focused={Keyboard.FocusedElement}",
                failures);

            // 恢复写盘并推进 +5s 自动完成三条送达确认。
            files.FailWrites = false;
            clock.UtcNow = BaseDueUtc.AddSeconds(5);
            coordinator.Tick(clock.UtcNow);
            Settle(center);
            WindowValidationInput.WaitUntil(
                center.Dispatcher,
                () => center.IsAcknowledgeEnabled(keyAck) &&
                      center.IsAcknowledgeEnabled(keySnooze) &&
                      center.IsAcknowledgeEnabled(keyComplete),
                2000);
            Settle(center);

            // 2. 路径一：「知道了」-> 不改变完成状态，移除该条并平滑聚焦剩余项！
            ActivateForKeyboard(center);
            var ackBtn = FindEntryButton(FindRow(center, keyAck), "知道了：");
            Keyboard.Focus(ackBtn);
            Settle(center);
            Check(WindowValidationInput.InvokeButton(ackBtn), "#403 AC3：无法点击知道了。", failures);
            Settle(center);

            var snoozeAckBtn = FindEntryButton(FindRow(center, keySnooze), "知道了：");
            Check(
                !workspace.Snapshot.Settings.Notes.Single(n => n.Id == noteAck.Id).IsCompleted &&
                coordinator.ActiveEntryCount == 2 &&
                ReferenceEquals(Keyboard.FocusedElement, snoozeAckBtn),
                $"#403 AC3：路径一「知道了」改变了完成状态或未将焦点移至剩余项：completed={workspace.Snapshot.Settings.Notes.Single(n => n.Id == noteAck.Id).IsCompleted}, focused={Keyboard.FocusedElement}",
                failures);

            // 3. 路径二：「稍后提醒」-> 不改变完成状态，移除该条并平滑聚焦最后一条！
            var snoozeBtn = FindByAutomationId<Button>(FindRow(center, keySnooze), "ReminderEntrySnoozeButton");
            ValidationExercises.SelectReminderSnoozeMenuItem(center, snoozeBtn, snoozeBtn.ContextMenu!, ReminderSnoozeOption.TenMinutes);
            Settle(center);

            var completeAckBtn = FindEntryButton(FindRow(center, keyComplete), "知道了：");
            Check(
                !workspace.Snapshot.Settings.Notes.Single(n => n.Id == noteSnooze.Id).IsCompleted &&
                workspace.Snapshot.Settings.ReminderStates[ruleSnooze.Id].ActiveSnooze is not null &&
                coordinator.ActiveEntryCount == 1 &&
                ReferenceEquals(Keyboard.FocusedElement, completeAckBtn),
                $"#403 AC3：路径二「稍后提醒」改变了完成状态或未移焦最后一条：completed={workspace.Snapshot.Settings.Notes.Single(n => n.Id == noteSnooze.Id).IsCompleted}, focused={Keyboard.FocusedElement}",
                failures);

            // 4. 路径三：「完成便签」-> 确认后标为已完成、停止后续提醒，且作为最后一条完成后提醒中心自动关闭！
            var completeBtn = FindEntryButton(FindRow(center, keyComplete), "完成便签：");
            ValidationExercises.QueueConfirmationDialogResponse(center, confirm: true);
            Check(WindowValidationInput.InvokeButton(completeBtn), "#403 AC3：无法点击最后一条完成便签。", failures);
            Settle(center);

            var reloaded = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            var futureDue = reloaded.GetDueReminderOccurrences(BaseDueUtc.AddHours(2));

            Check(
                !reloaded.Snapshot.Settings.Notes.Single(n => n.Id == noteAck.Id).IsCompleted &&
                !reloaded.Snapshot.Settings.Notes.Single(n => n.Id == noteSnooze.Id).IsCompleted &&
                reloaded.Snapshot.Settings.Notes.Single(n => n.Id == noteComplete.Id).IsCompleted &&
                coordinator.ActiveEntryCount == 0 &&
                coordinator.ActiveSurfaceCount == 0 &&
                !center.IsVisible &&
                futureDue.Any(o => o.Source.Id == noteAck.Id) &&
                futureDue.Any(o => o.Source.Id == noteSnooze.Id) &&
                !futureDue.Any(o => o.Source.Id == noteComplete.Id),
                "#403 AC3：三路径对照完成状态、后续周期或最后一条自动关闭中心不符。",
                failures);
        }
        finally
        {
            coordinator?.Dispose();
            if (main is not null) CloseWindow(main);
            calendar?.Dispose();
            WindowValidationInput.Pump(System.Windows.Threading.Dispatcher.CurrentDispatcher);
            DeleteSettingsFiles(settingsPath);
            DeleteFileIfPresent(logPath);
            Check(
                CountPaletteChangedSubscribers() == baselineSubscribers,
                "#403 AC3：三路径对照场景关闭后泄漏 PaletteChanged 订阅。",
                failures);
        }
    }

    private static ReminderDeliveryCoordinator CreateCoordinator(
        DesktopWorkspace workspace,
        DiagnosticLogger logger,
        Action<ReminderSourceKind, string>? openSource) =>
        new(
            workspace,
            () =>
            {
                var window = new ReminderCenterWindow(logger: logger, assetRoot: AppContext.BaseDirectory);
                PrepareOffscreen(window);
                return window;
            },
            openSource,
            logger.Error);

    private static string CaptureAt144Dpi(
        Window window,
        string directory,
        string name,
        ICollection<string> failures)
    {
        var root = (FrameworkElement)window.Content;
        return CaptureElementAt144Dpi(root, directory, name, failures);
    }

    private static string CaptureConfirmationAt144Dpi(
        ConfirmationDialog dialog,
        string directory,
        string name,
        ICollection<string> failures)
    {
        dialog.UpdateLayout();
        var root = VisualTreeHelper.GetChildrenCount(dialog) > 0 && VisualTreeHelper.GetChild(dialog, 0) is FrameworkElement visualRoot
            ? visualRoot
            : (FrameworkElement)dialog.Content;
        return CaptureElementAt144Dpi(root, directory, name, failures);
    }

    private static string CaptureElementAt144Dpi(
        FrameworkElement root,
        string directory,
        string name,
        ICollection<string> failures)
    {
        if (!MinminCountdown.ValidationReport.ShouldCaptureAuxiliaryEvidence()) return string.Empty;
        const double dpi = 144.0;
        const double scale = dpi / 96.0;
        root.UpdateLayout();
        var widthDip = Math.Max(1.0, root.ActualWidth);
        var heightDip = Math.Max(1.0, root.ActualHeight);
        var pixelWidth = Math.Max(1, (int)Math.Ceiling(widthDip * scale));
        var pixelHeight = Math.Max(1, (int)Math.Ceiling(heightDip * scale));

        var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);
        bitmap.Render(root);

        var fullPath = Path.Combine(directory, $"{name}.png");
        using (var stream = File.Create(fullPath))
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            encoder.Save(stream);
        }

        Check(File.Exists(fullPath) && new FileInfo(fullPath).Length > 0, $"#403 144 DPI 实拍写入失败：{fullPath}", failures);
        return fullPath;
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
            $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfff}-reminder-source-403");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static bool FiltersEqual(DesktopWorkspaceFilter left, DesktopWorkspaceFilter right) =>
        left.MatchMode == right.MatchMode &&
        left.UntaggedOnly == right.UntaggedOnly &&
        left.CountdownStatus == right.CountdownStatus &&
        left.NoteStatus == right.NoteStatus &&
        string.Equals(left.NoteSearch, right.NoteSearch, StringComparison.Ordinal) &&
        string.Equals(left.NoteDate, right.NoteDate, StringComparison.Ordinal) &&
        left.UndatedNotesOnly == right.UndatedNotesOnly &&
        left.SelectedTagIds.SequenceEqual(right.SelectedTagIds, StringComparer.OrdinalIgnoreCase);

    private static T FindByName<T>(FrameworkElement root, string name) where T : FrameworkElement =>
        root.FindName(name) as T
        ?? throw new InvalidOperationException($"#403 未找到控件 {name}。");

    private static Border FindRow(DependencyObject root, ActiveReminderOccurrenceKey key) =>
        VisualDescendants<Border>(root)
            .Single(candidate => candidate.Tag is ActiveReminderOccurrenceKey k && k == key);

    private static Button FindEntryButton(DependencyObject row, string accessibleNamePrefix) =>
        VisualDescendants<Button>(row)
            .Single(button => (AutomationProperties.GetName(button) ?? string.Empty).StartsWith(accessibleNamePrefix, StringComparison.Ordinal));

    private static T FindByAutomationId<T>(DependencyObject root, string id) where T : DependencyObject =>
        VisualDescendants<T>(root)
            .Single(candidate => string.Equals(AutomationProperties.GetAutomationId(candidate), id, StringComparison.Ordinal));

    private static Rect BoundsIn(FrameworkElement element, UIElement ancestor) =>
        element.TransformToAncestor(ancestor).TransformBounds(new Rect(element.RenderSize));

    private static int CountPaletteChangedSubscribers()
    {
        var field = typeof(ApplicationTheme).GetField(
            nameof(ApplicationTheme.PaletteChanged),
            BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("找不到 ApplicationTheme.PaletteChanged 事件字段。");
        if (field.GetValue(null) is not Delegate multicast)
        {
            return 0;
        }

        return multicast.GetInvocationList().Count(handler =>
            !(handler.Method.DeclaringType == typeof(ConfirmationDialog) &&
              string.Equals(handler.Method.Name, "OnSharedPaletteChanged", StringComparison.Ordinal)));
    }

    private static DesktopWorkspaceChangeResult RequireApply(
        DesktopWorkspace workspace,
        DesktopWorkspaceChange change,
        string label,
        ICollection<string> failures)
    {
        var result = workspace.Apply(change);
        if (!result.Succeeded)
        {
            failures.Add($"#403 夹具 {label} 失败：{result.Error}");
        }

        return result;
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

    [DllImport("user32.dll", EntryPoint = "PostMessageW", ExactSpelling = true)]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private static void Settle(Window window)
    {
        for (var pass = 0; pass < 3; pass++)
        {
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
        }
    }

    private static string CreateTempSettingsPath(string tag) =>
        Path.Combine(
            Path.GetTempPath(),
            $"MinminCountdown-403-{tag}-{Guid.NewGuid():N}.settings.json");

    private static void CloseWindow(Window window)
    {
        if (window.IsVisible)
        {
            window.Close();
        }
    }

    private static void DeleteFileIfPresent(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static void Check(bool condition, string failure, ICollection<string> failures)
    {
        if (!condition)
        {
            failures.Add(failure);
        }
    }
}
