using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;

namespace MinminCountdown;

// Scopes the dusk coast header and local pearl/indigo palette to
// ReminderRulesEditorWindow without mutating global Application.Current.Resources.
internal static class ReminderRulesCoast
{
    internal const string CoastHeaderAutomationId = "ReminderRulesEditorCoastHeader";

    private static readonly ApplicationTheme.ScopedPaletteMapping[] LocalPaletteMappings =
    [
        // Surfaces and structural edges
        new("CanvasBrush", "LavenderMistBrush"),
        new("BackgroundBrush", "LavenderMistBrush"),
        new("PanelBrush", "PearlBrush"),
        new("NoteBrush", "PearlBrush"),
        new("CardBrush", "MainCoastCeramicBrush"),
        new("CardAltBrush", "MainCoastCeramicBrush"),
        new("PinkTintSoftBrush", "MainCoastCeramicBrush"),
        new("WhisperBorderBrush", "MainCoastEdgeBrush"),
        new("PeachLineBrush", "MainCoastEdgeBrush"),
        new("PeachLineColor", "MainCoastEdgeColor"),

        // Text and semantic feedback
        new("InkBrush", "DuskInkBrush"),
        new("BodyBrush", "PlatformIndigoBrush"),
        new("MutedBrush", "MainCoastMutedBrush"),
        new("DangerBrush", "DuskDangerBrush"),
        new("InlineActionEditBrush", "PlatformIndigoBrush"),
        new("InlineActionDangerBrush", "DuskDangerBrush"),
        new("InlineActionDangerColor", "DuskDangerColor"),

        // Primary enamel action ("完成") and focus tokens
        new("MainActionGradientBrush", "FloatingEnamelBrush"),
        new("MainActionBrush", "EnamelBaseBrush"),
        new("MainActionTextBrush", "PearlBrush"),
        new("MainActionFocusBrush", "PlatformIndigoBrush"),
        new("ActiveBrush", "EnamelBaseBrush"),
        new("ActiveHoverBrush", "DuskInkBrush"),

        // Secondary ceramic capsules, dropdown/overlay hover and selection
        new("SecondaryCapsuleBrush", "MainCoastCeramicBrush"),
        new("SecondaryCapsuleBorderBrush", "MainCoastFieldBrush"),
        new("SecondaryCapsuleHoverBrush", "PearlBrush"),
        new("SecondaryCapsuleHoverBorderBrush", "PlatformIndigoBrush"),
        new("SecondaryCapsulePressedBrush", "MainCoastTintBrush"),
        new("OverlayHoverBrush", "MainCoastTintBrush"),
        new("SegmentSelectedBrush", "MainCoastTintBrush"),
        new("SegmentSelectedForegroundBrush", "DuskInkBrush"),

        // Input slots
        new("InputSlotBorderBrush", "MainCoastFieldBrush"),
        new("InputSlotHoverBorderBrush", "EnamelTopBrush"),
        new("InputSlotInsetBrush", "MainCoastTintBrush")
    ];

    internal static SilentDecorativeImage CreateHeaderImage()
    {
        var image = new SilentDecorativeImage
        {
            Width = ReminderCoast.SceneWidth,
            Height = ReminderCoast.SceneHeight,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Stretch = Stretch.Fill,
            IsHitTestVisible = false,
            Focusable = false
        };
        AutomationProperties.SetAutomationId(image, CoastHeaderAutomationId);
        return image;
    }

    internal static IDisposable AttachPalette(Window window) =>
        ApplicationTheme.AttachScopedPalette(window, LocalPaletteMappings);

    internal static void RefreshHeader(Window window, ReminderCoast coast, SilentDecorativeImage image)
    {
        if (ApplicationTheme.HighContrastEnabled)
        {
            image.Visibility = Visibility.Collapsed;
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(window);
        var scale = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        var scene = coast.ForDpi(scale);
        image.Source = scene;
        image.Visibility = scene is null ? Visibility.Collapsed : Visibility.Visible;
    }
}
