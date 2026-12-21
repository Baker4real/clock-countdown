using System.Globalization;
using System.IO;
using System.Windows.Automation.Peers;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
    private readonly CoastLayer _seasonLayer = CreateSeasonLayer();
    private readonly Dictionary<string, BitmapImage?> _seasonCache = new(StringComparer.Ordinal);
    private double _coastScale;
    private bool _coastLoaded;
    private string? _coastSeason;
    private bool _seasonLoaded = true;
    private bool _coastReady => _coastLoaded && _seasonLoaded;
    private bool _workday;
    private bool _personal;
    private bool _notes;
    private bool _coast => true;
    private bool _recovery => SettingsRecoveryCompletedStatus.Visibility == Visibility.Visible;
    private bool _compact => (_workday || _personal) && !_panorama && !_recovery;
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

    private static CoastLayer CreateSeasonLayer()
    {
        var layer = new CoastLayer { Width = 480, Height = 112, Visibility = Visibility.Collapsed };
        Canvas.SetLeft(layer, 20);
        Canvas.SetTop(layer, 188);
        return layer;
    }

    private void LoadCoast(double scale)
    {
        if (!_assetsLoaded || !_coast) return;
        if (_coastScale != scale)
        {
            _coastScale = scale;
            _coastLoaded = true;
            _seasonCache.Clear();
            foreach (var (layer, part) in new[] { (DuskBay, "bay"), (DuskTram, "tram"), (DuskCloud, "cinnamoroll"),
                         (DuskFlowers, "mymelody"), (DuskStation, "kuromi"), (DuskPetals, "petals") })
            {
                layer.Source = LoadCoastImage(part, layer.Width, scale);
                if (layer.Source is null) _coastLoaded = false;
            }
            if (_coastLoaded && DuskBay.Source is BitmapSource bay)
                (DawnLight.Fill, PinkLight.Fill) = FloatingCoastLight.FromBay(bay);
            else
                DawnLight.Fill = PinkLight.Fill = null;
        }
        LoadSeasonOverlay(scale);
    }

    private BitmapImage? LoadCoastImage(string part, double widthDip, double scale)
    {
        var path = Path.Combine(_assetRoot, "assets", "floating-plush", $"dusk-{part}.png");
        BitmapImage? source = null;
        try
        {
            source = MainWindow.LoadImage(path, (int)Math.Ceiling(widthDip * scale));
        }
        catch (Exception ex) when (ex is IOException or FileFormatException or NotSupportedException or UnauthorizedAccessException)
        {
            source = null;
        }
        if (source is null) _diagnostics?.Warning($"FloatingCoastAssetMissing-{part}");
        return source;
    }

    private void LoadSeasonOverlay(double scale)
    {
        if (_coastSeason is not { } season)
        {
            _seasonLayer.Source = null;
            _seasonLoaded = true;
            return;
        }
        if (!_seasonCache.TryGetValue(season, out var image))
        {
            image = LoadCoastImage(season, _seasonLayer.Width, scale);
            _seasonCache[season] = image;
        }
        _seasonLayer.Source = image;
        _seasonLoaded = image is not null;
    }

    private void SyncSeasonLayer(bool scenery)
    {
        if (scenery && _seasonLayer.Source is not null)
        {
            _seasonLayer.Visibility = Visibility.Visible;
            if (!FloatingDayRasterScene.Children.Contains(_seasonLayer))
                FloatingDayRasterScene.Children.Insert(FloatingDayRasterScene.Children.IndexOf(DuskTram), _seasonLayer);
            return;
        }
        _seasonLayer.Visibility = Visibility.Collapsed;
        FloatingDayRasterScene.Children.Remove(_seasonLayer);
    }

    private void ApplyCoastScene(bool contrast, double scale)
    {
        if (!contrast) LoadCoast(scale);
        var show = _coastReady && !contrast;
        var scenery = show && !_recovery;
        var compactScenery = scenery && !_panorama;
        DayMascotsImage.Visibility = DayHeaderImage.Visibility = DayOuterShellImage.Visibility = Visibility.Collapsed;
        DuskCloud.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        DawnLight.Visibility = PinkLight.Visibility = DuskBay.Visibility =
            DuskFlowers.Visibility = DuskStation.Visibility = DuskPetals.Visibility =
            scenery ? Visibility.Visible : Visibility.Collapsed;
        SyncSeasonLayer(scenery);
        DuskTram.Visibility = scenery && _panorama ? Visibility.Visible : Visibility.Collapsed;
        Panel.SetZIndex(FloatingPlushScene, compactScenery ? 1 : 3);
        Panel.SetZIndex(TaskCard, compactScenery ? 2 : 1);
        FloatingThemeBackdrop.Margin = !_coast ? new Thickness(27, 54, 32, 26) :
            contrast ? new Thickness(14) : new Thickness(15, 43, 15, 14);
        FloatingThemeBackdrop.Background = contrast ? ThemeBrush("CanvasBrush") :
            _coast && !scenery ? ThemeBrush("FloatingDuskSurfaceBrush") : Brushes.Transparent;
        TaskWrap.Background = _coast && contrast ? ThemeBrush("CanvasBrush") : Brushes.Transparent;
        FloatingHeaderSurface.BorderBrush = contrast && !_coast ? ThemeBrush("ControlBorderBrush") : Brushes.Transparent;
        TaskCard.BorderBrush = contrast && !_coast ? ThemeBrush("ControlBorderBrush") : Brushes.Transparent;
    }

    private void SetClockLayout(FloatingCountdownView? view, DateTimeOffset nowUtc)
    {
        _notes = view is null && _workspace == WorkspaceKind.Notes;
        _coastSeason = view is null && !_notes ? null : FloatingCoastSeason.OverlayAt(nowUtc);
        _workday = view?.ShowsWorkdayCompletion == true || view?.Rows.FirstOrDefault()?.Kind == FloatingCountdownRowKind.WorkdayEnd;
        _personal = !_workday && view?.Rows.FirstOrDefault() is { IsPrimary: true, Kind: FloatingCountdownRowKind.Countdown };
        _panorama = view is not null &&
            view.Rows.Count + (view.ShowsWorkdayCompletion ? 1 : 0) <= 2 &&
            SettingsRecoveryCompletedStatus.Visibility != Visibility.Visible;
        _clock = null;
        ArrangeClockScene();
    }

    private void UpdateCoastTime(DateTimeOffset nowUtc, CountdownPreferences preferences, FloatingCountdownView? view)
    {
        if (!_coast || _recovery) return;
        var season = FloatingCoastSeason.OverlayAt(nowUtc);
        if (!string.Equals(_coastSeason, season, StringComparison.Ordinal))
        {
            _coastSeason = season;
            ApplyCoastScene(ApplicationTheme.HighContrastEnabled, VisualTreeHelper.GetDpi(this).DpiScaleX);
        }
        var elapsed = ChinaStandardTime.ToBeijingTime(nowUtc).TimeOfDay - preferences.WorkStart;
        var duration = preferences.WorkEnd - preferences.WorkStart;
        // 光照只看设定工时，以整分钟混合。80% 以后直接露出原始暮色。
        var phase = Math.Clamp(Math.Floor(elapsed.TotalMinutes) / duration.TotalMinutes, 0, .8);
        var dawn = phase < .5 ? 1d : 0d;
        var pink = phase < .5 ? phase * 2 : Math.Min(1, (.8 - phase) / .3);
        if (DawnLight.Opacity != dawn) DawnLight.Opacity = dawn;
        if (PinkLight.Opacity != pink) PinkLight.Opacity = pink;
        if (!_panorama || view is null) return;

        // 从左侧电杆至站房。仅投影中真实存在的系统项可以带动车身。
        var progress = Math.Clamp(elapsed / duration, 0, 1);
        var left = view.ShowsWorkdayCompletion ? 222 : _workday ? 126 + 96 * progress : 206;
        // 向下量化到 1/8 DIP，避免提前到站，也不为每个 250ms tick 失效整幅场景。
        var offset = Math.Floor((left - 206) * 8) / 8;
        if (TramOffset.X != offset) TramOffset.X = offset;
    }

    private void ArrangeClockScene()
    {
        var contrast = ApplicationTheme.HighContrastEnabled;
        ApplyCoastScene(contrast, VisualTreeHelper.GetDpi(this).DpiScaleX);
        FloatingTitle.Margin = _coast ? new Thickness(12, 0, 0, 0) : new Thickness(16, 0, 0, 0);
        FloatingTitle.SetResourceReference(TextBlock.ForegroundProperty, _coast ? "FloatingClockInkBrush" : "FloatingHeaderTextBrush");
        FloatingHeaderSegmentTrack.SetResourceReference(Border.BackgroundProperty, _coast ? "FloatingDuskSurfaceBrush" : "CardAltBrush");
        FloatingHeaderSegmentTrack.SetResourceReference(Border.BorderBrushProperty,
            _coast && (_workday || !contrast) ? "FloatingDuskSurfaceBrush" : "WhisperBorderBrush");
        MinimizeToTrayButton.Margin = new Thickness(_coast ? 20 : 3, 0, 0, 0);
        var header = FloatingHeaderGrid.Resources;
        header["FloatingHeaderDangerBrush"] = ThemeBrush(_coast ? "FloatingClockInkBrush" : "FloatingDayHeaderDangerBrush");
        header["FloatingHeaderTextBrush"] = ThemeBrush(_coast ? "FloatingClockInkBrush" : "FloatingDayHeaderTextBrush");
        header["FloatingHeaderHoverBrush"] = ThemeBrush(_coast ? "LavenderMistBrush" : "FloatingDayHeaderHoverBrush");
        header["ActiveHoverBrush"] = ThemeBrush(_coast ? "PlatformIndigoBrush" : "ActiveHoverBrush");
        header["ActiveBrush"] = ThemeBrush(_coast ? "EnamelBaseBrush" : "ActiveBrush");
        header["MainActionFocusBrush"] = ThemeBrush(_coast ? "EnamelBaseBrush" : "MainActionFocusBrush");
        header["FloatingTabFocusMargin"] = new Thickness(_coast ? -1 : 0);
        var tabStyle = _coast ? "DuskHeaderSegmentButton" : "FloatingHeaderSegmentButton";
        FloatingCountdownsButton.SetResourceReference(StyleProperty, tabStyle);
        FloatingNotesButton.SetResourceReference(StyleProperty, tabStyle);
        CoastReflection.Visibility = contrast || !_coast ? Visibility.Collapsed : Visibility.Visible;
        CoastIndicator.SetResourceReference(Border.BackgroundProperty, _coast ? "FloatingEnamelBrush" : "FloatingHeaderSelectedBrush");
        TaskCard.Margin = !_coast ? new Thickness(45, 72, 47, 43)
            : contrast ? new Thickness(24, 23, 29, 22) : new Thickness(29, 62, 34, 24);
        FloatingHeaderSurface.Height = _coast ? 42 : 62;
        FloatingHeaderSurface.Padding = _coast ? new Thickness(0, 0, 7, 0) : new Thickness(12, 8, 16.5, 8);
        FloatingBodyScroller.Margin = _notes
            ? (contrast ? new Thickness(94, 0, 82, 0) : new Thickness(89, 0, 77, 0))
            : new Thickness(0);
        FloatingNoteSearchSlot.Margin = _notes
            ? (contrast ? new Thickness(94, 8, 94, 0) : new Thickness(89, 8, 89, 0))
            : new Thickness(8, 8, 76, 0);
        SettingsRecoveryCompletedStatus.Margin = _notes ? new Thickness(0, 6, 0, 0) : new Thickness(12, 10, 12, 0);
        FloatingRows.Margin = _notes ? new Thickness(0, 6, 0, 0) : _coast ? new Thickness(11, 0, 11, 0) : new Thickness(9, 13, 10, 0);
        PlaceFloatingStatusLine(_notes);
        FloatingStatusLine.MinHeight = !_coast ? 0 : contrast ? 34 : _compact ? 28 : _notes ? 26 : 24;
        var duskScroll = (_compact || (_notes && !_recovery)) && !contrast;
        FloatingBodyScroller.Resources["CoastScrollTrackBrush"] = duskScroll
            ? ThemeBrush("FloatingDuskSurfaceBrush") : Brushes.Transparent;
        FloatingBodyScroller.Resources["CoastScrollThumbAlignment"] = duskScroll
            ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        FloatingIncomeFocusRing.HorizontalAlignment = _notes ? HorizontalAlignment.Center : _coast ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        FloatingIncomeFocusRing.Width = _coast ? 166 : double.NaN;
        FloatingIncome.Margin = _coast && contrast && !_notes ? new Thickness(10, 0, 0, 0) : new Thickness();
        FloatingStatusLine.Resources["ActiveBrush"] = ThemeBrush(_coast ? "EnamelBaseBrush" : "ActiveBrush");
        if (_notes && !contrast)
        {
            var commands = FloatingCommandButtons.Resources;
            commands["PinkAccentStrongBrush"] = ThemeBrush("EnamelBaseBrush");
            commands["SecondaryCapsuleBrush"] = ThemeBrush("LavenderMistBrush");
            commands["SecondaryCapsuleBorderBrush"] = ThemeBrush("FloatingCoastRuleBrush");
            commands["SecondaryCapsuleHoverBrush"] = ThemeBrush("FloatingDuskSurfaceBrush");
            commands["SecondaryCapsuleHoverBorderBrush"] = ThemeBrush("PlatformIndigoBrush");
            commands["SecondaryCapsulePressedBrush"] = ThemeBrush("MainCoastTintBrush");
            commands["InkBrush"] = ThemeBrush("DuskInkBrush");
            commands["MainActionFocusBrush"] = ThemeBrush("EnamelBaseBrush");
            commands["ActiveBrush"] = ThemeBrush("EnamelBaseBrush");
        }
        else
        {
            FloatingCommandButtons.Resources.Clear();
        }
        ApplyNotesSearchAndRowsPalette(_notes && !contrast, contrast);
        ArrangeNotesCommandAreaLayout();
        if (_workday || _personal)
        {
            var compactDay = _compact && !contrast;
            Resources["CoastValueSize"] = contrast ? 40d : FindResource("FloatingClockFontSize");
            Resources["CoastUnitSize"] = contrast ? 36d : FindResource("TypeBodyFontSize");
            Resources["CoastUnitMargin"] = new Thickness(1, 0, 0, contrast ? 0 : compactDay ? 15 : 18);
            Resources["CoastUnitAlignment"] = contrast ? VerticalAlignment.Center : VerticalAlignment.Bottom;
            Resources["CoastValueWidth"] = contrast ? 56d : 76d;
            Resources["CoastClockInset"] = new Thickness(0, contrast ? 36 : 0, 0, 0);
            Resources["CoastClockRule"] = contrast ? Visibility.Visible : Visibility.Collapsed;
            Resources["CoastListDeco"] = contrast ? Visibility.Collapsed : Visibility.Visible;
            Resources["CoastSecondaryMapVis"] = _panorama && !contrast ? Visibility.Visible : Visibility.Collapsed;
            Resources["CoastSecondaryWidth"] = compactDay ? 306d : double.NaN;
            Resources["CoastSecondaryAlignment"] = compactDay ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            Resources["CoastSecondaryMargin"] = compactDay ? new Thickness(50, 0, 0, 0) : new Thickness();
            Resources["CoastSecondarySurfaceMargin"] = compactDay ? new Thickness(0, 1, 0, 1) : new Thickness(-5, 1, -5, 1);
            Resources["CoastSecondaryRemainingMargin"] = compactDay ? new Thickness(0, 0, 4, 0) : new Thickness();
            Resources["CoastNameInset"] = new Thickness(contrast ? 0 : compactDay ? 8 : 31, 0, compactDay ? 4 : 8, 0);
            Resources["CoastRowHeight"] = contrast ? 48d : 39d;
        }
        FloatingStatusLine.VerticalAlignment = VerticalAlignment.Center;
        FloatingIncome.VerticalAlignment = _coast ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        FloatingIncome.RenderTransform = _coast ? Transform.Identity : new TranslateTransform(2, 3);
        FloatingEncouragement.RenderTransform = _coast ? Transform.Identity : new TranslateTransform(2, 3);
        FloatingEncouragement.HorizontalAlignment = _coast ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        FloatingEncouragement.VerticalAlignment = _coast ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        ArrangeCoastFooter();
        if (_clock is not null) _clock.Height = ClockHeight;
        UpdateCompactViewport();
        UpdateFloatingBodyScrollBarPlacement();
    }

    private double ClockHeight => ApplicationTheme.HighContrastEnabled ? 145
        : _panorama ? (FloatingIncome.Text == FloatingBottomStatus.CalendarUnavailableText ? 191 : 193)
        : _compact ? 91 : 105;

    private void ArrangeCoastFooter()
    {
        var contrast = ApplicationTheme.HighContrastEnabled;
        var unavailable = FloatingIncome.Text == FloatingBottomStatus.CalendarUnavailableText;
        var arrival = _workdayCompletionIncome is not null;
        var filterSummaryVisible = FloatingFilterSummaryClearButton.Visibility == Visibility.Visible;
        FloatingRows.MinHeight = contrast ? 0 : _panorama ? (unavailable ? 230 : 193) : _compact ? 230 : 0;
        CoastSignature.Visibility = _workday && !contrast && FloatingIncome.IsInvokable && !filterSummaryVisible ? Visibility.Visible : Visibility.Collapsed;
        FloatingFilterSummaryText.MaxWidth = unavailable ? 56 : 136;
        if (contrast)
        {
            FloatingFilterSummaryClearButton.BorderBrush = ThemeBrush("ControlBorderBrush");
        }
        else
        {
            FloatingFilterSummaryClearButton.ClearValue(Button.BorderBrushProperty);
        }
        FloatingStatusLine.Margin = !_coast ? new Thickness(12, 10, 0, 29)
            : _notes ? new Thickness(11, contrast ? 4 : 0, 11, 2)
            : contrast ? new Thickness(11, 13, 11, 2)
            : new Thickness(11, 0, 11, unavailable ? 0 : 2);
        FloatingEncouragement.FontWeight = _coast && !arrival ? FontWeights.SemiBold : FontWeights.Normal;
        FloatingEncouragement.FontSize = (double)FindResource(_coast && !arrival ? "WorkdayCompletionBadgeFontSize" : "TypeCaptionFontSize");
        FloatingEncouragement.HorizontalAlignment = filterSummaryVisible
            ? HorizontalAlignment.Left
            : _coast ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        FloatingEncouragement.TextTrimming = filterSummaryVisible
            ? TextTrimming.CharacterEllipsis
            : TextTrimming.None;
        FloatingIncome.HorizontalAlignment = filterSummaryVisible
            ? HorizontalAlignment.Left
            : unavailable || _notes ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        FloatingIncomeFocusRing.HorizontalAlignment = filterSummaryVisible
            ? HorizontalAlignment.Left
            : _notes ? HorizontalAlignment.Center : _coast ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        // 两条个人目标时从读数与次项之间回收 2 DIP，不压低状态字号或挤占前景。
        var primaryHeight = _panorama && !contrast ? unavailable ? 191d : 193d : 0d;
        if (!Equals(Resources["CoastPrimaryHeight"], primaryHeight)) Resources["CoastPrimaryHeight"] = primaryHeight;
        if (_clock is not null) _clock.Height = ClockHeight;
    }

    private void PlaceFloatingStatusLine(bool fixedAtBottom)
    {
        Panel target = fixedAtBottom ? FloatingNotesStatusHost : FloatingBodyContentStack;
        if (!ReferenceEquals(FloatingStatusLine.Parent, target))
        {
            var restoreIncomeFocus = FloatingIncome.IsKeyboardFocused;
            if (FloatingStatusLine.Parent is Panel current)
            {
                current.Children.Remove(FloatingStatusLine);
            }

            target.Children.Add(FloatingStatusLine);
            if (restoreIncomeFocus)
            {
                Keyboard.Focus(FloatingIncome);
            }
        }

        FloatingNotesStatusHost.Visibility = fixedAtBottom ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyNotesDuskScopeBrushes(ResourceDictionary scope)
    {
        // #388/#399：便签页搜索与快速新增作用域统一接入暮蓝/珠光语义；
        // 显式保留 CanvasBrush、ControlBorderBrush、OverlaySurfaceBrush、OverlayBorderBrush、
        // MainActionFocusBrush 与 DangerBrush 以维持跨窗共享浮层/色块/焦点/错误边界契约，
        // 高对比与切回倒计时页时恢复应用原色。
        scope["InputSlotBrush"] = ThemeBrush("PearlBrush");
        scope["InputSlotBorderBrush"] = ThemeBrush("MainCoastFieldBrush");
        scope["InputSlotHoverBorderBrush"] = ThemeBrush("EnamelTopBrush");
        scope["InkBrush"] = ThemeBrush("DuskInkBrush");
        scope["BodyBrush"] = ThemeBrush("DuskInkBrush");
        scope["MutedBrush"] = ThemeBrush("MainCoastMutedBrush");
        scope["PeachLineBrush"] = ThemeBrush("FloatingCoastRuleBrush");
        scope["SecondaryCapsuleBrush"] = ThemeBrush("LavenderMistBrush");
        scope["SecondaryCapsuleBorderBrush"] = ThemeBrush("FloatingCoastRuleBrush");
        scope["SecondaryCapsuleHoverBrush"] = ThemeBrush("FloatingDuskSurfaceBrush");
        scope["SecondaryCapsuleHoverBorderBrush"] = ThemeBrush("PlatformIndigoBrush");
        scope["SecondaryCapsulePressedBrush"] = ThemeBrush("MainCoastTintBrush");
        scope["OverlayHoverBrush"] = ThemeBrush("LavenderMistBrush");
        scope["ActiveBrush"] = ThemeBrush("EnamelBaseBrush");
        scope["ActiveHoverBrush"] = ThemeBrush("PlatformIndigoBrush");
        scope["SegmentSelectedBrush"] = ThemeBrush("LavenderMistBrush");
        scope["SegmentSelectedForegroundBrush"] = ThemeBrush("DuskInkBrush");
    }

    private void ApplyNotesSearchAndRowsPalette(bool duskNotes, bool contrast)
    {
        if (duskNotes)
        {
            foreach (var scope in QuickAddThemeResourceScopes())
            {
                ApplyNotesDuskScopeBrushes(scope);
            }

            if (PickerTemplateParts.GetCalendar(FloatingNoteDate) is { } calendar)
            {
                calendar.Resources["MainActionBrush"] = ThemeBrush("EnamelBaseBrush");
            }

            FloatingNoteEntry.Background = ThemeBrush("PearlBrush");
            FloatingNoteEntry.BorderBrush = ThemeBrush("FloatingCoastRuleBrush");
            FloatingQuickAddTopShell.Background = ThemeBrush("PearlBrush");
            FloatingQuickAddShortMarker.Background = ThemeBrush("EnamelBaseBrush");
            FloatingNoteActionRow.Background = ThemeBrush("PearlBrush");
            FloatingNoteActionRow.BorderBrush = ThemeBrush("FloatingCoastRuleBrush");

            var noteFields = FloatingNoteFields.Resources;
            noteFields["FloatingNoteInputTextBrush"] = ThemeBrush("DuskInkBrush");
            noteFields["FloatingMutedBrush"] = ThemeBrush("MainCoastMutedBrush");
            noteFields["FloatingErrorBrush"] = ThemeBrush("DangerBrush");

            var addPrimary = FloatingAddNote.Resources;
            addPrimary["MainActionGradientBrush"] = ThemeBrush("FloatingEnamelBrush");
            addPrimary["MainActionBrush"] = ThemeBrush("EnamelBaseBrush");
            addPrimary["MainActionHoverGradientBrush"] = ThemeBrush("EnamelTopBrush");
            addPrimary["MainActionHoverBrush"] = ThemeBrush("PlatformIndigoBrush");
            addPrimary["MainActionPressedBrush"] = ThemeBrush("MainEnamelFootBrush");
            addPrimary["MainActionFocusBrush"] = ThemeBrush("EnamelBaseBrush");
            addPrimary["ActiveBrush"] = ThemeBrush("EnamelBaseBrush");

            FloatingNotesCommandScroller.Resources["FloatingMutedBrush"] = ThemeBrush("MainCoastMutedBrush");

            var inputRow = FloatingNoteSearchInputRow.Resources;
            inputRow["FloatingNoteInputTextBrush"] = ThemeBrush("DuskInkBrush");
            inputRow["FloatingMutedBrush"] = ThemeBrush("MainCoastMutedBrush");

            var clearBtn = FloatingNoteSearchClear.Resources;
            clearBtn["InkBrush"] = ThemeBrush("DuskInkBrush");
            clearBtn["SecondaryCapsuleHoverBrush"] = ThemeBrush("LavenderMistBrush");
            clearBtn["SecondaryCapsuleHoverBorderBrush"] = ThemeBrush("FloatingCoastRuleBrush");
            clearBtn["SecondaryCapsulePressedBrush"] = ThemeBrush("MainCoastTintBrush");

            var hintResources = FloatingNoteSearchHint.Resources;
            hintResources["SecondaryCapsuleBrush"] = ThemeBrush("PearlBrush");
            hintResources["SecondaryCapsuleBorderBrush"] = ThemeBrush("FloatingCoastRuleBrush");
            hintResources["SecondaryCapsuleHoverBrush"] = ThemeBrush("LavenderMistBrush");
            hintResources["SecondaryCapsuleHoverBorderBrush"] = ThemeBrush("PlatformIndigoBrush");
            hintResources["SecondaryCapsulePressedBrush"] = ThemeBrush("MainCoastTintBrush");
            hintResources["InkBrush"] = ThemeBrush("DuskInkBrush");
            hintResources["ActiveBrush"] = ThemeBrush("EnamelBaseBrush");
            hintResources["MainActionFocusBrush"] = ThemeBrush("EnamelBaseBrush");

            var rowsResources = FloatingRows.Resources;
            rowsResources["ActiveBrush"] = ThemeBrush("EnamelBaseBrush");
            rowsResources["ActiveHoverBrush"] = ThemeBrush("PlatformIndigoBrush");
            rowsResources["FloatingHeaderHoverBrush"] = ThemeBrush("LavenderMistBrush");
            rowsResources["SecondaryCapsuleBrush"] = ThemeBrush("PearlBrush");
            rowsResources["SecondaryCapsuleBorderBrush"] = ThemeBrush("FloatingCoastRuleBrush");
            rowsResources["SecondaryCapsuleHoverBrush"] = ThemeBrush("LavenderMistBrush");
            rowsResources["SecondaryCapsuleHoverBorderBrush"] = ThemeBrush("PlatformIndigoBrush");
            rowsResources["SecondaryCapsulePressedBrush"] = ThemeBrush("MainCoastTintBrush");
            rowsResources["InkBrush"] = ThemeBrush("DuskInkBrush");
            rowsResources["MainActionFocusBrush"] = ThemeBrush("EnamelBaseBrush");
            rowsResources["FloatingNoteMatchBackgroundBrush"] = ThemeBrush("SunsetGoldBrush");
            rowsResources["FloatingNoteMatchForegroundBrush"] = ThemeBrush("DuskInkBrush");
        }
        else
        {
            if (_activeTheme is { } theme)
            {
                ApplyQuickAddThemeResources(theme);
            }

            if (PickerTemplateParts.GetCalendar(FloatingNoteDate) is { } calendar)
            {
                calendar.Resources.Remove("MainActionBrush");
            }

            var borderKey = _activeTheme?.BorderBrushKey ?? "FloatingDayBorderBrush";
            FloatingNoteEntry.Background = ThemeBrush("PanelBrush");
            FloatingNoteEntry.BorderBrush = ThemeBrush(borderKey);
            FloatingQuickAddTopShell.Background = ThemeBrush("PanelBrush");
            FloatingQuickAddShortMarker.Background = ThemeBrush("FloatingHeaderDangerBrush");
            FloatingNoteActionRow.Background = ThemeBrush("PanelBrush");
            FloatingNoteActionRow.BorderBrush = ThemeBrush(borderKey);

            FloatingNoteFields.Resources.Clear();
            FloatingAddNote.Resources.Clear();
            FloatingNotesCommandScroller.Resources.Remove("FloatingMutedBrush");

            FloatingNoteSearchInputRow.Resources.Clear();
            FloatingNoteSearchClear.Resources.Clear();
            FloatingNoteSearchHint.Resources.Clear();
            FloatingRows.Resources.Clear();
            FloatingRows.Resources["FloatingNoteMatchBackgroundBrush"] =
                ApplicationThemeBrush(contrast ? "MainActionBrush" : "SunsetGoldBrush");
            FloatingRows.Resources["FloatingNoteMatchForegroundBrush"] =
                ApplicationThemeBrush(contrast ? "MainActionTextBrush" : "DuskInkBrush");
        }

        UpdateSearchActiveSlotBrush();
    }

    private void ArrangeNotesCommandAreaLayout()
    {
        var contrast = ApplicationTheme.HighContrastEnabled;
        if (_quickAddExpanded)
        {
            FloatingNotesUndoRow.Height = GridLength.Auto;
            // #407（4A）：319 DIP 快速新增卡片与 x=124..396 便签纸面及顶部胶囊严格同轴居中（x=100.5..419.5，中心 260）。
            var entryLeft = contrast ? 70.5d : 65.5d;
            FloatingNoteEntry.Margin = new Thickness(entryLeft, 0, 0, 0);
            FloatingNotesCommandBar.Margin = new Thickness(
                entryLeft,
                0,
                0,
                FloatingNoteEntry.BorderThickness.Bottom + FloatingNoteActionRow.Padding.Bottom);
            FloatingNotesCommandBar.HorizontalAlignment = HorizontalAlignment.Left;
            FloatingNotesCommandBar.Width =
                FloatingNoteEntry.Width - FloatingNoteEntry.BorderThickness.Right - FloatingNoteActionRow.Padding.Right;
            FloatingCommandButtons.HorizontalAlignment = HorizontalAlignment.Right;
            var undoRight = entryLeft + 5d;
            FloatingDeleteUndoLine.Margin = new Thickness(entryLeft + 39, 1, undoRight, 0);
            FloatingDeleteUndoLine.Background = Brushes.Transparent;
            FloatingNotesDecoRow.Visibility = Visibility.Collapsed;
        }
        else
        {
            var reservePetals = _notes && !contrast && !_recovery;
            FloatingNotesUndoRow.Height = reservePetals ? new GridLength(31) : GridLength.Auto;
            FloatingNotesCommandBar.Margin = reservePetals
                ? new Thickness(0, 0, 0, 2)
                : _notes ? new Thickness(0, 4, 0, 4) : new Thickness(9, 4, 0, 6);
            FloatingNotesCommandBar.HorizontalAlignment = HorizontalAlignment.Stretch;
            FloatingNotesCommandBar.Width = double.NaN;
            FloatingCommandButtons.HorizontalAlignment = HorizontalAlignment.Center;
            FloatingDeleteUndoLine.Margin = _notes
                ? new Thickness(contrast ? 94 : 89, 2, contrast ? 94 : 89, 0)
                : new Thickness(9, 0, 0, 0);
            FloatingDeleteUndoLine.Background =
                reservePetals && FloatingDeleteUndoLine.Visibility == Visibility.Visible
                    ? ThemeBrush("FloatingDuskSurfaceBrush")
                    : Brushes.Transparent;
            FloatingNotesDecoRow.Visibility = _coast || contrast ? Visibility.Collapsed : Visibility.Visible;
        }

        FloatingDeleteUndoText.Padding = !_quickAddExpanded && _notes && !contrast && !_recovery
            ? new Thickness(8, 0, 0, 0)
            : new Thickness(0);
        FloatingDeleteUndoText.SetResourceReference(
            TextBlock.ForegroundProperty,
            _notes && !contrast ? "DuskInkBrush" : "FloatingMutedBrush");
    }

    private Border BuildCoastTarget(FloatingCountdownRow row)
    {
        var layout = new Grid { MinHeight = 39 };
        UiAccessibility.Name(layout, CountdownRowAccessibleName(row));
        layout.ColumnDefinitions.Add(new ColumnDefinition());
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var map = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M1,4 L7,1 13,4 19,1 19,15 13,18 7,15 1,18 Z M7,1 V15 M13,4 V18"),
            Width = 20, Height = 19, StrokeThickness = 1.4, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center
        };
        map.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "PlatformIndigoBrush");
        var name = new TextBlock
        {
            Margin = new Thickness(31, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            FontSize = (double)FindResource("TypeBodyFontSize"), FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = row.Name
        };
        ColorEmojiText.SetText(name, row.Name);
        name.SetResourceReference(TextBlock.ForegroundProperty, "FloatingClockInkBrush");
        var remaining = BuildRemainingBlocks(row.Remaining, isPrimary: false, coast: true);
        _countdownRemainingBlocks[row.Key] = remaining;
        remaining.Element.SetResourceReference(MarginProperty, "CoastSecondaryRemainingMargin");
        Grid.SetColumn(remaining.Element, 1);
        var line = new Border { Height = 1, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Bottom };
        line.SetResourceReference(Border.BackgroundProperty, "FloatingCoastRuleBrush");
        Grid.SetColumnSpan(line, 2);
        layout.SetResourceReference(MinHeightProperty, "CoastRowHeight");
        name.SetResourceReference(MarginProperty, "CoastNameInset");
        if (_personal || _compact)
        {
            var surface = new Border { IsHitTestVisible = false };
            surface.SetResourceReference(MarginProperty, "CoastSecondarySurfaceMargin");
            Grid.SetColumnSpan(surface, 2);
            ApplicationTheme.ApplyFloatingVectorCardSurface(surface);
            layout.Children.Add(surface);
        }
        else
        {
            line.SetResourceReference(VisibilityProperty, "CoastListDeco");
            layout.Children.Add(line);
        }
        map.SetResourceReference(VisibilityProperty, "CoastSecondaryMapVis");
        layout.Children.Add(map);
        layout.Children.Add(name);
        layout.Children.Add(remaining.Element);
        var card = new Border { Child = layout };
        card.SetResourceReference(WidthProperty, "CoastSecondaryWidth");
        card.SetResourceReference(HorizontalAlignmentProperty, "CoastSecondaryAlignment");
        card.SetResourceReference(MarginProperty, "CoastSecondaryMargin");
        return card;
    }

    private Border BuildClock(FloatingCountdownRow row)
    {
        var clock = new Grid { Height = ClockHeight };
        var scene = new Grid();
        scene.SetResourceReference(MarginProperty, "CoastClockInset");
        clock.Children.Add(scene);
        var rule = new Border { Height = 2, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
        rule.SetResourceReference(Border.BackgroundProperty, "FloatingClockInkBrush");
        rule.SetResourceReference(VisibilityProperty, "CoastClockRule");
        clock.Children.Add(rule);
        scene.RowDefinitions.Add(new RowDefinition { Height = new GridLength(_compact && !ApplicationTheme.HighContrastEnabled ? 23 : 25) });
        scene.RowDefinitions.Add(new RowDefinition());
        UiAccessibility.Name(clock, CountdownRowAccessibleName(row));
        var heading = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var deadline = CountdownRowDeadline(row);
        foreach (var part in new[] { row.Name, " · ", deadline })
        {
            var isTitlePart = heading.Children.Count == 0;
            var label = new TextBlock
            {
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = (double)FindResource("TypeBodyFontSize"),
                FontWeight = FontWeights.SemiBold
            };
            if (isTitlePart)
            {
                ColorEmojiText.SetText(label, part);
            }
            else
            {
                label.Text = part;
            }
            if (_personal && isTitlePart)
            {
                label.MaxWidth = 210;
                label.TextTrimming = TextTrimming.CharacterEllipsis;
                label.ToolTip = row.Name;
            }
            if (heading.Children.Count == 2) label.Padding = new Thickness(0, 0, 3, 0);
            Typography.SetNumeralAlignment(label, FontNumeralAlignment.Tabular);
            label.SetResourceReference(TextBlock.ForegroundProperty, "FloatingClockInkBrush");
            heading.Children.Add(label);
        }
        scene.Children.Add(heading);
        var host = new Grid { VerticalAlignment = VerticalAlignment.Top };
        if (_personal && !_recovery)
        {
            // 四单位的秒列比工作日更靠近深色云层。柔光只托住读数，向边缘渐隐。
            var pearl = (Color)FindResource("PearlColor");
            var light = new RadialGradientBrush
            {
                RadiusX = .55, RadiusY = .63, Opacity = .58,
                GradientStops = [new GradientStop(pearl, .77),
                    new GradientStop(Color.FromArgb(0, pearl.R, pearl.G, pearl.B), 1)]
            };
            light.Freeze();
            var mist = new Border
            {
                Background = light,
                IsHitTestVisible = false,
                Height = _panorama ? 102 : 78,
                Margin = new Thickness(0, _panorama ? 11 : 6, 0, 0)
            };
            mist.SetResourceReference(Border.CornerRadiusProperty, "RadiusCard");
            mist.SetResourceReference(VisibilityProperty, "CoastListDeco");
            mist.VerticalAlignment = VerticalAlignment.Top;
            clock.Children.Insert(0, mist);
        }
        Grid.SetRow(host, 1);
        var blocks = BuildClockReading(row.Remaining, _personal);
        host.Children.Add(blocks.Element);
        scene.Children.Add(host);
        _countdownRemainingBlocks[row.Key] = blocks;
        _countdownRowRoots[row.Key] = clock;
        _clock = clock;
        return new Border { Child = clock, Background = Brushes.Transparent };
    }

    private RenderedRemainingBlocks BuildClockReading(string remaining, bool personal)
    {
        var pairs = ParseRemainingPairs(remaining);
        if (pairs is not { Count: > 0 })
        {
            var fallback = BuildRemainingBlocks(remaining, isPrimary: true);
            fallback.Element.HorizontalAlignment = HorizontalAlignment.Center;
            if (fallback.Element is TextBlock text) text.TextAlignment = TextAlignment.Center;
            fallback.Element.SetResourceReference(TextBlock.ForegroundProperty, "FloatingClockInkBrush");
            return fallback;
        }

        FloatingRemainingBlocksBuildCountForValidation++;
        var dpi = VisualTreeHelper.GetDpi(this);
        var cluster = new Grid { Width = 380, Tag = RemainingBlocksTag, HorizontalAlignment = HorizontalAlignment.Center };
        VisualTreeHelper.SetRootDpi(cluster, dpi);
        var strip = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var values = new List<TextBlock>();
        var parts = new List<(TextBlock Value, TextBlock Unit)>();
        var compactBox = _compact && !ApplicationTheme.HighContrastEnabled;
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
            value.FontFamily = (FontFamily)FindResource("NumeralFontFamily");
            value.SetResourceReference(TextBlock.ForegroundProperty, pair.Unit == "秒" ? "FloatingClockSecondsBrush" : "FloatingClockInkBrush");
            Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
            values.Add(value);
            var box = new Border { Height = compactBox ? 68 : 74 };
            var unit = new TextBlock
            {
                Text = pair.Unit,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(1, 0, 0, compactBox ? 15 : 18),
                FontSize = (double)FindResource("TypeBodyFontSize"),
                FontWeight = FontWeights.SemiBold
            };
            unit.SetResourceReference(TextBlock.ForegroundProperty, "FloatingClockInkBrush");
            if (personal)
            {
                unit.FontFamily = (FontFamily)FindResource("UiFontFamily");
                VisualTreeHelper.SetRootDpi(value, dpi);
                VisualTreeHelper.SetRootDpi(unit, dpi);
                parts.Add((value, unit));
            }
            else
            {
                value.SetResourceReference(TextBlock.FontSizeProperty, "CoastValueSize");
                box.SetResourceReference(WidthProperty, "CoastValueWidth");
                unit.SetResourceReference(TextBlock.FontSizeProperty, "CoastUnitSize");
                unit.SetResourceReference(VerticalAlignmentProperty, "CoastUnitAlignment");
                unit.SetResourceReference(MarginProperty, "CoastUnitMargin");
            }
            box.Child = value;
            group.Children.Add(box);
            group.Children.Add(unit);
            strip.Children.Add(group);
        }
        if (personal)
        {
            VisualTreeHelper.SetRootDpi(strip, dpi);
            var fit = PersonalClockLayout.Fit(parts, cluster.Width, (double)FindResource("FloatingClockFontSize"));
            for (var index = 0; index < parts.Count; index++)
            {
                var value = parts[index].Value;
                value.FontSize = fit.FontSize;
                var box = (Border)value.Parent;
                box.Width = fit.Widths[index];
                ((StackPanel)box.Parent).Margin = new Thickness(fit.Inset, 0, fit.Inset, 0);
            }
            AutomationProperties.SetItemStatus(cluster, fit.Fits ? "KeyTextFontFloorSatisfied" : "KeyTextFontFloorExceeded");
        }
        cluster.Children.Add(strip);
        AutomationProperties.SetName(cluster, remaining);
        return new RenderedRemainingBlocks(cluster, values, RemainingPair.ShapeKey(pairs, remaining), VisualTreeHelper.GetDpi(this).PixelsPerDip, remaining);
    }
}
