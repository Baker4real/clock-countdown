using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MinminCountdown;

public sealed class MainCoastImage : System.Windows.Controls.Image
{
    protected override System.Windows.Automation.Peers.AutomationPeer? OnCreateAutomationPeer() => null;
}

// A single immutable scene per size class. The two workspaces share both the decoded
// layers and the horizon. Only the quiet sky to the left grows on wider displays.
internal sealed class MainCoast(string root, DiagnosticLogger logger)
{
    private readonly Dictionary<string, BitmapImage> _layers = [];
    private DrawingImage? _regular;
    private DrawingImage? _compact;
    private double _scale;

    private bool _failed;

    internal static bool IsAssetError(Exception error) => error is IOException or UnauthorizedAccessException
        or FormatException or NotSupportedException or ArgumentException or System.Runtime.InteropServices.COMException;

    internal DrawingImage? ForSize(bool compact, double dpiScale)
    {
        if (_failed) return null;
        var scale = Math.Clamp(dpiScale, 1, 2);
        if (_scale != scale)
        {
            _scale = scale;
            _regular = _compact = null;
            _layers.Clear();
        }
        try
        {
            return compact ? _compact ??= Compose(true) : _regular ??= Compose(false);
        }
        catch (Exception error) when (IsAssetError(error))
        {
            _failed = true;
            logger.Warning("MainCoastUnavailable", error);
            return null;
        }
    }

    private DrawingImage Compose(bool compact)
    {
        // The bay's viewbox is in source pixels. Other layers share one decode at
        // the larger of the two drawing sizes, bounded by the native width.
        foreach (var (name, source, dip) in new[] { ("bay", 1040, 1040), ("tram", 244, 165), ("cinnamoroll", 232, 111),
                     ("mymelody", 226, 109), ("kuromi", 204, 92), ("petals", 1024, 515) })
        {
            if (_layers.ContainsKey(name)) continue;
            var widthPx = Math.Min(source, (int)Math.Ceiling(dip * _scale));
            var image = MainWindow.LoadImage(Path.Combine(root, "assets", "floating-plush", $"dusk-{name}.png"), widthPx)
                ?? throw new FileNotFoundException($"dusk-{name}.png");
            _layers.Add(name, image);
        }

        double width = compact ? 720 : 864;
        double height = compact ? 96 : 174;
        var bounds = new Rect(0, 0, width, height + 8);
        var scene = new DrawingGroup();
        using (var dc = scene.Open())
        {
            dc.DrawRectangle(Brushes.Transparent, null, bounds);
            dc.PushClip(new RectangleGeometry(bounds));
            var bay = new ImageBrush(_layers["bay"])
            {
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = compact ? new Rect(250, 363, 582, 193) : new Rect(247, 308, 585, 248),
                Stretch = Stretch.Fill
            };
            var left = compact ? 305 : 238;
            dc.PushOpacityMask(new LinearGradientBrush
            {
                GradientStops = { new(Colors.Transparent, 0), new(Colors.Black, .34) },
                EndPoint = new Point(1, 0)
            });
            dc.DrawRectangle(bay, null, new Rect(left, 0, width - left, height));
            dc.Pop();
            void Place(string layer, Rect area) => dc.DrawImage(_layers[layer], area);
            Place("tram", compact ? new Rect(470, 48, 100, 32) : new Rect(481, 95, 165, 54));
            var cloudRect = compact ? new Rect(314, 33, 96, 15) : new Rect(285, 59, 146, 25);
            var cloud = new RadialGradientBrush((Color)Application.Current.FindResource("PearlColor"), Colors.Transparent);
            dc.DrawRectangle(cloud, null, cloudRect);
            Place("cinnamoroll", compact ? new Rect(328, 5, 73, 40) : new Rect(305, 16, 111, 61));
            Place("mymelody", compact ? new Rect(395, 44, 69, 45) : new Rect(353, 91, 109, 71));
            Place("kuromi", compact ? new Rect(653, 48, 48, 44) : new Rect(764, 79, 92, 84));
            var mist = (Color)Application.Current.FindResource("LavenderMistColor");
            dc.DrawRectangle(new LinearGradientBrush(Color.FromArgb(0, mist.R, mist.G, mist.B), mist, 90),
                null, new Rect(0, height - 24, width, 24));
            Place("petals", compact ? new Rect(383, 77, 329, 23) : new Rect(340, 144, 515, 33));
            dc.Pop();
        }
        var result = new DrawingImage(scene);
        result.Freeze();
        return result;
    }
}

public sealed partial class MainWindow
{
    private static readonly SolidColorBrush DuskNoteSelectionFillBrush = FreezeBrush(0xFF, 0xE5, 0xDF, 0xFD);
    private static readonly SolidColorBrush DuskNoteSelectionRailBrush = FreezeBrush(0xFF, 0x63, 0x54, 0x95);
    private static readonly SolidColorBrush DuskSegmentBadgeActiveBrush = FreezeBrush(0xFF, 0xD5, 0xCC, 0xF3);
    private static readonly TextDecorationCollection DuskCompletedNoteStrikeDecoration = CreateDuskStrikeDecoration();

    private static SolidColorBrush FreezeBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static TextDecorationCollection CreateDuskStrikeDecoration()
    {
        var pen = new Pen(FreezeBrush(0x80, 0x59, 0x56, 0x75), 1);
        pen.Freeze();
        var decoration = new TextDecoration(
            TextDecorationLocation.Strikethrough,
            pen,
            0,
            TextDecorationUnit.FontRecommended,
            TextDecorationUnit.Pixel);
        decoration.Freeze();
        var collection = new TextDecorationCollection { decoration };
        collection.Freeze();
        return collection;
    }

    // Keep the management palette local. Do not recolor floating or secondary windows.
    private void ApplyCoastPalette()
    {
        var app = Application.Current;
        var contrast = ApplicationTheme.HighContrastEnabled;
        void Map(string role, string source)
        {
            if (contrast) Resources.Remove(role);
            else Resources[role] = app.TryFindResource(source)
                ?? throw new ResourceReferenceKeyNotFoundException($"未找到“{source}”资源。", source);
        }
        void Set(string role, object value)
        {
            if (contrast) Resources.Remove(role);
            else Resources[role] = value;
        }
        void KeepApp(FrameworkElement target, string key)
        {
            if (contrast) target.Resources.Remove(key);
            else target.Resources[key] = app.TryFindResource(key)
                ?? throw new ResourceReferenceKeyNotFoundException($"未找到“{key}”资源。", key);
        }
        Map("InkBrush", "DuskInkBrush");
        Map("BodyBrush", "PlatformIndigoBrush");
        Map("MutedBrush", "MainCoastMutedBrush");
        Map("SecondaryCapsuleBrush", "MainCoastCeramicBrush");
        Map("SecondaryCapsuleBorderBrush", "MainCoastFieldBrush");
        Map("SecondaryCapsuleHoverBrush", "PearlBrush");
        Map("SecondaryCapsuleHoverBorderBrush", "PlatformIndigoBrush");
        Map("SecondaryCapsulePressedBrush", "MainCoastTintBrush");
        Map("InputSlotBorderBrush", "MainCoastFieldBrush");
        Map("InputSlotHoverBorderBrush", "EnamelTopBrush");
        Map("InputSlotInsetBrush", "MainCoastTintBrush");
        Map("MainActionGradientBrush", "FloatingEnamelBrush");
        Map("MainActionHoverGradientBrush", "FloatingEnamelBrush");
        Map("MainActionBrush", "EnamelBaseBrush");
        Map("MainActionPressedBrush", "EnamelBaseBrush");
        Map("MainActionHoverBrush", "EnamelTopBrush");
        Map("MainActionTextBrush", "PearlBrush");
        Map("MainActionInnerHighlightBrush", "MainEnamelGlintBrush");
        Map("ActiveBrush", "EnamelBaseBrush");
        Map("ActiveHoverBrush", "DuskInkBrush");
        Map("MainActionFocusBrush", "PlatformIndigoBrush");
        Map("InlineActionEditBrush", "PlatformIndigoBrush");
        Map("InlineActionDangerBrush", "DuskDangerBrush");
        Map("InlineActionDangerColor", "DuskDangerColor");
        Map("CardBrush", "PearlBrush");
        Map("CardAltBrush", "MainCoastCeramicBrush");
        Map("CanvasBrush", "PearlBrush");
        Map("SuccessBrush", "PlatformIndigoBrush");
        Map("StatusBarBrush", "LavenderMistBrush");
        Map("BackgroundBrush", "LavenderMistBrush");
        Map("PeachLineBrush", "MainCoastEdgeBrush");
        Map("PinkTintSoftBrush", "MainCoastCeramicBrush");
        Map("PinkTintBrush", "MainCoastTintBrush");
        Map("EmptyStateHaloBrush", "PearlBrush");
        // Notes workspace dusk-coast local roles (keep global warm tokens untouched).
        Map("NoteBrush", "PearlBrush");
        Map("NoteWhiteBrush", "PearlBrush");
        Map("NoteLineBrush", "MainCoastEdgeBrush");
        Map("NoteTimelineBrush", "MainCoastEdgeBrush");
        Set("NoteActiveRailBrush", DuskNoteSelectionRailBrush);
        Map("NoteCompletedRailBrush", "MainCoastMutedBrush");
        Set("PeachTintBrush", DuskNoteSelectionFillBrush);
        Set("PeachRailBrush", DuskNoteSelectionRailBrush);
        Set("PeachBadgeBrush", DuskSegmentBadgeActiveBrush);
        Map("PeachBadgeMutedBrush", "LavenderMistBrush");
        Set("CompletedNoteStrikeDecoration", DuskCompletedNoteStrikeDecoration);
        // Preserve the saved 4-color tag creation swatches inside TagManagerPopup.
        KeepApp(NewTagColorPeach, "PeachBadgeBrush");
        KeepApp(NewTagColorNoteYellow, "NoteBrush");
        // #393：浅紫多选横幅（#E5DFFD）上的「删除所选」采用暮色危险深红 #992E3D（对比度 5.80:1 >= 4.5:1），
        // 保持主窗口级 DangerBrush 与高对比度系统映射不变。
        if (contrast) DeleteSelectedNotesButton.Resources.Remove("DangerBrush");
        else DeleteSelectedNotesButton.Resources["DangerBrush"] = app.TryFindResource("DuskDangerBrush")
            ?? throw new ResourceReferenceKeyNotFoundException("未找到“DuskDangerBrush”资源。", "DuskDangerBrush");
    }
}
