using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MinminCountdown.Core;

namespace MinminCountdown;

// #428：标签管理弹层的列表重建、行内改名/改色/删除与新建标签的状态独占控制器。
internal sealed class MainTagManagerController
{
    private static readonly (string BrushKey, string Name)[] DefaultTagColorPalette =
    [
        ("TagBrush", "暖白色"),
        ("TagPalettePeachBrush", "蜜桃色"),
        ("TagPaletteNoteYellowBrush", "便签黄色"),
        ("TagPaletteCoralBrush", "珊瑚色")
    ];

    private static readonly string[] DefaultTagColorBrushKeys =
        DefaultTagColorPalette.Select(static item => item.BrushKey).ToArray();

    private readonly Window _owner;
    private readonly FrameworkElement _resourceScope;
    private readonly DesktopWorkspace _desktopWorkspace;
    private readonly MainFooterFeedbackUndoController _footer;
    private readonly Popup _tagManagerPopup;
    private readonly Button _tagManagerButton;
    private readonly TextBox _newTagInput;
    private readonly Button _createTagButton;
    private readonly Panel _tagManagerRows;
    private readonly TextBlock _tagManagerMessage;
    private readonly RadioButton[] _newTagColorRadios;
    private readonly List<TagManagerRowState> _tagManagerRowStates = [];
    private string? _tagManagerRenderSignature;
    private bool _committingTagRename;
    private bool _restoringTagRenameFocus;
    private bool _suppressTagRenameOnClose;
    private bool _deletingTagInProgress;
    private string? _pendingDeleteTagId;
    private string _newTagErrorMessage = string.Empty;

    internal MainTagManagerController(
        Window owner,
        FrameworkElement resourceScope,
        DesktopWorkspace desktopWorkspace,
        MainFooterFeedbackUndoController footer,
        Popup tagManagerPopup,
        Button tagManagerButton,
        TextBox newTagInput,
        Button createTagButton,
        Panel tagManagerRows,
        TextBlock tagManagerMessage,
        RadioButton[] newTagColorRadios,
        ScrollViewer scrollHost,
        FrameworkElement commandBarZone)
    {
        _owner = owner;
        _resourceScope = resourceScope;
        _desktopWorkspace = desktopWorkspace;
        _footer = footer;
        _tagManagerPopup = tagManagerPopup;
        _tagManagerButton = tagManagerButton;
        _newTagInput = newTagInput;
        _createTagButton = createTagButton;
        _tagManagerRows = tagManagerRows;
        _tagManagerMessage = tagManagerMessage;
        _newTagColorRadios = newTagColorRadios;

        OverlaySurfaceMaterial.Apply(_tagManagerPopup);
        PopupFocusLifecycle.Attach(_tagManagerPopup, _tagManagerButton, () => _newTagInput, DiscardPendingEdits);
        PopupFocusLifecycle.ClipToCanvas(_tagManagerPopup, scrollHost, commandBarZone);

        MainShortcutInput.BindKeyboardAwareClick(_tagManagerButton, immediate =>
        {
            Render();
            PopupMotionBehavior.ToggleWithMode(_tagManagerPopup, immediate);
        });
        _tagManagerPopup.Opened += (_, _) =>
        {
            _suppressTagRenameOnClose = false;
            _pendingDeleteTagId = null;
            SelectDefaultNewTagColor();
        };
        _tagManagerPopup.Closed += (_, _) =>
        {
            _suppressTagRenameOnClose = false;
            _pendingDeleteTagId = null;
            ClearNewTagError();
            ResetTagManagerRowsToPersistedState();
        };
        _newTagInput.TextChanged += (_, _) => ClearNewTagError();
        foreach (var radio in _newTagColorRadios)
        {
            radio.KeyDown += OnNewTagColorKeyDown;
        }

        _createTagButton.Click += (_, _) => CreateTag(_newTagInput.Text, null);
        MainShortcutInput.AttachSingleLineSubmit(
            _newTagInput,
            () => CreateTag(_newTagInput.Text, null),
            () => _owner.IsEnabled && _tagManagerPopup.IsOpen);
    }

    internal static IReadOnlyList<string> DefaultTagColors =>
        DefaultTagColorBrushKeys.Select(ApplicationTheme.DayHexFor).ToArray();

    internal static string BuildTagRenderSignature(IReadOnlyList<TagRecord> tags) =>
        string.Create(CultureInfo.InvariantCulture, $"{tags.Count}|") +
        string.Join(
            "|",
            tags.Select(static tag => string.Create(
                CultureInfo.InvariantCulture,
                $"{tag.Id.Length}:{tag.Id}/{tag.Name.Length}:{tag.Name}/{tag.Color?.Length ?? -1}:{tag.Color}")));

    internal bool IsPopupOpen => _tagManagerPopup.IsOpen;

    internal void OpenImmediate()
    {
        Render();
        PopupMotionBehavior.Open(_tagManagerPopup, immediate: true);
    }

    internal Dictionary<string, string> BuildColorNameLookup() =>
        _newTagColorRadios.ToDictionary(
            radio => ApplicationTheme.DayHexFor((string)radio.Tag),
            radio => AutomationProperties.GetName(radio),
            StringComparer.OrdinalIgnoreCase);

    internal void CreateTagFromSelector(object? sender, string name)
    {
        if (CreateTag(name, sender as TagSelector) is { } tag && sender is TagSelector selector)
        {
            selector.SelectedTagIds.Add(tag.Id);
            selector.SetSelection(selector.SelectedTagIds);
        }
    }

    internal void Render()
    {
        var tags = _desktopWorkspace.Snapshot.Settings.Tags;
        var tagSignature = BuildTagRenderSignature(tags);
        if (string.Equals(tagSignature, _tagManagerRenderSignature, StringComparison.Ordinal))
        {
            return;
        }

        _tagManagerRenderSignature = tagSignature;
        foreach (var previous in _tagManagerRowStates)
        {
            previous.Detached = true;
        }

        _tagManagerRowStates.Clear();
        _tagManagerRows.Children.Clear();
        foreach (var tag in tags)
        {
            var tagId = tag.Id;
            var name = UiAccessibility.Name(
                new TextBox { Text = tag.Name, MaxLength = 30 },
                $"标签名称 {tag.Name}");
            var delete = InlineActionButton.Create(
                _owner, InlineActionSurface.TagManager, InlineActionIntent.Delete, tag.Id, $"删除标签 {tag.Name}");
            var rowError = new TextBlock
            {
                Margin = new Thickness(0, SpacingTokens.Resolve(_owner, SpacingTokens.Unit), 0, 0),
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed
            };
            rowError.SetResourceReference(TextBlock.FontSizeProperty, "TypeCaptionFontSize");
            rowError.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
            UiAccessibility.MarkLive(rowError);

            var swatch = TagColorSwatch.Create(_owner, tag, "TagManagerColorSwatch");
            var currentColorName = DescribeTagColorName(tag.Color);
            var colorButtonStyle = _resourceScope.TryFindResource("MainTagRowSwatchButton") as Style
                ?? throw new ResourceReferenceKeyNotFoundException("未找到“MainTagRowSwatchButton”资源。", "MainTagRowSwatchButton");
            var colorButton = UiAccessibility.Name(
                new Button
                {
                    Content = swatch,
                    Style = colorButtonStyle,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center
                },
                $"更改标签 {tag.Name} 颜色");
            AutomationProperties.SetHelpText(colorButton, $"当前颜色：{currentColorName}，按回车或点击展开色板");

            var colorChoiceStyle = _resourceScope.TryFindResource("MainTagColorChoiceToggle") as Style
                ?? throw new ResourceReferenceKeyNotFoundException("未找到“MainTagColorChoiceToggle”资源。", "MainTagColorChoiceToggle");
            var colorPalettePanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(30, 6, 0, 2),
                Visibility = Visibility.Collapsed
            };
            var paletteCaption = new TextBlock
            {
                Text = $"颜色 · {currentColorName}",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            paletteCaption.SetResourceReference(TextBlock.FontSizeProperty, "TypeCaptionFontSize");
            paletteCaption.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            colorPalettePanel.Children.Add(paletteCaption);

            var colorChoices = new List<ToggleButton>(DefaultTagColorPalette.Length);
            var colorHexes = new List<string>(DefaultTagColorPalette.Length);
            foreach (var (brushKey, colorName) in DefaultTagColorPalette)
            {
                var hex = ApplicationTheme.DayHexFor(brushKey);
                var choice = UiAccessibility.Name(
                    new ToggleButton
                    {
                        Style = colorChoiceStyle,
                        Background = TagColorSwatch.TryParseBrush(hex),
                        IsChecked = !string.IsNullOrWhiteSpace(tag.Color) && TagColorsEqual(tag.Color, hex),
                        Tag = hex
                    },
                    $"将标签 {tag.Name} 设为{colorName}");
                colorChoices.Add(choice);
                colorHexes.Add(hex);
                colorPalettePanel.Children.Add(choice);
            }

            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetRow(colorButton, 0);
            Grid.SetColumn(colorButton, 0);
            Grid.SetRow(name, 0);
            Grid.SetColumn(name, 1);
            Grid.SetRow(delete, 0);
            Grid.SetColumn(delete, 2);
            Grid.SetRow(rowError, 1);
            Grid.SetColumn(rowError, 0);
            Grid.SetColumnSpan(rowError, 3);
            Grid.SetRow(colorPalettePanel, 2);
            Grid.SetColumn(colorPalettePanel, 0);
            Grid.SetColumnSpan(colorPalettePanel, 3);
            row.Children.Add(colorButton);
            row.Children.Add(name);
            row.Children.Add(delete);
            row.Children.Add(rowError);
            row.Children.Add(colorPalettePanel);

            var entry = new TagManagerRowState(
                tagId,
                row,
                colorButton,
                name,
                delete,
                rowError,
                colorPalettePanel,
                colorChoices.ToArray());
            _tagManagerRowStates.Add(entry);
            _tagManagerRows.Children.Add(row);

            colorButton.Click += (_, _) =>
            {
                if (entry.Detached)
                {
                    return;
                }

                var willOpen = entry.ColorPalettePanel.Visibility != Visibility.Visible;
                foreach (var other in _tagManagerRowStates)
                {
                    if (!other.Detached)
                    {
                        other.ColorPalettePanel.Visibility = Visibility.Collapsed;
                    }
                }

                entry.ColorPalettePanel.Visibility = willOpen ? Visibility.Visible : Visibility.Collapsed;
                if (willOpen)
                {
                    var targetChoice = entry.ColorChoices.FirstOrDefault(item => item.IsChecked == true)
                        ?? entry.ColorChoices[0];
                    targetChoice.Focus();
                    Keyboard.Focus(targetChoice);
                }
                else
                {
                    entry.ColorButton.Focus();
                    Keyboard.Focus(entry.ColorButton);
                }
            };

            for (var choiceIndex = 0; choiceIndex < colorChoices.Count; choiceIndex++)
            {
                var choice = colorChoices[choiceIndex];
                var chosenHex = colorHexes[choiceIndex];
                var capturedIndex = choiceIndex;
                choice.KeyDown += (_, args) =>
                {
                    if (entry.Detached)
                    {
                        return;
                    }

                    if (args.Key is Key.Left or Key.Up or Key.Right or Key.Down)
                    {
                        var delta = args.Key is Key.Left or Key.Up ? -1 : 1;
                        var next = entry.ColorChoices[(capturedIndex + delta + entry.ColorChoices.Length) % entry.ColorChoices.Length];
                        next.Focus();
                        Keyboard.Focus(next);
                        args.Handled = true;
                    }
                };
                choice.Click += (_, _) =>
                {
                    if (entry.Detached)
                    {
                        return;
                    }

                    var pointerInitiated = choice.IsMouseOver;
                    CommitTagColorChange(entry, chosenHex, pointerInitiated);
                };
            }

            name.TextChanged += (_, _) =>
            {
                if (entry.Detached)
                {
                    return;
                }

                ClearTagRowError(entry);
            };
            MainShortcutInput.AttachSingleLineSubmit(
                name,
                () => CommitTagRename(entry, blurNewFocus: null, fromEnter: true),
                () => !entry.Detached && _owner.IsEnabled && _tagManagerPopup.IsOpen);
            name.LostKeyboardFocus += (_, args) =>
            {
                if (entry.Detached ||
                    _committingTagRename ||
                    _restoringTagRenameFocus ||
                    _suppressTagRenameOnClose ||
                    _deletingTagInProgress ||
                    _pendingDeleteTagId is not null)
                {
                    return;
                }

                CommitTagRename(entry, blurNewFocus: args.NewFocus, fromEnter: false);
            };

            delete.PreviewMouseLeftButtonDown += (_, _) =>
            {
                if (!entry.Detached)
                {
                    _pendingDeleteTagId = tagId;
                }
            };
            delete.LostMouseCapture += (_, _) =>
            {
                if (string.Equals(_pendingDeleteTagId, tagId, StringComparison.OrdinalIgnoreCase))
                {
                    _pendingDeleteTagId = null;
                }
            };
            delete.Click += (_, _) =>
            {
                _pendingDeleteTagId = null;
                _deletingTagInProgress = true;
                try
                {
                    if (new ConfirmationDialog(_owner, "删除标签", "标签会从记录中解除，但记录本身不会删除。").ShowDialog() != true)
                    {
                        return;
                    }

                    var result = _desktopWorkspace.Apply(new DeleteTagChange(tagId));
                    if (result.Succeeded)
                    {
                        SelectDefaultNewTagColor();
                    }
                    else
                    {
                        _footer.SetMessage(_tagManagerMessage, result.Error, true);
                    }
                }
                finally
                {
                    _deletingTagInProgress = false;
                }
            };
        }
    }

    // #308：标签管理行按 Enter 或失焦提交改名；仅在修剪后名称确实变化时才提交，
    // 失败时错误贴在该行、保留输入并归还焦点，Esc 关闭前先放弃未提交改名。
    private void CommitTagRename(TagManagerRowState entry, IInputElement? blurNewFocus, bool fromEnter)
    {
        if (entry.Detached ||
            _committingTagRename ||
            _restoringTagRenameFocus ||
            _suppressTagRenameOnClose ||
            _deletingTagInProgress)
        {
            return;
        }

        var currentTag = _desktopWorkspace.Snapshot.Settings.Tags.FirstOrDefault(
            item => string.Equals(item.Id, entry.TagId, StringComparison.OrdinalIgnoreCase));
        if (currentTag is null)
        {
            return;
        }

        var trimmed = entry.Input.Text.Trim();
        if (string.Equals(trimmed, currentTag.Name, StringComparison.Ordinal))
        {
            if (!string.Equals(entry.Input.Text, currentTag.Name, StringComparison.Ordinal))
            {
                entry.Input.Text = currentTag.Name;
                if (fromEnter)
                {
                    entry.Input.CaretIndex = entry.Input.Text.Length;
                }
            }

            ClearTagRowError(entry);
            return;
        }

        var focusTarget = fromEnter
            ? new TagManagerFocusTarget(entry.TagId, TagManagerRowControlKind.Input, PointerInitiated: false)
            : ResolveTagManagerFocusTarget(blurNewFocus);

        DesktopWorkspaceChangeResult result;
        _committingTagRename = true;
        try
        {
            result = _desktopWorkspace.Apply(new RenameTagChange(currentTag.Id, trimmed, currentTag.Color));
        }
        finally
        {
            _committingTagRename = false;
        }

        if (result.Succeeded)
        {
            UiAccessibility.Announce(_tagManagerMessage, string.Empty);
            if (focusTarget is not null &&
                _tagManagerPopup.IsOpen &&
                !PopupMotionBehavior.IsClosing(_tagManagerPopup) &&
                !_suppressTagRenameOnClose)
            {
                RestoreTagManagerFocusAfterRebuild(focusTarget);
            }

            return;
        }

        ShowTagRowError(entry, result.Error);
        if (_tagManagerPopup.IsOpen &&
            !PopupMotionBehavior.IsClosing(_tagManagerPopup) &&
            !_suppressTagRenameOnClose)
        {
            RestoreTagRenameInputFocus(entry);
        }
    }

    private TagManagerFocusTarget? ResolveTagManagerFocusTarget(IInputElement? target)
    {
        if (target is null)
        {
            return null;
        }

        var pointerInitiated = target is UIElement uiElement &&
                               uiElement.IsMouseOver &&
                               Mouse.LeftButton == MouseButtonState.Pressed;
        foreach (var candidate in _tagManagerRowStates)
        {
            if (ReferenceEquals(target, candidate.ColorButton))
            {
                return new TagManagerFocusTarget(candidate.TagId, TagManagerRowControlKind.ColorButton, pointerInitiated);
            }

            if (ReferenceEquals(target, candidate.Input))
            {
                return new TagManagerFocusTarget(candidate.TagId, TagManagerRowControlKind.Input, pointerInitiated);
            }

            if (ReferenceEquals(target, candidate.DeleteButton))
            {
                return new TagManagerFocusTarget(candidate.TagId, TagManagerRowControlKind.DeleteButton, pointerInitiated);
            }
        }

        return null;
    }

    private void CommitTagColorChange(TagManagerRowState entry, string chosenHex, bool pointerInitiated)
    {
        if (entry.Detached ||
            _committingTagRename ||
            _restoringTagRenameFocus ||
            _suppressTagRenameOnClose ||
            _deletingTagInProgress)
        {
            return;
        }

        var currentTag = _desktopWorkspace.Snapshot.Settings.Tags.FirstOrDefault(
            item => string.Equals(item.Id, entry.TagId, StringComparison.OrdinalIgnoreCase));
        if (currentTag is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(currentTag.Color) && TagColorsEqual(currentTag.Color, chosenHex))
        {
            SyncRowColorChoiceChecks(entry, currentTag.Color);
            entry.ColorPalettePanel.Visibility = Visibility.Collapsed;
            ClearTagRowError(entry);
            if (pointerInitiated)
            {
                KeyboardFocusPolicy.FocusFromPointer(entry.ColorButton);
            }
            else
            {
                entry.ColorButton.Focus();
                Keyboard.Focus(entry.ColorButton);
            }

            return;
        }

        var focusTarget = new TagManagerFocusTarget(entry.TagId, TagManagerRowControlKind.ColorButton, pointerInitiated);
        DesktopWorkspaceChangeResult result;
        _committingTagRename = true;
        try
        {
            result = _desktopWorkspace.Apply(new RenameTagChange(currentTag.Id, currentTag.Name, chosenHex));
        }
        finally
        {
            _committingTagRename = false;
        }

        if (result.Succeeded)
        {
            UiAccessibility.Announce(_tagManagerMessage, string.Empty);
            if (_tagManagerPopup.IsOpen &&
                !PopupMotionBehavior.IsClosing(_tagManagerPopup) &&
                !_suppressTagRenameOnClose)
            {
                RestoreTagManagerFocusAfterRebuild(focusTarget);
            }

            return;
        }

        SyncRowColorChoiceChecks(entry, currentTag.Color);
        ShowTagRowError(entry, result.Error);
    }

    private static void SyncRowColorChoiceChecks(TagManagerRowState entry, string? persistedColor)
    {
        foreach (var choice in entry.ColorChoices)
        {
            var hex = choice.Tag as string;
            choice.IsChecked = !string.IsNullOrWhiteSpace(persistedColor) && TagColorsEqual(persistedColor, hex);
        }
    }

    private void RestoreTagManagerFocusAfterRebuild(TagManagerFocusTarget focusTarget)
    {
        var rebuilt = _tagManagerRowStates.FirstOrDefault(
            item => string.Equals(item.TagId, focusTarget.TagId, StringComparison.OrdinalIgnoreCase));
        if (rebuilt is null)
        {
            return;
        }

        Control targetControl = focusTarget.Kind switch
        {
            TagManagerRowControlKind.ColorButton => rebuilt.ColorButton,
            TagManagerRowControlKind.Input => rebuilt.Input,
            _ => rebuilt.DeleteButton
        };
        _restoringTagRenameFocus = true;
        try
        {
            if (focusTarget.PointerInitiated)
            {
                KeyboardFocusPolicy.FocusFromPointer(targetControl);
            }
            else
            {
                targetControl.Focus();
                Keyboard.Focus(targetControl);
            }

            if (targetControl is TextBox textBox)
            {
                textBox.CaretIndex = textBox.Text.Length;
            }
        }
        finally
        {
            _restoringTagRenameFocus = false;
        }
    }

    private void RestoreTagRenameInputFocus(TagManagerRowState entry)
    {
        _restoringTagRenameFocus = true;
        try
        {
            entry.Input.Focus();
            Keyboard.Focus(entry.Input);
            entry.Input.CaretIndex = entry.Input.Text.Length;
            entry.Row.BringIntoView();
        }
        finally
        {
            _restoringTagRenameFocus = false;
        }
    }

    private void ShowTagRowError(TagManagerRowState entry, string message)
    {
        ClearNewTagError();
        UiAccessibility.Announce(_tagManagerMessage, string.Empty);
        MainFooterFeedbackUndoController.SetFieldError(entry.ErrorText, message);
        AutomationProperties.SetHelpText(entry.Input, message);
        InputErrorState.SetHasError(entry.Input, !string.IsNullOrWhiteSpace(message));
    }

    private static void ClearTagRowError(TagManagerRowState entry)
    {
        var previousMessage = entry.ErrorText.Text;
        if (string.IsNullOrEmpty(previousMessage) &&
            entry.ErrorText.Visibility != Visibility.Visible &&
            !InputErrorState.GetHasError(entry.Input))
        {
            return;
        }

        MainFooterFeedbackUndoController.SetFieldError(entry.ErrorText, string.Empty);
        InputErrorState.SetHasError(entry.Input, false);
        if (!string.IsNullOrEmpty(previousMessage) &&
            string.Equals(
                AutomationProperties.GetHelpText(entry.Input),
                previousMessage,
                StringComparison.Ordinal))
        {
            AutomationProperties.SetHelpText(entry.Input, string.Empty);
        }
    }

    private void DiscardPendingEdits()
    {
        _suppressTagRenameOnClose = true;
        _pendingDeleteTagId = null;
        ClearNewTagError();
        ResetTagManagerRowsToPersistedState();
    }

    private void ResetTagManagerRowsToPersistedState()
    {
        var tagsById = _desktopWorkspace.Snapshot.Settings.Tags
            .ToDictionary(tag => tag.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in _tagManagerRowStates)
        {
            if (entry.Detached)
            {
                continue;
            }

            if (tagsById.TryGetValue(entry.TagId, out var persisted))
            {
                if (!string.Equals(entry.Input.Text, persisted.Name, StringComparison.Ordinal))
                {
                    entry.Input.Text = persisted.Name;
                }

                SyncRowColorChoiceChecks(entry, persisted.Color);
            }

            entry.ColorPalettePanel.Visibility = Visibility.Collapsed;
            ClearTagRowError(entry);
        }
    }

    private void OnNewTagColorKeyDown(object? sender, KeyEventArgs args)
    {
        if (sender is not RadioButton { IsEnabled: true } source)
        {
            return;
        }

        if (args.Key is Key.Enter or Key.Space)
        {
            source.IsChecked = true;
            args.Handled = true;
            return;
        }

        if (args.Key is not (Key.Left or Key.Up or Key.Right or Key.Down))
        {
            return;
        }

        var current = Array.IndexOf(_newTagColorRadios, source);
        if (current < 0) return;
        var direction = args.Key is Key.Left or Key.Up ? -1 : 1;
        var target = _newTagColorRadios[(current + direction + _newTagColorRadios.Length) % _newTagColorRadios.Length];
        target.IsChecked = true;
        target.Focus();
        Keyboard.Focus(target);
        args.Handled = true;
    }

    private void SelectDefaultNewTagColor()
    {
        var selected = _desktopWorkspace.Snapshot.Settings.Tags.Count % _newTagColorRadios.Length;
        for (var index = 0; index < _newTagColorRadios.Length; index++)
        {
            _newTagColorRadios[index].IsChecked = index == selected;
        }
    }

    private string SelectedNewTagColor()
    {
        var selected = _newTagColorRadios.FirstOrDefault(radio => radio.IsChecked == true);
        var colors = DefaultTagColors;
        return selected?.Tag is string brushKey
            ? ApplicationTheme.DayHexFor(brushKey)
            : colors[_desktopWorkspace.Snapshot.Settings.Tags.Count % colors.Count];
    }

    private TagRecord? CreateTag(string name, TagSelector? selector)
    {
        var normalized = name.Trim();
        if (normalized.Length == 0)
        {
            const string emptyMessage = "请输入标签名称。";
            if (selector is not null)
            {
                selector.ShowCreateError(emptyMessage);
            }
            else
            {
                ShowNewTagError(emptyMessage);
            }

            return null;
        }

        var colors = DefaultTagColors;
        var color = selector is null
            ? SelectedNewTagColor()
            : colors[_desktopWorkspace.Snapshot.Settings.Tags.Count % colors.Count];
        var result = _desktopWorkspace.Apply(new CreateTagChange(normalized, color));
        if (!result.Succeeded)
        {
            if (selector is not null)
            {
                selector.ShowCreateError(result.Error);
            }
            else
            {
                ShowNewTagError(result.Error);
            }

            return null;
        }

        if (selector is not null)
        {
            selector.ClearCreateError();
        }
        else
        {
            ClearNewTagError();
            _newTagInput.Clear();
            SelectDefaultNewTagColor();
            _footer.SetMessage(_tagManagerMessage, "标签已创建。", false);
        }

        return result.CreatedTag;
    }

    private void ShowNewTagError(string message)
    {
        _newTagErrorMessage = message;
        _footer.SetMessage(_tagManagerMessage, message, true);
        AutomationProperties.SetHelpText(_tagManagerMessage, message);
        AutomationProperties.SetHelpText(_newTagInput, message);
        InputErrorState.SetHasError(_newTagInput, !string.IsNullOrWhiteSpace(message));
        if (_tagManagerPopup.IsOpen)
        {
            _newTagInput.Focus();
            Keyboard.Focus(_newTagInput);
        }
    }

    private void ClearNewTagError()
    {
        var previousMessage = _newTagErrorMessage;
        var hasError = InputErrorState.GetHasError(_newTagInput);
        if (string.IsNullOrEmpty(previousMessage) && !hasError)
        {
            return;
        }

        _newTagErrorMessage = string.Empty;
        InputErrorState.SetHasError(_newTagInput, false);
        if (!string.IsNullOrEmpty(previousMessage) &&
            string.Equals(
                AutomationProperties.GetHelpText(_newTagInput),
                previousMessage,
                StringComparison.Ordinal))
        {
            AutomationProperties.SetHelpText(_newTagInput, string.Empty);
        }

        if (!string.IsNullOrEmpty(previousMessage) &&
            string.Equals(_tagManagerMessage.Text, previousMessage, StringComparison.Ordinal))
        {
            UiAccessibility.Announce(_tagManagerMessage, string.Empty);
            AutomationProperties.SetHelpText(_tagManagerMessage, string.Empty);
        }
    }

    private static string DescribeTagColorName(string? hex)
    {
        var effective = string.IsNullOrWhiteSpace(hex)
            ? ApplicationTheme.DayHexFor("TagBrush")
            : hex.Trim();
        foreach (var (brushKey, name) in DefaultTagColorPalette)
        {
            if (TagColorsEqual(effective, ApplicationTheme.DayHexFor(brushKey)))
            {
                return name;
            }
        }

        return effective;
    }

    private static bool TagColorsEqual(string? leftHex, string? rightHex)
    {
        if (string.IsNullOrWhiteSpace(leftHex) || string.IsNullOrWhiteSpace(rightHex))
        {
            return false;
        }

        try
        {
            var left = (Color)ColorConverter.ConvertFromString(leftHex.Trim());
            var right = (Color)ColorConverter.ConvertFromString(rightHex.Trim());
            return left == right;
        }
        catch (FormatException)
        {
            return string.Equals(leftHex.Trim(), rightHex.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }

    private enum TagManagerRowControlKind
    {
        ColorButton,
        Input,
        DeleteButton
    }

    private sealed record TagManagerFocusTarget(
        string TagId,
        TagManagerRowControlKind Kind,
        bool PointerInitiated);

    private sealed class TagManagerRowState
    {
        internal TagManagerRowState(
            string tagId,
            Grid row,
            Button colorButton,
            TextBox input,
            Button deleteButton,
            TextBlock errorText,
            StackPanel colorPalettePanel,
            ToggleButton[] colorChoices)
        {
            TagId = tagId;
            Row = row;
            ColorButton = colorButton;
            Input = input;
            DeleteButton = deleteButton;
            ErrorText = errorText;
            ColorPalettePanel = colorPalettePanel;
            ColorChoices = colorChoices;
        }

        internal string TagId { get; }
        internal Grid Row { get; }
        internal Button ColorButton { get; }
        internal TextBox Input { get; }
        internal Button DeleteButton { get; }
        internal TextBlock ErrorText { get; }
        internal StackPanel ColorPalettePanel { get; }
        internal ToggleButton[] ColorChoices { get; }
        internal bool Detached { get; set; }
    }
}
