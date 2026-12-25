using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using MinminCountdown.Core;

namespace MinminCountdown;

// Shared production renderer. WindowVerification uses this same algorithm when
// comparing an in-place countdown update with a freshly constructed block layout.
internal static class MainCountdownBlockRenderer
{
    private const double CountdownRemainingColumnWidth = 228;
    private const double CountdownRemainingUnitFontSize = 13;
    private const double CountdownRemainingBaseFontSize = 20;

    internal static void Render(MainWindow window, MainCountdownBlocksHost host, RemainingProjection remaining)
    {
        host.Surface.Children.Clear();
        var parts = remaining.BlockParts;
        host.ShapeKey = remaining.ShapeKey;
        var dpiScale = VisualTreeHelper.GetDpi(window).PixelsPerDip;
        host.DpiScale = dpiScale;
        if (parts.Count == 0)
        {
            var fallback = new TextBlock
            {
                Text = remaining.BlockFallbackText ?? remaining.Text,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = CountdownRemainingBaseFontSize,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Right,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.None
            };
            fallback.SetResourceReference(TextBlock.FontFamilyProperty, "NumeralFontFamily");
            fallback.SetResourceReference(
                TextBlock.ForegroundProperty,
                host.IsPrimary ? "PrimaryCountdownNumberBrush" : "BodyBrush");
            Typography.SetNumeralAlignment(fallback, FontNumeralAlignment.Tabular);
            host.Surface.Children.Add(fallback);
            host.Values = [];
            host.LastRenderedText = remaining.Text;
            return;
        }

        // Stable numeral boxes with clear backgrounds. Only the nearest goal accents seconds.
        const double valueFontPrimary = 30;
        const double valueFontSecondary = 20;
        const double blockWidthPrimary = 38;
        const double blockWidthSecondary = 34;
        const double blockHeightPrimary = 57;
        const double blockHeightSecondary = 36;
        const double minimumValueFontSize = 13;
        const double blockWidthReserve = 2;
        const double unitGap = 2;
        var valueFontSize = host.IsPrimary ? valueFontPrimary : valueFontSecondary;
        var blockPadding = 3;
        var pairGap = 10;

        var valueBlocks = parts
            .Select(part => new TextBlock
            {
                Text = part.Value,
                MinWidth = host.IsPrimary ? 28 : 25,
                Padding = new Thickness(blockPadding, 0, blockPadding, 0),
                FontSize = valueFontSize,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.None
            })
            .ToArray();
        foreach (var valueBlock in valueBlocks)
        {
            valueBlock.SetResourceReference(TextBlock.FontFamilyProperty, "NumeralFontFamily");
            Typography.SetNumeralAlignment(valueBlock, FontNumeralAlignment.Tabular);
        }

        var unitFace = new Typeface(
            (FontFamily)window.FindResource("UiFontFamily"),
            new FontStyle(),
            FontWeights.Regular,
            FontStretches.Normal);
        double ValueBlockWidth(int index, double font, double padding)
        {
            valueBlocks[index].FontSize = font;
            valueBlocks[index].Padding = new Thickness(padding, 0, padding, 0);
            valueBlocks[index].Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return valueBlocks[index].DesiredSize.Width;
        }

        double RequiredWidth(double font, double padding, double gap)
        {
            var total = 0d;
            for (var index = 0; index < parts.Count; index++)
            {
                var valueWidth = ValueBlockWidth(index, font, padding);
                var unitWidth = MeasureText(parts[index].BlockUnit, unitFace, CountdownRemainingUnitFontSize, dpiScale);
                var blockWidth = Math.Max(
                    host.IsPrimary ? blockWidthPrimary : blockWidthSecondary,
                    Math.Ceiling(valueWidth) + blockWidthReserve);
                total += blockWidth + unitWidth + unitGap;
                if (index < parts.Count - 1)
                {
                    total += gap;
                }
            }
            return total;
        }

        var availableWidth = CountdownRemainingColumnWidth;
        if (RequiredWidth(valueFontSize, blockPadding, pairGap) > availableWidth)
        {
            blockPadding = 2;
        }
        if (RequiredWidth(valueFontSize, blockPadding, pairGap) > availableWidth)
        {
            pairGap = 4;
        }
        if (host.IsPrimary && RequiredWidth(minimumValueFontSize, blockPadding, pairGap) > availableWidth)
        {
            blockPadding = 0;
            pairGap = 0;
        }

        var required = RequiredWidth(valueFontSize, blockPadding, pairGap);
        while (required > availableWidth && valueFontSize > minimumValueFontSize)
        {
            var fittedFontSize = valueFontSize * (availableWidth / required);
            var nextFontSize = Math.Max(minimumValueFontSize, Math.Floor(fittedFontSize * 4) / 4);
            if (nextFontSize >= valueFontSize)
            {
                nextFontSize = Math.Max(minimumValueFontSize, valueFontSize - 0.25);
            }
            valueFontSize = nextFontSize;
            required = RequiredWidth(valueFontSize, blockPadding, pairGap);
        }

        var blockHeight = host.IsPrimary ? blockHeightPrimary : blockHeightSecondary;
        var blockBaseWidth = host.IsPrimary ? blockWidthPrimary : blockWidthSecondary;
        var blockRadius = Math.Max(4, blockBaseWidth / 4);
        var values = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        for (var index = 0; index < parts.Count; index++)
        {
            var value = valueBlocks[index];
            value.FontSize = valueFontSize;
            value.Padding = new Thickness(blockPadding, 0, blockPadding, 0);
            value.SetResourceReference(
                TextBlock.ForegroundProperty,
                host.IsPrimary && parts[index].Unit == RemainingPartUnit.Second ? "EnamelRoseBrush" : "InkBrush");
            value.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var block = new Border
            {
                MinWidth = Math.Max(
                    blockBaseWidth,
                    Math.Ceiling(value.DesiredSize.Width) + blockWidthReserve),
                Height = blockHeight,
                CornerRadius = new CornerRadius(blockRadius)
            };
            block.Background = Brushes.Transparent;
            block.Child = value;
            var unit = new TextBlock
            {
                Text = parts[index].BlockUnit,
                Margin = new Thickness(unitGap, 0, 0, 0),
                FontSize = CountdownRemainingUnitFontSize,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.None
            };
            unit.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            var pairPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = index == 0 ? new Thickness(0) : new Thickness(pairGap, 0, 0, 0)
            };
            pairPanel.Children.Add(block);
            pairPanel.Children.Add(unit);
            values.Children.Add(pairPanel);
        }

        host.Surface.Children.Add(values);
        host.Values = valueBlocks;
        host.LastRenderedText = remaining.Text;
    }

    /// <summary>
    ///     测量单位字等无排版变体的文本宽度（数值宽度以真实 TextBlock 测量为准），使用窗口真实 DPI 缩放比。
    /// </summary>
    internal static double MeasureText(string text, Typeface typeface, double fontSize, double pixelsPerDip)
    {
        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            typeface,
            fontSize,
            Brushes.Black,
            pixelsPerDip);
        return formatted.WidthIncludingTrailingWhitespace + Math.Max(0, formatted.OverhangTrailing);
    }
}
