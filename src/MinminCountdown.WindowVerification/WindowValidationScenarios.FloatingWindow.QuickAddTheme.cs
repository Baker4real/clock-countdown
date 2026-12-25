using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.IO.Path;
using System.Windows.Threading;
using MinminCountdown.Core;

namespace MinminCountdown.WindowVerification;

internal sealed partial class FloatingWindowValidationScenariosRunner
{
    internal FloatingQuickAddThemeProbeResult ProbeQuickAddThemeResources()
    {
        var originalWorkspace = _workspace;
        var originalTags = Workspace.Snapshot.Settings.Tags;
        var originalSelection = window.FloatingTags.SelectedTagIds.ToArray();
        var originalOffset = window.FloatingBodyScroller.VerticalOffset;
        var originalExpanded = window.FloatingNoteSearch.IsVisible;
        var probeTag = new TagRecord(
            $"floating-theme-probe-{Guid.NewGuid():N}",
            "主题探针",
            "#FFD36B");
        try
        {
            ShowWorkspace(WorkspaceKind.Notes);
            window.SetQuickAddExpanded(true);
            window.ExpandNoteSearch(focus: false);
            window.FloatingTags.SetTags(originalTags.Concat([probeTag]).ToArray());
            window.FloatingTags.SetSelection([probeTag.Id]);
            window.UpdateLayout();
            WindowValidationInput.Pump(window.Dispatcher);

            // #232/#303: validate the rendered focus boundary against the application
            // non-red input focus role; matching the local (possibly misbound) alias is insufficient.
            window.Activate();
            Keyboard.Focus(window.FloatingNoteText);
            WindowValidationInput.Pump(window.Dispatcher);
            var focusSurface = window.FloatingNoteText.Template.FindName("Surface", window.FloatingNoteText) as Border;
            if (!window.FloatingNoteText.IsKeyboardFocused ||
                !ReferenceEquals(focusSurface?.BorderBrush, Application.Current.FindResource("MainActionFocusBrush")))
            {
                throw new InvalidOperationException("#303 快速新增实际输入焦点必须使用非红色的 MainActionFocusBrush，而非 Active 或 Danger。");
            }

            var textBoxes = new[] { window.FloatingNoteText, window.FloatingNoteSearch };
            var datePickers = new[] { window.FloatingNoteDate };
            var comboBoxes = Array.Empty<ComboBox>();

            var checks = QuickAddThemeCheckNames.ToDictionary(
                name => name,
                _ => false,
                StringComparer.Ordinal);
            var diagnostics = new List<FloatingQuickAddThemeProbeDiagnostic>();
            checks["TextBox"] = textBoxes.All(TextBoxUsesQuickAddTheme);
            checks["DatePicker"] = datePickers.All(ControlUsesQuickAddSurface);
            checks["DatePickerPopup"] = datePickers
                .Select(picker => DatePickerPopupUsesQuickAddTheme(picker, diagnostics))
                .ToArray()
                .All(matches => matches);
            checks["ComboBox"] = comboBoxes.All(ControlUsesQuickAddSurface);
            checks["ComboBoxPopup"] = comboBoxes
                .Select(comboBox => ComboBoxPopupUsesQuickAddTheme(comboBox, diagnostics))
                .ToArray()
                .All(matches => matches);
            checks["TagSelector"] =
                UsesQuickAddResources(window.FloatingTags, "CanvasBrush", "InkBrush", "ControlBorderBrush") &&
                ControlUsesQuickAddSurface(window.FloatingTags.PopupTrigger);

            var tagPopupOpened = false;
            UIElement? popupRoot = null;
            TextBox? popupSearch = null;
            CheckBox? popupCheckBox = null;
            ScrollViewer? popupScroller = null;
            EventHandler tagPopupOpenedHandler = (_, _) =>
            {
                tagPopupOpened = true;
                popupRoot = window.FloatingTags.Popup.Child;
                if (popupRoot is FrameworkElement popupElement)
                {
                    popupElement.UpdateLayout();
                }
                popupSearch = popupRoot is null
                    ? null
                    : VisualSelfAndDescendants<TextBox>(popupRoot).FirstOrDefault();
                popupCheckBox = popupRoot is null
                    ? null
                    : VisualSelfAndDescendants<CheckBox>(popupRoot).FirstOrDefault();
                popupScroller = popupRoot is null
                    ? null
                    : VisualSelfAndDescendants<ScrollViewer>(popupRoot).FirstOrDefault();
            };
            window.FloatingTags.Popup.Opened += tagPopupOpenedHandler;
            try
            {
                window.FloatingTags.IsPopupOpen = true;
                WindowValidationInput.Pump(window.Dispatcher);
            }
            finally
            {
                window.FloatingTags.Popup.Opened -= tagPopupOpenedHandler;
            }
            checks["TagSelectorPopup"] =
                tagPopupOpened &&
                popupRoot is Border popupSurface &&
                BorderUsesQuickAddSurface(popupSurface, "OverlayBorderBrush") &&
                popupSearch is not null &&
                TextBoxUsesQuickAddTheme(popupSearch);
            checks["CheckBox"] = popupCheckBox is not null && CheckBoxUsesQuickAddTheme(popupCheckBox);
            checks["ScrollViewer"] =
                ScrollViewerUsesQuickAddTheme(window.FloatingBodyScroller) &&
                popupScroller is not null &&
                ScrollViewerUsesQuickAddTheme(popupScroller);
            checks["ScrollBar"] =
                ScrollViewerScrollBarsUseQuickAddTheme(window.FloatingBodyScroller) &&
                popupScroller is not null &&
                ScrollViewerScrollBarsUseQuickAddTheme(popupScroller);

            AddFailedQuickAddThemeDiagnostics(
                checks,
                diagnostics,
                textBoxes,
                datePickers,
                comboBoxes,
                popupRoot,
                popupSearch,
                popupCheckBox,
                popupScroller);

            return new FloatingQuickAddThemeProbeResult(checks, diagnostics);
        }
        finally
        {
            if (originalExpanded)
            {
                window.ExpandNoteSearch(false);
            }
            else if (window.FloatingNoteSearch.IsVisible)
            {
                window.ClearNoteSearch();
            }
            window.FloatingTags.IsPopupOpen = false;
            window.FloatingNoteDate.IsDropDownOpen = false;
            window.FloatingTags.SetTags(originalTags);
            window.FloatingTags.SetSelection(originalSelection);
            ShowWorkspace(originalWorkspace);
            window.FloatingBodyScroller.ScrollToVerticalOffset(originalOffset);
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    private bool DatePickerPopupUsesQuickAddTheme(
        DatePicker picker,
        ICollection<FloatingQuickAddThemeProbeDiagnostic> diagnostics)
    {
        picker.BringIntoView();
        WindowValidationInput.Pump(window.Dispatcher);
        picker.IsDropDownOpen = false;
        picker.ApplyTemplate();
        var trigger = picker.Template.FindName("PART_Button", picker) as Button;
        var owner = Window.GetWindow(picker);
        owner?.Activate();
        owner?.Focus();
        trigger?.Focus();
        WindowValidationInput.Pump(window.Dispatcher);
        var popup = picker.Template.FindName("PART_Popup", picker) as Popup;
        var popupOpened = false;
        var popupWasOpenDuringEvent = false;
        var surfaceMatchedDuringEvent = false;
        var resourcesMatchedDuringEvent = false;
        System.Windows.Controls.Calendar? calendarDuringEvent = null;
        RoutedEventHandler openedHandler = (_, _) =>
        {
            popupOpened = true;
            popupWasOpenDuringEvent = popup?.IsOpen == true;
            calendarDuringEvent = PickerTemplateParts.GetCalendar(picker);
            calendarDuringEvent?.ApplyTemplate();
            calendarDuringEvent?.UpdateLayout();
            surfaceMatchedDuringEvent =
                calendarDuringEvent is not null &&
                ControlUsesQuickAddSurface(calendarDuringEvent);
            resourcesMatchedDuringEvent =
                calendarDuringEvent is not null &&
                UsesQuickAddResources(
                    calendarDuringEvent,
                    "CardBrush",
                    "ActiveBrush",
                    "MutedBrush",
                    "SegmentSelectedBrush");
        };
        picker.CalendarOpened += openedHandler;
        try
        {
            trigger?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WindowValidationInput.Pump(window.Dispatcher);
            var matches =
                popupOpened &&
                popupWasOpenDuringEvent &&
                surfaceMatchedDuringEvent &&
                resourcesMatchedDuringEvent;
            if (!matches)
            {
                AddQuickAddThemeDiagnostics(
                    diagnostics,
                    "DatePickerPopup",
                    (FrameworkElement?)calendarDuringEvent ?? picker,
                    popupWasOpenDuringEvent,
                    $"Picker={picker.Name};" +
                    $"CalendarOpened={popupOpened};" +
                    $"TriggerFocused={trigger?.IsKeyboardFocusWithin == true};" +
                    $"PART_Popup={(popup is null ? "missing" : "present")};" +
                    $"ProductionStaysOpen={popup?.StaysOpen.ToString() ?? "unknown"};" +
                    $"Calendar={(calendarDuringEvent is null ? "missing" : "present")}",
                    "CardBrush",
                    "ActiveBrush",
                    "MutedBrush",
                    "SegmentSelectedBrush");
            }

            return matches;
        }
        finally
        {
            picker.CalendarOpened -= openedHandler;
            picker.IsDropDownOpen = false;
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    private bool ComboBoxPopupUsesQuickAddTheme(
        ComboBox comboBox,
        ICollection<FloatingQuickAddThemeProbeDiagnostic> diagnostics)
    {
        comboBox.BringIntoView();
        WindowValidationInput.Pump(window.Dispatcher);
        comboBox.IsDropDownOpen = false;
        comboBox.ApplyTemplate();
        var trigger = VisualSelfAndDescendants<ToggleButton>(comboBox).FirstOrDefault();
        var toggleProvider = trigger is null
            ? null
            : new ToggleButtonAutomationPeer(trigger).GetPattern(PatternInterface.Toggle) as IToggleProvider;
        var owner = Window.GetWindow(comboBox);
        owner?.Activate();
        owner?.Focus();
        if (owner is not null && trigger is not null)
        {
            FocusManager.SetFocusedElement(owner, trigger);
        }

        Keyboard.Focus((IInputElement?)trigger ?? comboBox);
        WindowValidationInput.Pump(window.Dispatcher);
        var popup = comboBox.Template.FindName("PART_Popup", comboBox) as Popup;
        var popupOpened = false;
        var popupSurfaceMatchedDuringEvent = false;
        var itemResourcesMatchedDuringEvent = false;
        Border? popupSurfaceDuringEvent = null;
        ComboBoxItem? itemDuringEvent = null;
        EventHandler openedHandler = (_, _) =>
        {
            popupOpened = true;
            popupSurfaceDuringEvent = popup?.Child as Border;
            popupSurfaceDuringEvent?.UpdateLayout();
            itemDuringEvent = popupSurfaceDuringEvent is null
                ? null
                : VisualSelfAndDescendants<ComboBoxItem>(popupSurfaceDuringEvent).FirstOrDefault();
            itemDuringEvent ??= comboBox.ItemContainerGenerator.ContainerFromIndex(0) as ComboBoxItem;
            itemDuringEvent?.ApplyTemplate();
            itemDuringEvent?.UpdateLayout();
            popupSurfaceMatchedDuringEvent =
                popupSurfaceDuringEvent is not null &&
                BorderUsesQuickAddSurface(popupSurfaceDuringEvent);
            itemResourcesMatchedDuringEvent =
                itemDuringEvent is not null &&
                UsesQuickAddResources(
                    itemDuringEvent,
                    "InkBrush",
                    "CardBrush",
                    "SegmentSelectedBrush",
                    "SegmentSelectedForegroundBrush");
        };
        if (popup is not null)
        {
            popup.Opened += openedHandler;
        }

        try
        {
            toggleProvider?.Toggle();
            WindowValidationInput.Pump(window.Dispatcher);
            var matches =
                popupOpened &&
                popupSurfaceMatchedDuringEvent &&
                itemResourcesMatchedDuringEvent;
            if (!matches)
            {
                AddQuickAddThemeDiagnostics(
                    diagnostics,
                    "ComboBoxPopup",
                    (FrameworkElement?)itemDuringEvent ?? (FrameworkElement?)popupSurfaceDuringEvent ?? comboBox,
                    popupOpened,
                    $"ComboBox={comboBox.Name};" +
                    $"PopupOpened={popupOpened};" +
                    $"DropDownOpenAfterPump={comboBox.IsDropDownOpen};" +
                    $"Trigger={(trigger is null ? "missing" : "present")};" +
                    $"ToggleProvider={(toggleProvider is null ? "missing" : "present")};" +
                    $"TriggerCheckedAfterPump={trigger?.IsChecked?.ToString() ?? "unknown"};" +
                    $"TriggerFocused={trigger?.IsKeyboardFocusWithin == true};" +
                    $"PART_Popup={(popup is null ? "missing" : "present")};" +
                    $"ProductionStaysOpen={popup?.StaysOpen.ToString() ?? "unknown"};" +
                    $"PopupChild={popup?.Child?.GetType().Name ?? "missing"};" +
                    $"Item0={(itemDuringEvent is null ? "missing" : "present")}",
                    "InkBrush",
                    "CardBrush",
                    "SegmentSelectedBrush",
                    "SegmentSelectedForegroundBrush");
            }

            return matches;
        }
        finally
        {
            if (popup is not null)
            {
                popup.Opened -= openedHandler;
            }

            comboBox.IsDropDownOpen = false;
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    private void AddFailedQuickAddThemeDiagnostics(
        IReadOnlyDictionary<string, bool> checks,
        ICollection<FloatingQuickAddThemeProbeDiagnostic> diagnostics,
        IReadOnlyList<TextBox> textBoxes,
        IReadOnlyList<DatePicker> datePickers,
        IReadOnlyList<ComboBox> comboBoxes,
        UIElement? popupRoot,
        TextBox? popupSearch,
        CheckBox? popupCheckBox,
        ScrollViewer? popupScroller)
    {
        void AddForEach(
            string check,
            IEnumerable<FrameworkElement> elements,
            params string[] keys)
        {
            if (checks.TryGetValue(check, out var passed) && passed)
            {
                return;
            }

            foreach (var element in elements)
            {
                AddQuickAddThemeDiagnostics(
                    diagnostics,
                    check,
                    element,
                    window.FloatingTags.Popup.IsOpen,
                    string.Empty,
                    keys);
            }
        }

        AddForEach("TextBox", textBoxes, "InputSlotBrush", "InkBrush", "InputSlotBorderBrush", "ActiveBrush", "CardBrush");
        AddForEach("DatePicker", datePickers, "InputSlotBrush", "InkBrush", "InputSlotBorderBrush");
        AddForEach("ComboBox", comboBoxes, "InputSlotBrush", "InkBrush", "InputSlotBorderBrush");
        AddForEach("TagSelector", [window.FloatingTags, window.FloatingTags.PopupTrigger], "CanvasBrush", "InkBrush", "ControlBorderBrush", "SecondaryCapsuleBrush", "SecondaryCapsuleBorderBrush");

        if (!checks["TagSelectorPopup"])
        {
            AddQuickAddThemeDiagnostics(
                diagnostics,
                "TagSelectorPopup",
                popupRoot as FrameworkElement ?? window.FloatingTags,
                window.FloatingTags.Popup.IsOpen,
                $"PopupChild={popupRoot?.GetType().Name ?? "missing"};" +
                $"Search={(popupSearch is null ? "missing" : "present")}",
                "CanvasBrush",
                "InkBrush",
                "PeachLineBrush",
                "ControlBorderBrush",
                "ActiveBrush",
                "CardBrush");
        }

        if (!checks["CheckBox"])
        {
            AddQuickAddThemeDiagnostics(
                diagnostics,
                "CheckBox",
                (FrameworkElement?)popupCheckBox ?? window.FloatingTags,
                window.FloatingTags.Popup.IsOpen,
                $"CheckBox={(popupCheckBox is null ? "missing" : "present")};" +
                $"Checked={popupCheckBox?.IsChecked?.ToString() ?? "unknown"}",
                "CanvasBrush",
                "BodyBrush",
                "ControlBorderBrush",
                "ActiveBrush");
        }

        AddForEach(
            "ScrollViewer",
            new FrameworkElement?[] { window.FloatingBodyScroller, popupScroller }.OfType<FrameworkElement>(),
            "ControlBorderBrush",
            "ActiveBrush");
        if (!checks["ScrollBar"])
        {
            foreach (var scroller in new[] { window.FloatingBodyScroller, popupScroller }.Where(scroller => scroller is not null))
            {
                scroller!.ApplyTemplate();
                var vertical = scroller.Template.FindName("PART_VerticalScrollBar", scroller) as ScrollBar;
                var horizontal = scroller.Template.FindName("PART_HorizontalScrollBar", scroller) as ScrollBar;
                AddQuickAddThemeDiagnostics(
                    diagnostics,
                    "ScrollBar",
                    (FrameworkElement?)vertical ?? (FrameworkElement?)horizontal ?? scroller,
                    window.FloatingTags.Popup.IsOpen,
                    $"Vertical={(vertical is null ? "missing" : "present")};" +
                    $"Horizontal={(horizontal is null ? "missing" : "present")};" +
                    $"Scroller={scroller.Name}",
                    "ControlBorderBrush",
                    "ActiveBrush",
                    "FloatingMutedBrush");
            }
        }
    }

    private void AddQuickAddThemeDiagnostics(
        ICollection<FloatingQuickAddThemeProbeDiagnostic> diagnostics,
        string check,
        FrameworkElement element,
        bool popupIsOpen,
        string templateParts,
        params string[] resourceKeys)
    {
        var elementName = string.IsNullOrWhiteSpace(element.Name)
            ? element.GetType().Name
            : element.Name;
        var templatePresent = element is not Control control || control.Template is not null;
        var inBodyScrollerScope = VisualSelfAndDescendants<DependencyObject>(window.FloatingBodyScroller)
            .Any(candidate => ReferenceEquals(candidate, element));
        foreach (var resourceKey in resourceKeys)
        {
            var expected = window.Resources.Contains(resourceKey) ? window.Resources[resourceKey] : null;
            var actual = element.TryFindResource(resourceKey);
            diagnostics.Add(new FloatingQuickAddThemeProbeDiagnostic(
                check,
                elementName,
                resourceKey,
                DescribeQuickAddResource(expected),
                DescribeQuickAddResource(actual),
                ReferenceEquals(actual, expected),
                element.Resources.Contains(resourceKey),
                inBodyScrollerScope && window.FloatingBodyScroller.Resources.Contains(resourceKey),
                popupIsOpen,
                templatePresent,
                templateParts,
                DescribeQuickAddElementState(element)));
        }
    }

    private static string DescribeQuickAddResource(object? resource) => resource switch
    {
        SolidColorBrush brush => brush.Color.ToString(),
        null => "missing",
        _ => resource.GetType().Name
    };

    private static string DescribeQuickAddElementState(FrameworkElement element) => element switch
    {
        Control control =>
            $"Style={control.Style?.GetType().Name ?? "missing"};" +
            $"Template={control.Template?.GetType().Name ?? "missing"};" +
            $"Background={DescribeQuickAddResource(control.Background)};" +
            $"Foreground={DescribeQuickAddResource(control.Foreground)};" +
            $"Border={DescribeQuickAddResource(control.BorderBrush)}",
        Border border =>
            $"Background={DescribeQuickAddResource(border.Background)};" +
            $"Border={DescribeQuickAddResource(border.BorderBrush)}",
        _ => element.GetType().Name
    };

    private bool TextBoxUsesQuickAddTheme(TextBox textBox)
    {
        textBox.ApplyTemplate();
        var surfaceMatches = textBox.Style is not null &&
            textBox.Template is not null &&
            Equals(textBox.Background, textBox.TryFindResource("InputSlotBrush")) &&
            Equals(
                textBox.Foreground,
                textBox.TryFindResource(
                    ReferenceEquals(textBox, window.FloatingNoteText) ||
                    ReferenceEquals(textBox, window.FloatingNoteSearch)
                        ? "FloatingNoteInputTextBrush"
                        : "InkBrush")) &&
            Equals(textBox.BorderBrush, textBox.TryFindResource("InputSlotBorderBrush")) &&
            UsesQuickAddResources(textBox, "InputSlotBrush", "InkBrush", "InputSlotBorderBrush");
        return surfaceMatches &&
            UsesQuickAddResources(textBox, "ActiveBrush", "CardBrush");
    }

    private bool CheckBoxUsesQuickAddTheme(CheckBox checkBox)
    {
        checkBox.ApplyTemplate();
        checkBox.UpdateLayout();
        var box = VisualSelfAndDescendants<Border>(checkBox)
            .FirstOrDefault(border =>
                Math.Abs(border.Width - 18) <= 0.1 &&
                Math.Abs(border.Height - 18) <= 0.1);
        var boxBrushKey = checkBox.IsChecked == true ? "ActiveBrush" : "CanvasBrush";
        var boxBorderBrushKey = checkBox.IsChecked == true ? "ActiveBrush" : "ControlBorderBrush";
        return
            Equals(checkBox.Foreground, checkBox.TryFindResource("BodyBrush")) &&
            UsesQuickAddResources(checkBox, "CanvasBrush", "ControlBorderBrush", "ActiveBrush") &&
            box is not null &&
            Equals(box.Background, checkBox.TryFindResource(boxBrushKey)) &&
            Equals(box.BorderBrush, checkBox.TryFindResource(boxBorderBrushKey));
    }

    private bool ScrollViewerUsesQuickAddTheme(ScrollViewer scrollViewer)
    {
        scrollViewer.ApplyTemplate();
        return scrollViewer.Template is not null &&
            UsesQuickAddResources(scrollViewer, "ControlBorderBrush", "ActiveBrush");
    }

    private bool ScrollViewerScrollBarsUseQuickAddTheme(ScrollViewer scrollViewer)
    {
        scrollViewer.ApplyTemplate();
        var scrollBars = new[] { "PART_VerticalScrollBar", "PART_HorizontalScrollBar" }
            .Select(name => scrollViewer.Template.FindName(name, scrollViewer) as ScrollBar)
            .Where(scrollBar => scrollBar is not null)
            .Cast<ScrollBar>()
            .ToArray();
        foreach (var scrollBar in scrollBars)
        {
            scrollBar.ApplyTemplate();
        }

        return scrollBars.Length == 2 && scrollBars.All(scrollBar =>
            scrollBar.Template is not null &&
            Equals(scrollBar.Foreground, scrollBar.TryFindResource("ControlBorderBrush")) &&
            UsesQuickAddResources(scrollBar, "ActiveBrush"));
    }

    private bool ControlUsesQuickAddSurface(Control control)
    {
        var input = control is TextBox or DatePicker or ComboBox;
        var surfaceKey = control is Button
            ? "SecondaryCapsuleBrush"
            : control is System.Windows.Controls.Calendar
                ? "OverlaySurfaceBrush"
                : input ? "InputSlotBrush" : "CanvasBrush";
        var borderKey = control is System.Windows.Controls.Calendar
            ? "OverlayBorderBrush"
            : control is Button
                ? "SecondaryCapsuleBorderBrush"
                : input ? "InputSlotBorderBrush" : "ControlBorderBrush";
        return control.Style is not null &&
            control.Template is not null &&
            Equals(control.Background, control.TryFindResource(surfaceKey)) &&
            Equals(control.Foreground, control.TryFindResource("InkBrush")) &&
            Equals(control.BorderBrush, control.TryFindResource(borderKey)) &&
            UsesQuickAddResources(control, surfaceKey, "InkBrush", borderKey);
    }

    private bool BorderUsesQuickAddSurface(Border border, string borderResourceKey = "OverlayBorderBrush") =>
        Equals(border.Background, border.TryFindResource("OverlaySurfaceBrush")) &&
        Equals(border.BorderBrush, border.TryFindResource(borderResourceKey)) &&
        UsesQuickAddResources(border, "OverlaySurfaceBrush", borderResourceKey);

    private bool UsesQuickAddResources(FrameworkElement element, params string[] keys) =>
        keys.All(key =>
            window.Resources.Contains(key) &&
            ReferenceEquals(element.TryFindResource(key), window.Resources[key]));

}
