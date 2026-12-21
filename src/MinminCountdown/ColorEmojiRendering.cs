using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MinminCountdown;

internal sealed record ColorEmojiGlyph(
    BitmapSource Bitmap,
    double WidthDip,
    double HeightDip,
    double BaselineDip);

/// <summary>
/// Offscreen DirectWrite + Direct2D + WIC rasterizer for Windows color fonts (including Windows 11 COLRv1
/// Fluent Emoji gradients and Windows 10 COLRv0/SVG/bitmap color glyphs). Uses pure managed COM vtable
/// invocation with zero third-party packages and graceful monochrome fallback if native initialization fails.
/// </summary>
internal static class ColorEmojiEngine
{
    private const int MaxCacheEntries = 512;
    private const uint D2D1DrawTextOptionsEnableColorFont = 4u;
    private const uint D2D1TextAntialiasModeGrayscale = 2u;
    private const uint DxgiFormatB8G8R8A8Unorm = 87u;
    private const uint D2D1AlphaModePremultiplied = 1u;
    private const int WicBitmapCacheOnLoad = 2;
    private const uint ClsCtxInprocServer = 1u;

    private static readonly Guid IidIDWriteFactory = new("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");
    private static readonly Guid IidID2D1Factory = new("06152247-6f50-465a-9245-118bfd3b6007");
    private static readonly Guid ClsidWicImagingFactory = new("cacaf262-9370-4615-a13b-9f5539da4c0a");
    private static readonly Guid IidIWicImagingFactory = new("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
    private static readonly Guid GuidWicPixelFormat32bppPbgra = new("6fddc324-4e03-4bfe-b185-3d77768dc910");

    private static readonly object RenderLock = new();
    private static readonly ConcurrentDictionary<GlyphCacheKey, ColorEmojiGlyph?> Cache = new();

    private static bool _nativeInitAttempted;
    private static nint _dwFactory;
    private static nint _d2dFactory;
    private static nint _wicFactory;

    private readonly record struct GlyphCacheKey(string Cluster, int FontSizeDeci, int DpiInt);

    [DllImport("dwrite.dll", ExactSpelling = true)]
    private static extern int DWriteCreateFactory(int factoryType, in Guid iid, out nint factory);

    [DllImport("d2d1.dll", ExactSpelling = true)]
    private static extern int D2D1CreateFactory(int factoryType, in Guid riid, nint pFactoryOptions, out nint ppIFactory);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoCreateInstance(in Guid rclsid, nint pUnkOuter, uint dwClsContext, in Guid riid, out nint ppv);

    [StructLayout(LayoutKind.Sequential)]
    private struct D2D1PixelFormat
    {
        public uint Format;
        public uint AlphaMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D2D1RenderTargetProperties
    {
        public uint Type;
        public D2D1PixelFormat PixelFormat;
        public float DpiX;
        public float DpiY;
        public uint Usage;
        public uint MinLevel;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D2D1ColorF
    {
        public float R;
        public float G;
        public float B;
        public float A;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D2D1Point2F
    {
        public float X;
        public float Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWriteTextMetrics
    {
        public float Left;
        public float Top;
        public float Width;
        public float WidthIncludingTrailingWhitespace;
        public float Height;
        public float LayoutWidth;
        public float LayoutHeight;
        public uint MaxBidiReorderingDepth;
        public uint LineCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWriteLineMetrics
    {
        public uint Length;
        public uint TrailingWhitespaceLength;
        public uint NewlineLength;
        public float Height;
        public float Baseline;
        public int IsTrimmed;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint ReleaseDelegate(nint self);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateTextFormatDelegate(
        nint self,
        [MarshalAs(UnmanagedType.LPWStr)] string fontFamilyName,
        nint fontCollection,
        int fontWeight,
        int fontStyle,
        int fontStretch,
        float fontSize,
        [MarshalAs(UnmanagedType.LPWStr)] string localeName,
        out nint textFormat);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateTextLayoutDelegate(
        nint self,
        [MarshalAs(UnmanagedType.LPWStr)] string text,
        uint stringLength,
        nint textFormat,
        float maxWidth,
        float maxHeight,
        out nint textLayout);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetLineMetricsDelegate(
        nint self,
        out DWriteLineMetrics lineMetrics,
        uint maxLineCount,
        out uint actualLineCount);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetMetricsDelegate(nint self, out DWriteTextMetrics textMetrics);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateWicBitmapDelegate(
        nint self,
        uint width,
        uint height,
        in Guid pixelFormat,
        int option,
        out nint bitmap);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CopyPixelsDelegate(
        nint self,
        nint rect,
        uint stride,
        uint bufferSize,
        [Out] byte[] buffer);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateWicBitmapRenderTargetDelegate(
        nint self,
        nint target,
        in D2D1RenderTargetProperties renderTargetProperties,
        out nint renderTarget);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateSolidColorBrushDelegate(
        nint self,
        in D2D1ColorF color,
        nint brushProperties,
        out nint solidColorBrush);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void DrawTextLayoutDelegate(
        nint self,
        D2D1Point2F origin,
        nint textLayout,
        nint defaultFillBrush,
        uint options);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void SetTextAntialiasModeDelegate(nint self, uint mode);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ClearDelegate(nint self, in D2D1ColorF clearColor);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void BeginDrawDelegate(nint self);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EndDrawDelegate(nint self, out ulong tag1, out ulong tag2);

    internal static bool MayContainColorEmoji(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var span = text.AsSpan();
        for (var i = 0; i < span.Length; i++)
        {
            var c = span[i];
            if (c is (>= '\uD800' and <= '\uDBFF')
                or '\uFE0F'
                or '\u20E3'
                or '\u200D'
                or (>= '\u203C' and <= '\u2BFF')
                or '\u3030'
                or '\u303D'
                or '\u3297'
                or '\u3299')
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsCandidateCluster(string cluster)
    {
        if (string.IsNullOrEmpty(cluster))
        {
            return false;
        }

        // Respect explicit Unicode Text Presentation Selector (U+FE0E).
        if (cluster.Contains('\uFE0E'))
        {
            return false;
        }

        return MayContainColorEmoji(cluster);
    }

    internal static ColorEmojiGlyph? TryRender(string cluster, double fontSizeDip, double dpi)
    {
        if (!IsCandidateCluster(cluster))
        {
            return null;
        }

        var clampedFontSize = Math.Clamp(double.IsFinite(fontSizeDip) && fontSizeDip > 0 ? fontSizeDip : 16.0, 8.0, 128.0);
        var clampedDpi = Math.Clamp(double.IsFinite(dpi) && dpi > 0 ? dpi : 96.0, 72.0, 480.0);
        var key = new GlyphCacheKey(
            cluster,
            (int)Math.Round(clampedFontSize * 10.0),
            (int)Math.Round(clampedDpi));

        if (Cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        ColorEmojiGlyph? rendered;
        lock (RenderLock)
        {
            if (Cache.TryGetValue(key, out cached))
            {
                return cached;
            }

            if (!EnsureNativeFactoriesLocked())
            {
                return null;
            }

            // Explicit Emoji Presentation Selector (U+FE0F) or Combining Enclosing Keycap (U+20E3)
            // routes directly to Segoe UI Emoji so sequences like ♠️, ✈️, ✔️, 1️⃣ don't fall back
            // to Microsoft YaHei UI monochrome glyphs.
            var fontFamily = cluster.Contains('\uFE0F') || cluster.Contains('\u20E3')
                ? "Segoe UI Emoji"
                : "Microsoft YaHei UI";

            rendered = RenderClusterLocked(cluster, fontFamily, (float)clampedFontSize, (float)clampedDpi);
            if (Cache.Count >= MaxCacheEntries)
            {
                Cache.Clear();
            }

            Cache[key] = rendered;
        }

        return rendered;
    }

    private static bool EnsureNativeFactoriesLocked()
    {
        if (_nativeInitAttempted)
        {
            return _dwFactory != 0 && _d2dFactory != 0 && _wicFactory != 0;
        }

        _nativeInitAttempted = true;
        try
        {
            if (DWriteCreateFactory(0 /* SHARED */, IidIDWriteFactory, out _dwFactory) < 0)
            {
                _dwFactory = 0;
                return false;
            }

            if (D2D1CreateFactory(1 /* MULTI_THREADED */, IidID2D1Factory, 0, out _d2dFactory) < 0)
            {
                ReleaseCom(ref _dwFactory);
                _d2dFactory = 0;
                return false;
            }

            if (CoCreateInstance(ClsidWicImagingFactory, 0, ClsCtxInprocServer, IidIWicImagingFactory, out _wicFactory) < 0)
            {
                ReleaseCom(ref _d2dFactory);
                ReleaseCom(ref _dwFactory);
                _wicFactory = 0;
                return false;
            }

            return true;
        }
        catch
        {
            ReleaseCom(ref _wicFactory);
            ReleaseCom(ref _d2dFactory);
            ReleaseCom(ref _dwFactory);
            return false;
        }
    }

    private static ColorEmojiGlyph? RenderClusterLocked(
        string text,
        string fontFamily,
        float fontSizeDip,
        float dpi)
    {
        nint textFormat = 0;
        nint textLayout = 0;
        try
        {
            var createTextFormat = GetVtableDelegate<CreateTextFormatDelegate>(_dwFactory, 15);
            if (createTextFormat(_dwFactory, fontFamily, 0, 400, 0, 5, fontSizeDip, "zh-CN", out textFormat) < 0 ||
                textFormat == 0)
            {
                return null;
            }

            var createTextLayout = GetVtableDelegate<CreateTextLayoutDelegate>(_dwFactory, 18);
            if (createTextLayout(_dwFactory, text, (uint)text.Length, textFormat, 4096f, 4096f, out textLayout) < 0 ||
                textLayout == 0)
            {
                return null;
            }

            var getMetrics = GetVtableDelegate<GetMetricsDelegate>(textLayout, 60);
            if (getMetrics(textLayout, out var metrics) < 0 ||
                metrics.WidthIncludingTrailingWhitespace <= 0.1f ||
                metrics.Height <= 0.1f)
            {
                return null;
            }

            var getLineMetrics = GetVtableDelegate<GetLineMetricsDelegate>(textLayout, 59);
            getLineMetrics(textLayout, out var lineMetrics, 1, out _);
            var baselineDip = lineMetrics.Baseline > 0.1f ? lineMetrics.Baseline : metrics.Height * 0.8f;

            var scale = dpi / 96f;
            var pxW = Math.Clamp((int)Math.Ceiling(metrics.WidthIncludingTrailingWhitespace * scale), 4, 512);
            var pxH = Math.Clamp((int)Math.Ceiling(metrics.Height * scale), 4, 512);

            // First pass with sentinel pure magenta default foreground brush: any monochrome glyph
            // renders exclusively as premultiplied magenta (R==A, G==0, B==A), whereas color glyphs
            // (including dark emojis like ⬛, ⚫, 🖤) emit non-sentinel RGB pixels.
            var sentinelColor = new D2D1ColorF { R = 1f, G = 0f, B = 1f, A = 1f };
            var pixels = RasterizeLayoutLocked(textLayout, pxW, pxH, dpi, sentinelColor);
            if (pixels is null)
            {
                return null;
            }

            var hasNonSentinelColor = false;
            var hasSentinelPixels = false;
            for (var i = 0; i < pixels.Length; i += 4)
            {
                var b = pixels[i];
                var g = pixels[i + 1];
                var r = pixels[i + 2];
                var a = pixels[i + 3];
                if (a <= 16)
                {
                    continue;
                }

                if (g > 4 || Math.Abs(r - a) > 4 || Math.Abs(b - a) > 4)
                {
                    hasNonSentinelColor = true;
                }
                else if (a > 32)
                {
                    hasSentinelPixels = true;
                }
            }

            if (!hasNonSentinelColor)
            {
                return null;
            }

            // If any opaque pixel matched the sentinel magenta (e.g., a color font referencing
            // palette entry 0xFFFF foreground color), re-render once with Dusk Ink (#313456)
            // so sentinel magenta never appears in output.
            if (hasSentinelPixels)
            {
                var inkColor = new D2D1ColorF { R = 0x31 / 255f, G = 0x34 / 255f, B = 0x56 / 255f, A = 1f };
                var cleanPixels = RasterizeLayoutLocked(textLayout, pxW, pxH, dpi, inkColor);
                if (cleanPixels is not null)
                {
                    pixels = cleanPixels;
                }
            }

            var stride = pxW * 4;
            var bitmap = BitmapSource.Create(pxW, pxH, dpi, dpi, PixelFormats.Pbgra32, null, pixels, stride);
            bitmap.Freeze();
            return new ColorEmojiGlyph(bitmap, pxW / (double)scale, pxH / (double)scale, baselineDip);
        }
        catch
        {
            return null;
        }
        finally
        {
            ReleaseCom(ref textLayout);
            ReleaseCom(ref textFormat);
        }
    }

    private static byte[]? RasterizeLayoutLocked(
        nint textLayout,
        int pxW,
        int pxH,
        float dpi,
        D2D1ColorF defaultBrushColor)
    {
        nint wicBitmap = 0;
        nint renderTarget = 0;
        nint brush = 0;
        try
        {
            var createWicBitmap = GetVtableDelegate<CreateWicBitmapDelegate>(_wicFactory, 17);
            if (createWicBitmap(_wicFactory, (uint)pxW, (uint)pxH, GuidWicPixelFormat32bppPbgra, WicBitmapCacheOnLoad, out wicBitmap) < 0 ||
                wicBitmap == 0)
            {
                return null;
            }

            var props = new D2D1RenderTargetProperties
            {
                Type = 0,
                PixelFormat = new D2D1PixelFormat
                {
                    Format = DxgiFormatB8G8R8A8Unorm,
                    AlphaMode = D2D1AlphaModePremultiplied
                },
                DpiX = dpi,
                DpiY = dpi,
                Usage = 0,
                MinLevel = 0
            };
            var createRenderTarget = GetVtableDelegate<CreateWicBitmapRenderTargetDelegate>(_d2dFactory, 13);
            if (createRenderTarget(_d2dFactory, wicBitmap, props, out renderTarget) < 0 ||
                renderTarget == 0)
            {
                return null;
            }

            var createBrush = GetVtableDelegate<CreateSolidColorBrushDelegate>(renderTarget, 8);
            if (createBrush(renderTarget, defaultBrushColor, 0, out brush) < 0 || brush == 0)
            {
                return null;
            }

            var beginDraw = GetVtableDelegate<BeginDrawDelegate>(renderTarget, 48);
            var clear = GetVtableDelegate<ClearDelegate>(renderTarget, 47);
            var setTextAntialias = GetVtableDelegate<SetTextAntialiasModeDelegate>(renderTarget, 34);
            var drawTextLayout = GetVtableDelegate<DrawTextLayoutDelegate>(renderTarget, 28);
            var endDraw = GetVtableDelegate<EndDrawDelegate>(renderTarget, 49);

            beginDraw(renderTarget);
            var transparent = new D2D1ColorF { R = 0f, G = 0f, B = 0f, A = 0f };
            clear(renderTarget, transparent);
            setTextAntialias(renderTarget, D2D1TextAntialiasModeGrayscale);
            drawTextLayout(renderTarget, new D2D1Point2F { X = 0f, Y = 0f }, textLayout, brush, D2D1DrawTextOptionsEnableColorFont);
            if (endDraw(renderTarget, out _, out _) < 0)
            {
                return null;
            }

            var stride = pxW * 4;
            var pixels = new byte[stride * pxH];
            var copyPixels = GetVtableDelegate<CopyPixelsDelegate>(wicBitmap, 7);
            if (copyPixels(wicBitmap, 0, (uint)stride, (uint)pixels.Length, pixels) < 0)
            {
                return null;
            }

            return pixels;
        }
        finally
        {
            ReleaseCom(ref brush);
            ReleaseCom(ref renderTarget);
            ReleaseCom(ref wicBitmap);
        }
    }

    private static TDelegate GetVtableDelegate<TDelegate>(nint comPtr, int slot) where TDelegate : Delegate
    {
        var vtable = Marshal.ReadIntPtr(comPtr);
        var fnPtr = Marshal.ReadIntPtr(vtable, slot * IntPtr.Size);
        return Marshal.GetDelegateForFunctionPointer<TDelegate>(fnPtr);
    }

    private static void ReleaseCom(ref nint ptr)
    {
        if (ptr == 0)
        {
            return;
        }

        try
        {
            var release = GetVtableDelegate<ReleaseDelegate>(ptr, 2);
            release(ptr);
        }
        catch
        {
            // Best-effort COM release.
        }
        finally
        {
            ptr = 0;
        }
    }
}

/// <summary>
/// Renders color emojis inside standard WPF <see cref="TextBlock"/> instances while keeping
/// zero-emoji strings on the stock <see cref="TextBlock.Text"/> fast path, preserving
/// accessibility names, PerMonitorV2 DPI sharpness, search highlighting, and ellipsis trimming.
/// </summary>
internal static class ColorEmojiText
{
    public static readonly DependencyProperty TextProperty =
        DependencyProperty.RegisterAttached(
            "Text",
            typeof(string),
            typeof(ColorEmojiText),
            new PropertyMetadata(null, OnTextPropertyChanged));

    public static readonly DependencyProperty ContentProperty =
        DependencyProperty.RegisterAttached(
            "Content",
            typeof(object),
            typeof(ColorEmojiText),
            new PropertyMetadata(null, OnContentPropertyChanged));

    internal static readonly DependencyProperty SourceTextProperty =
        DependencyProperty.RegisterAttached(
            "SourceText",
            typeof(string),
            typeof(ColorEmojiText),
            new PropertyMetadata(null));

    public static readonly DependencyProperty HasColorEmojiProperty =
        DependencyProperty.RegisterAttached(
            "HasColorEmoji",
            typeof(bool),
            typeof(ColorEmojiText),
            new PropertyMetadata(false));

    public static bool GetHasColorEmoji(DependencyObject obj) => (bool)obj.GetValue(HasColorEmojiProperty);

    public static void SetHasColorEmoji(DependencyObject obj, bool value) => obj.SetValue(HasColorEmojiProperty, value);

    private static readonly DependencyProperty AutoManagedAutomationNameProperty =
        DependencyProperty.RegisterAttached(
            "AutoManagedAutomationName",
            typeof(string),
            typeof(ColorEmojiText),
            new PropertyMetadata(null));

    private static readonly DependencyProperty StateProperty =
        DependencyProperty.RegisterAttached(
            "State",
            typeof(TextBlockEmojiState),
            typeof(ColorEmojiText),
            new PropertyMetadata(null));

    public static string? GetText(DependencyObject obj) => (string?)obj.GetValue(TextProperty);

    public static void SetText(DependencyObject obj, string? value)
    {
        obj.SetValue(TextProperty, value);
        if (obj is TextBlock target)
        {
            ApplyText(target, value ?? string.Empty);
        }
    }

    public static object? GetContent(DependencyObject obj) => obj.GetValue(ContentProperty);

    public static void SetContent(DependencyObject obj, object? value) => obj.SetValue(ContentProperty, value);

    internal static string GetSourceText(TextBlock target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.GetValue(SourceTextProperty) is string source ? source : target.Text;
    }

    internal static void SetText(TextBlock target, string? text)
    {
        ArgumentNullException.ThrowIfNull(target);
        ApplyText(target, text ?? string.Empty);
    }

    internal static void ResetToPlainText(TextBlock target, string text)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.SetValue(SourceTextProperty, text);
        DetachState(target);
        SetHasColorEmoji(target, false);
        RestoreAutomationNameIfAutoManaged(target, text);
    }

    internal static void SetHighlightedText(
        TextBlock target,
        string text,
        string? searchTerm,
        string highlightBackgroundBrushKey,
        string highlightForegroundBrushKey)
    {
        ArgumentNullException.ThrowIfNull(target);
        var normalizedText = text ?? string.Empty;
        var needle = searchTerm?.Trim() ?? string.Empty;
        target.SetValue(SourceTextProperty, normalizedText);
        SyncAutoAutomationName(target, normalizedText);

        var hasMatch = false;
        if (needle.Length > 0 && normalizedText.Length > 0)
        {
            var probeIndex = CultureInfo.CurrentCulture.CompareInfo.IndexOf(
                normalizedText.AsSpan(),
                needle.AsSpan(),
                CompareOptions.IgnoreCase,
                out var probeLen);
            hasMatch = probeIndex >= 0 && probeLen > 0;
        }

        if (!hasMatch && !ColorEmojiEngine.MayContainColorEmoji(normalizedText))
        {
            DetachState(target);
            SetHasColorEmoji(target, false);
            target.Text = normalizedText;
            return;
        }

        var highlight = hasMatch
            ? new HighlightSpec(needle, highlightBackgroundBrushKey, highlightForegroundBrushKey)
            : null;
        RenderInlines(target, normalizedText, highlight);
    }

    /// <summary>
    /// Truncates a string to at most <paramref name="maxCodeUnits"/> UTF-16 code units
    /// without splitting surrogate pairs or multi-codepoint emoji grapheme clusters.
    /// </summary>
    internal static string TruncateSafe(string text, int maxCodeUnits, string suffix = "…")
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxCodeUnits)
        {
            return text ?? string.Empty;
        }

        var limit = Math.Max(0, maxCodeUnits - suffix.Length);
        var end = 0;
        var enumerator = StringInfo.GetTextElementEnumerator(text);
        while (enumerator.MoveNext())
        {
            var nextEnd = enumerator.ElementIndex + enumerator.GetTextElement().Length;
            if (nextEnd > limit)
            {
                break;
            }

            end = nextEnd;
        }

        return text[..end] + suffix;
    }

    internal static string FirstTextElement(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var enumerator = StringInfo.GetTextElementEnumerator(text);
        return enumerator.MoveNext() ? enumerator.GetTextElement() : text[..1];
    }

    private static void OnTextPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBlock target)
        {
            ApplyText(target, e.NewValue as string ?? string.Empty);
        }
    }

    private static void OnContentPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBlock target)
        {
            var text = e.NewValue switch
            {
                null => string.Empty,
                string s => s,
                _ => e.NewValue.ToString() ?? string.Empty
            };
            ApplyText(target, text);
        }
    }

    private static void ApplyText(TextBlock target, string text)
    {
        target.SetValue(SourceTextProperty, text);
        if (!ColorEmojiEngine.MayContainColorEmoji(text))
        {
            DetachState(target);
            SetHasColorEmoji(target, false);
            RestoreAutomationNameIfAutoManaged(target, text);
            target.Text = text;
            return;
        }

        RenderInlines(target, text, highlight: null);
    }

    private static void RenderInlines(TextBlock target, string text, HighlightSpec? highlight)
    {
        var dpi = ResolveDpi(target);
        var fontSize = target.FontSize > 0 ? target.FontSize : 16.0;
        var segments = BuildSegments(text, highlight, fontSize, dpi, out var anyEmoji);

        if (!anyEmoji && highlight is null)
        {
            DetachState(target);
            SetHasColorEmoji(target, false);
            RestoreAutomationNameIfAutoManaged(target, text);
            target.Text = text;
            return;
        }

        var containers = new List<(InlineUIContainer Container, FrameworkElement Visual)>();
        target.Inlines.Clear();
        var endedWithContainer = false;
        foreach (var segment in segments)
        {
            if (segment.Glyph is null)
            {
                var run = new Run(segment.Text);
                if (segment.IsHighlighted && highlight is not null)
                {
                    run.SetResourceReference(TextElement.BackgroundProperty, highlight.BackgroundBrushKey);
                    run.SetResourceReference(TextElement.ForegroundProperty, highlight.ForegroundBrushKey);
                }

                target.Inlines.Add(run);
                endedWithContainer = false;
            }
            else
            {
                var glyph = segment.Glyph;
                var descent = Math.Max(0.0, glyph.HeightDip - glyph.BaselineDip);
                var img = new Image
                {
                    Source = glyph.Bitmap,
                    Width = glyph.WidthDip,
                    Height = glyph.HeightDip,
                    Stretch = Stretch.None,
                    SnapsToDevicePixels = true,
                    IsHitTestVisible = false
                };
                FrameworkElement visual = img;
                if (segment.IsHighlighted && highlight is not null)
                {
                    var badge = new Border
                    {
                        Child = img,
                        IsHitTestVisible = false,
                        SnapsToDevicePixels = true,
                        Margin = new Thickness(0, 0, 0, -descent)
                    };
                    badge.SetResourceReference(Border.BackgroundProperty, highlight.BackgroundBrushKey);
                    visual = badge;
                }
                else
                {
                    img.Margin = new Thickness(0, 0, 0, -descent);
                }

                var container = new InlineUIContainer(visual)
                {
                    BaselineAlignment = BaselineAlignment.Baseline
                };
                target.Inlines.Add(container);
                containers.Add((container, visual));
                endedWithContainer = true;
            }
        }

        // When a TextBlock ends with an InlineUIContainer, WPF's ElementEnd.GetCharacterRect(Backward)
        // collapses to the container's leading edge instead of its trailing edge even when untrimmed.
        // Appending a zero-width space sentinel adds 0 DIP width and makes trailing-emoji trimming detection exact;
        // SourceText and AutomationProperties.Name keep the original string without the sentinel.
        if (endedWithContainer)
        {
            target.Inlines.Add(new Run("\u200B"));
        }

        SetHasColorEmoji(target, anyEmoji);
        SyncAutoAutomationName(target, text);

        if (anyEmoji)
        {
            var state = GetOrCreateState(target);
            state.Update(text, highlight, fontSize, dpi, containers);
        }
        else
        {
            DetachState(target);
        }
    }

    private static List<RenderedSegment> BuildSegments(
        string text,
        HighlightSpec? highlight,
        double fontSize,
        double dpi,
        out bool anyEmoji)
    {
        anyEmoji = false;
        var spans = SplitHighlightSpans(text, highlight);
        var result = new List<RenderedSegment>(spans.Count * 2);

        foreach (var (spanText, isHighlighted) in spans)
        {
            if (!ColorEmojiEngine.MayContainColorEmoji(spanText))
            {
                result.Add(new RenderedSegment(spanText, null, isHighlighted));
                continue;
            }

            var plainStart = 0;
            var enumerator = StringInfo.GetTextElementEnumerator(spanText);
            while (enumerator.MoveNext())
            {
                var elem = enumerator.GetTextElement();
                var glyph = ColorEmojiEngine.TryRender(elem, fontSize, dpi);
                if (glyph is null)
                {
                    continue;
                }

                anyEmoji = true;
                if (enumerator.ElementIndex > plainStart)
                {
                    result.Add(new RenderedSegment(spanText[plainStart..enumerator.ElementIndex], null, isHighlighted));
                }

                result.Add(new RenderedSegment(elem, glyph, isHighlighted));
                plainStart = enumerator.ElementIndex + elem.Length;
            }

            if (plainStart < spanText.Length)
            {
                result.Add(new RenderedSegment(spanText[plainStart..], null, isHighlighted));
            }
        }

        return result;
    }

    private static List<(string Text, bool IsHighlighted)> SplitHighlightSpans(string text, HighlightSpec? highlight)
    {
        var result = new List<(string Text, bool IsHighlighted)>();
        if (highlight is null || highlight.Needle.Length == 0 || text.Length == 0)
        {
            result.Add((text, false));
            return result;
        }

        var compareInfo = CultureInfo.CurrentCulture.CompareInfo;
        var needleSpan = highlight.Needle.AsSpan();
        var cursor = 0;
        var relativeMatch = compareInfo.IndexOf(text.AsSpan(), needleSpan, CompareOptions.IgnoreCase, out var matchLength);
        while (relativeMatch >= 0 && matchLength > 0)
        {
            var matchIndex = cursor + relativeMatch;
            if (matchIndex > cursor)
            {
                result.Add((text.Substring(cursor, matchIndex - cursor), false));
            }

            result.Add((text.Substring(matchIndex, matchLength), true));
            cursor = matchIndex + matchLength;
            if (cursor >= text.Length)
            {
                break;
            }

            relativeMatch = compareInfo.IndexOf(text.AsSpan(cursor), needleSpan, CompareOptions.IgnoreCase, out matchLength);
        }

        if (cursor < text.Length)
        {
            result.Add((text.Substring(cursor), false));
        }

        return result;
    }

    private static double ResolveDpi(TextBlock target)
    {
        var dpi = VisualTreeHelper.GetDpi(target).PixelsPerInchX;
        return double.IsFinite(dpi) && dpi > 0 ? dpi : 96.0;
    }

    private static void SyncAutoAutomationName(TextBlock target, string text)
    {
        var current = AutomationProperties.GetName(target);
        var autoManaged = target.GetValue(AutoManagedAutomationNameProperty) as string;
        if (string.IsNullOrEmpty(current) || string.Equals(current, autoManaged, StringComparison.Ordinal))
        {
            AutomationProperties.SetName(target, text);
            target.SetValue(AutoManagedAutomationNameProperty, text);
        }
    }

    private static void RestoreAutomationNameIfAutoManaged(TextBlock target, string text)
    {
        var autoManaged = target.GetValue(AutoManagedAutomationNameProperty) as string;
        if (autoManaged is null)
        {
            return;
        }

        var current = AutomationProperties.GetName(target);
        if (string.Equals(current, autoManaged, StringComparison.Ordinal))
        {
            target.ClearValue(AutomationProperties.NameProperty);
        }

        target.ClearValue(AutoManagedAutomationNameProperty);
    }

    private static TextBlockEmojiState GetOrCreateState(TextBlock target)
    {
        if (target.GetValue(StateProperty) is TextBlockEmojiState existing)
        {
            return existing;
        }

        var created = new TextBlockEmojiState(target);
        target.SetValue(StateProperty, created);
        return created;
    }

    private static void DetachState(TextBlock target)
    {
        if (target.GetValue(StateProperty) is TextBlockEmojiState state)
        {
            state.Detach();
            target.ClearValue(StateProperty);
        }
    }

    private sealed record HighlightSpec(
        string Needle,
        string BackgroundBrushKey,
        string ForegroundBrushKey);

    private readonly record struct RenderedSegment(
        string Text,
        ColorEmojiGlyph? Glyph,
        bool IsHighlighted);

    private sealed class TextBlockEmojiState
    {
        private readonly TextBlock _target;
        private Window? _ownerWindow;
        private string _text = string.Empty;
        private HighlightSpec? _highlight;
        private double _renderedFontSize;
        private double _renderedDpi;
        private List<(InlineUIContainer Container, FrameworkElement Visual)> _containers = [];
        private bool _attached;
        private bool _trimTracking;

        public TextBlockEmojiState(TextBlock target)
        {
            _target = target;
            _target.Loaded += OnLoaded;
            _target.Unloaded += OnUnloaded;
            _attached = true;
            if (_target.IsLoaded)
            {
                AttachOwnerWindowDpi();
            }
        }

        public void Update(
            string text,
            HighlightSpec? highlight,
            double fontSize,
            double dpi,
            List<(InlineUIContainer Container, FrameworkElement Visual)> containers)
        {
            _text = text;
            _highlight = highlight;
            _renderedFontSize = fontSize;
            _renderedDpi = dpi;
            _containers = containers;
            UpdateTrimTracking();
        }

        public void Detach()
        {
            DetachOwnerWindowDpi();
            if (_trimTracking)
            {
                _target.LayoutUpdated -= OnLayoutUpdated;
                _trimTracking = false;
            }

            if (_attached)
            {
                _target.Loaded -= OnLoaded;
                _target.Unloaded -= OnUnloaded;
                _attached = false;
            }

            _containers.Clear();
        }

        private void AttachOwnerWindowDpi()
        {
            var owner = Window.GetWindow(_target);
            if (ReferenceEquals(owner, _ownerWindow))
            {
                return;
            }

            DetachOwnerWindowDpi();
            _ownerWindow = owner;
            if (_ownerWindow is not null)
            {
                _ownerWindow.DpiChanged += OnDpiChanged;
            }
        }

        private void DetachOwnerWindowDpi()
        {
            if (_ownerWindow is not null)
            {
                _ownerWindow.DpiChanged -= OnDpiChanged;
                _ownerWindow = null;
            }
        }

        private void UpdateTrimTracking()
        {
            var shouldTrack = _target.TextTrimming != TextTrimming.None && _containers.Count > 0;
            if (shouldTrack == _trimTracking)
            {
                return;
            }

            if (shouldTrack)
            {
                _target.LayoutUpdated += OnLayoutUpdated;
            }
            else
            {
                _target.LayoutUpdated -= OnLayoutUpdated;
            }

            _trimTracking = shouldTrack;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            AttachOwnerWindowDpi();
            RefreshIfMetricsChanged();
            UpdateTrimmedVisibility();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            DetachOwnerWindowDpi();
            if (_trimTracking)
            {
                _target.LayoutUpdated -= OnLayoutUpdated;
                _trimTracking = false;
            }
        }

        private void OnDpiChanged(object sender, DpiChangedEventArgs e)
        {
            RefreshIfMetricsChanged();
        }

        private void OnLayoutUpdated(object? sender, EventArgs e)
        {
            UpdateTrimmedVisibility();
        }

        private void RefreshIfMetricsChanged()
        {
            var currentDpi = ResolveDpi(_target);
            var currentFontSize = _target.FontSize > 0 ? _target.FontSize : 16.0;
            if (Math.Abs(currentDpi - _renderedDpi) > 0.5 ||
                Math.Abs(currentFontSize - _renderedFontSize) > 0.05)
            {
                RenderInlines(_target, _text, _highlight);
            }
            else
            {
                UpdateTrimTracking();
            }
        }

        private void UpdateTrimmedVisibility()
        {
            if (!_trimTracking || !_target.IsLoaded || _target.ActualWidth <= 0)
            {
                return;
            }

            foreach (var (container, visual) in _containers)
            {
                if (!visual.IsDescendantOf(_target))
                {
                    continue;
                }

                var rEnd = container.ElementEnd.GetCharacterRect(LogicalDirection.Backward);
                var origin = visual.TranslatePoint(new Point(0, 0), _target);
                // When WPF TextTrimming collapses an InlineUIContainer, WPF still arranges the child
                // visual at the ellipsis position while ElementEnd's rect collapses onto origin.X.
                var visible = !rEnd.IsEmpty &&
                    (rEnd.Right - origin.X) > 1.0 &&
                    origin.X < _target.ActualWidth - 0.5;
                var targetOpacity = visible ? 1.0 : 0.0;
                if (visual.Opacity != targetOpacity)
                {
                    visual.Opacity = targetOpacity;
                }
            }
        }
    }
}

/// <summary>
/// Attached behavior for standard WPF <see cref="TextBox"/> controls that overlays crisp Windows
/// color emojis on top of monochrome emoji glyph slots while leaving IME composition, caret,
/// selection, undo/redo, copy/paste, scrolling, and accessibility 100% native.
/// Remains completely dormant (zero adorners, zero extra subscriptions) when a TextBox contains no color emojis.
/// </summary>
internal static class ColorEmojiTextBoxBehavior
{
    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(ColorEmojiTextBoxBehavior),
            new PropertyMetadata(false, OnIsEnabledChanged));

    private static readonly DependencyProperty ControllerProperty =
        DependencyProperty.RegisterAttached(
            "Controller",
            typeof(TextBoxEmojiController),
            typeof(ColorEmojiTextBoxBehavior),
            new PropertyMetadata(null));

    public static bool GetIsEnabled(DependencyObject obj) => (bool)obj.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject obj, bool value) => obj.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox textBox)
        {
            return;
        }

        if (textBox.GetValue(ControllerProperty) is TextBoxEmojiController existing)
        {
            existing.Dispose();
            textBox.ClearValue(ControllerProperty);
        }

        if (e.NewValue is true)
        {
            var controller = new TextBoxEmojiController(textBox);
            textBox.SetValue(ControllerProperty, controller);
        }
    }

    private sealed class TextBoxEmojiController : IDisposable
    {
        private readonly TextBox _textBox;
        private Window? _ownerWindow;
        private ScrollViewer? _scrollHost;
        private ScrollContentPresenter? _presenter;
        private UIElement? _adornedElement;
        private AdornerLayer? _adornerLayer;
        private TextBoxEmojiAdorner? _adorner;
        private bool _dynamicSubscribed;
        private bool _disposed;

        public TextBoxEmojiController(TextBox textBox)
        {
            _textBox = textBox;
            _textBox.Loaded += OnLoaded;
            _textBox.Unloaded += OnUnloaded;
            _textBox.TextChanged += OnTextChanged;
            if (_textBox.IsLoaded)
            {
                SyncAdornerState();
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            DetachAdorner();
            _textBox.Loaded -= OnLoaded;
            _textBox.Unloaded -= OnUnloaded;
            _textBox.TextChanged -= OnTextChanged;
        }

        private void OnLoaded(object sender, RoutedEventArgs e) => SyncAdornerState();

        private void OnUnloaded(object sender, RoutedEventArgs e) => DetachAdorner();

        private void OnTextChanged(object sender, TextChangedEventArgs e) => SyncAdornerState();

        private void OnVisualStateChanged(object? sender, EventArgs e) => RefreshAdorner();

        private void OnScrollChanged(object sender, ScrollChangedEventArgs e) => RefreshAdorner();

        private void OnDpiChanged(object sender, DpiChangedEventArgs e) => RefreshAdorner();

        private void OnTextCompositionUpdated(object sender, TextCompositionEventArgs e) => RefreshAdorner();

        private void OnPaletteChanged(object? sender, EventArgs e)
        {
            SyncAdornerState();
            if (!_disposed && _textBox.IsLoaded)
            {
                _textBox.Dispatcher.BeginInvoke(
                    System.Windows.Threading.DispatcherPriority.Render,
                    new Action(SyncAdornerState));
            }
        }

        private void RefreshAdorner()
        {
            if (_adorner is null)
            {
                return;
            }

            if (_adornerLayer is not null && _adornedElement is not null)
            {
                _adornerLayer.Update(_adornedElement);
            }

            _adorner.InvalidateVisual();
        }

        private bool IsAdornerAlive()
        {
            if (_adorner is null || _adornerLayer is null || _adornedElement is null || _scrollHost is null || _presenter is null)
            {
                return false;
            }

            if (VisualTreeHelper.GetParent(_adorner) is null || VisualTreeHelper.GetParent(_adornedElement) is null)
            {
                return false;
            }

            if (_textBox.Template?.FindName("PART_ContentHost", _textBox) is not ScrollViewer liveHost ||
                !ReferenceEquals(liveHost, _scrollHost))
            {
                return false;
            }

            var liveTarget = _presenter.Content as UIElement ?? (UIElement)_presenter;
            return ReferenceEquals(liveTarget, _adornedElement);
        }

        private void SyncAdornerState()
        {
            if (_disposed || !_textBox.IsLoaded)
            {
                return;
            }

            if (!HasRenderableColorEmoji(_textBox))
            {
                DetachAdorner();
                return;
            }

            if (!IsAdornerAlive())
            {
                DetachAdorner();
                AttachAdorner();
            }

            RefreshAdorner();
        }

        private static bool HasRenderableColorEmoji(TextBox textBox)
        {
            var text = textBox.Text;
            if (!ColorEmojiEngine.MayContainColorEmoji(text))
            {
                return false;
            }

            var dpi = VisualTreeHelper.GetDpi(textBox).PixelsPerInchX;
            var fontSize = textBox.FontSize > 0 ? textBox.FontSize : 16.0;
            var enumerator = StringInfo.GetTextElementEnumerator(text);
            while (enumerator.MoveNext())
            {
                if (ColorEmojiEngine.TryRender(enumerator.GetTextElement(), fontSize, dpi) is not null)
                {
                    return true;
                }
            }

            return false;
        }

        private void AttachAdorner()
        {
            if (_textBox.Template?.FindName("PART_ContentHost", _textBox) is not ScrollViewer host)
            {
                return;
            }

            var presenter = host.Template?.FindName("PART_ScrollContentPresenter", host) as ScrollContentPresenter;
            if (presenter is null)
            {
                host.ApplyTemplate();
                presenter = host.Template?.FindName("PART_ScrollContentPresenter", host) as ScrollContentPresenter;
                if (presenter is null)
                {
                    return;
                }
            }

            // Adorn the exact visual descendant hosted by the resolved AdornerLayer (TextBoxView inside
            // ScrollContentPresenter's internal AdornerLayer) so ancestor layout shifts (such as High Contrast
            // collapsing header bands) keep the adorner transform perfectly aligned.
            UIElement adornedTarget;
            AdornerLayer? layer;
            if (presenter.Content is UIElement view && AdornerLayer.GetAdornerLayer(view) is { } viewLayer)
            {
                adornedTarget = view;
                layer = viewLayer;
            }
            else if (AdornerLayer.GetAdornerLayer(presenter) is { } presenterLayer)
            {
                adornedTarget = presenter;
                layer = presenterLayer;
            }
            else
            {
                return;
            }

            _scrollHost = host;
            _presenter = presenter;
            _adornedElement = adornedTarget;
            _adornerLayer = layer;
            _adorner = new TextBoxEmojiAdorner(adornedTarget, _textBox, host, presenter);
            _adornerLayer.Add(_adorner);

            if (!_dynamicSubscribed)
            {
                _textBox.SelectionChanged += OnVisualStateChanged;
                _textBox.GotKeyboardFocus += OnVisualStateChanged;
                _textBox.LostKeyboardFocus += OnVisualStateChanged;
                _textBox.SizeChanged += OnVisualStateChanged;
                _ownerWindow = Window.GetWindow(_textBox);
                if (_ownerWindow is not null)
                {
                    _ownerWindow.DpiChanged += OnDpiChanged;
                }
                TextCompositionManager.AddTextInputUpdateHandler(_textBox, OnTextCompositionUpdated);
                _scrollHost.ScrollChanged += OnScrollChanged;
                ApplicationTheme.PaletteChanged += OnPaletteChanged;
                _dynamicSubscribed = true;
            }
        }

        private void DetachAdorner()
        {
            if (_dynamicSubscribed)
            {
                _textBox.SelectionChanged -= OnVisualStateChanged;
                _textBox.GotKeyboardFocus -= OnVisualStateChanged;
                _textBox.LostKeyboardFocus -= OnVisualStateChanged;
                _textBox.SizeChanged -= OnVisualStateChanged;
                if (_ownerWindow is not null)
                {
                    _ownerWindow.DpiChanged -= OnDpiChanged;
                    _ownerWindow = null;
                }
                TextCompositionManager.RemoveTextInputUpdateHandler(_textBox, OnTextCompositionUpdated);
                if (_scrollHost is not null)
                {
                    _scrollHost.ScrollChanged -= OnScrollChanged;
                }

                ApplicationTheme.PaletteChanged -= OnPaletteChanged;
                _dynamicSubscribed = false;
            }

            if (_adorner is not null && _adornerLayer is not null)
            {
                _adornerLayer.Remove(_adorner);
            }

            _adorner = null;
            _adornerLayer = null;
            _adornedElement = null;
            _presenter = null;
            _scrollHost = null;
        }
    }

    private sealed class TextBoxEmojiAdorner : Adorner
    {
        private readonly TextBox _textBox;
        private readonly ScrollViewer _scrollHost;
        private readonly ScrollContentPresenter _presenter;
        internal int RenderCount { get; private set; }
        internal string LastRenderNote { get; private set; } = "never";

        public TextBoxEmojiAdorner(
            UIElement adornedElement,
            TextBox textBox,
            ScrollViewer scrollHost,
            ScrollContentPresenter presenter)
            : base(adornedElement)
        {
            _textBox = textBox;
            _scrollHost = scrollHost;
            _presenter = presenter;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            RenderCount++;
            var text = _textBox.Text;
            if (!ColorEmojiEngine.MayContainColorEmoji(text))
            {
                LastRenderNote = "no-candidate";
                return;
            }

            var viewportW = _scrollHost.ViewportWidth > 0 ? _scrollHost.ViewportWidth : _presenter.RenderSize.Width;
            var viewportH = _scrollHost.ViewportHeight > 0 ? _scrollHost.ViewportHeight : _presenter.RenderSize.Height;
            if (viewportW <= 0 || viewportH <= 0)
            {
                LastRenderNote = $"zero-viewport({viewportW:F1}x{viewportH:F1})";
                return;
            }

            var transform = _textBox.TransformToDescendant(AdornedElement);
            if (transform is null)
            {
                LastRenderNote = "null-transform";
                return;
            }

            Rect clipRect;
            if (ReferenceEquals(AdornedElement, _presenter))
            {
                clipRect = new Rect(0, 0, viewportW, viewportH);
            }
            else if (_presenter.TransformToDescendant(AdornedElement) is { } presenterToView)
            {
                var p0 = presenterToView.Transform(new Point(0, 0));
                var p1 = presenterToView.Transform(new Point(viewportW, viewportH));
                clipRect = new Rect(p0, p1);
            }
            else
            {
                clipRect = new Rect(0, 0, viewportW, viewportH);
            }
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerInchX;
            var fontSize = _textBox.FontSize > 0 ? _textBox.FontSize : 16.0;
            var background = _textBox.Background ?? Brushes.White;
            var selectionStart = _textBox.SelectionStart;
            var selectionLength = _textBox.SelectionLength;
            var selectionEnd = selectionStart + selectionLength;
            var caretIndex = _textBox.CaretIndex;
            var focusedWithoutSelection = selectionLength == 0 && _textBox.IsKeyboardFocused;
            var drawnCount = 0;

            drawingContext.PushClip(new RectangleGeometry(clipRect));
            try
            {
                var enumerator = StringInfo.GetTextElementEnumerator(text);
                while (enumerator.MoveNext())
                {
                    var elem = enumerator.GetTextElement();
                    var glyph = ColorEmojiEngine.TryRender(elem, fontSize, dpi);
                    if (glyph is null)
                    {
                        continue;
                    }

                    var startIdx = enumerator.ElementIndex;
                    var endIdx = startIdx + elem.Length - 1;
                    var r0 = _textBox.GetRectFromCharacterIndex(startIdx, trailingEdge: false);
                    var r1 = _textBox.GetRectFromCharacterIndex(endIdx, trailingEdge: true);
                    if (r0.IsEmpty || r1.IsEmpty)
                    {
                        continue;
                    }

                    if (Math.Abs(r0.Top - r1.Top) > Math.Max(4.0, r0.Height * 0.5))
                    {
                        continue;
                    }

                    var slotWidth = r1.Right - r0.Left;
                    if (slotWidth <= 0.5 || r0.Height <= 0.5)
                    {
                        continue;
                    }

                    var topLeft = transform.Transform(new Point(r0.Left, r0.Top));
                    var slot = new Rect(topLeft.X, topLeft.Y, slotWidth, r0.Height);
                    if (!slot.IntersectsWith(clipRect))
                    {
                        continue;
                    }

                    // Leave 1 DIP at whichever edge the focused blinking caret currently occupies
                    // so the native WPF caret stays crisp and never occluded.
                    var caretGuard = slotWidth >= 14.0 ? 1.0 : 0.5;
                    var leftInset = focusedWithoutSelection && caretIndex == startIdx ? caretGuard : 0.0;
                    var rightInset = focusedWithoutSelection && caretIndex == startIdx + elem.Length ? caretGuard : 0.0;
                    var maskWidth = Math.Max(0.0, slot.Width - leftInset - rightInset);
                    if (maskWidth > 0)
                    {
                        drawingContext.DrawRectangle(
                            background,
                            null,
                            new Rect(slot.Left + leftInset, slot.Top, maskWidth, slot.Height));
                    }

                    var fitScale = Math.Min(1.0, slot.Width / glyph.WidthDip);
                    var drawW = glyph.WidthDip * fitScale;
                    var drawH = glyph.HeightDip * fitScale;
                    var drawX = slot.Left + (slot.Width - drawW) * 0.5;
                    var drawY = slot.Top + (slot.Height - drawH) * 0.5;
                    drawingContext.DrawImage(glyph.Bitmap, new Rect(drawX, drawY, drawW, drawH));
                    drawnCount++;

                    if (selectionLength > 0 &&
                        startIdx >= selectionStart &&
                        startIdx + elem.Length <= selectionEnd &&
                        _textBox.SelectionBrush is not null)
                    {
                        drawingContext.PushOpacity(_textBox.SelectionOpacity);
                        drawingContext.DrawRectangle(_textBox.SelectionBrush, null, slot);
                        drawingContext.Pop();
                    }
                }
            }
            finally
            {
                drawingContext.Pop();
            }

            LastRenderNote = $"drawn={drawnCount},clip={clipRect.Width:F1}x{clipRect.Height:F1},dpi={dpi:F0},bg={background}";
        }
    }
}
