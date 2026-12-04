using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MinminCountdown.Core;

namespace MinminCountdown;

internal static partial class ValidationExercises
{
    public static bool RunSettingsRecoveryWindowBehavior()
    {
        ProbeRecoveryPromptCopyThroughChoose();
        ProbeRecoveryCompletionMessage();
        var window = SettingsRecoveryWindow.CreateForValidation(
            "设置恢复验证消息",
            canRecover: true);
        try
        {
            var body = (window.Content as Border)?.Child as StackPanel;
            var commands = body?.Children
                .OfType<StackPanel>()
                .SingleOrDefault(panel => panel.Orientation == Orientation.Horizontal);
            var buttons = commands?.Children.OfType<Button>().ToArray() ?? Array.Empty<Button>();
            var recover = buttons.SingleOrDefault(button =>
                string.Equals(
                    AutomationProperties.GetAutomationId(button),
                    "SettingsRecoveryRecover",
                    StringComparison.Ordinal));
            var exit = buttons.SingleOrDefault(button =>
                string.Equals(
                    AutomationProperties.GetAutomationId(button),
                    "SettingsRecoveryExit",
                    StringComparison.Ordinal));
            var defaultDecisionIsExit =
                window.DecisionForValidation == SettingsRecoveryDecision.Exit;
            window.Close();
            var closeKeepsExit = window.DecisionForValidation == SettingsRecoveryDecision.Exit;

            var presentedMessages = new List<string>();
            var declinedPresented = SettingsRecoveryFailurePresentation.TryPresent(
                new SettingsRecoveryDeclinedException(),
                presentedMessages.Add);
            var failureMessage = "无法安全恢复设置。";
            var failurePresented = SettingsRecoveryFailurePresentation.TryPresent(
                new SettingsRecoveryException(failureMessage),
                presentedMessages.Add);

            var aclDeniedRecovered = RunAclDeniedMainRecoveryWiringProbe();
            var failureExitIsDefault = ProbeSettingsRecoveryFailureExitIsDefault();

            return defaultDecisionIsExit &&
                   closeKeepsExit &&
                   !window.AllowsTransparency &&
                   window.Content is Border { CornerRadius: { } radius } shell &&
                   radius == new CornerRadius(8) &&
                   buttons.Length == 2 &&
                   recover is { IsDefault: true, IsEnabled: true } &&
                   ReferenceEquals(recover.Style, window.FindResource("PrimaryButton")) &&
                   exit is { IsCancel: true, IsEnabled: true, IsDefault: false } &&
                   ReferenceEquals(exit.Style, window.FindResource("SecondaryButton")) &&
                   failureExitIsDefault &&
                   !declinedPresented &&
                   failurePresented &&
                   aclDeniedRecovered &&
                   presentedMessages.SequenceEqual(new[] { failureMessage }, StringComparer.Ordinal);
        }
        finally
        {
            if (!window.Dispatcher.HasShutdownStarted)
            {
                window.Close();
            }
        }
    }

    private static void ProbeRecoveryPromptCopyThroughChoose()
    {
        var expectedBackupTime = new DateTimeOffset(2031, 1, 2, 3, 4, 0, TimeSpan.Zero);
        var inspected = false;
        var correct = false;
        Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() =>
        {
            var window = Application.Current.Windows.OfType<SettingsRecoveryWindow>().Single();
            var body = ((Border)window.Content).Child as StackPanel;
            var message = body!.Children.OfType<TextBlock>().Last();
            var buttons = VisualDescendants<Button>(window).ToArray();
            correct = message.Text.Contains("2031 年 1 月 2 日 11:04", StringComparison.Ordinal) &&
                message.Text.Contains("北京时间", StringComparison.Ordinal) &&
                message.Text.Contains("逐字节另存", StringComparison.Ordinal) &&
                message.Text.Contains("若原文件可读", StringComparison.Ordinal) &&
                !message.Text.Contains("原文件已另存", StringComparison.Ordinal) &&
                message.Foreground is SolidColorBrush foreground &&
                foreground.Color == Color.FromRgb(0x6B, 0x4A, 0x3C) &&
                ((Border)window.Content).Background is SolidColorBrush background &&
                ApplicationTheme.MeetsContrast(foreground, background, 4.5) &&
                buttons.Any(button => Equals(button.Content, "恢复备份并继续")) &&
                buttons.Any(button => Equals(button.Content, "不改设置，退出"));
            inspected = true;
            window.Close();
        }));
        var decision = SettingsRecoveryWindow.Choose(new SettingsRecoveryPrompt(2, expectedBackupTime));
        Must(inspected && correct && decision == SettingsRecoveryDecision.Exit,
            "#228 Choose真实恢复窗缺少备份时间、阶段准确文案、结果按钮或正文对比度。");
    }

    private static void ProbeRecoveryCompletionMessage()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"MinminCountdown-recovery-copy-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var damaged = Encoding.UTF8.GetBytes("{unreadable-settings");
            var payload = SettingsContract.SerializeCanonical(CountdownSettings.Empty);
            foreach (var mode in new[] { "readable", "acl", "normal", "cancel" })
            {
                var branch = Path.Combine(directory, mode);
                Directory.CreateDirectory(branch);
                var path = Path.Combine(branch, "settings.json");
                File.WriteAllBytes(path, mode == "normal" ? Encoding.UTF8.GetBytes(payload) : damaged);
                File.WriteAllText(path + ".backup1", payload, new UTF8Encoding(false));
                var evidence = Path.Combine(branch, "settings-recovery-evidence");
                var store = mode == "acl"
                    ? new SettingsStore(fileOperations: new AclDeniedMainSettingsFileOperations(path))
                    : new SettingsStore();
                DesktopWorkspace? workspace = null;
                try
                {
                    workspace = DesktopWorkspace.Load(path, store, _ =>
                    {
                        Must(!Directory.Exists(evidence), "#228 用户确认前不得写恢复证据。");
                        return mode == "cancel" ? SettingsRecoveryDecision.Exit : SettingsRecoveryDecision.RecoverBackup;
                    });
                }
                catch (SettingsRecoveryDeclinedException) when (mode == "cancel")
                {
                    Must(File.ReadAllBytes(path).SequenceEqual(damaged) && !Directory.Exists(evidence) &&
                        File.ReadAllText(path + ".backup1") == payload,
                        "#228 取消恢复必须保留主文件和备份且不写证据。");
                    continue;
                }
                Must(workspace is not null && mode != "cancel", "#228 取消恢复不可启动工作区。");
                using var calendar = new HolidayCalendar(AppContext.BaseDirectory);
                var manager = new MainWindow(workspace!, calendar, new DiagnosticLogger(path + ".log"), AppContext.BaseDirectory);
                var floating = new FloatingWindow(workspace!, calendar, manager, AppContext.BaseDirectory);
                PrepareOffscreenValidationWindow(floating);
                var announcements = new List<string>();
                void Observe(TextBlock text)
                {
                    if (AutomationProperties.GetAutomationId(text) == "SettingsRecoveryCompletedStatus")
                        announcements.Add(text.Text);
                }
                UiAccessibility.Announced += Observe;
                try
                {
                    floating.Show();
                    WindowValidationInput.Pump(floating.Dispatcher);
                    var status = VisualDescendants<TextBlock>(floating).SingleOrDefault(text =>
                        AutomationProperties.GetAutomationId(text) == "SettingsRecoveryCompletedStatus");
                    if (mode == "normal")
                    {
                        Must(status is null || !status.IsVisible, "#228 普通启动不能出现恢复成功提示。");
                        Must(announcements.Count == 0, "#228 普通启动不播报恢复提示。");
                        continue;
                    }
                    var expected = mode == "readable"
                        ? "已恢复备份；原文件已另存。"
                        : "已恢复备份；原文件无法读取，未能另存。";
                    Must(status is { IsVisible: true } && status.Text == expected &&
                        AutomationProperties.GetName(status) == expected &&
                        AutomationProperties.GetLiveSetting(status) == AutomationLiveSetting.Polite &&
                        announcements.SequenceEqual(new[] { expected }),
                        "#228 恢复成功后缺少按真实副本结果呈现的一次可见播报。");
                    var scroller = (ScrollViewer)floating.FindName("FloatingBodyScroller");
                    var bounds = BoundsOn(status!, scroller);
                    Must(bounds.Top >= 0 && bounds.Bottom <= scroller.ViewportHeight &&
                        bounds.Left >= 0 && bounds.Right <= scroller.ViewportWidth + 1,
                        "#228 恢复成功提示必须在列表首屏完整可见。");
                    if (mode == "readable")
                        Must(Directory.GetFiles(evidence).Length == 1 &&
                            File.ReadAllBytes(Directory.GetFiles(evidence).Single()).SequenceEqual(damaged),
                            "#228 已另存提示必须对应逐字节落盘副本。");
                    else Must(!Directory.Exists(evidence), "#228 ACL不可读时不可虚构副本。");
                    Must(new SettingsStore().Load(path).Settings.Countdowns.Count == 0,
                        "#228 成功提示之前恢复主设置必须能严格回读。");
                    floating.UpdateTime(DateTimeOffset.UtcNow);
                    floating.ShowWorkspace(WorkspaceKind.Notes);
                    WindowValidationInput.Pump(floating.Dispatcher);
                    Must(status!.Text == expected && announcements.Count == 1,
                        "#228 刷新和切工作区不得覆盖或重复播报恢复结果。");
                    floating.Hide();
                    floating.Show();
                    WindowValidationInput.Pump(floating.Dispatcher);
                    Must(status.IsVisible && status.Text == expected && announcements.Count == 1,
                        "#228 隐藏再显示浮窗不得重复播报恢复结果。");
                }
                finally { UiAccessibility.Announced -= Observe; floating.Close(); manager.Close(); }
            }
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    public static bool ProbeSettingsRecoveryFailureExitIsDefault()
    {
        var window = SettingsRecoveryWindow.CreateForValidation(
            "设置恢复失败退出验证",
            canRecover: false);
        try
        {
            var body = (window.Content as Border)?.Child as StackPanel;
            var commands = body?.Children
                .OfType<StackPanel>()
                .SingleOrDefault(panel => panel.Orientation == Orientation.Horizontal);
            var buttons = commands?.Children.OfType<Button>().ToArray() ?? Array.Empty<Button>();
            var recover = buttons.SingleOrDefault(button =>
                string.Equals(
                    AutomationProperties.GetAutomationId(button),
                    "SettingsRecoveryRecover",
                    StringComparison.Ordinal));
            var exit = buttons.SingleOrDefault(button =>
                string.Equals(
                    AutomationProperties.GetAutomationId(button),
                    "SettingsRecoveryExit",
                    StringComparison.Ordinal));
            return recover is null &&
                   buttons.Length == 1 &&
                   exit is { IsDefault: true, IsCancel: true, IsEnabled: true };
        }
        finally
        {
            if (!window.Dispatcher.HasShutdownStarted)
            {
                window.Close();
            }
        }
    }

    public static bool ProbeRuleEditorInlineDeleteUsesDangerButton()
    {
        var editor = new ReminderRulesEditorWindow(
            [
                new AbsoluteOnceReminderRule(
                    "danger-delete-probe",
                    new DateTimeOffset(2031, 1, 1, 1, 0, 0, TimeSpan.Zero))
            ],
            new AdvancingValidationClock(new DateTimeOffset(2031, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        PrepareOffscreenValidationWindow(editor);
        try
        {
            editor.Show();
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            editor.UpdateLayout();
            var defaultStyle = editor.TryFindResource(typeof(Button)) as Style;
            var dangerStyle = editor.TryFindResource("DangerButton") as Style;
            var buttons = VisualDescendants<Button>(editor).ToArray();
            var edit = buttons.SingleOrDefault(button => Equals(button.Content, "编辑"));
            var copy = buttons.SingleOrDefault(button => Equals(button.Content, "复制"));
            var delete = buttons.SingleOrDefault(button => Equals(button.Content, "删除"));
            Must(defaultStyle is not null && dangerStyle is not null && edit is not null && copy is not null && delete is not null,
                "#257：规则编辑器必须实际渲染编辑、复制、删除三项行内动作。");

            bool HasContract(Button button, string action, Style expectedStyle)
            {
                var expectedNamePrefix = $"{action}规则 ";
                var name = AutomationProperties.GetName(button);
                return name.StartsWith(expectedNamePrefix, StringComparison.Ordinal) &&
                       name.Length > expectedNamePrefix.Length &&
                       string.Equals(AutomationProperties.GetHelpText(button), name, StringComparison.Ordinal) &&
                       string.Equals(button.ToolTip as string, name, StringComparison.Ordinal) &&
                       ReferenceEquals(button.Style, expectedStyle) &&
                       button.Focusable &&
                       button.MinWidth == 58 &&
                       button.Margin == new Thickness(6, 0, 0, 0) &&
                       KeyboardFocusPolicy.HasValidAdornment(button);
            }

            Must(HasContract(edit!, "编辑", defaultStyle!) &&
                 HasContract(copy!, "复制", defaultStyle!) &&
                 HasContract(delete!, "删除", dangerStyle!),
                "#257：规则行内动作须一次获得 Content、Name/HelpText、既有样式、58/6 DIP 几何、焦点资格与 ToolTip；删除须使用 DangerButton。");

            Must(delete!.Command is not null, "#257：规则删除按钮必须保留现有 DeleteCommand 绑定。");
            delete.Command!.Execute(null);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            Must(!VisualDescendants<Button>(editor).Any(button => Equals(button.Content, "删除")) &&
                 editor.ResultRules.Count == 1,
                "#257：真实规则行内删除命令必须移除草稿行，且接受前不提前改写 ResultRules。");
            return true;
        }
        finally
        {
            if (!editor.Dispatcher.HasShutdownStarted)
            {
                editor.Close();
            }
        }
    }

    public static bool ProbeInlineActionContract()
    {
        var host = new Window { Content = new StackPanel() };
        PrepareOffscreenValidationWindow(host);
        var cases = new (
            InlineActionSurface Surface,
            InlineActionIntent Intent,
            string Id,
            string Input,
            string Name,
            string Content,
            string Tip,
            string? RecordKind,
            double Width,
            double Height,
            double Margin,
            bool Glyph,
            bool Danger)[]
        {
            (Surface: InlineActionSurface.MainRow, Intent: InlineActionIntent.Edit, Id: "countdown-edit",
                Input: "编辑倒计时 发布", Name: "编辑倒计时 发布", Content: "编辑", Tip: "编辑倒计时 发布",
                RecordKind: (string?)null, Width: 53d, Height: 33d, Margin: 4d, Glyph: true, Danger: false),
            (InlineActionSurface.MainRow, InlineActionIntent.Delete, "countdown-delete",
                "删除倒计时 发布", "删除倒计时 发布", "删除", "删除倒计时（Delete）",
                "倒计时", 53d, 33d, 4d, true, true),
            (InlineActionSurface.MainRow, InlineActionIntent.Edit, "note-edit",
                "编辑便签 第一行\n第二行", "编辑便签 第一行 第二行", "编辑", "编辑便签 第一行 第二行",
                (string?)null, 53d, 33d, 4d, true, false),
            (InlineActionSurface.MainRow, InlineActionIntent.Delete, "note-delete",
                "删除便签 第一行", "删除便签 第一行", "删除", "删除便签（Delete）",
                "便签", 53d, 33d, 4d, true, true),
            (InlineActionSurface.TagManager, InlineActionIntent.Delete, "tag-delete",
                "删除标签 工作", "删除标签 工作", "删除", "删除标签 工作",
                (string?)null, 65d, 39d, 7d, false, true),
            (InlineActionSurface.ReminderRule, InlineActionIntent.Edit, "rule-edit",
                "编辑规则 到点提醒", "编辑规则 到点提醒", "编辑", "编辑规则 到点提醒",
                (string?)null, 58d, 38d, 6d, false, false),
            (InlineActionSurface.ReminderRule, InlineActionIntent.Copy, "rule-copy",
                "复制规则 到点提醒", "复制规则 到点提醒", "复制", "复制规则 到点提醒",
                (string?)null, 58d, 38d, 6d, false, false),
            (InlineActionSurface.ReminderRule, InlineActionIntent.Delete, "rule-delete",
                "删除规则 到点提醒", "删除规则 到点提醒", "删除", "删除规则 到点提醒",
                (string?)null, 58d, 38d, 6d, false, true)
        };
        try
        {
            var panel = (StackPanel)host.Content;
            foreach (var item in cases)
            {
                panel.Children.Add(InlineActionButton.Create(
                    host, item.Surface, item.Intent, item.Id, item.Input, item.RecordKind));
            }
            host.Show();
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            host.UpdateLayout();

            var secondaryStyle = (Style)host.FindResource("SecondaryButton");
            var defaultStyle = (Style)host.FindResource(typeof(Button));
            var dangerStyle = (Style)host.FindResource("DangerButton");
            var captionSize = (double)host.FindResource("TypeCaptionFontSize");
            var dangerBrush = (Brush)host.FindResource("DangerBrush");
            foreach (var item in cases)
            {
                var button = panel.Children.OfType<Button>().Single(candidate => Equals(candidate.Tag, item.Id));
                var expectedDangerBrush = item.Surface == InlineActionSurface.MainRow
                    ? (Brush)host.FindResource("InlineActionDangerBrush")
                    : dangerBrush;
                var expectedStyle = item.Surface switch
                {
                    InlineActionSurface.MainRow => secondaryStyle,
                    InlineActionSurface.TagManager => dangerStyle,
                    _ => item.Danger ? dangerStyle : defaultStyle
                };
                var dangerPresentation = !item.Danger ||
                    ReferenceEquals(button.Foreground, expectedDangerBrush) &&
                    (item.Surface != InlineActionSurface.MainRow || ReferenceEquals(button.BorderBrush, Brushes.Transparent));
                var glyphPresentation = (button.ContentTemplate is not null) == item.Glyph &&
                    (!item.Glyph || VisualDescendants<System.Windows.Shapes.Path>(button).Any(path => path.IsVisible));
                var focusContract = button.Focusable && KeyboardFocusPolicy.HasValidAdornment(button);
                var fontContract = item.Surface == InlineActionSurface.ReminderRule || button.FontSize == captionSize;
                Must(Equals(button.Content, item.Content) &&
                     Equals(button.Tag, item.Id) &&
                     string.Equals(AutomationProperties.GetName(button), item.Name, StringComparison.Ordinal) &&
                     string.Equals(AutomationProperties.GetHelpText(button), item.Name, StringComparison.Ordinal) &&
                     string.Equals(button.ToolTip as string, item.Tip, StringComparison.Ordinal) &&
                     ReferenceEquals(button.Style, expectedStyle) &&
                     button.MinWidth == item.Width &&
                     button.MinHeight == item.Height &&
                     button.Margin == new Thickness(item.Margin, 0, 0, 0) &&
                     dangerPresentation && glyphPresentation && focusContract && fontContract,
                    $"#257：共享构造不符合 {item.Id} 的 Content/Name/HelpText/样式/危险/几何/焦点/ToolTip 合同。");
            }
            return true;
        }
        finally
        {
            if (!host.Dispatcher.HasShutdownStarted)
            {
                host.Close();
            }
        }
    }

    public static bool ProbeSettingsRecoverySecondaryUsesCanvas()
    {
        // 兼容既有报告字段名；#368 起实际断言 SecondaryCapsuleBrush 与共享 SecondaryButton。
        var expected = ApplicationTheme.DayColorFor("SecondaryCapsuleBrush");
        var failure = SettingsRecoveryWindow.CreateForValidation("次级按钮暖白验证", canRecover: false);
        var recoverable = SettingsRecoveryWindow.CreateForValidation("次级按钮暖白验证", canRecover: true);
        try
        {
            return UsesCanvasSecondary(failure, expected, expectExitIsDefault: true) &&
                   UsesCanvasSecondary(recoverable, expected, expectExitIsDefault: false);
        }
        finally
        {
            if (!failure.Dispatcher.HasShutdownStarted)
            {
                failure.Close();
            }

            if (!recoverable.Dispatcher.HasShutdownStarted)
            {
                recoverable.Close();
            }
        }

        static bool UsesCanvasSecondary(
            SettingsRecoveryWindow window,
            Color expected,
            bool expectExitIsDefault)
        {
            var body = (window.Content as Border)?.Child as StackPanel;
            var commands = body?.Children
                .OfType<StackPanel>()
                .SingleOrDefault(panel => panel.Orientation == Orientation.Horizontal);
            var buttons = commands?.Children.OfType<Button>().ToArray() ?? Array.Empty<Button>();
            var recover = buttons.SingleOrDefault(button =>
                string.Equals(AutomationProperties.GetAutomationId(button), "SettingsRecoveryRecover", StringComparison.Ordinal));
            var exit = buttons.SingleOrDefault(button =>
                string.Equals(AutomationProperties.GetAutomationId(button), "SettingsRecoveryExit", StringComparison.Ordinal));
            var exitUsesCanvas = exit?.Background is SolidColorBrush exitBrush &&
                                 exitBrush.Color == expected;
            if (expectExitIsDefault)
            {
                return recover is null &&
                       exit is { IsDefault: true, IsCancel: true } &&
                       exitUsesCanvas &&
                       ReferenceEquals(exit.Style, window.FindResource("SecondaryButton"));
            }

            return recover is { IsDefault: true } &&
                   exit is { IsDefault: false, IsCancel: true } &&
                   exitUsesCanvas &&
                   ReferenceEquals(exit.Style, window.FindResource("SecondaryButton")) &&
                   ReferenceEquals(recover.Style, window.FindResource("PrimaryButton")) &&
                   Equals(recover.Background, window.FindResource("MainActionGradientBrush"));
        }
    }

    public static bool ProbeReminderCenterTwoRowActionsLayout()
    {
        var noteKey = new ActiveReminderOccurrenceKey(
            "two-row-note-rule",
            new DateTimeOffset(2031, 4, 5, 1, 0, 0, TimeSpan.Zero));
        var countdownKey = new ActiveReminderOccurrenceKey(
            "two-row-countdown-rule",
            new DateTimeOffset(2031, 4, 5, 2, 0, 0, TimeSpan.Zero));
        var window = new ReminderCenterWindow();
        PrepareOffscreenValidationWindow(window);
        window.AddEntry(new ReminderCenterItem(
            noteKey,
            new NoteRecord(
                "two-row-note",
                "两行布局探针便签",
                "2031-04-05",
                false,
                Array.Empty<string>(),
                NoReminder.Instance),
            0,
            0));
        window.AddEntry(new ReminderCenterItem(
            countdownKey,
            new CountdownReminderSource(new CountdownRecord(
                "two-row-countdown",
                "两行布局探针倒计时",
                new DateTimeOffset(2031, 5, 1, 0, 0, 0, TimeSpan.Zero),
                Array.Empty<string>())),
            1,
            0));
        try
        {
            window.Show();
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();
            var acknowledgeAll = VisualDescendants<Button>(window).SingleOrDefault(button =>
                string.Equals(
                    AutomationProperties.GetAutomationId(button),
                    "ReminderCenterAcknowledgeAll",
                    StringComparison.Ordinal));
            if (acknowledgeAll is null ||
                !ButtonHasIconAndText(acknowledgeAll, "全部知道了") ||
                !window.IsAncestorOf(acknowledgeAll))
            {
                return false;
            }

            foreach (var (key, expectComplete) in new[] { (noteKey, true), (countdownKey, false) })
            {
                var row = VisualDescendants<Border>(window).Single(border =>
                    border.Tag is ActiveReminderOccurrenceKey rowKey && rowKey == key);
                var primaryRow = VisualDescendants<WrapPanel>(row).SingleOrDefault(panel =>
                    string.Equals(
                        AutomationProperties.GetAutomationId(panel),
                        "ReminderEntryActionsPrimaryRow",
                        StringComparison.Ordinal));
                var secondaryRow = VisualDescendants<WrapPanel>(row).SingleOrDefault(panel =>
                    string.Equals(
                        AutomationProperties.GetAutomationId(panel),
                        "ReminderEntryActionsSecondaryRow",
                        StringComparison.Ordinal));
                if (primaryRow is null || secondaryRow is null)
                {
                    return false;
                }

                // #320：不再预创建自定义稍后输入，也不存在独立的「稍后提醒时间」下拉。
                if (VisualDescendants<DatePicker>(row).Any() || VisualDescendants<ComboBox>(row).Any())
                {
                    return false;
                }

                var acknowledge = FindEntryButton(row, "知道了：");
                var snooze = FindEntryButton(row, "稍后提醒：");
                var openSource = FindEntryButton(row, "打开");
                var complete = VisualDescendants<Button>(row).SingleOrDefault(button =>
                    AutomationProperties.GetName(button).StartsWith("完成便签：", StringComparison.Ordinal));
                if (acknowledge is null ||
                    snooze is null ||
                    openSource is null ||
                    !ButtonHasIconAndText(acknowledge, "知道了") ||
                    !ButtonHasIconTextAndChevron(snooze, "稍后提醒") ||
                    snooze.ContextMenu is not { Items.Count: 6 } ||
                    !ButtonHasIconAndText(openSource, "打开来源") ||
                    expectComplete != (complete is not null))
                {
                    return false;
                }

                if (complete is not null && !ButtonHasIconAndText(complete, "完成便签"))
                {
                    return false;
                }

                var primaryChildren = primaryRow.Children.Cast<UIElement>().ToArray();
                var secondaryChildren = secondaryRow.Children.Cast<UIElement>().ToArray();
                var primaryOrderMatches =
                    primaryChildren.Length == 2 &&
                    ReferenceEquals(primaryChildren[0], acknowledge) &&
                    ReferenceEquals(primaryChildren[1], snooze);
                var secondaryOrderMatches = expectComplete
                    ? secondaryChildren.Length == 2 &&
                      ReferenceEquals(secondaryChildren[0], complete) &&
                      ReferenceEquals(secondaryChildren[1], openSource)
                    : secondaryChildren.Length == 1 &&
                      ReferenceEquals(secondaryChildren[0], openSource);
                // #367：第一行不折行、第二行保持固有宽度并与第一行和正文共用左轴。
                var acknowledgeTop = acknowledge.TranslatePoint(new Point(0, 0), primaryRow).Y;
                var snoozeTop = snooze.TranslatePoint(new Point(0, 0), primaryRow).Y;
                var primarySingleLine = Math.Abs(acknowledgeTop - snoozeTop) <= 1.0 &&
                    acknowledge.TranslatePoint(new Point(acknowledge.ActualWidth, 0), primaryRow).X <=
                    snooze.TranslatePoint(new Point(0, 0), primaryRow).X + 0.5;
                var secondaryExpectedWidth =
                    (expectComplete && complete is { } completeButton
                        ? completeButton.ActualWidth + 8
                        : 0) +
                    openSource.ActualWidth;
                var secondaryNotStretched =
                    Math.Abs(secondaryRow.ActualWidth - secondaryExpectedWidth) <= 0.5 &&
                    secondaryRow.ActualWidth > 0 &&
                    secondaryRow.ActualWidth < row.ActualWidth;
                if (!primaryOrderMatches ||
                    !primarySingleLine ||
                    !secondaryOrderMatches ||
                    secondaryRow.HorizontalAlignment != HorizontalAlignment.Left ||
                    !secondaryNotStretched)
                {
                    return false;
                }

                if (primaryRow.Parent is not Panel content ||
                    content.Children.IndexOf(primaryRow) < 0 ||
                    content.Children.IndexOf(secondaryRow) <= content.Children.IndexOf(primaryRow) ||
                    Math.Abs(secondaryRow.TranslatePoint(new Point(0, 0), content).X) > 0.5)
                {
                    return false;
                }
            }

            return true;
        }
        finally
        {
            if (!window.Dispatcher.HasShutdownStarted)
            {
                window.Close();
            }
        }
    }

    public static bool ProbeReminderCenterEntryVisualIdentity()
    {
        // #250：计划时间取两位月与两位日（最宽的完整日期），两条提醒让列表出现纵向滚动条。
        var noteKey = new ActiveReminderOccurrenceKey(
            "identity-note-rule",
            new DateTimeOffset(2031, 12, 25, 1, 0, 0, TimeSpan.Zero));
        var countdownKey = new ActiveReminderOccurrenceKey(
            "identity-countdown-rule",
            new DateTimeOffset(2031, 12, 25, 2, 0, 0, TimeSpan.Zero));
        var window = new ReminderCenterWindow();
        PrepareOffscreenValidationWindow(window);
        window.AddEntry(new ReminderCenterItem(
            noteKey,
            new NoteRecord(
                "identity-note",
                "视觉标识探针便签",
                "2031-04-05",
                false,
                Array.Empty<string>(),
                NoReminder.Instance),
            0,
            0));
        window.AddEntry(new ReminderCenterItem(
            countdownKey,
            new CountdownReminderSource(new CountdownRecord(
                "identity-countdown",
                "视觉标识探针倒计时",
                new DateTimeOffset(2031, 5, 1, 0, 0, 0, TimeSpan.Zero),
                Array.Empty<string>())),
            1,
            0));
        try
        {
            window.Show();
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();
            var warningTint = Application.Current.FindResource("WarningTintBrush");
            var warningAccent = Application.Current.FindResource("WarningAccentBrush");
            var reminderCard = Application.Current.FindResource("ReminderCardBrush");
            var reminderPage = Application.Current.FindResource("ReminderPageBrush");
            var whisperBorder = Application.Current.FindResource("WhisperBorderBrush");
            var cardAltBrush = Application.Current.FindResource("CardAltBrush");
            var secondaryCapsuleBorder = Application.Current.FindResource("SecondaryCapsuleBorderBrush");
            var sourceNoteIcon = Application.Current.FindResource("SourceNoteIconBrush");
            var noteLineBrush = Application.Current.FindResource("NoteLineBrush");
            var pinkTintSoft = Application.Current.FindResource("PinkTintSoftBrush");
            var pinkAccentStrong = Application.Current.FindResource("PinkAccentStrongBrush");
            var inkBrush = Application.Current.FindResource("InkBrush");
            var mutedBrush = Application.Current.FindResource("MutedBrush");
            var expectedMinorFontSize = (double)Application.Current.FindResource("SecondaryWindowMinorFontSize");
            if (reminderPage is not SolidColorBrush { IsFrozen: true } pageSolid ||
                pageSolid.Color != Color.FromArgb(0xFF, 0xFD, 0xF6, 0xEF) ||
                reminderCard is not SolidColorBrush { IsFrozen: true } cardSolid ||
                cardSolid.Color != Color.FromArgb(0xFF, 0xFF, 0xFD, 0xFA) ||
                whisperBorder is not SolidColorBrush { IsFrozen: true } whisperSolid ||
                whisperSolid.Color != Color.FromArgb(0xFF, 0xF2, 0xDC, 0xD0) ||
                cardAltBrush is not SolidColorBrush { IsFrozen: true } cardAltSolid ||
                cardAltSolid.Color != Color.FromArgb(0xFF, 0xFE, 0xF9, 0xF5) ||
                secondaryCapsuleBorder is not SolidColorBrush { IsFrozen: true } snoozeBorderSolid ||
                snoozeBorderSolid.Color != Color.FromArgb(0xFF, 0xEB, 0xCA, 0xC0) ||
                window.Content is not Border surface ||
                !ReferenceEquals(surface.Background, reminderPage))
            {
                return false;
            }

            foreach (var (key, isCountdown) in new[] { (noteKey, false), (countdownKey, true) })
            {
                var row = VisualDescendants<Border>(window).Single(border =>
                    border.Tag is ActiveReminderOccurrenceKey rowKey && rowKey == key);
                if (!ReferenceEquals(row.Background, reminderCard) ||
                    row.BorderThickness != new Thickness(1) ||
                    !ReferenceEquals(row.BorderBrush, whisperBorder) ||
                    row.CornerRadius != new CornerRadius(12))
                {
                    return false;
                }

                var badge = VisualDescendants<Border>(row).SingleOrDefault(border =>
                    string.Equals(
                        AutomationProperties.GetAutomationId(border),
                        "ReminderEntryPendingBadge",
                        StringComparison.Ordinal));
                var badgeText = badge is null
                    ? null
                    : VisualDescendants<TextBlock>(badge).SingleOrDefault(text =>
                        string.Equals(text.Text, "刚刚", StringComparison.Ordinal));
                if (badge is null ||
                    badge.Focusable ||
                    !ReferenceEquals(badge.Background, warningTint) ||
                    badgeText is null ||
                    !ReferenceEquals(badgeText.Foreground, warningAccent))
                {
                    return false;
                }

                // #223/#307/#373：相对时间徽章保留 13 x 13 DIP 矢量时钟 Path 与暖琥珀配色。
                var badgePanel = badge.Child as StackPanel;
                var badgeMark = badgePanel is { Children.Count: 2 } badgeIconText
                    ? badgeIconText.Children[0] as FrameworkElement
                    : null;
                if (badgeMark is not System.Windows.Shapes.Path badgeClock ||
                    VisualDescendants<TextBlock>(badgeMark).Any() ||
                    badgeClock.Width != 13 ||
                    badgeClock.Height != 13 ||
                    badgeClock.Stretch != Stretch.Uniform ||
                    !ReferenceEquals(badgeClock.Data, IconGeometries.Resolve(IconGeometries.Clock)) ||
                    !ReferenceEquals(badgeClock.Stroke, warningAccent))
                {
                    return false;
                }

                var iconBlock = VisualDescendants<Border>(row).SingleOrDefault(border =>
                    string.Equals(
                        AutomationProperties.GetAutomationId(border),
                        "ReminderEntrySourceIcon",
                        StringComparison.Ordinal));
                var expectedIconBrush = isCountdown ? pinkTintSoft : sourceNoteIcon;
                var expectedIconBorder = isCountdown ? pinkAccentStrong : noteLineBrush;
                var expectedIconSize = isCountdown ? 17 : 18;
                var iconMark = iconBlock is null
                    ? null
                    : VisualDescendants<System.Windows.Shapes.Path>(iconBlock).SingleOrDefault();
                // #367/#372：40 x 40 来源容器保留 1 DIP 暖边并统一 8 DIP 卡片圆角（小于外层卡片 12 DIP 圆角）；便签文档显式 18 x 18 等比居中。
                if (iconBlock is null ||
                    iconBlock.Focusable ||
                    iconBlock.ActualWidth != 40 ||
                    iconBlock.ActualHeight != 40 ||
                    iconBlock.CornerRadius != new CornerRadius(8) ||
                    row.CornerRadius.TopLeft <= iconBlock.CornerRadius.TopLeft ||
                    iconBlock.BorderThickness != new Thickness(1) ||
                    !ReferenceEquals(iconBlock.Background, expectedIconBrush) ||
                    !ReferenceEquals(iconBlock.BorderBrush, expectedIconBorder) ||
                    iconMark is null ||
                    iconMark.Width != expectedIconSize ||
                    iconMark.Height != expectedIconSize ||
                    iconMark.Stretch != Stretch.Uniform ||
                    (!isCountdown &&
                     (iconMark.HorizontalAlignment != HorizontalAlignment.Center ||
                      iconMark.VerticalAlignment != VerticalAlignment.Center)) ||
                    !string.IsNullOrEmpty(AutomationProperties.GetName(iconBlock)) ||
                    !AutomationProperties.GetName(row).StartsWith(
                        isCountdown ? "倒计时提醒：" : "便签提醒：",
                        StringComparison.Ordinal))
                {
                    return false;
                }

                var scheduleFlow = VisualDescendants<WrapPanel>(row).SingleOrDefault(panel =>
                    string.Equals(
                        AutomationProperties.GetAutomationId(panel),
                        "ReminderEntryScheduleFlow",
                        StringComparison.Ordinal));
                var scheduledParts = scheduleFlow?.Children.OfType<TextBlock>().ToArray();
                Must(scheduledParts is { Length: 2 } &&
                    scheduledParts[0].Text == $"计划：{DateDisplay.FullMoment(key.ScheduledUtc)}" &&
                    scheduledParts[1].Text == "（北京时间）" &&
                    scheduledParts[0].TextWrapping == TextWrapping.NoWrap &&
                    scheduledParts[1].TextWrapping == TextWrapping.NoWrap &&
                    Math.Abs(scheduledParts[0].FontSize - expectedMinorFontSize) <= 0.01 &&
                    Math.Abs(scheduledParts[1].FontSize - expectedMinorFontSize) <= 0.01 &&
                    ReferenceEquals(scheduledParts[0].Foreground, mutedBrush) &&
                    ReferenceEquals(scheduledParts[1].Foreground, mutedBrush),
                    "#367/#373：提醒中心原计划须由完整时刻与不可拆字的北京时间两段组成，且字号统一消费 SecondaryWindowMinorFontSize (13 DIP) 与 MutedBrush。");
                var resolvedScheduleFlow = scheduleFlow!;
                var resolvedScheduledParts = scheduledParts!;
                var scheduledSameLine = Math.Abs(
                    resolvedScheduledParts[0].TranslatePoint(new Point(0, 0), resolvedScheduleFlow).Y -
                    resolvedScheduledParts[1].TranslatePoint(new Point(0, 0), resolvedScheduleFlow).Y) <= 0.5;
                Must(scheduledSameLine,
                    "#367/#373：默认 460 DIP 下原计划完整值与北京时区必须自然同行。" +
                    $"moment=({resolvedScheduledParts[0].ActualWidth:0.##},{resolvedScheduledParts[0].ActualHeight:0.##})，" +
                    $"zone=({resolvedScheduledParts[1].ActualWidth:0.##},{resolvedScheduledParts[1].ActualHeight:0.##})，" +
                    $"flow={resolvedScheduleFlow.ActualWidth:0.##}，" +
                    $"momentY={resolvedScheduledParts[0].TranslatePoint(new Point(0, 0), resolvedScheduleFlow).Y:0.##}，" +
                    $"zoneY={resolvedScheduledParts[1].TranslatePoint(new Point(0, 0), resolvedScheduleFlow).Y:0.##}。");
                var scheduledFitsCard = resolvedScheduledParts.All(part =>
                    part.ActualWidth > 0 &&
                    part.TranslatePoint(new Point(part.ActualWidth, 0), row).X <=
                        row.ActualWidth - row.BorderThickness.Right - row.Padding.Right + 0.5);
                var dividerBorder = VisualDescendants<Border>(row).SingleOrDefault(border =>
                    border.TemplatedParent is null &&
                    border.Child is null &&
                    Math.Abs(border.Height - 1) < 0.01);
                var divider = dividerBorder is not null &&
                    ReferenceEquals(dividerBorder.Background, whisperBorder);
                var legacySnoozeFrame = VisualDescendants<Grid>(row).SingleOrDefault(grid =>
                    string.Equals(
                        AutomationProperties.GetAutomationId(grid),
                        "ReminderEntrySnoozeChoiceFrame",
                        StringComparison.Ordinal));
                var snoozeButton = FindEntryButton(row, "稍后提醒：");
                snoozeButton?.ApplyTemplate();
                var snoozeSurface = snoozeButton?.Template?.FindName("Surface", snoozeButton) as Border;
                var snoozeMenuButtonMatches =
                    legacySnoozeFrame is null &&
                    snoozeButton is not null &&
                    snoozeButton.ReadLocalValue(Control.BackgroundProperty) == DependencyProperty.UnsetValue &&
                    snoozeButton.ReadLocalValue(Control.BorderBrushProperty) == DependencyProperty.UnsetValue &&
                    ReferenceEquals(snoozeButton.Background, cardAltBrush) &&
                    ReferenceEquals(snoozeButton.BorderBrush, secondaryCapsuleBorder) &&
                    snoozeSurface is not null &&
                    ReferenceEquals(snoozeSurface.Background, cardAltBrush) &&
                    ReferenceEquals(snoozeSurface.BorderBrush, secondaryCapsuleBorder) &&
                    ButtonHasIconTextAndChevron(snoozeButton, "稍后提醒") &&
                    snoozeButton.Content is StackPanel snoozeContent &&
                    snoozeContent.Children[2] is System.Windows.Shapes.Path chevron &&
                    ReferenceEquals(chevron.Stroke, inkBrush) &&
                    snoozeButton.ContextMenu is MotionContextMenu { Items.Count: 6 } snoozeMenu &&
                    PopupMotionBehavior.GetIsContextMenuEnabled(snoozeMenu) &&
                    snoozeMenu.Items[4] is Separator { Focusable: false };
                var openSourceButton = FindEntryButton(row, "打开");
                var openSourceIcon = openSourceButton is null
                    ? null
                    : VisualDescendants<System.Windows.Shapes.Path>(openSourceButton).FirstOrDefault();
                var secondaryActions = VisualDescendants<WrapPanel>(row).Single(panel =>
                    string.Equals(
                        AutomationProperties.GetAutomationId(panel),
                        "ReminderEntryActionsSecondaryRow",
                        StringComparison.Ordinal));
                var primaryActions = VisualDescendants<WrapPanel>(row).Single(panel =>
                    string.Equals(
                        AutomationProperties.GetAutomationId(panel),
                        "ReminderEntryActionsPrimaryRow",
                        StringComparison.Ordinal));
                var actionContent = primaryActions.Parent as Panel;
                var scheduleDeduplicatedOnContentAxis =
                    actionContent is not null &&
                    ReferenceEquals(resolvedScheduleFlow.Parent, actionContent) &&
                    !VisualDescendants<System.Windows.Shapes.Path>(resolvedScheduleFlow).Any() &&
                    !VisualDescendants<System.Windows.Shapes.Ellipse>(resolvedScheduleFlow).Any() &&
                    VisualDescendants<System.Windows.Shapes.Path>(actionContent)
                        .Count(path => ReferenceEquals(path.Data, IconGeometries.Resolve(IconGeometries.Clock))) == 1;
                Must(scheduleDeduplicatedOnContentAxis,
                    "#373：原计划时间行必须移除前导重复时钟图标并直接挂载于内容列左轴，仅右上角相对时间胶囊保留唯一时钟图标。");
                var secondarySharesLeftAxis = actionContent is not null &&
                    secondaryActions.HorizontalAlignment == HorizontalAlignment.Left &&
                    Math.Abs(secondaryActions.TranslatePoint(new Point(0, 0), actionContent).X) <= 0.5;
                if (!scheduleDeduplicatedOnContentAxis || !scheduledFitsCard || !divider || !snoozeMenuButtonMatches ||
                    !secondarySharesLeftAxis ||
                    openSourceIcon is null ||
                    openSourceIcon.Width != 14 ||
                    openSourceIcon.Height != 14 ||
                    openSourceIcon.Stretch != Stretch.Uniform)
                {
                    return false;
                }
            }

            if (!VerifyReminderCenterHeaderCountPillAndGhostMinimize(window, surface) ||
                !VerifyReminderCenterSharedLeftAxisAndScheduleWrapping(window) ||
                !VerifyReminderCenterCompactPrimaryGhostSecondaryAndTwoCardCapacity(window, surface, noteKey, countdownKey) ||
                !VerifyReminderCenterOutsetScrollRailAndRightAxisLock())
            {
                return false;
            }

            return VerifyReminderCenterSurfacesContrastMotionAndHighContrast(window, surface, noteKey, countdownKey);
        }
        finally
        {
            if (!window.Dispatcher.HasShutdownStarted)
            {
                window.Close();
            }
        }
    }

    private static bool VerifyReminderCenterSurfacesContrastMotionAndHighContrast(
        ReminderCenterWindow window,
        Border surface,
        ActiveReminderOccurrenceKey noteKey,
        ActiveReminderOccurrenceKey countdownKey)
    {
        window.SetDeliveryReady(noteKey);
        window.ShowDeliveryFailure(countdownKey);
        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        window.UpdateLayout();

        var noteRow = VisualDescendants<Border>(window).Single(border =>
            border.Tag is ActiveReminderOccurrenceKey rowKey && rowKey == noteKey);
        var countdownRow = VisualDescendants<Border>(window).Single(border =>
            border.Tag is ActiveReminderOccurrenceKey rowKey && rowKey == countdownKey);
        var heading = VisualDescendants<TextBlock>(window).Single(text => text.Text == "提醒中心");
        var noteSourceText = VisualDescendants<TextBlock>(noteRow).Single(text => text.Text == "便签");
        var countdownSourceText = VisualDescendants<TextBlock>(countdownRow).Single(text => text.Text == "倒计时");
        var noteTitleText = VisualDescendants<TextBlock>(noteRow).Single(text => text.Text == "视觉标识探针便签");
        var noteScheduledMoment = VisualDescendants<TextBlock>(noteRow).Single(text =>
            AutomationProperties.GetAutomationId(text) == "ReminderEntryScheduledMoment");
        var noteScheduledZone = VisualDescendants<TextBlock>(noteRow).Single(text =>
            AutomationProperties.GetAutomationId(text) == "ReminderEntryScheduledTimeZone");
        var deliveryError = VisualDescendants<TextBlock>(countdownRow).Single(text =>
            AutomationProperties.GetAutomationId(text) == "ReminderEntryDeliveryError");
        if (!deliveryError.IsVisible)
        {
            return false;
        }

        // #372：清透暖瓷卡片 (#FFFFFDFA) 与暖奶油窗底 (#FFFDF6EF) 上的主文字、辅助时间文字、来源类别文字及危险砖红错误文字对比度均 >= 4.5:1。
        foreach (var textElement in new[]
                 {
                     heading,
                     noteTitleText,
                     noteSourceText,
                     countdownSourceText,
                     noteScheduledMoment,
                     noteScheduledZone,
                     deliveryError
                 })
        {
            if (!ApplicationTheme.MeetsContrast(surface.Background, textElement.Foreground, 4.5) ||
                !ApplicationTheme.MeetsContrast(noteRow.Background, textElement.Foreground, 4.5))
            {
                return false;
            }
        }

        // #372：第一行「稍后提醒」复用共享次级胶囊悬停/按压平滑过渡，且不就地修改冻结画刷。
        var noteSnooze = FindEntryButton(noteRow, "稍后提醒：")!;
        noteSnooze.ApplyTemplate();
        var noteSnoozeSurface = (Border)noteSnooze.Template.FindName("Surface", noteSnooze);
        var noteSnoozeInteraction = (FrameworkElement)noteSnooze.Template.FindName("InteractionSurface", noteSnooze);
        var cardAlt = (SolidColorBrush)Application.Current.FindResource("CardAltBrush");
        var capsuleBorder = (SolidColorBrush)Application.Current.FindResource("SecondaryCapsuleBorderBrush");
        var hoverFill = (SolidColorBrush)Application.Current.FindResource("SecondaryCapsuleHoverBrush");
        var hoverBorder = (SolidColorBrush)Application.Current.FindResource("SecondaryCapsuleHoverBorderBrush");
        var pressedFill = (SolidColorBrush)Application.Current.FindResource("SecondaryCapsulePressedBrush");
        if (!ApplicationTheme.HasAnimationPreferenceOverrideForValidation)
        {
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
            {
                MotionBehavior.SetInputForValidation(noteSnoozeInteraction, isMouseOver: true, isPressed: false);
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                var hoverAnimated =
                    DependencyPropertyHelper.GetValueSource(noteSnoozeSurface, Border.BackgroundProperty).IsAnimated &&
                    DependencyPropertyHelper.GetValueSource(noteSnoozeSurface, Border.BorderBrushProperty).IsAnimated;
                MotionBehavior.ClearInputForValidation(noteSnoozeInteraction);
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                if (!hoverAnimated)
                {
                    return false;
                }
            }

            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                MotionBehavior.SetInputForValidation(noteSnoozeInteraction, isMouseOver: true, isPressed: false);
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                window.UpdateLayout();
                if (!ReferenceEquals(noteSnoozeSurface.Background, hoverFill) ||
                    !ReferenceEquals(noteSnoozeSurface.BorderBrush, hoverBorder))
                {
                    MotionBehavior.ClearInputForValidation(noteSnoozeInteraction);
                    return false;
                }

                MotionBehavior.SetInputForValidation(noteSnoozeInteraction, isMouseOver: true, isPressed: true);
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                window.UpdateLayout();
                var pressScaleMatches = noteSnoozeSurface.RenderTransform is ScaleTransform scale &&
                    Math.Abs(scale.ScaleX - 0.97) < 0.001 &&
                    Math.Abs(scale.ScaleY - 0.97) < 0.001;
                if (!ReferenceEquals(noteSnoozeSurface.Background, pressedFill) || !pressScaleMatches)
                {
                    MotionBehavior.ClearInputForValidation(noteSnoozeInteraction);
                    return false;
                }

                MotionBehavior.ClearInputForValidation(noteSnoozeInteraction);
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                window.UpdateLayout();
                if (!ReferenceEquals(noteSnoozeSurface.Background, cardAlt) ||
                    !ReferenceEquals(noteSnoozeSurface.BorderBrush, capsuleBorder) ||
                    !cardAlt.IsFrozen ||
                    !capsuleBorder.IsFrozen ||
                    !hoverFill.IsFrozen ||
                    !hoverBorder.IsFrozen ||
                    !pressedFill.IsFrozen)
                {
                    return false;
                }
            }
        }

        // #372：运行中开启与关闭系统对比度主题时，窗底、卡片、柔边分隔线、来源图标容器与按钮全部即时切换并完整恢复日间原色。
        var hcPalette = new ApplicationTheme.SystemContrastPalette(
            Window: Color.FromRgb(0x0A, 0x12, 0x1E),
            WindowText: Colors.White,
            Control: Color.FromRgb(0x1E, 0x2B, 0x3C),
            ControlText: Colors.White,
            Highlight: Color.FromRgb(0xFF, 0xE6, 0x00),
            HighlightText: Colors.Black,
            GrayText: Color.FromRgb(0x88, 0x99, 0xAA));
        var noteDivider = VisualDescendants<Border>(noteRow).Single(border =>
            border.TemplatedParent is null && border.Child is null && Math.Abs(border.Height - 1) < 0.01);
        var countdownDivider = VisualDescendants<Border>(countdownRow).Single(border =>
            border.TemplatedParent is null && border.Child is null && Math.Abs(border.Height - 1) < 0.01);
        var noteIconBlock = VisualDescendants<Border>(noteRow).Single(border =>
            AutomationProperties.GetAutomationId(border) == "ReminderEntrySourceIcon");
        var countdownIconBlock = VisualDescendants<Border>(countdownRow).Single(border =>
            AutomationProperties.GetAutomationId(border) == "ReminderEntrySourceIcon");
        var noteIconPath = VisualDescendants<System.Windows.Shapes.Path>(noteIconBlock).Single();
        var countdownIconPath = VisualDescendants<System.Windows.Shapes.Path>(countdownIconBlock).Single();
        var noteAcknowledge = FindEntryButton(noteRow, "知道了：")!;
        noteAcknowledge.ApplyTemplate();
        var noteAcknowledgeSurface = (Border)noteAcknowledge.Template.FindName("Surface", noteAcknowledge);
        var noteComplete = FindEntryButton(noteRow, "完成便签：")!;
        noteComplete.ApplyTemplate();
        var noteCompleteSurface = (Border)noteComplete.Template.FindName("Surface", noteComplete);
        var noteCompleteRing = noteComplete.Template.FindName("FocusRing", noteComplete) as Border;
        var noteCompleteIconShapes = VisualDescendants<System.Windows.Shapes.Shape>(noteComplete).ToArray();
        var noteOpenSource = FindEntryButton(noteRow, "打开")!;
        noteOpenSource.ApplyTemplate();
        var noteOpenSourceSurface = (Border)noteOpenSource.Template.FindName("Surface", noteOpenSource);
        var noteOpenSourceIcon = VisualDescendants<System.Windows.Shapes.Path>(noteOpenSource).Single();
        var countdownSnooze = FindEntryButton(countdownRow, "稍后提醒：")!;
        countdownSnooze.ApplyTemplate();
        var countdownSnoozeSurface = (Border)countdownSnooze.Template.FindName("Surface", countdownSnooze);
        var disabledNoteKey = new ActiveReminderOccurrenceKey(
            "identity-disabled-note-rule",
            new DateTimeOffset(2031, 12, 25, 3, 0, 0, TimeSpan.Zero));
        window.AddEntry(new ReminderCenterItem(
            disabledNoteKey,
            new NoteRecord(
                "identity-disabled-note",
                "高对比禁用幽灵按钮探针便签",
                "2031-04-05",
                false,
                Array.Empty<string>(),
                NoReminder.Instance),
            2,
            0));
        window.ShowDeliveryFailure(disabledNoteKey);
        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        window.UpdateLayout();
        var disabledNoteRow = VisualDescendants<Border>(window).Single(border =>
            border.Tag is ActiveReminderOccurrenceKey rowKey && rowKey == disabledNoteKey);
        var disabledComplete = FindEntryButton(disabledNoteRow, "完成便签：")!;
        disabledComplete.ApplyTemplate();
        var disabledCompleteSurface = (Border)disabledComplete.Template.FindName("Surface", disabledComplete);
        var disabledCompleteIconShapes = VisualDescendants<System.Windows.Shapes.Shape>(disabledComplete).ToArray();
        var countBadge = VisualDescendants<Border>(window).Single(border =>
            AutomationProperties.GetAutomationId(border) == "ReminderCenterCountBadge");
        var countText = (TextBlock)countBadge.Child;
        var minimize = VisualDescendants<Button>(window).Single(button =>
            AutomationProperties.GetAutomationId(button) == "ReminderCenterMinimizeToTaskbar");
        minimize.ApplyTemplate();
        var minimizeSurface = (Border)minimize.Template.FindName("Surface", minimize);
        var minimizeIcon = VisualDescendants<System.Windows.Shapes.Path>(minimize).Single();

        static bool HasSolidColor(Brush? brush, Color expected) =>
            brush is SolidColorBrush solid && solid.Color == expected;

        try
        {
            using (var hc = ApplicationTheme.OverrideHighContrastForValidation(true))
            {
                hc.ChangeColors(hcPalette);
                window.Activate();
                Keyboard.Focus(noteComplete);
                FocusVisualState.SetIsKeyboardFocusVisible(noteComplete, true);
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                window.UpdateLayout();

                var ghostContrastMatches =
                    HasSolidColor(noteCompleteSurface.Background, hcPalette.Window) &&
                    HasSolidColor(noteCompleteSurface.BorderBrush, hcPalette.WindowText) &&
                    HasSolidColor(noteComplete.Foreground, hcPalette.WindowText) &&
                    noteCompleteIconShapes.Length == 2 &&
                    noteCompleteIconShapes.All(shape => HasSolidColor(shape.Stroke, hcPalette.WindowText)) &&
                    noteCompleteRing is not null &&
                    HasSolidColor(noteCompleteRing.BorderBrush, hcPalette.Highlight) &&
                    HasSolidColor(noteOpenSourceSurface.Background, hcPalette.Window) &&
                    HasSolidColor(noteOpenSourceSurface.BorderBrush, hcPalette.WindowText) &&
                    HasSolidColor(noteOpenSource.Foreground, hcPalette.WindowText) &&
                    HasSolidColor(noteOpenSourceIcon.Stroke, hcPalette.WindowText) &&
                    !disabledComplete.IsEnabled &&
                    HasSolidColor(disabledCompleteSurface.Background, hcPalette.Control) &&
                    HasSolidColor(disabledCompleteSurface.BorderBrush, hcPalette.GrayText) &&
                    HasSolidColor(disabledComplete.Foreground, hcPalette.GrayText) &&
                    disabledCompleteIconShapes.Length == 2 &&
                    disabledCompleteIconShapes.All(shape => HasSolidColor(shape.Stroke, hcPalette.GrayText));

                FocusVisualState.SetIsKeyboardFocusVisible(noteComplete, false);
                Keyboard.ClearFocus();
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);

                if (!ghostContrastMatches ||
                    !HasSolidColor(window.Background, hcPalette.Window) ||
                    !HasSolidColor(surface.Background, hcPalette.Window) ||
                    !HasSolidColor(countBadge.Background, hcPalette.Window) ||
                    !HasSolidColor(countBadge.BorderBrush, hcPalette.WindowText) ||
                    !HasSolidColor(countText.Foreground, hcPalette.WindowText) ||
                    !HasSolidColor(minimizeSurface.Background, hcPalette.Window) ||
                    !HasSolidColor(minimizeSurface.BorderBrush, hcPalette.WindowText) ||
                    !HasSolidColor(minimize.Foreground, hcPalette.WindowText) ||
                    !HasSolidColor(minimizeIcon.Stroke, hcPalette.WindowText) ||
                    !HasSolidColor(noteRow.Background, hcPalette.Window) ||
                    !HasSolidColor(noteRow.BorderBrush, hcPalette.WindowText) ||
                    !HasSolidColor(countdownRow.Background, hcPalette.Window) ||
                    !HasSolidColor(countdownRow.BorderBrush, hcPalette.WindowText) ||
                    !HasSolidColor(noteDivider.Background, hcPalette.WindowText) ||
                    !HasSolidColor(countdownDivider.Background, hcPalette.WindowText) ||
                    !HasSolidColor(noteIconBlock.Background, hcPalette.Window) ||
                    !HasSolidColor(noteIconBlock.BorderBrush, hcPalette.WindowText) ||
                    !HasSolidColor(noteIconPath.Stroke, hcPalette.WindowText) ||
                    !HasSolidColor(countdownIconBlock.Background, hcPalette.Window) ||
                    !HasSolidColor(countdownIconBlock.BorderBrush, hcPalette.Highlight) ||
                    !HasSolidColor(countdownIconPath.Stroke, hcPalette.Highlight) ||
                    !HasSolidColor(noteAcknowledgeSurface.Background, hcPalette.Highlight) ||
                    !HasSolidColor(noteAcknowledgeSurface.BorderBrush, hcPalette.Highlight) ||
                    !HasSolidColor(noteAcknowledge.Foreground, hcPalette.HighlightText) ||
                    !HasSolidColor(noteSnoozeSurface.Background, hcPalette.Window) ||
                    !HasSolidColor(noteSnoozeSurface.BorderBrush, hcPalette.WindowText) ||
                    !HasSolidColor(noteSnooze.Foreground, hcPalette.WindowText) ||
                    !HasSolidColor(countdownSnoozeSurface.Background, hcPalette.Control) ||
                    !HasSolidColor(countdownSnoozeSurface.BorderBrush, hcPalette.GrayText) ||
                    !HasSolidColor(countdownSnooze.Foreground, hcPalette.GrayText))
                {
                    return false;
                }
            }

            window.SetDeliveryReady(countdownKey);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();

            return HasSolidColor(window.Background, Color.FromArgb(0xFF, 0xFD, 0xF6, 0xEF)) &&
                   HasSolidColor(surface.Background, Color.FromArgb(0xFF, 0xFD, 0xF6, 0xEF)) &&
                   HasSolidColor(countBadge.Background, Color.FromArgb(0xFF, 0xFE, 0xF0, 0xF1)) &&
                   HasSolidColor(countBadge.BorderBrush, Color.FromArgb(0xFF, 0xF6, 0xDF, 0xD3)) &&
                   HasSolidColor(countText.Foreground, Color.FromArgb(0xFF, 0x3B, 0x19, 0x0D)) &&
                   minimizeSurface.Background is SolidColorBrush { Color.A: 0 } &&
                   minimizeSurface.BorderBrush is SolidColorBrush { Color.A: 0 } &&
                   HasSolidColor(minimize.Foreground, Color.FromArgb(0xFF, 0x6B, 0x4A, 0x3C)) &&
                   HasSolidColor(minimizeIcon.Stroke, Color.FromArgb(0xFF, 0x6B, 0x4A, 0x3C)) &&
                   noteCompleteSurface.Background is SolidColorBrush { Color.A: 0 } &&
                   noteCompleteSurface.BorderBrush is SolidColorBrush { Color.A: 0 } &&
                   HasSolidColor(noteComplete.Foreground, Color.FromArgb(0xFF, 0x7A, 0x4B, 0x3A)) &&
                   noteCompleteIconShapes.All(shape => HasSolidColor(shape.Stroke, Color.FromArgb(0xFF, 0x7A, 0x4B, 0x3A))) &&
                   noteOpenSourceSurface.Background is SolidColorBrush { Color.A: 0 } &&
                   noteOpenSourceSurface.BorderBrush is SolidColorBrush { Color.A: 0 } &&
                   HasSolidColor(noteOpenSource.Foreground, Color.FromArgb(0xFF, 0x7A, 0x4B, 0x3A)) &&
                   HasSolidColor(noteOpenSourceIcon.Stroke, Color.FromArgb(0xFF, 0x7A, 0x4B, 0x3A)) &&
                   disabledCompleteSurface.Background is SolidColorBrush { Color.A: 0 } &&
                   disabledCompleteSurface.BorderBrush is SolidColorBrush { Color.A: 0 } &&
                   HasSolidColor(disabledComplete.Foreground, Color.FromArgb(0xFF, 0x7A, 0x4B, 0x3A)) &&
                   disabledCompleteIconShapes.All(shape => HasSolidColor(shape.Stroke, Color.FromArgb(0xFF, 0x7A, 0x4B, 0x3A))) &&
                   HasSolidColor(noteRow.Background, Color.FromArgb(0xFF, 0xFF, 0xFD, 0xFA)) &&
                   HasSolidColor(noteRow.BorderBrush, Color.FromArgb(0xFF, 0xF2, 0xDC, 0xD0)) &&
                   HasSolidColor(countdownRow.Background, Color.FromArgb(0xFF, 0xFF, 0xFD, 0xFA)) &&
                   HasSolidColor(countdownRow.BorderBrush, Color.FromArgb(0xFF, 0xF2, 0xDC, 0xD0)) &&
                   HasSolidColor(noteDivider.Background, Color.FromArgb(0xFF, 0xF2, 0xDC, 0xD0)) &&
                   HasSolidColor(countdownDivider.Background, Color.FromArgb(0xFF, 0xF2, 0xDC, 0xD0)) &&
                   HasSolidColor(noteIconBlock.Background, Color.FromArgb(0xFF, 0xFE, 0xD6, 0x7F)) &&
                   HasSolidColor(noteIconBlock.BorderBrush, Color.FromArgb(0xFF, 0xF6, 0xD9, 0xB2)) &&
                   HasSolidColor(noteIconPath.Stroke, Color.FromArgb(0xFF, 0xAD, 0x4A, 0x10)) &&
                   HasSolidColor(countdownIconBlock.Background, Color.FromArgb(0xFF, 0xFE, 0xF0, 0xF1)) &&
                   HasSolidColor(countdownIconBlock.BorderBrush, Color.FromArgb(0xFF, 0xC3, 0x39, 0x57)) &&
                   HasSolidColor(countdownIconPath.Stroke, Color.FromArgb(0xFF, 0xC3, 0x39, 0x57)) &&
                   noteAcknowledgeSurface.Background is LinearGradientBrush { IsFrozen: true, GradientStops.Count: 2 } restoredGradient &&
                   restoredGradient.GradientStops[0].Color == Color.FromArgb(0xFF, 0xBD, 0x40, 0x5C) &&
                   restoredGradient.GradientStops[1].Color == Color.FromArgb(0xFF, 0xC3, 0x39, 0x57) &&
                   HasSolidColor(noteSnoozeSurface.Background, Color.FromArgb(0xFF, 0xFE, 0xF9, 0xF5)) &&
                   HasSolidColor(noteSnoozeSurface.BorderBrush, Color.FromArgb(0xFF, 0xEB, 0xCA, 0xC0)) &&
                   HasSolidColor(countdownSnoozeSurface.Background, Color.FromArgb(0xFF, 0xFE, 0xF9, 0xF5)) &&
                   HasSolidColor(countdownSnoozeSurface.BorderBrush, Color.FromArgb(0xFF, 0xEB, 0xCA, 0xC0));
        }
        finally
        {
            window.RemoveEntry(disabledNoteKey);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        }
    }

    private static bool VerifyReminderCenterHeaderCountPillAndGhostMinimize(
        ReminderCenterWindow window,
        Border surface)
    {
        var pinkTintSoft = Application.Current.FindResource("PinkTintSoftBrush");
        var peachLine = Application.Current.FindResource("PeachLineBrush");
        var inkBrush = Application.Current.FindResource("InkBrush");
        var bodyBrush = Application.Current.FindResource("BodyBrush");
        var secondaryCapsule = Application.Current.FindResource("SecondaryCapsuleBrush");
        var secondaryCapsuleBorder = Application.Current.FindResource("SecondaryCapsuleBorderBrush");
        var hoverFill = (SolidColorBrush)Application.Current.FindResource("SecondaryCapsuleHoverBrush");
        var hoverBorder = (SolidColorBrush)Application.Current.FindResource("SecondaryCapsuleHoverBorderBrush");
        var pressedFill = (SolidColorBrush)Application.Current.FindResource("SecondaryCapsulePressedBrush");
        var activeBrush = Application.Current.FindResource("ActiveBrush");

        var heading = VisualDescendants<TextBlock>(window.DragHeader)
            .Single(text => string.Equals(text.Text, "提醒中心", StringComparison.Ordinal));
        var countBadge = VisualDescendants<Border>(window.DragHeader).SingleOrDefault(border =>
            string.Equals(AutomationProperties.GetAutomationId(border), "ReminderCenterCountBadge", StringComparison.Ordinal));
        Must(
            countBadge is not null &&
            !countBadge.Focusable &&
            countBadge.Margin == new Thickness(10, 0, 0, 0) &&
            countBadge.Padding == new Thickness(9, 2, 9, 2) &&
            countBadge.CornerRadius == new CornerRadius(9) &&
            countBadge.BorderThickness == new Thickness(1) &&
            ReferenceEquals(countBadge.Background, pinkTintSoft) &&
            ReferenceEquals(countBadge.BorderBrush, peachLine),
            "#373：顶栏待处理数量未封装入 ReminderCenterCountBadge 圆角计数胶囊（左外边距 10、内边距 9x2、圆角 9、柔粉底配 1 DIP 暖边）。");
        var countText = countBadge!.Child as TextBlock;
        Must(
            countText is not null &&
            Math.Abs(countText.FontSize - 13) <= 0.01 &&
            countText.FontWeight == FontWeights.SemiBold &&
            ReferenceEquals(countText.Foreground, inkBrush) &&
            Typography.GetNumeralAlignment(countText) == FontNumeralAlignment.Tabular &&
            countText.TextWrapping == TextWrapping.NoWrap &&
            string.Equals(countText.Text, "2 条", StringComparison.Ordinal) &&
            string.Equals(AutomationProperties.GetName(countText), "共 2 条提醒", StringComparison.Ordinal) &&
            ApplicationTheme.MeetsContrast(countBadge.Background, countText.Foreground, 4.5),
            "#373：计数胶囊内部文字未采用 13 DIP 半粗体、深暖墨前景、表格数字对齐与单行不换行，或计数与无障碍名称绑定缺失。");

        var acknowledgeAll = VisualDescendants<Button>(window.DragHeader).SingleOrDefault(button =>
            string.Equals(AutomationProperties.GetAutomationId(button), "ReminderCenterAcknowledgeAll", StringComparison.Ordinal));
        Must(
            acknowledgeAll is not null &&
            Math.Abs(acknowledgeAll.MinHeight - 34) <= 0.01 &&
            acknowledgeAll.ActualHeight >= 33.9 &&
            acknowledgeAll.Padding == new Thickness(11, 0, 11, 0) &&
            ReferenceEquals(acknowledgeAll.Background, secondaryCapsule) &&
            ReferenceEquals(acknowledgeAll.BorderBrush, secondaryCapsuleBorder) &&
            ButtonHasIconAndText(acknowledgeAll, "全部知道了"),
            "#373：顶栏「全部知道了」未收敛为最小高度 34 DIP、水平内边距 11 DIP 的次级胶囊按钮。");

        var minimize = VisualDescendants<Button>(window.DragHeader).SingleOrDefault(button =>
            string.Equals(AutomationProperties.GetAutomationId(button), "ReminderCenterMinimizeToTaskbar", StringComparison.Ordinal));
        Must(
            minimize is not null &&
            string.Equals(AutomationProperties.GetName(minimize), "收起提醒中心到任务栏", StringComparison.Ordinal) &&
            Math.Abs(minimize.MinHeight - 34) <= 0.01 &&
            minimize.ActualHeight >= 33.9 &&
            ButtonHasIconAndText(minimize, "收起") &&
            ReferenceEquals(minimize.Foreground, bodyBrush) &&
            ApplicationTheme.MeetsContrast(surface.Background, minimize.Foreground, 4.5) &&
            ApplicationTheme.MeetsContrast(hoverFill, minimize.Foreground, 4.5),
            "#373：顶栏「收起」未重构为最小高度 34 DIP、BodyBrush 图文且对比度 >= 4.5:1 的轻量图标文字按钮。");
        var minimizeIcon = VisualDescendants<System.Windows.Shapes.Path>(minimize!).SingleOrDefault();
        Must(
            minimizeIcon is not null &&
            ReferenceEquals(minimizeIcon.Data, IconGeometries.Resolve(IconGeometries.Minimize)) &&
            ReferenceEquals(minimizeIcon.Stroke, bodyBrush),
            "#373：顶栏「收起」缺少横线矢量图标或图标未使用 BodyBrush 前景。");

        minimize!.ApplyTemplate();
        var minimizeSurface = minimize.Template?.FindName("Surface", minimize) as Border;
        var minimizeFocusCapsule = minimize.Template?.FindName("FocusCapsule", minimize) as Border;
        var minimizeFocusRing = minimize.Template?.FindName("FocusRing", minimize) as Border;
        var minimizeInteraction = minimize.Template?.FindName("InteractionSurface", minimize) as FrameworkElement;
        Must(
            minimize.Background is SolidColorBrush { Color.A: 0 } &&
            minimize.BorderBrush is SolidColorBrush { Color.A: 0 } &&
            minimize.BorderThickness == new Thickness(0) &&
            minimizeSurface is not null &&
            minimizeSurface.Background is SolidColorBrush { Color.A: 0 } &&
            minimizeSurface.BorderBrush is SolidColorBrush { Color.A: 0 } &&
            minimizeFocusCapsule is not null &&
            minimizeFocusRing is not null &&
            minimizeInteraction is not null,
            "#373：顶栏「收起」常态背景与边框必须全透明。");

        if (!ApplicationTheme.HasAnimationPreferenceOverrideForValidation)
        {
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
            {
                MotionBehavior.SetInputForValidation(minimizeInteraction!, isMouseOver: true, isPressed: false);
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                var hoverAnimated =
                    DependencyPropertyHelper.GetValueSource(minimizeSurface!, Border.BackgroundProperty).IsAnimated &&
                    DependencyPropertyHelper.GetValueSource(minimizeSurface, Border.BorderBrushProperty).IsAnimated;
                MotionBehavior.ClearInputForValidation(minimizeInteraction!);
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                Must(hoverAnimated, "#373：顶栏「收起」指针悬停未平滑过渡暖胶囊底与细暖边。");
            }

            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                MotionBehavior.SetInputForValidation(minimizeInteraction!, isMouseOver: true, isPressed: false);
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                window.UpdateLayout();
                var hoverMatches =
                    ReferenceEquals(minimizeSurface!.Background, hoverFill) &&
                    ReferenceEquals(minimizeSurface.BorderBrush, hoverBorder) &&
                    minimizeSurface.BorderThickness == new Thickness(1);

                MotionBehavior.SetInputForValidation(minimizeInteraction!, isMouseOver: true, isPressed: true);
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                window.UpdateLayout();
                var pressMatches =
                    ReferenceEquals(minimizeSurface.Background, pressedFill) &&
                    minimizeSurface.RenderTransform is ScaleTransform scale &&
                    Math.Abs(scale.ScaleX - 0.97) < 0.001 &&
                    Math.Abs(scale.ScaleY - 0.97) < 0.001;

                MotionBehavior.ClearInputForValidation(minimizeInteraction!);
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                window.UpdateLayout();
                var restoredMatches =
                    minimizeSurface.Background is SolidColorBrush { Color.A: 0 } &&
                    minimizeSurface.BorderBrush is SolidColorBrush { Color.A: 0 };
                Must(hoverMatches && pressMatches && restoredMatches,
                    "#373：顶栏「收起」悬停/按压终态或移开恢复全透明状态不符。");
            }
        }

        window.Activate();
        Keyboard.Focus(minimize);
        FocusVisualState.SetIsKeyboardFocusVisible(minimize, true);
        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        window.UpdateLayout();
        var keyboardFocusMatches =
            KeyboardFocusPolicy.KeyboardFocusDrawnOnce(minimize) &&
            ReferenceEquals(minimizeFocusRing!.BorderBrush, activeBrush) &&
            minimizeFocusRing.BorderThickness == new Thickness(2) &&
            ReferenceEquals(minimizeFocusCapsule!.Background, hoverFill) &&
            ReferenceEquals(minimizeFocusCapsule.BorderBrush, hoverBorder) &&
            minimizeFocusCapsule.BorderThickness == new Thickness(1);
        FocusVisualState.SetIsKeyboardFocusVisible(minimize, false);
        Keyboard.ClearFocus();
        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        Must(keyboardFocusMatches,
            "#373：顶栏「收起」键盘聚焦未同时浮现暖胶囊底与细暖边并点亮单层 2 DIP ActiveBrush 焦点环。");

        foreach (var width in new[] { 460d, 400d })
        {
            window.Width = width;
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();
            var header = window.DragHeader;
            Rect HeaderRect(FrameworkElement element) =>
                new(element.TranslatePoint(new Point(0, 0), header), new Size(element.ActualWidth, element.ActualHeight));
            var headingRect = HeaderRect(heading);
            var badgeRect = HeaderRect(countBadge);
            var ackRect = HeaderRect(acknowledgeAll!);
            var minRect = HeaderRect(minimize);
            var centerY = (headingRect.Top + headingRect.Bottom) / 2;
            var sameLineAndNoOverlap =
                Math.Abs(window.ActualWidth - width) <= 1.0 &&
                headingRect.Left >= -0.5 &&
                headingRect.Right <= badgeRect.Left - 8.5 &&
                badgeRect.Right <= ackRect.Left + 0.5 &&
                ackRect.Right <= minRect.Left - 4.0 &&
                minRect.Right <= header.ActualWidth + 0.5 &&
                new[] { badgeRect, ackRect, minRect }.All(rect =>
                    Math.Abs(((rect.Top + rect.Bottom) / 2) - centerY) <= 2.0);
            var noTextClipped = new[]
                {
                    (Container: (FrameworkElement)header, Text: heading),
                    (Container: countBadge, Text: countText!),
                    (Container: acknowledgeAll!, Text: VisualDescendants<TextBlock>(acknowledgeAll!).Single()),
                    (Container: minimize, Text: VisualDescendants<TextBlock>(minimize).Single())
                }
                .All(pair =>
                {
                    var origin = pair.Text.TranslatePoint(new Point(0, 0), pair.Container);
                    return pair.Text.ActualWidth > 0 &&
                           pair.Text.ActualHeight > 0 &&
                           origin.X >= -0.5 &&
                           origin.Y >= -0.5 &&
                           origin.X + pair.Text.ActualWidth <= pair.Container.ActualWidth + 0.5 &&
                           origin.Y + pair.Text.ActualHeight <= pair.Container.ActualHeight + 0.5;
                });
            Must(sameLineAndNoOverlap && noTextClipped,
                $"#373：宽度 {width:0} DIP 下顶栏标题、计数胶囊、全部知道了与收起按钮出现重叠或裁切：" +
                $"heading={headingRect}, badge={badgeRect}, ack={ackRect}, min={minRect}, headerWidth={header.ActualWidth:0.##}。");
        }
        window.Width = 460;
        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        window.UpdateLayout();

        static MouseButtonEventArgs CreateHeaderMouseDown() =>
            new(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            {
                RoutedEvent = UIElement.MouseLeftButtonDownEvent
            };
        var dragBefore = window.NativeWindowDragRequestCount;
        window.DragHeader.RaiseEvent(CreateHeaderMouseDown());
        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        Must(window.NativeWindowDragRequestCount == dragBefore + 1, "#373：顶栏空白处拖拽未正常生效。");

        acknowledgeAll!.RaiseEvent(CreateHeaderMouseDown());
        VisualDescendants<TextBlock>(acknowledgeAll).Single().RaiseEvent(CreateHeaderMouseDown());
        minimize.RaiseEvent(CreateHeaderMouseDown());
        VisualDescendants<TextBlock>(minimize).Single().RaiseEvent(CreateHeaderMouseDown());
        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        Must(window.NativeWindowDragRequestCount == dragBefore + 1,
            "#373：点击顶栏「全部知道了」或「收起」按钮误触发了窗口拖拽。");

        minimize.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        var minimizedOk = window.WindowState == WindowState.Minimized;
        window.WindowState = WindowState.Normal;
        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        window.UpdateLayout();
        Must(minimizedOk, "#373：点击顶栏「收起」按钮未将窗口最小化。");
        return true;
    }

    private static bool VerifyReminderCenterSharedLeftAxisAndScheduleWrapping(ReminderCenterWindow window)
    {
        const string longTitle =
            "这是一条用于验证提醒中心共同左轴与计划时间流式换行的超长便签正文标题，确保超过两行折叠阈值并挂载展开全文按钮以完成七要素同轴核验";
        var longKey = new ActiveReminderOccurrenceKey(
            "identity-long-axis-rule",
            new DateTimeOffset(2031, 4, 5, 1, 30, 0, TimeSpan.Zero));
        window.AddEntry(new ReminderCenterItem(
            longKey,
            new NoteRecord(
                "identity-long-axis-note",
                longTitle,
                "2031-04-05",
                false,
                Array.Empty<string>(),
                NoReminder.Instance),
            2,
            0));
        try
        {
            window.SetDeliveryReady(longKey);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();

            var row = VisualDescendants<Border>(window).Single(border =>
                border.Tag is ActiveReminderOccurrenceKey rowKey && rowKey == longKey);
            var snoozeButton = FindEntryButton(row, "稍后提醒：")
                ?? throw new InvalidOperationException("#373：缺少稍后提醒按钮。");
            var snoozeMenu = snoozeButton.ContextMenu
                ?? throw new InvalidOperationException("#373：缺少稍后提醒菜单。");
            SelectReminderSnoozeMenuItem(window, snoozeButton, snoozeMenu, ReminderSnoozeOption.Custom);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();

            var sourceLabel = VisualDescendants<TextBlock>(row)
                .Single(text => string.Equals(text.Text, "便签", StringComparison.Ordinal));
            var title = VisualDescendants<TextBlock>(row)
                .Single(text => string.Equals(text.Text, longTitle, StringComparison.Ordinal));
            var disclosure = VisualDescendants<Button>(row).SingleOrDefault(button =>
                string.Equals(AutomationProperties.GetAutomationId(button), "ReminderEntryTitleDisclosure", StringComparison.Ordinal));
            var scheduleFlow = VisualDescendants<WrapPanel>(row).Single(panel =>
                string.Equals(AutomationProperties.GetAutomationId(panel), "ReminderEntryScheduleFlow", StringComparison.Ordinal));
            var moment = VisualDescendants<TextBlock>(scheduleFlow).Single(text =>
                string.Equals(AutomationProperties.GetAutomationId(text), "ReminderEntryScheduledMoment", StringComparison.Ordinal));
            var zone = VisualDescendants<TextBlock>(scheduleFlow).Single(text =>
                string.Equals(AutomationProperties.GetAutomationId(text), "ReminderEntryScheduledTimeZone", StringComparison.Ordinal));
            var primaryActions = VisualDescendants<WrapPanel>(row).Single(panel =>
                string.Equals(AutomationProperties.GetAutomationId(panel), "ReminderEntryActionsPrimaryRow", StringComparison.Ordinal));
            var secondaryActions = VisualDescendants<WrapPanel>(row).Single(panel =>
                string.Equals(AutomationProperties.GetAutomationId(panel), "ReminderEntryActionsSecondaryRow", StringComparison.Ordinal));
            var customPanel = VisualDescendants<StackPanel>(row).SingleOrDefault(panel =>
                string.Equals(AutomationProperties.GetAutomationId(panel), "ReminderEntryCustomSnoozePanel", StringComparison.Ordinal));
            Must(disclosure is { IsVisible: true } && customPanel is { IsVisible: true },
                "#373：长标题展开按钮或自定义稍后表单未可见挂载。");

            foreach (var width in new[] { 460d, 400d })
            {
                window.Width = width;
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                window.UpdateLayout();

                double LeftInWindow(FrameworkElement element) => element.TranslatePoint(new Point(0, 0), window).X;
                var axisXs = new (string Name, double X)[]
                {
                    ("source", LeftInWindow(sourceLabel)),
                    ("title", LeftInWindow(title)),
                    ("disclosure", LeftInWindow(disclosure!)),
                    ("scheduleFlow", LeftInWindow(scheduleFlow)),
                    ("moment", LeftInWindow(moment)),
                    ("primaryRow", LeftInWindow(primaryActions)),
                    ("primaryFirst", LeftInWindow((FrameworkElement)primaryActions.Children[0])),
                    ("secondaryRow", LeftInWindow(secondaryActions)),
                    ("secondaryFirst", LeftInWindow((FrameworkElement)secondaryActions.Children[0])),
                    ("customPanel", LeftInWindow(customPanel!))
                };
                var minX = axisXs.Min(item => item.X);
                var maxX = axisXs.Max(item => item.X);
                Must(maxX - minX <= 0.5,
                    $"#373：宽度 {width:0} DIP 下来源类别、正文标题、长标题展开按钮、计划时间行、两行动作组及自定义稍后表单未共享同一内容左轴（偏差 {maxX - minX:0.###} > 0.5 DIP）：" +
                    string.Join(", ", axisXs.Select(item => $"{item.Name}={item.X:0.##}")));

                var momentOrigin = moment.TranslatePoint(new Point(0, 0), scheduleFlow);
                var zoneOrigin = zone.TranslatePoint(new Point(0, 0), scheduleFlow);
                if (Math.Abs(width - 460) < 0.1)
                {
                    Must(Math.Abs(momentOrigin.Y - zoneOrigin.Y) <= 0.5 &&
                         zoneOrigin.X >= momentOrigin.X + moment.ActualWidth - 0.5,
                        $"#373：460 DIP 下原计划时刻与（北京时间）未自然同行：moment=({momentOrigin.X:0.##},{momentOrigin.Y:0.##},{moment.ActualWidth:0.##}), " +
                        $"zone=({zoneOrigin.X:0.##},{zoneOrigin.Y:0.##},{zone.ActualWidth:0.##}), flowWidth={scheduleFlow.ActualWidth:0.##}。");
                }
                else
                {
                    Must(zoneOrigin.Y > momentOrigin.Y + 0.5 &&
                         Math.Abs(LeftInWindow(zone) - LeftInWindow(sourceLabel)) <= 0.5,
                        $"#373：400 DIP 下（北京时间）未整段换入次行左对齐：moment=({momentOrigin.X:0.##},{momentOrigin.Y:0.##},{moment.ActualWidth:0.##}), " +
                        $"zone=({zoneOrigin.X:0.##},{zoneOrigin.Y:0.##},{zone.ActualWidth:0.##}), flowWidth={scheduleFlow.ActualWidth:0.##}。");
                }
            }

            return true;
        }
        finally
        {
            window.RemoveEntry(longKey);
            window.Width = 460;
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();
        }
    }

    private static bool VerifyReminderCenterCompactPrimaryGhostSecondaryAndTwoCardCapacity(
        ReminderCenterWindow window,
        Border surface,
        ActiveReminderOccurrenceKey noteKey,
        ActiveReminderOccurrenceKey countdownKey)
    {
        var noteRow = VisualDescendants<Border>(window).Single(border =>
            border.Tag is ActiveReminderOccurrenceKey rowKey && rowKey == noteKey);
        var countdownRow = VisualDescendants<Border>(window).Single(border =>
            border.Tag is ActiveReminderOccurrenceKey rowKey && rowKey == countdownKey);
        var inlineEditBrush = (SolidColorBrush)Application.Current.FindResource("InlineActionEditBrush");
        var overlayHover = (SolidColorBrush)Application.Current.FindResource("OverlayHoverBrush");
        var hoverBorder = (SolidColorBrush)Application.Current.FindResource("SecondaryCapsuleHoverBorderBrush");
        var pressedFill = (SolidColorBrush)Application.Current.FindResource("SecondaryCapsulePressedBrush");
        var activeBrush = Application.Current.FindResource("ActiveBrush");

        // 1. 送达确认前：知道了、稍后提醒、完成便签处于禁用且完成便签降透；打开来源可用且可聚焦，Esc 落到打开来源。
        var noteAck = FindEntryButton(noteRow, "知道了：")!;
        var noteSnooze = FindEntryButton(noteRow, "稍后提醒：")!;
        var noteComplete = FindEntryButton(noteRow, "完成便签：")!;
        var noteOpenSource = FindEntryButton(noteRow, "打开便签来源：")!;
        var countdownOpenSource = FindEntryButton(countdownRow, "打开倒计时来源：")!;
        Must(
            !noteAck.IsEnabled &&
            !noteSnooze.IsEnabled &&
            !noteComplete.IsEnabled &&
            noteOpenSource.IsEnabled &&
            noteOpenSource.Focusable &&
            noteOpenSource.IsTabStop,
            "#374：送达确认前必须禁用知道了、稍后提醒与完成便签，并保持打开来源可用且可聚焦。");
        window.Activate();
        Keyboard.ClearFocus();
        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        WindowValidationInput.RaiseKey(window, Key.Escape);
        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        Must(
            ReferenceEquals(Keyboard.FocusedElement, noteOpenSource),
            $"#374：知道了被禁用时按 Esc 必须将焦点移至首条目的打开来源，实际焦点为 {Keyboard.FocusedElement}。");

        // 2. 确认首条便签送达后：Esc 移至首条目知道了；连续 Tab 顺序覆盖两行动作。
        window.SetDeliveryReady(noteKey);
        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        window.UpdateLayout();
        WindowValidationInput.RaiseKey(window, Key.Escape);
        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        Must(
            ReferenceEquals(Keyboard.FocusedElement, noteAck),
            $"#374：知道了可用时按 Esc 必须将焦点移至首条目的知道了，实际焦点为 {Keyboard.FocusedElement}。");
        var tabNext = new TraversalRequest(FocusNavigationDirection.Next);
        Must(
            noteAck.MoveFocus(tabNext) &&
            ReferenceEquals(Keyboard.FocusedElement, noteSnooze) &&
            noteSnooze.MoveFocus(tabNext) &&
            ReferenceEquals(Keyboard.FocusedElement, noteComplete) &&
            noteComplete.MoveFocus(tabNext) &&
            ReferenceEquals(Keyboard.FocusedElement, noteOpenSource),
            "#374：便签提醒两行动作（含第二行幽灵按钮）未保持条目内连续 Tab 顺序。");

        // 3. 第一行紧凑主次按钮（34 DIP）与收紧后的纵向间距（5 / 5 / 8 DIP）。
        foreach (var (row, isNote) in new[] { (noteRow, true), (countdownRow, false) })
        {
            var title = VisualDescendants<TextBlock>(row).Single(text =>
                text.Text == (isNote ? "视觉标识探针便签" : "视觉标识探针倒计时"));
            var scheduleFlow = VisualDescendants<WrapPanel>(row).Single(panel =>
                AutomationProperties.GetAutomationId(panel) == "ReminderEntryScheduleFlow");
            var primaryRow = VisualDescendants<WrapPanel>(row).Single(panel =>
                AutomationProperties.GetAutomationId(panel) == "ReminderEntryActionsPrimaryRow");
            var secondaryRow = VisualDescendants<WrapPanel>(row).Single(panel =>
                AutomationProperties.GetAutomationId(panel) == "ReminderEntryActionsSecondaryRow");
            var ack = FindEntryButton(row, "知道了：")!;
            var snooze = FindEntryButton(row, "稍后提醒：")!;
            Must(
                title.Margin == new Thickness(0, 5, 0, 0) &&
                Math.Abs(scheduleFlow.Margin.Top - 5) <= 0.01 &&
                primaryRow.Margin == new Thickness(0, 8, 0, 0) &&
                Math.Abs(secondaryRow.Margin.Top - 8) <= 0.01,
                $"#374：卡片内部纵向间距未收紧为标题 5、计划时间 5、第一行 8、第二行 8 DIP：" +
                $"title={title.Margin}, schedule={scheduleFlow.Margin}, primary={primaryRow.Margin}, secondary={secondaryRow.Margin}。");
            Must(
                Math.Abs(ack.MinHeight - 34) <= 0.01 &&
                ack.ActualHeight >= 33.9 && ack.ActualHeight <= 34.5 &&
                Math.Abs(ack.MinWidth - 84) <= 0.01 &&
                ack.Padding == new Thickness(10, 0, 10, 0) &&
                Math.Abs(ack.Margin.Right - 8) <= 0.01 &&
                Math.Abs(snooze.MinHeight - 34) <= 0.01 &&
                snooze.ActualHeight >= 33.9 && snooze.ActualHeight <= 34.5 &&
                Math.Abs(snooze.MinWidth - 108) <= 0.01 &&
                snooze.Padding == new Thickness(10, 0, 10, 0),
                $"#374：第一行按钮未收敛为 34 DIP 紧凑规格（知道了 MinWidth=84 Padding=10,0；稍后提醒 MinWidth=108 Padding=10,0）：" +
                $"ack=({ack.MinWidth},{ack.MinHeight},{ack.ActualHeight:0.##},{ack.Padding}), " +
                $"snooze=({snooze.MinWidth},{snooze.MinHeight},{snooze.ActualHeight:0.##},{snooze.Padding})。");
        }

        // 4. 第二行轻量幽灵图标文字按钮（30 DIP，14 x 14 等比图标，常态全透明零外框，InlineActionEditBrush >= 4.5:1，120ms 蜜桃浅底悬停 + 0.97 微缩放 + 单层 2 DIP 焦点环）。
        Must(
            FindEntryButton(countdownRow, "完成便签：") is null,
            "#374：倒计时来源不得渲染完成便签按钮。");
        Must(
            noteComplete.Content is StackPanel { Children.Count: 2 } completeContent &&
            completeContent.Children[0] is Grid { Width: 14, Height: 14 } checkCircleHost &&
            checkCircleHost.Children.OfType<System.Windows.Shapes.Ellipse>().SingleOrDefault() is { Width: 14, Height: 14, Stretch: Stretch.Uniform } &&
            checkCircleHost.Children.OfType<System.Windows.Shapes.Path>().SingleOrDefault() is
                { Stretch: Stretch.Uniform } checkTick &&
            ReferenceEquals(checkTick.Data, IconGeometries.Resolve(IconGeometries.Checkmark)) &&
            checkTick.Data.IsFrozen,
            "#374：完成便签前导图标不是 14 x 14 DIP 等比圆圈对勾图标（复用冻结 IconCheckmarkGeometry）。");

        foreach (var ghost in new[] { noteComplete, noteOpenSource, countdownOpenSource })
        {
            ghost.ApplyTemplate();
            var ghostSurface = ghost.Template?.FindName("Surface", ghost) as Border;
            var ghostFocusCapsule = ghost.Template?.FindName("FocusCapsule", ghost) as Border;
            var ghostFocusRing = ghost.Template?.FindName("FocusRing", ghost) as Border;
            var ghostInteraction = ghost.Template?.FindName("InteractionSurface", ghost) as FrameworkElement;
            var ghostLabel = VisualDescendants<TextBlock>(ghost).Single();
            var ghostShapes = VisualDescendants<System.Windows.Shapes.Shape>(ghost).ToArray();

            Must(
                Math.Abs(ghost.MinHeight - 30) <= 0.01 &&
                ghost.ActualHeight >= 29.9 && ghost.ActualHeight <= 30.5 &&
                Math.Abs(ghost.MinWidth) <= 0.01 &&
                ghost.Padding == new Thickness(8, 0, 8, 0) &&
                ghost.Background is SolidColorBrush { Color.A: 0 } &&
                ghost.BorderBrush is SolidColorBrush { Color.A: 0 } &&
                ghost.BorderThickness == new Thickness(0) &&
                ghostSurface is not null &&
                ghostSurface.Background is SolidColorBrush { Color.A: 0 } &&
                ghostSurface.BorderBrush is SolidColorBrush { Color.A: 0 } &&
                ghostFocusCapsule is not null &&
                ghostFocusRing is not null &&
                ghostInteraction is not null &&
                ReferenceEquals(ghost.Foreground, inlineEditBrush) &&
                ReferenceEquals(ghostLabel.Foreground, inlineEditBrush) &&
                ghostShapes.Length > 0 &&
                ghostShapes.All(shape => ReferenceEquals(shape.Stroke, inlineEditBrush)) &&
                ApplicationTheme.MeetsContrast(noteRow.Background, ghost.Foreground, 4.5) &&
                ApplicationTheme.MeetsContrast(surface.Background, ghost.Foreground, 4.5) &&
                ApplicationTheme.MeetsContrast(overlayHover, ghost.Foreground, 4.5),
                $"#374：第二行动作「{AutomationProperties.GetName(ghost)}」未重构为 MinHeight=30、MinWidth=0、Padding=8,0、常态全透明零外框、InlineActionEditBrush 图文（对比度 >= 4.5:1）的轻量幽灵按钮。");

            if (!ApplicationTheme.HasAnimationPreferenceOverrideForValidation)
            {
                var hoverDurationMs = Application.Current.TryFindResource("MotionHoverDuration") is Duration d && d.HasTimeSpan
                    ? d.TimeSpan.TotalMilliseconds
                    : -1;
                Must(Math.Abs(hoverDurationMs - 120) <= 0.1, $"#374：MotionHoverDuration 应为 120ms，实际为 {hoverDurationMs}ms。");

                using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
                {
                    MotionBehavior.SetInputForValidation(ghostInteraction!, isMouseOver: true, isPressed: false);
                    WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                    var hoverAnimated =
                        DependencyPropertyHelper.GetValueSource(ghostSurface!, Border.BackgroundProperty).IsAnimated &&
                        DependencyPropertyHelper.GetValueSource(ghostSurface, Border.BorderBrushProperty).IsAnimated;
                    MotionBehavior.ClearInputForValidation(ghostInteraction!);
                    WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                    Must(hoverAnimated, $"#374：第二行幽灵按钮「{AutomationProperties.GetName(ghost)}」悬停未执行 120ms 平滑过渡。");
                }

                using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
                {
                    MotionBehavior.SetInputForValidation(ghostInteraction!, isMouseOver: true, isPressed: false);
                    WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                    window.UpdateLayout();
                    var hoverMatches =
                        ReferenceEquals(ghostSurface!.Background, overlayHover) &&
                        ReferenceEquals(ghostSurface.BorderBrush, hoverBorder) &&
                        ghostSurface.BorderThickness == new Thickness(1);

                    MotionBehavior.SetInputForValidation(ghostInteraction!, isMouseOver: true, isPressed: true);
                    WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                    window.UpdateLayout();
                    var pressMatches =
                        ReferenceEquals(ghostSurface.Background, pressedFill) &&
                        ghostSurface.RenderTransform is ScaleTransform scale &&
                        Math.Abs(scale.ScaleX - 0.97) < 0.001 &&
                        Math.Abs(scale.ScaleY - 0.97) < 0.001;

                    MotionBehavior.ClearInputForValidation(ghostInteraction!);
                    WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                    window.UpdateLayout();
                    var restoredMatches =
                        ghostSurface.Background is SolidColorBrush { Color.A: 0 } &&
                        ghostSurface.BorderBrush is SolidColorBrush { Color.A: 0 };
                    Must(hoverMatches && pressMatches && restoredMatches,
                        $"#374：第二行幽灵按钮「{AutomationProperties.GetName(ghost)}」悬停 OverlayHoverBrush+1 DIP 细暖边、按压 0.97 微缩放或恢复全透明状态不符。");
                }
            }

            Keyboard.Focus(ghost);
            FocusVisualState.SetIsKeyboardFocusVisible(ghost, true);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();
            var focusMatches =
                KeyboardFocusPolicy.KeyboardFocusDrawnOnce(ghost) &&
                ReferenceEquals(ghostFocusRing!.BorderBrush, activeBrush) &&
                ghostFocusRing.BorderThickness == new Thickness(2) &&
                ReferenceEquals(ghostFocusCapsule!.Background, overlayHover) &&
                ReferenceEquals(ghostFocusCapsule.BorderBrush, hoverBorder) &&
                ghostFocusCapsule.BorderThickness == new Thickness(1);
            FocusVisualState.SetIsKeyboardFocusVisible(ghost, false);
            Keyboard.ClearFocus();
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            Must(focusMatches,
                $"#374：第二行幽灵按钮「{AutomationProperties.GetName(ghost)}」键盘聚焦未点亮单层 2 DIP ActiveBrush 焦点环与柔和蜜桃浅底胶囊。");
        }

        // 5. 460 DIP 与 400 DIP 宽度下便签与倒计时两行按钮均恰为两行、互不重叠不裁切，倒计时仅渲染打开来源且紧贴左轴。
        foreach (var width in new[] { 460d, 400d })
        {
            window.Width = width;
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();

            foreach (var (row, isNote) in new[] { (noteRow, true), (countdownRow, false) })
            {
                var primaryRow = VisualDescendants<WrapPanel>(row).Single(panel =>
                    AutomationProperties.GetAutomationId(panel) == "ReminderEntryActionsPrimaryRow");
                var secondaryRow = VisualDescendants<WrapPanel>(row).Single(panel =>
                    AutomationProperties.GetAutomationId(panel) == "ReminderEntryActionsSecondaryRow");
                var contentPanel = (Panel)primaryRow.Parent;
                Rect InContent(FrameworkElement element) =>
                    new(element.TranslatePoint(new Point(0, 0), contentPanel), new Size(element.ActualWidth, element.ActualHeight));

                var p0 = InContent((FrameworkElement)primaryRow.Children[0]);
                var p1 = InContent((FrameworkElement)primaryRow.Children[1]);
                var s0 = InContent((FrameworkElement)secondaryRow.Children[0]);
                Must(
                    Math.Abs(p0.Left) <= 0.5 &&
                    Math.Abs(p0.Top - p1.Top) <= 1.0 &&
                    p0.Right <= p1.Left + 0.5 &&
                    p1.Right <= contentPanel.ActualWidth + 0.5 &&
                    s0.Top >= Math.Max(p0.Bottom, p1.Bottom) - 0.5 &&
                    Math.Abs(s0.Left) <= 0.5 &&
                    s0.Right <= contentPanel.ActualWidth + 0.5,
                    $"#374：宽度 {width:0} DIP 下提醒操作区第一行或第二行首项出现折行、重叠、裁切或脱离左轴。");
                if (isNote)
                {
                    var s1 = InContent((FrameworkElement)secondaryRow.Children[1]);
                    Must(
                        secondaryRow.Children.Count == 2 &&
                        Math.Abs(s0.Top - s1.Top) <= 1.0 &&
                        s0.Right <= s1.Left + 0.5 &&
                        s1.Right <= contentPanel.ActualWidth + 0.5,
                        $"#374：宽度 {width:0} DIP 下便签第二行两个幽灵按钮发生折行、重叠或裁切：s0={s0}, s1={s1}, contentW={contentPanel.ActualWidth:0.##}。");
                }
                else
                {
                    Must(
                        secondaryRow.Children.Count == 1 &&
                        Math.Abs(secondaryRow.ActualWidth - s0.Width) <= 0.5 &&
                        s0.Width < contentPanel.ActualWidth - 1.0,
                        $"#374：宽度 {width:0} DIP 下倒计时第二行未仅渲染打开来源或发生了居中/拉伸：rowW={secondaryRow.ActualWidth:0.##}, btn={s0}。");
                }
            }
        }
        window.Width = 460;
        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        window.UpdateLayout();

        // 6. 默认 460 x 520 DIP 窗口装入三条标准单行标题便签来源提醒条目时，首屏完整容纳前两张卡片（无纵向裁切）并自然露出第三张卡片顶缘。
        var capacityWindow = new ReminderCenterWindow();
        PrepareOffscreenValidationWindow(capacityWindow);
        try
        {
            for (var index = 0; index < 3; index++)
            {
                var itemKey = new ActiveReminderOccurrenceKey(
                    $"capacity-note-rule-{index}",
                    new DateTimeOffset(2031, 12, 25, 1, index, 0, TimeSpan.Zero));
                capacityWindow.AddEntry(new ReminderCenterItem(
                    itemKey,
                    new NoteRecord(
                        $"capacity-note-{index}",
                        $"核对本周例会纪要第 {index + 1} 项",
                        "2031-12-25",
                        false,
                        Array.Empty<string>(),
                        NoReminder.Instance),
                    index,
                    0));
                capacityWindow.SetDeliveryReady(itemKey);
            }

            capacityWindow.Show();
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            capacityWindow.UpdateLayout();

            var scroller = VisualDescendants<ScrollViewer>(capacityWindow)
                .Single(candidate => AutomationProperties.GetName(candidate) == "提醒条目列表");
            var cards = VisualDescendants<Border>(scroller)
                .Where(border => border.Tag is ActiveReminderOccurrenceKey)
                .ToArray();
            Must(
                Math.Abs(capacityWindow.ActualWidth - 460) <= 1.0 &&
                Math.Abs(capacityWindow.ActualHeight - 520) <= 1.0 &&
                cards.Length == 3 &&
                Math.Abs(scroller.VerticalOffset) <= 0.5,
                $"#374：首屏双卡容量探针窗口尺寸或初始滚动状态异常：size=({capacityWindow.ActualWidth:0.##}x{capacityWindow.ActualHeight:0.##}), cards={cards.Length}, offset={scroller.VerticalOffset:0.##}。");

            Rect InViewport(FrameworkElement card) =>
                new(card.TranslatePoint(new Point(0, 0), scroller), new Size(card.ActualWidth, card.ActualHeight));
            var c0 = InViewport(cards[0]);
            var c1 = InViewport(cards[1]);
            var c2 = InViewport(cards[2]);
            Must(
                c0.Height <= 202.5 &&
                c1.Height <= 202.5 &&
                c0.Top >= -0.5 &&
                c1.Bottom <= scroller.ViewportHeight + 0.5 &&
                c2.Top >= c1.Bottom + 7.5 &&
                c2.Top <= scroller.ViewportHeight - 4.0 &&
                c2.Bottom > scroller.ViewportHeight + 20.0 &&
                scroller.ScrollableHeight > 0,
                $"#374：默认 460 x 520 DIP 窗口未完整容纳前两张标准提醒卡并自然露出第三张卡片顶缘：" +
                $"viewportH={scroller.ViewportHeight:0.##}, c0={c0}, c1={c1}, c2={c2}, scrollableH={scroller.ScrollableHeight:0.##}。");
        }
        finally
        {
            capacityWindow.ForceClose();
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        }

        return true;
    }

    private static bool VerifyReminderCenterOutsetScrollRailAndRightAxisLock()
    {
        var baseUtc = new DateTimeOffset(2031, 12, 25, 1, 0, 0, TimeSpan.Zero);
        var window = new ReminderCenterWindow();
        PrepareOffscreenValidationWindow(window);
        try
        {
            var firstKey = new ActiveReminderOccurrenceKey("right-axis-rule-00", baseUtc);
            window.AddEntry(new ReminderCenterItem(
                firstKey,
                new NoteRecord(
                    "right-axis-note-00",
                    "验证单条无溢出与多条溢出右轴对齐第 1 项",
                    "2031-12-25",
                    false,
                    Array.Empty<string>(),
                    NoReminder.Instance),
                0,
                0));
            window.SetDeliveryReady(firstKey);
            window.Show();
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();

            var surface = (Border)window.Content;
            var root = VisualDescendants<Grid>(window).Single(grid =>
                AutomationProperties.GetAutomationId(grid) == "ReminderCenterContentRoot");
            var header = VisualDescendants<Border>(window).Single(border =>
                AutomationProperties.GetAutomationId(border) == "ReminderCenterDragHeader");
            var minimize = VisualDescendants<Button>(window).Single(button =>
                AutomationProperties.GetAutomationId(button) == "ReminderCenterMinimizeToTaskbar");
            var scroller = VisualDescendants<ScrollViewer>(window).Single(candidate =>
                AutomationProperties.GetName(candidate) == "提醒条目列表");
            var itemsHost = (StackPanel)scroller.Content;

            Must(
                root.Margin == new Thickness(14) &&
                scroller.Margin == new Thickness(0, 0, -12, 0),
                $"#375：提醒中心根网格边距应保持 14 DIP 且滚动视口右边距外扩 -12 DIP，实际 root={root.Margin}，scroller={scroller.Margin}。");

            double RightInSurface(FrameworkElement element) =>
                element.TranslatePoint(new Point(element.ActualWidth, 0), surface).X;
            double LeftInSurface(FrameworkElement element) =>
                element.TranslatePoint(new Point(0, 0), surface).X;

            // 1. 单条无溢出状态（460 DIP 与 400 DIP）：纵向滚动条不可见，条目宿主右外边距为 12 DIP，卡片右外缘对齐收起按钮右外缘（<= 0.5 DIP）。
            foreach (var width in new[] { 460d, 400d })
            {
                window.Width = width;
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                window.UpdateLayout();

                var innerRight = surface.ActualWidth - surface.BorderThickness.Right - surface.Padding.Right;
                var cards = VisualDescendants<Border>(scroller)
                    .Where(border => border.Tag is ActiveReminderOccurrenceKey && border.IsVisible)
                    .ToArray();
                Must(
                    scroller.ComputedVerticalScrollBarVisibility != Visibility.Visible &&
                    itemsHost.Margin == new Thickness(0, 0, 12, 0) &&
                    Math.Abs(RightInSurface(header) - (innerRight - 14)) <= 0.5 &&
                    Math.Abs(RightInSurface(scroller) - (innerRight - 2)) <= 0.5 &&
                    cards.Length == 1 &&
                    Math.Abs(RightInSurface(cards[0]) - RightInSurface(minimize)) <= 0.5,
                    $"#375：单条无溢出（宽 {width:0} DIP）右轴或边距不符：visibility={scroller.ComputedVerticalScrollBarVisibility}，" +
                    $"hostMargin={itemsHost.Margin}，cardRight={RightInSurface(cards[0]):0.##}，minRight={RightInSurface(minimize):0.##}，scrollerRight={RightInSurface(scroller):0.##}。");
            }

            // 2. 12 条（>= 10 条）纵向溢出状态（460 DIP 与 400 DIP）：纵向滚动条可见，条目宿主右外边距切换为 2 DIP，每张可见卡右外缘对齐收起按钮（<= 0.5 DIP）。
            for (var index = 1; index < 12; index++)
            {
                var key = new ActiveReminderOccurrenceKey($"right-axis-rule-{index:00}", baseUtc.AddMinutes(index));
                window.AddEntry(new ReminderCenterItem(
                    key,
                    index % 3 == 0
                        ? new CountdownReminderSource(new CountdownRecord(
                            $"right-axis-countdown-{index:00}",
                            $"季度里程碑第 {index + 1} 阶段截止",
                            baseUtc.AddDays(index + 1),
                            Array.Empty<string>()))
                        : new NoteReminderSource(new NoteRecord(
                            $"right-axis-note-{index:00}",
                            $"验证多条溢出右轴对齐第 {index + 1} 项",
                            "2031-12-25",
                            false,
                            Array.Empty<string>(),
                            NoReminder.Instance)),
                    index,
                    0));
                window.SetDeliveryReady(key);
            }

            foreach (var width in new[] { 460d, 400d })
            {
                window.Width = width;
                scroller.ScrollToTop();
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                window.UpdateLayout();

                scroller.ApplyTemplate();
                var scrollBar = scroller.Template?.FindName("PART_VerticalScrollBar", scroller) as ScrollBar;
                scrollBar?.ApplyTemplate();
                var hitRail = scrollBar?.Template?.FindName("SharedScrollBarHitRail", scrollBar) as FrameworkElement;
                var track = scrollBar?.Template?.FindName("PART_Track", scrollBar) as Track;
                var thumb = track?.Thumb;
                thumb?.ApplyTemplate();
                var thumbSurface = thumb?.Template?.FindName("ThumbSurface", thumb) as Border;
                var innerRight = surface.ActualWidth - surface.BorderThickness.Right - surface.Padding.Right;

                Must(
                    scroller.ScrollableHeight > 20 &&
                    scroller.ComputedVerticalScrollBarVisibility == Visibility.Visible &&
                    itemsHost.Margin == new Thickness(0, 0, 2, 0) &&
                    scrollBar is { IsVisible: true } &&
                    hitRail is not null &&
                    thumbSurface is not null &&
                    Math.Abs(hitRail.ActualWidth - 10) <= 0.2 &&
                    Math.Abs(RightInSurface(hitRail) - (innerRight - 2)) <= 0.5 &&
                    Math.Abs(LeftInSurface(hitRail) - (RightInSurface(minimize) + 2)) <= 0.5,
                    $"#375：12 条溢出（宽 {width:0} DIP）外置滚动槽或边距不符：visibility={scroller.ComputedVerticalScrollBarVisibility}，" +
                    $"hostMargin={itemsHost.Margin}，railLeft={(hitRail is null ? -1 : LeftInSurface(hitRail)):0.##}，minRight={RightInSurface(minimize):0.##}。");

                var visibleCards = VisualDescendants<Border>(scroller)
                    .Where(border => border.Tag is ActiveReminderOccurrenceKey && border.IsVisible)
                    .ToArray();
                Must(
                    visibleCards.Length >= 2 &&
                    visibleCards.All(card => Math.Abs(RightInSurface(card) - RightInSurface(minimize)) <= 0.5),
                    $"#375：12 条溢出（宽 {width:0} DIP）可见卡片右外缘未与收起按钮右外缘锁定在 0.5 DIP 内。");

                var thumbBoundsInSurface = thumbSurface!.TransformToAncestor(surface)
                    .TransformBounds(new Rect(new Point(0, 0), thumbSurface.RenderSize));
                var restingGap = thumbBoundsInSurface.Left - RightInSurface(visibleCards[0]);
                Must(
                    Math.Abs(restingGap - 8.0) <= 0.5 &&
                    thumbSurface.Background is SolidColorBrush { Color: var restingColor } &&
                    restingColor == Color.FromArgb(0xFF, 0xCF, 0xA0, 0x90),
                    $"#375：提醒中心静止态 4 DIP 滑块未保持约 8 DIP 清晰间隙或浅陶土色 #FFCFA090：gap={restingGap:0.##}，bg={thumbSurface.Background}。");
            }

            return true;
        }
        finally
        {
            window.ForceClose();
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        }
    }

    private static Button? FindEntryButton(DependencyObject row, string accessibleNamePrefix) =>
        VisualDescendants<Button>(row).SingleOrDefault(button =>
            AutomationProperties.GetName(button).StartsWith(accessibleNamePrefix, StringComparison.Ordinal));

    // #150：提醒中心不引入第三种字重——窗口内全部文字只用 Regular/SemiBold（无 Bold），
    // 且相对时间徽章的时钟是纯矢量图形而不是文本（#223）。
    public static bool ProbeReminderCenterTypographyWeightWhitelist()
    {
        var key = new ActiveReminderOccurrenceKey(
            "weight-whitelist-rule",
            new DateTimeOffset(2031, 4, 5, 1, 0, 0, TimeSpan.Zero));
        var window = new ReminderCenterWindow();
        PrepareOffscreenValidationWindow(window);
        window.AddEntry(new ReminderCenterItem(
            key,
            new NoteRecord(
                "weight-whitelist-note",
                "字重白名单探针便签",
                "2031-04-05",
                false,
                Array.Empty<string>(),
                NoReminder.Instance),
            0,
            0));
        try
        {
            window.Show();
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            window.UpdateLayout();
            var textBlocks = VisualDescendants<TextBlock>(window).ToArray();
            var badge = VisualDescendants<Border>(window).SingleOrDefault(border =>
                string.Equals(
                    AutomationProperties.GetAutomationId(border),
                    "ReminderEntryPendingBadge",
                    StringComparison.Ordinal));
            var badgePanel = badge?.Child as StackPanel;
            var badgeMark = badgePanel is { Children.Count: 2 } badgeIconText
                ? badgeIconText.Children[0] as FrameworkElement
                : null;
            return textBlocks.Length > 0 &&
                   textBlocks.All(static text => text.FontWeight != FontWeights.Bold) &&
                   VisualDescendants<Button>(window)
                       .All(static button => button.FontWeight != FontWeights.Bold) &&
                   badgeMark is not null &&
                   !VisualDescendants<TextBlock>(badgeMark).Any() &&
                   (badgeMark is System.Windows.Shapes.Path { Data: not null } ||
                    VisualDescendants<System.Windows.Shapes.Path>(badgeMark).Any(path => path.Data is not null) ||
                    VisualDescendants<System.Windows.Shapes.Ellipse>(badgeMark).Any());
        }
        finally
        {
            if (!window.Dispatcher.HasShutdownStarted)
            {
                window.Close();
            }
        }
    }

    private static bool ButtonHasIconAndText(Button button, string text) =>
        button.Content is StackPanel panel &&
        panel.Children.Count == 2 &&
        panel.Children[0] is FrameworkElement icon &&
        icon is not TextBlock &&
        panel.Children[1] is TextBlock label &&
        string.Equals(label.Text, text, StringComparison.Ordinal);

    private static bool ButtonHasIconTextAndChevron(Button button, string text) =>
        button.Content is StackPanel panel &&
        panel.Children.Count == 3 &&
        panel.Children[0] is FrameworkElement icon &&
        icon is not TextBlock &&
        panel.Children[1] is TextBlock label &&
        string.Equals(label.Text, text, StringComparison.Ordinal) &&
        panel.Children[2] is System.Windows.Shapes.Path chevron &&
        !chevron.IsHitTestVisible;

    public static bool ProbeFivePopupsUseInstantAnimation(MainWindow main)
    {
        var combo = (ComboBox)main.FindName("DisplayPrecision");
        combo.ApplyTemplate();
        var comboPopup = combo.Template.FindName("PART_Popup", combo) as Popup;
        var datePicker = (DatePicker)main.FindName("CountdownDate");
        datePicker.ApplyTemplate();
        var datePopup = datePicker.Template.FindName("PART_Popup", datePicker) as Popup;
        var filterPopup = (Popup)main.FindName("FilterPopup");
        var tagManagerPopup = (Popup)main.FindName("TagManagerPopup");
        var selector = (TagSelector)main.FindName("CountdownTags");
        var toolTipStyle = Application.Current.TryFindResource(typeof(ToolTip)) as Style;
        var toolTipMotionEnabled = toolTipStyle?.Setters
            .OfType<Setter>()
            .Any(setter =>
                setter.Property == PopupMotionBehavior.IsToolTipEnabledProperty &&
                setter.Value is true) == true;
        return comboPopup is { PopupAnimation: PopupAnimation.None } &&
               datePopup is { PopupAnimation: PopupAnimation.None } &&
               filterPopup is { PopupAnimation: PopupAnimation.None } &&
               tagManagerPopup is { PopupAnimation: PopupAnimation.None } &&
               selector.Popup.PopupAnimation == PopupAnimation.None &&
               PopupMotionBehavior.IsAttached(comboPopup) &&
               PopupMotionBehavior.IsAttached(datePopup) &&
               PopupMotionBehavior.IsAttached(filterPopup) &&
               PopupMotionBehavior.IsAttached(tagManagerPopup) &&
               PopupMotionBehavior.IsAttached(selector.Popup) &&
               toolTipMotionEnabled;
    }

    public static bool ProbeActionForegroundsUseMainActionText(MainWindow main)
    {
        var expected = Application.Current.FindResource("MainActionTextBrush");
        var primary = new Button
        {
            Style = Application.Current.FindResource("PrimaryButton") as Style
        };
        var probe = new CheckBox();
        var host = new Window
        {
            Width = 160,
            Height = 80,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20_000,
            Top = -20_000,
            Opacity = 0,
            Content = new StackPanel
            {
                Children = { primary, probe }
            }
        };
        try
        {
            host.Show();
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            probe.ApplyTemplate();
            var tick = probe.Template?.FindName("Tick", probe) as System.Windows.Shapes.Path;
            return BrushEqualsResource(primary.Foreground, expected) &&
                   tick is not null &&
                   BrushEqualsResource(tick.Stroke, expected) &&
                   CalendarSelectedForegroundUsesToken(main, expected);
        }
        finally
        {
            host.Close();
        }
    }

    public static bool ProbeDisabledSelectionControlsUseButtonOpacity(MainWindow main)
    {
        var projection = (FrameworkElement)main.FindName("MainContentProjection");
        var disabledCheck = new CheckBox { IsEnabled = false };
        var disabledCombo = new ComboBox { IsEnabled = false };
        var disabledNoteCheck = new CheckBox
        {
            IsEnabled = false,
            Style = projection?.TryFindResource("MainNoteCompletionCheck") as Style
        };
        var disabledTopmostCheck = new CheckBox
        {
            IsEnabled = false,
            Style = projection?.TryFindResource("MainTopmostCheck") as Style
        };
        var host = new Window
        {
            Width = 160,
            Height = 80,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20_000,
            Top = -20_000,
            Opacity = 0,
            Content = new StackPanel
            {
                Children =
                {
                    disabledCheck,
                    disabledCombo,
                    disabledNoteCheck,
                    disabledTopmostCheck
                }
            }
        };
        try
        {
            host.Show();
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            return disabledNoteCheck.Style is not null &&
                   disabledTopmostCheck.Style is not null &&
                   DisabledTemplateSurfaceMatchesButtons(disabledCheck) &&
                   DisabledTemplateSurfaceMatchesButtons(disabledCombo) &&
                   DisabledTemplateSurfaceMatchesButtons(disabledNoteCheck) &&
                   DisabledTemplateSurfaceMatchesButtons(disabledTopmostCheck);
        }
        finally
        {
            host.Close();
        }
    }

    private static bool CalendarSelectedForegroundUsesToken(MainWindow main, object expected)
    {
        var datePicker = (DatePicker)main.FindName("CountdownDate");
        datePicker.ApplyTemplate();
        var wasOpen = datePicker.IsDropDownOpen;
        var originalDate = datePicker.SelectedDate;
        try
        {
            datePicker.SelectedDate ??= DateTime.Today;
            if (datePicker.SelectedDate is DateTime selectedDate)
            {
                datePicker.DisplayDate = selectedDate;
            }

            datePicker.IsDropDownOpen = true;
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            var calendar = PickerTemplateParts.GetCalendar(datePicker);
            if (calendar is not null && datePicker.SelectedDate is DateTime visibleDate)
            {
                calendar.DisplayDate = visibleDate;
            }

            calendar?.ApplyTemplate();
            calendar?.UpdateLayout();
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            var selected = calendar is null
                ? Array.Empty<System.Windows.Controls.Primitives.CalendarDayButton>()
                : VisualDescendants<System.Windows.Controls.Primitives.CalendarDayButton>(calendar)
                    .Where(button => button.IsSelected)
                    .ToArray();
            return selected.Length >= 1 &&
                   selected.All(button => BrushEqualsResource(button.Foreground, expected));
        }
        finally
        {
            datePicker.SelectedDate = originalDate;
            datePicker.IsDropDownOpen = wasOpen;
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        }
    }

    private static bool BrushEqualsResource(Brush? actual, object? expected) =>
        ReferenceEquals(actual, expected) ||
        (actual is SolidColorBrush actualBrush &&
         expected is SolidColorBrush expectedBrush &&
         actualBrush.Color == expectedBrush.Color);

    private static bool DisabledTemplateSurfaceMatchesButtons(Control control)
    {
        control.ApplyTemplate();
        control.UpdateLayout();
        WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        return control.Template?.FindName("Surface", control) is FrameworkElement surface &&
               Math.Abs(surface.Opacity - 0.45) < 0.001;
    }

    public static bool ProbeFloatingTypographyWeightWhitelist(
        FloatingWindow floating,
        DesktopWorkspace workspace) =>
        WithFloatingDateStamps(
            floating,
            workspace,
            (stamps, _) => stamps.Length > 0 &&
                           VisualDescendants<TextBlock>(floating).All(IsWhitelistedFontWeight));

    public static bool ProbeFloatingDateStampTypography(
        FloatingWindow floating,
        DesktopWorkspace workspace) =>
        WithFloatingDateStamps(
            floating,
            workspace,
            (stamps, createdDatedAndUndated) =>
                stamps.Length > 0 &&
                stamps.All(StampTypographyMatches) &&
                (!createdDatedAndUndated ||
                 (stamps.Any(stamp => StampShowsUndatedFallback(stamp)) &&
                  stamps.Any(stamp => !StampShowsUndatedFallback(stamp)))));

    public static bool ProbeFloatingDateStampDensity(
        FloatingWindow floating,
        DesktopWorkspace workspace) =>
        WithFloatingDateStamps(
            floating,
            workspace,
            (stamps, _) => stamps.Length > 0 && stamps.All(StampDensityMatches));

    /// <summary>
    ///     #149：长便签滚到底时，末卡被视口裁切，日期印记「月 / 日 / 周X」三行必须整体留在
    ///     可见区域内（可见区域内居中 / 粘性），不得只剩「日 / 周」。
    /// </summary>
    public static bool ProbeFloatingDateStampStickyAtScrollBottom(
        FloatingWindow floating,
        DesktopWorkspace workspace)
    {
        var restore = ResolveFloatingRestoreWorkspace(floating);
        var createdIds = new List<string>();
        try
        {
            // 长正文保证末卡高度超过列表视口（11×12=132 字 ≤ 便签 140 字上限，约 10 行）。
            var longText = string.Concat(Enumerable.Repeat("长便签印记粘性探针正文，", 11));
            if (!TryAddProbeNote(workspace, longText, new DateTime(2031, 4, 5), createdIds) &&
                !TryUseExistingNote(workspace, createdIds))
            {
                return false;
            }

            floating.ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            floating.UpdateLayout();
            var scroller = (ScrollViewer)floating.FindName("FloatingBodyScroller");
            var rows = (Panel)floating.FindName("FloatingRows");
            // 目标卡 = 本探针创建的长便签卡（日期排序无关）；把它的底边对齐视口底部，
            // 使「长卡被视口裁切且印记仍在可见区域」场景与列表长度无关地稳定可达。
            scroller.ScrollToBottom();
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            floating.UpdateLayout();
            scroller.UpdateLayout();
            var probeNoteId = ResolveProbeNoteId(workspace, createdIds);
            var cards = rows.Children.OfType<Border>()
                .Where(card => Math.Abs(card.Width - 319) <= 0.5)
                .Where(card => VisualDescendants<CheckBox>(card).Any(checkBox =>
                    string.Equals(checkBox.Tag as string, probeNoteId, StringComparison.Ordinal)))
                .ToArray();
            var clippedCard = cards.FirstOrDefault();
            var stamp = clippedCard is null ? null : FloatingWindowValidationScenariosRunner.FindNoteCardDateStamp(clippedCard);
            var label = stamp?.Child as TextBlock;
            if (clippedCard is null || stamp is null || label is null)
            {
                return false;
            }

            var cardBounds = clippedCard.TransformToVisual(scroller).TransformBounds(
                new Rect(new Point(0, 0), clippedCard.RenderSize));
            var alignDelta = scroller.ViewportHeight - cardBounds.Bottom;
            if (Math.Abs(alignDelta) > 0.5)
            {
                scroller.ScrollToVerticalOffset(scroller.VerticalOffset - alignDelta);
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                floating.UpdateLayout();
                scroller.UpdateLayout();
                cardBounds = clippedCard.TransformToVisual(scroller).TransformBounds(
                    new Rect(new Point(0, 0), clippedCard.RenderSize));
            }

            var cardIsClippedByViewport =
                cardBounds.Top < -0.5 || cardBounds.Bottom > scroller.ViewportHeight + 0.5;
            var stampBounds = stamp.TransformToVisual(scroller).TransformBounds(
                new Rect(new Point(0, 0), stamp.RenderSize));
            var labelBounds = label.TransformToVisual(scroller).TransformBounds(
                new Rect(new Point(0, 0), label.RenderSize));
            var stickyEngagedWhenTopClipped =
                cardBounds.Top >= -(clippedCard.BorderThickness.Top + stamp.Margin.Top + 0.5) ||
                stamp.RenderTransform is TranslateTransform { Y: > 0.5 };
            var stampStaysVisible =
                stampBounds.Top >= -0.5 &&
                stampBounds.Bottom <= scroller.ViewportHeight + 0.5 &&
                labelBounds.Top >= -0.5 &&
                labelBounds.Bottom <= scroller.ViewportHeight + 0.5;
            return cardIsClippedByViewport && stickyEngagedWhenTopClipped && stampStaysVisible;
        }
        finally
        {
            foreach (var id in createdIds)
            {
                workspace.Apply(new DeleteNoteChange(id));
            }

            floating.ShowWorkspace(restore);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        }
    }

    /// <summary>
    ///     #149：便签列表视口底部存在稳定内边距——滚动内容以 ≥12 DIP 的尾随内边距收尾，
    ///     滚到底时末卡与底部状态行之间保留稳定空隙，不视觉顶住底部命令区。
    /// </summary>
    public static bool ProbeFloatingNotesListBottomPadding(
        FloatingWindow floating,
        DesktopWorkspace workspace)
    {
        var restore = ResolveFloatingRestoreWorkspace(floating);
        var createdIds = new List<string>();
        try
        {
            if (!TryAddProbeNote(workspace, "底部内边距探针", new DateTime(2031, 4, 5), createdIds) &&
                !TryUseExistingNote(workspace, createdIds))
            {
                return false;
            }

            floating.ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            floating.UpdateLayout();
            var scroller = (ScrollViewer)floating.FindName("FloatingBodyScroller");
            var rows = (Panel)floating.FindName("FloatingRows");
            var cards = rows.Children.OfType<Border>()
                .Where(card => Math.Abs(card.Width - 319) <= 0.5)
                .ToArray();
            // 尾随内边距与生产实现同型：普通 FrameworkElement（非 Border，不干扰基线计卡）。
            var trailingPadding = rows.Children.OfType<FrameworkElement>().LastOrDefault();
            var trailingPaddingMatches =
                cards.Length > 0 &&
                trailingPadding is FrameworkElement pad &&
                pad.Height is double paddingHeight &&
                paddingHeight >= 12 &&
                !pad.IsHitTestVisible &&
                !pad.Focusable;
            scroller.ScrollToBottom();
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            floating.UpdateLayout();
            var lastCard = cards
                .OrderBy(card => card.TransformToVisual(scroller).Transform(new Point(0, 0)).Y)
                .LastOrDefault();
            if (!trailingPaddingMatches || lastCard is null)
            {
                return false;
            }

            var lastCardBottom = lastCard.TransformToVisual(scroller)
                .Transform(new Point(0, lastCard.ActualHeight)).Y;
            var income = WindowScenarioAccess.ActiveBottomStatus(floating);
            var incomeTop = income.TransformToVisual(scroller).Transform(new Point(0, 0)).Y;
            var stableGapAboveCommandArea = incomeTop - lastCardBottom >= 20;
            return trailingPaddingMatches && stableGapAboveCommandArea;
        }
        finally
        {
            foreach (var id in createdIds)
            {
                workspace.Apply(new DeleteNoteChange(id));
            }

            floating.ShowWorkspace(restore);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        }
    }

    private static WorkspaceKind ResolveFloatingRestoreWorkspace(FloatingWindow floating) =>
        floating.FloatingCountdownsButton.IsChecked == true
            ? WorkspaceKind.Countdowns
            : WorkspaceKind.Notes;

    private static bool WithFloatingDateStamps(
        FloatingWindow floating,
        DesktopWorkspace workspace,
        Func<Border[], bool, bool> evaluate)
    {
        var restore = floating.FloatingCountdownsButton.IsChecked == true
            ? WorkspaceKind.Countdowns
            : WorkspaceKind.Notes;
        var createdIds = new List<string>();
        try
        {
            var addedDated = TryAddProbeNote(
                workspace,
                "印记排版探针",
                new DateTime(2031, 4, 5),
                createdIds);
            if (!addedDated && workspace.Snapshot.Settings.Notes.Count == 0)
            {
                return false;
            }

            var addedUndated = TryAddProbeNote(workspace, "无日期印记探针", date: null, createdIds) ||
                TryAddUndatedProbeNote(workspace, createdIds);
            if (!addedUndated && workspace.Snapshot.Settings.Notes.Count == 0)
            {
                return false;
            }

            floating.ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            floating.UpdateLayout();
            var stamps = FindFloatingDateStamps(floating);
            if (stamps.Length == 0)
            {
                stamps = VisualDescendants<Border>(floating)
                    .Where(border =>
                        FloatingWindow.IsNoteCardDateStamp(border) &&
                        !border.IsHitTestVisible &&
                        !border.Focusable &&
                        border.Child is TextBlock)
                    .ToArray();
            }

            return evaluate(stamps, addedDated && addedUndated);
        }
        finally
        {
            foreach (var id in createdIds)
            {
                workspace.Apply(new DeleteNoteChange(id));
            }

            floating.ShowWorkspace(restore);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        }
    }

    private static bool TryAddProbeNote(
        DesktopWorkspace workspace,
        string text,
        DateTime? date,
        List<string> createdIds)
    {
        var result = workspace.Apply(
            new SaveNoteChange(
                null,
                text,
                date,
                false,
                Array.Empty<string>(),
                NoReminder.Instance));
        if (!result.Succeeded)
        {
            return false;
        }

        var note = workspace.Snapshot.Settings.Notes.Single(candidate =>
            string.Equals(candidate.Text, text, StringComparison.Ordinal));
        createdIds.Add(note.Id);
        return true;
    }

    private static bool TryUseExistingNote(DesktopWorkspace workspace, List<string> createdIds)
    {
        _ = createdIds;
        return workspace.Snapshot.Settings.Notes.Count > 0;
    }

    private static string? ResolveProbeNoteId(DesktopWorkspace workspace, List<string> createdIds)
    {
        if (createdIds.Count > 0)
        {
            return createdIds[0];
        }

        return (workspace.Snapshot.Settings.Notes.FirstOrDefault(candidate => !candidate.IsCompleted)
            ?? workspace.Snapshot.Settings.Notes.FirstOrDefault())?.Id;
    }

    private static bool TryAddUndatedProbeNote(DesktopWorkspace workspace, List<string> createdIds)
    {
        if (!TryAddProbeNote(
                workspace,
                "无日期印记探针",
                new DateTime(2031, 4, 6),
                createdIds))
        {
            return false;
        }

        var id = createdIds[^1];
        var cleared = workspace.Apply(
            new SaveNoteChange(
                id,
                "无日期印记探针",
                date: null,
                false,
                Array.Empty<string>(),
                NoReminder.Instance));
        return cleared.Succeeded &&
               workspace.Snapshot.Settings.Notes.Single(note =>
                   string.Equals(note.Id, id, StringComparison.Ordinal)).Date is null;
    }

    private static Border[] FindFloatingDateStamps(FloatingWindow floating)
    {
        var rows = floating.FindName("FloatingRows") as StackPanel;
        if (rows is null)
        {
            return Array.Empty<Border>();
        }

        return rows.Children.OfType<Border>()
            .SelectMany(VisualDescendants<Border>)
            .Where(FloatingWindow.IsNoteCardDateStamp)
            .ToArray();
    }

    private static bool StampShowsUndatedFallback(Border stamp) =>
        stamp.Child is TextBlock label &&
        string.Equals(label.Text, "无日期", StringComparison.Ordinal);

    private static bool StampTypographyMatches(Border stamp)
    {
        if (stamp.Child is not TextBlock label ||
            stamp.Parent is not Grid layout ||
            layout.Background is not DrawingBrush ruleBrush)
        {
            return false;
        }

        var expectedUiFont = (Application.Current.FindResource("UiFontFamily") as FontFamily)?.Source ?? string.Empty;
        var fontFamily = label.FontFamily?.Source ?? string.Empty;
        return label.FontWeight == FontWeights.Regular &&
               Math.Abs(label.FontSize - 13) <= 0.01 &&
               string.Equals(fontFamily, expectedUiFont, StringComparison.Ordinal) &&
               fontFamily.Contains("Microsoft YaHei UI", StringComparison.Ordinal) &&
               fontFamily.Contains("Microsoft YaHei", StringComparison.Ordinal) &&
               Typography.GetNumeralAlignment(label) == FontNumeralAlignment.Tabular &&
               label.TextTrimming == TextTrimming.CharacterEllipsis &&
               Math.Abs(ruleBrush.Viewport.Height - 18) <= 0.1 &&
               !stamp.IsHitTestVisible &&
               !stamp.Focusable &&
               Math.Abs(stamp.ActualHeight - 18) <= 0.5 &&
               Math.Abs(stamp.ActualWidth - 237) <= 1.0;
    }

    private static bool StampDensityMatches(Border stamp)
    {
        if (stamp.Child is not TextBlock ||
            stamp.Parent is not Grid layout)
        {
            return false;
        }

        var body = layout.Children.OfType<StackPanel>()
            .SingleOrDefault(element => Grid.GetColumn(element) == 1);
        if (body is null)
        {
            return false;
        }

        var padding = stamp.Padding;
        var stampBottomAtRest = VisualTreeHelper.GetOffset(stamp).Y + stamp.ActualHeight;
        var bodyTop = VisualTreeHelper.GetOffset(body).Y;
        var gap = bodyTop - stampBottomAtRest;
        var expectedRadius = (CornerRadius)Application.Current.FindResource("RadiusChip");
        return Math.Abs(stamp.ActualHeight - 18) <= 0.5 &&
               Math.Abs(padding.Left - 7) <= 0.1 &&
               Math.Abs(padding.Right - 7) <= 0.1 &&
               Math.Abs(padding.Top) <= 0.1 &&
               Math.Abs(padding.Bottom) <= 0.1 &&
               stamp.BorderThickness == new Thickness(1) &&
               stamp.CornerRadius == expectedRadius &&
               gap is >= 3.0 and <= 5.0;
    }

    private static bool IsWhitelistedFontWeight(TextBlock label) =>
        label.FontWeight == FontWeights.Regular ||
        label.FontWeight == FontWeights.SemiBold;

    public static bool ProbeNoteCancelFitsEditorPanel(MainWindow main)
    {
        var originalWorkspace = main.CurrentWorkspace;
        var cancel = (Button)main.FindName("CancelNoteEdit");
        var save = (Button)main.FindName("SaveNoteButton");
        var panel = (Border)main.FindName("NoteEditorPanel");
        var surface = (Canvas)main.FindName("MainLayoutSurface");
        var originalVisibility = cancel.Visibility;
        try
        {
            main.ShowWorkspace(WorkspaceKind.Notes);
            cancel.Visibility = Visibility.Visible;
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            main.UpdateLayout();
            var panelBounds = BoundsOn(panel, surface);
            var cancelBounds = BoundsOn(cancel, surface);
            var saveBounds = BoundsOn(save, surface);
            return cancel.IsVisible &&
                   cancelBounds.Right <= panelBounds.Right + 0.5 &&
                   cancelBounds.Left >= saveBounds.Right - 0.5 &&
                   Math.Abs(cancelBounds.Top - saveBounds.Top) <= 0.5 &&
                   Math.Abs(cancel.Height - save.Height) <= 0.5;
        }
        finally
        {
            cancel.Visibility = originalVisibility;
            main.ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        }
    }

    public static bool ProbePopupRightAxes(MainWindow main, ApplicationTheme theme)
    {
        var canvas = (Canvas)main.FindName("MainLayoutSurface");
        var commandBar = (FrameworkElement)main.FindName("MainCommandBarZone");
        var filter = (Popup)main.FindName("FilterPopup");
        var tagManager = (Popup)main.FindName("TagManagerPopup");
        var selector = (TagSelector)main.FindName("NoteTags");
        var originalWorkspace = main.CurrentWorkspace;
        try
        {
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                main.ShowWorkspace(WorkspaceKind.Notes);
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                main.UpdateLayout();
                // #362：筛选/标签管理跟当前工作区 829 DIP 可视右轴；共享标签选择仍保持整画布 8 DIP 内缩。
                return PopupRightEdgeMatches(filter, (Button)main.FindName("FilterButton"), canvas, commandBar, requireExact: true) &&
                       PopupRightEdgeMatches(tagManager, (Button)main.FindName("TagManagerButton"), canvas, commandBar, requireExact: true) &&
                       PopupRightEdgeMatches(selector.Popup, selector.PopupTrigger, canvas, rightAxisTarget: null, requireExact: true);
            }
        }
        finally
        {
            WindowValidationInput.ClosePopupForCleanup(filter);
            WindowValidationInput.ClosePopupForCleanup(tagManager);
            WindowValidationInput.ClosePopupForCleanup(selector.Popup);
            main.ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            theme.Apply();
        }
    }

    public static bool ProbeFilterPopupScrollsLongTagList(
        MainWindow main,
        DesktopWorkspace workspace)
    {
        _ = workspace;
        var filter = (Popup)main.FindName("FilterPopup");
        var options = (WrapPanel)main.FindName("FilterTagOptions");
        var originalChildren = options.Children.Cast<UIElement>().ToArray();
        var originalWorkspace = main.CurrentWorkspace;
        try
        {
            main.ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            main.UpdateLayout();
            for (var index = 0; index < 56; index++)
            {
                options.Children.Add(new ToggleButton
                {
                    Content = new string('测', 28) + index.ToString("00", CultureInfo.InvariantCulture),
                    Margin = new Thickness(0, 0, 6, 6),
                    Style = (Style)main.FindResource("TagToggleButton")
                });
            }

            filter.IsOpen = true;
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            if (filter.Child is not Border border)
            {
                return false;
            }

            border.UpdateLayout();
            var viewer = VisualDescendants<ScrollViewer>(border).FirstOrDefault();
            return Math.Abs(border.MaxHeight - 520) <= 0.1 &&
                   border.ActualHeight <= 520.5 &&
                   viewer is { MaxHeight: 480 } &&
                   viewer.ScrollableHeight > 0;
        }
        finally
        {
            WindowValidationInput.ClosePopupForCleanup(filter);
            options.Children.Clear();
            foreach (var child in originalChildren)
            {
                options.Children.Add(child);
            }

            main.ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        }
    }

    public static bool ProbeMainCheckboxHitCoversSlot(
        MainWindow main,
        DesktopWorkspace workspace)
    {
        var originalWorkspace = main.CurrentWorkspace;
        var createdIds = new List<string>();
        try
        {
            if (!TryAddProbeNote(workspace, "复选命中探针便签", new DateTime(2031, 4, 5), createdIds) &&
                !TryUseExistingNote(workspace, createdIds))
            {
                return false;
            }

            main.ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            main.UpdateLayout();
            var noteId = ResolveProbeNoteId(workspace, createdIds);
            if (string.IsNullOrWhiteSpace(noteId))
            {
                return false;
            }

            var check = VisualDescendants<CheckBox>(main).SingleOrDefault(candidate =>
                string.Equals(candidate.Tag as string, noteId, StringComparison.OrdinalIgnoreCase));
            if (check is null)
            {
                return false;
            }

            check.UpdateLayout();
            var topLeft = check.InputHitTest(new Point(1, 1));
            var bottomRight = check.InputHitTest(new Point(
                Math.Max(1, check.ActualWidth - 1),
                Math.Max(1, check.ActualHeight - 1)));
            // #152/#208：真实 DIP 槽位 28（管理窗等比收缩后），仍高于桌面紧凑下限 24。
            return Math.Abs(check.ActualWidth - 28) <= 1 &&
                   Math.Abs(check.ActualHeight - 28) <= 1 &&
                   check.Tag as string == noteId &&
                   IsSelfOrVisualDescendant(check, topLeft as DependencyObject) &&
                   IsSelfOrVisualDescendant(check, bottomRight as DependencyObject);
        }
        finally
        {
            foreach (var id in createdIds)
            {
                workspace.Apply(new DeleteNoteChange(id));
            }

            main.ShowWorkspace(originalWorkspace);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        }
    }

    public static bool ProbeFloatingSearchSlotRightIs396(FloatingWindow floating)
    {
        var restore = floating.FloatingCountdownsButton.IsChecked == true
            ? WorkspaceKind.Countdowns
            : WorkspaceKind.Notes;
        var search = (Button)floating.FindName("FloatingSearchNotes");
        var slot = (FrameworkElement)floating.FindName("FloatingNoteSearchSlot");
        try
        {
            floating.ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            if (slot.Visibility != Visibility.Visible)
            {
                search.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            }

            floating.UpdateLayout();
            slot.UpdateLayout();
            var right = slot.TranslatePoint(new Point(slot.ActualWidth, 0), floating).X;
            return Math.Abs(right - 396) <= 1.5;
        }
        finally
        {
            if (slot.Visibility == Visibility.Visible)
            {
                var inputRow = (FrameworkElement)floating.FindName("FloatingNoteSearchInputRow");
                if (inputRow.Visibility == Visibility.Visible)
                {
                    search.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
                }
            }

            floating.ShowWorkspace(restore);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        }
    }

    public static bool ProbeFloatingSearchHintMatchesInputHeight(FloatingWindow floating)
    {
        var restore = floating.FloatingCountdownsButton.IsChecked == true
            ? WorkspaceKind.Countdowns
            : WorkspaceKind.Notes;
        var search = (Button)floating.FindName("FloatingSearchNotes");
        var input = (TextBox)floating.FindName("FloatingNoteSearch");
        var inputRow = (FrameworkElement)floating.FindName("FloatingNoteSearchInputRow");
        var hint = (FrameworkElement)floating.FindName("FloatingNoteSearchHint");
        var slot = (FrameworkElement)floating.FindName("FloatingNoteSearchSlot");
        var scroller = (ScrollViewer)floating.FindName("FloatingBodyScroller");
        var originalText = input.Text;
        try
        {
            floating.ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            if (inputRow.Visibility != Visibility.Visible)
            {
                search.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            }

            WindowValidationInput.WaitUntil(
                floating.Dispatcher,
                () => !slot.HasAnimatedProperties,
                1000);
            floating.UpdateLayout();
            var inputHeight = inputRow.ActualHeight;
            var expandedScrollerHeight = scroller.ActualHeight;
            input.Text = "布局等高探针";
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            search.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            WindowValidationInput.WaitUntil(
                floating.Dispatcher,
                () => hint.Visibility == Visibility.Visible && !slot.HasAnimatedProperties,
                1000);
            floating.UpdateLayout();
            return hint.Visibility == Visibility.Visible &&
                   Math.Abs(hint.ActualHeight - inputHeight) <= 1 &&
                   Math.Abs(scroller.ActualHeight - expandedScrollerHeight) <= 1;
        }
        finally
        {
            input.Text = originalText;
            if (hint.Visibility == Visibility.Visible)
            {
                search.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            }

            if (inputRow.Visibility == Visibility.Visible)
            {
                search.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            }

            floating.ShowWorkspace(restore);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        }
    }

    public static bool ProbeFloatingQuickAddAlignsWithNoteCards(
        FloatingWindow floating,
        DesktopWorkspace workspace)
    {
        var restore = floating.FloatingCountdownsButton.IsChecked == true
            ? WorkspaceKind.Countdowns
            : WorkspaceKind.Notes;
        var createdIds = new List<string>();
        try
        {
            if (!TryAddProbeNote(workspace, "快速新增对齐探针", new DateTime(2031, 4, 5), createdIds) &&
                !TryUseExistingNote(workspace, createdIds))
            {
                return false;
            }

            floating.ShowWorkspace(WorkspaceKind.Notes);
            floating.SetQuickAddExpanded(true);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            floating.UpdateLayout();
            var entry = (FrameworkElement)floating.FindName("FloatingNoteEntry");
            var rows = (Panel)floating.FindName("FloatingRows");
            var card = rows.Children.OfType<FrameworkElement>().FirstOrDefault();
            if (card is null || !entry.IsVisible)
            {
                return false;
            }

            var cardRight = card.TranslatePoint(new Point(card.ActualWidth, 0), floating).X;
            var entryRight = entry.TranslatePoint(new Point(entry.ActualWidth, 0), floating).X;
            return Math.Abs(cardRight - entryRight) <= 1.5 &&
                   Math.Abs(card.ActualWidth - 319) <= 0.5;
        }
        finally
        {
            foreach (var id in createdIds)
            {
                workspace.Apply(new DeleteNoteChange(id));
            }

            floating.ShowWorkspace(restore);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        }
    }

    public static bool ProbeFloatingCheckboxHitCoversSlot(
        FloatingWindow floating,
        DesktopWorkspace workspace)
    {
        var restore = floating.FloatingCountdownsButton.IsChecked == true
            ? WorkspaceKind.Countdowns
            : WorkspaceKind.Notes;
        var createdIds = new List<string>();
        try
        {
            if (!TryAddProbeNote(workspace, "悬浮复选命中探针", new DateTime(2031, 4, 5), createdIds) &&
                !TryUseExistingNote(workspace, createdIds))
            {
                return false;
            }

            floating.ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            floating.UpdateLayout();
            var noteId = ResolveProbeNoteId(workspace, createdIds);
            if (string.IsNullOrWhiteSpace(noteId))
            {
                return false;
            }

            var check = VisualDescendants<CheckBox>(floating).SingleOrDefault(candidate =>
                string.Equals(candidate.Tag as string, noteId, StringComparison.OrdinalIgnoreCase));
            if (check is null || VisualTreeHelper.GetParent(check) is not Grid layout)
            {
                return false;
            }

            layout.UpdateLayout();
            var slotWidth = layout.ColumnDefinitions[0].ActualWidth;
            var topLeft = layout.InputHitTest(new Point(2, 12));
            var slotEdge = layout.InputHitTest(new Point(Math.Max(2, slotWidth - 2), 12));
            var stampHit = layout.InputHitTest(new Point(layout.ActualWidth - 8, 12));
            var dateStripHit = layout.InputHitTest(new Point(slotWidth + 24, 18));
            return slotWidth >= 33.5 &&
                   check.ActualWidth >= 32 &&
                   check.Tag as string == noteId &&
                   IsSelfOrVisualDescendant(check, topLeft as DependencyObject) &&
                   IsSelfOrVisualDescendant(check, slotEdge as DependencyObject) &&
                   !IsSelfOrVisualDescendant(check, stampHit as DependencyObject) &&
                   !IsSelfOrVisualDescendant(check, dateStripHit as DependencyObject);
        }
        finally
        {
            foreach (var id in createdIds)
            {
                workspace.Apply(new DeleteNoteChange(id));
            }

            floating.ShowWorkspace(restore);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        }
    }

    private static bool PopupRightEdgeMatches(
        Popup popup,
        ButtonBase trigger,
        Canvas canvas,
        FrameworkElement? rightAxisTarget,
        bool requireExact)
    {
        var wasOpen = popup.IsOpen;
        try
        {
            if (!wasOpen)
            {
                Window.GetWindow(trigger)?.Activate();
                trigger.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            var surface = OverlaySurfaceMaterial.ResolveVisibleSurface(popup);
            var settled = WindowValidationInput.WaitUntil(
                Dispatcher.CurrentDispatcher,
                () => PopupMotionBehavior.DescribeTransitionForValidation(popup)
                    .Contains("kind=None", StringComparison.Ordinal),
                1000);
            surface.UpdateLayout();
            canvas.UpdateLayout();
            rightAxisTarget?.UpdateLayout();
            if (!settled)
            {
                return false;
            }
            // 完成回调可能早于原生 Popup 最后一帧同步；测量的是一个实际渲染后的静止表面。
            _ = WindowValidationInput.PumpRenderedFrames(Dispatcher.CurrentDispatcher, 300, () => true);

            // 直接读可视 Surface 的真实屏幕右缘；透明外槽不参与，1.5 像素仅容纳原生 HWND 取整。
            var desiredRight = rightAxisTarget is null
                ? canvas.PointToScreen(new Point(canvas.ActualWidth - 8, 0)).X
                : rightAxisTarget.PointToScreen(new Point(rightAxisTarget.ActualWidth, 0)).X;
            var canvasRight = canvas.PointToScreen(new Point(canvas.ActualWidth, 0)).X;
            var surfaceRight = surface.PointToScreen(new Point(surface.ActualWidth, 0)).X;
            var delta = surfaceRight - desiredRight;
            var passed = surfaceRight <= canvasRight + 1.5 &&
                         (requireExact ? Math.Abs(delta) <= 1.5 : delta <= 1.5);
            if (!passed)
            {
                var target = (FrameworkElement)popup.PlacementTarget;
                var targetLeft = target.PointToScreen(new Point()).X;
                var dip = VisualTreeHelper.GetDpi(surface).PixelsPerDip;
                var expectedOffset = ((desiredRight - targetLeft) / dip) - surface.ActualWidth;
                var computedRight = targetLeft + ((popup.HorizontalOffset + surface.ActualWidth) * dip);
                Console.Error.WriteLine(
                    $"POPUP_RIGHT_AXIS_PROBE: popup={popup.Name}; actual={surfaceRight:0.###}; expected={desiredRight:0.###}; " +
                    $"canvasRight={canvasRight:0.###}; delta={delta:0.###}; offset={popup.HorizontalOffset:0.###}; " +
                    $"expectedOffset={expectedOffset:0.###}; computedRight={computedRight:0.###}; targetLeft={targetLeft:0.###}; " +
                    $"surfaceWidth={surface.ActualWidth:0.###}; dip={dip:0.###}; transition={PopupMotionBehavior.DescribeTransitionForValidation(popup)}");
            }
            return passed;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        finally
        {
            popup.IsOpen = wasOpen;
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        }
    }

    private static bool IsSelfOrVisualDescendant(DependencyObject root, DependencyObject? node)
    {
        while (node is not null)
        {
            if (ReferenceEquals(node, root))
            {
                return true;
            }

            node = VisualTreeHelper.GetParent(node);
        }

        return false;
    }

    private static Rect BoundsOn(FrameworkElement element, Visual ancestor)
    {
        element.UpdateLayout();
        return element.TransformToVisual(ancestor).TransformBounds(
            new Rect(0, 0, element.ActualWidth, element.ActualHeight));
    }

    // #250/#324/#359：区块表面、条目卡、输入与按钮、芯片的圆角归并到 DESIGN.md §13.3 的既有 token。期望值抄自 §13.3 的表：
    // 区块表面与弹层 RadiusOverlay 12，其他条目卡 RadiusCard 8，#359 两类悬浮矢量卡独立为 12 DIP，按钮、输入与分段 RadiusControl 9，
    // #364 标签芯片消费 RadiusPill 19 形成全圆角，复选框继续 RadiusChip 5；提醒中心与规则编辑器外壳（#324）改为不透明无边框窗口并交由 DWM 绘制系统圆角，
    // 内容根 Border 保持直角 0 以免回退直角窗时露出死角。在管理窗口、悬浮窗、提醒中心与规则编辑器的真实视觉树上逐个取样，
    // 每类都要取到样本；胶囊、数字色块、指示条、强调轨、徽章与装饰按各自章节派生，不在取样范围。违反项汇总后一次报出。
    public static bool RunSharedSurfaceRadiusBehavior()
    {
        var expected = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["Section"] = 12,
            ["Card"] = 8,
            ["FloatingVectorCard"] = 12,
            ["WindowShell"] = 0,
            ["Control"] = 9,
            ["Chip"] = 5
        };
        var path = Path.Combine(Path.GetTempPath(), $"MinminCountdown-surface-radius-{Guid.NewGuid():N}.json");
        var workspace = DesktopWorkspace.Load(
            path,
            new SettingsStore(clock: new AdvancingValidationClock(CountdownRowFixtureUtc)));
        using var calendar = new HolidayCalendar(AppContext.BaseDirectory);
        var tag = MustApply(workspace, new CreateTagChange("工作", "#F4B6A6")).CreatedTag?.Id ??
            throw new InvalidOperationException("#250：未取得夹具标签。");
        var nowUtc = workspace.Snapshot.UtcNow;
        MustApply(workspace, new SaveCountdownChange(null, "季度复盘", nowUtc.AddDays(2), [tag], Array.Empty<ReminderRule>()));
        MustApply(workspace, new SaveCountdownChange(null, "年度旅行", nowUtc.AddDays(40), [tag], Array.Empty<ReminderRule>()));
        MustApply(workspace, new SaveNoteChange(null, "整理周报", workspace.Snapshot.BeijingNow.Date, false,
            [tag], Array.Empty<ReminderRule>()));
        using var workArea = MonitorWorkAreaResolver.OverrideForValidation(
            new MonitorWorkArea(new Rect(0, 0, 2560, 2000), 1, 1));
        var main = new MainWindow(workspace, calendar, new DiagnosticLogger(path + ".log"), AppContext.BaseDirectory);
        FloatingWindow? floating = null;
        ReminderCenterWindow? center = null;
        ReminderRulesEditorWindow? editor = null;
        try
        {
            PrepareOffscreenValidationWindow(main);
            main.Show();
            WindowValidationInput.Pump(main.Dispatcher);
            var samples = new List<SurfaceRadiusSample>();
            main.ShowWorkspace(WorkspaceKind.Countdowns);
            WindowValidationInput.Pump(main.Dispatcher);
            samples.AddRange(new MainWindowValidationScenariosRunner(main, workspace).SharedSurfaceRadiiForValidation().Where(sample => sample.Element.StartsWith("CountdownRows", StringComparison.Ordinal)));
            main.ShowWorkspace(WorkspaceKind.Notes);
            WindowValidationInput.Pump(main.Dispatcher);
            samples.AddRange(new MainWindowValidationScenariosRunner(main, workspace).SharedSurfaceRadiiForValidation().Where(sample => !sample.Element.StartsWith("CountdownRows", StringComparison.Ordinal)));

            floating = new FloatingWindow(workspace, calendar, main, AppContext.BaseDirectory);
            PrepareOffscreenValidationWindow(floating);
            floating.Show();
            WindowValidationInput.Pump(floating.Dispatcher);
            samples.AddRange(new FloatingWindowValidationScenariosRunner(floating).SharedSurfaceRadiiForValidation());

            var dueUtc = new DateTimeOffset(2031, 4, 5, 1, 0, 0, TimeSpan.Zero);
            center = new ReminderCenterWindow();
            PrepareOffscreenValidationWindow(center);
            center.AddEntry(new ReminderCenterItem(
                new ActiveReminderOccurrenceKey("surface-radius-note-rule", dueUtc),
                new NoteRecord("surface-radius-note", "共享表面圆角探针便签", "2031-04-05", false,
                    Array.Empty<string>(), NoReminder.Instance),
                0,
                0));
            center.AddEntry(new ReminderCenterItem(
                new ActiveReminderOccurrenceKey("surface-radius-countdown-rule", dueUtc.AddMinutes(5)),
                new CountdownReminderSource(new CountdownRecord(
                    "surface-radius-countdown",
                    "共享表面圆角探针倒计时",
                    new DateTimeOffset(2031, 5, 1, 0, 0, 0, TimeSpan.Zero),
                    Array.Empty<string>())),
                1,
                0));
            center.Show();
            WindowValidationInput.Pump(center.Dispatcher);
            samples.Add(new SurfaceRadiusSample("WindowShell", "ReminderCenter.Shell", (center.Content as Border)?.CornerRadius));
            samples.AddRange(VisualDescendants<Border>(center)
                .Where(border => border.Tag is ActiveReminderOccurrenceKey)
                .Select(border => new SurfaceRadiusSample("Section", "ReminderCenter.Entry", border.CornerRadius)));
            samples.AddRange(VisualDescendants<Border>(center)
                .Where(border => string.Equals(
                    AutomationProperties.GetAutomationId(border),
                    "ReminderEntrySourceIcon",
                    StringComparison.Ordinal))
                .Select(border => new SurfaceRadiusSample("Card", "ReminderCenter.EntrySourceIcon", border.CornerRadius)));

            editor = new ReminderRulesEditorWindow(
                [
                    new CalendarReminderRule(
                        "surface-radius-weekly",
                        CalendarFrequency.Weekly,
                        1,
                        new DateOnly(2031, 4, 5),
                        new TimeOnly(9, 0),
                        new WeeklyCalendarSelector([DayOfWeek.Monday, DayOfWeek.Thursday]))
                ],
                new AdvancingValidationClock(dueUtc));
            PrepareOffscreenValidationWindow(editor);
            editor.Show();
            WindowValidationInput.Pump(editor.Dispatcher);
            var noteBrush = editor.FindResource("NoteBrush");
            samples.Add(new SurfaceRadiusSample("WindowShell", "RulesEditor.Shell", (editor.Content as Border)?.CornerRadius));
            samples.AddRange(VisualDescendants<Border>(editor)
                .Where(border => ReferenceEquals(border.Background, noteBrush) && border.Child is Grid)
                .Select(border => new SurfaceRadiusSample("Section", "RulesEditor.RuleRow", border.CornerRadius)));
            samples.AddRange(VisualDescendants<Border>(editor)
                .Where(border => string.Equals(
                    AutomationProperties.GetAutomationId(border),
                    "ReminderRuleFormCard",
                    StringComparison.Ordinal))
                .Select(border => new SurfaceRadiusSample("Section", "RulesEditor.FormCard", border.CornerRadius)));

            var violations = samples
                .Where(sample => sample.Radius is not { } radius ||
                    new[] { radius.TopLeft, radius.TopRight, radius.BottomRight, radius.BottomLeft }
                        .Any(corner => Math.Abs(corner - (sample.Element == "TagChip" ? 19 : expected[sample.Role])) > 0.01))
                .GroupBy(sample => $"{sample.Element}={(sample.Radius is { } radius ? radius.ToString() : "缺失")}")
                .Select(group => $"{group.Key}（{group.First().Role} 应为 {(group.First().Element == "TagChip" ? 19 : expected[group.First().Role])}，{group.Count()} 处）")
                .ToArray();
            // 覆盖下限：每个取样点都要真的取到，避免夹具变化后空集合放过。
            var requiredElements = new[]
            {
                "CountdownRows.Card", "ActiveNoteRows.Card", "TagChip", "FilterPopup.Child", "TagManagerPopup.Child",
                "CountdownPreferencesSurface", "CountdownTags.Popup.Child", "SaveCountdownButton.Surface",
                "SavePreferencesButton.Surface", "NoteDateDisclosure.Surface", "NoteCompletionCheck.Box", "TopmostCheck.Box",
                "MainWorkspaceTabHost.Parent", "NotesSegmentHost.Parent", "FloatingCountdownRowTint", "FloatingCountdownVectorCard",
                "FloatingNoteCard", "FloatingNoteOverflowMenu", "ReminderCenter.Shell", "ReminderCenter.Entry",
                "ReminderCenter.EntrySourceIcon", "RulesEditor.Shell",
                "RulesEditor.RuleRow", "RulesEditor.FormCard"
            };
            var missing = requiredElements
                .Where(element => !samples.Any(sample => string.Equals(sample.Element, element, StringComparison.Ordinal)))
                .ToArray();
            Must(
                violations.Length == 0 && missing.Length == 0,
                $"#250/#359：共享表面圆角 {violations.Length} 类不在各自合同上" +
                (violations.Length == 0 ? string.Empty : "：" + string.Join("；", violations)) +
                (missing.Length == 0 ? string.Empty : $"；未取到样本：{string.Join("、", missing)}"));
            return true;
        }
        finally
        {
            editor?.Close();
            center?.ForceClose();
            floating?.Close();
            main.Close();
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
            DeleteSettingsFiles(path);
            DeleteFileIfPresent(path + ".log");
        }
    }
}
