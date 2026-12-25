using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MinminCountdown.Core;
using MinminCountdown.WindowVerification;
using WpfEllipse = System.Windows.Shapes.Ellipse;
using WpfPath = System.Windows.Shapes.Path;
using WpfRectangle = System.Windows.Shapes.Rectangle;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown;

// #364：真实双窗中的四色标签、共享芯片、双幽灵动作、首项主角与底栏状态验收。
internal static class MainWindowIssue364PolishScenario
{
    internal const string FactName = "MainTagPaletteChipsGhostActionsHeroAndStatus";
    internal const string FactMeaning =
        "管理窗口四色单选支持中文可访问名、真实指针/键盘与按标签数轮换，管理行/选择器展示 10x10 暖边色块；" +
        "三处共享 # 标签芯片、双幽灵动作、首条未到期主角标题旁「最近期待」微章、完整 30 字标题不侵入剩余时间列、" +
        "空态/细删除线，以及底栏静默/筛选摘要/成功 3 秒加 200ms 淡出/悬停焦点暂停/错误常驻和 720+52 几何均符合 #364/#389";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Single(
            FactName,
            FactMeaning,
            theme => Run(theme, FactMeaning),
            weightMs: 29900,
            profile: FactCostProfile.TimingSensitive)
    ];

    private static readonly string[] ColorNames = ["暖白色", "蜜桃色", "便签黄色", "珊瑚色"];
    private static readonly string[] ColorValues = ["#FFF7E8", "#FBAE90", "#FEF5DC", "#F9DFDB"];
    private static readonly ApplicationTheme.SystemContrastPalette ContrastPalette = new(
        Color.FromRgb(8, 12, 20), Colors.White, Color.FromRgb(18, 28, 42), Colors.White,
        Colors.Yellow, Colors.Black, Colors.Silver);

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme, string meaning)
    {
        var failures = new List<string>();
        try
        {
            var workArea = new Rect(0, 0, 1920, 1032);
            using var monitor = MonitorWorkAreaResolver.OverrideForValidation(
                new MonitorWorkArea(workArea, 1, 1));
            DualWindowValidationFixture.Run<bool>("issue-364-main-polish", fixture =>
            {
                // 逻辑工作区不改变 HWND 从真实桌面取得的最大跟踪尺寸。
                fixture.ShowWindows(mainTrackingCapacity: workArea.Size);
                // 只在色板几何与实时换色期间关闭弹层过渡，后续动效场景使用原偏好。
                using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
                {
                    theme.Apply();
                    VerifyPaletteAndSwatches(fixture, failures);
                }
                theme.Apply();
                VerifySharedChips(fixture.Main, fixture.Floating, fixture.Workspace, failures);
                VerifyGhostHeroEmptyAndStrike(fixture.Main, fixture.Workspace, failures);
                VerifyFooterStatus(fixture.Main, fixture.Workspace, failures);
                return true;
            });
        }
        catch (Exception exception)
        {
            failures.Add($"#364 场景异常：{exception.Message}");
        }
        finally
        {
            theme.Apply();
        }

        return failures.Count == 0
            ? (true, meaning)
            : (false, $"{meaning}；{string.Join(" | ", failures)}");
    }

    private static void VerifyPaletteAndSwatches(
        DualWindowValidationFixture fixture,
        ICollection<string> failures)
    {
        var main = fixture.Main;
        var floating = fixture.Floating;
        var originalMain = main.CurrentWorkspace;
        var originalFloating = WindowScenarioAccess.CurrentWorkspace(floating);
        var originalFocus = Keyboard.FocusedElement;
        var editorExpanded = main.MainCountdownTimeTagRow.IsVisible;
        var quickAddExpanded = floating.FloatingNoteEntry.IsVisible;
        var originalTags = fixture.Workspace.Snapshot.Settings.Tags.Select(tag => tag.Id).ToHashSet();
        var completed = false;
        try
        {
            ProbePaletteAndSwatches(fixture, failures);
            completed = true;
        }
        finally
        {
            foreach (var popup in new[] { main.TagManagerPopup, main.FilterPopup, main.CountdownTags.Popup,
                         main.NoteTags.Popup, floating.FloatingTags.Popup })
            {
                if (popup.IsOpen) WindowValidationInput.ClosePopupForCleanup(popup);
            }
            floating.FloatingNotesCommandScroller.ScrollToHome();
            floating.ShowWorkspace(originalFloating);
            if (quickAddExpanded) floating.SetQuickAddExpanded(true);
            main.ShowWorkspace(originalMain, immediateIndicator: true);
            main.SetCountdownEditorExpanded(editorExpanded);
            // 后续五芯片换行只复用成功路径创建的前四枚标签；中途抛错则清理全部新增项。
            foreach (var tag in fixture.Workspace.Snapshot.Settings.Tags.ToArray())
            {
                if (originalTags.Contains(tag.Id)) continue;
                if (completed && tag.Name is "暖白标签" or "指针珊瑚" or "键盘便签黄" or "轮换珊瑚") continue;
                Apply(fixture.Workspace, new DeleteTagChange(tag.Id), main.Dispatcher);
            }
            if (originalFocus is not null) Keyboard.Focus(originalFocus);
            else Keyboard.ClearFocus();
            SettleLayout(main);
        }
    }

    private static void ProbePaletteAndSwatches(
        DualWindowValidationFixture fixture,
        ICollection<string> failures)
    {
        var main = fixture.Main;
        var floating = fixture.Floating;
        var workspace = fixture.Workspace;
        var popup = Required<Popup>(main, "TagManagerPopup");
        var trigger = Required<Button>(main, "TagManagerButton");
        var input = Required<TextBox>(main, "NewTagInput");
        var create = Required<Button>(main, "CreateTagButton");
        trigger.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(WindowValidationInput.WaitUntil(main.Dispatcher, () => popup.IsOpen, 1000),
            "标签管理弹层应打开", failures);
        SettleLayout(main);

        var palette = LogicalDescendants<RadioButton>(popup.Child)
            .Where(radio => ColorNames.Contains(AutomationProperties.GetName(radio), StringComparer.Ordinal))
            .ToArray();
        Check(palette.Length == 4,
            $"新建区应提供四个中文可访问名单选圆点，actual={palette.Length}", failures);
        if (palette.Length != 4)
        {
            return;
        }

        palette = palette.OrderBy(radio => Array.IndexOf(ColorNames, AutomationProperties.GetName(radio))).ToArray();
        Check(palette.Select(radio => AutomationProperties.GetName(radio)).SequenceEqual(ColorNames, StringComparer.Ordinal),
            "四色可访问名必须依次为暖白色、蜜桃色、便签黄色、珊瑚色", failures);
        Check(palette.All(radio => UIElementAutomationPeer.CreatePeerForElement(radio)?.GetName() ==
                                   AutomationProperties.GetName(radio)),
            "四个颜色 RadioButton 的 AutomationPeer 必须暴露同一中文名", failures);
        Check(palette.Select(radio => radio.GroupName).Distinct(StringComparer.Ordinal).Count() == 1,
            "四款颜色必须属于同一个互斥单选组", failures);

        for (var index = 0; index < palette.Length; index++)
        {
            var radio = palette[index];
            radio.ApplyTemplate();
            var expected = ParseColor(ColorValues[index]);
            var dots = VisualDescendants<Border>(radio)
                .Where(border => border.ActualWidth >= 16 && border.ActualHeight >= 16)
                .ToArray();
            Check(radio.Background is SolidColorBrush background && background.Color == expected &&
                  dots.Any(dot => dot.CornerRadius.TopLeft >= dot.ActualHeight / 2 - 0.5 &&
                                  dot.Background is SolidColorBrush fill && fill.Color == expected),
                $"{ColorNames[index]}圆点应显示 {ColorValues[index]} 且为全圆点", failures);
        }

        Check(palette[0].IsChecked == true && palette.Skip(1).All(radio => radio.IsChecked != true),
            "零个既有标签时默认选中暖白色", failures);
        CreateTag(main, workspace, input, create, "暖白标签", "#FFF7E8", failures);
        Check(palette[1].IsChecked == true,
            "创建后应按当前标签数轮换到蜜桃色", failures);

        var coral = palette[3];
        var pointerSelected = WindowValidationInput.ClickForFocusValidation(coral);
        SettleLayout(main);
        Check(pointerSelected && coral.IsChecked == true && palette.Count(radio => radio.IsChecked == true) == 1,
            "真实指针按下/释放应单选珊瑚色", failures);
        CreateTag(main, workspace, input, create, "指针珊瑚", "#F9DFDB", failures);
        Check(palette[2].IsChecked == true,
            "两个既有标签时默认应轮换到便签黄色", failures);

        Keyboard.Focus(palette[2]);
        WindowValidationInput.RaiseKey(palette[2], Key.Right);
        SettleLayout(main);
        Check(palette[3].IsChecked == true,
            "键盘 Right 应从便签黄色移到珊瑚色", failures);
        WindowValidationInput.RaiseKey(palette[3], Key.Left);
        SettleLayout(main);
        Check(palette[2].IsChecked == true,
            "键盘 Left 应从珊瑚色返回便签黄色", failures);
        Check(palette[2].IsKeyboardFocused && KeyboardFocusPolicy.KeyboardFocusDrawnOnce(palette[2]),
            "方向键切换后便签黄色应有单层键盘焦点环", failures);
        CreateTag(main, workspace, input, create, "键盘便签黄", "#FEF5DC", failures);

        CreateTag(main, workspace, input, create, "轮换珊瑚", "#F9DFDB", failures);
        Check(palette[0].IsChecked == true,
            "四个既有标签后默认应回绕到暖白色", failures);

        Keyboard.Focus(palette[0]);
        WindowValidationInput.RaiseKey(palette[0], Key.Right);
        Check(palette[1].IsChecked == true, "回绕后可从暖白切换到蜜桃", failures);
        CreateTag(main, workspace, input, create, "键盘蜜桃", "#FBAE90", failures);
        Apply(workspace, new CreateTagChange("旧色", "#A8C7E8"), main.Dispatcher);
        Apply(workspace, new CreateTagChange("未设色", null), main.Dispatcher);
        var tags = DesktopWorkspace.Load(fixture.SettingsPath).Snapshot.Settings.Tags;
        var expectedTags = new Dictionary<string, string?>
        {
            ["暖白标签"] = "#FFF7E8", ["指针珊瑚"] = "#F9DFDB", ["键盘便签黄"] = "#FEF5DC",
            ["轮换珊瑚"] = "#F9DFDB", ["键盘蜜桃"] = "#FBAE90", ["旧色"] = "#A8C7E8", ["未设色"] = null
        };
        foreach (var (name, color) in expectedTags)
        {
            Check(tags.Any(tag => tag.Name == name && tag.Color == color),
                $"从磁盘重读 {name} 应保留颜色 {color ?? "null"}", failures);
        }

        var system = ContrastPalette;
        void VerifyOpenSurface(Popup surface, string label, Func<TagRecord, Border?> findSwatch)
        {
            SettleLayout(main);
            if (!surface.IsOpen || surface.Child is not UIElement root)
            {
                failures.Add($"{label} 弹层未实际打开");
                return;
            }

            root.UpdateLayout();
            var swatches = tags.Select(tag => (Tag: tag, Swatch: findSwatch(tag))).ToArray();
            foreach (var (tag, swatch) in swatches)
            {
                if (swatch is null)
                {
                    failures.Add($"{label} {tag.Name} 缺少色块");
                    continue;
                }
                CheckSwatch(swatch, tag.Color ?? ColorValues[0], $"{label} {tag.Name}", failures);
                Check(swatch is { IsVisible: true, ActualWidth: 10, ActualHeight: 10 } &&
                      swatch.CornerRadius == new CornerRadius(3) &&
                      BrushMatchesResource(swatch.BorderBrush, main, "ControlBorderBrush") &&
                      ApplicationTheme.MeetsContrast((Brush)main.FindResource("OverlaySurfaceBrush"), swatch.BorderBrush, 3),
                    $"{label} {tag.Name} 应渲染 10x10、圆角 3 DIP 和至少 3:1 的控件边界", failures);
            }

            using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
            {
                contrast.ChangeColors(system);
                SettleLayout(main);
                root.UpdateLayout();
                if (surface == popup)
                {
                    Check(palette.Count(radio => radio.IsChecked == true) == 1, "高对比下应保持单选", failures);
                    foreach (var radio in palette)
                    {
                        var borders = VisualDescendants<Border>(radio).Where(border => border.IsVisible).ToArray();
                        var name = AutomationProperties.GetName(radio);
                        Check(borders.Any(dot => dot.ActualWidth >= 16 && dot.CornerRadius.TopLeft >= dot.ActualHeight / 2 - 0.5 &&
                              BrushIs(dot.Background, system.Control) && BrushIs(dot.BorderBrush, system.WindowText)),
                            $"{name} 高对比圆点应为 Control 底、WindowText 边，不能使用 Window 底", failures);
                        var highlights = borders.Where(border => BrushIs(border.BorderBrush, system.Highlight)).ToArray();
                        Check(highlights.Length == (radio.IsChecked == true ? 1 : 0),
                            $"{name} 仅选中项应有单层 Highlight 轮廓，checked={radio.IsChecked}，hover={radio.IsMouseOver}，" +
                            $"focus={radio.IsKeyboardFocused}，高亮层={string.Join(",", highlights.Select(border => border.Name))}", failures);
                    }
                }
                foreach (var (tag, swatch) in swatches)
                {
                    if (swatch is null) continue;
                    Check(swatch.IsVisible && BrushIs(swatch.Background, system.Control) &&
                          BrushIs(swatch.BorderBrush, system.WindowText),
                        $"{label} {tag.Name} 高对比色块应为 Control 底、WindowText 边", failures);
                }
            }

            SettleLayout(main);
            foreach (var (tag, swatch) in swatches)
            {
                if (swatch is null) continue;
                Check(swatch.IsVisible &&
                      BrushIs(swatch.Background, ParseColor(tag.Color ?? ColorValues[0])),
                    $"{label} {tag.Name} 关闭高对比后应恢复原色或默认暖白", failures);
            }
            WindowValidationInput.ClosePopupForCleanup(surface);
        }

        Keyboard.Focus(input);
        var managerRows = Required<Panel>(main, "TagManagerRows");
        VerifyOpenSurface(popup, "标签管理行", tag =>
        {
            var managerRow = managerRows.Children.OfType<Grid>().SingleOrDefault(row =>
                row.Children.OfType<Button>().Any(button => string.Equals(button.Tag as string, tag.Id, StringComparison.Ordinal)));
            return managerRow is null ? null : LogicalDescendants<Border>(managerRow)
                .SingleOrDefault(border => AutomationProperties.GetAutomationId(border) == "TagManagerColorSwatch");
        });

        var filter = Required<Popup>(main, "FilterPopup");
        Required<Button>(main, "FilterButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        var untagged = Required<ToggleButton>(main, "UntaggedOnly");
        Check(untagged.IsVisible && !VisualDescendants<Border>(untagged)
                .Any(border => border.Width == 10 && border.Height == 10),
            "无标签筛选项不应展示颜色色块", failures);
        var options = Required<Panel>(main, "FilterTagOptions");
        VerifyOpenSurface(filter, "筛选芯片", tag =>
        {
            var option = options.Children.OfType<ToggleButton>().SingleOrDefault(item => item.Uid == tag.Id);
            if (option is null) return null;
            var swatch = VisualDescendants<Border>(option)
                .SingleOrDefault(border => border.Width == 10 && border.Height == 10);
            var text = VisualDescendants<TextBlock>(option).SingleOrDefault(item => item.Text == tag.Name);
            var color = tag.Color ?? ColorValues[0];
            var index = Array.IndexOf(ColorValues, color);
            var colorName = index >= 0 ? ColorNames[index] : color;
            Check(Equals(option.Content, tag.Name) && AutomationProperties.GetName(option) == $"筛选标签 {tag.Name}" &&
                  AutomationProperties.GetHelpText(option).Contains(colorName, StringComparison.Ordinal),
                $"筛选芯片 {tag.Name} 应保留文字与可访问名称，并提供颜色 {colorName}", failures);
            Check(swatch is not null && text is not null && Bounds(swatch, option).Right <= Bounds(text, option).Left,
                $"筛选芯片 {tag.Name} 色块应在文字左侧", failures);
            return swatch;
        });

        void VerifySelector(TagSelector selector)
        {
            selector.PopupTrigger.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            VerifyOpenSurface(selector.Popup, selector.Name, tag =>
            {
                var check = VisualDescendants<CheckBox>(selector.Popup.Child).SingleOrDefault(item => item.Uid == tag.Id);
                var swatch = LogicalDescendants<Border>(check)
                    .SingleOrDefault(border => AutomationProperties.GetAutomationId(border) == "TagSelectorColorSwatch");
                var text = (check?.Content as StackPanel)?.Children.OfType<TextBlock>().SingleOrDefault();
                Check(check is not null && text is not null && text.Text == tag.Name && swatch is not null &&
                      Bounds(swatch, check).Right <= Bounds(text, check).Left,
                    $"{selector.Name} {tag.Name} 应保留标签文字并把色块放在左侧", failures);
                return swatch;
            });
        }

        main.SetCountdownEditorExpanded(true);
        SettleLayout(main);
        VerifySelector(Required<TagSelector>(main, "CountdownTags"));
        main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
        SettleLayout(main);
        VerifySelector(Required<TagSelector>(main, "NoteTags"));
        floating.ShowWorkspace(WorkspaceKind.Notes);
        floating.SetQuickAddExpanded(true);
        SettleFloating(floating);
        VerifySelector(Required<TagSelector>(floating, "FloatingTags"));
    }

    private static void VerifySharedChips(
        MainWindow main,
        FloatingWindow floating,
        DesktopWorkspace workspace,
        ICollection<string> failures)
    {
        const string historicalColor = "#A8C7E8";
        Apply(workspace, new CreateTagChange("历史标签颜色不得迁移", historicalColor), main.Dispatcher);
        foreach (var existing in workspace.Snapshot.Settings.Tags
                     .Where(tag => tag.Name != "历史标签颜色不得迁移").ToArray())
        {
            Apply(workspace, new RenameTagChange(
                existing.Id, $"{existing.Name}五标签换行验证", existing.Color), main.Dispatcher);
        }
        var tags = workspace.Snapshot.Settings.Tags.ToArray();
        var tagIds = tags.Select(tag => tag.Id).ToArray();
        Apply(workspace, new SaveCountdownChange(
            null, "极长倒计时标题用于验证主窗口列表不会挤压操作区或破坏暖纸层级", workspace.Snapshot.UtcNow.AddDays(3), tagIds,
            Array.Empty<ReminderRule>()), main.Dispatcher);
        Apply(workspace, new SaveNoteChange(
            null, "五标签共享芯片便签", workspace.Snapshot.BeijingNow.Date, false, tagIds,
            Array.Empty<ReminderRule>()), main.Dispatcher);
        var noTagNoteId = workspace.Snapshot.Settings.Notes.SingleOrDefault(note => note.Text == "无标签零占高")?.Id;
        Apply(workspace, new SaveNoteChange(
            null, "无标签零占高", workspace.Snapshot.BeijingNow.Date, false, Array.Empty<string>(),
            Array.Empty<ReminderRule>()), main.Dispatcher);
        noTagNoteId = workspace.Snapshot.Settings.Notes.Single(note => note.Text == "无标签零占高").Id;
        Check(workspace.Snapshot.Settings.Tags.Single(tag => tag.Name == "历史标签颜色不得迁移").Color == historicalColor,
            "新增默认色板不得迁移或重写历史标签颜色", failures);

        main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
        floating.ShowWorkspace(WorkspaceKind.Notes);
        SettleLayout(main);
        SettleFloating(floating);
        var countdownRows = Required<Panel>(main, "CountdownRows");
        var noteRows = Required<Panel>(main, "ActiveNoteRows");
        var floatingRows = Required<Panel>(floating, "FloatingRows");
        var surfaces = new (string Label, Panel Root)[]
        {
            ("管理倒计时", countdownRows), ("管理便签", noteRows), ("悬浮便签", floatingRows)
        };
        var chipsBySurface = new Dictionary<string, Border[]>(StringComparer.Ordinal);
        foreach (var surface in surfaces)
        {
            var chips = VisualDescendants<Border>(surface.Root)
                .Where(border => tagIds.Contains(border.Uid, StringComparer.Ordinal))
                .ToArray();
            chipsBySurface[surface.Label] = chips;
            Check(chips.Length == 5,
                $"{surface.Label} 应渲染五枚共享芯片，actual={chips.Length}", failures);
            foreach (var chip in chips)
            {
                var tag = tags.Single(item => item.Id == chip.Uid);
                var text = chip.Child as TextBlock;
                Check(text is not null && text.Text == $"# {tag.Name}" &&
                      chip.Padding == new Thickness(8, 2, 8, 2) &&
                      chip.BorderThickness == new Thickness(1) &&
                      chip.CornerRadius.TopLeft >= chip.ActualHeight / 2 - 0.5 &&
                      ReferenceEquals(text.Foreground, main.FindResource("TagChipTextBrush")) &&
                      ReferenceEquals(chip.BorderBrush, main.FindResource("TagChipBorderBrush")),
                    $"{surface.Label} {tag.Name} 应有 '# '、8/2 内边距、全圆角、1 DIP 暖边和深墨字", failures);
                if (chip.Background is SolidColorBrush background &&
                    text?.Foreground is SolidColorBrush foreground)
                {
                    Check(ApplicationTheme.MeetsContrast(background.Color, foreground.Color, 6.000001),
                        $"{surface.Label} {tag.Name} 文字对比度必须严格高于 6:1", failures);
                }
                else
                {
                    Check(false, $"{surface.Label} {tag.Name} 缺少可测量的纯色底或文字画刷", failures);
                }
            }
        }

        foreach (var (label, rows) in new[] { ("管理便签", noteRows), ("悬浮便签", floatingRows) })
        {
            var taggedCard = FindCardForNote(rows, workspace.Snapshot.Settings.Notes.Single(note => note.Text == "五标签共享芯片便签").Id);
            var tagPanel = taggedCard is null ? null : VisualDescendants<WrapPanel>(taggedCard).SingleOrDefault();
            var body = taggedCard?.Child is Grid grid
                ? grid.Children.OfType<StackPanel>().SingleOrDefault(panel => Grid.GetColumn(panel) == 1)
                : null;
            var noteText = body?.Children.OfType<TextBlock>().FirstOrDefault();
            var rowsTop = tagPanel?.Children.OfType<Border>()
                .Select(chip => Bounds(chip, tagPanel).Top).Distinct().Count() ?? 0;
            var belowBody = tagPanel is not null && body is not null && noteText is not null &&
                Bounds(tagPanel, body).Top >= Bounds(noteText, body).Bottom - 0.5;
            Check(tagPanel is not null && body is not null && ReferenceEquals(tagPanel.Parent, body) &&
                  noteText is not null && belowBody && rowsTop >= 2,
                $"{label} 五枚芯片应在正文下方紧凑换行（actualRows={rowsTop}, " +
                $"parent={tagPanel is not null && ReferenceEquals(tagPanel.Parent, body)}, below={belowBody}, " +
                $"panelY={(tagPanel is not null && body is not null ? Bounds(tagPanel, body).Top : -1):0.##}, " +
                $"textBottom={(body is not null && noteText is not null ? Bounds(noteText, body).Bottom : -1):0.##}）", failures);

            var noTagCard = FindCardForNote(rows, noTagNoteId);
            var noTagBody = noTagCard?.Child is Grid noTagGrid
                ? noTagGrid.Children.OfType<StackPanel>().SingleOrDefault(panel => Grid.GetColumn(panel) == 1)
                : null;
            var noTagPanel = noTagBody?.Children.OfType<WrapPanel>().SingleOrDefault();
            Check(noTagBody is not null && (noTagPanel is null ||
                  (noTagPanel.Children.Count == 0 && noTagPanel.ActualHeight <= 0.01)),
                $"{label} 无标签时应折叠为零占高（card={noTagCard is not null}, child={noTagCard?.Child?.GetType().Name}, " +
                $"body={noTagBody is not null}, columns={(noTagCard?.Child is Grid noTagLayout ? string.Join(',', noTagLayout.Children.OfType<StackPanel>().Select(panel => Grid.GetColumn(panel))) : "none")}, " +
                $"panel={noTagPanel is not null}, children={noTagPanel?.Children.Count}, height={noTagPanel?.ActualHeight}）", failures);
        }

        var palette = ContrastPalette;
        using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
        {
            contrast.ChangeColors(palette);
            SettleLayout(main);
            SettleFloating(floating);
            foreach (var surface in surfaces)
            {
                var chips = chipsBySurface[surface.Label];
                Check(chips.Length == 5 && chips.All(chip =>
                        BrushIs(chip.Background, palette.Control) &&
                        BrushIs(chip.BorderBrush, palette.WindowText) &&
                        chip.BorderThickness == new Thickness(1) &&
                        chip.Child is TextBlock text && BrushIs(text.Foreground, palette.WindowText)),
                    $"{surface.Label} 高对比换色应映射系统标签色、窗口文字与硬边", failures);
            }
        }

        SettleLayout(main);
        SettleFloating(floating);
        foreach (var surface in surfaces)
        {
            var chips = chipsBySurface[surface.Label];
            Check(chips.All(chip =>
                {
                    var tag = tags.Single(item => item.Id == chip.Uid);
                    return chip.Background is SolidColorBrush background && ColorsEqual(background.Color, tag.Color) &&
                           chip.Child is TextBlock text && BrushIs(text.Foreground, Color.FromRgb(0x31, 0x34, 0x56));
                }),
                $"{surface.Label} 关闭高对比后应恢复每枚既有标签颜色与暮蓝墨字", failures);
            Check(chips.All(chip => BrushIs(chip.BorderBrush, main.FindResource("TagChipBorderBrush") is SolidColorBrush border ? border.Color : default)),
                $"{surface.Label} 关闭高对比后应恢复共享暖细边", failures);
        }
        Check(workspace.Snapshot.Settings.Tags.Single(tag => tag.Name == "历史标签颜色不得迁移").Color == historicalColor,
            "高对比往返不得迁移历史标签持久化颜色", failures);
    }

    private static void VerifyGhostHeroEmptyAndStrike(
        MainWindow main,
        DesktopWorkspace workspace,
        ICollection<string> failures)
    {
        Apply(workspace, new SaveCountdownChange(
            null, "已到期不得成为主角", workspace.Snapshot.UtcNow.AddHours(-1), Array.Empty<string>(),
            Array.Empty<ReminderRule>()), main.Dispatcher);
        foreach (var text in new[] { "已完成细删除线一", "已完成细删除线二" })
        {
            Apply(workspace, new SaveNoteChange(
                null, text, workspace.Snapshot.BeijingNow.Date, true, Array.Empty<string>(),
                Array.Empty<ReminderRule>()), main.Dispatcher);
        }

        main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
        SettleLayout(main);
        var countdownRows = Required<Panel>(main, "CountdownRows");
        var cards = countdownRows.Children.OfType<Border>().ToArray();
        Check(cards.Length == 2, $"主角夹具应含一条未到期和一条已到期，actual={cards.Length}", failures);
        if (cards.Length == 2)
        {
            VerifyGhostActions(cards[0], "管理倒计时", failures);
            VerifyHero(cards[0], expected: true, "首条未到期", failures);
            VerifyHero(cards[1], expected: false, "后续已到期", failures);
        }

        workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with { CountdownStatus = CountdownStatusFilter.Expired });
        SettleLayout(main);
        var expiredOnly = countdownRows.Children.OfType<Border>().SingleOrDefault();
        Check(expiredOnly is not null, "已到期筛选应留下唯一到期行", failures);
        if (expiredOnly is not null) VerifyHero(expiredOnly, expected: false, "首条但已到期", failures);
        workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
        SettleLayout(main);

        var workbench = Required<Grid>(main, "MainWorkbenchLayout");
        var countdownList = Required<ScrollViewer>(main, "CountdownListRegion");
        Check(Math.Abs(workbench.RowDefinitions[3].Height.Value - 720) <= 0.01 &&
              Math.Abs(workbench.RowDefinitions[4].Height.Value - 52) <= 0.01 &&
              countdownList.ViewportHeight >= 525,
            $"首选工作台应为 720+52 且倒计时视口≥525，actual={workbench.RowDefinitions[3].Height.Value}+" +
            $"{workbench.RowDefinitions[4].Height.Value}, viewport={countdownList.ViewportHeight:0.##}", failures);

        main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
        SettleLayout(main);
        var activeCard = FindCardForNote(Required<Panel>(main, "ActiveNoteRows"),
            workspace.Snapshot.Settings.Notes.Single(note => note.Text == "五标签共享芯片便签").Id);
        if (activeCard is not null) VerifyGhostActions(activeCard, "管理便签", failures);
        VerifyGhostPointerAndKeyboard(main, failures);

        Required<ButtonBase>(main, "CompletedNotesSegment").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        var completedBodies = VisualDescendants<TextBlock>(Required<Panel>(main, "CompletedNoteRows"))
            .Where(text => text.Uid == "NoteRowBodyText").ToArray();
        Check(completedBodies.Length == 2, $"应渲染两张已完成便签，actual={completedBodies.Length}", failures);
        var decorations = completedBodies.Select(text => text.TextDecorations).ToArray();
        var sharedDecoration = decorations.FirstOrDefault();
        Check(completedBodies.Length == 2 && completedBodies.All(text => text.SnapsToDevicePixels && text.UseLayoutRounding) &&
              sharedDecoration is { IsFrozen: true, Count: 1 } &&
              decorations.All(collection => ReferenceEquals(collection, sharedDecoration)) &&
              sharedDecoration[0].Pen is { } pen && pen.IsFrozen && Math.Abs(pen.Thickness - 1) <= 0.01 &&
              sharedDecoration[0].PenThicknessUnit.ToString() == "Pixel" &&
              pen.Brush is SolidColorBrush brush && brush.IsFrozen && brush.Color.A == 128 &&
              brush.Color.R == 0x59 && brush.Color.G == 0x56 && brush.Color.B == 0x75,
            "已完成正文应共享冻结的 1 DIP 半透明暮色细像素对齐删除线", failures);

        foreach (var countdown in workspace.Snapshot.Settings.Countdowns.ToArray())
        {
            Apply(workspace, new DeleteCountdownChange(countdown.Id), main.Dispatcher);
        }
        var noteIds = workspace.Snapshot.Settings.Notes.Select(note => note.Id).ToArray();
        if (noteIds.Length > 0) Apply(workspace, new DeleteNotesChange(noteIds), main.Dispatcher);
        main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
        SettleLayout(main);
        VerifyEmptyHalo(main, countdowns: true, failures);
        main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
        SettleLayout(main);
        VerifyEmptyHalo(main, countdowns: false, failures);
    }

    private static void VerifyGhostActions(DependencyObject card, string label, ICollection<string> failures)
    {
        var buttons = VisualDescendants<Button>(card).ToArray();
        foreach (var (intent, foregroundKey) in new[] { ("编辑", "InlineActionEditBrush"), ("删除", "InlineActionDangerBrush") })
        {
            var button = buttons.SingleOrDefault(candidate => Equals(candidate.Content, intent));
            button?.ApplyTemplate();
            var surface = button?.Template.FindName("Surface", button) as Border;
            Check(button is not null &&
                  button.Background is SolidColorBrush { Color.A: 0 } && button.BorderThickness == new Thickness(0) &&
                  button.BorderBrush is SolidColorBrush { Color.A: 0 } &&
                  ReferenceEquals(button.Foreground, button.FindResource(foregroundKey)) &&
                  surface is not null && surface.Background is SolidColorBrush { Color.A: 0 } &&
                  VisualDescendants<WpfPath>(button).Any(path => ReferenceEquals(path.Stroke, button.FindResource(foregroundKey))),
                $"{label}{intent}应常态透明零框且图文共用 {foregroundKey}", failures);
        }
    }

    private static void VerifyGhostPointerAndKeyboard(MainWindow main, ICollection<string> failures)
    {
        using var animation = ApplicationTheme.OverrideAnimationPreferenceForValidation(true);
        var popup = Required<Popup>(main, "TagManagerPopup");
        Required<Button>(main, "TagManagerButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        var host = Required<Panel>(main, "TagManagerRows");
        var edit = InlineActionButton.Create(main, InlineActionSurface.MainRow, InlineActionIntent.Edit,
            "issue364-probe-edit", "编辑探针");
        var delete = InlineActionButton.Create(main, InlineActionSurface.MainRow, InlineActionIntent.Delete,
            "issue364-probe-delete", "删除探针", "便签");
        host.Children.Add(edit);
        host.Children.Add(delete);
        try
        {
            SettleLayout(main);
            Check(WindowValidationInput.ClickForFocusValidation(edit),
                "编辑幽灵按钮真实指针手势应完成", failures);
            SetGhostHover(edit, true);
            Check(WaitForGhostSurface(main, edit, "PeachBadgeBrush", "InlineActionEditBrush", 0),
                $"编辑指针 hover 应浮现暖蜜桃胶囊且无常态外框：{DescribeGhost(edit)}", failures);
            ClearGhostHover(edit);
            Check(WindowValidationInput.ClickForFocusValidation(delete),
                "删除幽灵按钮真实指针手势应完成", failures);
            SetGhostHover(delete, true);
            Check(WaitForGhostSurface(main, delete, "PinkTintSoftBrush", "InlineActionDangerBrush", 1),
                $"删除指针 hover 应浮现柔红胶囊与危险细边：{DescribeGhost(delete)}", failures);
            ClearGhostHover(delete);

            Keyboard.Focus(edit);
            SettleLayout(main);
            Check(WaitForGhostSurface(main, edit, "PeachBadgeBrush", "InlineActionEditBrush", 0) &&
                  KeyboardFocusPolicy.KeyboardFocusDrawnOnce(edit),
                $"编辑键盘焦点应有胶囊与单层 2 DIP 焦点环：{DescribeGhost(edit)}", failures);
            Keyboard.Focus(delete);
            SettleLayout(main);
            Check(WaitForGhostSurface(main, delete, "PinkTintSoftBrush", "InlineActionDangerBrush", 1) &&
                  KeyboardFocusPolicy.KeyboardFocusDrawnOnce(delete),
                $"删除键盘焦点应有柔红胶囊、危险细边与单层 2 DIP 焦点环：{DescribeGhost(delete)}", failures);
        }
        finally
        {
            host.Children.Remove(edit);
            host.Children.Remove(delete);
            WindowValidationInput.ClosePopupForCleanup(popup);
            SettleLayout(main);
        }
    }

    private static FrameworkElement GhostTemplateHost(Button button)
    {
        button.ApplyTemplate();
        return button.Template.FindName("InteractionSurface", button) as FrameworkElement
            ?? throw new InvalidOperationException("幽灵按钮缺少 InteractionSurface。");
    }

    private static void SetGhostHover(Button button, bool hovered) =>
        MotionBehavior.SetInputForValidation(GhostTemplateHost(button), hovered, false);

    private static void ClearGhostHover(Button button) =>
        MotionBehavior.ClearInputForValidation(GhostTemplateHost(button));

    private static bool WaitForGhostSurface(
        MainWindow main,
        Button button,
        string backgroundKey,
        string borderKey,
        double borderThickness)
    {
        button.ApplyTemplate();
        Border? StateSurface()
        {
            var keyboardCapsule = button.IsKeyboardFocused && FocusVisualState.GetIsKeyboardFocusVisible(button);
            return button.Template.FindName(keyboardCapsule ? "FocusCapsule" : "Surface", button) as Border;
        }
        return WindowValidationInput.WaitUntil(main.Dispatcher, () =>
        {
            var surface = StateSurface();
            var focusRing = button.Template.FindName("FocusRing", button) as Border;
            return surface is not null && BrushMatchesResource(surface.Background, button, backgroundKey) &&
                   Math.Abs(surface.BorderThickness.Left - borderThickness) <= 0.01 &&
                   (!(button.IsKeyboardFocused && FocusVisualState.GetIsKeyboardFocusVisible(button)) || focusRing is not null &&
                    focusRing.BorderThickness == new Thickness(2) &&
                    BrushMatchesResource(focusRing.BorderBrush, button, "ActiveBrush"));
        }, 700) && (borderThickness == 0 || BrushMatchesResource(
            StateSurface()?.BorderBrush, button, borderKey));
    }

    private static string DescribeGhost(Button button)
    {
        button.ApplyTemplate();
        var surface = button.Template.FindName("Surface", button) as Border;
        var capsule = button.Template.FindName("FocusCapsule", button) as Border;
        var ring = button.Template.FindName("FocusRing", button) as Border;
        string Brush(Brush? brush) => brush is SolidColorBrush solid ? solid.Color.ToString() : brush?.GetType().Name ?? "null";
        return $"hover={button.IsMouseOver}, focused={button.IsKeyboardFocused}, " +
               $"keyboardVisible={FocusVisualState.GetIsKeyboardFocusVisible(button)}, drawnOnce={KeyboardFocusPolicy.KeyboardFocusDrawnOnce(button)}, " +
               $"background={Brush(surface?.Background)}, focusBackground={Brush(capsule?.Background)}, " +
               $"border={Brush(surface?.BorderBrush)}, focusBorder={Brush(capsule?.BorderBrush)}, borderThickness={surface?.BorderThickness}/{capsule?.BorderThickness}, " +
               $"ring={Brush(ring?.BorderBrush)}, ringThickness={ring?.BorderThickness}";
    }

    private static void VerifyHero(Border card, bool expected, string label, ICollection<string> failures)
    {
        var badge = VisualDescendants<TextBlock>(card).SingleOrDefault(text => text.Text == "最近期待");
        var title = VisualDescendants<TextBlock>(card).SingleOrDefault(text => text.Uid == "CountdownRowTitleText");
        var remaining = VisualDescendants<TextBlock>(card).SingleOrDefault(text => text.Tag is MainCountdownBlocksHost);
        var track = VisualDescendants<WpfRectangle>(card)
            .SingleOrDefault(rectangle => AutomationProperties.GetAutomationId(rectangle) == "MainPrimaryCountdownAccentTrack");
        var gradient = card.Background as LinearGradientBrush;
        var gradientMatches = gradient is not null && gradient.GradientStops.Count == 3 &&
            gradient.StartPoint == new Point(0, 0) && gradient.EndPoint == new Point(1, 0) &&
            gradient.GradientStops[0].Color == ParseColor("#FFE4DEFB") &&
            gradient.GradientStops[1].Color == ParseColor("#FFF6E6ED") &&
            gradient.GradientStops[2].Color == ParseColor("#FFFFE4D4");
        var titleBounds = title is null ? Rect.Empty : Bounds(title, card);
        var remainingBounds = remaining is null ? Rect.Empty : Bounds(remaining, card);
        var badgeMatches = badge?.Parent is Border capsule && title is not null && remaining is not null &&
                           title.Parent is DockPanel titleRow && DockPanel.GetDock(capsule) == Dock.Right &&
                           ReferenceEquals(title.Parent, capsule.Parent) && !capsule.IsHitTestVisible && !capsule.Focusable &&
                           capsule.CornerRadius.TopLeft >= capsule.ActualHeight / 2 - 0.5 &&
                           badge.DesiredSize.Width <= badge.ActualWidth + 0.5 &&
                           title.TextWrapping == TextWrapping.Wrap && title.TextTrimming == TextTrimming.None &&
                           title.ActualWidth > 0 && title.ActualHeight + .5 >= new FormattedText(title.Text,
                               CultureInfo.CurrentCulture, title.FlowDirection,
                               new Typeface(title.FontFamily, title.FontStyle, title.FontWeight, title.FontStretch),
                               title.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(title).PixelsPerDip) { MaxTextWidth = title.ActualWidth }.Height &&
                           Bounds(capsule, card) is var capsuleBounds &&
                           capsuleBounds.Left >= titleBounds.Right + 3.5 &&
                           Math.Abs((capsuleBounds.Top + capsuleBounds.Bottom) -
                                    (titleBounds.Top + titleBounds.Bottom)) <= 1 &&
                           titleBounds.Right <= remainingBounds.Left + 0.5 &&
                           capsuleBounds.Right <= remainingBounds.Left + 0.5 &&
                           capsuleBounds.Right <= Bounds(titleRow, card).Right + 0.5;
        Check(track is null && (expected ? gradientMatches && badgeMatches : gradient is null && badge is null),
            $"{label} 横向薄釉与最近期待必须在完整标题旁且不侵入剩余时间列，" +
            $"应{(expected ? "完整存在" : "完全不用")}（gradient={gradientMatches}, badge={badgeMatches}, track={track is not null}, " +
            $"title={titleBounds}, titleTextWidth={(title is null ? -1 : Measure(title)):0.##}, " +
            $"remaining={remainingBounds}, badgeWidth={badge?.ActualWidth}/{badge?.DesiredSize.Width}）", failures);
    }

    private static double Measure(TextBlock text)
    {
        var formatted = new FormattedText(
            text.Text,
            CultureInfo.CurrentCulture,
            text.FlowDirection,
            new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch),
            text.FontSize,
            Brushes.Black,
            VisualTreeHelper.GetDpi(text).PixelsPerDip);
        return formatted.WidthIncludingTrailingWhitespace + Math.Max(0, formatted.OverhangTrailing);
    }

    private static void VerifyEmptyHalo(MainWindow main, bool countdowns, ICollection<string> failures)
    {
        var prefix = countdowns ? "Countdown" : "Notes";
        var image = Required<Image>(main, countdowns ? "CountdownEmptyMascot" : "NotesEmptyMascot");
        var host = image.Parent as Grid;
        var halo = host?.Children.OfType<WpfEllipse>().SingleOrDefault();
        var imageFitsHalo = host is not null && Bounds(image, host) is var imageBounds &&
            imageBounds.Left >= -0.5 && imageBounds.Top >= -0.5 &&
            imageBounds.Right <= host.ActualWidth + 0.5 && imageBounds.Bottom <= host.ActualHeight + 0.5;
        Check(image.IsVisible && Math.Abs(image.Width - 120) <= 0.01 && Math.Abs(image.Height - 84) <= 0.01 &&
              host is not null && Math.Abs(host.ActualWidth - 136) <= 0.5 && Math.Abs(host.ActualHeight - 136) <= 0.5 &&
              imageFitsHalo &&
              halo is not null && Math.Abs(halo.ActualWidth - 136) <= 0.5 && Math.Abs(halo.ActualHeight - 136) <= 0.5 &&
              ReferenceEquals(halo.Fill, main.FindResource("EmptyStateHaloBrush")) &&
              !halo.IsHitTestVisible,
            $"{prefix} 空态应为 120x84 插画配 136x136 奶油圆形光晕（visible={image.IsVisible}, " +
            $"image={image.ActualWidth:0.##}x{image.ActualHeight:0.##}, host={host?.ActualWidth:0.##}x{host?.ActualHeight:0.##}, " +
            $"halo={halo?.ActualWidth:0.##}x{halo?.ActualHeight:0.##}, fill={halo?.Fill}）", failures);
    }

    private static void VerifyFooterStatus(
        MainWindow main,
        DesktopWorkspace workspace,
        ICollection<string> failures)
    {
        var status = Required<TextBlock>(main, "StatusText");
        var recordCount = Required<TextBlock>(main, "RecordCountText");
        Check(string.IsNullOrEmpty(status.Text),
            $"无筛选、搜索和瞬时消息时底栏右侧必须空白，actual='{status.Text}'", failures);

        var activeSegment = Required<ButtonBase>(main, "ActiveNotesSegment");
        if (activeSegment is ToggleButton { IsChecked: false } toggle)
        {
            toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);
        }
        var search = Required<TextBox>(main, "NoteSearch");
        search.Text = "不存在的筛选词";
        WindowValidationInput.RaisePreviewKey(search, Key.Enter);
        SettleLayout(main);
        Check(status.Text == $"已筛选：{recordCount.Text}" && BrushMatchesResource(status.Foreground, main, "BodyBrush"),
            $"便签搜索激活时应显示暖棕筛选摘要，actual='{status.Text}'", failures);
        Required<Button>(main, "ClearNoteSearchButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        Check(string.IsNullOrEmpty(status.Text),
            $"清除搜索且无其他筛选时底栏应恢复静默，actual='{status.Text}'", failures);

        SaveNoteFromToolbar(main, "底栏成功探针");
        Check(status.Text == "便签已保存。" && BrushMatchesResource(status.Foreground, main, "StatusSuccessBrush") &&
              status.Foreground is SolidColorBrush success && success.Color == ParseColor("#2F6B4F") && status.Opacity == 1,
            $"真实保存成功应显示森绿 #2F6B4F，actual='{status.Text}'/{status.Foreground}", failures);
        RaiseStatusPointer(status, true);
        WaitElapsed(main, 3400);
        Check(status.Text == "便签已保存。" && status.Opacity == 1 && !status.HasAnimatedProperties,
            "成功消息在指针悬停下越过 3 秒仍应保持且不得开始淡出", failures);
        RaiseStatusPointer(status, false);
        VerifySuccessFade(main, status, string.Empty, "指针离开后", failures);

        search.Text = "焦点暂停";
        WindowValidationInput.RaisePreviewKey(search, Key.Enter);
        SettleLayout(main);
        var expectedSummary = $"已筛选：{recordCount.Text}";
        Check(status.Text == expectedSummary,
            $"筛选激活而无瞬时消息应回显摘要，actual='{status.Text}'，expected='{expectedSummary}'", failures);
        SaveNoteFromToolbar(main, "焦点暂停探针");
        expectedSummary = $"已筛选：{recordCount.Text}";
        Keyboard.Focus(status);
        SettleLayout(main);
        WaitElapsed(main, 3400);
        Check(status.Text == "便签已保存。" && status.Opacity == 1 && !status.HasAnimatedProperties,
            "成功消息在键盘焦点内越过 3 秒仍应保持且不得淡出", failures);
        Keyboard.Focus(search);
        VerifySuccessFade(main, status, expectedSummary, "焦点离开后", failures);

        Required<Button>(main, "PreferencesButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        var salary = Required<TextBox>(main, "MonthlySalary");
        salary.Text = "invalid";
        Required<Button>(main, "SavePreferencesButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        var error = status.Text;
        Check(error == "月薪格式无效。" &&
              BrushMatchesResource(status.Foreground, main, "DangerBrush"),
            $"无效设置应产生真实底栏错误，actual='{error}'", failures);
        WaitElapsed(main, 3400);
        Check(status.Text == error && status.Opacity == 1 && !status.HasAnimatedProperties,
            "错误提示越过成功消息时限仍必须常驻且不动画", failures);
        Required<Button>(main, "CancelPreferencesButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
        Check(status.Text == expectedSummary,
            $"显式取消清错后应恢复当前筛选摘要，actual='{status.Text}'，expected='{expectedSummary}'", failures);

        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
        {
            SaveNoteFromToolbar(main, "减弱动画探针");
            WaitElapsed(main, 3100);
            Check(status.Text == expectedSummary && status.Opacity == 1 && !status.HasAnimatedProperties,
                "关闭客户端动画时成功消息仍持有 3 秒，随后不得淡出而应即时恢复筛选摘要", failures);
        }
        Check(workspace.Snapshot.Settings.Notes.Count == 3,
            "底栏探针的真实保存事务应恰好新增三条便签", failures);

        VerifyCountdownFooterTransitions(failures);
    }

    private sealed class FooterClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = new(2038, 7, 8, 1, 0, 0, TimeSpan.Zero);
    }

    private static void VerifyCountdownFooterTransitions(ICollection<string> failures)
    {
        var clock = new FooterClock();
        DualWindowValidationFixture.Run("issue-349-filtered-expiry", fixture =>
        {
            fixture.ShowWindows();
            var main = fixture.Main;
            var workspace = fixture.Workspace;
            SaveCountdown(workspace, "底栏到期探针", 1, main.Dispatcher);
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with { CountdownStatus = CountdownStatusFilter.Active });
            SettleLayout(main);
            var status = Required<TextBlock>(main, "StatusText");
            var count = Required<TextBlock>(main, "RecordCountText");
            var gap = main.ActualHeight - Bounds(Required<Border>(main, "MainStatusBarSurface"), main).Bottom;
            Check(Math.Abs(gap - 12) <= 3,
                $"首选尺寸下底栏距窗底应约为 12 DIP，actual={gap:0.##}", failures);
            Check(count.Text == "1 个倒计时" && status.Text == "已筛选：1 个倒计时",
                $"到期前应有一条未到期记录，顶部={count.Text}，底栏={status.Text}", failures);

            clock.UtcNow = clock.UtcNow.AddDays(1);
            main.UpdateTime(workspace.Snapshot.BeijingNow);
            SettleLayout(main);
            Check(count.Text == "0 个倒计时" && status.Text == "已筛选：0 个倒计时" &&
                  BrushMatchesResource(status.Foreground, main, "BodyBrush"),
                $"倒计时到期后底栏应随顶部计数归零，顶部={count.Text}，底栏={status.Text}", failures);

            fixture.WriteTemporaryFile("settings.json.tmp/blocked-write", "fixture");
            Required<Button>(main, "PreferencesButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);
            Required<TextBox>(main, "MonthlySalary").Text = "12345";
            Required<Button>(main, "SavePreferencesButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);
            Check(status.Text.StartsWith("设置保存失败：", StringComparison.Ordinal) &&
                  BrushMatchesResource(status.Foreground, main, "DangerBrush"),
                $"设置写盘失败应提示错误，底栏={status.Text}", failures);
            Required<Button>(main, "CancelPreferencesButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);
            Check(status.Text == "已筛选：0 个倒计时" && BrushMatchesResource(status.Foreground, main, "BodyBrush"),
                $"写盘失败后取消设置应恢复当前筛选摘要，底栏={status.Text}", failures);
            return true;
        }, store: new SettingsStore(clock: clock));
    }

    private static void SaveNoteFromToolbar(MainWindow main, string text)
    {
        Required<TextBox>(main, "NoteText").Text = text;
        Required<Button>(main, "SaveNoteButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SettleLayout(main);
    }

    private static void RaiseStatusPointer(TextBlock status, bool inside)
    {
        status.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
        {
            RoutedEvent = inside ? UIElement.MouseEnterEvent : UIElement.MouseLeaveEvent,
            Source = status
        });
        WindowValidationInput.Pump(status.Dispatcher);
    }

    private static void WaitElapsed(MainWindow main, int milliseconds)
    {
        var stopwatch = Stopwatch.StartNew();
        WindowValidationInput.WaitUntil(
            main.Dispatcher,
            () => stopwatch.ElapsedMilliseconds >= milliseconds,
            milliseconds + 2000);
    }

    private static void VerifySuccessFade(
        MainWindow main,
        TextBlock status,
        string expectedAfter,
        string label,
        ICollection<string> failures)
    {
        var stopwatch = Stopwatch.StartNew();
        var midframe = WindowValidationInput.WaitUntil(main.Dispatcher,
            () => status.HasAnimatedProperties && status.Opacity > 0 && status.Opacity < 1,
            1000);
        var completed = WindowValidationInput.WaitUntil(main.Dispatcher,
            () => status.Text == expectedAfter && status.Opacity == 1 && !status.HasAnimatedProperties,
            2000);
        Check(midframe && completed,
            $"{label} 成功消息应经 200ms 淡出后恢复「{expectedAfter}」；midframe={midframe}, " +
            $"completed={completed}, elapsed={stopwatch.ElapsedMilliseconds}ms, text='{status.Text}', opacity={status.Opacity:0.###}", failures);
    }

    private static Border? FindCardForNote(Panel rows, string noteId)
    {
        var completion = VisualDescendants<CheckBox>(rows)
            .FirstOrDefault(box => string.Equals(box.Tag as string, noteId, StringComparison.Ordinal));
        for (var current = completion is null ? null : VisualTreeHelper.GetParent(completion);
             current is not null;
             current = VisualTreeHelper.GetParent(current))
        {
            if (current is Border card) return card;
        }

        return null;
    }

    private static bool BrushIs(Brush? brush, Color color) =>
        brush is SolidColorBrush solid && solid.Color == color;

    private static bool BrushMatchesResource(Brush? actual, FrameworkElement scope, string key) =>
        actual is SolidColorBrush actualBrush && scope.TryFindResource(key) is SolidColorBrush expected &&
        actualBrush.Color == expected.Color;

    private static void SettleFloating(FloatingWindow floating)
    {
        for (var pass = 0; pass < 2; pass++)
        {
            WindowValidationInput.Pump(floating.Dispatcher);
            floating.UpdateLayout();
        }
    }

    private static void CreateTag(
        MainWindow main,
        DesktopWorkspace workspace,
        TextBox input,
        Button create,
        string name,
        string expectedColor,
        ICollection<string> failures)
    {
        input.Text = name;
        // 经实际按钮完成指针手势，避免色板上一次点击的悬停轮廓混入静止态单选检查。
        Check(WindowValidationInput.ClickForFocusValidation(create),
            $"新建 {name} 时指针应能聚焦并激活新建按钮", failures);
        SettleLayout(main);
        var tag = workspace.Snapshot.Settings.Tags.SingleOrDefault(item => item.Name == name);
        Check(tag is not null && ColorsEqual(tag.Color, expectedColor) && input.Text.Length == 0,
            $"新建 {name} 应持久化所选 {expectedColor} 并清空名称，actual={tag?.Color ?? "missing"}", failures);
    }

    private static void CheckSwatch(
        Border? swatch,
        string? expectedColor,
        string label,
        ICollection<string> failures)
    {
        Check(swatch is not null &&
              Math.Abs(swatch.Width - 10) <= 0.01 && Math.Abs(swatch.Height - 10) <= 0.01 &&
              swatch.BorderThickness == new Thickness(1) && swatch.CornerRadius.TopLeft > 0 &&
              swatch.Background is SolidColorBrush background && ColorsEqual(background.Color, expectedColor),
            $"{label} 应展示 10x10 DIP、1 DIP 暖边的圆角色块", failures);
    }

    private static bool ColorsEqual(object? actual, string? expected)
    {
        if (string.IsNullOrWhiteSpace(expected)) return actual is null;
        var expectedColor = ParseColor(expected);
        return actual switch
        {
            Color color => color == expectedColor,
            string text => TryColor(text, out var color) && color == expectedColor,
            _ => false
        };
    }

    private static Color ParseColor(string value) =>
        TryColor(value, out var color) ? color : throw new InvalidOperationException($"非法夹具颜色 {value}");

    private static bool TryColor(string value, out Color color)
    {
        try
        {
            color = (Color)ColorConverter.ConvertFromString(value);
            return true;
        }
        catch (FormatException)
        {
            color = default;
            return false;
        }
    }

    private static T Required<T>(FrameworkElement window, string name) where T : class =>
        window.FindName(name) as T ?? throw new InvalidOperationException($"#364 窗口缺少 {name}（{typeof(T).Name}）");

    private static IEnumerable<T> LogicalDescendants<T>(DependencyObject? root) where T : DependencyObject
    {
        if (root is null) yield break;
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is T match) yield return match;
            if (child is DependencyObject dependencyChild)
            {
                foreach (var descendant in LogicalDescendants<T>(dependencyChild)) yield return descendant;
            }
        }
    }

    private static void Check(bool condition, string label, ICollection<string> failures)
    {
        if (!condition) failures.Add(label);
    }
}
