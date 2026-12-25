using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MinminCountdown.Core;

namespace MinminCountdown;

/// <summary>
/// The state and commands exposed by the reminder center.  The window owns the
/// visual tree and render probe, while this object owns every mutable value
/// shown by that tree.
/// </summary>
internal sealed partial class ReminderCenterViewModel : ObservableObject
{
    private readonly ObservableCollection<ReminderCenterEntryViewModel> _entries = new();
    private bool _acknowledgeAllInFlight;

    public ReminderCenterViewModel()
    {
        Entries = new ReadOnlyObservableCollection<ReminderCenterEntryViewModel>(_entries);
        _entries.CollectionChanged += (_, _) => RefreshSummary();
    }

    public ReadOnlyObservableCollection<ReminderCenterEntryViewModel> Entries { get; }

    public int EntryCount => _entries.Count;

    public string CountText => $"{EntryCount} 条";

    public string AccessibleCountText => $"共 {EntryCount} 条提醒";

    public string WindowTitle => EntryCount == 0 ? "提醒中心" : $"提醒中心（{EntryCount} 条）";

    internal int RenderedEntryCount => _entries.Count(entry => entry.IsRendered);

    internal bool PersistenceFailureVisible => _entries.Any(entry => entry.IsFailureVisible);

    internal IReadOnlyList<ActiveReminderOccurrenceKey> OrderedKeys =>
        _entries.Select(entry => entry.Item.Key).ToArray();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AcknowledgeAllCommand))]
    public partial bool CanAcknowledgeAll { get; private set; }

    internal event EventHandler<EventArgs>? AcknowledgeAllRequested;

    internal event EventHandler<ReminderCenterEntryEventArgs>? AcknowledgeRequested;

    internal event EventHandler<ReminderCenterSnoozeEventArgs>? SnoozeRequested;

    internal event EventHandler<ReminderCenterEntryEventArgs>? CompleteRequested;

    internal event EventHandler<ReminderCenterEntryEventArgs>? OpenSourceRequested;

    internal event EventHandler<ReminderCenterEntryEventArgs>? RetryRequested;

    [RelayCommand(CanExecute = nameof(CanAcknowledgeAll))]
    private void AcknowledgeAll()
    {
        if (!CanAcknowledgeAll || _acknowledgeAllInFlight)
        {
            return;
        }

        _acknowledgeAllInFlight = true;
        try
        {
            AcknowledgeAllRequested?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _acknowledgeAllInFlight = false;
        }
    }

    internal bool TryAdd(
        ReminderCenterItem item,
        out ReminderCenterEntryViewModel entry,
        out int insertionIndex)
    {
        var existingIndex = IndexOf(item.Key);
        if (existingIndex >= 0)
        {
            entry = _entries[existingIndex];
            insertionIndex = existingIndex;
            return false;
        }

        entry = new ReminderCenterEntryViewModel(item);
        insertionIndex = InsertSorted(entry);
        return true;
    }

    internal ReminderCenterEntryViewModel Add(ReminderCenterItem item) =>
        Add(new ReminderCenterEntryViewModel(item));

    internal ReminderCenterEntryViewModel Add(ReminderCenterEntryViewModel entry)
    {
        var existing = Find(entry.Item.Key);
        if (existing is not null)
        {
            return existing;
        }

        InsertSorted(entry);
        return entry;
    }

    internal bool Remove(ActiveReminderOccurrenceKey key) => Remove(key, out _);

    internal bool Remove(ActiveReminderOccurrenceKey key, out int removedIndex)
    {
        removedIndex = IndexOf(key);
        if (removedIndex < 0)
        {
            return false;
        }

        var entry = _entries[removedIndex];
        DetachEntryEvents(entry);
        entry.MarkRemoved();
        _entries.RemoveAt(removedIndex);
        return true;
    }

    internal bool Contains(ActiveReminderOccurrenceKey key) => IndexOf(key) >= 0;

    internal int IndexOf(ActiveReminderOccurrenceKey key)
    {
        for (var index = 0; index < _entries.Count; index++)
        {
            if (_entries[index].Item.Key == key)
            {
                return index;
            }
        }

        return -1;
    }

    internal ReminderCenterEntryViewModel? Find(ActiveReminderOccurrenceKey key)
    {
        var index = IndexOf(key);
        return index >= 0 ? _entries[index] : null;
    }

    internal bool SetDeliveryReady(ActiveReminderOccurrenceKey key)
    {
        var entry = Find(key);
        if (entry is null)
        {
            return false;
        }

        entry.SetDeliveryReady();
        return true;
    }

    internal bool MarkRendered(ActiveReminderOccurrenceKey key) =>
        Find(key)?.MarkRendered() == true;

    internal void ShowPersistenceFailure(
        ActiveReminderOccurrenceKey key,
        ReminderPersistenceFailureKind kind,
        TimeSpan? retryDelay = null)
    {
        var message = kind switch
        {
            ReminderPersistenceFailureKind.Delivery => "送达状态保存失败，正在自动重试。打开来源仍然可用。",
            ReminderPersistenceFailureKind.Acknowledgement => "“知道了”状态保存失败，正在自动重试。条目仍保留在提醒中心。",
            ReminderPersistenceFailureKind.Snooze => "稍后提醒状态保存失败，正在自动重试。条目仍保留在提醒中心。",
            ReminderPersistenceFailureKind.Completion => "完成便签状态保存失败，正在自动重试。便签与提醒条目均保持不变。",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "未知的提醒持久化失败类型。")
        };
        Find(key)?.ShowFailure(message, retryDelay);
    }

    internal void ShowCustomSnoozeError(
        ActiveReminderOccurrenceKey key,
        string message,
        bool focusFirstInvalid = false) =>
        Find(key)?.ShowCustomSnoozeError(message, focusFirstInvalid);

    internal bool IsFailureVisible(ActiveReminderOccurrenceKey key) =>
        Find(key)?.IsFailureVisible == true;

    internal bool IsAcknowledgeEnabled(ActiveReminderOccurrenceKey key) =>
        Find(key)?.IsAcknowledgeEnabled == true;

    internal bool IsSnoozeEnabled(ActiveReminderOccurrenceKey key) =>
        Find(key)?.IsSnoozeEnabled == true;

    internal bool IsCompleteEnabled(ActiveReminderOccurrenceKey key) =>
        Find(key)?.IsCompleteEnabled == true;

    internal bool IsRetryEnabled(ActiveReminderOccurrenceKey key) =>
        Find(key)?.IsFailureVisible == true;

    internal bool IsCustomSnoozeErrorVisible(ActiveReminderOccurrenceKey key) =>
        Find(key)?.IsCustomErrorVisible == true;

    internal bool RequestFirstAcknowledgement()
    {
        var entry = _entries.FirstOrDefault(candidate => candidate.IsAcknowledgeEnabled);
        if (entry is null)
        {
            return false;
        }

        entry.AcknowledgeCommand.Execute(null);
        return true;
    }

    internal bool RequestAcknowledgeAll()
    {
        if (!CanAcknowledgeAll)
        {
            return false;
        }

        AcknowledgeAllCommand.Execute(null);
        return true;
    }

    internal bool RequestAcknowledgement(ActiveReminderOccurrenceKey key)
    {
        var entry = Find(key);
        if (entry is null || !entry.IsAcknowledgeEnabled)
        {
            return false;
        }

        entry.AcknowledgeCommand.Execute(null);
        return true;
    }

    internal bool RequestSnooze(
        ActiveReminderOccurrenceKey key,
        ReminderSnoozeOption option,
        DateTimeOffset? customBeijing = null)
    {
        var entry = Find(key);
        if (entry is null || !entry.IsSnoozeEnabled)
        {
            return false;
        }

        if (option == ReminderSnoozeOption.Custom)
        {
            entry.BeginCustomSnooze();
            if (customBeijing is { } custom)
            {
                var beijing = ChinaStandardTime.ToBeijingTime(custom);
                entry.CustomDate = beijing.Date;
                entry.CustomTime = new TimeSpan(beijing.Hour, beijing.Minute, 0);
                entry.HasInvalidCustomTimeInput = false;
            }

            entry.ConfirmCustomSnoozeCommand.Execute(null);
            return true;
        }

        entry.SelectSnoozePresetCommand.Execute(option);
        return true;
    }

    internal bool RequestComplete(ActiveReminderOccurrenceKey key)
    {
        var entry = Find(key);
        if (entry is null || !entry.IsCompleteEnabled)
        {
            return false;
        }

        entry.CompleteCommand.Execute(null);
        return true;
    }

    internal bool RequestOpenSource(ActiveReminderOccurrenceKey key)
    {
        var entry = Find(key);
        if (entry is null)
        {
            return false;
        }

        entry.OpenSourceCommand.Execute(null);
        return true;
    }

    internal bool RequestRetry(ActiveReminderOccurrenceKey key)
    {
        var entry = Find(key);
        if (entry is null || !entry.RetryCommand.CanExecute(null))
        {
            return false;
        }

        entry.RetryCommand.Execute(null);
        return true;
    }

    internal void UpdateTime(DateTimeOffset nowUtc)
    {
        foreach (var entry in _entries)
        {
            entry.UpdateTime(nowUtc);
        }
    }

    internal static int CompareItems(ReminderCenterItem left, ReminderCenterItem right)
    {
        var result = left.Key.ScheduledUtc.CompareTo(right.Key.ScheduledUtc);
        if (result != 0)
        {
            return result;
        }

        result = left.RecordOrder.CompareTo(right.RecordOrder);
        if (result != 0)
        {
            return result;
        }

        result = left.RuleOrder.CompareTo(right.RuleOrder);
        return result != 0
            ? result
            : string.Compare(left.Key.RuleId, right.Key.RuleId, StringComparison.Ordinal);
    }

    private int InsertSorted(ReminderCenterEntryViewModel entry)
    {
        var insertionIndex = _entries.Count;
        for (var index = 0; index < _entries.Count; index++)
        {
            if (CompareItems(entry.Item, _entries[index].Item) < 0)
            {
                insertionIndex = index;
                break;
            }
        }

        AttachEntryEvents(entry);
        _entries.Insert(insertionIndex, entry);
        return insertionIndex;
    }

    private void AttachEntryEvents(ReminderCenterEntryViewModel entry)
    {
        entry.PropertyChanged += OnEntryPropertyChanged;
        entry.AcknowledgeRequested += OnEntryAcknowledgeRequested;
        entry.SnoozeRequested += OnEntrySnoozeRequested;
        entry.CompleteRequested += OnEntryCompleteRequested;
        entry.OpenSourceRequested += OnEntryOpenSourceRequested;
        entry.RetryRequested += OnEntryRetryRequested;
    }

    private void DetachEntryEvents(ReminderCenterEntryViewModel entry)
    {
        entry.PropertyChanged -= OnEntryPropertyChanged;
        entry.AcknowledgeRequested -= OnEntryAcknowledgeRequested;
        entry.SnoozeRequested -= OnEntrySnoozeRequested;
        entry.CompleteRequested -= OnEntryCompleteRequested;
        entry.OpenSourceRequested -= OnEntryOpenSourceRequested;
        entry.RetryRequested -= OnEntryRetryRequested;
    }

    private void OnEntryAcknowledgeRequested(object? sender, ReminderCenterEntryEventArgs args) =>
        AcknowledgeRequested?.Invoke(this, args);

    private void OnEntrySnoozeRequested(object? sender, ReminderCenterSnoozeEventArgs args) =>
        SnoozeRequested?.Invoke(this, args);

    private void OnEntryCompleteRequested(object? sender, ReminderCenterEntryEventArgs args) =>
        CompleteRequested?.Invoke(this, args);

    private void OnEntryOpenSourceRequested(object? sender, ReminderCenterEntryEventArgs args) =>
        OpenSourceRequested?.Invoke(this, args);

    private void OnEntryRetryRequested(object? sender, ReminderCenterEntryEventArgs args) =>
        RetryRequested?.Invoke(this, args);

    private void OnEntryPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ReminderCenterEntryViewModel.IsAcknowledgeEnabled) or
            nameof(ReminderCenterEntryViewModel.IsFailureVisible))
        {
            RefreshSummary();
        }
    }

    private void RefreshSummary()
    {
        OnPropertyChanged(nameof(EntryCount));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(AccessibleCountText));
        OnPropertyChanged(nameof(WindowTitle));
        CanAcknowledgeAll = _entries.Any(entry => entry.IsAcknowledgeEnabled);
    }
}

internal sealed partial class ReminderCenterEntryViewModel : ObservableObject
{
    private const string IncompleteCustomSnoozeError = "请选择完整的自定义稍后日期和时间。";

    private readonly bool _canComplete;
    private bool _customTimeTouched;
    private bool _snoozeSubmissionInFlight;
    private bool _dispositionSubmissionInFlight;
    private bool _isRemoved;

    public ReminderCenterEntryViewModel(ReminderCenterItem item)
    {
        Item = item;
        _canComplete = item.CanComplete;
        RelativeTimeText = "刚刚";
        ErrorMessage = string.Empty;
        RetryHintText = string.Empty;
        CustomErrorMessage = string.Empty;
    }

    public ReminderCenterItem Item { get; }

    [ObservableProperty]
    public partial string RelativeTimeText { get; private set; }

    internal void UpdateTime(DateTimeOffset nowUtc)
    {
        var elapsed = nowUtc.ToUniversalTime() - Item.Key.ScheduledUtc.ToUniversalTime();
        if (elapsed < TimeSpan.Zero)
        {
            elapsed = TimeSpan.Zero;
        }

        RelativeTimeText = elapsed < TimeSpan.FromMinutes(1)
            ? "刚刚"
            : elapsed < TimeSpan.FromHours(1)
                ? string.Create(CultureInfo.InvariantCulture, $"已过 {elapsed.Ticks / TimeSpan.TicksPerMinute} 分钟")
                : elapsed < TimeSpan.FromDays(1)
                    ? string.Create(CultureInfo.InvariantCulture, $"已过 {elapsed.Ticks / TimeSpan.TicksPerHour} 小时")
                    : string.Create(CultureInfo.InvariantCulture, $"已过 {elapsed.Ticks / TimeSpan.TicksPerDay} 天");
    }

    public bool CanComplete => _canComplete;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AcknowledgeCommand))]
    public partial bool IsAcknowledgeEnabled { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SelectSnoozePresetCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenCustomSnoozeCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCustomSnoozeCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCustomSnoozeCommand))]
    public partial bool IsSnoozeEnabled { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CompleteCommand))]
    public partial bool IsCompleteEnabled { get; private set; }

    [ObservableProperty]
    public partial bool IsCustomSnoozeVisible { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RetryCommand))]
    public partial bool IsFailureVisible { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomDateErrorVisible))]
    [NotifyPropertyChangedFor(nameof(IsCustomTimeErrorVisible))]
    [NotifyPropertyChangedFor(nameof(CustomDateHelpText))]
    [NotifyPropertyChangedFor(nameof(CustomTimeHelpText))]
    public partial bool IsCustomErrorVisible { get; private set; }

    public bool IsCustomDateErrorVisible =>
        IsCustomErrorVisible &&
        (CustomDate is null || (CustomTime is not null && !HasInvalidCustomTimeInput));

    public bool IsCustomTimeErrorVisible =>
        IsCustomErrorVisible &&
        (CustomTime is null || HasInvalidCustomTimeInput || CustomDate is not null);

    public string CustomDateHelpText => IsCustomDateErrorVisible ? CustomErrorMessage : string.Empty;

    public string CustomTimeHelpText => IsCustomTimeErrorVisible ? CustomErrorMessage : string.Empty;

    [ObservableProperty]
    public partial bool IsRendered { get; private set; }

    [ObservableProperty]
    public partial bool IsTitleOverflowing { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TitleDisclosureText))]
    [NotifyPropertyChangedFor(nameof(TitleDisclosureStateText))]
    [NotifyPropertyChangedFor(nameof(TitleDisclosureAccessibleName))]
    public partial bool IsTitleExpanded { get; private set; }

    public string TitleDisclosureText => IsTitleExpanded ? "收起" : "展开全文";

    public string TitleDisclosureStateText => IsTitleExpanded ? "当前展开" : "当前收起";

    public string TitleDisclosureAccessibleName => IsTitleExpanded
        ? $"收起标题（当前展开）：{Item.Source.DisplayText}"
        : $"展开标题（当前收起）：{Item.Source.DisplayText}";

    [ObservableProperty]
    public partial string ErrorMessage { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRetryHint))]
    public partial string RetryHintText { get; private set; }

    public bool HasRetryHint => !string.IsNullOrEmpty(RetryHintText);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CustomDateHelpText))]
    [NotifyPropertyChangedFor(nameof(CustomTimeHelpText))]
    public partial string CustomErrorMessage { get; private set; }

    [ObservableProperty]
    public partial DateTime? CustomDate { get; set; }

    [ObservableProperty]
    public partial TimeSpan? CustomTime { get; set; }

    [ObservableProperty]
    public partial bool HasInvalidCustomTimeInput { get; set; }

    internal event EventHandler<ReminderCenterEntryEventArgs>? AcknowledgeRequested;

    internal event EventHandler<ReminderCenterSnoozeEventArgs>? SnoozeRequested;

    internal event EventHandler<ReminderCenterEntryEventArgs>? CompleteRequested;

    internal event EventHandler<ReminderCenterEntryEventArgs>? OpenSourceRequested;

    internal event EventHandler<ReminderCenterEntryEventArgs>? RetryRequested;

    internal event EventHandler? CustomSnoozeValidationErrorFocusRequested;

    internal event EventHandler? CustomSnoozeCancelled;

    internal void SetDeliveryReady()
    {
        IsAcknowledgeEnabled = true;
        IsSnoozeEnabled = true;
        IsCompleteEnabled = CanComplete;
        ClearFailure();
    }

    internal void ShowFailure(string message, TimeSpan? retryDelay = null)
    {
        ErrorMessage = message;
        RetryHintText = FormatRetryHint(retryDelay);
        IsFailureVisible = true;
        IsAcknowledgeEnabled = false;
        IsSnoozeEnabled = false;
        IsCompleteEnabled = false;
    }

    internal void ShowCustomSnoozeError(string message, bool focusFirstInvalid = false)
    {
        ClearFailure();
        // 先确保自定义输入区域已按需创建并可见，再写错误文案以便错误贴在输入旁并正确播报。
        IsCustomSnoozeVisible = true;
        CustomErrorMessage = message;
        IsCustomErrorVisible = true;
        NotifyCustomErrorBordersChanged();
        IsAcknowledgeEnabled = true;
        IsSnoozeEnabled = true;
        IsCompleteEnabled = CanComplete;
        if (focusFirstInvalid)
        {
            CustomSnoozeValidationErrorFocusRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    internal bool MarkRendered()
    {
        if (IsRendered || _isRemoved)
        {
            return false;
        }

        IsRendered = true;
        return true;
    }

    internal void SetTitleOverflowing(bool overflowing) => IsTitleOverflowing = overflowing;

    internal void MarkRemoved()
    {
        _isRemoved = true;
        IsAcknowledgeEnabled = false;
        IsSnoozeEnabled = false;
        IsCompleteEnabled = false;
        IsCustomSnoozeVisible = false;
        ClearFailure();
        NotifySnoozeCommandsCanExecuteChanged();
        RetryCommand.NotifyCanExecuteChanged();
    }

    internal void BeginCustomSnooze()
    {
        if (!CanOpenCustomSnooze())
        {
            return;
        }

        IsCustomSnoozeVisible = true;
    }

    private bool CanSelectSnoozePreset(ReminderSnoozeOption option) =>
        IsSnoozeEnabled && !_isRemoved && !_snoozeSubmissionInFlight && !_dispositionSubmissionInFlight && option != ReminderSnoozeOption.Custom;

    private bool CanOpenCustomSnooze() =>
        IsSnoozeEnabled && !_isRemoved && !_snoozeSubmissionInFlight && !_dispositionSubmissionInFlight;

    private bool CanConfirmCustomSnooze() =>
        IsSnoozeEnabled && !_isRemoved && !_snoozeSubmissionInFlight && !_dispositionSubmissionInFlight;

    private bool CanCancelCustomSnooze() =>
        IsSnoozeEnabled && !_isRemoved && !_snoozeSubmissionInFlight && !_dispositionSubmissionInFlight;

    [RelayCommand(CanExecute = nameof(CanSelectSnoozePreset))]
    internal void SelectSnoozePreset(ReminderSnoozeOption option)
    {
        if (!CanSelectSnoozePreset(option))
        {
            return;
        }

        _snoozeSubmissionInFlight = true;
        NotifySnoozeCommandsCanExecuteChanged();
        try
        {
            IsCustomSnoozeVisible = false;
            ClearCustomError();
            SnoozeRequested?.Invoke(
                this,
                new ReminderCenterSnoozeEventArgs(Item.Key, option, null));
        }
        finally
        {
            _snoozeSubmissionInFlight = false;
            NotifySnoozeCommandsCanExecuteChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(IsAcknowledgeEnabled))]
    private void Acknowledge()
    {
        if (!IsAcknowledgeEnabled || _isRemoved || _dispositionSubmissionInFlight || _snoozeSubmissionInFlight)
        {
            return;
        }

        _dispositionSubmissionInFlight = true;
        try
        {
            AcknowledgeRequested?.Invoke(this, new ReminderCenterEntryEventArgs(Item.Key));
        }
        finally
        {
            _dispositionSubmissionInFlight = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpenCustomSnooze))]
    private void OpenCustomSnooze() => BeginCustomSnooze();

    [RelayCommand(CanExecute = nameof(CanCancelCustomSnooze))]
    internal void CancelCustomSnooze()
    {
        if (!CanCancelCustomSnooze())
        {
            return;
        }

        IsCustomSnoozeVisible = false;
        ClearCustomError();
        CustomDate = null;
        CustomTime = null;
        HasInvalidCustomTimeInput = false;
        _customTimeTouched = false;
        CustomSnoozeCancelled?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand(CanExecute = nameof(IsCompleteEnabled))]
    private void Complete()
    {
        if (!IsCompleteEnabled || _isRemoved || _dispositionSubmissionInFlight || _snoozeSubmissionInFlight)
        {
            return;
        }

        _dispositionSubmissionInFlight = true;
        try
        {
            CompleteRequested?.Invoke(this, new ReminderCenterEntryEventArgs(Item.Key));
        }
        finally
        {
            _dispositionSubmissionInFlight = false;
        }
    }

    private bool CanRetry() => IsFailureVisible && !_isRemoved;

    [RelayCommand(CanExecute = nameof(CanRetry))]
    private void Retry()
    {
        if (!CanRetry() || _dispositionSubmissionInFlight || _snoozeSubmissionInFlight)
        {
            return;
        }

        _dispositionSubmissionInFlight = true;
        try
        {
            RetryRequested?.Invoke(this, new ReminderCenterEntryEventArgs(Item.Key));
        }
        finally
        {
            _dispositionSubmissionInFlight = false;
        }
    }

    [RelayCommand]
    private void OpenSource() =>
        OpenSourceRequested?.Invoke(this, new ReminderCenterEntryEventArgs(Item.Key));

    [RelayCommand]
    private void ToggleTitleExpanded()
    {
        if (!IsTitleOverflowing)
        {
            return;
        }

        IsTitleExpanded = !IsTitleExpanded;
    }

    internal void ValidateCustomTimeOnBlur()
    {
        if (!IsCustomSnoozeVisible || !IsSnoozeEnabled)
        {
            return;
        }

        if (HasInvalidCustomTimeInput || (_customTimeTouched && CustomTime is null))
        {
            ShowCustomSnoozeError(IncompleteCustomSnoozeError);
        }
        else if (CustomDate is not null &&
                 string.Equals(CustomErrorMessage, IncompleteCustomSnoozeError, StringComparison.Ordinal))
        {
            ClearCustomError();
        }
    }

    [RelayCommand(CanExecute = nameof(CanConfirmCustomSnooze))]
    private void ConfirmCustomSnooze()
    {
        if (!CanConfirmCustomSnooze())
        {
            return;
        }

        IsCustomSnoozeVisible = true;
        if (CustomDate is not { } date || HasInvalidCustomTimeInput || CustomTime is not { } time)
        {
            ShowCustomSnoozeError(IncompleteCustomSnoozeError, focusFirstInvalid: true);
            return;
        }

        var customBeijing = ChinaStandardTime.ToBeijingTime(
            CountdownFormatting.ToUtc(date, time.Hours, time.Minutes, 0));
        _snoozeSubmissionInFlight = true;
        NotifySnoozeCommandsCanExecuteChanged();
        try
        {
            ClearCustomError();
            SnoozeRequested?.Invoke(
                this,
                new ReminderCenterSnoozeEventArgs(Item.Key, ReminderSnoozeOption.Custom, customBeijing));
        }
        finally
        {
            _snoozeSubmissionInFlight = false;
            NotifySnoozeCommandsCanExecuteChanged();
        }
    }

    private void NotifySnoozeCommandsCanExecuteChanged()
    {
        SelectSnoozePresetCommand.NotifyCanExecuteChanged();
        OpenCustomSnoozeCommand.NotifyCanExecuteChanged();
        ConfirmCustomSnoozeCommand.NotifyCanExecuteChanged();
        CancelCustomSnoozeCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsTitleOverflowingChanged(bool value)
    {
        if (!value && IsTitleExpanded)
        {
            IsTitleExpanded = false;
        }
    }

    private bool HasCompleteCustomSchedule =>
        CustomDate is not null && CustomTime is not null && !HasInvalidCustomTimeInput;

    partial void OnCustomDateChanged(DateTime? value)
    {
        if (IsCustomErrorVisible && HasCompleteCustomSchedule)
        {
            ClearCustomError();
        }
        else
        {
            NotifyCustomErrorBordersChanged();
        }
    }

    partial void OnCustomTimeChanged(TimeSpan? value)
    {
        _customTimeTouched = true;
        if (IsCustomErrorVisible && HasCompleteCustomSchedule)
        {
            ClearCustomError();
        }
        else
        {
            NotifyCustomErrorBordersChanged();
        }
    }

    partial void OnHasInvalidCustomTimeInputChanged(bool value)
    {
        if (value)
        {
            _customTimeTouched = true;
        }
        else if (IsCustomErrorVisible && HasCompleteCustomSchedule)
        {
            ClearCustomError();
            return;
        }

        NotifyCustomErrorBordersChanged();
    }

    private void NotifyCustomErrorBordersChanged()
    {
        OnPropertyChanged(nameof(IsCustomDateErrorVisible));
        OnPropertyChanged(nameof(IsCustomTimeErrorVisible));
        OnPropertyChanged(nameof(CustomDateHelpText));
        OnPropertyChanged(nameof(CustomTimeHelpText));
    }

    private void ClearFailure()
    {
        ErrorMessage = string.Empty;
        RetryHintText = string.Empty;
        IsFailureVisible = false;
    }

    private static string FormatRetryHint(TimeSpan? retryDelay)
    {
        if (retryDelay is not { } delay || delay <= TimeSpan.Zero)
        {
            return string.Empty;
        }

        var seconds = Math.Max(1, (int)Math.Ceiling(delay.TotalSeconds));
        return string.Create(CultureInfo.InvariantCulture, $"{seconds} 秒后自动重试");
    }

    private void ClearCustomError()
    {
        CustomErrorMessage = string.Empty;
        IsCustomErrorVisible = false;
    }
}
