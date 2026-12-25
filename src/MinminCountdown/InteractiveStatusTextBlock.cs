using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MinminCountdown;

/// <summary>
/// #316：悬浮窗底部状态中可朗读、并在金额模式下可调用的文本元素。
/// 鼓励语由独立的 <see cref="SilentTextBlock"/> 互斥承载，不再反射或清除 WPF 内部 AutomationPeer 缓存。
/// </summary>
internal sealed class InteractiveStatusTextBlock : TextBlock
{
    private bool _isInvokable;
    private bool _pointerPressed;
    private int _interactionVersion;

    public InteractiveStatusTextBlock()
    {
        Focusable = false;
        KeyboardNavigation.SetIsTabStop(this, false);
        IsVisibleChanged += (_, _) => CancelInteraction();
    }

    internal void CancelInteraction()
    {
        _pointerPressed = false;
        _interactionVersion++;
    }

    internal event EventHandler? Invoked;

    private bool CanInvoke => IsInvokable && IsEnabled && IsVisible &&
        Window.GetWindow(this) is { WindowState: not WindowState.Minimized };

    internal bool IsInvokable
    {
        get => _isInvokable;
        set
        {
            if (_isInvokable == value) return;
            _isInvokable = value;
            if (!value)
            {
                CancelInteraction();
                KeyboardFocusPolicy.Clear(this);
            }
            Focusable = value;
            KeyboardNavigation.SetIsTabStop(this, value);
            Cursor = value ? Cursors.Hand : null;
            Padding = !value ? default : TextAlignment == TextAlignment.Center
                ? new Thickness(26, 0, 26, 0) : new Thickness(0, 0, 26, 0);
            if (!value) UpdatePrivacyHint();
        }
    }

    internal void UpdatePrivacyHint()
    {
        // 提示框即使仍在退出，也从未持有明文数字。
        var hint = !IsInvokable ? null : Text == FloatingBottomStatus.HiddenEarningsText
            ? FloatingBottomStatus.HiddenEarningsText : "按 Enter 或空格切换金额显示";
        if (Equals(ToolTip, hint)) return;
        ToolTip = hint;
        AutomationProperties.SetHelpText(this, hint ?? string.Empty);
        Background = IsInvokable ? PrivacyIcon(hint == FloatingBottomStatus.HiddenEarningsText) : null;
    }

    private Brush PrivacyIcon(bool hidden)
    {
        // 画在文字自身的右侧留白，和金额共用命中、前景、键盘焦点与一个读屏入口。
        var pen = new Pen { Thickness = 1.2 };
        System.Windows.Data.BindingOperations.SetBinding(pen, Pen.BrushProperty,
            new System.Windows.Data.Binding(nameof(Foreground)) { Source = this });
        var drawing = new DrawingGroup();
        var eye = Geometry.Parse("M1,8 Q9,-2 17,8 Q9,18 1,8 Z M7.5,8 A1.5,1.5 0 1 0 10.5,8 A1.5,1.5 0 1 0 7.5,8" +
            (hidden ? " M2,15 L16,1" : string.Empty));
        drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 21, 16))));
        drawing.Children.Add(new GeometryDrawing(null, pen, eye));
        return new DrawingBrush(drawing) { AlignmentX = AlignmentX.Right, Stretch = Stretch.None };
    }

    private void InvokeAction()
    {
        if (CanInvoke) Invoked?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsInvokable || !IsEnabled) return;
        _pointerPressed = true;
        KeyboardFocusPolicy.FocusFromPointer(this);
        e.Handled = true;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _pointerPressed = false;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var invoke = _pointerPressed && IsInvokable && IsEnabled;
        _pointerPressed = false;
        if (!invoke) return;
        InvokeAction();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!IsInvokable || !IsEnabled || e.Key is not (Key.Enter or Key.Space)) return;
        KeyboardFocusPolicy.ShowForKeyboardInput(this);
        if (!e.IsRepeat) InvokeAction();
        e.Handled = true;
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        _pointerPressed = false;
        KeyboardFocusPolicy.Clear(this);
    }

    protected override AutomationPeer OnCreateAutomationPeer() =>
        new InteractiveStatusTextPeer(this);

    private sealed class InteractiveStatusTextPeer(InteractiveStatusTextBlock owner)
        : TextBlockAutomationPeer(owner), IInvokeProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() =>
            owner.IsInvokable ? AutomationControlType.Button : AutomationControlType.Text;

        protected override bool IsControlElementCore() =>
            owner.IsVisible && base.IsControlElementCore();

        protected override bool IsContentElementCore() =>
            owner.IsVisible && base.IsContentElementCore();

        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Invoke && owner.CanInvoke
                ? this
                : base.GetPattern(patternInterface);

        void IInvokeProvider.Invoke()
        {
            if (!owner.CanInvoke)
            {
                throw new ElementNotEnabledException();
            }

            // 底栏跨页复用同一个控件。排队后即使它再次可见，也不能替新一页解除遮罩。
            var version = owner._interactionVersion;
            owner.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (version == owner._interactionVersion) owner.InvokeAction();
            }));
        }
    }
}
