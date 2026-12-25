using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MinminCountdown.Core;

namespace MinminCountdown;

internal static class WpfUiPickerStyles
{
    private static readonly ResourceDictionary Library = CreateLibrary();

    // WPF-UI supports the standard WPF DatePicker and ComboBox through styles.
    // Keep its implicit styles out of Application.Resources: only these explicit
    // base styles, and the tokens scoped to each style, enter the picker family.
    public static Style DatePicker { get; } = CreateScopedStyle("DefaultDatePickerStyle");
    public static Style ComboBox { get; } = CreateScopedStyle("DefaultComboBoxStyle");
    public static Style ComboBoxItem { get; } = CreateScopedStyle("DefaultComboBoxItemStyle");
    public static Style ToggleButton { get; } = CreateScopedStyle("DefaultComboBoxToggleButtonStyle");

    private static ResourceDictionary CreateLibrary()
    {
        var resources = new ResourceDictionary();
        resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary
        {
            Theme = Wpf.Ui.Appearance.ApplicationTheme.Light
        });
        resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
        return resources;
    }

    private static Style CreateScopedStyle(string name)
    {
        var libraryStyle = (Style)Library[name];
        var style = new Style(libraryStyle.TargetType, libraryStyle);
        style.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary
        {
            Theme = Wpf.Ui.Appearance.ApplicationTheme.Light
        });
        return style;
    }

    internal static bool IsBasedOn(Style? style, Style libraryStyle)
    {
        for (var current = style; current is not null; current = current.BasedOn)
        {
            if (ReferenceEquals(current, libraryStyle))
            {
                return true;
            }
        }

        return false;
    }
}

internal readonly record struct CalendarPopupPlacementResult(
    PlacementMode Placement,
    double HorizontalOffset,
    double VerticalOffset);

internal static class CalendarPopupPlacement
{
    internal const double TriggerGap = 4.0;
    internal const double EdgeMargin = 8.0;
    // PART_TextBox sits 1 DIP inside DatePicker's ContentSlot border; WPF Popup anchors
    // PART_Calendar's layout box against PART_TextBox while expanding PopupRoot by Margin.
    private const double InnerSlotInset = 1.0;

    internal static CalendarPopupPlacementResult Compute(
        Rect pickerBounds,
        Size surfaceSize,
        Thickness safetySlot,
        Size ownerSize)
    {
        var width = Math.Max(1.0, surfaceSize.Width);
        var height = Math.Max(1.0, surfaceSize.Height);
        var ownerW = Math.Max(1.0, ownerSize.Width);
        var ownerH = Math.Max(1.0, ownerSize.Height);

        // Horizontal: align visible surface left with picker left, clamping within [EdgeMargin, ownerW - EdgeMargin].
        var desiredLeft = pickerBounds.Left;
        var maxLeft = Math.Max(EdgeMargin, ownerW - EdgeMargin - width);
        var clampedLeft = Math.Clamp(desiredLeft, EdgeMargin, maxLeft);
        var horizontalOffset = (clampedLeft - pickerBounds.Left) - InnerSlotInset;

        // Vertical: prefer below picker; flip above if below overflows owner and above fits; otherwise clamp inside owner.
        var spaceBelow = ownerH - EdgeMargin - pickerBounds.Bottom;
        var spaceAbove = pickerBounds.Top - EdgeMargin;
        PlacementMode placement;
        double verticalOffset;

        if (spaceBelow >= height + TriggerGap)
        {
            placement = PlacementMode.Bottom;
            verticalOffset = TriggerGap - InnerSlotInset;
        }
        else if (spaceAbove >= height + TriggerGap)
        {
            placement = PlacementMode.Top;
            verticalOffset = -(TriggerGap - InnerSlotInset);
        }
        else if (spaceAbove >= spaceBelow)
        {
            placement = PlacementMode.Top;
            var desiredSurfaceTop = pickerBounds.Top - TriggerGap - height;
            var clampedSurfaceTop = Math.Clamp(desiredSurfaceTop, EdgeMargin, Math.Max(EdgeMargin, ownerH - EdgeMargin - height));
            var desiredSurfaceBottom = clampedSurfaceTop + height;
            verticalOffset = (desiredSurfaceBottom - pickerBounds.Top) + InnerSlotInset;
        }
        else
        {
            placement = PlacementMode.Bottom;
            var desiredSurfaceTop = pickerBounds.Bottom + TriggerGap;
            var clampedSurfaceTop = Math.Clamp(desiredSurfaceTop, EdgeMargin, Math.Max(EdgeMargin, ownerH - EdgeMargin - height));
            verticalOffset = (clampedSurfaceTop - pickerBounds.Bottom) - InnerSlotInset;
        }

        _ = safetySlot;
        return new CalendarPopupPlacementResult(placement, horizontalOffset, verticalOffset);
    }
}

// #397：年视图与十年视图严格采用 3 列 × 4 行网格。WPF 内置 CalendarItem 默认以 3 行 × 4 列写入
// Grid.Row/Column，在子元素挂入与测量前统一按 3 列重排（不改变 DataContext 与 12 格顺序）。
internal sealed class CalendarYearViewGrid : Grid
{
    private const int YearViewColumns = 3;

    protected override void OnVisualChildrenChanged(DependencyObject visualAdded, DependencyObject visualRemoved)
    {
        base.OnVisualChildrenChanged(visualAdded, visualRemoved);
        ReflowThreeByFour();
    }

    protected override Size MeasureOverride(Size constraint)
    {
        ReflowThreeByFour();
        return base.MeasureOverride(constraint);
    }

    private void ReflowThreeByFour()
    {
        var index = 0;
        foreach (UIElement child in InternalChildren)
        {
            var targetRow = index / YearViewColumns;
            var targetCol = index % YearViewColumns;
            if (GetRow(child) != targetRow)
            {
                SetRow(child, targetRow);
            }

            if (GetColumn(child) != targetCol)
            {
                SetColumn(child, targetCol);
            }

            index++;
        }
    }
}

internal sealed class WpfUiDatePicker : DatePicker
{
    private static readonly CoerceValueCallback? BaseCoerceSelectedDate =
        SelectedDateProperty.GetMetadata(typeof(DatePicker)).CoerceValueCallback;
    private DatePickerTextBox? _textBox;
    private Calendar? _openCalendar;
    private bool _returnFocusAfterClose;
    private DateTime? _selectedDateAtOpen;
    private bool _handlingEscapeSelection;

    static WpfUiDatePicker()
    {
        IsDropDownOpenProperty.OverrideMetadata(typeof(WpfUiDatePicker),
            new FrameworkPropertyMetadata(false, (owner, args) =>
            {
                if (args.NewValue is true)
                {
                    // A retained popup does not raise CalendarOpened again.
                    // Reopening cancels the previous Escape focus request.
                    var picker = (WpfUiDatePicker)owner;
                    picker._returnFocusAfterClose = false;
                    picker._selectedDateAtOpen = picker.SelectedDate;
                    picker.AdjustPopupPlacement();
                }
            }));
        SelectedDateProperty.OverrideMetadata(typeof(WpfUiDatePicker),
            new FrameworkPropertyMetadata(null, null, CoerceSelectedDate));
    }

    internal bool FocusCalendarTrigger()
    {
        ApplyTemplate();
        if (GetTemplateChild("PART_Button") is Button trigger && trigger.IsVisible && trigger.IsEnabled)
        {
            trigger.Focusable = true;
            if (Window.GetWindow(this) is { } owner)
            {
                FocusManager.SetFocusedElement(owner, trigger);
            }

            trigger.Focus();
            Keyboard.Focus(trigger);
            return true;
        }

        Focus();
        Keyboard.Focus(this);
        return IsKeyboardFocusWithin;
    }

    private static object CoerceSelectedDate(DependencyObject owner, object value)
    {
        var picker = (WpfUiDatePicker)owner;
        // WPF's day-button handler runs even for handled Escape keys and uses
        // the last physical opening's snapshot. Replace that value before the
        // base coercion can update Calendar or raise selection notifications.
        var candidate = picker._handlingEscapeSelection ? picker._selectedDateAtOpen : value;
        return BaseCoerceSelectedDate is { } coerce ? coerce(owner, candidate!) : candidate!;
    }

    public override void OnApplyTemplate()
    {
        DetachOpenCalendar();
        base.OnApplyTemplate();
        _textBox = GetTemplateChild("PART_TextBox") as DatePickerTextBox;
        if (_textBox is not null)
        {
            _textBox.IsReadOnly = true;
            _textBox.Focusable = false;
            _textBox.ApplyTemplate();
            // #139: TextBoxBase copies Padding to the content host. The warm
            // template already applies it as Margin, so count it only once.
            if (_textBox.Template?.FindName("PART_ContentHost", _textBox) is ScrollViewer host)
            {
                host.Padding = default;
            }
        }

        WriteSelectedDateText();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs eventArgs)
    {
        if (eventArgs.Key == Key.Escape && IsDropDownOpen)
        {
            CancelOpenCalendarWithEscape(eventArgs);
            return;
        }

        base.OnPreviewKeyDown(eventArgs);
    }

    protected override void OnSelectedDateChanged(SelectionChangedEventArgs eventArgs)
    {
        base.OnSelectedDateChanged(eventArgs);
        WriteSelectedDateText();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs eventArgs)
    {
        base.OnLostKeyboardFocus(eventArgs);
        WriteSelectedDateText();
    }

    protected override void OnCalendarOpened(RoutedEventArgs eventArgs)
    {
        base.OnCalendarOpened(eventArgs);
        DetachOpenCalendar();
        _openCalendar = PickerTemplateParts.GetCalendar(this);
        if (_openCalendar is not null)
        {
            if (_openCalendar.DisplayMode != CalendarMode.Month)
            {
                _openCalendar.DisplayMode = CalendarMode.Month;
            }

            // 原生 DatePicker 打开路径会重写 Calendar.Margin；在 base.OnCalendarOpened 之后重接共享透明安全槽。
            OverlaySurfaceMaterial.ApplySafetySlot(_openCalendar);
            _openCalendar.AddHandler(Keyboard.PreviewKeyDownEvent, new KeyEventHandler(OnCalendarKeyDown), true);
            _openCalendar.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(OnCalendarPreviewMouseLeftButtonUp), true);
            _openCalendar.DisplayModeChanged += OnCalendarViewChanged;
            _openCalendar.DisplayDateChanged += OnCalendarDateChanged;
            _openCalendar.SizeChanged += OnCalendarSizeChanged;
            SyncCalendarNavigationAccessibility(_openCalendar);
            AdjustPopupPlacement();
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (IsDropDownOpen && _openCalendar is not null)
            {
                SyncCalendarNavigationAccessibility(_openCalendar);
                AdjustPopupPlacement();
            }
        }));
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
        {
            if (IsDropDownOpen && _openCalendar is not null)
            {
                Keyboard.Focus(_openCalendar);
            }
        }));
    }

    protected override void OnCalendarClosed(RoutedEventArgs eventArgs)
    {
        base.OnCalendarClosed(eventArgs);
        DetachOpenCalendar();
        WriteSelectedDateText();
        if (_returnFocusAfterClose)
        {
            _returnFocusAfterClose = false;
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
            {
                if (!IsDropDownOpen && GetTemplateChild("PART_Button") is Button trigger)
                {
                    trigger.Focusable = true;
                    if (Window.GetWindow(this) is { } owner)
                    {
                        owner.Activate();
                        FocusManager.SetFocusedElement(owner, trigger);
                    }

                    trigger.Focus();
                    Keyboard.Focus(trigger);
                }
            }));
        }
    }

    private void OnCalendarPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs eventArgs)
    {
        if (_openCalendar is { DisplayMode: CalendarMode.Month } &&
            IsInsideVisualType<CalendarDayButton>(eventArgs.OriginalSource as DependencyObject))
        {
            _returnFocusAfterClose = true;
        }
    }

    private void OnCalendarViewChanged(object? sender, CalendarModeChangedEventArgs eventArgs)
    {
        if (_openCalendar is not null)
        {
            SyncCalendarNavigationAccessibility(_openCalendar);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (IsDropDownOpen && _openCalendar is not null)
                {
                    SyncCalendarNavigationAccessibility(_openCalendar);
                    AdjustPopupPlacement();
                }
            }));
        }
    }

    private void OnCalendarDateChanged(object? sender, CalendarDateChangedEventArgs eventArgs)
    {
        if (_openCalendar is not null)
        {
            SyncCalendarNavigationAccessibility(_openCalendar);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (IsDropDownOpen && _openCalendar is not null)
                {
                    SyncCalendarNavigationAccessibility(_openCalendar);
                }
            }));
        }
    }

    private void OnCalendarSizeChanged(object sender, SizeChangedEventArgs eventArgs)
    {
        if (IsDropDownOpen)
        {
            AdjustPopupPlacement();
        }
    }

    private void OnCalendarKeyDown(object sender, KeyEventArgs eventArgs)
    {
        if (eventArgs.Key == Key.Escape && IsDropDownOpen)
        {
            CancelOpenCalendarWithEscape(eventArgs);
            return;
        }

        if (_openCalendar is null || !IsDropDownOpen)
        {
            return;
        }

        if (eventArgs.Key is Key.Enter or Key.Space &&
            _openCalendar.DisplayMode == CalendarMode.Month &&
            (IsInsideVisualType<CalendarDayButton>(eventArgs.OriginalSource as DependencyObject) ||
             Keyboard.FocusedElement is CalendarDayButton))
        {
            _returnFocusAfterClose = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.None &&
            eventArgs.Key is Key.Up or Key.Down &&
            _openCalendar.DisplayMode is CalendarMode.Year or CalendarMode.Decade)
        {
            StepYearViewVertically(_openCalendar, eventArgs.Key == Key.Down ? 3 : -3);
            eventArgs.Handled = true;
        }
    }

    private void CancelOpenCalendarWithEscape(KeyEventArgs eventArgs)
    {
        var selection = _selectedDateAtOpen;
        _handlingEscapeSelection = true;
        _returnFocusAfterClose = true;
        try
        {
            SetCurrentValue(SelectedDateProperty, selection);
            IsDropDownOpen = false;
            eventArgs.Handled = true;
        }
        finally
        {
            // Complete this key route before restoring the uncoerced
            // value. Send priority clears the guard before later input;
            // the cancelled native value must not survive for recoercion.
            Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() =>
            {
                try { SetCurrentValue(SelectedDateProperty, selection); }
                finally
                {
                    _handlingEscapeSelection = false;
                    CoerceValue(SelectedDateProperty);
                }
            }));
        }
    }

    private static void StepYearViewVertically(Calendar calendar, int deltaCells)
    {
        var current = (Keyboard.FocusedElement as CalendarButton)?.DataContext as DateTime?
            ?? calendar.DisplayDate;
        DateTime target;
        try
        {
            target = calendar.DisplayMode == CalendarMode.Year
                ? current.AddMonths(deltaCells)
                : current.AddYears(deltaCells);
        }
        catch (ArgumentOutOfRangeException)
        {
            return;
        }

        calendar.DisplayDate = target;
        calendar.UpdateLayout();
        if (calendar.Template?.FindName("PART_CalendarItem", calendar) is not CalendarItem item)
        {
            return;
        }

        item.ApplyTemplate();
        item.UpdateLayout();
        if (item.Template?.FindName("PART_YearView", item) is not Grid yearView)
        {
            return;
        }

        var match = yearView.Children.OfType<CalendarButton>()
            .FirstOrDefault(button => button.IsVisible && button.DataContext is DateTime d &&
                (calendar.DisplayMode == CalendarMode.Year
                    ? d.Year == target.Year && d.Month == target.Month
                    : d.Year == target.Year));
        if (match is not null)
        {
            match.Focus();
            Keyboard.Focus(match);
        }
    }

    private static void SyncCalendarNavigationAccessibility(Calendar calendar)
    {
        calendar.ApplyTemplate();
        if (calendar.Template?.FindName("PART_CalendarItem", calendar) is not CalendarItem item)
        {
            return;
        }

        item.ApplyTemplate();
        var (prevLabel, nextLabel, headerPrefix) = calendar.DisplayMode switch
        {
            CalendarMode.Year => ("上一年", "下一年", "切换年份范围视图"),
            CalendarMode.Decade => ("上一个十年", "下一个十年", "十年视图"),
            _ => ("上一个月", "下一个月", "切换月份或年份视图")
        };

        if (item.Template?.FindName("PART_PreviousButton", item) is Button prevButton)
        {
            AutomationProperties.SetName(prevButton, prevLabel);
            prevButton.ToolTip = prevLabel;
        }

        if (item.Template?.FindName("PART_NextButton", item) is Button nextButton)
        {
            AutomationProperties.SetName(nextButton, nextLabel);
            nextButton.ToolTip = nextLabel;
        }

        if (item.Template?.FindName("PART_HeaderButton", item) is Button headerButton)
        {
            var currentText = headerButton.Content?.ToString();
            var headerName = string.IsNullOrWhiteSpace(currentText)
                ? headerPrefix
                : $"{headerPrefix}，当前 {currentText}";
            AutomationProperties.SetName(headerButton, headerName);
        }
    }

    private void AdjustPopupPlacement()
    {
        if (GetTemplateChild("PART_Popup") is not Popup popup ||
            Window.GetWindow(this) is not { Content: FrameworkElement ownerRoot } ||
            ownerRoot.ActualWidth <= 0 || ownerRoot.ActualHeight <= 0 ||
            ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        Point pickerTopLeft;
        try
        {
            pickerTopLeft = TranslatePoint(new Point(0, 0), ownerRoot);
        }
        catch (InvalidOperationException)
        {
            return;
        }

        var pickerBounds = new Rect(pickerTopLeft, new Size(ActualWidth, ActualHeight));
        var calendar = PickerTemplateParts.GetCalendar(this);
        var safetySlot = calendar is not null && calendar.Margin != default
            ? calendar.Margin
            : TryFindResource(OverlaySurfaceMaterial.SafetySlotResourceKey) is Thickness slot
                ? slot
                : new Thickness(10, 6, 10, 14);
        var surfaceSize = calendar is { ActualWidth: > 1, ActualHeight: > 1 }
            ? new Size(calendar.ActualWidth, calendar.ActualHeight)
            : new Size(256, 275);
        var computed = CalendarPopupPlacement.Compute(
            pickerBounds,
            surfaceSize,
            safetySlot,
            new Size(ownerRoot.ActualWidth, ownerRoot.ActualHeight));

        if (popup.Placement != computed.Placement)
        {
            popup.Placement = computed.Placement;
        }

        if (Math.Abs(popup.HorizontalOffset - computed.HorizontalOffset) > 0.25)
        {
            popup.HorizontalOffset = computed.HorizontalOffset;
        }

        if (Math.Abs(popup.VerticalOffset - computed.VerticalOffset) > 0.25)
        {
            popup.VerticalOffset = computed.VerticalOffset;
        }
    }

    private static bool IsInsideVisualType<T>(DependencyObject? source) where T : DependencyObject
    {
        var current = source;
        while (current is not null)
        {
            if (current is T)
            {
                return true;
            }

            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    private void DetachOpenCalendar()
    {
        if (_openCalendar is not null)
        {
            _openCalendar.RemoveHandler(Keyboard.PreviewKeyDownEvent, new KeyEventHandler(OnCalendarKeyDown));
            _openCalendar.RemoveHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(OnCalendarPreviewMouseLeftButtonUp));
            _openCalendar.DisplayModeChanged -= OnCalendarViewChanged;
            _openCalendar.DisplayDateChanged -= OnCalendarDateChanged;
            _openCalendar.SizeChanged -= OnCalendarSizeChanged;
            _openCalendar = null;
        }
    }

    private void WriteSelectedDateText()
    {
        if (_textBox is not null)
        {
            _textBox.Text = SelectedDate is { } date
                ? DateDisplay.FullDate(DateOnly.FromDateTime(date))
                : string.Empty;
        }
    }
}

internal static class PickerTemplateParts
{
    internal static bool HasDatePickerContract(DatePicker picker)
    {
        picker.ApplyTemplate();
        return picker is WpfUiDatePicker &&
               WpfUiPickerStyles.IsBasedOn(picker.Style, WpfUiPickerStyles.DatePicker) &&
               picker.Template?.FindName("PART_TextBox", picker) is DatePickerTextBox &&
               picker.Template.FindName("PART_TextToggle", picker) is ToggleButton textToggle &&
               WpfUiPickerStyles.IsBasedOn(textToggle.Style, WpfUiPickerStyles.ToggleButton) &&
               picker.Template.FindName("PART_Button", picker) is Wpf.Ui.Controls.Button;
    }

    internal static ToggleButton? GetTextToggle(DatePicker picker)
    {
        picker.ApplyTemplate();
        return picker.Template?.FindName("PART_TextToggle", picker) as ToggleButton;
    }

    internal static Calendar? GetCalendar(DatePicker picker)
    {
        picker.ApplyTemplate();
        if (picker.Template?.FindName("PART_Popup", picker) is Popup popup &&
            popup.Child is Calendar popupCalendar)
        {
            return popupCalendar;
        }

        return picker.Template?.FindName("PART_Calendar", picker) as Calendar;
    }

    internal static bool HasComboBoxContract(ComboBox comboBox)
    {
        comboBox.ApplyTemplate();
        return WpfUiPickerStyles.IsBasedOn(comboBox.Style, WpfUiPickerStyles.ComboBox) &&
               GetTextToggle(comboBox) is { } textToggle &&
               WpfUiPickerStyles.IsBasedOn(textToggle.Style, WpfUiPickerStyles.ToggleButton) &&
               GetArrowToggle(comboBox) is not null &&
               GetSelectionPresenter(comboBox) is not null &&
               HasUnchangedArrowColumn(comboBox);
    }

    internal static ToggleButton? GetTextToggle(ComboBox comboBox)
    {
        comboBox.ApplyTemplate();
        return FindDescendant<ToggleButton>(
            comboBox,
            static candidate =>
                string.Equals(candidate.Name, "PART_TextToggle", StringComparison.Ordinal) &&
                !IsInsidePopup(candidate));
    }

    internal static ToggleButton? GetArrowToggle(ComboBox comboBox)
    {
        comboBox.ApplyTemplate();
        return FindDescendant<ToggleButton>(
            comboBox,
            static candidate =>
                candidate.ClickMode == ClickMode.Press &&
                !IsInsidePopup(candidate));
    }

    internal static ContentPresenter? GetSelectionPresenter(ComboBox comboBox)
    {
        comboBox.ApplyTemplate();
        return FindDescendant<ContentPresenter>(
            comboBox,
            static candidate => !IsInsidePopup(candidate));
    }

    internal static bool HasUnchangedArrowColumn(ComboBox comboBox)
    {
        comboBox.ApplyTemplate();
        var columns = FindDescendant<Grid>(
            comboBox,
            static candidate =>
                candidate.ColumnDefinitions.Count == 2 &&
                !IsInsidePopup(candidate))?.ColumnDefinitions;
        return columns is { Count: 2 } &&
               columns[1].Width.IsAbsolute &&
               Math.Abs(columns[1].Width.Value - 36) < 0.01;
    }

    private static bool IsInsidePopup(DependencyObject source)
    {
        var cursor = source;
        while (cursor is not null)
        {
            if (cursor is Popup)
            {
                return true;
            }

            cursor = VisualTreeHelper.GetParent(cursor);
        }

        return false;
    }

    private static T? FindDescendant<T>(DependencyObject root, Func<T, bool> predicate)
        where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match && predicate(match))
            {
                return match;
            }

            var nested = FindDescendant(child, predicate);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }
}
