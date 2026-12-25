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

// #402（PRD #377 · 故事 24、25、27 · 稿 17、20）：
// 1. 真正渲染且送达写入成功前禁用处置，失败时就近显示清晰错误与手动「立即重试」入口，打开来源仍可用；
//    知道了、稍后（预设/自定义）、完成便签分别注入写入失败，证明原条目与领域状态完整保留且不提前触发离场。
// 2. 可控时钟严格验证 5、10、20 秒及此后 30 秒上限退避；快速连点/重入/IsRepeat 不重复解决；
//    成功仅一次移除，基础重复规则继续按原周期生效。
// 3. 「全部知道了」单次原子事务处理原批次：失败期间追加新提醒、失效旧来源（删除/完成/移规），
//    恢复并手动点击重试或自动退避重试，只处理原批次仍有效条目，新到达不误消、旧项不复活，重开持久化核对一致。
internal static class ReminderDeliveryAndBatchRetryScenario
{
    private const string Draft20NoteTitle = "回家路上取冲洗好的照片。";
    private const string Draft17CountdownTitle = "插画展闭幕";
    // 2026-07-17 16:30:00 +08:00（与稿 17 / 稿 20 一致）
    private static readonly DateTimeOffset DuskDueUtc = new(2026, 7, 17, 8, 30, 0, TimeSpan.Zero);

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
        public Action? OnWriteAttempt { get; set; }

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
            OnWriteAttempt?.Invoke();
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
        VerifyRenderBeforeDeliveryWriteAndDispositionFailurePreservation(theme, captureDir, failures);
        VerifyBackoffLadderRepeatActivationAndBaseRepeatingRule(theme, failures);
        VerifyAcknowledgeAllOriginalBatchAtomicRetryAndReload(theme, captureDir, failures);
    }

    // AC1（稿 20）：
    // 1. 真正渲染且送达写入落盘成功前禁用处置；送达写失败时就近显示清晰错误与「立即重试」入口，打开来源仍可用；
    // 2. 知道了、稍后（预设 + 自定义）、完成便签分别注入写盘失败，原条目留存且不提前触发离场动画，
    //    内存与磁盘领域状态完整保原状，且失败条目不被误扫入「全部知道了」。
    private static void VerifyRenderBeforeDeliveryWriteAndDispositionFailurePreservation(
        ApplicationTheme theme,
        string captureDir,
        ICollection<string> failures)
    {
        VerifyRenderOrderAndDeliveryFailureDraft20(theme, captureDir, failures);
        VerifySingleDispositionWriteFailure(theme, captureDir, DispositionFailureKind.Acknowledge, failures);
        VerifySingleDispositionWriteFailure(theme, captureDir, DispositionFailureKind.SnoozePreset, failures);
        VerifySingleDispositionWriteFailure(theme, captureDir, DispositionFailureKind.SnoozeCustom, failures);
        VerifySingleDispositionWriteFailure(theme, captureDir, DispositionFailureKind.CompleteNote, failures);
        VerifyFailedEntryExcludedFromAcknowledgeAllEligibility(theme, failures);
    }

    private enum DispositionFailureKind
    {
        Acknowledge,
        SnoozePreset,
        SnoozeCustom,
        CompleteNote
    }

    private static void VerifyRenderOrderAndDeliveryFailureDraft20(
        ApplicationTheme theme,
        string captureDir,
        ICollection<string> failures)
    {
        var baselineSubscribers = CountPaletteChangedSubscribers();
        var settingsPath = CreateTempSettingsPath("ac1-delivery-order");
        var files = new RecordingFaultFileOperations(settingsPath);
        ReminderDeliveryCoordinator? coordinator = null;
        try
        {
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();

            var clock = new MutableClock(DuskDueUtc.AddMinutes(-2));
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock, fileOperations: files));
            RequireApply(workspace, new SaveNoteChange(
                null,
                Draft20NoteTitle,
                new DateTime(2026, 7, 17),
                false,
                [],
                ReminderSchedule.CreateRepeating(DuskDueUtc, 30)), "稿 20 送达失败便签", failures);
            var note = workspace.Snapshot.Settings.Notes.Single();
            var rule = note.ReminderRules.Single();
            var key = new ActiveReminderOccurrenceKey(rule.Id, DuskDueUtc);
            var canonicalBeforeDelivery = SettingsContract.SerializeCanonical(workspace.Snapshot.Settings);
            var diskBeforeDelivery = File.ReadAllText(settingsPath);

            var openedSources = new List<(ReminderSourceKind Kind, string Id)>();
            coordinator = CreateCoordinator(workspace, (kind, id) => openedSources.Add((kind, id)));

            // 1. 到达时打开窗口，但尚未泵送 Render Probe 前：0 次送达写盘，全部处置禁用，打开来源可用，无失败条/重试按钮。
            files.ResetCounts();
            files.FailWrites = true;
            var writeObservedRenderedCount = -1;
            var writeObservedDispositionsDisabled = false;
            var writeObservedOpenSourceEnabled = false;
            var writeObservedConfirmed = true;
            files.OnWriteAttempt = () =>
            {
                if (coordinator.ActiveSurface is ReminderCenterWindow activeWindow)
                {
                    writeObservedRenderedCount = activeWindow.RenderedEntryCount;
                    writeObservedDispositionsDisabled =
                        !activeWindow.IsAcknowledgeEnabled(key) &&
                        !activeWindow.IsSnoozeEnabled(key) &&
                        !activeWindow.IsCompleteEnabled(key) &&
                        !activeWindow.IsAcknowledgeAllEnabled;
                    writeObservedOpenSourceEnabled = activeWindow.IsOpenSourceEnabled(key);
                    writeObservedConfirmed = coordinator.ActiveOccurrenceConfirmed;
                }
            };

            clock.UtcNow = DuskDueUtc.AddMinutes(1);
            coordinator.Tick(clock.UtcNow);
            var center = coordinator.ActiveSurface as ReminderCenterWindow
                ?? throw new InvalidOperationException("#402 AC1：到点提醒未打开提醒中心。");

            Check(
                center.IsVisible &&
                center.RenderedEntryCount == 0 &&
                files.WriteAttemptCount == 0 &&
                !coordinator.ActiveOccurrenceRendered &&
                !coordinator.ActiveOccurrenceConfirmed &&
                !center.IsAcknowledgeEnabled(key) &&
                !center.IsSnoozeEnabled(key) &&
                !center.IsCompleteEnabled(key) &&
                !center.IsAcknowledgeAllEnabled &&
                center.IsOpenSourceEnabled(key) &&
                !center.IsFailureVisible(key) &&
                !VisualDescendants<Button>(center).Any(b =>
                    AutomationProperties.GetAutomationId(b) == "ReminderEntryRetryButton") &&
                workspace.Snapshot.Settings.ReminderStates.Count == 0,
                $"#402 AC1：渲染完成前提前写入或提前启用了处置：rendered={center.RenderedEntryCount}, writes={files.WriteAttemptCount}, " +
                $"ack={center.IsAcknowledgeEnabled(key)}, openSource={center.IsOpenSourceEnabled(key)}",
                failures);

            // 2. 泵送真实 WPF 渲染探针：先渲染再发起送达写入 -> 写盘期间处置仍禁用 -> 写入失败后保原状并呈现错误与「立即重试」。
            Settle(center);
            WindowValidationInput.WaitUntil(center.Dispatcher, () => center.IsFailureVisible(key), 2000);
            Settle(center);
            files.OnWriteAttempt = null;

            Check(
                files.WriteAttemptCount == 1 &&
                files.CommitCount == 0 &&
                writeObservedRenderedCount == 1 &&
                !writeObservedConfirmed &&
                writeObservedDispositionsDisabled &&
                writeObservedOpenSourceEnabled,
                $"#402 AC1：渲染与送达写入先后顺序异常：writes={files.WriteAttemptCount}, commits={files.CommitCount}, " +
                $"renderedAtWrite={writeObservedRenderedCount}, confirmedAtWrite={writeObservedConfirmed}, " +
                $"disabledAtWrite={writeObservedDispositionsDisabled}, openSourceAtWrite={writeObservedOpenSourceEnabled}",
                failures);

            var row = FindRow(center, key);
            var errorText = FindByAutomationId<TextBlock>(row, "ReminderEntryDeliveryError");
            var retryBtn = FindByAutomationId<Button>(row, "ReminderEntryRetryButton");
            var retryHint = FindByAutomationId<TextBlock>(row, "ReminderEntryRetryScheduleHint");
            var openSourceBtn = FindEntryButton(row, "打开便签来源：");
            var ackBtn = FindEntryButton(row, "知道了：");
            var snoozeBtn = FindByAutomationId<Button>(row, "ReminderEntrySnoozeButton");
            var completeBtn = FindEntryButton(row, "完成便签：");
            var ackAllBtn = FindByAutomationId<Button>(center, "ReminderCenterAcknowledgeAll");
            var sourceLabel = VisualDescendants<TextBlock>(row).Single(t => t.Text == "便签");

            var leftSpread = Math.Abs(BoundsIn(retryBtn, center).Left - BoundsIn(sourceLabel, center).Left);
            var cardBrush = RequiredSolidBrush(center, "ReminderCardBrush");
            var errorBrush = (SolidColorBrush)errorText.Foreground;
            var retryHintBrush = (SolidColorBrush)retryHint.Foreground;
            var retryFgBrush = (SolidColorBrush)retryBtn.Foreground;
            var retryBgBrush = (SolidColorBrush)retryBtn.Background;

            Check(
                coordinator.ActiveEntryCount == 1 &&
                !coordinator.ActiveOccurrenceConfirmed &&
                coordinator.GetFailureCount(key) == 1 &&
                coordinator.GetNextRetryUtc(key) == clock.UtcNow.AddSeconds(5) &&
                errorText.IsVisible &&
                errorText.Text == "送达状态保存失败，正在自动重试。打开来源仍然可用。" &&
                AutomationProperties.GetLiveSetting(errorText) == AutomationLiveSetting.Assertive &&
                retryBtn.IsVisible &&
                retryBtn.IsEnabled &&
                string.Equals(retryBtn.Content as string, "立即重试", StringComparison.Ordinal) &&
                retryHint.IsVisible &&
                retryHint.Text == "5 秒后自动重试" &&
                leftSpread <= 0.5 &&
                !ackBtn.IsEnabled &&
                !snoozeBtn.IsEnabled &&
                !completeBtn.IsEnabled &&
                !ackAllBtn.IsEnabled &&
                openSourceBtn.IsEnabled &&
                ApplicationTheme.MeetsContrast(cardBrush, errorBrush, 4.5) &&
                ApplicationTheme.MeetsContrast(cardBrush, retryHintBrush, 4.5) &&
                ApplicationTheme.MeetsContrast(retryBgBrush, retryFgBrush, 4.5) &&
                SettingsContract.SerializeCanonical(workspace.Snapshot.Settings) == canonicalBeforeDelivery &&
                File.ReadAllText(settingsPath) == diskBeforeDelivery &&
                !new SettingsStore(clock: clock).Load(settingsPath).Settings.ReminderStates.ContainsKey(rule.Id),
                $"#402 AC1：送达失败态 UI/左轴/对比度/按钮门禁或领域原状异常：errVis={errorText.IsVisible}, retryVis={retryBtn.IsVisible}, " +
                $"hint={retryHint.Text}, leftSpread={leftSpread:0.##}, ackEn={ackBtn.IsEnabled}, openEn={openSourceBtn.IsEnabled}",
                failures);

            // 打开来源在送达失败期间依然真实可用！
            var openSourceInvoked = WindowValidationInput.InvokeButton(openSourceBtn);
            Settle(center);
            Check(
                openSourceInvoked &&
                openedSources.Count == 1 &&
                openedSources[0] == (ReminderSourceKind.Note, note.Id),
                $"#402 AC1：送达失败期间点击「打开来源」未真实触发来源导航：invoked={openSourceInvoked}, opened={openedSources.Count}",
                failures);

            // 稿 20 144 DPI 实拍（460 DIP 正常日间态）。
            CaptureAt144Dpi(center, captureDir, "460-delivery-failure-draft20", failures);

            // 400 DIP 窄宽与高对比度下错误与重试按钮不裁切、可读、无订阅泄漏。
            center.Width = 400;
            Settle(center);
            var contentPanel = (Panel)FindByAutomationId<WrapPanel>(row, "ReminderEntryActionsPrimaryRow").Parent;
            var retryRect400 = BoundsIn(retryBtn, contentPanel);
            var hintRect400 = BoundsIn(retryHint, contentPanel);
            Check(
                retryRect400.Left >= -0.5 &&
                retryRect400.Right <= contentPanel.ActualWidth + 0.5 &&
                hintRect400.Right <= contentPanel.ActualWidth + 0.5,
                $"#402 AC1：400 DIP 下重试按钮或退避提示被裁切：retry={retryRect400}, hint={hintRect400}, width={contentPanel.ActualWidth:0.##}",
                failures);

            var hcPalette = new ApplicationTheme.SystemContrastPalette(
                Window: Color.FromRgb(0x0B, 0x10, 0x18),
                WindowText: Colors.White,
                Control: Color.FromRgb(0x1C, 0x25, 0x33),
                ControlText: Colors.White,
                Highlight: Color.FromRgb(0xFF, 0xD6, 0x0A),
                HighlightText: Colors.Black,
                GrayText: Color.FromRgb(0x8A, 0x96, 0xA6));
            using (var hc = ApplicationTheme.OverrideHighContrastForValidation(true))
            {
                hc.ChangeColors(hcPalette);
                Settle(center);
                Check(
                    retryBtn.Background is SolidColorBrush { Color: var hcRetryBg } && hcRetryBg == hcPalette.Window &&
                    retryBtn.Foreground is SolidColorBrush { Color: var hcRetryFg } && hcRetryFg == hcPalette.WindowText &&
                    errorText.Foreground is SolidColorBrush { Color: var hcErrFg } && hcErrFg == hcPalette.WindowText,
                    $"#402 AC1：高对比度下送达错误或重试按钮未映射系统色：retryBg={retryBtn.Background}, retryFg={retryBtn.Foreground}",
                    failures);
            }
            theme.Apply();
            center.Width = 460;
            Settle(center);

            // 3. 恢复写盘并键盘激活「立即重试」-> 单次提交确认送达、卸载重试按钮、开放全部处置并将焦点平稳移到「知道了」。
            files.FailWrites = false;
            files.ResetCounts();
            ActivateForKeyboard(center);
            Keyboard.Focus(retryBtn);
            Settle(center);
            WindowValidationInput.RaiseKey(retryBtn, Key.Enter);
            Settle(center);

            var expectedOccurrenceKey = ReminderOccurrenceKey.Create(rule, DuskDueUtc).ToString();
            var reloaded = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            Check(
                files.CommitCount == 1 &&
                coordinator.ActiveOccurrenceConfirmed &&
                coordinator.GetFailureCount(key) == 0 &&
                coordinator.GetNextRetryUtc(key) is null &&
                !center.IsFailureVisible(key) &&
                !VisualDescendants<Button>(row).Any(b =>
                    AutomationProperties.GetAutomationId(b) == "ReminderEntryRetryButton") &&
                center.IsAcknowledgeEnabled(key) &&
                center.IsSnoozeEnabled(key) &&
                center.IsCompleteEnabled(key) &&
                center.IsAcknowledgeAllEnabled &&
                ReferenceEquals(Keyboard.FocusedElement, ackBtn) &&
                workspace.Snapshot.Settings.ReminderStates[rule.Id].LastDeliveredOccurrenceKey == expectedOccurrenceKey &&
                reloaded.Snapshot.Settings.ReminderStates[rule.Id].LastDeliveredOccurrenceKey == expectedOccurrenceKey,
                $"#402 AC1：恢复后手动重试送达结果异常：commits={files.CommitCount}, confirmed={coordinator.ActiveOccurrenceConfirmed}, " +
                $"ackEn={center.IsAcknowledgeEnabled(key)}, focused={Keyboard.FocusedElement}",
                failures);
        }
        finally
        {
            coordinator?.Dispose();
            WindowValidationInput.Pump(System.Windows.Threading.Dispatcher.CurrentDispatcher);
            DeleteSettingsFiles(settingsPath);
            Check(
                CountPaletteChangedSubscribers() == baselineSubscribers,
                "#402 AC1：送达顺序与稿 20 场景关闭后泄漏 PaletteChanged 订阅。",
                failures);
        }
    }

    private static void VerifySingleDispositionWriteFailure(
        ApplicationTheme theme,
        string captureDir,
        DispositionFailureKind kind,
        ICollection<string> failures)
    {
        var baselineSubscribers = CountPaletteChangedSubscribers();
        var settingsPath = CreateTempSettingsPath($"ac1-disp-{kind}");
        var files = new RecordingFaultFileOperations(settingsPath);
        ReminderDeliveryCoordinator? coordinator = null;
        try
        {
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();

            var clock = new MutableClock(DuskDueUtc.AddMinutes(-2));
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock, fileOperations: files));
            RequireApply(workspace, new SaveNoteChange(
                null,
                Draft20NoteTitle,
                new DateTime(2026, 7, 17),
                false,
                [],
                ReminderSchedule.CreateRepeating(DuskDueUtc, 30)), $"处置失败夹具-{kind}", failures);
            var note = workspace.Snapshot.Settings.Notes.Single();
            var rule = note.ReminderRules.Single();
            var originalRule = rule;
            var key = new ActiveReminderOccurrenceKey(rule.Id, DuskDueUtc);

            var openedSources = new List<(ReminderSourceKind Kind, string Id)>();
            coordinator = CreateCoordinator(workspace, (srcKind, srcId) => openedSources.Add((srcKind, srcId)));
            clock.UtcNow = DuskDueUtc.AddMinutes(1);
            coordinator.Tick(clock.UtcNow);
            var center = coordinator.ActiveSurface as ReminderCenterWindow
                ?? throw new InvalidOperationException($"#402 AC1 [{kind}]：提醒中心未打开。");
            Settle(center);
            WindowValidationInput.WaitUntil(center.Dispatcher, () => center.IsAcknowledgeEnabled(key), 2000);
            Settle(center);

            var row = FindRow(center, key);
            var beforeCanonical = SettingsContract.SerializeCanonical(workspace.Snapshot.Settings);
            var beforeDisk = File.ReadAllText(settingsPath);
            var expectedCustomBeijing = ChinaStandardTime.ToBeijingTime(clock.UtcNow.AddMinutes(45));

            // 注入磁盘写入失败并执行对应处置。
            files.ResetCounts();
            files.FailWrites = true;
            var stateChangedDuringFailure = 0;
            EventHandler countChanges = (_, _) => stateChangedDuringFailure++;
            workspace.StateChanged += countChanges;
            try
            {
                switch (kind)
                {
                    case DispositionFailureKind.Acknowledge:
                        var ackBtn = FindEntryButton(row, "知道了：");
                        Check(WindowValidationInput.InvokeButton(ackBtn), $"#402 AC1 [{kind}]：无法点击知道了。", failures);
                        break;
                    case DispositionFailureKind.SnoozePreset:
                        var snoozeBtn = FindByAutomationId<Button>(row, "ReminderEntrySnoozeButton");
                        ValidationExercises.SelectReminderSnoozeMenuItem(
                            center, snoozeBtn, snoozeBtn.ContextMenu!, ReminderSnoozeOption.TenMinutes);
                        break;
                    case DispositionFailureKind.SnoozeCustom:
                        var customSnoozeBtn = FindByAutomationId<Button>(row, "ReminderEntrySnoozeButton");
                        ValidationExercises.SelectReminderSnoozeMenuItem(
                            center, customSnoozeBtn, customSnoozeBtn.ContextMenu!, ReminderSnoozeOption.Custom);
                        Settle(center);
                        var customDate = VisualDescendants<DatePicker>(row).Single();
                        var customTime = FindByAutomationId<TextBox>(row, "ReminderEntryCustomSnoozeTime");
                        var customConfirm = FindByAutomationId<Button>(row, "ReminderEntryCustomSnoozeConfirm");
                        customDate.SelectedDate = expectedCustomBeijing.Date;
                        customTime.Text = expectedCustomBeijing.ToString("HH:mm", CultureInfo.InvariantCulture);
                        Settle(center);
                        Check(WindowValidationInput.InvokeButton(customConfirm), $"#402 AC1 [{kind}]：无法点击确认自定义稍后。", failures);
                        break;
                    case DispositionFailureKind.CompleteNote:
                        ValidationExercises.QueueConfirmationDialogResponse(center, confirm: true);
                        var completeBtn = FindEntryButton(row, "完成便签：");
                        Check(WindowValidationInput.InvokeButton(completeBtn), $"#402 AC1 [{kind}]：无法点击完成便签。", failures);
                        break;
                }
                Settle(center);
            }
            finally
            {
                workspace.StateChanged -= countChanges;
            }

            // 核心断言：原条目留在提醒中心不消失、不提前触发淡出/离场动画、内存与磁盘领域状态完整保留、显示错误与重试、打开来源仍可用！
            var errorText = FindByAutomationId<TextBlock>(row, "ReminderEntryDeliveryError");
            var retryBtn = FindByAutomationId<Button>(row, "ReminderEntryRetryButton");
            var retryHint = FindByAutomationId<TextBlock>(row, "ReminderEntryRetryScheduleHint");
            var openSourceBtn = FindEntryButton(row, "打开便签来源：");
            var opacityAnimated = DependencyPropertyHelper.GetValueSource(row, UIElement.OpacityProperty).IsAnimated;
            var expectedErrorFragment = kind switch
            {
                DispositionFailureKind.Acknowledge => "“知道了”状态保存失败",
                DispositionFailureKind.SnoozePreset or DispositionFailureKind.SnoozeCustom => "稍后提醒状态保存失败",
                DispositionFailureKind.CompleteNote => "完成便签状态保存失败",
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };
            var stateAfterFailure = workspace.Snapshot.Settings.ReminderStates[rule.Id];
            var noteAfterFailure = workspace.Snapshot.Settings.Notes.Single();

            Check(
                files.WriteAttemptCount == 1 &&
                files.CommitCount == 0 &&
                stateChangedDuringFailure == 0 &&
                coordinator.ActiveEntryCount == 1 &&
                center.IsVisible &&
                ReferenceEquals(FindRow(center, key), row) &&
                row.IsVisible &&
                Math.Abs(row.Opacity - 1.0) <= 0.001 &&
                !opacityAnimated &&
                row.ActualHeight > 80 &&
                errorText.IsVisible &&
                errorText.Text.Contains(expectedErrorFragment, StringComparison.Ordinal) &&
                retryBtn.IsVisible &&
                retryBtn.IsEnabled &&
                retryHint.Text == "5 秒后自动重试" &&
                !center.IsAcknowledgeEnabled(key) &&
                !center.IsSnoozeEnabled(key) &&
                !center.IsCompleteEnabled(key) &&
                !center.IsAcknowledgeAllEnabled &&
                openSourceBtn.IsEnabled &&
                SettingsContract.SerializeCanonical(workspace.Snapshot.Settings) == beforeCanonical &&
                File.ReadAllText(settingsPath) == beforeDisk &&
                stateAfterFailure.LastDispositionOccurrenceKey is null &&
                stateAfterFailure.ActiveSnooze is null &&
                !noteAfterFailure.IsCompleted &&
                Equals(noteAfterFailure.ReminderRules.Single(), originalRule),
                $"#402 AC1 [{kind}]：处置写入失败未完整保留原条目与领域状态：commits={files.CommitCount}, entries={coordinator.ActiveEntryCount}, " +
                $"opacity={row.Opacity:0.##}, animated={opacityAnimated}, err={errorText.Text}, completed={noteAfterFailure.IsCompleted}",
                failures);

            var dispOpenSourceInvoked = WindowValidationInput.InvokeButton(openSourceBtn);
            Settle(center);
            Check(
                dispOpenSourceInvoked &&
                openedSources.Count == 1 &&
                openedSources[0] == (ReminderSourceKind.Note, note.Id),
                $"#402 AC1 [{kind}]：处置失败期间「打开来源」不可用：invoked={dispOpenSourceInvoked}, opened={openedSources.Count}。",
                failures);

            if (kind == DispositionFailureKind.CompleteNote)
            {
                CaptureAt144Dpi(center, captureDir, "460-disposition-failure-retained", failures);
            }

            // 恢复写盘并点击「立即重试」-> 单次提交成功、移除条目并关闭空中心（完成便签重试不再重弹确认框）。
            files.FailWrites = false;
            files.ResetCounts();
            Check(WindowValidationInput.InvokeButton(retryBtn), $"#402 AC1 [{kind}]：无法点击立即重试按钮。", failures);
            Settle(center);

            var reloaded = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            var reloadedState = reloaded.Snapshot.Settings.ReminderStates[rule.Id];
            var reloadedNote = reloaded.Snapshot.Settings.Notes.Single();
            var expectedOccurrenceKey = ReminderOccurrenceKey.Create(rule, DuskDueUtc).ToString();

            var finalStateMatches = kind switch
            {
                DispositionFailureKind.Acknowledge =>
                    reloadedState.LastDispositionOccurrenceKey == expectedOccurrenceKey &&
                    reloadedState.ActiveSnooze is null &&
                    !reloadedNote.IsCompleted,
                DispositionFailureKind.SnoozePreset =>
                    reloadedState.LastDispositionOccurrenceKey is null &&
                    reloadedState.ActiveSnooze?.SnoozeUntilUtc == clock.UtcNow.AddMinutes(10) &&
                    !reloadedNote.IsCompleted,
                DispositionFailureKind.SnoozeCustom =>
                    reloadedState.LastDispositionOccurrenceKey is null &&
                    reloadedState.ActiveSnooze?.SnoozeUntilUtc == expectedCustomBeijing.ToUniversalTime() &&
                    !reloadedNote.IsCompleted,
                DispositionFailureKind.CompleteNote =>
                    reloadedNote.IsCompleted &&
                    reloadedState.LastDispositionOccurrenceKey == expectedOccurrenceKey &&
                    reloadedState.ActiveSnooze is null,
                _ => false
            };

            Check(
                files.CommitCount == 1 &&
                coordinator.ActiveEntryCount == 0 &&
                coordinator.ActiveSurfaceCount == 0 &&
                !center.IsVisible &&
                finalStateMatches,
                $"#402 AC1 [{kind}]：恢复后手动重试结果或重开持久化不一致：commits={files.CommitCount}, entries={coordinator.ActiveEntryCount}, " +
                $"stateMatch={finalStateMatches}, completed={reloadedNote.IsCompleted}, disp={reloadedState.LastDispositionOccurrenceKey}, snooze={reloadedState.ActiveSnooze?.SnoozeUntilUtc:O}",
                failures);
        }
        finally
        {
            coordinator?.Dispose();
            WindowValidationInput.Pump(System.Windows.Threading.Dispatcher.CurrentDispatcher);
            DeleteSettingsFiles(settingsPath);
            Check(
                CountPaletteChangedSubscribers() == baselineSubscribers,
                $"#402 AC1 [{kind}]：处置失败场景关闭后泄漏 PaletteChanged 订阅。",
                failures);
        }
    }

    // 防误扫保护：若条目 A 正在等待稍后/完成失败重试，条目 B 就绪，点击「全部知道了」绝不误处理 A。
    private static void VerifyFailedEntryExcludedFromAcknowledgeAllEligibility(
        ApplicationTheme theme,
        ICollection<string> failures)
    {
        var settingsPath = CreateTempSettingsPath("ac1-eligibility-guard");
        var files = new RecordingFaultFileOperations(settingsPath);
        ReminderDeliveryCoordinator? coordinator = null;
        try
        {
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();

            var clock = new MutableClock(DuskDueUtc.AddMinutes(-2));
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock, fileOperations: files));
            var ruleA = new AbsoluteOnceReminderRule("prd402-elig-a", DuskDueUtc);
            var ruleB = new AbsoluteOnceReminderRule("prd402-elig-b", DuskDueUtc);
            RequireApply(workspace, new SaveNoteChange(null, "失败重试保活条目A", new DateTime(2026, 7, 17), false, [], [ruleA]), "条目A", failures);
            RequireApply(workspace, new SaveNoteChange(null, "正常就绪条目B", new DateTime(2026, 7, 17), false, [], [ruleB]), "条目B", failures);

            var keyA = new ActiveReminderOccurrenceKey(ruleA.Id, DuskDueUtc);
            var keyB = new ActiveReminderOccurrenceKey(ruleB.Id, DuskDueUtc);

            clock.UtcNow = DuskDueUtc;
            coordinator = CreateCoordinator(workspace);
            coordinator.Tick(clock.UtcNow);
            var center = coordinator.ActiveSurface as ReminderCenterWindow
                ?? throw new InvalidOperationException("#402 AC1：资格守卫提醒中心未打开。");
            Settle(center);
            WindowValidationInput.WaitUntil(
                center.Dispatcher,
                () => center.IsAcknowledgeEnabled(keyA) && center.IsAcknowledgeEnabled(keyB),
                2000);
            Settle(center);

            // 让 A 进入稍后写入失败重试态，随后恢复写盘并点击头部「全部知道了」。
            files.FailWrites = true;
            Check(center.RequestSnooze(keyA, ReminderSnoozeOption.TenMinutes), "#402 AC1：无法触发 A 稍后失败。", failures);
            Settle(center);
            Check(
                center.IsFailureVisible(keyA) &&
                !center.IsAcknowledgeEnabled(keyA) &&
                center.IsAcknowledgeEnabled(keyB) &&
                center.IsAcknowledgeAllEnabled,
                "#402 AC1：A 稍后失败且 B 就绪时，全部知道了应仅针对就绪项启用。",
                failures);

            files.FailWrites = false;
            files.ResetCounts();
            Check(center.RequestAcknowledgeAll(), "#402 AC1：无法点击全部知道了。", failures);
            Settle(center);

            Check(
                files.CommitCount == 1 &&
                coordinator.ActiveEntryCount == 1 &&
                center.OrderedKeys.SequenceEqual([keyA]) &&
                center.IsFailureVisible(keyA) &&
                workspace.Snapshot.Settings.ReminderStates[ruleA.Id].LastDispositionOccurrenceKey is null &&
                workspace.Snapshot.Settings.ReminderStates[ruleB.Id].LastDispositionOccurrenceKey ==
                    ReminderOccurrenceKey.Create(ruleB, DuskDueUtc).ToString(),
                "#402 AC1：条目 A 处于稍后失败重试态时被「全部知道了」误处置。",
                failures);
        }
        finally
        {
            coordinator?.Dispose();
            WindowValidationInput.Pump(System.Windows.Threading.Dispatcher.CurrentDispatcher);
            DeleteSettingsFiles(settingsPath);
        }
    }

    // AC2：可控时钟严格观察 5、10、20、30、30 秒上限退避（含提前 1 秒不触发负例）；
    // 手动重复激活（IsRepeat / 同步重入 / 连续双发）不重复解决；成功一次移除，基础重复规则继续有效。
    private static void VerifyBackoffLadderRepeatActivationAndBaseRepeatingRule(
        ApplicationTheme theme,
        ICollection<string> failures)
    {
        // 1. 送达失败 + 处置失败 5 -> 10 -> 20 -> 30 -> 30s 上限可控时钟阶梯 + 基础重复规则继续按 30 分钟生效。
        var baselineSubscribers = CountPaletteChangedSubscribers();
        var settingsPath = CreateTempSettingsPath("ac2-backoff-repeat");
        var files = new RecordingFaultFileOperations(settingsPath);
        ReminderDeliveryCoordinator? coordinator = null;
        try
        {
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();

            var clock = new MutableClock(DuskDueUtc.AddMinutes(-2));
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock, fileOperations: files));
            var repeatingRule = new FixedIntervalReminderRule("prd402-ac2-repeat", DuskDueUtc, new ReminderInterval(30));
            RequireApply(workspace, new SaveNoteChange(
                null,
                "退避阶梯与基础周期探针",
                new DateTime(2026, 7, 17),
                false,
                [],
                [repeatingRule]), "AC2 重复规则便签", failures);
            var key = new ActiveReminderOccurrenceKey(repeatingRule.Id, DuskDueUtc);

            files.FailWrites = true;
            files.ResetCounts();
            clock.UtcNow = DuskDueUtc;
            coordinator = CreateCoordinator(workspace);
            coordinator.Tick(clock.UtcNow);
            var center = coordinator.ActiveSurface as ReminderCenterWindow
                ?? throw new InvalidOperationException("#402 AC2：退避探针提醒中心未打开。");
            Settle(center);
            WindowValidationInput.WaitUntil(center.Dispatcher, () => center.IsFailureVisible(key), 2000);
            Settle(center);

            var row = FindRow(center, key);
            var retryHint = FindByAutomationId<TextBlock>(row, "ReminderEntryRetryScheduleHint");

            // 失败 1 -> +5s (t+5)
            Check(
                coordinator.GetFailureCount(key) == 1 &&
                coordinator.GetNextRetryUtc(key) == DuskDueUtc.AddSeconds(5) &&
                retryHint.Text == "5 秒后自动重试" &&
                files.WriteAttemptCount == 1,
                $"#402 AC2：送达第 1 次失败退避不符：count={coordinator.GetFailureCount(key)}, next={coordinator.GetNextRetryUtc(key):O}, hint={retryHint.Text}",
                failures);

            // 依次核验：+4s 不触发 -> +5s 失败 2(+10s=>t+15) -> +14s 不触发 -> +15s 失败 3(+20s=>t+35)
            // -> +34s 不触发 -> +35s 失败 4(+30s=>t+65) -> +64s 不触发 -> +65s 失败 5(+30s上限=>t+95)
            var ladderSteps = new (int EarlySec, int TriggerSec, int ExpectedFailures, int ExpectedNextSec, string ExpectedHint)[]
            {
                (4, 5, 2, 15, "10 秒后自动重试"),
                (14, 15, 3, 35, "20 秒后自动重试"),
                (34, 35, 4, 65, "30 秒后自动重试"),
                (64, 65, 5, 95, "30 秒后自动重试")
            };

            foreach (var step in ladderSteps)
            {
                var attemptsBeforeEarly = files.WriteAttemptCount;
                clock.UtcNow = DuskDueUtc.AddSeconds(step.EarlySec);
                coordinator.Tick(clock.UtcNow);
                Settle(center);
                Check(
                    files.WriteAttemptCount == attemptsBeforeEarly &&
                    coordinator.GetFailureCount(key) == step.ExpectedFailures - 1,
                    $"#402 AC2：送达退避在 +{step.EarlySec}s 提前触发重试：writes={files.WriteAttemptCount} vs {attemptsBeforeEarly}",
                    failures);

                clock.UtcNow = DuskDueUtc.AddSeconds(step.TriggerSec);
                coordinator.Tick(clock.UtcNow);
                Settle(center);
                Check(
                    files.WriteAttemptCount == attemptsBeforeEarly + 1 &&
                    coordinator.GetFailureCount(key) == step.ExpectedFailures &&
                    coordinator.GetNextRetryUtc(key) == DuskDueUtc.AddSeconds(step.ExpectedNextSec) &&
                    retryHint.Text == step.ExpectedHint,
                    $"#402 AC2：送达退避在 +{step.TriggerSec}s 调度不符：count={coordinator.GetFailureCount(key)}, " +
                    $"next={coordinator.GetNextRetryUtc(key):O}, expected={DuskDueUtc.AddSeconds(step.ExpectedNextSec):O}, hint={retryHint.Text}",
                    failures);
            }

            // +95s 恢复写盘，单次送达成功。
            files.FailWrites = false;
            files.ResetCounts();
            clock.UtcNow = DuskDueUtc.AddSeconds(95);
            coordinator.Tick(clock.UtcNow);
            Settle(center);
            Check(
                files.CommitCount == 1 &&
                coordinator.ActiveOccurrenceConfirmed &&
                !center.IsFailureVisible(key) &&
                center.IsAcknowledgeEnabled(key),
                $"#402 AC2：+95s 退避恢复后送达未单次成功：commits={files.CommitCount}, confirmed={coordinator.ActiveOccurrenceConfirmed}",
                failures);

            // 同样验证「知道了」处置写入失败遵循 5 -> 10 -> 20 -> 30 -> 30s 上限！
            var ackBaseUtc = clock.UtcNow;
            files.FailWrites = true;
            files.ResetCounts();
            Check(center.RequestAcknowledgement(key), "#402 AC2：无法触发知道了写盘失败。", failures);
            Settle(center);
            var ackRetryHint = FindByAutomationId<TextBlock>(row, "ReminderEntryRetryScheduleHint");
            Check(
                coordinator.GetFailureCount(key) == 1 &&
                coordinator.GetNextRetryUtc(key) == ackBaseUtc.AddSeconds(5) &&
                ackRetryHint.Text == "5 秒后自动重试",
                $"#402 AC2：知道了第 1 次失败退避不符：next={coordinator.GetNextRetryUtc(key):O}",
                failures);

            foreach (var step in ladderSteps)
            {
                var attemptsBeforeEarly = files.WriteAttemptCount;
                clock.UtcNow = ackBaseUtc.AddSeconds(step.EarlySec);
                coordinator.Tick(clock.UtcNow);
                Settle(center);
                Check(
                    files.WriteAttemptCount == attemptsBeforeEarly,
                    $"#402 AC2：知道了退避在 +{step.EarlySec}s 提前触发。",
                    failures);

                clock.UtcNow = ackBaseUtc.AddSeconds(step.TriggerSec);
                coordinator.Tick(clock.UtcNow);
                Settle(center);
                Check(
                    coordinator.GetFailureCount(key) == step.ExpectedFailures &&
                    coordinator.GetNextRetryUtc(key) == ackBaseUtc.AddSeconds(step.ExpectedNextSec) &&
                    ackRetryHint.Text == step.ExpectedHint,
                    $"#402 AC2：知道了退避 +{step.TriggerSec}s 调度不符：next={coordinator.GetNextRetryUtc(key):O}, hint={ackRetryHint.Text}",
                    failures);
            }

            // 手动重复激活（IsRepeat 长按 + 快速双发点击「立即重试」）-> 严格单次写盘、单次移除！
            var retryBtn = FindByAutomationId<Button>(row, "ReminderEntryRetryButton");
            ActivateForKeyboard(center);
            Keyboard.Focus(retryBtn);
            Settle(center);

            files.FailWrites = false;
            files.ResetCounts();
            var stateCommits = 0;
            EventHandler countStateCommits = (_, _) => stateCommits++;
            workspace.StateChanged += countStateCommits;
            try
            {
                // 长按 IsRepeat=true 必须拦截（0 提交）。
                var repeatEnter = RaisePreviewKeyWithRepeat(retryBtn, Key.Enter, isRepeat: true);
                var repeatSpace = RaisePreviewKeyWithRepeat(retryBtn, Key.Space, isRepeat: true);
                Settle(center);
                Check(
                    repeatEnter && repeatSpace && files.CommitCount == 0 && stateCommits == 0 && coordinator.ActiveEntryCount == 1,
                    $"#402 AC2：立即重试按钮长按 IsRepeat 未拦截：enter={repeatEnter}, space={repeatSpace}, commits={files.CommitCount}",
                    failures);

                // 连续双发立即重试 -> 仅 1 次提交、1 次移除、空中心安全关闭。
                var firstClick = WindowValidationInput.InvokeButton(retryBtn);
                var secondClick = WindowValidationInput.InvokeButton(retryBtn);
                Settle(center);
                Check(
                    firstClick && secondClick &&
                    files.CommitCount == 1 &&
                    stateCommits == 1 &&
                    coordinator.ActiveEntryCount == 0 &&
                    coordinator.ActiveSurfaceCount == 0 &&
                    !workspace.Snapshot.Settings.Notes.Single().IsCompleted,
                    $"#402 AC2：立即重试快速双发产生重复提交或未移除：commits={files.CommitCount}, stateCommits={stateCommits}, entries={coordinator.ActiveEntryCount}",
                    failures);
            }
            finally
            {
                workspace.StateChanged -= countStateCommits;
            }

            // 基础 30 分钟重复规则在送达与处置重试解决后仍按原周期正常生效！
            clock.UtcNow = DuskDueUtc.AddMinutes(29);
            coordinator.Tick(clock.UtcNow);
            Check(
                coordinator.ActiveEntryCount == 0 && coordinator.ActiveSurfaceCount == 0,
                "#402 AC2：下一基础周期前 1 分钟提前触发了提醒。",
                failures);

            var nextBaseCycleUtc = DuskDueUtc.AddMinutes(30);
            var nextKey = new ActiveReminderOccurrenceKey(repeatingRule.Id, nextBaseCycleUtc);
            clock.UtcNow = nextBaseCycleUtc;
            coordinator.Tick(clock.UtcNow);
            var reopenedCenter = coordinator.ActiveSurface as ReminderCenterWindow;
            Check(reopenedCenter is not null, "#402 AC2：送达/处置失败重试后基础 30 分钟重复规则未按原周期再次触发。", failures);
            if (reopenedCenter is not null)
            {
                Settle(reopenedCenter);
                WindowValidationInput.WaitUntil(
                    reopenedCenter.Dispatcher,
                    () => reopenedCenter.EntryCount == 1 && reopenedCenter.IsAcknowledgeEnabled(nextKey),
                    2000);
                Check(
                    reopenedCenter.OrderedKeys.SequenceEqual([nextKey]) &&
                    reopenedCenter.IsAcknowledgeEnabled(nextKey),
                    "#402 AC2：基础重复规则下一周期未能正常送达并启用处置。",
                    failures);
            }
        }
        finally
        {
            coordinator?.Dispose();
            WindowValidationInput.Pump(System.Windows.Threading.Dispatcher.CurrentDispatcher);
            DeleteSettingsFiles(settingsPath);
            Check(
                CountPaletteChangedSubscribers() == baselineSubscribers,
                "#402 AC2：退避与重复规则场景关闭后泄漏 PaletteChanged 订阅。",
                failures);
        }

        // 2. 独立同步重入与长按 IsRepeat 守卫（知道了 / 完成便签 / 全部知道了 / 立即重试）。
        VerifySyncReentrancyAndRepeatKeyGuards(theme, failures);
    }

    private static void VerifySyncReentrancyAndRepeatKeyGuards(
        ApplicationTheme theme,
        ICollection<string> failures)
    {
        var key = new ActiveReminderOccurrenceKey("prd402-reentrant-rule", DuskDueUtc);
        var window = new ReminderCenterWindow(assetRoot: AppContext.BaseDirectory);
        PrepareOffscreen(window);
        try
        {
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();

            window.AddEntry(new ReminderCenterItem(
                key,
                new NoteRecord("prd402-reentrant-note", "重入与连按守卫探针", "2026-07-17", false, [], NoReminder.Instance),
                0,
                0));
            window.Show();
            window.SetDeliveryReady(key);
            Settle(window);

            var row = FindRow(window, key);
            var ackBtn = FindEntryButton(row, "知道了：");
            var completeBtn = FindEntryButton(row, "完成便签：");
            var ackAllBtn = FindByAutomationId<Button>(window, "ReminderCenterAcknowledgeAll");

            // A. 长按 IsRepeat=true 对知道了 / 完成便签 / 全部知道了全部阻断。
            var ackCalls = 0;
            var completeCalls = 0;
            var ackAllCalls = 0;
            var retryCalls = 0;

            window.AcknowledgeRequested += (_, _) =>
            {
                ackCalls++;
                if (ackCalls == 1)
                {
                    window.RequestAcknowledgement(key);
                }
            };
            window.CompleteRequested += (_, _) =>
            {
                completeCalls++;
                if (completeCalls == 1)
                {
                    window.RequestComplete(key);
                }
            };
            window.AcknowledgeAllRequested += (_, _) =>
            {
                ackAllCalls++;
                if (ackAllCalls == 1)
                {
                    window.RequestAcknowledgeAll();
                }
            };
            window.RetryRequested += (_, _) =>
            {
                retryCalls++;
                if (retryCalls == 1)
                {
                    window.RequestRetry(key);
                }
            };

            foreach (var (name, btn) in new (string, Button)[]
                     {
                         ("知道了", ackBtn),
                         ("完成便签", completeBtn),
                         ("全部知道了", ackAllBtn)
                     })
            {
                var rEnter = RaisePreviewKeyWithRepeat(btn, Key.Enter, isRepeat: true);
                var rSpace = RaisePreviewKeyWithRepeat(btn, Key.Space, isRepeat: true);
                Check(
                    rEnter && rSpace,
                    $"#402 AC2：{name} 按钮未拦截 IsRepeat 键盘连发（enter={rEnter}, space={rSpace}）。",
                    failures);
            }

            // B. 同步重入必须只触发一次事件。
            Check(
                window.RequestAcknowledgement(key) && ackCalls == 1,
                $"#402 AC2：知道了同步重入未被阻断：calls={ackCalls}",
                failures);
            Check(
                window.RequestComplete(key) && completeCalls == 1,
                $"#402 AC2：完成便签同步重入未被阻断：calls={completeCalls}",
                failures);
            Check(
                window.RequestAcknowledgeAll() && ackAllCalls == 1,
                $"#402 AC2：全部知道了同步重入未被阻断：calls={ackAllCalls}",
                failures);

            window.ShowDeliveryFailure(key, TimeSpan.FromSeconds(5));
            Settle(window);
            Check(
                window.RequestRetry(key) && retryCalls == 1,
                $"#402 AC2：立即重试同步重入未被阻断：calls={retryCalls}",
                failures);
        }
        finally
        {
            window.ForceClose();
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    // AC3：「全部知道了」单次事务与原批次边界：
    // 1. 失败期间（a）追加新到达的双来源提醒，且（b）原批次旧来源分别被删除与完成失效；
    // 2. 恢复后手动点击「立即重试」与自动 5 秒退避重试两条路径均以单次原子事务只处理原批次仍有效条目，
    //    新到达绝不误消、失效旧项绝不复活，且重开 DesktopWorkspace 核对最终状态与计数完全一致。
    private static void VerifyAcknowledgeAllOriginalBatchAtomicRetryAndReload(
        ApplicationTheme theme,
        string captureDir,
        ICollection<string> failures)
    {
        VerifyBatchRetryBoundary(theme, captureDir, useManualRetryClick: true, failures);
        VerifyBatchRetryBoundary(theme, captureDir, useManualRetryClick: false, failures);
    }

    private static void VerifyBatchRetryBoundary(
        ApplicationTheme theme,
        string captureDir,
        bool useManualRetryClick,
        ICollection<string> failures)
    {
        var modeLabel = useManualRetryClick ? "手动重试" : "自动退避";
        var baselineSubscribers = CountPaletteChangedSubscribers();
        var settingsPath = CreateTempSettingsPath(useManualRetryClick ? "ac3-batch-manual" : "ac3-batch-auto");
        var files = new RecordingFaultFileOperations(settingsPath);
        ReminderDeliveryCoordinator? coordinator = null;
        try
        {
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();

            var clock = new MutableClock(DuskDueUtc.AddMinutes(-5));
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock, fileOperations: files));

            // 原批次 4 条（覆盖双来源 + 重复规则 + 将失效的删除项与完成项）：
            var batchNoteRuleA = new FixedIntervalReminderRule("prd402-batch-a", DuskDueUtc, new ReminderInterval(60));
            var batchCountdownRuleB = new AbsoluteOnceReminderRule("prd402-batch-b", DuskDueUtc);
            var batchStaleDeletedRuleC = new AbsoluteOnceReminderRule("prd402-batch-c-del", DuskDueUtc);
            var batchStaleCompletedRuleD = new AbsoluteOnceReminderRule("prd402-batch-d-done", DuskDueUtc);

            // 失败期间新到达 2 条（双来源，t0 + 3s 与 t0 + 4s 到点，早于 5s 退避且具有确定先后顺序）：
            var newArrivalNoteUtc = DuskDueUtc.AddSeconds(3);
            var newArrivalCountdownUtc = DuskDueUtc.AddSeconds(4);
            var newArrivedNoteRuleE = new AbsoluteOnceReminderRule("prd402-new-e", newArrivalNoteUtc);
            var newArrivedCountdownRuleF = new AbsoluteOnceReminderRule("prd402-new-f", newArrivalCountdownUtc);

            RequireApply(workspace, new SaveNoteChange(
                null, Draft20NoteTitle, new DateTime(2026, 7, 17), false, [], [batchNoteRuleA]), "原批次便签A", failures);
            RequireApply(workspace, new SaveCountdownChange(
                null, Draft17CountdownTitle, DuskDueUtc.AddDays(5), [], [batchCountdownRuleB]), "原批次倒计时B", failures);
            RequireApply(workspace, new SaveNoteChange(
                null, "原批次失败期间将被删除的旧便签", new DateTime(2026, 7, 17), false, [], [batchStaleDeletedRuleC]), "原批次删除项C", failures);
            RequireApply(workspace, new SaveNoteChange(
                null, "原批次失败期间将被完成的旧便签", new DateTime(2026, 7, 17), false, [], [batchStaleCompletedRuleD]), "原批次完成项D", failures);
            RequireApply(workspace, new SaveNoteChange(
                null, "失败期间新到达便签提醒", new DateTime(2026, 7, 17), false, [], [newArrivedNoteRuleE]), "新到达便签E", failures);
            RequireApply(workspace, new SaveCountdownChange(
                null, "失败期间新到达倒计时提醒", DuskDueUtc.AddDays(7), [], [newArrivedCountdownRuleF]), "新到达倒计时F", failures);

            var deletedNoteId = workspace.Snapshot.Settings.Notes.Single(n => n.Text == "原批次失败期间将被删除的旧便签").Id;
            var completedNoteId = workspace.Snapshot.Settings.Notes.Single(n => n.Text == "原批次失败期间将被完成的旧便签").Id;

            var keyA = new ActiveReminderOccurrenceKey(batchNoteRuleA.Id, DuskDueUtc);
            var keyB = new ActiveReminderOccurrenceKey(batchCountdownRuleB.Id, DuskDueUtc);
            var keyC = new ActiveReminderOccurrenceKey(batchStaleDeletedRuleC.Id, DuskDueUtc);
            var keyD = new ActiveReminderOccurrenceKey(batchStaleCompletedRuleD.Id, DuskDueUtc);
            var keyE = new ActiveReminderOccurrenceKey(newArrivedNoteRuleE.Id, newArrivalNoteUtc);
            var keyF = new ActiveReminderOccurrenceKey(newArrivedCountdownRuleF.Id, newArrivalCountdownUtc);

            // 1. t0 到点：原批次 4 条进入提醒中心并确认送达。
            clock.UtcNow = DuskDueUtc;
            coordinator = CreateCoordinator(workspace);
            coordinator.Tick(clock.UtcNow);
            var center = coordinator.ActiveSurface as ReminderCenterWindow
                ?? throw new InvalidOperationException($"#402 AC3 [{modeLabel}]：提醒中心未打开。");
            Settle(center);
            WindowValidationInput.WaitUntil(
                center.Dispatcher,
                () => center.EntryCount == 4 &&
                      center.IsAcknowledgeEnabled(keyA) &&
                      center.IsAcknowledgeEnabled(keyB) &&
                      center.IsAcknowledgeEnabled(keyC) &&
                      center.IsAcknowledgeEnabled(keyD) &&
                      center.IsAcknowledgeAllEnabled,
                2500);
            Settle(center);

            // 2. 注入写盘失败并点击头部「全部知道了」-> 整批原子保留、无状态写入。
            var canonicalBeforeBatchFail = SettingsContract.SerializeCanonical(workspace.Snapshot.Settings);
            var diskBeforeBatchFail = File.ReadAllText(settingsPath);
            files.FailWrites = true;
            files.ResetCounts();

            var ackAllBtn = FindByAutomationId<Button>(center, "ReminderCenterAcknowledgeAll");
            Check(WindowValidationInput.InvokeButton(ackAllBtn), $"#402 AC3 [{modeLabel}]：无法点击全部知道了。", failures);
            Settle(center);

            var countBadge = FindByAutomationId<Border>(center, "ReminderCenterCountBadge");
            var countLabel = (TextBlock)countBadge.Child;
            Check(
                files.WriteAttemptCount == 1 &&
                files.CommitCount == 0 &&
                coordinator.ActiveEntryCount == 4 &&
                center.EntryCount == 4 &&
                countLabel.Text == "4 条" &&
                !center.IsAcknowledgeAllEnabled &&
                new[] { keyA, keyB, keyC, keyD }.All(k =>
                    center.IsFailureVisible(k) &&
                    !center.IsAcknowledgeEnabled(k) &&
                    center.IsRetryEnabled(k) &&
                    center.IsOpenSourceEnabled(k)) &&
                SettingsContract.SerializeCanonical(workspace.Snapshot.Settings) == canonicalBeforeBatchFail &&
                File.ReadAllText(settingsPath) == diskBeforeBatchFail,
                $"#402 AC3 [{modeLabel}]：全部知道了失败后未整批原子保留原条目与领域状态。",
                failures);

            // 3. 在 5 秒退避前恢复写盘：（a）使原批次中 C 删除失效、D 完成失效；（b）t0 + 4s 新提醒 E、F 到点并追加。
            files.FailWrites = false;
            clock.UtcNow = DuskDueUtc.AddSeconds(2);
            RequireApply(workspace, new DeleteNoteChange(deletedNoteId), "删除原批次旧项C", failures);
            RequireApply(workspace, new SetNoteCompletionChange(completedNoteId, true), "完成原批次旧项D", failures);
            Settle(center);

            clock.UtcNow = newArrivalCountdownUtc;
            coordinator.Tick(clock.UtcNow);
            Settle(center);
            WindowValidationInput.WaitUntil(
                center.Dispatcher,
                () => center.EntryCount == 4 &&
                      center.IsAcknowledgeEnabled(keyE) &&
                      center.IsAcknowledgeEnabled(keyF),
                2500);
            Settle(center);

            Check(
                coordinator.ActiveEntryCount == 4 &&
                center.OrderedKeys.SequenceEqual([keyA, keyB, keyE, keyF]) &&
                countLabel.Text == "4 条" &&
                center.Title == "提醒中心（4 条）" &&
                center.IsFailureVisible(keyA) &&
                center.IsFailureVisible(keyB) &&
                !center.IsFailureVisible(keyE) &&
                !center.IsFailureVisible(keyF) &&
                center.IsAcknowledgeEnabled(keyE) &&
                center.IsAcknowledgeEnabled(keyF),
                $"#402 AC3 [{modeLabel}]：失败期间失效旧来源与追加新提醒后的并存态不符：keys={string.Join(",", center.OrderedKeys.Select(k => k.RuleId))}",
                failures);

            if (useManualRetryClick)
            {
                CaptureAt144Dpi(center, captureDir, "460-batch-failure-with-new-arrival", failures);
                var scroller = VisualDescendants<ScrollViewer>(center).Single(s => s.Content is StackPanel);
                var rowB = FindRow(center, keyB);
                var offsetToRowB = rowB.TranslatePoint(new Point(0, 0), (StackPanel)scroller.Content).Y;
                scroller.ScrollToVerticalOffset(Math.Max(0, offsetToRowB));
                Settle(center);
                CaptureAt144Dpi(center, captureDir, "460-batch-failure-and-new-coexist", failures);
                scroller.ScrollToTop();
                Settle(center);
            }

            // 4. 触发重试（手动点击「立即重试」或可控时钟走到 +5s 自动退避）-> 必须仅 1 次原子事务提交，只处理原批次仍有效项 A、B！
            files.ResetCounts();
            var retryStateCommits = 0;
            EventHandler countRetryCommits = (_, _) => retryStateCommits++;
            workspace.StateChanged += countRetryCommits;
            try
            {
                if (useManualRetryClick)
                {
                    var rowA = FindRow(center, keyA);
                    var retryBtnA = FindByAutomationId<Button>(rowA, "ReminderEntryRetryButton");
                    Check(WindowValidationInput.InvokeButton(retryBtnA), "#402 AC3 [手动重试]：无法点击原批次条目的立即重试。", failures);
                }
                else
                {
                    clock.UtcNow = DuskDueUtc.AddSeconds(5);
                    coordinator.Tick(clock.UtcNow);
                }
                Settle(center);
            }
            finally
            {
                workspace.StateChanged -= countRetryCommits;
            }

            var expectedKeyA = ReminderOccurrenceKey.Create(batchNoteRuleA, DuskDueUtc).ToString();
            var expectedKeyB = ReminderOccurrenceKey.Create(batchCountdownRuleB, DuskDueUtc).ToString();
            var expectedKeyE = ReminderOccurrenceKey.Create(newArrivedNoteRuleE, newArrivalNoteUtc).ToString();
            var expectedKeyF = ReminderOccurrenceKey.Create(newArrivedCountdownRuleF, newArrivalCountdownUtc).ToString();

            var memSettings = workspace.Snapshot.Settings;
            Check(
                files.CommitCount == 1 &&
                retryStateCommits == 1 &&
                coordinator.ActiveEntryCount == 2 &&
                center.IsVisible &&
                center.EntryCount == 2 &&
                center.OrderedKeys.SequenceEqual([keyE, keyF]) &&
                countLabel.Text == "2 条" &&
                center.Title == "提醒中心（2 条）" &&
                center.IsAcknowledgeEnabled(keyE) &&
                center.IsAcknowledgeEnabled(keyF) &&
                !center.IsFailureVisible(keyE) &&
                !center.IsFailureVisible(keyF) &&
                memSettings.ReminderStates[batchNoteRuleA.Id].LastDispositionOccurrenceKey == expectedKeyA &&
                memSettings.ReminderStates[batchCountdownRuleB.Id].LastDispositionOccurrenceKey == expectedKeyB &&
                !memSettings.Notes.Any(n => n.Id == deletedNoteId) &&
                !memSettings.ReminderStates.ContainsKey(batchStaleDeletedRuleC.Id) &&
                memSettings.Notes.Single(n => n.Id == completedNoteId).IsCompleted &&
                memSettings.ReminderStates[newArrivedNoteRuleE.Id].LastDeliveredOccurrenceKey == expectedKeyE &&
                memSettings.ReminderStates[newArrivedNoteRuleE.Id].LastDispositionOccurrenceKey is null &&
                memSettings.ReminderStates[newArrivedCountdownRuleF.Id].LastDeliveredOccurrenceKey == expectedKeyF &&
                memSettings.ReminderStates[newArrivedCountdownRuleF.Id].LastDispositionOccurrenceKey is null,
                $"#402 AC3 [{modeLabel}]：原批次重试后事务次数、残留条目、新提醒保留或旧项防复活不符：" +
                $"commits={files.CommitCount}, stateCommits={retryStateCommits}, entries={coordinator.ActiveEntryCount}, " +
                $"keys={string.Join(",", center.OrderedKeys.Select(k => k.RuleId))}, count={countLabel.Text}",
                failures);

            if (useManualRetryClick)
            {
                CaptureAt144Dpi(center, captureDir, "460-batch-retry-only-new-retained", failures);
            }

            // 5. 独立重开 DesktopWorkspace 从磁盘完整核对持久化状态、计数与待处理发生项！
            var reloaded = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            var diskSettings = reloaded.Snapshot.Settings;
            var reloadedDue = reloaded.GetDueReminderOccurrences(clock.UtcNow);
            var reloadedDueRuleIds = reloadedDue.Select(o => o.Rule.Id).OrderBy(id => id, StringComparer.Ordinal).ToArray();
            var expectedDueRuleIds = new[] { newArrivedCountdownRuleF.Id, newArrivedNoteRuleE.Id }
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToArray();

            Check(
                diskSettings.ReminderStates[batchNoteRuleA.Id].LastDispositionOccurrenceKey == expectedKeyA &&
                diskSettings.ReminderStates[batchCountdownRuleB.Id].LastDispositionOccurrenceKey == expectedKeyB &&
                !diskSettings.Notes.Any(n => n.Id == deletedNoteId) &&
                !diskSettings.ReminderStates.ContainsKey(batchStaleDeletedRuleC.Id) &&
                diskSettings.Notes.Single(n => n.Id == completedNoteId).IsCompleted &&
                diskSettings.ReminderStates[newArrivedNoteRuleE.Id].LastDeliveredOccurrenceKey == expectedKeyE &&
                diskSettings.ReminderStates[newArrivedNoteRuleE.Id].LastDispositionOccurrenceKey is null &&
                diskSettings.ReminderStates[newArrivedCountdownRuleF.Id].LastDeliveredOccurrenceKey == expectedKeyF &&
                diskSettings.ReminderStates[newArrivedCountdownRuleF.Id].LastDispositionOccurrenceKey is null &&
                reloadedDue.Count == 2 &&
                reloadedDueRuleIds.SequenceEqual(expectedDueRuleIds),
                $"#402 AC3 [{modeLabel}]：重开 DesktopWorkspace 后磁盘持久化状态或待提醒计数不一致：dueCount={reloadedDue.Count}, dueIds={string.Join(",", reloadedDueRuleIds)}",
                failures);

            // 6. 顺带验证原批次重复规则 A 在 60 分钟后仍正常触发新周期！
            var nextCycleUtcA = DuskDueUtc.AddMinutes(60);
            var nextKeyA = new ActiveReminderOccurrenceKey(batchNoteRuleA.Id, nextCycleUtcA);
            clock.UtcNow = nextCycleUtcA;
            coordinator.Tick(clock.UtcNow);
            Settle(center);
            WindowValidationInput.WaitUntil(
                center.Dispatcher,
                () => center.EntryCount == 3 && center.IsAcknowledgeEnabled(nextKeyA),
                2000);
            Check(
                center.EntryCount == 3 &&
                center.OrderedKeys.Contains(nextKeyA) &&
                center.IsAcknowledgeEnabled(nextKeyA),
                $"#402 AC3 [{modeLabel}]：原批次重复规则 A 在批量重试后下一周期未继续生效。",
                failures);
        }
        finally
        {
            coordinator?.Dispose();
            WindowValidationInput.Pump(System.Windows.Threading.Dispatcher.CurrentDispatcher);
            DeleteSettingsFiles(settingsPath);
            Check(
                CountPaletteChangedSubscribers() == baselineSubscribers,
                $"#402 AC3 [{modeLabel}]：原批次重试场景关闭后泄漏 PaletteChanged 订阅。",
                failures);
        }
    }

    private static ReminderDeliveryCoordinator CreateCoordinator(
        DesktopWorkspace workspace,
        Action<ReminderSourceKind, string>? openSource = null) =>
        new(
            workspace,
            () => new ReminderCenterWindow(assetRoot: AppContext.BaseDirectory)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = 40,
                Top = 40,
                Opacity = 0.01,
                Topmost = false
            },
            openSource: openSource);

    private static bool RaisePreviewKeyWithRepeat(UIElement target, Key key, bool isRepeat)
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

        target.RaiseEvent(args);
        return args.Handled;
    }

    private static string CaptureAt144Dpi(
        Window window,
        string directory,
        string name,
        ICollection<string> failures)
    {
        if (!MinminCountdown.ValidationReport.ShouldCaptureAuxiliaryEvidence()) return string.Empty;
        const double dpi = 144.0;
        const double scale = dpi / 96.0;
        var root = (FrameworkElement)window.Content;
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

        Check(File.Exists(fullPath) && new FileInfo(fullPath).Length > 0, $"#402 144 DPI 实拍写入失败：{fullPath}", failures);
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
            $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfff}-reminder-retry-402");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static Border FindRow(DependencyObject root, ActiveReminderOccurrenceKey key) =>
        VisualDescendants<Border>(root)
            .Single(candidate => candidate.Tag is ActiveReminderOccurrenceKey k && k == key);

    private static Button FindEntryButton(DependencyObject row, string accessibleNamePrefix) =>
        VisualDescendants<Button>(row)
            .Single(button => (AutomationProperties.GetName(button) ?? string.Empty).StartsWith(accessibleNamePrefix, StringComparison.Ordinal));

    private static T FindByAutomationId<T>(DependencyObject root, string id) where T : DependencyObject =>
        VisualDescendants<T>(root)
            .Single(candidate => string.Equals(AutomationProperties.GetAutomationId(candidate), id, StringComparison.Ordinal));

    private static SolidColorBrush RequiredSolidBrush(FrameworkElement element, string resourceKey) =>
        element.TryFindResource(resourceKey) as SolidColorBrush
        ?? throw new InvalidOperationException($"未找到实心画刷资源：{resourceKey}");

    private static Rect BoundsIn(FrameworkElement element, UIElement ancestor) =>
        new(element.TranslatePoint(new Point(0, 0), ancestor), new Size(element.ActualWidth, element.ActualHeight));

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

        // ConfirmationDialog 首次打开时注册的进程级共享字典静态回调不计为窗口泄漏。
        return multicast.GetInvocationList().Count(handler =>
            !(handler.Method.DeclaringType == typeof(ConfirmationDialog) &&
              string.Equals(handler.Method.Name, "OnSharedPaletteChanged", StringComparison.Ordinal)));
    }

    private static void RequireApply(
        DesktopWorkspace workspace,
        DesktopWorkspaceChange change,
        string label,
        ICollection<string> failures)
    {
        var result = workspace.Apply(change);
        if (!result.Succeeded)
        {
            failures.Add($"#402 夹具 {label} 失败：{result.Error}");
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
    }

    private static string CreateTempSettingsPath(string tag) =>
        Path.Combine(
            Path.GetTempPath(),
            $"MinminCountdown-402-{tag}-{Guid.NewGuid():N}.settings.json");

    private static void Check(bool condition, string failure, ICollection<string> failures)
    {
        if (!condition)
        {
            failures.Add(failure);
        }
    }
}
