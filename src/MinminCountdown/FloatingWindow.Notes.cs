using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MinminCountdown.Core;
using WpfPath = System.Windows.Shapes.Path;

namespace MinminCountdown;

public sealed partial class FloatingWindow
{
    // #387：暮蓝海岸便签纸面宽 272 DIP（x=124..396，严格居中于 520 外壳中轴 x=260），
    // 左右各保留 36×36 DIP 勾选与“…”触发器（#143），正文列 198 DIP（内缩 4+4 后可用 190 DIP），
    // 避开两侧玩偶与花瓣，右侧留出 10 DIP 滚动条与净间隙（100%/125%/150% DPI 零裁切）。
    private const double CalendarIndexNoteCardWidth = 272;
    private const double CalendarIndexDateStripHeight = 18;
    private const double CalendarIndexDateStripBodyGap = 4;
    private const double CalendarIndexCardVerticalInset = 9;
    private const double CalendarIndexBodyInset = 4;
    private const double CalendarIndexOverflowMenuWidth = 36;
    private const double CalendarIndexCheckboxSlotWidth = 36;

    internal static readonly DependencyProperty IsNoteCardDateStampProperty =
        DependencyProperty.RegisterAttached(
            "IsNoteCardDateStamp",
            typeof(bool),
            typeof(FloatingWindow),
            new PropertyMetadata(false));

    internal static bool IsNoteCardDateStamp(Border border) =>
        (bool)border.GetValue(IsNoteCardDateStampProperty);

    // DESIGN §2 日期印记 pastel 轮换：粉 → 蓝 → 绿，按列表顺序循环。
    private static readonly string[][] CalendarIndexStampPalette =
    [
        ["StampPinkBrush", "StampPinkTextBrush"],
        ["StampBlueBrush", "StampBlueTextBrush"],
        ["StampGreenBrush", "StampGreenTextBrush"]
    ];

    // #149：当前渲染批次内每张便签卡的日期印记粘性位移入口（RenderRows 重建时清空重填）。
    private readonly List<FloatingDateStampStickyEntry> _noteDateStampStickyEntries = new();

    // #319：单一懒创建并跨卡复用的原生 ContextMenu，避免每张便签卡预创建弹层与按钮。
    private MotionContextMenu? _noteOverflowMenu;
    private MenuItem? _noteOverflowEditItem;
    private MenuItem? _noteOverflowDeleteItem;
    private NoteRecord? _activeOverflowNote;
    private Button? _activeOverflowTrigger;
    private bool _overflowOpenedByPointer;
    private bool _overflowEscapeClosePending;
    private bool _overflowFocusRestoredForCurrentOpen;
    private bool _reopeningNoteOverflowMenu;

    private bool IsNoteOverflowMenuOpen =>
        _noteOverflowMenu is { IsOpen: true };

    private bool IsNoteOverflowMenuOpenFor(Button trigger) =>
        _noteOverflowMenu is { IsOpen: true } &&
        ReferenceEquals(_activeOverflowTrigger, trigger);

    private bool IsNoteOverflowMenuActivelyOpenFor(Button trigger) =>
        IsNoteOverflowMenuOpenFor(trigger) &&
        !PopupMotionBehavior.IsContextMenuClosing(_noteOverflowMenu);

    internal sealed record FloatingDateStampStickyEntry(
        Border Card,
        Border StampBorder,
        Border StampGuard,
        TranslateTransform Translate,
        StackPanel Body,
        CheckBox Completion,
        Button More);

    private FrameworkElement BuildCalendarIndexNoteCard(
        NoteRecord note,
        DateTimeOffset nowUtc,
        int rowIndex,
        string? searchTerm = null)
    {
        var noteError = new TextBlock
        {
            FontSize = (double)FindResource("TypeCaptionFontSize"),
            LineHeight = 18,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            Margin = new Thickness(0, 5, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };
        noteError.SetResourceReference(TextBlock.ForegroundProperty, "DuskDangerBrush");
        UiAccessibility.MarkLive(noteError);

        var completion = UiAccessibility.Name(
            new CheckBox
            {
                Tag = note.Id,
                Style = (Style)FindResource("CompletionCheckBox"),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Height = CalendarIndexCheckboxSlotWidth,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, CalendarIndexCardVerticalInset, 0, 0),
                RenderTransform = new TranslateTransform()
            },
            $"完成便签 {note.Text}");
        completion.SetResourceReference(Control.ForegroundProperty, "DuskInkBrush");
        completion.SetValue(NoteControlRoleProperty, NoteControlRoleCompletion);
        if (_noteCardErrors.TryGetValue(note.Id, out var savedError))
        {
            SetNoteCardError(noteError, completion, savedError);
        }

        var keyboardInitiated = false;
        completion.PreviewMouseLeftButtonDown += (_, _) => keyboardInitiated = false;
        completion.LostKeyboardFocus += (_, _) => keyboardInitiated = false;
        completion.Unloaded += (_, _) => keyboardInitiated = false;
        completion.PreviewKeyDown += (_, args) =>
        {
            if (args.Handled || args.Key is not (Key.Space or Key.Enter) ||
                MainShortcutInput.ResolveModifiers(args) != ModifierKeys.None)
            {
                return;
            }

            if (args.IsRepeat)
            {
                args.Handled = true;
                return;
            }

            keyboardInitiated = true;
            if (args.Key == Key.Enter)
            {
                args.Handled = true;
                completion.IsChecked = !(completion.IsChecked == true);
            }
        };
        completion.Checked += (_, _) =>
        {
            var immediateKeyboard = keyboardInitiated;
            keyboardInitiated = false;
            if (_committingNoteCompletion)
            {
                return;
            }

            var current = _desktopWorkspace.Snapshot.Settings.Notes.FirstOrDefault(item =>
                string.Equals(item.Id, note.Id, StringComparison.OrdinalIgnoreCase));
            if (current is null || current.IsCompleted)
            {
                return;
            }

            _committingNoteCompletion = true;
            try
            {
                var card = _noteDateStampStickyEntries.Select(entry => entry.Card)
                    .FirstOrDefault(candidate => candidate.Child is Grid grid && grid.Children.Contains(completion));
                var exit = !immediateKeyboard
                    ? NoteCompletionExit.Capture(card, FloatingBodyScroller, completion)
                    : null;
                var result = _desktopWorkspace.ApplyWithUndo(
                    new SetNoteCompletionChange(note.Id, true),
                    WorkspaceUndoSurface.Floating);
                if (!result.Succeeded)
                {
                    exit?.Dispose();
                    completion.IsChecked = false;
                    const string error = "保存失败，便签仍在。请重试。";
                    _noteCardErrors[note.Id] = error;
                    SetNoteCardError(noteError, completion, error);
                    SetNoteMessage(error);
                    completion.Focus();
                }
                else
                {
                    _noteCompletionExit = exit;
                    exit?.Start();
                    var previousError = noteError.Text;
                    _noteCardErrors.Remove(note.Id);
                    SetNoteCardError(noteError, completion, string.Empty);
                    if (string.Equals(FloatingNoteMessage.Text, previousError, StringComparison.Ordinal))
                    {
                        SetNoteMessage(string.Empty);
                    }
                }
            }
            finally
            {
                _committingNoteCompletion = false;
            }
        };

        var body = new StackPanel
        {
            Margin = new Thickness(
                CalendarIndexBodyInset,
                CalendarIndexCardVerticalInset + CalendarIndexDateStripHeight + CalendarIndexDateStripBodyGap,
                CalendarIndexBodyInset,
                CalendarIndexCardVerticalInset)
        };
        var noteText = new TextBlock
        {
            FontSize = (double)FindResource("TypeCaptionFontSize"),
            LineHeight = 18,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            TextWrapping = TextWrapping.Wrap
        };
        noteText.SetResourceReference(TextBlock.ForegroundProperty, "DuskInkBrush");
        PopulateNoteBodyInlines(noteText, note.Text, searchTerm);
        body.Children.Add(noteText);

        var reminderSummary = NoteReminderSummary(_desktopWorkspace.Snapshot.Settings, note, nowUtc);
        if (reminderSummary.Length != 0)
        {
            var reminderText = new TextBlock
            {
                Text = reminderSummary,
                Margin = new Thickness(0, 4, 0, 0),
                FontSize = (double)FindResource("TypeCaptionFontSize"),
                LineHeight = 17,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                TextWrapping = TextWrapping.Wrap
            };
            reminderText.SetResourceReference(TextBlock.ForegroundProperty, "PlatformIndigoBrush");
            body.Children.Add(reminderText);
        }

        var tagChips = new WrapPanel();
        SharedTagChip.Populate(
            this,
            tagChips,
            _desktopWorkspace.Snapshot.Settings.Tags,
            note.TagIds,
            rowGap: 4);
        if (tagChips.Children.Count > 0)
        {
            // #364：标签在正文/提醒摘要下方自然折行；无标签时不把空面板加入布局。
            body.Children.Add(tagChips);
        }

        body.Children.Add(noteError);

        var layout = new Grid { ClipToBounds = true };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CalendarIndexCheckboxSlotWidth) });
        layout.ColumnDefinitions.Add(new ColumnDefinition());
        layout.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(CalendarIndexOverflowMenuWidth)
        });

        var overflowMenu = BuildNoteOverflowMenu(note);
        overflowMenu.RenderTransform = completion.RenderTransform;
        var dateStamp = CreateCalendarIndexDateStamp(note, rowIndex, out var stampTranslate);
        // #365：护板底沿与日期条同步，盖住卡片顶距、圆角缝以及日期条下沿外 2 DIP。
        // 护板与纸面共用不透明底色，包括系统对比度实时换色。
        var stampGuard = new SilentDecorativeBorder
        {
            Height = CalendarIndexCardVerticalInset + CalendarIndexDateStripHeight + 2,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            Focusable = false
        };
        stampGuard.SetResourceReference(Border.BackgroundProperty, "PearlBrush");
        AutomationProperties.SetAutomationId(stampGuard, "FloatingNoteDateStampGuard");
        Grid.SetColumn(body, 1);
        Grid.SetColumn(stampGuard, 1);
        Grid.SetColumn(dateStamp, 1);
        Panel.SetZIndex(stampGuard, 1);
        Panel.SetZIndex(dateStamp, 2);
        Grid.SetColumn(overflowMenu, 2);
        layout.Children.Add(completion);
        layout.Children.Add(body);
        layout.Children.Add(overflowMenu);
        layout.Children.Add(stampGuard);
        layout.Children.Add(dateStamp);

        // 复用矢量卡片的边宽、圆角和高对比直角切换，便签使用独立纸色。
        var card = new Border
        {
            Child = layout,
            Width = CalendarIndexNoteCardWidth,
            MinHeight = 72,
            Margin = new Thickness(0, 0, 0, SpacingTokens.Resolve(this, SpacingTokens.Unit)),
            HorizontalAlignment = HorizontalAlignment.Left,
            ClipToBounds = true,
            SnapsToDevicePixels = true,
            UseLayoutRounding = true
        };
        ApplicationTheme.ApplyFloatingVectorCardSurface(card);
        card.SetResourceReference(Border.BackgroundProperty, "PearlBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "FloatingCoastRuleBrush");
        NoteCompletionExit.SetCompletionIdentity(card, NoteCompletionExit.NoteIdentity(note.Id));
        card.PreviewKeyDown += (_, args) =>
        {
            if (args.Handled || args.Key != Key.Delete ||
                MainShortcutInput.ResolveModifiers(args) != ModifierKeys.None ||
                !IsEnabled || FloatingTags.IsPopupOpen || FloatingNoteDate.IsDropDownOpen ||
                IsNoteOverflowMenuOpen) return;
            args.Handled = true;
            if (args.IsRepeat) return;
            RequestNoteDelete(note);
        };

        _noteDateStampStickyEntries.Add(
            new FloatingDateStampStickyEntry(
                card,
                dateStamp,
                stampGuard,
                stampTranslate,
                body,
                completion,
                overflowMenu));

        return card;
    }

    // #240：可见便签「下次提醒」按便签缓存，渲染签名与便签卡共用同一份结果。缓存在以下最先发生者作废：
    // 整分钟翻转、到达该便签缓存的提醒时刻、任一工作区状态变化、节假日日历状态变化。
    private readonly Dictionary<string, CachedNextReminder> _nextReminderCache = new(StringComparer.Ordinal);
    private long _nextReminderCacheMinute = long.MinValue;

    private readonly record struct CachedNextReminder(string Text, DateTimeOffset? RefreshAtUtc, DateTimeOffset ComputedAtUtc);

    private string NoteReminderSummary(CountdownSettings settings, NoteRecord note, DateTimeOffset nowUtc)
    {
        var minute = nowUtc.UtcTicks / TimeSpan.TicksPerMinute;
        if (minute != _nextReminderCacheMinute)
        {
            _nextReminderCache.Clear();
            _nextReminderCacheMinute = minute;
        }

        // 计算时已过去的提醒时刻（未处理的一次性或日历提醒）不再「到达」，只随状态变化或整分钟翻转更新。
        if (_nextReminderCache.TryGetValue(note.Id, out var cached) &&
            cached.ComputedAtUtc <= nowUtc &&
            (cached.RefreshAtUtc is null || nowUtc < cached.RefreshAtUtc))
        {
            return cached.Text;
        }

        FloatingNextReminderComputationCountForValidation++;
        // 每条规则的下一次由领域调度器决定，按北京时间依次呈现。已到期项仍可能等待处理，
        // 所以缓存截止点取严格晚于当前时刻的第一项，而非列表的第一项。
        var due = note.ReminderRules
            .Select(rule => ReminderSchedule.GetNextDueUtc(settings,
                note.ReminderRules.Count == 1 ? note : note with { ReminderRules = [rule] }, nowUtc))
            .OfType<DateTimeOffset>().Order().ToArray();
        var text = due.Length == 0 ? string.Empty : "下次提醒：" + string.Join("、", due.Select(DateDisplay.Deadline));
        var next = Array.FindIndex(due, value => value > nowUtc);
        _nextReminderCache[note.Id] = new CachedNextReminder(text, next < 0 ? null : due[next], nowUtc);
        return text;
    }

    private void RefreshAfterStateChange()
    {
        _nextReminderCache.Clear();
        Refresh();
    }

    /// <summary>
    ///     #149/#335（方案 B）：长便签顶部滚出视口时，上缘单行日期条在卡片可见条带内粘性置顶，
    ///     始终保持完整可读且不越出卡片底边、不覆盖搜索槽或底部命令栏；未滚出顶部的卡片位移归零并保持 4 DIP 正文间距。
    ///     日期条继续不可命中、不可聚焦。
    /// </summary>
    internal void UpdateNoteDateStampStickyOffsets()
    {
        if (_workspace != WorkspaceKind.Notes || FloatingBodyScroller.ViewportHeight <= 0)
        {
            return;
        }

        foreach (var entry in _noteDateStampStickyEntries)
        {
            if (entry.StampBorder.ActualHeight <= 0 ||
                entry.Card.ActualHeight <= 0 ||
                VisualTreeHelper.GetParent(entry.Card) is not Visual cardParent)
            {
                continue;
            }

            // #243：按卡片布局位置计算，不含完成补位的过渡 RenderTransform，补位结束时印记即在终态位置。
            var cardTop = cardParent
                .TransformToVisual(FloatingBodyScroller)
                .Transform((Point)VisualTreeHelper.GetOffset(entry.Card))
                .Y;
            var visibleTop = Math.Max(0, -cardTop);
            var visibleBottom = Math.Min(
                entry.Card.ActualHeight,
                FloatingBodyScroller.ViewportHeight - cardTop);
            var stampHeight = entry.StampBorder.ActualHeight;
            var stampLayoutTop = VisualTreeHelper.GetOffset(entry.StampBorder).Y;
            var layoutOffsetTop = entry.Card.Child is Visual layoutVisual
                ? VisualTreeHelper.GetOffset(layoutVisual).Y
                : entry.Card.BorderThickness.Top;
            var naturalTop = layoutOffsetTop + stampLayoutTop;
            var maxTop = Math.Max(
                naturalTop,
                entry.Card.ActualHeight - entry.Card.BorderThickness.Bottom - CalendarIndexCardVerticalInset - stampHeight);
            double stickyTop;
            if (visibleBottom <= visibleTop || visibleTop <= naturalTop)
            {
                // 卡片完全在视口外或自然顶边仍在视口内：位移归零，保持精确 4 DIP 静止间距。
                stickyTop = naturalTop;
            }
            else
            {
                var desiredTop = Math.Min(
                    visibleTop,
                    Math.Max(naturalTop, visibleBottom - stampHeight));
                stickyTop = Math.Clamp(desiredTop, naturalTop, maxTop);
            }

            entry.Translate.Y = stickyTop - naturalTop;
            // 护板顶沿固定在卡片内容顶边；底沿跟随 sticky 日期条，合同覆盖 2 DIP，
            // 另留 1 DIP 光栅化余量，避免 150% DPI 下半个物理像素行重新露出正文。
            entry.StampGuard.Height = Math.Max(0, stickyTop + stampHeight + 3 - layoutOffsetTop);
            if (visibleBottom > visibleTop)
            {
                var end = visibleBottom - layoutOffsetTop;
                var start = visibleTop - layoutOffsetTop;
                var stampY = stickyTop - layoutOffsetTop;
                entry.StampBorder.Clip = stampY < start - .5 || stampY + stampHeight > end ? Geometry.Empty : null;
                KeepCommandsVisible(entry, start, end);
                ShowFullLines(entry.Body, stampY + stampHeight + 2, end - 3);
            }
        }
    }

    // 完成和更多共享同一条轴。长卡滚动时保留完整命中框，离场时不留下可点击的半个按钮。
    private static void KeepCommandsVisible(FloatingDateStampStickyEntry entry, double top, double bottom)
    {
        var slot = entry.More.ActualHeight;
        var origin = VisualTreeHelper.GetOffset(entry.More).Y;
        var offset = Math.Min(Math.Max(0, top + 4 - origin), bottom - origin - slot - 4);
        var clipped = bottom - Math.Max(top, 0) < slot + 8;
        ((TranslateTransform)entry.Completion.RenderTransform).Y = clipped ? 0 : offset;
        entry.Completion.Clip = entry.More.Clip = clipped ? Geometry.Empty : null;
    }

    // 在卡片的自然排版上只裁掉不完整的一行。正文和提醒按各自行高，标签按换行后的真实布局边界。
    // 不修改 DesiredSize、滚动范围或文本，滚动后按同一行的原始位置恢复。
    private static void ShowFullLines(StackPanel body, double start, double end)
    {
        var top = VisualTreeHelper.GetOffset(body).Y;
        foreach (FrameworkElement child in body.Children)
        {
            if (!child.IsVisible) continue;
            var y = top + VisualTreeHelper.GetOffset(child).Y;
            if (child is WrapPanel panel)
            {
                foreach (FrameworkElement chip in panel.Children)
                {
                    var chipTop = y + VisualTreeHelper.GetOffset(chip).Y;
                    chip.Clip = chipTop < start || chipTop + chip.ActualHeight > end ? Geometry.Empty : null;
                }
            }
            else if (child is TextBlock text && double.IsFinite(text.LineHeight))
            {
                var line = text.LineHeight;
                var first = Math.Max(0, Math.Ceiling((start - y) / line) * line);
                var last = Math.Min(text.ActualHeight, Math.Floor((end - y) / line) * line);
                text.Clip = last <= first ? Geometry.Empty : first == 0 && last >= text.ActualHeight
                    ? null : new RectangleGeometry(new Rect(0, first, text.ActualWidth, last - first));
            }
        }
    }

    internal void ClearNoteDateStampStickyEntries() => _noteDateStampStickyEntries.Clear();

    /// <summary>
    ///     #319：每条便签右侧的“…”按钮不再预创建弹层与菜单按钮，仅在首次打开时懒创建并复用
    ///     共享暖粉原生 ContextMenu / MenuItem（#309）。
    /// </summary>
    private Button BuildNoteOverflowMenu(NoteRecord note)
    {
        var overflowIcon = new WpfPath
        {
            Width = 16,
            Height = 16,
            Data = IconGeometries.Resolve(this, IconGeometries.OverflowDots),
            StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        overflowIcon.SetBinding(
            System.Windows.Shapes.Shape.StrokeProperty,
            new System.Windows.Data.Binding(nameof(Control.Foreground))
            {
                RelativeSource = new System.Windows.Data.RelativeSource(
                    System.Windows.Data.RelativeSourceMode.FindAncestor,
                    typeof(Button),
                    1)
            });

        var trigger = UiAccessibility.Name(
            new Button
            {
                Tag = note.Id,
                Width = CalendarIndexOverflowMenuWidth,
                Height = CalendarIndexOverflowMenuWidth,
                MinWidth = CalendarIndexOverflowMenuWidth,
                Padding = new Thickness(0),
                Margin = new Thickness(0, CalendarIndexCardVerticalInset, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                FocusVisualStyle = null,
                Style = (Style)FindResource("FloatingHeaderIconButton"),
                Content = overflowIcon
            },
            $"更多操作：编辑或删除便签 {note.Text}");
        trigger.SetResourceReference(Control.ForegroundProperty, "PlatformIndigoBrush");
        trigger.SetValue(NoteControlRoleProperty, NoteControlRoleOverflow);

        var pointerOpening = false;
        var suppressNextClickReopen = false;

        trigger.PreviewMouseLeftButtonDown += (_, _) =>
        {
            if (IsNoteOverflowMenuActivelyOpenFor(trigger))
            {
                suppressNextClickReopen = true;
                pointerOpening = false;
            }
            else
            {
                pointerOpening = true;
                suppressNextClickReopen = false;
            }
        };
        trigger.PreviewKeyDown += (_, args) =>
        {
            pointerOpening = false;
            suppressNextClickReopen = false;
            if (args.Key == Key.Escape && IsNoteOverflowMenuOpenFor(trigger))
            {
                CloseNoteOverflowMenu(immediate: true);
                RestoreNoteOverflowTriggerFocus(trigger);
                args.Handled = true;
            }
        };
        trigger.LostKeyboardFocus += (_, _) => pointerOpening = false;
        trigger.Unloaded += (_, _) => pointerOpening = false;
        trigger.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Down &&
                MainShortcutInput.ResolveModifiers(args) == ModifierKeys.None &&
                !IsNoteOverflowMenuActivelyOpenFor(trigger))
            {
                pointerOpening = false;
                suppressNextClickReopen = false;
                args.Handled = true;
                OpenNoteOverflowMenu(note, trigger, immediate: true, openedByPointer: false);
            }
        };
        trigger.Click += (_, _) =>
        {
            if (suppressNextClickReopen)
            {
                suppressNextClickReopen = false;
                CloseNoteOverflowMenu(immediate: false);
                return;
            }

            var openedByPointer = pointerOpening;
            pointerOpening = false;
            if (IsNoteOverflowMenuActivelyOpenFor(trigger))
            {
                CloseNoteOverflowMenu(immediate: !openedByPointer);
                return;
            }

            OpenNoteOverflowMenu(note, trigger, immediate: !openedByPointer, openedByPointer: openedByPointer);
        };
        trigger.ContextMenuOpening += (_, args) =>
        {
            args.Handled = true;
            OpenNoteOverflowMenu(note, trigger, immediate: false, openedByPointer: true);
        };
        return trigger;
    }

    private MotionContextMenu EnsureNoteOverflowMenu()
    {
        if (_noteOverflowMenu is not null)
        {
            return _noteOverflowMenu;
        }

        var menu = new MotionContextMenu
        {
            Placement = PlacementMode.Bottom,
            VerticalOffset = 4
        };
        var editItem = new MenuItem { Header = "编辑", MinWidth = 108 };
        var deleteItem = new MenuItem { Header = "删除", MinWidth = 108 };
        SharedMenuStyles.Apply(menu, () => ApplyNoteMenuPalette(menu, editItem));
        // 原生菜单是单独的 HWND，宿主隐藏不会自动撤掉菜单捕获。
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) CloseNoteOverflowMenu(immediate: true);
        };
        // 交由 PopupMotionBehavior 统一驱动进入/退出动效，避免叠加 WPF 自带菜单动画。
        menu.Resources[SystemParameters.MenuPopupAnimationKey] = PopupAnimation.None;
        PopupMotionBehavior.AttachContextMenu(menu);
        AutomationProperties.SetAutomationId(menu, "FloatingNoteOverflowMenu");

        AutomationProperties.SetAutomationId(editItem, "FloatingNoteOverflowMenuEdit");
        AutomationProperties.SetAutomationId(deleteItem, "FloatingNoteOverflowMenuDelete");
        SharedMenuStyles.ApplyVectorIcon(editItem, menu, IconGeometries.Pencil);
        SharedMenuStyles.ApplyVectorIcon(deleteItem, menu, IconGeometries.Trash);
        SharedMenuStyles.ApplyDangerItemStyle(deleteItem, menu);

        WireOverflowMenuItemSpaceActivation(editItem);
        WireOverflowMenuItemSpaceActivation(deleteItem);

        editItem.Click += (_, _) =>
        {
            var note = _activeOverflowNote;
            CloseNoteOverflowMenu(immediate: true);
            if (note is not null)
            {
                RequestNoteEdit(note);
            }
        };
        deleteItem.Click += (_, _) =>
        {
            var note = _activeOverflowNote;
            var trigger = _activeOverflowTrigger;
            CloseNoteOverflowMenu(immediate: true);
            if (note is not null)
            {
                RequestNoteDelete(note, trigger);
            }
        };

        menu.Items.Add(editItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(deleteItem);

        menu.Opened += (_, _) =>
        {
            if (menu.Parent is Popup parentPopup)
            {
                parentPopup.PopupAnimation = PopupAnimation.None;
            }

            _overflowEscapeClosePending = false;
            _overflowFocusRestoredForCurrentOpen = false;
            if (!_overflowOpenedByPointer)
            {
                Keyboard.Focus(editItem);
                menu.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                {
                    if (menu.IsOpen &&
                        !PopupMotionBehavior.IsContextMenuClosing(menu) &&
                        !_overflowOpenedByPointer &&
                        !menu.IsKeyboardFocusWithin)
                    {
                        Keyboard.Focus(editItem);
                    }
                }));
            }
            else
            {
                Keyboard.Focus(menu);
            }
        };
        menu.PreviewKeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape)
            {
                _overflowEscapeClosePending = true;
                args.Handled = true;
                var triggerToRestore = _activeOverflowTrigger;
                CloseNoteOverflowMenu(immediate: true);
                RestoreNoteOverflowTriggerFocus(triggerToRestore);
            }
        };
        menu.AddHandler(
            Keyboard.KeyDownEvent,
            new KeyEventHandler((_, args) =>
            {
                if (args.Key != Key.Escape)
                {
                    return;
                }

                var triggerToRestore = _activeOverflowTrigger;
                if (menu.IsOpen)
                {
                    _overflowEscapeClosePending = true;
                    args.Handled = true;
                    CloseNoteOverflowMenu(immediate: true);
                }

                RestoreNoteOverflowTriggerFocus(triggerToRestore);
            }),
            handledEventsToo: true);
        menu.AddHandler(
            Mouse.PreviewMouseDownOutsideCapturedElementEvent,
            new MouseButtonEventHandler((_, _) =>
            {
                if (menu.IsOpen && !PopupMotionBehavior.IsContextMenuClosing(menu))
                {
                    CloseNoteOverflowMenu(immediate: false);
                }
            }),
            handledEventsToo: true);
        menu.Closed += (_, _) =>
        {
            if (_reopeningNoteOverflowMenu || menu.IsOpen)
            {
                return;
            }

            var triggerToRestore = _activeOverflowTrigger;
            _activeOverflowNote = null;
            _activeOverflowTrigger = null;
            menu.ClearValue(ContextMenu.PlacementTargetProperty);
            if (_overflowEscapeClosePending)
            {
                RestoreNoteOverflowTriggerFocus(triggerToRestore);
            }
        };

        _noteOverflowMenu = menu;
        _noteOverflowEditItem = editItem;
        _noteOverflowDeleteItem = deleteItem;
        return menu;
    }

    private static void ApplyNoteMenuPalette(ContextMenu menu, MenuItem edit)
    {
        // 共享模板已写入系统色。仅日间覆盖便签菜单本地资源，不影响托盘与提醒菜单。
        if (ApplicationTheme.HighContrastEnabled)
        {
            edit.Resources.Remove("MainActionBrush");
            edit.Resources.Remove("MainActionTextBrush");
            return;
        }
        var resources = Application.Current.Resources;
        menu.Resources["OverlaySurfaceBrush"] = resources["PearlBrush"];
        menu.Resources["OverlayBorderBrush"] = resources["FloatingCoastRuleBrush"];
        menu.Resources["PeachLineBrush"] = resources["FloatingCoastRuleBrush"];
        menu.Resources["InkBrush"] = resources["DuskInkBrush"];
        menu.Resources["DangerBrush"] = resources["DuskDangerBrush"];
        edit.Resources["MainActionBrush"] = resources["LavenderMistBrush"];
        edit.Resources["MainActionTextBrush"] = resources["DuskInkBrush"];
    }

    private static void WireOverflowMenuItemSpaceActivation(MenuItem item)
    {
        // 原生 WPF MenuItem 默认仅处理 Enter 激活；按 #319 合同在 KeyDown 补齐空格键激活（与 Enter 同阶段）。
        item.KeyDown += (_, args) =>
        {
            if (args.Handled || args.Key != Key.Space || args.IsRepeat ||
                MainShortcutInput.ResolveModifiers(args) != ModifierKeys.None)
            {
                return;
            }

            args.Handled = true;
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        };
    }

    private void OpenNoteOverflowMenu(NoteRecord note, Button trigger, bool immediate, bool openedByPointer)
    {
        var menu = EnsureNoteOverflowMenu();
        if (menu.IsOpen && !ReferenceEquals(_activeOverflowTrigger, trigger))
        {
            CloseNoteOverflowMenu(immediate: true);
        }

        _activeOverflowNote = note;
        _activeOverflowTrigger = trigger;
        _overflowOpenedByPointer = openedByPointer;
        _overflowEscapeClosePending = false;
        _overflowFocusRestoredForCurrentOpen = false;

        AutomationProperties.SetName(menu, $"更多操作：编辑或删除便签 {note.Text}");
        AutomationProperties.SetName(_noteOverflowEditItem!, $"编辑便签 {note.Text}");
        AutomationProperties.SetName(_noteOverflowDeleteItem!, $"删除便签 {note.Text}");
        _noteOverflowEditItem!.Tag = note.Id;
        _noteOverflowDeleteItem!.Tag = note.Id;

        menu.PlacementTarget = trigger;
        menu.Placement = PlacementMode.Bottom;
        menu.VerticalOffset = 4;
        if (!IsActive)
        {
            Activate();
        }

        _reopeningNoteOverflowMenu = true;
        try
        {
            PopupMotionBehavior.OpenContextMenu(menu, immediate: immediate);
        }
        finally
        {
            _reopeningNoteOverflowMenu = false;
        }
    }

    private void CloseNoteOverflowMenu(bool immediate)
    {
        if (_noteOverflowMenu is not { } menu)
        {
            return;
        }

        if (menu.IsOpen)
        {
            PopupMotionBehavior.CloseContextMenu(menu, immediate: immediate);
        }

        if (!menu.IsOpen)
        {
            _activeOverflowNote = null;
            _activeOverflowTrigger = null;
            menu.ClearValue(ContextMenu.PlacementTargetProperty);
        }
    }

    private void RestoreNoteOverflowTriggerFocus(Button? trigger)
    {
        if (_overflowFocusRestoredForCurrentOpen ||
            trigger is null ||
            !trigger.IsEnabled ||
            !trigger.IsVisible ||
            !IsVisible)
        {
            return;
        }

        _overflowFocusRestoredForCurrentOpen = true;
        _overflowEscapeClosePending = false;
        Activate();
        FocusManager.SetFocusedElement(this, trigger);
        trigger.Focus();
        Keyboard.Focus(trigger);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (_noteOverflowMenu is not { IsOpen: true } &&
                trigger.IsEnabled &&
                trigger.IsVisible &&
                IsVisible &&
                !ReferenceEquals(Keyboard.FocusedElement, trigger))
            {
                Activate();
                FocusManager.SetFocusedElement(this, trigger);
                trigger.Focus();
                Keyboard.Focus(trigger);
            }
        }));
    }

    private void RequestNoteEdit(NoteRecord note)
    {
        ManagerWindowLifecycle.RevealNoteEditor(_manager, _desktopWorkspace, note.Id);
    }

    private UIElement? _pendingNoteDeleteFocusReturn;

    private void RequestNoteDelete(NoteRecord note, UIElement? focusReturnTarget)
    {
        _pendingNoteDeleteFocusReturn = focusReturnTarget;
        RequestNoteDelete(note);
    }

    private void RequestNoteDelete(NoteRecord note)
    {
        var focusReturnTarget = _pendingNoteDeleteFocusReturn;
        _pendingNoteDeleteFocusReturn = null;
        if (_committingNoteDelete)
        {
            return;
        }

        var current = _desktopWorkspace.Snapshot.Settings.Notes.FirstOrDefault(
            item => string.Equals(item.Id, note.Id, StringComparison.OrdinalIgnoreCase));
        if (current is null)
        {
            return;
        }

        note = current;
        var focus = focusReturnTarget ?? Keyboard.FocusedElement as UIElement;
        _committingNoteDelete = true;
        try
        {
            if (new ConfirmationDialog(
                    this,
                    "删除便签",
                    DeleteConfirmationCopy.For(note.Text)).ShowDialog() != true)
            {
                RestoreNoteDeleteFocusIfReachable(focus, note.Id);
                return;
            }

            // #214：撤销留在发起删除的悬浮窗，不转交管理窗口。
            var result = _desktopWorkspace.ApplyWithUndo(new DeleteNoteChange(note.Id), WorkspaceUndoSurface.Floating);
            if (!result.Succeeded)
            {
                SetNoteMessage($"删除失败：{result.Error}");
                RestoreNoteDeleteFocusIfReachable(focus, note.Id);
            }
        }
        finally
        {
            _committingNoteDelete = false;
        }
    }

    private void RestoreNoteDeleteFocusIfReachable(UIElement? originalFocus, string noteId)
    {
        var target = originalFocus is FrameworkElement { IsLoaded: true, IsVisible: true, IsEnabled: true, Focusable: true }
            ? originalFocus
            : _noteDateStampStickyEntries
                .Select(entry => entry.More)
                .FirstOrDefault(button => string.Equals(button.Tag as string, noteId, StringComparison.OrdinalIgnoreCase));
        if (target is { IsVisible: true, IsEnabled: true, Focusable: true })
        {
            FocusManager.SetFocusedElement(this, target);
            target.Focus();
            Keyboard.Focus(target);
        }
    }

    private static void SetNoteCardError(TextBlock error, Control source, string message)
    {
        UiAccessibility.Announce(error, message, block =>
        {
            block.Visibility = string.IsNullOrWhiteSpace(message)
                ? Visibility.Collapsed
                : Visibility.Visible;
            AutomationProperties.SetHelpText(block, message);
            AutomationProperties.SetHelpText(source, message);
        });
    }

    private Border CreateCalendarIndexDateStamp(
        NoteRecord note,
        int rowIndex,
        out TranslateTransform stickyTranslate)
    {
        var date = CalendarIndexDate(note);
        var culture = CultureInfo.GetCultureInfo("zh-CN");
        var palette = CalendarIndexStampPalette[rowIndex % CalendarIndexStampPalette.Length];
        stickyTranslate = new TranslateTransform();

        var label = new TextBlock
        {
            Text = date is null
                ? "无日期"
                : $"{date.Value.Month} 月 {date.Value.Day} 日 · {culture.DateTimeFormat.GetAbbreviatedDayName(date.Value.DayOfWeek)}",
            FontFamily = (FontFamily)FindResource("UiFontFamily"),
            FontSize = (double)FindResource("TypeCaptionFontSize"),
            FontWeight = FontWeights.Regular,
            LineHeight = CalendarIndexDateStripHeight - 2,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Typography.SetNumeralAlignment(label, FontNumeralAlignment.Tabular);
        label.SetResourceReference(TextBlock.ForegroundProperty, palette[1]);

        var dateStamp = new Border
        {
            Child = label,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Top,
            Height = CalendarIndexDateStripHeight,
            Margin = new Thickness(CalendarIndexBodyInset, CalendarIndexCardVerticalInset, CalendarIndexBodyInset, 0),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(7, 0, 7, 0),
            IsHitTestVisible = false,
            Focusable = false,
            RenderTransform = stickyTranslate
        };
        dateStamp.SetValue(IsNoteCardDateStampProperty, true);
        dateStamp.SetResourceReference(Border.CornerRadiusProperty, "RadiusChip");
        dateStamp.SetResourceReference(Border.BackgroundProperty, palette[0]);
        var dayBorderBrush = new SolidColorBrush(ApplicationTheme.DayColorFor(palette[0]));
        dayBorderBrush.Freeze();
        ApplicationTheme.ApplyContrastAwareBrush(
            dateStamp,
            Border.BorderBrushProperty,
            dayBorderBrush,
            "ControlBorderBrush");
        return dateStamp;
    }

    private static void PopulateNoteBodyInlines(TextBlock target, string text, string? searchTerm)
    {
        // #388：仅标出忽略大小写命中的正文片段（淡金底/高对比系统高亮），不改变整条卡片底色与边框；
        // 可访问名称始终保持完整原文。
        AutomationProperties.SetName(target, text);
        var needle = searchTerm?.Trim() ?? string.Empty;
        if (needle.Length == 0 || text.Length == 0)
        {
            target.Text = text;
            return;
        }

        var compareInfo = CultureInfo.CurrentCulture.CompareInfo;
        var needleSpan = needle.AsSpan();
        var cursor = 0;
        var relativeMatch = compareInfo.IndexOf(text.AsSpan(), needleSpan, CompareOptions.IgnoreCase, out var matchLength);
        if (relativeMatch < 0 || matchLength <= 0)
        {
            target.Text = text;
            return;
        }

        target.Inlines.Clear();
        while (relativeMatch >= 0 && matchLength > 0)
        {
            var matchIndex = cursor + relativeMatch;
            if (matchIndex > cursor)
            {
                target.Inlines.Add(new Run(text.Substring(cursor, matchIndex - cursor)));
            }

            var hit = new Run(text.Substring(matchIndex, matchLength));
            hit.SetResourceReference(TextElement.BackgroundProperty, "FloatingNoteMatchBackgroundBrush");
            hit.SetResourceReference(TextElement.ForegroundProperty, "FloatingNoteMatchForegroundBrush");
            target.Inlines.Add(hit);

            cursor = matchIndex + matchLength;
            if (cursor >= text.Length)
            {
                break;
            }

            relativeMatch = compareInfo.IndexOf(text.AsSpan(cursor), needleSpan, CompareOptions.IgnoreCase, out matchLength);
        }

        if (cursor < text.Length)
        {
            target.Inlines.Add(new Run(text.Substring(cursor)));
        }
    }

    private static DateTime? CalendarIndexDate(NoteRecord note)
    {
        if (note.Date is not null &&
            DateTime.TryParseExact(
                note.Date,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed))
        {
            return parsed.Date;
        }

        return null;
    }
}
