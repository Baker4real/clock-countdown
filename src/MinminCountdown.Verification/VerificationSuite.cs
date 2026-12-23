using System.Diagnostics;
using System.Text.Json;
using System.Text;
using MinminCountdown.Core;

namespace MinminCountdown.Verification;

internal static class VerificationSuite
{
    public static IReadOnlyList<VerificationResult> RunAll(string? externalSettingsPath)
    {
        var results = new List<VerificationResult>();
        Run(results, "notes-share-status-date-and-reverse-insertion-order-without-mutation", VerifyNoteOrdering);
        Run(results, "countdown-ordering-respects-active-expired-partition-and-custom-fallback", VerifyCountdownOrdering);
        Run(results, "visible-date-full-moments-use-beijing-and-spaced-chinese-dates", VerifyVisibleFullDates);
        Run(results, "visible-date-note-groups-preserve-relative-labels-and-years", VerifyVisibleNoteGroups);
        Run(results, "confirmation-copy-uses-chinese-corner-quotes", VerifyConfirmationCopyUsesChineseCornerQuotes);
        foreach (var fixture in SettingsFixtures.AllVersions)
        {
            Run(
                results,
                $"schema-v{fixture.Version}-migrates-to-canonical-v11",
                () => VerifySchemaMigration(fixture.Version, fixture.Json));
        }

        Run(results, "legacy-theme-preference-defaults-to-auto-and-v9-v10-are-preserved", VerifyLegacyThemePreferenceDefaultsToAuto);
        Run(results, "any-theme-preference-value-loads-without-error", VerifyAnyThemePreferenceValueLoadsWithoutError);
        Run(results, "canonical-v11-is-stable", VerifyCanonicalVersionSevenIsStable);
        Run(results, "schema-v7-reminder-migrates-to-v11-fixed-interval", VerifyVersionSevenReminderMigration);
        Run(results, "schema-v8-reminder-branches-reject-foreign-fields", VerifyVersionEightReminderBranchesAreStrict);
        Run(results, "schema-v9-reminders-migrate-to-stable-v11-rules", VerifyVersionNineReminderMigration);
        Run(results, "schema-v10-multiple-rules-migrate-to-v11-with-deadline-order", VerifyVersionTenMigration);
        Run(results, "schema-v11-custom-countdown-order-round-trips-stably", VerifyVersionElevenRoundTrip);
        Run(results, "v11-countdown-order-negative-cases-are-rejected", VerifyVersionElevenOrderNegativeCases);
        Run(results, "deployment-equivalence-unchanged-settings-match-pinned-expectation", VerifyDeploymentEquivalenceUnchanged);
        foreach (var fixture in DeploymentEquivalenceFixtures.Versions)
        {
            Run(
                results,
                $"deployment-equivalence-v{fixture.Version}-matches-pinned-expectation",
                () => VerifyDeploymentEquivalenceVersion(fixture));
        }

        foreach (var fixture in DeploymentEquivalenceFixtures.Cases)
        {
            Run(
                results,
                $"deployment-equivalence-{fixture.Name}-matches-pinned-expectation",
                () => VerifyDeploymentEquivalenceMutation(fixture));
        }

        Run(results, "schema-v10-countdown-relative-rules-round-trip-at-bounds", VerifyCountdownRelativeRulesRoundTrip);
        Run(results, "schema-v10-calendar-rules-round-trip-as-typed-subset", VerifyCalendarRulesRoundTrip);
        Run(results, "ical-net-calendar-occurrences-use-beijing-time-and-collapse-missed-runs", VerifyCalendarOccurrences);
        Run(results, "calendar-rules-reject-unsupported-shapes-and-misaligned-cursors", VerifyCalendarRulesAreStrict);
        Run(results, "schema-v10-disposition-and-snooze-round-trip-stably", VerifyVersionTenDispositionAndSnoozeRoundTrip);
        Run(results, "schema-v9-repeat-migration-uses-injected-clock", VerifyVersionNineRepeatMigrationClock);
        Run(results, "v10-rule-and-state-negative-cases-are-rejected", VerifyVersionTenStrictNegativeCases);
        Run(results, "v10-cursors-align-with-rule-occurrences", VerifyVersionTenCursorsAlignWithOccurrences);
        Run(results, "v10-interval-json-numbers-are-strict", VerifyVersionTenIntervalJsonNumbersAreStrict);
        Run(results, "occurrence-key-round-trips-canonically", VerifyOccurrenceKeyRoundTrip);
        Run(results, "absolute-once-cursor-before-schedule-is-rejected", VerifyAbsoluteOnceCursorBeforeScheduleIsRejected);
        Run(results, "dangling-reminder-state-is-rejected", VerifyDanglingReminderStateIsRejected);
        Run(results, "legacy-case-insensitive-values-are-canonicalized", VerifyLegacyCaseInsensitiveValuesAreCanonicalized);
        Run(results, "invalid-settings-are-rejected", VerifyInvalidSettingsAreRejected);
        Run(results, "save-writes-canonical-v11-as-utf8-no-bom", VerifySaveWritesUtf8NoBom);
        Run(results, "startup-restores-v10-and-v11-backups-preserving-countdown-order", VerifyStartupRestoresV10AndV11BackupsPreservingOrder);
        Run(results, "save-keeps-two-prior-legal-settings-generations", VerifySaveKeepsTwoPriorLegalGenerations);
        Run(results, "save-history-preflight-does-not-consume-domain-clock", VerifySaveHistoryPreflightDoesNotConsumeDomainClock);
        Run(results, "first-save-retries-transient-temporary-file-lock", VerifyFirstSaveRetriesTransientTemporaryFileLock);
        Run(results, "save-waits-out-scan-locks-beyond-short-retry", VerifySaveWaitsOutScanLocksBeyondShortRetry);
        Run(results, "save-lock-failure-names-operation-and-paths", VerifySaveLockFailureNamesOperationAndPaths);
        Run(results, "startup-prefers-missing-or-strict-valid-main", VerifyStartupPrefersMissingOrStrictValidMain);
        Run(results, "startup-occupied-settings-path-never-starts-empty", VerifyStartupOccupiedSettingsPathNeverStartsEmpty);
        Run(results, "startup-recovery-writes-require-explicit-authorization", VerifyStartupRecoveryWritesRequireExplicitAuthorization);
        Run(results, "startup-restores-latest-legal-backup-after-confirmation", VerifyStartupRestoresLatestLegalBackupAfterConfirmation);
        Run(results, "startup-readback-failure-rolls-back-recovery", VerifyStartupReadbackFailureRollsBackRecovery);
        Run(results, "startup-failed-readback-and-rollback-preserves-original-main-artifact", VerifyStartupFailedReadbackAndRollbackPreservesOriginalMainArtifact);
        Run(results, "startup-main-disappearance-after-prompt-never-starts-empty", VerifyStartupMainDisappearanceAfterPromptNeverStartsEmpty);
        Run(results, "startup-refusal-or-no-backup-never-writes", VerifyStartupRefusalOrNoBackupNeverWrites);
        Run(results, "startup-readonly-or-unreadable-main-never-overwrites", VerifyStartupReadOnlyOrUnreadableMainNeverOverwrites);
        Run(results, "startup-acl-denied-main-enters-backup-recovery", VerifyStartupAclDeniedMainEntersBackupRecovery);
        Run(results, "startup-real-filesystem-acl-denial-enters-recovery", VerifyStartupRealFilesystemAclDenialEntersRecovery);
        Run(results, "invalid-main-never-enters-backup-history", VerifyInvalidMainNeverEntersBackupHistory);
        Run(results, "replacement-failure-preserves-main-and-backup-generations", VerifyReplacementFailurePreservesMainAndBackupGenerations);
        Run(results, "failed-backup-rollback-preserves-artifact-and-blocks-next-save", VerifyFailedBackupRollbackPreservesArtifactAndBlocksNextSave);
        Run(results, "failed-write-preserves-existing-settings", VerifyFailedWritePreservesExistingSettings);
        Run(results, "replacement-failure-preserves-existing-settings", VerifyReplacementFailurePreservesExistingSettings);
        Run(results, "settings-mutex-name-uses-stable-contract", VerifySettingsMutexName);
        Run(results, "desktop-workspace-snapshot-is-frozen-and-filter-raises-one-change", VerifyDesktopWorkspaceSnapshotAndFilter);
        Run(results, "desktop-workspace-filter-is-one-normalized-immutable-value", VerifyDesktopWorkspaceFilterIsOneNormalizedValue);
        Run(results, "desktop-workspace-failed-commit-changes-neither-memory-nor-disk", VerifyDesktopWorkspaceFailedCommitChangesNothing);
        Run(results, "desktop-workspace-observer-failure-surfaces-after-commit", VerifyDesktopWorkspaceObserverFailureSurfacesAfterCommit);
        Run(results, "desktop-workspace-compatible-once-edit-keeps-rule-id-and-delivery", VerifyDesktopWorkspaceCompatibleOnceEditKeepsRuleId);
        Run(results, "desktop-workspace-multi-rule-note-keeps-rules-and-states", VerifyDesktopWorkspaceMultiRuleNoteKeepsRulesAndStates);
        Run(results, "desktop-workspace-note-due-rules-stay-independent", VerifyDesktopWorkspaceNoteDueRulesStayIndependent);
        Run(results, "desktop-workspace-countdown-relative-reminders-follow-target", VerifyDesktopWorkspaceCountdownRelativeReminders);
        Run(results, "desktop-workspace-undo-snapshot-is-taken-at-commit", VerifyDesktopWorkspaceUndoSnapshotIsTakenAtCommit);
        Run(results, "desktop-workspace-undo-slot-keeps-only-latest-offer", VerifyDesktopWorkspaceUndoSlotKeepsOnlyLatestOffer);
        Run(results, "desktop-workspace-undo-expires-at-ten-seconds-of-workspace-clock", VerifyDesktopWorkspaceUndoExpiresAtTenSeconds);
        Run(results, "desktop-workspace-undo-hold-pauses-only-offering-surface", VerifyDesktopWorkspaceUndoHoldPausesOnlyOfferingSurface);
        Run(results, "desktop-workspace-undo-failures-keep-offer-and-timing", VerifyDesktopWorkspaceUndoFailuresKeepOfferAndTiming);
        Run(results, "desktop-workspace-batch-undo-restores-order-and-states", VerifyDesktopWorkspaceBatchUndoRestoresOrderAndStates);
        Run(results, "desktop-workspace-countdown-reorder-baseline-noop-and-dynamic-placement", VerifyDesktopWorkspaceCountdownReorderAndDynamicPlacement);
        Run(results, "desktop-workspace-reset-countdown-order-undo-slot-and-atomic-rollback", VerifyDesktopWorkspaceResetCountdownOrderUndoAndRollback);
        Run(results, "desktop-workspace-snapshot-caches-time-independent-projections-and-invalidates-on-mutations", VerifyDesktopWorkspaceSnapshotTimeIndependentCaching);
        Run(results, "desktop-workspace-snapshot-cache-matches-uncached-oracle-across-mutations-filters-and-expiry", VerifyDesktopWorkspaceSnapshotEquivalenceAndExpiryInvalidation);
        Run(results, "reminder-scheduler-next-due-gating-skips-idle-calendar-scans-and-realigns-immediately", VerifyReminderSchedulerNextDueGating);
        Run(results, "reminder-due-scan-matches-uncached-oracle-across-all-rule-types-and-clock-transitions", VerifyReminderDueScanMatchesUncachedOracle);
        Run(results, "reminder-occurrences-keep-base-tie-break-order-across-custom-ordering", VerifyReminderTieBreakInvarianceAcrossCustomOrdering);
        Run(results, "floating-countdown-projection-rows-and-primary", VerifyFloatingCountdownProjectionRowsAndPrimary);
        Run(results, "floating-countdown-projection-filter-scopes", VerifyFloatingCountdownProjectionFilterScopes);
        Run(results, "floating-countdown-projection-keys-and-signature", VerifyFloatingCountdownProjectionKeysAndSignature);
        Run(results, "floating-countdown-projection-follows-custom-order-and-workday-precedence", VerifyFloatingCountdownProjectionCustomOrdering);
        Run(results, "reminder-rule-preview-builder-and-plain-errors", VerifyReminderRulePreviewBuilderAndPlainErrors);
        if (externalSettingsPath is not null)
        {
            Run(
                results,
                "external-settings-fixture-round-trips-without-mutation",
                () => VerifyExternalSettingsFixture(externalSettingsPath));
        }

        return results;
    }

    private static void VerifyConfirmationCopyUsesChineseCornerQuotes()
    {
        Equal(
            "确定删除「发布检查单」吗？删除后 10 秒内可撤销。",
            ConfirmationCopy.Delete("发布检查单"),
            "删除确认对象名称使用中文直角引号");
        Equal(
            "确定完成「整理周报」吗？完成后将停止后续提醒，并清除该便签在提醒中心的全部条目。",
            ConfirmationCopy.Complete("整理周报"),
            "完成确认对象名称使用中文直角引号");
    }

    private static void VerifyNoteOrdering()
    {
        var notes = new[]
        {
            new NoteRecord("older", "较早日期", "2034-05-05", false, [], NoReminder.Instance),
            new NoteRecord("same-first", "A 先添加", "2034-05-06", false, [], NoReminder.Instance),
            new NoteRecord("done-first", "A 已完成先添加", "2034-05-07", true, [], NoReminder.Instance),
            new NoteRecord("undated", "无日期", null, false, [], NoReminder.Instance),
            new NoteRecord("done-undated", "已完成无日期", null, true, [], NoReminder.Instance),
            new NoteRecord("same-last", "Z 后添加", "2034-05-06", false, [], NoReminder.Instance),
            new NoteRecord("done-last", "Z 已完成后添加", "2034-05-07", true, [], NoReminder.Instance)
        };
        var original = notes.ToArray();
        const string expected = "same-last,same-first,older,undated,done-last,done-first,done-undated";
        Equal(expected, string.Join(",", NoteOrdering.Sort(notes).Select(note => note.Id)), "共享便签排序");
        Equal(true, notes.SequenceEqual(original), "排序不改原始添加顺序或记录");
        notes[1] = notes[1] with { Text = "ZZZ 编辑正文不改变添加顺序" };
        Equal(expected, string.Join(",", NoteOrdering.Sort(notes).Select(note => note.Id)), "正文编辑不改变同日顺序");
    }

    private static void VerifyCountdownOrdering()
    {
        var nowUtc = new DateTimeOffset(2034, 5, 6, 1, 0, 0, TimeSpan.Zero);
        var records = new[]
        {
            new CountdownRecord("exp-late", "较晚到期", nowUtc.AddMinutes(-5), []),
            new CountdownRecord("act-far", "最远目标", nowUtc.AddDays(10), []),
            new CountdownRecord("act-soon", "最近目标", nowUtc.AddHours(1), []),
            new CountdownRecord("exp-early", "较早到期", nowUtc.AddHours(-2), []),
            new CountdownRecord("act-mid", "中间目标", nowUtc.AddDays(3), []),
            new CountdownRecord("act-exact-now", "恰好此刻到期", nowUtc, [])
        };
        var snapshotBefore = records.ToArray();

        // 按截止时间模式：未到期严格在已到期之前，各自按截止时刻升序。
        var byDeadline = CountdownOrdering.Sort(records, CountdownOrderMode.ByDeadline, [], nowUtc);
        SequenceEqual(
            ["act-soon", "act-mid", "act-far", "exp-early", "exp-late", "act-exact-now"],
            byDeadline.Select(static r => r.Id).ToArray(),
            "按截止时间排序硬分区");
        Equal(true, records.SequenceEqual(snapshotBefore), "排序不改变基础数组存储顺序");

        // 自定义模式：已列入的未到期按自定义序（忽略大小写），未列入的未到期按截止时刻附在未到期末尾；
        // 自定义列表中残留的已到期项仍强制落回已到期分区按截止时刻升序。
        var custom = CountdownOrdering.Sort(
            records,
            CountdownOrderMode.Custom,
            ["exp-early", "ACT-FAR", "act-exact-now"],
            nowUtc);
        SequenceEqual(
            ["act-far", "act-soon", "act-mid", "exp-early", "exp-late", "act-exact-now"],
            custom.Select(static r => r.Id).ToArray(),
            "自定义模式硬分区与未列入兜底");
        Equal(true, records.SequenceEqual(snapshotBefore), "自定义排序仍不改变基础数组存储顺序");
    }

    private static void VerifyDeploymentEquivalenceUnchanged()
    {
        var settings = Encoding.UTF8.GetBytes(SettingsFixtures.VersionEleven);
        var result = SettingsDeploymentEquivalence.Evaluate(
            settings,
            settings,
            new DateTimeOffset(2031, 9, 10, 2, 16, 0, TimeSpan.Zero));

        Equal(true, result.Equivalent, "未变化设置等价");
        Equal("unchanged", result.ReasonCategory, "未变化设置原因类别");
    }

    private static void VerifyDeploymentEquivalenceVersion(DeploymentVersionFixture fixture)
    {
        var result = SettingsDeploymentEquivalence.Evaluate(
            Encoding.UTF8.GetBytes(fixture.BeforeJson),
            Encoding.UTF8.GetBytes(fixture.AfterJson),
            DeploymentEquivalenceFixtures.MigrationUtc);
        Equal(fixture.ExpectedEquivalent, result.Equivalent, $"v{fixture.Version} 部署等价结论");
        Equal(fixture.ExpectedReason, result.ReasonCategory, $"v{fixture.Version} 原因类别");
    }

    private static void VerifyDeploymentEquivalenceMutation(DeploymentMutationFixture fixture)
    {
        var before = DeploymentEquivalenceFixtures.BeforeJson(fixture.Version);
        var after = DeploymentEquivalenceFixtures.MutateAfter(
            DeploymentEquivalenceFixtures.AfterJson(fixture.Version),
            fixture.Mutation);
        var result = SettingsDeploymentEquivalence.Evaluate(
            Encoding.UTF8.GetBytes(before),
            Encoding.UTF8.GetBytes(after),
            DeploymentEquivalenceFixtures.MigrationUtc);

        Equal(fixture.ExpectedEquivalent, result.Equivalent, $"{fixture.Name} 等价结论");
        Equal(fixture.ExpectedReason, result.ReasonCategory, $"{fixture.Name} 原因类别");
    }

    private static void VerifySchemaMigration(int version, string json)
    {
        var guidSource = new FixedGuidSource(Guid.Parse("11111111-2222-3333-4444-555555555555"));
        var result = SettingsContract.Deserialize(
            json,
            guidSource,
            migrationUtc: new DateTimeOffset(2031, 9, 10, 2, 16, 0, TimeSpan.Zero));

        Equal(version, result.SourceSchemaVersion, "来源 schema 版本");
        Equal(version != SettingsSchema.CurrentVersion, result.Migrated, "迁移标志");
        Equal(CountdownOrderMode.ByDeadline, result.Settings.CountdownOrderMode, $"v{version} 迁移默认排序模式");
        Equal(0, result.Settings.CustomCountdownOrderIds.Count, $"v{version} 迁移默认自定义顺序为空");
        var canonicalJson = SettingsContract.SerializeCanonical(result.Settings);
        using var canonical = JsonDocument.Parse(canonicalJson);
        Equal(11, canonical.RootElement.GetProperty("schemaVersion").GetInt32(), "规范 schema 版本");
        Equal(
            SettingsSchema.ChinaStandardTimeZoneId,
            canonical.RootElement.GetProperty("timeZoneId").GetString(),
            "规范时区");
        Equal("ByDeadline", canonical.RootElement.GetProperty("countdownOrderMode").GetString(), $"v{version} 规范排序模式");
        Equal(0, canonical.RootElement.GetProperty("customCountdownOrderIds").GetArrayLength(), $"v{version} 规范自定义列表");

        var expectedCountdown = version switch
        {
            1 => new ExpectedCountdown(
                "11111111222233334444555555555555",
                "我的倒计时",
                "2030-01-02T03:04:05.0000000+00:00",
                []),
            2 => new ExpectedCountdown(
                "countdown-v2",
                "版本二倒计时",
                "2030-02-03T04:05:06.0000000+00:00",
                []),
            3 => new ExpectedCountdown(
                "countdown-v3",
                "版本三倒计时",
                "2030-03-04T05:06:07.0000000+00:00",
                []),
            4 => new ExpectedCountdown(
                "countdown-v4",
                "版本四倒计时",
                "2030-04-05T06:07:08.0000000+00:00",
                []),
            5 => new ExpectedCountdown(
                "countdown-v5",
                "版本五倒计时",
                "2030-05-06T07:08:09.0000000+00:00",
                ["tag-work"]),
            6 => new ExpectedCountdown(
                "countdown-v6",
                "版本六倒计时",
                "2030-06-07T08:09:10.0000000+00:00",
                []),
            7 => new ExpectedCountdown(
                "countdown-v7",
                "版本七倒计时",
                "2030-07-08T09:10:11.0000000+00:00",
                ["tag-focus"]),
            8 => new ExpectedCountdown(
                "countdown-v8",
                "版本八倒计时",
                "2030-08-09T10:11:12.0000000+00:00",
                ["tag-focus"]),
            9 => new ExpectedCountdown(
                "countdown-v9",
                "版本九倒计时",
                "2031-09-10T11:12:13.0000000+00:00",
                []),
            10 => new ExpectedCountdown(
                "countdown-v10",
                "版本十倒计时",
                "2032-10-11T12:13:14.0000000+00:00",
                []),
            _ => throw new VerificationException($"测试不支持 schema v{version}。")
        };
        VerifyCountdown(result.Settings.Countdowns.Single(), expectedCountdown, version);
        VerifyPreferences(result.Settings.Preferences, version);
        VerifyNotesAndTags(result.Settings, version);

        var canonicalReload = SettingsContract.Deserialize(canonicalJson);
        Equal(11, canonicalReload.SourceSchemaVersion, $"v{version} canonical reload schema");
        Equal(false, canonicalReload.Migrated, $"v{version} canonical reload 迁移标志");
        Equal(CountdownOrderMode.ByDeadline, canonicalReload.Settings.CountdownOrderMode, $"v{version} canonical reload 排序模式");
        Equal(0, canonicalReload.Settings.CustomCountdownOrderIds.Count, $"v{version} canonical reload 自定义顺序");
        VerifyCountdown(canonicalReload.Settings.Countdowns.Single(), expectedCountdown, version);
        VerifyPreferences(canonicalReload.Settings.Preferences, version);
        VerifyNotesAndTags(canonicalReload.Settings, version);
    }

    private static void VerifyCountdown(
        CountdownRecord actual,
        ExpectedCountdown expected,
        int version)
    {
        Equal(expected.Id, actual.Id, $"v{version} 倒计时 ID");
        Equal(expected.Name, actual.Name, $"v{version} 倒计时名称");
        Equal(
            DateTimeOffset.Parse(expected.TargetUtc).ToUniversalTime(),
            actual.TargetUtc,
            $"v{version} 倒计时 UTC 截止时间");
        SequenceEqual(expected.TagIds, actual.TagIds, $"v{version} 倒计时标签关联");
    }

    private static void VerifyPreferences(CountdownPreferences actual, int version)
    {
        var expected = version switch
        {
            1 or 2 => new ExpectedPreferences("Second", 0m, "09:00", "18:00"),
            3 => new ExpectedPreferences("Minute", 12345.67m, "08:30", "17:45"),
            4 => new ExpectedPreferences("Hour", 8800m, "09:00", "18:00"),
            5 => new ExpectedPreferences("Second", 10000m, "09:15", "18:15"),
            6 => new ExpectedPreferences("Day", 15000m, "08:00", "17:00"),
            7 => new ExpectedPreferences("Second", 20000.50m, "09:00", "18:30"),
            8 or 9 => new ExpectedPreferences("Second", 20000.50m, "09:00", "18:30"),
            10 => new ExpectedPreferences("Minute", 18000m, "08:30", "17:30"),
            _ => throw new VerificationException($"测试不支持 schema v{version}。")
        };
        Equal(expected.DisplayPrecision, actual.DisplayPrecision, $"v{version} 显示精度");
        Equal(expected.MonthlySalary, actual.MonthlySalary, $"v{version} 月薪");
        Equal(TimeSpan.Parse(expected.WorkStart), actual.WorkStart, $"v{version} 上班时间");
        Equal(TimeSpan.Parse(expected.WorkEnd), actual.WorkEnd, $"v{version} 下班时间");
    }

    private static void VerifyNotesAndTags(CountdownSettings actual, int version)
    {
        if (version == 10)
        {
            var note = actual.Notes.Single();
            Equal("note-v10", note.Id, "v10 便签 ID");
            Equal("版本十便签", note.Text, "v10 便签正文");
            Equal("2032-10-11", note.Date, "v10 便签日期");
            Equal(false, note.IsCompleted, "v10 便签完成状态");
            Equal(0, note.TagIds.Count, "v10 便签空标签关联");
            Equal(2, note.ReminderRules.Count, "v10 便签提醒规则数量");
            Equal(0, actual.Tags.Count, "v10 空标签库");
            return;
        }

        if (version == 9)
        {
            Equal(4, actual.Notes.Count, "v9 便签数量");
            SequenceEqual(
                ["note-v9-none", "note-v9-pending", "note-v9-delivered", "note-v9-repeat"],
                actual.Notes.Select(static note => note.Id).ToArray(),
                "v9 便签 ID");
            Equal(true, actual.Notes.All(static note => note.TagIds.Count == 0), "v9 便签空标签关联");
            Equal(0, actual.Tags.Count, "v9 空标签库");
            return;
        }

        if (version < 4)
        {
            Equal(0, actual.Notes.Count, $"v{version} 便签数量");
        }
        else
        {
            var note = actual.Notes.Single();
            Equal($"note-v{version}", note.Id, $"v{version} 便签 ID");
            Equal($"版本{ChineseVersionName(version)}便签", note.Text, $"v{version} 便签正文");
            Equal(version == 4, note.IsCompleted, $"v{version} 便签完成状态");
            Equal(version switch
            {
                6 => "2030-06-07",
                7 => "2030-07-08",
                8 => "2030-08-09",
                _ => null
            }, note.Date, $"v{version} 便签日期");
            SequenceEqual(version switch
            {
                5 => ["tag-work"],
                6 => ["tag-life"],
                7 or 8 => ["tag-focus"],
                _ => []
            }, note.TagIds, $"v{version} 便签标签关联");
            Equal(version == 7 ? 30 : null, note.ReminderIntervalMinutes, $"v{version} 提醒间隔");
            Equal(
                version == 7
                    ? DateTimeOffset.Parse("2030-07-08T01:00:00.0000000+00:00")
                    : null,
                note.ReminderStartUtc,
                $"v{version} 提醒起点");
        }

        if (version < 5)
        {
            Equal(0, actual.Tags.Count, $"v{version} 标签数量");
            return;
        }

        var tag = actual.Tags.Single();
        var expectedTag = version switch
        {
            5 => new TagRecord("tag-work", "工作", "#FF8A70"),
            6 => new TagRecord("tag-life", "生活", null),
            7 or 8 => new TagRecord("tag-focus", "专注", "#FFD36B"),
            _ => throw new VerificationException($"测试不支持 schema v{version}。")
        };
        Equal(expectedTag.Id, tag.Id, $"v{version} 标签 ID");
        Equal(expectedTag.Name, tag.Name, $"v{version} 标签名称");
        Equal(expectedTag.Color, tag.Color, $"v{version} 标签颜色");
    }

    private static string ChineseVersionName(int version)
    {
        return version switch
        {
            4 => "四",
            5 => "五",
            6 => "六",
            7 => "七",
            8 => "八",
            _ => throw new VerificationException($"没有 schema v{version} 的中文名称。")
        };
    }

    private static void VerifyLegacyThemePreferenceDefaultsToAuto()
    {
        foreach (var fixture in SettingsFixtures.AllVersions)
        {
            var loaded = SettingsContract.Deserialize(fixture.Json);
            var expected = fixture.Version switch
            {
                9 => ThemePreferenceMode.Night,
                10 => ThemePreferenceMode.Day,
                _ => ThemePreferenceMode.Auto
            };
            Equal(expected, loaded.Settings.Preferences.ThemePreference, $"v{fixture.Version} 主题偏好");
            using var canonical = JsonDocument.Parse(SettingsContract.SerializeCanonical(loaded.Settings));
            Equal(11, canonical.RootElement.GetProperty("schemaVersion").GetInt32(), $"v{fixture.Version} 规范 schema");
            Equal(expected.ToString(), canonical.RootElement.GetProperty("themePreference").GetString(), $"v{fixture.Version} 规范主题偏好");
        }
    }

    private static void VerifyAnyThemePreferenceValueLoadsWithoutError()
    {
        // 主题迁移：Auto/Night 及未知值都按日间解释，启动不报错、不丢数据。
        var settings = SettingsFixtures.VersionEleven;
        foreach (var preference in new[] { "Auto", "Day", "Night", "Nightfall", "" })
        {
            var json = SetThemePreference(settings, preference);
            var loaded = SettingsContract.Deserialize(json);
            var canonical = SettingsContract.SerializeCanonical(loaded.Settings);
            var reloaded = SettingsContract.Deserialize(canonical);
            Equal(
                SettingsContract.SerializeCanonical(reloaded.Settings),
                canonical,
                $"主题偏好 {preference} 规范化结果稳定");
        }
    }

    private static string SetThemePreference(string json, string preference)
    {
        using var document = JsonDocument.Parse(json);
        var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (string.Equals(property.Name, "themePreference", StringComparison.Ordinal))
                {
                    writer.WriteString("themePreference", preference);
                }
                else
                {
                    property.WriteTo(writer);
                }
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void VerifyCanonicalVersionSevenIsStable()
    {
        var loaded = SettingsContract.Deserialize(SettingsFixtures.VersionSeven);
        var first = SettingsContract.SerializeCanonical(loaded.Settings);
        var second = SettingsContract.SerializeCanonical(SettingsContract.Deserialize(first).Settings);
        Equal(first, second, "连续规范化结果");

        using var document = JsonDocument.Parse(first);
        var root = document.RootElement;
        Equal(11, root.GetProperty("schemaVersion").GetInt32(), "schemaVersion");
        Equal(1, root.GetProperty("tags").GetArrayLength(), "标签数量");
        Equal(1, root.GetProperty("countdowns").GetArrayLength(), "倒计时数量");
        Equal(1, root.GetProperty("notes").GetArrayLength(), "便签数量");
    }

    private static void VerifyVersionSevenReminderMigration()
    {
        var loaded = SettingsContract.Deserialize(SettingsFixtures.VersionSeven);
        using var canonical = JsonDocument.Parse(SettingsContract.SerializeCanonical(loaded.Settings));
        var root = canonical.RootElement;
        Equal(11, root.GetProperty("schemaVersion").GetInt32(), "v7 提醒迁移后的 schemaVersion");
        var note = root.GetProperty("notes")[0];
        var reminder = note.GetProperty("reminderRules")[0];
        Equal("fixedInterval", reminder.GetProperty("type").GetString(), "v7 提醒迁移后的模式");
        Equal(
            "2030-07-08T01:30:00.0000000+00:00",
            reminder.GetProperty("firstDueUtc").GetString(),
            "v7 提醒迁移后的首次时间");
        Equal(30, reminder.GetProperty("intervalMinutes").GetInt32(), "v7 提醒迁移后的间隔");
        Equal("版本七便签", note.GetProperty("text").GetString(), "v7 提醒迁移后的正文");
        Equal("2030-07-08", note.GetProperty("date").GetString(), "v7 提醒迁移后的日期");
        Equal("tag-focus", note.GetProperty("tagIds")[0].GetString(), "v7 提醒迁移后的标签");
    }

    private static void VerifyVersionEightReminderBranchesAreStrict()
    {
        const string invalid =
            """
            {
              "schemaVersion": 8,
              "timeZoneId": "China Standard Time",
              "displayPrecision": "Second",
              "monthlySalary": 0,
              "workStart": "09:00",
              "workEnd": "18:00",
              "tags": [],
              "countdowns": [],
              "notes": [
                {
                  "id": "invalid-once",
                  "text": "不应携带重复间隔",
                  "date": "2031-04-06",
                  "isCompleted": false,
                  "tagIds": [],
                  "reminder": {
                    "type": "once",
                    "firstDueUtc": "2031-04-06T01:30:00.0000000+00:00",
                    "delivery": "pending",
                    "intervalMinutes": 30
                  }
                }
              ]
            }
            """;

        Throws<SettingsValidationException>(
            () => SettingsContract.Deserialize(invalid),
            "一次性提醒不能携带重复间隔");
    }

    private static void VerifyVersionNineReminderMigration()
    {
        var first = SettingsContract.SerializeCanonical(
            SettingsContract.Deserialize(SettingsFixtures.VersionNine).Settings);
        var second = SettingsContract.SerializeCanonical(
            SettingsContract.Deserialize(SettingsFixtures.VersionNine).Settings);
        Equal(first, second, "v9 重试迁移规范结果");

        using var canonical = JsonDocument.Parse(first);
        var root = canonical.RootElement;
        Equal(11, root.GetProperty("schemaVersion").GetInt32(), "v9 迁移后的 schemaVersion");
        Equal(0, root.GetProperty("countdowns")[0].GetProperty("reminderRules").GetArrayLength(), "倒计时空规则");
        var notes = root.GetProperty("notes");
        Equal(0, notes[0].GetProperty("reminderRules").GetArrayLength(), "none 迁移为空规则");
        Equal("absoluteOnce", notes[1].GetProperty("reminderRules")[0].GetProperty("type").GetString(), "pending once 规则类型");
        Equal("absoluteOnce", notes[2].GetProperty("reminderRules")[0].GetProperty("type").GetString(), "delivered once 规则类型");
        Equal("fixedInterval", notes[3].GetProperty("reminderRules")[0].GetProperty("type").GetString(), "repeat 规则类型");

        var pendingRuleId = notes[1].GetProperty("reminderRules")[0].GetProperty("id").GetString()!;
        var deliveredRuleId = notes[2].GetProperty("reminderRules")[0].GetProperty("id").GetString()!;
        var states = root.GetProperty("reminderStates");
        Equal(false, states.TryGetProperty(pendingRuleId, out _), "pending once 不创建游标");
        var deliveredState = states.GetProperty(deliveredRuleId);
        Equal(
            "2031-09-10T02:30:00.0000000+00:00",
            deliveredState.GetProperty("handledThroughUtc").GetString(),
            "delivered once 游标");
        Equal(
            $"{deliveredRuleId}|2031-09-10T02:30:00.0000000+00:00",
            deliveredState.GetProperty("lastDeliveredOccurrenceKey").GetString(),
            "delivered once occurrence key");
        Equal(
            JsonValueKind.Null,
            deliveredState.GetProperty("lastDispositionOccurrenceKey").ValueKind,
            "v9 delivered once migration does not invent disposition");
        Equal(
            JsonValueKind.Null,
            deliveredState.GetProperty("activeSnooze").ValueKind,
            "v9 delivered once migration does not invent snooze");
    }

    private static void VerifyVersionTenMigration()
    {
        var loaded = SettingsContract.Deserialize(SettingsFixtures.VersionTen);
        Equal(10, loaded.SourceSchemaVersion, "v10 来源 schema");
        Equal(true, loaded.Migrated, "v10 迁移到 v11");
        Equal(CountdownOrderMode.ByDeadline, loaded.Settings.CountdownOrderMode, "v10 迁移默认按截止时间排序");
        Equal(0, loaded.Settings.CustomCountdownOrderIds.Count, "v10 迁移自定义顺序为空");
        Equal(2, loaded.Settings.Countdowns.Single().ReminderRules.Count, "倒计时规则数量");
        Equal(2, loaded.Settings.Notes.Single().ReminderRules.Count, "便签规则数量");
        Equal(2, loaded.Settings.ReminderStates.Count, "规则状态数量");
        Equal(
            "rule-note-once|2032-10-11T01:30:00.0000000+00:00",
            loaded.Settings.ReminderStates["rule-note-once"].LastDispositionOccurrenceKey,
            "v10 处置 occurrence 往返");

        var first = SettingsContract.SerializeCanonical(loaded.Settings);
        var reloaded = SettingsContract.Deserialize(first);
        Equal(11, reloaded.SourceSchemaVersion, "v10 迁移后复读 schema 为 v11");
        Equal(false, reloaded.Migrated, "v11 复读不再迁移");
        Equal(first, SettingsContract.SerializeCanonical(reloaded.Settings), "v10 迁移后多规则规范往返");
    }

    private static void VerifyVersionElevenRoundTrip()
    {
        var defaultLoaded = SettingsContract.Deserialize(SettingsFixtures.VersionEleven);
        Equal(11, defaultLoaded.SourceSchemaVersion, "v11 默认态来源 schema");
        Equal(false, defaultLoaded.Migrated, "v11 默认态不迁移");
        Equal(CountdownOrderMode.ByDeadline, defaultLoaded.Settings.CountdownOrderMode, "v11 默认态排序模式");
        Equal(0, defaultLoaded.Settings.CustomCountdownOrderIds.Count, "v11 默认态自定义顺序为空");
        var defaultCanonical = SettingsContract.SerializeCanonical(defaultLoaded.Settings);
        Equal(
            defaultCanonical,
            SettingsContract.SerializeCanonical(SettingsContract.Deserialize(defaultCanonical).Settings),
            "v11 默认态规范往返");

        var caseInsensitiveCustomJson = SettingsFixtures.VersionElevenCustomOrder
            .Replace("\"countdownOrderMode\": \"Custom\"", "\"countdownOrderMode\": \"custom\"", StringComparison.Ordinal)
            .Replace(
                """
                  "customCountdownOrderIds": [
                    "Countdown-Later",
                    "Countdown-Sooner"
                  ]
                """,
                """
                  "customCountdownOrderIds": [
                    "countdown-later",
                    "COUNTDOWN-SOONER"
                  ]
                """,
                StringComparison.Ordinal);
        var customLoaded = SettingsContract.Deserialize(caseInsensitiveCustomJson);
        Equal(11, customLoaded.SourceSchemaVersion, "v11 自定义顺序来源 schema");
        Equal(false, customLoaded.Migrated, "v11 自定义顺序不迁移");
        Equal(CountdownOrderMode.Custom, customLoaded.Settings.CountdownOrderMode, "v11 自定义排序模式");
        SequenceEqual(
            ["Countdown-Sooner", "Countdown-Later", "Countdown-Expired"],
            customLoaded.Settings.Countdowns.Select(static record => record.Id).ToArray(),
            "基础倒计时数组保持原存储顺序不变");
        SequenceEqual(
            ["Countdown-Later", "Countdown-Sooner"],
            customLoaded.Settings.CustomCountdownOrderIds,
            "自定义倒计时顺序 ID 规范化为原倒计时 ID 拼写");

        var customCanonical = SettingsContract.SerializeCanonical(customLoaded.Settings);
        using (var doc = JsonDocument.Parse(customCanonical))
        {
            Equal(11, doc.RootElement.GetProperty("schemaVersion").GetInt32(), "v11 规范版本");
            Equal("Custom", doc.RootElement.GetProperty("countdownOrderMode").GetString(), "v11 规范排序模式拼写");
            SequenceEqual(
                ["Countdown-Later", "Countdown-Sooner"],
                doc.RootElement.GetProperty("customCountdownOrderIds").EnumerateArray().Select(static e => e.GetString()!).ToArray(),
                "v11 规范自定义顺序数组");
        }

        Equal(
            customCanonical,
            SettingsContract.SerializeCanonical(SettingsContract.Deserialize(customCanonical).Settings),
            "v11 自定义顺序规范往返");

        // 自定义模式下允许空列表（如删空全部倒计时后）及包含已到期倒计时 ID（自然到期不触发写盘）。
        var emptyCustom = CountdownSettings.Empty with
        {
            CountdownOrderMode = CountdownOrderMode.Custom,
            CustomCountdownOrderIds = Array.Empty<string>()
        };
        var emptyCustomJson = SettingsContract.SerializeCanonical(emptyCustom);
        var emptyCustomReloaded = SettingsContract.Deserialize(emptyCustomJson);
        Equal(CountdownOrderMode.Custom, emptyCustomReloaded.Settings.CountdownOrderMode, "自定义模式空列表往返");
        Equal(0, emptyCustomReloaded.Settings.CustomCountdownOrderIds.Count, "自定义模式空列表长度");

        var withExpiredId = customLoaded.Settings with
        {
            CustomCountdownOrderIds = ["Countdown-Expired", "Countdown-Later"]
        };
        var withExpiredJson = SettingsContract.SerializeCanonical(withExpiredId);
        SequenceEqual(
            ["Countdown-Expired", "Countdown-Later"],
            SettingsContract.Deserialize(withExpiredJson).Settings.CustomCountdownOrderIds,
            "自定义模式允许保留已到期倒计时 ID 实现确定性往返");
    }

    private static void VerifyVersionElevenOrderNegativeCases()
    {
        var invalidCases = new (string Name, string Json)[]
        {
            (
                "invalid-order-mode",
                SettingsFixtures.VersionEleven.Replace(
                    "\"countdownOrderMode\": \"ByDeadline\"",
                    "\"countdownOrderMode\": \"Manual\"",
                    StringComparison.Ordinal)),
            (
                "blank-order-mode",
                SettingsFixtures.VersionEleven.Replace(
                    "\"countdownOrderMode\": \"ByDeadline\"",
                    "\"countdownOrderMode\": \"\"",
                    StringComparison.Ordinal)),
            (
                "non-string-order-mode",
                SettingsFixtures.VersionEleven.Replace(
                    "\"countdownOrderMode\": \"ByDeadline\"",
                    "\"countdownOrderMode\": 1",
                    StringComparison.Ordinal)),
            (
                "missing-order-mode",
                SettingsFixtures.VersionEleven.Replace(
                    "  \"countdownOrderMode\": \"ByDeadline\",\n",
                    string.Empty,
                    StringComparison.Ordinal).Replace(
                    "  \"countdownOrderMode\": \"ByDeadline\",\r\n",
                    string.Empty,
                    StringComparison.Ordinal)),
            (
                "missing-custom-order-ids",
                SettingsFixtures.VersionEleven.Replace(
                    ",\n  \"customCountdownOrderIds\": []",
                    string.Empty,
                    StringComparison.Ordinal).Replace(
                    ",\r\n  \"customCountdownOrderIds\": []",
                    string.Empty,
                    StringComparison.Ordinal)),
            (
                "non-array-custom-order-ids",
                SettingsFixtures.VersionEleven.Replace(
                    "\"customCountdownOrderIds\": []",
                    "\"customCountdownOrderIds\": \"countdown-v11\"",
                    StringComparison.Ordinal)),
            (
                "by-deadline-with-non-empty-custom-ids",
                SettingsFixtures.VersionEleven.Replace(
                    "\"customCountdownOrderIds\": []",
                    "\"customCountdownOrderIds\": [\"countdown-v11\"]",
                    StringComparison.Ordinal)),
            (
                "custom-mode-blank-id",
                SettingsFixtures.VersionElevenCustomOrder.Replace(
                    """
                      "customCountdownOrderIds": [
                        "Countdown-Later",
                        "Countdown-Sooner"
                      ]
                    """,
                    """
                      "customCountdownOrderIds": [
                        "Countdown-Later",
                        "   "
                      ]
                    """,
                    StringComparison.Ordinal)),
            (
                "custom-mode-null-id",
                SettingsFixtures.VersionElevenCustomOrder.Replace(
                    """
                      "customCountdownOrderIds": [
                        "Countdown-Later",
                        "Countdown-Sooner"
                      ]
                    """,
                    """
                      "customCountdownOrderIds": [
                        "Countdown-Later",
                        null
                      ]
                    """,
                    StringComparison.Ordinal)),
            (
                "custom-mode-duplicate-id",
                SettingsFixtures.VersionElevenCustomOrder.Replace(
                    """
                      "customCountdownOrderIds": [
                        "Countdown-Later",
                        "Countdown-Sooner"
                      ]
                    """,
                    """
                      "customCountdownOrderIds": [
                        "Countdown-Later",
                        "countdown-later"
                      ]
                    """,
                    StringComparison.Ordinal)),
            (
                "custom-mode-dangling-id",
                SettingsFixtures.VersionElevenCustomOrder.Replace(
                    """
                      "customCountdownOrderIds": [
                        "Countdown-Later",
                        "Countdown-Sooner"
                      ]
                    """,
                    """
                      "customCountdownOrderIds": [
                        "Countdown-Later",
                        "countdown-non-existent"
                      ]
                    """,
                    StringComparison.Ordinal)),
            (
                "v10-carrying-v11-order-fields",
                SettingsFixtures.VersionTen.Replace(
                    "\"schemaVersion\": 10,",
                    "\"schemaVersion\": 10,\n  \"countdownOrderMode\": \"ByDeadline\",\n  \"customCountdownOrderIds\": [],",
                    StringComparison.Ordinal)),
            (
                "v11-note-foreign-field",
                SettingsFixtures.VersionEleven.Replace(
                    "\"text\": \"版本十一便签\",",
                    "\"text\": \"版本十一便签\",\n      \"unexpectedField\": true,",
                    StringComparison.Ordinal))
        };

        foreach (var (name, json) in invalidCases)
        {
            Throws<SettingsValidationException>(
                () => SettingsContract.Deserialize(json),
                $"v11 排序负例 {name}");
        }

        // Canonicalize 内存负例也必须严格拒绝
        Throws<SettingsValidationException>(
            () => SettingsContract.Canonicalize(CountdownSettings.Empty with { CountdownOrderMode = (CountdownOrderMode)99 }),
            "Canonicalize 拒绝非法枚举值");
        Throws<SettingsValidationException>(
            () => SettingsContract.Canonicalize(
                SettingsContract.Deserialize(SettingsFixtures.VersionEleven).Settings with
                {
                    CountdownOrderMode = CountdownOrderMode.ByDeadline,
                    CustomCountdownOrderIds = ["countdown-v11"]
                }),
            "Canonicalize 拒绝按截止时间模式夹带非空自定义列表");
        Throws<SettingsValidationException>(
            () => SettingsContract.Canonicalize(
                SettingsContract.Deserialize(SettingsFixtures.VersionElevenCustomOrder).Settings with
                {
                    CustomCountdownOrderIds = null!
                }),
            "Canonicalize 拒绝 null 自定义列表");
    }

    private static void VerifyCountdownRelativeRulesRoundTrip()
    {
        const string json =
            """
            {
              "schemaVersion": 10,
              "timeZoneId": "China Standard Time",
              "displayPrecision": "Second",
              "monthlySalary": 0,
              "workStart": "09:00",
              "workEnd": "18:00",
              "themePreference": "Auto",
              "tags": [],
              "countdowns": [
                {
                  "id": "countdown-relative",
                  "name": "相对提醒边界",
                  "targetUtc": "2040-01-01T00:00:00.0000000+00:00",
                  "tagIds": [],
                  "reminderRules": [
                    {
                      "id": "relative-at-target",
                      "type": "countdownRelative",
                      "offsetMinutesBefore": 0
                    },
                    {
                      "id": "relative-at-maximum",
                      "type": "countdownRelative",
                      "offsetMinutesBefore": 5256000
                    }
                  ]
                }
              ],
              "notes": [],
              "reminderStates": {}
            }
            """;

        var loaded = SettingsContract.Deserialize(json).Settings;
        var rules = loaded.Countdowns.Single().ReminderRules;
        Equal(0, ((CountdownRelativeReminderRule)rules[0]).OffsetMinutesBefore, "相对规则到点边界");
        Equal(5_256_000, ((CountdownRelativeReminderRule)rules[1]).OffsetMinutesBefore, "相对规则最大提前边界");

        var first = SettingsContract.SerializeCanonical(loaded);
        var second = SettingsContract.SerializeCanonical(SettingsContract.Deserialize(first).Settings);
        Equal(first, second, "倒计时相对规则规范往返");
        using var canonical = JsonDocument.Parse(first);
        var firstRule = canonical.RootElement.GetProperty("countdowns")[0].GetProperty("reminderRules")[0];
        Equal("countdownRelative", firstRule.GetProperty("type").GetString(), "相对规则规范类型");
        Equal(false, firstRule.TryGetProperty("scheduledUtc", out _), "相对规则不缓存派生 UTC");
    }

    private static void VerifyCalendarRulesRoundTrip()
    {
        const string json =
            """
            {
              "schemaVersion": 10,
              "timeZoneId": "China Standard Time",
              "displayPrecision": "Second",
              "monthlySalary": 0,
              "workStart": "09:00",
              "workEnd": "18:00",
              "themePreference": "Auto",
              "tags": [],
              "countdowns": [],
              "notes": [
                {
                  "id": "calendar-note",
                  "text": "日历规则",
                  "date": "2032-01-01",
                  "isCompleted": false,
                  "tagIds": [],
                  "reminderRules": [
                    {
                      "id": "calendar-daily",
                      "type": "calendar",
                      "frequency": "daily",
                      "interval": 999,
                      "startDate": "2032-01-01",
                      "localTime": "09:05"
                    },
                    {
                      "id": "calendar-weekly",
                      "type": "calendar",
                      "frequency": "weekly",
                      "interval": 2,
                      "startDate": "2032-01-01",
                      "localTime": "10:10",
                      "weekdays": ["monday", "friday"]
                    },
                    {
                      "id": "calendar-monthly-last",
                      "type": "calendar",
                      "frequency": "monthly",
                      "interval": 1,
                      "startDate": "2032-01-01",
                      "localTime": "11:15",
                      "lastDay": true
                    },
                    {
                      "id": "calendar-yearly-leap",
                      "type": "calendar",
                      "frequency": "yearly",
                      "interval": 4,
                      "startDate": "2032-01-01",
                      "localTime": "12:20",
                      "month": 2,
                      "day": 29
                    }
                  ]
                }
              ],
              "reminderStates": {}
            }
            """;

        var loaded = SettingsContract.Deserialize(json).Settings;
        var rules = loaded.Notes.Single().ReminderRules.Cast<CalendarReminderRule>().ToArray();
        Equal(CalendarFrequency.Daily, rules[0].Frequency, "日规则频率");
        Equal(999, rules[0].Interval, "日规则最大间隔");
        Equal(new DateOnly(2032, 1, 1), rules[0].StartDate, "日规则北京时间起始日期");
        Equal(new TimeOnly(9, 5), rules[0].LocalTime, "日规则本地时间");
        SequenceEqual(
            new[] { DayOfWeek.Monday, DayOfWeek.Friday },
            ((WeeklyCalendarSelector)rules[1].Selector).Weekdays,
            "周规则星期选择器");
        Equal(true, ((MonthlyCalendarSelector)rules[2].Selector).LastDay, "月规则显式最后一天");
        Equal(2, ((YearlyCalendarSelector)rules[3].Selector).Month, "年规则月份选择器");
        Equal(29, ((YearlyCalendarSelector)rules[3].Selector).Day, "年规则日期选择器");

        var canonical = SettingsContract.SerializeCanonical(loaded);
        Equal(canonical, SettingsContract.SerializeCanonical(SettingsContract.Deserialize(canonical).Settings),
            "日历规则规范往返");
        using var document = JsonDocument.Parse(canonical);
        var serialized = document.RootElement.GetProperty("notes")[0].GetProperty("reminderRules");
        Equal("daily", serialized[0].GetProperty("frequency").GetString(), "规范日频率");
        Equal(false, serialized[0].TryGetProperty("weekdays", out _), "日规则不写其他选择器");
        Equal(true, serialized[2].GetProperty("lastDay").GetBoolean(), "规范显式最后一天");
        Equal(false, serialized[2].TryGetProperty("day", out _), "月末规则不写日期");
    }

    private static void VerifyCalendarOccurrences()
    {
        var daily = new CalendarReminderRule(
            "daily",
            CalendarFrequency.Daily,
            2,
            new DateOnly(2032, 1, 1),
            new TimeOnly(9, 5),
            new DailyCalendarSelector());
        Equal(
            new DateTimeOffset(2032, 1, 7, 1, 5, 0, TimeSpan.Zero),
            CalendarOccurrenceCalculator.GetLatestOccurrenceUtc(
                daily,
                afterExclusiveUtc: null,
                new DateTimeOffset(2032, 1, 8, 2, 0, 0, TimeSpan.Zero)),
            "两天间隔按北京时间计算并合并历史 occurrence");
        Equal(
            new DateTimeOffset(2032, 1, 7, 1, 5, 0, TimeSpan.Zero),
            CalendarOccurrenceCalculator.GetLatestOccurrenceUtc(
                daily,
                new DateTimeOffset(2032, 1, 5, 1, 5, 0, TimeSpan.Zero),
                new DateTimeOffset(2032, 1, 8, 2, 0, 0, TimeSpan.Zero)),
            "游标之后只返回最新 occurrence");

        var weekly = new CalendarReminderRule(
            "weekly",
            CalendarFrequency.Weekly,
            2,
            new DateOnly(2032, 1, 5),
            new TimeOnly(10, 10),
            new WeeklyCalendarSelector([DayOfWeek.Monday, DayOfWeek.Friday]));
        Equal(
            new DateTimeOffset(2032, 1, 23, 2, 10, 0, TimeSpan.Zero),
            CalendarOccurrenceCalculator.GetLatestOccurrenceUtc(
                weekly,
                afterExclusiveUtc: null,
                new DateTimeOffset(2032, 1, 31, 0, 0, 0, TimeSpan.Zero)),
            "双周多星期选择器");

        var monthlyThirtyFirst = new CalendarReminderRule(
            "monthly-31",
            CalendarFrequency.Monthly,
            1,
            new DateOnly(2031, 1, 1),
            new TimeOnly(8, 0),
            new MonthlyCalendarSelector(31, false));
        Equal(
            new DateTimeOffset(2031, 1, 31, 0, 0, 0, TimeSpan.Zero),
            CalendarOccurrenceCalculator.GetLatestOccurrenceUtc(
                monthlyThirtyFirst,
                afterExclusiveUtc: null,
                new DateTimeOffset(2031, 3, 15, 0, 0, 0, TimeSpan.Zero)),
            "不存在的二月三十一日被跳过而不夹取");

        var monthlyLastDay = monthlyThirtyFirst with
        {
            Id = "monthly-last",
            StartDate = new DateOnly(2032, 1, 1),
            Selector = new MonthlyCalendarSelector(null, true)
        };
        Equal(
            new DateTimeOffset(2032, 2, 29, 0, 0, 0, TimeSpan.Zero),
            CalendarOccurrenceCalculator.GetLatestOccurrenceUtc(
                monthlyLastDay,
                afterExclusiveUtc: null,
                new DateTimeOffset(2032, 3, 1, 0, 0, 0, TimeSpan.Zero)),
            "显式月末覆盖闰年二月");

        var yearlyLeapDay = new CalendarReminderRule(
            "yearly-leap",
            CalendarFrequency.Yearly,
            1,
            new DateOnly(2027, 1, 1),
            new TimeOnly(9, 30),
            new YearlyCalendarSelector(2, 29, false));
        Equal(
            new DateTimeOffset(2028, 2, 29, 1, 30, 0, TimeSpan.Zero),
            CalendarOccurrenceCalculator.GetLatestOccurrenceUtc(
                yearlyLeapDay,
                afterExclusiveUtc: null,
                new DateTimeOffset(2031, 3, 1, 0, 0, 0, TimeSpan.Zero)),
            "按年闰日跳过不存在年份");

        var yearlyLastDay = yearlyLeapDay with
        {
            Id = "yearly-last",
            Selector = new YearlyCalendarSelector(2, null, true)
        };
        Equal(
            new DateTimeOffset(2029, 2, 28, 1, 30, 0, TimeSpan.Zero),
            CalendarOccurrenceCalculator.GetLatestOccurrenceUtc(
                yearlyLastDay,
                afterExclusiveUtc: null,
                new DateTimeOffset(2029, 3, 1, 0, 0, 0, TimeSpan.Zero)),
            "按年显式月末覆盖平年二月");
        Equal(
            true,
            CalendarOccurrenceCalculator.IsOccurrence(
                yearlyLastDay,
                new DateTimeOffset(2028, 2, 29, 1, 30, 0, TimeSpan.Zero)),
            "规范 UTC occurrence 属于日历规则");
    }

    private static void VerifyCalendarRulesAreStrict()
    {
        var basis = SettingsContract.Deserialize(SettingsFixtures.VersionTen).Settings;
        var rule = new CalendarReminderRule(
            "calendar-cursor",
            CalendarFrequency.Monthly,
            1,
            new DateOnly(2031, 1, 1),
            new TimeOnly(8, 0),
            new MonthlyCalendarSelector(31, false));
        var note = basis.Notes.Single() with { ReminderRules = [rule] };
        var validCursor = new DateTimeOffset(2031, 3, 31, 0, 0, 0, TimeSpan.Zero);
        var valid = basis with
        {
            Countdowns = [],
            Notes = [note],
            ReminderStates = new Dictionary<string, ReminderRuleState>(StringComparer.OrdinalIgnoreCase)
            {
                [rule.Id] = new(rule.Id, validCursor, null)
            }
        };
        _ = SettingsContract.SerializeCanonical(valid);

        var clippedCursor = new DateTimeOffset(2031, 2, 28, 0, 0, 0, TimeSpan.Zero);
        var invalid = valid with
        {
            ReminderStates = new Dictionary<string, ReminderRuleState>(StringComparer.OrdinalIgnoreCase)
            {
                [rule.Id] = new(rule.Id, clippedCursor, null)
            }
        };
        Throws<SettingsValidationException>(
            () => SettingsContract.SerializeCanonical(invalid),
            "不存在日期不能夹取为月末 cursor");

        var canonical = SettingsContract.SerializeCanonical(valid);
        var invalidJsonCases = new[]
        {
            canonical.Replace("\"frequency\": \"monthly\"", "\"frequency\": \"hourly\"", StringComparison.Ordinal),
            canonical.Replace("\"interval\": 1", "\"interval\": 0", StringComparison.Ordinal),
            canonical.Replace("\"interval\": 1", "\"interval\": 1000", StringComparison.Ordinal),
            canonical.Replace("\"localTime\": \"08:00\"", "\"localTime\": \"08:00\",\n          \"count\": 2", StringComparison.Ordinal),
            canonical.Replace("\"day\": 31", "\"day\": 31,\n          \"lastDay\": true", StringComparison.Ordinal)
        };
        foreach (var invalidJson in invalidJsonCases)
        {
            Throws<SettingsValidationException>(
                () => SettingsContract.Deserialize(invalidJson),
                "日历规则严格类型化子集");
        }

        var weeklyEmpty = valid with
        {
            Notes =
            [
                note with
                {
                    ReminderRules =
                    [
                        rule with
                        {
                            Frequency = CalendarFrequency.Weekly,
                            Selector = new WeeklyCalendarSelector([])
                        }
                    ]
                }
            ],
            ReminderStates = new Dictionary<string, ReminderRuleState>(StringComparer.OrdinalIgnoreCase)
        };
        Throws<SettingsValidationException>(
            () => SettingsContract.SerializeCanonical(weeklyEmpty),
            "按周规则至少选择一个星期");
    }

    private static void VerifyVersionTenDispositionAndSnoozeRoundTrip()
    {
        var settings = SettingsContract.Deserialize(SettingsFixtures.VersionTen).Settings;
        var rule = settings.Notes.Single().ReminderRules.OfType<FixedIntervalReminderRule>().Single();
        var scheduledUtc = rule.FirstDueUtc.AddHours(2);
        var occurrenceKey = ReminderOccurrenceKey.Create(rule, scheduledUtc).ToString();
        var snoozeUntilUtc = scheduledUtc.AddMinutes(30);
        var states = settings.ReminderStates.ToDictionary(
            static pair => pair.Key,
            static pair => pair.Value,
            StringComparer.OrdinalIgnoreCase);
        states[rule.Id] = new ReminderRuleState(
            rule.Id,
            scheduledUtc,
            occurrenceKey,
            LastDispositionOccurrenceKey: null,
            new ReminderSnoozeState(occurrenceKey, scheduledUtc, snoozeUntilUtc));

        var canonical = SettingsContract.SerializeCanonical(settings with { ReminderStates = states });
        var reloaded = SettingsContract.Deserialize(canonical).Settings.ReminderStates[rule.Id];
        Equal(null, reloaded.LastDispositionOccurrenceKey, "活动稍后 occurrence 尚未处置");
        Equal(occurrenceKey, reloaded.ActiveSnooze?.OccurrenceKey, "活动稍后 occurrence key");
        Equal(scheduledUtc, reloaded.ActiveSnooze?.OriginalScheduledUtc, "活动稍后原计划 UTC");
        Equal(snoozeUntilUtc, reloaded.ActiveSnooze?.SnoozeUntilUtc, "活动稍后覆盖 UTC");
    }

    private static void VerifyVersionNineRepeatMigrationClock()
    {
        var migrationUtc = new DateTimeOffset(2031, 9, 10, 2, 16, 0, TimeSpan.Zero);
        var first = SettingsContract.Deserialize(
            SettingsFixtures.VersionNine,
            clock: new FixedClock(migrationUtc));
        var second = SettingsContract.Deserialize(
            SettingsFixtures.VersionNine,
            clock: new FixedClock(migrationUtc));
        var repeatRule = (FixedIntervalReminderRule)first.Settings.Notes[3].ReminderRules.Single();
        Equal(
            "legacy-d71c35d11bb6b27f66e7c582ef71e036a4f36314a86250d45318b5d32763ca75",
            repeatRule.Id,
            "repeat 稳定迁移 ID");
        Equal(
            repeatRule.Id,
            second.Settings.Notes[3].ReminderRules.Single().Id,
            "失败重试迁移 ID");
        Equal(
            new DateTimeOffset(2031, 9, 10, 2, 0, 0, TimeSpan.Zero),
            first.Settings.ReminderStates[repeatRule.Id].HandledThroughUtc,
            "repeat 最新已开始周期 cursor");
        Equal(
            null,
            first.Settings.ReminderStates[repeatRule.Id].LastDeliveredOccurrenceKey,
            "repeat 迁移不伪造送达 occurrence");
    }

    private static void VerifyVersionTenStrictNegativeCases()
    {
        var cases = new[]
        {
            (
                "duplicate-global-rule-id",
                SettingsFixtures.VersionTen.Replace(
                    "\"id\": \"rule-countdown-once\"",
                    "\"id\": \"rule-note-once\"",
                    StringComparison.Ordinal)),
            (
                "unknown-rule-branch",
                SettingsFixtures.VersionTen.Replace(
                    "\"type\": \"absoluteOnce\"",
                    "\"type\": \"calendar\"",
                    StringComparison.Ordinal)),
            (
                "dangling-state",
                SettingsFixtures.VersionTen.Replace(
                    "\"rule-note-once\": {",
                    "\"missing-rule\": {",
                    StringComparison.Ordinal)),
            (
                "occurrence-after-cursor",
                SettingsFixtures.VersionTen.Replace(
                    "\"handledThroughUtc\": \"2032-10-11T03:00:00.0000000+00:00\"",
                    "\"handledThroughUtc\": \"2032-10-11T02:30:00.0000000+00:00\"",
                    StringComparison.Ordinal)),
            (
                "missing-disposition-field",
                SettingsFixtures.VersionTen.Replace(
                    "\"lastDispositionOccurrenceKey\":",
                    "\"unexpectedDispositionKey\":",
                    StringComparison.Ordinal)),
            (
                "disposition-for-different-rule",
                SettingsFixtures.VersionTen.Replace(
                    "\"lastDispositionOccurrenceKey\": \"rule-note-once|2032-10-11T01:30:00.0000000+00:00\"",
                    "\"lastDispositionOccurrenceKey\": \"rule-note-repeat|2032-10-11T01:30:00.0000000+00:00\"",
                    StringComparison.Ordinal)),
            (
                "disposition-non-utc",
                SettingsFixtures.VersionTen.Replace(
                    "\"lastDispositionOccurrenceKey\": \"rule-note-once|2032-10-11T01:30:00.0000000+00:00\"",
                    "\"lastDispositionOccurrenceKey\": \"rule-note-once|2032-10-11T09:30:00.0000000+08:00\"",
                    StringComparison.Ordinal)),
            (
                "disposition-after-last-delivery",
                SettingsFixtures.VersionTen
                    .Replace(
                        "\"handledThroughUtc\": \"2032-10-11T03:00:00.0000000+00:00\"",
                        "\"handledThroughUtc\": \"2032-10-11T03:30:00.0000000+00:00\"",
                        StringComparison.Ordinal)
                    .Replace(
                        "\"lastDispositionOccurrenceKey\": null",
                        "\"lastDispositionOccurrenceKey\": \"rule-note-repeat|2032-10-11T03:30:00.0000000+00:00\"",
                        StringComparison.Ordinal))
        };

        foreach (var item in cases)
        {
            Throws<SettingsValidationException>(
                () => SettingsContract.Deserialize(item.Item2),
                item.Item1);
        }

        var canonical = SettingsContract.Deserialize(SettingsFixtures.VersionTen).Settings;
        var note = canonical.Notes.Single();
        var once = (AbsoluteOnceReminderRule)note.ReminderRules[0];
        var duplicateSchedule = note with
        {
            ReminderRules =
            [
                once,
                new AbsoluteOnceReminderRule("different-id-same-schedule", once.ScheduledUtc)
            ]
        };
        Throws<SettingsValidationException>(
            () => SettingsContract.SerializeCanonical(canonical with { Notes = [duplicateSchedule] }),
            "duplicate-schedule");

        var countdown = canonical.Countdowns.Single();
        var nineRules = countdown with
        {
            ReminderRules = Enumerable.Range(1, 9)
                .Select(index => (ReminderRule)new AbsoluteOnceReminderRule(
                    $"rule-nine-{index}",
                    new DateTimeOffset(2032, 10, 11, 9, index, 0, TimeSpan.Zero)))
                .ToArray()
        };
        Throws<SettingsValidationException>(
            () => SettingsContract.SerializeCanonical(canonical with { Countdowns = [nineRules] }),
            "超过 8 条规则");

        foreach (var offset in new[] { -1, 5_256_001 })
        {
            var invalidRelative = countdown with
            {
                ReminderRules = [new CountdownRelativeReminderRule($"invalid-relative-{offset}", offset)]
            };
            Throws<SettingsValidationException>(
                () => SettingsContract.SerializeCanonical(canonical with { Countdowns = [invalidRelative] }),
                $"相对偏移越界 {offset}");
        }

        var relativeOnNote = note with
        {
            ReminderRules = [new CountdownRelativeReminderRule("relative-on-note", 0)]
        };
        Throws<SettingsValidationException>(
            () => SettingsContract.SerializeCanonical(canonical with { Notes = [relativeOnNote] }),
            "便签拒绝相对规则");
    }

    private static void VerifyVersionTenCursorsAlignWithOccurrences()
    {
        var rawCases = new[]
        {
            (
                "absolute-once-cursor-after-unique-occurrence",
                SettingsFixtures.VersionTen.Replace(
                    "\"handledThroughUtc\": \"2032-10-11T01:30:00.0000000+00:00\"",
                    "\"handledThroughUtc\": \"2032-10-11T01:31:00.0000000+00:00\"",
                    StringComparison.Ordinal)),
            (
                "fixed-interval-cursor-between-occurrences",
                SettingsFixtures.VersionTen.Replace(
                    "\"handledThroughUtc\": \"2032-10-11T03:00:00.0000000+00:00\"",
                    "\"handledThroughUtc\": \"2032-10-11T03:01:00.0000000+00:00\"",
                    StringComparison.Ordinal))
        };
        foreach (var item in rawCases)
        {
            Throws<SettingsValidationException>(
                () => SettingsContract.Deserialize(item.Item2),
                item.Item1);
        }

        var settings = SettingsContract.Deserialize(SettingsFixtures.VersionTen).Settings;
        var note = settings.Notes.Single();
        var once = (AbsoluteOnceReminderRule)note.ReminderRules[0];
        var repeating = (FixedIntervalReminderRule)note.ReminderRules[1];
        foreach (var item in new[]
                 {
                     (Rule: (ReminderRule)once, Cursor: once.ScheduledUtc.AddMinutes(1)),
                     (Rule: (ReminderRule)repeating, Cursor: repeating.FirstDueUtc.AddMinutes(1))
                 })
        {
            var states = settings.ReminderStates.ToDictionary(
                static pair => pair.Key,
                static pair => pair.Value,
                StringComparer.OrdinalIgnoreCase);
            states[item.Rule.Id] = new ReminderRuleState(item.Rule.Id, item.Cursor, null);
            Throws<SettingsValidationException>(
                () => SettingsContract.SerializeCanonical(settings with { ReminderStates = states }),
                $"canonical-{item.Rule.Id}-cursor-between-occurrences");
        }

        var alignedStates = settings.ReminderStates.ToDictionary(
            static pair => pair.Key,
            static pair => pair.Value,
            StringComparer.OrdinalIgnoreCase);
        alignedStates[once.Id] = new ReminderRuleState(once.Id, once.ScheduledUtc, null);
        alignedStates[repeating.Id] = new ReminderRuleState(
            repeating.Id,
            repeating.FirstDueUtc.AddMinutes(repeating.Interval.Minutes),
            null);
        var canonical = SettingsContract.SerializeCanonical(settings with { ReminderStates = alignedStates });
        var reloaded = SettingsContract.Deserialize(canonical).Settings;
        Equal(once.ScheduledUtc, reloaded.ReminderStates[once.Id].HandledThroughUtc, "absolute once 对齐 cursor");
        Equal(
            repeating.FirstDueUtc.AddMinutes(repeating.Interval.Minutes),
            reloaded.ReminderStates[repeating.Id].HandledThroughUtc,
            "fixed interval 对齐 cursor");
    }

    private static void VerifyVersionTenIntervalJsonNumbersAreStrict()
    {
        foreach (var token in new[] { "1.0", "1e0" })
        {
            var invalid = SettingsFixtures.VersionTen.Replace(
                "\"intervalMinutes\": 60",
                $"\"intervalMinutes\": {token}",
                StringComparison.Ordinal);
            Throws<SettingsValidationException>(
                () => SettingsContract.Deserialize(invalid),
                $"intervalMinutes-{token}");
        }

        var valid = SettingsFixtures.VersionTen.Replace(
            "\"intervalMinutes\": 60",
            "\"intervalMinutes\": 1",
            StringComparison.Ordinal);
        var loaded = SettingsContract.Deserialize(valid).Settings;
        Equal(
            1,
            ((FixedIntervalReminderRule)loaded.Countdowns.Single().ReminderRules[1]).Interval.Minutes,
            "integer intervalMinutes");
    }

    private static void VerifyOccurrenceKeyRoundTrip()
    {
        var rule = new FixedIntervalReminderRule(
            "rule-round-trip",
            new DateTimeOffset(2033, 1, 2, 3, 0, 0, TimeSpan.Zero),
            new ReminderInterval(15));
        var key = ReminderOccurrenceKey.Create(
            rule,
            new DateTimeOffset(2033, 1, 2, 4, 15, 0, TimeSpan.Zero));
        Equal(
            "rule-round-trip|2033-01-02T04:15:00.0000000+00:00",
            key.ToString(),
            "occurrence key 规范文本");
        Equal(true, ReminderOccurrenceKey.TryParse(key.ToString(), out var parsed), "occurrence key 可解析");
        Equal(key, parsed, "occurrence key 往返");
        Equal(false, ReminderOccurrenceKey.TryParse("rule-round-trip|2033-01-02T12:15:00.0000000+08:00", out _), "occurrence key 拒绝非 UTC 文本");
    }

    private static void VerifyAbsoluteOnceCursorBeforeScheduleIsRejected()
    {
        const string invalid =
            """
            {
              "schemaVersion": 10,
              "timeZoneId": "China Standard Time",
              "displayPrecision": "Second",
              "monthlySalary": 0,
              "workStart": "09:00",
              "workEnd": "18:00",
              "themePreference": "Auto",
              "tags": [],
              "countdowns": [],
              "notes": [
                {
                  "id": "note-cursor",
                  "text": "游标不能早于一次性计划",
                  "date": "2031-09-10",
                  "isCompleted": false,
                  "tagIds": [],
                  "reminderRules": [
                    {
                      "id": "rule-cursor",
                      "type": "absoluteOnce",
                      "scheduledUtc": "2031-09-10T02:30:00.0000000+00:00"
                    }
                  ]
                }
              ],
              "reminderStates": {
                "rule-cursor": {
                  "handledThroughUtc": "2031-09-10T02:29:00.0000000+00:00",
                  "lastDeliveredOccurrenceKey": null,
                  "lastDispositionOccurrenceKey": null,
                  "activeSnooze": null
                }
              }
            }
            """;

        Throws<SettingsValidationException>(
            () => SettingsContract.Deserialize(invalid),
            "absoluteOnce 规则游标早于计划时刻");
    }

    private static void VerifyLegacyCaseInsensitiveValuesAreCanonicalized()
    {
        var lowercase = SettingsFixtures.VersionSeven
            .Replace("\"timeZoneId\": \"China Standard Time\"", "\"timeZoneId\": \"china standard time\"", StringComparison.Ordinal)
            .Replace("\"displayPrecision\": \"Second\"", "\"displayPrecision\": \"second\"", StringComparison.Ordinal);

        var loaded = SettingsContract.Deserialize(lowercase);
        Equal("Second", loaded.Settings.Preferences.DisplayPrecision, "大小写兼容的显示精度");

        using var canonical = JsonDocument.Parse(SettingsContract.SerializeCanonical(loaded.Settings));
        Equal(
            SettingsSchema.ChinaStandardTimeZoneId,
            canonical.RootElement.GetProperty("timeZoneId").GetString(),
            "规范时区拼写");
        Equal(
            "Second",
            canonical.RootElement.GetProperty("displayPrecision").GetString(),
            "规范显示精度拼写");
    }

    private static void VerifyInvalidSettingsAreRejected()
    {
        var invalidCases = new[]
        {
            ("malformed-json", "{"),
            ("unsupported-schema", """{"schemaVersion":12,"timeZoneId":"China Standard Time"}"""),
            ("wrong-time-zone", """{"schemaVersion":1,"timeZoneId":"UTC","targetUtc":"2030-01-02T03:04:05.0000000+00:00"}"""),
            (
                "duplicate-countdown-id",
                """
                {
                  "schemaVersion": 2,
                  "timeZoneId": "China Standard Time",
                  "countdowns": [
                    {"id":"same","name":"一","targetUtc":"2030-01-02T03:04:05.0000000+00:00"},
                    {"id":"same","name":"二","targetUtc":"2030-01-03T03:04:05.0000000+00:00"}
                  ]
                }
                """),
            (
                "invalid-date",
                SettingsFixtures.VersionSix.Replace("\"2030-06-07\"", "\"2030-02-30\"", StringComparison.Ordinal)),
            (
                "half-reminder",
                SettingsFixtures.VersionSeven.Replace(
                    "\"reminderStartUtc\": \"2030-07-08T01:00:00.0000000+00:00\"",
                    "\"reminderStartUtc\": null",
                    StringComparison.Ordinal))
        };

        foreach (var invalidCase in invalidCases)
        {
            Throws<SettingsValidationException>(
                () => SettingsContract.Deserialize(invalidCase.Item2),
                invalidCase.Item1);
        }
    }

    private static void VerifySaveWritesUtf8NoBom()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var settings = SettingsContract.Deserialize(SettingsFixtures.VersionSeven).Settings;
            new SettingsStore().Save(settingsPath, settings);

            var content = File.ReadAllBytes(settingsPath);
            Equal(false, HasUtf8Bom(content), "UTF-8 BOM");
            Equal(false, File.Exists(settingsPath + ".tmp"), "临时文件残留");
            using var document = JsonDocument.Parse(content);
            Equal(11, document.RootElement.GetProperty("schemaVersion").GetInt32(), "保存后的 schemaVersion");
            Equal("版本七便签", document.RootElement.GetProperty("notes")[0].GetProperty("text").GetString(), "便签正文");
        });
    }

    private static void VerifyStartupRestoresV10AndV11BackupsPreservingOrder()
    {
        // 1. 损坏主设置从 v10 backup1 恢复：迁移到 v11 且保留全部倒计时、便签、规则和提醒状态。
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            File.WriteAllText(settingsPath, "{corrupt-main", new UTF8Encoding(false));
            File.WriteAllText(settingsPath + ".backup1", SettingsFixtures.VersionTen, new UTF8Encoding(false));

            var loaded = new SettingsStore().LoadForStartup(
                settingsPath,
                prompt =>
                {
                    Equal(1, prompt.BackupGeneration, "从 v10 backup1 恢复");
                    return SettingsRecoveryDecision.RecoverBackup;
                });
            Equal(11, loaded.SourceSchemaVersion, "恢复后回读主设置为 v11");
            Equal(CountdownOrderMode.ByDeadline, loaded.Settings.CountdownOrderMode, "v10 备份恢复默认按截止时间排序");
            Equal("countdown-v10", loaded.Settings.Countdowns.Single().Id, "v10 备份恢复保留倒计时");
            Equal("note-v10", loaded.Settings.Notes.Single().Id, "v10 备份恢复保留便签");
            Equal(2, loaded.Settings.ReminderStates.Count, "v10 备份恢复保留提醒状态");
            Equal(SettingsRecoveryOutcome.RestoredWithOriginalPreserved, loaded.Recovery, "v10 备份恢复另存原文件");
        });

        // 2. 损坏主设置跳过非法 v11 backup1 并从合法 v11 backup2 恢复自定义排序与全部数据。
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            File.WriteAllText(settingsPath, "{corrupt-main", new UTF8Encoding(false));
            File.WriteAllText(
                settingsPath + ".backup1",
                SettingsFixtures.VersionElevenCustomOrder.Replace(
                    """
                      "customCountdownOrderIds": [
                        "Countdown-Later",
                        "Countdown-Sooner"
                      ]
                    """,
                    """
                      "customCountdownOrderIds": [
                        "Countdown-Later",
                        "missing-id"
                      ]
                    """,
                    StringComparison.Ordinal),
                new UTF8Encoding(false));
            File.WriteAllText(settingsPath + ".backup2", SettingsFixtures.VersionElevenCustomOrder, new UTF8Encoding(false));

            var loaded = new SettingsStore().LoadForStartup(
                settingsPath,
                prompt =>
                {
                    Equal(2, prompt.BackupGeneration, "跳过非法 v11 backup1 改用合法 v11 backup2");
                    return SettingsRecoveryDecision.RecoverBackup;
                });
            Equal(11, loaded.SourceSchemaVersion, "v11 备份恢复后版本");
            Equal(CountdownOrderMode.Custom, loaded.Settings.CountdownOrderMode, "v11 备份恢复保留自定义排序模式");
            SequenceEqual(
                ["Countdown-Later", "Countdown-Sooner"],
                loaded.Settings.CustomCountdownOrderIds,
                "v11 备份恢复保留自定义顺序");
            SequenceEqual(
                ["Countdown-Sooner", "Countdown-Later", "Countdown-Expired"],
                loaded.Settings.Countdowns.Select(static c => c.Id).ToArray(),
                "v11 备份恢复保留基础倒计时存储顺序");
        });
    }

    private static void VerifyFirstSaveRetriesTransientTemporaryFileLock()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var temporaryPath = settingsPath + ".tmp";
            File.WriteAllText(temporaryPath, "stale");
            WhileHeldLikeRealtimeScan(
                temporaryPath,
                TimeSpan.FromMilliseconds(100),
                () => new SettingsStore().Save(settingsPath, CountdownSettings.Empty));

            Equal(
                SettingsContract.SerializeCanonical(CountdownSettings.Empty),
                File.ReadAllText(settingsPath, new UTF8Encoding(false)),
                "首次保存后的主设置");
            Equal(false, File.Exists(temporaryPath), "临时文件残留");
        });
    }

    private static void VerifySaveWaitsOutScanLocksBeyondShortRetry()
    {
        // 2026-10-14 构建后连跑 BaselineGenerate 两次失败：扫描占用超过旧的约 200 ms 重试，
        // 首次保存的改名与后续保存的主替换都会撞上。600 ms 是旧预算的三倍，仍在新预算之内。
        var scanHold = TimeSpan.FromMilliseconds(600);
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var temporaryPath = settingsPath + ".tmp";
            File.WriteAllText(temporaryPath, "stale");
            WhileHeldLikeRealtimeScan(
                temporaryPath,
                scanHold,
                () => new SettingsStore().Save(settingsPath, CountdownSettings.Empty));

            Equal(
                SettingsContract.SerializeCanonical(CountdownSettings.Empty),
                File.ReadAllText(settingsPath, new UTF8Encoding(false)),
                "长占用后首次保存的主设置");
            Equal(false, File.Exists(temporaryPath), "长占用后临时文件残留");
        });

        // 被扫描的主设置挡住替换（共享冲突）；被扫描的旧 backup 1 无法被转存覆盖（ERROR_UNABLE_TO_REMOVE_REPLACED）。
        foreach (var (heldSuffix, subject) in new[] { ("", "主设置"), (".backup1", "backup 1") })
        {
            WithTemporaryDirectory(directory =>
            {
                var settingsPath = Path.Combine(directory, "settings.json");
                File.WriteAllBytes(settingsPath, CanonicalSettingsBytesWithSalary(200m));
                File.WriteAllBytes(settingsPath + ".backup1", CanonicalSettingsBytesWithSalary(100m));
                WhileHeldLikeRealtimeScan(
                    settingsPath + heldSuffix,
                    scanHold,
                    () => new SettingsStore().Save(
                        settingsPath,
                        CountdownSettings.Empty with
                        {
                            Preferences = CountdownSettings.Empty.Preferences with { MonthlySalary = 300m }
                        }));

                var store = new SettingsStore();
                Equal(300m, store.Load(settingsPath).Settings.Preferences.MonthlySalary, $"{subject}长占用后的主设置");
                Equal(
                    200m,
                    store.Load(settingsPath + ".backup1").Settings.Preferences.MonthlySalary,
                    $"{subject}长占用后的 backup 1");
                Equal(
                    100m,
                    store.Load(settingsPath + ".backup2").Settings.Preferences.MonthlySalary,
                    $"{subject}长占用后的 backup 2");
                foreach (var artifactSuffix in new[] { ".tmp", ".backup2.tmp", ".backup2.rollback" })
                {
                    Equal(false, File.Exists(settingsPath + artifactSuffix), $"{subject}长占用后 {artifactSuffix} 残留");
                }
            });
        }
    }

    private static void VerifySaveLockFailureNamesOperationAndPaths()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var backupOnePath = settingsPath + ".backup1";
            var backupTwoPath = settingsPath + ".backup2";
            var mainBytes = CanonicalSettingsBytesWithSalary(300m);
            var backupOneBytes = CanonicalSettingsBytesWithSalary(200m);
            var backupTwoBytes = CanonicalSettingsBytesWithSalary(100m);
            File.WriteAllBytes(settingsPath, mainBytes);
            File.WriteAllBytes(backupOnePath, backupOneBytes);
            File.WriteAllBytes(backupTwoPath, backupTwoBytes);
            var candidate = SettingsContract.Deserialize(SettingsFixtures.VersionSeven).Settings;

            // 占用持续到保存放弃。系统给 File.Replace / File.Move 的共享冲突消息不带路径，诊断必须自己写明操作和文件。
            IOException failure;
            var elapsed = Stopwatch.StartNew();
            using (new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                failure = Throws<IOException>(
                    () => new SettingsStore().Save(settingsPath, candidate),
                    "扫描占用持续到放弃的主替换");
            }

            elapsed.Stop();
            Equal(
                true,
                failure.Message.StartsWith(
                    $"设置文件替换失败：{settingsPath}.tmp → {settingsPath}，原文件转存为 {backupOnePath}（",
                    StringComparison.Ordinal),
                $"保存失败消息写明操作和路径（实际：{failure.Message}）");
            Equal(false, failure.Message.Contains("版本七便签", StringComparison.Ordinal), "保存失败消息不含设置正文");
            Equal(unchecked((int)0x80070020), failure.HResult, "保存失败保留共享冲突 HRESULT");
            Equal(true, elapsed.Elapsed < TimeSpan.FromSeconds(5), "持续占用时保存在其他写入方的 5 秒互斥等待内放弃");
            Equal(true, mainBytes.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "放弃后主设置");
            Equal(true, backupOneBytes.AsSpan().SequenceEqual(File.ReadAllBytes(backupOnePath)), "放弃后 backup 1");
            Equal(true, backupTwoBytes.AsSpan().SequenceEqual(File.ReadAllBytes(backupTwoPath)), "放弃后还原的 backup 2");
            foreach (var artifactSuffix in new[] { ".tmp", ".backup2.tmp", ".backup2.rollback" })
            {
                Equal(false, File.Exists(settingsPath + artifactSuffix), $"放弃后 {artifactSuffix} 残留");
            }
        });
    }

    private static void WhileHeldLikeRealtimeScan(string path, TimeSpan hold, Action action)
    {
        // 模拟实时扫描：外部句柄共享读写但不共享删除，覆盖写入仍成功，改名、替换和删除在释放前遇到共享冲突。
        var scanner = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var release = Task.Delay(hold).ContinueWith(_ => scanner.Dispose(), TaskScheduler.Default);
        try
        {
            ThrowsAny<IOException, UnauthorizedAccessException>(
                () => File.Move(path, path + ".probe"),
                "外部句柄阻止改名");
            action();
        }
        finally
        {
            release.Wait();
        }
    }

    private static void VerifySaveKeepsTwoPriorLegalGenerations()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var store = new SettingsStore();
            var first = CountdownSettings.Empty with
            {
                Preferences = CountdownSettings.Empty.Preferences with { MonthlySalary = 1000m }
            };
            var second = CountdownSettings.Empty with
            {
                Preferences = CountdownSettings.Empty.Preferences with { MonthlySalary = 2000m }
            };
            var third = CountdownSettings.Empty with
            {
                Preferences = CountdownSettings.Empty.Preferences with { MonthlySalary = 3000m }
            };

            store.Save(settingsPath, first);
            store.Save(settingsPath, second);
            store.Save(settingsPath, third);

            Equal(3000m, store.Load(settingsPath).Settings.Preferences.MonthlySalary, "当前主设置");
            Equal(
                2000m,
                store.Load(settingsPath + ".backup1").Settings.Preferences.MonthlySalary,
                "backup 1");
            Equal(
                1000m,
                store.Load(settingsPath + ".backup2").Settings.Preferences.MonthlySalary,
                "backup 2");
        });
    }

    private static void VerifyVisibleFullDates()
    {
        Equal("2032 年 1 月 2 日", DateDisplay.FullDate(new DateOnly(2032, 1, 2)), "个位月日无前导零");
        var beforeMidnight = new DateTimeOffset(2031, 12, 31, 15, 59, 59, TimeSpan.Zero);
        Equal("2031 年 12 月 31 日 23:59:59", DateDisplay.FullMoment(beforeMidnight, includeSeconds: true), "北京时间跨年前一秒");
        Equal("2032 年 1 月 1 日 00:00:00", DateDisplay.FullMoment(beforeMidnight.AddSeconds(1), includeSeconds: true), "北京时间跨年午夜");
        Equal("2032 年 1 月 1 日 00:00", DateDisplay.FullMoment(beforeMidnight.AddSeconds(1)), "完整时刻分钟精度");
        Equal("2032 年 1 月 1 日 00:00", DateDisplay.FullMoment(beforeMidnight.AddSeconds(1).ToOffset(TimeSpan.FromHours(-5))), "输入偏移不改变北京时间");
        Equal("12 月 31 日 23:59", DateDisplay.Deadline(beforeMidnight), "截止跨年前一分钟");
        Equal("1 月 1 日 00:00", DateDisplay.Deadline(beforeMidnight.AddSeconds(1)), "截止跨年午夜");
        Equal("12 月 31 日", DateDisplay.MonthDay(beforeMidnight), "月日短日期跨年前一秒");
        Equal("1 月 1 日", DateDisplay.MonthDay(beforeMidnight.AddSeconds(1)), "月日短日期跨年午夜");
    }

    private static void VerifyVisibleNoteGroups()
    {
        var now = new DateTimeOffset(2031, 12, 31, 16, 0, 0, TimeSpan.Zero);
        Equal("今天 · 1 月 1 日", DateDisplay.NoteGroup(new DateOnly(2032, 1, 1), now), "午夜今天使用北京时间");
        Equal("昨天 · 2031 年 12 月 31 日", DateDisplay.NoteGroup(new DateOnly(2031, 12, 31), now), "跨年昨天保留年份");
        Equal("2031 年 12 月 30 日 · 周二", DateDisplay.NoteGroup(new DateOnly(2031, 12, 30), now), "跨年组头保留年份和周名");
        Equal("1 月 2 日 · 周五", DateDisplay.NoteGroup(new DateOnly(2032, 1, 2), now), "同年组头省略年份");
        Equal("今天 · 12 月 31 日", DateDisplay.NoteGroup(new DateOnly(2031, 12, 31), now.AddSeconds(-1)), "午夜前组头仍是今天");
        Equal("未设置日期", DateDisplay.NoteGroup(null, now), "历史未设日期不伪造日期");
    }

    private static void VerifyStartupPrefersMissingOrStrictValidMain()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var store = new SettingsStore();
            var promptCount = 0;
            var firstRun = store.LoadForStartup(
                settingsPath,
                _ =>
                {
                    promptCount++;
                    throw new VerificationException("首次运行不应提供恢复候选。");
                });
            Equal(0, firstRun.Settings.Countdowns.Count, "首次运行空倒计时");
            Equal(0, firstRun.Settings.Notes.Count, "首次运行空便签");
            Equal(SettingsRecoveryOutcome.None, firstRun.Recovery, "首次运行没有恢复结果");

            File.WriteAllText(
                settingsPath + ".backup1",
                SettingsContract.SerializeCanonical(SettingsContract.Deserialize(SettingsFixtures.VersionSeven).Settings),
                new UTF8Encoding(false));
            store.Save(settingsPath, CountdownSettings.Empty);
            var loaded = store.LoadForStartup(
                settingsPath,
                _ =>
                {
                    promptCount++;
                    throw new VerificationException("合法主设置不应提供恢复候选。");
                });

            Equal(0, promptCount, "恢复提示次数");
            Equal(0, loaded.Settings.Countdowns.Count, "合法空主设置优先于非空备份");
            Equal(0, loaded.Settings.Notes.Count, "合法空主设置便签");
            Equal(SettingsRecoveryOutcome.None, loaded.Recovery, "合法主设置没有恢复结果");
        });
    }

    private static void VerifyStartupRestoresLatestLegalBackupAfterConfirmation()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var damagedBytes = Encoding.UTF8.GetBytes("{invalid-json");
            File.WriteAllBytes(settingsPath, damagedBytes);
            File.WriteAllText(
                settingsPath + ".backup1",
                SettingsFixtures.VersionTen.Replace(
                    "\"schemaVersion\": 10",
                    "\"schemaVersion\": 10, \"foreign\": true",
                    StringComparison.Ordinal),
                new UTF8Encoding(false));
            var backupSettings = CountdownSettings.Empty with
            {
                Preferences = CountdownSettings.Empty.Preferences with { MonthlySalary = 2468m }
            };
            File.WriteAllText(
                settingsPath + ".backup2",
                SettingsContract.SerializeCanonical(backupSettings),
                new UTF8Encoding(false));

            var promptCount = 0;
            var loaded = new SettingsStore().LoadForStartup(
                settingsPath,
                prompt =>
                {
                    promptCount++;
                    Equal(2, prompt.BackupGeneration, "提供的最新合法备份代次");
                    return SettingsRecoveryDecision.RecoverBackup;
                });

            Equal(1, promptCount, "恢复提示次数");
            Equal(2468m, loaded.Settings.Preferences.MonthlySalary, "恢复返回设置");
            Equal(SettingsRecoveryOutcome.RestoredWithOriginalPreserved, loaded.Recovery, "恢复结果确认原字节已另存");
            Equal(
                2468m,
                new SettingsStore().Load(settingsPath).Settings.Preferences.MonthlySalary,
                "从主路径回读的恢复设置");
            var evidenceFiles = Directory.GetFiles(
                Path.Combine(directory, "settings-recovery-evidence"),
                "settings.corrupt.*.json");
            Equal(1, evidenceFiles.Length, "损坏主设置证据数量");
            Equal(
                true,
                damagedBytes.AsSpan().SequenceEqual(File.ReadAllBytes(evidenceFiles[0])),
                "损坏主设置逐字节证据");
        });
    }

    private static void VerifyStartupReadbackFailureRollsBackRecovery()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var damagedBytes = Encoding.UTF8.GetBytes("{still-damaged");
            File.WriteAllBytes(settingsPath, damagedBytes);
            File.WriteAllText(
                settingsPath + ".backup1",
                SettingsContract.SerializeCanonical(CountdownSettings.Empty),
                new UTF8Encoding(false));
            var operations = new ReadbackFailingSettingsFileOperations(settingsPath);
            var store = new SettingsStore(fileOperations: operations);

            Throws<SettingsRecoveryException>(
                () => store.LoadForStartup(
                    settingsPath,
                    _ => SettingsRecoveryDecision.RecoverBackup),
                "恢复回读失败");

            Equal(
                true,
                damagedBytes.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)),
                "恢复回读失败后的原主设置字节");
            Equal(true, operations.ReadbackFailureInjected, "恢复回读故障注入");
        });
    }

    private static void VerifyStartupRecoveryWritesRequireExplicitAuthorization()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var damagedBytes = Encoding.UTF8.GetBytes("{active-acceptance-damaged-main");
            var backupBytes = CanonicalSettingsBytesWithSalary(2468m);
            File.WriteAllBytes(settingsPath, damagedBytes);
            File.WriteAllBytes(settingsPath + ".backup1", backupBytes);
            var promptCount = 0;
            var store = new SettingsStore();

            Throws<SettingsRecoveryException>(
                () => store.LoadForStartup(
                    settingsPath,
                    _ =>
                    {
                        promptCount++;
                        return SettingsRecoveryDecision.RecoverBackup;
                    },
                    recoveryAllowed: false),
                "active acceptance 恢复写授权");

            Equal(0, promptCount, "active acceptance 恢复提示次数");
            Equal(true, damagedBytes.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "active acceptance 主设置字节");
            Equal(true, backupBytes.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath + ".backup1")), "active acceptance backup 1 字节");
            Equal(false, Directory.Exists(Path.Combine(directory, "settings-recovery-evidence")), "active acceptance 恢复证据目录");
            Equal(false, File.Exists(settingsPath + ".tmp"), "active acceptance 临时设置");

            var loaded = store.LoadForStartup(
                settingsPath,
                _ =>
                {
                    promptCount++;
                    return SettingsRecoveryDecision.RecoverBackup;
                },
                recoveryAllowed: true);

            Equal(1, promptCount, "released acceptance 恢复提示次数");
            Equal(2468m, loaded.Settings.Preferences.MonthlySalary, "released acceptance 恢复设置");
            Equal(2468m, store.Load(settingsPath).Settings.Preferences.MonthlySalary, "released acceptance 主路径回读");
        });
    }

    private static void VerifyStartupOccupiedSettingsPathNeverStartsEmpty()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            Directory.CreateDirectory(settingsPath);
            var promptCount = 0;

            Throws<SettingsRecoveryException>(
                () => new SettingsStore().LoadForStartup(
                    settingsPath,
                    _ =>
                    {
                        promptCount++;
                        return SettingsRecoveryDecision.RecoverBackup;
                    }),
                "目录占用 settingsPath");

            Equal(0, promptCount, "目录占用 settingsPath 的恢复提示次数");
            Equal(true, Directory.Exists(settingsPath), "目录占用 settingsPath 保持原样");

            Throws<SettingsRecoveryUnavailableException>(
                () => new SettingsStore(fileOperations: new AccessDeniedPathStateSettingsFileOperations())
                    .LoadForStartup(
                        Path.Combine(directory, "inaccessible-settings.json"),
                        _ =>
                        {
                            promptCount++;
                            return SettingsRecoveryDecision.RecoverBackup;
                        }),
                "settingsPath 状态探测 access denied 进入无合法备份退出");
            Equal(0, promptCount, "settingsPath access denied 的恢复提示次数");
        });
    }

    private static void VerifyStartupAclDeniedMainEntersBackupRecovery()
    {
        WithTemporaryDirectory(directory =>
        {
            var deniedMainBytes = Encoding.UTF8.GetBytes("{acl-denied-main");
            var backupBytes = CanonicalSettingsBytesWithSalary(2468m);

            var approvePath = Path.Combine(directory, "settings-approve.json");
            File.WriteAllBytes(approvePath, deniedMainBytes);
            File.WriteAllBytes(approvePath + ".backup1", backupBytes);
            var approveOperations = new AclDeniedSettingsFileOperations(
                approvePath,
                denyWholeDirectory: false);
            var approveStore = new SettingsStore(fileOperations: approveOperations);
            var approvePromptCount = 0;
            var loaded = approveStore.LoadForStartup(
                approvePath,
                prompt =>
                {
                    approvePromptCount++;
                    Equal(1, prompt.BackupGeneration, "ACL 拒绝主设置后提供的备份代次");
                    return SettingsRecoveryDecision.RecoverBackup;
                });

            Equal(1, approvePromptCount, "ACL 拒绝主设置的恢复提示次数");
            Equal(2468m, loaded.Settings.Preferences.MonthlySalary, "ACL 拒绝后恢复返回设置");
            Equal(SettingsRecoveryOutcome.RestoredWithoutOriginal, loaded.Recovery, "ACL 恢复结果不虚构原文件副本");
            Equal(
                2468m,
                approveStore.Load(approvePath).Settings.Preferences.MonthlySalary,
                "ACL 拒绝恢复后的主路径回读");
            Equal(
                true,
                backupBytes.AsSpan().SequenceEqual(File.ReadAllBytes(approvePath + ".backup1")),
                "ACL 恢复不改写 backup 1");
            Equal(
                false,
                Directory.Exists(Path.Combine(directory, "settings-recovery-evidence")),
                "ACL 拒绝主字节不可读时不产生恢复证据");
            Equal(true, approveOperations.DenialClearedByReplace, "ACL 恢复替换完成后解除拒绝");

            var declinePath = Path.Combine(directory, "settings-decline.json");
            File.WriteAllBytes(declinePath, deniedMainBytes);
            File.WriteAllBytes(declinePath + ".backup1", backupBytes);
            var declineStore = new SettingsStore(fileOperations: new AclDeniedSettingsFileOperations(
                declinePath,
                denyWholeDirectory: false));
            var declinePromptCount = 0;
            Throws<SettingsRecoveryDeclinedException>(
                () => declineStore.LoadForStartup(
                    declinePath,
                    _ =>
                    {
                        declinePromptCount++;
                        return SettingsRecoveryDecision.Exit;
                    }),
                "ACL 拒绝主设置后拒绝恢复");
            Equal(1, declinePromptCount, "ACL 拒绝后拒绝恢复的提示次数");
            Equal(
                true,
                deniedMainBytes.AsSpan().SequenceEqual(File.ReadAllBytes(declinePath)),
                "拒绝恢复后原主设置字节保持");
            Equal(
                true,
                backupBytes.AsSpan().SequenceEqual(File.ReadAllBytes(declinePath + ".backup1")),
                "拒绝恢复后 backup 1 字节保持");

            var deniedDirectory = Path.Combine(directory, "denied-parent");
            Directory.CreateDirectory(deniedDirectory);
            var deniedPath = Path.Combine(deniedDirectory, "settings.json");
            File.WriteAllBytes(deniedPath, deniedMainBytes);
            File.WriteAllBytes(deniedPath + ".backup1", backupBytes);
            var noBackupStore = new SettingsStore(fileOperations: new AclDeniedSettingsFileOperations(
                deniedPath,
                denyWholeDirectory: true));
            var noBackupPromptCount = 0;
            Throws<SettingsRecoveryUnavailableException>(
                () => noBackupStore.LoadForStartup(
                    deniedPath,
                    _ =>
                    {
                        noBackupPromptCount++;
                        return SettingsRecoveryDecision.RecoverBackup;
                    }),
                "ACL 父目录拒绝且无合法备份");
            Equal(0, noBackupPromptCount, "ACL 父目录拒绝时不提供恢复提示");
            Equal(
                true,
                deniedMainBytes.AsSpan().SequenceEqual(File.ReadAllBytes(deniedPath)),
                "无合法备份时原主设置字节保持");
        });
    }

    private static void VerifyStartupRealFilesystemAclDenialEntersRecovery()
    {
        WithTemporaryDirectory(directory =>
        {
            var backupBytes = CanonicalSettingsBytesWithSalary(1357m);

            var fileDeniedPath = Path.Combine(directory, "file-denied-settings.json");
            File.WriteAllBytes(fileDeniedPath, Encoding.UTF8.GetBytes("{real-acl-denied-main"));
            File.WriteAllBytes(fileDeniedPath + ".backup1", backupBytes);
            var fileDenyRule = DenyCurrentUserRead(fileDeniedPath);
            try
            {
                var filePromptCount = 0;
                Throws<SettingsRecoveryDeclinedException>(
                    () => new SettingsStore().LoadForStartup(
                        fileDeniedPath,
                        prompt =>
                        {
                            filePromptCount++;
                            Equal(1, prompt.BackupGeneration, "真实 ACL 文件拒绝后提供的备份代次");
                            return SettingsRecoveryDecision.Exit;
                        }),
                    "真实 ACL 文件拒绝进入恢复提示而非穿透退出");
                Equal(1, filePromptCount, "真实 ACL 文件拒绝的恢复提示次数");
            }
            finally
            {
                RestoreCurrentUserAccess(fileDeniedPath, fileDenyRule);
            }

            var deniedDirectory = Path.Combine(directory, "real-denied-parent");
            Directory.CreateDirectory(deniedDirectory);
            var directoryDenyRule = DenyCurrentUserRead(deniedDirectory);
            var dirDeniedPath = Path.Combine(deniedDirectory, "settings.json");
            File.WriteAllBytes(dirDeniedPath, Encoding.UTF8.GetBytes("{real-acl-denied-main"));
            File.WriteAllBytes(dirDeniedPath + ".backup1", backupBytes);
            try
            {
                var directoryPromptCount = 0;
                Throws<SettingsRecoveryUnavailableException>(
                    () => new SettingsStore().LoadForStartup(
                        dirDeniedPath,
                        _ =>
                        {
                            directoryPromptCount++;
                            return SettingsRecoveryDecision.RecoverBackup;
                        }),
                    "真实 ACL 父目录拒绝进入无合法备份退出而非穿透");
                Equal(0, directoryPromptCount, "真实 ACL 父目录拒绝的恢复提示次数");
            }
            finally
            {
                RestoreCurrentUserAccess(deniedDirectory, directoryDenyRule);
            }
        });
    }

    private static System.Security.AccessControl.FileSystemAccessRule DenyCurrentUserRead(string path)
    {
        var identity = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
        if (File.Exists(path))
        {
            var rule = new System.Security.AccessControl.FileSystemAccessRule(
                identity,
                System.Security.AccessControl.FileSystemRights.Read,
                System.Security.AccessControl.AccessControlType.Deny);
            var fileInfo = new FileInfo(path);
            var security = fileInfo.GetAccessControl();
            security.AddAccessRule(rule);
            fileInfo.SetAccessControl(security);
            return rule;
        }

        var directoryRule = new System.Security.AccessControl.FileSystemAccessRule(
            identity,
            System.Security.AccessControl.FileSystemRights.Read,
            System.Security.AccessControl.InheritanceFlags.ContainerInherit |
                System.Security.AccessControl.InheritanceFlags.ObjectInherit,
            System.Security.AccessControl.PropagationFlags.None,
            System.Security.AccessControl.AccessControlType.Deny);
        var directoryInfo = new DirectoryInfo(path);
        var directorySecurity = directoryInfo.GetAccessControl();
        directorySecurity.AddAccessRule(directoryRule);
        directoryInfo.SetAccessControl(directorySecurity);
        return directoryRule;
    }

    private static void RestoreCurrentUserAccess(
        string path,
        System.Security.AccessControl.FileSystemAccessRule rule)
    {
        if (File.Exists(path))
        {
            var fileInfo = new FileInfo(path);
            var security = fileInfo.GetAccessControl();
            security.RemoveAccessRuleSpecific(rule);
            fileInfo.SetAccessControl(security);
            return;
        }

        var directoryInfo = new DirectoryInfo(path);
        var directorySecurity = directoryInfo.GetAccessControl();
        directorySecurity.RemoveAccessRuleSpecific(rule);
        directoryInfo.SetAccessControl(directorySecurity);
    }

    private static void VerifyStartupFailedReadbackAndRollbackPreservesOriginalMainArtifact()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var damagedBytes = Encoding.UTF8.GetBytes("{original-main-without-readable-evidence");
            File.WriteAllBytes(settingsPath, damagedBytes);
            File.WriteAllText(
                settingsPath + ".backup1",
                SettingsContract.SerializeCanonical(CountdownSettings.Empty),
                new UTF8Encoding(false));
            var operations = new RecoveryRollbackFailingSettingsFileOperations(settingsPath);
            var store = new SettingsStore(fileOperations: operations);

            Throws<SettingsRecoveryException>(
                () => store.LoadForStartup(
                    settingsPath,
                    _ => SettingsRecoveryDecision.RecoverBackup),
                "恢复回读和原主回滚同时失败");

            Equal(true, operations.EvidenceReadFailureInjected, "恢复证据读取故障注入");
            Equal(true, operations.ReadbackFailureInjected, "恢复主路径回读故障注入");
            Equal(true, operations.RollbackFailureInjected, "原主回滚故障注入");
            var rollbackFiles = Directory.GetFiles(directory, "settings.json.recovery-rollback-*");
            Equal(1, rollbackFiles.Length, "未决 recovery rollback artifact 数量");
            Equal(
                true,
                damagedBytes.AsSpan().SequenceEqual(File.ReadAllBytes(rollbackFiles[0])),
                "未决 recovery rollback artifact 原主字节");
        });
    }

    private static void VerifyStartupMainDisappearanceAfterPromptNeverStartsEmpty()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            File.WriteAllText(settingsPath, "{damaged-before-prompt", new UTF8Encoding(false));
            File.WriteAllText(
                settingsPath + ".backup1",
                SettingsContract.SerializeCanonical(CountdownSettings.Empty),
                new UTF8Encoding(false));

            Throws<SettingsRecoveryException>(
                () => new SettingsStore().LoadForStartup(
                    settingsPath,
                    _ =>
                    {
                        File.Delete(settingsPath);
                        return SettingsRecoveryDecision.RecoverBackup;
                    }),
                "恢复确认后主文件消失");

            Equal(false, File.Exists(settingsPath), "恢复确认后不重建已消失的主设置");
        });
    }

    private static void VerifyStartupRefusalOrNoBackupNeverWrites()
    {
        WithTemporaryDirectory(directory =>
        {
            var refusedPath = Path.Combine(directory, "refused.json");
            var refusedBytes = Encoding.UTF8.GetBytes("{refused-damaged");
            File.WriteAllBytes(refusedPath, refusedBytes);
            File.WriteAllText(
                refusedPath + ".backup1",
                SettingsContract.SerializeCanonical(CountdownSettings.Empty),
                new UTF8Encoding(false));
            Throws<SettingsRecoveryDeclinedException>(
                () => new SettingsStore().LoadForStartup(
                    refusedPath,
                    _ => SettingsRecoveryDecision.Exit),
                "用户拒绝恢复");
            Equal(
                true,
                refusedBytes.AsSpan().SequenceEqual(File.ReadAllBytes(refusedPath)),
                "用户拒绝后的主设置字节");
            Equal(
                false,
                Directory.Exists(Path.Combine(directory, "settings-recovery-evidence")),
                "用户拒绝前不写恢复证据");

            var unavailablePath = Path.Combine(directory, "unavailable.json");
            var unavailableBytes = Encoding.UTF8.GetBytes("{no-backup");
            File.WriteAllBytes(unavailablePath, unavailableBytes);
            File.WriteAllText(unavailablePath + ".backup1", "{}", new UTF8Encoding(false));
            var promptCount = 0;
            Throws<SettingsRecoveryUnavailableException>(
                () => new SettingsStore().LoadForStartup(
                    unavailablePath,
                    _ =>
                    {
                        promptCount++;
                        return SettingsRecoveryDecision.RecoverBackup;
                    }),
                "无合法备份");
            Equal(0, promptCount, "无合法备份提示次数");
            Equal(
                true,
                unavailableBytes.AsSpan().SequenceEqual(File.ReadAllBytes(unavailablePath)),
                "无合法备份时的主设置字节");
        });
    }

    private static void VerifyStartupReadOnlyOrUnreadableMainNeverOverwrites()
    {
        WithTemporaryDirectory(directory =>
        {
            var readOnlyPath = Path.Combine(directory, "readonly.json");
            var readOnlyBytes = Encoding.UTF8.GetBytes("{readonly-damaged");
            File.WriteAllBytes(readOnlyPath, readOnlyBytes);
            File.WriteAllText(
                readOnlyPath + ".backup1",
                SettingsContract.SerializeCanonical(CountdownSettings.Empty),
                new UTF8Encoding(false));
            File.SetAttributes(readOnlyPath, FileAttributes.ReadOnly);
            try
            {
                ThrowsAny<IOException, UnauthorizedAccessException>(
                    () => new SettingsStore().LoadForStartup(
                        readOnlyPath,
                        _ => SettingsRecoveryDecision.RecoverBackup),
                    "只读主设置恢复替换");
            }
            finally
            {
                File.SetAttributes(readOnlyPath, FileAttributes.Normal);
            }

            Equal(
                true,
                readOnlyBytes.AsSpan().SequenceEqual(File.ReadAllBytes(readOnlyPath)),
                "只读主设置字节");

            var unreadablePath = Path.Combine(directory, "unreadable.json");
            var unreadableBytes = Encoding.UTF8.GetBytes("{unreadable-damaged");
            File.WriteAllBytes(unreadablePath, unreadableBytes);
            File.WriteAllText(
                unreadablePath + ".backup1",
                SettingsContract.SerializeCanonical(CountdownSettings.Empty),
                new UTF8Encoding(false));
            var promptCount = 0;
            using (File.Open(unreadablePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                ThrowsAny<IOException, UnauthorizedAccessException>(
                    () => new SettingsStore().LoadForStartup(
                        unreadablePath,
                        _ =>
                        {
                            promptCount++;
                            return SettingsRecoveryDecision.RecoverBackup;
                        }),
                    "独占不可读主设置恢复替换");
            }

            Equal(1, promptCount, "不可读主设置恢复提示次数");
            Equal(
                true,
                unreadableBytes.AsSpan().SequenceEqual(File.ReadAllBytes(unreadablePath)),
                "不可读主设置字节");
        });
    }

    private static void VerifyInvalidMainNeverEntersBackupHistory()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var invalidBytes = Encoding.UTF8.GetBytes("{invalid-main");
            File.WriteAllBytes(settingsPath, invalidBytes);
            Throws<SettingsValidationException>(
                () => new SettingsStore().Save(settingsPath, CountdownSettings.Empty),
                "无效主设置保存");
            Equal(false, File.Exists(settingsPath + ".backup1"), "无效主设置 backup 1");
            Equal(false, File.Exists(settingsPath + ".backup2"), "无效主设置 backup 2");
            Equal(
                true,
                invalidBytes.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)),
                "无效主设置原字节");
        });
    }

    private static void VerifySaveHistoryPreflightDoesNotConsumeDomainClock()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            File.WriteAllBytes(settingsPath, CanonicalSettingsBytesWithSalary(200m));
            File.WriteAllBytes(settingsPath + ".backup1", CanonicalSettingsBytesWithSalary(100m));
            var clock = new CountingClock(new DateTimeOffset(2032, 4, 15, 4, 0, 0, TimeSpan.Zero));

            new SettingsStore(clock: clock).Save(
                settingsPath,
                CountdownSettings.Empty with
                {
                    Preferences = CountdownSettings.Empty.Preferences with { MonthlySalary = 300m }
                });

            Equal(0, clock.ReadCount, "保存历史预检业务时钟读取次数");
        });
    }

    private static void VerifyReplacementFailurePreservesMainAndBackupGenerations()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var backupOnePath = settingsPath + ".backup1";
            var backupTwoPath = settingsPath + ".backup2";
            var mainBytes = CanonicalSettingsBytesWithSalary(300m);
            var backupOneBytes = CanonicalSettingsBytesWithSalary(200m);
            var backupTwoBytes = CanonicalSettingsBytesWithSalary(100m);
            File.WriteAllBytes(settingsPath, mainBytes);
            File.WriteAllBytes(backupOnePath, backupOneBytes);
            File.WriteAllBytes(backupTwoPath, backupTwoBytes);
            File.SetAttributes(settingsPath, FileAttributes.ReadOnly);
            try
            {
                ThrowsAny<IOException, UnauthorizedAccessException>(
                    () => new SettingsStore().Save(
                        settingsPath,
                        CountdownSettings.Empty with
                        {
                            Preferences = CountdownSettings.Empty.Preferences with { MonthlySalary = 400m }
                        }),
                    "主设置替换失败");
            }
            finally
            {
                File.SetAttributes(settingsPath, FileAttributes.Normal);
            }

            Equal(true, mainBytes.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "替换失败主设置");
            Equal(true, backupOneBytes.AsSpan().SequenceEqual(File.ReadAllBytes(backupOnePath)), "替换失败 backup 1");
            Equal(true, backupTwoBytes.AsSpan().SequenceEqual(File.ReadAllBytes(backupTwoPath)), "替换失败 backup 2");
        });
    }

    private static void VerifyFailedBackupRollbackPreservesArtifactAndBlocksNextSave()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var backupOnePath = settingsPath + ".backup1";
            var backupTwoPath = settingsPath + ".backup2";
            var rollbackPath = backupTwoPath + ".rollback";
            var mainBytes = CanonicalSettingsBytesWithSalary(300m);
            var backupOneBytes = CanonicalSettingsBytesWithSalary(200m);
            var backupTwoBytes = CanonicalSettingsBytesWithSalary(100m);
            File.WriteAllBytes(settingsPath, mainBytes);
            File.WriteAllBytes(backupOnePath, backupOneBytes);
            File.WriteAllBytes(backupTwoPath, backupTwoBytes);
            var operations = new SaveRollbackFailingSettingsFileOperations(settingsPath, backupTwoPath);

            var rollbackFailure = Throws<IOException>(
                () => new SettingsStore(fileOperations: operations).Save(
                    settingsPath,
                    CountdownSettings.Empty with
                    {
                        Preferences = CountdownSettings.Empty.Preferences with { MonthlySalary = 400m }
                    }),
                "backup 2 回滚失败");

            // 调用方只保留 Message，两步的原因（含操作和路径）必须都在外层消息里。
            Equal(
                true,
                rollbackFailure.Message.Contains("Injected main settings commit failure.", StringComparison.Ordinal) &&
                rollbackFailure.Message.Contains("Injected backup 2 rollback failure.", StringComparison.Ordinal),
                $"backup 2 回滚失败消息带出提交与还原的原因（实际：{rollbackFailure.Message}）");
            Equal(true, operations.CommitFailureInjected, "主设置提交故障注入");
            Equal(true, operations.RollbackFailureInjected, "backup 2 回滚故障注入");
            Equal(true, File.Exists(rollbackPath), "未决 backup 2 rollback artifact");
            Equal(true, mainBytes.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "回滚失败主设置");
            Equal(true, backupOneBytes.AsSpan().SequenceEqual(File.ReadAllBytes(backupOnePath)), "回滚失败 backup 1");
            Equal(true, backupOneBytes.AsSpan().SequenceEqual(File.ReadAllBytes(backupTwoPath)), "回滚失败当前 backup 2");
            Equal(true, backupTwoBytes.AsSpan().SequenceEqual(File.ReadAllBytes(rollbackPath)), "回滚失败原 backup 2 artifact");

            Throws<IOException>(
                () => new SettingsStore().Save(
                    settingsPath,
                    CountdownSettings.Empty with
                    {
                        Preferences = CountdownSettings.Empty.Preferences with { MonthlySalary = 500m }
                    }),
                "存在未决 backup 2 rollback artifact 时继续保存");

            Equal(true, mainBytes.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "闭锁后主设置");
            Equal(true, backupOneBytes.AsSpan().SequenceEqual(File.ReadAllBytes(backupOnePath)), "闭锁后 backup 1");
            Equal(true, backupOneBytes.AsSpan().SequenceEqual(File.ReadAllBytes(backupTwoPath)), "闭锁后当前 backup 2");
            Equal(true, backupTwoBytes.AsSpan().SequenceEqual(File.ReadAllBytes(rollbackPath)), "闭锁后原 backup 2 artifact");
        });
    }

    private static byte[] CanonicalSettingsBytesWithSalary(decimal salary) =>
        Encoding.UTF8.GetBytes(SettingsContract.SerializeCanonical(
            CountdownSettings.Empty with
            {
                Preferences = CountdownSettings.Empty.Preferences with { MonthlySalary = salary }
            }));

    private static void VerifyDanglingReminderStateIsRejected()
    {
        var settings = CountdownSettings.Empty with
        {
            ReminderStates = new Dictionary<string, ReminderRuleState>(StringComparer.OrdinalIgnoreCase)
            {
                ["missing-rule"] = new(
                    "missing-rule",
                    new DateTimeOffset(2030, 1, 2, 3, 4, 0, TimeSpan.Zero),
                    null)
            }
        };

        Throws<SettingsValidationException>(
            () => SettingsContract.SerializeCanonical(settings),
            "悬空提醒状态");
    }

    private static void VerifyFailedWritePreservesExistingSettings()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var original = Encoding.UTF8.GetBytes(SettingsContract.SerializeCanonical(
                SettingsContract.Deserialize(SettingsFixtures.VersionSeven).Settings));
            File.WriteAllBytes(settingsPath, original);
            Directory.CreateDirectory(settingsPath + ".tmp");

            var elapsed = Stopwatch.StartNew();
            var failure = ThrowsAny<IOException, UnauthorizedAccessException>(
                () => new SettingsStore().Save(settingsPath, CountdownSettings.Empty),
                "注入的设置写入失败");
            elapsed.Stop();

            Equal(
                true,
                failure.Message.StartsWith($"设置文件写入失败：{settingsPath}.tmp（", StringComparison.Ordinal),
                $"确定性写入失败消息写明操作和路径（实际：{failure.Message}）");
            // 目录占位这类确定性失败不是扫描占用，不得等满重试预算（保存在界面线程上同步执行）。
            Equal(true, elapsed.Elapsed < TimeSpan.FromSeconds(1), "确定性写入失败不等待扫描占用预算");
            var afterFailure = File.ReadAllBytes(settingsPath);
            Equal(true, original.AsSpan().SequenceEqual(afterFailure), "写入失败后的旧设置字节");
        });
    }

    private static void VerifyReplacementFailurePreservesExistingSettings()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var original = Encoding.UTF8.GetBytes(SettingsContract.SerializeCanonical(
                SettingsContract.Deserialize(SettingsFixtures.VersionSeven).Settings));
            File.WriteAllBytes(settingsPath, original);
            File.SetAttributes(settingsPath, FileAttributes.ReadOnly);
            try
            {
                ThrowsAny<IOException, UnauthorizedAccessException>(
                    () => new SettingsStore().Save(settingsPath, CountdownSettings.Empty),
                    "注入的设置替换失败");

                var afterFailure = File.ReadAllBytes(settingsPath);
                Equal(true, original.AsSpan().SequenceEqual(afterFailure), "替换失败后的旧设置字节");
            }
            finally
            {
                File.SetAttributes(settingsPath, FileAttributes.Normal);
                var temporaryPath = settingsPath + ".tmp";
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
        });
    }

    private static void VerifySettingsMutexName()
    {
        const string settingsPath = @"C:\Users\Test User\AppData\Local\MinminCountdown\settings.json";
        const string expected =
            @"Global\MinminCountdownSettings-3F01BA10B97E42E0489BF1AEE48064906541B7A4371C2A3BD324ADEE7D70A538";
        Equal(expected, SettingsMutex.GetWriteMutexName(settingsPath), "设置写入互斥锁名称");
    }

    private static void VerifyDesktopWorkspaceSnapshotAndFilter()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2034, 5, 6, 1, 2, 3, TimeSpan.Zero);
            var clock = new CountingClock(nowUtc);
            var store = new SettingsStore(clock: clock);
            var workspace = DesktopWorkspace.Load(settingsPath, store);
            var stateChangedCount = 0;
            object? stateChangedSender = null;
            workspace.StateChanged += (sender, _) =>
            {
                stateChangedCount++;
                stateChangedSender = sender;
            };
            Applied(workspace, new SaveCountdownChange(null, "工作区未到期倒计时", nowUtc.AddDays(2), []), "保存未到期倒计时");
            Applied(workspace, new SaveCountdownChange(null, "工作区已到期倒计时", nowUtc.AddDays(-2), []), "保存已到期倒计时");

            var readsBeforeSnapshot = clock.ReadCount;
            var unfiltered = workspace.Snapshot;
            Equal(1, clock.ReadCount - readsBeforeSnapshot, "一次快照读取业务时钟次数");
            RejectsWrite(
                () => ((IList<CountdownRecord>)unfiltered.Settings.Countdowns).Clear(),
                "快照外层倒计时集合");
            RejectsWrite(
                () => ((IList<string>)unfiltered.Settings.Countdowns[0].TagIds).Add("绕过写入"),
                "快照嵌套标签 ID 集合");

            var eventsBeforeFilter = stateChangedCount;
            workspace.ApplyFilter(unfiltered.Filter with { CountdownStatus = CountdownStatusFilter.Active });
            Equal(eventsBeforeFilter + 1, stateChangedCount, "换筛选值的状态变更次数");
            Equal(true, ReferenceEquals(workspace, stateChangedSender), "状态变更事件发送者是工作区");
            var filtered = workspace.Snapshot;
            Equal(2, unfiltered.AllCountdowns.Count, "筛选前全部倒计时数");
            SequenceEqual(
                new[] { "工作区未到期倒计时" },
                filtered.VisibleCountdowns.Select(record => record.Name).ToArray(),
                "只看进行中时的可见倒计时");
            Equal(2, filtered.AllCountdowns.Count, "筛选后全部倒计时数");
            Equal(1, filtered.AppliedFilterCount, "已应用筛选数");

            var reloaded = DesktopWorkspace.Load(settingsPath, store).Snapshot;
            Equal(2, reloaded.Settings.Countdowns.Count, "重新加载后的倒计时数");
            Equal(nowUtc, reloaded.UtcNow, "快照 UTC 时刻");
            Equal(TimeSpan.FromHours(8), reloaded.BeijingNow.Offset, "快照北京时间偏移");
        });
    }

    private static void VerifyDesktopWorkspaceFilterIsOneNormalizedValue()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var store = new SettingsStore(clock: new FixedClock(new DateTimeOffset(2034, 5, 6, 1, 2, 3, TimeSpan.Zero)));
            store.Save(
                settingsPath,
                CountdownSettings.Empty with
                {
                    Tags =
                    [
                        new TagRecord("tag-first", "第一标签", null),
                        new TagRecord("tag-second", "第二标签", null)
                    ]
                });
            var workspace = DesktopWorkspace.Load(settingsPath, store);
            var stateChangedCount = 0;
            workspace.StateChanged += (_, _) => stateChangedCount++;

            // 标签 ID 按序号忽略大小写比较：重复项只留首次出现的写法，顺序不变。
            var callerTagIds = new[] { "tag-second", "TAG-FIRST", "TAG-SECOND", "tag-first" };
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with
            {
                SelectedTagIds = callerTagIds,
                NoteDate = "2034-05-06",
                UndatedNotesOnly = true
            });
            var stored = workspace.Snapshot.Filter;
            SequenceEqual(new[] { "tag-second", "TAG-FIRST" }, stored.SelectedTagIds, "去重后的筛选标签 ID");
            Equal(null, stored.NoteDate, "只看无日期时的具体日期");
            RejectsWrite(() => ((IList<string>)stored.SelectedTagIds)[0] = "绕过写入", "已存筛选标签 ID 集合");
            callerTagIds[0] = "调用方改写";
            SequenceEqual(
                new[] { "tag-second", "TAG-FIRST" },
                workspace.Snapshot.Filter.SelectedTagIds,
                "调用方改写数组后的筛选标签 ID");

            Applied(workspace, new DeleteTagChange("TAG-SECOND"), "删除筛选中的标签");
            Equal(2, stateChangedCount, "换筛选值与删除标签的状态变更次数");
            SequenceEqual(new[] { "TAG-FIRST" }, workspace.Snapshot.Filter.SelectedTagIds, "删除标签后的筛选标签 ID");
        });
    }

    private static void VerifyDesktopWorkspaceFailedCommitChangesNothing()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2034, 5, 6, 1, 2, 3, TimeSpan.Zero);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: new FixedClock(nowUtc)));
            Applied(workspace, new SaveCountdownChange(null, "已落盘倒计时", nowUtc.AddDays(2), []), "保存首个倒计时");
            var stateChangedCount = 0;
            workspace.StateChanged += (_, _) => stateChangedCount++;
            var memoryBefore = SettingsContract.SerializeCanonical(workspace.Snapshot.Settings);
            var diskBefore = File.ReadAllBytes(settingsPath);
            Directory.CreateDirectory(settingsPath + ".tmp");

            var failed = workspace.Apply(
                new SaveCountdownChange(null, "不应污染工作区状态的倒计时", nowUtc.AddDays(3), []));

            Equal(false, failed.Succeeded, "落盘失败的提交结果");
            Equal(0, stateChangedCount, "落盘失败的状态变更次数");
            Equal(memoryBefore, SettingsContract.SerializeCanonical(workspace.Snapshot.Settings), "落盘失败后的内存设置");
            Equal(true, diskBefore.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "落盘失败后的设置文件字节");
        });
    }

    private static void VerifyDesktopWorkspaceObserverFailureSurfacesAfterCommit()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2034, 5, 6, 1, 2, 3, TimeSpan.Zero);
            var store = new SettingsStore(clock: new FixedClock(nowUtc));
            var workspace = DesktopWorkspace.Load(settingsPath, store);
            workspace.StateChanged += (_, _) => throw new IOException("observer failure");

            var propagated = false;
            try
            {
                workspace.Apply(new SaveCountdownChange(null, "observer 异常前已落盘", nowUtc.AddDays(3), []));
            }
            catch (IOException exception) when (exception.Message == "observer failure")
            {
                propagated = true;
            }

            Equal(true, propagated, "观察者异常传给调用方");
            Equal(
                1,
                workspace.Snapshot.Settings.Countdowns.Count(record => record.Name == "observer 异常前已落盘"),
                "观察者异常后内存中的倒计时数");
            Equal(
                1,
                DesktopWorkspace.Load(settingsPath, store).Snapshot.Settings.Countdowns
                    .Count(record => record.Name == "observer 异常前已落盘"),
                "观察者异常后磁盘上的倒计时数");
        });
    }

    private static void VerifyDesktopWorkspaceCompatibleOnceEditKeepsRuleId()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2034, 5, 6, 1, 2, 3, TimeSpan.Zero);
            var store = new SettingsStore(clock: new FixedClock(nowUtc));
            var workspace = DesktopWorkspace.Load(settingsPath, store);
            var onceDueUtc = nowUtc.AddMinutes(1);
            Applied(
                workspace,
                new SaveNoteChange(
                    null,
                    "工作区一次性提醒事务",
                    new DateTime(2034, 5, 6),
                    false,
                    [],
                    ReminderSchedule.CreateOnce(onceDueUtc)),
                "保存一次性提醒便签");
            var saved = workspace.Snapshot.Settings.Notes.Single();
            var ruleId = saved.ReminderRules.Single().Id;

            Applied(
                workspace,
                new SaveNoteChange(
                    saved.Id,
                    "工作区一次性提醒事务（已编辑正文）",
                    new DateTime(2034, 5, 6),
                    false,
                    [],
                    ReminderRuleCompatibility.ToLegacy(workspace.Snapshot.Settings, saved)),
                "按兼容提醒编辑正文");
            Equal(ruleId, workspace.Snapshot.Settings.Notes.Single().ReminderRules.Single().Id, "兼容编辑后的规则 ID");

            var due = workspace.GetDueReminders(nowUtc.AddMinutes(2)).Single(note => note.Id == saved.Id);
            Equal(true, workspace.ConfirmReminderDisplayed(due, nowUtc.AddMinutes(2)).Succeeded, "确认一次性提醒已显示");

            var reloaded = DesktopWorkspace.Load(settingsPath, store);
            var settings = reloaded.Snapshot.Settings;
            var delivered = ReminderRuleCompatibility.ToLegacy(settings, settings.Notes.Single()) as OnceReminder;
            Equal<OnceDeliveryState?>(OnceDeliveryState.Delivered, delivered?.Delivery, "重新加载后的一次性提醒送达状态");
            var state = settings.ReminderStates[ruleId];
            Equal<DateTimeOffset?>(onceDueUtc, state.HandledThroughUtc, "一次性提醒处理到的时刻");
            Equal(
                $"{ruleId}|2034-05-06T01:03:03.0000000+00:00",
                state.LastDeliveredOccurrenceKey,
                "一次性提醒送达的 occurrence key");
            Equal(0, reloaded.GetDueReminders(nowUtc).Count, "送达后仍到期的提醒数");
        });
    }

    private static void VerifyDesktopWorkspaceMultiRuleNoteKeepsRulesAndStates()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2034, 5, 6, 1, 2, 3, TimeSpan.Zero);
            var store = new SettingsStore(clock: new FixedClock(nowUtc));
            var once = new AbsoluteOnceReminderRule("multi-once", nowUtc.AddHours(1));
            var repeat = new FixedIntervalReminderRule("multi-repeat", nowUtc.AddHours(2), new ReminderInterval(30));
            var rules = new ReminderRule[] { once, repeat };
            var onceState = new ReminderRuleState(
                once.Id,
                once.ScheduledUtc,
                ReminderOccurrenceKey.Create(once, once.ScheduledUtc).ToString());
            var repeatState = new ReminderRuleState(repeat.Id, repeat.FirstDueUtc, null);
            store.Save(
                settingsPath,
                CountdownSettings.Empty with
                {
                    Notes = [new NoteRecord("multi-note", "多规则便签", "2034-05-06", false, ["multi-original-tag"], rules)],
                    Tags =
                    [
                        new TagRecord("multi-original-tag", "多规则原标签", null),
                        new TagRecord("multi-edited-tag", "多规则新标签", null)
                    ],
                    ReminderStates = new Dictionary<string, ReminderRuleState>(StringComparer.OrdinalIgnoreCase)
                    {
                        [once.Id] = onceState,
                        [repeat.Id] = repeatState
                    }
                });
            var workspace = DesktopWorkspace.Load(settingsPath, store);
            NoteRecord Note() => workspace.Snapshot.Settings.Notes.Single();
            ReminderRuleState? State(string ruleId) =>
                workspace.Snapshot.Settings.ReminderStates.GetValueOrDefault(ruleId);

            Applied(
                workspace,
                new SaveNoteChange("multi-note", "多规则便签（仅正文编辑）", new DateTime(2034, 5, 7), false, ["multi-edited-tag"], rules),
                "只改正文、日期与标签");
            Equal("多规则便签（仅正文编辑）", Note().Text, "编辑后的正文");
            Equal("2034-05-07", Note().Date, "编辑后的日期");
            SequenceEqual(new[] { "multi-edited-tag" }, Note().TagIds, "编辑后的标签");
            SequenceEqual(rules, Note().ReminderRules, "编辑后的提醒规则");
            Equal(onceState, State(once.Id), "编辑后的一次规则状态");
            Equal(repeatState, State(repeat.Id), "编辑后的重复规则状态");

            Applied(workspace, new SetNoteCompletionChange("multi-note", true), "完成多规则便签");
            Applied(workspace, new SetNoteCompletionChange("multi-note", false), "重新打开多规则便签");
            Equal(false, Note().IsCompleted, "重新打开后的完成状态");
            SequenceEqual(rules, Note().ReminderRules, "完成再打开后的提醒规则");
            Equal(onceState, State(once.Id), "完成再打开后的一次规则状态");
            Equal(repeatState, State(repeat.Id), "完成再打开后的重复规则状态");

            // 单提醒兼容编辑会压掉界面看不到的其余规则，必须整条拒绝。
            var beforeLegacyEdit = SettingsContract.SerializeCanonical(workspace.Snapshot.Settings);
            var legacyEdit = workspace.Apply(new SaveNoteChange(
                "multi-note",
                "不得压掉隐藏规则",
                new DateTime(2034, 5, 7),
                false,
                [],
                ReminderSchedule.CreateRepeating(nowUtc.AddHours(3), 45)));
            Equal(false, legacyEdit.Succeeded, "单提醒兼容编辑覆盖多条规则的结果");
            Equal(beforeLegacyEdit, SettingsContract.SerializeCanonical(workspace.Snapshot.Settings), "拒绝兼容编辑后的内存设置");

            Applied(
                workspace,
                new SaveNoteChange(
                    "multi-note",
                    "多规则便签（删除一次规则）",
                    new DateTime(2034, 5, 7),
                    false,
                    ["multi-edited-tag"],
                    new ReminderRule[] { repeat }),
                "删除一次规则");
            SequenceEqual(new ReminderRule[] { repeat }, Note().ReminderRules, "删除一次规则后的提醒规则");
            Equal(null, State(once.Id), "删除一次规则后的该规则状态");
            Equal(repeatState, State(repeat.Id), "删除一次规则后的重复规则状态");

            var failedRules = new ReminderRule[]
            {
                repeat,
                new AbsoluteOnceReminderRule("multi-failed-rule", nowUtc.AddHours(4))
            };
            var memoryBeforeFailure = SettingsContract.SerializeCanonical(workspace.Snapshot.Settings);
            var diskBeforeFailure = File.ReadAllBytes(settingsPath);
            Directory.CreateDirectory(settingsPath + ".tmp");
            var failedSave = workspace.Apply(new SaveNoteChange(
                "multi-note",
                "不应提交的规则集合",
                new DateTime(2034, 5, 8),
                false,
                [],
                failedRules));
            Directory.Delete(settingsPath + ".tmp");
            Equal(false, failedSave.Succeeded, "落盘失败的规则保存结果");
            Equal(memoryBeforeFailure, SettingsContract.SerializeCanonical(workspace.Snapshot.Settings), "规则保存落盘失败后的内存设置");
            Equal(true, diskBeforeFailure.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "规则保存落盘失败后的设置文件字节");
            SequenceEqual(
                new[] { "multi-repeat", "multi-failed-rule" },
                failedRules.Select(rule => rule.Id).ToArray(),
                "调用方的候选规则数组");
        });
    }

    private static void VerifyDesktopWorkspaceNoteDueRulesStayIndependent()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2034, 5, 6, 1, 2, 3, TimeSpan.Zero);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: new FixedClock(nowUtc)));
            var ruleA = new AbsoluteOnceReminderRule("multi-due-a", nowUtc.AddMinutes(5));
            var ruleB = new AbsoluteOnceReminderRule("multi-due-b", nowUtc.AddMinutes(6));
            var dueUtc = nowUtc.AddMinutes(7);
            Applied(
                workspace,
                new SaveNoteChange(
                    null,
                    "同一便签的两条到期规则",
                    new DateTime(2034, 5, 6),
                    false,
                    [],
                    new ReminderRule[] { ruleA, ruleB }),
                "保存两条到期规则");
            var note = workspace.Snapshot.Settings.Notes.Single();
            SequenceEqual(
                new[] { "multi-due-a", "multi-due-b" },
                workspace.GetDueReminderOccurrences(dueUtc).Select(occurrence => occurrence.Rule.Id).ToArray(),
                "确认前的到期规则");

            Equal(true, workspace.ConfirmReminderDisplayed(note, ruleA.Id, ruleA.ScheduledUtc).Succeeded, "确认第一条规则已显示");
            var afterConfirmation = workspace.GetDueReminderOccurrences(dueUtc);
            SequenceEqual(
                new[] { "multi-due-a", "multi-due-b" },
                afterConfirmation.Select(occurrence => occurrence.Rule.Id).ToArray(),
                "确认第一条后的到期规则");
            Equal(ruleA.ScheduledUtc, afterConfirmation[0].ScheduledUtc, "第一条规则的 occurrence 时刻");
        });
    }

    private static void VerifyDesktopWorkspaceCountdownRelativeReminders()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2037, 6, 1, 2, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(nowUtc);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            var relative = new CountdownRelativeReminderRule("countdown-relative-rule", 60);
            var initialTargetUtc = nowUtc.AddHours(2);
            Applied(
                workspace,
                new SaveCountdownChange(null, "相对提醒事务探针", initialTargetUtc, [], [relative]),
                "保存带相对提醒的倒计时");
            var countdown = workspace.Snapshot.Settings.Countdowns.Single();
            clock.UtcNow = nowUtc.AddHours(1);
            var initialDue = workspace.GetDueReminderOccurrences(clock.UtcNow).Single();
            Equal(ReminderSourceKind.Countdown, initialDue.SourceKind, "相对 occurrence 来源类型");
            Equal(countdown.Id, initialDue.SourceId, "相对 occurrence 来源 ID");
            Equal(nowUtc.AddHours(1), initialDue.ScheduledUtc, "目标减提前量的 occurrence 时刻");

            var laterTargetUtc = initialTargetUtc.AddHours(1);
            Applied(
                workspace,
                new SaveCountdownChange(countdown.Id, countdown.Name, laterTargetUtc, countdown.TagIds, countdown.ReminderRules),
                "目标后移");
            Equal(0, workspace.GetDueReminderOccurrences(clock.UtcNow).Count, "目标后移后仍到期的旧 occurrence 数");
            clock.UtcNow = laterTargetUtc.AddMinutes(-60);
            var laterDue = workspace.GetDueReminderOccurrences(clock.UtcNow).Single();
            Equal(relative.Id, laterDue.Rule.Id, "目标后移后的规则 ID");
            Equal(laterTargetUtc.AddMinutes(-60), laterDue.ScheduledUtc, "目标后移后的 occurrence 时刻");

            var earlierTargetUtc = clock.UtcNow.AddMinutes(90);
            Applied(
                workspace,
                new SaveCountdownChange(countdown.Id, countdown.Name, earlierTargetUtc, countdown.TagIds, countdown.ReminderRules),
                "目标前移");
            var earlierScheduledUtc = clock.UtcNow.AddMinutes(30);
            clock.UtcNow = earlierScheduledUtc;
            Equal(
                earlierScheduledUtc,
                workspace.GetDueReminderOccurrences(clock.UtcNow).Single().ScheduledUtc,
                "目标前移后重算的 occurrence 时刻");

            var memoryBeforeRejection = SettingsContract.SerializeCanonical(workspace.Snapshot.Settings);
            var diskBeforeRejection = File.ReadAllBytes(settingsPath);
            var rejected = workspace.Apply(new SaveCountdownChange(
                countdown.Id,
                countdown.Name,
                clock.UtcNow.AddMinutes(60),
                countdown.TagIds,
                countdown.ReminderRules));
            Equal(false, rejected.Succeeded, "派生时刻已过去的目标保存结果");
            Equal(ReminderRuleEditingErrorTarget.RelativeOffset, rejected.ReminderRuleErrorTarget, "派生时刻已过去的错误位置");
            Equal(memoryBeforeRejection, SettingsContract.SerializeCanonical(workspace.Snapshot.Settings), "拒绝后的内存设置");
            Equal(true, diskBeforeRejection.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "拒绝后的设置文件字节");

            var current = workspace.Snapshot.Settings.Countdowns.Single();
            Equal(
                true,
                workspace.ConfirmReminderDisplayed(ReminderSourceKind.Countdown, current.Id, relative.Id, earlierScheduledUtc).Succeeded,
                "确认倒计时相对 occurrence 已显示");
            Applied(
                workspace,
                new SaveCountdownChange(current.Id, current.Name, current.TargetUtc, current.TagIds, []),
                "删除倒计时的提醒规则");
            Equal(false, workspace.Snapshot.Settings.ReminderStates.ContainsKey(relative.Id), "删除规则后残留该规则状态");

            var replacement = new CountdownRelativeReminderRule("countdown-relative-delete", 0);
            var replacementTargetUtc = clock.UtcNow.AddMinutes(10);
            Applied(
                workspace,
                new SaveCountdownChange(current.Id, current.Name, replacementTargetUtc, current.TagIds, [replacement]),
                "换上到点提醒规则");
            clock.UtcNow = replacementTargetUtc;
            Equal(
                true,
                workspace.ConfirmReminderDisplayed(ReminderSourceKind.Countdown, current.Id, replacement.Id, replacementTargetUtc).Succeeded,
                "确认到点提醒已显示");
            Applied(workspace, new DeleteCountdownChange(current.Id), "删除倒计时");
            Equal(0, workspace.Snapshot.Settings.Countdowns.Count, "删除后的倒计时数");
            Equal(false, workspace.Snapshot.Settings.ReminderStates.ContainsKey(replacement.Id), "删除倒计时后残留其规则状态");
        });
    }

    private static void VerifyDesktopWorkspaceUndoSnapshotIsTakenAtCommit()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2038, 7, 8, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(nowUtc);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            var rule = new AbsoluteOnceReminderRule("undo-snapshot-rule", nowUtc.AddMinutes(30));
            Applied(
                workspace,
                new SaveNoteChange(null, "撤销快照便签", null, false, [], new ReminderRule[] { rule }),
                "保存带提醒的便签");
            var note = workspace.Snapshot.Settings.Notes.Single();
            var stateBeforeDelivery = workspace.Snapshot.Settings.ReminderStates.GetValueOrDefault(rule.Id);
            var changes = new List<WorkspaceUndoChangedEventArgs>();
            workspace.UndoChanged += (_, args) => changes.Add(args);

            // 确认框打开期间提醒照常送达：撤销载荷要带上这次送达，而不是弹框前的状态。
            clock.UtcNow = rule.ScheduledUtc;
            Equal(
                true,
                workspace.ConfirmReminderDisplayed(ReminderSourceKind.Note, note.Id, rule.Id, rule.ScheduledUtc).Succeeded,
                "确认框期间送达提醒");
            var deliveredState = workspace.Snapshot.Settings.ReminderStates[rule.Id];
            Equal(false, Equals(stateBeforeDelivery, deliveredState), "送达前后的提醒状态不同");
            Equal(
                true,
                workspace.ApplyWithUndo(new DeleteNoteChange(note.Id), WorkspaceUndoSurface.Floating).Succeeded,
                "带撤销的删除");
            var offer = workspace.UndoOffer;
            Equal<WorkspaceUndoSurface?>(WorkspaceUndoSurface.Floating, offer?.Surface, "撤销载荷所在表面");
            Equal("撤销删除便签「撤销快照便签」", offer?.Payload.AccessibleName, "撤销入口名称");
            Equal(deliveredState, (offer?.Payload as DeletedRecordUndo)?.ReminderStates[rule.Id], "撤销载荷里的提醒状态");
            Equal(1, changes.Count, "提供撤销的槽变更次数");

            Equal(true, workspace.Undo(WorkspaceUndoSurface.Floating).Succeeded, "撤销删除");
            Equal("撤销快照便签", workspace.Snapshot.Settings.Notes.Single().Text, "撤销恢复的便签");
            Equal(deliveredState, workspace.Snapshot.Settings.ReminderStates[rule.Id], "撤销恢复的提醒状态");
            Equal<WorkspaceUndoOffer?>(null, workspace.UndoOffer, "撤销成功后的槽");
            Equal(2, changes.Count, "撤销成功后的槽变更次数");
            Equal<WorkspaceUndoEnd?>(WorkspaceUndoEnd.Restored, changes[1].EndReason, "撤销成功的槽结束原因");
        });
    }

    private static void VerifyDesktopWorkspaceUndoSlotKeepsOnlyLatestOffer()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2038, 7, 8, 1, 0, 0, TimeSpan.Zero);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: new SettableClock(nowUtc)));
            Applied(workspace, new SaveCountdownChange(null, "槽替换倒计时", nowUtc.AddDays(2), []), "保存倒计时");
            Applied(
                workspace,
                new SaveNoteChange(null, "槽替换便签", null, false, [], Array.Empty<ReminderRule>()),
                "保存便签");
            var countdown = workspace.Snapshot.Settings.Countdowns.Single();
            var note = workspace.Snapshot.Settings.Notes.Single();
            var changes = new List<WorkspaceUndoChangedEventArgs>();
            workspace.UndoChanged += (_, args) => changes.Add(args);

            Equal(
                true,
                workspace.ApplyWithUndo(new DeleteCountdownChange(countdown.Id), WorkspaceUndoSurface.Main).Succeeded,
                "主窗口带撤销的删除");
            var deleteOffer = workspace.UndoOffer;
            Equal(
                true,
                workspace.ApplyWithUndo(new SetNoteCompletionChange(note.Id, true), WorkspaceUndoSurface.Floating).Succeeded,
                "悬浮窗带撤销的完成");
            Equal(2, changes.Count, "两次提供撤销的槽变更次数");
            Equal<WorkspaceUndoSurface?>(WorkspaceUndoSurface.Floating, changes[1].Current?.Surface, "替换后的槽表面");
            Equal("撤销完成便签「槽替换便签」", changes[1].Current?.Payload.AccessibleName, "替换后的撤销入口名称");
            Equal(deleteOffer, changes[1].Ended, "被替换的载荷");
            Equal<WorkspaceUndoEnd?>(WorkspaceUndoEnd.Superseded, changes[1].EndReason, "被替换载荷的结束原因");

            var wrongSurface = workspace.Undo(WorkspaceUndoSurface.Main);
            Equal(false, wrongSurface.Succeeded, "从未发起的表面撤销");
            Equal("没有可撤销的操作。", wrongSurface.Error, "从未发起的表面撤销的错误");
            Equal(0, workspace.Snapshot.Settings.Countdowns.Count, "被替换的删除不能再恢复");

            Throws<ArgumentException>(
                () => workspace.ApplyWithUndo(new SetNoteCompletionChange(note.Id, false), WorkspaceUndoSurface.Main),
                "重新打开便签申请撤销");
            Equal(true, workspace.Snapshot.Settings.Notes.Single().IsCompleted, "被拒绝的重新打开没有提交");
            Equal(2, changes.Count, "失败的撤销与被拒绝的变更不改槽");

            Equal(true, workspace.Undo(WorkspaceUndoSurface.Floating).Succeeded, "撤销最近一次完成");
            Equal(false, workspace.Snapshot.Settings.Notes.Single().IsCompleted, "撤销完成后的便签");
            Equal(0, workspace.Snapshot.Settings.Countdowns.Count, "撤销完成不恢复更早的删除");
            Equal<WorkspaceUndoOffer?>(null, workspace.UndoOffer, "撤销后的槽");
            Equal(false, workspace.Undo(WorkspaceUndoSurface.Floating).Succeeded, "空槽再次撤销");
        });
    }

    private static void VerifyDesktopWorkspaceUndoExpiresAtTenSeconds()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2038, 7, 8, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(nowUtc);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            foreach (var text in new[] { "到期甲", "到期乙" })
            {
                Applied(
                    workspace,
                    new SaveNoteChange(null, text, null, false, [], Array.Empty<ReminderRule>()),
                    $"保存{text}");
            }

            string Id(string text) => workspace.Snapshot.Settings.Notes.Single(note => note.Text == text).Id;
            var changes = new List<WorkspaceUndoChangedEventArgs>();
            workspace.UndoChanged += (_, args) => changes.Add(args);
            Equal(TimeSpan.FromSeconds(10), DesktopWorkspace.UndoWindow, "撤销窗口");

            Equal(
                true,
                workspace.ApplyWithUndo(new DeleteNoteChange(Id("到期甲")), WorkspaceUndoSurface.Main).Succeeded,
                "第一次带撤销的删除");
            clock.UtcNow = nowUtc.AddSeconds(6);
            Equal(
                true,
                workspace.ApplyWithUndo(new DeleteNoteChange(Id("到期乙")), WorkspaceUndoSurface.Main).Succeeded,
                "6 秒后第二次带撤销的删除");

            // 新载荷重新计满 10 秒：第一次删除后第 15.9999999 秒仍在，第 16 秒（新载荷满 10 秒）收起。
            clock.UtcNow = nowUtc.AddSeconds(16).AddTicks(-1);
            workspace.ExpireUndoIfDue();
            Equal("撤销删除便签「到期乙」", workspace.UndoOffer?.Payload.AccessibleName, "新载荷满 10 秒前的槽");
            clock.UtcNow = nowUtc.AddSeconds(16);
            workspace.ExpireUndoIfDue();
            Equal<WorkspaceUndoOffer?>(null, workspace.UndoOffer, "新载荷满 10 秒的槽");
            Equal(3, changes.Count, "提供、替换与到期的槽变更次数");
            Equal<WorkspaceUndoEnd?>(WorkspaceUndoEnd.Expired, changes[2].EndReason, "到期的结束原因");
            Equal(0, workspace.Snapshot.Settings.Notes.Count, "到期不恢复便签");
            Equal(false, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "到期后撤销");
            workspace.ExpireUndoIfDue();
            Equal(3, changes.Count, "空槽到期检查不发变更");
        });
    }

    private static void VerifyDesktopWorkspaceUndoHoldPausesOnlyOfferingSurface()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2038, 7, 8, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(nowUtc);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            foreach (var text in new[] { "暂停甲", "暂停乙", "暂停丙" })
            {
                Applied(
                    workspace,
                    new SaveNoteChange(null, text, null, false, [], Array.Empty<ReminderRule>()),
                    $"保存{text}");
            }

            string Id(string text) => workspace.Snapshot.Settings.Notes.Single(note => note.Text == text).Id;
            void At(int seconds)
            {
                clock.UtcNow = nowUtc.AddSeconds(seconds);
                workspace.ExpireUndoIfDue();
            }

            // 另一表面上的悬停不暂停这份载荷。
            workspace.SetUndoHovered(WorkspaceUndoSurface.Main, true);
            Equal(
                true,
                workspace.ApplyWithUndo(new DeleteNoteChange(Id("暂停甲")), WorkspaceUndoSurface.Floating).Succeeded,
                "悬浮窗带撤销的删除");
            At(4);
            workspace.SetUndoHovered(WorkspaceUndoSurface.Floating, true);
            At(30);
            Equal("撤销删除便签「暂停甲」", workspace.UndoOffer?.Payload.AccessibleName, "悬停暂停后的槽");
            workspace.SetUndoFocused(WorkspaceUndoSurface.Floating, true);
            workspace.SetUndoHovered(WorkspaceUndoSurface.Floating, false);
            At(40);
            Equal("撤销删除便签「暂停甲」", workspace.UndoOffer?.Payload.AccessibleName, "焦点仍在时的槽");

            // 焦点离开后按剩余 6 秒继续，而不是重新计满 10 秒。
            workspace.SetUndoFocused(WorkspaceUndoSurface.Floating, false);
            clock.UtcNow = nowUtc.AddSeconds(46).AddTicks(-1);
            workspace.ExpireUndoIfDue();
            Equal("撤销删除便签「暂停甲」", workspace.UndoOffer?.Payload.AccessibleName, "剩余时间走完前的槽");
            At(46);
            Equal<WorkspaceUndoOffer?>(null, workspace.UndoOffer, "剩余时间走完的槽");

            // 新载荷落在已被悬停的表面上：从暂停开始，移开后才计满 10 秒。
            At(50);
            Equal(
                true,
                workspace.ApplyWithUndo(new DeleteNoteChange(Id("暂停乙")), WorkspaceUndoSurface.Main).Succeeded,
                "主窗口带撤销的删除");
            At(120);
            Equal("撤销删除便签「暂停乙」", workspace.UndoOffer?.Payload.AccessibleName, "悬停中提供的槽");
            workspace.SetUndoHovered(WorkspaceUndoSurface.Main, false);
            clock.UtcNow = nowUtc.AddSeconds(130).AddTicks(-1);
            workspace.ExpireUndoIfDue();
            Equal("撤销删除便签「暂停乙」", workspace.UndoOffer?.Payload.AccessibleName, "移开后满 10 秒前的槽");
            At(130);
            Equal<WorkspaceUndoOffer?>(null, workspace.UndoOffer, "移开后满 10 秒的槽");

            // 已到点但节拍还没来时悬停，不能把过期载荷留住。
            At(140);
            Equal(
                true,
                workspace.ApplyWithUndo(new DeleteNoteChange(Id("暂停丙")), WorkspaceUndoSurface.Floating).Succeeded,
                "到点前带撤销的删除");
            clock.UtcNow = nowUtc.AddSeconds(150);
            WorkspaceUndoEnd? endReason = null;
            workspace.UndoChanged += (_, args) => endReason = args.EndReason;
            workspace.SetUndoHovered(WorkspaceUndoSurface.Floating, true);
            Equal<WorkspaceUndoOffer?>(null, workspace.UndoOffer, "到点后悬停的槽");
            Equal<WorkspaceUndoEnd?>(WorkspaceUndoEnd.Expired, endReason, "到点后悬停的结束原因");
        });
    }

    private static void VerifyDesktopWorkspaceUndoFailuresKeepOfferAndTiming()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2038, 7, 8, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(nowUtc);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            foreach (var text in new[] { "失败甲", "失败乙" })
            {
                Applied(
                    workspace,
                    new SaveNoteChange(null, text, null, false, [], Array.Empty<ReminderRule>()),
                    $"保存{text}");
            }

            string Id(string text) => workspace.Snapshot.Settings.Notes.Single(note => note.Text == text).Id;
            var firstId = Id("失败甲");
            var secondId = Id("失败乙");
            Equal(
                true,
                workspace.ApplyWithUndo(new DeleteNoteChange(firstId), WorkspaceUndoSurface.Floating).Succeeded,
                "带撤销的删除");
            var offer = workspace.UndoOffer;
            var changes = new List<WorkspaceUndoChangedEventArgs>();
            workspace.UndoChanged += (_, args) => changes.Add(args);

            clock.UtcNow = nowUtc.AddSeconds(5);
            Directory.CreateDirectory(settingsPath + ".tmp");
            Equal(
                false,
                workspace.ApplyWithUndo(new DeleteNoteChange(secondId), WorkspaceUndoSurface.Main).Succeeded,
                "落盘失败的带撤销删除");
            Equal(offer, workspace.UndoOffer, "提交失败后的槽");
            Equal(false, workspace.Undo(WorkspaceUndoSurface.Floating).Succeeded, "落盘失败的撤销");
            Equal(offer, workspace.UndoOffer, "撤销失败后的槽");
            Equal(0, changes.Count, "失败时的槽变更次数");
            Directory.Delete(settingsPath + ".tmp");

            clock.UtcNow = nowUtc.AddSeconds(9);
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Floating).Succeeded, "失败后重试撤销");
            SequenceEqual(
                new[] { "失败甲", "失败乙" },
                workspace.Snapshot.Settings.Notes.Select(note => note.Text).ToArray(),
                "重试撤销后的便签");

            // 失败的提交不重置计时：第 20 秒提供，第 25 秒失败，仍在第 30 秒到期。
            clock.UtcNow = nowUtc.AddSeconds(20);
            Equal(
                true,
                workspace.ApplyWithUndo(new DeleteNoteChange(firstId), WorkspaceUndoSurface.Floating).Succeeded,
                "再次带撤销的删除");
            clock.UtcNow = nowUtc.AddSeconds(25);
            Directory.CreateDirectory(settingsPath + ".tmp");
            Equal(
                false,
                workspace.ApplyWithUndo(new DeleteNoteChange(secondId), WorkspaceUndoSurface.Main).Succeeded,
                "再次落盘失败的带撤销删除");
            Directory.Delete(settingsPath + ".tmp");
            clock.UtcNow = nowUtc.AddSeconds(30);
            workspace.ExpireUndoIfDue();
            Equal<WorkspaceUndoOffer?>(null, workspace.UndoOffer, "失败没有重置的计时");
        });
    }

    private static void VerifyDesktopWorkspaceBatchUndoRestoresOrderAndStates()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var nowUtc = new DateTimeOffset(2038, 7, 8, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(nowUtc);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            var rule = new AbsoluteOnceReminderRule("batch-undo-rule", nowUtc.AddMinutes(5));
            Applied(
                workspace,
                new SaveNoteChange(null, "批量一", null, false, [], Array.Empty<ReminderRule>()),
                "保存批量一");
            Applied(
                workspace,
                new SaveNoteChange(null, "批量二", null, false, [], new ReminderRule[] { rule }),
                "保存批量二");
            Applied(
                workspace,
                new SaveNoteChange(null, "批量三", null, false, [], Array.Empty<ReminderRule>()),
                "保存批量三");
            string Id(string text) => workspace.Snapshot.Settings.Notes.Single(note => note.Text == text).Id;
            string[] Texts() => workspace.Snapshot.Settings.Notes.Select(note => note.Text).ToArray();
            clock.UtcNow = rule.ScheduledUtc;
            Equal(
                true,
                workspace.ConfirmReminderDisplayed(ReminderSourceKind.Note, Id("批量二"), rule.Id, rule.ScheduledUtc).Succeeded,
                "送达批量二的提醒");
            var deliveredState = workspace.Snapshot.Settings.ReminderStates[rule.Id];

            Equal(
                true,
                workspace.ApplyWithUndo(
                    new DeleteNotesChange(new[] { Id("批量二").ToUpperInvariant(), Id("批量一") }),
                    WorkspaceUndoSurface.Main).Succeeded,
                "带撤销的批量删除");
            Equal("已删除 2 条便签。", workspace.UndoOffer?.Payload.OfferedMessage, "批量删除的撤销提示");
            Equal(false, workspace.Snapshot.Settings.ReminderStates.ContainsKey(rule.Id), "批量删除清理提醒状态");
            Applied(
                workspace,
                new SaveNoteChange(null, "批量四", null, false, [], Array.Empty<ReminderRule>()),
                "删除后新增便签");

            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销批量删除");
            SequenceEqual(new[] { "批量一", "批量二", "批量三", "批量四" }, Texts(), "撤销批量删除后的原位置");
            Equal(deliveredState, workspace.Snapshot.Settings.ReminderStates[rule.Id], "撤销批量删除恢复的提醒状态");

            Equal(
                true,
                workspace.ApplyWithUndo(
                    new SetNotesCompletionChange(new[] { Id("批量三"), Id("批量一") }, true),
                    WorkspaceUndoSurface.Floating).Succeeded,
                "带撤销的批量完成");
            Equal("已完成 2 条便签 ·", workspace.UndoOffer?.Payload.OfferedMessage, "批量完成的撤销提示");
            SequenceEqual(
                new[] { true, false, true, false },
                workspace.Snapshot.Settings.Notes.Select(note => note.IsCompleted).ToArray(),
                "批量完成后的完成状态");
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Floating).Succeeded, "撤销批量完成");
            SequenceEqual(
                new[] { false, false, false, false },
                workspace.Snapshot.Settings.Notes.Select(note => note.IsCompleted).ToArray(),
                "撤销批量完成后的完成状态");
        });
    }

    private static void VerifyDesktopWorkspaceSnapshotTimeIndependentCaching()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            File.WriteAllText(settingsPath, SettingsFixtures.VersionNine, new UTF8Encoding(false));
            var baseUtc = new DateTimeOffset(2034, 5, 6, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableCountingClock(baseUtc);
            var store = new SettingsStore(clock: clock);
            var workspace = DesktopWorkspace.Load(settingsPath, store, migrationUtc: baseUtc);

            var migratedBeforePersist = workspace.Snapshot;
            Equal(true, migratedBeforePersist.SettingsWereMigrated, "迁移启动后的迁移标志");
            workspace.PersistMigrationIfNeeded();
            var afterPersist = workspace.Snapshot;
            Equal(false, afterPersist.SettingsWereMigrated, "持久化迁移后的迁移标志");
            Equal(false, ReferenceEquals(migratedBeforePersist.Settings, afterPersist.Settings), "持久化迁移推进状态版本");

            var tagWork = Applied(workspace, new CreateTagChange("工作", "#FF8A70"), "创建工作标签").CreatedTag!;
            var tagLife = Applied(workspace, new CreateTagChange("生活", "#FFD36B"), "创建生活标签").CreatedTag!;
            var weeklyRule = new CalendarReminderRule(
                "cache-weekly-rule",
                CalendarFrequency.Weekly,
                1,
                new DateOnly(2034, 5, 6),
                new TimeOnly(10, 30),
                new WeeklyCalendarSelector([DayOfWeek.Monday, DayOfWeek.Wednesday]));
            var onceRule = new AbsoluteOnceReminderRule("cache-once-rule", baseUtc.AddMinutes(5));
            Applied(
                workspace,
                new SaveNoteChange(
                    null,
                    "周提醒便签",
                    new DateTime(2034, 5, 6),
                    false,
                    [tagWork.Id],
                    [weeklyRule, onceRule]),
                "保存带周日历规则和一次性规则的便签");
            Applied(
                workspace,
                new SaveCountdownChange(null, "未来倒计时", baseUtc.AddHours(2), [tagWork.Id]),
                "保存未来倒计时");

            var readsBeforeFirst = clock.ReadCount;
            var first = workspace.Snapshot;
            Equal(1, clock.ReadCount - readsBeforeFirst, "首次缓存读取时钟次数");

            clock.UtcNow = baseUtc.AddSeconds(1);
            var readsBeforeSecond = clock.ReadCount;
            var second = workspace.Snapshot;
            Equal(1, clock.ReadCount - readsBeforeSecond, "命中缓存时仍只读取一次业务时钟");
            Equal(baseUtc.AddSeconds(1), second.UtcNow, "命中缓存时返回最新 UTC 时刻");
            Equal(ChinaStandardTime.ToBeijingTime(baseUtc.AddSeconds(1)), second.BeijingNow, "命中缓存时返回最新北京时间");
            Equal(true, ReferenceEquals(first.Settings, second.Settings), "未变更时复用冻结 Settings");
            Equal(true, ReferenceEquals(first.AllNotes, second.AllNotes), "未变更时复用 AllNotes");
            Equal(true, ReferenceEquals(first.VisibleNotes, second.VisibleNotes), "未变更时复用 VisibleNotes");
            Equal(true, ReferenceEquals(first.VisibleActiveNotes, second.VisibleActiveNotes), "未变更时复用 VisibleActiveNotes");
            Equal(true, ReferenceEquals(first.Filter, second.Filter), "未变更时复用 Filter");

            // 缓存对象在跨调用复用期间必须深度只读，不能被调用方通过接口强转污染。
            RejectsWrite(
                () => ((IDictionary<string, ReminderRuleState>)second.Settings.ReminderStates).Clear(),
                "缓存快照 ReminderStates 字典");
            RejectsWrite(
                () => ((IList<string>)second.Settings.CustomCountdownOrderIds).Clear(),
                "缓存快照 CustomCountdownOrderIds 列表");
            var frozenWeekly = second.Settings.Notes
                .SelectMany(static note => note.ReminderRules)
                .OfType<CalendarReminderRule>()
                .Single(rule => rule.Id == weeklyRule.Id);
            RejectsWrite(
                () => ((IList<DayOfWeek>)((WeeklyCalendarSelector)frozenWeekly.Selector).Weekdays)[0] = DayOfWeek.Sunday,
                "缓存快照 WeeklyCalendarSelector.Weekdays");
            RejectsWrite(
                () => ((IList<NoteRecord>)second.AllNotes).Clear(),
                "缓存快照 AllNotes");
            RejectsWrite(
                () => ((IList<NoteRecord>)second.VisibleNotes).Clear(),
                "缓存快照 VisibleNotes");
            RejectsWrite(
                () => ((IList<NoteRecord>)second.VisibleActiveNotes).Clear(),
                "缓存快照 VisibleActiveNotes");

            // 只改筛选不改状态：Settings 和 AllNotes 复用，VisibleNotes/VisibleActiveNotes 立即更新。
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with
            {
                SelectedTagIds = [tagWork.Id, tagLife.Id]
            });
            var afterFilter = workspace.Snapshot;
            Equal(true, ReferenceEquals(second.Settings, afterFilter.Settings), "仅变更筛选时复用 Settings");
            Equal(true, ReferenceEquals(second.AllNotes, afterFilter.AllNotes), "仅变更筛选时复用 AllNotes");
            Equal(false, ReferenceEquals(second.VisibleNotes, afterFilter.VisibleNotes), "变更筛选后重建 VisibleNotes");
            SequenceEqual(new[] { tagWork.Id, tagLife.Id }, afterFilter.Filter.SelectedTagIds, "筛选标签已更新");

            // StateChanged 回调内读取快照不应让 DeleteTagChange 后续清理 _filter 的结果陈旧。
            DesktopWorkspaceSnapshot? snapshotInsideStateChanged = null;
            workspace.StateChanged += (_, _) => snapshotInsideStateChanged = workspace.Snapshot;
            Applied(workspace, new DeleteTagChange(tagWork.Id), "删除筛选中的工作标签");
            Equal(true, snapshotInsideStateChanged is not null, "StateChanged 内读取到快照");
            Equal(
                false,
                snapshotInsideStateChanged!.Settings.Tags.Any(tag => tag.Id == tagWork.Id),
                "StateChanged 内看到已提交的新标签集");
            var afterDeleteTag = workspace.Snapshot;
            SequenceEqual(new[] { tagLife.Id }, afterDeleteTag.Filter.SelectedTagIds, "删除标签后筛选中已剔除被删标签");
            Equal(0, afterDeleteTag.VisibleNotes.Count, "剔除工作标签后只剩生活标签筛选的可见便签");

            // 失败提交不推进版本、不污染缓存。
            var beforeFailedCommit = workspace.Snapshot;
            var failed = workspace.Apply(new SaveNoteChange(null, "   ", null, false, [], Array.Empty<ReminderRule>()));
            Equal(false, failed.Succeeded, "空正文便签提交失败");
            var afterFailedCommit = workspace.Snapshot;
            Equal(true, ReferenceEquals(beforeFailedCommit.Settings, afterFailedCommit.Settings), "失败提交保持 Settings 缓存不变");
            Equal(true, ReferenceEquals(beforeFailedCommit.VisibleNotes, afterFailedCommit.VisibleNotes), "失败提交保持 VisibleNotes 缓存不变");

            // 提醒送达、稍后、知道了与撤销都使状态缓存立即失效。
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
            var noteId = workspace.Snapshot.Settings.Notes.Single(note => note.Text == "周提醒便签").Id;
            clock.UtcNow = onceRule.ScheduledUtc;
            var beforeDelivery = workspace.Snapshot;
            Equal(
                true,
                workspace.ConfirmReminderDisplayed(ReminderSourceKind.Note, noteId, onceRule.Id, onceRule.ScheduledUtc).Succeeded,
                "送达一次性提醒");
            var afterDelivery = workspace.Snapshot;
            Equal(false, ReferenceEquals(beforeDelivery.Settings, afterDelivery.Settings), "提醒送达使 Settings 缓存失效");
            Equal(true, afterDelivery.Settings.ReminderStates.ContainsKey(onceRule.Id), "送达后立即读取到提醒状态");

            Equal(
                true,
                workspace.SnoozeReminder(ReminderSourceKind.Note, noteId, onceRule.Id, onceRule.ScheduledUtc, ReminderSnoozeOption.TenMinutes, null).Succeeded,
                "稍后提醒");
            var afterSnooze = workspace.Snapshot;
            Equal(false, ReferenceEquals(afterDelivery.Settings, afterSnooze.Settings), "稍后提醒使 Settings 缓存失效");
            Equal(true, afterSnooze.Settings.ReminderStates[onceRule.Id].ActiveSnooze is not null, "稍后后立即读取到活动稍后");

            Equal(
                true,
                workspace.AcknowledgeReminder(ReminderSourceKind.Note, noteId, onceRule.Id, onceRule.ScheduledUtc).Succeeded,
                "知道了提醒");
            var afterAck = workspace.Snapshot;
            Equal(false, ReferenceEquals(afterSnooze.Settings, afterAck.Settings), "知道了使 Settings 缓存失效");
            Equal(true, afterAck.Settings.ReminderStates[onceRule.Id].LastDispositionOccurrenceKey is not null, "知道了后立即读取到处置键");

            Equal(true, workspace.ApplyWithUndo(new DeleteNoteChange(noteId), WorkspaceUndoSurface.Main).Succeeded, "带撤销删除便签");
            var afterDelete = workspace.Snapshot;
            Equal(false, afterDelete.Settings.Notes.Any(note => note.Id == noteId), "删除后立即不可见");
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销删除便签");
            var afterUndo = workspace.Snapshot;
            Equal(true, afterUndo.Settings.Notes.Any(note => note.Id == noteId), "撤销后立即恢复可见");
        });
    }

    private static void VerifyDesktopWorkspaceSnapshotEquivalenceAndExpiryInvalidation()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            File.WriteAllText(settingsPath, SettingsFixtures.VersionNine, new UTF8Encoding(false));
            var baseUtc = new DateTimeOffset(2034, 5, 6, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(baseUtc);
            var store = new SettingsStore(clock: clock);
            var workspace = DesktopWorkspace.Load(settingsPath, store, migrationUtc: baseUtc);

            void AssertMatchesOracle(string step)
            {
                var actual = workspace.Snapshot;
                var expected = BuildUncachedReferenceSnapshot(
                    settingsPath,
                    actual.Filter,
                    clock.UtcNow,
                    migrationUtc: baseUtc);
                AssertSnapshotsFieldEqual(expected, actual, step);
            }

            AssertMatchesOracle("初始迁移加载");
            Equal(true, workspace.Snapshot.SettingsWereMigrated, "迁移持久化前标志为真");
            workspace.PersistMigrationIfNeeded();
            AssertMatchesOracle("持久化迁移后");
            Equal(false, workspace.Snapshot.SettingsWereMigrated, "迁移持久化后标志为假");

            // 清理 v9 夹具里原有记录，构造边界清晰的倒计时、便签、标签与规则组合。
            foreach (var existingCountdown in workspace.Snapshot.Settings.Countdowns.ToArray())
            {
                Applied(workspace, new DeleteCountdownChange(existingCountdown.Id), "清理迁移倒计时");
            }

            foreach (var existingNote in workspace.Snapshot.Settings.Notes.ToArray())
            {
                Applied(workspace, new DeleteNoteChange(existingNote.Id), "清理迁移便签");
            }

            AssertMatchesOracle("清空迁移夹具后");

            var tagAlpha = Applied(workspace, new CreateTagChange("阿尔法", "#FF8A70"), "创建标签阿尔法").CreatedTag!;
            var tagBeta = Applied(workspace, new CreateTagChange("贝塔", "#FFD36B"), "创建标签贝塔").CreatedTag!;
            Applied(
                workspace,
                new SavePreferencesChange("Minute", 18000.50m, TimeSpan.FromHours(8.5), TimeSpan.FromHours(17.5)),
                "更新偏好设置");
            AssertMatchesOracle("创建标签并更新偏好后");

            var relativeRule = new CountdownRelativeReminderRule("eq-countdown-relative", 0);
            Applied(workspace, new SaveCountdownChange(null, "already-expired", baseUtc.AddMinutes(-5), [tagAlpha.Id]), "保存已到期倒计时");
            Applied(workspace, new SaveCountdownChange(null, "soon-active", baseUtc.AddSeconds(30), [tagAlpha.Id]), "保存即将到期倒计时");
            Applied(workspace, new SaveCountdownChange(null, "tie-first", baseUtc.AddSeconds(60), [tagAlpha.Id, tagBeta.Id]), "保存同刻倒计时一");
            Applied(
                workspace,
                new SaveCountdownChange(null, "tie-second", baseUtc.AddSeconds(60), [], [relativeRule]),
                "保存同刻倒计时二");
            Applied(workspace, new SaveCountdownChange(null, "later-active", baseUtc.AddSeconds(120), [tagBeta.Id]), "保存较晚倒计时");
            AssertMatchesOracle("保存五条倒计时后");

            var noteOnceRule = new AbsoluteOnceReminderRule("eq-note-once", baseUtc.AddSeconds(10));
            var noteCalendarRule = new CalendarReminderRule(
                "eq-note-calendar",
                CalendarFrequency.Weekly,
                1,
                new DateOnly(2034, 5, 6),
                new TimeOnly(9, 15),
                new WeeklyCalendarSelector([DayOfWeek.Tuesday, DayOfWeek.Thursday]));
            Applied(
                workspace,
                new SaveNoteChange(null, "同日先添便签", new DateTime(2034, 5, 6), false, [tagAlpha.Id], [noteOnceRule]),
                "保存同日先添便签");
            Applied(
                workspace,
                new SaveNoteChange(null, "同日后添便签", new DateTime(2034, 5, 6), false, [tagAlpha.Id, tagBeta.Id], [noteCalendarRule]),
                "保存同日后添便签");
            Applied(
                workspace,
                new SaveNoteChange(null, "已完成便签", new DateTime(2034, 5, 5), true, [tagBeta.Id], Array.Empty<ReminderRule>()),
                "保存已完成便签");
            Applied(
                workspace,
                new SaveNoteChange(null, "无日期无标签便签", null, false, [], Array.Empty<ReminderRule>()),
                "保存无日期便签");
            AssertMatchesOracle("保存四条便签后");

            // 筛选组合逐项核对逐字段等价。
            var filterSequence = new[]
            {
                ("只看未到期与阿尔法", DesktopWorkspaceFilter.Empty with
                {
                    SelectedTagIds = [tagAlpha.Id],
                    CountdownStatus = CountdownStatusFilter.Active,
                    NoteStatus = NoteStatusFilter.Active
                }),
                ("只看已到期", DesktopWorkspaceFilter.Empty with { CountdownStatus = CountdownStatusFilter.Expired }),
                ("只看无标签", DesktopWorkspaceFilter.Empty with { UntaggedOnly = true }),
                ("双标签全部匹配", DesktopWorkspaceFilter.Empty with
                {
                    SelectedTagIds = [tagAlpha.Id, tagBeta.Id],
                    MatchMode = TagMatchMode.All
                }),
                ("双标签任一匹配加搜索与日期", DesktopWorkspaceFilter.Empty with
                {
                    SelectedTagIds = [tagAlpha.Id, tagBeta.Id],
                    MatchMode = TagMatchMode.Any,
                    NoteSearch = "后添",
                    NoteDate = "2034-05-06"
                }),
                ("只看无日期便签", DesktopWorkspaceFilter.Empty with
                {
                    NoteDate = "2034-05-06",
                    UndatedNotesOnly = true
                }),
                ("只看进行中倒计时", DesktopWorkspaceFilter.Empty with
                {
                    CountdownStatus = CountdownStatusFilter.Active
                })
            };
            foreach (var (label, filter) in filterSequence)
            {
                workspace.ApplyFilter(filter);
                AssertMatchesOracle($"筛选变化：{label}");
            }

            // 在最近到期前推进时间：倒计时投影命中缓存，且逐字段等价。
            var beforeTick = workspace.Snapshot;
            SequenceEqual(
                new[] { "soon-active", "tie-first", "tie-second", "later-active", "already-expired" },
                beforeTick.AllCountdowns.Select(static record => record.Name).ToArray(),
                "到期前全部倒计时顺序");
            SequenceEqual(
                new[] { "soon-active", "tie-first", "tie-second", "later-active" },
                beforeTick.VisibleCountdowns.Select(static record => record.Name).ToArray(),
                "到期前进行中筛选倒计时");

            clock.UtcNow = baseUtc.AddMilliseconds(250);
            var quarterSecondLater = workspace.Snapshot;
            Equal(true, ReferenceEquals(beforeTick.AllCountdowns, quarterSecondLater.AllCountdowns), "250ms 推进未跨到期复用 AllCountdowns");
            Equal(true, ReferenceEquals(beforeTick.VisibleCountdowns, quarterSecondLater.VisibleCountdowns), "250ms 推进未跨到期复用 VisibleCountdowns");
            AssertMatchesOracle("推进 250ms 未跨到期");

            clock.UtcNow = baseUtc.AddSeconds(30).AddTicks(-1);
            var oneTickBeforeExpiry = workspace.Snapshot;
            Equal(true, ReferenceEquals(beforeTick.AllCountdowns, oneTickBeforeExpiry.AllCountdowns), "到期前 1 tick 仍复用 AllCountdowns");
            Equal(true, ReferenceEquals(beforeTick.VisibleCountdowns, oneTickBeforeExpiry.VisibleCountdowns), "到期前 1 tick 仍复用 VisibleCountdowns");
            AssertMatchesOracle("推进到最早到期前 1 tick");

            // 恰好到达 soon-active 到期时刻：倒计时投影立即失效并重排，无关时间的投影继续复用。
            clock.UtcNow = baseUtc.AddSeconds(30);
            var atFirstExpiry = workspace.Snapshot;
            Equal(false, ReferenceEquals(oneTickBeforeExpiry.AllCountdowns, atFirstExpiry.AllCountdowns), "跨过最早到期瞬间使 AllCountdowns 失效");
            Equal(false, ReferenceEquals(oneTickBeforeExpiry.VisibleCountdowns, atFirstExpiry.VisibleCountdowns), "跨过最早到期瞬间使 VisibleCountdowns 失效");
            Equal(true, ReferenceEquals(oneTickBeforeExpiry.Settings, atFirstExpiry.Settings), "仅跨到期时复用 Settings");
            Equal(true, ReferenceEquals(oneTickBeforeExpiry.AllNotes, atFirstExpiry.AllNotes), "仅跨到期时复用 AllNotes");
            Equal(true, ReferenceEquals(oneTickBeforeExpiry.VisibleNotes, atFirstExpiry.VisibleNotes), "仅跨到期时复用 VisibleNotes");
            Equal(true, ReferenceEquals(oneTickBeforeExpiry.VisibleActiveNotes, atFirstExpiry.VisibleActiveNotes), "仅跨到期时复用 VisibleActiveNotes");
            SequenceEqual(
                new[] { "tie-first", "tie-second", "later-active", "already-expired", "soon-active" },
                atFirstExpiry.AllCountdowns.Select(static record => record.Name).ToArray(),
                "首个到期瞬间全部倒计时顺序");
            SequenceEqual(
                new[] { "tie-first", "tie-second", "later-active" },
                atFirstExpiry.VisibleCountdowns.Select(static record => record.Name).ToArray(),
                "首个到期瞬间进行中倒计时");
            AssertMatchesOracle("恰好到达首个倒计时到期时刻");

            // 同刻双到期边界：tie-first 与 tie-second 同时到期并保持稳定原序。
            clock.UtcNow = baseUtc.AddSeconds(60).AddTicks(-1);
            var beforeTieExpiry = workspace.Snapshot;
            Equal(true, ReferenceEquals(atFirstExpiry.AllCountdowns, beforeTieExpiry.AllCountdowns), "同刻到期前 1 tick 复用 AllCountdowns");
            AssertMatchesOracle("同刻到期前 1 tick");

            clock.UtcNow = baseUtc.AddSeconds(60);
            var atTieExpiry = workspace.Snapshot;
            Equal(false, ReferenceEquals(beforeTieExpiry.AllCountdowns, atTieExpiry.AllCountdowns), "同刻到期瞬间使 AllCountdowns 失效");
            SequenceEqual(
                new[] { "later-active", "already-expired", "soon-active", "tie-first", "tie-second" },
                atTieExpiry.AllCountdowns.Select(static record => record.Name).ToArray(),
                "同刻到期后保持稳定顺序");
            SequenceEqual(
                new[] { "later-active" },
                atTieExpiry.VisibleCountdowns.Select(static record => record.Name).ToArray(),
                "同刻到期后剩余进行中倒计时");
            AssertMatchesOracle("同时到达两条倒计时到期时刻");

            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with { CountdownStatus = CountdownStatusFilter.Expired });
            SequenceEqual(
                new[] { "already-expired", "soon-active", "tie-first", "tie-second" },
                workspace.Snapshot.VisibleCountdowns.Select(static record => record.Name).ToArray(),
                "切到已到期筛选后的列表");
            AssertMatchesOracle("同刻到期后切到已到期筛选");

            // 全部到期后无剩余未到期倒计时，继续推进时间稳定命中缓存。
            clock.UtcNow = baseUtc.AddSeconds(120);
            var atLastExpiry = workspace.Snapshot;
            SequenceEqual(
                new[] { "already-expired", "soon-active", "tie-first", "tie-second", "later-active" },
                atLastExpiry.AllCountdowns.Select(static record => record.Name).ToArray(),
                "全部到期后的顺序");
            AssertMatchesOracle("最后一条倒计时到期时刻");

            clock.UtcNow = baseUtc.AddHours(1);
            var longAfterLastExpiry = workspace.Snapshot;
            Equal(true, ReferenceEquals(atLastExpiry.AllCountdowns, longAfterLastExpiry.AllCountdowns), "全部到期后继续推进复用 AllCountdowns");
            Equal(true, ReferenceEquals(atLastExpiry.VisibleCountdowns, longAfterLastExpiry.VisibleCountdowns), "全部到期后继续推进复用 VisibleCountdowns");
            AssertMatchesOracle("全部到期一小时后");

            // 系统时钟回拨：跨过已到期截止点时必须失效并恢复为未到期。
            clock.UtcNow = baseUtc.AddSeconds(45);
            var jumpedBackTo45 = workspace.Snapshot;
            Equal(false, ReferenceEquals(longAfterLastExpiry.AllCountdowns, jumpedBackTo45.AllCountdowns), "时钟回拨跨到期边界使缓存失效");
            SequenceEqual(
                new[] { "tie-first", "tie-second", "later-active", "already-expired", "soon-active" },
                jumpedBackTo45.AllCountdowns.Select(static record => record.Name).ToArray(),
                "回拨到 +45s 后的倒计时顺序");
            SequenceEqual(
                new[] { "already-expired", "soon-active" },
                jumpedBackTo45.VisibleCountdowns.Select(static record => record.Name).ToArray(),
                "回拨到 +45s 后的已到期筛选");
            AssertMatchesOracle("时钟回拨至 +45s");

            // 回拨到 +30s（恰好等于 soon-active，仍处于已到期）：命中同一有效区间缓存。
            clock.UtcNow = baseUtc.AddSeconds(30);
            var jumpedBackToExactBoundary = workspace.Snapshot;
            Equal(true, ReferenceEquals(jumpedBackTo45.AllCountdowns, jumpedBackToExactBoundary.AllCountdowns), "回拨至已到期精确边界仍复用缓存");
            AssertMatchesOracle("时钟回拨至 +30s 边界");

            // 再回拨 1 tick 至 +30s - 1 tick：soon-active 恢复未到期，缓存失效。
            clock.UtcNow = baseUtc.AddSeconds(30).AddTicks(-1);
            var jumpedBackBeforeSoon = workspace.Snapshot;
            Equal(false, ReferenceEquals(jumpedBackToExactBoundary.AllCountdowns, jumpedBackBeforeSoon.AllCountdowns), "回拨跨过已到期边界 1 tick 使缓存失效");
            SequenceEqual(
                new[] { "soon-active", "tie-first", "tie-second", "later-active", "already-expired" },
                jumpedBackBeforeSoon.AllCountdowns.Select(static record => record.Name).ToArray(),
                "回拨至 +30s-1tick 后的顺序");
            AssertMatchesOracle("时钟回拨至 +30s-1tick");

            // 提醒送达、稍后、单条与批量知道了、撤销（单条/批量删除与完成）、改名与删除标签全程核对等价。
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with { SelectedTagIds = [tagAlpha.Id] });
            AssertMatchesOracle("切回阿尔法标签筛选");

            var note1Id = workspace.Snapshot.Settings.Notes.Single(note => note.Text == "同日先添便签").Id;
            var note2Id = workspace.Snapshot.Settings.Notes.Single(note => note.Text == "同日后添便签").Id;
            var countdownTie2Id = workspace.Snapshot.Settings.Countdowns.Single(record => record.Name == "tie-second").Id;
            var countdownTie2Target = workspace.Snapshot.Settings.Countdowns.Single(record => record.Id == countdownTie2Id).TargetUtc;

            clock.UtcNow = baseUtc.AddSeconds(65);
            Equal(
                true,
                workspace.ConfirmReminderDisplayed(ReminderSourceKind.Note, note1Id, noteOnceRule.Id, noteOnceRule.ScheduledUtc).Succeeded,
                "送达便签提醒");
            AssertMatchesOracle("送达便签提醒后");
            Equal(
                true,
                workspace.ConfirmReminderDisplayed(ReminderSourceKind.Countdown, countdownTie2Id, relativeRule.Id, countdownTie2Target).Succeeded,
                "送达倒计时相对提醒");
            AssertMatchesOracle("送达倒计时相对提醒后");
            Equal(
                true,
                workspace.SnoozeReminder(ReminderSourceKind.Note, note1Id, noteOnceRule.Id, noteOnceRule.ScheduledUtc, ReminderSnoozeOption.ThirtyMinutes, null).Succeeded,
                "稍后便签提醒");
            AssertMatchesOracle("稍后便签提醒后");
            Equal(
                true,
                workspace.AcknowledgeReminders(
                    [
                        new ReminderAcknowledgementRequest(ReminderSourceKind.Note, note1Id, noteOnceRule.Id, noteOnceRule.ScheduledUtc),
                        new ReminderAcknowledgementRequest(ReminderSourceKind.Countdown, countdownTie2Id, relativeRule.Id, countdownTie2Target)
                    ]).Succeeded,
                "批量知道了两条提醒");
            AssertMatchesOracle("批量知道了两条提醒后");

            Equal(true, workspace.ApplyWithUndo(new DeleteCountdownChange(countdownTie2Id), WorkspaceUndoSurface.Main).Succeeded, "带撤销删除倒计时");
            AssertMatchesOracle("带撤销删除倒计时后");
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销删除倒计时");
            AssertMatchesOracle("撤销删除倒计时后");

            Equal(true, workspace.ApplyWithUndo(new SetNoteCompletionChange(note1Id, true), WorkspaceUndoSurface.Floating).Succeeded, "带撤销完成便签");
            AssertMatchesOracle("带撤销完成便签后");
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Floating).Succeeded, "撤销完成便签");
            AssertMatchesOracle("撤销完成便签后");

            Equal(true, workspace.ApplyWithUndo(new DeleteNotesChange([note1Id, note2Id]), WorkspaceUndoSurface.Main).Succeeded, "带撤销批量删除便签");
            AssertMatchesOracle("带撤销批量删除便签后");
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销批量删除便签");
            AssertMatchesOracle("撤销批量删除便签后");

            Equal(true, workspace.ApplyWithUndo(new SetNotesCompletionChange([note1Id, note2Id], true), WorkspaceUndoSurface.Main).Succeeded, "带撤销批量完成便签");
            AssertMatchesOracle("带撤销批量完成便签后");
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销批量完成便签");
            AssertMatchesOracle("撤销批量完成便签后");

            Applied(workspace, new RenameTagChange(tagAlpha.Id, "阿尔法重命名", "#FFA48C"), "重命名标签");
            AssertMatchesOracle("重命名标签后");
            Applied(workspace, new DeleteTagChange(tagAlpha.Id), "删除当前筛选标签");
            AssertMatchesOracle("删除当前筛选标签后");

            // 自定义排序 + 跨秒自然到期缓存失效：验证缓存投影与无缓存对照始终一致。
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
            clock.UtcNow = baseUtc;
            var customFarTarget = baseUtc.AddHours(6);
            var customSoonTarget = baseUtc.AddMinutes(3);
            Applied(workspace, new SaveCountdownChange(null, "远期自定义首位", customFarTarget, []), "保存远期自定义倒计时");
            Applied(workspace, new SaveCountdownChange(null, "近期自定义次位", customSoonTarget, []), "保存近期自定义倒计时");
            var activeIdsBefore = workspace.Snapshot.AllCountdowns
                .Where(c => c.TargetUtc > clock.UtcNow)
                .Select(c => c.Id)
                .ToArray();
            Applied(
                workspace,
                new ReorderCountdownsChange(activeIdsBefore.Reverse().ToArray()),
                "切入自定义倒计时顺序");
            AssertMatchesOracle("自定义排序后");
            clock.UtcNow = customSoonTarget.AddSeconds(-1);
            AssertMatchesOracle("自定义排序近期项到期前一秒");
            clock.UtcNow = customSoonTarget;
            AssertMatchesOracle("自定义排序近期项恰好到期");
            Equal(true, workspace.ApplyWithUndo(new ResetCountdownOrderChange(), WorkspaceUndoSurface.Main).Succeeded, "带撤销恢复时间排序");
            AssertMatchesOracle("恢复时间排序后");
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销恢复时间排序");
            AssertMatchesOracle("撤销恢复时间排序后");

            // 直接读 workspace.Clock.UtcNow 与快照时刻一致，不依赖快照生成。
            clock.UtcNow = baseUtc.AddMinutes(5);
            Equal(baseUtc.AddMinutes(5), workspace.Clock.UtcNow, "直接读取工作区时钟");
        });
    }

    private static void VerifyDesktopWorkspaceCountdownReorderAndDynamicPlacement()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var baseUtc = new DateTimeOffset(2035, 6, 1, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(baseUtc);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));

            // 故意按倒序截止时间写入，使基础存储顺序与按截止时间展示顺序不同。
            Applied(workspace, new SaveCountdownChange(null, "远期目标", baseUtc.AddDays(30), []), "保存远期目标");
            Applied(workspace, new SaveCountdownChange(null, "已到期旧项", baseUtc.AddHours(-1), []), "保存已到期旧项");
            Applied(workspace, new SaveCountdownChange(null, "中期目标", baseUtc.AddDays(7), []), "保存中期目标");
            Applied(workspace, new SaveCountdownChange(null, "近期目标", baseUtc.AddHours(2), []), "保存近期目标");

            string IdOf(string name) => workspace.Snapshot.Settings.Countdowns.Single(c => c.Name == name).Id;
            var farId = IdOf("远期目标");
            var expiredId = IdOf("已到期旧项");
            var midId = IdOf("中期目标");
            var soonId = IdOf("近期目标");

            SequenceEqual(
                [farId, expiredId, midId, soonId],
                workspace.Snapshot.Settings.Countdowns.Select(static c => c.Id).ToArray(),
                "初始基础存储顺序");
            SequenceEqual(
                [soonId, midId, farId, expiredId],
                workspace.Snapshot.AllCountdowns.Select(static c => c.Id).ToArray(),
                "按截止时间初始展示顺序");
            Equal(CountdownOrderMode.ByDeadline, workspace.Snapshot.Settings.CountdownOrderMode, "初始默认按截止时间模式");

            // 1. 零位移（拖回原位）在按截止时间模式下不切入自定义顺序、不写盘、不发 StateChanged。
            var diskBytesBeforeNoop = File.ReadAllBytes(settingsPath);
            var stateChangedCount = 0;
            workspace.StateChanged += (_, _) => stateChangedCount++;
            Applied(workspace, new ReorderCountdownsChange([soonId, midId, farId]), "按截止时间零位移重排");
            Equal(CountdownOrderMode.ByDeadline, workspace.Snapshot.Settings.CountdownOrderMode, "零位移保持按截止时间模式");
            Equal(0, workspace.Snapshot.Settings.CustomCountdownOrderIds.Count, "零位移保持空自定义列表");
            Equal(0, stateChangedCount, "零位移不触发 StateChanged");
            Equal(true, diskBytesBeforeNoop.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "零位移不写盘");

            // 2. 非法集合（含已到期项、缺失项、重复项、不存在项）严格拒绝且不写盘。
            Equal(false, workspace.Apply(new ReorderCountdownsChange([farId, midId, soonId, expiredId])).Succeeded, "拒绝混入已到期项");
            Equal(false, workspace.Apply(new ReorderCountdownsChange([farId, soonId])).Succeeded, "拒绝缺失未到期项");
            Equal(false, workspace.Apply(new ReorderCountdownsChange([farId, farId, soonId])).Succeeded, "拒绝重复项");
            Equal(false, workspace.Apply(new ReorderCountdownsChange([farId, midId, "non-existent"])).Succeeded, "拒绝不存在项");
            Equal(CountdownOrderMode.ByDeadline, workspace.Snapshot.Settings.CountdownOrderMode, "非法重排不切模式");
            Equal(true, diskBytesBeforeNoop.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "非法重排不写盘");

            // 3. 首次从按截止时间重排：把「远期目标」拖至首位，其余未到期按原截止时间基线 [近期, 中期] 保持相对顺序（绝不暴露基础存储序 [中期, 近期]）。
            Applied(workspace, new ReorderCountdownsChange([farId, soonId, midId]), "首次重排把远期目标放首位");
            Equal(CountdownOrderMode.Custom, workspace.Snapshot.Settings.CountdownOrderMode, "首次位移切入自定义顺序");
            SequenceEqual(
                [farId, soonId, midId],
                workspace.Snapshot.Settings.CustomCountdownOrderIds,
                "首次重排后的自定义顺序列表");
            SequenceEqual(
                [farId, soonId, midId, expiredId],
                workspace.Snapshot.AllCountdowns.Select(static c => c.Id).ToArray(),
                "首次重排后的展示顺序");
            SequenceEqual(
                [farId, expiredId, midId, soonId],
                workspace.Snapshot.Settings.Countdowns.Select(static c => c.Id).ToArray(),
                "重排保持基础倒计时存储顺序不变");

            // 自定义模式下再次零位移也不写盘。
            var diskBytesCustom = File.ReadAllBytes(settingsPath);
            var changesBeforeCustomNoop = stateChangedCount;
            Applied(workspace, new ReorderCountdownsChange([farId, soonId, midId]), "自定义模式零位移重排");
            Equal(changesBeforeCustomNoop, stateChangedCount, "自定义模式零位移不触发 StateChanged");
            Equal(true, diskBytesCustom.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "自定义模式零位移不写盘");

            // 4. 跨重启保留自定义顺序与基础数组顺序。
            var reloaded = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            Equal(CountdownOrderMode.Custom, reloaded.Snapshot.Settings.CountdownOrderMode, "重启后保留自定义模式");
            SequenceEqual(
                [farId, soonId, midId],
                reloaded.Snapshot.Settings.CustomCountdownOrderIds,
                "重启后保留自定义顺序");
            SequenceEqual(
                [farId, soonId, midId, expiredId],
                reloaded.Snapshot.AllCountdowns.Select(static c => c.Id).ToArray(),
                "重启后展示顺序一致");

            // 5. 自定义模式下新增倒计时（即使截止时刻比首位更近）追加到未到期末尾，不顶掉首位。
            Applied(workspace, new SaveCountdownChange(null, "新建很近目标", baseUtc.AddMinutes(30), []), "自定义模式下新建很近目标");
            var newSoonId = IdOf("新建很近目标");
            SequenceEqual(
                [farId, soonId, midId, newSoonId, expiredId],
                workspace.Snapshot.AllCountdowns.Select(static c => c.Id).ToArray(),
                "新建倒计时追加到未到期末尾");

            // 6. 自定义模式下编辑仍未到期倒计时的截止时刻（推后或提前），保留其原自定义位次。
            Applied(workspace, new SaveCountdownChange(soonId, "近期目标改很远", baseUtc.AddDays(90), []), "编辑未到期倒计时推远截止时刻");
            SequenceEqual(
                [farId, soonId, midId, newSoonId, expiredId],
                workspace.Snapshot.AllCountdowns.Select(static c => c.Id).ToArray(),
                "编辑未到期倒计时保留原自定义位次");

            // 7. 自定义顺序靠前项跨过当前北京时间自然到期：缓存立即失效，落入已到期区并退出悬浮窗投影。
            var expiringHeroId = newSoonId;
            Applied(workspace, new ReorderCountdownsChange([expiringHeroId, farId, soonId, midId]), "把即将到期项排到首位");
            Equal(expiringHeroId, workspace.Snapshot.AllCountdowns[0].Id, "到期前位于首位");
            clock.UtcNow = baseUtc.AddMinutes(30);
            SequenceEqual(
                [farId, soonId, midId, expiredId, expiringHeroId],
                workspace.Snapshot.AllCountdowns.Select(static c => c.Id).ToArray(),
                "自然到期后立即落入已到期分区按截止时刻升序");
            var floatingAfterExpiry = FloatingCountdownProjection.Project(workspace.Snapshot, clock.UtcNow, null, false);
            Equal(
                false,
                floatingAfterExpiry.Rows.Any(row => row.Key == "countdown:" + expiringHeroId),
                "自然到期项立即退出悬浮窗投影");
            Equal("countdown:" + farId, floatingAfterExpiry.Rows[0].Key, "次位立即升为悬浮窗首位");

            // 8. 自定义模式下重新激活已到期项（含曾排首位后自然到期、自定义列表仍残留其旧 ID 的项）：清理旧 ID 并追加到未到期末尾。
            Applied(workspace, new SaveCountdownChange(expiringHeroId, "重新激活原首位", baseUtc.AddDays(1), []), "重新激活曾排首位的已到期项");
            SequenceEqual(
                [farId, soonId, midId, expiringHeroId, expiredId],
                workspace.Snapshot.AllCountdowns.Select(static c => c.Id).ToArray(),
                "重新激活已到期项追加到未到期末尾而非跳回前排");
            SequenceEqual(
                [farId, soonId, midId, expiringHeroId],
                workspace.Snapshot.Settings.CustomCountdownOrderIds,
                "重新激活后自定义列表去重并置尾");

            // 9. 自定义模式下删除倒计时（带提醒状态）并在 10 秒内撤销：同时恢复基础索引、自定义位次与提醒状态。
            var relRule = new CountdownRelativeReminderRule("undo-order-rel-rule", 60);
            Applied(
                workspace,
                new SaveCountdownChange(midId, "带提醒中期目标", baseUtc.AddDays(7), [], [relRule]),
                "为中期目标添加提醒规则");
            var reminderDueUtc = baseUtc.AddDays(7).AddMinutes(-60);
            var savedClock = clock.UtcNow;
            clock.UtcNow = reminderDueUtc;
            Equal(
                true,
                workspace.ConfirmReminderDisplayed(ReminderSourceKind.Countdown, midId, relRule.Id, reminderDueUtc).Succeeded,
                "确认送达中期目标提醒");
            var expectedRuleState = workspace.Snapshot.Settings.ReminderStates[relRule.Id];
            clock.UtcNow = savedClock;

            var baseOrderBeforeDelete = workspace.Snapshot.Settings.Countdowns.Select(static c => c.Id).ToArray();
            var customOrderBeforeDelete = workspace.Snapshot.Settings.CustomCountdownOrderIds.ToArray();
            var expectedBaseIndex = Array.IndexOf(baseOrderBeforeDelete, midId);
            var expectedCustomIndex = Array.IndexOf(customOrderBeforeDelete, midId);
            Equal(
                true,
                workspace.ApplyWithUndo(new DeleteCountdownChange(midId), WorkspaceUndoSurface.Main).Succeeded,
                "自定义模式下带撤销删除倒计时");
            var deleteOffer = workspace.UndoOffer?.Payload as DeletedRecordUndo;
            Equal(true, deleteOffer is not null, "删除捕获 DeletedRecordUndo");
            Equal(expectedBaseIndex, deleteOffer!.OriginalIndex, "删除撤销记录基础数组原索引");
            Equal(expectedCustomIndex, deleteOffer.OriginalCustomOrderIndex, "删除撤销记录自定义顺序原索引");
            Equal(false, workspace.Snapshot.Settings.CustomCountdownOrderIds.Contains(midId), "删除后从自定义列表移除");

            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销删除倒计时");
            SequenceEqual(
                baseOrderBeforeDelete,
                workspace.Snapshot.Settings.Countdowns.Select(static c => c.Id).ToArray(),
                "撤销删除精确恢复基础存储顺序");
            SequenceEqual(
                customOrderBeforeDelete,
                workspace.Snapshot.Settings.CustomCountdownOrderIds,
                "撤销删除精确恢复自定义顺序位次");
            Equal(expectedRuleState, workspace.Snapshot.Settings.ReminderStates[relRule.Id], "撤销删除同时恢复提醒状态");

            // 10. 自定义模式下删光全部倒计时：保持自定义模式与空列表，合法落盘且可正常往返。
            foreach (var item in workspace.Snapshot.Settings.Countdowns.ToArray())
            {
                Applied(workspace, new DeleteCountdownChange(item.Id), $"删除倒计时 {item.Name}");
            }

            Equal(CountdownOrderMode.Custom, workspace.Snapshot.Settings.CountdownOrderMode, "删空后保持自定义模式");
            Equal(0, workspace.Snapshot.Settings.CustomCountdownOrderIds.Count, "删空后自定义列表为空");
            var emptyReloaded = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
            Equal(CountdownOrderMode.Custom, emptyReloaded.Snapshot.Settings.CountdownOrderMode, "删空重启后自定义模式有效");
        });
    }

    private static void VerifyDesktopWorkspaceResetCountdownOrderUndoAndRollback()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var baseUtc = new DateTimeOffset(2035, 7, 1, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(baseUtc);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));

            Applied(workspace, new SaveCountdownChange(null, "甲", baseUtc.AddHours(1), []), "保存甲");
            Applied(workspace, new SaveCountdownChange(null, "乙", baseUtc.AddHours(2), []), "保存乙");
            Applied(workspace, new SaveCountdownChange(null, "丙", baseUtc.AddHours(3), []), "保存丙");
            Applied(workspace, new SaveNoteChange(null, "测试便签", null, false, [], Array.Empty<ReminderRule>()), "保存测试便签");

            string IdOf(string name) => workspace.Snapshot.Settings.Countdowns.Single(c => c.Name == name).Id;
            var idA = IdOf("甲");
            var idB = IdOf("乙");
            var idC = IdOf("丙");
            var noteId = workspace.Snapshot.Settings.Notes.Single().Id;

            // 1. 已处于按截止时间模式时重置：无写盘、不提供撤销载荷。
            var bytesBeforeAlreadyDefault = File.ReadAllBytes(settingsPath);
            Equal(
                true,
                workspace.ApplyWithUndo(new ResetCountdownOrderChange(), WorkspaceUndoSurface.Main).Succeeded,
                "默认模式重置无变化成功");
            Equal<WorkspaceUndoOffer?>(null, workspace.UndoOffer, "默认模式重置不弹撤销槽");
            Equal(true, bytesBeforeAlreadyDefault.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "默认模式重置不写盘");

            // 切入自定义顺序 [丙, 甲, 乙]。
            Applied(workspace, new ReorderCountdownsChange([idC, idA, idB]), "自定义排序 [丙, 甲, 乙]");

            // 2. 落盘失败时的原子回滚：先放一个便签完成撤销在槽里，再让重置排序落盘失败 -> 排序、模式、磁盘和既有撤销槽与计时均不变。
            Equal(true, workspace.ApplyWithUndo(new SetNoteCompletionChange(noteId, true), WorkspaceUndoSurface.Main).Succeeded, "完成便签占用撤销槽");
            var existingOffer = workspace.UndoOffer;
            var diskBeforeFail = File.ReadAllBytes(settingsPath);
            clock.UtcNow = baseUtc.AddSeconds(4);

            Directory.CreateDirectory(settingsPath + ".tmp");
            var failedReorder = workspace.Apply(new ReorderCountdownsChange([idB, idC, idA]));
            Equal(false, failedReorder.Succeeded, "重排落盘失败返回 false");
            SequenceEqual([idC, idA, idB], workspace.Snapshot.Settings.CustomCountdownOrderIds, "重排失败内存自定义顺序回滚");

            var failedReset = workspace.ApplyWithUndo(new ResetCountdownOrderChange(), WorkspaceUndoSurface.Main);
            Equal(false, failedReset.Succeeded, "重置排序落盘失败返回 false");
            Equal(CountdownOrderMode.Custom, workspace.Snapshot.Settings.CountdownOrderMode, "重置失败保持自定义模式");
            SequenceEqual([idC, idA, idB], workspace.Snapshot.Settings.CustomCountdownOrderIds, "重置失败保持原自定义顺序");
            Equal(existingOffer, workspace.UndoOffer, "重置失败保留原有撤销槽");
            Equal(true, diskBeforeFail.AsSpan().SequenceEqual(File.ReadAllBytes(settingsPath)), "失败时磁盘原样保留");
            Directory.Delete(settingsPath + ".tmp");

            // 3. 重置排序成功：切回按截止时间并清空自定义列表，同时互斥替换旧撤销槽并开启 10 秒计时。
            var undoEvents = new List<WorkspaceUndoChangedEventArgs>();
            workspace.UndoChanged += (_, args) => undoEvents.Add(args);
            Equal(true, workspace.ApplyWithUndo(new ResetCountdownOrderChange(), WorkspaceUndoSurface.Main).Succeeded, "重置为按截止时间排序");
            Equal(CountdownOrderMode.ByDeadline, workspace.Snapshot.Settings.CountdownOrderMode, "重置后切换为按截止时间模式");
            Equal(0, workspace.Snapshot.Settings.CustomCountdownOrderIds.Count, "重置后清空自定义列表");
            SequenceEqual([idA, idB, idC], workspace.Snapshot.AllCountdowns.Select(static c => c.Id).ToArray(), "重置后按截止时间展示");
            Equal(WorkspaceUndoEnd.Superseded, undoEvents.Last().EndReason, "重置撤销替换旧撤销槽");
            Equal(true, workspace.UndoOffer?.Payload is ResetCountdownOrderUndo, "槽内为 ResetCountdownOrderUndo");
            Equal("已恢复按截止时间排序。", workspace.UndoOffer?.Payload.OfferedMessage, "重置撤销提示文案");
            Equal("撤销恢复按截止时间排序", workspace.UndoOffer?.Payload.AccessibleName, "重置撤销无障碍名");
            Equal("已恢复自定义倒计时顺序。", workspace.UndoOffer?.Payload.RestoredMessage, "重置撤销恢复文案");

            // 悬停主窗撤销暂停计时，移开按剩余时间继续；若撤销时落盘失败，保留槽与原状态。
            clock.UtcNow = baseUtc.AddSeconds(10); // 已走 6 秒，剩 4 秒
            workspace.SetUndoHovered(WorkspaceUndoSurface.Main, true);
            clock.UtcNow = baseUtc.AddSeconds(25); // 悬停 15 秒不应到期
            workspace.ExpireUndoIfDue();
            Equal(true, workspace.UndoOffer is not null, "悬停期间撤销槽不超时");
            workspace.SetUndoHovered(WorkspaceUndoSurface.Main, false);

            // 撤销期间模拟落盘失败：保持 ByDeadline 与撤销槽。
            Directory.CreateDirectory(settingsPath + ".tmp");
            Equal(false, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销重置落盘失败");
            Equal(CountdownOrderMode.ByDeadline, workspace.Snapshot.Settings.CountdownOrderMode, "撤销失败保持按截止时间模式");
            Equal(true, workspace.UndoOffer?.Payload is ResetCountdownOrderUndo, "撤销失败保留撤销槽");
            Directory.Delete(settingsPath + ".tmp");

            // 4. 在撤销重置之前：删除乙（失效 ID）、让甲自然到期（过期 ID）、并新增丁与戊（期间新增未到期项）。
            // 使用直接 Apply 避免替换当前重置撤销槽。
            Applied(workspace, new DeleteCountdownChange(idB), "期间删除乙");
            Applied(workspace, new SaveCountdownChange(null, "丁", baseUtc.AddHours(5), []), "期间新增丁");
            Applied(workspace, new SaveCountdownChange(null, "戊", baseUtc.AddHours(2), []), "期间新增戊");
            var idD = IdOf("丁");
            var idE = IdOf("戊");
            // 推进 3 秒（仍在剩余 4 秒内）撤销重置：先让基础场景正常撤销，再验证容忍失效/到期/新增。
            clock.UtcNow = baseUtc.AddSeconds(28);
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "十秒内撤销重置排序");
            Equal<WorkspaceUndoOffer?>(null, workspace.UndoOffer, "撤销后清空撤销槽");
            Equal(CountdownOrderMode.Custom, workspace.Snapshot.Settings.CountdownOrderMode, "撤销后恢复自定义模式");
            SequenceEqual(
                [idC, idA, idE, idD],
                workspace.Snapshot.Settings.CustomCountdownOrderIds,
                "撤销重置恢复存活项原序 [丙, 甲] 并将期间新增未到期项 [戊, 丁] 按截止时刻附在末尾、忽略已删乙");
            SequenceEqual(
                [idC, idA, idE, idD],
                workspace.Snapshot.AllCountdowns.Select(static c => c.Id).ToArray(),
                "撤销重置后展示顺序一致");

            // 5. 再次验证：原列表中自然到期项在撤销重置时也被忽略（仍落入已到期区），且十秒过期自动收起槽。
            Applied(workspace, new ReorderCountdownsChange([idA, idC, idE, idD]), "重排把甲排首位");
            Equal(true, workspace.ApplyWithUndo(new ResetCountdownOrderChange(), WorkspaceUndoSurface.Main).Succeeded, "再次重置");
            // 让撤销槽满 10 秒自然过期。
            clock.UtcNow = clock.UtcNow.AddSeconds(10);
            workspace.ExpireUndoIfDue();
            Equal<WorkspaceUndoOffer?>(null, workspace.UndoOffer, "十秒到期自动收起重置撤销槽");

            // 再次进入自定义顺序，验证自然到期项在撤销重置时被跳过。
            Applied(workspace, new ReorderCountdownsChange([idA, idC, idE, idD]), "再次自定义排序");
            Equal(true, workspace.ApplyWithUndo(new ResetCountdownOrderChange(), WorkspaceUndoSurface.Main).Succeeded, "重置准备测试到期忽略");
            clock.UtcNow = baseUtc.AddHours(1); // 甲恰好到期
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "甲到期后撤销重置");
            SequenceEqual(
                [idC, idE, idD],
                workspace.Snapshot.Settings.CustomCountdownOrderIds,
                "撤销重置跳过已到期项甲");
            SequenceEqual(
                [idC, idE, idD, idA],
                workspace.Snapshot.AllCountdowns.Select(static c => c.Id).ToArray(),
                "甲落回已到期分区");

            // 6. 重置撤销槽可被新的删除操作互斥替换。
            Equal(true, workspace.ApplyWithUndo(new ResetCountdownOrderChange(), WorkspaceUndoSurface.Main).Succeeded, "重置进入槽");
            Equal(true, workspace.ApplyWithUndo(new DeleteCountdownChange(idD), WorkspaceUndoSurface.Main).Succeeded, "删除替换重置撤销槽");
            Equal(true, workspace.UndoOffer?.Payload is DeletedRecordUndo, "删除载荷互斥替换重置载荷");
        });
    }

    private static void VerifyReminderTieBreakInvarianceAcrossCustomOrdering()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var baseUtc = new DateTimeOffset(2035, 8, 1, 1, 0, 0, TimeSpan.Zero);
            var clock = new SettableClock(baseUtc);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));

            // 同一计划触发时刻 t+1h，三条倒计时基础存储顺序为 [C1(远), C2(中), C3(近)]，混合绝对一次与相对规则。
            var triggerUtc = baseUtc.AddHours(1);
            var rule1 = new AbsoluteOnceReminderRule("tie-rule-1", triggerUtc);
            var rule2 = new CountdownRelativeReminderRule("tie-rule-2", 240); // target = t+5h -> t+1h
            var rule3 = new CountdownRelativeReminderRule("tie-rule-3", 60);  // target = t+2h -> t+1h
            Applied(workspace, new SaveCountdownChange(null, "倒计时一", baseUtc.AddHours(10), [], [rule1]), "保存倒计时一");
            Applied(workspace, new SaveCountdownChange(null, "倒计时二", baseUtc.AddHours(5), [], [rule2]), "保存倒计时二");
            Applied(workspace, new SaveCountdownChange(null, "倒计时三", baseUtc.AddHours(2), [], [rule3]), "保存倒计时三");

            string IdOf(string name) => workspace.Snapshot.Settings.Countdowns.Single(c => c.Name == name).Id;
            var id1 = IdOf("倒计时一");
            var id2 = IdOf("倒计时二");
            var id3 = IdOf("倒计时三");
            string[] expectedBaseOrder = [id1, id2, id3];
            string[] expectedDueSignature =
            [
                $"{id1}|{rule1.Id}|{triggerUtc:O}",
                $"{id2}|{rule2.Id}|{triggerUtc:O}",
                $"{id3}|{rule3.Id}|{triggerUtc:O}"
            ];

            void AssertReminderOrderUnchanged(string phase)
            {
                SequenceEqual(
                    expectedBaseOrder,
                    workspace.Snapshot.Settings.Countdowns.Select(static c => c.Id).ToArray(),
                    $"{phase} - 基础倒计时存储顺序不变");
                var due = workspace.GetDueReminderOccurrences(triggerUtc);
                SequenceEqual(
                    expectedDueSignature,
                    due.Select(d => $"{d.SourceId}|{d.Rule.Id}|{d.ScheduledUtc:O}").ToArray(),
                    $"{phase} - 同计划时刻提醒触发集合与平局顺序不变");
            }

            AssertReminderOrderUnchanged("默认按截止时间");

            Applied(workspace, new ReorderCountdownsChange([id3, id2, id1]), "自定义倒序 [3, 2, 1]");
            AssertReminderOrderUnchanged("自定义倒序后");

            Applied(workspace, new ReorderCountdownsChange([id2, id3, id1]), "自定义排列 [2, 3, 1]");
            AssertReminderOrderUnchanged("自定义排列后");

            Equal(true, workspace.ApplyWithUndo(new ResetCountdownOrderChange(), WorkspaceUndoSurface.Main).Succeeded, "恢复时间排序");
            AssertReminderOrderUnchanged("恢复时间排序后");

            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销恢复时间排序");
            AssertReminderOrderUnchanged("撤销恢复时间排序后");

            Equal(true, workspace.ApplyWithUndo(new DeleteCountdownChange(id2), WorkspaceUndoSurface.Main).Succeeded, "删除中间倒计时");
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销删除中间倒计时");
            AssertReminderOrderUnchanged("删除并撤销恢复后");
        });
    }

    private static void VerifyFloatingCountdownProjectionCustomOrdering()
    {
        WithTemporaryDirectory(directory =>
        {
            var savedUtc = new DateTimeOffset(2034, 5, 6, 1, 30, 0, TimeSpan.Zero);
            var clock = new SettableClock(savedUtc);
            var workspace = DesktopWorkspace.Load(
                Path.Combine(directory, "settings.json"),
                new SettingsStore(clock: clock));
            var tagFocus = Applied(workspace, new CreateTagChange("重点", "#FF8A70"), "创建重点标签").CreatedTag!;
            Applied(workspace, new SaveCountdownChange(null, "一小时后", savedUtc.AddHours(1), []), "保存一小时后");
            Applied(workspace, new SaveCountdownChange(null, "五天后", savedUtc.AddDays(5), [tagFocus.Id]), "保存五天后");
            Applied(workspace, new SaveCountdownChange(null, "一天后", savedUtc.AddDays(1), [tagFocus.Id]), "保存一天后");

            string IdOf(string name) => workspace.Snapshot.Settings.Countdowns.Single(c => c.Name == name).Id;
            var id1h = IdOf("一小时后");
            var id5d = IdOf("五天后");
            var id1d = IdOf("一天后");

            var nowUtc = savedUtc.AddHours(2); // 一小时后已到期
            clock.UtcNow = nowUtc;
            var workdayEndUtc = new DateTimeOffset(2034, 5, 6, 10, 0, 0, TimeSpan.Zero);

            var deadlineView = FloatingCountdownProjection.Project(workspace.Snapshot, nowUtc, null, false);
            SequenceEqual(["countdown:" + id1d, "countdown:" + id5d], deadlineView.Rows.Select(r => r.Key).ToArray(), "默认悬浮顺序");

            // 切入自定义顺序：五天后排在一天后前面。
            Applied(workspace, new ReorderCountdownsChange([id5d, id1d]), "悬浮窗自定义顺序把五天后放首位");
            var customSnapshot = workspace.Snapshot;

            // 1. 无筛选有效工作日（下班前）：距离下班固定首位为主项，自定义倒计时紧跟其后。
            var workdayView = FloatingCountdownProjection.Project(customSnapshot, nowUtc, workdayEndUtc, false);
            Equal(
                "WorkdayEnd/距离下班/主/0 天 06 小时 30 分钟 00 秒 | " +
                "Countdown/五天后/次/4 天 22 小时 00 分钟 00 秒 | " +
                "Countdown/一天后/次/0 天 22 小时 00 分钟 00 秒",
                DescribeFloatingRows(workdayView),
                "工作日下班前距离下班置顶且个人倒计时按自定义序紧跟");

            // 2. 无筛选有效工作日下班收尾：收尾卡占主位，自定义倒计时作为次项按自定义序跟随。
            var completionView = FloatingCountdownProjection.Project(customSnapshot, nowUtc, null, true);
            Equal(true, completionView.ShowsWorkdayCompletion, "工作日收尾卡显示");
            Equal(
                "Countdown/五天后/次/4 天 22 小时 00 分钟 00 秒 | " +
                "Countdown/一天后/次/0 天 22 小时 00 分钟 00 秒",
                DescribeFloatingRows(completionView),
                "工作日收尾卡后个人倒计时按自定义序作为次项");

            // 3. 非工作日或节假日日历未就绪：自定义顺序首位自动成为唯一大主项。
            var nonWorkdayView = FloatingCountdownProjection.Project(customSnapshot, nowUtc, null, false);
            Equal(
                "Countdown/五天后/主/4 天 22 小时 00 分钟 00 秒 | " +
                "Countdown/一天后/次/0 天 22 小时 00 分钟 00 秒",
                DescribeFloatingRows(nonWorkdayView),
                "非工作日或日历未就绪时自定义首位升为大主项");

            // 4. 筛选激活：系统卡退出，自定义顺序首位可见未到期倒计时成为大主项。
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with { SelectedTagIds = [tagFocus.Id] });
            var filteredView = FloatingCountdownProjection.Project(workspace.Snapshot, nowUtc, workdayEndUtc, false);
            Equal(
                "Countdown/五天后/主/4 天 22 小时 00 分钟 00 秒 | " +
                "Countdown/一天后/次/0 天 22 小时 00 分钟 00 秒",
                DescribeFloatingRows(filteredView),
                "筛选激活时自定义首位可见倒计时成为大主项");
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);

            // 5. 渲染签名：排序变化刷新签名，常规逐秒刷新签名不变。
            Equal(
                false,
                deadlineView.SignatureEntries.SequenceEqual(nonWorkdayView.SignatureEntries),
                "切入自定义排序改变悬浮窗渲染签名");
            var nextSecondView = FloatingCountdownProjection.Project(customSnapshot, nowUtc.AddSeconds(1), null, false);
            SequenceEqual(
                nonWorkdayView.SignatureEntries,
                nextSecondView.SignatureEntries,
                "自定义顺序下常规逐秒刷新保持渲染签名不变");

            // 6. 恢复按截止时间排序立即改变签名并还原顺序。
            Applied(workspace, new ResetCountdownOrderChange(), "恢复按截止时间排序");
            var resetView = FloatingCountdownProjection.Project(workspace.Snapshot, nowUtc, null, false);
            Equal(
                false,
                nonWorkdayView.SignatureEntries.SequenceEqual(resetView.SignatureEntries),
                "恢复时间排序改变悬浮窗渲染签名");
            SequenceEqual(
                deadlineView.SignatureEntries,
                resetView.SignatureEntries,
                "恢复时间排序后签名与原按截止时间一致");
        });
    }

    private static DesktopWorkspaceSnapshot BuildUncachedReferenceSnapshot(
        string settingsPath,
        DesktopWorkspaceFilter filter,
        DateTimeOffset nowUtc,
        DateTimeOffset migrationUtc)
    {
        var loaded = new SettingsStore(clock: new FixedClock(nowUtc)).Load(settingsPath, migrationUtc);
        var normalizedFilter = filter with
        {
            SelectedTagIds = Array.AsReadOnly(filter.SelectedTagIds
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray()),
            NoteDate = filter.UndatedNotesOnly ? null : filter.NoteDate
        };
        var customRanks = loaded.Settings.CountdownOrderMode == CountdownOrderMode.Custom
            ? loaded.Settings.CustomCountdownOrderIds
                .Select((id, rank) => (id, rank))
                .ToDictionary(static pair => pair.id, static pair => pair.rank, StringComparer.OrdinalIgnoreCase)
            : null;
        CountdownRecord[] OrderCountdowns(IEnumerable<CountdownRecord> source)
        {
            var active = source.Where(record => record.TargetUtc > nowUtc);
            var orderedActive = customRanks is null
                ? active.OrderBy(record => record.TargetUtc)
                : active
                    .OrderBy(record => customRanks.TryGetValue(record.Id, out var rank) ? rank : int.MaxValue)
                    .ThenBy(record => record.TargetUtc);
            var orderedExpired = source
                .Where(record => record.TargetUtc <= nowUtc)
                .OrderBy(record => record.TargetUtc);
            return orderedActive.Concat(orderedExpired).ToArray();
        }

        var allCountdowns = OrderCountdowns(loaded.Settings.Countdowns);
        var visibleCountdowns = OrderCountdowns(
            loaded.Settings.Countdowns.Where(record => normalizedFilter.Matches(record, nowUtc)));
        var allNotes = NoteOrdering.Sort(loaded.Settings.Notes).ToArray();
        var visibleNotes = allNotes.Where(note => normalizedFilter.Matches(note)).ToArray();
        var visibleActiveNotes = visibleNotes.Where(static note => !note.IsCompleted).ToArray();
        return new DesktopWorkspaceSnapshot(
            loaded.Settings,
            Path.GetFullPath(settingsPath),
            loaded.Migrated,
            nowUtc,
            ChinaStandardTime.ToBeijingTime(nowUtc),
            normalizedFilter,
            visibleCountdowns,
            allCountdowns,
            visibleNotes,
            allNotes,
            visibleActiveNotes);
    }

    private static void AssertSnapshotsFieldEqual(
        DesktopWorkspaceSnapshot expected,
        DesktopWorkspaceSnapshot actual,
        string step)
    {
        Equal(expected.SettingsPath, actual.SettingsPath, $"{step} - SettingsPath");
        Equal(expected.SettingsWereMigrated, actual.SettingsWereMigrated, $"{step} - SettingsWereMigrated");
        Equal(expected.UtcNow, actual.UtcNow, $"{step} - UtcNow");
        Equal(expected.BeijingNow, actual.BeijingNow, $"{step} - BeijingNow");
        Equal(expected.BeijingNow.Offset, actual.BeijingNow.Offset, $"{step} - BeijingNow.Offset");
        Equal(expected.HasFilterConstraints, actual.HasFilterConstraints, $"{step} - HasFilterConstraints");
        Equal(expected.AppliedFilterCount, actual.AppliedFilterCount, $"{step} - AppliedFilterCount");

        SequenceEqual(expected.Filter.SelectedTagIds, actual.Filter.SelectedTagIds, $"{step} - Filter.SelectedTagIds");
        Equal(expected.Filter.MatchMode, actual.Filter.MatchMode, $"{step} - Filter.MatchMode");
        Equal(expected.Filter.UntaggedOnly, actual.Filter.UntaggedOnly, $"{step} - Filter.UntaggedOnly");
        Equal(expected.Filter.CountdownStatus, actual.Filter.CountdownStatus, $"{step} - Filter.CountdownStatus");
        Equal(expected.Filter.NoteStatus, actual.Filter.NoteStatus, $"{step} - Filter.NoteStatus");
        Equal(expected.Filter.NoteSearch, actual.Filter.NoteSearch, $"{step} - Filter.NoteSearch");
        Equal(expected.Filter.NoteDate, actual.Filter.NoteDate, $"{step} - Filter.NoteDate");
        Equal(expected.Filter.UndatedNotesOnly, actual.Filter.UndatedNotesOnly, $"{step} - Filter.UndatedNotesOnly");
        Equal(expected.Filter, actual.Filter, $"{step} - Filter");

        Equal(
            SettingsContract.SerializeCanonical(expected.Settings),
            SettingsContract.SerializeCanonical(actual.Settings),
            $"{step} - Settings 规范 JSON");
        Equal(expected.Settings.Preferences, actual.Settings.Preferences, $"{step} - Settings.Preferences");
        Equal(expected.Settings.CountdownOrderMode, actual.Settings.CountdownOrderMode, $"{step} - Settings.CountdownOrderMode");
        SequenceEqual(expected.Settings.CustomCountdownOrderIds, actual.Settings.CustomCountdownOrderIds, $"{step} - Settings.CustomCountdownOrderIds");
        SequenceEqual(expected.Settings.Tags, actual.Settings.Tags, $"{step} - Settings.Tags");
        AssertReminderStatesEqual(expected.Settings.ReminderStates, actual.Settings.ReminderStates, $"{step} - Settings.ReminderStates");
        AssertCountdownsEqual(expected.Settings.Countdowns, actual.Settings.Countdowns, $"{step} - Settings.Countdowns");
        AssertNotesEqual(expected.Settings.Notes, actual.Settings.Notes, $"{step} - Settings.Notes");

        AssertCountdownsEqual(expected.VisibleCountdowns, actual.VisibleCountdowns, $"{step} - VisibleCountdowns");
        AssertCountdownsEqual(expected.AllCountdowns, actual.AllCountdowns, $"{step} - AllCountdowns");
        AssertNotesEqual(expected.VisibleNotes, actual.VisibleNotes, $"{step} - VisibleNotes");
        AssertNotesEqual(expected.AllNotes, actual.AllNotes, $"{step} - AllNotes");
        AssertNotesEqual(expected.VisibleActiveNotes, actual.VisibleActiveNotes, $"{step} - VisibleActiveNotes");
    }

    private static void AssertReminderStatesEqual(
        IReadOnlyDictionary<string, ReminderRuleState> expected,
        IReadOnlyDictionary<string, ReminderRuleState> actual,
        string subject)
    {
        Equal(expected.Count, actual.Count, $"{subject} 数量");
        foreach (var pair in expected)
        {
            Equal(true, actual.TryGetValue(pair.Key, out var actualState), $"{subject}[{pair.Key}] 存在");
            Equal(pair.Value, actualState, $"{subject}[{pair.Key}]");
        }
    }

    private static void AssertCountdownsEqual(
        IReadOnlyList<CountdownRecord> expected,
        IReadOnlyList<CountdownRecord> actual,
        string subject)
    {
        Equal(expected.Count, actual.Count, $"{subject} 数量");
        for (var index = 0; index < expected.Count; index++)
        {
            var e = expected[index];
            var a = actual[index];
            Equal(e.Id, a.Id, $"{subject}[{index}].Id");
            Equal(e.Name, a.Name, $"{subject}[{index}].Name");
            Equal(e.TargetUtc, a.TargetUtc, $"{subject}[{index}].TargetUtc");
            SequenceEqual(e.TagIds, a.TagIds, $"{subject}[{index}].TagIds");
            AssertReminderRulesEqual(e.ReminderRules, a.ReminderRules, $"{subject}[{index}].ReminderRules");
        }
    }

    private static void AssertNotesEqual(
        IReadOnlyList<NoteRecord> expected,
        IReadOnlyList<NoteRecord> actual,
        string subject)
    {
        Equal(expected.Count, actual.Count, $"{subject} 数量");
        for (var index = 0; index < expected.Count; index++)
        {
            var e = expected[index];
            var a = actual[index];
            Equal(e.Id, a.Id, $"{subject}[{index}].Id");
            Equal(e.Text, a.Text, $"{subject}[{index}].Text");
            Equal(e.Date, a.Date, $"{subject}[{index}].Date");
            Equal(e.IsCompleted, a.IsCompleted, $"{subject}[{index}].IsCompleted");
            SequenceEqual(e.TagIds, a.TagIds, $"{subject}[{index}].TagIds");
            AssertReminderRulesEqual(e.ReminderRules, a.ReminderRules, $"{subject}[{index}].ReminderRules");
        }
    }

    private static void AssertReminderRulesEqual(
        IReadOnlyList<ReminderRule> expected,
        IReadOnlyList<ReminderRule> actual,
        string subject)
    {
        Equal(expected.Count, actual.Count, $"{subject} 数量");
        for (var index = 0; index < expected.Count; index++)
        {
            var e = expected[index];
            var a = actual[index];
            Equal(e.GetType(), a.GetType(), $"{subject}[{index}].Type");
            Equal(e.Id, a.Id, $"{subject}[{index}].Id");
            if (e is CalendarReminderRule ec && a is CalendarReminderRule ac)
            {
                Equal(ec.Frequency, ac.Frequency, $"{subject}[{index}].Frequency");
                Equal(ec.Interval, ac.Interval, $"{subject}[{index}].Interval");
                Equal(ec.StartDate, ac.StartDate, $"{subject}[{index}].StartDate");
                Equal(ec.LocalTime, ac.LocalTime, $"{subject}[{index}].LocalTime");
                Equal(ec.Selector.GetType(), ac.Selector.GetType(), $"{subject}[{index}].Selector.Type");
                if (ec.Selector is WeeklyCalendarSelector ew && ac.Selector is WeeklyCalendarSelector aw)
                {
                    SequenceEqual(ew.Weekdays, aw.Weekdays, $"{subject}[{index}].Selector.Weekdays");
                }
                else
                {
                    Equal(ec.Selector, ac.Selector, $"{subject}[{index}].Selector");
                }
            }
            else
            {
                Equal(e, a, $"{subject}[{index}]");
            }
        }
    }

    private static void VerifyReminderSchedulerNextDueGating()
    {
        var baseUtc = new DateTimeOffset(2032, 3, 1, 0, 58, 0, TimeSpan.Zero); // 北京时间 2032-03-01 08:58:00
        var onceRule = new AbsoluteOnceReminderRule("gate-once", baseUtc.AddMinutes(1)); // 08:59:00
        var repeatRule = new FixedIntervalReminderRule("gate-repeat", baseUtc.AddMinutes(2), new ReminderInterval(5)); // 09:00:00, 09:05:00...
        var relativeRule = new CountdownRelativeReminderRule("gate-relative", 30); // target 09:33 -> 09:03:00
        var dailyCalendar = new CalendarReminderRule(
            "gate-cal-daily",
            CalendarFrequency.Daily,
            2,
            new DateOnly(2032, 3, 1),
            new TimeOnly(9, 4), // 01:04:00Z
            new DailyCalendarSelector());
        var monthlyLastDayCalendar = new CalendarReminderRule(
            "gate-cal-month-last",
            CalendarFrequency.Monthly,
            1,
            new DateOnly(2032, 3, 1),
            new TimeOnly(9, 10),
            new MonthlyCalendarSelector(null, true)); // 2032-03-31 09:10

        var countdown = new CountdownRecord(
            "gate-countdown",
            "门控倒计时",
            baseUtc.AddMinutes(35), // 09:33:00
            Array.Empty<string>(),
            [relativeRule, monthlyLastDayCalendar]);
        var note = new NoteRecord(
            "gate-note",
            "门控便签",
            "2032-03-01",
            false,
            Array.Empty<string>(),
            [onceRule, repeatRule, dailyCalendar]);
        var settings = new CountdownSettings(
            [countdown],
            [note],
            Array.Empty<TagRecord>(),
            CountdownSettings.Empty.Preferences,
            new Dictionary<string, ReminderRuleState>(StringComparer.OrdinalIgnoreCase));

        var latestCalls = 0;
        var nextCalls = 0;
        var scheduler = new ReminderScheduler(
            (rule, afterExclusiveUtc, atOrBeforeUtc) =>
            {
                latestCalls++;
                return CalendarOccurrenceCalculator.GetLatestOccurrenceUtc(rule, afterExclusiveUtc, atOrBeforeUtc);
            },
            (rule, afterExclusiveUtc) =>
            {
                nextCalls++;
                return CalendarOccurrenceCalculator.GetNextOccurrenceUtc(rule, afterExclusiveUtc);
            });
        scheduler.Initialize(settings, baseUtc);

        // 首次扫描执行一次日历查询，并建立下一次到期门控（08:59:00）。
        var initialDue = scheduler.GetDueOccurrences(settings, baseUtc);
        AssertDueOccurrencesEqual(EvaluateUncachedDueOccurrences(settings, baseUtc), initialDue, "初始空闲扫描");
        Equal(2, latestCalls, "初始扫描两条日历规则各查一次最新 occurrence");
        Equal(2, nextCalls, "初始扫描两条日历规则各计算一次下一 occurrence");
        RejectsWrite(
            () => ((IList<DueReminderOccurrence>)initialDue).Clear(),
            "门控返回空结果只读");

        // 在 08:58:00 到 08:58:59.9999999 之间按 250ms 推进，日历查询次数必须完全为 0。
        var latestAfterInit = latestCalls;
        var nextAfterInit = nextCalls;
        for (var ms = 250; ms < 60_000; ms += 250)
        {
            var tickUtc = baseUtc.AddMilliseconds(ms);
            var idleDue = scheduler.GetDueOccurrences(settings, tickUtc);
            Equal(0, idleDue.Count, $"空闲拍 +{ms}ms 无到期");
        }

        var oneTickBeforeOnce = onceRule.ScheduledUtc.AddTicks(-1);
        Equal(0, scheduler.GetDueOccurrences(settings, oneTickBeforeOnce).Count, "首个到期前 1 tick 仍无到期");
        Equal(latestAfterInit, latestCalls, "空闲门控期间不调用 GetLatestOccurrenceUtc");
        Equal(nextAfterInit, nextCalls, "空闲门控期间不调用 GetNextOccurrenceUtc");

        // 到达首个到期时刻 +20ms（模拟 InteractiveClockCadence 同秒落地）：门控立即打开并精确命中。
        var onceSameSecondUtc = onceRule.ScheduledUtc.AddMilliseconds(20);
        var atOnce = scheduler.GetDueOccurrences(settings, onceSameSecondUtc);
        AssertDueOccurrencesEqual(EvaluateUncachedDueOccurrences(settings, onceSameSecondUtc), atOnce, "一次性规则同秒到期");
        Equal(1, atOnce.Count, "一次性规则到点条目数");
        Equal(onceRule.Id, atOnce[0].Rule.Id, "一次性规则到点 ID");
        RejectsWrite(
            () => ((IList<DueReminderOccurrence>)atOnce).Clear(),
            "门控返回非空结果只读");

        // 未确认前继续在 [08:59:00.020, 09:00:00) 推进，门控稳定复用结果，不再重复枚举日历。
        var latestAtOnce = latestCalls;
        var nextAtOnce = nextCalls;
        var duringOnceUtc = onceRule.ScheduledUtc.AddSeconds(30);
        var repeatedOnce = scheduler.GetDueOccurrences(settings, duringOnceUtc);
        AssertDueOccurrencesEqual(EvaluateUncachedDueOccurrences(settings, duringOnceUtc), repeatedOnce, "待处理窗口内复用");
        Equal(latestAtOnce, latestCalls, "待处理窗口内不重复调用 GetLatestOccurrenceUtc");
        Equal(nextAtOnce, nextCalls, "待处理窗口内不重复调用 GetNextOccurrenceUtc");

        // 确认送达并处置 once 后更换 settings：门控立即失效，09:00:00 之前不重扫，09:00:00 同秒触发 repeat。
        var onceKey = ReminderOccurrenceKey.Create(onceRule, onceRule.ScheduledUtc).ToString();
        var afterOnceDisposed = settings with
        {
            ReminderStates = new Dictionary<string, ReminderRuleState>(StringComparer.OrdinalIgnoreCase)
            {
                [onceRule.Id] = new(onceRule.Id, onceRule.ScheduledUtc, onceKey, onceKey)
            }
        };
        scheduler.Synchronize(settings, afterOnceDisposed, duringOnceUtc);
        Equal(0, scheduler.GetDueOccurrences(afterOnceDisposed, duringOnceUtc).Count, "处置后 08:59:30 无到期");
        var latestBeforeRepeat = latestCalls;
        Equal(0, scheduler.GetDueOccurrences(afterOnceDisposed, repeatRule.FirstDueUtc.AddTicks(-1)).Count, "重复规则到期前 1 tick");
        Equal(latestBeforeRepeat, latestCalls, "重复规则到期前门控命中");

        var atRepeat = scheduler.GetDueOccurrences(afterOnceDisposed, repeatRule.FirstDueUtc.AddMilliseconds(20));
        AssertDueOccurrencesEqual(
            EvaluateUncachedDueOccurrences(afterOnceDisposed, repeatRule.FirstDueUtc.AddMilliseconds(20)),
            atRepeat,
            "固定间隔规则同秒到期");
        Equal(repeatRule.Id, atRepeat.Single().Rule.Id, "固定间隔规则到点 ID");

        // ConfirmDisplayed 使门控立即失效，下一周期（09:05）之前不会重扫。
        var repeatKey = ReminderOccurrenceKey.Create(repeatRule, repeatRule.FirstDueUtc).ToString();
        var afterRepeatDisposed = afterOnceDisposed with
        {
            ReminderStates = new Dictionary<string, ReminderRuleState>(afterOnceDisposed.ReminderStates, StringComparer.OrdinalIgnoreCase)
            {
                [repeatRule.Id] = new(repeatRule.Id, repeatRule.FirstDueUtc, repeatKey, repeatKey)
            }
        };
        scheduler.ConfirmDisplayed(new NoteReminderSource(note), repeatRule.Id, repeatRule.FirstDueUtc);
        scheduler.Synchronize(afterOnceDisposed, afterRepeatDisposed, repeatRule.FirstDueUtc.AddSeconds(1));
        Equal(0, scheduler.GetDueOccurrences(afterRepeatDisposed, repeatRule.FirstDueUtc.AddSeconds(2)).Count, "确认固定间隔后空闲");

        // 09:03:00 触发倒计时相对规则。
        var relativeDueUtc = countdown.TargetUtc.AddMinutes(-relativeRule.OffsetMinutesBefore);
        var latestBeforeRelative = latestCalls;
        Equal(0, scheduler.GetDueOccurrences(afterRepeatDisposed, relativeDueUtc.AddMilliseconds(-250)).Count, "相对规则到期前 250ms");
        Equal(latestBeforeRelative, latestCalls, "相对规则到期前不重扫日历");
        var atRelative = scheduler.GetDueOccurrences(afterRepeatDisposed, relativeDueUtc.AddMilliseconds(20));
        AssertDueOccurrencesEqual(
            EvaluateUncachedDueOccurrences(afterRepeatDisposed, relativeDueUtc.AddMilliseconds(20)),
            atRelative,
            "倒计时相对规则同秒到期");
        Equal(relativeRule.Id, atRelative.Single().Rule.Id, "倒计时相对规则到点 ID");

        // 系统时钟回拨：回到 09:01:00（小于 ValidFromInclusiveUtc），门控必须立即重算，不再返回 09:03 的相对提醒。
        var jumpedBackUtc = baseUtc.AddMinutes(3); // 09:01:00
        var afterJumpBack = scheduler.GetDueOccurrences(afterRepeatDisposed, jumpedBackUtc);
        AssertDueOccurrencesEqual(EvaluateUncachedDueOccurrences(afterRepeatDisposed, jumpedBackUtc), afterJumpBack, "时钟回拨至相对规则之前");
        Equal(0, afterJumpBack.Count, "时钟回拨后不再误报未到达的相对提醒");

        // 回拨后继续正常推进，到达 09:04:00 时两条规则（相对 09:03 与日历 09:04）都准确命中。
        var dailyFirstUtc = new DateTimeOffset(2032, 3, 1, 1, 4, 0, TimeSpan.Zero);
        var atDaily = scheduler.GetDueOccurrences(afterRepeatDisposed, dailyFirstUtc.AddMilliseconds(20));
        AssertDueOccurrencesEqual(
            EvaluateUncachedDueOccurrences(afterRepeatDisposed, dailyFirstUtc.AddMilliseconds(20)),
            atDaily,
            "回拨后推进至日历规则到期");
        SequenceEqual(
            new[] { relativeRule.Id, dailyCalendar.Id },
            atDaily.Select(static item => item.Rule.Id).ToArray(),
            "回拨后再推进命中相对与日历规则");

        // 长时间停顿 / 睡眠恢复（跳过 10 天至 2032-03-11 09:05）：每条规则只合并返回最新错过 occurrence。
        var afterLongSleepUtc = new DateTimeOffset(2032, 3, 11, 1, 5, 0, TimeSpan.Zero);
        var afterSleepDue = scheduler.GetDueOccurrences(afterRepeatDisposed, afterLongSleepUtc);
        AssertDueOccurrencesEqual(
            EvaluateUncachedDueOccurrences(afterRepeatDisposed, afterLongSleepUtc),
            afterSleepDue,
            "睡眠恢复十天后合并补发");
        Equal(
            new DateTimeOffset(2032, 3, 11, 1, 4, 0, TimeSpan.Zero),
            afterSleepDue.Single(item => item.Rule.Id == dailyCalendar.Id).ScheduledUtc,
            "日历规则只返回最新错过 occurrence");
        Equal(
            new DateTimeOffset(2032, 3, 11, 1, 5, 0, TimeSpan.Zero),
            afterSleepDue.Single(item => item.Rule.Id == repeatRule.Id).ScheduledUtc,
            "固定间隔规则只返回最新错过 occurrence");

        // 未处置已送达 occurrence 在时钟回拨到其计划时刻之前时隐藏，时间重新到达时必须立即重现。
        var deliveredCalendarUtc = new DateTimeOffset(2032, 3, 11, 1, 4, 0, TimeSpan.Zero);
        var deliveredCalendarKey = ReminderOccurrenceKey.Create(dailyCalendar, deliveredCalendarUtc).ToString();
        var unresolvedCalendarOnly = CountdownSettings.Empty with
        {
            Notes = [note with { ReminderRules = [dailyCalendar] }],
            ReminderStates = new Dictionary<string, ReminderRuleState>(StringComparer.OrdinalIgnoreCase)
            {
                [dailyCalendar.Id] = new(dailyCalendar.Id, deliveredCalendarUtc, deliveredCalendarKey, null)
            }
        };
        var beforeDeliveredUtc = deliveredCalendarUtc.AddMinutes(-10);
        Equal(0, scheduler.GetDueOccurrences(unresolvedCalendarOnly, beforeDeliveredUtc).Count, "回拨至已送达未处置时刻之前暂不出现");
        var latestBeforeUnresolved = latestCalls;
        Equal(0, scheduler.GetDueOccurrences(unresolvedCalendarOnly, deliveredCalendarUtc.AddTicks(-1)).Count, "已送达未处置时刻前 1 tick 门控命中");
        Equal(latestBeforeUnresolved, latestCalls, "回拨后等待已送达未处置时刻不重扫日历");
        var reappeared = scheduler.GetDueOccurrences(unresolvedCalendarOnly, deliveredCalendarUtc);
        AssertDueOccurrencesEqual(
            EvaluateUncachedDueOccurrences(unresolvedCalendarOnly, deliveredCalendarUtc),
            reappeared,
            "重新到达已送达未处置时刻立即出现");
        Equal(deliveredCalendarUtc, reappeared.Single().ScheduledUtc, "重新出现的未处置 occurrence 时刻");

        // 空规则集合稳定命中空门控（NextCheckAtUtc == null），修改设置后立即重算。
        var emptySettings = CountdownSettings.Empty;
        Equal(0, scheduler.GetDueOccurrences(emptySettings, baseUtc).Count, "空规则初次扫描");
        Equal(0, scheduler.GetDueOccurrences(emptySettings, baseUtc.AddYears(5)).Count, "空规则推进五年仍为空");
        var addedFuture = emptySettings with
        {
            Notes = [note with { ReminderRules = [onceRule] }]
        };
        Equal(1, scheduler.GetDueOccurrences(addedFuture, onceRule.ScheduledUtc).Count, "更换设置实例后立即重算");

        // 单参自定义日历委托构造保留失败闭锁与每次调用语义，不静默绕过自定义委托。
        var customCalls = 0;
        var customScheduler = new ReminderScheduler((rule, afterUtc, atOrBeforeUtc) =>
        {
            customCalls++;
            return CalendarOccurrenceCalculator.GetLatestOccurrenceUtc(rule, afterUtc, atOrBeforeUtc);
        });
        var singleCalSettings = CountdownSettings.Empty with
        {
            Notes = [note with { ReminderRules = [dailyCalendar] }]
        };
        _ = customScheduler.GetDueOccurrences(singleCalSettings, baseUtc);
        _ = customScheduler.GetDueOccurrences(singleCalSettings, baseUtc.AddSeconds(1));
        Equal(2, customCalls, "单参自定义日历委托构造不绕过调用方委托");
    }

    private static void VerifyReminderDueScanMatchesUncachedOracle()
    {
        WithTemporaryDirectory(directory =>
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var baseUtc = new DateTimeOffset(2032, 1, 30, 0, 58, 0, TimeSpan.Zero); // 北京时间 2032-01-30 08:58:00（闰年）
            var clock = new SettableClock(baseUtc);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));

            IReadOnlyList<DueReminderOccurrence> AssertDueMatchesOracle(DateTimeOffset atUtc, string step)
            {
                var actual = workspace.GetDueReminderOccurrences(atUtc);
                var diskSettings = new SettingsStore(clock: new FixedClock(atUtc)).Load(settingsPath).Settings;
                var expected = EvaluateUncachedDueOccurrences(diskSettings, atUtc);
                AssertDueOccurrencesEqual(expected, actual, step);

                var expectedNotes = expected
                    .Where(static item => item.Source is NoteReminderSource)
                    .Select(static item => ((NoteReminderSource)item.Source).Note.Id)
                    .ToArray();
                var actualNotes = workspace.GetDueReminders(atUtc)
                    .Select(static item => item.Id)
                    .ToArray();
                SequenceEqual(expectedNotes, actualNotes, $"{step} - GetDueReminders 便签 ID 顺序");
                return actual;
            }

            // 构造覆盖四类规则（一次性、固定间隔、倒计时相对、四频率日历）与两类来源的组合。
            var noteOnce = new AbsoluteOnceReminderRule("eq-once", baseUtc.AddMinutes(1)); // 01-30 08:59:00
            var noteRepeat = new FixedIntervalReminderRule("eq-repeat", baseUtc.AddMinutes(2), new ReminderInterval(10)); // 09:00, 09:10...
            var noteWeekly = new CalendarReminderRule(
                "eq-cal-weekly",
                CalendarFrequency.Weekly,
                1,
                new DateOnly(2032, 1, 30),
                new TimeOnly(9, 3), // 01-30 周五 09:03 -> 01:03Z
                new WeeklyCalendarSelector([DayOfWeek.Monday, DayOfWeek.Friday]));
            var noteMonthly31 = new CalendarReminderRule(
                "eq-cal-month31",
                CalendarFrequency.Monthly,
                1,
                new DateOnly(2032, 1, 30),
                new TimeOnly(9, 4), // 01-31 09:04，跳过二月，03-31 09:04
                new MonthlyCalendarSelector(31, false));

            var countdownRelative = new CountdownRelativeReminderRule("eq-relative", 30); // target 09:32 -> 09:02:00
            var countdownDaily = new CalendarReminderRule(
                "eq-cal-daily",
                CalendarFrequency.Daily,
                2,
                new DateOnly(2032, 1, 30),
                new TimeOnly(9, 5), // 01-30 09:05, 02-01 09:05...
                new DailyCalendarSelector());
            var countdownMonthLast = new CalendarReminderRule(
                "eq-cal-month-last",
                CalendarFrequency.Monthly,
                1,
                new DateOnly(2032, 1, 30),
                new TimeOnly(9, 6), // 01-31, 02-29(闰), 03-31
                new MonthlyCalendarSelector(null, true));
            var countdownYearlyLeap = new CalendarReminderRule(
                "eq-cal-yearly-leap",
                CalendarFrequency.Yearly,
                1,
                new DateOnly(2032, 1, 30),
                new TimeOnly(9, 7), // 2032-02-29 09:07, 2036-02-29 09:07
                new YearlyCalendarSelector(2, 29, false));

            Applied(
                workspace,
                new SaveNoteChange(
                    null,
                    "等价验证便签",
                    new DateTime(2032, 1, 30),
                    false,
                    [],
                    [noteOnce, noteRepeat, noteWeekly, noteMonthly31]),
                "保存四规则便签");
            Applied(
                workspace,
                new SaveCountdownChange(
                    null,
                    "等价验证倒计时",
                    baseUtc.AddMinutes(34), // 09:32:00
                    [],
                    [countdownRelative, countdownDaily, countdownMonthLast, countdownYearlyLeap]),
                "保存四规则倒计时");

            var noteId = workspace.Snapshot.Settings.Notes.Single().Id;
            var countdownId = workspace.Snapshot.Settings.Countdowns.Single().Id;

            // 空闲窗口内连续 250ms 推进：复用空集合且与无缓存基准逐项一致。
            var idleFirst = AssertDueMatchesOracle(baseUtc, "初始空闲");
            var idleNotesFirst = workspace.GetDueReminders(baseUtc);
            var idleSecond = AssertDueMatchesOracle(baseUtc.AddMilliseconds(250), "推进 250ms 空闲");
            var idleNotesSecond = workspace.GetDueReminders(baseUtc.AddMilliseconds(250));
            Equal(true, ReferenceEquals(idleFirst, idleSecond), "空闲门控复用空发生项集合");
            Equal(true, ReferenceEquals(idleNotesFirst, idleNotesSecond), "空闲门控复用空便签集合");
            RejectsWrite(() => ((IList<DueReminderOccurrence>)idleFirst).Clear(), "空闲空发生项集合只读");

            // 逐 250ms 推进穿过 08:59 (once)、09:00 (repeat)、09:02 (relative)、09:03 (weekly)、09:05 (daily)。
            AssertDueMatchesOracle(noteOnce.ScheduledUtc.AddTicks(-1), "once 到期前 1 tick");
            var atOnce = AssertDueMatchesOracle(noteOnce.ScheduledUtc.AddMilliseconds(20), "once 同秒到期");
            var atOnceRepeatRead = AssertDueMatchesOracle(noteOnce.ScheduledUtc.AddMilliseconds(270), "once 待确认窗口复用");
            Equal(true, ReferenceEquals(atOnce, atOnceRepeatRead), "待处理窗口命中门控复用冻结发生项");
            RejectsWrite(() => ((IList<DueReminderOccurrence>)atOnce).Clear(), "非空冻结发生项只读");

            // 确认送达 once，并做亚秒级稍后提醒（08:59:00.530 + 10 分钟 = 09:09:00.530）。
            clock.UtcNow = noteOnce.ScheduledUtc.AddMilliseconds(530);
            Equal(true, workspace.ConfirmReminderDisplayed(ReminderSourceKind.Note, noteId, noteOnce.Id, noteOnce.ScheduledUtc).Succeeded, "确认 once 送达");
            AssertDueMatchesOracle(clock.UtcNow, "确认 once 送达后未处置仍保留");
            Equal(
                true,
                workspace.SnoozeReminder(ReminderSourceKind.Note, noteId, noteOnce.Id, noteOnce.ScheduledUtc, ReminderSnoozeOption.TenMinutes, null).Succeeded,
                "亚秒级稍后 once 十分钟");
            var snoozeUntilUtc = clock.UtcNow.AddMinutes(10);
            AssertDueMatchesOracle(clock.UtcNow, "稍后后立即抑制 once");
            AssertDueMatchesOracle(baseUtc.AddMinutes(-2), "稍后期间时钟回拨至原计划时刻之前");
            AssertDueMatchesOracle(snoozeUntilUtc.AddTicks(-1), "亚秒级稍后到期前 1 tick");
            var atSnoozeExpiry = AssertDueMatchesOracle(snoozeUntilUtc, "亚秒级稍后精确到点立即出现");
            Equal(true, atSnoozeExpiry.Any(item => item.Rule.Id == noteOnce.Id && item.ScheduledUtc == noteOnce.ScheduledUtc), "亚秒级稍后原 occurrence 恢复");
            Equal(true, workspace.AcknowledgeReminder(ReminderSourceKind.Note, noteId, noteOnce.Id, noteOnce.ScheduledUtc).Succeeded, "知道了 once");
            AssertDueMatchesOracle(snoozeUntilUtc, "知道了 once 后立即移除");

            // 确认并处置已到点的 repeat、relative、weekly、daily；同时验证倒计时目标前移/后移与已送达旧 occurrence 共存。
            var dueAtSnooze = AssertDueMatchesOracle(snoozeUntilUtc, "09:09 时的到期批次");
            var relativeDue = dueAtSnooze.Single(item => item.Rule.Id == countdownRelative.Id);
            var weeklyDue = dueAtSnooze.Single(item => item.Rule.Id == noteWeekly.Id);
            var dailyDue = dueAtSnooze.Single(item => item.Rule.Id == countdownDaily.Id);
            var repeatDue = dueAtSnooze.Single(item => item.Rule.Id == noteRepeat.Id);

            // 验证冻结的周日历规则内部 Weekdays 仍不可写污染缓存。
            RejectsWrite(
                () => ((IList<DayOfWeek>)((WeeklyCalendarSelector)((CalendarReminderRule)weeklyDue.Rule).Selector).Weekdays)[0] = DayOfWeek.Sunday,
                "冻结周日历发生项 Weekdays 只读");

            Equal(true, workspace.ConfirmReminderDisplayed(ReminderSourceKind.Countdown, countdownId, countdownRelative.Id, relativeDue.ScheduledUtc).Succeeded, "送达倒计时相对提醒");
            Equal(true, workspace.ConfirmReminderDisplayed(ReminderSourceKind.Note, noteId, noteWeekly.Id, weeklyDue.ScheduledUtc).Succeeded, "送达周日历提醒");
            Equal(true, workspace.ConfirmReminderDisplayed(ReminderSourceKind.Countdown, countdownId, countdownDaily.Id, dailyDue.ScheduledUtc).Succeeded, "送达两日日历提醒");
            Equal(true, workspace.ConfirmReminderDisplayed(ReminderSourceKind.Note, noteId, noteRepeat.Id, repeatDue.ScheduledUtc).Succeeded, "送达固定间隔提醒");

            // 已送达未处置的相对提醒在倒计时目标后移时仍保留，处置后重算新目标派生时刻。
            var currentCountdown = workspace.Snapshot.Settings.Countdowns.Single();
            var movedTargetUtc = baseUtc.AddMinutes(50); // 09:48 -> 新派生 09:18
            clock.UtcNow = snoozeUntilUtc;
            Applied(
                workspace,
                new SaveCountdownChange(currentCountdown.Id, currentCountdown.Name, movedTargetUtc, currentCountdown.TagIds, currentCountdown.ReminderRules),
                "目标后移保留已送达旧相对提醒");
            AssertDueMatchesOracle(snoozeUntilUtc, "目标后移后旧未处置相对提醒仍在");
            Equal(
                true,
                workspace.AcknowledgeReminders(
                    [
                        new ReminderAcknowledgementRequest(ReminderSourceKind.Countdown, countdownId, countdownRelative.Id, relativeDue.ScheduledUtc),
                        new ReminderAcknowledgementRequest(ReminderSourceKind.Note, noteId, noteWeekly.Id, weeklyDue.ScheduledUtc),
                        new ReminderAcknowledgementRequest(ReminderSourceKind.Countdown, countdownId, countdownDaily.Id, dailyDue.ScheduledUtc),
                        new ReminderAcknowledgementRequest(ReminderSourceKind.Note, noteId, noteRepeat.Id, repeatDue.ScheduledUtc)
                    ]).Succeeded,
                "批量知道了四条提醒");
            AssertDueMatchesOracle(snoozeUntilUtc, "批量知道了后全部清除");

            // 时钟回拨到 08:57（早于所有规则与 HandledThroughUtc），再正常推进回 09:18（新相对时刻）。
            AssertDueMatchesOracle(baseUtc.AddMinutes(-1), "时钟回拨至所有规则之前");
            AssertDueMatchesOracle(baseUtc.AddMinutes(12), "回拨后回到 09:10（repeat 新周期）");
            AssertDueMatchesOracle(movedTargetUtc.AddMinutes(-countdownRelative.OffsetMinutesBefore).AddTicks(-1), "新相对派生时刻前 1 tick");
            var atMovedRelative = AssertDueMatchesOracle(movedTargetUtc.AddMinutes(-countdownRelative.OffsetMinutesBefore), "新相对派生时刻精确到期");
            Equal(true, atMovedRelative.Any(item => item.Rule.Id == countdownRelative.Id), "目标后移后的新相对提醒到期");

            // 长时间停顿 / 睡眠恢复：跳过一个月到达 2032-02-29 09:10（闰年二月末 + 闰日年规则），再跳到 2036-03-01（4 年闰日）。
            var leapDayUtc = new DateTimeOffset(2032, 2, 29, 1, 10, 0, TimeSpan.Zero);
            var atLeapDay = AssertDueMatchesOracle(leapDayUtc, "长时间停顿至闰年 2 月 29 日");
            Equal(
                new DateTimeOffset(2032, 2, 29, 1, 6, 0, TimeSpan.Zero),
                atLeapDay.Single(item => item.Rule.Id == countdownMonthLast.Id).ScheduledUtc,
                "月末规则命中闰年 2 月 29 日");
            Equal(
                new DateTimeOffset(2032, 2, 29, 1, 7, 0, TimeSpan.Zero),
                atLeapDay.Single(item => item.Rule.Id == countdownYearlyLeap.Id).ScheduledUtc,
                "年闰日规则命中 2032-02-29");
            Equal(
                new DateTimeOffset(2032, 1, 31, 1, 4, 0, TimeSpan.Zero),
                atLeapDay.Single(item => item.Rule.Id == noteMonthly31.Id).ScheduledUtc,
                "月 31 日规则跳过 2 月并保留 1 月 31 日最新错过 occurrence");

            var fourYearsLaterUtc = new DateTimeOffset(2036, 3, 1, 2, 0, 0, TimeSpan.Zero);
            var atFourYears = AssertDueMatchesOracle(fourYearsLaterUtc, "四年长停顿合并至最新错过 occurrence");
            Equal(
                new DateTimeOffset(2036, 2, 29, 1, 7, 0, TimeSpan.Zero),
                atFourYears.Single(item => item.Rule.Id == countdownYearlyLeap.Id).ScheduledUtc,
                "四年长停顿后年闰日规则只补发 2036-02-29");

            // 完成便签与重新打开（通过撤销完成）：立即重算且与无缓存基准一致。
            clock.UtcNow = fourYearsLaterUtc;
            Equal(true, workspace.ApplyWithUndo(new SetNoteCompletionChange(noteId, true), WorkspaceUndoSurface.Main).Succeeded, "完成便签推进游标");
            var afterComplete = AssertDueMatchesOracle(fourYearsLaterUtc, "完成便签后立即移除便签全部提醒");
            Equal(false, afterComplete.Any(item => item.SourceKind == ReminderSourceKind.Note), "完成便签后无便签到期提醒");
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Main).Succeeded, "撤销完成重新打开便签");
            AssertDueMatchesOracle(fourYearsLaterUtc, "重新打开便签后不补发历史周期");
            AssertDueMatchesOracle(fourYearsLaterUtc.AddMinutes(10), "重新打开便签后未来周期照常到期");

            // 规则改期、删除便签与撤销删除：门控立即失效重算，与无缓存基准一致。
            var editedDaily = countdownDaily with { LocalTime = new TimeOnly(10, 5) }; // 02:05:00Z，较 fourYearsLaterUtc 晚 5 分钟
            var latestCountdown = workspace.Snapshot.Settings.Countdowns.Single();
            Applied(
                workspace,
                new SaveCountdownChange(
                    latestCountdown.Id,
                    latestCountdown.Name,
                    fourYearsLaterUtc.AddDays(10),
                    latestCountdown.TagIds,
                    [countdownRelative, editedDaily, countdownMonthLast, countdownYearlyLeap]),
                "修改日历规则本地时间");
            AssertDueMatchesOracle(fourYearsLaterUtc, "日历改期后立即重算");
            AssertDueMatchesOracle(fourYearsLaterUtc.AddMinutes(5).AddTicks(-1), "日历改期新时刻前 1 tick");
            var atEditedDaily = AssertDueMatchesOracle(fourYearsLaterUtc.AddMinutes(5), "日历改期新时刻精确到期");
            Equal(true, atEditedDaily.Any(item => item.Rule.Id == editedDaily.Id), "改期后的日历规则立即按新时刻到期");

            Equal(true, workspace.ApplyWithUndo(new DeleteNoteChange(noteId), WorkspaceUndoSurface.Floating).Succeeded, "带撤销删除便签");
            AssertDueMatchesOracle(fourYearsLaterUtc.AddMinutes(10), "删除便签后立即移除其到期提醒");
            Equal(true, workspace.Undo(WorkspaceUndoSurface.Floating).Succeeded, "撤销删除便签");
            AssertDueMatchesOracle(fourYearsLaterUtc.AddMinutes(10), "撤销删除便签后立即恢复其到期提醒");

            // 冷启动：在已落盘、包含多条错过规则的设置文件上新加载 DesktopWorkspace，只补发每条规则最新错过项。
            var coldStartUtc = fourYearsLaterUtc.AddDays(5);
            var coldWorkspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: new FixedClock(coldStartUtc)));
            var coldActual = coldWorkspace.GetDueReminderOccurrences(coldStartUtc);
            var coldExpected = EvaluateUncachedDueOccurrences(
                new SettingsStore(clock: new FixedClock(coldStartUtc)).Load(settingsPath).Settings,
                coldStartUtc);
            AssertDueOccurrencesEqual(coldExpected, coldActual, "冷启动仅补发每条规则最新错过发生项");
            Equal(
                coldActual.Count,
                coldActual.Select(static item => item.Rule.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                "冷启动每条规则最多一条 occurrence");
        });
    }

    private static IReadOnlyList<DueReminderOccurrence> EvaluateUncachedDueOccurrences(
        CountdownSettings settings,
        DateTimeOffset nowUtc)
    {
        var due = new List<DueReminderOccurrence>();
        var sources = settings.Countdowns
            .Select(static countdown => (ReminderSource)new CountdownReminderSource(countdown))
            .Concat(settings.Notes
                .Where(static note => !note.IsCompleted)
                .Select(static note => (ReminderSource)new NoteReminderSource(note)));
        foreach (var source in sources)
        {
            foreach (var rule in source.ReminderRules)
            {
                if (OracleTryGetUnresolved(settings, rule, nowUtc, out var unresolvedScheduledUtc))
                {
                    due.Add(new DueReminderOccurrence(source, rule, unresolvedScheduledUtc));
                    continue;
                }

                if (settings.ReminderStates.TryGetValue(rule.Id, out var snoozeState) &&
                    snoozeState.ActiveSnooze is { } snooze &&
                    nowUtc < snooze.SnoozeUntilUtc)
                {
                    continue;
                }

                switch (rule)
                {
                    case AbsoluteOnceReminderRule once:
                    {
                        var handled = settings.ReminderStates.TryGetValue(once.Id, out var onceState) &&
                                      onceState.HandledThroughUtc is { } handledThroughUtc &&
                                      handledThroughUtc >= once.ScheduledUtc;
                        if (nowUtc >= once.ScheduledUtc && !handled)
                        {
                            due.Add(new DueReminderOccurrence(source, once, once.ScheduledUtc));
                        }

                        break;
                    }
                    case CountdownRelativeReminderRule relative:
                    {
                        var scheduledUtc = ReminderSchedule.GetScheduledUtc(
                            relative,
                            nowUtc,
                            source.CountdownTargetUtc);
                        var handled = settings.ReminderStates.TryGetValue(relative.Id, out var relativeState) &&
                                      relativeState.HandledThroughUtc == scheduledUtc.ToUniversalTime();
                        if (nowUtc >= scheduledUtc && !handled)
                        {
                            due.Add(new DueReminderOccurrence(source, relative, scheduledUtc));
                        }

                        break;
                    }
                    case CalendarReminderRule calendar:
                    {
                        settings.ReminderStates.TryGetValue(calendar.Id, out var calendarState);
                        var scheduledUtc = CalendarOccurrenceCalculator.GetLatestOccurrenceUtc(
                            calendar,
                            calendarState?.HandledThroughUtc,
                            nowUtc);
                        if (scheduledUtc is not null)
                        {
                            due.Add(new DueReminderOccurrence(source, calendar, scheduledUtc.Value));
                        }

                        break;
                    }
                    case FixedIntervalReminderRule repeating:
                    {
                        if (nowUtc < repeating.FirstDueUtc)
                        {
                            break;
                        }

                        var cycle = (long)Math.Floor((nowUtc - repeating.FirstDueUtc).TotalMinutes /
                            repeating.Interval.Minutes) + 1;
                        long lastCycle = 0;
                        if (settings.ReminderStates.TryGetValue(repeating.Id, out var repeatState) &&
                            repeatState.HandledThroughUtc is { } handledThroughUtc &&
                            handledThroughUtc >= repeating.FirstDueUtc)
                        {
                            lastCycle = (handledThroughUtc.Ticks - repeating.FirstDueUtc.Ticks) /
                                TimeSpan.FromMinutes(repeating.Interval.Minutes).Ticks + 1;
                        }

                        if (cycle > lastCycle)
                        {
                            due.Add(new DueReminderOccurrence(
                                source,
                                repeating,
                                ReminderSchedule.GetScheduledUtc(repeating, nowUtc)));
                        }

                        break;
                    }
                }
            }
        }

        return due;
    }

    private static bool OracleTryGetUnresolved(
        CountdownSettings settings,
        ReminderRule rule,
        DateTimeOffset nowUtc,
        out DateTimeOffset scheduledUtc)
    {
        scheduledUtc = default;
        if (!settings.ReminderStates.TryGetValue(rule.Id, out var state) ||
            !ReminderOccurrenceKey.TryParse(state.LastDeliveredOccurrenceKey, out var delivered) ||
            !string.Equals(delivered.RuleId, rule.Id, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (ReminderOccurrenceKey.TryParse(state.LastDispositionOccurrenceKey, out var disposition) &&
            string.Equals(disposition.RuleId, rule.Id, StringComparison.OrdinalIgnoreCase) &&
            disposition.ScheduledUtc >= delivered.ScheduledUtc)
        {
            return false;
        }

        if (nowUtc < delivered.ScheduledUtc)
        {
            return false;
        }

        if (state.ActiveSnooze is { } snooze && nowUtc < snooze.SnoozeUntilUtc)
        {
            return false;
        }

        scheduledUtc = delivered.ScheduledUtc;
        return true;
    }

    private static void AssertDueOccurrencesEqual(
        IReadOnlyList<DueReminderOccurrence> expected,
        IReadOnlyList<DueReminderOccurrence> actual,
        string step)
    {
        Equal(expected.Count, actual.Count, $"{step} - 到期发生项数量");
        for (var index = 0; index < expected.Count; index++)
        {
            var e = expected[index];
            var a = actual[index];
            Equal(e.SourceKind, a.SourceKind, $"{step}[{index}].SourceKind");
            Equal(e.SourceId, a.SourceId, $"{step}[{index}].SourceId");
            Equal(e.Source.DisplayText, a.Source.DisplayText, $"{step}[{index}].Source.DisplayText");
            Equal(e.Rule.Id, a.Rule.Id, $"{step}[{index}].Rule.Id");
            Equal(e.Rule.GetType(), a.Rule.GetType(), $"{step}[{index}].Rule.Type");
            Equal(e.ScheduledUtc, a.ScheduledUtc, $"{step}[{index}].ScheduledUtc");
        }
    }

    // 北京时间 2034-05-06 09:30 保存三条倒计时；投影时刻取 11:30，此时「一小时后」已到期。
    private static DesktopWorkspace FloatingProjectionWorkspace(string directory, DateTimeOffset savedUtc)
    {
        var workspace = DesktopWorkspace.Load(
            Path.Combine(directory, "settings.json"),
            new SettingsStore(clock: new SettableClock(savedUtc)));
        Applied(
            workspace,
            new SavePreferencesChange("Second", 0m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)),
            "设置秒级显示精度");
        Applied(workspace, new SaveCountdownChange(null, "一小时后", savedUtc.AddHours(1), []), "保存一小时后");
        Applied(workspace, new SaveCountdownChange(null, "五天后", savedUtc.AddDays(5), []), "保存五天后");
        Applied(workspace, new SaveCountdownChange(null, "一天后", savedUtc.AddDays(1), []), "保存一天后");
        return workspace;
    }

    private static string DescribeFloatingRows(FloatingCountdownView view) =>
        string.Join(
            " | ",
            view.Rows.Select(row => $"{row.Kind}/{row.Name}/{(row.IsPrimary ? "主" : "次")}/{row.Remaining}"));

    private static void VerifyFloatingCountdownProjectionRowsAndPrimary()
    {
        WithTemporaryDirectory(directory =>
        {
            var savedUtc = new DateTimeOffset(2034, 5, 6, 1, 30, 0, TimeSpan.Zero);
            var nowUtc = savedUtc.AddHours(2);
            var workdayEndUtc = new DateTimeOffset(2034, 5, 6, 10, 0, 0, TimeSpan.Zero);
            var workspace = FloatingProjectionWorkspace(directory, savedUtc);
            var snapshot = workspace.Snapshot;

            var cases = new (string Name, DateTimeOffset? WorkdayEndUtc, bool WorkdayComplete, string Rows, bool Completion)[]
            {
                (
                    "下班前",
                    workdayEndUtc,
                    false,
                    "WorkdayEnd/距离下班/主/0 天 06 小时 30 分钟 00 秒 | " +
                    "Countdown/一天后/次/0 天 22 小时 00 分钟 00 秒 | " +
                    "Countdown/五天后/次/4 天 22 小时 00 分钟 00 秒",
                    false),
                (
                    "下班后收尾",
                    null,
                    true,
                    "Countdown/一天后/次/0 天 22 小时 00 分钟 00 秒 | " +
                    "Countdown/五天后/次/4 天 22 小时 00 分钟 00 秒",
                    true),
                (
                    "非工作日",
                    null,
                    false,
                    "Countdown/一天后/主/0 天 22 小时 00 分钟 00 秒 | " +
                    "Countdown/五天后/次/4 天 22 小时 00 分钟 00 秒",
                    false)
            };
            foreach (var testCase in cases)
            {
                var view = FloatingCountdownProjection.Project(
                    snapshot,
                    nowUtc,
                    testCase.WorkdayEndUtc,
                    testCase.WorkdayComplete);
                Equal(testCase.Rows, DescribeFloatingRows(view), $"{testCase.Name}的悬浮行");
                Equal(testCase.Completion, view.ShowsWorkdayCompletion, $"{testCase.Name}的下班收尾");
                SequenceEqual(
                    new[] { "0 天 22 小时 00 分钟 00 秒", "4 天 22 小时 00 分钟 00 秒" },
                    view.UserRemainingTexts,
                    $"{testCase.Name}的用户倒计时剩余时间");
                Equal<string?>(null, view.EmptyStateText, $"{testCase.Name}的空态");
            }

            var completion = FloatingCountdownProjection.Project(snapshot, nowUtc, null, true);
            Equal("workday-complete:2034-05-06", completion.SignatureEntries[0], "收尾卡的签名条目");
            var allExpired = FloatingCountdownProjection.Project(snapshot, savedUtc.AddDays(6), null, false);
            Equal(0, allExpired.Rows.Count, "全部到期后的悬浮行");
            Equal<string?>("没有未到期的倒计时。", allExpired.EmptyStateText, "全部到期后的空态");
            Equal(false, allExpired.OffersClearFilter, "全部到期后的清除筛选");
        });
    }

    private static void VerifyFloatingCountdownProjectionFilterScopes()
    {
        WithTemporaryDirectory(directory =>
        {
            var savedUtc = new DateTimeOffset(2034, 5, 6, 1, 30, 0, TimeSpan.Zero);
            var nowUtc = savedUtc.AddHours(2);
            var workdayEndUtc = new DateTimeOffset(2034, 5, 6, 10, 0, 0, TimeSpan.Zero);
            var workspace = FloatingProjectionWorkspace(directory, savedUtc);
            var empty = DesktopWorkspaceFilter.Empty;
            const string userRows =
                "Countdown/一天后/主/0 天 22 小时 00 分钟 00 秒 | Countdown/五天后/次/4 天 22 小时 00 分钟 00 秒";

            // 任意筛选约束都让距离下班与下班收尾退出；空态与清除筛选只看倒计时自己的约束。
            var cases = new (string Name, DesktopWorkspaceFilter Filter, string Rows, string? EmptyText, bool ClearFilter)[]
            {
                ("只有便签搜索", empty with { NoteSearch = "便签搜索" }, userRows, null, false),
                ("只有便签状态", empty with { NoteStatus = NoteStatusFilter.Completed }, userRows, null, false),
                ("只看无标签", empty with { UntaggedOnly = true }, userRows, null, false),
                ("选了标签", empty with { SelectedTagIds = new[] { "projection-tag" } }, string.Empty, "没有匹配的倒计时。", true),
                ("只看已到期", empty with { CountdownStatus = CountdownStatusFilter.Expired }, string.Empty, "没有匹配的倒计时。", true)
            };
            foreach (var testCase in cases)
            {
                workspace.ApplyFilter(testCase.Filter);
                var snapshot = workspace.Snapshot;
                var beforeWork = FloatingCountdownProjection.Project(snapshot, nowUtc, workdayEndUtc, false);
                Equal(testCase.Rows, DescribeFloatingRows(beforeWork), $"{testCase.Name}时的悬浮行");
                Equal(testCase.EmptyText, beforeWork.EmptyStateText, $"{testCase.Name}时的空态");
                Equal(testCase.ClearFilter, beforeWork.OffersClearFilter, $"{testCase.Name}时的清除筛选");
                Equal(
                    false,
                    FloatingCountdownProjection.Project(snapshot, nowUtc, null, true).ShowsWorkdayCompletion,
                    $"{testCase.Name}时的下班收尾");
            }

            // 现行两套口径并存：只有便签条件时距离下班已退出，倒计时空态却仍说“没有未到期”、不给清除筛选。
            workspace.ApplyFilter(empty with { NoteSearch = "便签搜索" });
            var noteOnly = FloatingCountdownProjection.Project(workspace.Snapshot, savedUtc.AddDays(6), workdayEndUtc, false);
            Equal(0, noteOnly.Rows.Count, "只有便签条件且用户倒计时全部到期时的悬浮行");
            Equal<string?>("没有未到期的倒计时。", noteOnly.EmptyStateText, "只有便签条件时的倒计时空态");
            Equal(false, noteOnly.OffersClearFilter, "只有便签条件时的清除筛选");
        });
    }

    private static void VerifyFloatingCountdownProjectionKeysAndSignature()
    {
        WithTemporaryDirectory(directory =>
        {
            var savedUtc = new DateTimeOffset(2034, 5, 6, 1, 30, 0, TimeSpan.Zero);
            var nowUtc = savedUtc.AddHours(2);
            var workdayEndUtc = new DateTimeOffset(2034, 5, 6, 10, 0, 0, TimeSpan.Zero);
            var workspace = FloatingProjectionWorkspace(directory, savedUtc);
            // 旧版用 "__workday_end__" 当距离下班的假 ID；同名 ID 的用户倒计时必须仍是普通用户行。
            Applied(
                workspace,
                new SaveCountdownChange("__workday_end__", "同名 ID 的用户倒计时", savedUtc.AddDays(3), []),
                "保存同名 ID 的用户倒计时");
            var view = FloatingCountdownProjection.Project(workspace.Snapshot, nowUtc, workdayEndUtc, false);
            Equal(
                "WorkdayEnd/距离下班/主/0 天 06 小时 30 分钟 00 秒 | " +
                "Countdown/一天后/次/0 天 22 小时 00 分钟 00 秒 | " +
                "Countdown/同名 ID 的用户倒计时/次/2 天 22 小时 00 分钟 00 秒 | " +
                "Countdown/五天后/次/4 天 22 小时 00 分钟 00 秒",
                DescribeFloatingRows(view),
                "同名 ID 用户倒计时的悬浮行");
            Equal(3, view.UserRemainingTexts.Count, "同名 ID 用户倒计时计入用户数量");
            Equal(view.Rows.Count, view.Rows.Select(row => row.Key).Distinct(StringComparer.Ordinal).Count(), "行 Key 唯一");

            // 下一秒只有数字变化：签名条目不变；距离下班出现或消失、收尾卡出现都改签名。
            var nextSecond = FloatingCountdownProjection.Project(workspace.Snapshot, nowUtc.AddSeconds(1), workdayEndUtc, false);
            SequenceEqual(view.SignatureEntries, nextSecond.SignatureEntries, "下一秒的签名条目");
            Equal(
                false,
                view.SignatureEntries.SequenceEqual(
                    FloatingCountdownProjection.Project(workspace.Snapshot, nowUtc, null, false).SignatureEntries),
                "距离下班消失后的签名条目");
            Equal(
                false,
                FloatingCountdownProjection.Project(workspace.Snapshot, nowUtc, null, false).SignatureEntries.SequenceEqual(
                    FloatingCountdownProjection.Project(workspace.Snapshot, nowUtc, null, true).SignatureEntries),
                "下班收尾出现后的签名条目");
        });
    }

    private static void VerifyReminderRulePreviewBuilderAndPlainErrors()
    {
        var nowUtc = new DateTimeOffset(2038, 7, 8, 1, 0, 0, TimeSpan.Zero);
        var targetUtc = nowUtc.AddDays(5);
        var date = new DateTime(2038, 7, 9);

        // 1. Once (including past time so live preview stays informative before save validation)
        var onceBuilt = ReminderRuleEditing.TryBuildPreviewRule(
            new ReminderRuleEditingRequest(
                null,
                ReminderEditingMode.Once,
                date,
                9,
                30,
                ReminderIntervalSelection.ThirtyMinutes,
                string.Empty,
                nowUtc),
            out var onceRule);
        Equal(true, onceBuilt, "一次规则草稿生成预览规则");
        Equal(
            new DateTimeOffset(2038, 7, 9, 1, 30, 0, TimeSpan.Zero),
            ((AbsoluteOnceReminderRule)onceRule!).ScheduledUtc,
            "一次预览规则使用北京时间转 UTC");

        // 2. Fixed interval preset & custom + invalid custom
        var customBuilt = ReminderRuleEditing.TryBuildPreviewRule(
            new ReminderRuleEditingRequest(
                null,
                ReminderEditingMode.Repeating,
                date,
                10,
                15,
                ReminderIntervalSelection.Custom,
                "45",
                nowUtc),
            out var customRule);
        Equal(true, customBuilt, "固定间隔自定义分钟生成预览规则");
        Equal(45, ((FixedIntervalReminderRule)customRule!).Interval.Minutes, "固定间隔自定义预览分钟数");
        Equal(
            false,
            ReminderRuleEditing.TryBuildPreviewRule(
                new ReminderRuleEditingRequest(
                    null,
                    ReminderEditingMode.Repeating,
                    date,
                    10,
                    15,
                    ReminderIntervalSelection.Custom,
                    "0",
                    nowUtc),
                out _),
            "非法自定义间隔不生成预览规则");

        // 3. Countdown relative valid & invalid
        var relativeBuilt = ReminderRuleEditing.TryBuildPreviewRule(
            new ReminderRuleEditingRequest(
                null,
                ReminderEditingMode.CountdownRelative,
                null,
                -1,
                -1,
                ReminderIntervalSelection.ThirtyMinutes,
                string.Empty,
                nowUtc,
                targetUtc,
                "15"),
            out var relativeRule);
        Equal(true, relativeBuilt, "倒计时相对草稿生成预览规则");
        Equal(15, ((CountdownRelativeReminderRule)relativeRule!).OffsetMinutesBefore, "倒计时相对预览提前分钟");
        Equal(
            false,
            ReminderRuleEditing.TryBuildPreviewRule(
                new ReminderRuleEditingRequest(
                    null,
                    ReminderEditingMode.CountdownRelative,
                    null,
                    -1,
                    -1,
                    ReminderIntervalSelection.ThirtyMinutes,
                    string.Empty,
                    nowUtc,
                    null,
                    "15"),
                out _),
            "缺少倒计时目标时不生成相对预览规则");
        Equal(
            false,
            ReminderRuleEditing.TryBuildPreviewRule(
                new ReminderRuleEditingRequest(
                    null,
                    ReminderEditingMode.CountdownRelative,
                    null,
                    -1,
                    -1,
                    ReminderIntervalSelection.ThirtyMinutes,
                    string.Empty,
                    nowUtc,
                    targetUtc,
                    "5256001"),
                out _),
            "越界提前分钟不生成相对预览规则");

        // 4. Calendar Daily / Weekly (normalized weekday order) / Monthly / Yearly + invalid cases
        var weeklyBuilt = ReminderRuleEditing.TryBuildPreviewRule(
            new ReminderRuleEditingRequest(
                null,
                ReminderEditingMode.Calendar,
                date,
                9,
                0,
                ReminderIntervalSelection.ThirtyMinutes,
                string.Empty,
                nowUtc,
                CalendarFrequency: CalendarFrequency.Weekly,
                CalendarInterval: "1",
                CalendarWeekdays: [DayOfWeek.Thursday, DayOfWeek.Monday]),
            out var weeklyRule);
        Equal(true, weeklyBuilt, "按周日历草稿生成预览规则");
        var weeklyCalendar = (CalendarReminderRule)weeklyRule!;
        Equal(CalendarFrequency.Weekly, weeklyCalendar.Frequency, "按周预览频率");
        Equal(1, weeklyCalendar.Interval, "按周预览周期数");
        Equal(new TimeOnly(9, 0), weeklyCalendar.LocalTime, "按周预览时刻");
        SequenceEqual(
            new[] { DayOfWeek.Monday, DayOfWeek.Thursday },
            ((WeeklyCalendarSelector)weeklyCalendar.Selector).Weekdays,
            "按周预览星期顺序按周一到周日规范化");

        var yearlyLastBuilt = ReminderRuleEditing.TryBuildPreviewRule(
            new ReminderRuleEditingRequest(
                null,
                ReminderEditingMode.Calendar,
                date,
                8,
                45,
                ReminderIntervalSelection.ThirtyMinutes,
                string.Empty,
                nowUtc,
                CalendarFrequency: CalendarFrequency.Yearly,
                CalendarInterval: "2",
                CalendarMonth: "2",
                CalendarDay: "1",
                CalendarLastDay: true),
            out var yearlyRule);
        Equal(true, yearlyLastBuilt, "按年最后一天草稿生成预览规则");
        var yearlyCalendar = (CalendarReminderRule)yearlyRule!;
        Equal(2, ((YearlyCalendarSelector)yearlyCalendar.Selector).Month, "按年预览月份");
        Equal(true, ((YearlyCalendarSelector)yearlyCalendar.Selector).LastDay, "按年预览最后一天");

        Equal(
            false,
            ReminderRuleEditing.TryBuildPreviewRule(
                new ReminderRuleEditingRequest(
                    null,
                    ReminderEditingMode.Calendar,
                    date,
                    9,
                    0,
                    ReminderIntervalSelection.ThirtyMinutes,
                    string.Empty,
                    nowUtc,
                    CalendarFrequency: CalendarFrequency.Weekly,
                    CalendarInterval: "1",
                    CalendarWeekdays: []),
                out _),
            "按周未选星期不生成预览规则");
        Equal(
            false,
            ReminderRuleEditing.TryBuildPreviewRule(
                new ReminderRuleEditingRequest(
                    null,
                    ReminderEditingMode.Calendar,
                    date,
                    9,
                    0,
                    ReminderIntervalSelection.ThirtyMinutes,
                    string.Empty,
                    nowUtc,
                    CalendarFrequency: CalendarFrequency.Daily,
                    CalendarInterval: "0"),
                out _),
            "每隔几个周期为 0 不生成预览规则");

        // 5. Everyday Chinese validation error strings without jargon terms (and failed saves do not consume GUIDs)
        var singleGuid = Guid.Parse("77777777-0323-0000-0000-000000000000");
        var editing = new ReminderRuleEditing(new FixedGuidSource(singleGuid));
        var badInterval = editing.SaveRule(
            [],
            new ReminderRuleEditingRequest(
                null,
                ReminderEditingMode.Calendar,
                date,
                9,
                0,
                ReminderIntervalSelection.ThirtyMinutes,
                string.Empty,
                nowUtc,
                CalendarFrequency: CalendarFrequency.Daily,
                CalendarInterval: "0"));
        Equal(false, badInterval.Succeeded, "非法周期数被拒绝");
        Equal(ReminderRuleEditingErrorTarget.CalendarInterval, badInterval.ErrorTarget, "非法周期数错误目标");
        Equal("每隔几个周期必须是 1 到 999。", badInterval.Error, "非法周期数错误改用日常说法");

        var badFrequency = editing.SaveRule(
            [],
            new ReminderRuleEditingRequest(
                null,
                ReminderEditingMode.Calendar,
                date,
                9,
                0,
                ReminderIntervalSelection.ThirtyMinutes,
                string.Empty,
                nowUtc,
                CalendarFrequency: (CalendarFrequency)99,
                CalendarInterval: "1"));
        Equal(false, badFrequency.Succeeded, "不支持的重复周期被拒绝");
        Equal(ReminderRuleEditingErrorTarget.CalendarSelector, badFrequency.ErrorTarget, "不支持的重复周期错误目标");
        Equal("请选择支持的重复周期。", badFrequency.Error, "不支持的重复周期错误改用日常说法");

        var savedAfterFailures = editing.SaveRule(
            [],
            new ReminderRuleEditingRequest(
                null,
                ReminderEditingMode.Calendar,
                date,
                9,
                0,
                ReminderIntervalSelection.ThirtyMinutes,
                string.Empty,
                nowUtc,
                CalendarFrequency: CalendarFrequency.Daily,
                CalendarInterval: "1"));
        Equal(true, savedAfterFailures.Succeeded, "校验失败不消耗 GuidSource，随后保存成功");
        Equal(singleGuid.ToString("N"), savedAfterFailures.Rules.Single().Id, "失败后首次成功保存拿到首个规则 ID");
    }

    private static void VerifyExternalSettingsFixture(string settingsPath)
    {
        var fullPath = Path.GetFullPath(settingsPath);
        var original = File.ReadAllBytes(fullPath);
        var store = new SettingsStore(new FixedGuidSource(Guid.Parse("11111111-2222-3333-4444-555555555555")));
        var loaded = store.Load(fullPath);
        var canonical = store.Serialize(loaded.Settings);
        var reloaded = SettingsContract.Deserialize(canonical);
        Equal(canonical, store.Serialize(reloaded.Settings), "外部 fixture canonical round-trip");
        Equal(true, original.AsSpan().SequenceEqual(File.ReadAllBytes(fullPath)), "外部 fixture 字节");
    }

    private static bool HasUtf8Bom(ReadOnlySpan<byte> content)
    {
        return content.Length >= 3
            && content[0] == 0xEF
            && content[1] == 0xBB
            && content[2] == 0xBF;
    }

    private static void WithTemporaryDirectory(Action<string> action)
    {
        var directory = Path.Combine(
            AppContext.BaseDirectory,
            "verification-temp",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            action(directory);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static void Run(
        ICollection<VerificationResult> results,
        string name,
        Action verification)
    {
        try
        {
            verification();
            results.Add(new VerificationResult(name, true, null));
        }
        catch (Exception exception)
        {
            results.Add(new VerificationResult(name, false, exception.Message));
        }
    }

    private static void Equal<T>(T expected, T actual, string subject)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new VerificationException(
                $"{subject}不匹配；期望 {Format(expected)}，实际 {Format(actual)}。");
        }
    }

    private static void SequenceEqual<T>(
        IReadOnlyList<T> expected,
        IReadOnlyList<T> actual,
        string subject)
    {
        if (!expected.SequenceEqual(actual))
        {
            throw new VerificationException(
                $"{subject}不匹配；期望 [{string.Join(",", expected)}]，实际 [{string.Join(",", actual)}]。");
        }
    }

    private static TException Throws<TException>(Action action, string subject)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException exception)
        {
            return exception;
        }
        catch (Exception exception)
        {
            throw new VerificationException(
                $"{subject} 抛出了 {exception.GetType().Name}，期望 {typeof(TException).Name}。");
        }

        throw new VerificationException($"{subject} 未拒绝非法设置。");
    }

    private static Exception ThrowsAny<TFirst, TSecond>(Action action, string subject)
        where TFirst : Exception
        where TSecond : Exception
    {
        try
        {
            action();
        }
        catch (TFirst exception)
        {
            return exception;
        }
        catch (TSecond exception)
        {
            return exception;
        }
        catch (Exception exception)
        {
            throw new VerificationException(
                $"{subject} 抛出了 {exception.GetType().Name}，期望 {typeof(TFirst).Name} 或 {typeof(TSecond).Name}。");
        }

        throw new VerificationException($"{subject} 未触发预期失败。");
    }

    private static DesktopWorkspaceChangeResult Applied(
        DesktopWorkspace workspace,
        DesktopWorkspaceChange change,
        string subject)
    {
        var result = workspace.Apply(change);
        if (!result.Succeeded)
        {
            throw new VerificationException($"{subject}失败：{result.Error}");
        }

        return result;
    }

    private static void RejectsWrite(Action write, string subject)
    {
        try
        {
            write();
        }
        catch (NotSupportedException)
        {
            return;
        }

        throw new VerificationException($"{subject}允许写入。");
    }

    private static string Format<T>(T value)
    {
        return value?.ToString() ?? "<null>";
    }
}

internal sealed record VerificationResult(string Name, bool Success, string? Error);

internal sealed record ExpectedCountdown(
    string Id,
    string Name,
    string TargetUtc,
    IReadOnlyList<string> TagIds);

internal sealed record ExpectedPreferences(
    string DisplayPrecision,
    decimal MonthlySalary,
    string WorkStart,
    string WorkEnd);

internal sealed class FixedGuidSource : IGuidSource
{
    private readonly Guid _value;

    public FixedGuidSource(Guid value)
    {
        _value = value;
    }

    public Guid NewGuid() => _value;
}

internal sealed class FixedClock : IClock
{
    public FixedClock(DateTimeOffset utcNow)
    {
        UtcNow = utcNow;
    }

    public DateTimeOffset UtcNow { get; }
}

internal sealed class CountingClock : IClock
{
    private readonly DateTimeOffset _utcNow;

    public CountingClock(DateTimeOffset utcNow)
    {
        _utcNow = utcNow;
    }

    public int ReadCount { get; private set; }

    public DateTimeOffset UtcNow
    {
        get
        {
            ReadCount++;
            return _utcNow;
        }
    }
}

internal sealed class SettableClock : IClock
{
    public SettableClock(DateTimeOffset utcNow)
    {
        UtcNow = utcNow;
    }

    public DateTimeOffset UtcNow { get; set; }
}

internal sealed class SettableCountingClock : IClock
{
    private DateTimeOffset _utcNow;

    public SettableCountingClock(DateTimeOffset utcNow)
    {
        _utcNow = utcNow;
    }

    public int ReadCount { get; private set; }

    public DateTimeOffset UtcNow
    {
        get
        {
            ReadCount++;
            return _utcNow;
        }
        set => _utcNow = value;
    }
}

internal sealed class ReadbackFailingSettingsFileOperations : ISettingsFileOperations
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private readonly string _settingsPath;
    private bool _mainWasReplaced;

    public ReadbackFailingSettingsFileOperations(string settingsPath)
    {
        _settingsPath = Path.GetFullPath(settingsPath);
    }

    public bool ReadbackFailureInjected { get; private set; }

    public SettingsPathState GetPathState(string path) => GetTestPathState(path);

    public bool FileExists(string path) => File.Exists(path);

    public string ReadUtf8Text(string path)
    {
        if (_mainWasReplaced &&
            !ReadbackFailureInjected &&
            string.Equals(Path.GetFullPath(path), _settingsPath, StringComparison.OrdinalIgnoreCase))
        {
            ReadbackFailureInjected = true;
            throw new IOException("Injected recovery readback failure.");
        }

        return File.ReadAllText(path, Utf8NoBom);
    }

    public byte[] ReadFileBytes(string path) => File.ReadAllBytes(path);

    public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);

    public void WriteUtf8NoBomText(string path, string content) =>
        File.WriteAllText(path, content, Utf8NoBom);

    public void CopyFile(string sourcePath, string destinationPath, bool overwrite) =>
        File.Copy(sourcePath, destinationPath, overwrite);

    public void MoveFile(string sourcePath, string destinationPath, bool overwrite) =>
        File.Move(sourcePath, destinationPath, overwrite);

    public void ReplaceFile(
        string sourcePath,
        string destinationPath,
        string? backupPath,
        bool ignoreMetadataErrors)
    {
        SettingsFileReplace.Replace(
            sourcePath,
            destinationPath,
            backupPath,
            ignoreMetadataErrors);
        if (string.Equals(Path.GetFullPath(destinationPath), _settingsPath, StringComparison.OrdinalIgnoreCase) &&
            backupPath is not null &&
            backupPath.Contains(".recovery-rollback-", StringComparison.Ordinal))
        {
            _mainWasReplaced = true;
        }
    }

    public void DeleteFile(string path) => File.Delete(path);

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public void WriteNewFileAndFlush(string path, ReadOnlySpan<byte> content)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(content);
        stream.Flush(flushToDisk: true);
    }

    private static SettingsPathState GetTestPathState(string path) =>
        File.Exists(path)
            ? SettingsPathState.RegularFile
            : Directory.Exists(path)
                ? SettingsPathState.Occupied
                : SettingsPathState.Absent;
}

internal sealed class SaveRollbackFailingSettingsFileOperations : ISettingsFileOperations
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private readonly string _settingsPath;
    private readonly string _backupTwoPath;

    public SaveRollbackFailingSettingsFileOperations(string settingsPath, string backupTwoPath)
    {
        _settingsPath = Path.GetFullPath(settingsPath);
        _backupTwoPath = Path.GetFullPath(backupTwoPath);
    }

    public bool CommitFailureInjected { get; private set; }

    public bool RollbackFailureInjected { get; private set; }

    public SettingsPathState GetPathState(string path) => GetTestPathState(path);

    public bool FileExists(string path) => File.Exists(path);

    public string ReadUtf8Text(string path) => File.ReadAllText(path, Utf8NoBom);

    public byte[] ReadFileBytes(string path) => File.ReadAllBytes(path);

    public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);

    public void WriteUtf8NoBomText(string path, string content) =>
        File.WriteAllText(path, content, Utf8NoBom);

    public void CopyFile(string sourcePath, string destinationPath, bool overwrite) =>
        File.Copy(sourcePath, destinationPath, overwrite);

    public void MoveFile(string sourcePath, string destinationPath, bool overwrite) =>
        File.Move(sourcePath, destinationPath, overwrite);

    public void ReplaceFile(
        string sourcePath,
        string destinationPath,
        string? backupPath,
        bool ignoreMetadataErrors)
    {
        var fullSourcePath = Path.GetFullPath(sourcePath);
        var fullDestinationPath = Path.GetFullPath(destinationPath);
        if (!CommitFailureInjected &&
            string.Equals(fullDestinationPath, _settingsPath, StringComparison.OrdinalIgnoreCase))
        {
            CommitFailureInjected = true;
            throw new IOException("Injected main settings commit failure.");
        }

        if (CommitFailureInjected &&
            !RollbackFailureInjected &&
            string.Equals(fullDestinationPath, _backupTwoPath, StringComparison.OrdinalIgnoreCase) &&
            fullSourcePath.EndsWith(".backup2.rollback", StringComparison.OrdinalIgnoreCase))
        {
            RollbackFailureInjected = true;
            throw new IOException("Injected backup 2 rollback failure.");
        }

        SettingsFileReplace.Replace(
            sourcePath,
            destinationPath,
            backupPath,
            ignoreMetadataErrors);
    }

    public void DeleteFile(string path) => File.Delete(path);

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public void WriteNewFileAndFlush(string path, ReadOnlySpan<byte> content)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(content);
        stream.Flush(flushToDisk: true);
    }

    private static SettingsPathState GetTestPathState(string path) =>
        File.Exists(path)
            ? SettingsPathState.RegularFile
            : Directory.Exists(path)
                ? SettingsPathState.Occupied
                : SettingsPathState.Absent;
}

internal sealed class RecoveryRollbackFailingSettingsFileOperations : ISettingsFileOperations
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private readonly string _settingsPath;
    private bool _mainWasReplaced;

    public RecoveryRollbackFailingSettingsFileOperations(string settingsPath)
    {
        _settingsPath = Path.GetFullPath(settingsPath);
    }

    public bool EvidenceReadFailureInjected { get; private set; }

    public bool ReadbackFailureInjected { get; private set; }

    public bool RollbackFailureInjected { get; private set; }

    public SettingsPathState GetPathState(string path) => GetTestPathState(path);

    public bool FileExists(string path) => File.Exists(path);

    public string ReadUtf8Text(string path)
    {
        if (_mainWasReplaced &&
            !ReadbackFailureInjected &&
            string.Equals(Path.GetFullPath(path), _settingsPath, StringComparison.OrdinalIgnoreCase))
        {
            ReadbackFailureInjected = true;
            throw new IOException("Injected recovery readback failure.");
        }

        return File.ReadAllText(path, Utf8NoBom);
    }

    public byte[] ReadFileBytes(string path)
    {
        if (!_mainWasReplaced &&
            !EvidenceReadFailureInjected &&
            string.Equals(Path.GetFullPath(path), _settingsPath, StringComparison.OrdinalIgnoreCase))
        {
            EvidenceReadFailureInjected = true;
            throw new IOException("Injected damaged-main evidence read failure.");
        }

        return File.ReadAllBytes(path);
    }

    public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);

    public void WriteUtf8NoBomText(string path, string content) =>
        File.WriteAllText(path, content, Utf8NoBom);

    public void CopyFile(string sourcePath, string destinationPath, bool overwrite) =>
        File.Copy(sourcePath, destinationPath, overwrite);

    public void MoveFile(string sourcePath, string destinationPath, bool overwrite) =>
        File.Move(sourcePath, destinationPath, overwrite);

    public void ReplaceFile(
        string sourcePath,
        string destinationPath,
        string? backupPath,
        bool ignoreMetadataErrors)
    {
        var fullSourcePath = Path.GetFullPath(sourcePath);
        var fullDestinationPath = Path.GetFullPath(destinationPath);
        if (_mainWasReplaced &&
            !RollbackFailureInjected &&
            string.Equals(fullDestinationPath, _settingsPath, StringComparison.OrdinalIgnoreCase) &&
            fullSourcePath.Contains(".recovery-rollback-", StringComparison.Ordinal))
        {
            RollbackFailureInjected = true;
            throw new IOException("Injected original-main rollback failure.");
        }

        SettingsFileReplace.Replace(
            sourcePath,
            destinationPath,
            backupPath,
            ignoreMetadataErrors);
        if (string.Equals(fullDestinationPath, _settingsPath, StringComparison.OrdinalIgnoreCase) &&
            backupPath is not null &&
            backupPath.Contains(".recovery-rollback-", StringComparison.Ordinal))
        {
            _mainWasReplaced = true;
        }
    }

    public void DeleteFile(string path) => File.Delete(path);

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public void WriteNewFileAndFlush(string path, ReadOnlySpan<byte> content)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(content);
        stream.Flush(flushToDisk: true);
    }

    private static SettingsPathState GetTestPathState(string path) =>
        File.Exists(path)
            ? SettingsPathState.RegularFile
            : Directory.Exists(path)
                ? SettingsPathState.Occupied
                : SettingsPathState.Absent;
}

internal sealed class AclDeniedSettingsFileOperations : ISettingsFileOperations
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private readonly string _settingsPath;
    private readonly string _deniedDirectoryPrefix;
    private readonly bool _denyWholeDirectory;
    private bool _denialActive = true;

    public AclDeniedSettingsFileOperations(string settingsPath, bool denyWholeDirectory)
    {
        _settingsPath = Path.GetFullPath(settingsPath);
        _denyWholeDirectory = denyWholeDirectory;
        _deniedDirectoryPrefix =
            (Path.GetDirectoryName(_settingsPath)
                ?? throw new VerificationException("ACL 拒绝替身缺少设置父目录。")) +
            Path.DirectorySeparatorChar;
    }

    public bool DenialClearedByReplace { get; private set; }

    public SettingsPathState GetPathState(string path) =>
        IsDenied(path)
            ? throw new UnauthorizedAccessException("Injected ACL denial during settings path state probe.")
            : GetTestPathState(path);

    public bool FileExists(string path) => File.Exists(path);

    public string ReadUtf8Text(string path) =>
        IsDenied(path)
            ? throw new UnauthorizedAccessException("Injected ACL denial during settings read.")
            : File.ReadAllText(path, Utf8NoBom);

    public byte[] ReadFileBytes(string path) =>
        IsDenied(path)
            ? throw new UnauthorizedAccessException("Injected ACL denial during settings bytes read.")
            : File.ReadAllBytes(path);

    public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);

    public void WriteUtf8NoBomText(string path, string content) =>
        File.WriteAllText(path, content, Utf8NoBom);

    public void CopyFile(string sourcePath, string destinationPath, bool overwrite) =>
        File.Copy(sourcePath, destinationPath, overwrite);

    public void MoveFile(string sourcePath, string destinationPath, bool overwrite) =>
        File.Move(sourcePath, destinationPath, overwrite);

    public void ReplaceFile(
        string sourcePath,
        string destinationPath,
        string? backupPath,
        bool ignoreMetadataErrors)
    {
        SettingsFileReplace.Replace(
            sourcePath,
            destinationPath,
            backupPath,
            ignoreMetadataErrors);
        if (string.Equals(Path.GetFullPath(destinationPath), _settingsPath, StringComparison.OrdinalIgnoreCase) &&
            backupPath is not null &&
            backupPath.Contains(".recovery-rollback-", StringComparison.Ordinal))
        {
            // 替换生成的新主文件继承父目录 ACL，恢复后原文件级拒绝不再存在。
            _denialActive = false;
            DenialClearedByReplace = true;
        }
    }

    public void DeleteFile(string path) => File.Delete(path);

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public void WriteNewFileAndFlush(string path, ReadOnlySpan<byte> content)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(content);
        stream.Flush(flushToDisk: true);
    }

    private bool IsDenied(string path)
    {
        if (!_denialActive)
        {
            return false;
        }

        var fullPath = Path.GetFullPath(path);
        if (_denyWholeDirectory)
        {
            return fullPath.StartsWith(_deniedDirectoryPrefix, StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(fullPath, _settingsPath, StringComparison.OrdinalIgnoreCase);
    }

    private static SettingsPathState GetTestPathState(string path) =>
        File.Exists(path)
            ? SettingsPathState.RegularFile
            : Directory.Exists(path)
                ? SettingsPathState.Occupied
                : SettingsPathState.Absent;
}

internal sealed class AccessDeniedPathStateSettingsFileOperations : ISettingsFileOperations
{
    public SettingsPathState GetPathState(string path) =>
        throw new UnauthorizedAccessException("Injected settings path access denial.");

    public bool FileExists(string path) => File.Exists(path);

    public string ReadUtf8Text(string path) =>
        throw new UnauthorizedAccessException("Injected settings read access denial.");

    public byte[] ReadFileBytes(string path) =>
        throw new UnauthorizedAccessException("Injected settings bytes access denial.");

    public DateTime GetLastWriteTimeUtc(string path) => throw Unexpected();

    public void WriteUtf8NoBomText(string path, string content) => throw Unexpected();

    public void CopyFile(string sourcePath, string destinationPath, bool overwrite) => throw Unexpected();

    public void MoveFile(string sourcePath, string destinationPath, bool overwrite) => throw Unexpected();

    public void ReplaceFile(
        string sourcePath,
        string destinationPath,
        string? backupPath,
        bool ignoreMetadataErrors) => throw Unexpected();

    public void DeleteFile(string path) => throw Unexpected();

    public void CreateDirectory(string path) => throw Unexpected();

    public void WriteNewFileAndFlush(string path, ReadOnlySpan<byte> content) => throw Unexpected();

    private static VerificationException Unexpected() =>
        new("Access denied path-state probe unexpectedly continued into file operations.");
}

internal sealed class VerificationException : Exception
{
    public VerificationException(string message)
        : base(message)
    {
    }
}
