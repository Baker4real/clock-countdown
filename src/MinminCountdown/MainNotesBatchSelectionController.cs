using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MinminCountdown.Core;

namespace MinminCountdown;

// #428：便签批量多选（范围锚点、视觉高亮、纸张光泽同步、批量完成/删除与取消选择）的状态独占控制器。
internal sealed class MainNotesBatchSelectionController
{
    private readonly Window _owner;
    private readonly DesktopWorkspace _desktopWorkspace;
    private readonly MainFooterFeedbackUndoController _footer;
    private readonly FrameworkElement _batchActionsBanner;
    private readonly TextBlock _selectedNotesCount;
    private readonly Button _completeSelectedNotesButton;
    private readonly Button _deleteSelectedNotesButton;
    private readonly Button _clearSelectedNotesButton;
    private readonly ToggleButton _completedNotesSegment;
    private readonly FrameworkElement _notesListRegion;
    private readonly Panel _activeNoteRows;
    private readonly Panel _completedNoteRows;
    private readonly TextBlock _statusText;
    private readonly Func<IEnumerable<Border>> _getNoteRows;
    private readonly Func<string?> _getReminderSourceNoteId;
    private readonly Action _clearReminderSourceNote;
    private readonly Func<bool, string?, bool> _isDateSectionCollapsed;
    private readonly Func<bool> _isShortcutScopeSafe;

    private readonly HashSet<string> _selectedNoteIds = new(StringComparer.OrdinalIgnoreCase);
    private string? _noteSelectionAnchor;
    private bool _clearNoteSelectionPointerInitiated;
    private bool _displayedCompletedNotes;
    private bool _committingNoteBatch;

    internal MainNotesBatchSelectionController(
        Window owner,
        DesktopWorkspace desktopWorkspace,
        MainFooterFeedbackUndoController footer,
        FrameworkElement batchActionsBanner,
        TextBlock selectedNotesCount,
        Button completeSelectedNotesButton,
        Button deleteSelectedNotesButton,
        Button clearSelectedNotesButton,
        ToggleButton completedNotesSegment,
        FrameworkElement notesListRegion,
        Panel activeNoteRows,
        Panel completedNoteRows,
        TextBlock statusText,
        Func<IEnumerable<Border>> getNoteRows,
        Func<string?> getReminderSourceNoteId,
        Action clearReminderSourceNote,
        Func<bool, string?, bool> isDateSectionCollapsed,
        Func<bool> isShortcutScopeSafe)
    {
        _owner = owner;
        _desktopWorkspace = desktopWorkspace;
        _footer = footer;
        _batchActionsBanner = batchActionsBanner;
        _selectedNotesCount = selectedNotesCount;
        _completeSelectedNotesButton = completeSelectedNotesButton;
        _deleteSelectedNotesButton = deleteSelectedNotesButton;
        _clearSelectedNotesButton = clearSelectedNotesButton;
        _completedNotesSegment = completedNotesSegment;
        _notesListRegion = notesListRegion;
        _activeNoteRows = activeNoteRows;
        _completedNoteRows = completedNoteRows;
        _statusText = statusText;
        _getNoteRows = getNoteRows;
        _getReminderSourceNoteId = getReminderSourceNoteId;
        _clearReminderSourceNote = clearReminderSourceNote;
        _isDateSectionCollapsed = isDateSectionCollapsed;
        _isShortcutScopeSafe = isShortcutScopeSafe;

        _clearSelectedNotesButton.PreviewMouseLeftButtonDown += (_, _) => _clearNoteSelectionPointerInitiated = true;
        _clearSelectedNotesButton.PreviewKeyDown += (_, _) => _clearNoteSelectionPointerInitiated = false;
        _clearSelectedNotesButton.LostKeyboardFocus += (_, _) => _clearNoteSelectionPointerInitiated = false;
        _clearSelectedNotesButton.Unloaded += (_, _) => _clearNoteSelectionPointerInitiated = false;
        KeyboardFocusPolicy.SuppressRepeatActivation(_completeSelectedNotesButton);
        KeyboardFocusPolicy.SuppressRepeatActivation(_deleteSelectedNotesButton);
        KeyboardFocusPolicy.SuppressRepeatActivation(_clearSelectedNotesButton);

        _batchActionsBanner.PreviewKeyDown += (_, args) =>
        {
            if (args.Handled || args.Key != Key.Escape || MainShortcutInput.ResolveModifiers(args) != ModifierKeys.None ||
                !_isShortcutScopeSafe() || _selectedNoteIds.Count == 0)
            {
                return;
            }

            args.Handled = true;
            if (!args.IsRepeat)
            {
                ClearSelection(_owner);
            }
        };
    }

    internal bool DisplayedCompletedNotes => _displayedCompletedNotes;

    internal Panel DisplayedNotesRoot => _displayedCompletedNotes ? _completedNoteRows : _activeNoteRows;

    internal bool IsSelected(string noteId) => _selectedNoteIds.Contains(noteId);

    internal void SetDisplayedCompletedNotes(bool showCompleted)
    {
        _displayedCompletedNotes = showCompleted;
        UpdateSelection();
    }

    internal void UpdateSelection(bool animateBanner = false)
    {
        var visible = VisibleNoteSelectionRows().Select(row => (string)row.Tag).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _selectedNoteIds.IntersectWith(visible);
        if (_noteSelectionAnchor is not null && !visible.Contains(_noteSelectionAnchor)) _noteSelectionAnchor = null;
        var cardPadding = (double)_owner.FindResource("SpacingCardPadding");
        var highContrast = ApplicationTheme.HighContrastEnabled;
        var reminderSourceNoteId = _getReminderSourceNoteId();
        foreach (var row in _getNoteRows())
        {
            var selected = _selectedNoteIds.Contains((string)row.Tag);
            var note = _desktopWorkspace.Snapshot.AllNotes.FirstOrDefault(item => item.Id == (string)row.Tag);
            if (note is null) continue;
            var selectionCard = (NoteSelectionCard)row;
            var isReminderSource = string.Equals(note.Id, reminderSourceNoteId, StringComparison.OrdinalIgnoreCase);
            var emphasized = selected || isReminderSource;
            selectionCard.IsSelected = selected;
            // #391：多选采用 2 DIP 暮紫轮廓并同步内缩 1 DIP Padding，保持卡内几何 0 DIP 漂移；提醒来源保持 ActiveBrush。
            row.BorderThickness = new Thickness(emphasized ? 2 : 1);
            row.Padding = new Thickness(emphasized ? cardPadding - 1 : cardPadding);
            row.SetResourceReference(Border.BorderBrushProperty, isReminderSource
                ? "ActiveBrush" : selected ? "PeachRailBrush" : selectionCard.BoundaryResource);
            row.SetResourceReference(Border.BackgroundProperty, selected ? "PeachTintBrush" : selectionCard.SurfaceResource);
            SetNotePaperSheenVisibility(row, visible: !emphasized && !highContrast);
            UiAccessibility.Name(row, isReminderSource ? $"当前提醒来源便签：{note.Text}；{(selected ? "已选择" : "未选择")}" :
                $"{(selected ? "已选择" : "未选择")}便签：{note.Text}");
        }

        HeightRevealMotion.SetExpanded(
            _batchActionsBanner,
            _selectedNoteIds.Count > 0,
            immediate: !animateBanner);
        _completeSelectedNotesButton.IsEnabled = _selectedNoteIds.Count > 0 && _completedNotesSegment.IsChecked != true;
        UiAccessibility.Announce(_selectedNotesCount, $"已选择 {_selectedNoteIds.Count} 条");
    }

    internal void SyncNotePaperSheens()
    {
        var highContrast = ApplicationTheme.HighContrastEnabled;
        foreach (var row in _getNoteRows())
        {
            var emphasized = row.BorderThickness.Left >= 1.5;
            SetNotePaperSheenVisibility(row, visible: !emphasized && !highContrast);
        }
    }

    internal void AttachRow(Border row, NoteRecord note)
    {
        row.Uid = "SelectableNoteRow";
        row.Tag = note.Id;
        row.Focusable = true;
        row.FocusVisualStyle = (Style)_owner.FindResource("MainKeyboardFocusVisual");
        row.ToolTip = "单击选择；Ctrl+单击切换选择；Shift+单击连续选择。键盘使用 Ctrl+空格、Shift+方向键。";
        KeyboardNavigation.SetIsTabStop(row, true);
        row.PreviewMouseLeftButtonDown += (_, args) =>
        {
            var source = args.OriginalSource as DependencyObject;
            while (source is not null && source != row)
            {
                if (source is ButtonBase or TextBoxBase) return;
                source = (source is Visual ? VisualTreeHelper.GetParent(source) : null)
                    ?? LogicalTreeHelper.GetParent(source);
            }

            row.Focus();
            SelectNoteRow(row, Keyboard.Modifiers, animateBanner: true);
            args.Handled = true;
        };
        row.GotKeyboardFocus += (_, _) => UpdateSelection();
        row.LostKeyboardFocus += (_, _) => UpdateSelection();
        row.PreviewKeyDown += (_, args) =>
        {
            if (args.Handled || !row.IsKeyboardFocused || !_isShortcutScopeSafe()) return;
            var modifiers = MainShortcutInput.ResolveModifiers(args);
            if (args.Key == Key.Space)
            {
                args.Handled = true;
                if (!args.IsRepeat) SelectNoteRow(row, modifiers);
            }
            else if (args.Key is Key.Down or Key.Up)
            {
                var rows = VisibleNoteSelectionRows();
                if (rows.Length == 0) return;
                var index = Math.Clamp(Array.IndexOf(rows, row) + (args.Key == Key.Down ? 1 : -1), 0, rows.Length - 1);
                if (modifiers.HasFlag(ModifierKeys.Shift) && _noteSelectionAnchor is null) _noteSelectionAnchor = note.Id;
                if (modifiers != ModifierKeys.Control) SelectNoteRow(rows[index], modifiers);
                rows[index].Focus();
                rows[index].BringIntoView();
                args.Handled = true;
            }
            else if (args.Key == Key.Escape)
            {
                args.Handled = true;
                if (!args.IsRepeat) ClearSelection(_owner);
            }
        };
    }

    internal void ClearSelection(object? sender)
    {
        var animateBanner = ReferenceEquals(sender, _clearSelectedNotesButton) && _clearNoteSelectionPointerInitiated;
        _clearNoteSelectionPointerInitiated = false;
        var hadBannerFocus = _batchActionsBanner.IsKeyboardFocusWithin;
        var restoreTargetId = _noteSelectionAnchor;
        _selectedNoteIds.Clear();
        _noteSelectionAnchor = null;
        UpdateSelection(animateBanner);
        if (hadBannerFocus)
        {
            var rows = VisibleNoteSelectionRows();
            var target = rows.FirstOrDefault(row =>
                    restoreTargetId is not null &&
                    string.Equals(row.Tag as string, restoreTargetId, StringComparison.OrdinalIgnoreCase))
                ?? rows.FirstOrDefault()
                ?? (UIElement)_notesListRegion;
            if (target.IsVisible && target.IsEnabled)
            {
                target.Focus();
                Keyboard.Focus(target);
            }
        }
    }

    internal void CompleteSelectedNotes()
    {
        if (_committingNoteBatch || _displayedCompletedNotes) return;
        var ids = _selectedNoteIds.ToArray();
        if (ids.Length == 0) return;
        _committingNoteBatch = true;
        try
        {
            var result = _desktopWorkspace.ApplyWithUndo(new SetNotesCompletionChange(ids, true), WorkspaceUndoSurface.Main);
            if (!result.Succeeded)
            {
                _footer.SetMessage(_statusText, $"完成失败：{result.Error}", true);
                return;
            }

            ClearSelection(_owner);
            _footer.FocusUndoButton();
        }
        finally
        {
            _committingNoteBatch = false;
        }
    }

    internal void DeleteSelectedNotes()
    {
        if (_committingNoteBatch) return;
        var ids = _selectedNoteIds.ToArray();
        if (ids.Length == 0) return;
        var focus = Keyboard.FocusedElement;
        _committingNoteBatch = true;
        try
        {
            if (new ConfirmationDialog(_owner, "删除所选便签", $"确定删除所选 {ids.Length} 条便签吗？{ConfirmationCopy.UndoWindowNotice}。").ShowDialog() != true)
            {
                if (focus is UIElement { IsVisible: true, IsEnabled: true } element) Keyboard.Focus(element);
                return;
            }

            var result = _desktopWorkspace.ApplyWithUndo(new DeleteNotesChange(ids), WorkspaceUndoSurface.Main);
            if (!result.Succeeded)
            {
                _footer.SetMessage(_statusText, $"删除失败：{result.Error}", true);
                if (focus is UIElement { IsVisible: true, IsEnabled: true } element) Keyboard.Focus(element);
                return;
            }

            ClearSelection(_owner);
            _footer.FocusUndoButton();
        }
        finally
        {
            _committingNoteBatch = false;
        }
    }

    private Border[] VisibleNoteSelectionRows() =>
        _getNoteRows().Where(row =>
        {
            if (!row.IsVisible || row.Tag is not string id) return false;
            var note = _desktopWorkspace.Snapshot.AllNotes.FirstOrDefault(item => item.Id == id);
            if (note is null) return false;
            if (id == _getReminderSourceNoteId()) return true;
            return note.IsCompleted == _displayedCompletedNotes &&
                !_isDateSectionCollapsed(note.IsCompleted, note.Date);
        }).ToArray();

    private void SelectNoteRow(Border row, ModifierKeys modifiers, bool animateBanner = false)
    {
        if (_getReminderSourceNoteId() is not null)
        {
            _clearReminderSourceNote();
        }

        var id = (string)row.Tag;
        var rows = VisibleNoteSelectionRows();
        if (modifiers.HasFlag(ModifierKeys.Shift) && _noteSelectionAnchor is not null)
        {
            var anchor = Array.FindIndex(rows, item => (string)item.Tag == _noteSelectionAnchor);
            var target = Array.IndexOf(rows, row);
            if (anchor < 0 || target < 0) return;
            if (!modifiers.HasFlag(ModifierKeys.Control)) _selectedNoteIds.Clear();
            for (var index = Math.Min(anchor, target); index <= Math.Max(anchor, target); index++)
                _selectedNoteIds.Add((string)rows[index].Tag);
        }
        else
        {
            if (!modifiers.HasFlag(ModifierKeys.Control)) _selectedNoteIds.Clear();
            if (!_selectedNoteIds.Add(id) && modifiers.HasFlag(ModifierKeys.Control)) _selectedNoteIds.Remove(id);
            _noteSelectionAnchor = id;
        }

        UpdateSelection(animateBanner);
    }

    private static void SetNotePaperSheenVisibility(Border row, bool visible)
    {
        if (row.Child is Grid layout)
        {
            foreach (var child in layout.Children)
            {
                if (child is Border border && string.Equals(border.Uid, "NotePaperSheen", StringComparison.Ordinal))
                {
                    border.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                    break;
                }
            }
        }
    }
}
