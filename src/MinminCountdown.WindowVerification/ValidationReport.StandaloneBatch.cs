using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows;
using MinminCountdown.Core;

namespace MinminCountdown;

internal static partial class ValidationReport
{
    private sealed record StandaloneBatchAResult(
        FloatingScrollContextProbe FloatingScrollContextHint,
        MainWorkbenchDensityProbe MainWorkbenchDensity,
        bool CountdownListFirst,
        bool MainTopmostStateSynchronization,
        bool MainRedundancyCleanup,
        bool MainNoteEditorSeparation,
        bool ListDeleteKeyboardBehavior,
        bool MainNoteRowsSimplified,
        bool CountdownEditorExpansion,
        bool CountdownRowPresentation,
        bool NoteRowContentGeometry,
        bool SharedSurfaceRadii,
        MainStructuralAnnouncementsResult MainStructuralAnnouncements,
        bool MainStructuralAnnouncementGateIsolationBehavior,
        bool CountdownIncrementalRefreshGateIsolationBehavior,
        bool FloatingRenderSignatureGateIsolationBehavior,
        RemainingBlocksOnDemandProbe RemainingBlocksOnDemand,
        FloatingNextReminderCacheProbe FloatingNextReminderCache,
        bool FloatingEmptyStateTextIsolationBehavior,
        bool FloatingQuickAddThemeResourceIsolationBehavior,
        bool FloatingQuickAddPaletteBindingIsolationBehavior,
        bool MainNoteCompletionGateIsolationBehavior,
        bool AccessibleNameWhitespaceIsolationBehavior,
        bool MainShortcutGateIsolationBehavior,
        bool MainKeyboardNavigationGateIsolationBehavior,
        bool PopupFocusTabGateIsolationBehavior,
        bool FloatingReferenceFreshnessGateIsolationBehavior,
        bool FloatingPrimaryCountdownContrastGateIsolationBehavior,
        bool FloatingSecondaryRemainingGateIsolationBehavior,
        bool FloatingScrollBarGateIsolationBehavior,
        bool AuditContrastGateIsolationBehavior,
        bool UiQualityGateIsolationBehavior,
        bool CountdownEmptyStateGateIsolationBehavior,
        bool MainCountdownRemainingGateIsolationBehavior,
        bool CountdownReadabilityGateIsolationBehavior,
        bool FloatingViewportGeometryGateIsolationBehavior,
        bool CountdownEditingGateIsolationBehavior,
        bool MainStressCountdownTitleGateIsolationBehavior,
        bool ReminderCenterKeyboardGateIsolationBehavior,
        bool ConfirmationDialogGateIsolationBehavior,
        bool SecondaryWindowTypographyGateIsolationBehavior,
        bool NoteVisualTokenGateIsolationBehavior,
        bool DirtyExitConfirmation);

    private sealed record StandaloneBatchBResult(
        bool MainTextShortcutBehavior,
        bool SingleLineEnterSubmission,
        bool FloatingNoteKeyboardSubmission,
        bool CountdownPreferencesPopup,
        bool ReminderCenterCustomSnoozeCalendarBehavior,
        bool DisclosureArrowMotion,
        bool NoteCompletionExitTransition,
        bool NoteCompletionFlipTransition,
        MainReferenceBaselineValidation MainReferenceBaseline,
        MainDaySingleBorderValidation DaySingleBorder,
        IReadOnlyList<MainStressCountdownTitleMeasurement> StressCountdownTitleMeasurements,
        IReadOnlyList<MainNoteCardReminderFontMeasurement> NoteCardReminderFontMeasurements,
        bool CrossInterfaceFixtureDeterminismProbe,
        bool SystemContrastCustomSurfaces,
        bool LegacyMigration,
        bool WarmYellowPaletteMatchesLegacy,
        bool NoteDisclosureThemeTokens,
        bool PrimaryButtonHoverTextContrast,
        bool ToolTipThemeTextContrast,
        bool ValidateOnlySettingsIsolation,
        bool LazyManagerLifecycle,
        bool MainDecorationOnDemandDecode,
        bool CountdownReminderWpf,
        bool HolidayCalendarInterfaceBehavior,
        bool InteractiveClockCadenceBehavior,
        bool MainWindowWorkAreaFit,
        bool MainWindowIdentityZoneDrag,
        bool MainWindowHiddenRefresh,
        bool MainWindowNoteMinuteRefresh,
        bool SettingsRecoveryFailureExitIsDefault,
        bool RuleEditorInlineDeleteUsesDangerButton,
        bool InlineActionContract,
        bool TagManagerInlineActionBehavior,
        bool SettingsRecoverySecondaryUsesCanvas,
        bool ReminderCenterTwoRowActionsLayout,
        bool ReminderCenterEntryVisualIdentity,
        bool ReminderCenterTypographyWeightWhitelist,
        bool MotionTokensMatch,
        bool MainKeyboardPathNegativeFixturesStandalone,
        bool DaySingleBorderGateIsolationBehavior,
        bool ReminderCenterRelativeTimeBehavior,
        bool VisualReferenceBaselineInterfaceBehavior,
        bool FloatingReferenceManifestGateIsolationBehavior,
        bool MainReferenceManifestGateIsolationBehavior,
        bool ReminderEditingInterfaceBehavior,
        bool CalendarReminderBehavior,
        bool RuntimeReceiptInterfaceBehavior,
        bool ReminderUsesSourceMonitor,
        bool OpenWindowsFollowMonitorChanges,
        bool MixedDpiPhysicalGeometry,
        bool ProductManifestPerMonitorV2,
        bool RuntimeDpiLayout,
        bool WindowPositionReset);

    private sealed record StandaloneBatchCResult(
        ReminderCenterExerciseResult ReminderCenter,
        ReminderKeyboardExerciseResult ReminderKeyboardExercise,
        bool ReminderBehavior,
        bool OneTimeReminderBehavior,
        RepeatingReminderDeliveryExerciseResult RepeatingReminderDelivery,
        bool ReminderDispositionAndSnooze,
        bool ReminderCompletionAndReopen,
        bool ReminderCenterCustomSnoozeControlsVisibility,
        bool ReminderCenterSnoozeClick,
        bool ReminderCenterExpiredCustomSnoozeRetry,
        bool ReminderCenterStaleRetryAfterCompleteReopen,
        bool ReminderSnoozeSuppressesBaseCycles,
        bool ReminderCenterCompleteClick,
        bool ReminderCenterCompleteRequiresConfirmation,
        bool ReminderCenterDeliveryFailureActionGate,
        bool ReminderCenterEnterUsesNativeButtonActivation,
        bool ReminderCenterArrivalKeepsForegroundAndFlashesTaskbar,
        bool ReminderCenterMinimizeToTaskbarPreservesEntries,
        bool ReminderCenterSnoozeGatedDuringCompletionRetry,
        bool ReminderCenterCustomSnoozeErrorRoutesByCode,
        bool ReminderCenterShowFailureRollsBack,
        bool ReminderCenterShowFailureRollbackSurvivesEntryFailure,
        bool ReminderCenterOpenSourcePreservesNoteGroupState,
        ReminderCenterAcknowledgeAllExerciseResult ReminderCenterAcknowledgeAll,
        bool NoteCompletionUndoFeedback,
        bool NoteBatchKeyboardCompletion,
        bool NoteBatchDeleteUndo,
        bool NoteSelectionAccessibility,
        bool CrossInterfaceAiReferencePriority,
        bool AssistiveNarration,
        bool NarratorLiveRegions,
        bool SettingsRecoveryWindowBehavior,
        bool InstanceActivationFailurePromptBehavior,
        bool InstanceActivationStateEqualityBehavior,
        bool DualWindowValidationFixtureLifecycle);

    internal static int RunStandaloneBatchACli(string assetRoot, string? gateFile = null)
    {
        return RunStandaloneBatchHost(theme => ExecuteStandaloneBatchA(theme, assetRoot, gateFile));
    }

    internal static int RunStandaloneBatchBCli(
        string assetRoot,
        string restoreUtcIso,
        string? popupsDoneFile = null,
        string? gateFile = null)
    {
        var restoreUtc = DateTimeOffset.Parse(restoreUtcIso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        return RunStandaloneBatchHost(theme => ExecuteStandaloneBatchB(theme, assetRoot, restoreUtc, popupsDoneFile, gateFile));
    }

    internal static int RunStandaloneBatchCCli(string assetRoot)
    {
        return RunStandaloneBatchHost(theme => ExecuteStandaloneBatchC(theme, assetRoot));
    }

    private static int RunStandaloneBatchHost<TResult>(Func<TResult> execute)
    {
        return RunStandaloneBatchHost(_ => execute());
    }

    private static int RunStandaloneBatchHost<TResult>(Func<ApplicationTheme, TResult> execute)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        try
        {
            ApplicationValidation.PrepareRuntime();
            var app = new App();
            app.InitializeComponent();
            var productionStartup = typeof(App).GetMethod(
                "OnStartup",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                ?.CreateDelegate<StartupEventHandler>(app)
                ?? throw new MissingMethodException(typeof(App).FullName, "OnStartup");
            app.Startup -= productionStartup;
            ApplicationTheme.WriteDayPalette(app.Resources);
            using var theme = new ApplicationTheme(app.Resources);
            theme.Apply();

            var result = execute(theme);
            Console.Out.Write(JsonSerializer.Serialize(result));
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"STANDALONE_BATCH_FAILED: {exception}");
            return 1;
        }
    }

    private static StandaloneBatchAResult ExecuteStandaloneBatchA(ApplicationTheme theme, string assetRoot, string? gateFile)
    {
        // A 批次不含任何 300ms 弹层关闭探针：先跑 ~20s 低算力 1.2s 滚动渐隐等待，随后零 CPU 等待父进程跨过全部弹层门禁，
        // 严格保证门禁前至多 2 路活跃 WPF 进程（Parent + Batch B），门禁放行后四路并行收尾非动效探针。
        var floatingScrollContextHint =
            ValidationExercises.RunFloatingScrollContextHintBehavior(CreateFloatingScrollContextEvidenceWriter());
        if (!string.IsNullOrWhiteSpace(gateFile))
        {
            var gateDeadline = Stopwatch.StartNew();
            while (!File.Exists(gateFile) && gateDeadline.Elapsed.TotalSeconds < 120)
            {
                Thread.Sleep(50);
            }
        }
        var mainWorkbenchDensity =
            ValidationExercises.RunMainWorkbenchDensityBehavior(CreateWorkbenchDensityEvidenceWriter());
        var countdownListFirst = ValidationExercises.RunCountdownListFirstBehavior();
        var mainTopmostStateSynchronization = ValidationExercises.RunMainTopmostStateSynchronization();
        var mainRedundancyCleanup = ValidationExercises.RunMainRedundancyCleanup();
        var mainNoteEditorSeparation = ValidationExercises.RunMainNoteEditorSeparation();
        var listDeleteKeyboardBehavior = ValidationExercises.RunListDeleteKeyboardBehavior();
        var mainNoteRowsSimplified = ValidationExercises.RunMainNoteRowsSimplified();
        var countdownEditorExpansion = ValidationExercises.RunCountdownEditorExpansionBehavior();
        var countdownRowPresentation = ValidationExercises.RunCountdownRowDeadlineAndSecondaryDeleteBehavior();
        var noteRowContentGeometry = ValidationExercises.RunNoteRowContentGeometryBehavior();
        var sharedSurfaceRadii = ValidationExercises.RunSharedSurfaceRadiusBehavior();
        var mainStructuralAnnouncements = ValidateMainStructuralAnnouncements(assetRoot);
        var mainStructuralAnnouncementGateIsolationBehavior =
            ValidationExercises.RunMainStructuralAnnouncementGateIsolationBehavior();
        var countdownIncrementalRefreshGateIsolationBehavior =
            ValidationExercises.RunCountdownIncrementalRefreshGateIsolationBehavior();
        var floatingRenderSignatureGateIsolationBehavior =
            ValidationExercises.RunFloatingRenderSignatureGateIsolationBehavior();
        var remainingBlocksOnDemand = ValidationExercises.RunRemainingBlocksOnDemand();
        var floatingNextReminderCache = ValidationExercises.RunFloatingNextReminderCache();
        var floatingEmptyStateTextIsolationBehavior =
            ValidationExercises.RunFloatingEmptyStateTextIsolationBehavior();
        var floatingQuickAddThemeResourceIsolationBehavior =
            ValidationExercises.RunFloatingQuickAddThemeResourceIsolationBehavior();
        var floatingQuickAddPaletteBindingIsolationBehavior =
            ValidationExercises.RunFloatingQuickAddPaletteBindingIsolationBehavior();
        var mainNoteCompletionGateIsolationBehavior =
            ValidationExercises.RunMainNoteCompletionGateIsolationBehavior();
        var accessibleNameWhitespaceIsolationBehavior =
            ValidationExercises.RunAccessibleNameWhitespaceIsolationBehavior();
        var mainShortcutGateIsolationBehavior =
            ValidationExercises.RunMainShortcutGateIsolationBehavior();
        var mainKeyboardNavigationGateIsolationBehavior =
            ValidationExercises.RunMainKeyboardNavigationGateIsolationBehavior();
        var popupFocusTabGateIsolationBehavior =
            ValidationExercises.RunPopupFocusTabGateIsolationBehavior();
        var floatingReferenceFreshnessGateIsolationBehavior =
            ValidationExercises.RunFloatingReferenceFreshnessGateIsolationBehavior();
        var floatingPrimaryCountdownContrastGateIsolationBehavior =
            ValidationExercises.RunFloatingPrimaryCountdownContrastGateIsolationBehavior();
        var floatingSecondaryRemainingGateIsolationBehavior =
            ValidationExercises.RunFloatingSecondaryRemainingGateIsolationBehavior();
        var floatingScrollBarGateIsolationBehavior =
            ValidationExercises.RunFloatingScrollBarGateIsolationBehavior();
        var auditContrastGateIsolationBehavior =
            ValidationExercises.RunAuditContrastGateIsolationBehavior();
        var uiQualityGateIsolationBehavior =
            ValidationExercises.RunUiQualityGateIsolationBehavior();
        var countdownEmptyStateGateIsolationBehavior =
            ValidationExercises.RunCountdownEmptyStateGateIsolationBehavior();
        var mainCountdownRemainingGateIsolationBehavior =
            ValidationExercises.RunMainCountdownRemainingGateIsolationBehavior();
        var countdownReadabilityGateIsolationBehavior =
            ValidationExercises.RunCountdownReadabilityGateIsolationBehavior();
        var floatingViewportGeometryGateIsolationBehavior =
            ValidationExercises.RunFloatingViewportGeometryGateIsolationBehavior();
        var countdownEditingGateIsolationBehavior =
            ValidationExercises.RunCountdownEditingGateIsolationBehavior();
        var mainStressCountdownTitleGateIsolationBehavior =
            ValidationExercises.RunMainStressCountdownTitleGateIsolationBehavior();
        var reminderCenterKeyboardGateIsolationBehavior =
            ValidationExercises.RunReminderCenterKeyboardGateIsolationBehavior();
        var confirmationDialogGateIsolationBehavior =
            ValidationExercises.RunConfirmationDialogGateIsolationBehavior();
        var secondaryWindowTypographyGateIsolationBehavior =
            ValidationExercises.RunSecondaryWindowTypographyGateIsolationBehavior();
        var noteVisualTokenGateIsolationBehavior =
            ValidationExercises.RunNoteVisualTokenGateIsolationBehavior();
        var dirtyExitConfirmation =
            ValidationExercises.RunDirtyExitConfirmationBehavior() &&
            ValidationExercises.RunAlwaysConfirmExitKeepsReminderBehavior();

        return new StandaloneBatchAResult(
            floatingScrollContextHint,
            mainWorkbenchDensity,
            countdownListFirst,
            mainTopmostStateSynchronization,
            mainRedundancyCleanup,
            mainNoteEditorSeparation,
            listDeleteKeyboardBehavior,
            mainNoteRowsSimplified,
            countdownEditorExpansion,
            countdownRowPresentation,
            noteRowContentGeometry,
            sharedSurfaceRadii,
            mainStructuralAnnouncements,
            mainStructuralAnnouncementGateIsolationBehavior,
            countdownIncrementalRefreshGateIsolationBehavior,
            floatingRenderSignatureGateIsolationBehavior,
            remainingBlocksOnDemand,
            floatingNextReminderCache,
            floatingEmptyStateTextIsolationBehavior,
            floatingQuickAddThemeResourceIsolationBehavior,
            floatingQuickAddPaletteBindingIsolationBehavior,
            mainNoteCompletionGateIsolationBehavior,
            accessibleNameWhitespaceIsolationBehavior,
            mainShortcutGateIsolationBehavior,
            mainKeyboardNavigationGateIsolationBehavior,
            popupFocusTabGateIsolationBehavior,
            floatingReferenceFreshnessGateIsolationBehavior,
            floatingPrimaryCountdownContrastGateIsolationBehavior,
            floatingSecondaryRemainingGateIsolationBehavior,
            floatingScrollBarGateIsolationBehavior,
            auditContrastGateIsolationBehavior,
            uiQualityGateIsolationBehavior,
            countdownEmptyStateGateIsolationBehavior,
            mainCountdownRemainingGateIsolationBehavior,
            countdownReadabilityGateIsolationBehavior,
            floatingViewportGeometryGateIsolationBehavior,
            countdownEditingGateIsolationBehavior,
            mainStressCountdownTitleGateIsolationBehavior,
            reminderCenterKeyboardGateIsolationBehavior,
            confirmationDialogGateIsolationBehavior,
            secondaryWindowTypographyGateIsolationBehavior,
            noteVisualTokenGateIsolationBehavior,
            dirtyExitConfirmation);
    }

    private static StandaloneBatchBResult ExecuteStandaloneBatchB(
        ApplicationTheme theme,
        string assetRoot,
        DateTimeOffset restoreUtc,
        string? popupsDoneFile = null,
        string? gateFile = null)
    {
        // B 批次在 t=0 与父进程严格 2-way 并行：
        // - 源码校验模式（无主窗参考帧）跑满 8 项独立 300ms 弹层/160ms 动效门禁（~24s）；
        // - 启用主窗参考帧模式时先跑 9 帧 CaptureMainReferenceScenarios/Main.Run/DaySingleBorder（错开 t=0..15s
        //   父进程悬浮窗弹层与 Batch A 启动冷抖动），随后在 Batch A 纯睡眠期跑 6 项弹层/离场翻转门禁（合计 ~42s），
        //   余下 2 项轻量探针（ReminderCenterCustomSnoozeCalendar + DisclosureArrowMotion ~5s）由父进程顺势平衡完成。
        bool mainTextShortcutBehavior;
        bool singleLineEnterSubmission;
        bool floatingNoteKeyboardSubmission;
        bool countdownPreferencesPopup;
        bool reminderCenterCustomSnoozeCalendarBehavior;
        bool disclosureArrowMotion;
        bool noteCompletionExitTransition;
        bool noteCompletionFlipTransition;
        MainReferenceBaselineValidation mainReferenceBaseline;
        MainDaySingleBorderValidation daySingleBorder;
        IReadOnlyList<MainStressCountdownTitleMeasurement> stressCountdownTitleMeasurements;
        IReadOnlyList<MainNoteCardReminderFontMeasurement> noteCardReminderFontMeasurements;
        try
        {
            var mainReferenceMode = VisualReferenceBaseline.Main.ModeFromEnvironment();
            if (mainReferenceMode.Requested)
            {
                var mainReferenceScenes = CaptureMainReferenceScenarios(theme, assetRoot);
                mainReferenceBaseline = VisualReferenceBaseline.Main.Run(
                    mainReferenceMode,
                    mainReferenceScenes.Captures);
                daySingleBorder = ValidateDaySingleBorder(mainReferenceScenes.Captures);
                stressCountdownTitleMeasurements = mainReferenceScenes.StressCountdownTitleMeasurements;
                noteCardReminderFontMeasurements = mainReferenceScenes.NoteCardReminderFontMeasurements;
                mainTextShortcutBehavior = ValidationExercises.RunMainTextShortcutBehavior();
                singleLineEnterSubmission = ValidationExercises.RunSingleLineEnterSubmission();
                floatingNoteKeyboardSubmission = ValidationExercises.RunFloatingNoteKeyboardSubmission();
                countdownPreferencesPopup = ValidationExercises.RunCountdownPreferencesPopupBehavior();
                reminderCenterCustomSnoozeCalendarBehavior = false;
                disclosureArrowMotion = false;
                noteCompletionExitTransition = ValidationExercises.RunNoteCompletionExitTransition();
                noteCompletionFlipTransition = ValidationExercises.RunNoteCompletionFlipTransition();
            }
            else
            {
                mainTextShortcutBehavior = ValidationExercises.RunMainTextShortcutBehavior();
                singleLineEnterSubmission = ValidationExercises.RunSingleLineEnterSubmission();
                floatingNoteKeyboardSubmission = ValidationExercises.RunFloatingNoteKeyboardSubmission();
                countdownPreferencesPopup = ValidationExercises.RunCountdownPreferencesPopupBehavior();
                reminderCenterCustomSnoozeCalendarBehavior = false;
                disclosureArrowMotion = false;
                noteCompletionExitTransition = ValidationExercises.RunNoteCompletionExitTransition();
                noteCompletionFlipTransition = ValidationExercises.RunNoteCompletionFlipTransition();
                mainReferenceBaseline = VisualReferenceBaseline.Main.Run(
                    mainReferenceMode,
                    MainReferenceScenes.NotCaptured.Captures);
                daySingleBorder = ValidateDaySingleBorder(MainReferenceScenes.NotCaptured.Captures);
                stressCountdownTitleMeasurements = MainReferenceScenes.NotCaptured.StressCountdownTitleMeasurements;
                noteCardReminderFontMeasurements = MainReferenceScenes.NotCaptured.NoteCardReminderFontMeasurements;
            }
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(popupsDoneFile))
            {
                try { File.WriteAllText(popupsDoneFile, "done"); } catch { }
            }
        }
        // B 批次完成自身弹层/动效门禁后零 CPU 等待父进程跨过全部弹层门禁再推尾段探针，
        // 避免在父进程 float/main/gate 期间争抢核心导致父进程与 A/C 整体延后。
        if (!string.IsNullOrWhiteSpace(gateFile))
        {
            var gateDeadline = Stopwatch.StartNew();
            while (!File.Exists(gateFile) && gateDeadline.Elapsed.TotalSeconds < 120)
            {
                Thread.Sleep(50);
            }
        }
        var crossInterfaceFixtureDeterminismProbe =
            RunCrossInterfaceFixtureDeterminismProbe();
        var systemContrastCustomSurfaces = ValidateSystemContrastCustomSurfaces(assetRoot);
        var legacyMigration = ValidateLegacyMigration();
        var warmYellowPaletteMatchesLegacy = ValidateWarmYellowPalette(theme, restoreUtc);
        var noteDisclosureThemeTokens = ValidateNoteDisclosureThemeTokens(theme, restoreUtc);
        var primaryButtonHoverTextContrast = ValidatePrimaryButtonHoverTextContrast(theme, restoreUtc);
        var toolTipThemeTextContrast = ValidateToolTipThemeTextContrast(theme, restoreUtc);
        var validateOnlySettingsIsolation =
            ValidationExercises.RunValidateOnlySettingsIsolationBehavior();
        var lazyManagerLifecycle =
            ValidationExercises.RunLazyManagerLifecycleBehavior();
        var mainDecorationOnDemandDecode =
            ValidationExercises.RunMainDecorationOnDemandDecodeBehavior();
        var countdownReminderWpf =
            ValidationExercises.RunCountdownReminderWpfBehavior();
        var holidayCalendarInterfaceBehavior =
            ValidationExercises.RunHolidayCalendarInterfaceBehavior();
        var interactiveClockCadenceBehavior =
            ValidationExercises.RunInteractiveClockCadenceBehavior();
        var mainWindowWorkAreaFit =
            ValidationExercises.RunMainWindowWorkAreaFitBehavior();
        var mainWindowIdentityZoneDrag =
            ValidationExercises.RunMainWindowIdentityZoneDragBehavior();
        var mainWindowHiddenRefresh =
            ValidationExercises.RunMainWindowHiddenRefreshBehavior();
        var mainWindowNoteMinuteRefresh =
            ValidationExercises.RunMainWindowNoteMinuteRefreshBehavior();
        var settingsRecoveryFailureExitIsDefault = ValidationExercises.ProbeSettingsRecoveryFailureExitIsDefault();
        var ruleEditorInlineDeleteUsesDangerButton = ValidationExercises.ProbeRuleEditorInlineDeleteUsesDangerButton();
        var inlineActionContract = ValidationExercises.ProbeInlineActionContract();
        var tagManagerInlineActionBehavior = ValidationExercises.RunTagManagerInlineActionBehavior();
        var settingsRecoverySecondaryUsesCanvas = ValidationExercises.ProbeSettingsRecoverySecondaryUsesCanvas();
        var reminderCenterTwoRowActionsLayout = ValidationExercises.ProbeReminderCenterTwoRowActionsLayout();
        var reminderCenterEntryVisualIdentity = ValidationExercises.ProbeReminderCenterEntryVisualIdentity();
        var reminderCenterTypographyWeightWhitelist = ValidationExercises.ProbeReminderCenterTypographyWeightWhitelist();
        var motionTokensMatch = ValidationExercises.ProbeMotionTokens();
        var mainKeyboardPathNegativeFixturesStandalone = ValidateMainKeyboardPathNegativeFixtures();
        var daySingleBorderGateIsolationBehavior = RunDaySingleBorderGateIsolationBehavior();
        var reminderCenterRelativeTimeBehavior = ValidationExercises.RunReminderCenterRelativeTimeBehavior();
        var visualReferenceBaselineInterfaceBehavior =
            ValidationExercises.RunVisualReferenceBaselineInterfaceBehavior();
        var floatingReferenceManifestGateIsolationBehavior =
            ValidationExercises.RunFloatingReferenceManifestGateIsolationBehavior();
        var mainReferenceManifestGateIsolationBehavior =
            ValidationExercises.RunMainReferenceManifestGateIsolationBehavior();
        var reminderEditingInterfaceBehavior =
            ValidationExercises.RunReminderEditingInterfaceBehavior();
        var calendarReminderBehavior =
            ValidationExercises.RunCalendarReminderBehavior();
        var runtimeReceiptInterfaceBehavior =
            ValidationExercises.RunRuntimeReceiptInterfaceBehavior();
        var reminderUsesSourceMonitor = MonitorGeometryValidation.ReminderUsesSourceMonitor();
        var openWindowsFollowMonitorChanges = MonitorGeometryValidation.OpenWindowsFollowMonitorChanges();
        var mixedDpiPhysicalGeometry = MonitorGeometryValidation.MixedDpiUsesPhysicalMonitorGeometry();
        var productManifestPerMonitorV2 = MonitorGeometryValidation.ProductManifestDeclaresPerMonitorV2();
        var runtimeDpiLayout = MonitorGeometryValidation.RuntimeDpiChangeUpdatesWindowLayout();
        var windowPositionReset = ValidationExercises.RunWindowPositionResetBehavior();

        return new StandaloneBatchBResult(
            mainTextShortcutBehavior,
            singleLineEnterSubmission,
            floatingNoteKeyboardSubmission,
            countdownPreferencesPopup,
            reminderCenterCustomSnoozeCalendarBehavior,
            disclosureArrowMotion,
            noteCompletionExitTransition,
            noteCompletionFlipTransition,
            mainReferenceBaseline,
            daySingleBorder,
            stressCountdownTitleMeasurements,
            noteCardReminderFontMeasurements,
            crossInterfaceFixtureDeterminismProbe,
            systemContrastCustomSurfaces,
            legacyMigration,
            warmYellowPaletteMatchesLegacy,
            noteDisclosureThemeTokens,
            primaryButtonHoverTextContrast,
            toolTipThemeTextContrast,
            validateOnlySettingsIsolation,
            lazyManagerLifecycle,
            mainDecorationOnDemandDecode,
            countdownReminderWpf,
            holidayCalendarInterfaceBehavior,
            interactiveClockCadenceBehavior,
            mainWindowWorkAreaFit,
            mainWindowIdentityZoneDrag,
            mainWindowHiddenRefresh,
            mainWindowNoteMinuteRefresh,
            settingsRecoveryFailureExitIsDefault,
            ruleEditorInlineDeleteUsesDangerButton,
            inlineActionContract,
            tagManagerInlineActionBehavior,
            settingsRecoverySecondaryUsesCanvas,
            reminderCenterTwoRowActionsLayout,
            reminderCenterEntryVisualIdentity,
            reminderCenterTypographyWeightWhitelist,
            motionTokensMatch,
            mainKeyboardPathNegativeFixturesStandalone,
            daySingleBorderGateIsolationBehavior,
            reminderCenterRelativeTimeBehavior,
            visualReferenceBaselineInterfaceBehavior,
            floatingReferenceManifestGateIsolationBehavior,
            mainReferenceManifestGateIsolationBehavior,
            reminderEditingInterfaceBehavior,
            calendarReminderBehavior,
            runtimeReceiptInterfaceBehavior,
            reminderUsesSourceMonitor,
            openWindowsFollowMonitorChanges,
            mixedDpiPhysicalGeometry,
            productManifestPerMonitorV2,
            runtimeDpiLayout,
            windowPositionReset);
    }

    private static StandaloneBatchCResult ExecuteStandaloneBatchC(
        ApplicationTheme theme,
        string assetRoot)
    {
        var reminderCenter = ValidateReminderCenterBehavior(theme, assetRoot);
        var reminderKeyboardExercise = ValidateReminderCenterKeyboardNavigation();
        var reminderBehavior = ValidateReminderDispatch();
        var oneTimeReminderBehavior = ValidateOneTimeReminderLifecycle();
        var repeatingReminderDelivery = ValidateRepeatingReminderDeliveryCoordinator();
        var reminderDispositionAndSnooze =
            ValidationExercises.RunReminderDispositionAndSnoozeBehavior();
        var reminderCompletionAndReopen =
            ValidationExercises.RunReminderCompletionAndReopenBehavior();
        var reminderCenterCustomSnoozeControlsVisibility =
            ValidationExercises.RunReminderCenterCustomSnoozeControlsVisibilityBehavior();
        var reminderCenterSnoozeClick =
            ValidationExercises.RunReminderCenterSnoozeClickBehavior();
        var reminderCenterExpiredCustomSnoozeRetry =
            ValidationExercises.RunReminderCenterExpiredCustomSnoozeRetryBehavior();
        var reminderCenterStaleRetryAfterCompleteReopen =
            ValidationExercises.RunReminderCenterStaleRetryAfterCompleteReopenBehavior();
        var reminderSnoozeSuppressesBaseCycles =
            ValidationExercises.RunReminderSnoozeSuppressesBaseCyclesBehavior();
        var reminderCenterCompleteClick =
            ValidationExercises.RunReminderCenterCompleteClickBehavior();
        var reminderCenterCompleteRequiresConfirmation =
            ValidationExercises.RunReminderCenterCompleteRequiresConfirmationBehavior();
        var reminderCenterDeliveryFailureActionGate =
            ValidationExercises.RunReminderCenterDeliveryFailureActionGateBehavior();
        var reminderCenterEnterUsesNativeButtonActivation =
            ValidationExercises.RunReminderCenterEnterUsesNativeButtonActivationBehavior();
        var reminderCenterArrivalKeepsForegroundAndFlashesTaskbar =
            ValidationExercises.RunReminderCenterArrivalKeepsForegroundAndFlashesTaskbarBehavior();
        var reminderCenterMinimizeToTaskbarPreservesEntries =
            ValidationExercises.RunReminderCenterMinimizeToTaskbarPreservesEntriesBehavior();
        var reminderCenterSnoozeGatedDuringCompletionRetry =
            ValidationExercises.RunReminderCenterSnoozeGatedDuringCompletionRetryBehavior();
        var reminderCenterCustomSnoozeErrorRoutesByCode =
            ValidationExercises.RunReminderCenterCustomSnoozeErrorRoutesByCodeBehavior();
        var reminderCenterShowFailureRollsBack =
            ValidationExercises.RunReminderCenterShowFailureRollsBackBehavior();
        var reminderCenterShowFailureRollbackSurvivesEntryFailure =
            ValidationExercises.RunReminderCenterShowFailureRollbackSurvivesEntryFailureBehavior();
        var reminderCenterOpenSourcePreservesNoteGroupState =
            ValidationExercises.RunReminderCenterOpenSourcePreservesNoteGroupStateBehavior();
        var reminderCenterAcknowledgeAll =
            ValidationExercises.RunReminderCenterAcknowledgeAllBehavior();
        var noteCompletionUndoFeedback =
            ValidationExercises.RunNoteCompletionUndoFeedback();
        var noteBatchKeyboardCompletion =
            ValidationExercises.RunNoteBatchKeyboardCompletion();
        var noteBatchDeleteUndo =
            ValidationExercises.RunNoteBatchDeleteUndo();
        var noteSelectionAccessibility =
            ValidationExercises.RunNoteSelectionAccessibility();
        var crossInterfaceAiReferencePriority =
            ValidateCrossInterfaceAiReferencePriority();
        var assistiveNarration =
            ValidationExercises.RunAssistiveNarrationBehavior();
        var narratorLiveRegions =
            ValidationExercises.RunNarratorLiveRegionBehavior();
        var settingsRecoveryWindowBehavior =
            ValidationExercises.RunSettingsRecoveryWindowBehavior();
        var instanceActivationFailurePromptBehavior =
            ValidationExercises.RunInstanceActivationFailurePromptBehavior();
        var instanceActivationStateEqualityBehavior =
            ValidationExercises.RunInstanceActivationStateEqualityBehavior();
        var dualWindowValidationFixtureLifecycle = ValidationExercises.RunDualWindowValidationFixtureLifecycle();

        return new StandaloneBatchCResult(
            reminderCenter,
            reminderKeyboardExercise,
            reminderBehavior,
            oneTimeReminderBehavior,
            repeatingReminderDelivery,
            reminderDispositionAndSnooze,
            reminderCompletionAndReopen,
            reminderCenterCustomSnoozeControlsVisibility,
            reminderCenterSnoozeClick,
            reminderCenterExpiredCustomSnoozeRetry,
            reminderCenterStaleRetryAfterCompleteReopen,
            reminderSnoozeSuppressesBaseCycles,
            reminderCenterCompleteClick,
            reminderCenterCompleteRequiresConfirmation,
            reminderCenterDeliveryFailureActionGate,
            reminderCenterEnterUsesNativeButtonActivation,
            reminderCenterArrivalKeepsForegroundAndFlashesTaskbar,
            reminderCenterMinimizeToTaskbarPreservesEntries,
            reminderCenterSnoozeGatedDuringCompletionRetry,
            reminderCenterCustomSnoozeErrorRoutesByCode,
            reminderCenterShowFailureRollsBack,
            reminderCenterShowFailureRollbackSurvivesEntryFailure,
            reminderCenterOpenSourcePreservesNoteGroupState,
            reminderCenterAcknowledgeAll,
            noteCompletionUndoFeedback,
            noteBatchKeyboardCompletion,
            noteBatchDeleteUndo,
            noteSelectionAccessibility,
            crossInterfaceAiReferencePriority,
            assistiveNarration,
            narratorLiveRegions,
            settingsRecoveryWindowBehavior,
            instanceActivationFailurePromptBehavior,
            instanceActivationStateEqualityBehavior,
            dualWindowValidationFixtureLifecycle);
    }

    private sealed class IsolatedStandaloneBatchProcess : IDisposable
    {
        private readonly IsolatedBatchProcess _inner;

        private IsolatedStandaloneBatchProcess(IsolatedBatchProcess inner) => _inner = inner;

        internal static IsolatedStandaloneBatchProcess? TryStart(string label, params string[] modeArguments)
        {
            var process = IsolatedBatchProcess.TryStartSelf(label, modeArguments);
            return process is null ? null : new IsolatedStandaloneBatchProcess(process);
        }

        internal TResult WaitAndReadResult<TResult>() => _inner.WaitAndReadResult<TResult>();

        public void Dispose() => _inner.Dispose();
    }
}
