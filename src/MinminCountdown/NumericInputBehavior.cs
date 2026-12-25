using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace MinminCountdown;

// #427：将整数与小数两套镜像输入控制器收口为单一参数化实现，仅通过窄策略注入解析、步进与格式化语义。
internal interface INumericInputStrategy<TValue> where TValue : struct
{
    DependencyProperty ControllerProperty { get; }
    DependencyProperty ValueProperty { get; }
    DependencyProperty HasInvalidTextProperty { get; }
    bool SupportsLostFocusNormalization { get; }

    TValue? GetValue(TextBox textBox);
    bool GetHasInvalidText(TextBox textBox);
    bool RequireFocusForMouseWheel(TextBox textBox);
    bool IsAllowedInput(TextBox textBox, string candidate);
    bool TryParse(string text, out TValue value);
    string Format(TextBox textBox, TValue value);
    bool TryComputeSteppedValue(TextBox textBox, int signedNotches, out TValue nextValue);
    bool TryNormalizeOnLostFocus(TextBox textBox, out TValue normalizedValue, out string formattedText);
}

internal static class NumericInputProperties
{
    internal static DependencyProperty Register<T>(
        Type ownerType,
        string name,
        T defaultValue,
        PropertyChangedCallback? propertyChangedCallback = null) =>
        DependencyProperty.RegisterAttached(
            name,
            typeof(T),
            ownerType,
            new PropertyMetadata(defaultValue, propertyChangedCallback));

    internal static DependencyProperty RegisterTwoWay<T>(
        Type ownerType,
        string name,
        T defaultValue,
        PropertyChangedCallback propertyChangedCallback) =>
        DependencyProperty.RegisterAttached(
            name,
            typeof(T),
            ownerType,
            new FrameworkPropertyMetadata(
                defaultValue,
                FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                propertyChangedCallback));
}

internal sealed class NumericInputController<TValue>(
    TextBox textBox,
    INumericInputStrategy<TValue> strategy) where TValue : struct
{
    private readonly TextBox _textBox = textBox;
    private readonly INumericInputStrategy<TValue> _strategy = strategy;
    private object? _previousInputMethodEnabled;
    private object? _previousNumeralAlignment;
    private bool _syncing;

    internal bool IsSyncing => _syncing;

    internal static void HandleIsEnabledChanged(
        DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs args,
        INumericInputStrategy<TValue> strategy)
    {
        if (dependencyObject is not TextBox textBox)
        {
            return;
        }

        if (args.NewValue is true)
        {
            if (textBox.ReadLocalValue(strategy.ControllerProperty) is NumericInputController<TValue>)
            {
                return;
            }

            var controller = new NumericInputController<TValue>(textBox, strategy);
            textBox.SetValue(strategy.ControllerProperty, controller);
            controller.Attach();
        }
        else if (textBox.ReadLocalValue(strategy.ControllerProperty) is NumericInputController<TValue> existing)
        {
            existing.Detach();
            textBox.ClearValue(strategy.ControllerProperty);
        }
    }

    internal static void HandleValueChanged(
        DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs args,
        INumericInputStrategy<TValue> strategy)
    {
        if (dependencyObject is TextBox textBox &&
            textBox.ReadLocalValue(strategy.ControllerProperty) is NumericInputController<TValue> controller &&
            !controller.IsSyncing)
        {
            controller.SyncTextFromValue(args.NewValue as TValue?);
        }
    }

    internal static void HandleHasInvalidTextChanged(
        DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs args,
        INumericInputStrategy<TValue> strategy)
    {
        if (dependencyObject is TextBox textBox &&
            textBox.ReadLocalValue(strategy.ControllerProperty) is NumericInputController<TValue> controller &&
            !controller.IsSyncing &&
            args.NewValue is false &&
            strategy.GetValue(textBox) is null &&
            !string.IsNullOrEmpty(textBox.Text))
        {
            controller.ClearInvalidText();
        }
    }

    internal void Attach()
    {
        _previousInputMethodEnabled = _textBox.ReadLocalValue(InputMethod.IsInputMethodEnabledProperty);
        _previousNumeralAlignment = _textBox.ReadLocalValue(Typography.NumeralAlignmentProperty);
        InputMethod.SetIsInputMethodEnabled(_textBox, false);
        Typography.SetNumeralAlignment(_textBox, FontNumeralAlignment.Tabular);

        _textBox.PreviewKeyDown += OnPreviewKeyDown;
        _textBox.PreviewTextInput += OnPreviewTextInput;
        _textBox.PreviewMouseWheel += OnMouseWheel;
        _textBox.MouseWheel += OnMouseWheel;
        _textBox.TextChanged += OnTextChanged;
        if (_strategy.SupportsLostFocusNormalization)
        {
            _textBox.LostKeyboardFocus += OnLostKeyboardFocus;
        }

        DataObject.AddPastingHandler(_textBox, OnPasting);

        if (_strategy.GetValue(_textBox) is TValue initialValue)
        {
            SyncTextFromValue(initialValue);
        }
        else if (!string.IsNullOrEmpty(_textBox.Text))
        {
            SyncValueFromText();
        }
    }

    internal void Detach()
    {
        _textBox.PreviewKeyDown -= OnPreviewKeyDown;
        _textBox.PreviewTextInput -= OnPreviewTextInput;
        _textBox.PreviewMouseWheel -= OnMouseWheel;
        _textBox.MouseWheel -= OnMouseWheel;
        _textBox.TextChanged -= OnTextChanged;
        if (_strategy.SupportsLostFocusNormalization)
        {
            _textBox.LostKeyboardFocus -= OnLostKeyboardFocus;
        }

        DataObject.RemovePastingHandler(_textBox, OnPasting);

        RestoreLocalValue(InputMethod.IsInputMethodEnabledProperty, _previousInputMethodEnabled);
        RestoreLocalValue(Typography.NumeralAlignmentProperty, _previousNumeralAlignment);
    }

    internal void SyncTextFromValue(TValue? value)
    {
        _syncing = true;
        try
        {
            var desiredText = value is TValue numeric
                ? _strategy.Format(_textBox, numeric)
                : string.Empty;
            if (!string.Equals(_textBox.Text, desiredText, StringComparison.Ordinal))
            {
                _textBox.Text = desiredText;
            }

            if (_strategy.GetHasInvalidText(_textBox))
            {
                _textBox.SetCurrentValue(_strategy.HasInvalidTextProperty, false);
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    internal void ClearInvalidText()
    {
        _syncing = true;
        try
        {
            _textBox.Text = string.Empty;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.Space)
        {
            args.Handled = true;
            return;
        }

        if (_textBox.IsReadOnly || !_textBox.IsEnabled || Keyboard.Modifiers != ModifierKeys.None)
        {
            return;
        }

        if (args.Key is not (Key.Up or Key.Down))
        {
            return;
        }

        StepByNotches(args.Key == Key.Up ? 1 : -1);
        args.Handled = true;
    }

    private void OnPreviewTextInput(object sender, TextCompositionEventArgs args)
    {
        if (_textBox.IsReadOnly || !_textBox.IsEnabled || string.IsNullOrEmpty(args.Text))
        {
            return;
        }

        var candidate = BuildCandidateText(args.Text);
        if (!_strategy.IsAllowedInput(_textBox, candidate))
        {
            args.Handled = true;
        }
    }

    private void OnPasting(object sender, DataObjectPastingEventArgs args)
    {
        if (_textBox.IsReadOnly || !_textBox.IsEnabled)
        {
            return;
        }

        if (!args.DataObject.GetDataPresent(DataFormats.UnicodeText))
        {
            args.CancelCommand();
            return;
        }

        var pasted = args.DataObject.GetData(DataFormats.UnicodeText) as string ?? string.Empty;
        var candidate = BuildCandidateText(pasted);
        if (!_strategy.IsAllowedInput(_textBox, candidate))
        {
            args.CancelCommand();
        }
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs args)
    {
        if (args.Handled || args.Delta == 0 || _textBox.IsReadOnly || !_textBox.IsEnabled)
        {
            return;
        }

        if (_strategy.RequireFocusForMouseWheel(_textBox) && !_textBox.IsKeyboardFocused)
        {
            return;
        }

        var notches = Math.Max(1, Math.Abs(args.Delta) / Mouse.MouseWheelDeltaForOneLine);
        var signedNotches = args.Delta > 0 ? notches : -notches;
        StepByNotches(signedNotches);
        args.Handled = true;
    }

    private void OnTextChanged(object sender, TextChangedEventArgs args)
    {
        if (_syncing)
        {
            return;
        }

        SyncValueFromText();
    }

    private void OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs args)
    {
        if (_syncing || _textBox.IsReadOnly || !_textBox.IsEnabled)
        {
            return;
        }

        if (!_strategy.TryNormalizeOnLostFocus(_textBox, out var normalized, out var formatted))
        {
            return;
        }

        _syncing = true;
        try
        {
            _textBox.Text = formatted;
            _textBox.SetCurrentValue(_strategy.HasInvalidTextProperty, false);
            _textBox.SetCurrentValue(_strategy.ValueProperty, (TValue?)normalized);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void SyncValueFromText()
    {
        _syncing = true;
        try
        {
            var text = _textBox.Text;
            if (string.IsNullOrEmpty(text))
            {
                _textBox.SetCurrentValue(_strategy.HasInvalidTextProperty, false);
                _textBox.SetCurrentValue(_strategy.ValueProperty, null);
            }
            else if (_strategy.TryParse(text, out var parsed))
            {
                _textBox.SetCurrentValue(_strategy.HasInvalidTextProperty, false);
                _textBox.SetCurrentValue(_strategy.ValueProperty, (TValue?)parsed);
            }
            else
            {
                _textBox.SetCurrentValue(_strategy.HasInvalidTextProperty, true);
                _textBox.SetCurrentValue(_strategy.ValueProperty, null);
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private void StepByNotches(int signedNotches)
    {
        if (!_strategy.TryComputeSteppedValue(_textBox, signedNotches, out var next))
        {
            return;
        }

        var nextText = _strategy.Format(_textBox, next);
        if (!string.Equals(_textBox.Text, nextText, StringComparison.Ordinal))
        {
            _textBox.Text = nextText;
        }
        else if (_strategy.GetHasInvalidText(_textBox) ||
                 !EqualityComparer<TValue?>.Default.Equals(_strategy.GetValue(_textBox), next))
        {
            SyncValueFromText();
        }

        _textBox.CaretIndex = _textBox.Text.Length;
    }

    private string BuildCandidateText(string inserted)
    {
        var current = _textBox.Text ?? string.Empty;
        var selectionStart = Math.Clamp(_textBox.SelectionStart, 0, current.Length);
        var selectionLength = Math.Clamp(_textBox.SelectionLength, 0, current.Length - selectionStart);
        return string.Concat(
            current.AsSpan(0, selectionStart),
            inserted,
            current.AsSpan(selectionStart + selectionLength));
    }

    private void RestoreLocalValue(DependencyProperty property, object? previousValue)
    {
        if (previousValue is null || ReferenceEquals(previousValue, DependencyProperty.UnsetValue))
        {
            _textBox.ClearValue(property);
        }
        else
        {
            _textBox.SetValue(property, previousValue);
        }
    }
}

// #330：在既有暖粉 TextBox 上提供可复用的整数步进、只允许整数交互输入与可空数值同步行为。
// 保留单层暖金焦点、1/2 DIP 错误边框、对比度基线与系统对比度语义，供后续 #331 复用到其他数值字段。
internal static class NumericInputBehavior
{
    public static readonly DependencyProperty IsEnabledProperty =
        NumericInputProperties.Register(typeof(NumericInputBehavior), "IsEnabled", false, OnIsEnabledChanged);

    public static readonly DependencyProperty MinimumProperty =
        NumericInputProperties.Register(typeof(NumericInputBehavior), "Minimum", int.MinValue);

    public static readonly DependencyProperty MaximumProperty =
        NumericInputProperties.Register(typeof(NumericInputBehavior), "Maximum", int.MaxValue);

    public static readonly DependencyProperty StepProperty =
        NumericInputProperties.Register(typeof(NumericInputBehavior), "Step", 1);

    public static readonly DependencyProperty AllowNegativeProperty =
        NumericInputProperties.Register(typeof(NumericInputBehavior), "AllowNegative", false);

    public static readonly DependencyProperty RequireFocusForMouseWheelProperty =
        NumericInputProperties.Register(typeof(NumericInputBehavior), "RequireFocusForMouseWheel", false);

    public static readonly DependencyProperty ValueProperty =
        NumericInputProperties.RegisterTwoWay<int?>(typeof(NumericInputBehavior), "Value", null, OnValueChanged);

    public static readonly DependencyProperty HasInvalidTextProperty =
        NumericInputProperties.RegisterTwoWay(typeof(NumericInputBehavior), "HasInvalidText", false, OnHasInvalidTextChanged);

    private static readonly DependencyProperty ControllerProperty =
        NumericInputProperties.Register<NumericInputController<int>?>(typeof(NumericInputBehavior), "Controller", null);

    private static readonly IntegerNumericInputStrategy Strategy = new();

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);
    public static int GetMinimum(DependencyObject element) => (int)element.GetValue(MinimumProperty);
    public static void SetMinimum(DependencyObject element, int value) => element.SetValue(MinimumProperty, value);
    public static int GetMaximum(DependencyObject element) => (int)element.GetValue(MaximumProperty);
    public static void SetMaximum(DependencyObject element, int value) => element.SetValue(MaximumProperty, value);
    public static int GetStep(DependencyObject element) => (int)element.GetValue(StepProperty);
    public static void SetStep(DependencyObject element, int value) => element.SetValue(StepProperty, value);
    public static bool GetAllowNegative(DependencyObject element) => (bool)element.GetValue(AllowNegativeProperty);
    public static void SetAllowNegative(DependencyObject element, bool value) => element.SetValue(AllowNegativeProperty, value);
    public static bool GetRequireFocusForMouseWheel(DependencyObject element) => (bool)element.GetValue(RequireFocusForMouseWheelProperty);
    public static void SetRequireFocusForMouseWheel(DependencyObject element, bool value) => element.SetValue(RequireFocusForMouseWheelProperty, value);
    public static int? GetValue(DependencyObject element) => (int?)element.GetValue(ValueProperty);
    public static void SetValue(DependencyObject element, int? value) => element.SetValue(ValueProperty, value);
    public static bool GetHasInvalidText(DependencyObject element) => (bool)element.GetValue(HasInvalidTextProperty);
    public static void SetHasInvalidText(DependencyObject element, bool value) => element.SetValue(HasInvalidTextProperty, value);

    internal static int ComputeSteppedValue(
        string? currentText,
        int? currentValue,
        int delta,
        int minimum,
        int maximum)
    {
        if (minimum > maximum) throw new ArgumentOutOfRangeException(nameof(minimum));
        if (delta == 0) return currentValue is int existing ? Math.Clamp(existing, minimum, maximum) : minimum;

        int? seed = !string.IsNullOrEmpty(currentText) && TryParseStrictInteger(currentText, out var parsedFromText)
            ? parsedFromText
            : currentValue;
        if (seed is null) return minimum;

        var next = (long)seed.Value + delta;
        return next < minimum ? minimum : next > maximum ? maximum : (int)next;
    }

    internal static bool TryParseStrictInteger(string text, out int value)
    {
        if (string.IsNullOrEmpty(text) || char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]) || text[0] == '+')
        {
            value = 0;
            return false;
        }

        return int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    }

    internal static bool IsAllowedIntegerInput(string candidate, bool allowNegative)
    {
        if (candidate.Length == 0) return true;
        var start = 0;
        if (candidate[0] == '-')
        {
            if (!allowNegative) return false;
            start = 1;
        }

        for (var index = start; index < candidate.Length; index++)
        {
            if (candidate[index] is < '0' or > '9') return false;
        }

        return true;
    }

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs args) =>
        NumericInputController<int>.HandleIsEnabledChanged(d, args, Strategy);

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs args) =>
        NumericInputController<int>.HandleValueChanged(d, args, Strategy);

    private static void OnHasInvalidTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs args) =>
        NumericInputController<int>.HandleHasInvalidTextChanged(d, args, Strategy);

    private sealed class IntegerNumericInputStrategy : INumericInputStrategy<int>
    {
        public DependencyProperty ControllerProperty => NumericInputBehavior.ControllerProperty;
        public DependencyProperty ValueProperty => NumericInputBehavior.ValueProperty;
        public DependencyProperty HasInvalidTextProperty => NumericInputBehavior.HasInvalidTextProperty;
        public bool SupportsLostFocusNormalization => false;

        public int? GetValue(TextBox textBox) => NumericInputBehavior.GetValue(textBox);
        public bool GetHasInvalidText(TextBox textBox) => NumericInputBehavior.GetHasInvalidText(textBox);
        public bool RequireFocusForMouseWheel(TextBox textBox) => NumericInputBehavior.GetRequireFocusForMouseWheel(textBox);

        public bool IsAllowedInput(TextBox textBox, string candidate) =>
            IsAllowedIntegerInput(candidate, GetAllowNegative(textBox) && GetMinimum(textBox) < 0);

        public bool TryParse(string text, out int value) => TryParseStrictInteger(text, out value);
        public string Format(TextBox textBox, int value) => value.ToString(CultureInfo.InvariantCulture);

        public bool TryComputeSteppedValue(TextBox textBox, int signedNotches, out int nextValue)
        {
            var minimum = GetMinimum(textBox);
            var maximum = GetMaximum(textBox);
            if (minimum > maximum)
            {
                nextValue = 0;
                return false;
            }

            var step = Math.Max(1, GetStep(textBox));
            var delta = (int)Math.Clamp((long)signedNotches * step, int.MinValue, int.MaxValue);
            nextValue = ComputeSteppedValue(textBox.Text, GetValue(textBox), delta, minimum, maximum);
            return true;
        }

        public bool TryNormalizeOnLostFocus(TextBox textBox, out int normalizedValue, out string formattedText)
        {
            normalizedValue = 0;
            formattedText = string.Empty;
            return false;
        }
    }
}

// #331：在既有暖粉 TextBox 上提供可复用的本地小数步进（含千位分隔与指定小数位格式化）、
// 交互输入过滤、失焦规范化显示与可空 decimal 同步行为（如主窗口显示设置月薪）。
internal static class DecimalNumericInputBehavior
{
    public static readonly DependencyProperty IsEnabledProperty =
        NumericInputProperties.Register(typeof(DecimalNumericInputBehavior), "IsEnabled", false, OnIsEnabledChanged);

    public static readonly DependencyProperty MinimumProperty =
        NumericInputProperties.Register(typeof(DecimalNumericInputBehavior), "Minimum", 0m);

    public static readonly DependencyProperty MaximumProperty =
        NumericInputProperties.Register(typeof(DecimalNumericInputBehavior), "Maximum", decimal.MaxValue);

    public static readonly DependencyProperty StepProperty =
        NumericInputProperties.Register(typeof(DecimalNumericInputBehavior), "Step", 1m);

    public static readonly DependencyProperty DecimalPlacesProperty =
        NumericInputProperties.Register(typeof(DecimalNumericInputBehavior), "DecimalPlaces", 2);

    public static readonly DependencyProperty FormatStringProperty =
        NumericInputProperties.Register(typeof(DecimalNumericInputBehavior), "FormatString", "N2");

    public static readonly DependencyProperty AllowNegativeProperty =
        NumericInputProperties.Register(typeof(DecimalNumericInputBehavior), "AllowNegative", false);

    public static readonly DependencyProperty RequireFocusForMouseWheelProperty =
        NumericInputProperties.Register(typeof(DecimalNumericInputBehavior), "RequireFocusForMouseWheel", true);

    public static readonly DependencyProperty FormatOnLostFocusProperty =
        NumericInputProperties.Register(typeof(DecimalNumericInputBehavior), "FormatOnLostFocus", true);

    public static readonly DependencyProperty ValueProperty =
        NumericInputProperties.RegisterTwoWay<decimal?>(typeof(DecimalNumericInputBehavior), "Value", null, OnValueChanged);

    public static readonly DependencyProperty HasInvalidTextProperty =
        NumericInputProperties.RegisterTwoWay(typeof(DecimalNumericInputBehavior), "HasInvalidText", false, OnHasInvalidTextChanged);

    private static readonly DependencyProperty ControllerProperty =
        NumericInputProperties.Register<NumericInputController<decimal>?>(typeof(DecimalNumericInputBehavior), "Controller", null);

    private static readonly DecimalNumericInputStrategy Strategy = new();

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);
    public static decimal GetMinimum(DependencyObject element) => (decimal)element.GetValue(MinimumProperty);
    public static void SetMinimum(DependencyObject element, decimal value) => element.SetValue(MinimumProperty, value);
    public static decimal GetMaximum(DependencyObject element) => (decimal)element.GetValue(MaximumProperty);
    public static void SetMaximum(DependencyObject element, decimal value) => element.SetValue(MaximumProperty, value);
    public static decimal GetStep(DependencyObject element) => (decimal)element.GetValue(StepProperty);
    public static void SetStep(DependencyObject element, decimal value) => element.SetValue(StepProperty, value);
    public static int GetDecimalPlaces(DependencyObject element) => (int)element.GetValue(DecimalPlacesProperty);
    public static void SetDecimalPlaces(DependencyObject element, int value) => element.SetValue(DecimalPlacesProperty, value);
    public static string GetFormatString(DependencyObject element) => (string)element.GetValue(FormatStringProperty);
    public static void SetFormatString(DependencyObject element, string value) => element.SetValue(FormatStringProperty, value);
    public static bool GetAllowNegative(DependencyObject element) => (bool)element.GetValue(AllowNegativeProperty);
    public static void SetAllowNegative(DependencyObject element, bool value) => element.SetValue(AllowNegativeProperty, value);
    public static bool GetRequireFocusForMouseWheel(DependencyObject element) => (bool)element.GetValue(RequireFocusForMouseWheelProperty);
    public static void SetRequireFocusForMouseWheel(DependencyObject element, bool value) => element.SetValue(RequireFocusForMouseWheelProperty, value);
    public static bool GetFormatOnLostFocus(DependencyObject element) => (bool)element.GetValue(FormatOnLostFocusProperty);
    public static void SetFormatOnLostFocus(DependencyObject element, bool value) => element.SetValue(FormatOnLostFocusProperty, value);
    public static decimal? GetValue(DependencyObject element) => (decimal?)element.GetValue(ValueProperty);
    public static void SetValue(DependencyObject element, decimal? value) => element.SetValue(ValueProperty, value);
    public static bool GetHasInvalidText(DependencyObject element) => (bool)element.GetValue(HasInvalidTextProperty);
    public static void SetHasInvalidText(DependencyObject element, bool value) => element.SetValue(HasInvalidTextProperty, value);

    internal static bool TryParseDecimal(string? text, out decimal value)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            value = 0m;
            return false;
        }

        return decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out value) ||
               decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
    }

    internal static decimal ComputeSteppedValue(
        string? currentText,
        decimal? currentValue,
        decimal delta,
        decimal minimum,
        decimal maximum,
        int decimalPlaces)
    {
        if (minimum > maximum) throw new ArgumentOutOfRangeException(nameof(minimum));
        if (decimalPlaces < 0) throw new ArgumentOutOfRangeException(nameof(decimalPlaces));

        decimal? seed = !string.IsNullOrWhiteSpace(currentText) && TryParseDecimal(currentText, out var parsedFromText)
            ? parsedFromText
            : currentValue;
        if (seed is null) return Math.Round(minimum, decimalPlaces, MidpointRounding.AwayFromZero);
        if (delta == 0m) return Math.Round(Math.Clamp(seed.Value, minimum, maximum), decimalPlaces, MidpointRounding.AwayFromZero);

        decimal next;
        try
        {
            next = checked(seed.Value + delta);
        }
        catch (OverflowException)
        {
            next = delta > 0m ? maximum : minimum;
        }

        return Math.Round(Math.Clamp(next, minimum, maximum), decimalPlaces, MidpointRounding.AwayFromZero);
    }

    internal static bool IsAllowedDecimalInput(
        string candidate,
        bool allowNegative,
        int decimalPlaces,
        CultureInfo? culture = null)
    {
        if (candidate.Length == 0) return true;

        culture ??= CultureInfo.CurrentCulture;
        var numberFormat = culture.NumberFormat;
        var decimalSeparator = numberFormat.NumberDecimalSeparator;
        var groupSeparator = numberFormat.NumberGroupSeparator;
        var allowAsciiDotAsDecimal =
            !string.Equals(decimalSeparator, ".", StringComparison.Ordinal) &&
            !string.Equals(groupSeparator, ".", StringComparison.Ordinal);
        var allowAsciiCommaAsGroup =
            !string.Equals(decimalSeparator, ",", StringComparison.Ordinal) &&
            !string.Equals(groupSeparator, ",", StringComparison.Ordinal);

        var index = 0;
        if (candidate[0] == '-')
        {
            if (!allowNegative) return false;
            index = 1;
        }

        var seenDecimal = false;
        var fractionalDigits = 0;
        while (index < candidate.Length)
        {
            var current = candidate[index];
            if (current is >= '0' and <= '9')
            {
                if (seenDecimal && ++fractionalDigits > decimalPlaces) return false;
                index++;
                continue;
            }

            if (!seenDecimal && decimalPlaces > 0)
            {
                if (!string.IsNullOrEmpty(decimalSeparator) &&
                    candidate.AsSpan(index).StartsWith(decimalSeparator, StringComparison.Ordinal))
                {
                    seenDecimal = true;
                    index += decimalSeparator.Length;
                    continue;
                }

                if (allowAsciiDotAsDecimal && current == '.')
                {
                    seenDecimal = true;
                    index++;
                    continue;
                }
            }

            if (!seenDecimal)
            {
                if (!string.IsNullOrEmpty(groupSeparator) &&
                    !string.IsNullOrWhiteSpace(groupSeparator) &&
                    candidate.AsSpan(index).StartsWith(groupSeparator, StringComparison.Ordinal))
                {
                    index += groupSeparator.Length;
                    continue;
                }

                if (allowAsciiCommaAsGroup && current == ',')
                {
                    index++;
                    continue;
                }
            }

            return false;
        }

        return true;
    }

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs args) =>
        NumericInputController<decimal>.HandleIsEnabledChanged(d, args, Strategy);

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs args) =>
        NumericInputController<decimal>.HandleValueChanged(d, args, Strategy);

    private static void OnHasInvalidTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs args) =>
        NumericInputController<decimal>.HandleHasInvalidTextChanged(d, args, Strategy);

    private sealed class DecimalNumericInputStrategy : INumericInputStrategy<decimal>
    {
        public DependencyProperty ControllerProperty => DecimalNumericInputBehavior.ControllerProperty;
        public DependencyProperty ValueProperty => DecimalNumericInputBehavior.ValueProperty;
        public DependencyProperty HasInvalidTextProperty => DecimalNumericInputBehavior.HasInvalidTextProperty;
        public bool SupportsLostFocusNormalization => true;

        public decimal? GetValue(TextBox textBox) => DecimalNumericInputBehavior.GetValue(textBox);
        public bool GetHasInvalidText(TextBox textBox) => DecimalNumericInputBehavior.GetHasInvalidText(textBox);
        public bool RequireFocusForMouseWheel(TextBox textBox) => DecimalNumericInputBehavior.GetRequireFocusForMouseWheel(textBox);

        public bool IsAllowedInput(TextBox textBox, string candidate) =>
            IsAllowedDecimalInput(
                candidate,
                GetAllowNegative(textBox) && GetMinimum(textBox) < 0m,
                Math.Max(0, GetDecimalPlaces(textBox)));

        public bool TryParse(string text, out decimal value) => TryParseDecimal(text, out value);

        public string Format(TextBox textBox, decimal value)
        {
            var format = GetFormatString(textBox);
            return string.IsNullOrWhiteSpace(format)
                ? value.ToString("N2", CultureInfo.CurrentCulture)
                : value.ToString(format, CultureInfo.CurrentCulture);
        }

        public bool TryComputeSteppedValue(TextBox textBox, int signedNotches, out decimal nextValue)
        {
            var minimum = GetMinimum(textBox);
            var maximum = GetMaximum(textBox);
            if (minimum > maximum)
            {
                nextValue = 0m;
                return false;
            }

            var step = GetStep(textBox);
            if (step <= 0m) step = 1m;
            decimal delta;
            try
            {
                delta = checked(step * signedNotches);
            }
            catch (OverflowException)
            {
                delta = signedNotches > 0 ? decimal.MaxValue : decimal.MinValue;
            }

            nextValue = ComputeSteppedValue(
                textBox.Text,
                GetValue(textBox),
                delta,
                minimum,
                maximum,
                Math.Max(0, GetDecimalPlaces(textBox)));
            return true;
        }

        public bool TryNormalizeOnLostFocus(TextBox textBox, out decimal normalizedValue, out string formattedText)
        {
            normalizedValue = 0m;
            formattedText = string.Empty;
            if (!GetFormatOnLostFocus(textBox)) return false;

            var text = textBox.Text;
            if (string.IsNullOrWhiteSpace(text) || !TryParseDecimal(text, out var parsed)) return false;
            if (parsed < GetMinimum(textBox) || parsed > GetMaximum(textBox)) return false;

            normalizedValue = Math.Round(parsed, Math.Max(0, GetDecimalPlaces(textBox)), MidpointRounding.AwayFromZero);
            formattedText = Format(textBox, normalizedValue);
            return !string.Equals(textBox.Text, formattedText, StringComparison.Ordinal);
        }
    }
}
