using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using MinminCountdown.Core;

namespace MinminCountdown;

// #428：显示设置弹层的草稿脏态、逐字段即时/失焦校验、保存与显式取消的状态独占控制器。
internal sealed class MainPreferencesController
{
    private const string InvalidMonthlySalaryFormatError = "月薪格式无效。";
    private const string NegativeMonthlySalaryError = "月薪不能小于 0。";
    private const string WorkStartFormatErrorMessage = "上班时间请使用 HH:mm。";
    private const string WorkEndFormatErrorMessage = "下班时间请使用 HH:mm。";
    private const string WorkTimeOrderErrorMessage = "下班时间必须晚于上班时间。";

    private readonly Window _owner;
    private readonly DesktopWorkspace _desktopWorkspace;
    private readonly MainFooterFeedbackUndoController _footer;
    private readonly Popup _preferencesPopup;
    private readonly Button _preferencesButton;
    private readonly ComboBox _displayPrecision;
    private readonly TextBox _monthlySalary;
    private readonly TextBox _workStart;
    private readonly TextBox _workEnd;
    private readonly TextBlock _monthlySalaryError;
    private readonly TextBlock _workStartError;
    private readonly TextBlock _workEndError;
    private readonly TextBlock _preferencesSaveError;
    private readonly Button _savePreferencesButton;
    private readonly Button _cancelPreferencesButton;
    private readonly TextBlock _statusText;
    private bool _settingsDraftDirty;
    private bool _loadingPreferences;

    internal MainPreferencesController(
        Window owner,
        DesktopWorkspace desktopWorkspace,
        MainFooterFeedbackUndoController footer,
        Popup preferencesPopup,
        Button preferencesButton,
        ComboBox displayPrecision,
        TextBox monthlySalary,
        TextBox workStart,
        TextBox workEnd,
        TextBlock monthlySalaryError,
        TextBlock workStartError,
        TextBlock workEndError,
        TextBlock preferencesSaveError,
        Button savePreferencesButton,
        Button cancelPreferencesButton,
        TextBlock statusText,
        ScrollViewer scrollHost,
        FrameworkElement commandBarZone)
    {
        _owner = owner;
        _desktopWorkspace = desktopWorkspace;
        _footer = footer;
        _preferencesPopup = preferencesPopup;
        _preferencesButton = preferencesButton;
        _displayPrecision = displayPrecision;
        _monthlySalary = monthlySalary;
        _workStart = workStart;
        _workEnd = workEnd;
        _monthlySalaryError = monthlySalaryError;
        _workStartError = workStartError;
        _workEndError = workEndError;
        _preferencesSaveError = preferencesSaveError;
        _savePreferencesButton = savePreferencesButton;
        _cancelPreferencesButton = cancelPreferencesButton;
        _statusText = statusText;

        OverlaySurfaceMaterial.Apply(_preferencesPopup);
        PopupFocusLifecycle.Attach(_preferencesPopup, _preferencesButton, () => _displayPrecision);
        PopupFocusLifecycle.ClipToCanvas(_preferencesPopup, scrollHost, commandBarZone);

        _displayPrecision.Items.Add("天");
        _displayPrecision.Items.Add("小时");
        _displayPrecision.Items.Add("分钟");
        _displayPrecision.Items.Add("秒");

        ConfigureMonthlySalaryNumericInput();
        MainShortcutInput.BindKeyboardAwareClick(
            _preferencesButton,
            immediate => PopupMotionBehavior.ToggleWithMode(_preferencesPopup, immediate));

        _owner.Deactivated += (_, _) =>
        {
            // #362：窗口外轻触只关闭，不回滚草稿；显式取消才调用 Cancel。
            if (_preferencesPopup.IsOpen)
            {
                PopupMotionBehavior.Close(_preferencesPopup);
            }
        };

        KeyboardFocusPolicy.SuppressRepeatActivation(_savePreferencesButton);
        _savePreferencesButton.Click += (_, _) => Save();
        _cancelPreferencesButton.Click += (_, _) => Cancel();
        foreach (var field in new[] { _monthlySalary, _workStart, _workEnd })
        {
            MainShortcutInput.AttachSingleLineSubmit(
                field,
                Save,
                () => _owner.IsEnabled && _preferencesPopup.IsOpen);
        }

        _displayPrecision.SelectionChanged += (_, _) => MarkSettingsDraftDirty();
        _monthlySalary.TextChanged += (_, _) =>
        {
            MarkSettingsDraftDirty();
            ValidateMonthlySalaryImmediate();
        };
        _workStart.TextChanged += (_, _) => OnWorkStartTextChanged();
        _workStart.LostKeyboardFocus += (_, _) => ValidateWorkStartOnBlur();
        _workEnd.TextChanged += (_, _) => OnWorkEndTextChanged();
        _workEnd.LostKeyboardFocus += (_, _) => ValidateWorkEndOnBlur();
    }

    internal bool IsPopupOpen => _preferencesPopup.IsOpen;

    internal void OpenOnReveal()
    {
        _owner.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            _preferencesButton.Focus();
            Keyboard.Focus(_preferencesButton);
            _preferencesPopup.IsOpen = true;
        }));
    }

    internal bool HasUnsavedEdits(CountdownPreferences preferences)
    {
        if (!_settingsDraftDirty)
        {
            return false;
        }

        return
            _displayPrecision.SelectedIndex != PrecisionIndex(preferences.DisplayPrecision) ||
            !string.Equals(
                _monthlySalary.Text,
                FormatMonthlySalary(preferences.MonthlySalary),
                StringComparison.Ordinal) ||
            !string.Equals(
                _workStart.Text,
                CountdownFormatting.FormatWorkTime(preferences.WorkStart),
                StringComparison.Ordinal) ||
            !string.Equals(
                _workEnd.Text,
                CountdownFormatting.FormatWorkTime(preferences.WorkEnd),
                StringComparison.Ordinal);
    }

    internal void Load()
    {
        var preferences = _desktopWorkspace.Snapshot.Settings.Preferences;
        if (HasUnsavedEdits(preferences))
        {
            return;
        }

        _settingsDraftDirty = false;
        _loadingPreferences = true;
        try
        {
            _displayPrecision.SelectedIndex = PrecisionIndex(preferences.DisplayPrecision);
            _monthlySalary.Text = FormatMonthlySalary(preferences.MonthlySalary);
            TimeInputBehavior.SetValue(_workStart, preferences.WorkStart);
            TimeInputBehavior.SetValue(_workEnd, preferences.WorkEnd);
        }
        finally
        {
            _loadingPreferences = false;
        }
    }

    internal void Save()
    {
        // #151/#329/#313：偏好格式与上下班顺序错误收集全部出错字段、挂接错误边框、镜像首错到底栏并聚焦首个出错字段。
        ClearPreferenceFieldErrors();
        var validations = new List<(TextBlock Field, string Message, Control Source)>();
        if (!DecimalNumericInputBehavior.TryParseDecimal(_monthlySalary.Text, out var salary))
        {
            validations.Add((_monthlySalaryError, InvalidMonthlySalaryFormatError, _monthlySalary));
        }
        else if (salary < 0m)
        {
            validations.Add((_monthlySalaryError, NegativeMonthlySalaryError, _monthlySalary));
        }

        var workStartValid = TimeInputBehavior.TryParseStrict(
            _workStart.Text,
            TimeInputFormat.HourMinute,
            out var workStart);
        if (!workStartValid)
        {
            validations.Add((_workStartError, WorkStartFormatErrorMessage, _workStart));
        }

        var workEndValid = TimeInputBehavior.TryParseStrict(
            _workEnd.Text,
            TimeInputFormat.HourMinute,
            out var workEnd);
        if (!workEndValid)
        {
            validations.Add((_workEndError, WorkEndFormatErrorMessage, _workEnd));
        }
        else if (workStartValid && workEnd <= workStart)
        {
            validations.Add((_workEndError, WorkTimeOrderErrorMessage, _workEnd));
        }

        if (validations.Count > 0)
        {
            foreach (var (field, message, source) in validations)
            {
                ShowPreferenceFieldError(field, message, source);
            }

            _footer.SetMessage(_statusText, validations[0].Message, true);
            validations[0].Source.Focus();
            if (_preferencesPopup.IsOpen &&
                (_owner.IsActive || _owner.IsKeyboardFocusWithin || _preferencesPopup.IsKeyboardFocusWithin))
            {
                Keyboard.Focus(validations[0].Source);
            }

            return;
        }

        var precision = _displayPrecision.SelectedIndex switch
        {
            0 => "Day",
            1 => "Hour",
            2 => "Minute",
            _ => "Second"
        };
        var result = _desktopWorkspace.Apply(new SavePreferencesChange(
            precision,
            salary,
            workStart,
            workEnd));
        if (!result.Succeeded)
        {
            var saveError = $"设置保存失败：{result.Error}";
            MainFooterFeedbackUndoController.SetFieldError(_preferencesSaveError, saveError);
            _footer.SetMessage(_statusText, saveError, true);
            if (_preferencesPopup.IsOpen && !_preferencesPopup.IsKeyboardFocusWithin &&
                (_owner.IsActive || _owner.IsKeyboardFocusWithin))
            {
                _savePreferencesButton.Focus();
                Keyboard.Focus(_savePreferencesButton);
            }

            return;
        }

        _settingsDraftDirty = false;
        Load();
        _footer.SetMessage(_statusText, "设置已保存", false);
    }

    internal void Cancel()
    {
        // #362：只有显式取消回滚；Esc 与 StaysOpen=False 的层外轻触仍由原生命周期保留草稿。
        _settingsDraftDirty = false;
        Load();
        ClearPreferenceFieldErrors();
        _footer.ClearStatusErrorIfPrefix("设置保存失败：");

        PopupMotionBehavior.Close(_preferencesPopup, immediate: true);
        _owner.Activate();
        FocusManager.SetFocusedElement(_owner, _preferencesButton);
        _preferencesButton.Focus();
        Keyboard.Focus(_preferencesButton);
    }

    private void ConfigureMonthlySalaryNumericInput()
    {
        DecimalNumericInputBehavior.SetMinimum(_monthlySalary, 0m);
        DecimalNumericInputBehavior.SetMaximum(_monthlySalary, decimal.MaxValue);
        DecimalNumericInputBehavior.SetStep(_monthlySalary, 1m);
        DecimalNumericInputBehavior.SetDecimalPlaces(_monthlySalary, 2);
        DecimalNumericInputBehavior.SetFormatString(_monthlySalary, "N2");
        DecimalNumericInputBehavior.SetRequireFocusForMouseWheel(_monthlySalary, true);
        DecimalNumericInputBehavior.SetFormatOnLostFocus(_monthlySalary, true);
        DecimalNumericInputBehavior.SetIsEnabled(_monthlySalary, true);
    }

    private void MarkSettingsDraftDirty()
    {
        if (!_loadingPreferences)
        {
            _settingsDraftDirty = true;
            ClearPreferencesSaveError();
        }
    }

    private void ValidateMonthlySalaryImmediate()
    {
        if (_loadingPreferences || string.IsNullOrEmpty(_monthlySalary.Text))
        {
            ClearPreferenceFieldError(_monthlySalaryError);
            return;
        }

        if (!DecimalNumericInputBehavior.TryParseDecimal(_monthlySalary.Text, out var salary))
        {
            ShowPreferenceFieldError(_monthlySalaryError, InvalidMonthlySalaryFormatError, _monthlySalary);
            return;
        }

        if (salary < 0m)
        {
            ShowPreferenceFieldError(_monthlySalaryError, NegativeMonthlySalaryError, _monthlySalary);
            return;
        }

        ClearPreferenceFieldError(_monthlySalaryError);
    }

    private void OnWorkStartTextChanged()
    {
        MarkSettingsDraftDirty();
        if (TimeInputBehavior.TryParseStrict(_workStart.Text, TimeInputFormat.HourMinute, out var start))
        {
            ClearPreferenceFieldError(_workStartError);
            if (TimeInputBehavior.TryParseStrict(_workEnd.Text, TimeInputFormat.HourMinute, out var end) &&
                end > start &&
                string.Equals(_workEndError.Text, WorkTimeOrderErrorMessage, StringComparison.Ordinal))
            {
                ClearPreferenceFieldError(_workEndError);
            }
        }
    }

    private void OnWorkEndTextChanged()
    {
        MarkSettingsDraftDirty();
        if (TimeInputBehavior.TryParseStrict(_workEnd.Text, TimeInputFormat.HourMinute, out var end))
        {
            if (!TimeInputBehavior.TryParseStrict(_workStart.Text, TimeInputFormat.HourMinute, out var start) ||
                end > start ||
                !string.Equals(_workEndError.Text, WorkTimeOrderErrorMessage, StringComparison.Ordinal))
            {
                ClearPreferenceFieldError(_workEndError);
            }
        }
    }

    private void ValidateWorkStartOnBlur()
    {
        if (_loadingPreferences ||
            !_preferencesPopup.IsOpen ||
            PopupMotionBehavior.IsClosing(_preferencesPopup) ||
            !_workStart.IsVisible)
        {
            return;
        }

        if (!TimeInputBehavior.TryParseStrict(_workStart.Text, TimeInputFormat.HourMinute, out var workStart))
        {
            ShowPreferenceFieldError(_workStartError, WorkStartFormatErrorMessage, _workStart);
            return;
        }

        ClearPreferenceFieldError(_workStartError);
        if (TimeInputBehavior.TryParseStrict(_workEnd.Text, TimeInputFormat.HourMinute, out var workEnd))
        {
            if (workEnd <= workStart)
            {
                ShowPreferenceFieldError(_workEndError, WorkTimeOrderErrorMessage, _workEnd);
            }
            else if (string.Equals(_workEndError.Text, WorkTimeOrderErrorMessage, StringComparison.Ordinal))
            {
                ClearPreferenceFieldError(_workEndError);
            }
        }
    }

    private void ValidateWorkEndOnBlur()
    {
        if (_loadingPreferences ||
            !_preferencesPopup.IsOpen ||
            PopupMotionBehavior.IsClosing(_preferencesPopup) ||
            !_workEnd.IsVisible)
        {
            return;
        }

        if (!TimeInputBehavior.TryParseStrict(_workEnd.Text, TimeInputFormat.HourMinute, out var workEnd))
        {
            ShowPreferenceFieldError(_workEndError, WorkEndFormatErrorMessage, _workEnd);
            return;
        }

        if (TimeInputBehavior.TryParseStrict(_workStart.Text, TimeInputFormat.HourMinute, out var workStart) &&
            workEnd <= workStart)
        {
            ShowPreferenceFieldError(_workEndError, WorkTimeOrderErrorMessage, _workEnd);
            return;
        }

        ClearPreferenceFieldError(_workEndError);
    }

    private static void ShowPreferenceFieldError(TextBlock field, string message, Control source)
    {
        MainFooterFeedbackUndoController.SetFieldError(field, message);
        AutomationProperties.SetHelpText(source, message);
        InputErrorState.SetHasError(source, !string.IsNullOrWhiteSpace(message));
    }

    private void ClearPreferenceFieldErrors()
    {
        ClearPreferenceFieldError(_monthlySalaryError);
        ClearPreferenceFieldError(_workStartError);
        ClearPreferenceFieldError(_workEndError);
        ClearPreferencesSaveError();
    }

    private void ClearPreferencesSaveError()
    {
        var previousMessage = _preferencesSaveError.Text;
        MainFooterFeedbackUndoController.SetFieldError(_preferencesSaveError, string.Empty);
        _footer.ClearStatusErrorIfMatching(previousMessage);
    }

    private void ClearPreferenceFieldError(TextBlock field)
    {
        var previousMessage = field.Text;
        MainFooterFeedbackUndoController.SetFieldError(field, string.Empty);
        var source = PreferenceValidationControl(field);
        if (source is not null)
        {
            if (string.Equals(
                    AutomationProperties.GetHelpText(source),
                    previousMessage,
                    StringComparison.Ordinal))
            {
                AutomationProperties.SetHelpText(source, string.Empty);
            }

            InputErrorState.SetHasError(source, false);
        }

        _footer.ClearStatusErrorIfMatching(previousMessage);
    }

    private Control? PreferenceValidationControl(TextBlock field)
    {
        if (ReferenceEquals(field, _monthlySalaryError))
        {
            return _monthlySalary;
        }

        if (ReferenceEquals(field, _workStartError))
        {
            return _workStart;
        }

        if (ReferenceEquals(field, _workEndError))
        {
            return _workEnd;
        }

        return null;
    }

    // #148：月薪与「今日已赚」使用同一套本地数字格式（N2，当前区域千位分隔 + 两位小数），
    // 显示可用 NumberStyles.Number 原样解析回写。
    private static string FormatMonthlySalary(decimal salary) =>
        salary.ToString("N2", CultureInfo.CurrentCulture);

    private static int PrecisionIndex(string displayPrecision) => displayPrecision switch
    {
        "Day" => 0,
        "Hour" => 1,
        "Minute" => 2,
        _ => 3
    };
}
