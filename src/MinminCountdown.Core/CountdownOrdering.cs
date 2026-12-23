namespace MinminCountdown.Core;

public static class CountdownOrdering
{
    private static readonly StringComparer IdentifierComparer = StringComparer.OrdinalIgnoreCase;

    // 倒计时展示排序：未到期总在已到期之前，已到期固定按截止时刻升序；
    // 自定义顺序模式下未到期先按 CustomCountdownOrderIds 排序，未列入项按截止时刻升序附在未到期末尾。
    // 基础存储列表保持原顺序不变，以保护提醒中心并列平局顺序。
    public static IReadOnlyList<CountdownRecord> Sort(
        IReadOnlyList<CountdownRecord> countdowns,
        CountdownOrderMode orderMode,
        IReadOnlyList<string> customOrderIds,
        DateTimeOffset nowUtc)
    {
        if (orderMode != CountdownOrderMode.Custom || customOrderIds.Count == 0)
        {
            return countdowns
                .OrderBy(record => record.TargetUtc > nowUtc ? 0 : 1)
                .ThenBy(record => record.TargetUtc)
                .ToArray();
        }

        var ranks = new Dictionary<string, int>(customOrderIds.Count, IdentifierComparer);
        for (var index = 0; index < customOrderIds.Count; index++)
        {
            var id = customOrderIds[index];
            if (!string.IsNullOrWhiteSpace(id))
            {
                ranks.TryAdd(id.Trim(), index);
            }
        }

        return countdowns
            .OrderBy(record => record.TargetUtc > nowUtc ? 0 : 1)
            .ThenBy(record => record.TargetUtc > nowUtc && ranks.TryGetValue(record.Id, out var rank)
                ? rank
                : int.MaxValue)
            .ThenBy(record => record.TargetUtc)
            .ToArray();
    }

    internal static bool TryPlanReorder(
        CountdownSettings current,
        IReadOnlyList<string>? orderedActiveIds,
        DateTimeOffset nowUtc,
        out IReadOnlyList<string> canonicalOrderIds,
        out bool changed,
        out string error)
    {
        canonicalOrderIds = Array.Empty<string>();
        changed = false;
        if (orderedActiveIds is null)
        {
            error = "未到期倒计时顺序列表不能为空。";
            return false;
        }

        var currentActiveIds = Sort(
                current.Countdowns,
                current.CountdownOrderMode,
                current.CustomCountdownOrderIds,
                nowUtc)
            .Where(record => record.TargetUtc > nowUtc)
            .Select(static record => record.Id)
            .ToArray();
        if (orderedActiveIds.Count != currentActiveIds.Length)
        {
            error = "倒计时列表已变化或包含已到期项，请重新调整顺序。";
            return false;
        }

        var activeById = currentActiveIds.ToDictionary(static id => id, static id => id, IdentifierComparer);
        var resolved = new List<string>(orderedActiveIds.Count);
        var seen = new HashSet<string>(IdentifierComparer);
        foreach (var candidateId in orderedActiveIds)
        {
            var trimmed = candidateId?.Trim();
            if (string.IsNullOrWhiteSpace(trimmed) ||
                !activeById.TryGetValue(trimmed, out var canonicalId) ||
                !seen.Add(canonicalId))
            {
                error = "倒计时列表已变化或包含已到期项，请重新调整顺序。";
                return false;
            }

            resolved.Add(canonicalId);
        }

        if (resolved.SequenceEqual(currentActiveIds, IdentifierComparer))
        {
            error = string.Empty;
            return true;
        }

        canonicalOrderIds = resolved;
        changed = true;
        error = string.Empty;
        return true;
    }

    internal static IReadOnlyList<string> BuildOrderAfterSave(
        CountdownSettings current,
        CountdownRecord? existing,
        CountdownRecord saved,
        DateTimeOffset nowUtc)
    {
        if (current.CountdownOrderMode != CountdownOrderMode.Custom)
        {
            return Array.Empty<string>();
        }

        if (saved.TargetUtc <= nowUtc)
        {
            return current.CustomCountdownOrderIds
                .Where(id => !IdentifierComparer.Equals(id, saved.Id))
                .ToArray();
        }

        // 编辑仍未到期的倒计时保留原位次；若原先未显式列入自定义列表，按编辑前可见未到期顺序物化以锁住原位次。
        if (existing is not null && existing.TargetUtc > nowUtc)
        {
            if (current.CustomCountdownOrderIds.Any(id => IdentifierComparer.Equals(id, existing.Id)))
            {
                return current.CustomCountdownOrderIds
                    .Select(id => IdentifierComparer.Equals(id, existing.Id) ? saved.Id : id)
                    .ToArray();
            }

            return Sort(current.Countdowns, current.CountdownOrderMode, current.CustomCountdownOrderIds, nowUtc)
                .Where(record => record.TargetUtc > nowUtc)
                .Select(record => IdentifierComparer.Equals(record.Id, existing.Id) ? saved.Id : record.Id)
                .ToArray();
        }

        // 新建未到期倒计时或将已到期倒计时改回未来时刻重新激活：清理旧标识并追加到未到期末尾。
        var activeBefore = Sort(
                current.Countdowns,
                current.CountdownOrderMode,
                current.CustomCountdownOrderIds,
                nowUtc)
            .Where(record => record.TargetUtc > nowUtc && !IdentifierComparer.Equals(record.Id, saved.Id))
            .Select(static record => record.Id)
            .ToList();
        activeBefore.Add(saved.Id);
        return activeBefore;
    }

    internal static IReadOnlyList<string> BuildOrderAfterDelete(
        CountdownSettings current,
        string deletedId)
    {
        if (current.CountdownOrderMode != CountdownOrderMode.Custom)
        {
            return Array.Empty<string>();
        }

        return current.CustomCountdownOrderIds
            .Where(id => !IdentifierComparer.Equals(id, deletedId))
            .ToArray();
    }

    internal static IReadOnlyList<string> BuildOrderAfterRestoreCountdown(
        CountdownSettings current,
        CountdownRecord restored,
        int? customOrderIndex)
    {
        if (current.CountdownOrderMode != CountdownOrderMode.Custom)
        {
            return Array.Empty<string>();
        }

        if (customOrderIndex is not int targetIndex)
        {
            return current.CustomCountdownOrderIds;
        }

        var list = current.CustomCountdownOrderIds
            .Where(id => !IdentifierComparer.Equals(id, restored.Id))
            .ToList();
        list.Insert(Math.Clamp(targetIndex, 0, list.Count), restored.Id);
        return list;
    }

    internal static IReadOnlyList<string> BuildOrderAfterRestoreCustomOrder(
        CountdownSettings current,
        IReadOnlyList<string>? previousCustomOrderIds,
        DateTimeOffset nowUtc)
    {
        var activeById = current.Countdowns
            .Where(record => record.TargetUtc > nowUtc)
            .ToDictionary(static record => record.Id, static record => record.Id, IdentifierComparer);
        var restored = new List<string>(activeById.Count);
        var seen = new HashSet<string>(IdentifierComparer);
        if (previousCustomOrderIds is not null)
        {
            foreach (var candidateId in previousCustomOrderIds)
            {
                var trimmed = candidateId?.Trim();
                if (!string.IsNullOrWhiteSpace(trimmed) &&
                    activeById.TryGetValue(trimmed, out var canonicalId) &&
                    seen.Add(canonicalId))
                {
                    restored.Add(canonicalId);
                }
            }
        }

        foreach (var record in current.Countdowns
                     .Where(record => record.TargetUtc > nowUtc && !seen.Contains(record.Id))
                     .OrderBy(static record => record.TargetUtc))
        {
            restored.Add(record.Id);
        }

        return restored;
    }

    internal static int? FindCustomOrderIndex(CountdownSettings current, string countdownId)
    {
        if (current.CountdownOrderMode != CountdownOrderMode.Custom)
        {
            return null;
        }

        for (var index = 0; index < current.CustomCountdownOrderIds.Count; index++)
        {
            if (IdentifierComparer.Equals(current.CustomCountdownOrderIds[index], countdownId))
            {
                return index;
            }
        }

        return null;
    }
}
