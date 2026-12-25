using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.IO.Path;
using System.Windows.Threading;
using MinminCountdown.Core;

namespace MinminCountdown.WindowVerification;

internal sealed partial class MainWindowValidationScenariosRunner
{
  // Expected layout values come from DESIGN.md, not from product-private constants.
  private const double CountdownRemainingColumnWidth = 228;
  private const double CountdownRemainingUnitFontSize = 13;
  private const double NoteCardBodyLineHeight = 23;
  private const double CalendarIndexNoteCardWidth = 319;
  private readonly MainWindow window;
  private readonly DesktopWorkspace? desktopWorkspace;
  private DesktopWorkspace Workspace => desktopWorkspace ?? throw new InvalidOperationException("此验证场景需要显式 DesktopWorkspace。");

  internal MainWindowValidationScenariosRunner(MainWindow window, DesktopWorkspace? desktopWorkspace = null)
  {
      this.window = window;
      this.desktopWorkspace = desktopWorkspace;
  }

  private void ShowWorkspace(WorkspaceKind workspace) => window.ShowWorkspace(workspace);
    internal NoteExerciseResult RunNoteAddFixture() => RunNoteAddExercise();

    internal ReminderModeClickResult RunNoteReminderModeFixture() => RunReminderModeClickExercises();

    internal UndatedNoteEditProbe RunUndatedNoteEditFixture() => ProbeUndatedNoteEditRetention();

    internal MainWindowValidationScenarios RunValidationScenarios(bool exerciseNoteAdd, ApplicationTheme theme)
    {
        var noteExercise = exerciseNoteAdd
            ? RunNoteAddExercise()
            : new NoteExerciseResult(false, false, false, false, false);
        var reminderModes = exerciseNoteAdd
            ? RunReminderModeClickExercises()
            : ReminderModeClickResult.NotRun;

        return new MainWindowValidationScenarios(
            noteExercise,
            reminderModes,
            ProbeWorkspaceDraftRetention(),
            ProbeNoteDateBehavior(),
            ProbeCrossDayReminderBehavior(),
            ProbeReminderSummaryAdvancesAfterFirstDue(),
            ProbeUiPolishScenarios(),
            ProbeSettingsDraftRetention(),
            ProbeUndatedNoteEditRetention(),
            ProbeCountdownReminderModeRadioMapping(),
            ProbeCountdownReadabilityScenarios(),
            ProbeCountdownEditingScenarios(),
            ProbeNoteValidationScenarios(),
            ProbeMainWindowInteractionStates(),
            ProbeStructureScenarios(),
            ProbeKeyboardImmediateMotionScenarios(theme));
    }

    // 静态结构事实：控件名、类型与已退役控件的缺席都在窗口内判定，报告只读结论。
    private MainStructureScenarios ProbeStructureScenarios() =>
        new(
            window.FindName("NoteGroupingSelector") is null,
            window.FindName("CountdownReminderNoRadio") is RadioButton &&
                window.FindName("CountdownReminderTimeRadio") is RadioButton &&
                window.FindName("CountdownReminderCustomRadio") is RadioButton,
            window.FindName("CountdownName") is TextBox,
            window.FindName("ManageNoteReminderRulesButton") is Button &&
                window.FindName("NoteReminderRulesSummary") is TextBlock,
            window.ManageNoteReminderRulesButton.Visibility == Visibility.Visible &&
                window.NoteReminderRulesSummary.Visibility == Visibility.Visible,
            window.FindName("NoteReminder") is null &&
                window.FindName("NoteReminderSchedule") is null &&
                window.FindName("FloatingReminderIntervalPanel") is null,
            window.FindName("CountdownTags") is TagSelector &&
                window.FindName("NoteTags") is TagSelector &&
                window.FindName("FilterTagOptions") is WrapPanel,
            window.FindName("CountdownWorkspace") is Canvas &&
                window.FindName("DisplayPrecision") is ComboBox,
            window.FindName("CountdownTab") is ToggleButton,
            window.FindName("NotesTab") is ToggleButton,
            window.FindName("AnyTagMode") is ToggleButton &&
                window.FindName("AllTagMode") is ToggleButton,
            window.FindName("NoteDateFilter") is DatePicker &&
                window.FindName("NoteUndatedFilter") is ToggleButton &&
                window.FindName("ClearNoteDateFilter") is Button,
            window.FindName("NoteText") is TextBox &&
                window.FindName("SaveNoteButton") is Button,
            window.FindName("NoteDate") is DatePicker,
            window.FindName("DisplayPrecision") is ComboBox &&
                window.FindName("MonthlySalary") is TextBox &&
                window.FindName("WorkStart") is TextBox &&
                window.FindName("WorkEnd") is TextBox &&
                window.FindName("SavePreferencesButton") is Button,
            window.FindName("CountdownWorkspace") is Canvas);

    // #185/#186/#188：便签字段错误和倒计时提醒日期前置条件必须回到来源控件，
    // 并复用同一字段错误/礼貌直播语义；无效提交不应清掉草稿或打开规则编辑器。
    internal NoteValidationScenarios ProbeNoteValidationScenarios()
    {
        var originalWorkspace = window.CurrentWorkspace;
        var originalText = window.NoteText.Text;
        var originalDate = window.NoteDate.SelectedDate;
        var originalEditingId = window.CaptureInstanceActivationState().EditingNoteId;
        var originalTagIds = window.NoteTags.SelectedTagIds.ToArray();
        var originalReminderRules = WindowScenarioAccess.ReadMainNoteReminderRules(window);
        var originalSaveContent = window.SaveNoteButton.Content;
        var originalCancelVisibility = window.CancelNoteEdit.Visibility;
        string? temporaryNoteId = null;
        try
        {
            ShowWorkspace(WorkspaceKind.Notes);
            window.Activate();
            WindowValidationInput.Pump(window.Dispatcher);
            window.ResetNoteEditor();
            window.NoteDate.SelectedDate = null;
            window.NoteText.Text = string.Empty;
            window.SaveNoteButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var bothFields =
                window.NoteTextError.Visibility == Visibility.Visible &&
                window.NoteDateError.Visibility == Visibility.Visible &&
                EditingValidationErrorIsAccessible(window.NoteTextError, window.NoteText) &&
                EditingValidationErrorIsAccessible(window.NoteDateError, window.NoteDate);
            var firstInvalidFieldFocus = window.NoteText.IsKeyboardFocusWithin;

            window.NoteText.Text = "便签字段探针";
            WindowValidationInput.Pump(window.Dispatcher);
            var dateError =
                window.NoteTextError.Visibility == Visibility.Collapsed &&
                window.NoteDateError.Visibility == Visibility.Visible;
            window.NoteDate.SelectedDate = Workspace.Snapshot.BeijingNow.Date;
            WindowValidationInput.Pump(window.Dispatcher);
            var correctionClears =
                dateError &&
                window.NoteTextError.Visibility == Visibility.Collapsed &&
                window.NoteDateError.Visibility == Visibility.Collapsed &&
                string.IsNullOrEmpty(window.NoteMessage.Text);

            // The runner cleanup adapter must restore the same collapsed state and
            // geometry as the product correction path, not merely erase its text.
            var cleanEditorHeight = window.NoteEditorSurface.ActualHeight;
            var cleanDateTop = window.NoteDate.TranslatePoint(new Point(0, 0), window).Y;
            var cleanSaveTop = window.SaveNoteButton.TranslatePoint(new Point(0, 0), window).Y;
            window.NoteText.Text = string.Empty;
            window.NoteDate.SelectedDate = null;
            window.SaveNoteButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            window.ResetNoteEditor();
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var adapterRowsCollapsed =
                window.NoteTextError.Visibility == Visibility.Collapsed &&
                window.NoteDateError.Visibility == Visibility.Collapsed;
            var adapterHelpCleared =
                string.IsNullOrEmpty(AutomationProperties.GetHelpText(window.NoteTextError)) &&
                string.IsNullOrEmpty(AutomationProperties.GetHelpText(window.NoteDateError)) &&
                string.IsNullOrEmpty(AutomationProperties.GetHelpText(window.NoteText)) &&
                string.IsNullOrEmpty(AutomationProperties.GetHelpText(window.NoteDate));
            var adapterHeightDelta = Math.Abs(window.NoteEditorSurface.ActualHeight - cleanEditorHeight);
            var adapterDateDelta = Math.Abs(window.NoteDate.TranslatePoint(new Point(0, 0), window).Y - cleanDateTop);
            var adapterSaveDelta = Math.Abs(window.SaveNoteButton.TranslatePoint(new Point(0, 0), window).Y - cleanSaveTop);
            correctionClears &=
                adapterRowsCollapsed && adapterHelpCleared &&
                adapterHeightDelta <= 0.01 && adapterDateDelta <= 0.01 && adapterSaveDelta <= 0.01;

            window.NoteText.Text = "便签日期探针";
            window.NoteDate.SelectedDate = Workspace.Snapshot.BeijingNow.Date;
            var reminderDue = Workspace.Snapshot.BeijingNow.AddDays(1).ToUniversalTime();
            WindowScenarioAccess.SetMainNoteReminderRules(window, new ReminderRule[]
            {
                new AbsoluteOnceReminderRule(Guid.NewGuid().ToString("N"), reminderDue)
            });
            window.SaveNoteButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            var saved = Workspace.Snapshot.Settings.Notes.LastOrDefault(
                note => note.Text == "便签日期探针");
            temporaryNoteId = saved?.Id;
            var datedEditRejectsClear = false;
            if (saved is not null)
            {
                window.LoadNoteIntoEditor(saved);
                var rulesBeforeReject = WindowScenarioAccess.ReminderRuleCount(window.NoteReminderRulesSummary);
                window.NoteDate.SelectedDate = null;
                window.SaveNoteButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                WindowValidationInput.Pump(window.Dispatcher);
                datedEditRejectsClear =
                    window.NoteDateError.Visibility == Visibility.Visible &&
                    window.NoteDate.IsKeyboardFocusWithin &&
                    window.NoteText.Text == "便签日期探针" &&
                    WindowScenarioAccess.ReminderRuleCount(window.NoteReminderRulesSummary) == rulesBeforeReject;
            }

            ShowWorkspace(WorkspaceKind.Countdowns);
            window.Activate();
            WindowValidationInput.Pump(window.Dispatcher);
            window.ResetCountdownEditor();
            window.CountdownName.Text = "提醒日期草稿";
            window.CountdownDate.SelectedDate = null;
            var editorsBeforeMissingDate = Application.Current.Windows
                .OfType<ReminderRulesEditorWindow>()
                .Count();
            window.CountdownReminderTimeRadio.IsChecked = true;
            window.ApplyCountdownReminderModeForValidation(CountdownReminderMode.AtDeadline);
            WindowValidationInput.Pump(window.Dispatcher);
            var timeFocusesDate = window.CountdownDate.IsKeyboardFocusWithin;
            window.CountdownReminderCustomRadio.IsChecked = true;
            window.ApplyCountdownReminderModeForValidation(CountdownReminderMode.Custom);
            WindowValidationInput.Pump(window.Dispatcher);
            var customFocusesDate =
                window.CountdownDate.IsKeyboardFocusWithin &&
                window.CountdownName.Text == "提醒日期草稿" &&
                window.CountdownReminderNoRadio.IsChecked == true &&
                WindowScenarioAccess.ReminderRuleCount(window.CountdownReminderRulesSummary) == 0 &&
                Application.Current.Windows.OfType<ReminderRulesEditorWindow>().Count() ==
                    editorsBeforeMissingDate;

            return new NoteValidationScenarios(
                bothFields,
                firstInvalidFieldFocus,
                correctionClears,
                datedEditRejectsClear,
                timeFocusesDate && customFocusesDate);
        }
        finally
        {
            if (temporaryNoteId is not null)
            {
                Workspace.Apply(new DeleteNoteChange(temporaryNoteId));
            }

            WindowScenarioAccess.RestoreMainNoteEditor(
                window, Workspace, originalEditingId, originalText, originalDate);
            window.NoteTags.SetSelection(originalTagIds);
            WindowScenarioAccess.SetMainNoteReminderRules(window, originalReminderRules);
            window.SaveNoteButton.Content = originalSaveContent;
            window.CancelNoteEdit.Visibility = originalCancelVisibility;
            UiAccessibility.Announce(window.NoteMessage, string.Empty);
            window.ResetCountdownEditor();
            ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    private bool ProbeCountdownReminderModeRadioMapping()
    {
        var createdCountdownIds = new List<string>();
        try
        {
            ShowWorkspace(WorkspaceKind.Countdowns);
            WindowValidationInput.Pump(window.Dispatcher);
            window.ResetCountdownEditor();
            WindowValidationInput.Pump(window.Dispatcher);

            var addModeDefaultsToNone =
                window.CountdownReminderNoRadio.IsChecked == true &&
                window.CountdownReminderTimeRadio.IsChecked != true &&
                window.CountdownReminderCustomRadio.IsChecked != true &&
                WindowScenarioAccess.ReminderRuleCount(window.CountdownReminderRulesSummary) == 0;

            window.CountdownReminderTimeRadio.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            var atDeadlineTarget = WindowScenarioAccess.GetCountdownTargetUtc(window);
            var timeModeCreatesAtDeadlineOnce =
                atDeadlineTarget is not null &&
                window.CountdownReminderTimeRadio.IsChecked == true &&
                window.CountdownReminderNoRadio.IsChecked != true &&
                MainWindow.DeriveCountdownReminderMode(WindowScenarioAccess.ReadMainCountdownReminderRules(window), atDeadlineTarget) ==
                    CountdownReminderMode.AtDeadline;

            var currentTargetTime = TimeInputBehavior.TryParseStrict(
                window.CountdownTime.Text,
                TimeInputFormat.HourMinuteSecond,
                out var parsedTargetTime)
                ? parsedTargetTime
                : TimeSpan.Zero;
            TimeInputBehavior.SetValue(
                window.CountdownTime,
                TimeInputBehavior.ComputeStepped(
                    currentTargetTime,
                    TimeInputSegment.Second,
                    7,
                    TimeInputFormat.HourMinuteSecond));
            WindowValidationInput.Pump(window.Dispatcher);
            var shiftedTarget = WindowScenarioAccess.GetCountdownTargetUtc(window);
            var targetShiftKeepsAtDeadlineOnce =
                shiftedTarget is not null &&
                atDeadlineTarget is not null &&
                shiftedTarget != atDeadlineTarget &&
                MainWindow.DeriveCountdownReminderMode(WindowScenarioAccess.ReadMainCountdownReminderRules(window), shiftedTarget) ==
                    CountdownReminderMode.AtDeadline;

            window.CountdownReminderNoRadio.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            var noneModeClearsRules =
                window.CountdownReminderNoRadio.IsChecked == true &&
                window.CountdownReminderTimeRadio.IsChecked != true &&
                WindowScenarioAccess.ReminderRuleCount(window.CountdownReminderRulesSummary) == 0;

            var noReminderName = UniqueProbeName("单选探针-不提醒");
            window.CountdownName.Text = noReminderName;
            window.SaveCountdownButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            TrackProbeCountdown(createdCountdownIds, noReminderName);
            var noReminderPersists = SnapshotCountdown(noReminderName)?.ReminderRules.Count == 0;

            window.ResetCountdownEditor();
            WindowValidationInput.Pump(window.Dispatcher);
            window.CountdownReminderTimeRadio.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            var savedAtDeadlineTarget = WindowScenarioAccess.GetCountdownTargetUtc(window);
            var atDeadlineName = UniqueProbeName("单选探针-到点");
            window.CountdownName.Text = atDeadlineName;
            window.SaveCountdownButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            TrackProbeCountdown(createdCountdownIds, atDeadlineName);
            var atDeadlineRecord = SnapshotCountdown(atDeadlineName);
            var atDeadlinePersists =
                savedAtDeadlineTarget is not null &&
                atDeadlineRecord?.ReminderRules is [AbsoluteOnceReminderRule persistedOnce] &&
                persistedOnce.ScheduledUtc == savedAtDeadlineTarget.Value;

            window.ResetCountdownEditor();
            WindowValidationInput.Pump(window.Dispatcher);
            var customEditorOpenedAndCancelled = false;
            var customEditorTimedOut = false;
            var customEditorTimeout = new DispatcherTimer(DispatcherPriority.ApplicationIdle, window.Dispatcher)
            {
                Interval = TimeSpan.FromSeconds(3)
            };
            customEditorTimeout.Tick += (_, _) =>
            {
                customEditorTimeout.Stop();
                customEditorTimedOut = true;
                foreach (var editor in window.OwnedWindows.OfType<ReminderRulesEditorWindow>().ToArray())
                {
                    editor.Close();
                }
            };
            window.Dispatcher.BeginInvoke(
                DispatcherPriority.ApplicationIdle,
                new Action(() =>
                {
                    var editors = Application.Current.Windows
                        .OfType<ReminderRulesEditorWindow>()
                        .Where(candidate => ReferenceEquals(candidate.Owner, window))
                        .ToArray();
                    customEditorOpenedAndCancelled = editors.Length == 1 && editors[0].IsVisible;
                    if (editors.Length == 1)
                    {
                        var cancel = VisualDescendants<Button>(editors[0])
                            .Single(button => string.Equals(
                                AutomationProperties.GetAutomationId(button),
                                "CancelReminderRulesButton",
                                StringComparison.Ordinal));
                        customEditorOpenedAndCancelled &= WindowValidationInput.InvokeButton(cancel);
                    }
                }));
            customEditorTimeout.Start();
            try
            {
                window.CountdownReminderCustomRadio.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }
            finally
            {
                customEditorTimeout.Stop();
            }
            WindowValidationInput.Pump(window.Dispatcher);
            var customCancelRestoresDerivedMode =
                customEditorOpenedAndCancelled &&
                !customEditorTimedOut &&
                window.CountdownReminderCustomRadio.IsChecked != true &&
                window.CountdownReminderNoRadio.IsChecked == true &&
                WindowScenarioAccess.ReminderRuleCount(window.CountdownReminderRulesSummary) == 0;

            var beijingNow = Workspace.Snapshot.BeijingNow;
            // 反显探针记录携带提醒规则，规则首鸣时间不允许落在当前北京时间之前；
            // 固定取明天 15:40，避免本日 15:10 之后运行验证时保存被拒。
            var editReflectionDate = beijingNow.Date.AddDays(1);
            var editTargetUtc = new DateTimeOffset(
                editReflectionDate.Year,
                editReflectionDate.Month,
                editReflectionDate.Day,
                15,
                40,
                0,
                beijingNow.Offset).ToUniversalTime();
            var noneRecordName = UniqueProbeName("反显探针-无规则");
            var atTimeRecordName = UniqueProbeName("反显探针-到点");
            var customRecordName = UniqueProbeName("反显探针-自定义");
            var noneRecordSaved = Workspace.Apply(new SaveCountdownChange(
                null,
                noneRecordName,
                editTargetUtc,
                Array.Empty<string>(),
                Array.Empty<ReminderRule>()));
            var atTimeRecordSaved = Workspace.Apply(new SaveCountdownChange(
                null,
                atTimeRecordName,
                editTargetUtc,
                Array.Empty<string>(),
                new ReminderRule[]
                {
                    new AbsoluteOnceReminderRule(Guid.NewGuid().ToString("N"), editTargetUtc)
                }));
            var customRecordSaved = Workspace.Apply(new SaveCountdownChange(
                null,
                customRecordName,
                editTargetUtc,
                Array.Empty<string>(),
                new ReminderRule[]
                {
                    new FixedIntervalReminderRule(
                        Guid.NewGuid().ToString("N"),
                        editTargetUtc.AddMinutes(-30),
                        new ReminderInterval(30))
                }));
            TrackProbeCountdown(createdCountdownIds, noneRecordName);
            TrackProbeCountdown(createdCountdownIds, atTimeRecordName);
            TrackProbeCountdown(createdCountdownIds, customRecordName);
            var editReflectionRecordsExist =
                noneRecordSaved.Succeeded &&
                atTimeRecordSaved.Succeeded &&
                customRecordSaved.Succeeded;

            var noneRecord = SnapshotCountdown(noneRecordName);
            var atTimeRecord = SnapshotCountdown(atTimeRecordName);
            var customRecord = SnapshotCountdown(customRecordName);
            if (noneRecord is null || atTimeRecord is null || customRecord is null)
            {
                return false;
            }

            window.BeginEditCountdown(noneRecord);
            WindowValidationInput.Pump(window.Dispatcher);
            var editNoRulesRestoresNone =
                window.CountdownReminderNoRadio.IsChecked == true &&
                window.CountdownReminderTimeRadio.IsChecked != true &&
                window.CountdownReminderCustomRadio.IsChecked != true &&
                WindowScenarioAccess.ReminderRuleCount(window.CountdownReminderRulesSummary) == 0;

            window.BeginEditCountdown(atTimeRecord);
            WindowValidationInput.Pump(window.Dispatcher);
            var editAtDeadlineOnceRestoresAtTime =
                window.CountdownReminderTimeRadio.IsChecked == true &&
                window.CountdownReminderNoRadio.IsChecked != true &&
                window.CountdownReminderCustomRadio.IsChecked != true &&
                MainWindow.DeriveCountdownReminderMode(WindowScenarioAccess.ReadMainCountdownReminderRules(window), WindowScenarioAccess.GetCountdownTargetUtc(window)) ==
                    CountdownReminderMode.AtDeadline;

            window.BeginEditCountdown(customRecord);
            WindowValidationInput.Pump(window.Dispatcher);
            var editOtherRulesRestoreCustom =
                window.CountdownReminderCustomRadio.IsChecked == true &&
                window.CountdownReminderNoRadio.IsChecked != true &&
                window.CountdownReminderTimeRadio.IsChecked != true;

            window.ResetCountdownEditor();
            WindowValidationInput.Pump(window.Dispatcher);

            var result = addModeDefaultsToNone &&
                timeModeCreatesAtDeadlineOnce &&
                targetShiftKeepsAtDeadlineOnce &&
                noneModeClearsRules &&
                noReminderPersists &&
                atDeadlinePersists &&
                customCancelRestoresDerivedMode &&
                editReflectionRecordsExist &&
                editNoRulesRestoresNone &&
                editAtDeadlineOnceRestoresAtTime &&
                editOtherRulesRestoreCustom;
            return result;
        }
        finally
        {
            foreach (var id in createdCountdownIds)
            {
                Workspace.Apply(new DeleteCountdownChange(id));
            }
        }
    }

    private static string UniqueProbeName(string prefix) =>
        $"{prefix}-{Guid.NewGuid():N}"[..30];

    private CountdownRecord? SnapshotCountdown(string name) =>
        Workspace.Snapshot.Settings.Countdowns.LastOrDefault(record =>
            string.Equals(record.Name, name, StringComparison.Ordinal));

    private void TrackProbeCountdown(ICollection<string> createdIds, string name)
    {
        var record = SnapshotCountdown(name);
        if (record is not null)
        {
            createdIds.Add(record.Id);
        }
    }

    private UndatedNoteEditProbe ProbeUndatedNoteEditRetention()
    {
        var originalWorkspace = window.CurrentWorkspace;
        var temporaryNoteIds = new List<string>();
        try
        {
            ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(window.Dispatcher);

            // 新建路径：空日期仍被拒绝且草稿保留
            window.ResetNoteEditor();
            WindowValidationInput.Pump(window.Dispatcher);
            window.NoteText.Text = "无日期新建拒绝探针";
            window.NoteDate.SelectedDate = null;
            var noteCountBeforeNewReject = Workspace.Snapshot.Settings.Notes.Count;
            window.SaveNoteButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            var newPathMessage = window.NoteMessage.Text;
            var newNoteRejectsEmptyDate =
                Workspace.Snapshot.Settings.Notes.Count == noteCountBeforeNewReject &&
                newPathMessage.Contains("请选择便签日期", StringComparison.Ordinal) &&
                string.Equals(window.NoteText.Text, "无日期新建拒绝探针", StringComparison.Ordinal);

            // 编辑既存无日期便签：日期留空可保存，保存后仍保持未设置日期
            var undatedText = $"无日期编辑探针-{Guid.NewGuid():N}"[..24];
            var addUndated = Workspace.Apply(new SaveNoteChange(
                null,
                undatedText,
                null,
                false,
                Array.Empty<string>(),
                Array.Empty<ReminderRule>()));
            var undatedNote = Workspace.Snapshot.Settings.Notes
                .FirstOrDefault(note => string.Equals(note.Text, undatedText, StringComparison.Ordinal));
            if (undatedNote is not null)
            {
                temporaryNoteIds.Add(undatedNote.Id);
            }

            var undatedEditSavesWithoutDate = false;
            if (addUndated.Succeeded && undatedNote is not null)
            {
                window.LoadNoteIntoEditor(undatedNote);
                WindowValidationInput.Pump(window.Dispatcher);
                window.NoteText.Text = $"{undatedText}-已编辑";
                window.SaveNoteButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                WindowValidationInput.Pump(window.Dispatcher);
                var savedUndated = Workspace.Snapshot.Settings.Notes
                    .FirstOrDefault(note => note.Id == undatedNote.Id);
                undatedEditSavesWithoutDate =
                    savedUndated is not null &&
                    savedUndated.Date is null &&
                    string.Equals(savedUndated.Text, $"{undatedText}-已编辑", StringComparison.Ordinal) &&
                    string.Equals(window.StatusText.Text, "便签已保存。", StringComparison.Ordinal);
            }

            // 编辑既有日期便签：清空日期被拒绝，草稿保留，文案与新建路径可区分
            var datedText = $"有日期编辑探针-{Guid.NewGuid():N}"[..24];
            var addDated = Workspace.Apply(new SaveNoteChange(
                null,
                datedText,
                Workspace.Snapshot.BeijingNow.Date,
                false,
                Array.Empty<string>(),
                Array.Empty<ReminderRule>()));
            var datedNote = Workspace.Snapshot.Settings.Notes
                .FirstOrDefault(note => string.Equals(note.Text, datedText, StringComparison.Ordinal));
            if (datedNote is not null)
            {
                temporaryNoteIds.Add(datedNote.Id);
            }

            var datedEditRejectsClearedDate = false;
            var editPathMessage = string.Empty;
            if (addDated.Succeeded && datedNote is not null)
            {
                window.LoadNoteIntoEditor(datedNote);
                WindowValidationInput.Pump(window.Dispatcher);
                window.NoteText.Text = $"{datedText}-已编辑";
                    window.NoteDate.SelectedDate = null;
                        window.SaveNoteButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                WindowValidationInput.Pump(window.Dispatcher);
                editPathMessage = window.NoteMessage.Text;
                var unchangedDated = Workspace.Snapshot.Settings.Notes
                    .FirstOrDefault(note => note.Id == datedNote.Id);
                datedEditRejectsClearedDate =
                    unchangedDated is not null &&
                    string.Equals(unchangedDated.Text, datedText, StringComparison.Ordinal) &&
                    string.Equals(unchangedDated.Date, datedNote.Date, StringComparison.Ordinal) &&
                    editPathMessage.Contains("不能清空日期", StringComparison.Ordinal) &&
                    string.Equals(window.NoteText.Text, $"{datedText}-已编辑", StringComparison.Ordinal) &&
                    string.Equals(window.CaptureInstanceActivationState().EditingNoteId, datedNote.Id, StringComparison.Ordinal);
            }

            var messagesDistinguished =
                !string.IsNullOrEmpty(newPathMessage) &&
                !string.IsNullOrEmpty(editPathMessage) &&
                !string.Equals(newPathMessage, editPathMessage, StringComparison.Ordinal);

            return new UndatedNoteEditProbe(
                newNoteRejectsEmptyDate,
                undatedEditSavesWithoutDate,
                datedEditRejectsClearedDate,
                messagesDistinguished);
        }
        finally
        {
            foreach (var temporaryNoteId in temporaryNoteIds.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                Workspace.Apply(new DeleteNoteChange(temporaryNoteId));
            }

            window.ResetNoteEditor();
            ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    private SettingsDraftRetentionProbe ProbeSettingsDraftRetention()
    {
        var originalWorkspace = window.CurrentWorkspace;
        var originalPreferences = Workspace.Snapshot.Settings.Preferences;
        var temporaryNoteIds = new List<string>();
        try
        {
            ShowWorkspace(WorkspaceKind.Countdowns);
            WindowValidationInput.Pump(window.Dispatcher);

            var draftPrecisionIndex = string.Equals(
                originalPreferences.DisplayPrecision,
                "Second",
                StringComparison.Ordinal)
                ? 2
                : 3;
            const string draftSalary = "98765";
            const string draftWorkStart = "07:30";
            const string draftWorkEnd = "19:45";
            window.DisplayPrecision.SelectedIndex = draftPrecisionIndex;
            window.MonthlySalary.Text = draftSalary;
            window.WorkStart.Text = draftWorkStart;
            window.WorkEnd.Text = draftWorkEnd;

            // 后台刷新来源一：筛选切换
            var filter = Workspace.Snapshot.Filter;
            Workspace.ApplyFilter(filter with { NoteSearch = "settings-draft-probe" });
            WindowValidationInput.Pump(window.Dispatcher);
            Workspace.ApplyFilter(filter);
            WindowValidationInput.Pump(window.Dispatcher);

            // 后台刷新来源二：快速新增便签写盘（与悬浮窗快速新增共用同一工作区变更）
            var probeNoteText = $"设置草稿探针便签-{Guid.NewGuid():N}"[..24];
            var addResult = Workspace.Apply(new SaveNoteChange(
                null,
                probeNoteText,
                Workspace.Snapshot.BeijingNow.Date,
                false,
                Array.Empty<string>(),
                Array.Empty<ReminderRule>()));
            WindowValidationInput.Pump(window.Dispatcher);
            var probeNote = Workspace.Snapshot.Settings.Notes.FirstOrDefault(note =>
                string.Equals(note.Text, probeNoteText, StringComparison.Ordinal));
            if (probeNote is not null)
            {
                temporaryNoteIds.Add(probeNote.Id);
            }

            // 后台刷新来源三：便签勾选完成写盘
            if (probeNote is not null)
            {
                Workspace.Apply(new SetNoteCompletionChange(probeNote.Id, true));
                WindowValidationInput.Pump(window.Dispatcher);
            }

            var inputsRetainedOnRefresh =
                window.DisplayPrecision.SelectedIndex == draftPrecisionIndex &&
                string.Equals(window.MonthlySalary.Text, draftSalary, StringComparison.Ordinal) &&
                string.Equals(window.WorkStart.Text, draftWorkStart, StringComparison.Ordinal) &&
                string.Equals(window.WorkEnd.Text, draftWorkEnd, StringComparison.Ordinal);

            window.SavePreferencesButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            var savedPreferences = Workspace.Snapshot.Settings.Preferences;
            var savedPrecisionIndex = savedPreferences.DisplayPrecision switch
            {
                "Day" => 0,
                "Hour" => 1,
                "Minute" => 2,
                _ => 3
            };
            var savedValuesReflectedAfterSave =
                addResult.Succeeded &&
                savedPreferences.MonthlySalary == 98765m &&
                savedPreferences.WorkStart == new TimeSpan(7, 30, 0) &&
                savedPreferences.WorkEnd == new TimeSpan(19, 45, 0) &&
                window.DisplayPrecision.SelectedIndex == savedPrecisionIndex &&
                // #148：月薪输入显示与「今日已赚」同一套本地数字格式（N2）。
                string.Equals(
                    window.MonthlySalary.Text,
                    savedPreferences.MonthlySalary.ToString("N2", CultureInfo.CurrentCulture),
                    StringComparison.Ordinal) &&
                string.Equals(
                    window.WorkStart.Text,
                    CountdownFormatting.FormatWorkTime(savedPreferences.WorkStart),
                    StringComparison.Ordinal) &&
                string.Equals(
                    window.WorkEnd.Text,
                    CountdownFormatting.FormatWorkTime(savedPreferences.WorkEnd),
                    StringComparison.Ordinal);

            window.MonthlySalary.Text = "-500";
            window.SavePreferencesButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            var negativeSalaryRejectedKeepsDraft =
                Workspace.Snapshot.Settings.Preferences.MonthlySalary == 98765m &&
                string.Equals(window.MonthlySalary.Text, "-500", StringComparison.Ordinal) &&
                string.Equals(window.StatusText.Text, "月薪不能小于 0。", StringComparison.Ordinal);

            window.MonthlySalary.Text = "0";
            window.SavePreferencesButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            var zeroSalaryStillSavesAsUnset =
                Workspace.Snapshot.Settings.Preferences.MonthlySalary == 0m &&
                string.Equals(window.StatusText.Text, "设置已保存", StringComparison.Ordinal);

            return new SettingsDraftRetentionProbe(
                inputsRetainedOnRefresh,
                savedValuesReflectedAfterSave,
                negativeSalaryRejectedKeepsDraft,
                zeroSalaryStillSavesAsUnset);
        }
        finally
        {
            foreach (var temporaryNoteId in temporaryNoteIds.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                Workspace.Apply(new DeleteNoteChange(temporaryNoteId));
            }

            var currentPreferences = Workspace.Snapshot.Settings.Preferences;
            if (currentPreferences != originalPreferences)
            {
                Workspace.Apply(new SavePreferencesChange(
                    originalPreferences.DisplayPrecision,
                    originalPreferences.MonthlySalary,
                    originalPreferences.WorkStart,
                    originalPreferences.WorkEnd));
            }

            window.CancelPreferences();
            ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    private (bool PointerResetRestoresResults, bool KeyboardResetRestoresResults)
        ProbeCountdownEmptyResetBehavior(string noResultsMessage)
    {
        var pointerResetRestoresResults = true;
        var keyboardResetRestoresResults = true;
        if (Workspace.Snapshot.Settings.Countdowns.Count > 0)
        {
            var savedSearch = window.NoteSearch.Text;
            window.SetCountdownFilter(CountdownStatusFilter.Expired);
            WindowValidationInput.Pump(window.Dispatcher);
            pointerResetRestoresResults =
                window.EmptyCountdownMessage.Visibility == Visibility.Visible &&
                window.ResetEmptyCountdownFiltersButton.Visibility == Visibility.Visible &&
                string.Equals(window.EmptyCountdownMessage.Text, noResultsMessage, StringComparison.Ordinal);
            window.ResetEmptyCountdownFiltersButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            pointerResetRestoresResults &= CountdownEmptyResetRestoredResults();

            window.SetCountdownFilter(CountdownStatusFilter.Expired);
            WindowValidationInput.Pump(window.Dispatcher);
            window.ResetEmptyCountdownFiltersButton.Focus();
            WindowValidationInput.Pump(window.Dispatcher);
            keyboardResetRestoresResults =
                ReferenceEquals(Keyboard.FocusedElement, window.ResetEmptyCountdownFiltersButton) &&
                WindowValidationInput.RaiseKey(window.ResetEmptyCountdownFiltersButton, Key.Space);
            WindowValidationInput.Pump(window.Dispatcher);
            keyboardResetRestoresResults &= CountdownEmptyResetRestoredResults();
            window.NoteSearch.Text = savedSearch;
        }

        return (pointerResetRestoresResults, keyboardResetRestoresResults);
    }

    internal (bool PointerResetRestoresResults, bool KeyboardResetRestoresResults)
        RunCountdownEmptyResetFixture()
    {
        var originalWorkspace = window.CurrentWorkspace;
        var originalSearch = window.NoteSearch.Text;
        var originalFilter = Workspace.Snapshot.Filter;
        try
        {
            ShowWorkspace(WorkspaceKind.Countdowns);
            window.UpdateLayout();
            WindowValidationInput.Pump(window.Dispatcher);
            return ProbeCountdownEmptyResetBehavior(MainWindow.CountdownEmptyStatePresentation(true).Message);
        }
        finally
        {
            window.NoteSearch.Text = originalSearch;
            Workspace.ApplyFilter(originalFilter);
            ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    private MainUiPolishScenarios ProbeUiPolishScenarios()
    {
        var originalWorkspace = window.CurrentWorkspace;
        var originalSearch = window.NoteSearch.Text;
        var originalFilter = Workspace.Snapshot.Filter;
        try
        {
            ShowWorkspace(WorkspaceKind.Notes);
            window.UpdateLayout();
            WindowValidationInput.Pump(window.Dispatcher);

            var manageBounds = ValidationBounds(window.ManageNoteReminderRulesButton);
            var summaryBounds = ValidationBounds(window.NoteReminderRulesSummary);
            var messageBounds = ValidationBounds(window.NoteMessage);
            var editorFieldsDoNotOverlap =
                window.ManageNoteReminderRulesButton.IsVisible &&
                window.NoteReminderRulesSummary.IsVisible &&
                !manageBounds.IntersectsWith(summaryBounds) &&
                !manageBounds.IntersectsWith(messageBounds) &&
                !summaryBounds.IntersectsWith(messageBounds);
            var legacyInlineReminderControlsStayHidden =
                ProbeLegacyInlineReminderControlsStayHidden();
            var editorLabelsVisible = new[]
            {
                window.NoteTextLabel,
                window.NoteDateLabel,
                window.NoteReminderModeLabel,
                window.NoteTagsLabel,
                window.NoteSearchLabel
            }.All(label => label.IsVisible && !string.IsNullOrWhiteSpace(label.Text));

            var filterPopup = WindowValidationInput.ExercisePopup(
                window.FilterPopup,
                window.FilterButton,
                WindowScenarioAccess.FilterInitialFocusTarget(window),
                window.NoteSearch);
            var tagManagerPopup = WindowValidationInput.ExercisePopup(
                window.TagManagerPopup,
                window.TagManagerButton,
                window.NewTagInput,
                window.NoteSearch);
            var tagSelectorPopup = WindowValidationInput.ExercisePopup(
                window.NoteTags.Popup,
                window.NoteTags.PopupTrigger,
                window.NoteTags.PopupInitialFocus,
                window.NoteSearch);

            var firstUse = MainWindow.NoteEmptyStatePresentation(false, false, false);
            var noResults = MainWindow.NoteEmptyStatePresentation(true, true, false);
            var emptyStatesDistinguished =
                !string.Equals(firstUse.Message, noResults.Message, StringComparison.Ordinal) &&
                !firstUse.ShowReset &&
                noResults.ShowReset;
            var noResultsResetWorks = true;
            if (Workspace.Snapshot.Settings.Notes.Count > 0)
            {
                window.NoteSearch.Text = $"__validation_no_results_{Guid.NewGuid():N}";
                WindowValidationInput.RaisePreviewKey(window.NoteSearch, Key.Enter);
                WindowValidationInput.Pump(window.Dispatcher);
                noResultsResetWorks =
                    window.EmptyNotesMessage.Visibility == Visibility.Visible &&
                    string.Equals(window.EmptyNotesMessage.Text, noResults.Message, StringComparison.Ordinal) &&
                    window.ResetEmptyNotesFiltersButton.Visibility == Visibility.Visible;
                window.ResetEmptyNotesFiltersButton.RaiseEvent(
                    new RoutedEventArgs(ButtonBase.ClickEvent));
                WindowValidationInput.Pump(window.Dispatcher);
                noResultsResetWorks &=
                    string.IsNullOrEmpty(window.NoteSearch.Text) &&
                    window.ResetEmptyNotesFiltersButton.Visibility == Visibility.Collapsed;
            }

            ShowWorkspace(WorkspaceKind.Countdowns);
            window.UpdateLayout();
            var countdownEmptyStates =
                MainWindow.CountdownEmptyStatePresentation(false);
            var countdownNoResults =
                MainWindow.CountdownEmptyStatePresentation(true);
            var countdownEmptyStatesDistinguished =
                !string.Equals(countdownEmptyStates.Message, countdownNoResults.Message, StringComparison.Ordinal) &&
                !countdownEmptyStates.ShowReset &&
                countdownNoResults.ShowReset;
            var (countdownEmptyPointerResetWorks, countdownEmptyKeyboardResetWorks) =
                ProbeCountdownEmptyResetBehavior(countdownNoResults.Message);
            var countdownLayoutMatches = window.CountdownRemainingLayoutMatches;
            var countdownRemainingSamples = ProbeCountdownRemainingSamples();
            var countdownIncrementalRefresh = ProbeCountdownIncrementalRefresh();
            var noteListPolish = ProbeNoteListPolishScenarios();
            var noteCompletionStyleScoped = window.MainNoteCompletionStyleIsScoped;
            var originalSearchForSync = window.NoteSearch.Text;
            Workspace.ApplyFilter(originalFilter with { NoteSearch = "sync-from-outside" });
            WindowValidationInput.Pump(window.Dispatcher);
            var searchFilledFromFilter = string.Equals(
                window.NoteSearch.Text,
                "sync-from-outside",
                StringComparison.Ordinal);
            Workspace.ApplyFilter(originalFilter with { NoteSearch = string.Empty });
            WindowValidationInput.Pump(window.Dispatcher);
            var searchClearedFromFilter = string.IsNullOrEmpty(window.NoteSearch.Text);
            window.NoteSearch.Text = originalSearchForSync;
            Workspace.ApplyFilter(originalFilter);
            var noteSearchSyncsFromSharedFilter = searchFilledFromFilter && searchClearedFromFilter;
            // #154：视觉铬探针（漏斗/图标描边/矢量窗铬/胶囊圆角/装饰层/方角铬/页签次序）。
            var visualChrome = ProbeVisualChromeScenarios();

            return new MainUiPolishScenarios(
                editorFieldsDoNotOverlap,
                legacyInlineReminderControlsStayHidden,
                editorLabelsVisible,
                // #211：首选尺寸（MainWindow.PreferredWidth/Height，现为 864×1000）而非钉死尺寸，
                // 最小尺寸放宽为 720×560，窗口随工作区收缩时业务内容滚动而非缩放。
                // Native pixel rounding can report Width=863.2 at 125% DPI
                // while WPF still lays out the required DIP surface.
                window.ActualWidth >= window.MinWidth &&
                window.ActualHeight >= window.MinHeight &&
                Math.Abs(window.MinWidth - 720) <= 0.1 &&
                Math.Abs(window.MinHeight - 560) <= 0.1 &&
                Math.Abs(MainWindow.PreferredWidth - 864) <= 0.1 &&
                Math.Abs(MainWindow.PreferredHeight - 1000) <= 0.1,
                filterPopup.EscapeReturnsFocus &&
                tagManagerPopup.EscapeReturnsFocus &&
                tagSelectorPopup.EscapeReturnsFocus,
                filterPopup.OutsideFocusPreserved &&
                tagManagerPopup.OutsideFocusPreserved &&
                tagSelectorPopup.OutsideFocusPreserved,
                filterPopup.TriggerSecondClickCloses &&
                tagManagerPopup.TriggerSecondClickCloses &&
                tagSelectorPopup.TriggerSecondClickCloses,
                filterPopup.EscapeFromTriggerClosesAndKeepsFocus &&
                tagManagerPopup.EscapeFromTriggerClosesAndKeepsFocus &&
                tagSelectorPopup.EscapeFromTriggerClosesAndKeepsFocus,
                emptyStatesDistinguished,
                noResultsResetWorks,
                countdownEmptyStatesDistinguished,
                countdownEmptyPointerResetWorks,
                countdownEmptyKeyboardResetWorks,
                countdownLayoutMatches,
                countdownRemainingSamples,
                countdownIncrementalRefresh,
                noteCompletionStyleScoped,
                noteSearchSyncsFromSharedFilter,
                noteListPolish,
                visualChrome);
        }
        finally
        {
            window.FilterPopup.IsOpen = false;
            window.TagManagerPopup.IsOpen = false;
            window.NoteTags.IsPopupOpen = false;
            Workspace.ApplyFilter(originalFilter);
            window.AnyTagMode.IsChecked = originalFilter.MatchMode == TagMatchMode.Any;
            window.AllTagMode.IsChecked = originalFilter.MatchMode == TagMatchMode.All;
            window.UntaggedOnly.IsChecked = originalFilter.UntaggedOnly;
            window.CountdownAllFilter.IsChecked = originalFilter.CountdownStatus == CountdownStatusFilter.All;
            window.CountdownActiveFilter.IsChecked = originalFilter.CountdownStatus == CountdownStatusFilter.Active;
            window.CountdownExpiredFilter.IsChecked = originalFilter.CountdownStatus == CountdownStatusFilter.Expired;
            window.NoteAllFilter.IsChecked = originalFilter.NoteStatus == NoteStatusFilter.All;
            window.NoteActiveFilter.IsChecked = originalFilter.NoteStatus == NoteStatusFilter.Active;
            window.NoteCompletedFilter.IsChecked = originalFilter.NoteStatus == NoteStatusFilter.Completed;
            window.NoteUndatedFilter.IsChecked = originalFilter.UndatedNotesOnly;
            window.NoteDateFilter.SelectedDate = originalFilter.NoteDate is null
                ? null
                : DateTime.ParseExact(
                    originalFilter.NoteDate,
                    "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture);
            window.NoteSearch.Text = originalSearch;
            Workspace.ApplyFilter(originalFilter);
            window.RenderFilterTags(Workspace);
            window.RenderVisibleWorkspace(Workspace);
            ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    /// <summary>
    ///     #153：便签列表排版 / 芯片 / 空态 / 筛选日期标签 / 溢出菜单键盘 / 弹层 Tab 循环 / 间距 token 的
    ///     运行态探针。自建带长标签的探针便签（结束时删除便签与标签），不触碰帧捕获（帧捕获使用独立场景窗口）。
    /// </summary>
    private MainNoteListPolishScenarios ProbeNoteListPolishScenarios()
    {
        var entryWorkspace = window.CurrentWorkspace;
        var originalFilter = Workspace.Snapshot.Filter;
        var originalNoteDateFilter = window.NoteDateFilter.SelectedDate;
        var createdTagId = string.Empty;
        var createdNoteId = string.Empty;
        try
        {
            ShowWorkspace(WorkspaceKind.Notes);
            window.UpdateLayout();
            WindowValidationInput.Pump(window.Dispatcher);
            // 前置场景可能把已完成段留在选中态（ActiveNoteRows 折叠后可视树无行），先回到未完成段。
            window.SelectNotesSegment(false);
            window.UpdateLayout();
            WindowValidationInput.Pump(window.Dispatcher);
            // picker 文本用窗口内真实 NoteDateFilter（无父级控件解析不到 App 隐式模板）。
            // AC1：便签日期与倒计时截止同一中文日期格式——picker 模板选中日期文本与组头标签都留空格。
            var groupLabel = WindowScenarioAccess.FormatNoteDateLabel("2032-05-18", new DateTimeOffset(2032, 5, 18, 10, 15, 30, TimeSpan.FromHours(8)).ToUniversalTime());
            var groupLabelSpaced =
                groupLabel.Contains("5 月 18 日", StringComparison.Ordinal) &&
                !groupLabel.Contains("5月18日", StringComparison.Ordinal);

            // AC5：筛选弹层日期有可见标签，不是无名空下拉。
            window.FilterPopup.IsOpen = true;
            WindowValidationInput.Pump(window.Dispatcher);
            var filterDateHasVisibleLabel =
                window.NoteDateFilterLabel.IsVisible &&
                !string.IsNullOrWhiteSpace(window.NoteDateFilterLabel.Text);

            window.NoteDateFilter.SelectedDate = new DateTime(2032, 5, 18);
            window.NoteDateFilter.ApplyTemplate();
            WindowValidationInput.Pump(window.Dispatcher);
            var noteDateFilterTextBox = window.NoteDateFilter.Template.FindName(
                "PART_TextBox",
                window.NoteDateFilter) as System.Windows.Controls.Primitives.DatePickerTextBox;
            var pickerTextSpaced = string.Equals(
                noteDateFilterTextBox?.Text,
                "2032 年 5 月 18 日",
                StringComparison.Ordinal);
            // 立即还原：NoteDateFilter 驱动共享日期筛选，残留值会把后续行渲染全部过滤掉。
            window.NoteDateFilter.SelectedDate = originalNoteDateFilter;
            window.FilterPopup.IsOpen = false;
            WindowValidationInput.Pump(window.Dispatcher);
            var spacedChineseDate = pickerTextSpaced && groupLabelSpaced;

            // AC4：倒计时与便签空态文案都允许换行。
            var emptyStateTextAllowsWrap =
                window.EmptyNotesMessage.TextWrapping == TextWrapping.Wrap &&
                window.EmptyCountdownMessage.TextWrapping == TextWrapping.Wrap;

            // 自建长标签探针便签：AC2 正文行距、AC3 芯片契约、AC8 间距 token 都在真实卡上度量。
            // 标签名 26 字符（5 + 17 + 4 位随机后缀），超过芯片 MaxWidth 的可容纳字数以触发省略。
            var longTagName = $"长标签探针{new string('长', 17)}{Random.Shared.Next(1000, 9999)}";
            var createTagResult = Workspace.Apply(new CreateTagChange(longTagName, null));
            var probeTag = createTagResult.CreatedTag;
            if (probeTag is not null)
            {
                createdTagId = probeTag.Id;
                var saved = Workspace.Apply(new SaveNoteChange(
                    null,
                    $"便签排版探针-{Guid.NewGuid():N}",
                    Workspace.Snapshot.BeijingNow.Date,
                    false,
                    new[] { probeTag.Id },
                    Array.Empty<ReminderRule>()));
                if (saved.Succeeded)
                {
                    createdNoteId = Workspace.Snapshot.Settings.Notes.Single(note =>
                        note.TagIds.Contains(probeTag.Id, StringComparer.OrdinalIgnoreCase) &&
                        note.Text.StartsWith("便签排版探针-", StringComparison.Ordinal)).Id;
                }
            }

            window.UpdateLayout();
            WindowValidationInput.Pump(window.Dispatcher);

            var bodyLineHeightSeparatesSummary = false;
            var tagChipSingleLine = false;
            var cardSpacingConsumesTokens = false;
            if (createdNoteId is not null && probeTag is not null)
            {
                var probeRow = WindowScenarioAccess.FindMainNoteRow(window, createdNoteId);
                var bodyText = VisualDescendants<TextBlock>(probeRow)
                    .FirstOrDefault(text => string.Equals(text.Uid, "NoteRowBodyText", StringComparison.Ordinal));
                bodyLineHeightSeparatesSummary =
                    bodyText is not null &&
                    Math.Abs(bodyText.LineHeight - NoteCardBodyLineHeight) <= 0.01 &&
                    bodyText.LineStackingStrategy == LineStackingStrategy.BlockLineHeight &&
                    bodyText.TextWrapping == TextWrapping.Wrap;

                var chip = VisualDescendants<Border>(probeRow)
                    .FirstOrDefault(border => string.Equals(border.Uid, probeTag.Id, StringComparison.Ordinal));
                var chipText = chip?.Child as TextBlock;
                tagChipSingleLine =
                    chip is not null &&
                    chip.Parent is WrapPanel &&
                    Math.Abs(chip.MaxWidth - SharedTagChip.TagChipMaxWidth) <= 0.01 &&
                    chip.ActualWidth <= SharedTagChip.TagChipMaxWidth + 0.01 &&
                    chipText is not null &&
                    chipText.TextWrapping == TextWrapping.NoWrap &&
                    chipText.TextTrimming == TextTrimming.CharacterEllipsis &&
                    string.Equals(chip.ToolTip as string, probeTag.Name, StringComparison.Ordinal);

                var spacingCardPadding = (double)window.FindResource("SpacingCardPadding");
                var spacingUnit = (double)window.FindResource("SpacingUnit");
                var spacingBlockGap = (double)window.FindResource("SpacingBlockGap");
                var dateSection = VisualDescendants<Grid>(window.ActiveNoteRows)
                    .FirstOrDefault(grid =>
                        string.Equals(grid.Uid, "NoteDateTimelineSection", StringComparison.Ordinal));
                cardSpacingConsumesTokens =
                    Math.Abs(((Border)probeRow).Padding.Left - spacingCardPadding) <= 0.01 &&
                    Math.Abs(((Border)probeRow).Margin.Bottom - spacingUnit) <= 0.01 &&
                    dateSection is not null &&
                    Math.Abs(dateSection.Margin.Bottom - spacingBlockGap) <= 0.01;
            }

            // AC2：列表条目标题比区块标题低一档（管理窗整体降档后为 Body / H2），保持明确层级。
            // 空列表没有条目标题可度量，视为满足（空洞真）；有行而缺标题或字号不符才判失败。
            ShowWorkspace(WorkspaceKind.Countdowns);
            window.UpdateLayout();
            WindowValidationInput.Pump(window.Dispatcher);
            var rowTitles = VisualDescendants<TextBlock>(window.CountdownRows)
                .Where(text => string.Equals(text.Uid, "CountdownRowTitleText", StringComparison.Ordinal))
                .ToArray();
            var rowTitleFallsToBlockTitleLevel =
                window.CountdownRows.Children.Count == 0 ||
                (rowTitles.Length == window.CountdownRows.Children.Count &&
                 rowTitles.All(text => Math.Abs(text.FontSize -
                     (VisualDescendants<TextBlock>(FindVisualParent<Border>(text)!).Any(t => t.Text == "最近期待") ? 24 : 18)) <= 0.01));

            // #227：非空真实便签行的编辑/删除键盘动作与取消后的焦点归还。
            var rowActionsKeyboard = ProbeMainWindowNoteRowActionsKeyboard(createdNoteId!);

            // AC7：筛选 / 标签管理 / 标签选择器弹层 Tab 层内循环。
            ShowWorkspace(WorkspaceKind.Notes);
            window.UpdateLayout();
            WindowValidationInput.Pump(window.Dispatcher);
            var filterCycles = ProbePopupTabCyclesInsideLayer(window.FilterPopup, WindowScenarioAccess.FilterInitialFocusTarget(window));
            var tagManagerCycles = ProbePopupTabCyclesInsideLayer(window.TagManagerPopup, window.NewTagInput);
            var tagSelectorCycles = ProbePopupTabCyclesInsideLayer(
                window.NoteTags.Popup,
                window.NoteTags.PopupInitialFocus);

            return new MainNoteListPolishScenarios(
                spacedChineseDate,
                bodyLineHeightSeparatesSummary,
                rowTitleFallsToBlockTitleLevel,
                tagChipSingleLine,
                emptyStateTextAllowsWrap,
                filterDateHasVisibleLabel,
                rowActionsKeyboard,
                cardSpacingConsumesTokens,
                filterCycles,
                tagManagerCycles,
                tagSelectorCycles);
        }
        finally
        {
            if (!string.IsNullOrEmpty(createdNoteId))
            {
                Workspace.Apply(new DeleteNoteChange(createdNoteId));
            }

            if (!string.IsNullOrEmpty(createdTagId))
            {
                Workspace.Apply(new DeleteTagChange(createdTagId));
            }

            window.NoteDateFilter.SelectedDate = originalNoteDateFilter;
            Workspace.ApplyFilter(originalFilter);
            ShowWorkspace(entryWorkspace);
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    /// <summary>
    ///     #154：视觉铬探针——筛选漏斗实心在现役捕获口径可识别、控件图标描边统一且无重复搜索镜、
    ///     管理窗最小/关闭为矢量窗铬、页签与分段激活胶囊短边一半全圆角、倒计时页手写体落装饰层、
    ///     管理窗请求 DWM 原生圆角与系统阴影且不开整窗透明、页签在装饰带之上（#135 工作台骨架次序）。
    /// </summary>
    internal MainVisualChromeScenarios ProbeVisualChromeScenarios()
    {
        var entryWorkspace = window.CurrentWorkspace;
        try
        {
            // 便签工作区可见态：搜索框图标 / 状态分段模板检查。
            ShowWorkspace(WorkspaceKind.Notes);
            window.UpdateLayout();
            WindowValidationInput.Pump(window.Dispatcher);
            var notesTop = window.NotesListSurface.TranslatePoint(new Point(), window.MainLayoutSurface).Y;
            var notesHeader = window.NotesReferenceDecoration.ActualHeight;

            // AC1：筛选漏斗改实心填充（InkBrush）——1.8px 描边漏斗在 Aliased 捕获下只剩「筛选」文字
            // （v22 实证）；门禁钉「漏斗 Path 存在 + Fill/Stroke 同绑 InkBrush + 可见」。
            var funnel = VisualDescendants<System.Windows.Shapes.Path>(window.FilterButton).FirstOrDefault(path =>
                path.Data is not null &&
                Math.Abs(path.Data.Bounds.Width - 12.36) <= 0.5 &&
                Math.Abs(path.Data.Bounds.Height - 10.18) <= 0.5);
            var inkBrush = window.FindResource("InkBrush") as Brush;
            var filterFunnelIconSurvivesAliasedCapture =
                funnel is not null &&
                inkBrush is not null &&
                ReferenceEquals(funnel.Fill, inkBrush) &&
                ReferenceEquals(funnel.Stroke, inkBrush) &&
                funnel.IsVisible &&
                funnel.ActualWidth > 10;

            // AC2a：便签页标签旁重复搜索镜已移除；输入框内搜索镜统一描边语言
            // （Fill 空 + Stroke=MutedBrush 1.6 圆头，与铅笔/日历字段图标同规格）。
            var searchLabelRowClean =
                window.NoteSearchLabel.Parent is StackPanel labelRow &&
                !labelRow.Children.OfType<System.Windows.Shapes.Path>().Any();
            var mutedBrush = window.FindResource("MutedBrush") as Brush;
            var inputMagnifier =
                (window.NoteSearch.Parent as Grid)?.Children.OfType<System.Windows.Shapes.Path>().FirstOrDefault();
            var notesSearchDuplicateMagnifierRemoved =
                searchLabelRowClean &&
                inputMagnifier is not null &&
                mutedBrush is not null &&
                inputMagnifier.Fill is null &&
                ReferenceEquals(inputMagnifier.Stroke, mutedBrush) &&
                Math.Abs(inputMagnifier.StrokeThickness - 1.6) <= 0.01 &&
                inputMagnifier.StrokeStartLineCap == PenLineCap.Round &&
                inputMagnifier.StrokeEndLineCap == PenLineCap.Round &&
                inputMagnifier.IsVisible;

            // AC2b：最小/关闭为矢量路径（与悬浮窗头部同一 12x12 坐标几何、2px 圆头描边、
            // 描边绑定按钮 Foreground），不再是「−」「×」文本字形。
            var mainWindowChromeButtonsUseVectorPaths =
                ChromeButtonHasVectorGlyph(window.MinimizeButton, expectedWidth: 10, expectedHeight: 0) &&
                ChromeButtonHasVectorGlyph(window.CloseButton, expectedWidth: 10, expectedHeight: 10);

            // AC3：页签与分段激活胶囊短边一半全圆角。
            // 主窗页签：按钮高 44，Surface(3) 38 → 19，环 44 → 22。
            // 状态分段：按钮高 36，Surface(2) 32 → 16，环 36 → 18。
            // 悬浮工作区胶囊（App 级样式，模板宿主实例化检查）：高 36 → 18。
            var segmentActivePillsUseFullRoundedCorners =
                PillCornersAre(window.CountdownTab, 19, 22) &&
                PillCornersAre(window.NotesTab, 19, 22) &&
                PillCornersAre(window.ActiveNotesSegment, 16, 18) &&
                PillCornersAre(window.CompletedNotesSegment, 16, 18) &&
                FloatingSegmentStyleUsesPillCorner();

            // 倒计时工作区可见态：手写体装饰落点检查。
            ShowWorkspace(WorkspaceKind.Countdowns);
            window.UpdateLayout();
            WindowValidationInput.Pump(window.Dispatcher);

            // 装饰带玩偶不被业务内容盖住：两页不透明编辑卡的顶边都落在各自装饰带下沿之下
            // （#221 曾把倒计时编辑卡上移进装饰带，三只玩偶只剩头顶）。
            var countdownTop = window.CountdownListRegion.TranslatePoint(new Point(), window.MainLayoutSurface).Y;
            var header = window.CountdownReferenceDecoration.ActualHeight;
            var commandTop = window.MainCommandBarZone.TranslatePoint(new Point(), window.MainLayoutSurface).Y;
            var decorationBandCharactersUnobstructed =
                header is 104 or 182 && header == notesHeader && Math.Abs(commandTop - header) <= .5 &&
                notesTop >= commandTop + 44 && Math.Abs(notesTop - countdownTop) <= .5;

            // AC4：倒计时页手写体落装饰层——两处文案都是 CountdownWorkspace Canvas 直接子级
            // （绝对设计坐标落点），不在 CountdownWorkspaceBody 表单子树内参与测量。
            var decoFont = window.FindResource("HandwrittenDecoFontFamily") as FontFamily;
            var countdownDecoTexts = VisualDescendants<TextBlock>(window.CountdownWorkspace)
                .Where(textBlock => ReferenceEquals(textBlock.FontFamily, decoFont))
                .ToList();
            var countdownHandwrittenDecoOutOfFormMeasurement =
                decoFont is not null &&
                countdownDecoTexts.Count == 2 &&
                countdownDecoTexts.All(textBlock =>
                    textBlock.Visibility == Visibility.Collapsed &&
                    !textBlock.IsHitTestVisible &&
                    ReferenceEquals(textBlock.Parent, window.CountdownWorkspace) &&
                    Canvas.GetLeft(textBlock) > 0 &&
                    Canvas.GetTop(textBlock) > 0) &&
                !VisualDescendants<TextBlock>(window.CountdownWorkspaceBody)
                    .Any(textBlock =>
                        ReferenceEquals(textBlock.FontFamily, decoFont) &&
                        textBlock.Text.Length > 0);

            // AC6（#154/#200）：管理窗保留不透明 WPF 窗铬基线（CornerRadius 0、
            // GlassFrame 0），首个 HWND 创建后请求 Windows 11 DWM 原生圆角与系统阴影；
            // 不支持 DWM 时安全降级到既有窗铬并由诊断日志记录，装饰 raster 仍不可命中。
            var windowChrome = System.Windows.Shell.WindowChrome.GetWindowChrome(window);
            var dwmWindowChromeConfigured =
                window.DwmWindowChromeResultForValidation is
                    DwmWindowChromeResult.Applied or DwmWindowChromeResult.Fallback;
            var mainWindowSquareChromeNoTransparency =
                !window.AllowsTransparency &&
                window.WindowStyle == WindowStyle.None &&
                windowChrome is not null &&
                windowChrome.CornerRadius == new CornerRadius(0) &&
                windowChrome.GlassFrameThickness == new Thickness(0) &&
                window.Background is not null &&
                dwmWindowChromeConfigured &&
                !window.CountdownReferenceDecoration.IsHitTestVisible &&
                !window.NotesReferenceDecoration.IsHitTestVisible;

            // AC7：#135 工作台骨架次序——页签（命令栏）在装饰带之上：装饰层 ZIndex 低于内容投影层、
            // 装饰层不可命中、页签在内容投影层子树内。
            var tabsRenderAboveDecorationBand =
                Panel.GetZIndex(window.MainReferenceDecorationLayer) < Panel.GetZIndex(window.MainContentProjection) &&
                !window.MainReferenceDecorationLayer.IsHitTestVisible &&
                window.MainContentProjection.IsAncestorOf(window.CountdownTab) &&
                window.MainContentProjection.IsAncestorOf(window.NotesTab);

            // 命令栏设置齿轮与折叠新增展开入口为矢量路径：填充/描边绑定按钮 Foreground、按钮内容区不把图标挤裁，
            // 展开入口收起态朝下、展开态转 180°；不再是 ⚙/⌄/⌃ 文本字形（v52–v57 帧里被内边距裁得只剩一截或一个点）。
            var gear = UnclippedVectorIcon(window.PreferencesButton);
            var chevron = UnclippedVectorIcon(window.CountdownEditorExpandButton);
            var editorWasExpanded = window.MainCountdownTimeTagRow.Visibility == Visibility.Visible;
            window.SetCountdownEditorExpanded(false);
            var collapsedChevronAngle = (chevron?.RenderTransform as RotateTransform)?.Angle;
            window.SetCountdownEditorExpanded(true);
            var expandedChevronAngle = (chevron?.RenderTransform as RotateTransform)?.Angle;
            window.SetCountdownEditorExpanded(editorWasExpanded);
            var mainCommandIconsUseVectorPaths =
                gear is { Data: Geometry gearGeometry } &&
                Math.Abs(gearGeometry.Bounds.Width - 15.32) <= 0.5 &&
                Math.Abs(gearGeometry.Bounds.Height - 15.9) <= 0.5 &&
                ReferenceEquals(gear.Fill, window.PreferencesButton.Foreground) &&
                chevron is { Data: Geometry chevronGeometry } &&
                Math.Abs(chevronGeometry.Bounds.Width - 10) <= 0.5 &&
                Math.Abs(chevronGeometry.Bounds.Height - 5) <= 0.5 &&
                Math.Abs(chevron.StrokeThickness - 2) <= 0.01 &&
                chevron.StrokeStartLineCap == PenLineCap.Round &&
                chevron.StrokeEndLineCap == PenLineCap.Round &&
                ReferenceEquals(chevron.Stroke, window.CountdownEditorExpandButton.Foreground) &&
                collapsedChevronAngle == 0 &&
                expandedChevronAngle == 180;

            return new MainVisualChromeScenarios(
                filterFunnelIconSurvivesAliasedCapture,
                notesSearchDuplicateMagnifierRemoved,
                mainWindowChromeButtonsUseVectorPaths,
                segmentActivePillsUseFullRoundedCorners,
                countdownHandwrittenDecoOutOfFormMeasurement,
                mainWindowSquareChromeNoTransparency,
                tabsRenderAboveDecorationBand,
                decorationBandCharactersUnobstructed,
                mainCommandIconsUseVectorPaths);
        }
        finally
        {
            ShowWorkspace(entryWorkspace);
            window.UpdateLayout();
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    // #154：管理窗窗铬按钮（最小/关闭）内容为 Viewbox+Path 矢量字形——描边 2px 圆头、
    // 绑定按钮 Foreground、Data 包围盒与悬浮窗头部同几何（12x12 坐标系）。
    private static bool ChromeButtonHasVectorGlyph(Button button, double expectedWidth, double expectedHeight)
    {
        button.ApplyTemplate();
        if (button.Content is not Viewbox viewbox || viewbox.Child is not System.Windows.Shapes.Path glyph || glyph.Data is null)
        {
            return false;
        }

        var bounds = glyph.Data.Bounds;
        return Math.Abs(bounds.Width - expectedWidth) <= 0.5 &&
            Math.Abs(bounds.Height - expectedHeight) <= 0.5 &&
            Math.Abs(glyph.StrokeThickness - 2) <= 0.01 &&
            glyph.StrokeStartLineCap == PenLineCap.Round &&
            glyph.StrokeEndLineCap == PenLineCap.Round &&
            ReferenceEquals(glyph.Stroke, button.Foreground);
    }

    // 命令栏图标按钮：内容为矢量 Path，且按钮留给内容的布局槽（外框扣掉边框与内边距）不比图标小——
    // 共享按钮左右 13 DIP 的内边距会把 41/36 宽按钮的布局槽挤到 9/4 DIP，图标仍按自身 18/16 宽排版，超出部分被裁掉。
    private static System.Windows.Shapes.Path? UnclippedVectorIcon(Button button)
    {
        button.ApplyTemplate();
        if (button.Content is not System.Windows.Shapes.Path { Data: not null } icon ||
            icon.ActualWidth <= 0 ||
            VisualTreeHelper.GetParent(icon) is not ContentPresenter presenter)
        {
            return null;
        }

        var slot = LayoutInformation.GetLayoutSlot(presenter);
        return slot.Width + 0.01 >= icon.ActualWidth && slot.Height + 0.01 >= icon.ActualHeight ? icon : null;
    }

    // #154：页签/分段模板激活胶囊短边一半全圆角——Surface 与 FocusRing 的 CornerRadius 钉值。
    private static bool PillCornersAre(ToggleButton toggle, double surfaceRadius, double ringRadius)
    {
        toggle.ApplyTemplate();
        return toggle.Template?.FindName("Surface", toggle) is Border surface &&
            surface.CornerRadius.TopLeft == surfaceRadius &&
            toggle.Template?.FindName("FocusRing", toggle) is Border ring &&
            ring.CornerRadius.TopLeft == ringRadius;
    }

    // #154：内层表面和外层焦点环分别按各自短边的一半保持全圆角。
    // 实例化模式与 RegularFocusVisualThicknessIs 相同（模板无 FrameworkElementFactory）。
    private bool FloatingSegmentStyleUsesPillCorner()
    {
        if (window.FindResource("FloatingHeaderSegmentButton") is not Style style)
        {
            return false;
        }

        var host = new ToggleButton
        {
            Style = style,
            Width = 85,
            Height = 36,
            Opacity = 0,
            IsHitTestVisible = false,
            Focusable = false
        };
        window.MainContentProjection.Children.Add(host);
        try
        {
            host.ApplyTemplate();
            WindowValidationInput.Pump(window.Dispatcher);
            host.UpdateLayout();
            return host.Template?.FindName("Surface", host) is Border surface &&
                host.Template.FindName("FocusRing", host) is Border ring &&
                Math.Abs(surface.ActualHeight - 32) <= 0.01 &&
                Math.Abs(ring.ActualHeight - 36) <= 0.01 &&
                surface.CornerRadius == new CornerRadius(Math.Min(surface.ActualWidth, surface.ActualHeight) / 2) &&
                ring.CornerRadius == new CornerRadius(Math.Min(ring.ActualWidth, ring.ActualHeight) / 2);
        }
        finally
        {
            window.MainContentProjection.Children.Remove(host);
        }
    }

    // #227：自建记录必须存在；不以空列表作为键盘门通过证据。
    private bool ProbeMainWindowNoteRowActionsKeyboard(string noteId)
    {
        ShowWorkspace(WorkspaceKind.Notes);
        window.UpdateLayout();
        WindowValidationInput.Pump(window.Dispatcher);
        if (string.IsNullOrEmpty(noteId))
            return false;
        var row = VisualDescendants<FrameworkElement>(window.NotesListCard)
            .FirstOrDefault(element => element is NoteSelectionCard &&
                string.Equals(element.Tag as string, noteId, StringComparison.Ordinal));
        if (row is null)
            return false;
        var buttons = VisualDescendants<Button>(row).ToArray();
        var edit = buttons.SingleOrDefault(button => Equals(button.Content, "编辑"));
        var delete = buttons.SingleOrDefault(button => Equals(button.Content, "删除"));
        if (edit is null || delete is null || buttons.Length != 2) return false;
        var note = Workspace.Snapshot.Settings.Notes.Single(item => item.Id == noteId);
        try
        {
            window.Activate();
            Keyboard.Focus(edit);
            edit.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            WindowValidationInput.Pump(window.Dispatcher);
            if (!ReferenceEquals(Keyboard.FocusedElement, delete)) return false;
            delete.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous));
            WindowValidationInput.Pump(window.Dispatcher);
            if (!ReferenceEquals(Keyboard.FocusedElement, edit)) return false;
            WindowValidationInput.RaiseKey(edit, Key.Enter);
            WindowValidationInput.Pump(window.Dispatcher);
            if (window.CaptureInstanceActivationState().EditingNoteId != noteId || window.NoteText.Text != note.Text || !window.NoteEditorTitle.IsVisible)
                return false;
            window.CancelNoteEdit.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            if (window.CaptureInstanceActivationState().EditingNoteId is not null || window.NoteEditorTitle.IsVisible) return false;
            Keyboard.Focus(delete);
            var dialogCorrect = false;
            ValidationExercises.QueueConfirmationDialogResponse(window, false, dialog =>
            {
                dialogCorrect = dialog.BodyText.Text.Contains(note.Text, StringComparison.Ordinal) &&
                    dialog.CancelButton.IsDefault && !dialog.ConfirmButton.IsDefault;
            });
            WindowValidationInput.RaiseKey(delete, Key.Enter);
            WindowValidationInput.Pump(window.Dispatcher);
            return dialogCorrect && Workspace.Snapshot.Settings.Notes.Any(item => item.Id == noteId) &&
                (delete.IsKeyboardFocusWithin || ReferenceEquals(FocusManager.GetFocusedElement(window), delete));
        }
        finally
        {
            window.ResetNoteEditor();
        }
    }

    /// <summary>
    ///     #153：弹层 Tab 层内循环——从首项连续 Tab 超过层内可聚焦项数量后焦点仍留在弹层子树内
    ///     且回到首项（Cycle 包环）；Tab 从层内逃到被挡住的宿主窗口即失败。
    /// </summary>
    private bool ProbePopupTabCyclesInsideLayer(Popup popup, IInputElement? expectedInitialFocus)
    {
        try
        {
            WindowValidationInput.ClosePopupForCleanup(popup);
            window.Activate();
            WindowValidationInput.Pump(window.Dispatcher);
            popup.IsOpen = true;
            WindowValidationInput.Pump(window.Dispatcher);
            WindowValidationInput.Pump(window.Dispatcher);
            var surface = popup.Child as DependencyObject;
            if (surface is null || !popup.IsOpen)
            {
                ReportFailure("not-open", Keyboard.FocusedElement);
                return false;
            }

            var first = Keyboard.FocusedElement;
            if (expectedInitialFocus is not null && !ReferenceEquals(first, expectedInitialFocus))
            {
                ReportFailure("initial-focus", first);
                return false;
            }

            bool InsideSurface(IInputElement? focused) =>
                focused is not null &&
                (ReferenceEquals(focused, surface) ||
                 (focused is System.Windows.Media.Visual visual &&
                  surface is System.Windows.Media.Visual surfaceVisual &&
                  surfaceVisual.IsAncestorOf(visual)));
            var stayedInside = InsideSurface(first);
            var wrappedToFirst = false;
            var current = first;
            for (var step = 0; step < 32 && stayedInside && !wrappedToFirst; step++)
            {
                (current as UIElement)?.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                WindowValidationInput.Pump(window.Dispatcher);
                current = Keyboard.FocusedElement;
                stayedInside = InsideSurface(current);
                wrappedToFirst = stayedInside && ReferenceEquals(current, first);
            }

            if (!stayedInside || !wrappedToFirst)
            {
                ReportFailure(stayedInside ? "did-not-wrap" : "escaped-layer", current);
            }

            return stayedInside && wrappedToFirst;
        }
        finally
        {
            WindowValidationInput.ClosePopupForCleanup(popup);
        }

        void ReportFailure(string phase, IInputElement? focused) =>
            Console.Error.WriteLine("POPUP_TAB_DIAGNOSTIC " +
                System.Text.Json.JsonSerializer.Serialize(new
                {
                    Popup = popup.Name,
                    phase,
                    popup.IsOpen,
                    IsClosing = PopupMotionBehavior.IsClosing(popup),
                    Expected = (expectedInitialFocus as FrameworkElement)?.Name,
                    Actual = (focused as FrameworkElement)?.Name,
                    Type = focused?.GetType().Name
                }));
    }

    private bool ProbeLegacyInlineReminderControlsStayHidden()
    {
        var originalEditingId = window.CaptureInstanceActivationState().EditingNoteId;
        ShowWorkspace(WorkspaceKind.Notes);
        WindowValidationInput.Pump(window.Dispatcher);
        window.UpdateLayout();
        try
        {
            var snapshot = Workspace.Snapshot;
            var noteDate = snapshot.BeijingNow.AddDays(2).Date;
            var onceDue = snapshot.BeijingNow.AddDays(3);
            onceDue = new DateTimeOffset(
                onceDue.Year,
                onceDue.Month,
                onceDue.Day,
                9,
                10,
                0,
                onceDue.Offset);
            var dateText = noteDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var onceNote = new NoteRecord(
                Guid.NewGuid().ToString("N"),
                "验证主窗仅一次",
                dateText,
                false,
                Array.Empty<string>(),
                new ReminderRule[]
                {
                    new AbsoluteOnceReminderRule(
                        Guid.NewGuid().ToString("N"),
                        onceDue.ToUniversalTime())
                });
            var intervalNote = new NoteRecord(
                Guid.NewGuid().ToString("N"),
                "验证主窗重复提醒",
                dateText,
                false,
                Array.Empty<string>(),
                new ReminderRule[]
                {
                    new FixedIntervalReminderRule(
                        Guid.NewGuid().ToString("N"),
                        onceDue.AddDays(1).AddMinutes(20).ToUniversalTime(),
                        new ReminderInterval(30))
                });
            return LegacyInlineReminderEditorStaysCollapsed(onceNote) &&
                   LegacyInlineReminderEditorStaysCollapsed(intervalNote);
        }
        finally
        {
            window.NoteDate.IsDropDownOpen = false;
            window.ResetNoteEditor();
            if (originalEditingId is not null)
            {
                var originalNote = Workspace.Snapshot.AllNotes.Single(note => note.Id == originalEditingId);
                window.LoadNoteIntoEditor(originalNote);
            }
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    private bool LegacyInlineReminderEditorStaysCollapsed(NoteRecord note)
    {
        window.LoadNoteIntoEditor(note);
        window.NoteDate.IsDropDownOpen = false;
        window.UpdateLayout();
        WindowValidationInput.Pump(window.Dispatcher);
        var retiredNames = new[]
        {
            "NoteReminder",
            "NoteReminderInterval",
            "CustomReminderMinutes",
            "NoteReminderSchedule",
            "NoteReminderDate",
            "NoteReminderHour",
            "NoteReminderMinute",
            "NoteReminderIntervalLabel",
            "NoteReminderLabel"
        };
        var retiredHidden = retiredNames.All(name =>
            window.FindName(name) is not FrameworkElement element || !element.IsVisible);
        var summaryBounds = ValidationBounds(window.NoteReminderRulesSummary);
        var obscured = retiredNames
            .Select(name => window.FindName(name) as FrameworkElement)
            .OfType<FrameworkElement>()
            .Where(element => element.IsVisible)
            .Select(element => ValidationBounds(element))
            .Any(bounds => bounds.IntersectsWith(summaryBounds));
        return
            retiredHidden &&
            !obscured &&
            window.ManageNoteReminderRulesButton.IsVisible &&
            window.NoteReminderRulesSummary.IsVisible &&
            window.NoteReminderRulesSummary.ActualHeight > 0 &&
            note.ReminderRules.Count > 0 &&
            window.NoteReminderRulesSummary.Text.Contains("条提醒规则", StringComparison.Ordinal);
    }

    private bool CountdownEmptyResetRestoredResults()
    {
        var filter = Workspace.Snapshot.Filter;
        return
            filter == DesktopWorkspaceFilter.Empty &&
            Workspace.Snapshot.VisibleCountdowns.Count > 0 &&
            window.CountdownRows.Children.Count > 0 &&
            window.EmptyCountdownMessage.Visibility == Visibility.Collapsed &&
            window.ResetEmptyCountdownFiltersButton.Visibility == Visibility.Collapsed &&
            // #154：筛选按钮内容改为「图标 + 具名文字」StackPanel，摘要断言读 FilterButtonText。
            string.Equals(window.FilterButtonText.Text, "筛选", StringComparison.Ordinal) &&
            string.Equals(
                AutomationProperties.GetName(window.FilterButton),
                "打开筛选",
                StringComparison.Ordinal) &&
            // #364：重置后无筛选、无搜索且无瞬时业务消息，底栏必须静默。
            string.Equals(window.StatusText.Text, string.Empty, StringComparison.Ordinal);
    }

    private CountdownIncrementalRefreshProbe ProbeCountdownIncrementalRefresh()
    {
        var originalWorkspace = window.CurrentWorkspace;
        var originalFilter = Workspace.Snapshot.Filter;
        var originalPreferences = Workspace.Snapshot.Settings.Preferences;
        var temporaryIds = new List<string>();
        double? originalOpacity = null;
        using var animationPreference = ApplicationTheme.OverrideAnimationPreferenceForValidation(true);
        try
        {
            ShowWorkspace(WorkspaceKind.Countdowns);
            // #239：前序空态探针可能留下倒计时筛选（UI 夹具含已到期种子时会留下“已到期”），
            // 新建的未到期行会被筛掉；本探针从无筛选开始，finally 恢复原筛选。
            Workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
            var nowUtc = Workspace.Snapshot.UtcNow;
            var secondsPrecisionSaved = Workspace.Apply(new SavePreferencesChange(
                "Second",
                originalPreferences.MonthlySalary,
                originalPreferences.WorkStart,
                originalPreferences.WorkEnd)).Succeeded;
            var dueUtc = nowUtc.AddSeconds(10);
            for (var index = 0; index < 10; index++)
            {
                var name = $"验证倒计时增量刷新-{index:D2}";
                var result = Workspace.Apply(new SaveCountdownChange(
                    null,
                    name,
                    index == 0 ? dueUtc : nowUtc.AddDays(index + 1),
                    Array.Empty<string>()));
                if (!result.Succeeded)
                {
                    return CountdownIncrementalRefreshProbe.Failed;
                }

                var added = Workspace.Snapshot.Settings.Countdowns
                    .Single(item => string.Equals(item.Name, name, StringComparison.Ordinal));
                temporaryIds.Add(added.Id);
            }

            var record = Workspace.Snapshot.Settings.Countdowns
                .Single(item => item.Id == temporaryIds[0]);
            var pointerRecord = Workspace.Snapshot.Settings.Countdowns
                .Single(item => item.Id == temporaryIds[^1]);
            if (record is null)
            {
                return CountdownIncrementalRefreshProbe.Failed;
            }

            var before = ChinaStandardTime.ToBeijingTime(dueUtc.AddSeconds(-1));
            window.UpdateTime(before);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var rowBefore = WindowScenarioAccess.FindMainCountdownRow(window, record.Id);
            var textBefore = window.CountdownRemainingTextsForValidation.GetValueOrDefault(record.Id)
                ?? throw new InvalidOperationException("倒计时首行缺少剩余时间文本。");
            var pointerRow = WindowScenarioAccess.FindMainCountdownRow(window, pointerRecord.Id);
            var focusTarget = WindowScenarioAccess.FindMainCountdownFocusTarget(window, pointerRecord.Id);

            var scrollViewer = FindVisualParent<ScrollViewer>(rowBefore);
            // #148：程序化 Keyboard.Focus 会触发 WPF bring-into-view。若先 ScrollToEnd 再聚焦，
            // 聚焦行的编辑按钮在长分格下可能骑在视口顶裁切线上，此处最小滚入会被误记到 tick 头上。
            // 因此先聚焦、再滚到底取 offsetBefore，让断言只度量「tick 本身是否移动滚动位置」。
            Keyboard.Focus(focusTarget);
            WindowValidationInput.Pump(window.Dispatcher);
            scrollViewer?.ScrollToEnd();
            WindowValidationInput.Pump(window.Dispatcher);
            var offsetBefore = scrollViewer?.VerticalOffset ?? 0;
            var scrollableHeightBefore = scrollViewer?.ScrollableHeight ?? 0;
            originalOpacity = window.Opacity;
            window.Opacity = 1;
            window.Activate();
            WindowValidationInput.Pump(window.Dispatcher);
            var pointerCaptured = Mouse.Capture(pointerRow, CaptureMode.SubTree);
            var remainingTextBeforeTick = textBefore.Text;
            window.UpdateTime(before.AddMilliseconds(250));
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var ordinaryIdentityPreserved =
                ReferenceEquals(rowBefore, WindowScenarioAccess.FindMainCountdownRow(window, record.Id)) &&
                ReferenceEquals(textBefore, window.CountdownRemainingTextsForValidation.GetValueOrDefault(record.Id));
            var secondsValues = WindowValidationInput.RemainingSecondsValues(window.CountdownRows);
            var countdownSecondsSwitchWithoutAnimation =
                secondsPrecisionSaved &&
                !string.Equals(remainingTextBeforeTick, textBefore.Text, StringComparison.Ordinal) &&
                secondsValues.Length >= 2 &&
                secondsValues.All(value => value.Opacity == 1 &&
                    !DependencyPropertyHelper.GetValueSource(value, UIElement.OpacityProperty).IsAnimated);
            var focusPreserved = ReferenceEquals(Keyboard.FocusedElement, focusTarget);
            var nonZeroScrollPreserved =
                offsetBefore > 0 &&
                Math.Abs((scrollViewer?.VerticalOffset ?? 0) - offsetBefore) <= 0.1;
            var scrollOffsetAfterTick = scrollViewer?.VerticalOffset ?? 0;
            // A session without an interactive mouse refuses Capture(); that is not a
            // tick-refresh regression. When capture is granted, the tick must keep it.
            var pointerStatePreserved = pointerCaptured
                ? ReferenceEquals(Mouse.Captured, pointerRow)
                : Mouse.Captured is null;
            if (originalOpacity is { } restoredOpacity)
            {
                window.Opacity = restoredOpacity;
                originalOpacity = null;
            }
            if (ReferenceEquals(Mouse.Captured, pointerRow))
            {
                Mouse.Capture(null);
            }

            var generation = window.CountdownRowRebuildGenerationForValidation;
            var collectionName = $"验证集合变化-{Guid.NewGuid():N}"[..27];
            var collectionResult = Workspace.Apply(new SaveCountdownChange(
                null,
                collectionName,
                nowUtc.AddDays(20),
                Array.Empty<string>()));
            WindowValidationInput.Pump(window.Dispatcher);
            var collectionRecord = Workspace.Snapshot.Settings.Countdowns
                .FirstOrDefault(item => string.Equals(item.Name, collectionName, StringComparison.Ordinal));
            if (collectionRecord is not null)
            {
                temporaryIds.Add(collectionRecord.Id);
            }
            var collectionChangeRebuilt =
                collectionResult.Succeeded &&
                collectionRecord is not null &&
                window.CountdownRowRebuildGenerationForValidation > generation &&
                WindowScenarioAccess.HasMainCountdownRow(window, collectionRecord.Id);

            generation = window.CountdownRowRebuildGenerationForValidation;
            Workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with { CountdownStatus = CountdownStatusFilter.Expired });
            WindowValidationInput.Pump(window.Dispatcher);
            var filterChangeRebuilt =
                window.CountdownRowRebuildGenerationForValidation > generation &&
                !WindowScenarioAccess.HasMainCountdownRow(window, record.Id);
            Workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
            WindowValidationInput.Pump(window.Dispatcher);

            generation = window.CountdownRowRebuildGenerationForValidation;
            // 探针开头已切到秒精度，这里换到分钟精度触发签名变化。
            var precisionSaved = Workspace.Apply(new SavePreferencesChange(
                "Minute",
                originalPreferences.MonthlySalary,
                originalPreferences.WorkStart,
                originalPreferences.WorkEnd)).Succeeded;
            WindowValidationInput.Pump(window.Dispatcher);
            var precisionChangeRebuilt =
                precisionSaved && window.CountdownRowRebuildGenerationForValidation > generation;

            generation = window.CountdownRowRebuildGenerationForValidation;
            window.UpdateTime(ChinaStandardTime.ToBeijingTime(dueUtc.AddSeconds(1)));
            WindowValidationInput.Pump(window.Dispatcher);
            var expiryChangeRebuilt = window.CountdownRowRebuildGenerationForValidation > generation;
            var expiryBackgroundFlipped =
                WindowScenarioAccess.HasMainCountdownRow(window, record.Id) &&
                WindowScenarioAccess.FindMainCountdownRow(window, record.Id) is { } rowAfter &&
                !ReferenceEquals(rowBefore, rowAfter) &&
                rowAfter is Border expiredCard &&
                ReferenceEquals(expiredCard.Background, window.FindResource("MainCoastExpiredBrush"));
            var expiryRemainingTextFlipped =
                window.CountdownRemainingTextsForValidation.TryGetValue(record.Id, out var textAfter) &&
                !ReferenceEquals(textBefore, textAfter) &&
                // #148：到期剩余文字不用删除红；该记录是首行主项，到期后回落主项数字色。
                ReferenceEquals(textAfter.Foreground, window.FindResource("PrimaryCountdownNumberBrush"));
            return new CountdownIncrementalRefreshProbe(
                ordinaryIdentityPreserved,
                countdownSecondsSwitchWithoutAnimation,
                focusPreserved,
                nonZeroScrollPreserved,
                pointerStatePreserved,
                collectionChangeRebuilt,
                filterChangeRebuilt,
                precisionChangeRebuilt,
                expiryChangeRebuilt,
                expiryBackgroundFlipped,
                expiryRemainingTextFlipped,
                Math.Round(offsetBefore, 2),
                Math.Round(scrollOffsetAfterTick, 2),
                Math.Round(scrollableHeightBefore, 2));
        }
        finally
        {
            if (originalOpacity is { } restoredOpacity)
            {
                window.Opacity = restoredOpacity;
            }

            Mouse.Capture(null);
            Workspace.ApplyFilter(originalFilter);
            Workspace.Apply(new SavePreferencesChange(
                originalPreferences.DisplayPrecision,
                originalPreferences.MonthlySalary,
                originalPreferences.WorkStart,
                originalPreferences.WorkEnd));
            foreach (var temporaryId in temporaryIds.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                Workspace.Apply(new DeleteCountdownChange(temporaryId));
            }

            ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    // #148：倒计时列表可读性探针——「超期待！」排他、到期文字对比、分格几何与表格数字格式。
    // #151：倒计时编辑合同——字段级错误贴字段并聚焦首个无效控件、唯一错误行不裁切、
    // 偏好错误下移到字段下方、主次按钮角色（每页一枚实心主行动 + 珊瑚次级实心）、
    // 白纸输入面、独立选区高亮、状态条表面错误对比、提醒规则选中圆点非文本对比、排版/间距 token。
    internal CountdownEditingScenarios ProbeCountdownEditingScenarios()
    {
        var originalWorkspace = window.CurrentWorkspace;
        var originalName = window.CountdownName.Text;
        var originalDate = window.CountdownDate.SelectedDate;
        var originalTime = window.CountdownTime.Text;
        var originalSalary = window.MonthlySalary.Text;
        var originalWorkStart = window.WorkStart.Text;
        var originalWorkEnd = window.WorkEnd.Text;
        try
        {
            ShowWorkspace(WorkspaceKind.Countdowns);
            WindowValidationInput.Pump(window.Dispatcher);
            // 焦点断言前置条件：与悬浮窗 DatePicker 探针同一口径，先激活本窗口再模拟提交。
            window.Activate();
            WindowValidationInput.Pump(window.Dispatcher);
            window.ResetCountdownEditor();
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();

            // —— 倒计时字段错误：名称与截止日期按字段拆开，聚焦第一个无效控件（名称优先）。
            window.CountdownName.Text = string.Empty;
            window.CountdownDate.SelectedDate = null;
            WindowValidationInput.Pump(window.Dispatcher);
            window.SaveCountdownButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var fieldErrorsAtSource =
                window.CountdownNameError.Visibility == Visibility.Visible &&
                window.CountdownDateError.Visibility == Visibility.Visible &&
                string.Equals(window.CountdownNameError.Text, "请先填写倒计时名称。", StringComparison.Ordinal) &&
                string.Equals(window.CountdownDateError.Text, "请选择截止日期。", StringComparison.Ordinal) &&
                string.Equals(window.CountdownMessage.Text, window.CountdownNameError.Text, StringComparison.Ordinal) &&
                window.CountdownName.IsKeyboardFocusWithin &&
                EditingValidationErrorIsAccessible(window.CountdownNameError, window.CountdownName) &&
                EditingValidationErrorIsAccessible(window.CountdownDateError, window.CountdownDate);

            // 仅日期无效时再次提交：聚焦唯一无效控件（截止日期）。
            window.CountdownName.Text = "倒计时编辑探针";
            WindowValidationInput.Pump(window.Dispatcher);
            window.SaveCountdownButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var dateOnlyFocusesDate =
                window.CountdownNameError.Visibility == Visibility.Collapsed &&
                window.CountdownDateError.Visibility == Visibility.Visible &&
                window.CountdownDate.IsKeyboardFocusWithin;

            // —— 唯一错误行不再固定高度裁切或省略（MaxHeight 默认为正无穷）。
            var singleErrorRowNotClipped =
                double.IsPositiveInfinity(window.CountdownMessage.MaxHeight) &&
                window.CountdownMessage.TextTrimming == TextTrimming.None &&
                window.CountdownMessage.TextWrapping == TextWrapping.Wrap;

            // —— 字段值修正后错误立即清除。
            window.CountdownDate.SelectedDate = Workspace.Snapshot.BeijingNow.Date;
            WindowValidationInput.Pump(window.Dispatcher);
            var countdownFieldErrorsClear =
                window.CountdownNameError.Visibility == Visibility.Collapsed &&
                window.CountdownDateError.Visibility == Visibility.Collapsed &&
                string.IsNullOrEmpty(window.CountdownMessage.Text);

            // —— 偏好错误出现在对应字段下方并聚焦；错误态错误字落在状态条表面上（见下）。
            // 前序场景可能留下已打开的设置弹层；直接点击 toggle 会启动退出动画，
            // 使字段探针偶然测到正在消失的表面。先完成 fixture 清理，再真实打开。
            WindowValidationInput.ClosePopupForCleanup(window.PreferencesPopup);
            window.Activate();
            Keyboard.Focus(window.PreferencesButton);
            window.PreferencesButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            if (!window.PreferencesPopup.IsOpen || PopupMotionBehavior.IsClosing(window.PreferencesPopup) ||
                !window.DisplayPrecision.IsKeyboardFocusWithin)
                throw new InvalidOperationException("偏好字段探针必须先真实打开设置弹层并聚焦首项。");
            window.MonthlySalary.Text = "not-a-number";
            window.SavePreferencesButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var salaryErrorBelowField =
                window.PreferencesPopup.IsOpen && !PopupMotionBehavior.IsClosing(window.PreferencesPopup) && window.MonthlySalaryError.IsVisible &&
                window.MonthlySalaryError.Visibility == Visibility.Visible &&
                string.Equals(window.MonthlySalaryError.Text, "月薪格式无效。", StringComparison.Ordinal) &&
                window.MonthlySalary.IsKeyboardFocusWithin &&
                window.MonthlySalaryError.TranslatePoint(new Point(), window.CountdownPreferencesSurface).Y >=
                    window.MonthlySalary.TranslatePoint(new Point(0, window.MonthlySalary.ActualHeight), window.CountdownPreferencesSurface).Y - 0.5 &&
                EditingValidationErrorIsAccessible(window.MonthlySalaryError, window.MonthlySalary) &&
                string.Equals(window.StatusText.Text, "月薪格式无效。", StringComparison.Ordinal);
            if (!salaryErrorBelowField)
                Console.Error.WriteLine($"PREFERENCE_FIELD_DIAGNOSTIC salary: popup={window.PreferencesPopup.IsOpen}; visible={window.MonthlySalaryError.IsVisible}; text={window.MonthlySalaryError.Text}; focused={window.MonthlySalary.IsKeyboardFocusWithin}; current={Keyboard.FocusedElement}; errorY={window.MonthlySalaryError.TranslatePoint(new Point(), window.CountdownPreferencesSurface).Y}; fieldBottom={window.MonthlySalary.TranslatePoint(new Point(0, window.MonthlySalary.ActualHeight), window.CountdownPreferencesSurface).Y}; accessible={EditingValidationErrorIsAccessible(window.MonthlySalaryError, window.MonthlySalary)}; status={window.StatusText.Text}");

            // 月薪先恢复合法值，让校验推进到上班时间字段（镜像真实逐字段提交顺序）。
            window.MonthlySalary.Text = "8000";
            window.WorkStart.Text = "9点";
            window.SavePreferencesButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var workStartErrorBelowField =
                window.PreferencesPopup.IsOpen && !PopupMotionBehavior.IsClosing(window.PreferencesPopup) && window.WorkStartError.IsVisible &&
                window.MonthlySalaryError.Visibility == Visibility.Collapsed &&
                window.WorkStartError.Visibility == Visibility.Visible &&
                string.Equals(window.WorkStartError.Text, "上班时间请使用 HH:mm。", StringComparison.Ordinal) &&
                window.WorkStart.IsKeyboardFocusWithin &&
                window.WorkStartError.TranslatePoint(new Point(), window.CountdownPreferencesSurface).Y >=
                    window.WorkStart.TranslatePoint(new Point(0, window.WorkStart.ActualHeight), window.CountdownPreferencesSurface).Y - 0.5;
            if (!workStartErrorBelowField)
                Console.Error.WriteLine($"PREFERENCE_FIELD_DIAGNOSTIC workStart: popup={window.PreferencesPopup.IsOpen}; salaryError={window.MonthlySalaryError.Visibility}; visible={window.WorkStartError.IsVisible}; text={window.WorkStartError.Text}; focused={window.WorkStart.IsKeyboardFocusWithin}; current={Keyboard.FocusedElement}; errorY={window.WorkStartError.TranslatePoint(new Point(), window.CountdownPreferencesSurface).Y}; fieldBottom={window.WorkStart.TranslatePoint(new Point(0, window.WorkStart.ActualHeight), window.CountdownPreferencesSurface).Y}");

            // 修正前先取样真实错误画刷；修正后的状态栏允许恢复静默/筛选摘要（#364）。
            var statusErrorForeground = window.StatusText.Foreground;

            // —— 偏好字段修正后错误清除（不保存，避免写入偏好）。
            window.WorkStart.Text = "09:00";
            WindowValidationInput.Pump(window.Dispatcher);
            var preferenceErrorsClear =
                window.WorkStartError.Visibility == Visibility.Collapsed;

            // —— 主次按钮角色：倒计时页唯一实心主行动是「＋ 添加倒计时」；
            WindowValidationInput.ClosePopupForCleanup(window.PreferencesPopup);
            // #362「保存设置」升级为暖珊瑚玫瑰主行动；「取消」保留暖奶油软胶囊次级角色。
            var primaryButtons = VisualDescendants<Button>(window.CountdownWorkspaceBody)
                .Where(button => ReferenceEquals(button.Background, window.FindResource("MainActionGradientBrush")))
                .ToArray();
            var primarySecondaryRolesDistinct =
                primaryButtons.Length == 1 &&
                ReferenceEquals(primaryButtons[0], window.SaveCountdownButton) &&
                ReferenceEquals(window.SavePreferencesButton.Background, window.FindResource("MainActionGradientBrush")) &&
                ReferenceEquals(window.SavePreferencesButton.BorderBrush, window.FindResource("MainActionBrush")) &&
                ReferenceEquals(window.SavePreferencesButton.Foreground, window.FindResource("MainActionTextBrush")) &&
                ReferenceEquals(window.CancelPreferencesButton.Background, window.FindResource("SecondaryCapsuleBrush")) &&
                ReferenceEquals(window.CancelPreferencesButton.BorderBrush, window.FindResource("SecondaryCapsuleBorderBrush")) &&
                ReferenceEquals(window.CancelPreferencesButton.Foreground, window.FindResource("InkBrush")) &&
                ApplicationTheme.MeetsContrast(
                    (Color)window.FindResource("SecondaryCapsuleColor"),
                    (Color)window.FindResource("InkColor"),
                    7) &&
                ReferenceEquals(window.SaveNoteButton.Background, window.FindResource("MainActionGradientBrush"));

            // #357 输入控件由外层 Surface 承接纯白 InputSlotBrush，内部文本框与箭头按钮保持透明不遮挡。
            window.CountdownDate.ApplyTemplate();
            var dateSurface = window.CountdownDate.Template.FindName("Surface", window.CountdownDate) as Border;
            var dateTextBox = window.CountdownDate.Template.FindName("PART_TextBox", window.CountdownDate)
                as System.Windows.Controls.Primitives.DatePickerTextBox;
            var dateButton = window.CountdownDate.Template.FindName("PART_Button", window.CountdownDate) as Button;
            var inputSurfacesWhitePaper =
                ReferenceEquals(window.CountdownName.Background, window.FindResource("InputSlotBrush")) &&
                ReferenceEquals(window.MonthlySalary.Background, window.FindResource("InputSlotBrush")) &&
                ReferenceEquals(window.CountdownTime.Background, window.FindResource("InputSlotBrush")) &&
                ReferenceEquals(window.DisplayPrecision.Background, window.FindResource("InputSlotBrush")) &&
                ReferenceEquals(window.CountdownDate.Background, window.FindResource("InputSlotBrush")) &&
                dateSurface is not null &&
                ReferenceEquals(dateSurface.Background, window.FindResource("InputSlotBrush")) &&
                dateTextBox is not null &&
                dateTextBox.Background is SolidColorBrush { Color.A: 0 } &&
                dateButton is not null &&
                dateButton.Background is SolidColorBrush { Color.A: 0 } &&
                !((Color)window.FindResource("InputSlotColor")).Equals((Color)window.FindResource("BackgroundColor"));

            // —— 文本选区高亮：独立语义色（不得复用 PeachLine 结构线色）且 0.4 合成肉眼可辨。
            var selectionBrush = window.CountdownName.SelectionBrush;
            var selectionIsIndependent =
                selectionBrush is SolidColorBrush selectionSolid &&
                ReferenceEquals(selectionBrush, window.FindResource("SelectionBrush")) &&
                selectionSolid.Color != (Color)window.FindResource("PeachLineColor");
            var selectionHighlightDistinct = false;
            if (selectionIsIndependent)
            {
                var panelColor = (Color)window.FindResource("PanelColor");
                var blended = selectionBrush is SolidColorBrush solid
                    ? Color.FromRgb(
                        (byte)Math.Round((0.4 * solid.Color.R) + (0.6 * panelColor.R)),
                        (byte)Math.Round((0.4 * solid.Color.G) + (0.6 * panelColor.G)),
                        (byte)Math.Round((0.4 * solid.Color.B) + (0.6 * panelColor.B)))
                    : panelColor;
                var maxChannelDelta = new[]
                {
                    Math.Abs(blended.R - panelColor.R),
                    Math.Abs(blended.G - panelColor.G),
                    Math.Abs(blended.B - panelColor.B)
                }.Max();
                selectionHighlightDistinct = maxChannelDelta >= 24;
            }

            // —— 状态条表面 + 错误字对比：状态栏消费 StatusBarBrush 表面；
            // 错误态 StatusText 前景为 DangerBrush 且对状态条表面 ≥ 4.5（不达标应改更深文字色）。
            var statusBarSurface = window.FindName("MainStatusBarSurface") as Border;
            var statusBarSurfaceErrorContrast =
                statusBarSurface is not null &&
                ReferenceEquals(statusBarSurface.Background, window.FindResource("StatusBarBrush")) &&
                ReferenceEquals(statusBarSurface.BorderBrush, window.FindResource("PeachLineBrush")) &&
                ReferenceEquals(statusErrorForeground, window.FindResource("DangerBrush")) &&
                ApplicationTheme.MeetsContrast(
                    (Color)window.FindResource("StatusBarColor"),
                    (Color)window.FindResource("DangerColor"),
                    4.5);

            if (!statusBarSurfaceErrorContrast)
                Console.Error.WriteLine($"STATUS_BAR_ERROR_CONTRAST_DIAGNOSTIC: text='{window.StatusText.Text}'; foreground={window.StatusText.Foreground}; danger={window.FindResource("DangerBrush")}; surface={statusBarSurface?.Background}; border={statusBarSurface?.BorderBrush}");

            // —— 提醒规则选中圆点/描边：焦点·强调轨语义色 ActiveBrush，对编辑卡画布 ≥ 3:1。
            window.CountdownReminderNoRadio.ApplyTemplate();
            var radioDot = window.CountdownReminderNoRadio.Template.FindName("Dot", window.CountdownReminderNoRadio) as Ellipse;
            var radioRing = window.CountdownReminderNoRadio.Template.FindName("Ring", window.CountdownReminderNoRadio) as Ellipse;
            var editorSurfaceColor = window.CountdownEditorSurface.Background is SolidColorBrush surfaceBrush
                ? surfaceBrush.Color
                : (Color?)null;
            var reminderRadioSelectedContrast =
                window.CountdownReminderNoRadio.IsChecked == true &&
                radioDot is not null &&
                radioRing is not null &&
                radioDot.Visibility == Visibility.Visible &&
                ReferenceEquals(radioDot.Fill, window.FindResource("ActiveBrush")) &&
                ReferenceEquals(radioRing.Stroke, window.FindResource("ActiveBrush")) &&
                editorSurfaceColor is not null &&
                ApplicationTheme.MeetsContrast(editorSurfaceColor.Value, (Color)window.FindResource("ActiveColor"), 3.0);

            // —— 排版/间距 token：区块标题落 TypeH2（管理窗整体降一档）；字段行距/错误行距消费间距 token 值。
            var blockTitleType = (double)window.FindResource("TypeH2FontSize");
            var spacingUnit = (double)window.FindResource("SpacingUnit");
            var spacingFieldRow = (double)window.FindResource("SpacingFieldRow");
            var editorTypographyTokens =
                Math.Abs(window.CountdownEditorTitle.FontSize - blockTitleType) <= 0.01 &&
                Math.Abs(window.CountdownPreferencesTitle.FontSize - blockTitleType) <= 0.01 &&
                // #251：标题到首个字段行的 SpacingFieldRow 挂在标题下沿，折叠新增态随标题收起。
                Math.Abs(window.CountdownEditorHeading.Margin.Bottom - spacingFieldRow) <= 0.01 &&
                window.MainCountdownNameDateRow.Margin.Top <= 0.01 &&
                Math.Abs(window.MainCountdownTimeTagRow.Margin.Top - spacingFieldRow) <= 0.01 &&
                Math.Abs(window.MainCountdownActionRow.Margin.Top - spacingFieldRow) <= 0.01 &&
                Math.Abs(window.CountdownMessage.Margin.Top - spacingUnit) <= 0.01 &&
                Math.Abs(window.CountdownNameError.Margin.Top - spacingUnit) <= 0.01 &&
                Math.Abs(window.MonthlySalaryError.Margin.Top - spacingUnit) <= 0.01;

            return new CountdownEditingScenarios(
                fieldErrorsAtSource && dateOnlyFocusesDate,
                countdownFieldErrorsClear,
                singleErrorRowNotClipped,
                salaryErrorBelowField && workStartErrorBelowField,
                preferenceErrorsClear,
                primarySecondaryRolesDistinct,
                inputSurfacesWhitePaper,
                selectionHighlightDistinct,
                statusBarSurfaceErrorContrast,
                reminderRadioSelectedContrast,
                editorTypographyTokens);
        }
        finally
        {
            window.CountdownName.Text = originalName;
            window.CountdownDate.SelectedDate = originalDate;
            window.CountdownTime.Text = originalTime;
            window.MonthlySalary.Text = originalSalary;
            window.WorkStart.Text = originalWorkStart;
            window.WorkEnd.Text = originalWorkEnd;
            window.CancelPreferences();
            UiAccessibility.Announce(window.CountdownMessage, string.Empty);
            window.ResetCountdownEditor();
            ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    // #151：字段错误可访问语义——错误行名称/帮助文本为完整消息，来源控件帮助文本指向错误。
    private static bool EditingValidationErrorIsAccessible(TextBlock field, Control source) =>
        !string.IsNullOrWhiteSpace(field.Text) &&
        string.Equals(AutomationProperties.GetName(field), field.Text, StringComparison.Ordinal) &&
        string.Equals(AutomationProperties.GetHelpText(field), field.Text, StringComparison.Ordinal) &&
        string.Equals(AutomationProperties.GetHelpText(source), field.Text, StringComparison.Ordinal) &&
        AutomationProperties.GetLiveSetting(field) == AutomationLiveSetting.Polite;


    private List<string>? AddCountdownReadabilityFixtureRecords(DateTimeOffset nowUtc)
    {
        var temporaryIds = new List<string>();
        foreach (var (name, targetUtc) in new[]
                 {
                     ("验证倒计时可读-主项", nowUtc.AddDays(1)),
                     ("验证倒计时可读-次项", nowUtc.AddDays(2)),
                     ("验证倒计时可读-到期主项", nowUtc.AddDays(-1)),
                     ("验证倒计时可读-到期次项", nowUtc.AddDays(-2))
                 })
        {
            var result = Workspace.Apply(new SaveCountdownChange(
                null,
                name,
                targetUtc,
                Array.Empty<string>()));
            if (!result.Succeeded)
            {
                foreach (var temporaryId in temporaryIds)
                {
                    Workspace.Apply(new DeleteCountdownChange(temporaryId));
                }

                return null;
            }

            temporaryIds.Add(Workspace.Snapshot.Settings.Countdowns
                .Single(item => string.Equals(item.Name, name, StringComparison.Ordinal)).Id);
        }

        return temporaryIds;
    }

    private MainCountdownReadabilityScenarios ProbeCountdownReadabilityScenarios()
    {
        var originalWorkspace = window.CurrentWorkspace;
        var originalFilter = Workspace.Snapshot.Filter;
        var temporaryIds = new List<string>();
        try
        {
            ShowWorkspace(WorkspaceKind.Countdowns);
            var nowUtc = Workspace.Snapshot.UtcNow;
            // 主项/次项各一条进行中条目供徽章与分格几何检查；再各一条过去截止条目供到期对比检查。
            // 会话层允许保存 0 规则的过去截止倒计时（编辑器 UI 才限制未来），全程使用真实时钟。
            var addedRecordIds = AddCountdownReadabilityFixtureRecords(nowUtc);
            if (addedRecordIds is null)
            {
                return MainCountdownReadabilityScenarios.Failed;
            }

            temporaryIds.AddRange(addedRecordIds);

            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();

            // 「超期待！」只挂距离下班；管理窗口没有距离下班条目，任何列表行都不得携带徽章。
            // 列表必须确有行渲染，排除空列表下的空洞真。
            var rowsRendered = window.CountdownRows.Children.Count > 0;
            var encourageBadgeAbsent = rowsRendered && !VisualDescendants<TextBlock>(window.CountdownRows)
                .Any(text => string.Equals(text.Text, "超期待！", StringComparison.Ordinal));

            // 主项/次项分格与悬浮窗同一套竖长口径（约 2:3、单位在块外、单位字不小于辅助下限档）。
            var blocks = CountdownBlocksFollowWarmPaperContract();

            // 「已到期」筛选下：首行到期主项回落主项数字色，其余到期次项回落正文色，
            // 「已到期」文案保留，卡底为到期弱化底。
            Workspace.ApplyFilter(originalFilter with { CountdownStatus = CountdownStatusFilter.Expired });
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var expiredRows = window.CountdownRows.Children.OfType<Border>().ToArray();
            var expiredBrush = window.FindResource("MainCoastExpiredBrush");
            var numberBrush = window.FindResource("PrimaryCountdownNumberBrush");
            var bodyBrush = window.FindResource("BodyBrush");
            var expiredPairs = expiredRows
                .Select((card, index) => (card, isPrimary: index == 0))
                .SelectMany(pair => CountdownBlocksFallbackTexts(pair.card)
                    .Select(text => (text, pair.isPrimary)))
                .ToArray();
            var expiredCardBackgroundsMatch = expiredRows.Length >= 2 &&
                expiredRows.All(card => ReferenceEquals(card.Background, expiredBrush));
            var expiredFallbackTextsPresent = expiredRows.Length >= 2 &&
                expiredRows.All(card => CountdownBlocksFallbackTexts(card).Any());
            var expiredPrimaryUsesNumberColor = expiredPairs
                .Where(pair => pair.isPrimary)
                .All(pair =>
                    string.Equals(pair.text.Text, "已到期", StringComparison.Ordinal) &&
                    ReferenceEquals(pair.text.Foreground, numberBrush));
            var expiredSecondaryUsesBodyColor = expiredPairs
                .Where(pair => !pair.isPrimary)
                .All(pair =>
                    string.Equals(pair.text.Text, "已到期", StringComparison.Ordinal) &&
                    ReferenceEquals(pair.text.Foreground, bodyBrush));
            Workspace.ApplyFilter(originalFilter);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();

            // 北京时间时钟使用表格数字；月薪输入与「今日已赚」同一套本地数字格式。
            var numericTextsMatchContract =
                Typography.GetNumeralAlignment(window.NowText) == FontNumeralAlignment.Tabular &&
                decimal.TryParse(
                    window.MonthlySalary.Text,
                    NumberStyles.Number,
                    CultureInfo.CurrentCulture,
                    out var salaryValue) &&
                string.Equals(
                    window.MonthlySalary.Text,
                    salaryValue.ToString("N2", CultureInfo.CurrentCulture),
                    StringComparison.Ordinal);

            return new MainCountdownReadabilityScenarios(
                encourageBadgeAbsent,
                expiredCardBackgroundsMatch,
                expiredFallbackTextsPresent,
                expiredPrimaryUsesNumberColor,
                expiredSecondaryUsesBodyColor,
                blocks.PairCountValid,
                blocks.VerticalRatioMatches,
                blocks.GapMatches,
                blocks.UnitOutsideAndColored,
                blocks.ValueBrushAndFamily,
                numericTextsMatchContract);
        }
        finally
        {
            Workspace.ApplyFilter(originalFilter);
            foreach (var temporaryId in temporaryIds.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                Workspace.Apply(new DeleteCountdownChange(temporaryId));
            }

            window.UpdateTime(ChinaStandardTime.ToBeijingTime(Workspace.Snapshot.UtcNow));
            ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    internal bool RunCountdownBlocksGeometryFixture()
    {
        var originalWorkspace = window.CurrentWorkspace;
        var temporaryIds = new List<string>();
        try
        {
            ShowWorkspace(WorkspaceKind.Countdowns);
            var addedRecordIds = AddCountdownReadabilityFixtureRecords(Workspace.Snapshot.UtcNow);
            if (addedRecordIds is null)
            {
                return false;
            }

            temporaryIds.AddRange(addedRecordIds);
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
            var blocks = CountdownBlocksFollowWarmPaperContract();
            return blocks.PairCountValid &&
                blocks.VerticalRatioMatches &&
                blocks.GapMatches &&
                blocks.UnitOutsideAndColored &&
                blocks.ValueBrushAndFamily;
        }
        finally
        {
            foreach (var temporaryId in temporaryIds.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                Workspace.Apply(new DeleteCountdownChange(temporaryId));
            }

            window.UpdateTime(ChinaStandardTime.ToBeijingTime(Workspace.Snapshot.UtcNow));
            ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    private MainCountdownBlocksProbeResult CountdownBlocksFollowWarmPaperContract()
    {
        var numberBrush = window.FindResource("EnamelRoseBrush");
        var inkBrush = window.FindResource("InkBrush");
        var mutedBrush = window.FindResource("MutedBrush");
        var cards = window.CountdownRows.Children.OfType<Border>().ToArray();
        var result = new MainCountdownBlocksProbeResult();
        if (cards.Length == 0)
        {
            return result;
        }

        result.PairCountValid = true;
        foreach (var card in cards)
        {
            foreach (var surface in VisualDescendants<Grid>(card)
                         .Where(grid => Math.Abs(grid.Width - CountdownRemainingColumnWidth) <= 0.01))
            {
                var pairPanels = VisualDescendants<StackPanel>(surface)
                    .Where(panel => panel.Children.Count == 2 &&
                        panel.Children[0] is Border &&
                        panel.Children[1] is TextBlock)
                    .ToArray();
                if (pairPanels.Length == 0)
                {
                    continue;
                }

                // 显示精度决定对数（天=1 … 秒=4）；几何合同逐对成立。
                if (pairPanels.Length > 4)
                {
                    result.PairCountValid = false;
                    continue;
                }

                for (var index = 0; index < pairPanels.Length; index++)
                {
                    var block = (Border)pairPanels[index].Children[0];
                    var unit = (TextBlock)pairPanels[index].Children[1];
                    if (block.Child is not TextBlock value)
                    {
                        result.PairCountValid = false;
                        continue;
                    }

                    var isPrimary = ReferenceEquals(card.Background, window.FindResource("MainPrimaryCountdownGradientBrush"));
                    if (block.Background is not SolidColorBrush { Color.A: 0 })
                    {
                        result.PairCountValid = false;
                        continue;
                    }

                    // 主项 38×57、次项 34×36 的透明数字槽。长数值可加宽，不压单位字。
                    var expectedBaseWidth = isPrimary ? 38 : 34;
                    var expectedHeight = isPrimary ? 57 : 36;
                    var expectedRadius = expectedBaseWidth / 4.0;
                    if (Math.Abs(block.Height - expectedHeight) > 0.01 ||
                        block.MinWidth < expectedBaseWidth - 0.01 ||
                        Math.Abs(block.CornerRadius.TopLeft - expectedRadius) > 0.01)
                    {
                        result.VerticalRatioMatches = false;
                    }

                    // Four primary blocks keep their 38 DIP width and 20 DIP
                    // digits by taking the specified compact 4 DIP gap.
                    var expectedGap = isPrimary && pairPanels.Length == 4 ? 4 : 10;
                    var expectedMargin = index == 0
                        ? new Thickness(0)
                        : new Thickness(expectedGap, 0, 0, 0);
                    if (pairPanels[index].Margin != expectedMargin)
                    {
                        result.GapMatches = false;
                    }

                    if (!ReferenceEquals(unit.Foreground, mutedBrush) ||
                        unit.FontSize < CountdownRemainingUnitFontSize - 0.01 ||
                        unit.FontFamily.Source.Contains("Bahnschrift", StringComparison.Ordinal) ||
                        !ReferenceEquals(unit.Parent, pairPanels[index]) ||
                        ReferenceEquals(unit, block.Child))
                    {
                        result.UnitOutsideAndColored = false;
                    }

                    var expectedValueBrush = isPrimary && unit.Text == "秒" ? numberBrush : inkBrush;
                    if (!ReferenceEquals(value.Foreground, expectedValueBrush) ||
                        Typography.GetNumeralAlignment(value) != FontNumeralAlignment.Tabular ||
                        !value.FontFamily.Source.Contains("Bahnschrift", StringComparison.Ordinal))
                    {
                        result.ValueBrushAndFamily = false;
                    }
                }
            }
        }

        return result;
    }

    private IEnumerable<TextBlock> CountdownBlocksFallbackTexts(Border card) =>
        VisualDescendants<Grid>(card)
            .Where(grid => Math.Abs(grid.Width - CountdownRemainingColumnWidth) <= 0.01)
            .SelectMany(surface => VisualDescendants<TextBlock>(surface))
            .Where(text => string.Equals(text.Text, "已到期", StringComparison.Ordinal));

    private static T? FindVisualParent<T>(DependencyObject? child)
        where T : DependencyObject
    {
        while (child is not null)
        {
            child = VisualTreeHelper.GetParent(child);
            if (child is T match)
            {
                return match;
            }
        }

        return null;
    }

    private IReadOnlyList<MainCountdownRemainingMeasurement> ProbeCountdownRemainingSamples()
    {
        var originalPreferences = Workspace.Snapshot.Settings.Preferences;
        var originalWorkspace = window.CurrentWorkspace;
        var originalFilter = Workspace.Snapshot.Filter;
        var temporaryIds = new List<string>();
        string? sampleTagId = null;
        try
        {
            ShowWorkspace(WorkspaceKind.Countdowns);
            sampleTagId = Workspace.Apply(new CreateTagChange("倒计时字号验证", null)).CreatedTag?.Id;
            if (sampleTagId is null)
            {
                return Array.Empty<MainCountdownRemainingMeasurement>();
            }
            var sampleTags = new[] { sampleTagId };
            Workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with { SelectedTagIds = sampleTags });
            var snapshot = Workspace.Snapshot;
            var nowUtc = snapshot.UtcNow;
            var ordinaryName = "验证主窗口倒计时";
            var ordinaryResult = Workspace.Apply(new SaveCountdownChange(
                null,
                ordinaryName,
                nowUtc.AddDays(4).AddHours(13).AddMinutes(18).AddSeconds(59),
                sampleTags));
            if (ordinaryResult.Succeeded)
            {
                var added = Workspace.Snapshot.Settings.Countdowns
                    .FirstOrDefault(record => string.Equals(record.Name, ordinaryName, StringComparison.Ordinal));
                if (added is not null)
                {
                    temporaryIds.Add(added.Id);
                }
            }

            var longName = "验证主窗口超长天数倒计时";
            var longResult = Workspace.Apply(new SaveCountdownChange(
                null,
                longName,
                nowUtc.AddDays(2_000_000),
                sampleTags));
            if (longResult.Succeeded)
            {
                var added = Workspace.Snapshot.Settings.Countdowns
                    .FirstOrDefault(record => string.Equals(record.Name, longName, StringComparison.Ordinal));
                if (added is not null)
                {
                    temporaryIds.Add(added.Id);
                }
            }

            var samples = new List<MainCountdownRemainingMeasurement>();
            foreach (var precision in new[] { "Day", "Hour", "Minute", "Second" })
            {
                var saved = Workspace.Apply(new SavePreferencesChange(
                    precision,
                    originalPreferences.MonthlySalary,
                    originalPreferences.WorkStart,
                    originalPreferences.WorkEnd)).Succeeded;
                WindowValidationInput.Pump(window.Dispatcher);
                var sampleNowUtc = Workspace.Snapshot.UtcNow;
                window.UpdateTime(ChinaStandardTime.ToBeijingTime(sampleNowUtc));
                window.UpdateLayout();
                var current = Workspace.Snapshot;
                var record = current.Settings.Countdowns.FirstOrDefault(item =>
                    temporaryIds.Contains(item.Id, StringComparer.OrdinalIgnoreCase) &&
                    string.Equals(item.Name, ordinaryName, StringComparison.Ordinal));
                if (record is null)
                {
                    continue;
                }
                if (!window.CountdownRemainingTextsForValidation.TryGetValue(record.Id, out var text))
                {
                    continue;
                }

                var expected = CountdownFormatting.FormatRemaining(record.TargetUtc, sampleNowUtc, precision);
                samples.Add(CaptureMainCountdownRemaining(precision, record, expected, text, saved));
            }

            var longRecord = Workspace.Snapshot.Settings.Countdowns.FirstOrDefault(item =>
                string.Equals(item.Name, longName, StringComparison.Ordinal));
            if (longRecord is not null)
            {
                var longNowUtc = Workspace.Snapshot.UtcNow;
                window.UpdateTime(ChinaStandardTime.ToBeijingTime(longNowUtc));
                window.UpdateLayout();
                if (window.CountdownRemainingTextsForValidation.TryGetValue(longRecord.Id, out var longText))
                {
                    var expected = CountdownFormatting.FormatRemaining(longRecord.TargetUtc, longNowUtc, "Second");
                    samples.Add(CaptureMainCountdownRemaining("SecondLongDays", longRecord, expected, longText, longResult.Succeeded));
                }
            }

            var ordinaryRecord = Workspace.Snapshot.Settings.Countdowns.FirstOrDefault(item =>
                temporaryIds.Contains(item.Id, StringComparer.OrdinalIgnoreCase) && item.Name == ordinaryName);
            if (ordinaryRecord is not null)
            {
                var sampleNowUtc = Workspace.Snapshot.UtcNow;
                var targetUtc = sampleNowUtc.AddDays(999).AddHours(13).AddMinutes(18).AddSeconds(59);
                var saved = Workspace.Apply(new SaveCountdownChange(
                    ordinaryRecord.Id, ordinaryName, targetUtc, sampleTags)).Succeeded;
                WindowValidationInput.Pump(window.Dispatcher);
                window.UpdateTime(ChinaStandardTime.ToBeijingTime(sampleNowUtc));
                window.UpdateLayout();
                if (window.CountdownRemainingTextsForValidation.TryGetValue(ordinaryRecord.Id, out var text))
                {
                    samples.Add(CaptureMainCountdownRemaining("Second999Days", ordinaryRecord,
                        "999 天 13 小时 18 分钟 59 秒", text, saved));
                }
            }

            return samples;
        }
        finally
        {
            foreach (var id in temporaryIds.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                Workspace.Apply(new DeleteCountdownChange(id));
            }
            if (sampleTagId is not null)
            {
                Workspace.Apply(new DeleteTagChange(sampleTagId));
            }
            Workspace.Apply(new SavePreferencesChange(
                originalPreferences.DisplayPrecision,
                originalPreferences.MonthlySalary,
                originalPreferences.WorkStart,
                originalPreferences.WorkEnd));
            Workspace.ApplyFilter(originalFilter);
            ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    private static MainCountdownRemainingMeasurement CaptureMainCountdownRemaining(
        string precision,
        CountdownRecord record,
        string expected,
        TextBlock text,
        bool preferenceSaved)
    {
        var dpi = VisualTreeHelper.GetDpi(text);
        var formatted = new FormattedText(
            expected,
            CultureInfo.CurrentCulture,
            text.FlowDirection,
            new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch),
            text.FontSize,
            Brushes.Black,
            dpi.PixelsPerDip);
        var requiredWidth = formatted.WidthIncludingTrailingWhitespace +
            Math.Max(0, formatted.OverhangTrailing) + 2 / dpi.DpiScaleX;
        var columnWidth = (text.Parent as Grid)?.ColumnDefinitions.ElementAtOrDefault(1)?.Width.Value ?? 0;
        var actualColumnWidth = (text.Parent as Grid)?.ColumnDefinitions.ElementAtOrDefault(1)?.ActualWidth ?? 0;
        var host = text.Tag as MainCountdownBlocksHost;
        var pairs = host is null ? Array.Empty<StackPanel>() : VisualDescendants<StackPanel>(host.Surface)
            .Where(pair => pair.Children.Count == 2 && pair.Children[0] is Border { Child: TextBlock } &&
                pair.Children[1] is TextBlock).ToArray();
        var title = text.Parent is Grid layout ? VisualDescendants<TextBlock>(layout)
            .SingleOrDefault(candidate => candidate.Uid == "CountdownRowTitleText") : null;
        var values = pairs.Select(pair => (TextBlock)((Border)pair.Children[0]).Child).ToArray();
        var renderedBlocks = string.Join(" ", pairs.SelectMany(pair => new[]
            { ((TextBlock)((Border)pair.Children[0]).Child).Text, ((TextBlock)pair.Children[1]).Text }));
        var blocksFit = host is not null && pairs.Length > 0 && pairs.All(pair =>
        {
            var bounds = pair.TransformToAncestor(host.Surface).TransformBounds(new Rect(pair.RenderSize));
            return bounds.Left >= -0.5 && bounds.Right <= host.Surface.ActualWidth + 0.5;
        }) && values.All(value =>
        {
            var bounds = value.TransformToAncestor(host.Surface).TransformBounds(new Rect(value.RenderSize));
            var glyphs = new FormattedText(value.Text, CultureInfo.CurrentCulture, value.FlowDirection,
                new Typeface(value.FontFamily, value.FontStyle, value.FontWeight, value.FontStretch),
                value.FontSize, Brushes.Black, dpi.PixelsPerDip);
            return value.IsVisible && value.TextWrapping == TextWrapping.NoWrap && value.TextTrimming == TextTrimming.None &&
                glyphs.WidthIncludingTrailingWhitespace + Math.Max(0, glyphs.OverhangTrailing) <= value.ActualWidth + 0.5 &&
                glyphs.Height <= value.ActualHeight + 0.5 && bounds.Left >= -0.5 && bounds.Right <= host.Surface.ActualWidth + 0.5;
        });
        return new MainCountdownRemainingMeasurement(
            precision,
            record.Name,
            expected,
            text.Text,
            Math.Round(columnWidth, 2),
            Math.Round(actualColumnWidth, 2),
            Math.Round(text.ActualWidth, 2),
            Math.Round(requiredWidth, 2),
            Math.Round(text.FontSize, 2),
            text.TextAlignment == TextAlignment.Right && text.HorizontalAlignment == HorizontalAlignment.Stretch,
            text.TextWrapping == TextWrapping.NoWrap && text.TextTrimming == TextTrimming.None,
            requiredWidth <= text.ActualWidth + 0.5 && !text.Text.Contains('\n') && !text.Text.Contains('\r') && !text.Text.Contains('…'),
            text.Typography.NumeralAlignment == FontNumeralAlignment.Tabular,
            preferenceSaved,
            host?.IsPrimary == true,
            values.FirstOrDefault()?.FontSize ?? 0,
            title?.FontSize ?? 0,
            renderedBlocks,
            blocksFit);
    }

    private Rect ValidationBounds(FrameworkElement element) =>
        element.TransformToAncestor(window).TransformBounds(
            new Rect(new Point(0, 0), element.RenderSize));

    // #240：按现有排版与适配算法为同一结构化投影新建一组分格，供就地更新后的几何对照。
    internal static Grid BuildCountdownBlocks(MainWindow main, RemainingProjection remaining, bool isPrimary)
    {
        var host = new MainCountdownBlocksHost
        {
            Surface = new Grid
            {
                Width = CountdownRemainingColumnWidth,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            },
            IsPrimary = isPrimary
        };
        MainCountdownBlockRenderer.Render(main, host, remaining);
        return host.Surface;
    }

    internal Grid BuildCountdownBlocksForValidation(RemainingProjection remaining, bool isPrimary) =>
        BuildCountdownBlocks(window, remaining, isPrimary);

    // 焦点态证据要让时分秒下拉框与提醒单选也进 Tab 路径。
    internal void ExpandCountdownEditorForValidation() => window.SetCountdownEditorExpanded(true);

    // #253：箭头行为探针沿真实展开按钮接线取入口，不新增按名查找。
    internal Button CountdownEditorDisclosureForValidation => window.CountdownEditorExpandButton;

    // #247：倒计时行实拍要把列表滚到底部；按字段取滚动区，不经按名查找。
    internal ScrollViewer CountdownListRegionForValidation => window.CountdownListRegion;

    // #249：便签卡几何探针与实拍要动列表、搜索、分段与批量操作栏；同样按字段取。
    internal NoteListValidationParts NoteListPartsForValidation => new(
        window.NotesListRegion,
        window.ActiveNoteRows,
        window.CompletedNoteRows,
        window.NoteSearch,
        window.CompletedNotesSegment,
        window.NoteBatchActions,
        window.SelectedNotesCount);

    // #250：共享表面圆角探针按 DESIGN.md §13.3 的角色取样：区块表面与弹层（Section）、条目卡（Card）、
    // 按钮、输入与分段（Control）、芯片与复选框（Chip）。按字段与模板部件取，不经按名查找；
    // 派生圆角（胶囊、数字色块、指示条、强调轨、徽章与装饰）不取样。
    internal IReadOnlyList<SurfaceRadiusSample> SharedSurfaceRadiiForValidation()
    {
        var samples = new List<SurfaceRadiusSample>();
        void Surface(string role, string element, object? candidate) =>
            samples.Add(new SurfaceRadiusSample(role, element, (candidate as Border)?.CornerRadius));
        void Part(string role, string element, Control control, string part)
        {
            control.ApplyTemplate();
            Surface(role, $"{element}.{part}", control.Template?.FindName(part, control));
        }

        Surface("Section", nameof(window.CountdownWorkspaceBackdrop), window.CountdownWorkspaceBackdrop);
        Surface("Section", nameof(window.CountdownEditorSurface), window.CountdownEditorSurface);
        Surface("Section", nameof(window.NoteEditorPanel), window.NoteEditorPanel);
        Surface("Section", nameof(window.NoteEditorSurface), window.NoteEditorSurface);
        Surface("Section", nameof(window.NotesListSurface), window.NotesListSurface);
        Surface("Section", nameof(window.MainStatusBarSurface), window.MainStatusBarSurface);
        Surface("Section", nameof(window.CountdownPreferencesSurface), window.CountdownPreferencesSurface);
        Surface("Section", "FilterPopup.Child", window.FilterPopup.Child);
        Surface("Section", "TagManagerPopup.Child", window.TagManagerPopup.Child);
        Surface("Section", "CountdownTags.Popup.Child", window.CountdownTags.Popup.Child);
        Surface("Section", "NoteTags.Popup.Child", window.NoteTags.Popup.Child);

        foreach (var card in window.CountdownRows.Children.OfType<Border>())
        {
            Surface("Card", "CountdownRows.Card", card);
        }

        foreach (var card in VisualDescendants<NoteSelectionCard>(window.ActiveNoteRows))
        {
            Surface("Card", "ActiveNoteRows.Card", card);
        }

        var tagIds = Workspace.Snapshot.Settings.Tags
            .Select(tag => tag.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var chip in VisualDescendants<Border>(window.CountdownRows)
                     .Concat(VisualDescendants<Border>(window.ActiveNoteRows))
                     .Where(border => tagIds.Contains(border.Uid)))
        {
            Surface("Chip", "TagChip", chip);
        }

        Part("Control", nameof(window.SaveCountdownButton), window.SaveCountdownButton, "FocusRing");
        Part("Control", nameof(window.SaveCountdownButton), window.SaveCountdownButton, "Surface");
        Part("Control", nameof(window.SaveNoteButton), window.SaveNoteButton, "Surface");
        Part("Control", nameof(window.SavePreferencesButton), window.SavePreferencesButton, "FocusRing");
        Part("Control", nameof(window.SavePreferencesButton), window.SavePreferencesButton, "Surface");
        Part("Control", nameof(window.FilterButton), window.FilterButton, "Surface");
        Part("Control", nameof(window.CountdownName), window.CountdownName, "Surface");
        Part("Control", nameof(window.CountdownReminderNoRadio), window.CountdownReminderNoRadio, "FocusRing");
        Surface("Control", "MainWorkspaceTabHost.Parent", window.MainWorkspaceTabHost.Parent);
        Surface("Control", "NotesSegmentHost.Parent", window.NotesSegmentHost.Parent);
        var disclosureStyle = window.MainContentProjection.TryFindResource("MainNoteDateDisclosureButton") as Style;
        foreach (var disclosure in VisualDescendants<Button>(window.ActiveNoteRows)
                     .Where(button => disclosureStyle is not null && ReferenceEquals(button.Style, disclosureStyle)))
        {
            Part("Control", "NoteDateDisclosure", disclosure, "FocusRing");
            Part("Control", "NoteDateDisclosure", disclosure, "Surface");
        }

        Part("Chip", nameof(window.TopmostCheck), window.TopmostCheck, "Box");
        var completionStyle = window.MainContentProjection.TryFindResource("MainNoteCompletionCheck") as Style;
        foreach (var completion in VisualDescendants<CheckBox>(window.ActiveNoteRows)
                     .Where(check => completionStyle is not null && ReferenceEquals(check.Style, completionStyle)))
        {
            Part("Chip", "NoteCompletionCheck", completion, "Box");
        }

        return samples;
    }

    // #250：共享表面实拍要走到真实的字段错误与设置错误，并打开各个弹层；按字段取，不经按名查找。
    internal MainSurfaceEvidenceParts SurfaceEvidencePartsForValidation => new(
        window.SaveCountdownButton,
        window.PreferencesPopup,
        window.FilterPopup,
        window.TagManagerPopup,
        window.CountdownTags);

    internal void ShowCountdownFieldErrorForValidation()
    {
        window.SetCountdownEditorExpanded(true);
        window.CountdownName.Text = string.Empty;
        window.SaveCountdownButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.Pump(window.Dispatcher);
    }

    // 与偏好字段探针同一入口：激活窗口后由设置按钮真实打开弹层，否则保存失败把焦点交回月薪框时
    // 非活动窗口上的 StaysOpen=False 弹层会丢失捕获并自行关闭。
    internal void ShowPreferencesSalaryErrorForValidation()
    {
        WindowValidationInput.ClosePopupForCleanup(window.PreferencesPopup);
        window.Activate();
        Keyboard.Focus(window.PreferencesButton);
        window.PreferencesButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.Pump(window.Dispatcher);
        window.MonthlySalary.Text = "-500";
        window.SavePreferencesButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.Pump(window.Dispatcher);
    }

    private NoteExerciseResult RunNoteAddExercise()
    {
        ShowWorkspace(WorkspaceKind.Notes);
        var initial = Workspace.Snapshot;
        var countBefore = initial.Settings.Notes.Count;
        var noteDate = initial.BeijingNow.AddDays(2).Date;
        var firstDueDay = initial.BeijingNow.AddDays(3);
        var firstDue = new DateTimeOffset(
            firstDueDay.Year,
            firstDueDay.Month,
            firstDueDay.Day,
            9,
            30,
            0,
            firstDueDay.Offset);
        window.NoteText.Text = "验证点击添加便签";
        WindowScenarioAccess.SetMainNoteReminderRules(window, Array.Empty<ReminderRule>());

        window.NoteDate.SelectedDate = null;

        window.SaveNoteButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var dateRequired =
            Workspace.Snapshot.Settings.Notes.Count == countBefore &&
            string.Equals(window.NoteText.Text, "验证点击添加便签", StringComparison.Ordinal) &&
            window.NoteMessage.Text.Contains("日期", StringComparison.Ordinal);

        window.NoteDate.SelectedDate = noteDate;
        WindowValidationInput.Pump(window.Dispatcher);
        var cleanEditorHeight = window.NoteEditorSurface.ActualHeight;
        var cleanDateTop = window.NoteDate.TranslatePoint(new Point(0, 0), window).Y;
        var cleanSaveTop = window.SaveNoteButton.TranslatePoint(new Point(0, 0), window).Y;
        window.NoteDate.SelectedDate = null;
        window.SaveNoteButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WindowValidationInput.Pump(window.Dispatcher);
        window.ResetNoteEditor();
        WindowValidationInput.Pump(window.Dispatcher);
        window.UpdateLayout();
        var adapterCleanupRestoresLayout =
            window.NoteDateError.Visibility == Visibility.Collapsed &&
            string.IsNullOrEmpty(AutomationProperties.GetHelpText(window.NoteDateError)) &&
            string.IsNullOrEmpty(AutomationProperties.GetHelpText(window.NoteDate)) &&
            Math.Abs(window.NoteEditorSurface.ActualHeight - cleanEditorHeight) <= 0.01 &&
            Math.Abs(window.NoteDate.TranslatePoint(new Point(0, 0), window).Y - cleanDateTop) <= 0.01 &&
            Math.Abs(window.SaveNoteButton.TranslatePoint(new Point(0, 0), window).Y - cleanSaveTop) <= 0.01;

        window.NoteText.Text = "验证点击添加便签";
        window.NoteDate.SelectedDate = noteDate;
        WindowScenarioAccess.SetMainNoteReminderRules(window, new ReminderRule[]
        {
            new FixedIntervalReminderRule(
                Guid.NewGuid().ToString("N"),
                firstDue.ToUniversalTime(),
                new ReminderInterval(30))
        });
        window.SaveNoteButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var afterAdd = Workspace.Snapshot.Settings;
        var added = afterAdd.Notes.LastOrDefault(
            note => string.Equals(note.Text, "验证点击添加便签", StringComparison.Ordinal));
        var addViaClick = added is not null && afterAdd.Notes.Count == countBefore + 1 && adapterCleanupRestoresLayout;
        var dateViaPicker = added?.Date == noteDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var reminderViaSelector =
            added?.ReminderRules.SingleOrDefault() is FixedIntervalReminderRule addedRepeating &&
            addedRepeating.Interval.Minutes == 30 &&
            addedRepeating.FirstDueUtc == firstDue.ToUniversalTime();

        var completionViaCheckbox = false;
        if (added is not null)
        {
            var checkBox = WindowScenarioAccess.FindMainNoteCompletion(window, added.Id);
            checkBox.IsChecked = true;
            var completed = Workspace.Snapshot.Settings.Notes
                .First(note => note.Id == added.Id).IsCompleted;
            var refreshedCheckBox = WindowScenarioAccess.FindMainNoteCompletion(window, added.Id);
            refreshedCheckBox.IsChecked = false;

            var activeAgain = !Workspace.Snapshot.Settings.Notes
                .First(note => note.Id == added.Id).IsCompleted;
            completionViaCheckbox = completed && activeAgain;
        }

        return new NoteExerciseResult(
            dateRequired,
            addViaClick,
            dateViaPicker,
            reminderViaSelector,
            completionViaCheckbox);
    }

    private ReminderModeClickResult RunReminderModeClickExercises()
    {
        ShowWorkspace(WorkspaceKind.Notes);
        var initial = Workspace.Snapshot;
        var noteDate = initial.BeijingNow.AddDays(2).Date;
        var onceDue = initial.BeijingNow.AddDays(3);
        onceDue = new DateTimeOffset(
            onceDue.Year,
            onceDue.Month,
            onceDue.Day,
            9,
            10,
            0,
            onceDue.Offset);
        var repeatDue = onceDue.AddDays(1).AddMinutes(20);

        window.NoteText.Text = "验证主窗不提醒";
        window.NoteDate.SelectedDate = noteDate;
        WindowScenarioAccess.SetMainNoteReminderRules(window, Array.Empty<ReminderRule>());
        window.SaveNoteButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var noReminderWorks = Workspace.Snapshot.Settings.Notes.LastOrDefault(
            note => note.Text == "验证主窗不提醒")?.ReminderRules.Count == 0;

        window.NoteText.Text = "验证主窗仅一次";
        window.NoteDate.SelectedDate = noteDate;
        WindowScenarioAccess.SetMainNoteReminderRules(window, new ReminderRule[]
        {
            new AbsoluteOnceReminderRule(
                Guid.NewGuid().ToString("N"),
                onceDue.ToUniversalTime())
        });
        window.SaveNoteButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var onceNote = Workspace.Snapshot.Settings.Notes.LastOrDefault(
            note => note.Text == "验证主窗仅一次");
        var onceWorks = onceNote?.ReminderRules.SingleOrDefault() is AbsoluteOnceReminderRule once &&
            once.ScheduledUtc == onceDue.ToUniversalTime() &&
            !Workspace.Snapshot.Settings.ReminderStates.ContainsKey(once.Id);

        window.NoteText.Text = "验证主窗重复提醒";
        window.NoteDate.SelectedDate = noteDate;
        WindowScenarioAccess.SetMainNoteReminderRules(window, new ReminderRule[]
        {
            new FixedIntervalReminderRule(
                Guid.NewGuid().ToString("N"),
                repeatDue.ToUniversalTime(),
                new ReminderInterval(30))
        });
        window.SaveNoteButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var repeatWorks = Workspace.Snapshot.Settings.Notes.LastOrDefault(
            note => note.Text == "验证主窗重复提醒")?.ReminderRules.SingleOrDefault() is FixedIntervalReminderRule repeating &&
            repeating.FirstDueUtc == repeatDue.ToUniversalTime() &&
            repeating.Interval.Minutes == 30;

        return new ReminderModeClickResult(noReminderWorks, onceWorks, repeatWorks);
    }

    private (bool TracksBeijingDay, bool PreservesChosenDate) ProbeNoteDateBehavior()
    {
        var originalEditingId = window.CaptureInstanceActivationState().EditingNoteId;
        var originalDate = window.NoteDate.SelectedDate;
        var originalText = window.NoteText.Text;
        try
        {
            window.ResetNoteEditor();
            window.UpdateTime(new DateTimeOffset(2026, 7, 20, 23, 59, 59, TimeSpan.FromHours(8)));
            var firstDay = window.NoteDate.SelectedDate == new DateTime(2026, 7, 20);
            window.UpdateTime(new DateTimeOffset(2026, 7, 21, 0, 0, 1, TimeSpan.FromHours(8)));
            var nextDay = window.NoteDate.SelectedDate == new DateTime(2026, 7, 21);

            window.NoteText.Text = "跨日保留草稿";
            window.NoteDate.SelectedDate = new DateTime(2031, 4, 5);
            window.UpdateTime(new DateTimeOffset(2026, 7, 22, 0, 0, 1, TimeSpan.FromHours(8)));
            var preserved =
                window.NoteDate.SelectedDate == new DateTime(2031, 4, 5) &&
                window.NoteText.Text == "跨日保留草稿";
            return (firstDay && nextDay, preserved);
        }
        finally
        {
            WindowScenarioAccess.RestoreMainNoteEditor(
                window, Workspace, originalEditingId, originalText, originalDate);
        }
    }

    private bool ProbeWorkspaceDraftRetention()
    {
        var originalWorkspace = window.CurrentWorkspace;
        var originalCountdownDraft = window.CountdownName.Text;
        var originalNoteDraft = window.NoteText.Text;
        try
        {
            window.CountdownName.Text = "未保存倒计时草稿";
            window.NoteText.Text = "未保存便签草稿";
            ShowWorkspace(WorkspaceKind.Countdowns);
            ShowWorkspace(WorkspaceKind.Notes);
            ShowWorkspace(WorkspaceKind.Countdowns);
            return
                window.CountdownName.Text == "未保存倒计时草稿" &&
                window.NoteText.Text == "未保存便签草稿";
        }
        finally
        {
            window.CountdownName.Text = originalCountdownDraft;
            window.NoteText.Text = originalNoteDraft;
            ShowWorkspace(originalWorkspace);
        }
    }

    private bool ProbeCrossDayReminderBehavior()
    {
        var settingsPath = Path.Combine(
            Path.GetTempPath(),
            $"MinminCountdown-cross-day-{Guid.NewGuid():N}.settings.json");
        try
        {
            var nowUtc = new DateTimeOffset(2031, 4, 5, 15, 59, 0, TimeSpan.Zero);
            var firstDueUtc = new DateTimeOffset(2031, 4, 6, 1, 30, 0, TimeSpan.Zero);

            var clock = new FixedClock(nowUtc);
            var store = new SettingsStore(clock: clock);
            var workspace = DesktopWorkspace.Load(settingsPath, store);
            var savedProbe = workspace.Apply(new SaveNoteChange(
                null,
                "跨天提醒探针",
                new DateTime(2031, 4, 5),
                false,
                Array.Empty<string>(),
                [new FixedIntervalReminderRule("cross-day-rule-1", firstDueUtc, new ReminderInterval(30))]));
            var savedQuickProbe = workspace.Apply(new SaveNoteChange(
                null,
                "快速跨天提醒探针",
                new DateTime(2031, 4, 5),
                false,
                Array.Empty<string>(),
                [new FixedIntervalReminderRule("cross-day-rule-2", firstDueUtc.AddDays(1), new ReminderInterval(60))]));
            if (!savedProbe.Succeeded || !savedQuickProbe.Succeeded)
            {
                return false;
            }

            var saved = workspace.Snapshot.Settings.Notes.Single(note => note.Text == "跨天提醒探针");
            var savedRule = (FixedIntervalReminderRule)saved.ReminderRules.Single();
            var liveEarly = workspace.GetDueReminderOccurrences(firstDueUtc.AddSeconds(-1));
            var liveDue = workspace.GetDueReminderOccurrences(firstDueUtc);
            var displayed = workspace.ConfirmReminderDisplayed(saved, savedRule.Id, firstDueUtc);
            var acknowledged = workspace.AcknowledgeReminder(
                saved,
                savedRule.Id,
                firstDueUtc);
            if (!displayed.Succeeded ||
                !acknowledged.Succeeded ||
                !workspace.Apply(new SaveNoteChange(
                    saved.Id,
                    "已编辑的跨天提醒探针",
                    new DateTime(2031, 4, 5),
                    false,
                    Array.Empty<string>(),
                    saved.ReminderRules)).Succeeded)
            {
                return false;
            }

            var reloaded = DesktopWorkspace.Load(settingsPath, store);
            var reloadedSettings = reloaded.Snapshot.Settings;
            var persistedNote = reloadedSettings.Notes.Single(note => note.Id == saved.Id);
            var quickNote = reloadedSettings.Notes.Single(note => note.Text == "快速跨天提醒探针");
            var persistedRule = (FixedIntervalReminderRule)persistedNote.ReminderRules.Single();
            var quickRule = (FixedIntervalReminderRule)quickNote.ReminderRules.Single();
            var early = reloaded.GetDueReminderOccurrences(firstDueUtc.AddSeconds(-1));
            var due = reloaded.GetDueReminderOccurrences(firstDueUtc);
            reloaded.ConfirmReminderDisplayed(persistedNote, persistedRule.Id, firstDueUtc);
            var duplicate = reloaded.GetDueReminderOccurrences(firstDueUtc);
            var nextCycle = reloaded.GetDueReminderOccurrences(firstDueUtc.AddMinutes(30));
            var completionPreservedSchedule =
                reloaded.Apply(new SetNoteCompletionChange(persistedNote.Id, true)).Succeeded &&
                reloaded.Apply(new SetNoteCompletionChange(persistedNote.Id, false)).Succeeded &&
                reloaded.Snapshot.Settings.Notes
                    .Single(note => note.Id == persistedNote.Id).ReminderRules.Single() is FixedIntervalReminderRule afterToggle &&
                afterToggle.FirstDueUtc == firstDueUtc &&
                afterToggle.Interval.Minutes == 30;
            return
                savedRule.FirstDueUtc == firstDueUtc &&
                persistedRule.FirstDueUtc == firstDueUtc &&
                quickRule.FirstDueUtc == firstDueUtc.AddDays(1) &&
                quickRule.Interval.Minutes == 60 &&
                liveEarly.Count == 0 &&
                liveDue.Count == 1 &&
                early.Count == 0 &&
                due.Count == 0 &&
                duplicate.Count == 0 &&
                nextCycle.Count == 1 &&
                completionPreservedSchedule;
        }
        finally
        {
            File.Delete(settingsPath);
            File.Delete(settingsPath + ".tmp");
            File.Delete(settingsPath + ".backup1");
            File.Delete(settingsPath + ".backup2");
            File.Delete(settingsPath + ".backup2.tmp");
            File.Delete(settingsPath + ".backup2.rollback");
        }
    }

    private bool ProbeReminderSummaryAdvancesAfterFirstDue()
    {
        var originalWorkspace = window.CurrentWorkspace;
        var firstDueUtc = Workspace.Snapshot.UtcNow.AddDays(1);
        firstDueUtc = new DateTimeOffset(firstDueUtc.Year, firstDueUtc.Month,
            firstDueUtc.Day, 1, 30, 0, TimeSpan.Zero);
        string? noteId = null;
        try
        {
            var result = Workspace.Apply(new SaveNoteChange(
                null, "提醒摘要探针", null, false, Array.Empty<string>(),
                new ReminderRule[]
                {
                    new FixedIntervalReminderRule(Guid.NewGuid().ToString("N"), firstDueUtc, new ReminderInterval(30))
                }));
            if (!result.Succeeded)
            {
                return false;
            }
            noteId = Workspace.Snapshot.AllNotes.Single(note => note.Text == "提醒摘要探针").Id;
            ShowWorkspace(WorkspaceKind.Notes);
            window.RenderNotes(firstDueUtc.AddSeconds(-1));
            string Summary() => VisualDescendants<TextBlock>(WindowScenarioAccess.FindMainNoteRow(window, noteId))
                .Single(text => AutomationProperties.GetAutomationId(text) == MainWindow.NoteCardReminderSummaryAutomationId).Text;
            var before = Summary();
            window.UpdateTime(ChinaStandardTime.ToBeijingTime(firstDueUtc));
            var after = Summary();
            return
                before.Contains("09:30", StringComparison.Ordinal) &&
                after.Contains("10:00", StringComparison.Ordinal);
        }
        finally
        {
            if (noteId is not null)
            {
                Workspace.Apply(new DeleteNoteChange(noteId));
            }
            ShowWorkspace(originalWorkspace);
        }
    }

    private sealed class FixedClock : IClock
    {
        public FixedClock(DateTimeOffset utcNow)
        {
            UtcNow = utcNow;
        }

        public DateTimeOffset UtcNow { get; }
    }
}
