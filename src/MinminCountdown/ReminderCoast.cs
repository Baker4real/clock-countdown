using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MinminCountdown;

public sealed class ReminderCoastImage : System.Windows.Controls.Image
{
    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}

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

    internal static void ApplyPalette(Window window)
    {
        var app = Application.Current;
        var contrast = ApplicationTheme.HighContrastEnabled;

        void Map(string role, string source)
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

        // Surfaces and structural edges
        Map("ReminderPageBrush", "LavenderMistBrush");
        Map("BackgroundBrush", "LavenderMistBrush");
        Map("ReminderCardBrush", "PearlBrush");
        Map("CardBrush", "PearlBrush");
        Map("OverlaySurfaceBrush", "PearlBrush");
        Map("OverlayBorderBrush", "MainCoastEdgeBrush");
        Map("WhisperBorderBrush", "MainCoastEdgeBrush");
        Map("PeachLineBrush", "MainCoastEdgeBrush");
        Map("PeachLineColor", "MainCoastEdgeColor");

        // Text and semantic feedback
        Map("InkBrush", "DuskInkBrush");
        Map("BodyBrush", "PlatformIndigoBrush");
        Map("MutedBrush", "MainCoastMutedBrush");
        Map("InlineActionEditBrush", "PlatformIndigoBrush");
        Map("DangerBrush", "DuskDangerBrush");

        // Primary enamel action and focus tokens
        Map("MainActionGradientBrush", "FloatingEnamelBrush");
        Map("MainActionHoverGradientBrush", "FloatingEnamelBrush");
        Map("MainActionBrush", "EnamelBaseBrush");
        Map("MainActionHoverBrush", "EnamelTopBrush");
        Map("MainActionPressedBrush", "EnamelBaseBrush");
        Map("MainActionTextBrush", "PearlBrush");
        Map("MainActionInnerHighlightBrush", "MainEnamelGlintBrush");
        Map("MainActionFocusBrush", "PlatformIndigoBrush");
        Map("ActiveBrush", "EnamelBaseBrush");
        Map("ActiveHoverBrush", "DuskInkBrush");

        // Secondary ceramic capsules, ghost hover, and scrollbar resting track
        Map("SecondaryCapsuleBrush", "PearlBrush");
        Map("SecondaryCapsuleBorderBrush", "MainCoastEdgeBrush");
        Map("SecondaryCapsuleHoverBrush", "MainCoastExpiredBrush");
        Map("SecondaryCapsuleHoverBorderBrush", "MainCoastFieldBrush");
        Map("SecondaryCapsulePressedBrush", "MainCoastTintBrush");
        Map("CardAltBrush", "MainCoastCeramicBrush");
        Map("OverlayHoverBrush", "MainCoastTintBrush");

        // Source badges and custom snooze inputs
        Map("SourceNoteIconBrush", "MainCoastTintBrush");
        Map("NoteLineBrush", "MainCoastEdgeBrush");
        Map("PinkAccentStrongBrush", "EnamelRoseBrush");
        Map("InputSlotBorderBrush", "MainCoastFieldBrush");
        Map("InputSlotHoverBorderBrush", "EnamelTopBrush");
        Map("InputSlotInsetBrush", "MainCoastTintBrush");
    }

    internal static void ApplySnoozeMenuPalette(ContextMenu menu)
    {
        if (ApplicationTheme.HighContrastEnabled)
        {
            return;
        }

        var app = Application.Current;

        void Map(string role, string source) =>
            menu.Resources[role] = app.TryFindResource(source)
                ?? throw new ResourceReferenceKeyNotFoundException($"未找到“{source}”资源。", source);

        Map("OverlaySurfaceBrush", "PearlBrush");
        Map("OverlayBorderBrush", "MainCoastEdgeBrush");
        Map("PeachLineBrush", "MainCoastEdgeBrush");
        Map("InkBrush", "DuskInkBrush");
        Map("MainActionBrush", "LavenderMistBrush");
        Map("MainActionTextBrush", "DuskInkBrush");
    }

    private DrawingImage Compose()
    {
        var decodeWidth = Math.Min(
            SourceWidthPx,
            (int)Math.Ceiling(SceneWidth * _scale * (SourceWidthPx / CropWidth)));
        _bay ??= MainWindow.LoadImage(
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
