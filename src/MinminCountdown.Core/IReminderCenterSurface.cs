namespace MinminCountdown.Core;

public enum ReminderPersistenceFailureKind
{
    Delivery,
    Acknowledgement,
    Snooze,
    Completion
}

public readonly record struct ActiveReminderOccurrenceKey(string RuleId, DateTimeOffset ScheduledUtc)
{
    public static ActiveReminderOccurrenceKey Create(DueReminderOccurrence occurrence) =>
        new(occurrence.Rule.Id, occurrence.ScheduledUtc.ToUniversalTime());

    public static ActiveReminderOccurrenceKey Create(NoteRecord note, DateTimeOffset nowUtc)
    {
        var rule = note.ReminderRules.FirstOrDefault();
        if (rule is null)
        {
            throw new InvalidOperationException("没有提醒规则的便签不存在 occurrence。");
        }

        return new ActiveReminderOccurrenceKey(
            rule.Id,
            ReminderSchedule.GetScheduledUtc(rule, nowUtc));
    }
}

public sealed record ReminderCenterItem(
    ActiveReminderOccurrenceKey Key,
    ReminderSource Source,
    int RecordOrder,
    int RuleOrder)
{
    public ReminderCenterItem(
        ActiveReminderOccurrenceKey key,
        NoteRecord note,
        int recordOrder,
        int ruleOrder)
        : this(key, new NoteReminderSource(note), recordOrder, ruleOrder)
    {
    }

    public bool CanComplete => Source.Kind == ReminderSourceKind.Note;
}

public sealed class ReminderCenterEntryEventArgs(ActiveReminderOccurrenceKey key) : EventArgs
{
    public ActiveReminderOccurrenceKey Key { get; } = key;
}

public sealed class ReminderCenterSnoozeEventArgs(
    ActiveReminderOccurrenceKey key,
    ReminderSnoozeOption option,
    DateTimeOffset? customBeijing) : EventArgs
{
    public ActiveReminderOccurrenceKey Key { get; } = key;

    public ReminderSnoozeOption Option { get; } = option;

    public DateTimeOffset? CustomBeijing { get; } = customBeijing;
}

// 提醒中心展示表面 seam：无界面核心只通过此窄接口编排送达确认、处置与退避，
// 生产侧由桌面提醒中心窗口实现，无窗口验证侧由内存表面适配器实现。
public interface IReminderCenterSurface
{
    bool IsVisible { get; }

    event EventHandler<ReminderCenterEntryEventArgs>? EntryRendered;

    event EventHandler<ReminderCenterEntryEventArgs>? AcknowledgeRequested;

    event EventHandler<EventArgs>? AcknowledgeAllRequested;

    event EventHandler<ReminderCenterSnoozeEventArgs>? SnoozeRequested;

    event EventHandler<ReminderCenterEntryEventArgs>? CompleteRequested;

    event EventHandler<ReminderCenterEntryEventArgs>? OpenSourceRequested;

    event EventHandler<ReminderCenterEntryEventArgs>? RetryRequested;

    event EventHandler? Closed;

    void Show();

    void AddEntry(ReminderCenterItem item);

    void RemoveEntry(ActiveReminderOccurrenceKey key);

    void SetDeliveryReady(ActiveReminderOccurrenceKey key);

    void ShowPersistenceFailure(
        ActiveReminderOccurrenceKey key,
        ReminderPersistenceFailureKind kind,
        TimeSpan? retryDelay = null);

    void ShowCustomSnoozeError(ActiveReminderOccurrenceKey key, string message);

    void NotifyReminderArrived();

    void UpdateTime(DateTimeOffset nowUtc);

    void ConfirmCompleteNote(
        ActiveReminderOccurrenceKey key,
        string noteText,
        Func<bool> commitCompletion);

    void CloseWhenEmpty();

    void ForceClose();
}
