using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using MinminCountdown.Core;

namespace MinminCountdown;

public sealed partial class FloatingWindow
{
    private const double PrimaryRemainingWidth = 194;
    private const double SecondaryRemainingWidth = 194;
    internal const string RemainingBlocksTag = "FloatingRemainingBlocks";
    private const double KeyTextMinimumFontSize = 12;
    private InteractiveStatusTextBlock? _workdayCompletionIncome;

    private FrameworkElement BuildCoastCountdownRow(FloatingCountdownRow row)
    {
        var card = BuildCoastTarget(row);
        _countdownRowRoots[row.Key] = (FrameworkElement)card.Child;
        return card;
    }

    // #240：行根的可访问名称带当前剩余时间。建行与逐拍更新（就地、分格重建）共用这一处格式。
    private static string CountdownRowAccessibleName(FloatingCountdownRow row) =>
        row.IsPrimary ? $"主要倒计时 {row.Name}，{row.Remaining}" : $"倒计时 {row.Name}，{row.Remaining}";

    private static string CountdownRowDeadline(FloatingCountdownRow row) =>
        row.Kind == FloatingCountdownRowKind.WorkdayEnd
            ? ChinaStandardTime.ToBeijingTime(row.TargetUtc).ToString("HH:mm", CultureInfo.InvariantCulture)
            : DateDisplay.Deadline(row.TargetUtc);

    private FrameworkElement BuildWorkdayCompletionRow(TimeSpan workEnd)
    {
        var content = new Grid
        {
            Name = "FloatingWorkdayCompletionContent",
            VerticalAlignment = VerticalAlignment.Top
        };
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(49) });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var time = new TextBlock
        {
            Name = "FloatingWorkdayCompletionTime",
            Text = $"{CountdownFormatting.FormatWorkTime(workEnd)} · 小屋站到了",
            FontSize = (double)FindResource("TypeBodyFontSize"),
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        Typography.SetNumeralAlignment(time, FontNumeralAlignment.Tabular);
        time.SetResourceReference(TextBlock.ForegroundProperty, "FloatingClockInkBrush");
        content.Children.Add(time);
        var title = new TextBlock
        {
            Name = "FloatingWorkdayCompletionTitle",
            Text = "下班啦",
            FontSize = (double)FindResource("FloatingArrivalTitleFontSize"),
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            LineHeight = 48,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "FloatingClockInkBrush");
        Grid.SetRow(title, 1);
        content.Children.Add(title);

        var income = new InteractiveStatusTextBlock
        {
            FontSize = (double)FindResource("WorkdayCompletionBadgeFontSize"),
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            // CODING_STANDARDS 特例：InteractiveStatusTextBlock 继承自 TextBlock 而非 Control，没有 ControlTemplate，
            // 焦点环由下方同级 focusRing Border 绑定 FocusVisualState 绘制（与 FloatingWindow.xaml 同步），故在代码里清掉默认虚线框。
            FocusVisualStyle = null,
            TextWrapping = TextWrapping.NoWrap
        };
        Typography.SetNumeralAlignment(income, FontNumeralAlignment.Tabular);
        income.Invoked += OnEarningsToggleInvoked;
        income.MouseEnter += OnEarningsMouseEnter;
        income.MouseLeave += OnEarningsMouseLeave;
        _workdayCompletionIncome = income;

        var focusRing = new Border
        {
            Margin = new Thickness(-2),
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(8),
            IsHitTestVisible = false
        };
        var ringStyle = new Style(typeof(Border));
        ringStyle.Setters.Add(new Setter(Border.BorderBrushProperty, Brushes.Transparent));
        var focusTrigger = new MultiDataTrigger();
        focusTrigger.Conditions.Add(new System.Windows.Condition(
            new System.Windows.Data.Binding(nameof(UIElement.IsKeyboardFocused)) { Source = income },
            true));
        focusTrigger.Conditions.Add(new System.Windows.Condition(
            new System.Windows.Data.Binding
            {
                Source = income,
                Path = new PropertyPath(FocusVisualState.IsKeyboardFocusVisibleProperty)
            },
            true));
        focusTrigger.Setters.Add(new Setter(
            Border.BorderBrushProperty,
            new DynamicResourceExtension("EnamelBaseBrush")));
        ringStyle.Triggers.Add(focusTrigger);
        focusRing.Style = ringStyle;

        var incomeHost = new Grid { HorizontalAlignment = HorizontalAlignment.Center, MinWidth = 192 };
        incomeHost.Children.Add(income);
        incomeHost.Children.Add(focusRing);
        Grid.SetRow(incomeHost, 2);
        content.Children.Add(incomeHost);
        _clock = new Grid { Height = ClockHeight };
        UiAccessibility.Name(_clock, "下班啦");
        _clock.Children.Add(content);
        return new Border { Child = _clock, Background = Brushes.Transparent };
    }

    private RenderedRemainingBlocks BuildRemainingBlocks(
        RemainingProjection remaining,
        bool isPrimary)
    {
        FloatingRemainingBlocksBuildCountForValidation++;
        const string valueBrushKey = "FloatingClockInkBrush";
        var parts = remaining.BlockParts;
        var shapeKey = remaining.ShapeKey;
        var dpiScale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (parts.Count == 0)
        {
            var fallback = CountdownRemainingText(
                remaining.BlockFallbackText ?? remaining.Text,
                isPrimary
                    ? (double)FindResource("SecondaryWindowTitleFontSize")
                    : (double)FindResource("SecondaryWindowSectionFontSize"),
                FontWeights.SemiBold);
            FitSingleLineText(fallback, isPrimary ? PrimaryRemainingWidth : SecondaryRemainingWidth);
            fallback.Width = isPrimary ? PrimaryRemainingWidth : SecondaryRemainingWidth;
            // #148：到期剩余文字不得用强调轨色当字；暮蓝海岸回落统一使用暮蓝墨。
            fallback.SetResourceReference(TextBlock.ForegroundProperty, valueBrushKey);
            return new RenderedRemainingBlocks(fallback, [], shapeKey, dpiScale, remaining.Text);
        }

        // #198: keep the floating window on the same enlarged countdown
        // hierarchy while retaining its compact 520 x 390 geometry.
        var valueFontPrimary = (double)FindResource("SecondaryWindowTitleFontSize");
        var valueFontSecondary = (double)FindResource("SecondaryWindowSectionFontSize");
        const double blockWidthPrimary = 28;
        const double blockWidthSecondary = 20;
        const double blockHeightPrimary = 42;
        const double blockHeightSecondary = 30;
        const double rightInset = 2;
        const double availableWidth = PrimaryRemainingWidth - rightInset;
        const double blockWidthReserve = 3;

        var valueBlocks = parts
            .Select(part => new TextBlock
            {
                Text = part.Value,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = isPrimary ? valueFontPrimary : valueFontSecondary,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.None,
                TextWrapping = TextWrapping.NoWrap
            })
            .ToArray();
        foreach (var valueBlock in valueBlocks)
        {
            valueBlock.SetResourceReference(TextBlock.ForegroundProperty, valueBrushKey);
            valueBlock.SetResourceReference(TextBlock.FontFamilyProperty, "NumeralFontFamily");
            Typography.SetNumeralAlignment(valueBlock, FontNumeralAlignment.Tabular);
        }

        var unitFace = new Typeface(
            (FontFamily)FindResource("UiFontFamily"),
            new FontStyle(),
            FontWeights.Regular,
            FontStretches.Normal);
        double ValueBlockWidth(int index, double font)
        {
            valueBlocks[index].FontSize = font;
            valueBlocks[index].Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return valueBlocks[index].DesiredSize.Width;
        }

        double RequiredWidth(double font, double padding, double gap)
        {
            var unitFontSize = Math.Max(
                KeyTextMinimumFontSize,
                (double)FindResource("TypeCaptionFontSize"));
            var total = 0d;
            for (var index = 0; index < parts.Count; index++)
            {
                var valueWidth = ValueBlockWidth(index, font);
                var unitWidth = MainCountdownBlockRenderer.MeasureText(
                    parts[index].BlockUnit,
                    unitFace,
                    unitFontSize,
                    dpiScale);
                var blockWidth = Math.Max(
                    isPrimary ? blockWidthPrimary : blockWidthSecondary,
                    Math.Ceiling(valueWidth) + padding * 2 + blockWidthReserve);
                total += blockWidth + unitWidth + 2;
                if (index < parts.Count - 1)
                {
                    total += gap;
                }
            }

            return total;
        }

        double valueFontSize = isPrimary ? valueFontPrimary : valueFontSecondary;
        double blockPadding = 4;
        double pairGap = 7;

        if (RequiredWidth(valueFontSize, blockPadding, pairGap) > availableWidth)
        {
            blockPadding = 2;
        }

        if (RequiredWidth(valueFontSize, blockPadding, pairGap) > availableWidth)
        {
            // Preserve the primary 26 DIP hierarchy in the fixed 194 DIP slot
            // before applying the long-number font fit.
            pairGap = isPrimary ? 2 : 3;
        }

        if (isPrimary && RequiredWidth(KeyTextMinimumFontSize, blockPadding, pairGap) > availableWidth)
        {
            // Very long day counts must still fit at the readable font floor.
            // Use the remaining inner spacing before reducing the numerals;
            // block sizes, unit font and the fixed column stay unchanged.
            blockPadding = 0;
            pairGap = 0;
        }

        var required = RequiredWidth(valueFontSize, blockPadding, pairGap);
        while (required > availableWidth && valueFontSize > KeyTextMinimumFontSize)
        {
            var fittedFontSize = valueFontSize * (availableWidth / required);
            var nextFontSize = Math.Max(KeyTextMinimumFontSize, Math.Floor(fittedFontSize * 4) / 4);
            if (nextFontSize >= valueFontSize)
            {
                nextFontSize = Math.Max(KeyTextMinimumFontSize, valueFontSize - 0.25);
            }

            valueFontSize = nextFontSize;
            required = RequiredWidth(valueFontSize, blockPadding, pairGap);
        }

        // The loop intentionally stops at the 12 DIP contract floor. If the
        // fixed viewport still cannot fit, expose that failure to the
        // validation seam instead of silently claiming a compliant layout.
        var keyFontFloorSatisfied =
            required <= availableWidth && valueFontSize >= KeyTextMinimumFontSize;

        var blockHeight = isPrimary ? blockHeightPrimary : blockHeightSecondary;
        var blockRadius = Math.Max(4, (isPrimary ? blockWidthPrimary : blockWidthSecondary) / 4);
        var unitFontSize = (double)FindResource("TypeCaptionFontSize");

        var pairsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            // Apply the width calculation's reserved inset to layout as well;
            // pixel rounding must not push the final unit outside the column.
            Margin = new Thickness(0, 0, rightInset, 0)
        };
        for (var index = 0; index < parts.Count; index++)
        {
            var pair = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (index > 0)
            {
                pair.Margin = new Thickness(pairGap, 0, 0, 0);
            }

            var value = valueBlocks[index];
            value.FontSize = valueFontSize;
            value.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var valueWidth = value.DesiredSize.Width;
            var block = new Border
            {
                Width = Math.Max(
                    isPrimary ? blockWidthPrimary : blockWidthSecondary,
                    Math.Ceiling(valueWidth) + blockPadding * 2 + blockWidthReserve),
                Height = blockHeight,
                Padding = new Thickness(blockPadding, 0, blockPadding, 0),
                CornerRadius = new CornerRadius(blockRadius),
                Child = value
            };
            var unit = new TextBlock
            {
                Text = parts[index].BlockUnit,
                Margin = new Thickness(2, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = unitFontSize,
                TextTrimming = TextTrimming.None,
                TextWrapping = TextWrapping.NoWrap
            };
            unit.SetResourceReference(TextBlock.ForegroundProperty, "FloatingClockInkBrush");
            pair.Children.Add(block);
            pair.Children.Add(unit);
            pairsPanel.Children.Add(pair);
        }

        var cluster = new Grid
        {
            Width = isPrimary ? PrimaryRemainingWidth : SecondaryRemainingWidth,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Tag = RemainingBlocksTag
        };
        AutomationProperties.SetName(cluster, remaining.Text);
        AutomationProperties.SetItemStatus(
            cluster,
            keyFontFloorSatisfied ? "KeyTextFontFloorSatisfied" : "KeyTextFontFloorExceeded");
        cluster.Children.Add(pairsPanel);
        return new RenderedRemainingBlocks(cluster, valueBlocks, shapeKey, dpiScale, remaining.Text);
    }

    // WindowVerification uses the same rendering seam for the expired fallback and
    // zero-day block contracts, which are normally driven directly by Core projections.
    internal FrameworkElement BuildRemainingBlocksForValidation(
        RemainingProjection remaining,
        bool isPrimary) =>
        isPrimary ? BuildClockReading(remaining, personal: true).Element : BuildRemainingBlocks(remaining, false).Element;

    // #240：一行剩余时间分格的渲染记录——分格簇（或无分格时的回退文字）、按分格顺序的数值文字实例，
    // 以及上次渲染的剩余文本、形状键与 DPI 缩放，供下一拍判定跳过、就地或重建。
    private sealed class RenderedRemainingBlocks(
        FrameworkElement element,
        IReadOnlyList<TextBlock> values,
        string shapeKey,
        double dpiScale,
        string text)
    {
        public FrameworkElement Element { get; } = element;

        public IReadOnlyList<TextBlock> Values { get; } = values;

        public string ShapeKey { get; } = shapeKey;

        public double DpiScale { get; } = dpiScale;

        public string Text { get; set; } = text;
    }

    private TextBlock CountdownRemainingText(
        string text,
        double fontSize,
        FontWeight fontWeight)
    {
        var block = new TextBlock
        {
            Text = text,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            FontSize = fontSize,
            FontWeight = fontWeight,
            TextAlignment = TextAlignment.Right,
            TextTrimming = TextTrimming.None,
            TextWrapping = TextWrapping.NoWrap
        };
        block.SetResourceReference(TextBlock.FontFamilyProperty, "NumeralFontFamily");
        Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
        return block;
    }

    private static bool FitSingleLineText(TextBlock text, double availableWidth)
    {
        const double widthReserve = 2;
        const double minimumFontSize = KeyTextMinimumFontSize;
        text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var requiredWidth = text.DesiredSize.Width;
        var usableWidth = availableWidth - widthReserve;
        if (requiredWidth > usableWidth)
        {
            var fittedFontSize = text.FontSize * (usableWidth / requiredWidth);
            text.FontSize = Math.Max(
                minimumFontSize,
                Math.Floor(fittedFontSize * 4) / 4);
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            requiredWidth = text.DesiredSize.Width;
        }

        var fits = requiredWidth <= usableWidth && text.FontSize >= minimumFontSize;
        AutomationProperties.SetItemStatus(
            text,
            fits ? "KeyTextFontFloorSatisfied" : "KeyTextFontFloorExceeded");
        return fits;
    }
}
