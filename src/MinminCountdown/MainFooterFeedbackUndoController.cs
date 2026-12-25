using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MinminCountdown.Core;

namespace MinminCountdown;

// #428：底栏状态消息、成功 3 秒停留淡出与 10 秒撤销槽的状态独占控制器。
internal sealed class MainFooterFeedbackUndoController : IDisposable
{
    private static readonly TimeSpan StatusSuccessHoldDuration = TimeSpan.FromSeconds(3);

    private readonly Window _owner;
    private readonly DesktopWorkspace _desktopWorkspace;
    private readonly TextBlock _statusText;
    private readonly TextBlock _recordCountText;
    private readonly Button _undoButton;
    private readonly Button _resetCountdownOrderButton;
    private readonly Func<bool> _isShortcutScopeSafe;
    private readonly Func<IInputElement?, bool> _isTextEntryFocus;
    private readonly DispatcherTimer _statusSuccessHoldTimer;
    private AnimationClock? _statusSuccessFadeClock;
    private bool _statusSuccessActive;
    private bool _statusErrorActive;
    private bool _statusPointerInside;
    private bool _statusSuccessHoldFinished;
    private bool _committingMainUndo;
    private bool _disposed;

    internal MainFooterFeedbackUndoController(
        Window owner,
        DesktopWorkspace desktopWorkspace,
        TextBlock statusText,
        TextBlock recordCountText,
        Button undoButton,
        Button resetCountdownOrderButton,
        Func<bool> isShortcutScopeSafe,
        Func<IInputElement?, bool> isTextEntryFocus)
    {
        _owner = owner;
        _desktopWorkspace = desktopWorkspace;
        _statusText = statusText;
        _recordCountText = recordCountText;
        _undoButton = undoButton;
        _resetCountdownOrderButton = resetCountdownOrderButton;
        _isShortcutScopeSafe = isShortcutScopeSafe;
        _isTextEntryFocus = isTextEntryFocus;

        _statusSuccessHoldTimer = new DispatcherTimer(DispatcherPriority.Normal, owner.Dispatcher)
        {
            Interval = StatusSuccessHoldDuration
        };
        _statusSuccessHoldTimer.Tick += OnStatusSuccessHoldElapsed;

        _undoButton.Click += (_, _) => CommitMainUndo();
        _undoButton.MouseEnter += (_, _) => _desktopWorkspace.SetUndoHovered(WorkspaceUndoSurface.Main, true);
        _undoButton.MouseLeave += (_, _) => _desktopWorkspace.SetUndoHovered(WorkspaceUndoSurface.Main, false);
        _undoButton.GotKeyboardFocus += (_, _) => _desktopWorkspace.SetUndoFocused(WorkspaceUndoSurface.Main, true);
        _undoButton.LostKeyboardFocus += (_, _) => _desktopWorkspace.SetUndoFocused(WorkspaceUndoSurface.Main, false);
        _undoButton.IsVisibleChanged += (_, args) =>
        {
            if (args.NewValue is false)
            {
                _desktopWorkspace.SetUndoHovered(WorkspaceUndoSurface.Main, false);
                _desktopWorkspace.SetUndoFocused(WorkspaceUndoSurface.Main, false);
            }
        };
        KeyboardFocusPolicy.SuppressRepeatActivation(_undoButton);

        _statusText.MouseEnter += (_, _) => SetStatusPointerInside(true);
        _statusText.MouseLeave += (_, _) => SetStatusPointerInside(false);
        _statusText.GotKeyboardFocus += (_, _) => OnStatusInteractionChanged();
        _statusText.LostKeyboardFocus += (_, _) => OnStatusInteractionChanged();

        _desktopWorkspace.UndoChanged += OnMainUndoChanged;
    }

    internal static void SetFieldError(TextBlock field, string message)
    {
        UiAccessibility.Announce(field, message, block =>
        {
            AutomationProperties.SetHelpText(block, message);
            block.Visibility = string.IsNullOrWhiteSpace(message)
                ? Visibility.Collapsed
                : Visibility.Visible;
        });
    }

    internal void SetMessage(TextBlock target, string text, bool isError)
    {
        if (!ReferenceEquals(target, _statusText))
        {
            UiAccessibility.Announce(target, text, block => block.SetResourceReference(
                TextBlock.ForegroundProperty,
                isError ? "DangerBrush" : "SuccessBrush"));
            return;
        }

        CancelStatusSuccess();
        _statusErrorActive = isError && !string.IsNullOrWhiteSpace(text);
        if (_statusErrorActive)
        {
            _statusText.ToolTip = text;
            UiAccessibility.Announce(_statusText, text, block =>
                block.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush"));
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            RenderStatusFilterSummary();
            return;
        }

        _statusSuccessActive = true;
        _statusSuccessHoldFinished = false;
        _statusText.ToolTip = text;
        UiAccessibility.Announce(_statusText, text, block =>
            block.SetResourceReference(TextBlock.ForegroundProperty, "StatusSuccessBrush"));
        _statusSuccessHoldTimer.Start();
    }

    internal void ClearStatusErrorIfMatching(string previousMessage)
    {
        if (!string.IsNullOrWhiteSpace(previousMessage) &&
            string.Equals(ColorEmojiText.GetSourceText(_statusText), previousMessage, StringComparison.Ordinal))
        {
            CancelStatusSuccess();
            _statusErrorActive = false;
            RenderStatusFilterSummary();
        }
    }

    internal void ClearStatusErrorIfPrefix(string prefix)
    {
        if (ColorEmojiText.GetSourceText(_statusText).StartsWith(prefix, StringComparison.Ordinal))
        {
            SetMessage(_statusText, string.Empty, isError: false);
        }
    }

    internal void RenderStatusFilterSummary()
    {
        if (_statusSuccessActive || _statusErrorActive) return;
        var filtered = _desktopWorkspace.Snapshot.AppliedFilterCount > 0;
        var summary = filtered ? $"已筛选：{_recordCountText.Text}" : string.Empty;
        _statusText.ToolTip = string.IsNullOrWhiteSpace(summary) ? null : summary;
        UiAccessibility.Announce(
            _statusText,
            summary,
            block => block.SetResourceReference(TextBlock.ForegroundProperty, "BodyBrush"));
    }

    internal void OnPaletteChanged()
    {
        if (!ApplicationTheme.ClientAreaAnimationEnabled && _statusSuccessFadeClock is not null)
        {
            CompleteStatusSuccess();
        }
    }

    internal bool IsUndoCommitShortcut(ModifierKeys modifiers, Key key, IInputElement? focused) =>
        _isShortcutScopeSafe() &&
        modifiers == ModifierKeys.Control &&
        key == Key.Z &&
        !_isTextEntryFocus(focused);

    internal bool TryHandleUndoShortcut(ModifierKeys modifiers, Key key, IInputElement? focused)
    {
        if (!IsUndoCommitShortcut(modifiers, key, focused))
        {
            return false;
        }

        if (_desktopWorkspace.UndoOffer?.Surface != WorkspaceUndoSurface.Main)
        {
            return false;
        }

        CommitMainUndo();
        return true;
    }

    internal void FocusUndoButton() => _undoButton.Focus();

    // #155/#214：管理窗口发起的删除与完成经状态条呈现；槽换到悬浮窗或收起时只收起本窗入口，
    // 状态条文字留到下一条消息。计时与载荷都在 DesktopWorkspace。
    private void OnMainUndoChanged(object? sender, WorkspaceUndoChangedEventArgs change)
    {
        if (change.Current is { Surface: WorkspaceUndoSurface.Main } offer)
        {
            AutomationProperties.SetName(
                _undoButton,
                offer.Payload.AccessibleName);
            _undoButton.Visibility = Visibility.Visible;
            SetMessage(_statusText, offer.Payload.OfferedMessage, false);
            return;
        }

        _undoButton.Visibility = Visibility.Collapsed;
        OnStatusInteractionChanged();
    }

    private void CommitMainUndo()
    {
        if (_committingMainUndo)
        {
            return;
        }

        if (_desktopWorkspace.UndoOffer is not { Surface: WorkspaceUndoSurface.Main } offer)
        {
            return;
        }

        var undoButtonHadFocus = _undoButton.IsKeyboardFocused;
        var undoButtonHadKeyboardFocusVisible = undoButtonHadFocus &&
            FocusVisualState.GetIsKeyboardFocusVisible(_undoButton);
        _committingMainUndo = true;
        try
        {
            var result = _desktopWorkspace.Undo(WorkspaceUndoSurface.Main);
            if (!result.Succeeded)
            {
                SetMessage(_statusText, $"撤销失败：{result.Error}", true);
                return;
            }

            SetMessage(_statusText, offer.Payload.RestoredMessage, false);
            if (undoButtonHadFocus)
            {
                FrameworkElement? fallbackFocus = offer.Payload is ResetCountdownOrderUndo &&
                    _resetCountdownOrderButton is { IsVisible: true, IsEnabled: true, Focusable: true }
                        ? _resetCountdownOrderButton
                        : _statusText is { IsVisible: true, Focusable: true }
                            ? _statusText
                            : null;
                if (fallbackFocus is not null)
                {
                    if (undoButtonHadKeyboardFocusVisible)
                    {
                        FocusManager.SetFocusedElement(_owner, fallbackFocus);
                        fallbackFocus.Focus();
                        Keyboard.Focus(fallbackFocus);
                        KeyboardFocusPolicy.ShowForKeyboardInput(fallbackFocus);
                    }
                    else
                    {
                        KeyboardFocusPolicy.FocusFromPointer(fallbackFocus);
                    }
                }
            }
        }
        finally
        {
            _committingMainUndo = false;
        }
    }

    private bool StatusInteractionPresent =>
        _statusPointerInside || _statusText.IsMouseOver || _statusText.IsKeyboardFocusWithin ||
        _undoButton.IsVisible;

    private void SetStatusPointerInside(bool inside)
    {
        _statusPointerInside = inside;
        OnStatusInteractionChanged();
    }

    private void OnStatusInteractionChanged()
    {
        if (!_statusSuccessActive) return;
        if (_statusSuccessFadeClock is { } clock)
        {
            if (StatusInteractionPresent) clock.Controller.Pause();
            else clock.Controller.Resume();
            return;
        }

        if (_statusSuccessHoldFinished && !StatusInteractionPresent)
        {
            TryBeginStatusSuccessFade();
        }
    }

    private void OnStatusSuccessHoldElapsed(object? sender, EventArgs args)
    {
        _statusSuccessHoldTimer.Stop();
        _statusSuccessHoldFinished = true;
        TryBeginStatusSuccessFade();
    }

    private void TryBeginStatusSuccessFade()
    {
        if (!_statusSuccessActive || StatusInteractionPresent || _statusSuccessFadeClock is not null) return;
        var duration = _owner.TryFindResource("MotionStatusSuccessFadeDuration") is Duration { HasTimeSpan: true } configured
            ? configured.TimeSpan
            : MotionTokens.StatusSuccessFadeDuration;
        duration = ApplicationTheme.GetEffectiveMotionDuration(duration);
        if (duration <= TimeSpan.Zero)
        {
            CompleteStatusSuccess();
            return;
        }

        var animation = new DoubleAnimation(1, 0, new Duration(duration))
        {
            EasingFunction = _owner.TryFindResource("MotionEaseOut") as IEasingFunction ?? MotionTokens.CreateEaseOut()
        };
        var clock = animation.CreateClock();
        clock.Completed += OnStatusSuccessFadeCompleted;
        _statusSuccessFadeClock = clock;
        _statusText.ApplyAnimationClock(UIElement.OpacityProperty, clock);
    }

    private void OnStatusSuccessFadeCompleted(object? sender, EventArgs args)
    {
        if (_statusSuccessActive) CompleteStatusSuccess();
    }

    private void CompleteStatusSuccess()
    {
        CancelStatusSuccess();
        _statusErrorActive = false;
        RenderStatusFilterSummary();
    }

    private void CancelStatusSuccess()
    {
        _statusSuccessHoldTimer.Stop();
        _statusSuccessHoldFinished = false;
        _statusSuccessActive = false;
        if (_statusSuccessFadeClock is { } clock)
        {
            clock.Completed -= OnStatusSuccessFadeCompleted;
            _statusSuccessFadeClock = null;
        }

        _statusText.BeginAnimation(UIElement.OpacityProperty, null);
        _statusText.Opacity = 1;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelStatusSuccess();
        _desktopWorkspace.UndoChanged -= OnMainUndoChanged;
        _desktopWorkspace.SetUndoHovered(WorkspaceUndoSurface.Main, false);
        _desktopWorkspace.SetUndoFocused(WorkspaceUndoSurface.Main, false);
    }
}
