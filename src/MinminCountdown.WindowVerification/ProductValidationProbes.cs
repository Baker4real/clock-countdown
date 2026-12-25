using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;

namespace MinminCountdown.WindowVerification;

// #428：原滞留在产品窗口、标签选择器、提醒中心与托盘宿主中的验证断言、状态变异探针与
// 菜单触发器全部外迁至此，仅经公开视觉树、资源、路由输入与窄运行时 seam 观测。
internal static class ProductValidationProbes
{
    private static readonly ConditionalWeakTable<FloatingTrayController, ValidationTrayIconHost> TrayHosts = new();

    internal sealed class ValidationTrayIconHost : ITrayIconHost
    {
        private readonly TrayIconCallbacks _callbacks;
        private readonly ContextMenu _menu;
        private readonly MenuItem _openManagerItem;
        private readonly MenuItem _restoreItem;
        private readonly MenuItem _resetPositionItem;
        private readonly MenuItem _exitItem;
        private bool _visible;
        private bool _disposed;

        internal ValidationTrayIconHost(TrayIconCallbacks callbacks)
        {
            _callbacks = callbacks;
            (_menu, _openManagerItem, _restoreItem, _resetPositionItem, _exitItem) = TrayMenuFactory.Create(
                () => _callbacks.OpenManager?.Invoke(),
                _callbacks.Restore,
                () => _callbacks.ResetPosition?.Invoke(),
                _callbacks.Exit);
        }

        public bool IsVisible => !_disposed && _visible;

        public void Show()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _visible = true;
        }

        public void Hide()
        {
            if (!_disposed)
            {
                _visible = false;
            }
        }

        internal void InvokeRestore() => _restoreItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

        internal void InvokeOpenManager() => _openManagerItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

        internal void InvokeResetPosition() => _resetPositionItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

        internal void InvokeExit() => _exitItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

        internal void InvokeIconClick() => _callbacks.Restore();

        public void Dispose()
        {
            _menu.IsOpen = false;
            _visible = false;
            _disposed = true;
        }
    }

    internal static FloatingTrayController CreateTrayController(
        FloatingWindow floatingWindow,
        string iconPath,
        Func<bool>? canTransition = null,
        TrayForegroundInterop? foregroundInterop = null,
        Action? openManager = null)
    {
        ValidationTrayIconHost? createdHost = null;
        var controller = new FloatingTrayController(
            floatingWindow,
            iconPath,
            canTransition,
            foregroundInterop,
            attachShellNotifyIcon: false,
            openManager: openManager,
            trayIconFactory: callbacks =>
            {
                createdHost = new ValidationTrayIconHost(callbacks);
                return createdHost;
            });
        TrayHosts.Add(controller, createdHost ?? throw new InvalidOperationException("验证托盘宿主未创建。"));
        return controller;
    }

    private static ValidationTrayIconHost RequireTrayHost(FloatingTrayController controller) =>
        TrayHosts.TryGetValue(controller, out var host)
            ? host
            : throw new InvalidOperationException("托盘控制器未经 ProductValidationProbes.CreateTrayController 创建。");

    internal static void InvokeRestoreForValidation(this FloatingTrayController controller) =>
        RequireTrayHost(controller).InvokeRestore();

    internal static void InvokeResetPositionForValidation(this FloatingTrayController controller) =>
        RequireTrayHost(controller).InvokeResetPosition();

    internal static void InvokeExitForValidation(this FloatingTrayController controller) =>
        RequireTrayHost(controller).InvokeExit();

    internal static void InvokeOpenManagerForValidation(this FloatingTrayController controller) =>
        RequireTrayHost(controller).InvokeOpenManager();

    internal static void InvokeIconClickForValidation(this FloatingTrayController controller) =>
        RequireTrayHost(controller).InvokeIconClick();

    // --- MainWindow external validation observations ---

    internal static IReadOnlyDictionary<string, TextBlock> CountdownRemainingTexts(this MainWindow window)
    {
        var result = new Dictionary<string, TextBlock>(StringComparer.OrdinalIgnoreCase);
        foreach (var child in window.CountdownRows.Children.OfType<FrameworkElement>())
        {
            var remaining = VisualTreeLookup.VisualDescendants<TextBlock>(child)
                .FirstOrDefault(block => block.Tag is MainCountdownBlocksHost);
            if (remaining is null)
            {
                continue;
            }

            var id = VisualTreeLookup.VisualDescendants<Button>(child)
                .Select(button => button.Tag as string)
                .FirstOrDefault(tag => !string.IsNullOrEmpty(tag));
            if (id is not null)
            {
                result[id] = remaining;
            }
        }

        return result;
    }

    internal static bool CountdownRemainingLayoutMatches(this MainWindow window)
    {
        var remainingTexts = window.CountdownRemainingTexts();
        if (remainingTexts.Count == 0)
        {
            return true;
        }

        return remainingTexts.Values.All(text =>
            text.TextWrapping == TextWrapping.NoWrap &&
            text.TextTrimming == TextTrimming.None &&
            text.TextAlignment == TextAlignment.Right &&
            text.HorizontalAlignment == HorizontalAlignment.Stretch &&
            text.Typography.NumeralAlignment == FontNumeralAlignment.Tabular &&
            text.Parent is Grid grid &&
            grid.ColumnDefinitions.Count >= 2 &&
            Math.Abs(grid.ColumnDefinitions[1].Width.Value - 300) <= 0.01);
    }

    internal static bool MainNoteCompletionStyleIsScoped(this MainWindow window)
    {
        var mainBox = VisualTreeLookup.VisualDescendants<CheckBox>(window.NotesListCard)
            .FirstOrDefault(box => box.Tag is string);
        var global = Application.Current.TryFindResource(typeof(CheckBox)) as Style;
        return mainBox is null ||
            (mainBox.Style is not null &&
             !ReferenceEquals(mainBox.Style, global) &&
             Math.Abs(mainBox.ActualWidth - 30) <= 1);
    }

    internal static bool SegmentIndicatorGeometryMatches(this MainWindow window) =>
        WindowScenarioAccess.SegmentIndicatorAligned(
            window.MainWorkspaceTabHost,
            window.CurrentWorkspace == WorkspaceKind.Countdowns ? window.CountdownTab : window.NotesTab,
            window.MainWorkspaceTabIndicator) &&
        WindowScenarioAccess.SegmentIndicatorAligned(
            window.NotesSegmentHost,
            window.CompletedNotesAreCollapsed ? window.ActiveNotesSegment : window.CompletedNotesSegment,
            window.NotesSegmentIndicator);

    internal static bool VisibleSegmentIndicatorsSettledForCapture(this MainWindow window) =>
        WindowScenarioAccess.SegmentIndicatorAligned(
            window.MainWorkspaceTabHost,
            window.CurrentWorkspace == WorkspaceKind.Countdowns ? window.CountdownTab : window.NotesTab,
            window.MainWorkspaceTabIndicator,
            tolerance: 0) &&
        (window.CurrentWorkspace != WorkspaceKind.Notes ||
         WindowScenarioAccess.SegmentIndicatorAligned(
             window.NotesSegmentHost,
             window.CompletedNotesAreCollapsed ? window.ActiveNotesSegment : window.CompletedNotesSegment,
             window.NotesSegmentIndicator,
             tolerance: 0));

    internal static bool SegmentIndicatorRapidSwitchIsStable(this MainWindow window)
    {
        window.ShowWorkspaceFromPointer(WorkspaceKind.Countdowns);
        window.ShowWorkspaceFromPointer(WorkspaceKind.Notes);
        window.ShowWorkspaceFromPointer(WorkspaceKind.Countdowns);
        var workspaceStable = WindowValidationInput.WaitUntil(
            window.Dispatcher,
            () => WindowScenarioAccess.SegmentIndicatorAligned(
                window.MainWorkspaceTabHost,
                window.CountdownTab,
                window.MainWorkspaceTabIndicator));

        window.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
        WindowValidationInput.Pump(window.Dispatcher);
        window.UpdateLayout();

        window.ActiveNotesSegment.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        window.CompletedNotesSegment.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        window.ActiveNotesSegment.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var notesStable = WindowValidationInput.WaitUntil(
            window.Dispatcher,
            () => WindowScenarioAccess.SegmentIndicatorAligned(
                window.NotesSegmentHost,
                window.ActiveNotesSegment,
                window.NotesSegmentIndicator));
        return workspaceStable && notesStable;
    }

    internal static bool SegmentIndicatorReducedMotionIsImmediate() =>
        SegmentIndicator.EffectiveDuration(MotionTokens.IndicatorDuration, false) == TimeSpan.Zero;

    internal static bool HasLiveStatusRegions(this MainWindow window) =>
        AutomationProperties.GetLiveSetting(window.StatusText) == AutomationLiveSetting.Polite &&
        AutomationProperties.GetLiveSetting(window.CountdownMessage) == AutomationLiveSetting.Polite &&
        AutomationProperties.GetLiveSetting(window.NoteMessage) == AutomationLiveSetting.Polite;

    internal static bool HasAccessibleCoreControls(this MainWindow window) =>
        CoreAccessibleControls(window).All(control =>
            !string.IsNullOrWhiteSpace(AutomationProperties.GetName(control)) ||
            AutomationProperties.GetLabeledBy(control) is not null);

    private static IEnumerable<FrameworkElement> CoreAccessibleControls(MainWindow window)
    {
        yield return window.CountdownName;
        yield return window.CountdownDate;
        yield return window.CountdownTime;
        yield return window.CountdownReminderHelp;
        yield return window.CountdownReminderNoRadio;
        yield return window.CountdownReminderTimeRadio;
        yield return window.CountdownReminderCustomRadio;
        yield return window.SaveCountdownButton;
        yield return window.DisplayPrecision;
        yield return window.MonthlySalary;
        yield return window.WorkStart;
        yield return window.WorkEnd;
        yield return window.SavePreferencesButton;
        yield return window.MinimizeButton;
        yield return window.CloseButton;
        yield return window.NoteText;
        yield return window.NoteDate;
        yield return window.SaveNoteButton;
        yield return window.NoteSearch;
        yield return window.ResetCountdownOrderButton;
        yield return window.FilterButton;
        yield return window.TagManagerButton;
    }

    internal static bool HasOnDemandPanels(this MainWindow window) =>
        !window.PreferencesPopup.IsOpen &&
        !window.FilterPopup.IsOpen &&
        !window.TagManagerPopup.IsOpen &&
        !window.CountdownTags.IsPopupOpen &&
        !window.NoteTags.IsPopupOpen;

    internal static bool MainReferenceDecorationsLoaded(this MainWindow window) =>
        window.CountdownReferenceDecoration.Source is not null &&
        window.NotesReferenceDecoration.Source is not null;

    internal static bool CharacterBackgroundRemainsSubtle(this MainWindow window) =>
        window.CharacterBackgroundLayer.Visibility == Visibility.Collapsed
            ? window.MainReferenceDecorationsLoaded()
            : window.CharacterBackgroundLayer.Opacity is > 0 and <= 0.16;

    internal static double CharacterBackgroundOpacity(this MainWindow window) =>
        window.CharacterBackgroundLayer.Opacity;

    internal static bool MainReferenceDecorationsAreNonInteractive(this MainWindow window) =>
        !window.MainReferenceDecorationLayer.IsHitTestVisible &&
        !window.CountdownReferenceDecoration.IsHitTestVisible &&
        !window.NotesReferenceDecoration.IsHitTestVisible;

    internal static bool MainReferenceDecorationsFollowActiveTheme(this MainWindow window)
    {
        var referencesVisible = window.MainReferenceDecorationsLoaded();
        var countdownVisible = window.CurrentWorkspace == WorkspaceKind.Countdowns
            ? Visibility.Visible
            : Visibility.Collapsed;
        var notesVisible = window.CurrentWorkspace == WorkspaceKind.Notes
            ? Visibility.Visible
            : Visibility.Collapsed;
        return referencesVisible &&
            window.CharacterBackgroundLayer.Visibility == Visibility.Collapsed &&
            window.CharacterPanelLayer.Visibility == Visibility.Collapsed &&
            window.CountdownReferenceDecoration.Visibility == countdownVisible &&
            window.NotesReferenceDecoration.Visibility == notesVisible;
    }

    internal static bool CharacterPanelDocksFollowActiveTheme(this MainWindow window)
    {
        var showingNotes = window.CurrentWorkspace == WorkspaceKind.Notes;
        var panelBrush = showingNotes ? "NoteBrush" : "CharacterPanelBrush";
        var lineBrush = showingNotes ? "NoteLineBrush" : "CharacterLineBrush";
        return
            ReferenceEquals(window.CharacterPanelSurface.Background, window.FindResource(panelBrush)) &&
            ReferenceEquals(window.CharacterPanelSurface.BorderBrush, window.FindResource(lineBrush)) &&
            window.MyMelodyCharacterDock.Background is null &&
            window.CinnamorollCharacterDock.Background is null &&
            window.KuromiCharacterDock.Background is null &&
            ReferenceEquals(window.MyMelodyCharacterDock.BorderBrush, window.FindResource("CharacterLineBrush")) &&
            ReferenceEquals(window.CinnamorollCharacterDock.BorderBrush, window.FindResource("CharacterLineBrush")) &&
            ReferenceEquals(window.KuromiCharacterDock.BorderBrush, window.FindResource("CharacterLineBrush"));
    }

    internal static bool CharacterPanelDecorationsAreNonInteractive(this MainWindow window) =>
        !window.CharacterPanelLayer.IsHitTestVisible &&
        !window.MyMelodyCharacterDock.IsHitTestVisible &&
        !window.CinnamorollCharacterDock.IsHitTestVisible &&
        !window.KuromiCharacterDock.IsHitTestVisible &&
        !window.MyMelodyPanelCharacter.IsHitTestVisible &&
        !window.CinnamorollPanelCharacter.IsHitTestVisible &&
        !window.KuromiPanelCharacter.IsHitTestVisible;

    internal static bool TagChipsHaveAccessibleThemeText(this MainWindow window)
    {
        if (window.FindResource("TagChipTextBrush") is not SolidColorBrush foreground ||
            window.FindResource("TagBrush") is not SolidColorBrush defaultBackground ||
            !ApplicationTheme.MeetsContrast(defaultBackground, foreground, 4.5))
        {
            return false;
        }

        return MainTagManagerController.DefaultTagColors.All(color =>
            TagColorSwatch.TryParseBrush(color) is SolidColorBrush background &&
            ApplicationTheme.MeetsContrast(background, foreground, 4.5));
    }

    internal static void ApplyCountdownReminderMode(this MainWindow window, CountdownReminderMode mode)
    {
        var radio = mode switch
        {
            CountdownReminderMode.None => window.CountdownReminderNoRadio,
            CountdownReminderMode.AtDeadline => window.CountdownReminderTimeRadio,
            _ => window.CountdownReminderCustomRadio
        };
        radio.IsChecked = true;
        radio.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    // --- Workspace undo observation ---

    internal static DeletedRecordUndo? DeleteUndo(
        this DesktopWorkspace workspace,
        WorkspaceUndoSurface surface) =>
        workspace.UndoOffer is { } offer && offer.Surface == surface
            ? offer.Payload as DeletedRecordUndo
            : null;

    // --- FloatingWindow external validation observations ---

    internal static bool UsesDedicatedThemePalette(this FloatingWindow window)
    {
        var palette = FloatingThemePalette.Daylight;
        return window.SurfacesFollowActiveTheme() &&
            ReferenceEquals(window.FloatingTitle.Foreground, window.FindResource("FloatingClockInkBrush")) &&
            ReferenceEquals(window.FloatingReminderRulesSummary.Foreground, window.FindResource(palette.NoteInputTextBrushKey)) &&
            ReferenceEquals(window.FloatingNoteTextError.Foreground, window.FindResource(palette.ErrorBrushKey)) &&
            ReferenceEquals(window.FloatingNoteDateError.Foreground, window.FindResource(palette.ErrorBrushKey)) &&
            ReferenceEquals(window.FloatingReminderMessage.Foreground, window.FindResource(palette.ErrorBrushKey)) &&
            ReferenceEquals(window.FloatingNoteMessage.Foreground, window.FindResource(palette.ErrorBrushKey)) &&
            ReferenceEquals(window.FloatingCountdownsButton.Style, window.FindResource("DuskHeaderSegmentButton")) &&
            ReferenceEquals(window.FloatingNotesButton.Style, window.FindResource("DuskHeaderSegmentButton")) &&
            ReferenceEquals(window.MinimizeToTrayButton.Style, window.FindResource("FloatingHeaderIconButton")) &&
            ReferenceEquals(window.OpenManagerButton.Style, window.FindResource("FloatingHeaderIconButton")) &&
            ReferenceEquals(window.CloseFloatingButton.Style, window.FindResource("FloatingHeaderIconButton")) &&
            window.PlushSceneFollowsActiveTheme();
    }

    internal static IReadOnlyList<string> DayRasterComponentAssetNames(this FloatingWindow window) =>
    [
        AssetFileName(window.DuskBay.Source),
        AssetFileName(window.DuskTram.Source),
        AssetFileName(window.DuskCloud.Source),
        AssetFileName(window.DuskFlowers.Source),
        AssetFileName(window.DuskStation.Source),
        AssetFileName(window.DuskPetals.Source)
    ];

    internal static bool DayRasterShellAndHeaderLoaded(this FloatingWindow window) =>
        window.DuskBay.Source is not null &&
        window.DuskTram.Source is not null &&
        window.DuskCloud.Source is not null &&
        window.DuskFlowers.Source is not null &&
        window.DuskStation.Source is not null &&
        window.DuskPetals.Source is not null;

    internal static bool DayRasterDecorationsAreNonInteractive(this FloatingWindow window) =>
        !window.FloatingDayRasterScene.IsHitTestVisible &&
        !window.FloatingPlushScene.IsHitTestVisible &&
        !window.DuskBay.IsHitTestVisible &&
        !window.DuskTram.IsHitTestVisible &&
        !window.DuskCloud.IsHitTestVisible &&
        !window.DuskFlowers.IsHitTestVisible &&
        !window.DuskStation.IsHitTestVisible &&
        !window.DuskPetals.IsHitTestVisible &&
        window.FloatingDayRasterScene.Children.OfType<SilentDecorativeImage>()
            .All(layer => !layer.IsHitTestVisible);

    internal static bool DynamicHeaderControlsRemainWpf(this FloatingWindow window) =>
        VisualTreeHelper.GetParent(window.FloatingTitle) is Border dragHandle &&
        ReferenceEquals(dragHandle, window.FloatingDragHandle) &&
        VisualTreeHelper.GetParent(window.FloatingDragHandle) is Grid &&
        window.FloatingDragHandle.IsHitTestVisible &&
        VisualTreeHelper.GetParent(window.FloatingCountdownsButton) is Grid &&
        VisualTreeHelper.GetParent(window.FloatingNotesButton) is Grid &&
        VisualTreeHelper.GetParent(window.MinimizeToTrayButton) is Grid &&
        VisualTreeHelper.GetParent(window.OpenManagerButton) is Grid &&
        VisualTreeHelper.GetParent(window.CloseFloatingButton) is Grid &&
        window.FloatingCountdownsButton.IsHitTestVisible &&
        window.FloatingNotesButton.IsHitTestVisible &&
        window.MinimizeToTrayButton.IsHitTestVisible &&
        window.OpenManagerButton.IsHitTestVisible &&
        window.CloseFloatingButton.IsHitTestVisible;

    internal static bool HasAccessibleThemeTextContrast(this FloatingWindow window)
    {
        var palette = FloatingThemePalette.Daylight;
        Brush Resolve(string key) => (Brush)window.FindResource(key);

        var header = Resolve(palette.HeaderBrushKey);
        var headerText = Resolve(palette.HeaderTextBrushKey);
        var headerDanger = Resolve(palette.HeaderDangerBrushKey);
        var headerHover = Resolve(palette.HeaderHoverBrushKey);
        var headerSelected = Resolve(palette.HeaderSelectedBrushKey);
        var headerSelectedText = Resolve(palette.HeaderSelectedTextBrushKey);
        var staticPaletteMeetsContrast =
            ApplicationTheme.MeetsContrast(header, headerText, 4.5) &&
            ApplicationTheme.MeetsContrast(headerHover, headerText, 4.5) &&
            ApplicationTheme.MeetsContrast(headerSelected, headerSelectedText, 4.5) &&
            ApplicationTheme.MeetsContrast(header, headerDanger, 4.5) &&
            ApplicationTheme.MeetsContrast(headerHover, headerDanger, 4.5) &&
            ApplicationTheme.MeetsContrast(Resolve(palette.NoteInputBrushKey), Resolve(palette.NoteInputTextBrushKey), 4.5) &&
            ApplicationTheme.MeetsContrast(Resolve(palette.NoteInputBrushKey), Resolve(palette.ErrorBrushKey), 4.5);
        if (!staticPaletteMeetsContrast)
        {
            return false;
        }

        var originalCountdownsChecked = window.FloatingCountdownsButton.IsChecked;
        var originalNotesChecked = window.FloatingNotesButton.IsChecked;
        try
        {
            window.FloatingCountdownsButton.IsChecked = true;
            window.FloatingNotesButton.IsChecked = false;
            var countdownState = FloatingHeaderControlHasAccessibleContrast(window, window.FloatingCountdownsButton);
            var noteState = FloatingHeaderControlHasAccessibleContrast(window, window.FloatingNotesButton);
            var openManagerState = FloatingHeaderControlHasAccessibleContrast(window, window.OpenManagerButton);
            var closeState = FloatingHeaderControlHasAccessibleContrast(window, window.CloseFloatingButton);

            window.FloatingCountdownsButton.IsChecked = false;
            window.FloatingNotesButton.IsChecked = true;
            return
                countdownState &&
                noteState &&
                openManagerState &&
                closeState &&
                FloatingHeaderControlHasAccessibleContrast(window, window.FloatingCountdownsButton) &&
                FloatingHeaderControlHasAccessibleContrast(window, window.FloatingNotesButton);
        }
        finally
        {
            window.FloatingCountdownsButton.IsChecked = originalCountdownsChecked;
            window.FloatingNotesButton.IsChecked = originalNotesChecked;
        }
    }

    private static bool FloatingHeaderControlHasAccessibleContrast(FloatingWindow window, Control control)
    {
        control.ApplyTemplate();
        var surface = control.Template?.FindName("Surface", control) as Border;
        var background = control is ToggleButton { IsChecked: true } && window.CoastIndicator.IsVisible
            ? window.CoastIndicator.Background
            : surface?.Background is SolidColorBrush solidColorBrush && solidColorBrush.Color.A > 0
                ? solidColorBrush
                : (ReferenceEquals(control, window.FloatingCountdownsButton) ||
                   ReferenceEquals(control, window.FloatingNotesButton)) &&
                  window.FloatingHeaderSegmentTrack.Background is SolidColorBrush trackBrush && trackBrush.Color.A > 0
                    ? trackBrush
                    : window.FloatingHeaderSurface.Background;
        return ApplicationTheme.MeetsContrast(background, control.Foreground, 4.5);
    }

    internal static bool IsBottomAnchored(this FloatingWindow window)
    {
        var workArea = MonitorWorkAreaResolver.ResolveForWindow(window).WorkAreaDip;
        return Math.Abs((window.Top + window.ActualHeight) - (workArea.Bottom - 12)) <= 2.5;
    }

    internal static void ParkOffscreen(this FloatingWindow window)
    {
        var snapshot = window.DragProbe.Capture();
        window.DragProbe.Restore(snapshot, -20_000, -20_000);
    }

    internal static void DismissDeleteUndo(this FloatingWindow window, DesktopWorkspace workspace)
    {
        workspace.DismissUndo(WorkspaceUndoSurface.Floating);
        window.FloatingDeleteUndoButton.Visibility = Visibility.Collapsed;
        window.FloatingDeleteUndoLine.Visibility = Visibility.Collapsed;
        ColorEmojiText.SetText(window.FloatingDeleteUndoText, string.Empty);
        window.FloatingDeleteUndoText.ToolTip = null;
        window.UpdateLayout();
    }

    private static string AssetFileName(ImageSource? source) =>
        source is BitmapImage { UriSource: { } uri }
            ? Path.GetFileName(uri.LocalPath)
            : string.Empty;

    // --- TagSelector external validation observations ---

    private static Border ResolveTagSelectorSurface(TagSelector selector) =>
        ((FrameworkElement)selector.PopupInitialFocus.Parent).Parent as Border
        ?? throw new InvalidOperationException("找不到 TagSelector 弹层表面 Border。");

    private static Button ResolveTagSelectorCreateButton(TagSelector selector) =>
        ((Panel)selector.PopupInitialFocus.Parent).Children.OfType<Button>().Single(button =>
            string.Equals(AutomationProperties.GetName(button), "新建当前搜索标签", StringComparison.Ordinal));

    internal static bool PopupSurfaceFollowsActiveTheme(this TagSelector selector)
    {
        var surface = ResolveTagSelectorSurface(selector);
        return ReferenceEquals(surface.Background, Application.Current.FindResource("OverlaySurfaceBrush")) &&
               ReferenceEquals(surface.BorderBrush, Application.Current.FindResource("OverlayBorderBrush"));
    }

    internal static bool ProbeCreateAction(this TagSelector selector, string query)
    {
        selector.PopupInitialFocus.Text = query;
        return ResolveTagSelectorCreateButton(selector).Visibility == Visibility.Visible;
    }

    internal static bool CreateButtonIsDefault(this TagSelector selector) =>
        ResolveTagSelectorCreateButton(selector).IsDefault;

    // --- ReminderCenterWindow / ReminderRulesEditorWindow / Startup dialogs external observations ---

    private static ReminderCenterViewModel ViewModel(ReminderCenterWindow window) =>
        window.DataContext as ReminderCenterViewModel
        ?? throw new InvalidOperationException("ReminderCenterWindow.DataContext 不是 ReminderCenterViewModel。");

    internal static Border DragHeader(this ReminderCenterWindow window) =>
        VisualTreeLookup.FindByAutomationId<Border>(window, "ReminderCenterDragHeader");

    internal static SilentDecorativeImage CoastHeaderImage(this ReminderCenterWindow window) =>
        VisualTreeLookup.FindByAutomationId<SilentDecorativeImage>(window, "ReminderCenterCoastHeader");

    internal static Border DragHeader(this ReminderRulesEditorWindow window) =>
        VisualTreeLookup.FindByAutomationId<Border>(window, "ReminderRulesEditorDragHeader");

    internal static SilentDecorativeImage CoastHeaderImage(this ReminderRulesEditorWindow window) =>
        VisualTreeLookup.FindByAutomationId<SilentDecorativeImage>(window, ReminderRulesCoast.CoastHeaderAutomationId);

    internal static Border DragHeader(this SettingsRecoveryWindow window) =>
        VisualTreeLookup.FindByAutomationId<Border>(window, "SettingsRecoveryDragHeader");

    internal static Border DragHeader(this InstanceActivationFailureWindow window) =>
        VisualTreeLookup.FindByAutomationId<Border>(window, "ActivationFailureDragHeader");

    internal static bool IsFailureVisible(this ReminderCenterWindow window, ActiveReminderOccurrenceKey key) =>
        ViewModel(window).IsFailureVisible(key);

    internal static bool IsAcknowledgeEnabled(this ReminderCenterWindow window, ActiveReminderOccurrenceKey key) =>
        ViewModel(window).IsAcknowledgeEnabled(key);

    internal static bool IsSnoozeEnabled(this ReminderCenterWindow window, ActiveReminderOccurrenceKey key) =>
        ViewModel(window).IsSnoozeEnabled(key);

    internal static bool IsCompleteEnabled(this ReminderCenterWindow window, ActiveReminderOccurrenceKey key) =>
        ViewModel(window).IsCompleteEnabled(key);

    internal static bool IsOpenSourceEnabled(this ReminderCenterWindow window, ActiveReminderOccurrenceKey key)
    {
        var entry = ViewModel(window).Find(key);
        if (entry is null)
        {
            return false;
        }

        var row = VisualTreeLookup.LogicalDescendants<Border>(window)
            .FirstOrDefault(border => ReferenceEquals(border.DataContext, entry));
        if (row is null)
        {
            return false;
        }

        var openSource = VisualTreeLookup.LogicalDescendants<Button>(row)
            .FirstOrDefault(button =>
            {
                var name = AutomationProperties.GetName(button);
                return name.StartsWith("打开倒计时来源：", StringComparison.Ordinal) ||
                       name.StartsWith("打开便签来源：", StringComparison.Ordinal);
            });
        return openSource is { IsEnabled: true };
    }

    internal static bool IsRetryEnabled(this ReminderCenterWindow window, ActiveReminderOccurrenceKey key) =>
        ViewModel(window).IsRetryEnabled(key);

    internal static bool IsCustomSnoozeErrorVisible(this ReminderCenterWindow window, ActiveReminderOccurrenceKey key) =>
        ViewModel(window).IsCustomSnoozeErrorVisible(key);

    internal static bool IsAcknowledgeAllEnabled(this ReminderCenterWindow window) =>
        ViewModel(window).CanAcknowledgeAll;

    internal static void ShowDeliveryFailure(
        this ReminderCenterWindow window,
        ActiveReminderOccurrenceKey key,
        TimeSpan? retryDelay = null) =>
        window.ShowPersistenceFailure(key, ReminderPersistenceFailureKind.Delivery, retryDelay);

    internal static void ShowAcknowledgementFailure(
        this ReminderCenterWindow window,
        ActiveReminderOccurrenceKey key,
        TimeSpan? retryDelay = null) =>
        window.ShowPersistenceFailure(key, ReminderPersistenceFailureKind.Acknowledgement, retryDelay);

    internal static bool RequestAcknowledgeAll(this ReminderCenterWindow window) =>
        ViewModel(window).RequestAcknowledgeAll();

    internal static bool RequestAcknowledgement(this ReminderCenterWindow window, ActiveReminderOccurrenceKey key) =>
        ViewModel(window).RequestAcknowledgement(key);

    internal static bool RequestSnooze(
        this ReminderCenterWindow window,
        ActiveReminderOccurrenceKey key,
        ReminderSnoozeOption option,
        DateTimeOffset? customBeijing = null) =>
        ViewModel(window).RequestSnooze(key, option, customBeijing);

    internal static bool RequestComplete(this ReminderCenterWindow window, ActiveReminderOccurrenceKey key) =>
        ViewModel(window).RequestComplete(key);

    internal static bool RequestOpenSource(this ReminderCenterWindow window, ActiveReminderOccurrenceKey key) =>
        ViewModel(window).RequestOpenSource(key);

    internal static bool RequestRetry(this ReminderCenterWindow window, ActiveReminderOccurrenceKey key) =>
        ViewModel(window).RequestRetry(key);
}
