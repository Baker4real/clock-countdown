using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #392：管理便签从底部新增、日期分组原位编辑、就近错误与草稿恢复、防重入与双窗一致验收（稿 10、16 · 故事 12、17、19、29）。
internal static class MainNotesInlineEditAndDraftScenario
{
    private const double GeometryTolerance = 0.5;

    // 2026-07-17 16:31:24 +08:00（北京时间），与稿 10 / 16 基准时刻一致
    private static readonly DateTimeOffset BaseUtc = new(2026, 7, 17, 8, 31, 24, TimeSpan.Zero);

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme, string? assetRoot = null)
    {
        var path = Path.Combine(Path.GetTempPath(), $"notes-inline-edit-draft-{Guid.NewGuid():N}.settings.json");
        var output = Directory.CreateDirectory(Path.Combine(
            "logs",
            "ui-captures",
            $"{DateTime.UtcNow:yyyyMMddTHHmmssfffffffZ}-main-notes-inline-edit"));
        MainWindow? main = null;
        FloatingWindow? floating = null;
        try
        {
            var effectiveAssetRoot = assetRoot ?? AppContext.BaseDirectory;
            var clock = new MutableClock(BaseUtc);
            var files = new RecordingFaultFileOperations(path);
            var store = new SettingsStore(clock: clock, fileOperations: files);
            var workspace = DesktopWorkspace.Load(path, store);

            var lifeTag = CreateTag(workspace, "生活", "#FEF5DC");
            var workTag = CreateTag(workspace, "工作", "#E0DAF1");

            // 预置稿 10 / 16 结构的多分组便签：
            // - 2026-07-19（未来日期组）：1 条
            // - 2026-07-17（今天组）：2 条（后添加的排在前，故先添第二条，再添目标条「回家路上取冲洗好的照片。」）
            // - 2026-07-10（过去日期组）：1 条
            // - 无日期组：1 条
            var photoRuleUtc = new DateTimeOffset(2026, 7, 17, 9, 45, 0, TimeSpan.Zero); // 17:45 北京时间
            var photoRule = new AbsoluteOnceReminderRule("r392-photo", photoRuleUtc);

            Apply(workspace, new SaveNoteChange(
                null,
                "去看海，记得带上胶片相机。",
                new DateTime(2026, 7, 19),
                false,
                [lifeTag.Id],
                [new AbsoluteOnceReminderRule("r392-sea", new DateTimeOffset(2026, 7, 18, 12, 0, 0, TimeSpan.Zero))]),
                Application.Current.Dispatcher);
            Apply(workspace, new SaveNoteChange(
                null,
                "确认摄影展的布展时间，给志愿者发一份新的场地图。",
                new DateTime(2026, 7, 17),
                false,
                [workTag.Id],
                [new AbsoluteOnceReminderRule("r392-expo", new DateTimeOffset(2026, 7, 17, 10, 30, 0, TimeSpan.Zero))]),
                Application.Current.Dispatcher);
            Apply(workspace, new SaveNoteChange(
                null,
                "回家路上取冲洗好的照片。",
                new DateTime(2026, 7, 17),
                false,
                [lifeTag.Id],
                [photoRule]),
                Application.Current.Dispatcher);
            Apply(workspace, new SaveNoteChange(
                null,
                "归还借来的三脚架云台。",
                new DateTime(2026, 7, 10),
                false,
                Array.Empty<string>(),
                Array.Empty<ReminderRule>()),
                Application.Current.Dispatcher);
            Apply(workspace, new SaveNoteChange(
                null,
                "把海边的录音整理成一个夏日歌单。",
                null,
                false,
                [lifeTag.Id],
                Array.Empty<ReminderRule>()),
                Application.Current.Dispatcher);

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

            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                main = CreateMainWindow(workspace, calendar, path + ".jsonl", effectiveAssetRoot);
                floating = CreateFloatingWindow(workspace, calendar, effectiveAssetRoot);
                using var tracking = ValidationExercises.OverrideWindowTrackingCapacityForValidation(main, new Size(3840, 2160));
                main.Width = 864;
                main.Height = 1000;
                main.Show();
                main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
                main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
                main.Activate();
                SettleLayout(main);

                floating.Show();
                floating.ShowWorkspace(WorkspaceKind.Notes);
                floating.UpdateTime(clock.UtcNow);
                WindowValidationInput.Pump(floating.Dispatcher);
                floating.UpdateLayout();

                T Get<T>(string name) where T : FrameworkElement =>
                    main.FindName(name) as T
                    ?? throw new InvalidOperationException($"管理窗口缺少控件 {name}（{typeof(T).Name}）。");

                var root = (FrameworkElement)main.Content;
                void Capture(string id, bool also144Dpi = false)
                {
                    CaptureAtDpi(root, output.FullName, id, 96);
                    if (also144Dpi)
                    {
                        CaptureAtDpi(root, output.FullName, id + "-144dpi", 144);
                    }
                }

                VerifyAc1BottomQuickAddAndInlineDateGroupEdit(
                    main,
                    floating,
                    workspace,
                    path,
                    clock,
                    files,
                    lifeTag,
                    workTag,
                    photoRuleUtc,
                    root,
                    Get<FrameworkElement>,
                    Check,
                    Capture);

                VerifyAc2ErrorsDraftPreservationCancelAndRecovery(
                    main,
                    workspace,
                    path,
                    clock,
                    files,
                    lifeTag,
                    workTag,
                    photoRuleUtc,
                    root,
                    Get<FrameworkElement>,
                    Check,
                    Capture);

                VerifyAc3ReentrancyConsistencyFilterAndMinSize(
                    main,
                    floating,
                    workspace,
                    path,
                    clock,
                    files,
                    lifeTag,
                    workTag,
                    root,
                    Get<FrameworkElement>,
                    Check,
                    Capture);

                floating.Close();
                WindowValidationInput.Pump(floating.Dispatcher);
                floating = null;
                main.Close();
                WindowValidationInput.Pump(main.Dispatcher);
                main = null;
            }

            File.WriteAllLines(
                Path.Combine(output.FullName, "summary.txt"),
                failures.Count == 0 ? ["PASS"] : failures);
            return (failures.Count == 0, string.Join(" | ", failures));
        }
        finally
        {
            if (floating is not null)
            {
                floating.Close();
                WindowValidationInput.Pump(floating.Dispatcher);
            }

            if (main is not null)
            {
                main.Close();
                WindowValidationInput.Pump(main.Dispatcher);
            }

            theme.Apply();
            DeleteSettingsFiles(path);
            if (File.Exists(path + ".jsonl"))
            {
                File.Delete(path + ".jsonl");
            }
        }
    }

    private static void VerifyAc1BottomQuickAddAndInlineDateGroupEdit(
        MainWindow main,
        FloatingWindow floating,
        DesktopWorkspace workspace,
        string settingsPath,
        MutableClock clock,
        RecordingFaultFileOperations files,
        TagRecord lifeTag,
        TagRecord workTag,
        DateTimeOffset photoRuleUtc,
        FrameworkElement root,
        Func<string, FrameworkElement> getRaw,
        Action<bool, string> check,
        Action<string, bool> capture)
    {
        T Get<T>(string name) where T : FrameworkElement => (T)getRaw(name);

        var editorCard = Get<Grid>("NoteEditorCard");
        var editorSurface = Get<Border>("NoteEditorSurface");
        var editorTitle = Get<TextBlock>("NoteEditorTitle");
        var noteText = Get<TextBox>("NoteText");
        var noteDate = Get<DatePicker>("NoteDate");
        var noteTags = Get<TagSelector>("NoteTags");
        var manageRules = Get<Button>("ManageNoteReminderRulesButton");
        var rulesSummary = Get<TextBlock>("NoteReminderRulesSummary");
        var save = Get<Button>("SaveNoteButton");
        var cancel = Get<Button>("CancelNoteEdit");
        var textLabel = Get<TextBlock>("NoteTextLabel");
        var dateLabel = Get<TextBlock>("NoteDateLabel");
        var ruleLabel = Get<TextBlock>("NoteReminderModeLabel");
        var tagsLabel = Get<TextBlock>("NoteTagsLabel");
        var list = Get<ScrollViewer>("NotesListRegion");
        var activeRows = Get<StackPanel>("ActiveNoteRows");

        // 1. 底部快速新增：保留可见字段名、提醒规则入口与标签；Enter 换行而不提交，Ctrl+Enter 提交多行正文
        check(!IsDescendant(editorCard, activeRows) &&
              Bounds(list, root).Bottom <= Bounds(editorCard, root).Top + GeometryTolerance,
            "AC1: 新增态便签编辑器应固定在列表底部");
        check(textLabel.IsVisible && dateLabel.IsVisible && ruleLabel.IsVisible && tagsLabel.IsVisible &&
              manageRules.IsVisible && noteTags.IsVisible && rulesSummary.IsVisible,
            "AC1: 底部新增应保留全部可见字段名、提醒规则入口、规则摘要与标签选择器");
        check(noteText.AcceptsReturn, "AC1: 便签正文输入必须允许 Enter 换行（AcceptsReturn=True）");

        Keyboard.Focus(noteText);
        noteText.Text = "第一行便签内容";
        noteText.CaretIndex = noteText.Text.Length;
        noteDate.SelectedDate = new DateTime(2026, 7, 17);
        noteTags.SetSelection([workTag.Id]);
        var quickRuleDue = clock.UtcNow.AddHours(3);
        WindowScenarioAccess.SetMainNoteReminderRules(main, [new AbsoluteOnceReminderRule("r392-quick", quickRuleDue)]);
        SettleLayout(main);

        var commitsBeforeEnter = files.CommitCount;
        var plainEnterHandledByWindow = WindowValidationInput.RaisePreviewKey(noteText, Key.Enter, ModifierKeys.None);
        EditingCommands.EnterLineBreak.Execute(null, noteText);
        noteText.SelectedText = "第二行补充事项";
        SettleLayout(main);
        check(!plainEnterHandledByWindow &&
              files.CommitCount == commitsBeforeEnter &&
              noteText.Text.Contains('\n', StringComparison.Ordinal) &&
              noteText.Text.Contains("第一行便签内容", StringComparison.Ordinal) &&
              noteText.Text.Contains("第二行补充事项", StringComparison.Ordinal),
            $"AC1: 正文内单独按 Enter 必须仅换行而不提交（handled={plainEnterHandledByWindow}, commits={files.CommitCount - commitsBeforeEnter}, text={noteText.Text.Replace("\r", "\\r").Replace("\n", "\\n")}）");

        var ctrlEnterHandled = WindowValidationInput.RaisePreviewKey(noteText, Key.Enter, ModifierKeys.Control);
        SettleLayout(main);
        WindowValidationInput.Pump(floating.Dispatcher);
        floating.UpdateLayout();

        var addedMultiline = workspace.Snapshot.Settings.Notes.FirstOrDefault(n =>
            n.Text.Contains("第一行便签内容", StringComparison.Ordinal) &&
            n.Text.Contains("第二行补充事项", StringComparison.Ordinal));
        check(ctrlEnterHandled &&
              files.CommitCount == commitsBeforeEnter + 1 &&
              addedMultiline is not null &&
              addedMultiline.Text.Contains('\n', StringComparison.Ordinal) &&
              addedMultiline.Date == "2026-07-17" &&
              addedMultiline.TagIds.SequenceEqual([workTag.Id]) &&
              addedMultiline.ReminderRules.Count == 1 &&
              string.IsNullOrEmpty(noteText.Text),
            $"AC1: 正文内按 Ctrl+Enter 应恰好提交一次多行便签并保留日期/标签/规则（handled={ctrlEnterHandled}, commits={files.CommitCount - commitsBeforeEnter}）");

        // 删除刚新增的多行临时样本以贴合稿 16 的分组视图（保留验证过的提交事实）
        if (addedMultiline is not null)
        {
            Apply(workspace, new DeleteNoteChange(addedMultiline.Id), main.Dispatcher);
            SettleLayout(main);
        }

        // 2. 点击今天组首条「回家路上取冲洗好的照片。」的「编辑」：按稿 16 直接在目标便签正下方原位展开
        var photoNote = workspace.Snapshot.Settings.Notes.Single(n => n.Text == "回家路上取冲洗好的照片。");
        var expoNote = workspace.Snapshot.Settings.Notes.Single(n => n.Text.StartsWith("确认摄影展的布展时间", StringComparison.Ordinal));
        var sectionsBefore = GetDateSections(activeRows);
        check(sectionsBefore.Select(s => s.DateKey).SequenceEqual(["2026-07-19", "2026-07-17", "2026-07-10", ""]),
            "AC1: 进入原位编辑前日期分组顺序应为新到旧且无日期最后");

        var todaySection = sectionsBefore.Single(s => s.DateKey == "2026-07-17");
        var photoRow = FindNoteRow(todaySection.Rows, photoNote.Id);
        var expoRow = FindNoteRow(todaySection.Rows, expoNote.Id);
        var photoEditButton = VisualDescendants<Button>(photoRow).Single(b => Equals(b.Content, "编辑"));
        photoEditButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);

        check(ReferenceEquals(main.FindName("NoteEditorCard"), editorCard) &&
              ReferenceEquals(main.FindName("NoteEditorSurface"), editorSurface) &&
              ReferenceEquals(main.FindName("NoteText"), noteText) &&
              ReferenceEquals(main.FindName("NoteDate"), noteDate) &&
              ReferenceEquals(main.FindName("SaveNoteButton"), save) &&
              ReferenceEquals(main.FindName("CancelNoteEdit"), cancel) &&
              ReferenceEquals(main.FindName("NoteTags"), noteTags) &&
              ReferenceEquals(main.FindName("ManageNoteReminderRulesButton"), manageRules),
            "AC1: 原位编辑必须保持 MainWindow NameScope 中全部命名控件实例不变");

        var sectionsDuringEdit = GetDateSections(activeRows);
        check(sectionsDuringEdit.Select(s => s.DateKey).SequenceEqual(["2026-07-19", "2026-07-17", "2026-07-10", ""]),
            "AC1: 展开原位编辑卡不得打乱日期分组顺序（稿 16：7 月 19 日仍在今天组上方）");
        var todayRowsDuringEdit = sectionsDuringEdit.Single(s => s.DateKey == "2026-07-17").Rows;
        var photoIdx = todayRowsDuringEdit.Children.IndexOf(photoRow);
        var editorIdx = todayRowsDuringEdit.Children.IndexOf(editorCard);
        var expoIdx = todayRowsDuringEdit.Children.IndexOf(expoRow);
        check(ReferenceEquals(editorCard.Parent, todayRowsDuringEdit) &&
              photoIdx >= 0 && editorIdx == photoIdx + 1 && expoIdx == editorIdx + 1,
            $"AC1: 原位编辑卡必须位于目标日期组内、紧随目标便签正下方且在下一条之前（photo={photoIdx}, editor={editorIdx}, next={expoIdx}）");

        var photoRect = Bounds(photoRow, root);
        var editorRect = Bounds(editorCard, root);
        var expoRect = Bounds(expoRow, root);
        check(editorRect.Top >= photoRect.Bottom - GeometryTolerance &&
              editorRect.Bottom <= expoRect.Top + GeometryTolerance,
            $"AC1: 原位编辑卡几何必须夹在目标便签与组内下一条便签之间（target={photoRect}, editor={editorRect}, next={expoRect}）");

        var banner = main.FindName("NoteInlineEditingBanner") as Border;
        var bannerText = main.FindName("NoteInlineEditingBannerText") as TextBlock;
        check(banner is { IsVisible: true } &&
              bannerText is not null &&
              bannerText.Text.Contains("回家路上取冲洗好的照片", StringComparison.Ordinal),
            $"AC1: 原位编辑时底部应显示清晰的正在编辑横幅（visible={banner?.IsVisible}, text='{bannerText?.Text}'）");
        check(editorTitle.IsVisible && editorTitle.Text == "编辑便签" &&
              textLabel.IsVisible && dateLabel.IsVisible && ruleLabel.IsVisible && tagsLabel.IsVisible &&
              manageRules.IsVisible && noteTags.IsVisible && rulesSummary.Text.Contains("1 条提醒规则", StringComparison.Ordinal) &&
              noteTags.SelectedTagIds.Contains(lifeTag.Id) &&
              cancel.IsVisible && save.IsVisible && Equals(save.Content, "保存") &&
              noteText.IsKeyboardFocused,
            "AC1: 原位编辑卡应保留可见字段名、规则摘要、标签、取消/保存并自动聚焦正文");
        capture("01-inline-edit-864", true);

        // 3. 切换编辑到同组下一条便签：编辑卡跟随迁移到新目标正下方
        var expoEditButton = VisualDescendants<Button>(expoRow).Single(b => Equals(b.Content, "编辑"));
        expoEditButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        check(ReferenceEquals(editorCard.Parent, todayRowsDuringEdit) &&
              todayRowsDuringEdit.Children.IndexOf(editorCard) == todayRowsDuringEdit.Children.IndexOf(expoRow) + 1 &&
              noteText.Text == expoNote.Text,
            "AC1: 切换编辑项时原位编辑卡应立即迁移到新目标便签下方");

        // 4. 改回编辑「回家路上取冲洗好的照片。」，只更改便签日期（2026-07-17 -> 2026-07-19）：
        //    保存后仅改变归组，绝不改变原有提醒规则的发生时刻（UTC 不变），编辑器归位底部
        photoEditButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        var commitsBeforeDateMove = files.CommitCount;
        noteDate.SelectedDate = new DateTime(2026, 7, 19);
        SettleLayout(main);
        Click(main, save);
        floating.UpdateTime(clock.UtcNow);
        WindowValidationInput.Pump(floating.Dispatcher);
        floating.UpdateLayout();

        var reloadedAfterMove = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
        var movedNote = reloadedAfterMove.Snapshot.Settings.Notes.Single(n => n.Id == photoNote.Id);
        var sectionsAfterMove = GetDateSections(activeRows);
        var july19Section = sectionsAfterMove.Single(s => s.DateKey == "2026-07-19");
        var july17Section = sectionsAfterMove.Single(s => s.DateKey == "2026-07-17");

        check(files.CommitCount == commitsBeforeDateMove + 1 &&
              movedNote.Date == "2026-07-19" &&
              movedNote.ReminderRules.Count == 1 &&
              movedNote.ReminderRules[0] is AbsoluteOnceReminderRule { Id: "r392-photo" } movedRule &&
              movedRule.ScheduledUtc == photoRuleUtc,
            $"AC1: 修改便签日期只能改变归组，绝不能改写提醒规则时刻（date={movedNote.Date}, ruleUtc={(movedNote.ReminderRules.FirstOrDefault() as AbsoluteOnceReminderRule)?.ScheduledUtc:O}, expected={photoRuleUtc:O}）");
        check(VisualDescendants<NoteSelectionCard>(july19Section.Rows).Any(c => Equals(c.Tag, photoNote.Id)) &&
              !VisualDescendants<NoteSelectionCard>(july17Section.Rows).Any(c => Equals(c.Tag, photoNote.Id)),
            "AC1: 修改便签日期后管理窗口应将其归入新日期分组");
        check(!IsDescendant(editorCard, activeRows) &&
              Bounds(list, root).Bottom <= Bounds(editorCard, root).Top + GeometryTolerance &&
              banner is { IsVisible: false } &&
              main.CaptureInstanceActivationState().EditingNoteId is null,
            "AC1: 保存编辑后编辑器应归位底部并收起正在编辑横幅");
        check(Keyboard.FocusedElement is Button { IsVisible: true, IsEnabled: true } postSaveFocus &&
              Equals(postSaveFocus.Content, "编辑") &&
              Equals(postSaveFocus.Tag, photoNote.Id),
            $"AC1: 保存原位编辑后焦点应回到该便签行的编辑按钮（focused={Keyboard.FocusedElement}）");

        // 还原日期回 2026-07-17 便于后续 AC2 检查
        Apply(workspace, new SaveNoteChange(
            photoNote.Id,
            photoNote.Text,
            new DateTime(2026, 7, 17),
            false,
            photoNote.TagIds,
            photoNote.ReminderRules), main.Dispatcher);
        SettleLayout(main);
    }

    private static void VerifyAc2ErrorsDraftPreservationCancelAndRecovery(
        MainWindow main,
        DesktopWorkspace workspace,
        string settingsPath,
        MutableClock clock,
        RecordingFaultFileOperations files,
        TagRecord lifeTag,
        TagRecord workTag,
        DateTimeOffset photoRuleUtc,
        FrameworkElement root,
        Func<string, FrameworkElement> getRaw,
        Action<bool, string> check,
        Action<string, bool> capture)
    {
        T Get<T>(string name) where T : FrameworkElement => (T)getRaw(name);

        var editorCard = Get<Grid>("NoteEditorCard");
        var noteText = Get<TextBox>("NoteText");
        var noteDate = Get<DatePicker>("NoteDate");
        var noteTags = Get<TagSelector>("NoteTags");
        var rulesSummary = Get<TextBlock>("NoteReminderRulesSummary");
        var save = Get<Button>("SaveNoteButton");
        var cancel = Get<Button>("CancelNoteEdit");
        var textError = Get<TextBlock>("NoteTextError");
        var dateError = Get<TextBlock>("NoteDateError");
        var message = Get<TextBlock>("NoteMessage");
        var noteSearch = Get<TextBox>("NoteSearch");
        var activeRows = Get<StackPanel>("ActiveNoteRows");

        var photoNote = workspace.Snapshot.Settings.Notes.Single(n => n.Text == "回家路上取冲洗好的照片。");
        var photoRow = FindNoteRow(activeRows, photoNote.Id);
        VisualDescendants<Button>(photoRow).Single(b => Equals(b.Content, "编辑"))
            .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);

        // 1. 空正文错误 -> 就近提示 + 聚焦 NoteText + 零提交 + 原记录与规则不变
        var commitsBeforeErrors = files.CommitCount;
        noteText.Text = "   ";
        SettleLayout(main);
        Click(main, save);
        check(textError.IsVisible &&
              InputErrorState.GetHasError(noteText) &&
              noteText.IsKeyboardFocused &&
              Bounds(textError, editorCard).Top >= Bounds(noteText, editorCard).Bottom - GeometryTolerance &&
              message.IsVisible &&
              files.CommitCount == commitsBeforeErrors &&
              main.CaptureInstanceActivationState().EditingNoteId == photoNote.Id &&
              workspace.Snapshot.Settings.Notes.Single(n => n.Id == photoNote.Id).Text == "回家路上取冲洗好的照片。",
            $"AC2: 空正文应在正文下方就近报错、聚焦正文并保留原记录（errVis={textError.IsVisible}, focused={noteText.IsKeyboardFocused}, commits={files.CommitCount - commitsBeforeErrors}）");
        capture("02-error-empty-body", false);

        // 2. 日期清空错误 -> 就近提示在 NoteDate 下方 + 聚焦 NoteDate + 保留未保存草稿与原记录
        noteText.Text = "正在修改的草稿正文";
        noteDate.SelectedDate = null;
        SettleLayout(main);
        Click(main, save);
        check(dateError.IsVisible &&
              InputErrorState.GetHasError(noteDate) &&
              noteDate.IsKeyboardFocusWithin &&
              Bounds(dateError, editorCard).Top >= Bounds(noteDate, editorCard).Bottom - GeometryTolerance &&
              !textError.IsVisible &&
              noteText.Text == "正在修改的草稿正文" &&
              files.CommitCount == commitsBeforeErrors &&
              workspace.Snapshot.Settings.Notes.Single(n => n.Id == photoNote.Id).Date == "2026-07-17",
            $"AC2: 清空已有日期应在日期框下方就近报错、聚焦日期框并保留正文草稿与原记录（dateErr={dateError.IsVisible}, focused={noteDate.IsKeyboardFocusWithin}）");
        capture("03-error-invalid-date", false);

        // 3. 提醒规则失效错误（提交时新规则首鸣时间已过期）-> 拦截提交、提示规则错误并保留草稿与原规则
        noteDate.SelectedDate = new DateTime(2026, 7, 17);
        var staleRuleDue = clock.UtcNow.AddMinutes(2);
        WindowScenarioAccess.SetMainNoteReminderRules(main, [new AbsoluteOnceReminderRule("r392-stale", staleRuleDue)]);
        clock.UtcNow = clock.UtcNow.AddMinutes(3);
        SettleLayout(main);
        var ruleEditorReopenedWithError = false;
        var modalTimeout = new System.Windows.Threading.DispatcherTimer(
            System.Windows.Threading.DispatcherPriority.ApplicationIdle,
            main.Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(3)
        };
        modalTimeout.Tick += (_, _) =>
        {
            modalTimeout.Stop();
            foreach (var modal in main.OwnedWindows.OfType<ReminderRulesEditorWindow>().ToArray())
            {
                modal.Close();
            }
        };
        main.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            var modal = Application.Current.Windows
                .OfType<ReminderRulesEditorWindow>()
                .FirstOrDefault(w => ReferenceEquals(w.Owner, main));
            if (modal is not null)
            {
                var firstDueErr = VisualDescendants<TextBlock>(modal)
                    .FirstOrDefault(t => AutomationProperties.GetAutomationId(t) == "ReminderRuleFirstDueError");
                ruleEditorReopenedWithError = modal.IsVisible && firstDueErr is { IsVisible: true };
                var cancelRuleBtn = VisualDescendants<Button>(modal)
                    .Single(b => AutomationProperties.GetAutomationId(b) == "CancelReminderRulesButton");
                if (!WindowValidationInput.InvokeButton(cancelRuleBtn))
                {
                    modal.Close();
                }
            }
        }));
        modalTimeout.Start();
        try
        {
            Click(main, save);
        }
        finally
        {
            modalTimeout.Stop();
        }
        clock.UtcNow = BaseUtc;

        var reloadedAfterRuleErr = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock))
            .Snapshot.Settings.Notes.Single(n => n.Id == photoNote.Id);
        check(ruleEditorReopenedWithError &&
              message.IsVisible &&
              noteText.Text == "正在修改的草稿正文" &&
              main.CaptureInstanceActivationState().EditingNoteId == photoNote.Id &&
              files.CommitCount == commitsBeforeErrors &&
              reloadedAfterRuleErr.Text == "回家路上取冲洗好的照片。" &&
              reloadedAfterRuleErr.ReminderRules.Single() is AbsoluteOnceReminderRule { Id: "r392-photo" } origRule &&
              origRule.ScheduledUtc == photoRuleUtc,
            $"AC2: 规则校验失败应报错且保留原记录、原规则与草稿（reopened={ruleEditorReopenedWithError}, msg='{message.Text}'）");

        // 4. 模拟持久化写入失败 -> 保留磁盘与内存原记录、保留全部编辑草稿、在编辑器内就近报错
        WindowScenarioAccess.SetMainNoteReminderRules(main, [new AbsoluteOnceReminderRule("r392-photo", photoRuleUtc)]);
        noteText.Text = "写盘失败后必须保留的草稿\r\n第二行内容";
        noteTags.SetSelection([lifeTag.Id, workTag.Id]);
        SettleLayout(main);

        var commitsBeforeWriteFail = files.CommitCount;
        files.FailNextWrite = true;
        Click(main, save);
        files.FailNextWrite = false;

        var reloadedAfterWriteFail = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock))
            .Snapshot.Settings.Notes.Single(n => n.Id == photoNote.Id);
        check(message.IsVisible &&
              message.Text.Contains("保存失败", StringComparison.Ordinal) &&
              main.CaptureInstanceActivationState().EditingNoteId == photoNote.Id &&
              IsDescendant(editorCard, activeRows) &&
              noteText.Text == "写盘失败后必须保留的草稿\r\n第二行内容" &&
              noteDate.SelectedDate == new DateTime(2026, 7, 17) &&
              noteTags.SelectedTagIds.Contains(lifeTag.Id) &&
              noteTags.SelectedTagIds.Contains(workTag.Id) &&
              rulesSummary.Text.Contains("1 条提醒规则", StringComparison.Ordinal) &&
              files.CommitCount == commitsBeforeWriteFail &&
              workspace.Snapshot.Settings.Notes.Single(n => n.Id == photoNote.Id).Text == "回家路上取冲洗好的照片。" &&
              reloadedAfterWriteFail.Text == "回家路上取冲洗好的照片。" &&
              reloadedAfterWriteFail.TagIds.SequenceEqual([lifeTag.Id]),
            $"AC2: 持久化写入失败必须保持内存与磁盘原记录不变，并完整保留编辑草稿与报错（msg='{message.Text}'）");
        capture("04-error-write-failure", false);

        // 5. 点击取消：不提交、归位底部、恢复原记录不变、焦点回到目标便签行的编辑按钮
        Click(main, cancel);
        var reloadedAfterCancel = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock))
            .Snapshot.Settings.Notes.Single(n => n.Id == photoNote.Id);
        check(files.CommitCount == commitsBeforeWriteFail &&
              reloadedAfterCancel.Text == "回家路上取冲洗好的照片。" &&
              !IsDescendant(editorCard, activeRows) &&
              main.CaptureInstanceActivationState().EditingNoteId is null &&
              string.IsNullOrEmpty(noteText.Text) &&
              Keyboard.FocusedElement is Button { IsVisible: true, IsEnabled: true } cancelFocus &&
              Equals(cancelFocus.Content, "编辑") &&
              Equals(cancelFocus.Tag, photoNote.Id) &&
              KeyboardFocusPolicy.KeyboardFocusDrawnOnce(cancelFocus),
            $"AC2: 取消编辑不得提交并应恢复焦点到目标便签行的编辑按钮（focused={Keyboard.FocusedElement}）");

        // 6. 搜索隔离：只填 NoteSearch 不得视作便签编辑草稿，也不污染 NoteText
        noteSearch.Text = "照片";
        WindowValidationInput.RaisePreviewKey(noteSearch, Key.Enter);
        SettleLayout(main);
        var exitDraftWithSearchOnly = main.DescribeUnsavedExitWork();
        check(string.IsNullOrEmpty(noteText.Text) &&
              main.CaptureInstanceActivationState().EditingNoteId is null &&
              (exitDraftWithSearchOnly is null || !exitDraftWithSearchOnly.Contains("便签编辑器", StringComparison.Ordinal)),
            $"AC2: 便签搜索词绝不能被当成便签编辑草稿（noteText='{noteText.Text}', exit='{exitDraftWithSearchOnly}'）");

        // 7. 切页（便签 -> 倒计时 -> 便签）与隐藏/恢复主窗：底部新增草稿（正文+日期+标签+待定规则）完整保留、焦点合理恢复且搜索隔离
        var draftRuleDue = clock.UtcNow.AddHours(5);
        noteText.Text = "切页与隐藏恢复草稿\r\n保留标签和规则";
        noteDate.SelectedDate = new DateTime(2026, 7, 22);
        noteTags.SetSelection([workTag.Id]);
        WindowScenarioAccess.SetMainNoteReminderRules(main, [new AbsoluteOnceReminderRule("r392-draft", draftRuleDue)]);
        Keyboard.Focus(noteText);
        SettleLayout(main);

        // Ctrl+1 切到倒计时，再 Ctrl+2 切回便签
        WindowValidationInput.RaisePreviewKey(noteText, Key.D1, ModifierKeys.Control);
        SettleLayout(main);
        check(main.CurrentWorkspace == WorkspaceKind.Countdowns, "AC2: Ctrl+1 应切换到倒计时工作区");
        WindowValidationInput.RaisePreviewKey(main, Key.D2, ModifierKeys.Control);
        SettleLayout(main);
        check(main.CurrentWorkspace == WorkspaceKind.Notes &&
              noteText.Text == "切页与隐藏恢复草稿\r\n保留标签和规则" &&
              noteDate.SelectedDate == new DateTime(2026, 7, 22) &&
              noteTags.SelectedTagIds.SequenceEqual([workTag.Id]) &&
              rulesSummary.Text.Contains("1 条提醒规则", StringComparison.Ordinal) &&
              noteSearch.Text == "照片" &&
              noteText.IsKeyboardFocused,
            $"AC2: 切页往返必须完整保留草稿、保持搜索隔离并恢复焦点到正文框（focused={Keyboard.FocusedElement}, text='{noteText.Text}'）");

        // 隐藏并恢复主窗
        main.Hide();
        WindowValidationInput.Pump(main.Dispatcher);
        main.Reveal(WorkspaceKind.Notes);
        SettleLayout(main);
        check(main.IsVisible &&
              noteText.Text == "切页与隐藏恢复草稿\r\n保留标签和规则" &&
              noteDate.SelectedDate == new DateTime(2026, 7, 22) &&
              noteTags.SelectedTagIds.SequenceEqual([workTag.Id]) &&
              rulesSummary.Text.Contains("1 条提醒规则", StringComparison.Ordinal) &&
              noteSearch.Text == "照片" &&
              noteText.IsKeyboardFocused,
            $"AC2: 隐藏并恢复主窗必须完整保留草稿、保持搜索隔离并恢复焦点到正文框（focused={Keyboard.FocusedElement}）");

        // 8. 原位编辑态切页往返与隐藏恢复：仍原位挂载在目标便签下方、草稿不丢且焦点合理恢复
        var photoRowUnderSearch = FindNoteRow(activeRows, photoNote.Id);
        VisualDescendants<Button>(photoRowUnderSearch).Single(b => Equals(b.Content, "编辑"))
            .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        noteText.Text = "原位编辑切页隐藏草稿";
        Keyboard.Focus(noteText);
        SettleLayout(main);

        main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
        SettleLayout(main);
        main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
        SettleLayout(main);
        check(IsDescendant(editorCard, activeRows) &&
              main.CaptureInstanceActivationState().EditingNoteId == photoNote.Id &&
              noteText.Text == "原位编辑切页隐藏草稿" &&
              noteText.IsKeyboardFocused,
            $"AC2: 原位编辑切页返回后必须仍在原位展开、保留草稿并恢复焦点（inline={IsDescendant(editorCard, activeRows)}, focused={Keyboard.FocusedElement}）");

        main.Hide();
        WindowValidationInput.Pump(main.Dispatcher);
        main.Reveal(WorkspaceKind.Notes);
        SettleLayout(main);
        check(IsDescendant(editorCard, activeRows) &&
              main.CaptureInstanceActivationState().EditingNoteId == photoNote.Id &&
              noteText.Text == "原位编辑切页隐藏草稿" &&
              noteText.IsKeyboardFocused,
            $"AC2: 原位编辑隐藏恢复后必须仍在原位展开、保留草稿并恢复焦点（inline={IsDescendant(editorCard, activeRows)}, focused={Keyboard.FocusedElement}）");

        // 退出编辑并清除搜索供 AC3 使用
        Click(main, cancel);
        Get<Button>("ClearNoteSearchButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
    }

    private static void VerifyAc3ReentrancyConsistencyFilterAndMinSize(
        MainWindow main,
        FloatingWindow floating,
        DesktopWorkspace workspace,
        string settingsPath,
        MutableClock clock,
        RecordingFaultFileOperations files,
        TagRecord lifeTag,
        TagRecord workTag,
        FrameworkElement root,
        Func<string, FrameworkElement> getRaw,
        Action<bool, string> check,
        Action<string, bool> capture)
    {
        T Get<T>(string name) where T : FrameworkElement => (T)getRaw(name);

        var editorCard = Get<Grid>("NoteEditorCard");
        var editorSurface = Get<Border>("NoteEditorSurface");
        var noteText = Get<TextBox>("NoteText");
        var noteDate = Get<DatePicker>("NoteDate");
        var noteTags = Get<TagSelector>("NoteTags");
        var manageRules = Get<Button>("ManageNoteReminderRulesButton");
        var save = Get<Button>("SaveNoteButton");
        var cancel = Get<Button>("CancelNoteEdit");
        var textError = Get<TextBlock>("NoteTextError");
        var dateError = Get<TextBlock>("NoteDateError");
        var noteSearch = Get<TextBox>("NoteSearch");
        var activeCount = Get<TextBlock>("ActiveNotesCount");
        var activeRows = Get<StackPanel>("ActiveNoteRows");

        // 1. 重复按键（IsRepeat）与快速连点防重入：每次激活至多产生一条变更，不闪出虚假空正文报错
        noteText.Text = "重复CtrlEnter单次提交";
        noteDate.SelectedDate = new DateTime(2026, 7, 18);
        Keyboard.Focus(noteText);
        SettleLayout(main);

        var commitsBeforeCtrlEnter = files.CommitCount;
        RaisePreviewKeyWithRepeat(noteText, Key.Enter, ModifierKeys.Control, isRepeat: true);
        SettleLayout(main);
        check(files.CommitCount == commitsBeforeCtrlEnter &&
              workspace.Snapshot.Settings.Notes.All(n => n.Text != "重复CtrlEnter单次提交"),
            "AC3: 按住 Ctrl+Enter 的 IsRepeat 不得触发提交");

        RaisePreviewKeyWithRepeat(noteText, Key.Enter, ModifierKeys.Control, isRepeat: false);
        RaisePreviewKeyWithRepeat(noteText, Key.Enter, ModifierKeys.Control, isRepeat: true);
        SettleLayout(main);
        check(files.CommitCount == commitsBeforeCtrlEnter + 1 &&
              workspace.Snapshot.Settings.Notes.Count(n => n.Text == "重复CtrlEnter单次提交") == 1 &&
              !textError.IsVisible,
            $"AC3: Ctrl+Enter 连发应只提交一次且不闪出空正文报错（commits={files.CommitCount - commitsBeforeCtrlEnter}）");

        noteText.Text = "重复CtrlS单次提交";
        noteDate.SelectedDate = new DateTime(2026, 7, 18);
        Keyboard.Focus(noteText);
        SettleLayout(main);
        var commitsBeforeCtrlS = files.CommitCount;
        RaisePreviewKeyWithRepeat(noteText, Key.S, ModifierKeys.Control, isRepeat: true);
        SettleLayout(main);
        check(files.CommitCount == commitsBeforeCtrlS, "AC3: 按住 Ctrl+S 的 IsRepeat 不得触发提交");
        RaisePreviewKeyWithRepeat(noteText, Key.S, ModifierKeys.Control, isRepeat: false);
        RaisePreviewKeyWithRepeat(noteText, Key.S, ModifierKeys.Control, isRepeat: true);
        SettleLayout(main);
        check(files.CommitCount == commitsBeforeCtrlS + 1 &&
              workspace.Snapshot.Settings.Notes.Count(n => n.Text == "重复CtrlS单次提交") == 1 &&
              !textError.IsVisible,
            $"AC3: Ctrl+S 连发应只提交一次（commits={files.CommitCount - commitsBeforeCtrlS}）");

        // SaveNoteButton 键盘 IsRepeat 拦截 + 快速连点双发仅提交一次
        noteText.Text = "快速连点单次提交";
        noteDate.SelectedDate = new DateTime(2026, 7, 18);
        Keyboard.Focus(save);
        SettleLayout(main);
        var repeatEnterHandled = RaisePreviewKeyWithRepeat(save, Key.Enter, ModifierKeys.None, isRepeat: true);
        var repeatSpaceHandled = RaisePreviewKeyWithRepeat(save, Key.Space, ModifierKeys.None, isRepeat: true);
        check(repeatEnterHandled && repeatSpaceHandled, "AC3: SaveNoteButton 的 Enter/Space IsRepeat 必须被拦截");

        var commitsBeforeDoubleClick = files.CommitCount;
        save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        check(files.CommitCount == commitsBeforeDoubleClick + 1 &&
              workspace.Snapshot.Settings.Notes.Count(n => n.Text == "快速连点单次提交") == 1 &&
              !textError.IsVisible,
            $"AC3: 快速连点添加按钮应只提交一次且不闪出空正文报错（commits={files.CommitCount - commitsBeforeDoubleClick}, textErr={textError.IsVisible}）");

        // 正向对照：紧接着输入不同正文仍可立即提交
        noteText.Text = "正向对照紧随提交";
        noteDate.SelectedDate = new DateTime(2026, 7, 18);
        SettleLayout(main);
        var commitsBeforePositive = files.CommitCount;
        Click(main, save);
        check(files.CommitCount == commitsBeforePositive + 1 &&
              workspace.Snapshot.Settings.Notes.Count(n => n.Text == "正向对照紧随提交") == 1,
            "AC3: 正向对照——防重入后输入新正文必须立即允许正常提交");

        // 编辑态快速连点也只提交一次
        var targetEditNote = workspace.Snapshot.Settings.Notes.Single(n => n.Text == "正向对照紧随提交");
        var targetEditRow = FindNoteRow(activeRows, targetEditNote.Id);
        VisualDescendants<Button>(targetEditRow).Single(b => Equals(b.Content, "编辑"))
            .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        noteText.Text = "编辑态快速连点完成";
        SettleLayout(main);
        var commitsBeforeEditDoubleClick = files.CommitCount;
        save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        check(files.CommitCount == commitsBeforeEditDoubleClick + 1 &&
              workspace.Snapshot.Settings.Notes.Single(n => n.Id == targetEditNote.Id).Text == "编辑态快速连点完成" &&
              !textError.IsVisible,
            $"AC3: 编辑态快速连点保存应只提交一次（commits={files.CommitCount - commitsBeforeEditDoubleClick}）");

        // 2. 筛选保活与双窗一致：筛选开启时新增/修改导致隐藏项不得强行清空筛选；清除筛选后两窗分组、计数、提醒摘要与磁盘一致
        noteSearch.Text = "照片";
        WindowValidationInput.RaisePreviewKey(noteSearch, Key.Enter);
        SettleLayout(main);
        WindowValidationInput.Pump(floating.Dispatcher);
        floating.UpdateLayout();

        var filteredNoteRuleDue = new DateTimeOffset(2026, 7, 19, 1, 30, 0, TimeSpan.Zero); // 09:30 北京时间
        noteText.Text = "隐藏于筛选下的新便签";
        noteDate.SelectedDate = new DateTime(2026, 7, 19);
        noteTags.SetSelection([workTag.Id]);
        WindowScenarioAccess.SetMainNoteReminderRules(main, [new AbsoluteOnceReminderRule("r392-hidden", filteredNoteRuleDue)]);
        SettleLayout(main);
        var commitsBeforeHiddenAdd = files.CommitCount;
        Click(main, save);
        WindowValidationInput.Pump(floating.Dispatcher);
        floating.UpdateLayout();

        check(files.CommitCount == commitsBeforeHiddenAdd + 1 &&
              workspace.Snapshot.Filter.NoteSearch == "照片" &&
              noteSearch.Text == "照片" &&
              activeCount.Text == "1" &&
              workspace.Snapshot.Settings.Notes.Any(n => n.Text == "隐藏于筛选下的新便签"),
            $"AC3: 筛选激活时新增不匹配便签不得强行清空用户筛选（filter='{workspace.Snapshot.Filter.NoteSearch}', activeCount='{activeCount.Text}'）");

        // 编辑当前筛选可见项使其不再匹配筛选：同样不得清空筛选且焦点安全落到可见控件
        var visiblePhoto = workspace.Snapshot.Settings.Notes.Single(n => n.Text == "回家路上取冲洗好的照片。");
        var visiblePhotoRow = FindNoteRow(activeRows, visiblePhoto.Id);
        VisualDescendants<Button>(visiblePhotoRow).Single(b => Equals(b.Content, "编辑"))
            .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        noteText.Text = "回家路上取冲洗好的胶卷。";
        SettleLayout(main);
        Click(main, save);
        check(workspace.Snapshot.Filter.NoteSearch == "照片" &&
              noteSearch.Text == "照片" &&
              activeCount.Text == "0" &&
              Keyboard.FocusedElement is Control { IsVisible: true, IsEnabled: true },
            $"AC3: 编辑使目标项被当前筛选隐藏时不得清空筛选，且焦点须落到可见控件（filter='{workspace.Snapshot.Filter.NoteSearch}', focused={Keyboard.FocusedElement}）");

        // 清除筛选后核对管理窗口、悬浮窗与磁盘重开三方分组、计数与提醒摘要一致
        Get<Button>("ClearNoteSearchButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        floating.UpdateTime(clock.UtcNow);
        WindowValidationInput.Pump(floating.Dispatcher);
        floating.UpdateLayout();

        var reloaded = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
        var expectedActiveCount = reloaded.Snapshot.VisibleNotes.Count(n => !n.IsCompleted);
        var mainVisibleCards = VisualDescendants<NoteSelectionCard>(activeRows).Where(c => c.IsVisible).ToArray();
        var floatingRows = (StackPanel)floating.FindName("FloatingRows");
        var floatingCards = floatingRows.Children.OfType<Border>().ToArray();
        var floatingNoteTexts = VisualDescendants<TextBlock>(floatingRows).Select(t => t.Text).ToArray();
        var hiddenNote = reloaded.Snapshot.Settings.Notes.Single(n => n.Text == "隐藏于筛选下的新便签");
        var mainJuly19Section = GetDateSections(activeRows).Single(s => s.DateKey == "2026-07-19");
        var mainHiddenCard = FindNoteRow(mainJuly19Section.Rows, hiddenNote.Id);
        var mainHiddenSummary = VisualDescendants<TextBlock>(mainHiddenCard)
            .SingleOrDefault(t => AutomationProperties.GetAutomationId(t) == MainWindow.NoteCardReminderSummaryAutomationId);

        check(activeCount.Text == expectedActiveCount.ToString(CultureInfo.InvariantCulture) &&
              mainVisibleCards.Length == expectedActiveCount &&
              floatingCards.Length == expectedActiveCount &&
              floatingNoteTexts.Contains("隐藏于筛选下的新便签", StringComparer.Ordinal) &&
              floatingNoteTexts.Any(t => t.Contains("09:30", StringComparison.Ordinal)) &&
              mainHiddenSummary is { IsVisible: true } &&
              mainHiddenSummary.Text.Contains("09:30", StringComparison.Ordinal),
            $"AC3: 提交后管理窗与悬浮窗的分组、计数和提醒摘要必须一致（expected={expectedActiveCount}, mainCount={activeCount.Text}, mainCards={mainVisibleCards.Length}, floatingCards={floatingCards.Length}, mainSummary='{mainHiddenSummary?.Text}'）");

        // 3. 最小尺寸 720x560 下核验原位编辑态与错误态按钮完整可达、无水平溢出、真实命中测试通过
        main.Width = 720;
        main.Height = 560;
        SettleLayout(main);

        var targetForMinSize = workspace.Snapshot.Settings.Notes.Single(n => n.Text == "回家路上取冲洗好的胶卷。");
        var minSizeRow = FindNoteRow(activeRows, targetForMinSize.Id);
        VisualDescendants<Button>(minSizeRow).Single(b => Equals(b.Content, "编辑"))
            .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        editorCard.BringIntoView();
        SettleLayout(main);

        var editorRect720 = Bounds(editorSurface, root);
        var textRect720 = Bounds(noteText, root);
        var dateRect720 = Bounds(noteDate, root);
        var saveRect720 = Bounds(save, root);
        var cancelRect720 = Bounds(cancel, root);
        var rulesRect720 = Bounds(manageRules, root);
        var tagsRect720 = Bounds(noteTags, root);
        var listRect720 = Bounds(Get<ScrollViewer>("NotesListRegion"), root);

        check(editorRect720.Left >= -GeometryTolerance && editorRect720.Right <= 720 + GeometryTolerance &&
              textRect720.Width >= 100 &&
              dateRect720.Right <= editorRect720.Right + GeometryTolerance &&
              saveRect720.Right <= editorRect720.Right + GeometryTolerance &&
              cancelRect720.Right <= editorRect720.Right + GeometryTolerance &&
              rulesRect720.Right <= editorRect720.Right + GeometryTolerance &&
              tagsRect720.Right <= editorRect720.Right + GeometryTolerance &&
              saveRect720.Bottom <= listRect720.Bottom + GeometryTolerance &&
              cancelRect720.Bottom <= listRect720.Bottom + GeometryTolerance &&
              IsHitReachable(root, save) && IsHitReachable(root, cancel) && IsHitReachable(root, manageRules),
            $"AC3: 720x560 最小尺寸下原位编辑态所有关键控件与按钮必须完整可达且无裁切（editor={editorRect720}, textW={textRect720.Width:0.#}, save={saveRect720}, cancel={cancelRect720}, list={listRect720}）");
        capture("05-inline-edit-720", true);

        // 720x560 错误态可达性检查
        noteText.Text = string.Empty;
        noteDate.SelectedDate = null;
        SettleLayout(main);
        Click(main, save);
        editorCard.BringIntoView();
        SettleLayout(main);

        var textErr720 = Bounds(textError, root);
        var dateErr720 = Bounds(dateError, root);
        var saveErr720 = Bounds(save, root);
        var cancelErr720 = Bounds(cancel, root);
        var editorErr720 = Bounds(editorSurface, root);
        check(textError.IsVisible && dateError.IsVisible &&
              textErr720.Right <= editorErr720.Right + GeometryTolerance &&
              dateErr720.Right <= editorErr720.Right + GeometryTolerance &&
              !textErr720.IntersectsWith(dateErr720) &&
              saveErr720.Right <= editorErr720.Right + GeometryTolerance &&
              cancelErr720.Right <= editorErr720.Right + GeometryTolerance &&
              IsHitReachable(root, save) && IsHitReachable(root, cancel),
            $"AC3: 720x560 错误态下字段错误提示与保存/取消按钮必须不重叠且完整可达（textErr={textErr720}, dateErr={dateErr720}, save={saveErr720}, cancel={cancelErr720}）");
        capture("06-error-state-720", false);

        Click(main, cancel);
    }

    private sealed record DateSectionHandle(string DateKey, Button Toggle, StackPanel Rows);

    private static DateSectionHandle[] GetDateSections(StackPanel container) =>
        container.Children.OfType<Grid>()
            .Where(g => g.Uid == "NoteDateTimelineSection")
            .Select(section =>
            {
                var toggle = VisualDescendants<Button>(section).Single(b => b.Uid == "NoteDateDisclosure");
                var host = VisualDescendants<Border>(section).Single(b => b.Uid == "NoteDateRowsReveal");
                var rows = VisualDescendants<StackPanel>(host).Single(p => p.Uid == "NoteDateRows");
                return new DateSectionHandle((string)toggle.Tag, toggle, rows);
            })
            .ToArray();

    private static NoteSelectionCard FindNoteRow(DependencyObject root, string noteId) =>
        VisualDescendants<NoteSelectionCard>(root)
            .Single(card => string.Equals(card.Tag as string, noteId, StringComparison.OrdinalIgnoreCase));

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

    private static void CaptureAtDpi(FrameworkElement root, string directory, string id, double dpi)
    {
        if (!ValidationReport.ShouldCaptureAuxiliaryEvidence()) return;
        var scale = dpi / 96.0;
        var pixelWidth = Math.Max(1, (int)Math.Round(root.ActualWidth * scale));
        var pixelHeight = Math.Max(1, (int)Math.Round(root.ActualHeight * scale));
        var shot = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);
        shot.Render(root);
        using var file = File.Create(Path.Combine(directory, id + ".png"));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(shot));
        encoder.Save(file);
    }

    private static void Click(MainWindow main, Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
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
                    ?? throw new InvalidOperationException("无法设置 KeyEventArgs.IsRepeat 以测试重复按键。");
                field.SetValue(args, true);
            }
        }

        using (MainShortcutInput.InjectModifiers(args, modifiers))
        {
            target.RaiseEvent(args);
        }

        return args.Handled;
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
        string diagnosticPath,
        string assetRoot) =>
        new(workspace, new DiagnosticLogger(diagnosticPath), assetRoot)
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

    private static bool IsDescendant(DependencyObject candidate, DependencyObject ancestor)
    {
        for (var current = candidate; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }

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
