using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace MinminCountdown;

internal enum FloatingBottomStatusKind
{
    Earnings,
    Encouragement,
    Status
}

internal sealed record FloatingBottomStatusPresentation(
    FloatingBottomStatusKind Kind,
    string Text,
    string? StableWidthText = null);

/// <summary>
///     悬浮窗两个工作区（倒计时、便签）共用的底部区域规则：
///     月薪大于 0 且日历就绪时显示今日已赚金额（下班收尾卡展示金额期间改为鼓励文案以避免重复，#317）；
///     月薪等于 0 且日历就绪时显示手写体鼓励文案；
///     日历未就绪时统一显示 <see cref="CalendarUnavailableText" />（#218），其余情况显示日历状态文本。
///     便签工作区直接复用本组件，仅鼓励文案可以不同。
/// </summary>
internal static class FloatingBottomStatus
{
    public const string CountdownEncouragementText = "加油！美好的事情正在靠近 ~";
    public const string ArrivalEncouragementText = "辛苦啦，今晚好好休息。";

    public const string NotesEncouragementText = "Have a nice day!";
    public const string HiddenEarningsText = "今日已赚 ¥••••";

    // #218 日历未就绪时统一说明影响范围与恢复方式，两个工作区同文案。
    public const string CalendarUnavailableText = "节假日安排未就绪：距离下班和今日已赚暂不可用，联网后自动恢复";

    public static FloatingBottomStatusPresentation Resolve(
        decimal? earnings,
        decimal monthlySalary,
        string calendarState,
        string calendarStatusText,
        string encouragementText,
        bool hideEarnings = false,
        bool suppressEarnings = false)
    {
        if (earnings is not null)
        {
            if (suppressEarnings)
            {
                return new(FloatingBottomStatusKind.Encouragement, encouragementText);
            }

            var plainText = $"今日已赚 ¥{earnings.Value:N2}";
            return new(
                FloatingBottomStatusKind.Earnings,
                hideEarnings ? HiddenEarningsText : plainText,
                plainText);
        }

        if (monthlySalary <= 0 &&
            string.Equals(calendarState, "Ready", StringComparison.Ordinal))
        {
            return new(FloatingBottomStatusKind.Encouragement, encouragementText);
        }

        if (string.Equals(calendarState, "Unavailable", StringComparison.Ordinal))
        {
            return new(FloatingBottomStatusKind.Status, CalendarUnavailableText);
        }

        return new(FloatingBottomStatusKind.Status, calendarStatusText);
    }

    private static readonly DependencyProperty AppliedForegroundBrushKeyProperty =
        DependencyProperty.RegisterAttached(
            "AppliedForegroundBrushKey",
            typeof(string),
            typeof(FloatingBottomStatus),
            new PropertyMetadata(null));

    private static readonly DependencyProperty StableEarningsWidthCacheProperty =
        DependencyProperty.RegisterAttached(
            "StableEarningsWidthCache",
            typeof(StableEarningsWidthKey),
            typeof(FloatingBottomStatus),
            new PropertyMetadata(null));

    private sealed record StableEarningsWidthKey(
        string Text,
        double FontSize,
        string FontFamilySource,
        FontWeight FontWeight,
        FontStyle FontStyle,
        Thickness Padding,
        double PixelsPerDip);

    internal static void SetForegroundResourceReferenceIfChanged(TextBlock target, string resourceKey)
    {
        if (string.Equals(
                target.GetValue(AppliedForegroundBrushKeyProperty) as string,
                resourceKey,
                StringComparison.Ordinal) &&
            target.ReadLocalValue(TextBlock.ForegroundProperty) != DependencyProperty.UnsetValue)
        {
            return;
        }

        target.SetValue(AppliedForegroundBrushKeyProperty, resourceKey);
        target.SetResourceReference(TextBlock.ForegroundProperty, resourceKey);
    }

    // #366：显示与遮罩共用字族/字重；最小槽宽至少容纳 3 个表格数字，并取明文金额与遮罩的较大值。
    // 多余宽度自然留作尾随空白，切换或遮罩重建后首次显示只改字形，不改外层布局或眼睛位置。
    public static void ApplyStableEarningsWidth(InteractiveStatusTextBlock target, string text)
    {
        var dpi = VisualTreeHelper.GetDpi(target).PixelsPerDip;
        var cacheKey = new StableEarningsWidthKey(
            text,
            target.FontSize,
            target.FontFamily.Source,
            target.FontWeight,
            target.FontStyle,
            target.Padding,
            dpi);
        if (target.MinWidth > 0 && Equals(target.GetValue(StableEarningsWidthCacheProperty), cacheKey))
        {
            return;
        }

        var zeroWidth = Measure(target, "0");
        var prefixWidth = Measure(target, "今日已赚 ¥");
        var required = Math.Max(
            prefixWidth + 3 * zeroWidth,
            Math.Max(Measure(target, text), Measure(target, HiddenEarningsText))) + 0.5 + target.Padding.Left + target.Padding.Right;
        target.SetValue(StableEarningsWidthCacheProperty, cacheKey);
        target.MinWidth = required;
    }

    public static void Apply(
        InteractiveStatusTextBlock statusTarget,
        SilentTextBlock encouragementTarget,
        FloatingBottomStatusPresentation presentation,
        string statusBrushKey,
        string encouragementBrushKey,
        FontFamily encouragementFontFamily)
    {
        var isEncouragement = presentation.Kind == FloatingBottomStatusKind.Encouragement;
        var hasText = !string.IsNullOrEmpty(presentation.Text);
        var previousVisibility = statusTarget.Visibility;
        var previousInvokable = statusTarget.IsInvokable;
        var previousText = statusTarget.Text;
        var previousName = AutomationProperties.GetName(statusTarget);

        // 金额入口按对齐方式预留眼睛的位置，测量槽宽前先撤掉日历说明的居中布局。
        if (previousText == CalendarUnavailableText && presentation.Text != previousText)
        {
            statusTarget.ClearValue(FrameworkElement.WidthProperty);
            statusTarget.ClearValue(TextBlock.TextWrappingProperty);
            statusTarget.ClearValue(TextBlock.TextAlignmentProperty);
            statusTarget.ClearValue(TextBlock.LineStackingStrategyProperty);
            statusTarget.ClearValue(TextBlock.LineHeightProperty);
        }

        if (isEncouragement)
        {
            if (statusTarget.IsInvokable) statusTarget.IsInvokable = false;
            if (statusTarget.Text.Length != 0) statusTarget.Text = string.Empty;
            if (statusTarget.MinWidth != 0) statusTarget.MinWidth = 0;
            if (!string.IsNullOrEmpty(previousName)) AutomationProperties.SetName(statusTarget, string.Empty);
            if (statusTarget.Visibility != Visibility.Collapsed) statusTarget.Visibility = Visibility.Collapsed;
            if (statusTarget.IsHitTestVisible) statusTarget.IsHitTestVisible = false;

            if (!string.Equals(encouragementTarget.Text, presentation.Text, StringComparison.Ordinal))
                encouragementTarget.Text = presentation.Text;
            var nextEncouragementVisibility = hasText ? Visibility.Visible : Visibility.Collapsed;
            if (encouragementTarget.Visibility != nextEncouragementVisibility)
                encouragementTarget.Visibility = nextEncouragementVisibility;
            SetForegroundResourceReferenceIfChanged(encouragementTarget, encouragementBrushKey);
            if (!Equals(encouragementTarget.FontFamily, encouragementFontFamily))
                encouragementTarget.FontFamily = encouragementFontFamily;
            if (encouragementTarget.IsHitTestVisible) encouragementTarget.IsHitTestVisible = false;
        }
        else
        {
            if (encouragementTarget.Text.Length != 0) encouragementTarget.Text = string.Empty;
            if (encouragementTarget.Visibility != Visibility.Collapsed) encouragementTarget.Visibility = Visibility.Collapsed;
            if (encouragementTarget.IsHitTestVisible) encouragementTarget.IsHitTestVisible = false;

            var nextInvokable = presentation.Kind == FloatingBottomStatusKind.Earnings;
            if (statusTarget.IsInvokable != nextInvokable) statusTarget.IsInvokable = nextInvokable;
            if (presentation.Text != previousText)
            {
                if (presentation.Text == CalendarUnavailableText)
                {
                    // 保持一条完整的可访问名称，按中文标点自然换行，区分影响与恢复说明。
                    var recovery = CalendarUnavailableText.IndexOf('，') + 1;
                    statusTarget.Inlines.Clear();
                    statusTarget.Inlines.Add(new Run(CalendarUnavailableText[..recovery]) { FontWeight = FontWeights.SemiBold });
                    statusTarget.Inlines.Add(new Run(CalendarUnavailableText[recovery..]));
                    statusTarget.TextWrapping = TextWrapping.Wrap;
                    statusTarget.TextAlignment = TextAlignment.Center;
                    statusTarget.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                    statusTarget.LineHeight = 15;
                    statusTarget.Width = recovery * statusTarget.FontSize + 1;
                }
                else statusTarget.Text = presentation.Text;
            }
            if (presentation.Kind == FloatingBottomStatusKind.Earnings)
            {
                statusTarget.UpdatePrivacyHint();
                ApplyStableEarningsWidth(statusTarget, presentation.StableWidthText ?? presentation.Text);
            }
            else if (statusTarget.MinWidth != 0)
            {
                statusTarget.MinWidth = 0;
            }
            if (!string.Equals(previousName, presentation.Text, StringComparison.Ordinal))
                AutomationProperties.SetName(statusTarget, presentation.Text);
            var nextStatusVisibility = hasText ? Visibility.Visible : Visibility.Collapsed;
            if (statusTarget.Visibility != nextStatusVisibility) statusTarget.Visibility = nextStatusVisibility;
            SetForegroundResourceReferenceIfChanged(statusTarget, statusBrushKey);
            if (statusTarget.ReadLocalValue(TextBlock.FontFamilyProperty) != DependencyProperty.UnsetValue)
                statusTarget.ClearValue(TextBlock.FontFamilyProperty);
            if (!statusTarget.IsHitTestVisible) statusTarget.IsHitTestVisible = true;
        }

        if (statusTarget.Visibility != previousVisibility ||
            statusTarget.IsInvokable != previousInvokable ||
            !string.Equals(statusTarget.Text, previousText, StringComparison.Ordinal) ||
            !string.Equals(AutomationProperties.GetName(statusTarget), previousName, StringComparison.Ordinal))
        {
            UIElementAutomationPeer.FromElement(statusTarget)?.InvalidatePeer();
        }
    }

    private static double Measure(TextBlock text, string value)
    {
        var formatted = new FormattedText(
            value,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch),
            text.FontSize,
            System.Windows.Media.Brushes.Black,
            VisualTreeHelper.GetDpi(text).PixelsPerDip);
        return formatted.WidthIncludingTrailingWhitespace;
    }
}
