using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xaml;
using MinminCountdown.Core;
using WpfPath = System.Windows.Shapes.Path;

namespace MinminCountdown;

// #235：可聚焦的便签卡。选中状态通过行名称与 ItemStatus 暴露，数量由独立直播区播报。
internal sealed class NoteSelectionCard : Border
{
    internal string SurfaceResource { get; init; } = "NoteBrush";
    internal string BoundaryResource { get; init; } = "NoteLineBrush";
    internal bool IsSelected { get; set; }
    protected override AutomationPeer OnCreateAutomationPeer() => new NoteSelectionPeer(this);
    private sealed class NoteSelectionPeer(NoteSelectionCard owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => nameof(NoteSelectionCard);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;
        protected override string GetItemStatusCore() => owner.IsSelected ? "已选择" : "未选择";
    }
}

internal static class UiAccessibility
{
    public static T Name<T>(T element, string name)
        where T : FrameworkElement
    {
        AutomationProperties.SetName(element, FoldAccessibleName(name));
        return element;
    }

    internal static string FoldAccessibleName(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return name ?? string.Empty;
        }

        var builder = new StringBuilder(name.Length);
        var pendingSpace = false;
        foreach (var ch in name)
        {
            if (char.IsWhiteSpace(ch))
            {
                pendingSpace = true;
                continue;
            }

            if (pendingSpace && builder.Length > 0)
            {
                builder.Append(' ');
            }

            builder.Append(ch);
            pendingSpace = false;
        }

        return builder.ToString();
    }

    public static void MarkLive(TextBlock textBlock)
    {
        AutomationProperties.SetLiveSetting(textBlock, AutomationLiveSetting.Polite);
    }

    // #216：全仓直播区文本的唯一更新入口。文本真正变化后才改可访问名并触发
    // LiveRegionChanged；相同文本（分钟级刷新、重复筛选摘要）不重复播报。
    // XAML 已写上初值时，补齐尚未设置的可访问名并只播报这一次。
    internal static event Action<TextBlock>? Announced;
    public static void Announce(TextBlock target, string text, Action<TextBlock>? afterText = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (string.Equals(ColorEmojiText.GetSourceText(target), text, StringComparison.Ordinal))
        {
            if (!string.Equals(AutomationProperties.GetName(target), text, StringComparison.Ordinal))
            {
                AutomationProperties.SetName(target, text);
                afterText?.Invoke(target);
                RaiseLiveRegionChanged(target);
                Announced?.Invoke(target);
                return;
            }

            afterText?.Invoke(target);
            return;
        }

        if (ColorEmojiEngine.MayContainColorEmoji(text))
        {
            ColorEmojiText.SetText(target, text);
        }
        else
        {
            ColorEmojiText.ResetToPlainText(target, text);
            target.Text = text;
        }
        AutomationProperties.SetName(target, text);
        afterText?.Invoke(target);
        RaiseLiveRegionChanged(target);
        Announced?.Invoke(target);
    }

    private static void RaiseLiveRegionChanged(TextBlock target)
    {
        var peer = UIElementAutomationPeer.FromElement(target)
            ?? UIElementAutomationPeer.CreatePeerForElement(target);
        if (peer is null)
        {
            return;
        }

        if (!HasAutomationProvider(target, peer) && Window.GetWindow(target) is Window owner)
        {
            owner.UpdateLayout();
            var windowPeer = UIElementAutomationPeer.FromElement(owner)
                ?? UIElementAutomationPeer.CreatePeerForElement(owner);
            if (windowPeer is not null)
            {
                RealizeAutomationTree(windowPeer);
            }

            peer = UIElementAutomationPeer.FromElement(target) ?? peer;
        }

        peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    // #316：通过受保护的公开框架 API AutomationPeer.ProviderFromPeer 探测 provider，不再反射非公开成员。
    private static bool HasAutomationProvider(UIElement target, AutomationPeer peer) =>
        new AutomationProviderProbePeer(target).HasProvider(peer);

    private sealed class AutomationProviderProbePeer(UIElement owner) : UIElementAutomationPeer(owner)
    {
        internal bool HasProvider(AutomationPeer target) =>
            ProviderFromPeer(target.EventsSource ?? target) is not null;
    }

    public static void BindAnnouncedText(
        TextBlock target,
        INotifyPropertyChanged source,
        string propertyName,
        Func<string?> readText)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(readText);

        void Push() => Announce(target, readText() ?? string.Empty);

        source.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is null ||
                string.Equals(args.PropertyName, propertyName, StringComparison.Ordinal))
            {
                Push();
            }
        };
        Push();
    }

    private static void RealizeAutomationTree(AutomationPeer peer)
    {
        IReadOnlyList<AutomationPeer>? children;
        try
        {
            children = peer.GetChildren();
        }
        catch (ElementNotAvailableException)
        {
            return;
        }

        if (children is null)
        {
            return;
        }

        foreach (var child in children)
        {
            RealizeAutomationTree(child);
        }
    }
}

internal enum InlineActionSurface
{
    MainRow,
    TagManager,
    ReminderRule
}

internal enum InlineActionIntent
{
    Edit,
    Copy,
    Delete
}

// #257/#308：三种既有表面共用一份行内动作契约。调用方只提供表面、动作和记录上下文；
// Content、Name/HelpText、样式、危险语义、焦点资格与 ToolTip 不再分别补齐。
internal static class InlineActionButton
{
    internal const double MainRowMinHeight = 33;

    public static Button Create(
        FrameworkElement scope,
        InlineActionSurface surface,
        InlineActionIntent intent,
        string id,
        string accessibleName,
        string? recordKind = null)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(accessibleName);
        var supported = surface switch
        {
            InlineActionSurface.MainRow => intent is InlineActionIntent.Edit or InlineActionIntent.Delete,
            InlineActionSurface.TagManager => intent == InlineActionIntent.Delete,
            InlineActionSurface.ReminderRule => intent is InlineActionIntent.Edit or InlineActionIntent.Copy or InlineActionIntent.Delete,
            _ => false
        };
        if (!supported)
        {
            throw new ArgumentOutOfRangeException(nameof(intent), intent, "该表面没有此行内动作。");
        }
        if (surface == InlineActionSurface.MainRow && intent == InlineActionIntent.Delete &&
            string.IsNullOrWhiteSpace(recordKind))
        {
            throw new ArgumentException("主行删除必须提供记录类型。", nameof(recordKind));
        }

        var content = intent switch
        {
            InlineActionIntent.Edit => "编辑",
            InlineActionIntent.Copy => "复制",
            InlineActionIntent.Delete => "删除",
            _ => throw new ArgumentOutOfRangeException(nameof(intent), intent, "未知行内动作。")
        };
        var danger = intent == InlineActionIntent.Delete;
        var button = new Button
        {
            Content = content,
            Tag = id,
            Focusable = true,
            Style = surface switch
            {
                InlineActionSurface.ReminderRule when !danger => (Style)scope.FindResource(typeof(Button)),
                _ when danger && surface != InlineActionSurface.MainRow => (Style)scope.FindResource("DangerButton"),
                _ => (Style)scope.FindResource("SecondaryButton")
            }
        };

        switch (surface)
        {
            case InlineActionSurface.MainRow:
                button.MinWidth = 53;
                button.MinHeight = MainRowMinHeight;
                button.Margin = new Thickness(4, 0, 0, 0);
                // #408：主行由 AlignRowCommands 固定为 64×34；继承默认 Button Padding="13,0" 会使
                // FocusCapsule 内宽仅剩 38/36 DIP，裁切 43 DIP 的「图标+编辑/删除」；改为 8,0 后
                // 外框尺寸与右轴不变，且编辑(48 DIP)/删除(46 DIP)全字形无裁切。
                button.Padding = new Thickness(8, 0, 8, 0);
                button.FontSize = (double)scope.FindResource("TypeCaptionFontSize");
                // #364：主行双幽灵常态透明零框；其余表面仍使用原共享按钮样式。
                button.Background = Brushes.Transparent;
                button.BorderBrush = Brushes.Transparent;
                button.BorderThickness = new Thickness(0);
                button.Template = CreateMainRowGhostTemplate(danger);
                var foregroundKey = danger ? "InlineActionDangerBrush" : "InlineActionEditBrush";
                button.SetResourceReference(Control.ForegroundProperty, foregroundKey);
                button.ContentTemplate = CreateGlyphButtonTemplate(
                    scope,
                    danger ? IconGeometries.Trash : IconGeometries.Pencil,
                    foregroundKey);
                break;
            case InlineActionSurface.TagManager:
                button.MinWidth = 65;
                button.MinHeight = 39;
                button.Margin = new Thickness(7, 0, 0, 0);
                button.FontSize = (double)scope.FindResource("TypeCaptionFontSize");
                break;
            case InlineActionSurface.ReminderRule:
                button.MinWidth = 58;
                button.Margin = new Thickness(6, 0, 0, 0);
                break;
        }

        var foldedName = UiAccessibility.FoldAccessibleName(accessibleName);
        UiAccessibility.Name(button, foldedName);
        AutomationProperties.SetHelpText(button, foldedName);
        button.ToolTip = surface == InlineActionSurface.MainRow && danger
            ? $"删除{recordKind}（Delete）"
            : foldedName;
        KeyboardFocusPolicy.Apply(button);
        return button;
    }

    private static ControlTemplate CreateMainRowGhostTemplate(bool danger)
    {
        var root = new FrameworkElementFactory(typeof(Grid));
        root.Name = "InteractionSurface";
        root.SetValue(Grid.BackgroundProperty, Brushes.Transparent);
        root.SetValue(MotionBehavior.IsEnabledProperty, true);
        root.SetValue(
            MotionBehavior.HoverBackgroundResourceKeyProperty,
            danger ? "PinkTintSoftBrush" : "PeachBadgeBrush");
        root.SetValue(
            MotionBehavior.HoverBorderBrushResourceKeyProperty,
            danger ? "InlineActionDangerBrush" : "ActiveHoverBrush");
        root.SetValue(DisabledStateBehavior.IsEnabledProperty, true);

        var focusRing = new FrameworkElementFactory(typeof(Border));
        focusRing.Name = "FocusRing";
        focusRing.SetValue(Border.MarginProperty, new Thickness(-3));
        focusRing.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        focusRing.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        focusRing.SetResourceReference(Border.BorderThicknessProperty, "FocusBorderThickness");
        focusRing.SetResourceReference(Border.CornerRadiusProperty, "RadiusControl");
        root.AppendChild(focusRing);

        var surface = new FrameworkElementFactory(typeof(Border));
        surface.Name = "Surface";
        surface.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        surface.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        if (danger)
        {
            // 按钮常态 BorderThickness=0；内部保留全透明 1 DIP 槽，hover 填色时不挤布局。
            surface.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        }
        else
        {
            surface.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        }
        surface.SetResourceReference(Border.CornerRadiusProperty, "RadiusControl");
        // hover 控制器写 Surface 本地画刷；键盘胶囊在相同边界内承接焦点，避免本地值盖住触发器。
        var focusCapsule = new FrameworkElementFactory(typeof(Border));
        focusCapsule.Name = "FocusCapsule";
        focusCapsule.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        focusCapsule.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        focusCapsule.SetValue(Border.BorderThicknessProperty, new Thickness(0));
        focusCapsule.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        focusCapsule.SetResourceReference(Border.CornerRadiusProperty, "RadiusControl");
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        content.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
        focusCapsule.AppendChild(content);
        surface.AppendChild(focusCapsule);
        root.AppendChild(surface);

        var template = new ControlTemplate(typeof(Button)) { VisualTree = root };
        if (danger)
        {
            var hover = new Trigger { Property = Button.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(1), "Surface"));
            template.Triggers.Add(hover);
        }

        var keyboard = new MultiTrigger();
        keyboard.Conditions.Add(new System.Windows.Condition(Button.IsKeyboardFocusedProperty, true));
        keyboard.Conditions.Add(new System.Windows.Condition(FocusVisualState.IsKeyboardFocusVisibleProperty, true));
        keyboard.Setters.Add(new Setter(
            Border.BorderBrushProperty,
            new DynamicResourceExtension("ActiveBrush"),
            "FocusRing"));
        keyboard.Setters.Add(new Setter(
            Border.BackgroundProperty,
            new DynamicResourceExtension(danger ? "PinkTintSoftBrush" : "PeachBadgeBrush"),
            "FocusCapsule"));
        if (danger)
        {
            keyboard.Setters.Add(new Setter(
                Border.BorderBrushProperty,
                new DynamicResourceExtension("InlineActionDangerBrush"),
                "FocusCapsule"));
            keyboard.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(1), "FocusCapsule"));
        }
        template.Triggers.Add(keyboard);
        template.Seal();
        return template;
    }

    // 主行 Content 仍是可见字符串；铅笔/垃圾桶只经 ContentTemplate 注入，共享冻结几何（#307）与 #247 笔画保持一致。
    private static DataTemplate CreateGlyphButtonTemplate(
        FrameworkElement scope,
        string geometryKey,
        string glyphBrushKey)
    {
        var row = new FrameworkElementFactory(typeof(StackPanel));
        row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        var glyph = new FrameworkElementFactory(typeof(WpfPath));
        glyph.Name = "Glyph";
        glyph.SetValue(WpfPath.WidthProperty, 12.0);
        glyph.SetValue(WpfPath.HeightProperty, 12.0);
        glyph.SetValue(WpfPath.DataProperty, IconGeometries.Resolve(scope, geometryKey));
        glyph.SetValue(WpfPath.StretchProperty, Stretch.Uniform);
        glyph.SetValue(WpfPath.StrokeThicknessProperty, 1.6);
        glyph.SetValue(WpfPath.StrokeStartLineCapProperty, PenLineCap.Round);
        glyph.SetValue(WpfPath.StrokeEndLineCapProperty, PenLineCap.Round);
        glyph.SetValue(WpfPath.StrokeLineJoinProperty, PenLineJoin.Round);
        glyph.SetValue(WpfPath.VerticalAlignmentProperty, VerticalAlignment.Center);
        glyph.SetResourceReference(WpfPath.StrokeProperty, glyphBrushKey);
        var label = new FrameworkElementFactory(typeof(TextBlock));
        label.SetValue(TextBlock.MarginProperty, new Thickness(5, 0, 0, 0));
        label.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        label.SetValue(TextBlock.TextProperty, new System.Windows.Data.Binding());
        row.AppendChild(glyph);
        row.AppendChild(label);
        return new DataTemplate { VisualTree = row };
    }
}

/// <summary>
/// #156：退出控件朗读的文本（Web aria-hidden 的 WPF 映射——不产生自动化 peer，元素整体
/// 不进 UIA 树，装饰手写体与分段裸数字因此不再被当作独立内容控件朗读）。
/// 不携带信息语义：信息一律由携带可访问名的宿主控件（如图标按钮、分段按钮名）承担。
/// 渲染与 <see cref="TextBlock"/> 完全一致，只影响自动化树。
/// </summary>
internal sealed class SilentTextBlock : TextBlock
{
    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}

/// <summary>
/// #408：退出控件朗读的装饰插画（空态玩偶等纯视觉插图不产生 ImageAutomationPeer，
/// 避免讲述人在 UIA 内容视图中读出无意义的空图片节点）。
/// </summary>
public sealed class SilentDecorativeImage : System.Windows.Controls.Image
{
    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}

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

// #360：Popup.Child / ContextMenu 模板根仍是动效与命中宿主；Margin 是它外围的透明安全槽。
// 后续定位与动效通过这里的公开内部 seam 区分可视 Surface 和包含安全槽的外槽，不把两者混为一边界。
internal static class OverlaySurfaceMaterial
{
    internal const string SafetySlotResourceKey = "OverlaySafetySlotThickness";

    internal static void Apply(Border surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        surface.Style = (Style)Application.Current.FindResource("OverlaySurfaceStyle");
        surface.SetResourceReference(Border.BackgroundProperty, "OverlaySurfaceBrush");
        surface.SetResourceReference(Border.BorderBrushProperty, "OverlayBorderBrush");
        surface.SetResourceReference(Border.CornerRadiusProperty, "RadiusOverlay");
        ApplySafetySlot(surface);
        surface.BorderThickness = new Thickness(1);
    }

    internal static void Apply(Popup popup)
    {
        ArgumentNullException.ThrowIfNull(popup);
        var surface = popup.Child as Border ?? throw new InvalidOperationException("弹层必须先设置可视 Border Surface。");
        Apply(surface);
        popup.HorizontalOffset = TransparentSlotPlacementOffset(surface);
    }

    internal static double TransparentSlotPlacementOffset(FrameworkElement popupContent)
    {
        ArgumentNullException.ThrowIfNull(popupContent);
        var safetySlot = (Thickness)Application.Current.FindResource(SafetySlotResourceKey);
        return popupContent.Margin == safetySlot ? -safetySlot.Left : 0;
    }

    internal static FrameworkElement ResolveVisibleSurface(Popup popup)
    {
        ArgumentNullException.ThrowIfNull(popup);
        if (popup.Child is Calendar calendar)
        {
            calendar.ApplyTemplate();
            return calendar.Template?.FindName("Surface", calendar) as Border ?? (FrameworkElement)calendar;
        }

        return popup.Child as FrameworkElement
            ?? throw new InvalidOperationException("弹层缺少可视 Surface。");
    }

    internal static void ApplySafetySlot(FrameworkElement popupContent)
    {
        ArgumentNullException.ThrowIfNull(popupContent);
        popupContent.SetResourceReference(FrameworkElement.MarginProperty, SafetySlotResourceKey);
    }

    internal static Size MeasureOuterSlot(FrameworkElement popupContent)
    {
        ArgumentNullException.ThrowIfNull(popupContent);
        var slot = popupContent.Margin;
        return new Size(
            popupContent.ActualWidth + slot.Left + slot.Right,
            popupContent.ActualHeight + slot.Top + slot.Bottom);
    }
}

internal static class PopupFocusLifecycle
{
    // Dynamic note rows replace their menus on refresh. Keep lifecycle state on
    // the popup so registration cannot root discarded menus or their host tree.
    private static readonly DependencyProperty IsAttachedProperty = DependencyProperty.RegisterAttached(
        "IsAttached", typeof(bool), typeof(PopupFocusLifecycle), new PropertyMetadata(false));
    private static readonly DependencyProperty ClipTargetProperty = DependencyProperty.RegisterAttached(
        "ClipTarget", typeof(FrameworkElement), typeof(PopupFocusLifecycle), new PropertyMetadata(null));
    private static readonly DependencyProperty RightAxisTargetProperty = DependencyProperty.RegisterAttached(
        "RightAxisTarget", typeof(FrameworkElement), typeof(PopupFocusLifecycle), new PropertyMetadata(null));

    public static void Attach(
        Popup popup,
        UIElement trigger,
        Func<IInputElement?> initialFocus,
        Action? onEscapeBeforeClose = null)
    {
        ArgumentNullException.ThrowIfNull(popup);
        ArgumentNullException.ThrowIfNull(trigger);
        ArgumentNullException.ThrowIfNull(initialFocus);

        if (IsAttached(popup))
        {
            return;
        }

        if (popup.Child is not UIElement surface)
        {
            throw new InvalidOperationException("弹层必须先设置可聚焦的内容容器。");
        }

        popup.SetValue(IsAttachedProperty, true);

        // #153：弹层焦点生命周期补齐层内 Tab 循环——从最后一个可聚焦项继续 Tab 回到首项，
        // 焦点不得逃到被挡住的宿主窗口而弹层仍开着（父票键盘裁决：打开聚焦首项、Esc 关并归还、层内 Tab 循环）。
        KeyboardNavigation.SetTabNavigation(surface, KeyboardNavigationMode.Cycle);

        var suppressClickToggle = false;
        trigger.AddHandler(
            UIElement.PreviewMouseLeftButtonDownEvent,
            new MouseButtonEventHandler((_, _) =>
            {
                suppressClickToggle = popup.IsOpen;
            }),
            true);
        trigger.AddHandler(
            ButtonBase.ClickEvent,
            new RoutedEventHandler((_, eventArgs) =>
            {
                if (!suppressClickToggle)
                {
                    return;
                }

                suppressClickToggle = false;
                PopupMotionBehavior.Close(popup);
                eventArgs.Handled = true;
            }),
            true);
        trigger.AddHandler(
            Keyboard.PreviewKeyDownEvent,
            new KeyEventHandler((_, eventArgs) =>
            {
                if (eventArgs.Key != Key.Escape)
                {
                    return;
                }

                if (popup.IsOpen)
                {
                    onEscapeBeforeClose?.Invoke();
                }

                // #242：Esc 是应用处理的键盘路径，立即关闭、不保留退出阶段。
                PopupMotionBehavior.Close(popup, immediate: true);
                eventArgs.Handled = true;
                RestoreTriggerFocus(trigger);
                trigger.Dispatcher.BeginInvoke(
                    System.Windows.Threading.DispatcherPriority.Input,
                    new Action(() =>
                    {
                        RestoreTriggerFocus(trigger);
                    }));
            }),
            true);

        popup.Opened += (_, _) =>
        {
            ClampPopupToCanvas(popup);
            popup.Dispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.Input,
                new Action(() =>
                {
                    if (popup.IsOpen &&
                        !PopupMotionBehavior.IsClosing(popup) &&
                        initialFocus() is { } target)
                    {
                        Keyboard.Focus(target);
                    }
                }));
        };
        surface.AddHandler(
            Keyboard.PreviewKeyDownEvent,
            new KeyEventHandler((_, eventArgs) =>
            {
                if (eventArgs.Key != Key.Escape || !popup.IsOpen)
                {
                    return;
                }

                if (HasOpenNestedDropDown(surface))
                {
                    return;
                }

                onEscapeBeforeClose?.Invoke();
                PopupMotionBehavior.Close(popup, immediate: true);
                eventArgs.Handled = true;
                trigger.Dispatcher.BeginInvoke(
                    System.Windows.Threading.DispatcherPriority.Input,
                    new Action(() =>
                    {
                        RestoreTriggerFocus(trigger);
                    }));
            }),
            true);
    }

    private static void RestoreTriggerFocus(UIElement trigger)
    {
        if (!trigger.IsEnabled)
        {
            return;
        }

        if (Window.GetWindow(trigger) is { } window)
        {
            window.Activate();
            FocusManager.SetFocusedElement(window, trigger);
        }

        trigger.Focusable = true;
        trigger.Focus();
        Keyboard.Focus(trigger);
    }

    public static void ClipToCanvas(Popup popup, FrameworkElement canvas, FrameworkElement? rightAxisTarget = null)
    {
        ArgumentNullException.ThrowIfNull(popup);
        ArgumentNullException.ThrowIfNull(canvas);
        popup.SetValue(ClipTargetProperty, canvas);
        popup.SetValue(RightAxisTargetProperty, rightAxisTarget);
        if (popup.Child is FrameworkElement content)
        {
            // #362：标签等内容可在 Opened 后继续完成测量；可视尺寸变化时重算同一右轴。
            content.SizeChanged += (_, _) =>
            {
                if (popup.IsOpen)
                {
                    ClampPopupToCanvas(popup);
                }
            };
        }
    }

    private static void ClampPopupToCanvas(Popup popup)
    {
        if (popup.GetValue(ClipTargetProperty) is not FrameworkElement canvas ||
            popup.Child is not FrameworkElement child)
        {
            return;
        }

        var rightAxisTarget = popup.GetValue(RightAxisTargetProperty) as FrameworkElement;
        void Apply()
        {
            if (!popup.IsOpen || popup.PlacementTarget is not FrameworkElement target)
            {
                return;
            }

            var surface = OverlaySurfaceMaterial.ResolveVisibleSurface(popup);
            canvas.UpdateLayout();
            child.UpdateLayout();
            surface.UpdateLayout();
            target.UpdateLayout();
            rightAxisTarget?.UpdateLayout();
            if (canvas.ActualWidth <= 0 || surface.ActualWidth <= 0 ||
                rightAxisTarget is { ActualWidth: <= 0 })
            {
                return;
            }

            var dip = VisualTreeHelper.GetDpi(surface).PixelsPerDip;
            if (dip <= 0)
            {
                dip = 1;
            }

            var baseHorizontalOffset = OverlaySurfaceMaterial.TransparentSlotPlacementOffset(child);
            popup.HorizontalOffset = baseHorizontalOffset;
            Point desired;
            Point targetLeft;
            try
            {
                // #362：主窗筛选/标签弹层显式跟随当前工作区命令栏右轴；其他共享 Popup 保留原 Canvas 夹取。
                var rightAxisOnCanvas = rightAxisTarget is null
                    ? canvas.ActualWidth - 8
                    : rightAxisTarget.TranslatePoint(new Point(rightAxisTarget.ActualWidth, 0), canvas).X;
                // 窄窗横滚时命令栏右端可能尚未进入视口；滚到右侧后仍对齐原工作区轴。
                if (rightAxisTarget is not null && canvas is ScrollViewer { ViewportWidth: > 0 } host)
                {
                    rightAxisOnCanvas = Math.Min(rightAxisOnCanvas, host.ViewportWidth);
                    // 先让长标签按可见宽度换行，再用重新测量的表面宽度贴齐右轴。
                    var availableWidth = Math.Max(surface.MinWidth, rightAxisOnCanvas);
                    if (surface.MaxWidth != availableWidth)
                    {
                        surface.MaxWidth = availableWidth;
                        surface.UpdateLayout();
                    }
                }
                desired = canvas.PointToScreen(new Point(rightAxisOnCanvas, 0));
                targetLeft = target.PointToScreen(new Point(0, 0));
            }
            catch (InvalidOperationException)
            {
                return;
            }

            // 目标边和宽度都属于可视 Surface；透明外槽可越出右轴，不参与可视边框对齐。
            var surfaceRight = targetLeft.X + ((baseHorizontalOffset + surface.ActualWidth) * dip);
            var overflow = surfaceRight - desired.X;
            popup.HorizontalOffset = baseHorizontalOffset - (overflow / dip);
        }

        Apply();
        popup.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Apply);
        popup.Dispatcher.BeginInvoke(DispatcherPriority.Render, Apply);
    }

    internal static bool IsAttached(Popup popup) => (bool)popup.GetValue(IsAttachedProperty);

    private static bool HasOpenNestedDropDown(DependencyObject root)
    {
        var pending = new Queue<DependencyObject>();
        pending.Enqueue(root);
        while (pending.Count > 0)
        {
            var current = pending.Dequeue();
            if (current is DatePicker { IsDropDownOpen: true } ||
                current is ComboBox { IsDropDownOpen: true })
            {
                return true;
            }

            var childCount = VisualTreeHelper.GetChildrenCount(current);
            for (var index = 0; index < childCount; index++)
            {
                pending.Enqueue(VisualTreeHelper.GetChild(current, index));
            }
        }

        return false;
    }
}

internal static class TagColorSwatch
{
    internal static Border Create(FrameworkElement scope, TagRecord tag, string automationId)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(tag);
        var swatch = new Border
        {
            Uid = tag.Id,
            Width = 10,
            Height = 10,
            CornerRadius = new CornerRadius(3),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Focusable = false
        };
        AutomationProperties.SetAutomationId(swatch, automationId);
        swatch.SetResourceReference(Border.BorderBrushProperty, "ControlBorderBrush");
        if (TryParseBrush(tag.Color) is { } saved)
        {
            ApplicationTheme.ApplyContrastAwareBrush(swatch, Border.BackgroundProperty, saved, "TagBrush");
        }
        else
        {
            swatch.SetResourceReference(Border.BackgroundProperty, "TagBrush");
        }

        return swatch;
    }

    internal static Brush? TryParseBrush(string? color)
    {
        if (string.IsNullOrWhiteSpace(color)) return null;
        try
        {
            return new BrushConverter().ConvertFromString(color) as Brush;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

internal static class SharedTagChip
{
    internal static void Populate(
        FrameworkElement scope,
        WrapPanel panel,
        IReadOnlyList<TagRecord> availableTags,
        IReadOnlyList<string> tagIds,
        double rowGap = 0)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(panel);
        panel.Children.Clear();
        foreach (var tag in availableTags.Where(tag => tagIds.Contains(tag.Id, StringComparer.OrdinalIgnoreCase)))
        {
            // #364：三个表面共享同一 '# '、8/2、全圆角、深暖墨与 1 DIP 暖细边。
            // 单枚仍不折字，长标签省略并保留全文 ToolTip；集合由 WrapPanel 折行。
            var text = new TextBlock
            {
                FontSize = (double)scope.FindResource("TypeCaptionFontSize"),
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            ColorEmojiText.SetText(text, $"# {tag.Name}");
            text.SetResourceReference(TextBlock.ForegroundProperty, "TagChipTextBrush");
            var chip = new Border
            {
                Uid = tag.Id,
                MaxWidth = MainWindow.TagChipMaxWidth,
                Margin = new Thickness(0, rowGap, 4, 0),
                Padding = new Thickness(8, 2, 8, 2),
                BorderThickness = new Thickness(1),
                Child = text,
                ToolTip = tag.Name,
                SnapsToDevicePixels = true,
                UseLayoutRounding = true
            };
            AutomationProperties.SetAutomationId(chip, "SharedTagChip");
            chip.SetResourceReference(Border.CornerRadiusProperty, "RadiusPill");
            chip.SetResourceReference(Border.BorderBrushProperty, "TagChipBorderBrush");
            if (TagColorSwatch.TryParseBrush(tag.Color) is { } saved)
            {
                ApplicationTheme.ApplyContrastAwareBrush(chip, Border.BackgroundProperty, saved, "TagBrush");
            }
            else
            {
                chip.SetResourceReference(Border.BackgroundProperty, "TagBrush");
            }

            panel.Children.Add(chip);
        }
    }
}

internal sealed class TagSelector : Grid
{
    private readonly Button _trigger;
    private readonly Popup _popup;
    private readonly Border _surface;
    private readonly TextBox _search;
    private readonly TextBlock _error;
    private readonly Button _create;
    private readonly StackPanel _items;
    private readonly TextBlock _triggerText;
    private IReadOnlyList<TagRecord> _tags = Array.Empty<TagRecord>();
    private bool _rendering;

    public TagSelector()
    {
        _triggerText = new TextBlock
        {
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Text = "选择标签"
        };
        var triggerContent = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
        var tagGlyph = new System.Windows.Shapes.Path
        {
            Width = 20,
            Height = 20,
            Data = IconGeometries.Resolve(this, IconGeometries.Tag),
            StrokeThickness = 1.6,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            VerticalAlignment = VerticalAlignment.Center
        };
        tagGlyph.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "MutedBrush");
        triggerContent.Children.Add(tagGlyph);
        triggerContent.Children.Add(_triggerText);
        _trigger = UiAccessibility.Name(
            new Button
            {
                Content = triggerContent,
                MinWidth = 116,
                Padding = new Thickness(16, 0, 8, 0),
                Style = (Style)FindResource("SecondaryButton")
            },
            "选择标签");
        Children.Add(_trigger);

        var unitSpacing = SpacingTokens.Resolve(this, SpacingTokens.Unit);
        _search = UiAccessibility.Name(
            new TextBox { MaxLength = 30, Margin = new Thickness(0, 0, 0, unitSpacing) },
            "搜索或新建标签");
        _search.TextChanged += (_, _) =>
        {
            ClearCreateError();
            RenderItems();
        };

        _error = new TextBlock
        {
            Margin = new Thickness(0, 0, 0, unitSpacing),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };
        _error.SetResourceReference(TextBlock.FontSizeProperty, "TypeCaptionFontSize");
        _error.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        AutomationProperties.SetAutomationId(_error, "TagSelectorCreateError");
        UiAccessibility.MarkLive(_error);

        _create = UiAccessibility.Name(
            new Button
            {
                Content = "新建标签",
                IsDefault = false,
                Visibility = Visibility.Collapsed,
                Style = (Style)FindResource("PrimaryButton"),
                Margin = new Thickness(0, unitSpacing, 0, 0)
            },
            "新建当前搜索标签");
        _create.Click += (_, _) =>
        {
            var name = _search.Text.Trim();
            if (name.Length > 0)
            {
                CreateRequested?.Invoke(this, name);
            }
            else
            {
                ShowCreateError("请输入标签名称。");
            }
        };

        _items = new StackPanel();
        var panel = new StackPanel { Margin = new Thickness(10) };
        panel.Children.Add(_search);
        panel.Children.Add(_error);
        var itemsScroller = new ScrollViewer
        {
            Content = _items,
            MaxHeight = 220,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        itemsScroller.SetResourceReference(FocusVisualStyleProperty, "MainKeyboardFocusVisual");
        panel.Children.Add(itemsScroller);
        panel.Children.Add(_create);

        _surface = new Border
        {
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, unitSpacing, 0, 0),
            Child = panel,
            MinWidth = 230
        };
        // #360：标签选择浮层与四个业务弹层共享纯暖瓷 Surface、透明安全槽和弥散阴影。
        _popup = new Popup
        {
            PlacementTarget = _trigger,
            Placement = PlacementMode.Bottom,
            AllowsTransparency = true,
            StaysOpen = false,
            PopupAnimation = PopupAnimation.None,
            Child = _surface
        };
        OverlaySurfaceMaterial.Apply(_popup);
        // 原 Surface.Margin.Top=SpacingUnit(8)；安全槽已占 6，补 2 DIP 保持可视顶缘不动。
        _popup.VerticalOffset = 2;
        _popup.Closed += (_, _) => ClearCreateError();
        PopupMotionBehavior.Attach(_popup);
        PopupFocusLifecycle.Attach(_popup, _trigger, () => _search);
        var triggerKeyboardInitiated = false;
        _trigger.PreviewKeyDown += (_, args) =>
        {
            if (args.Key is Key.Space or Key.Enter && MainShortcutInput.ResolveModifiers(args) == ModifierKeys.None)
            {
                triggerKeyboardInitiated = true;
            }
        };
        _trigger.PreviewMouseLeftButtonDown += (_, _) => triggerKeyboardInitiated = false;
        _trigger.LostKeyboardFocus += (_, _) => triggerKeyboardInitiated = false;
        _trigger.Unloaded += (_, _) => triggerKeyboardInitiated = false;
        _trigger.Click += (_, _) =>
        {
            var immediate = triggerKeyboardInitiated;
            triggerKeyboardInitiated = false;
            PopupMotionBehavior.ToggleWithMode(_popup, immediate);
        };
        Children.Add(_popup);
    }

    public event EventHandler? SelectionChanged;

    public event Action<object?, string>? CreateRequested;

    internal event EventHandler? CreateErrorCleared;

    internal void ShowCreateError(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            ClearCreateError();
            return;
        }

        UiAccessibility.Announce(_error, message, block =>
        {
            AutomationProperties.SetHelpText(block, message);
            block.Visibility = Visibility.Visible;
        });
        AutomationProperties.SetHelpText(_search, message);
        InputErrorState.SetHasError(_search, true);
        if (_popup.IsOpen && !PopupMotionBehavior.IsClosing(_popup))
        {
            _search.Focus();
            Keyboard.Focus(_search);
            _search.CaretIndex = _search.Text.Length;
        }
    }

    internal void ClearCreateError()
    {
        var previousMessage = _error.Text;
        if (string.IsNullOrEmpty(previousMessage) &&
            _error.Visibility != Visibility.Visible &&
            !InputErrorState.GetHasError(_search))
        {
            return;
        }

        UiAccessibility.Announce(_error, string.Empty, block =>
        {
            AutomationProperties.SetHelpText(block, string.Empty);
            block.Visibility = Visibility.Collapsed;
        });
        InputErrorState.SetHasError(_search, false);
        if (!string.IsNullOrEmpty(previousMessage) &&
            string.Equals(
                AutomationProperties.GetHelpText(_search),
                previousMessage,
                StringComparison.Ordinal))
        {
            AutomationProperties.SetHelpText(_search, string.Empty);
        }

        CreateErrorCleared?.Invoke(this, EventArgs.Empty);
    }

    public HashSet<string> SelectedTagIds { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsPopupOpen
    {
        get => _popup.IsOpen;
        set
        {
            if (value)
            {
                PopupMotionBehavior.Open(_popup);
            }
            else
            {
                PopupMotionBehavior.Close(_popup);
            }
        }
    }

    public bool CreateActionVisible => _create.Visibility == Visibility.Visible;

    public string SummaryText => _triggerText.Text;

    public bool CreateButtonIsDefault => _create.IsDefault;

    internal Popup Popup => _popup;

    internal Button PopupTrigger => _trigger;

    internal TextBox PopupInitialFocus => _search;

    internal bool PopupSurfaceFollowsActiveTheme =>
        ReferenceEquals(_surface.Background, Application.Current.FindResource("OverlaySurfaceBrush")) &&
        ReferenceEquals(_surface.BorderBrush, Application.Current.FindResource("OverlayBorderBrush"));

    public bool ProbeCreateAction(string query)
    {
        _search.Text = query;
        return _create.Visibility == Visibility.Visible;
    }

    public void SetTags(IReadOnlyList<TagRecord> tags)
    {
        _tags = tags;
        SelectedTagIds.RemoveWhere(id => !_tags.Any(
            tag => string.Equals(tag.Id, id, StringComparison.OrdinalIgnoreCase)));
        RenderItems();
        UpdateSummary();
    }

    public void SetSelection(IEnumerable<string> tagIds)
    {
        SelectedTagIds.Clear();
        foreach (var id in tagIds)
        {
            SelectedTagIds.Add(id);
        }

        RenderItems();
        UpdateSummary();
    }

    private void RenderItems()
    {
        if (_rendering)
        {
            return;
        }

        _rendering = true;
        try
        {
            _items.Children.Clear();
            var query = _search.Text.Trim();
            var visibleTags = _tags.Where(tag =>
                query.Length == 0 ||
                tag.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase));
            foreach (var tag in visibleTags)
            {
                var content = new StackPanel { Orientation = Orientation.Horizontal };
                var swatch = TagColorSwatch.Create(this, tag, "TagSelectorColorSwatch");
                swatch.Margin = new Thickness(0, 0, 6, 0);
                content.Children.Add(swatch);
                var tagNameText = new TextBlock
                {
                    VerticalAlignment = VerticalAlignment.Center
                };
                ColorEmojiText.SetText(tagNameText, tag.Name);
                content.Children.Add(tagNameText);
                var checkBox = UiAccessibility.Name(
                    new CheckBox
                    {
                        Content = content,
                        IsChecked = SelectedTagIds.Contains(tag.Id),
                        Tag = tag.Id,
                        Uid = tag.Id,
                        Margin = new Thickness(2, 3, 2, 3)
                    },
                    $"标签 {tag.Name}");
                checkBox.Checked += OnTagChecked;
                checkBox.Unchecked += OnTagChecked;
                _items.Children.Add(checkBox);
            }

            _create.Visibility =
                query.Length > 0 &&
                !_tags.Any(tag => string.Equals(tag.Name, query, StringComparison.OrdinalIgnoreCase))
                    ? Visibility.Visible
                    : Visibility.Collapsed;
        }
        finally
        {
            _rendering = false;
        }
    }

    private void OnTagChecked(object sender, RoutedEventArgs eventArgs)
    {
        if (_rendering || sender is not CheckBox { Tag: string id } checkBox)
        {
            return;
        }

        if (checkBox.IsChecked == true)
        {
            SelectedTagIds.Add(id);
        }
        else
        {
            SelectedTagIds.Remove(id);
        }

        UpdateSummary();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateSummary()
    {
        var names = _tags
            .Where(tag => SelectedTagIds.Contains(tag.Id))
            .Select(tag => tag.Name)
            .ToArray();
        var text = names.Length switch
        {
            0 => "选择标签",
            1 => names[0],
            2 => $"{names[0]}、{names[1]}",
            _ => $"{names[0]} +{names.Length - 1}"
        };
        if (text.Length > 18)
        {
            text = ColorEmojiText.TruncateSafe(text, 16);
        }

        var fullSelection = string.Join("、", names);
        ColorEmojiText.SetText(_triggerText, text);
        _trigger.ToolTip = names.Length == 0 ? "选择标签" : $"已选标签：{fullSelection}";
        UiAccessibility.Name(_trigger, names.Length == 0 ? "选择标签" : $"已选标签：{fullSelection}");
    }
}

internal static class WpfUiPickerStyles
{
    private static readonly ResourceDictionary Library = CreateLibrary();

    // WPF-UI supports the standard WPF DatePicker and ComboBox through styles.
    // Keep its implicit styles out of Application.Resources: only these explicit
    // base styles, and the tokens scoped to each style, enter the picker family.
    public static Style DatePicker { get; } = CreateScopedStyle("DefaultDatePickerStyle");
    public static Style ComboBox { get; } = CreateScopedStyle("DefaultComboBoxStyle");
    public static Style ComboBoxItem { get; } = CreateScopedStyle("DefaultComboBoxItemStyle");
    public static Style ToggleButton { get; } = CreateScopedStyle("DefaultComboBoxToggleButtonStyle");

    private static ResourceDictionary CreateLibrary()
    {
        var resources = new ResourceDictionary();
        resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary
        {
            Theme = Wpf.Ui.Appearance.ApplicationTheme.Light
        });
        resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
        return resources;
    }

    private static Style CreateScopedStyle(string name)
    {
        var libraryStyle = (Style)Library[name];
        var style = new Style(libraryStyle.TargetType, libraryStyle);
        style.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary
        {
            Theme = Wpf.Ui.Appearance.ApplicationTheme.Light
        });
        return style;
    }

    internal static bool IsBasedOn(Style? style, Style libraryStyle)
    {
        for (var current = style; current is not null; current = current.BasedOn)
        {
            if (ReferenceEquals(current, libraryStyle))
            {
                return true;
            }
        }

        return false;
    }
}

internal readonly record struct CalendarPopupPlacementResult(
    PlacementMode Placement,
    double HorizontalOffset,
    double VerticalOffset);

internal static class CalendarPopupPlacement
{
    internal const double TriggerGap = 4.0;
    internal const double EdgeMargin = 8.0;
    // PART_TextBox sits 1 DIP inside DatePicker's ContentSlot border; WPF Popup anchors
    // PART_Calendar's layout box against PART_TextBox while expanding PopupRoot by Margin.
    private const double InnerSlotInset = 1.0;

    internal static CalendarPopupPlacementResult Compute(
        Rect pickerBounds,
        Size surfaceSize,
        Thickness safetySlot,
        Size ownerSize)
    {
        var width = Math.Max(1.0, surfaceSize.Width);
        var height = Math.Max(1.0, surfaceSize.Height);
        var ownerW = Math.Max(1.0, ownerSize.Width);
        var ownerH = Math.Max(1.0, ownerSize.Height);

        // Horizontal: align visible surface left with picker left, clamping within [EdgeMargin, ownerW - EdgeMargin].
        var desiredLeft = pickerBounds.Left;
        var maxLeft = Math.Max(EdgeMargin, ownerW - EdgeMargin - width);
        var clampedLeft = Math.Clamp(desiredLeft, EdgeMargin, maxLeft);
        var horizontalOffset = (clampedLeft - pickerBounds.Left) - InnerSlotInset;

        // Vertical: prefer below picker; flip above if below overflows owner and above fits; otherwise clamp inside owner.
        var spaceBelow = ownerH - EdgeMargin - pickerBounds.Bottom;
        var spaceAbove = pickerBounds.Top - EdgeMargin;
        PlacementMode placement;
        double verticalOffset;

        if (spaceBelow >= height + TriggerGap)
        {
            placement = PlacementMode.Bottom;
            verticalOffset = TriggerGap - InnerSlotInset;
        }
        else if (spaceAbove >= height + TriggerGap)
        {
            placement = PlacementMode.Top;
            verticalOffset = -(TriggerGap - InnerSlotInset);
        }
        else if (spaceAbove >= spaceBelow)
        {
            placement = PlacementMode.Top;
            var desiredSurfaceTop = pickerBounds.Top - TriggerGap - height;
            var clampedSurfaceTop = Math.Clamp(desiredSurfaceTop, EdgeMargin, Math.Max(EdgeMargin, ownerH - EdgeMargin - height));
            var desiredSurfaceBottom = clampedSurfaceTop + height;
            verticalOffset = (desiredSurfaceBottom - pickerBounds.Top) + InnerSlotInset;
        }
        else
        {
            placement = PlacementMode.Bottom;
            var desiredSurfaceTop = pickerBounds.Bottom + TriggerGap;
            var clampedSurfaceTop = Math.Clamp(desiredSurfaceTop, EdgeMargin, Math.Max(EdgeMargin, ownerH - EdgeMargin - height));
            verticalOffset = (clampedSurfaceTop - pickerBounds.Bottom) - InnerSlotInset;
        }

        _ = safetySlot;
        return new CalendarPopupPlacementResult(placement, horizontalOffset, verticalOffset);
    }
}

// #397：年视图与十年视图严格采用 3 列 × 4 行网格。WPF 内置 CalendarItem 默认以 3 行 × 4 列写入
// Grid.Row/Column，在子元素挂入与测量前统一按 3 列重排（不改变 DataContext 与 12 格顺序）。
internal sealed class CalendarYearViewGrid : Grid
{
    private const int YearViewColumns = 3;

    protected override void OnVisualChildrenChanged(DependencyObject visualAdded, DependencyObject visualRemoved)
    {
        base.OnVisualChildrenChanged(visualAdded, visualRemoved);
        ReflowThreeByFour();
    }

    protected override Size MeasureOverride(Size constraint)
    {
        ReflowThreeByFour();
        return base.MeasureOverride(constraint);
    }

    private void ReflowThreeByFour()
    {
        var index = 0;
        foreach (UIElement child in InternalChildren)
        {
            var targetRow = index / YearViewColumns;
            var targetCol = index % YearViewColumns;
            if (GetRow(child) != targetRow)
            {
                SetRow(child, targetRow);
            }

            if (GetColumn(child) != targetCol)
            {
                SetColumn(child, targetCol);
            }

            index++;
        }
    }
}

internal sealed class WpfUiDatePicker : DatePicker
{
    private static readonly CoerceValueCallback? BaseCoerceSelectedDate =
        SelectedDateProperty.GetMetadata(typeof(DatePicker)).CoerceValueCallback;
    private DatePickerTextBox? _textBox;
    private Calendar? _openCalendar;
    private bool _returnFocusAfterClose;
    private DateTime? _selectedDateAtOpen;
    private bool _handlingEscapeSelection;

    static WpfUiDatePicker()
    {
        IsDropDownOpenProperty.OverrideMetadata(typeof(WpfUiDatePicker),
            new FrameworkPropertyMetadata(false, (owner, args) =>
            {
                if (args.NewValue is true)
                {
                    // A retained popup does not raise CalendarOpened again.
                    // Reopening cancels the previous Escape focus request.
                    var picker = (WpfUiDatePicker)owner;
                    picker._returnFocusAfterClose = false;
                    picker._selectedDateAtOpen = picker.SelectedDate;
                    picker.AdjustPopupPlacement();
                }
            }));
        SelectedDateProperty.OverrideMetadata(typeof(WpfUiDatePicker),
            new FrameworkPropertyMetadata(null, null, CoerceSelectedDate));
    }

    internal bool FocusCalendarTrigger()
    {
        ApplyTemplate();
        if (GetTemplateChild("PART_Button") is Button trigger && trigger.IsVisible && trigger.IsEnabled)
        {
            trigger.Focusable = true;
            if (Window.GetWindow(this) is { } owner)
            {
                FocusManager.SetFocusedElement(owner, trigger);
            }

            trigger.Focus();
            Keyboard.Focus(trigger);
            return true;
        }

        Focus();
        Keyboard.Focus(this);
        return IsKeyboardFocusWithin;
    }

    private static object CoerceSelectedDate(DependencyObject owner, object value)
    {
        var picker = (WpfUiDatePicker)owner;
        // WPF's day-button handler runs even for handled Escape keys and uses
        // the last physical opening's snapshot. Replace that value before the
        // base coercion can update Calendar or raise selection notifications.
        var candidate = picker._handlingEscapeSelection ? picker._selectedDateAtOpen : value;
        return BaseCoerceSelectedDate is { } coerce ? coerce(owner, candidate!) : candidate!;
    }

    public override void OnApplyTemplate()
    {
        DetachOpenCalendar();
        base.OnApplyTemplate();
        _textBox = GetTemplateChild("PART_TextBox") as DatePickerTextBox;
        if (_textBox is not null)
        {
            _textBox.IsReadOnly = true;
            _textBox.Focusable = false;
            _textBox.ApplyTemplate();
            // #139: TextBoxBase copies Padding to the content host. The warm
            // template already applies it as Margin, so count it only once.
            if (_textBox.Template?.FindName("PART_ContentHost", _textBox) is ScrollViewer host)
            {
                host.Padding = default;
            }
        }

        WriteSelectedDateText();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs eventArgs)
    {
        if (eventArgs.Key == Key.Escape && IsDropDownOpen)
        {
            CancelOpenCalendarWithEscape(eventArgs);
            return;
        }

        base.OnPreviewKeyDown(eventArgs);
    }

    protected override void OnSelectedDateChanged(SelectionChangedEventArgs eventArgs)
    {
        base.OnSelectedDateChanged(eventArgs);
        WriteSelectedDateText();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs eventArgs)
    {
        base.OnLostKeyboardFocus(eventArgs);
        WriteSelectedDateText();
    }

    protected override void OnCalendarOpened(RoutedEventArgs eventArgs)
    {
        base.OnCalendarOpened(eventArgs);
        DetachOpenCalendar();
        _openCalendar = PickerTemplateParts.GetCalendar(this);
        if (_openCalendar is not null)
        {
            if (_openCalendar.DisplayMode != CalendarMode.Month)
            {
                _openCalendar.DisplayMode = CalendarMode.Month;
            }

            // 原生 DatePicker 打开路径会重写 Calendar.Margin；在 base.OnCalendarOpened 之后重接共享透明安全槽。
            OverlaySurfaceMaterial.ApplySafetySlot(_openCalendar);
            _openCalendar.AddHandler(Keyboard.PreviewKeyDownEvent, new KeyEventHandler(OnCalendarKeyDown), true);
            _openCalendar.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(OnCalendarPreviewMouseLeftButtonUp), true);
            _openCalendar.DisplayModeChanged += OnCalendarViewChanged;
            _openCalendar.DisplayDateChanged += OnCalendarDateChanged;
            _openCalendar.SizeChanged += OnCalendarSizeChanged;
            SyncCalendarNavigationAccessibility(_openCalendar);
            AdjustPopupPlacement();
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (IsDropDownOpen && _openCalendar is not null)
            {
                SyncCalendarNavigationAccessibility(_openCalendar);
                AdjustPopupPlacement();
            }
        }));
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
        {
            if (IsDropDownOpen && _openCalendar is not null)
            {
                Keyboard.Focus(_openCalendar);
            }
        }));
    }

    protected override void OnCalendarClosed(RoutedEventArgs eventArgs)
    {
        base.OnCalendarClosed(eventArgs);
        DetachOpenCalendar();
        WriteSelectedDateText();
        if (_returnFocusAfterClose)
        {
            _returnFocusAfterClose = false;
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
            {
                if (!IsDropDownOpen && GetTemplateChild("PART_Button") is Button trigger)
                {
                    trigger.Focusable = true;
                    if (Window.GetWindow(this) is { } owner)
                    {
                        owner.Activate();
                        FocusManager.SetFocusedElement(owner, trigger);
                    }

                    trigger.Focus();
                    Keyboard.Focus(trigger);
                }
            }));
        }
    }

    private void OnCalendarPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs eventArgs)
    {
        if (_openCalendar is { DisplayMode: CalendarMode.Month } &&
            IsInsideVisualType<CalendarDayButton>(eventArgs.OriginalSource as DependencyObject))
        {
            _returnFocusAfterClose = true;
        }
    }

    private void OnCalendarViewChanged(object? sender, CalendarModeChangedEventArgs eventArgs)
    {
        if (_openCalendar is not null)
        {
            SyncCalendarNavigationAccessibility(_openCalendar);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (IsDropDownOpen && _openCalendar is not null)
                {
                    SyncCalendarNavigationAccessibility(_openCalendar);
                    AdjustPopupPlacement();
                }
            }));
        }
    }

    private void OnCalendarDateChanged(object? sender, CalendarDateChangedEventArgs eventArgs)
    {
        if (_openCalendar is not null)
        {
            SyncCalendarNavigationAccessibility(_openCalendar);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (IsDropDownOpen && _openCalendar is not null)
                {
                    SyncCalendarNavigationAccessibility(_openCalendar);
                }
            }));
        }
    }

    private void OnCalendarSizeChanged(object sender, SizeChangedEventArgs eventArgs)
    {
        if (IsDropDownOpen)
        {
            AdjustPopupPlacement();
        }
    }

    private void OnCalendarKeyDown(object sender, KeyEventArgs eventArgs)
    {
        if (eventArgs.Key == Key.Escape && IsDropDownOpen)
        {
            CancelOpenCalendarWithEscape(eventArgs);
            return;
        }

        if (_openCalendar is null || !IsDropDownOpen)
        {
            return;
        }

        if (eventArgs.Key is Key.Enter or Key.Space &&
            _openCalendar.DisplayMode == CalendarMode.Month &&
            (IsInsideVisualType<CalendarDayButton>(eventArgs.OriginalSource as DependencyObject) ||
             Keyboard.FocusedElement is CalendarDayButton))
        {
            _returnFocusAfterClose = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.None &&
            eventArgs.Key is Key.Up or Key.Down &&
            _openCalendar.DisplayMode is CalendarMode.Year or CalendarMode.Decade)
        {
            StepYearViewVertically(_openCalendar, eventArgs.Key == Key.Down ? 3 : -3);
            eventArgs.Handled = true;
        }
    }

    private void CancelOpenCalendarWithEscape(KeyEventArgs eventArgs)
    {
        var selection = _selectedDateAtOpen;
        _handlingEscapeSelection = true;
        _returnFocusAfterClose = true;
        try
        {
            SetCurrentValue(SelectedDateProperty, selection);
            IsDropDownOpen = false;
            eventArgs.Handled = true;
        }
        finally
        {
            // Complete this key route before restoring the uncoerced
            // value. Send priority clears the guard before later input;
            // the cancelled native value must not survive for recoercion.
            Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() =>
            {
                try { SetCurrentValue(SelectedDateProperty, selection); }
                finally
                {
                    _handlingEscapeSelection = false;
                    CoerceValue(SelectedDateProperty);
                }
            }));
        }
    }

    private static void StepYearViewVertically(Calendar calendar, int deltaCells)
    {
        var current = (Keyboard.FocusedElement as CalendarButton)?.DataContext as DateTime?
            ?? calendar.DisplayDate;
        DateTime target;
        try
        {
            target = calendar.DisplayMode == CalendarMode.Year
                ? current.AddMonths(deltaCells)
                : current.AddYears(deltaCells);
        }
        catch (ArgumentOutOfRangeException)
        {
            return;
        }

        calendar.DisplayDate = target;
        calendar.UpdateLayout();
        if (calendar.Template?.FindName("PART_CalendarItem", calendar) is not CalendarItem item)
        {
            return;
        }

        item.ApplyTemplate();
        item.UpdateLayout();
        if (item.Template?.FindName("PART_YearView", item) is not Grid yearView)
        {
            return;
        }

        var match = yearView.Children.OfType<CalendarButton>()
            .FirstOrDefault(button => button.IsVisible && button.DataContext is DateTime d &&
                (calendar.DisplayMode == CalendarMode.Year
                    ? d.Year == target.Year && d.Month == target.Month
                    : d.Year == target.Year));
        if (match is not null)
        {
            match.Focus();
            Keyboard.Focus(match);
        }
    }

    private static void SyncCalendarNavigationAccessibility(Calendar calendar)
    {
        calendar.ApplyTemplate();
        if (calendar.Template?.FindName("PART_CalendarItem", calendar) is not CalendarItem item)
        {
            return;
        }

        item.ApplyTemplate();
        var (prevLabel, nextLabel, headerPrefix) = calendar.DisplayMode switch
        {
            CalendarMode.Year => ("上一年", "下一年", "切换年份范围视图"),
            CalendarMode.Decade => ("上一个十年", "下一个十年", "十年视图"),
            _ => ("上一个月", "下一个月", "切换月份或年份视图")
        };

        if (item.Template?.FindName("PART_PreviousButton", item) is Button prevButton)
        {
            AutomationProperties.SetName(prevButton, prevLabel);
            prevButton.ToolTip = prevLabel;
        }

        if (item.Template?.FindName("PART_NextButton", item) is Button nextButton)
        {
            AutomationProperties.SetName(nextButton, nextLabel);
            nextButton.ToolTip = nextLabel;
        }

        if (item.Template?.FindName("PART_HeaderButton", item) is Button headerButton)
        {
            var currentText = headerButton.Content?.ToString();
            var headerName = string.IsNullOrWhiteSpace(currentText)
                ? headerPrefix
                : $"{headerPrefix}，当前 {currentText}";
            AutomationProperties.SetName(headerButton, headerName);
        }
    }

    private void AdjustPopupPlacement()
    {
        if (GetTemplateChild("PART_Popup") is not Popup popup ||
            Window.GetWindow(this) is not { Content: FrameworkElement ownerRoot } ||
            ownerRoot.ActualWidth <= 0 || ownerRoot.ActualHeight <= 0 ||
            ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        Point pickerTopLeft;
        try
        {
            pickerTopLeft = TranslatePoint(new Point(0, 0), ownerRoot);
        }
        catch (InvalidOperationException)
        {
            return;
        }

        var pickerBounds = new Rect(pickerTopLeft, new Size(ActualWidth, ActualHeight));
        var calendar = PickerTemplateParts.GetCalendar(this);
        var safetySlot = calendar is not null && calendar.Margin != default
            ? calendar.Margin
            : TryFindResource(OverlaySurfaceMaterial.SafetySlotResourceKey) is Thickness slot
                ? slot
                : new Thickness(10, 6, 10, 14);
        var surfaceSize = calendar is { ActualWidth: > 1, ActualHeight: > 1 }
            ? new Size(calendar.ActualWidth, calendar.ActualHeight)
            : new Size(256, 275);
        var computed = CalendarPopupPlacement.Compute(
            pickerBounds,
            surfaceSize,
            safetySlot,
            new Size(ownerRoot.ActualWidth, ownerRoot.ActualHeight));

        if (popup.Placement != computed.Placement)
        {
            popup.Placement = computed.Placement;
        }

        if (Math.Abs(popup.HorizontalOffset - computed.HorizontalOffset) > 0.25)
        {
            popup.HorizontalOffset = computed.HorizontalOffset;
        }

        if (Math.Abs(popup.VerticalOffset - computed.VerticalOffset) > 0.25)
        {
            popup.VerticalOffset = computed.VerticalOffset;
        }
    }

    private static bool IsInsideVisualType<T>(DependencyObject? source) where T : DependencyObject
    {
        var current = source;
        while (current is not null)
        {
            if (current is T)
            {
                return true;
            }

            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    private void DetachOpenCalendar()
    {
        if (_openCalendar is not null)
        {
            _openCalendar.RemoveHandler(Keyboard.PreviewKeyDownEvent, new KeyEventHandler(OnCalendarKeyDown));
            _openCalendar.RemoveHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(OnCalendarPreviewMouseLeftButtonUp));
            _openCalendar.DisplayModeChanged -= OnCalendarViewChanged;
            _openCalendar.DisplayDateChanged -= OnCalendarDateChanged;
            _openCalendar.SizeChanged -= OnCalendarSizeChanged;
            _openCalendar = null;
        }
    }

    private void WriteSelectedDateText()
    {
        if (_textBox is not null)
        {
            _textBox.Text = SelectedDate is { } date
                ? DateDisplay.FullDate(DateOnly.FromDateTime(date))
                : string.Empty;
        }
    }
}

internal static class PickerTemplateParts
{

    internal static bool HasDatePickerContract(DatePicker picker)
    {
        picker.ApplyTemplate();
        return picker is WpfUiDatePicker &&
               WpfUiPickerStyles.IsBasedOn(picker.Style, WpfUiPickerStyles.DatePicker) &&
               picker.Template?.FindName("PART_TextBox", picker) is DatePickerTextBox &&
               picker.Template.FindName("PART_TextToggle", picker) is ToggleButton textToggle &&
               WpfUiPickerStyles.IsBasedOn(textToggle.Style, WpfUiPickerStyles.ToggleButton) &&
               picker.Template.FindName("PART_Button", picker) is Wpf.Ui.Controls.Button;
    }

    internal static ToggleButton? GetTextToggle(DatePicker picker)
    {
        picker.ApplyTemplate();
        return picker.Template?.FindName("PART_TextToggle", picker) as ToggleButton;
    }

    internal static Calendar? GetCalendar(DatePicker picker)
    {
        picker.ApplyTemplate();
        if (picker.Template?.FindName("PART_Popup", picker) is Popup popup &&
            popup.Child is Calendar popupCalendar)
        {
            return popupCalendar;
        }

        return picker.Template?.FindName("PART_Calendar", picker) as Calendar;
    }

    internal static bool HasComboBoxContract(ComboBox comboBox)
    {
        comboBox.ApplyTemplate();
        return WpfUiPickerStyles.IsBasedOn(comboBox.Style, WpfUiPickerStyles.ComboBox) &&
               GetTextToggle(comboBox) is { } textToggle &&
               WpfUiPickerStyles.IsBasedOn(textToggle.Style, WpfUiPickerStyles.ToggleButton) &&
               GetArrowToggle(comboBox) is not null &&
               GetSelectionPresenter(comboBox) is not null &&
               HasUnchangedArrowColumn(comboBox);
    }

    internal static ToggleButton? GetTextToggle(ComboBox comboBox)
    {
        comboBox.ApplyTemplate();
        return FindDescendant<ToggleButton>(
            comboBox,
            static candidate =>
                string.Equals(candidate.Name, "PART_TextToggle", StringComparison.Ordinal) &&
                !IsInsidePopup(candidate));
    }

    internal static ToggleButton? GetArrowToggle(ComboBox comboBox)
    {
        comboBox.ApplyTemplate();
        return FindDescendant<ToggleButton>(
            comboBox,
            static candidate =>
                candidate.ClickMode == ClickMode.Press &&
                !IsInsidePopup(candidate));
    }

    internal static ContentPresenter? GetSelectionPresenter(ComboBox comboBox)
    {
        comboBox.ApplyTemplate();
        return FindDescendant<ContentPresenter>(
            comboBox,
            static candidate => !IsInsidePopup(candidate));
    }

    internal static bool HasUnchangedArrowColumn(ComboBox comboBox)
    {
        comboBox.ApplyTemplate();
        var columns = FindDescendant<Grid>(
            comboBox,
            static candidate =>
                candidate.ColumnDefinitions.Count == 2 &&
                !IsInsidePopup(candidate))?.ColumnDefinitions;
        return columns is { Count: 2 } &&
               columns[1].Width.IsAbsolute &&
               Math.Abs(columns[1].Width.Value - 36) < 0.01;
    }

    private static bool IsInsidePopup(DependencyObject source)
    {
        var cursor = source;
        while (cursor is not null)
        {
            if (cursor is Popup)
            {
                return true;
            }

            cursor = VisualTreeHelper.GetParent(cursor);
        }

        return false;
    }

    private static T? FindDescendant<T>(DependencyObject root, Func<T, bool> predicate)
        where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match && predicate(match))
            {
                return match;
            }

            var nested = FindDescendant(child, predicate);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }
}
internal static class SecondaryWindowChrome
{
    public static bool IsInteractiveDragSource(DependencyObject source, DependencyObject headerRoot)
    {
        for (DependencyObject? current = source;
             current is not null && !ReferenceEquals(current, headerRoot);
             current = InputParent(current))
        {
            if (current is Control)
            {
                return true;
            }
        }

        return false;
    }

    public static void DragFromHeader(
        Window window,
        MouseButtonEventArgs eventArgs,
        DependencyObject headerRoot,
        Action markManual,
        ref int nativeDragRequestCount,
        ref int nativeDragCompletionCount)
    {
        if (eventArgs.ChangedButton != MouseButton.Left)
        {
            return;
        }

        if (eventArgs.OriginalSource is DependencyObject source &&
            IsInteractiveDragSource(source, headerRoot))
        {
            return;
        }

        eventArgs.Handled = true;
        nativeDragRequestCount++;
        try
        {
            window.DragMove();
            nativeDragCompletionCount++;
        }
        catch (InvalidOperationException)
        {
            // Synthetic or canceled gestures cannot establish a completed physical drag.
        }
        finally
        {
            markManual();
        }
    }

    private static DependencyObject? InputParent(DependencyObject current) => current switch
    {
        Visual => VisualTreeHelper.GetParent(current),
        FrameworkContentElement content => content.Parent,
        _ => LogicalTreeHelper.GetParent(current)
    };
}

// #365：共享滚动上下文提示。所有方向判断都来自 ScrollViewer 的实际 offset/viewport/extent；
// 非虚拟列表可另供业务内容 span 以排除首尾固定留白，悬浮窗还可提供 sticky 不透明区。
internal sealed class ScrollContextHint : IDisposable
{
    private static readonly TimeSpan RevealDelay = TimeSpan.FromSeconds(1.2);
    private const double SharedFadeLength = 18;
    private const double SharedAboveOpacity = 0.18;
    private const double SharedBelowOpacity = 0.10;
    private const double StickyFadeLength = 18;
    private const double StickyEdgeOpacity = 0.4;

    private readonly ScrollViewer _scroller;
    private readonly Func<Visual, (double Top, double Bottom)?>? _contentSpan;
    private readonly Func<Visual, Rect?>? _stickyRect;
    private readonly DispatcherTimer _revealTimer;
    private ScrollContentPresenter? _presenter;
    private MaskKey? _applied;
    private bool _pendingReveal;
    private bool _disposed;

    public ScrollContextHint(
        ScrollViewer scroller,
        Func<Visual, (double Top, double Bottom)?>? contentSpan = null,
        Func<Visual, Rect?>? stickyRect = null)
    {
        _scroller = scroller;
        _contentSpan = contentSpan;
        _stickyRect = stickyRect;
        _revealTimer = new DispatcherTimer(DispatcherPriority.Background, scroller.Dispatcher)
        {
            Interval = RevealDelay
        };
        _revealTimer.Tick += OnReveal;
        _scroller.ScrollChanged += OnScrollChanged;
        _scroller.LayoutUpdated += OnLayoutUpdated;
        _scroller.SizeChanged += OnLayoutUpdated;
        _scroller.IsVisibleChanged += OnIsVisibleChanged;
        _scroller.Unloaded += OnUnloaded;
        ApplicationTheme.PaletteChanged += OnPaletteChanged;
        BeginReveal();
    }

    // 非虚拟列表直接取首尾行的布局边界，不计外边距，也不跟随完成补位的渲染位移。
    internal static (double Top, double Bottom)? RowSpan(Visual presenter, Panel rows) =>
        rows.Children.Count == 0 ? null : LayoutSpan(presenter,
            (FrameworkElement)rows.Children[0], (FrameworkElement)rows.Children[^1]);

    internal static (double Top, double Bottom)? LayoutSpan(
        Visual presenter, FrameworkElement? first, FrameworkElement? last)
    {
        if (first is not { IsVisible: true, ActualHeight: > 0 } ||
            last is not { IsVisible: true, ActualHeight: > 0 })
        {
            return null;
        }

        static double LayoutTop(FrameworkElement element, Visual presenter) =>
            VisualTreeHelper.GetParent(element) is Visual parent
                ? parent.TransformToVisual(presenter).Transform((Point)VisualTreeHelper.GetOffset(element)).Y
                : 0;

        var top = LayoutTop(first, presenter);
        var lastTop = ReferenceEquals(first, last) ? top : LayoutTop(last, presenter);
        return (top, lastTop + last.ActualHeight);
    }

    internal void Refresh()
    {
        if (!_pendingReveal)
        {
            ApplyCurrent();
        }
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        // 每次真实滚动先撤掉旧方向；到顶/到底因此不会把旧渐隐多留 1.2 秒。
        _revealTimer.Stop();
        _pendingReveal = false;
        SetMask(null);
        BeginReveal();
    }

    private void OnLayoutUpdated(object? sender, EventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        if (!_scroller.IsVisible && _applied is null && !_pendingReveal && !_revealTimer.IsEnabled)
        {
            return;
        }

        if (_pendingReveal)
        {
            if (!ReadTarget().Active)
            {
                CancelAndClear();
            }
            return;
        }

        // 内容、布局、视口与工作区变化直接按最新真实几何重算，不沿用旧画刷。
        ApplyCurrent();
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (args.NewValue is true)
        {
            BeginReveal();
        }
        else
        {
            CancelAndClear();
        }
    }

    private void OnPaletteChanged(object? sender, EventArgs args)
    {
        if (ApplicationTheme.HighContrastEnabled)
        {
            CancelAndClear();
            return;
        }

        _revealTimer.Stop();
        _pendingReveal = false;
        ApplyCurrent();
    }

    private void OnReveal(object? sender, EventArgs args)
    {
        _revealTimer.Stop();
        _pendingReveal = false;
        ApplyCurrent();
    }

    private void BeginReveal()
    {
        if (_disposed || !ReadTarget().Active)
        {
            CancelAndClear();
            return;
        }

        _pendingReveal = true;
        SetMask(null);
        _revealTimer.Start();
    }

    private void CancelAndClear()
    {
        _revealTimer.Stop();
        _pendingReveal = false;
        SetMask(null);
    }

    private void ApplyCurrent()
    {
        if (_disposed)
        {
            return;
        }

        var target = ReadTarget();
        if (!target.Active || target.Presenter is null)
        {
            CancelAndClear();
            return;
        }

        if (ReferenceEquals(_presenter, target.Presenter) && _applied == target.Key)
        {
            return;
        }

        SetMask(target.Key, target.Presenter);
    }

    private Target ReadTarget()
    {
        if (_disposed || ApplicationTheme.HighContrastEnabled || !_scroller.IsVisible ||
            _scroller.Template?.FindName("PART_ScrollContentPresenter", _scroller) is not ScrollContentPresenter presenter)
        {
            return default;
        }

        var height = presenter.ActualHeight;
        var width = presenter.ActualWidth;
        if (height <= 0 || width <= 0 || _scroller.ScrollableHeight <= 0.5 ||
            double.IsNaN(_scroller.VerticalOffset) || double.IsNaN(_scroller.ViewportHeight) ||
            double.IsNaN(_scroller.ExtentHeight))
        {
            return default;
        }

        var above = _scroller.VerticalOffset > 0.5;
        var below = _scroller.VerticalOffset + _scroller.ViewportHeight < _scroller.ExtentHeight - 0.5;
        if (_contentSpan is not null)
        {
            if (_contentSpan(presenter) is not { } span)
            {
                return default;
            }
            above = span.Top < -0.5;
            below = span.Bottom > height + 0.5;
            if (!above && !below)
            {
                return default;
            }
        }

        Rect? sticky = above ? _stickyRect?.Invoke(presenter) : null;
        if (sticky is { IsEmpty: true })
        {
            sticky = null;
        }
        return new Target(true, presenter, new MaskKey(width, height, above, below, sticky));
    }

    private void SetMask(MaskKey? key, ScrollContentPresenter? presenter = null)
    {
        var target = presenter ?? _presenter;
        if (target is not null && (key is not null || target.OpacityMask is not null))
        {
            target.OpacityMask = key is null ? null : CreateMask(key);
        }
        _presenter = key is null && presenter is null ? _presenter : target;
        _applied = key;
    }

    private static Brush CreateMask(MaskKey key)
    {
        var height = key.Height;
        var opaque = Colors.Black;
        var stops = new List<GradientStop>();
        void Add(double opacity, double offset) => stops.Add(new GradientStop(
            Color.FromArgb((byte)Math.Round(byte.MaxValue * opacity), 0, 0, 0),
            Math.Clamp(offset, 0, 1)));

        var both = key.Above && key.Below;
        // #365：普通共享列表只有 18 DIP 渐变，不另加挡板；sticky 的不透明区和 18 DIP 起点单独合成。
        var sharedFade = Math.Min(SharedFadeLength, height / (both ? 2 : 1));
        var stickyCoverBottom = 0d;
        if (key.Above)
        {
            if (key.Sticky is { } sticky)
            {
                // sticky 本身与其上方完全不透明；18 DIP / 40% 渐隐从它下沿重新开始。
                stickyCoverBottom = Math.Clamp(sticky.Bottom, 0, height);
                // 小视口两侧提示不得交叠成额外暗带；sticky 渐隐在下缘渐隐起点前结束。
                var oppositeFadeStart = key.Below ? height - sharedFade : height;
                var fade = Math.Min(StickyFadeLength, Math.Max(0, oppositeFadeStart - stickyCoverBottom));
                Add(StickyEdgeOpacity, 0);
                Add(StickyEdgeOpacity, stickyCoverBottom / height);
                Add(1, (stickyCoverBottom + fade) / height);
            }
            else
            {
                Add(SharedAboveOpacity, 0);
                Add(1, sharedFade / height);
            }
        }
        else
        {
            Add(1, 0);
        }

        if (key.Below)
        {
            Add(1, 1 - sharedFade / height);
            Add(SharedBelowOpacity, 1);
        }
        else
        {
            Add(1, 1);
        }

        var gradient = new LinearGradientBrush(
            new GradientStopCollection(stops.OrderBy(stop => stop.Offset)),
            new Point(0, 0),
            new Point(0, height))
        {
            MappingMode = BrushMappingMode.Absolute
        };
        gradient.Freeze();
        if (key.Sticky is null || stickyCoverBottom <= 0)
        {
            return gradient;
        }

        var bounds = new Rect(0, 0, key.Width, height);
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(gradient, null, new RectangleGeometry(bounds)));
        drawing.Children.Add(new GeometryDrawing(
            Brushes.Black,
            null,
            new RectangleGeometry(new Rect(0, 0, key.Width, stickyCoverBottom))));
        var composite = new DrawingBrush(drawing)
        {
            Viewbox = bounds,
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewport = bounds,
            ViewportUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.Fill,
            TileMode = TileMode.None
        };
        composite.Freeze();
        return composite;
    }

    private void OnUnloaded(object sender, RoutedEventArgs args) => Dispose();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        CancelAndClear();
        _disposed = true;
        _revealTimer.Tick -= OnReveal;
        _scroller.ScrollChanged -= OnScrollChanged;
        _scroller.LayoutUpdated -= OnLayoutUpdated;
        _scroller.SizeChanged -= OnLayoutUpdated;
        _scroller.IsVisibleChanged -= OnIsVisibleChanged;
        _scroller.Unloaded -= OnUnloaded;
        ApplicationTheme.PaletteChanged -= OnPaletteChanged;
        _presenter = null;
    }

    private sealed record MaskKey(double Width, double Height, bool Above, bool Below, Rect? Sticky);
    private readonly record struct Target(bool Active, ScrollContentPresenter? Presenter, MaskKey Key);
}

internal sealed class SilentDecorativeBorder : Border
{
    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}

internal sealed class ConfirmationDialog : Wpf.Ui.Controls.MessageBox
{
    private static ResourceDictionary? _sharedWpfUiResources;
    private Style? _dayCancelStyle;
    private Style? _dayConfirmStyle;
    private bool _systemContrastApplied;
    private readonly bool _dangerConfirmation;
    private SilentDecorativeBorder? _semanticIcon;

    internal void ApplyTheme()
    {
        if (_semanticIcon is not null)
        {
            _semanticIcon.Visibility = ApplicationTheme.HighContrastEnabled
                ? Visibility.Collapsed
                : Visibility.Visible;
        }
        // 局部别名复制的是画刷实例；由共享字典随 PaletteChanged 统一重取，此处补齐按钮系统对比度样式。
        if (_sharedWpfUiResources is not null)
        {
            ApplyThemeAliases(_sharedWpfUiResources);
        }
        if (CancelButton is null || ConfirmButton is null)
        {
            return;
        }

        if (_systemContrastApplied != ApplicationTheme.HighContrastEnabled)
        {
            if (ApplicationTheme.HighContrastEnabled)
            {
                _dayCancelStyle = CancelButton.Style;
                _dayConfirmStyle = ConfirmButton.Style;
                CancelButton.Style = (Style)Application.Current.FindResource("SecondaryButton");
                ConfirmButton.Style = (Style)Application.Current.FindResource("PrimaryButton");
            }
            else
            {
                CancelButton.Style = _dayCancelStyle;
                ConfirmButton.Style = _dayConfirmStyle;
            }
            _systemContrastApplied = ApplicationTheme.HighContrastEnabled;
        }

        ApplyDayButtonPresentation();
    }

    private void ApplyDayButtonPresentation()
    {
        if (CancelButton is null || ConfirmButton is null)
        {
            return;
        }

        if (ApplicationTheme.HighContrastEnabled)
        {
            CancelButton.ClearValue(Control.ForegroundProperty);
            ConfirmButton.ClearValue(Control.ForegroundProperty);
            CancelButton.ClearValue(Control.BorderBrushProperty);
            ConfirmButton.ClearValue(Control.BorderBrushProperty);
            CancelButton.ClearValue(FrameworkElement.FocusVisualStyleProperty);
            ConfirmButton.ClearValue(FrameworkElement.FocusVisualStyleProperty);
            return;
        }

        var focusVisual = CreateDayButtonFocusVisualStyle();
        CancelButton.SetResourceReference(Control.ForegroundProperty, "InkBrush");
        CancelButton.SetResourceReference(Control.BorderBrushProperty, "ControlBorderBrush");
        CancelButton.FocusVisualStyle = focusVisual;

        ConfirmButton.SetResourceReference(Control.ForegroundProperty, "MainActionTextBrush");
        ConfirmButton.SetResourceReference(
            Control.BorderBrushProperty,
            _dangerConfirmation ? "DangerBrush" : "MainActionBrush");
        ConfirmButton.FocusVisualStyle = focusVisual;
    }

    private static Style CreateDayButtonFocusVisualStyle()
    {
        var template = new ControlTemplate();
        var ring = new FrameworkElementFactory(typeof(Border));
        ring.SetValue(FrameworkElement.MarginProperty, new Thickness(-3));
        ring.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        ring.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        ring.SetResourceReference(Border.BorderBrushProperty, "MainActionFocusBrush");
        ring.SetResourceReference(Border.CornerRadiusProperty, "RadiusControl");
        ring.SetValue(UIElement.IsHitTestVisibleProperty, false);
        template.VisualTree = ring;
        var style = new Style();
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        return style;
    }
    internal Button CancelButton { get; private set; } = null!;
    internal Button ConfirmButton { get; private set; } = null!;
    internal TextBlock BodyText { get; private set; } = null!;
    internal ScrollViewer BodyScroller { get; private set; } = null!;

    public ConfirmationDialog(
        Window owner,
        string title,
        string message,
        string confirmText = "确认删除",
        string confirmStyleKey = "DangerButton")
        : this(owner, title, message, confirmText, confirmStyleKey, dwmChromeHost: null)
    {
    }

    internal ConfirmationDialog(
        Window owner,
        string title,
        string message,
        string confirmText,
        string confirmStyleKey,
        IDwmWindowChromeHost? dwmChromeHost)
    {
        _dangerConfirmation = string.Equals(confirmStyleKey, "DangerButton", StringComparison.Ordinal);
        // #205/#314：WPF-UI 资源字典进程内只构建一次并在确认框实例间共享；始终留在
        // 确认框窗口级 Resources，不触碰 Application.Current.Resources。
        Resources = GetSharedWpfUiResources();
        // Implicit styles are keyed by the exact control type; this subclass
        // therefore applies WPF-UI's MessageBox style explicitly while keeping
        // the style and all merged dictionaries local to this window.
        Style = (Style)FindResource(typeof(Wpf.Ui.Controls.MessageBox));
        Owner = owner;
        Title = title;
        Width = 390;
        var availableHeight = MonitorWorkAreaResolver.ResolveForWindow(owner).WorkAreaDip.Height - 48;
        var maxDialogHeight = Math.Min(420, Math.Max(260, availableHeight));
        MinHeight = 230;
        MaxWidth = 390;
        MaxHeight = maxDialogHeight;
        Height = double.NaN;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowWorkAreaGeometry.TrackChanges(this, () => WindowWorkAreaGeometry.Fit(this,
            MonitorWorkAreaResolver.ResolveForWindow(this).WorkAreaDip, 18));
        WindowStyle = WindowStyle.None;
        DwmWindowChrome.ConfigureOpaqueBorderlessChrome(this);
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = false;
        SetResourceReference(BackgroundProperty, "BackgroundBrush");
        SetResourceReference(ForegroundProperty, "InkBrush");

        // WPF-UI MessageBox 的 Primary 按钮默认响应 Enter；把它承载为「取消」后，
        // Enter 与 Esc 都落到安全路径，Secondary 才是唯一的确认路径。
        PrimaryButtonText = "取消";
        PrimaryButtonAppearance = Wpf.Ui.Controls.ControlAppearance.Secondary;
        IsPrimaryButtonEnabled = true;
        SecondaryButtonText = confirmText;
        SecondaryButtonAppearance = _dangerConfirmation
            ? Wpf.Ui.Controls.ControlAppearance.Danger
            : Wpf.Ui.Controls.ControlAppearance.Primary;
        IsSecondaryButtonEnabled = true;
        CloseButtonText = string.Empty;
        IsCloseButtonEnabled = false;

        var layout = new Grid { Margin = new Thickness(24, 20, 24, 16) };
        layout.SetResourceReference(TextElement.FontSizeProperty, "SecondaryWindowBodyFontSize");
        AutomationProperties.SetAutomationId(layout, "ConfirmationContentRoot");
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition());
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var heading = new TextBlock
        {
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        heading.SetResourceReference(TextBlock.FontSizeProperty, "SecondaryWindowTitleFontSize");
        ColorEmojiText.SetText(heading, title);
        AutomationProperties.SetAutomationId(heading, "ConfirmationHeading");
        _semanticIcon = CreateSemanticIcon(_dangerConfirmation);
        var headingRow = new Grid();
        headingRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headingRow.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(heading, 1);
        headingRow.Children.Add(_semanticIcon);
        headingRow.Children.Add(heading);
        var body = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0),
            Padding = new Thickness(0, 0, 0, 2),
            LineHeight = 24,
            VerticalAlignment = VerticalAlignment.Top
        };
        ColorEmojiText.SetText(body, message);
        body.SetResourceReference(TextBlock.ForegroundProperty, "BodyBrush");
        BodyText = body;
        AutomationProperties.SetAutomationId(body, "ConfirmationBody");
        var bodyScroller = new ScrollViewer
        {
            Content = body,
            Margin = new Thickness(0, 14, 0, 12),
            MaxHeight = Math.Max(144, maxDialogHeight - 216),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        if (Application.Current?.TryFindResource(typeof(ScrollBar)) is Style sharedScrollBarStyle)
        {
            bodyScroller.Resources[typeof(ScrollBar)] = sharedScrollBarStyle;
        }
        BodyScroller = bodyScroller;
        AutomationProperties.SetAutomationId(bodyScroller, "ConfirmationBodyScroller");
        Grid.SetRow(bodyScroller, 1);
        layout.Children.Add(headingRow);
        layout.Children.Add(bodyScroller);
        var surface = new Border { Child = layout };
        surface.SetResourceReference(Border.BackgroundProperty, "BackgroundBrush");
        // #368：DWM 成功时由系统承担圆角/阴影/暖边；失败时只保留这一层圆角内容暖边，消除框套框。
        DwmWindowChrome.AttachSecondaryWindow(
            this,
            surface,
            "PeachLineColor",
            "PeachLineBrush",
            DwmWindowChrome.ConfirmationDialogEvents,
            host: dwmChromeHost,
            fallbackCornerRadius: 8);
        Content = surface;
        ApplicationTheme.PaletteChanged += OnPaletteChanged;
        Closed += (_, _) => ApplicationTheme.PaletteChanged -= OnPaletteChanged;
    }

    private SilentDecorativeBorder CreateSemanticIcon(bool danger)
    {
        var icon = new SilentDecorativeBorder
        {
            Width = 22,
            Height = 22,
            Margin = new Thickness(0, 0, 10, 0),
            CornerRadius = new CornerRadius(11),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Focusable = false,
            Visibility = ApplicationTheme.HighContrastEnabled ? Visibility.Collapsed : Visibility.Visible
        };
        icon.SetResourceReference(Border.BackgroundProperty, danger ? "DangerBrush" : "MainActionBrush");
        AutomationProperties.SetAutomationId(icon, "ConfirmationSemanticIcon");
        if (!danger)
        {
            var check = new WpfPath
            {
                Width = 11,
                Height = 11,
                Data = IconGeometries.Resolve(this, IconGeometries.Checkmark),
                Stretch = Stretch.Uniform,
                StrokeThickness = 1.8,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                IsHitTestVisible = false
            };
            check.SetResourceReference(WpfPath.StrokeProperty, "MainActionTextBrush");
            icon.Child = check;
            return icon;
        }

        var warning = new Grid { IsHitTestVisible = false };
        var stem = new System.Windows.Shapes.Rectangle
        {
            Width = 2,
            Height = 7,
            RadiusX = 1,
            RadiusY = 1,
            Margin = new Thickness(0, 5, 0, 0),
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false
        };
        stem.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "MainActionTextBrush");
        var dot = new System.Windows.Shapes.Ellipse
        {
            Width = 2,
            Height = 2,
            Margin = new Thickness(0, 0, 0, 4),
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false
        };
        dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "MainActionTextBrush");
        warning.Children.Add(stem);
        warning.Children.Add(dot);
        icon.Child = warning;
        return icon;
    }

    private void OnPaletteChanged(object? sender, EventArgs args) => ApplyTheme();

    // WPF-UI MessageBox intentionally hides Window.Show/ShowDialog/Close and asks
    // consumers to use ShowDialogAsync. The existing product seam is synchronous,
    // so keep that seam while delegating the actual modal loop to WPF-UI.
    public new void Show() => ((Window)this).Show();

    public new bool? ShowDialog()
    {
        var result = ShowDialogAsync().GetAwaiter().GetResult();
        return result switch
        {
            Wpf.Ui.Controls.MessageBoxResult.Secondary => true,
            Wpf.Ui.Controls.MessageBoxResult.Primary => false,
            _ => null
        };
    }

    public new void Close() => ((Window)this).Close();

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        // #314：正文已保留标题（ConfirmationHeading），标题栏不再重复显示同一文字；
        // Window.Title 与窗口自动化名称保持不变。
        if (GetTemplateChild("Title") is UIElement templateTitle)
        {
            templateTitle.Visibility = Visibility.Collapsed;
        }
    }

    protected override void OnLoaded()
    {
        base.OnLoaded();
        FitToOwnerWorkArea();

        // MessageBox's Loaded handler runs before all TemplateBinding values are
        // observable on the generated button elements. Defer one dispatcher
        // turn, then select by the template's command parameter rather than by
        // translated button text or visual-tree position.
        Dispatcher.BeginInvoke(
            DispatcherPriority.Loaded,
            new Action(ConfigureTemplateButtons));
    }

    private void FitToOwnerWorkArea()
    {
        if (Owner is null)
        {
            return;
        }

        var workArea = MonitorWorkAreaResolver.ResolveForWindow(Owner).WorkAreaDip;
        WindowWorkAreaGeometry.Fit(this, workArea, 18, centerOnOwner: true);
        MaxWidth = Math.Min(390, Math.Max(MinWidth, workArea.Width - 36));
        MaxHeight = Math.Min(420, Math.Max(MinHeight, workArea.Height - 36));
    }

    private void ConfigureTemplateButtons()
    {
        ApplyTemplate();
        UpdateLayout();

        var buttons = Descendants<Button>(this).ToArray();
        CancelButton = buttons.SingleOrDefault(button =>
            button.CommandParameter is Wpf.Ui.Controls.MessageBoxButton command &&
            command == Wpf.Ui.Controls.MessageBoxButton.Primary)
            ?? throw new InvalidOperationException("WPF-UI 确认框缺少 Primary 取消按钮。");
        ConfirmButton = buttons.SingleOrDefault(button =>
            button.CommandParameter is Wpf.Ui.Controls.MessageBoxButton command &&
            command == Wpf.Ui.Controls.MessageBoxButton.Secondary)
            ?? throw new InvalidOperationException("WPF-UI 确认框缺少 Secondary 确认按钮。");

        // WPF-UI keeps its zero-width Close button registered as an Esc target.
        // Multiple IsCancel buttons make WPF cycle focus instead of clicking,
        // so only the safe Primary action may own the Enter and Esc access keys.
        foreach (var button in buttons.Where(button =>
                     button.CommandParameter is Wpf.Ui.Controls.MessageBoxButton))
        {
            button.IsDefault = ReferenceEquals(button, CancelButton);
            button.IsCancel = ReferenceEquals(button, CancelButton);
        }
        UiAccessibility.Name(CancelButton, "取消");
        UiAccessibility.Name(ConfirmButton, SecondaryButtonText);
        AutomationProperties.SetAutomationId(CancelButton, "ConfirmationCancelButton");
        AutomationProperties.SetAutomationId(ConfirmButton, "ConfirmationConfirmButton");
        ApplyTheme();
        UpdateLayout();
        FitToOwnerWorkArea();
        FocusManager.SetFocusedElement(this, CancelButton);
        if (IsActive)
        {
            Keyboard.Focus(CancelButton);
        }
        else
        {
            CancelButton.Focus();
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var descendant in Descendants<T>(child))
            {
                yield return descendant;
            }
        }
    }

    private static ResourceDictionary GetSharedWpfUiResources()
    {
        if (_sharedWpfUiResources is null)
        {
            var resources = new ResourceDictionary();
            resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary
            {
                Theme = Wpf.Ui.Appearance.ApplicationTheme.Light
            });
            resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
            ApplyThemeAliases(resources);
            _sharedWpfUiResources = resources;
            ApplicationTheme.PaletteChanged += OnSharedPaletteChanged;
        }

        return _sharedWpfUiResources;
    }

    private static void OnSharedPaletteChanged(object? sender, EventArgs args)
    {
        if (_sharedWpfUiResources is not null)
        {
            ApplyThemeAliases(_sharedWpfUiResources);
        }
    }

    // WPF-UI resource keys are local aliases of Dusk Blue & Gold semantic
    // tokens. These aliases are intentionally scoped to this dialog Window.
    private static readonly (string WpfUiKey, string ThemeKey)[] ThemeAliases =
    [
        ("MessageBoxBackground", "BackgroundBrush"),
        ("MessageBoxForeground", "InkBrush"),
        ("MessageBoxTopOverlay", "BackgroundBrush"),
        ("MessageBoxSeparatorBorderBrush", "PeachLineBrush"),
        ("ButtonBackground", "CardBrush"),
        ("ButtonBackgroundPointerOver", "CardAltBrush"),
        ("ButtonBackgroundPressed", "OverlayHoverBrush"),
        ("ButtonBorderBrush", "ControlBorderBrush"),
        ("ButtonBorderBrushPointerOver", "BodyBrush"),
        ("ButtonBorderBrushPressed", "ActiveBrush"),
        ("ButtonForeground", "InkBrush"),
        ("ButtonForegroundPointerOver", "InkBrush"),
        ("ButtonForegroundPressed", "InkBrush"),
        ("AccentButtonBackground", "MainActionBrush"),
        ("AccentButtonBackgroundPointerOver", "MainActionHoverBrush"),
        ("AccentButtonBackgroundPressed", "MainEnamelFootBrush"),
        ("AccentButtonForeground", "MainActionTextBrush"),
        ("AccentButtonForegroundPointerOver", "MainActionTextBrush"),
        ("AccentButtonForegroundPressed", "MainActionTextBrush"),
        ("TextOnAccentFillColorPrimaryBrush", "MainActionTextBrush"),
        ("TextOnAccentFillColorSecondaryBrush", "MainActionTextBrush"),
        ("ControlCornerRadius", "RadiusControl"),
        ("PaletteRedColor", "DangerColor")
    ];

    private static void ApplyThemeAliases(ResourceDictionary resources)
    {
        var updates = new List<(string Key, object Value)>(ThemeAliases.Length);
        foreach (var (wpfUiKey, themeKey) in ThemeAliases)
        {
            var value = ApplicationResource(themeKey);
            if (!Equals(resources[wpfUiKey], value))
            {
                updates.Add((wpfUiKey, value));
            }
        }
        if (updates.Count == 0)
        {
            return;
        }

        resources.BeginInit();
        try
        {
            foreach (var (wpfUiKey, value) in updates)
            {
                resources[wpfUiKey] = value;
            }
        }
        finally
        {
            resources.EndInit();
        }
    }

    private static object ApplicationResource(string key) =>
        Application.Current?.TryFindResource(key)
        ?? throw new InvalidOperationException($"缺少确认框主题资源：{key}");
}

// #310：全应用控件禁用态的唯一实现。普通主题将禁用目标降至 0.45 不透明度，
// 系统对比度下恢复不透明并映射到系统禁用文字与控件面画刷；只接管未写本地值的属性，恢复时仅清理自身写入项。
internal static class DisabledStateBehavior
{
    internal const double DisabledOpacity = 0.45;

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(DisabledStateBehavior),
            new PropertyMetadata(false, OnConfigurationChanged));

    public static readonly DependencyProperty OpacityTargetNamesProperty =
        DependencyProperty.RegisterAttached(
            "OpacityTargetNames",
            typeof(string),
            typeof(DisabledStateBehavior),
            new PropertyMetadata(null, OnConfigurationChanged));

    public static readonly DependencyProperty ContrastBorderTargetNamesProperty =
        DependencyProperty.RegisterAttached(
            "ContrastBorderTargetNames",
            typeof(string),
            typeof(DisabledStateBehavior),
            new PropertyMetadata(null, OnConfigurationChanged));

    public static readonly DependencyProperty ApplyContrastBorderBrushProperty =
        DependencyProperty.RegisterAttached(
            "ApplyContrastBorderBrush",
            typeof(bool),
            typeof(DisabledStateBehavior),
            new PropertyMetadata(true, OnConfigurationChanged));

    private static readonly DependencyProperty ControllerProperty =
        DependencyProperty.RegisterAttached(
            "Controller",
            typeof(DisabledStateController),
            typeof(DisabledStateBehavior),
            new PropertyMetadata(null));

    private static readonly DependencyProperty ControlControllerProperty =
        DependencyProperty.RegisterAttached(
            "ControlController",
            typeof(DisabledStateController),
            typeof(DisabledStateBehavior),
            new PropertyMetadata(null));

    public static void SetIsEnabled(DependencyObject element, bool value) =>
        element.SetValue(IsEnabledProperty, value);

    public static bool GetIsEnabled(DependencyObject element) =>
        (bool)element.GetValue(IsEnabledProperty);

    public static void SetOpacityTargetNames(DependencyObject element, string? value) =>
        element.SetValue(OpacityTargetNamesProperty, value);

    public static string? GetOpacityTargetNames(DependencyObject element) =>
        (string?)element.GetValue(OpacityTargetNamesProperty);

    public static void SetContrastBorderTargetNames(DependencyObject element, string? value) =>
        element.SetValue(ContrastBorderTargetNamesProperty, value);

    public static string? GetContrastBorderTargetNames(DependencyObject element) =>
        (string?)element.GetValue(ContrastBorderTargetNamesProperty);

    public static void SetApplyContrastBorderBrush(DependencyObject element, bool value) =>
        element.SetValue(ApplyContrastBorderBrushProperty, value);

    public static bool GetApplyContrastBorderBrush(DependencyObject element) =>
        (bool)element.GetValue(ApplyContrastBorderBrushProperty);

    internal static void OnSystemContrastChanged(DependencyObject target)
    {
        var hostController = target.ReadLocalValue(ControllerProperty) as DisabledStateController;
        hostController?.Apply();
        if (target.ReadLocalValue(ControlControllerProperty) is DisabledStateController controlController &&
            !ReferenceEquals(controlController, hostController))
        {
            controlController.Apply();
        }
    }

    private static void OnConfigurationChanged(
        DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs args)
    {
        if (dependencyObject is not FrameworkElement host)
        {
            return;
        }

        if (GetIsEnabled(host))
        {
            if (host.ReadLocalValue(ControllerProperty) is DisabledStateController existing)
            {
                existing.RefreshConfiguration();
            }
            else
            {
                var controller = new DisabledStateController(host);
                host.SetValue(ControllerProperty, controller);
                controller.Attach();
            }
        }
        else if (host.ReadLocalValue(ControllerProperty) is DisabledStateController existing)
        {
            existing.Detach();
            host.ClearValue(ControllerProperty);
        }
    }

    private sealed class DisabledStateController(FrameworkElement host)
    {
        private readonly FrameworkElement _host = host;
        private readonly List<FrameworkElement> _appliedOpacityTargets = [];
        private readonly List<(FrameworkElement Target, DependencyProperty Property, object Token)> _appliedContrastBrushes = [];
        private Control? _control;

        internal void Attach()
        {
            _host.Initialized += OnHostReady;
            _host.Loaded += OnHostReady;
            _host.Unloaded += OnHostUnloaded;
            if (_host.IsInitialized || _host.IsLoaded)
            {
                ResolveAndApply();
            }
        }

        internal void Detach()
        {
            _host.Initialized -= OnHostReady;
            _host.Loaded -= OnHostReady;
            _host.Unloaded -= OnHostUnloaded;
            RestoreAll();
            if (_control is not null)
            {
                _control.IsEnabledChanged -= OnControlEnabledChanged;
                if (ReferenceEquals(_control.ReadLocalValue(ControlControllerProperty), this))
                {
                    _control.ClearValue(ControlControllerProperty);
                }

                _control = null;
            }
        }

        internal void RefreshConfiguration()
        {
            if (_control is null)
            {
                if (_host.IsInitialized || _host.IsLoaded)
                {
                    ResolveAndApply();
                }

                return;
            }

            RestoreAll();
            Apply();
        }

        private void OnHostReady(object? sender, EventArgs args) => ResolveAndApply();

        private void OnHostUnloaded(object sender, RoutedEventArgs args) => RestoreAll();

        private void OnControlEnabledChanged(object sender, DependencyPropertyChangedEventArgs args) => Apply();

        private void ResolveAndApply()
        {
            var resolved = _host.TemplatedParent as Control ?? _host as Control;
            if (resolved is null)
            {
                return;
            }

            if (!ReferenceEquals(_control, resolved))
            {
                if (_control is not null)
                {
                    RestoreAll();
                    _control.IsEnabledChanged -= OnControlEnabledChanged;
                    if (ReferenceEquals(_control.ReadLocalValue(ControlControllerProperty), this))
                    {
                        _control.ClearValue(ControlControllerProperty);
                    }
                }

                _control = resolved;
                if (_control.ReadLocalValue(ControlControllerProperty) is DisabledStateController previous &&
                    !ReferenceEquals(previous, this))
                {
                    previous.RestoreAll();
                }

                _control.SetValue(ControlControllerProperty, this);
                _control.IsEnabledChanged += OnControlEnabledChanged;
            }

            Apply();
        }

        internal void Apply()
        {
            if (_control is null)
            {
                return;
            }

            if (_control.IsEnabled)
            {
                RestoreAll();
                return;
            }

            if (ApplicationTheme.GetIsSystemContrast(_control))
            {
                RestoreOpacity();
                ApplyContrastBrushes();
            }
            else
            {
                RestoreContrastBrushes();
                ApplyDisabledOpacity();
            }
        }

        private void ApplyDisabledOpacity()
        {
            foreach (var target in ResolveTargets(GetOpacityTargetNames(_host), fallbackToHost: true))
            {
                if (_appliedOpacityTargets.Contains(target))
                {
                    continue;
                }

                if (target.ReadLocalValue(UIElement.OpacityProperty) != DependencyProperty.UnsetValue)
                {
                    continue;
                }

                target.SetValue(UIElement.OpacityProperty, DisabledOpacity);
                _appliedOpacityTargets.Add(target);
            }
        }

        private void ApplyContrastBrushes()
        {
            if (_control is null)
            {
                return;
            }

            EnsureContrastBrush(_control, Control.ForegroundProperty, "SystemContrastDisabledTextBrush");
            EnsureContrastBrush(_control, Control.BackgroundProperty, "SystemContrastControlBrush");
            if (GetApplyContrastBorderBrush(_host))
            {
                EnsureContrastBrush(_control, Control.BorderBrushProperty, "SystemContrastDisabledTextBrush");
            }

            foreach (var target in ResolveTargets(GetContrastBorderTargetNames(_host), fallbackToHost: false))
            {
                var borderProperty = target switch
                {
                    Border => Border.BorderBrushProperty,
                    Control => Control.BorderBrushProperty,
                    _ => null
                };
                if (borderProperty is not null)
                {
                    EnsureContrastBrush(target, borderProperty, "SystemContrastDisabledTextBrush");
                }
            }
        }

        private void EnsureContrastBrush(
            FrameworkElement target,
            DependencyProperty property,
            string resourceKey)
        {
            foreach (var entry in _appliedContrastBrushes)
            {
                if (ReferenceEquals(entry.Target, target) && ReferenceEquals(entry.Property, property))
                {
                    return;
                }
            }

            if (target.ReadLocalValue(property) != DependencyProperty.UnsetValue)
            {
                return;
            }

            target.SetResourceReference(property, resourceKey);
            var token = target.ReadLocalValue(property);
            if (token != DependencyProperty.UnsetValue)
            {
                _appliedContrastBrushes.Add((target, property, token));
            }
        }

        private IEnumerable<FrameworkElement> ResolveTargets(string? names, bool fallbackToHost)
        {
            if (string.IsNullOrWhiteSpace(names))
            {
                if (fallbackToHost)
                {
                    yield return _host;
                }

                yield break;
            }

            if (_control?.Template is not { } template)
            {
                yield break;
            }

            foreach (var rawName in names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (template.FindName(rawName, _control) is FrameworkElement element)
                {
                    yield return element;
                }
            }
        }

        private void RestoreAll()
        {
            RestoreOpacity();
            RestoreContrastBrushes();
        }

        private void RestoreOpacity()
        {
            for (var index = _appliedOpacityTargets.Count - 1; index >= 0; index--)
            {
                var target = _appliedOpacityTargets[index];
                if (target.ReadLocalValue(UIElement.OpacityProperty) is double opacity &&
                    Math.Abs(opacity - DisabledOpacity) < 0.0001)
                {
                    target.ClearValue(UIElement.OpacityProperty);
                }
            }

            _appliedOpacityTargets.Clear();
        }

        private void RestoreContrastBrushes()
        {
            for (var index = _appliedContrastBrushes.Count - 1; index >= 0; index--)
            {
                var (target, property, token) = _appliedContrastBrushes[index];
                if (ReferenceEquals(target.ReadLocalValue(property), token))
                {
                    target.ClearValue(property);
                }
            }

            _appliedContrastBrushes.Clear();
        }
    }
}

// #307：全部图标共享冻结 Geometry（App.xaml 的 StreamGeometry 资源）的统一读取入口。
// XAML 与 C# 复用同一冻结实例，不再在代码里手写 Geometry.Parse 副本；缺失或未冻结时失败闭锁。
internal static class IconGeometries
{
    public const string Minimize = "IconMinimizeGeometry";
    public const string Close = "IconCloseGeometry";
    public const string DropdownTriangle = "IconDropdownTriangleGeometry";
    public const string Calendar = "IconCalendarGeometry";
    public const string ChevronDown = "IconChevronDownGeometry";
    public const string Clock = "IconClockGeometry";
    public const string Tag = "IconTagGeometry";
    public const string Pencil = "IconPencilGeometry";
    public const string Checkmark = "IconCheckmarkGeometry";
    public const string MainGear = "IconMainGearGeometry";
    public const string FloatingGearOutline = "IconFloatingGearOutlineGeometry";
    public const string Plus = "IconPlusGeometry";
    public const string Home = "IconHomeGeometry";
    public const string TitleHeart = "IconTitleHeartGeometry";
    public const string TitleHouse = "IconTitleHouseGeometry";
    public const string FilterFunnel = "IconFilterFunnelGeometry";
    public const string UpArrow = "IconUpArrowGeometry";
    public const string BellOutline = "IconBellOutlineGeometry";
    public const string BellFilled = "IconBellFilledGeometry";
    public const string StickyNote = "IconStickyNoteGeometry";
    public const string ReminderNoteDocument = "IconReminderNoteDocumentGeometry";
    public const string Search = "IconSearchGeometry";
    public const string Trash = "IconTrashGeometry";
    public const string ExternalLink = "IconExternalLinkGeometry";
    public const string OverflowDots = "IconOverflowDotsGeometry";
    public const string Sparkle = "IconSparkleGeometry";

    public static Geometry Resolve(FrameworkElement element, string resourceKey) =>
        element.TryFindResource(resourceKey) is Geometry elementGeometry
            ? EnsureFrozen(resourceKey, elementGeometry)
            : Resolve(resourceKey);

    public static Geometry Resolve(string resourceKey) =>
        Application.Current?.TryFindResource(resourceKey) is Geometry appGeometry
            ? EnsureFrozen(resourceKey, appGeometry)
            : throw new InvalidOperationException($"缺少共享图标几何资源 {resourceKey}。");

    private static Geometry EnsureFrozen(string resourceKey, Geometry geometry) =>
        geometry.IsFrozen
            ? geometry
            : throw new InvalidOperationException($"共享图标几何资源 {resourceKey} 未冻结。");
}

// #311：间距 token（App.xaml 的 sys:Double 资源）的统一读取入口与 XAML 包装扩展。
// XAML 与 C# 共享同一真源；缺失 token 直接失败闭锁，不静默回退到硬编码副本。
internal static class SpacingTokens
{
    public const string Unit = "SpacingUnit";
    public const string FieldRow = "SpacingFieldRow";
    public const string BlockGap = "SpacingBlockGap";
    public const string CardPadding = "SpacingCardPadding";

    public static double Resolve(FrameworkElement element, string resourceKey) =>
        element.TryFindResource(resourceKey) is double elementValue
            ? elementValue
            : ResolveApplication(resourceKey);

    public static double Resolve(object? targetObject, object? rootObject, string resourceKey)
    {
        if (targetObject is FrameworkElement element && element.TryFindResource(resourceKey) is double elementValue)
        {
            return elementValue;
        }

        if (targetObject is FrameworkContentElement contentElement &&
            contentElement.TryFindResource(resourceKey) is double contentValue)
        {
            return contentValue;
        }

        if (rootObject is FrameworkElement rootElement &&
            rootElement.TryFindResource(resourceKey) is double rootElementValue)
        {
            return rootElementValue;
        }

        if (rootObject is Application rootApp &&
            rootApp.TryFindResource(resourceKey) is double rootAppValue)
        {
            return rootAppValue;
        }

        return ResolveApplication(resourceKey);
    }

    internal static double ResolveEdge(object? value, object? targetObject, object? rootObject)
    {
        if (value is null)
        {
            return 0;
        }

        if (value is double numeric)
        {
            return numeric;
        }

        if (value is string text)
        {
            var trimmed = text.Trim();
            if (trimmed.Length == 0)
            {
                return 0;
            }

            if (double.TryParse(
                    trimmed,
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var parsed))
            {
                return parsed;
            }

            return Resolve(targetObject, rootObject, trimmed);
        }

        throw new InvalidOperationException($"Unsupported spacing edge value '{value}'.");
    }

    private static double ResolveApplication(string resourceKey)
    {
        if (Application.Current?.TryFindResource(resourceKey) is double appValue)
        {
            return appValue;
        }

        throw new InvalidOperationException($"Spacing token '{resourceKey}' is not defined in application resources.");
    }
}

[MarkupExtensionReturnType(typeof(Thickness))]
public sealed class SpacingThicknessExtension : MarkupExtension
{
    public SpacingThicknessExtension() { }

    public SpacingThicknessExtension(object all)
    {
        All = all;
    }

    public object? All { get; set; }
    public object? Left { get; set; }
    public object? Top { get; set; }
    public object? Right { get; set; }
    public object? Bottom { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var target = serviceProvider.GetService(typeof(IProvideValueTarget)) as IProvideValueTarget;
        if (target?.TargetObject?.GetType().FullName == "System.Windows.SharedDp")
        {
            return this;
        }

        var root = (serviceProvider.GetService(typeof(IRootObjectProvider)) as IRootObjectProvider)?.RootObject;
        if (All is not null)
        {
            var uniform = SpacingTokens.ResolveEdge(All, target?.TargetObject, root);
            return new Thickness(
                Left is not null ? SpacingTokens.ResolveEdge(Left, target?.TargetObject, root) : uniform,
                Top is not null ? SpacingTokens.ResolveEdge(Top, target?.TargetObject, root) : uniform,
                Right is not null ? SpacingTokens.ResolveEdge(Right, target?.TargetObject, root) : uniform,
                Bottom is not null ? SpacingTokens.ResolveEdge(Bottom, target?.TargetObject, root) : uniform);
        }

        return new Thickness(
            SpacingTokens.ResolveEdge(Left, target?.TargetObject, root),
            SpacingTokens.ResolveEdge(Top, target?.TargetObject, root),
            SpacingTokens.ResolveEdge(Right, target?.TargetObject, root),
            SpacingTokens.ResolveEdge(Bottom, target?.TargetObject, root));
    }
}

[MarkupExtensionReturnType(typeof(GridLength))]
public sealed class SpacingGridLengthExtension : MarkupExtension
{
    public SpacingGridLengthExtension() { }

    public SpacingGridLengthExtension(string key)
    {
        Key = key;
    }

    public string? Key { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        if (string.IsNullOrWhiteSpace(Key))
        {
            throw new InvalidOperationException("SpacingGridLength requires a spacing token key.");
        }

        var target = serviceProvider.GetService(typeof(IProvideValueTarget)) as IProvideValueTarget;
        if (target?.TargetObject?.GetType().FullName == "System.Windows.SharedDp")
        {
            return this;
        }

        var root = (serviceProvider.GetService(typeof(IRootObjectProvider)) as IRootObjectProvider)?.RootObject;
        return new GridLength(SpacingTokens.Resolve(target?.TargetObject, root, Key.Trim()));
    }
}
