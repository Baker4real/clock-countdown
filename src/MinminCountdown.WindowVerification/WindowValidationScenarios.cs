using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace MinminCountdown.WindowVerification;

internal sealed record MainWindowValidationScenarios(
    NoteExerciseResult NoteExercise,
    ReminderModeClickResult ReminderModes,
    bool WorkspaceDraftsRetained,
    (bool TracksBeijingDay, bool PreservesChosenDate) NoteDateBehavior,
    bool CrossDayReminderBehavior,
    bool ReminderSummaryAdvances,
    MainUiPolishScenarios UiPolish,
    SettingsDraftRetentionProbe SettingsDrafts,
    UndatedNoteEditProbe UndatedNoteEdit,
    bool CountdownReminderModeMappingWorks,
    MainCountdownReadabilityScenarios CountdownReadability,
    CountdownEditingScenarios CountdownEditing,
    NoteValidationScenarios NoteValidation,
    MainWindowInteractionStates InteractionStates,
    MainStructureScenarios Structure,
    MainKeyboardImmediateMotionScenarios KeyboardImmediateMotion);

internal sealed record MainStructureScenarios(
    bool NoteGroupingSelectorAbsent,
    bool CountdownReminderModeRadiosPresent,
    bool NameEditorPresent,
    bool NoteReminderRulesEntryPresent,
    bool NoteReminderRulesEntryVisible,
    bool LegacyNoteReminderControlsAbsent,
    bool TagControlsPresent,
    bool StaticWorkspaceLayout,
    bool CountdownTabPresent,
    bool NotesTabPresent,
    bool TagMatchModeTogglesPresent,
    bool NoteDateFilterControlsPresent,
    bool NoteEntryControlsPresent,
    bool NoteDatePresent,
    bool PreferenceControlsPresent,
    bool CountdownWorkspaceIsCanvas);

internal sealed record NoteValidationScenarios(
    bool BothFieldsShowErrors,
    bool FirstInvalidFieldFocus,
    bool ErrorsClearOnCorrection,
    bool DatedEditRejectsClearedDate,
    bool ReminderDateFocusForTimeAndCustom)
{
    public static NoteValidationScenarios Failed { get; } = new(false, false, false, false, false);
}

// #151：倒计时编辑合同探针结果（字段错误、主次按钮、输入面、选区、状态条、单选圆点、排版 token）。
internal sealed record CountdownEditingScenarios(
    bool FieldErrorsAtSourceWithFocus,
    bool FieldErrorsClearOnCorrection,
    bool SingleErrorRowNotClipped,
    bool PreferenceErrorsBelowFields,
    bool PreferenceErrorsClearOnCorrection,
    bool PrimarySecondaryRolesDistinct,
    bool InputSurfacesWhitePaper,
    bool SelectionHighlightDistinct,
    bool StatusBarSurfaceErrorContrast,
    bool ReminderRadioSelectedContrast,
    bool EditorTypographyTokenized)
{
    public static CountdownEditingScenarios Failed { get; } = new(
        false, false, false, false, false, false, false, false, false, false, false);
}

// #152：主窗可操作性合同探针结果——常驻焦点环、唯一焦点描边、悬停区分、按压/禁用、
// 帮助聚焦说明、默认缩放后紧凑命中、筛选芯片与日历翻月紧凑几何。
internal sealed record MainWindowInteractionStates(
    bool FocusRingsReserveSpace,
    bool PrimaryAndPinSingleFocusStroke,
    bool NotesTabHoverDiffersFromSelected,
    bool LocalControlsPressAndDisabled,
    bool HelpFocusShowsHelpText,
    bool CompactHitTargetsMeetScaledFloor,
    bool ChipsAndCalendarNavCompact,
    bool HoverStateContrastIsPerceivable,
    bool PressedStateGeometryStable,
    bool MouseClickDoesNotLeaveFocusRing,
    bool KeyboardFocusRingShowsOnTab,
    bool SelectedTabWeightDominates,
    bool SegmentIndicatorGeometryMatches,
    bool SegmentIndicatorReducedMotionIsImmediate,
    bool SegmentIndicatorRapidSwitchStaysAligned)
{
    public static MainWindowInteractionStates Failed { get; } = new(
        false, false, false, false, false, false, false, false, false, false, false, false, false, false, false);
}

internal sealed record SegmentIndicatorScenarios(
    bool GeometryMatches,
    bool ReducedMotionIsImmediate,
    bool RapidSwitchStaysAligned);

// #242：七个子检查各在开启与关闭客户区动画两种模式下运行一次。14 个检查名钉在 RequiredChecks 里：
// 缺少的、未通过的和未登记的检查名都进 FailedChecks。
internal sealed record MainKeyboardImmediateMotionScenarios(IReadOnlyDictionary<string, bool> Checks)
{
    internal static readonly IReadOnlyList<string> RequiredChecks =
    [
        "AnimatedWorkspaceShortcutFirstFrame",
        "AnimatedWorkspaceClick",
        "AnimatedFilterShortcutFirstFrame",
        "AnimatedTagManagerShortcutFirstFrame",
        "AnimatedEscapeFromPopupFirstFrame",
        "AnimatedEscapeFromTriggerFirstFrame",
        "AnimatedFilterClick",
        "ReducedWorkspaceShortcutFirstFrame",
        "ReducedWorkspaceClick",
        "ReducedFilterShortcutFirstFrame",
        "ReducedTagManagerShortcutFirstFrame",
        "ReducedEscapeFromPopupFirstFrame",
        "ReducedEscapeFromTriggerFirstFrame",
        "ReducedFilterClick"
    ];

    public bool AllPassed => FailedChecks.Count == 0;

    public IReadOnlyList<string> FailedChecks =>
        RequiredChecks.Where(name => !Checks.TryGetValue(name, out var passed) || !passed)
            .Concat(Checks.Keys.Where(name => !RequiredChecks.Contains(name)))
            .ToArray();
}

// #148：倒计时列表可读性——徽章排他、到期文字对比、分格几何、表格数字格式（颗粒化子旗标便于定位）。
internal sealed record MainCountdownReadabilityScenarios(
    bool EncourageBadgeAbsent,
    bool ExpiredCardBackgroundsMatch,
    bool ExpiredFallbackTextsPresent,
    bool ExpiredPrimaryUsesNumberColor,
    bool ExpiredSecondaryUsesBodyColor,
    bool BlocksPairCountValid,
    bool BlocksVerticalRatioMatches,
    bool BlocksGapMatches,
    bool BlocksUnitOutsideAndColored,
    bool BlocksValueBrushAndFamily,
    bool NumericTextsMatchContract)
{
    public bool ExpiredRemainingFollowsContrast =>
        ExpiredCardBackgroundsMatch &&
        ExpiredFallbackTextsPresent &&
        ExpiredPrimaryUsesNumberColor &&
        ExpiredSecondaryUsesBodyColor;

    public bool BlocksGeometryMatches =>
        BlocksPairCountValid &&
        BlocksVerticalRatioMatches &&
        BlocksGapMatches &&
        BlocksUnitOutsideAndColored &&
        BlocksValueBrushAndFamily;

    public static MainCountdownReadabilityScenarios Failed { get; } = new(
        false, false, false, false, false, false, false, false, false, false, false);
}

internal sealed record MainCountdownBlocksProbeResult
{
    public bool PairCountValid { get; set; }
    public bool VerticalRatioMatches { get; set; } = true;
    public bool GapMatches { get; set; } = true;
    public bool UnitOutsideAndColored { get; set; } = true;
    public bool ValueBrushAndFamily { get; set; } = true;
}

internal sealed record SettingsDraftRetentionProbe(
    bool InputsRetainedOnRefresh,
    bool SavedValuesReflectedAfterSave,
    bool NegativeSalaryRejectedKeepsDraft,
    bool ZeroSalaryStillSavesAsUnset);

internal sealed record UndatedNoteEditProbe(
    bool NewNoteRejectsEmptyDate,
    bool UndatedEditSavesWithoutDate,
    bool DatedEditRejectsClearedDate,
    bool ValidationMessagesDistinguished);

internal sealed record NoteListValidationParts(
    ScrollViewer ListRegion,
    StackPanel ActiveRows,
    StackPanel CompletedRows,
    TextBox Search,
    ToggleButton CompletedSegment,
    FrameworkElement BatchActions,
    TextBlock SelectedCount);

// #250：共享表面圆角取样——Role 是 DESIGN.md §13.3 的角色（Section/Card/WindowShell/Control/Chip），
// Element 指明取样点；取不到 Border 时 Radius 为空，探针按违反项报出。
internal sealed record SurfaceRadiusSample(string Role, string Element, CornerRadius? Radius);

internal sealed record MainSurfaceEvidenceParts(
    Button SaveCountdown,
    Popup Preferences,
    Popup Filter,
    Popup TagManager,
    TagSelector CountdownTags);

internal sealed record FloatingWindowValidationScenarios(
    bool CrossDayReminderAdded,
    ReminderModeClickResult ReminderModes,
    FloatingDragInteractionExerciseResult DragInteraction,
    FloatingThemeExerciseResult ThemeExercise,
    FloatingManualPlacementExerciseResult ManualPlacement,
    FloatingUiPolishScenarios UiPolish,
    FloatingWorkspaceValidationScenarios Workspace,
    FloatingNoteSearchValidationScenarios NoteSearch,
    FloatingStableRefreshScenarios StableRefresh,
    FloatingBottomCommandScenarios BottomCommand,
    FloatingStructureScenarios Structure,
    FloatingKeyboardFocusScenarios KeyboardFocus);

internal sealed record FloatingKeyboardFocusScenarios(
    IReadOnlyList<string> CountdownsWorkspaceFailures,
    IReadOnlyList<string> NotesWorkspaceFailures,
    IReadOnlyList<string> OverflowMenuFailures,
    IReadOnlyList<string> TagSelectorFailures)
{
    public IReadOnlyList<string> Failures =>
    [
        .. CountdownsWorkspaceFailures.Select(failure => $"悬浮窗倒计时：{failure}"),
        .. NotesWorkspaceFailures.Select(failure => $"悬浮窗便签：{failure}"),
        .. OverflowMenuFailures.Select(failure => $"「…」菜单：{failure}"),
        .. TagSelectorFailures.Select(failure => $"标签选择器：{failure}")
    ];

    public bool AllPassed => Failures.Count == 0;
}

internal sealed record FloatingStructureScenarios(
    bool ShellLargeShadowRemoved,
    bool IncomeUsesTabularNumerals,
    bool ReminderRulesEntryPresent,
    bool ReminderRulesEntryVisible,
    bool ReminderRulesEntryCompact,
    bool LegacyReminderControlsAbsent,
    bool ManagerButtonPresent,
    bool NotesButtonPresent,
    bool NoteEntryControlsPresent,
    bool NoteDatePresent);

/// <summary>#212：渲染签名稳定刷新探针结果，语义见 DESIGN §10「渲染签名稳定刷新」。</summary>
internal sealed record FloatingStableRefreshScenarios(
    bool FocusStaysOnOverflowTriggerAcrossTicks,
    bool CountdownRowsPreservedAndTextUpdatesInPlace,
    bool CountdownSecondsSwitchWithoutAnimation,
    bool NoteCardInstancesPreservedAcrossTicks,
    bool RebuildRestoresFocusAndScrollByRole,
    bool HiddenSkipsRenderUntilVisible,
    bool MinimizedSkipsRenderUntilRestored)
{
    public bool AllPassed =>
        FocusStaysOnOverflowTriggerAcrossTicks &&
        CountdownRowsPreservedAndTextUpdatesInPlace &&
        CountdownSecondsSwitchWithoutAnimation &&
        NoteCardInstancesPreservedAcrossTicks &&
        RebuildRestoresFocusAndScrollByRole &&
        HiddenSkipsRenderUntilVisible &&
        MinimizedSkipsRenderUntilRestored;

    public static FloatingStableRefreshScenarios Failed { get; } = new(
        false, false, false, false, false, false, false);
}

internal sealed record FloatingBottomCommandScenarios(
    bool DefaultCollapsedInNotes,
    bool CountdownsHideCommandArea,
    bool ToggleExpandsWithFilterTags,
    bool ToggleCollapses,
    bool SubmitCollapsesAfterSuccess,
    bool ExpandedQuickAddScrollable,
    bool SettingsOpensManagerPreservingWorkspace,
    bool NoteMenuProvidesEdit,
    bool NoteMenuDeleteConfirms,
    bool PastelStampsRotate,
    bool CardSurfacesUseUnifiedVector,
    bool HandwrittenDecorationLands,
    bool QuickAddPlaceholderMirrorsManager,
    bool QuickAddToggleSecondaryWhenExpanded,
    bool NoteMenuKeyboardLifecycle,
    bool SettingsGearConcentric,
    bool QuickAddReopensAtTop)
{
    public bool QuickAddTogglePass =>
        DefaultCollapsedInNotes &&
        ToggleExpandsWithFilterTags &&
        ToggleCollapses &&
        SubmitCollapsesAfterSuccess &&
        ExpandedQuickAddScrollable &&
        QuickAddToggleSecondaryWhenExpanded &&
        QuickAddReopensAtTop;

    public bool OverflowMenuPass =>
        NoteMenuProvidesEdit &&
        NoteMenuDeleteConfirms &&
        NoteMenuKeyboardLifecycle;

    public bool PastelIndexPass =>
        PastelStampsRotate &&
        CardSurfacesUseUnifiedVector;

    public bool AllPassed =>
        DefaultCollapsedInNotes &&
        CountdownsHideCommandArea &&
        QuickAddTogglePass &&
        SettingsOpensManagerPreservingWorkspace &&
        OverflowMenuPass &&
        PastelIndexPass &&
        HandwrittenDecorationLands &&
        QuickAddPlaceholderMirrorsManager &&
        SettingsGearConcentric;
}

internal sealed record FloatingWorkspaceValidationScenarios(
    bool InitialStateMatches,
    bool SwitchingStaysSynchronized,
    bool CountdownSelectionSurvivesRefresh,
    bool NotesKeepExistingSortOrder,
    WindowValidationTextFit CountdownButtonTextFit,
    WindowValidationTextFit NotesButtonTextFit,
    WindowValidationTextFit TitleTextFit,
    WindowValidationTextFit TitleTextHeightFit,
    int CountdownCount,
    IReadOnlyList<string> CountdownTexts,
    string IncomeText,
    IReadOnlyList<string> RenderedNoteIds,
    bool IncomeHiddenWithoutSalary,
    bool IncomeRestoredWithSalary);

internal sealed record FloatingNoteSearchValidationScenarios(
    bool HiddenInCountdowns,
    bool VisibleInNotes,
    bool ExpandsAndFocuses,
    bool FiltersRenderedIds,
    bool CollapseKeepsTerm,
    bool HintReexpands,
    bool EscapeClears,
    bool EmptyState,
    bool EmptyDoesNotOverlap,
    bool ClearRestores,
    bool AddThenSearchTab,
    bool SearchBeforeFirstCard,
    bool CtrlFFromCountdowns,
    bool UsesQuickAddTheme,
    bool HintNamesDescribeAction,
    bool LongHintTermTrimsWithinSlot,
    bool NoteFilterEmptyStateDistinguished,
    bool CountdownFilterEmptyStateDistinguished,
    bool SearchButtonShowsClosedMagnifier,
    bool SearchRefreshLeavesPlacementUnchanged,
    bool ConstrainedEmptyProvidesAction)
{
    public bool AllPassed =>
        HiddenInCountdowns &&
        VisibleInNotes &&
        ExpandsAndFocuses &&
        FiltersRenderedIds &&
        CollapseKeepsTerm &&
        HintReexpands &&
        EscapeClears &&
        EmptyState &&
        EmptyDoesNotOverlap &&
        ClearRestores &&
        AddThenSearchTab &&
        SearchBeforeFirstCard &&
        CtrlFFromCountdowns &&
        UsesQuickAddTheme &&
        HintNamesDescribeAction &&
        LongHintTermTrimsWithinSlot &&
        NoteFilterEmptyStateDistinguished &&
        CountdownFilterEmptyStateDistinguished &&
        SearchButtonShowsClosedMagnifier &&
        SearchRefreshLeavesPlacementUnchanged &&
        ConstrainedEmptyProvidesAction;
}

internal sealed record WindowValidationTextFit(
    bool Fits,
    double Available,
    double Required);

internal sealed record MainUiPolishScenarios(
    bool NoteEditorFieldsDoNotOverlap,
    bool LegacyInlineReminderControlsStayHidden,
    bool NoteEditorLabelsVisible,
    bool MinimumSizeMatchesDefault,
    bool PopupKeyboardLifecycleWorks,
    bool PopupOutsideFocusPreserved,
    bool PopupTriggerSecondClickCloses,
    bool PopupEscapeFromTriggerClosesAndKeepsFocus,
    bool EmptyStatesDistinguished,
    bool NoResultsResetWorks,
    bool CountdownEmptyStatesDistinguished,
    bool CountdownEmptyPointerResetRestoresResults,
    bool CountdownEmptyKeyboardResetRestoresResults,
    bool CountdownRemainingLayoutMatches,
    IReadOnlyList<MainCountdownRemainingMeasurement> CountdownRemainingSamples,
    CountdownIncrementalRefreshProbe CountdownIncrementalRefresh,
    bool MainNoteCompletionStyleScoped,
    bool NoteSearchSyncsFromSharedFilter,
    MainNoteListPolishScenarios NoteListPolish,
    MainVisualChromeScenarios VisualChrome);

/// <summary>#153：便签列表排版 / 芯片 / 空态 / 筛选标签 / 键盘与间距 token 探针结果。</summary>
internal sealed record MainNoteListPolishScenarios(
    bool SpacedChineseDateEverywhere,
    bool BodyLineHeightSeparatesSummary,
    bool RowTitleFallsToBlockTitleLevel,
    bool TagChipSingleLineEllipsisWithFullText,
    bool EmptyStateTextAllowsWrap,
    bool FilterDateHasVisibleLabel,
    bool MainNoteRowActionsKeyboardWorks,
    bool CardSpacingConsumesTokens,
    bool FilterPopupTabCyclesInsideLayer,
    bool TagManagerPopupTabCyclesInsideLayer,
    bool TagSelectorPopupTabCyclesInsideLayer);

/// <summary>
///     #154：视觉铬探针结果——漏斗实心可识别、图标描边统一无重复搜索镜、矢量窗铬、
///     激活胶囊全圆角、倒计时页手写体装饰层化、DWM 原生圆角与系统阴影、页签在装饰带之上。
/// </summary>
internal sealed record MainVisualChromeScenarios(
    bool FilterFunnelIconSurvivesAliasedCapture,
    bool NotesSearchDuplicateMagnifierRemoved,
    bool MainWindowChromeButtonsUseVectorPaths,
    bool SegmentActivePillsUseFullRoundedCorners,
    bool CountdownHandwrittenDecoOutOfFormMeasurement,
    bool MainWindowSquareChromeNoTransparency,
    bool TabsRenderAboveDecorationBand,
    bool DecorationBandCharactersUnobstructed,
    bool MainCommandIconsUseVectorPaths);

internal sealed record CountdownIncrementalRefreshProbe(
    bool IdentityPreserved,
    bool SecondsSwitchWithoutAnimation,
    bool FocusPreserved,
    bool NonZeroScrollPreserved,
    bool PointerStatePreserved,
    bool CollectionChangeRebuilt,
    bool FilterChangeRebuilt,
    bool PrecisionChangeRebuilt,
    bool ExpiryChangeRebuilt,
    bool ExpiryBackgroundFlipped,
    bool ExpiryRemainingTextFlipped,
    double ScrollOffsetBefore = 0,
    double ScrollOffsetAfterTick = 0,
    double ScrollableHeightBefore = 0)
{
    public bool ExpiryVisualsFlipTogether =>
        ExpiryBackgroundFlipped && ExpiryRemainingTextFlipped;

    public bool TriggerMatrixRebuilt =>
        CollectionChangeRebuilt &&
        FilterChangeRebuilt &&
        PrecisionChangeRebuilt &&
        ExpiryChangeRebuilt;

    public static CountdownIncrementalRefreshProbe Failed { get; } = new(
        false, false, false, false, false, false, false, false, false, false, false);
}

internal sealed record MainCountdownRemainingMeasurement(
    string Precision,
    string RecordName,
    string ExpectedText,
    string RenderedText,
    double ColumnWidth,
    double ActualColumnWidth,
    double ActualWidth,
    double RequiredWidth,
    double FontSize,
    bool IsRightAligned,
    bool IsSingleLineAndUntrimmed,
    bool IsFullyVisible,
    bool UsesTabularNumerals,
    bool PreferenceSaved,
    bool IsPrimary,
    double ValueFontSize,
    double TitleFontSize,
    string RenderedBlockText,
    bool BlocksFullyVisible);

internal sealed record FloatingUiPolishScenarios(
    bool DatePickerKeyboardLifecycleWorks,
    bool FieldErrorsAppearAtSource,
    bool CorrectedFieldErrorsClearLiveMessage);

internal sealed record PopupFocusExerciseResult(
    bool EscapeReturnsFocus,
    bool OutsideFocusPreserved,
    bool TriggerSecondClickCloses,
    bool EscapeFromTriggerClosesAndKeepsFocus);

internal sealed record DatePickerPointerExerciseResult(
    bool TextBoxPresent,
    bool PressInjected,
    bool PressDidNotOpen,
    bool ReleaseInjected,
    bool ReleaseOpened,
    bool ReleaseHandled,
    bool ThemedPopupOpened);

internal sealed record ComboBoxPointerExerciseResult(
    bool TextSurfacePresent,
    bool PressInjected,
    bool PressDidNotOpen,
    bool ReleaseInjected,
    bool ReleaseOpened,
    bool ReleaseHandled,
    bool ArrowPressOpens,
    bool KeyboardF4Opens,
    bool KeyboardAltDownOpens,
    bool KeyboardArrowsKeepOpen,
    bool DisabledClickDoesNotOpen,
    bool PopupItemClickSelects,
    bool Attached,
    bool ArrowColumnUnchanged,
    bool ArrowIsNotTabStop,
    bool KeyboardEscapeCloses = false);

internal sealed record NoteExerciseResult(
    bool DateRequired,
    bool AddedViaClick,
    bool DateViaPicker,
    bool ReminderViaSelector,
    bool CompletionViaCheckbox);

internal sealed record ReminderModeClickResult(
    bool NoReminder,
    bool OnceReminder,
    bool RepeatingReminder)
{
    public static ReminderModeClickResult NotRun { get; } = new(false, false, false);
}

internal sealed record FloatingDragInteractionExerciseResult(
    bool CoversWindowBackground,
    bool ReceivesPointerGesture,
    bool RequestsNativeWindowDrag,
    bool SyntheticGestureDoesNotClaimPhysicalCompletion,
    bool DragAttemptClampsToWorkArea,
    bool InteractiveControlsDoNotRequestWindowDrag,
    bool ExcludesInteractiveControls);

internal sealed record FloatingManualPlacementExerciseResult(
    bool PersistsAndRemainsVisibleAfterRefresh);

internal sealed record FloatingThemeExerciseResult(
    IReadOnlyList<string> BoundaryModes,
    IReadOnlyList<string> PanelColors,
    IReadOnlyList<string> PlushGlowColors,
    IReadOnlyList<string> MascotPresentationModes,
    bool RasterMascotPresentationMatches,
    bool TextContrast,
    bool SurfacesFollowActiveTheme,
    bool PlushSceneFollowsActiveTheme)
{
    public bool PlushSceneFollowsDayTheme => PlushSceneFollowsActiveTheme;
}

internal sealed record FloatingQuickAddThemeProbeResult(
    IReadOnlyDictionary<string, bool> Checks,
    IReadOnlyList<FloatingQuickAddThemeProbeDiagnostic> Diagnostics)
{
    public IReadOnlyList<string> FailedChecks => FloatingWindowValidationScenariosRunner.RequiredQuickAddThemeChecks
        .Where(name => !Checks.TryGetValue(name, out var passed) || !passed)
        .ToArray();

    public bool Passed => FailedChecks.Count == 0;
}

internal sealed record FloatingQuickAddThemeProbeDiagnostic(
    string Check,
    string Control,
    string ResourceKey,
    string ExpectedResource,
    string ActualResource,
    bool ResourceReferenceMatches,
    bool ElementDeclaresResource,
    bool UsesFloatingBodyScrollerScope,
    bool PopupIsOpen,
    bool TemplatePresent,
    string TemplateParts,
    string ElementState);

internal sealed record FloatingQuickAddPaletteBindingResult(
    bool InputSurfaceMatches,
    bool InputTextMatches,
    bool ErrorTextMatches)
{
    public IReadOnlyList<string> FailedChecks => new[]
    {
        (nameof(InputSurfaceMatches), InputSurfaceMatches),
        (nameof(InputTextMatches), InputTextMatches),
        (nameof(ErrorTextMatches), ErrorTextMatches)
    }.Where(pair => !pair.Item2).Select(pair => pair.Item1).ToArray();

    public bool Passed => FailedChecks.Count == 0;
}

internal sealed record FloatingQuickAddPaletteMapping(
    string InputSurfaceResourceKey,
    string InputTextResourceKey,
    string ErrorTextResourceKey,
    string ReminderTextResourceKey,
    string ReminderErrorResourceKey);

internal sealed record FloatingQuickAddPaletteBindingValidation(
    string Theme,
    FloatingQuickAddPaletteMapping Expected,
    FloatingQuickAddPaletteMapping Actual,
    FloatingQuickAddPaletteBindingResult Gates);

internal static class FloatingQuickAddPaletteBindings
{
    private const string DayInputSurface = "PanelBrush";
    private const string DayInputText = "FloatingDayNoteInputTextBrush";
    private const string DayError = "FloatingDayErrorBrush";
    internal static IReadOnlyList<string> KnownResourceKeys { get; } =
    [
        DayInputSurface,
        DayInputText,
        DayError
    ];

    internal static FloatingQuickAddPaletteMapping Expected() =>
        new(DayInputSurface, DayInputText, DayError, DayInputText, DayError);

    internal static FloatingQuickAddPaletteBindingResult Evaluate(
        FloatingQuickAddPaletteMapping actual)
    {
        var expected = Expected();
        return new FloatingQuickAddPaletteBindingResult(
            string.Equals(
                actual.InputSurfaceResourceKey,
                expected.InputSurfaceResourceKey,
                StringComparison.Ordinal),
            string.Equals(
                actual.InputTextResourceKey,
                expected.InputTextResourceKey,
                StringComparison.Ordinal) &&
            string.Equals(
                actual.ReminderTextResourceKey,
                expected.ReminderTextResourceKey,
                StringComparison.Ordinal),
            string.Equals(
                actual.ErrorTextResourceKey,
                expected.ErrorTextResourceKey,
                StringComparison.Ordinal) &&
            string.Equals(
                actual.ReminderErrorResourceKey,
                expected.ReminderErrorResourceKey,
                StringComparison.Ordinal));
    }
}
