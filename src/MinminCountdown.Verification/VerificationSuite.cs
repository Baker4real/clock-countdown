using System.Diagnostics;
using System.Text.Json;
using System.Text;
using MinminCountdown.Core;

namespace MinminCountdown.Verification;

internal static partial class VerificationSuite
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
        Run(results, "countdown-remaining-projection-covers-all-precisions-and-zero-day-boundaries", VerifyCountdownRemainingProjectionAllPrecisionsAndZeroDayBoundaries);
        Run(results, "note-reminder-summary-projection-unifies-manager-and-floating-views", VerifyNoteReminderSummaryProjectionUnifiesManagerAndFloatingViews);
        Run(results, "reminder-rule-preview-builder-and-plain-errors", VerifyReminderRulePreviewBuilderAndPlainErrors);
        Run(results, "reminder-delivery-single-and-concurrent-arrivals-sort-and-gate-on-render", VerifyReminderDeliveryArrivalsSortAndRenderGate);
        Run(results, "reminder-delivery-unrendered-and-show-or-remove-failure-preserves-pending-state", VerifyReminderDeliveryShowAndRemoveFailureRecovery);
        Run(results, "reminder-delivery-persistence-backoff-5-10-20-30-for-delivery-and-dispositions", VerifyReminderDeliveryExponentialBackoffAndManualRetry);
        Run(results, "reminder-delivery-dismiss-all-single-transaction-retry-isolates-new-arrivals", VerifyReminderDeliveryDismissAllSingleTransactionRetry);
        Run(results, "reminder-delivery-countdown-target-change-invalidates-unacknowledged-relative-occurrences", VerifyReminderDeliveryCountdownTargetChangeInvalidation);
        Run(results, "reminder-delivery-note-completion-clears-active-snoozes-and-handles-races", VerifyReminderDeliveryNoteCompletionClearsSnoozesAndHandlesRaces);
        Run(results, "reminder-delivery-unshown-and-failed-surfaces-always-force-close-on-cleanup", VerifyReminderDeliveryUnshownSurfaceForceCloseCleanup);
        Run(results, "validation-report-contract-facts-and-projection-lifecycle", VerifyValidationReportContractFactsAndProjectionLifecycle);
        Run(results, "validation-report-contract-manifest-modes-and-diagnostics", VerifyValidationReportContractManifestModesAndDiagnostics);
        Run(results, "validation-report-contract-reference-baseline-deferral", VerifyValidationReportContractReferenceBaselineDeferral);
        Run(results, "isolated-batch-process-normal-json-succeeds-without-dismissals", VerifyIsolatedBatchProcessPositiveControl);
        Run(results, "isolated-batch-process-job-kills-child-on-parent-abort", VerifyIsolatedBatchProcessJobObjectKillsChildOnParentAbort);
        Run(results, "isolated-batch-process-crash-dialog-watchdog-dismisses-without-hanging", VerifyIsolatedBatchProcessCrashDialogWatchdogDismissesWithoutHanging);
        Run(results, "isolated-batch-process-timeout-terminates-hung-job", VerifyIsolatedBatchProcessTimeoutTerminatesHungJob);
        if (externalSettingsPath is not null)
        {
            Run(
                results,
                "external-settings-fixture-round-trips-without-mutation",
                () => VerifyExternalSettingsFixture(externalSettingsPath));
        }

        return results;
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
