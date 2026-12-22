using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

internal static partial class FloatingDuskScenario
{
    private const string LongTarget = "海边小屋旅行摄影展览最后一天记得带好相机一起登上海岸观光列车";

    private static (FrameworkElement Root, string Name)[] PersonalRows(FloatingWindow window) =>
        VisualDescendants<FrameworkElement>(window.TaskWrap).Where(e => e.IsVisible)
            .Select(e => (Root: e, Name: AutomationProperties.GetName(e)))
            .Where(row => row.Name.StartsWith("主要倒计时 ", StringComparison.Ordinal) ||
                row.Name.StartsWith("倒计时 ", StringComparison.Ordinal)).ToArray();

    private static Grid Reading(FrameworkElement row) => VisualDescendants<Grid>(row)
        .Single(g => g.IsVisible && Equals(g.Tag, FloatingWindow.RemainingBlocksTag));

    private static void VerifyPersonalOrder(FloatingWindow window, params string[] expected)
    {
        var rows = PersonalRows(window);
        Require(window.FloatingCountdownCount == expected.Length && rows.Length == expected.Length &&
            !VisualDescendants<TextBlock>(window.TaskWrap).Any(t => t.IsVisible &&
                t.Text is "距离下班" or "下班啦" or "超期待！" or "辛苦啦 ♡" or "已到期"),
            $"普通目标数量或系统项错误 {string.Join(" / ", rows.Select(r => r.Name))}");
        var previous = double.NegativeInfinity;
        var largest = 0d;
        for (var i = 0; i < expected.Length; i++)
        {
            var (root, name) = rows[i];
            var prefix = i == 0 ? "主要倒计时 " : "倒计时 ";
            var group = Reading(root);
            var bounds = Bounds(group, window.TaskWrap);
            var size = VisualDescendants<TextBlock>(group).Max(text => text.FontSize);
            var title = VisualDescendants<TextBlock>(root).Single(t => t.IsVisible && t.Text == expected[i]);
            Require(name == $"{prefix}{expected[i]}，{AutomationProperties.GetName(group)}" &&
                bounds.Top >= previous - .5 && (i == 0 || size < largest), $"可见顺序、主次或朗读错误，行 {i + 1} {name}");
            if (expected[i] == LongTarget)
                Require(title.Text.Length == 30 && Equals(title.ToolTip, LongTarget) && title.ActualWidth > 0,
                    "长名称未提供完整提示");
            if (i == 0) largest = size;
            previous = bounds.Bottom;
        }
    }

    private static Grid VerifyPersonalReading(FloatingWindow window, string deadline, string spoken, string visible,
        double? size = null)
    {
        var (root, name) = PersonalRows(window).First();
        var group = Reading(root);
        var due = VisualDescendants<TextBlock>(root).Single(t => t.IsVisible && t.Text == deadline);
        var parts = VisualDescendants<TextBlock>(group).Where(t => t.IsVisible).ToArray();
        var actual = string.Join(" ", parts.Select(t => t.Text));
        Require(name.EndsWith($"，{spoken}", StringComparison.Ordinal) && AutomationProperties.GetName(group) == spoken &&
            actual == visible && parts.Length > 0 && parts.Length % 2 == 0,
            $"普通读数或朗读未同步 {name} / {actual}，应为 {spoken} / {visible}");
        var labels = parts.Append(due).ToArray();
        Require(labels.All(t => t.FontSize >= 13 && t.TextWrapping == TextWrapping.NoWrap && t.TextTrimming == TextTrimming.None) &&
            Bounds(due, root).Bottom <= Bounds(group, root).Top + .5 &&
            parts.Zip(parts.Skip(1)).All(pair => Bounds(pair.First, group).Right <= Bounds(pair.Second, group).Left + .5),
            $"{deadline} 截止或余量有折行、省略、贴叠或字号低于下限");
        for (var index = 0; index < parts.Length; index += 2)
        {
            var value = parts[index];
            var unit = parts[index + 1];
            VerifyNumericColumn(value, group);
            Require((size == null || value.FontSize == size) && value.Typography.NumeralAlignment == FontNumeralAlignment.Tabular &&
                value.Foreground.ToString() == (unit.Text == "秒" ? "#FFAD304B" : "#FF313456") && !value.HasAnimatedProperties,
                $"{actual} 的 {value.Text}{unit.Text} 字号、表格数字、前景或动效错误，实为 {value.FontSize} DIP {value.Foreground}");
        }
        ValidationReport.MeasureClockContrast(window.TaskWrap, labels);
        return group;
    }

    private static void VerifyNumericColumn(TextBlock value, Grid group)
    {
        var natural = new TextBlock
        {
            Text = value.Text, FontFamily = value.FontFamily, FontSize = value.FontSize,
            FontWeight = value.FontWeight, Padding = value.Padding
        };
        VisualTreeHelper.SetRootDpi(natural, VisualTreeHelper.GetDpi(value));
        natural.Typography.NumeralAlignment = value.Typography.NumeralAlignment;
        natural.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var slot = Bounds(value, group);
        var column = Bounds((Border)value.Parent, group);
        var formatted = new FormattedText(
            value.Text, CultureInfo.CurrentCulture, value.FlowDirection,
            new Typeface(value.FontFamily, value.FontStyle, value.FontWeight, value.FontStretch),
            value.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(value).PixelsPerDip);
        var glyphRequired = formatted.WidthIncludingTrailingWhitespace + Math.Max(0, formatted.OverhangTrailing);
        Require(natural.DesiredSize.Width <= Math.Min(column.Width, slot.Width) + .5 &&
            glyphRequired + 2 <= Math.Min(column.Width, slot.Width) &&
            slot.Left >= column.Left - .5 && slot.Right <= column.Right + .5 &&
            slot.Left >= -.5 && slot.Right <= group.ActualWidth + .5,
            $"数字列过窄或越界 {value.Text} 自然宽 {natural.DesiredSize.Width:0.##} 字形需 {glyphRequired:0.##}+2，实际 {slot}，读数宽 {group.ActualWidth}");
    }

    private static void VerifyPersonalClipping(FloatingWindow window, string folder, Grid group)
    {
        var clip = group.Clip;
        var numbers = VisualDescendants<TextBlock>(group).Where(t => t.Text == "36").Single();
        try
        {
            var box = Bounds(numbers, group);
            group.Clip = new RectangleGeometry(new Rect(0, 0, box.Left + box.Width / 2, group.ActualHeight));
            ExpectFailure(folder, "personal-clip", "裁切", () => ValidationReport.MeasureClockContrast(window.TaskWrap, [numbers]));
        }
        finally { group.Clip = clip; }
        ValidationReport.MeasureClockContrast(window.TaskWrap, [numbers]);
    }

    private static void VerifyPersonalPrecision(FloatingWindow window, string folder, DateTimeOffset start,
        CountdownPreferences preferences, Action<DesktopWorkspaceChange> save, Action<DateTimeOffset> at)
    {
        const string deadline = "7 月 28 日 18:00";
        void Cross(string due, string spoken, string display, double? size)
        {
            var before = PersonalRows(window).Single().Root;
            var reading = Reading(before);
            var builds = window.FloatingRemainingBlocksBuildCountForValidation;
            at(start.AddSeconds(1));
            var current = VerifyPersonalReading(window, due, spoken, display, size);
            Require(before == PersonalRows(window).Single().Root && reading != current &&
                window.FloatingRemainingBlocksBuildCountForValidation == builds + 1,
                $"跨位 {display} 应只重建这行的读数");
        }

        VerifyPersonalReading(window, deadline, "1 天 00 小时 00 分钟 00 秒", "1 天 00 时 00 分 00 秒", 46);
        Cross(deadline, "0 天 23 小时 59 分钟 59 秒", "23 时 59 分 59 秒", 62);
        CaptureEvidence(window.TaskWrap, folder, "personal-zero-days");
        foreach (var precision in new[] { "Day", "Hour", "Minute", "Second" })
        {
            save(new SavePreferencesChange(precision, preferences.MonthlySalary, preferences.WorkStart, preferences.WorkEnd));
            window.UpdateLayout();
            switch (precision)
            {
                case "Day":
                    var primary = PersonalRows(window).Single().Root;
                    var fallback = VisualDescendants<TextBlock>(primary).Single(t => t.IsVisible && t.Text == "少于 1 天");
                    Require(!VisualDescendants<Grid>(primary).Any(g => g.IsVisible && Equals(g.Tag, FloatingWindow.RemainingBlocksTag)),
                        "不足一天的天精度仍显示数字分格");
                    ValidationReport.MeasureClockContrast(window.TaskWrap, [fallback]);
                    break;
                case "Hour": VerifyPersonalReading(window, deadline, "0 天 23 小时", "23 时"); break;
                case "Minute": VerifyPersonalReading(window, deadline, "0 天 23 小时 59 分钟", "23 时 59 分"); break;
                case "Second": VerifyPersonalReading(window, deadline, "0 天 23 小时 59 分钟 59 秒", "23 时 59 分 59 秒", 62); break;
            }
            CaptureEvidence(window.TaskWrap, folder, $"personal-precision-{precision}");
        }

        at(start);
        save(new SaveCountdownChange("tide", LongTarget, start.AddDays(1000), []));
        VerifyPersonalOrder(window, LongTarget);
        var four = VerifyPersonalReading(window, "4 月 22 日 18:00", "1000 天 00 小时 00 分钟 00 秒", "1000 天 00 时 00 分 00 秒");
        var fourDigitWidth = VisualDescendants<TextBlock>(four).First().ActualWidth;
        CaptureEvidence(window.TaskWrap, folder, "personal-1000");
        Cross("4 月 22 日 18:00", "999 天 23 小时 59 分钟 59 秒", "999 天 23 时 59 分 59 秒", null);
        CaptureEvidence(window.TaskWrap, folder, "personal-999");
        at(start);
        save(new SaveCountdownChange("tide", LongTarget, start.AddDays(2_000_000), []));
        var extreme = VerifyPersonalReading(window, "5 月 21 日 18:00", "2000000 天 00 小时 00 分钟 00 秒", "2000000 天 00 时 00 分 00 秒");
        var days = VisualDescendants<TextBlock>(extreme).First();
        Require(days.ActualWidth > fourDigitWidth, "极长天数未给首列让出宽度");
        CaptureEvidence(window.TaskWrap, folder, "personal-2000000");
        var column = (Border)days.Parent;
        var width = column.Width;
        try
        {
            column.Width = fourDigitWidth / 2;
            window.UpdateLayout();
            ExpectFailure(folder, "personal-narrow-days", "数字列过窄", () => VerifyNumericColumn(days, extreme));
        }
        finally { column.Width = width; window.UpdateLayout(); }
        VerifyNumericColumn(days, extreme);
    }
}
