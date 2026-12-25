using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #359：真实悬浮窗中的次倒计时与便签矢量衬底、正文/滚动条几何和系统高对比往返。
// 集成 owner 注册为 FloatingVectorCardSurfacesGeometryAndContrast 后运行；本文件不修改共享 Program。
internal static class FloatingVectorCardSurfaceScenario
{
    internal const string FactName = "FloatingVectorCardSurfacesGeometryAndContrast";
    internal const string FactMeaning =
        "悬浮窗倒计时次项与便签卡使用 #EBFFFDFB 半透明暖白、12 DIP 圆角和 1 DIP #F2DCD0 柔边；" +
        "次项右界≤396并保留54 DIP角色安全区，319 DIP便签卡与4 DIP滚动条保持净间距且正文不越界；" +
        "Ink/Body/Muted在合成底对比度达标且白字负控制可辨，系统高对比Window/WindowText直角硬边换色与关闭恢复（#359）";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Single(FactName, FactMeaning, () => Run(FactMeaning), weightMs: 2000)
    ];

    private static readonly Color DaySurface = ParseColor("#EBFFFEFD");
    private static readonly Color DayBorder = ParseColor("#D2CCE2");
    private static readonly Color ShellCanvas = ParseColor("#EEEAF9");
    private static readonly ApplicationTheme.SystemContrastPalette ContrastPalette = new(
        Color.FromRgb(8, 12, 20), Colors.White, Color.FromRgb(20, 28, 40), Colors.White,
        Colors.Yellow, Colors.Black, Colors.Silver);
    private static readonly ApplicationTheme.SystemContrastPalette AlternateContrastPalette = new(
        Colors.White, Colors.Black, Colors.White, Colors.Black,
        Color.FromRgb(0, 80, 160), Colors.White, Colors.DimGray);

    internal static (bool Passed, string Explanation) Run(string meaning)
    {
        var failures = new List<string>();
        try
        {
            DualWindowValidationFixture.Run<bool>("floating-vector-card-surfaces", fixture =>
            {
                for (var index = 1; index <= 12; index++)
                {
                    SaveCountdown(
                        fixture.Workspace,
                        index == 2 ? "矢量次项倒计时" : $"矢量几何倒计时 {index:00}",
                        index,
                        Application.Current.Dispatcher);
                }
                for (var index = 1; index <= 8; index++)
                {
                    SaveNote(
                        fixture.Workspace,
                        $"矢量便签卡 {index:00}：保留既有正文换行、36 DIP 操作槽与真实外层滚动条间距。",
                        Application.Current.Dispatcher);
                }

                fixture.ShowWindows();
                var floating = fixture.Floating;
                Settle(floating);
                VerifyDayResources(failures);
                VerifyCompositeContrast(failures);

                var rows = Required<StackPanel>(floating, "FloatingRows");
                var secondarySurfaces = FindCountdownVectorSurfaces(rows);
                Check(failures, $"十二条倒计时产生十一张次项矢量表面（actual={secondarySurfaces.Length}）",
                    secondarySurfaces.Length == 11);
                var list = floating.ScrollContextStateForValidation();
                var rail = list.ScrollBarBounds.Right - list.RailWidth;
                Check(failures, "紧凑页保留海岸与玩偶、隐藏列车且滚动条可达",
                    list.RailWidth == 10 && !list.ScrollBarBounds.IsEmpty && list.ScrollBarBounds.Right <= 485.5 &&
                    floating.FloatingDayRasterScene.IsVisible && floating.FloatingPlushScene.IsVisible &&
                    Panel.GetZIndex(floating.FloatingPlushScene) < Panel.GetZIndex(floating.TaskCard) &&
                    floating.DuskBay.IsVisible && floating.DuskCloud.IsVisible && floating.DuskFlowers.IsVisible &&
                    floating.DuskStation.IsVisible && floating.DuskPetals.IsVisible &&
                    !floating.DuskTram.IsVisible && floating.DayRasterDecorationsAreNonInteractive);
                foreach (var secondary in secondarySurfaces)
                {
                    VerifyDaySurface(secondary, "倒计时次项", failures);
                    var bounds = Bounds(secondary, floating);
                    Check(failures, $"次项右界 {bounds.Right:F2} 不进入宽度 {list.RailWidth} 的滚动条与角色安全区",
                        bounds.Right <= rail - 8 && bounds.Right <= 405 && bounds.Left >= list.PresenterBounds.Left && !secondary.Focusable &&
                        VisualDescendants<TextBlock>((Grid)secondary.Parent).All(t => Bounds(t, floating).Right <= bounds.Right));
                }

                floating.ShowWorkspace(WorkspaceKind.Notes);
                Settle(floating);
                var cards = FindNoteVectorCards(rows);
                Check(failures, $"八张便签均使用统一矢量衬底（actual={cards.Length}）", cards.Length == 8);
                foreach (var card in cards)
                {
                    VerifyNotePaper(card, failures);
                }

                var scroller = Required<ScrollViewer>(floating, "FloatingBodyScroller");
                scroller.ApplyTemplate();
                var scrollBar = scroller.Template.FindName("PART_VerticalScrollBar", scroller) as ScrollBar;
                scrollBar?.ApplyTemplate();
                var thumb = scrollBar?.Track?.Thumb;
                thumb?.ApplyTemplate();
                var thumbVisual = thumb?.Template.FindName("FloatingScrollBarThumbVisual", thumb) as Border;
                Check(failures, "便签夹具产生真实滚动且4 DIP thumb可见",
                    scroller.ScrollableHeight > 0.5 && thumbVisual is not null);
                if (thumbVisual is not null && cards.Length != 0)
                {
                    var thumbBounds = Bounds(thumbVisual, floating);
                    var farthestCardRight = cards.Max(card => Bounds(card, floating).Right);
                    var gap = thumbBounds.Left - farthestCardRight;
                    Check(failures, $"thumb实测宽{thumbBounds.Width:F2}=4 DIP、右界{thumbBounds.Right:F2}≤408、卡片净间距{gap:F2}>0",
                        Math.Abs(thumbBounds.Width - 4) <= 0.5 &&
                        thumbBounds.Right <= 408.5 && gap > 0.5);
                }

                foreach (var card in cards)
                {
                    var cardBounds = Bounds(card, floating);
                    Check(failures, $"便签卡宽272且右界{cardBounds.Right:F2}≤396",
                        Math.Abs(cardBounds.Width - 272) <= 0.5 && cardBounds.Right <= 396.5);
                    Check(failures, "便签正文及提醒文本不越出x=396正文右界",
                        VisualDescendants<TextBlock>(card).All(text => Bounds(text, floating).Right <= 396.5));
                }

                using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
                {
                    contrast.ChangeColors(ContrastPalette);
                    Settle(floating);
                    VerifyContrastCards(cards, ContrastPalette, "高对比黑", failures);

                    floating.ShowWorkspace(WorkspaceKind.Countdowns);
                    Settle(floating);
                    var contrastSecondary = FindCountdownVectorSurfaces(rows);
                    Check(failures, "高对比下仍能解析十一张次项矢量表面", contrastSecondary.Length == 11);
                    VerifyContrastCards(contrastSecondary, ContrastPalette, "高对比黑次项", failures);
                    contrast.ChangeColors(AlternateContrastPalette);
                    Settle(floating);
                    VerifyContrastCards(contrastSecondary, AlternateContrastPalette, "高对比白次项", failures);

                    floating.ShowWorkspace(WorkspaceKind.Notes);
                    Settle(floating);
                    cards = FindNoteVectorCards(rows);
                    Check(failures, "高对比白下仍能解析八张便签矢量卡", cards.Length == 8);
                    VerifyContrastCards(cards, AlternateContrastPalette, "高对比白", failures);
                }

                Settle(floating);
                foreach (var card in cards)
                {
                    VerifyNotePaper(card, failures);
                }
                return true;
            });
        }
        catch (Exception exception)
        {
            failures.Add($"矢量卡窗口场景异常：{exception.Message}");
        }

        return failures.Count == 0
            ? (true, meaning)
            : (false, $"{meaning}；失败项：{string.Join("；", failures)}");
    }

    private static void VerifyDayResources(ICollection<string> failures)
    {
        if (Application.Current.TryFindResource("FloatingVectorCardBrush") is not SolidColorBrush surface ||
            !surface.IsFrozen || surface.Color != DaySurface)
        {
            failures.Add("FloatingVectorCardBrush不是冻结的#EBFFFDFB");
        }
        if (Application.Current.TryFindResource("WhisperBorderBrush") is not SolidColorBrush border ||
            !border.IsFrozen || border.Color != DayBorder)
        {
            failures.Add("WhisperBorderBrush不是冻结的#F2DCD0");
        }
    }

    private static void VerifyCompositeContrast(ICollection<string> failures)
    {
        var composite = AlphaComposite(DaySurface, ShellCanvas);
        foreach (var (key, minimum) in new[] { ("InkBrush", 7.0), ("BodyBrush", 4.5), ("MutedBrush", 4.5) })
        {
            var foreground = ((SolidColorBrush)Application.Current.FindResource(key)).Color;
            var ratio = ContrastRatio(foreground, composite);
            Check(failures, $"{key}在#EBFFFDFB/#FDF3EB合成底上的对比度{ratio:F3}≥{minimum:F1}", ratio >= minimum);
        }

        // 已知不通过的纯白文字是测量负控制，防止对比度函数失效而常绿。
        if (ContrastRatio(Colors.White, composite) >= 4.5)
        {
            failures.Add("矢量卡对比度负控制未识别白字不足4.5:1");
        }
    }

    private static void VerifyDaySurface(Border surface, string label, ICollection<string> failures)
    {
        Check(failures, $"{label}使用#EBFFFDFB、12 DIP、1 DIP #F2DCD0且不额外乘透明度",
            BrushColorEquals(surface.Background, DaySurface) &&
            BrushColorEquals(surface.BorderBrush, DayBorder) &&
            surface.CornerRadius == new CornerRadius(12) &&
            surface.BorderThickness == new Thickness(1) &&
            surface.Opacity == 1.0);
    }

    private static void VerifyNotePaper(Border card, ICollection<string> failures)
    {
        var paper = ParseColor("#FFFEFD");
        Check(failures, "便签卡使用珍珠白、12 DIP 圆角、1 DIP 海岸线色且无透明度叠加",
            card.Background is SolidColorBrush { IsFrozen: true } && BrushColorEquals(card.Background, paper) &&
            BrushColorEquals(card.BorderBrush, ParseColor("#E0CED7")) && card.CornerRadius == new CornerRadius(12) &&
            card.BorderThickness == new Thickness(1) && card.Opacity == 1.0);
        foreach (var key in new[] { "DuskInkBrush", "PlatformIndigoBrush", "DuskDangerBrush" })
        {
            var ink = ((SolidColorBrush)Application.Current.FindResource(key)).Color;
            Check(failures, $"{key} 在便签纸面上达到文字对比度", ContrastRatio(ink, paper) >= (key == "DuskInkBrush" ? 7 : 4.5));
        }
    }

    private static void VerifyContrastCards(
        IEnumerable<Border> cards,
        ApplicationTheme.SystemContrastPalette palette,
        string label,
        ICollection<string> failures)
    {
        foreach (var card in cards)
        {
            Check(failures, $"{label}便签卡映射不透明Window/WindowText与直角硬边",
                BrushColorEquals(card.Background, palette.Window) &&
                BrushColorEquals(card.BorderBrush, palette.WindowText) &&
                card.Background is SolidColorBrush { Color.A: 255 } &&
                card.BorderBrush is SolidColorBrush { Color.A: 255 } &&
                card.CornerRadius == new CornerRadius(0));
        }
    }

    private static Border[] FindCountdownVectorSurfaces(StackPanel rows) =>
        rows.Children.OfType<Border>()
            .Select(outer => outer.Child)
            .OfType<Grid>()
            .SelectMany(root => root.Children.OfType<Border>())
            .Where(border =>
                !border.IsHitTestVisible &&
                border.BorderThickness == new Thickness(1) &&
                Grid.GetColumnSpan(border) == 2)
            .ToArray();

    private static Border[] FindNoteVectorCards(StackPanel rows) =>
        rows.Children.OfType<Border>()
            .Where(card => Math.Abs(card.Width - 272) <= 0.5)
            .ToArray();

    private static Color AlphaComposite(Color foreground, Color background)
    {
        var alpha = foreground.A / 255.0;
        return Color.FromRgb(
            (byte)Math.Round(foreground.R * alpha + background.R * (1 - alpha)),
            (byte)Math.Round(foreground.G * alpha + background.G * (1 - alpha)),
            (byte)Math.Round(foreground.B * alpha + background.B * (1 - alpha)));
    }

    private static double ContrastRatio(Color first, Color second)
    {
        var left = RelativeLuminance(first);
        var right = RelativeLuminance(second);
        return (Math.Max(left, right) + 0.05) / (Math.Min(left, right) + 0.05);
    }

    private static double RelativeLuminance(Color color)
    {
        static double Linear(byte value)
        {
            var channel = value / 255.0;
            return channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }

    private static bool BrushColorEquals(Brush? actual, Color expected) =>
        actual is SolidColorBrush solid && solid.Color == expected;

    private static T Required<T>(FrameworkElement host, string name) where T : FrameworkElement =>
        host.FindName(name) as T ?? throw new InvalidOperationException($"找不到控件{name}");

    private static void Settle(Window window)
    {
        for (var pass = 0; pass < 3; pass++)
        {
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
        }
    }

    private static void Check(ICollection<string> failures, string label, bool condition)
    {
        if (!condition)
        {
            failures.Add(label);
        }
    }

    private static Color ParseColor(string hex) => (Color)ColorConverter.ConvertFromString(hex);
}
