using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MinminCountdown;

// Crops the approved dusk bay station vista for the reminder center header and
// scopes the dusk coast palette locally to the reminder center window.
internal sealed class ReminderCoast(string assetRoot, DiagnosticLogger? logger)
{
    internal const double SceneWidth = 280;
    internal const double SceneHeight = 70;
    private const int SourceWidthPx = 1040;
    private const int SourceHeightPx = 780;
    // Matches the mascot-free bay, viaduct bridge, lit station, and flower rim band.
    private const double CropX = 250;
    private const double CropY = 368;
    private const double CropWidth = 580;
    private const double CropHeight = 222;
    private const double BottomFadeHeight = 18;

    private BitmapImage? _bay;
    private DrawingImage? _scene;
    private double _scale;
    private bool _failed;

    internal DrawingImage? ForDpi(double dpiScale)
    {
        if (_failed)
        {
            return null;
        }

        var scale = Math.Clamp(dpiScale, 1, 2);
        if (_scale != scale)
        {
            _scale = scale;
            _scene = null;
            _bay = null;
        }

        if (_scene is not null)
        {
            return _scene;
        }

        try
        {
            _scene = Compose();
            return _scene;
        }
        catch (Exception error) when (MainCoast.IsAssetError(error))
        {
            _failed = true;
            _bay = null;
            _scene = null;
            logger?.Warning("ReminderCoastUnavailable", error);
            return null;
        }
    }

    private static readonly ApplicationTheme.ScopedPaletteMapping[] WindowPaletteMappings =
    [
        // Surfaces and structural edges
        new("ReminderPageBrush", "LavenderMistBrush"),
        new("BackgroundBrush", "LavenderMistBrush"),
        new("ReminderCardBrush", "PearlBrush"),
        new("CardBrush", "PearlBrush"),
        new("OverlaySurfaceBrush", "PearlBrush"),
        new("OverlayBorderBrush", "MainCoastEdgeBrush"),
        new("WhisperBorderBrush", "MainCoastEdgeBrush"),
        new("PeachLineBrush", "MainCoastEdgeBrush"),
        new("PeachLineColor", "MainCoastEdgeColor"),

        // Text and semantic feedback
        new("InkBrush", "DuskInkBrush"),
        new("BodyBrush", "PlatformIndigoBrush"),
        new("MutedBrush", "MainCoastMutedBrush"),
        new("InlineActionEditBrush", "PlatformIndigoBrush"),
        new("DangerBrush", "DuskDangerBrush"),

        // Primary enamel action and focus tokens
        new("MainActionGradientBrush", "FloatingEnamelBrush"),
        new("MainActionBrush", "EnamelBaseBrush"),
        new("MainActionTextBrush", "PearlBrush"),
        new("MainActionFocusBrush", "PlatformIndigoBrush"),
        new("ActiveBrush", "EnamelBaseBrush"),
        new("ActiveHoverBrush", "DuskInkBrush"),

        // Secondary ceramic capsules, ghost hover, and scrollbar resting track
        new("SecondaryCapsuleBrush", "PearlBrush"),
        new("SecondaryCapsuleBorderBrush", "MainCoastEdgeBrush"),
        new("SecondaryCapsuleHoverBrush", "MainCoastExpiredBrush"),
        new("SecondaryCapsuleHoverBorderBrush", "MainCoastFieldBrush"),
        new("SecondaryCapsulePressedBrush", "MainCoastTintBrush"),
        new("CardAltBrush", "MainCoastCeramicBrush"),
        new("OverlayHoverBrush", "MainCoastTintBrush"),

        // Source badges and custom snooze inputs
        new("SourceNoteIconBrush", "MainCoastTintBrush"),
        new("NoteLineBrush", "MainCoastEdgeBrush"),
        new("PinkAccentStrongBrush", "EnamelRoseBrush"),
        new("InputSlotBorderBrush", "MainCoastFieldBrush"),
        new("InputSlotHoverBorderBrush", "EnamelTopBrush"),
        new("InputSlotInsetBrush", "MainCoastTintBrush")
    ];

    private static readonly ApplicationTheme.ScopedPaletteMapping[] SnoozeMenuPaletteMappings =
    [
        new("OverlaySurfaceBrush", "PearlBrush"),
        new("OverlayBorderBrush", "MainCoastEdgeBrush"),
        new("PeachLineBrush", "MainCoastEdgeBrush"),
        new("InkBrush", "DuskInkBrush"),
        new("OverlayHoverBrush", "LavenderMistBrush")
    ];

    internal static IDisposable AttachPalette(Window window) =>
        ApplicationTheme.AttachScopedPalette(window, WindowPaletteMappings);

    internal static void ApplySnoozeMenuPalette(ContextMenu menu) =>
        ApplicationTheme.ApplyDayScopedPalette(menu.Resources, SnoozeMenuPaletteMappings);

    private DrawingImage Compose()
    {
        var decodeWidth = Math.Min(
            SourceWidthPx,
            (int)Math.Ceiling(SceneWidth * _scale * (SourceWidthPx / CropWidth)));
        _bay ??= SharedBitmapLoader.Load(
            Path.Combine(assetRoot, "assets", "floating-plush", "dusk-bay.png"),
            decodeWidth)
            ?? throw new FileNotFoundException("dusk-bay.png");

        var bounds = new Rect(0, 0, SceneWidth, SceneHeight);
        var scene = new DrawingGroup();
        using (var dc = scene.Open())
        {
            dc.DrawRectangle(Brushes.Transparent, null, bounds);
            dc.PushClip(new RectangleGeometry(bounds));

            var bay = new ImageBrush(_bay)
            {
                ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
                Viewbox = new Rect(
                    CropX / SourceWidthPx,
                    CropY / SourceHeightPx,
                    CropWidth / SourceWidthPx,
                    CropHeight / SourceHeightPx),
                Stretch = Stretch.Fill
            };
            var leftFade = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 0),
                GradientStops =
                {
                    new GradientStop(Colors.Transparent, 0.0),
                    new GradientStop(Color.FromArgb(0xC8, 0, 0, 0), 0.24),
                    new GradientStop(Colors.Black, 0.38)
                }
            };
            dc.PushOpacityMask(leftFade);
            dc.DrawRectangle(bay, null, bounds);
            dc.Pop();

            var mist = (Color)Application.Current.FindResource("LavenderMistColor");
            var bottomFade = new LinearGradientBrush(
                Color.FromArgb(0, mist.R, mist.G, mist.B),
                mist,
                90);
            dc.DrawRectangle(bottomFade, null, new Rect(0, SceneHeight - BottomFadeHeight, SceneWidth, BottomFadeHeight));
            dc.Pop();
        }

        var result = new DrawingImage(scene);
        result.Freeze();
        return result;
    }
}
