using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;

namespace MinminCountdown;

// Scopes the dusk coast header and local pearl/indigo palette to
// ReminderRulesEditorWindow without mutating global Application.Current.Resources.
internal static class ReminderRulesCoast
{
    internal const string CoastHeaderAutomationId = "ReminderRulesEditorCoastHeader";

    private static readonly (string Role, string Source)[] LocalPaletteMappings =
    [
        // Surfaces and structural edges
        ("CanvasBrush", "LavenderMistBrush"),
        ("BackgroundBrush", "LavenderMistBrush"),
        ("PanelBrush", "PearlBrush"),
        ("NoteBrush", "PearlBrush"),
        ("CardBrush", "MainCoastCeramicBrush"),
        ("CardAltBrush", "MainCoastCeramicBrush"),
        ("PinkTintSoftBrush", "MainCoastCeramicBrush"),
        ("WhisperBorderBrush", "MainCoastEdgeBrush"),
        ("PeachLineBrush", "MainCoastEdgeBrush"),
        ("PeachLineColor", "MainCoastEdgeColor"),

        // Text and semantic feedback
        ("InkBrush", "DuskInkBrush"),
        ("BodyBrush", "PlatformIndigoBrush"),
        ("MutedBrush", "MainCoastMutedBrush"),
        ("DangerBrush", "DuskDangerBrush"),
        ("InlineActionEditBrush", "PlatformIndigoBrush"),
        ("InlineActionDangerBrush", "DuskDangerBrush"),
        ("InlineActionDangerColor", "DuskDangerColor"),

        // Primary enamel action ("完成") and focus tokens
        ("MainActionGradientBrush", "FloatingEnamelBrush"),
        ("MainActionHoverGradientBrush", "FloatingEnamelBrush"),
        ("MainActionBrush", "EnamelBaseBrush"),
        ("MainActionHoverBrush", "EnamelTopBrush"),
        ("MainActionPressedBrush", "EnamelBaseBrush"),
        ("MainActionTextBrush", "PearlBrush"),
        ("MainActionInnerHighlightBrush", "MainEnamelGlintBrush"),
        ("MainActionFocusBrush", "PlatformIndigoBrush"),
        ("ActiveBrush", "EnamelBaseBrush"),
        ("ActiveHoverBrush", "DuskInkBrush"),

        // Secondary ceramic capsules, dropdown/overlay hover and selection
        ("SecondaryCapsuleBrush", "MainCoastCeramicBrush"),
        ("SecondaryCapsuleBorderBrush", "MainCoastFieldBrush"),
        ("SecondaryCapsuleHoverBrush", "PearlBrush"),
        ("SecondaryCapsuleHoverBorderBrush", "PlatformIndigoBrush"),
        ("SecondaryCapsulePressedBrush", "MainCoastTintBrush"),
        ("OverlayHoverBrush", "MainCoastTintBrush"),
        ("SegmentSelectedBrush", "MainCoastTintBrush"),
        ("SegmentSelectedForegroundBrush", "DuskInkBrush"),

        // Input slots
        ("InputSlotBorderBrush", "MainCoastFieldBrush"),
        ("InputSlotHoverBorderBrush", "EnamelTopBrush"),
        ("InputSlotInsetBrush", "MainCoastTintBrush")
    ];

    internal static ReminderCoastImage CreateHeaderImage()
    {
        var image = new ReminderCoastImage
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

    internal static void ApplyPalette(Window window)
    {
        var app = Application.Current;
        var contrast = ApplicationTheme.HighContrastEnabled;

        foreach (var (role, source) in LocalPaletteMappings)
        {
            if (contrast)
            {
                window.Resources.Remove(role);
            }
            else
            {
                window.Resources[role] = app.TryFindResource(source)
                    ?? throw new ResourceReferenceKeyNotFoundException($"未找到“{source}”资源。", source);
            }
        }
    }

    internal static void RefreshHeader(Window window, ReminderCoast coast, ReminderCoastImage image)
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
