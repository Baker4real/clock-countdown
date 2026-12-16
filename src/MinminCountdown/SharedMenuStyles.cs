using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace MinminCountdown;

/// <summary>
/// 独立窗口树外的原生菜单共享同一份暮蓝金霞样式，并只在打开期间跟随应用配色。
/// </summary>
internal static class SharedMenuStyles
{
    internal static void Apply(ContextMenu menu, Action? applyLocalPalette = null)
    {
        ArgumentNullException.ThrowIfNull(menu);
        var styles = new ResourceDictionary
        {
            Source = new Uri("/MinminCountdown;component/SharedMenuStyles.xaml", UriKind.Relative)
        };
        menu.Resources.MergedDictionaries.Add(styles);
        menu.Style = (Style)styles["SharedContextMenuStyle"];
        // #360：透明槽向左展开；顶部 6 DIP 计入安全槽，保留各调用方原有可视顶距。
        menu.HorizontalOffset = -10;
        menu.VerticalOffset -= 6;
        menu.ItemContainerStyleSelector = new SharedMenuItemContainerStyleSelector(menu);

        // 应用资源整枚替换时，独立 ContextMenu 不会自动重取局部画刷。
        EventHandler refreshTheme = (_, _) =>
        {
            ApplyThemeResources(menu);
            applyLocalPalette?.Invoke();
        };
        menu.Opened += (_, _) =>
        {
            refreshTheme(menu, EventArgs.Empty);
            ApplicationTheme.PaletteChanged += refreshTheme;
        };
        menu.Closed += (_, _) => ApplicationTheme.PaletteChanged -= refreshTheme;
    }

    internal static void ApplyDangerItemStyle(MenuItem item, ContextMenu menu)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(menu);
        if (menu.TryFindResource("SharedDangerMenuItemStyle") is Style dangerStyle)
        {
            item.Style = dangerStyle;
        }
    }

    internal static void ApplyVectorIcon(MenuItem item, ContextMenu menu, string geometryKey)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(menu);
        var icon = new System.Windows.Shapes.Path
        {
            Width = 14,
            Height = 14,
            Data = IconGeometries.Resolve(menu, geometryKey),
            Stretch = Stretch.Uniform,
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            IsHitTestVisible = false,
            Focusable = false
        };
        icon.SetBinding(
            Shape.StrokeProperty,
            new System.Windows.Data.Binding(nameof(MenuItem.Foreground))
            {
                RelativeSource = new System.Windows.Data.RelativeSource(
                    System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(MenuItem), 1)
            });
        item.Icon = icon;
    }

    private static void ApplyThemeResources(ContextMenu menu)
    {
        ApplicationTheme.SetIsSystemContrast(menu, ApplicationTheme.HighContrastEnabled);
        foreach (var key in new[]
        {
            "CanvasBrush", "ControlBorderBrush", "OverlaySurfaceBrush", "OverlayBorderBrush", "OverlayShadowBrush",
            "OverlayHoverBrush", "PeachLineBrush", "InkBrush", "DangerBrush",
            "MainActionBrush", "MainActionTextBrush", "SystemContrastDisabledTextBrush", "SystemContrastControlBrush"
        })
        {
            if (Application.Current?.TryFindResource(key) is Brush brush)
            {
                menu.Resources[key] = brush;
            }
        }

        if (Application.Current?.TryFindResource("OverlayShadowColor") is Color shadowColor)
        {
            menu.Resources["OverlayShadowColor"] = shadowColor;
        }
        if (Application.Current?.TryFindResource("SystemContrastEnabled") is bool systemContrast)
        {
            menu.Resources["SystemContrastEnabled"] = systemContrast;
        }
    }
}

internal sealed class SharedMenuItemContainerStyleSelector(ContextMenu menu) : StyleSelector
{
    public override Style? SelectStyle(object item, DependencyObject container)
    {
        var key = container is Separator ? "SharedMenuSeparatorStyle" : "SharedMenuItemStyle";
        return menu.TryFindResource(key) as Style ?? base.SelectStyle(item, container);
    }
}
