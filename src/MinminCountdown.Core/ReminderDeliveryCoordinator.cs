namespace MinminCountdown.Core;

public sealed class ReminderDeliveryCoordinator : IDisposable
{
    private readonly DesktopWorkspace _workspace;
    private readonly Func<IReminderCenterSurface> _surfaceFactory;
    private readonly Action<ReminderSourceKind, string>? _openSource;
    private readonly Action<string, Exception>? _logError;
    private readonly Dictionary<ActiveReminderOccurrenceKey, ActiveReminder> _active = new();
    private IReminderCenterSurface? _surface;
    private bool _persistenceWriteInFlight;
    private bool _disposed;

    public ReminderDeliveryCoordinator(
        DesktopWorkspace workspace,
        Func<IReminderCenterSurface> surfaceFactory,
        Action<ReminderSourceKind, string>? openSource = null,
        Action<string, Exception>? logError = null)
    {
        _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        _surfaceFactory = surfaceFactory ?? throw new ArgumentNullException(nameof(surfaceFactory));
        _openSource = openSource;
        _logError = logError;
        _workspace.StateChanged += OnWorkspaceStateChanged;
    }

    public bool IsDispatching => !_disposed;

    public IReminderCenterSurface? ActiveSurface => _surface;

    public int ActiveSurfaceCount => _surface?.IsVisible == true ? 1 : 0;

    public int ActiveEntryCount => _active.Count;

    public bool ActiveOccurrenceConfirmed =>
        _active.Count == 1 && _active.Values.Single().Confirmed;

    public bool ActiveOccurrenceRendered =>
        _active.Count == 1 && _active.Values.Single().Rendered;

    public int PersistenceFailureCount =>
        _active.Count == 1
            ? _active.Values.Single().PersistenceFailureCount +
              _active.Values.Single().AcknowledgementFailureCount +
              _active.Values.Single().SnoozeFailureCount +
              _active.Values.Single().CompletionFailureCount
            : 0;

    public bool HasPendingPersistenceRetry =>
        _active.Count == 1 &&
        (_active.Values.Single().NextPersistenceRetryUtc is not null ||
         _active.Values.Single().NextAcknowledgementRetryUtc is not null ||
         _active.Values.Single().NextSnoozeRetryUtc is not null ||
         _active.Values.Single().NextCompletionRetryUtc is not null);

    public DateTimeOffset? NextPersistenceRetryUtc =>
        _active.Count == 1
            ? _active.Values.Single().NextPersistenceRetryUtc ??
              _active.Values.Single().NextAcknowledgementRetryUtc ??
              _active.Values.Single().NextSnoozeRetryUtc ??
              _active.Values.Single().NextCompletionRetryUtc
            : null;

    public int GetFailureCount(ActiveReminderOccurrenceKey key) =>
        _active.TryGetValue(key, out var active)
            ? active.PersistenceFailureCount +
              active.AcknowledgementFailureCount +
              active.SnoozeFailureCount +
              active.CompletionFailureCount
            : 0;

    public DateTimeOffset? GetNextRetryUtc(ActiveReminderOccurrenceKey key) =>
        _active.TryGetValue(key, out var active)
            ? active.NextPersistenceRetryUtc ??
              active.NextAcknowledgementRetryUtc ??
              active.NextSnoozeRetryUtc ??
              active.NextCompletionRetryUtc
            : null;

    public static bool RoutesToCustomSnoozeError(
        ReminderSnoozeOption option,
        DesktopWorkspaceChangeResult result) =>
        option == ReminderSnoozeOption.Custom &&
        result.SnoozeErrorCode == ReminderSnoozeErrorCode.CustomSnoozeNotInFuture;

    public void Tick(DateTimeOffset nowUtc)
    {
        if (_disposed)
        {
            return;
        }

        if (_active.Count > 0)
        {
            foreach (var active in _active.Values.ToArray())
            {
                if (!IsActive(active))
                {
                    continue;
                }

                if (!OccurrenceIsCurrent(active))
                {
                    Remove(active);
                    continue;
                }

                if (active.NextAcknowledgementRetryUtc is { } acknowledgementRetryUtc &&
                    nowUtc >= acknowledgementRetryUtc)
                {
                    if (active.AcknowledgementBatch is { } batch)
                    {
                        var remaining = ResolveActiveBatch(batch);
                        if (remaining.Length > 0)
                        {
                            AcknowledgeAll(remaining, nowUtc);
                        }
                    }
                    else
                    {
                        Acknowledge(active, nowUtc);
                    }
                    continue;
                }

                if (active.NextSnoozeRetryUtc is { } snoozeRetryUtc &&
                    nowUtc >= snoozeRetryUtc)
                {
                    Snooze(
                        active,
                        active.PendingSnoozeOption,
                        active.PendingCustomSnoozeBeijing,
                        nowUtc);
                    continue;
                }

                if (active.NextCompletionRetryUtc is { } completionRetryUtc &&
                    nowUtc >= completionRetryUtc)
                {
                    CompleteNote(active, nowUtc);
                    continue;
                }

                if (active.NextPersistenceRetryUtc is { } retryUtc && nowUtc >= retryUtc)
                {
                    ConfirmRenderedOccurrence(active, nowUtc);
                }
            }
        }

        var dueOccurrences = _workspace.GetDueReminderOccurrences(nowUtc);
        var added = false;
        if (dueOccurrences.Count > 0)
        {
            CountdownSettings? settingsForOrdering = null;
            Dictionary<string, int>? countdownOrder = null;
            Dictionary<string, int>? noteOrder = null;
            foreach (var occurrence in dueOccurrences)
            {
                var source = occurrence.Source;
                var key = ActiveReminderOccurrenceKey.Create(occurrence);
                if (HasActiveRule(key.RuleId) || _active.ContainsKey(key))
                {
                    continue;
                }

                settingsForOrdering ??= _workspace.Snapshot.Settings;
                int recordOrder;
                if (source.Kind == ReminderSourceKind.Countdown)
                {
                    countdownOrder ??= BuildRecordOrder(settingsForOrdering.Countdowns, static countdown => countdown.Id);
                    recordOrder = countdownOrder.GetValueOrDefault(source.Id, int.MaxValue);
                }
                else
                {
                    noteOrder ??= BuildRecordOrder(settingsForOrdering.Notes, static note => note.Id);
                    recordOrder = noteOrder.GetValueOrDefault(source.Id, int.MaxValue);
                }

                Add(
                    key,
                    source,
                    recordOrder,
                    RuleOrder(source, key.RuleId));
                added = true;
            }
        }

        if (added)
        {
            if (_surface?.IsVisible != true)
            {
                ShowCenter();
            }

            // #215：窗口可见但未激活时闪烁任务栏按钮，不抢焦点。
            _surface?.NotifyReminderArrived();
        }
        _surface?.UpdateTime(nowUtc);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _workspace.StateChanged -= OnWorkspaceStateChanged;
        _active.Clear();
        if (_surface is { } surface)
        {
            DetachSurface(surface);
            TryForceCloseSurface(surface);
        }
    }

    private void OnWorkspaceStateChanged(object? sender, EventArgs eventArgs)
    {
        if (_disposed || _persistenceWriteInFlight)
        {
            return;
        }

        foreach (var active in _active.Values.ToArray())
        {
            if (!OccurrenceIsCurrent(active))
            {
                Remove(active);
            }
        }
    }

    private void Add(
        ActiveReminderOccurrenceKey key,
        ReminderSource source,
        int recordOrder,
        int ruleOrder)
    {
        var surface = EnsureCenter();
        var active = new ActiveReminder(key, source);
        _active.Add(key, active);
        try
        {
            surface.AddEntry(new ReminderCenterItem(key, source, recordOrder, ruleOrder));
        }
        catch
        {
            _active.Remove(key);
            if (_active.Count == 0 && !surface.IsVisible)
            {
                DetachSurface(surface);
                TryForceCloseSurface(surface);
            }

            throw;
        }
    }

    private IReminderCenterSurface EnsureCenter()
    {
        if (_surface is not null)
        {
            return _surface;
        }

        var surface = _surfaceFactory() ??
            throw new InvalidOperationException("提醒中心表面工厂返回了空实例。");
        AttachSurface(surface);
        return surface;
    }

    private void AttachSurface(IReminderCenterSurface surface)
    {
        _surface = surface;
        surface.EntryRendered += OnSurfaceEntryRendered;
        surface.AcknowledgeRequested += OnSurfaceAcknowledgeRequested;
        surface.AcknowledgeAllRequested += OnSurfaceAcknowledgeAllRequested;
        surface.SnoozeRequested += OnSurfaceSnoozeRequested;
        surface.CompleteRequested += OnSurfaceCompleteRequested;
        surface.OpenSourceRequested += OnSurfaceOpenSourceRequested;
        surface.RetryRequested += OnSurfaceRetryRequested;
        surface.Closed += OnSurfaceClosed;
    }

    private void DetachSurface(IReminderCenterSurface surface)
    {
        surface.EntryRendered -= OnSurfaceEntryRendered;
        surface.AcknowledgeRequested -= OnSurfaceAcknowledgeRequested;
        surface.AcknowledgeAllRequested -= OnSurfaceAcknowledgeAllRequested;
        surface.SnoozeRequested -= OnSurfaceSnoozeRequested;
        surface.CompleteRequested -= OnSurfaceCompleteRequested;
        surface.OpenSourceRequested -= OnSurfaceOpenSourceRequested;
        surface.RetryRequested -= OnSurfaceRetryRequested;
        surface.Closed -= OnSurfaceClosed;
        if (ReferenceEquals(_surface, surface))
        {
            _surface = null;
        }
    }

    private void OnSurfaceEntryRendered(object? sender, ReminderCenterEntryEventArgs args) =>
        OnEntryRendered(args.Key);

    private void OnSurfaceAcknowledgeRequested(object? sender, ReminderCenterEntryEventArgs args) =>
        OnAcknowledgeRequested(args.Key);

    private void OnSurfaceAcknowledgeAllRequested(object? sender, EventArgs args) =>
        OnAcknowledgeAllRequested();

    private void OnSurfaceSnoozeRequested(object? sender, ReminderCenterSnoozeEventArgs args) =>
        OnSnoozeRequested(args);

    private void OnSurfaceCompleteRequested(object? sender, ReminderCenterEntryEventArgs args) =>
        OnCompleteRequested(args.Key);

    private void OnSurfaceOpenSourceRequested(object? sender, ReminderCenterEntryEventArgs args) =>
        OnOpenSourceRequested(args.Key);

    private void OnSurfaceRetryRequested(object? sender, ReminderCenterEntryEventArgs args) =>
        OnRetryRequested(args.Key);

    private void OnSurfaceClosed(object? sender, EventArgs args)
    {
        if (sender is IReminderCenterSurface surface)
        {
            DetachSurface(surface);
        }
    }

    private void ShowCenter()
    {
        var surface = _surface ?? throw new InvalidOperationException("提醒中心尚未创建。");
        try
        {
            surface.Show();
        }
        catch
        {
            try
            {
                foreach (var key in _active.Keys)
                {
                    surface.RemoveEntry(key);
                }
            }
            finally
            {
                // 条目回滚自身抛异常时也必须清理协调器状态，否则会缓存半建表面。
                _active.Clear();
                DetachSurface(surface);
                TryForceCloseSurface(surface);
            }

            throw;
        }
    }

    private static void TryForceCloseSurface(IReminderCenterSurface surface)
    {
        try
        {
            surface.ForceClose();
        }
        catch
        {
            // 未展示或故障表面的收尾关闭不得掩盖原始异常，也不得在 Dispose 期间抛出。
        }
    }

    private void OnEntryRendered(ActiveReminderOccurrenceKey key)
    {
        if (_disposed || !_active.TryGetValue(key, out var active) || active.Rendered)
        {
            return;
        }

        active.Rendered = true;
        ConfirmRenderedOccurrence(active, _workspace.Snapshot.UtcNow);
    }

    private void ConfirmRenderedOccurrence(ActiveReminder active, DateTimeOffset nowUtc)
    {
        if (_disposed || !IsActive(active) || active.Confirmed || !active.Rendered)
        {
            return;
        }

        if (_persistenceWriteInFlight)
        {
            var delay = TimeSpan.FromSeconds(5);
            active.NextPersistenceRetryUtc ??= nowUtc.Add(delay);
            return;
        }

        DesktopWorkspaceChangeResult result;
        _persistenceWriteInFlight = true;
        try
        {
            result = _workspace.ConfirmReminderDisplayed(
                active.Source.Kind,
                active.Source.Id,
                active.Key.RuleId,
                active.Key.ScheduledUtc);
        }
        finally
        {
            _persistenceWriteInFlight = false;
        }

        if (result.Succeeded)
        {
            active.Confirmed = true;
            active.PersistenceFailureCount = 0;
            active.NextPersistenceRetryUtc = null;
            _surface?.SetDeliveryReady(active.Key);
            return;
        }

        active.PersistenceFailureCount++;
        var retryDelay = ReminderPersistenceRetrySchedule.GetDelay(active.PersistenceFailureCount);
        active.NextPersistenceRetryUtc = nowUtc.Add(retryDelay);
        _surface?.ShowPersistenceFailure(active.Key, ReminderPersistenceFailureKind.Delivery, retryDelay);
        _logError?.Invoke(
            "OneTimeReminderDeliveryPersistFailed",
            new IOException(result.Error));
    }

    private void OnAcknowledgeRequested(ActiveReminderOccurrenceKey key)
    {
        if (_disposed)
        {
            return;
        }

        if (_active.TryGetValue(key, out var active) &&
            active.Confirmed &&
            active.NextAcknowledgementRetryUtc is null &&
            active.NextSnoozeRetryUtc is null &&
            active.NextCompletionRetryUtc is null)
        {
            Acknowledge(active, _workspace.Snapshot.UtcNow);
        }
    }

    private void Acknowledge(ActiveReminder active, DateTimeOffset nowUtc)
    {
        if (_disposed || !IsActive(active) || !active.Confirmed)
        {
            return;
        }

        if (_persistenceWriteInFlight)
        {
            var delay = TimeSpan.FromSeconds(5);
            active.NextAcknowledgementRetryUtc ??= nowUtc.Add(delay);
            _surface?.ShowPersistenceFailure(active.Key, ReminderPersistenceFailureKind.Acknowledgement, delay);
            return;
        }

        DesktopWorkspaceChangeResult result;
        _persistenceWriteInFlight = true;
        try
        {
            result = _workspace.AcknowledgeReminder(
                active.Source.Kind,
                active.Source.Id,
                active.Key.RuleId,
                active.Key.ScheduledUtc);
        }
        finally
        {
            _persistenceWriteInFlight = false;
        }

        if (result.Succeeded)
        {
            Remove(active);
            return;
        }

        active.AcknowledgementFailureCount++;
        var retryDelay = ReminderPersistenceRetrySchedule.GetDelay(active.AcknowledgementFailureCount);
        active.NextAcknowledgementRetryUtc = nowUtc.Add(retryDelay);
        _surface?.ShowPersistenceFailure(active.Key, ReminderPersistenceFailureKind.Acknowledgement, retryDelay);
        _logError?.Invoke(
            "ReminderAcknowledgementPersistFailed",
            new IOException(result.Error));
    }

    private void OnAcknowledgeAllRequested()
    {
        if (_disposed)
        {
            return;
        }

        var eligible = _active.Values
            .Where(active =>
                active.Confirmed &&
                active.NextAcknowledgementRetryUtc is null &&
                active.NextSnoozeRetryUtc is null &&
                active.NextCompletionRetryUtc is null)
            .OrderBy(active => active.Key.ScheduledUtc)
            .ThenBy(active => active.Key.RuleId, StringComparer.Ordinal)
            .ToArray();
        if (eligible.Length == 0)
        {
            return;
        }

        AcknowledgeAll(eligible, _workspace.Snapshot.UtcNow);
    }

    private void AcknowledgeAll(IReadOnlyList<ActiveReminder> batch, DateTimeOffset nowUtc)
    {
        if (_disposed || batch.Count == 0)
        {
            return;
        }

        foreach (var active in batch)
        {
            active.AcknowledgementBatch = batch;
        }
        if (_persistenceWriteInFlight)
        {
            var delay = TimeSpan.FromSeconds(5);
            foreach (var active in batch)
            {
                active.NextAcknowledgementRetryUtc ??= nowUtc.Add(delay);
                _surface?.ShowPersistenceFailure(active.Key, ReminderPersistenceFailureKind.Acknowledgement, delay);
            }

            return;
        }

        DesktopWorkspaceChangeResult result;
        _persistenceWriteInFlight = true;
        try
        {
            result = _workspace.AcknowledgeReminders(batch
                .Select(active => new ReminderAcknowledgementRequest(
                    active.Source.Kind,
                    active.Source.Id,
                    active.Key.RuleId,
                    active.Key.ScheduledUtc))
                .ToArray());
        }
        finally
        {
            _persistenceWriteInFlight = false;
        }

        if (result.Succeeded)
        {
            foreach (var active in batch)
            {
                Remove(active);
            }

            return;
        }

        foreach (var active in batch)
        {
            active.AcknowledgementFailureCount++;
            var retryDelay = ReminderPersistenceRetrySchedule.GetDelay(active.AcknowledgementFailureCount);
            active.NextAcknowledgementRetryUtc = nowUtc.Add(retryDelay);
            _surface?.ShowPersistenceFailure(active.Key, ReminderPersistenceFailureKind.Acknowledgement, retryDelay);
        }

        _logError?.Invoke(
            "ReminderAcknowledgementPersistFailed",
            new IOException(result.Error));
    }

    private void OnSnoozeRequested(ReminderCenterSnoozeEventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        if (_active.TryGetValue(args.Key, out var active) &&
            active.Confirmed &&
            active.NextAcknowledgementRetryUtc is null &&
            active.NextSnoozeRetryUtc is null &&
            active.NextCompletionRetryUtc is null)
        {
            Snooze(active, args.Option, args.CustomBeijing, _workspace.Snapshot.UtcNow);
        }
    }

    private void Snooze(
        ActiveReminder active,
        ReminderSnoozeOption option,
        DateTimeOffset? customBeijing,
        DateTimeOffset nowUtc)
    {
        if (_disposed || !IsActive(active) || !active.Confirmed)
        {
            return;
        }

        if (_persistenceWriteInFlight)
        {
            var delay = TimeSpan.FromSeconds(5);
            active.PendingSnoozeOption = option;
            active.PendingCustomSnoozeBeijing = customBeijing;
            active.NextSnoozeRetryUtc ??= nowUtc.Add(delay);
            _surface?.ShowPersistenceFailure(active.Key, ReminderPersistenceFailureKind.Snooze, delay);
            return;
        }

        DesktopWorkspaceChangeResult result;
        _persistenceWriteInFlight = true;
        try
        {
            result = _workspace.SnoozeReminder(
                active.Source.Kind,
                active.Source.Id,
                active.Key.RuleId,
                active.Key.ScheduledUtc,
                option,
                customBeijing);
        }
        finally
        {
            _persistenceWriteInFlight = false;
        }

        if (result.Succeeded)
        {
            Remove(active);
            return;
        }

        if (RoutesToCustomSnoozeError(option, result))
        {
            active.PendingSnoozeOption = ReminderSnoozeOption.TenMinutes;
            active.PendingCustomSnoozeBeijing = null;
            active.SnoozeFailureCount = 0;
            active.NextSnoozeRetryUtc = null;
            _surface?.ShowCustomSnoozeError(active.Key, result.Error);
            return;
        }

        active.PendingSnoozeOption = option;
        active.PendingCustomSnoozeBeijing = customBeijing;
        active.SnoozeFailureCount++;
        var retryDelay = ReminderPersistenceRetrySchedule.GetDelay(active.SnoozeFailureCount);
        active.NextSnoozeRetryUtc = nowUtc.Add(retryDelay);
        _surface?.ShowPersistenceFailure(active.Key, ReminderPersistenceFailureKind.Snooze, retryDelay);
        _logError?.Invoke(
            "ReminderSnoozePersistFailed",
            new IOException(result.Error));
    }

    private void OnCompleteRequested(ActiveReminderOccurrenceKey key)
    {
        if (_disposed ||
            !_active.TryGetValue(key, out var active) ||
            !active.Confirmed ||
            active.NextAcknowledgementRetryUtc is not null ||
            active.NextSnoozeRetryUtc is not null ||
            active.NextCompletionRetryUtc is not null ||
            active.Source is not NoteReminderSource noteSource)
        {
            return;
        }

        if (!OccurrenceIsCurrent(active))
        {
            Remove(active);
            return;
        }

        var currentNoteText = FindSource(
            _workspace.Snapshot.Settings,
            ReminderSourceKind.Note,
            noteSource.Note.Id) is NoteReminderSource currentNote
            ? currentNote.Note.Text
            : noteSource.Note.Text;

        if (_surface is { } surface)
        {
            surface.ConfirmCompleteNote(active.Key, currentNoteText, () =>
            {
                if (_disposed || !IsActive(active) || !OccurrenceIsCurrent(active))
                {
                    if (!_disposed && IsActive(active))
                    {
                        Remove(active);
                    }

                    return false;
                }

                CompleteNote(active, _workspace.Snapshot.UtcNow);
                return true;
            });
            return;
        }

        CompleteNote(active, _workspace.Snapshot.UtcNow);
    }

    private void CompleteNote(ActiveReminder active, DateTimeOffset nowUtc)
    {
        if (_disposed ||
            !IsActive(active) ||
            !active.Confirmed ||
            active.Source is not NoteReminderSource noteSource)
        {
            return;
        }

        if (!OccurrenceIsCurrent(active))
        {
            Remove(active);
            return;
        }

        if (_persistenceWriteInFlight)
        {
            var delay = TimeSpan.FromSeconds(5);
            active.NextCompletionRetryUtc ??= nowUtc.Add(delay);
            _surface?.ShowPersistenceFailure(active.Key, ReminderPersistenceFailureKind.Completion, delay);
            return;
        }

        DesktopWorkspaceChangeResult result;
        _persistenceWriteInFlight = true;
        try
        {
            result = _workspace.Apply(new SetNoteCompletionChange(noteSource.Note.Id, true));
        }
        finally
        {
            _persistenceWriteInFlight = false;
        }

        if (result.Succeeded)
        {
            foreach (var noteOccurrence in _active.Values
                         .Where(candidate =>
                             candidate.Source is NoteReminderSource candidateNote &&
                             string.Equals(
                             candidateNote.Note.Id,
                             noteSource.Note.Id,
                             StringComparison.OrdinalIgnoreCase))
                         .ToArray())
            {
                Remove(noteOccurrence);
            }

            return;
        }

        active.CompletionFailureCount++;
        var retryDelay = ReminderPersistenceRetrySchedule.GetDelay(active.CompletionFailureCount);
        active.NextCompletionRetryUtc = nowUtc.Add(retryDelay);
        _surface?.ShowPersistenceFailure(active.Key, ReminderPersistenceFailureKind.Completion, retryDelay);
        _logError?.Invoke(
            "ReminderNoteCompletionPersistFailed",
            new IOException(result.Error));
    }

    private void OnOpenSourceRequested(ActiveReminderOccurrenceKey key)
    {
        if (_disposed || !_active.TryGetValue(key, out var active))
        {
            return;
        }

        if (FindSource(_workspace.Snapshot.Settings, active.Source.Kind, active.Source.Id) is null ||
            !OccurrenceIsCurrent(active))
        {
            Remove(active);
            return;
        }

        _openSource?.Invoke(active.Source.Kind, active.Source.Id);
    }

    private void OnRetryRequested(ActiveReminderOccurrenceKey key)
    {
        if (_disposed || _persistenceWriteInFlight || !_active.TryGetValue(key, out var active))
        {
            return;
        }

        if (!OccurrenceIsCurrent(active))
        {
            Remove(active);
            return;
        }

        var nowUtc = _workspace.Snapshot.UtcNow;
        if (active.NextAcknowledgementRetryUtc is not null)
        {
            if (active.AcknowledgementBatch is { } batch)
            {
                var remaining = ResolveActiveBatch(batch);
                if (remaining.Length > 0)
                {
                    AcknowledgeAll(remaining, nowUtc);
                }
            }
            else
            {
                Acknowledge(active, nowUtc);
            }

            return;
        }

        if (active.NextSnoozeRetryUtc is not null)
        {
            Snooze(
                active,
                active.PendingSnoozeOption,
                active.PendingCustomSnoozeBeijing,
                nowUtc);
            return;
        }

        if (active.NextCompletionRetryUtc is not null)
        {
            CompleteNote(active, nowUtc);
            return;
        }

        if (active.NextPersistenceRetryUtc is not null)
        {
            ConfirmRenderedOccurrence(active, nowUtc);
        }
    }

    private ActiveReminder[] ResolveActiveBatch(IReadOnlyList<ActiveReminder> batch)
    {
        var remaining = new List<ActiveReminder>(batch.Count);
        foreach (var member in batch)
        {
            if (!IsActive(member))
            {
                continue;
            }

            if (!OccurrenceIsCurrent(member))
            {
                Remove(member);
                continue;
            }

            remaining.Add(member);
        }

        return remaining.ToArray();
    }

    private void Remove(ActiveReminder active)
    {
        if (!IsActive(active))
        {
            return;
        }

        _active.Remove(active.Key);
        var surface = _surface;
        surface?.RemoveEntry(active.Key);
        if (_active.Count == 0 && surface?.IsVisible == true)
        {
            surface.CloseWhenEmpty();
        }
    }

    private bool OccurrenceIsCurrent(ActiveReminder active)
    {
        var settings = _workspace.Snapshot.Settings;
        var current = FindSource(settings, active.Source.Kind, active.Source.Id);
        var currentRule = current?.ReminderRules.FirstOrDefault(rule =>
            string.Equals(rule.Id, active.Key.RuleId, StringComparison.OrdinalIgnoreCase));
        var expectedRule = active.Source.ReminderRules.FirstOrDefault(rule =>
            string.Equals(rule.Id, active.Key.RuleId, StringComparison.OrdinalIgnoreCase));
        if (current is null ||
            current is NoteReminderSource { Note.IsCompleted: true } ||
            currentRule is null ||
            !ReminderRuleSchedule.AreEquivalent(currentRule, expectedRule))
        {
            return false;
        }

        if (!ReminderSchedule.IsOccurrence(
                currentRule,
                active.Key.ScheduledUtc,
                current.CountdownTargetUtc) &&
            !(active.Confirmed && currentRule is CountdownRelativeReminderRule))
        {
            return false;
        }

        if (!settings.ReminderStates.TryGetValue(currentRule.Id, out var state) ||
            state.HandledThroughUtc is not { } handledThroughUtc ||
            handledThroughUtc < active.Key.ScheduledUtc)
        {
            return true;
        }

        var occurrenceKey = ReminderOccurrenceKey.Create(
            currentRule,
            active.Key.ScheduledUtc).ToString();
        if (handledThroughUtc > active.Key.ScheduledUtc ||
            !string.Equals(
                state.LastDeliveredOccurrenceKey,
                occurrenceKey,
                StringComparison.Ordinal))
        {
            return false;
        }

        return !ReminderOccurrenceKey.TryParse(
                   state.LastDispositionOccurrenceKey,
                   out var disposition) ||
               disposition.ScheduledUtc < active.Key.ScheduledUtc;
    }

    private bool IsActive(ActiveReminder expected) =>
        _active.TryGetValue(expected.Key, out var current) && ReferenceEquals(current, expected);

    private bool HasActiveRule(string ruleId)
    {
        foreach (var active in _active.Values)
        {
            if (string.Equals(active.Key.RuleId, ruleId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static Dictionary<string, int> BuildRecordOrder<TRecord>(
        IReadOnlyList<TRecord> records,
        Func<TRecord, string> getId)
    {
        var order = new Dictionary<string, int>(records.Count, StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < records.Count; index++)
        {
            order[getId(records[index])] = index;
        }

        return order;
    }

    private static ReminderSource? FindSource(
        CountdownSettings settings,
        ReminderSourceKind sourceKind,
        string sourceId) =>
        sourceKind == ReminderSourceKind.Countdown
            ? settings.Countdowns
                .Where(countdown => string.Equals(
                    countdown.Id,
                    sourceId,
                    StringComparison.OrdinalIgnoreCase))
                .Select(static countdown => (ReminderSource)new CountdownReminderSource(countdown))
                .FirstOrDefault()
            : settings.Notes
                .Where(note => string.Equals(
                    note.Id,
                    sourceId,
                    StringComparison.OrdinalIgnoreCase))
                .Select(static note => (ReminderSource)new NoteReminderSource(note))
                .FirstOrDefault();

    private static int RuleOrder(ReminderSource source, string ruleId)
    {
        for (var index = 0; index < source.ReminderRules.Count; index++)
        {
            if (string.Equals(source.ReminderRules[index].Id, ruleId, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return int.MaxValue;
    }

    private sealed class ActiveReminder
    {
        public ActiveReminder(
            ActiveReminderOccurrenceKey key,
            ReminderSource source)
        {
            Key = key;
            Source = source;
        }

        public ActiveReminderOccurrenceKey Key { get; }

        public ReminderSource Source { get; }

        public bool Rendered { get; set; }

        public bool Confirmed { get; set; }

        public int PersistenceFailureCount { get; set; }

        public DateTimeOffset? NextPersistenceRetryUtc { get; set; }

        public int AcknowledgementFailureCount { get; set; }

        public DateTimeOffset? NextAcknowledgementRetryUtc { get; set; }

        public IReadOnlyList<ActiveReminder>? AcknowledgementBatch { get; set; }

        public ReminderSnoozeOption PendingSnoozeOption { get; set; }

        public DateTimeOffset? PendingCustomSnoozeBeijing { get; set; }

        public int SnoozeFailureCount { get; set; }

        public DateTimeOffset? NextSnoozeRetryUtc { get; set; }

        public int CompletionFailureCount { get; set; }

        public DateTimeOffset? NextCompletionRetryUtc { get; set; }
    }
}

public static class ReminderPersistenceRetrySchedule
{
    public static TimeSpan GetDelay(int failureCount) => failureCount switch
    {
        <= 0 => throw new ArgumentOutOfRangeException(nameof(failureCount)),
        1 => TimeSpan.FromSeconds(5),
        2 => TimeSpan.FromSeconds(10),
        3 => TimeSpan.FromSeconds(20),
        _ => TimeSpan.FromSeconds(30)
    };
}
