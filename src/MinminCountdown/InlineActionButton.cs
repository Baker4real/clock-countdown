using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using WpfPath = System.Windows.Shapes.Path;

namespace MinminCountdown;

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
