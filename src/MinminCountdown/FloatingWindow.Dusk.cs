using System.Globalization;
using System.IO;
using System.Windows.Automation.Peers;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using MinminCountdown.Core;

namespace MinminCountdown;

internal sealed class CoastLayer : Image
{
    public CoastLayer()
    {
        IsHitTestVisible = false;
        Focusable = false;
        Stretch = Stretch.Fill;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}

public sealed partial class FloatingWindow
{
    private readonly SegmentIndicator _coastIndicator;
    private double _coastScale;
    private bool _coastLoaded;
    private bool _workday;
    private bool _panorama;
    private Grid? _clock;

    // 指示器移过两个标签时，只有被深色胶囊盖住的文字使用浅色。
    // 以同一 WPF 动画时钟更新硬边色带，动画结束清除局部值，交回模板。
    private void UpdateMovingLabels(object? sender, EventArgs args)
    {
        var pill = _coastIndicator.CurrentVisualBounds;
        foreach (var button in new[] { FloatingCountdownsButton, FloatingNotesButton })
        {
            if (button.Template?.FindName("Surface", button) is not Border { Child: ContentPresenter label }) continue;
            if (!CoastIndicator.RenderTransform.HasAnimatedProperties || !label.IsVisible || label.ActualWidth <= 0)
            {
                label.ClearValue(TextElement.ForegroundProperty);
                continue;
            }
            var left = label.TranslatePoint(new Point(), FloatingHeaderGrid).X;
            var first = Math.Clamp((pill.Left - left) / label.ActualWidth, 0, 1);
            var last = Math.Clamp((pill.Right - left) / label.ActualWidth, 0, 1);
            var ink = ((SolidColorBrush)button.FindResource("FloatingHeaderTextBrush")).Color;
            var paper = ((SolidColorBrush)button.FindResource("MainActionTextBrush")).Color;
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            brush.GradientStops.Add(new GradientStop(ink, first));
            brush.GradientStops.Add(new GradientStop(paper, first));
            brush.GradientStops.Add(new GradientStop(paper, last));
            brush.GradientStops.Add(new GradientStop(ink, last));
            brush.Freeze();
            label.SetValue(TextElement.ForegroundProperty, brush);
        }
    }

    private void LoadCoast(double scale)
    {
        if (!_assetsLoaded || !_workday || _coastScale == scale) return;
        _coastScale = scale;
        _coastLoaded = true;
        foreach (var (layer, part) in new[] { (DuskBay, "bay"), (DuskTram, "tram"), (DuskCloud, "cinnamoroll"),
                     (DuskFlowers, "mymelody"), (DuskStation, "kuromi"), (DuskPetals, "petals") })
        {
            var path = Path.Combine(_assetRoot, "assets", "floating-plush", $"dusk-{part}.png");
            try
            {
                layer.Source = MainWindow.LoadImage(path, (int)Math.Ceiling(layer.Width * scale));
            }
            catch (Exception ex) when (ex is IOException or FileFormatException or NotSupportedException or UnauthorizedAccessException)
            {
                layer.Source = null;
            }
            if (layer.Source is null)
            {
                _coastLoaded = false;
                _diagnostics?.Warning($"FloatingCoastAssetMissing-{part}");
            }
        }
    }

    private void ApplyCoastScene(bool contrast, double scale)
    {
        if (!contrast) LoadCoast(scale);
        var show = _workday && _coastLoaded && !contrast;
        var legacy = !_workday && !contrast ? Visibility.Visible : Visibility.Collapsed;
        DayMascotsImage.Visibility = DayHeaderImage.Visibility = DayOuterShellImage.Visibility = legacy;
        DuskCloud.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        DuskBay.Visibility = DuskTram.Visibility = DuskFlowers.Visibility = DuskStation.Visibility = DuskPetals.Visibility =
            show && _panorama ? Visibility.Visible : Visibility.Collapsed;
        FloatingThemeBackdrop.Margin = !_workday ? new Thickness(27, 54, 32, 26) :
            contrast ? new Thickness(14) : new Thickness(15, 43, 15, 14);
        FloatingThemeBackdrop.Background = contrast ? ThemeBrush("CanvasBrush") :
            _workday && !(show && _panorama) ? ThemeBrush("FloatingDuskSurfaceBrush") : Brushes.Transparent;
        TaskWrap.Background = _workday && contrast ? ThemeBrush("CanvasBrush") : Brushes.Transparent;
        FloatingHeaderSurface.BorderBrush = contrast && !_workday ? ThemeBrush("ControlBorderBrush") : Brushes.Transparent;
        TaskCard.BorderBrush = contrast && !_workday ? ThemeBrush("ControlBorderBrush") : Brushes.Transparent;
    }

    private void SetClockLayout(FloatingCountdownView? view)
    {
        _workday = view?.Rows.FirstOrDefault()?.Kind == FloatingCountdownRowKind.WorkdayEnd;
        _panorama = _workday && view!.Rows.Count <= 2 && SettingsRecoveryCompletedStatus.Visibility != Visibility.Visible;
        _clock = null;
        ArrangeClockScene();
    }

    private void ArrangeClockScene()
    {
        var contrast = ApplicationTheme.HighContrastEnabled;
        ApplyCoastScene(contrast, VisualTreeHelper.GetDpi(this).DpiScaleX);
        CoastSignature.Visibility = _workday && !contrast ? Visibility.Visible : Visibility.Collapsed;
        FloatingTitle.Margin = _workday ? new Thickness(12, 0, 0, 0) : new Thickness(16, 0, 0, 0);
        FloatingTitle.SetResourceReference(TextBlock.ForegroundProperty, _workday ? "FloatingClockInkBrush" : "FloatingHeaderTextBrush");
        FloatingHeaderSegmentTrack.SetResourceReference(Border.BackgroundProperty, _workday ? "FloatingDuskSurfaceBrush" : "CardAltBrush");
        FloatingHeaderSegmentTrack.SetResourceReference(Border.BorderBrushProperty, _workday ? "FloatingDuskSurfaceBrush" : "WhisperBorderBrush");
        MinimizeToTrayButton.Margin = new Thickness(_workday ? 20 : 3, 0, 0, 0);
        var header = FloatingHeaderGrid.Resources;
        header["FloatingHeaderDangerBrush"] = ThemeBrush(_workday ? "FloatingClockInkBrush" : "FloatingDayHeaderDangerBrush");
        header["FloatingHeaderTextBrush"] = ThemeBrush(_workday ? "FloatingClockInkBrush" : "FloatingDayHeaderTextBrush");
        header["FloatingHeaderHoverBrush"] = ThemeBrush(_workday ? "LavenderMistBrush" : "FloatingDayHeaderHoverBrush");
        header["ActiveHoverBrush"] = ThemeBrush(_workday ? "PlatformIndigoBrush" : "ActiveHoverBrush");
        header["ActiveBrush"] = ThemeBrush(_workday ? "EnamelBaseBrush" : "ActiveBrush");
        header["MainActionFocusBrush"] = ThemeBrush(_workday ? "EnamelBaseBrush" : "MainActionFocusBrush");
        header["FloatingTabFocusMargin"] = new Thickness(_workday ? -1 : 0);
        var tabStyle = _workday ? "DuskHeaderSegmentButton" : "FloatingHeaderSegmentButton";
        FloatingCountdownsButton.SetResourceReference(StyleProperty, tabStyle);
        FloatingNotesButton.SetResourceReference(StyleProperty, tabStyle);
        CoastReflection.Visibility = contrast || !_workday ? Visibility.Collapsed : Visibility.Visible;
        CoastIndicator.SetResourceReference(Border.BackgroundProperty, _workday ? "FloatingEnamelBrush" : "FloatingHeaderSelectedBrush");
        CoastIndicator.CornerRadius = contrast && !_workday ? new CornerRadius(5) : new CornerRadius(16);
        TaskCard.Margin = !_workday ? new Thickness(45, 72, 47, 43)
            : contrast ? new Thickness(24, 23, 29, 22) : new Thickness(29, 62, 34, 24);
        FloatingHeaderSurface.Height = _workday ? 42 : 62;
        FloatingHeaderSurface.Padding = _workday ? new Thickness(0, 0, 7, 0) : new Thickness(12, 8, 16.5, 8);
        FloatingRows.Margin = _workday ? new Thickness(11, 0, 11, 0) : new Thickness(9, 13, 10, 0);
        FloatingStatusLine.Margin = !_workday ? new Thickness(12, 10, 0, 29) :
            contrast ? new Thickness(11, 13, 11, 2) : new Thickness(11, 0, 11, 2);
        FloatingStatusLine.MinHeight = !_workday ? 0 : contrast ? 34 : 24;
        FloatingIncomeFocusRing.HorizontalAlignment = _workday ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        FloatingIncomeFocusRing.Width = _workday ? 166 : double.NaN;
        FloatingIncome.Margin = _workday && contrast ? new Thickness(10, 0, 0, 0) : new Thickness();
        FloatingStatusLine.Resources["ActiveBrush"] = ThemeBrush(_workday ? "EnamelBaseBrush" : "ActiveBrush");
        if (_workday)
        {
            Resources["CoastValueSize"] = contrast ? 40d : FindResource("FloatingClockFontSize");
            Resources["CoastUnitSize"] = contrast ? 36d : FindResource("TypeBodyFontSize");
            Resources["CoastUnitMargin"] = new Thickness(1, 0, 0, contrast ? 0 : 18);
            Resources["CoastUnitAlignment"] = contrast ? VerticalAlignment.Center : VerticalAlignment.Bottom;
            Resources["CoastValueWidth"] = contrast ? 56d : 76d;
            Resources["CoastClockInset"] = new Thickness(0, contrast ? 36 : 0, 0, 0);
            Resources["CoastClockRule"] = contrast ? Visibility.Visible : Visibility.Collapsed;
            Resources["CoastListDeco"] = contrast ? Visibility.Collapsed : Visibility.Visible;
            Resources["CoastNameInset"] = new Thickness(contrast ? 0 : 31, 0, 8, 0);
            Resources["CoastRowHeight"] = contrast ? 48d : 39d;
        }
        FloatingStatusLine.VerticalAlignment = VerticalAlignment.Center;
        FloatingIncome.VerticalAlignment = _workday ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        FloatingIncome.RenderTransform = _workday ? Transform.Identity : new TranslateTransform(2, 3);
        if (_clock is not null) _clock.Height = ClockHeight;
        UpdateFloatingBodyScrollBarPlacement();
    }

    private double ClockHeight => ApplicationTheme.HighContrastEnabled ? 145 : _panorama ? 193 : 105;

    private Border BuildCoastTarget(FloatingCountdownRow row)
    {
        var layout = new Grid { MinHeight = 39 };
        UiAccessibility.Name(layout, CountdownRowAccessibleName(row));
        layout.ColumnDefinitions.Add(new ColumnDefinition());
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var map = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M1,4 L7,1 13,4 19,1 19,15 13,18 7,15 1,18 Z M7,1 V15 M13,4 V18"),
            Width = 20, Height = 19, StrokeThickness = 1.4, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center
        };
        map.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "PlatformIndigoBrush");
        var name = new TextBlock
        {
            Text = row.Name, Margin = new Thickness(31, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            FontSize = (double)FindResource("TypeBodyFontSize"), FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = row.Name
        };
        name.SetResourceReference(TextBlock.ForegroundProperty, "FloatingClockInkBrush");
        var remaining = BuildRemainingBlocks(row.Remaining, isPrimary: false, coast: true);
        _countdownRemainingBlocks[row.Key] = remaining;
        Grid.SetColumn(remaining.Element, 1);
        var line = new Border { Height = 1, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Bottom };
        line.SetResourceReference(Border.BackgroundProperty, "FloatingCoastRuleBrush");
        Grid.SetColumnSpan(line, 2);
        layout.SetResourceReference(MinHeightProperty, "CoastRowHeight");
        name.SetResourceReference(MarginProperty, "CoastNameInset");
        line.SetResourceReference(VisibilityProperty, "CoastListDeco");
        map.SetResourceReference(VisibilityProperty, "CoastListDeco");
        layout.Children.Add(map);
        layout.Children.Add(name);
        layout.Children.Add(remaining.Element);
        layout.Children.Add(line);
        return new Border { Child = layout };
    }

    private Border BuildWorkdayClock(FloatingCountdownRow row)
    {
        var clock = new Grid { Height = ClockHeight };
        var scene = new Grid();
        scene.SetResourceReference(MarginProperty, "CoastClockInset");
        clock.Children.Add(scene);
        var rule = new Border { Height = 2, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
        rule.SetResourceReference(Border.BackgroundProperty, "FloatingClockInkBrush");
        rule.SetResourceReference(VisibilityProperty, "CoastClockRule");
        clock.Children.Add(rule);
        scene.RowDefinitions.Add(new RowDefinition { Height = new GridLength(25) });
        scene.RowDefinitions.Add(new RowDefinition());
        UiAccessibility.Name(clock, CountdownRowAccessibleName(row));
        var heading = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var deadline = ChinaStandardTime.ToBeijingTime(row.TargetUtc).ToString("HH:mm", CultureInfo.InvariantCulture);
        foreach (var part in new[] { row.Name, " · ", deadline })
        {
            var label = new TextBlock
            {
                Text = part,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = (double)FindResource("TypeBodyFontSize"),
                FontWeight = FontWeights.SemiBold
            };
            Typography.SetNumeralAlignment(label, FontNumeralAlignment.Tabular);
            label.SetResourceReference(TextBlock.ForegroundProperty, "FloatingClockInkBrush");
            heading.Children.Add(label);
        }
        scene.Children.Add(heading);
        var host = new Grid { VerticalAlignment = VerticalAlignment.Top };
        Grid.SetRow(host, 1);
        var blocks = BuildClockReading(row.Remaining);
        host.Children.Add(blocks.Element);
        scene.Children.Add(host);
        _countdownRemainingBlocks[row.Key] = blocks;
        _countdownRowRoots[row.Key] = clock;
        _clock = clock;
        return new Border { Child = clock, Background = Brushes.Transparent };
    }

    private RenderedRemainingBlocks BuildClockReading(string remaining)
    {
        var pairs = ParseRemainingPairs(remaining);
        if (pairs is not { Count: > 0 })
        {
            var fallback = BuildRemainingBlocks(remaining, isPrimary: true);
            fallback.Element.HorizontalAlignment = HorizontalAlignment.Center;
            fallback.Element.SetResourceReference(TextBlock.ForegroundProperty, "FloatingClockInkBrush");
            return fallback;
        }

        FloatingRemainingBlocksBuildCountForValidation++;
        var cluster = new Grid { Width = 380, Tag = RemainingBlocksTag, HorizontalAlignment = HorizontalAlignment.Center };
        var strip = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var values = new List<TextBlock>();
        foreach (var pair in pairs)
        {
            var group = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 8, 0) };
            var value = new TextBlock
            {
                Text = pair.Value,
                TextAlignment = TextAlignment.Center,
                FontSize = (double)FindResource("FloatingClockFontSize"),
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            value.SetResourceReference(TextBlock.FontFamilyProperty, "NumeralFontFamily");
            value.SetResourceReference(TextBlock.ForegroundProperty, pair.Unit == "秒" ? "FloatingClockSecondsBrush" : "FloatingClockInkBrush");
            Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
            values.Add(value);
            value.SetResourceReference(TextBlock.FontSizeProperty, "CoastValueSize");
            var box = new Border { Height = 74, Child = value };
            box.SetResourceReference(WidthProperty, "CoastValueWidth");
            group.Children.Add(box);
            var unit = new TextBlock
            {
                Text = pair.Unit,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(1, 0, 0, 18),
                FontSize = (double)FindResource("TypeBodyFontSize"),
                FontWeight = FontWeights.SemiBold
            };
            unit.SetResourceReference(TextBlock.ForegroundProperty, "FloatingClockInkBrush");
            unit.SetResourceReference(TextBlock.FontSizeProperty, "CoastUnitSize");
            unit.SetResourceReference(VerticalAlignmentProperty, "CoastUnitAlignment");
            unit.SetResourceReference(MarginProperty, "CoastUnitMargin");
            group.Children.Add(unit);
            strip.Children.Add(group);
        }
        cluster.Children.Add(strip);
        AutomationProperties.SetName(cluster, remaining);
        return new RenderedRemainingBlocks(cluster, values, RemainingPair.ShapeKey(pairs, remaining), VisualTreeHelper.GetDpi(this).PixelsPerDip, remaining);
    }
}
