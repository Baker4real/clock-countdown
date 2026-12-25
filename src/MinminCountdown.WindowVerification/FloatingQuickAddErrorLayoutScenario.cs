using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #318：沿 #297 的真实悬浮窗与公共视觉树 seam 验收快速新增出错态布局：
// 字段区在命令区限高内滚动，“添加”动作行固定在命令区底部不随字段滚动，
// 出错态下“添加”完整位于视口内且可点击，展开回顶、收起态命中高度与 Tab 顺序均保持不变。
internal static class FloatingQuickAddErrorLayoutScenario
{
    internal const string FactName = "FloatingQuickAddActionPinnedInErrorState";
    internal const string FactMeaning =
        "悬浮窗快速新增使用 319 DIP 纯暖白固定闭环外壳、四边 1 DIP/6 DIP 圆角/12 DIP 阴影、24 DIP 顶壳与固定 18x3 珊瑚短标；" +
        "字段区接入共享滚动渐隐而底栏及 1 DIP 分隔固定；提醒按钮含铃铛和动态条数，零规则摘要折叠，显隐复用可中断 HeightRevealMotion；" +
        "原有出错可达、展开回顶、170 DIP 限高与 Tab 顺序不变（#318/#366）";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Single(
            FactName,
            FactMeaning,
            theme => Run(theme, FactMeaning),
            weightMs: 15300,
            profile: FactCostProfile.SleepHeavy)
    ];

    private static readonly DateTimeOffset FixtureUtc = new(2038, 7, 8, 1, 0, 0, TimeSpan.Zero);

    private sealed class UndoClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = FixtureUtc;
    }

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme, string meaning)
    {
        var settingsPath = Path.Combine(
            Path.GetTempPath(),
            $"MinminCountdown-floating-quickadd-318-{Guid.NewGuid():N}.settings.json");
        FloatingWindow? floating = null;
        try
        {
            var clock = new UndoClock();
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            var today = workspace.Snapshot.BeijingNow.Date;
            SeedNote(workspace, "下午和同事同步下周安排。", today);
            SeedNote(workspace, "核对本周版本清单与发布准备。", today.AddDays(-1));

            using var calendar = new HolidayCalendar(AppContext.BaseDirectory);
            floating = new FloatingWindow(
                workspace,
                calendar,
                new StubManagerHost(),
                AppContext.BaseDirectory);
            ShowAndWaitFirstFrame(floating);

            var root = floating.Content as FrameworkElement
                ?? throw new InvalidOperationException("悬浮窗根视觉不可用。");
            var taskCard = FindNamed<Border>(floating, "TaskCard");
            var notesButton = FindNamed<ToggleButton>(floating, "FloatingNotesButton");
            var commandArea = FindNamed<FrameworkElement>(floating, "FloatingNotesCommandArea");
            var commandScroller = FindNamed<ScrollViewer>(floating, "FloatingNotesCommandScroller");
            var noteEntry = FindNamed<Border>(floating, "FloatingNoteEntry");
            var topShell = FindNamed<Border>(floating, "FloatingQuickAddTopShell");
            var shortMarker = FindNamed<Border>(floating, "FloatingQuickAddShortMarker");
            var footerDivider = FindNamed<Border>(floating, "FloatingQuickAddFooterDivider");
            var reminderSummary = FindNamed<TextBlock>(floating, "FloatingReminderRulesSummary");
            var noteText = FindNamed<TextBox>(floating, "FloatingNoteText");
            var noteTextError = FindNamed<TextBlock>(floating, "FloatingNoteTextError");
            var noteDate = FindNamed<DatePicker>(floating, "FloatingNoteDate");
            var noteDateError = FindNamed<TextBlock>(floating, "FloatingNoteDateError");
            var manageReminderRules = FindNamed<Button>(floating, "FloatingManageReminderRules");
            var tagsSelector = FindNamed<TagSelector>(floating, "FloatingTags");
            var addButton = FindNamed<Button>(floating, "FloatingAddNote");
            var commandBar = FindNamed<FrameworkElement>(floating, "FloatingNotesCommandBar");
            var addToggle = FindNamed<Button>(floating, "FloatingAddNoteToggle");
            var searchButton = FindNamed<Button>(floating, "FloatingSearchNotes");
            var settingsButton = FindNamed<Button>(floating, "FloatingOpenSettings");

            Click(notesButton, floating);
            Require(noteEntry.Visibility == Visibility.Collapsed, "切换到便签工作区后快速新增默认应处于收起态。");
            Require(addToggle.ActualHeight >= 37.5 && searchButton.ActualHeight >= 37.5 && settingsButton.ActualHeight >= 37.5,
                $"收起态底部命令三按钮命中高度必须保持 38 DIP：toggle={addToggle.ActualHeight:0.##}，search={searchButton.ActualHeight:0.##}，settings={settingsButton.ActualHeight:0.##}。");
            var collapsedBarBounds = Bounds(commandBar, root);
            RequireSettingsContent(settingsButton, "收起态");
            var collapsedCommandHeight = Math.Max(commandArea.ActualHeight, commandScroller.ActualHeight);
            Require(collapsedCommandHeight <= 170.5,
                $"收起态命令区高度不应超过 170 DIP：actual={collapsedCommandHeight:0.##}。");

            // 1. 展开常态：命令区守住 170 限高，“添加”完整可见可点；滚动字段时“添加”纹丝不动、正文向上滚动。
            Click(addToggle, floating);
            Require(noteEntry.IsVisible && addButton.IsVisible && addButton.IsEnabled,
                "展开快速新增后表单与“添加”按钮必须可见可用。");
            Require(noteEntry.BorderThickness == new Thickness(1) && noteEntry.CornerRadius == new CornerRadius(6) &&
                    Math.Abs(noteEntry.ActualWidth - 319) <= 0.5 &&
                    BrushMatches(noteEntry.Background, floating.TryFindResource("PearlBrush") as Brush) &&
                    noteEntry.Effect is DropShadowEffect { BlurRadius: 12 },
                "快速新增必须是 319 DIP 珠光白、完整四边 1 DIP、6 DIP 圆角与 12 DIP 柔和阴影的固定外壳。");
            Require(IsSameOrDescendant(commandScroller, noteEntry) && IsSameOrDescendant(addButton, noteEntry) &&
                    !IsSameOrDescendant(topShell, commandScroller) && !IsSameOrDescendant(addButton, commandScroller),
                "固定外壳必须同时承载滚动字段、固定顶壳和固定底栏，顶壳与底栏不得位于字段 ScrollViewer 内。");
            Require(topShell.Height == 24 && shortMarker.Width == 18 && shortMarker.Height == 3 &&
                    footerDivider.Height == 1,
                "顶壳应为 24 DIP 并固定 18x3 珊瑚短标，底栏前应有 1 DIP 暖粉分隔线。");
            Require(reminderSummary.Visibility == Visibility.Collapsed,
                "零规则且无校验提示时静态提醒摘要必须折叠。");
            Require(noteText.Text.Length == 0 && commandScroller.VerticalOffset <= 0.5,
                $"快速新增首次展开应为空白且停在顶部：offset={commandScroller.VerticalOffset:0.##}。");
            RequireCompletelyInsideClipViewport(noteText, commandScroller, root, "零规则首次展开的正文框");
            RequireCompletelyInsideClipViewport(noteDate, commandScroller, root, "零规则首次展开的日期框");
            RequireCompletelyInsideClipViewport(manageReminderRules, commandScroller, root, "零规则首次展开的提醒入口");
            var emptyTextHeight = noteText.ActualHeight;
            var captureDirectory = CreateCaptureDirectory();
            Capture(floating, root, captureDirectory, "floating-quick-add-zero-rules.png");
            var reminderButtonText = VisualDescendants<TextBlock>(manageReminderRules)
                .SingleOrDefault(text => text.Name == "FloatingManageReminderRulesText");
            Require(reminderButtonText is not null &&
                    VisualDescendants<System.Windows.Shapes.Path>(manageReminderRules).Any(path =>
                        ReferenceEquals(path.Data, floating.FindResource("IconBellOutlineGeometry"))),
                "提醒规则按钮必须左嵌共享铃铛图标和动态文字槽。");
            WindowScenarioAccess.SetFloatingReminderRules(floating,
                [new AbsoluteOnceReminderRule("quick-add-count", FixtureUtc.AddDays(1))]);
            Settle(floating);
            Require(reminderSummary.IsVisible && reminderSummary.Text.Contains("1", StringComparison.Ordinal) &&
                    reminderButtonText?.Text.Contains("1", StringComparison.Ordinal) == true,
                "经真实编辑器新增一条规则后按钮与摘要都必须动态显示条数。");
            WindowScenarioAccess.SetFloatingReminderRules(floating, Array.Empty<ReminderRule>());
            Settle(floating);
            Require(reminderSummary.Visibility == Visibility.Collapsed && reminderButtonText?.Text.Contains("0", StringComparison.Ordinal) != true,
                "规则清零后摘要重新折叠且按钮不残留旧条数。");
            var expandedCommandLimitHeight = ResolveCommandOuterElement(commandArea, commandScroller).ActualHeight;
            Require(expandedCommandLimitHeight <= 170.5,
                $"展开态命令区高度必须守住 170 DIP 限高，实际为 {expandedCommandLimitHeight:0.##}。");
            var footerButtons = new[] { tagsSelector.PopupTrigger, addButton, addToggle, searchButton, settingsButton };
            var tagText = VisualDescendants<TextBlock>(tagsSelector.PopupTrigger).Single(text => text.Text == "选择标签");
            var tagBounds = Bounds(tagText, tagsSelector.PopupTrigger);
            Require(tagText.IsVisible && tagBounds.Left >= 0 && tagBounds.Right <= tagsSelector.PopupTrigger.ActualWidth + 0.5,
                $"选择标签文案被裁切：text={tagBounds}, button={tagsSelector.PopupTrigger.RenderSize}。");
            var previousRight = Bounds(noteEntry, root).Left;
            foreach (var button in footerButtons)
            {
                var label = AutomationProperties.GetName(button);
                RequireCompletelyVisibleAndClickable(button, root, taskCard, label);
                var bounds = Bounds(button, root);
                Require(bounds.Width >= 37.5 && bounds.Left >= previousRight - 0.5 && bounds.Right <= 421.5,
                    $"快速新增底栏按钮须完整分列且位于居中卡片安全区内：{label}={bounds}，previousRight={previousRight:0.##}。");
                previousRight = bounds.Right;
            }

            // #350：用真实行框测量两行高度，避免只检查首末行索引而漏掉半行裁切。
            noteText.Text = "第一行\r\n第二行";
            Settle(floating);
            RequireCompletelyInsideClipViewport(noteText, commandScroller, root, "两行正文框");
            var textHost = noteText.Template.FindName("PART_ContentHost", noteText) as ScrollViewer
                ?? throw new InvalidOperationException("快速新增正文框缺少滚动宿主。");
            var textViewport = Bounds(textHost, noteText);
            var firstLine = noteText.GetRectFromCharacterIndex(0);
            var secondLine = noteText.GetRectFromCharacterIndex(noteText.Text.Length - 1);
            Require(!firstLine.IsEmpty && !secondLine.IsEmpty && secondLine.Top > firstLine.Top &&
                    firstLine.Top >= textViewport.Top - 0.5 && secondLine.Bottom <= textViewport.Bottom + 0.5 &&
                    secondLine.Bottom - firstLine.Top <= emptyTextHeight + 0.5,
                $"快速新增正文框须能完整显示两行：blankHeight={emptyTextHeight:0.##}，viewport={textViewport}，first={firstLine}，second={secondLine}。");

            Capture(floating, root, captureDirectory, "floating-quick-add-two-lines.png");
            VerifyUndoLayout(floating, workspace, clock, root, footerButtons);
            RequireSettingsContent(settingsButton, "展开态");
            var longText = new string('敏', 60);
            noteText.Text = longText;
            Settle(floating);
            Require(commandScroller.ScrollableHeight > 0.5,
                $"输入长正文后字段区应真实可滚动，实际 ScrollableHeight={commandScroller.ScrollableHeight:0.##}。");
            var addBoundsBeforeScroll = Bounds(addButton, root);
            var topShellBoundsBeforeScroll = Bounds(topShell, root);
            var markerBoundsBeforeScroll = Bounds(shortMarker, root);
            var dividerBoundsBeforeScroll = Bounds(footerDivider, root);
            var textBoundsBeforeScroll = Bounds(noteText, root);
            commandScroller.ScrollToBottom();
            Settle(floating);
            Require(commandScroller.VerticalOffset > 0.5,
                $"字段区滚到底后 VerticalOffset 应大于 0，实际为 {commandScroller.VerticalOffset:0.##}。");
            var addBoundsAfterScroll = Bounds(addButton, root);
            var textBoundsAfterScroll = Bounds(noteText, root);
            Require(textBoundsAfterScroll.Top < textBoundsBeforeScroll.Top - 0.5,
                $"滚动字段区时正文输入框应随之上移：before={textBoundsBeforeScroll.Top:0.##}，after={textBoundsAfterScroll.Top:0.##}。");
            Require(Math.Abs(addBoundsAfterScroll.Top - addBoundsBeforeScroll.Top) <= 0.5 &&
                    Math.Abs(addBoundsAfterScroll.Bottom - addBoundsBeforeScroll.Bottom) <= 0.5,
                $"字段区滚动时“添加”所在动作行必须固定在命令区底部不得移动：before={addBoundsBeforeScroll}，after={addBoundsAfterScroll}。");
            Require(Bounds(topShell, root) == topShellBoundsBeforeScroll &&
                    Bounds(shortMarker, root) == markerBoundsBeforeScroll &&
                    Bounds(footerDivider, root) == dividerBoundsBeforeScroll,
                "字段滚动时顶壳、珊瑚短标与底部分隔线必须固定，不得随内容滚走。");
            RequireCompletelyVisibleAndClickable(addButton, root, taskCard, "字段滚到底时的“添加”按钮");
            commandScroller.ApplyTemplate();
            var commandPresenter = commandScroller.Template.FindName("PART_ScrollContentPresenter", commandScroller) as ScrollContentPresenter
                ?? throw new InvalidOperationException("快速新增字段区缺少真实 ScrollContentPresenter。");
            Require(WindowValidationInput.WaitUntil(floating.Dispatcher,
                    () => commandPresenter.OpacityMask is LinearGradientBrush, 2500),
                "快速新增滚到底后必须接入共享滚动上下文提示。");
            Require(commandPresenter.OpacityMask is LinearGradientBrush bottomMask &&
                    Math.Abs(bottomMask.GradientStops.First().Color.A - 46) <= 1 &&
                    bottomMask.GradientStops.Last().Color.A == 255,
                "快速新增底部态应出现上方 0.18 渐隐且底缘保持完全不透明。");
            commandScroller.ScrollToHome();
            Settle(floating);
            Require(WindowValidationInput.WaitUntil(floating.Dispatcher,
                    () => commandPresenter.OpacityMask is LinearGradientBrush, 2500),
                "快速新增回顶后必须保留下缘滚动提示。");
            Require(commandPresenter.OpacityMask is LinearGradientBrush topMask &&
                    topMask.GradientStops.First().Color.A == 255 &&
                    Math.Abs(topMask.GradientStops.Last().Color.A - 26) <= 1,
                "快速新增顶部态应保留下方 0.10 渐隐且顶缘保持完全不透明。");

            // 2. 正文留空出错态：多出一行错误，“添加”仍完整位于视口内并可点击；错误文案与输入框同时可见。
            noteText.Text = string.Empty;
            commandScroller.ScrollToHome();
            Settle(floating);
            ActivateForKeyboard(floating);
            Click(addButton, floating);
            Require(noteTextError.IsVisible &&
                    string.Equals(noteTextError.Text, "请先写下便签内容。", StringComparison.Ordinal),
                $"正文留空提交后应显示字段错误，实际 visible={noteTextError.IsVisible}，text=「{noteTextError.Text}」。");
            Require(noteText.IsKeyboardFocusWithin, "正文留空出错后焦点应回到正文输入框。");
            RequireCompletelyInsideClipViewport(noteText, commandScroller, root, "正文出错态下的正文输入框");
            RequireCompletelyInsideClipViewport(noteTextError, commandScroller, root, "正文出错态下的错误文案");
            RequireCompletelyVisibleAndClickable(addButton, root, taskCard, "正文出错态下的“添加”按钮");
            RequireCompletelyVisibleAndClickable(addToggle, root, taskCard, "正文出错态下的“收起”按钮");
            Capture(floating, root, captureDirectory, "floating-quick-add-error.png");

            // 修正正文后不滚动即可直接点击“添加”提交成功并自动收起。
            var countBeforeSubmit = workspace.Snapshot.Settings.Notes.Count;
            noteText.Text = "出错修正后直接提交";
            Settle(floating);
            RequireCompletelyVisibleAndClickable(addButton, root, taskCard, "修正正文后的“添加”按钮");
            Click(addButton, floating);
            Require(workspace.Snapshot.Settings.Notes.Count == countBeforeSubmit + 1 &&
                    noteEntry.Visibility == Visibility.Collapsed,
                "修正正文后直接点击“添加”必须保存成功并收起快速新增表单。");

            // 3. 日期留空出错态：日期错误可见且“添加”仍完整位于视口内可点击。
            Click(addToggle, floating);
            noteText.Text = "日期错误校验便签";
            noteDate.SelectedDate = null;
            Settle(floating);
            Click(addButton, floating);
            Require(noteDateError.IsVisible &&
                    string.Equals(noteDateError.Text, "请选择便签日期。", StringComparison.Ordinal),
                $"日期留空提交后应显示日期字段错误，实际 visible={noteDateError.IsVisible}，text=「{noteDateError.Text}」。");
            Require(noteDate.IsKeyboardFocusWithin, "日期留空出错后焦点应回到日期框。");
            RequireCompletelyInsideClipViewport(noteDate, commandScroller, root, "日期出错态下的日期框");
            RequireCompletelyInsideClipViewport(noteDateError, commandScroller, root, "日期出错态下的错误文案");
            RequireCompletelyVisibleAndClickable(addButton, root, taskCard, "日期出错态下的“添加”按钮");
            Capture(floating, root, captureDirectory, "floating-quick-add-date-error.png");

            noteDate.SelectedDate = today;
            Settle(floating);
            Click(addButton, floating);
            Require(workspace.Snapshot.Settings.Notes.Count == countBeforeSubmit + 2 &&
                    noteEntry.Visibility == Visibility.Collapsed,
                "补回日期后直接点击“添加”必须保存成功并收起表单。");

            // 4. 每次展开从表单顶部开始（点“收起”和提交成功两条收起路径均守住），收起后命令栏几何与命中高度不变。
            VerifyReopensAtTop(
                floating,
                root,
                commandScroller,
                noteEntry,
                noteText,
                addToggle,
                longText,
                "点“收起”收起",
                () => Click(addToggle, floating));
            VerifyReopensAtTop(
                floating,
                root,
                commandScroller,
                noteEntry,
                noteText,
                addToggle,
                "提交复位便签-" + longText,
                "提交成功收起",
                () => Click(addButton, floating));

            var restoredBarBounds = Bounds(commandBar, root);
            Require(Math.Abs(restoredBarBounds.X - collapsedBarBounds.X) <= 0.5 &&
                    Math.Abs(restoredBarBounds.Y - collapsedBarBounds.Y) <= 0.5 &&
                    Math.Abs(restoredBarBounds.Width - collapsedBarBounds.Width) <= 0.5 &&
                    Math.Abs(restoredBarBounds.Height - collapsedBarBounds.Height) <= 0.5,
                $"收起后底部命令行几何必须与常态一致：before={collapsedBarBounds}，after={restoredBarBounds}。");
            Require(addToggle.ActualHeight >= 37.5 && searchButton.ActualHeight >= 37.5 && settingsButton.ActualHeight >= 37.5,
                $"收起后底部命令三按钮命中高度必须保持 38 DIP：toggle={addToggle.ActualHeight:0.##}，search={searchButton.ActualHeight:0.##}，settings={settingsButton.ActualHeight:0.##}。");

            // 5. Tab 顺序不变：正文 → 日期 → 提醒规则 → 标签 → 添加 → 收起 → 搜索 → 设置。
            Click(addToggle, floating);
            ActivateForKeyboard(floating);
            Require(Keyboard.Focus(noteText) == noteText, "未能把键盘焦点送到快速新增正文框。");
            Settle(floating);
            var expectedOrder = new (string Name, DependencyObject Container)[]
            {
                ("FloatingNoteText", noteText),
                ("FloatingNoteDate", noteDate),
                ("FloatingManageReminderRules", manageReminderRules),
                ("FloatingTags", tagsSelector),
                ("FloatingAddNote", addButton),
                ("FloatingAddNoteToggle", addToggle),
                ("FloatingSearchNotes", searchButton),
                ("FloatingOpenSettings", settingsButton)
            };
            VerifyTabSequence(floating, expectedOrder);

            Click(addToggle, floating);
            VerifyHeightRevealMotion(floating, theme, noteEntry, addToggle);
            FloatingQuickAddJourneyScenario.Run(theme);
            return (true, meaning);
        }
        finally
        {
            if (floating is not null)
            {
                floating.FloatingNotesCommandScroller.ScrollToHome();
                floating.SetQuickAddExpanded(false);
                floating.Close();
                WindowValidationInput.Pump(floating.Dispatcher);
            }
            theme.Apply();
            DeleteSettingsFiles(settingsPath);
        }
    }

    private static void RequireSettingsContent(Button settings, string state)
    {
        var text = VisualDescendants<TextBlock>(settings).Single(item => item.Text == "设置");
        var gear = VisualDescendants<Grid>(settings).Single(grid => grid.Width == 15 && grid.Height == 15);
        var bounds = Bounds(text, settings);
        var icon = Bounds(gear, settings);
        var hit = new Rect(settings.RenderSize);
        hit.Inflate(0.5, 0.5);
        Require(text.IsVisible && gear.IsVisible && bounds.Width > 0 && hit.Contains(bounds) && hit.Contains(icon) &&
                (icon.Right <= bounds.Left || icon.Bottom <= bounds.Top) && AutomationProperties.GetName(settings) == "设置",
            $"{state}设置图文应完整分列：button={settings.RenderSize}, text={bounds}。");
    }

    private static void VerifyUndoLayout(FloatingWindow floating, DesktopWorkspace workspace, UndoClock clock,
        FrameworkElement root, Button[] footerButtons)
    {
        var viewer = floating.FloatingNotesCommandScroller;
        var undo = floating.FloatingDeleteUndoButton;
        var id = workspace.Snapshot.Settings.Notes.First().Id;
        var failures = new List<string>();
        var originalFocus = Keyboard.FocusedElement;
        try
        {
            ActivateForKeyboard(floating);
            Keyboard.Focus(floating.FloatingNoteText);
            Require(workspace.ApplyWithUndo(new SetNoteCompletionChange(id, true), WorkspaceUndoSurface.Floating).Succeeded,
                "快速新增夹具未能完成便签。");
            CheckLayout("完成", true);
            Click(undo, floating);
            Require(workspace.Snapshot.Settings.Notes.Any(note => note.Id == id && !note.IsCompleted), "撤销完成未恢复便签。");
            CheckLayout("撤销后", false);
            Require(workspace.ApplyWithUndo(new DeleteNoteChange(id), WorkspaceUndoSurface.Floating).Succeeded,
                "快速新增夹具未能删除便签。");
            CheckLayout("删除", true);
            clock.UtcNow = clock.UtcNow.AddSeconds(10);
            workspace.ExpireUndoIfDue();
            Require(workspace.UndoOffer is null, "删除撤销未在十秒后到期。");
            CheckLayout("到期后", false);
            Require(failures.Count == 0, string.Join(" | ", failures));
        }
        finally
        {
            floating.DismissDeleteUndo(workspace);
            if (originalFocus is not null) Keyboard.Focus(originalFocus);
            else Keyboard.ClearFocus();
            viewer.ScrollToHome();
            Settle(floating);
        }

        void CheckLayout(string state, bool offered)
        {
            Settle(floating);
            var viewport = Bounds(viewer, root);
            var action = Bounds(undo, root);
            var message = Bounds(floating.FloatingDeleteUndoText, root);
            var marker = Bounds(floating.FloatingQuickAddShortMarker, root);
            Require(floating.FloatingDeleteUndoText.IsVisible && message.Width > 0 && message.Left >= marker.Right &&
                    message.Bottom <= viewport.Top && message.Right <= (offered ? action.Left : 421.5),
                $"{state}提示文字与短标、操作或字段重叠：message={message}, marker={marker}, undo={action}。");
            var fields = new FrameworkElement[] { floating.FloatingNoteText, floating.FloatingNoteDate, floating.FloatingManageReminderRules };
            if (floating.FloatingNotesCommandArea.ActualHeight > 170.5 || !floating.FloatingNoteText.IsKeyboardFocusWithin ||
                fields.Any(field => !field.IsVisible || Bounds(field, root).Top < viewport.Top - 0.5 ||
                    Bounds(field, root).Bottom > viewport.Bottom + 0.5) || undo.IsVisible != offered ||
                offered && (action.Height < 27.5 || action.Right > 421.5 || action.Bottom > viewport.Top + 0.5 ||
                    root.InputHitTest(new Point(action.Left + action.Width / 2, action.Top + action.Height / 2))
                        is not DependencyObject hit || !IsSameOrDescendant(hit, undo)))
            {
                failures.Add($"{state}字段或撤销不可达：viewport={viewport}, date={Bounds(floating.FloatingNoteDate, root)}, undo={action}, focus={floating.FloatingNoteText.IsKeyboardFocusWithin}");
            }
            foreach (var button in footerButtons)
                RequireCompletelyVisibleAndClickable(button, root, floating.TaskCard, state + AutomationProperties.GetName(button));
        }
    }

    private static void VerifyHeightRevealMotion(
        FloatingWindow floating,
        ApplicationTheme theme,
        Border shell,
        Button toggle)
    {
        double target;
        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
        {
            theme.Apply();
            Click(toggle, floating);
            target = shell.ActualHeight;
            Require(IsExpandedFinal(shell) && target > 0,
                "reduced 快速新增展开必须立即 Auto/1 且无时钟。");
            Click(toggle, floating);
            Require(shell.Visibility == Visibility.Collapsed && !shell.HasAnimatedProperties,
                "reduced 快速新增收起必须立即 Collapsed 且无时钟。");
        }

        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
        {
            theme.Apply();
            PointerClick(toggle);
            var expanding = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 300,
                () => IsRevealMidframe(shell, target));
            Require(expanding.Completed, "快速新增指针展开缺少真实 Height+Opacity 中间帧。");
            PointerClick(toggle);
            var collapsing = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 300,
                () => IsRevealMidframe(shell, target) && shell.Visibility == Visibility.Visible);
            Require(collapsing.Completed, "快速新增中途收起未从当前高度与透明度反向。");
            PointerClick(toggle);
            Require(WindowValidationInput.WaitUntil(floating.Dispatcher, () => IsExpandedFinal(shell), 1000),
                "快速新增展开→收起→展开必须服从最后输入并到 Auto/1。");
            PointerClick(toggle);
            Require(WindowValidationInput.WaitUntil(floating.Dispatcher,
                    () => shell.Visibility == Visibility.Collapsed && !shell.HasAnimatedProperties, 1000),
                "快速新增收起完成才 Collapsed 且必须清钟。");

            floating.Activate();
            Keyboard.Focus(toggle);
            WindowValidationInput.RaisePreviewKey(toggle, Key.Space);
            var immediate = false;
            _ = WindowValidationInput.PumpRenderedFrames(floating.Dispatcher, 300, () =>
            {
                immediate = IsExpandedFinal(shell);
                return true;
            });
            Require(immediate, "快速新增键盘 Space 必须首帧展开且无时钟。");
            Click(toggle, floating);
        }

        theme.Apply();
    }

    private static bool IsRevealMidframe(FrameworkElement host, double target) =>
        host.Visibility == Visibility.Visible && host.HasAnimatedProperties &&
        host.ActualHeight > 0 && host.ActualHeight < target && host.Opacity > 0 && host.Opacity < 1;

    private static bool IsExpandedFinal(FrameworkElement host) =>
        host.Visibility == Visibility.Visible && double.IsNaN(host.Height) && host.ActualHeight > 0 &&
        host.Opacity == 1 && !host.HasAnimatedProperties;

    private static void PointerClick(ButtonBase button)
    {
        button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent
        });
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static bool BrushMatches(Brush? actual, Brush? expected) =>
        actual is SolidColorBrush left && expected is SolidColorBrush right && left.Color == right.Color;

    private static void VerifyReopensAtTop(
        FloatingWindow floating,
        FrameworkElement root,
        ScrollViewer commandScroller,
        Border noteEntry,
        TextBox noteText,
        Button addToggle,
        string textBeforeCollapse,
        string pathLabel,
        Action collapse)
    {
        Click(addToggle, floating);
        noteText.Text = textBeforeCollapse;
        Settle(floating);
        commandScroller.ScrollToBottom();
        Settle(floating);
        Require(noteEntry.IsVisible && commandScroller.VerticalOffset > 0.5,
            $"{pathLabel}前未形成滚动偏移：offset={commandScroller.VerticalOffset:0.##}。");

        collapse();
        Settle(floating);
        Require(noteEntry.Visibility == Visibility.Collapsed,
            $"{pathLabel}后快速新增未收起。");

        Click(addToggle, floating);
        noteText.Text = new string('敏', 60);
        Settle(floating);
        var fields = floating.FindName("FloatingNoteFields") as FrameworkElement
            ?? throw new InvalidOperationException("快速新增缺少滚动字段容器。");
        var fieldsTop = Bounds(fields, root).Top;
        var scrollerTop = Bounds(commandScroller, root).Top;
        Require(noteEntry.IsVisible &&
                commandScroller.ScrollableHeight > 0.5 &&
                commandScroller.VerticalOffset <= 0.5 &&
                Math.Abs(fieldsTop - scrollerTop) <= 0.5,
            $"{pathLabel}后再次展开未回到表单顶部：offset={commandScroller.VerticalOffset:0.##}，" +
            $"scrollable={commandScroller.ScrollableHeight:0.##}，fieldsTop={fieldsTop:0.##}，scrollerTop={scrollerTop:0.##}。");

        Click(addToggle, floating);
        noteText.Text = string.Empty;
        Settle(floating);
    }

    private static void VerifyTabSequence(
        FloatingWindow floating,
        IReadOnlyList<(string Name, DependencyObject Container)> expectedOrder)
    {
        var visited = new List<string>();
        var current = Keyboard.FocusedElement as DependencyObject;
        Require(current is not null, "Tab 顺序验收前键盘焦点为空。");
        var initialMatch = MatchContainer(current!, expectedOrder);
        Require(initialMatch == expectedOrder[0].Name,
            $"Tab 起始焦点应落在 {expectedOrder[0].Name}，实际落在 {DescribeFocused(current)}。");
        visited.Add(initialMatch!);

        for (var step = 0; step < 32 && visited.Count < expectedOrder.Count; step++)
        {
            var focusedElement = Keyboard.FocusedElement as UIElement
                ?? throw new InvalidOperationException($"第 {step + 1} 步 Tab 时焦点元素不可遍历。");
            Require(focusedElement.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)),
                $"第 {step + 1} 步 Tab 未能推进焦点（当前：{DescribeFocused(focusedElement)}）。");
            Settle(floating);
            var next = Keyboard.FocusedElement as DependencyObject
                ?? throw new InvalidOperationException($"第 {step + 1} 步 Tab 后焦点变空。");
            var matched = MatchContainer(next, expectedOrder);
            Require(matched is not null,
                $"Tab 链路在第 {step + 1} 步跳到预期序列之外：{DescribeFocused(next)}，已走过 [{string.Join(" -> ", visited)}]。");
            if (string.Equals(matched, visited[^1], StringComparison.Ordinal))
            {
                // 例如 DatePicker 内部包含文本框与日历按钮两个停靠点，属于同一逻辑控件。
                continue;
            }
            visited.Add(matched!);
        }

        var expectedNames = expectedOrder.Select(item => item.Name).ToArray();
        Require(visited.SequenceEqual(expectedNames, StringComparer.Ordinal),
            $"展开态快速新增 Tab 顺序发生变化：期望 [{string.Join(" -> ", expectedNames)}]，实际 [{string.Join(" -> ", visited)}]。");
    }

    private static string? MatchContainer(
        DependencyObject focused,
        IReadOnlyList<(string Name, DependencyObject Container)> expectedOrder)
    {
        foreach (var item in expectedOrder)
        {
            if (IsSameOrDescendant(focused, item.Container))
            {
                return item.Name;
            }
        }
        return null;
    }

    private static string DescribeFocused(DependencyObject? element) => element switch
    {
        FrameworkElement fe when !string.IsNullOrEmpty(fe.Name) => $"{fe.GetType().Name}({fe.Name})",
        FrameworkElement fe => fe.GetType().Name,
        null => "<null>",
        _ => element.GetType().Name
    };

    private static void RequireCompletelyVisibleAndClickable(
        Button button,
        FrameworkElement root,
        FrameworkElement taskCard,
        string label)
    {
        Require(button.IsVisible && button.IsEnabled, $"{label}必须可见且可用。");
        var buttonBounds = Bounds(button, root);
        var cardBounds = Bounds(taskCard, root);
        Require(buttonBounds.Width > 0 && buttonBounds.Height >= 37.5,
            $"{label}尺寸异常：{buttonBounds}。");
        Require(buttonBounds.Left >= cardBounds.Left - 0.5 &&
                buttonBounds.Top >= cardBounds.Top - 0.5 &&
                buttonBounds.Right <= cardBounds.Right + 0.5 &&
                buttonBounds.Bottom <= cardBounds.Bottom + 0.5 &&
                buttonBounds.Bottom <= root.ActualHeight + 0.5,
            $"{label}超出卡片或窗口视口：button={buttonBounds}，card={cardBounds}，windowH={root.ActualHeight:0.##}。");

        // 检查所有会裁切的视觉祖先（例如 ScrollContentPresenter / ClipToBounds=True）。
        for (var ancestor = VisualTreeHelper.GetParent(button);
             ancestor is not null;
             ancestor = VisualTreeHelper.GetParent(ancestor))
        {
            if (ancestor is FrameworkElement clipElement &&
                (clipElement is ScrollContentPresenter || clipElement.ClipToBounds))
            {
                var clipBounds = Bounds(clipElement, root);
                Require(buttonBounds.Top >= clipBounds.Top - 0.5 &&
                        buttonBounds.Bottom <= clipBounds.Bottom + 0.5 &&
                        buttonBounds.Left >= clipBounds.Left - 0.5 &&
                        buttonBounds.Right <= clipBounds.Right + 0.5,
                    $"{label}被祖先 {clipElement.GetType().Name}({clipElement.Name}) 裁切：" +
                    $"button={buttonBounds}，clip={clipBounds}。");
            }
            if (ReferenceEquals(ancestor, root))
            {
                break;
            }
        }

        // 命中测试：按钮中心、上 1/4 和下 3/4 处均必须命中按钮自身或其子树，证明完整可点。
        var probeYRatios = new[] { 0.25, 0.5, 0.75 };
        foreach (var ratio in probeYRatios)
        {
            var probePoint = new Point(
                buttonBounds.Left + buttonBounds.Width * 0.5,
                buttonBounds.Top + buttonBounds.Height * ratio);
            var hit = root.InputHitTest(probePoint) as DependencyObject;
            Require(hit is not null && IsSameOrDescendant(hit, button),
                $"{label}在纵比 {ratio:0.00} 点 ({probePoint.X:0.##},{probePoint.Y:0.##}) 不可点击，实际命中 {DescribeFocused(hit)}。");
        }
    }

    private static void RequireCompletelyInsideClipViewport(
        FrameworkElement element,
        ScrollViewer scroller,
        FrameworkElement root,
        string label)
    {
        Require(element.IsVisible && element.ActualHeight > 0, $"{label}必须可见且非零高。");
        var elementBounds = Bounds(element, root);
        var scrollerBounds = Bounds(scroller, root);
        Require(elementBounds.Top >= scrollerBounds.Top - 0.5 &&
                elementBounds.Bottom <= scrollerBounds.Bottom + 0.5,
            $"{label}未完整落在滚动视口内：element={elementBounds}，scroller={scrollerBounds}。");
    }

    private static FrameworkElement ResolveCommandOuterElement(
        FrameworkElement commandArea,
        ScrollViewer commandScroller) =>
        IsSameOrDescendant(commandScroller, commandArea) ? commandArea : commandScroller;

    private static bool IsSameOrDescendant(DependencyObject candidate, DependencyObject ancestor)
    {
        for (var current = candidate; current is not null; current = GetParent(current))
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }
        return false;
    }

    private static DependencyObject? GetParent(DependencyObject element) =>
        element is Visual
            ? VisualTreeHelper.GetParent(element) ?? LogicalTreeHelper.GetParent(element)
            : LogicalTreeHelper.GetParent(element);

    private static T FindNamed<T>(FrameworkElement root, string name)
        where T : FrameworkElement =>
        root.FindName(name) as T
            ?? VisualDescendants<T>(root).SingleOrDefault(candidate => string.Equals(candidate.Name, name, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"找不到悬浮窗控件：{name}（{typeof(T).Name}）。");

    private static void SeedNote(DesktopWorkspace workspace, string text, DateTime date)
    {
        var result = workspace.Apply(new SaveNoteChange(
            null,
            text,
            date,
            false,
            Array.Empty<string>(),
            Array.Empty<ReminderRule>()));
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"写入悬浮窗验证便签失败：{result.Error}");
        }
    }

    private static void Click(ButtonBase button, Window window)
    {
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Settle(window);
    }

    private static void ShowAndWaitFirstFrame(Window window)
    {
        PrepareOffscreen(window);
        var contentRendered = false;
        EventHandler rendered = (_, _) => contentRendered = true;
        window.ContentRendered += rendered;
        try
        {
            window.Show();
            var frame = WindowValidationInput.PumpRenderedFrames(
                window.Dispatcher,
                2000,
                () => contentRendered);
            Settle(window);
            Require(contentRendered && frame.Completed,
                $"悬浮窗首帧未完成：contentRendered={contentRendered}，frameCompleted={frame.Completed}。");
        }
        finally
        {
            window.ContentRendered -= rendered;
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
        if (window.FindName("FloatingNoteEntry") is FrameworkElement shell)
        {
            _ = WindowValidationInput.WaitUntil(window.Dispatcher, () => !shell.HasAnimatedProperties, 1000);
            window.UpdateLayout();
        }
    }

    private static string? CreateCaptureDirectory()
    {
        var sourceRoot = Environment.GetEnvironmentVariable("MINMIN_COUNTDOWN_VISUAL_SOURCE_ROOT");
        if (string.IsNullOrWhiteSpace(sourceRoot) || !Directory.Exists(sourceRoot))
        {
            return null;
        }

        var directory = Path.Combine(
            Path.GetFullPath(sourceRoot),
            "logs",
            "ui-captures",
            $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfff}-floating-quick-add-error");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void Capture(Window window, FrameworkElement root, string? directory, string fileName)
    {
        if (directory is null || !ValidationReport.ShouldCaptureAuxiliaryEvidence())
        {
            return;
        }

        TextOptions.SetTextRenderingMode(root, TextRenderingMode.Aliased);
        TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
        window.Opacity = 0.01;
        Settle(window);
        var dpi = VisualTreeHelper.GetDpi(root);
        var dpiX = dpi.PixelsPerInchX > 0 ? dpi.PixelsPerInchX : 96;
        var dpiY = dpi.PixelsPerInchY > 0 ? dpi.PixelsPerInchY : 96;
        var width = Math.Max(1, (int)Math.Ceiling(root.ActualWidth * dpiX / 96.0));
        var height = Math.Max(1, (int)Math.Ceiling(root.ActualHeight * dpiY / 96.0));
        var bitmap = new RenderTargetBitmap(width, height, dpiX, dpiY, PixelFormats.Pbgra32);
        bitmap.Render(root);
        bitmap.Freeze();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new FileStream(
            Path.Combine(directory, fileName),
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None);
        encoder.Save(stream);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed class StubManagerHost : IManagerWorkspaceHost
    {
        public void Reveal(WorkspaceKind workspace)
        {
        }

        public void RevealPreferences(WorkspaceKind workspace)
        {
        }
        public bool RevealNoteEditor(string noteId) => false;
    }
}
