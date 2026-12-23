using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows;
using MinminCountdown;

namespace MinminCountdown.WindowVerification;

internal static class Program
{
    internal const string ViewportFactName = "MainEmptyStatesFitListViewport";
    internal const string GuidanceFactName = "MainEmptyStatesGuideToSingleAddEntry";
    internal const string OverflowFactName = "MainListOverflowScrollsAndReachesActions";
    internal const string FloatingSmokeFactName = "FloatingWindowRendersAndFindsManagerButton";
    internal const string FloatingNoteSearchFactName = "FloatingNoteSearchExpandsAndFocusesWithoutReentry";
    internal const string ReminderCenterSmokeFactName = "ReminderCenterRendersAndFindsAcknowledgeAll";
    internal const string ReminderCenterLongTitleFactName = "ReminderCenterLongTitleDisclosure";
    internal const string ReminderCenterTwoRowLayoutFactName = "ReminderCenterTwoRowLayoutAndLazyCustomSnooze";
    internal const string ReminderCenterSnoozeMenuFactName = "ReminderCenterSnoozeMenuBehaviorAndDomainSemantics";
    internal const string ReminderCenterLeftAxisFlowAndMotionMenuFactName = "ReminderCenterLeftAxisFlowAndMotionMenu";
    internal const string ReminderCenterCreamPolishAndRightAxisFactName = "ReminderCenterCreamHierarchyGhostActionsAndRightAxisLock";
    internal const string ReminderRulesEditorSmokeFactName = "ReminderRulesEditorRendersAndFindsMode";
    internal const string ConfirmationDialogSmokeFactName = "ConfirmationDialogRendersAndFindsCancel";
    internal const string RuleEditorPrimaryAndDirtyFactName = "ReminderRulesEditorSinglePrimaryActionAndDirtyAccept";
    internal const string RuleEditorLayoutAndReachabilityFactName = "ReminderRulesEditorContentSizedListAndReachableActions";
    internal const string ReminderRulesEditorHeaderCardsPlaceholdersAndUnitsFactName = "ReminderRulesEditorHeaderCardsPlaceholdersAndUnits";
    internal const string RuleEditorPlainLabelsFactName = "ReminderRulesEditorPlainLanguageLabelsAndAccessibility";
    internal const string RuleEditorLivePreviewFactName = "ReminderRulesEditorLivePreviewMatchesSavedSummary";
    internal const string FloatingQuickAddErrorLayoutFactName = "FloatingQuickAddActionPinnedInErrorState";
    internal const string SecondaryDwmSupportedFactName = "SecondaryWindowsUseDwmRoundedChromeAndBorderColor";
    internal const string SecondaryDwmFallbackFactName = "SecondaryWindowsFallbackSquareChromeWhenDwmUnsupported";
    internal const string MainWindowDwmBorderFactName = "MainWindowDwmWarmBorderRequestAndFallback";
    internal const string ConfirmationDialogTitleFactName = "ConfirmationDialogTitleAppearsOnce";
    internal const string ConfirmationDialogResourcesFactName = "ConfirmationDialogReusesLocalWpfUiResources";
    internal const string ConfirmationDialogNativeChromeFactName = "ConfirmationDialogUsesNativeWarmChromeAndSingleSurface";
    internal const string StartupDialogsNativeChromeFactName = "StartupDialogsUseNativeWarmChromeStylesAndDrag";
    internal const string MainTagRenameSyncFactName = "MainTagRenameSyncsAcrossAllSurfaces";
    internal const string InputFocusAndErrorFactName = "MainCountdownInputFocusAndErrorStates";
    internal const string SharedScrollBarGeometryFactName = "SharedScrollBarRestingThinAndExpandBehavior";
    internal const string SharedScrollBarMotionFactName = "SharedScrollBarMotionAndInteractionsWork";
    internal const string FloatingBottomStatusAutomationFactName = "FloatingBottomStatusPublicAutomationTree";
    internal const string DisabledStateUnifiedFactName = "DisabledStateUnifiedAndPreserved";
    internal const string MainAlignmentAndNoteRowsFactName = "MainWindowCommandBarHeaderAndNoteRowsAligned";
    internal const string MainCoastFactName = "MainCoastWorkbenchAndNearestCountdown";
    internal const string MainWorkspaceSlidingPillFactName = "MainWorkspaceSlidingPillGeometryFocusAndContrast";
    internal const string MainNotesSlidingPillGeometryFactName = "MainNotesSlidingPillGeometryBordersAndContrast";
    internal const string MainNotesSlidingPillDynamicFactName = "MainNotesSlidingPillDynamicCountGeometry";
    internal const string MainEmptyAndHighContrastRibbonFactName = "MainWindowEmptyStateAffordanceAndHighContrastRibbonCollapse";
    internal const string FloatingWorkdayCompletionFactName = "FloatingWorkdayCompletionBottomNoDuplicateAndCardMask";
    internal const string RuleEditorFixedIntervalNumericFactName = "ReminderRulesEditorFixedIntervalNumericInput";
    internal const string RuleEditorFixedIntervalVisualFactName = "ReminderRulesEditorFixedIntervalVisualAndIsolationContract";
    internal const string OverlaySurfaceBordersFactName = "OverlaySurfaceBordersMeetContrastWithoutShadow";
    internal const string FilterMatchModeAndFocusFactName = "FilterMatchModeDisclosureAndOverlayFocusLifecycle";
    internal const string DatePickerSingleBoxGeometryFactName = "DatePickerSingleBoxGeometryAndFocus";
    internal const string DatePickerSingleBoxInteractionFactName = "DatePickerSingleBoxInteractionAndLongestDateFit";
    internal const string MainNoteSearchCoalesceFactName = "MainNoteSearchCoalescesAndPreservesTagControls";
    internal const string MainHiddenDeferRefreshFactName = "MainWindowHiddenDefersRebuildsAndRefreshesFirstFrame";
    internal const string SpacingTokensWiredFactName = "SpacingTokensWiredAcrossWindows";
    internal const string TagManagerAutoSaveFactName = "TagManagerAutoSaveOnEnterAndBlur";
    internal const string TagManagerErrorsEscDeleteFactName = "TagManagerRenameErrorsEscDiscardAndDelete";
    internal const string FloatingNoteOverflowNativeAndLazyFactName = "FloatingNoteOverflowMenuNativeAndLazy";
    internal const string FloatingNoteOverflowInteractionsAndMotionFactName = "FloatingNoteOverflowMenuInteractionsAndMotion";
    internal const string CountdownDeadlineTimeTypingFactName = "MainCountdownDeadlineTimeTypingAndStepping";
    internal const string CountdownDeadlineTimeValidationFactName = "MainCountdownDeadlineTimeValidationAndAccessibility";
    internal const string RuleEditorRepeatAndLeadNumericFactName = "RuleEditorRepeatAndLeadNumericInputs";
    internal const string MonthlySalaryDecimalAndDownstreamFactName = "MonthlySalaryDecimalInputAndDownstreamContract";
    internal const string RuleEditorTimeInputFactName = "RuleEditorTimeInputTypingValidationAndPreview";
    internal const string ReminderCenterCustomSnoozeTimeInputFactName = "ReminderCenterCustomSnoozeTypeableTimeInput";
    internal const string MainWorkHoursTimeInputFactName = "MainWorkHoursTypeableTimeInputAndValidation";
    internal const string SharedIconGeometriesFactName = "SharedIconGeometriesFrozenAndDeduplicated";
    internal const string VectorizedTextGlyphIconsFactName = "VectorizedTextGlyphIconsPreserveAccessibilityAndGeometry";
    internal const string MainAndFloatingFormErrorBordersFactName = "MainAndFloatingFormErrorBordersSpread";
    internal const string SecondaryWindowsFormErrorBordersFactName = "SecondaryWindowsFormErrorBordersSpread";
    internal const string ViewModelSourceGeneratorsFactName = "ReminderViewModelsUseSourceGeneratorsWithoutBehaviorDrift";
    internal const string FloatingNoteBodyWidthOptionBGeometryFactName = "FloatingNoteBodyWidthOptionBGeometryAndDateStrip";
    internal const string FloatingNoteBodyWidthOptionBScrollSearchFactName = "FloatingNoteBodyWidthOptionBScrollSearchTagsAndSticky";
    internal const string FloatingVectorCardSurfacesFactName = "FloatingVectorCardSurfacesGeometryAndContrast";
    internal const string ThemeLayeredControlSurfacesFactName = "ThemeLayeredControlSurfacesAndContrast";
    internal const string FormControlSurfaceAlignmentFactName = "FormControlSurfaceAlignmentAndFocusRingOutset";
    internal const string TextBoxSinglePaddingFactName = "TextBoxSinglePaddingAndPlaceholderAlignment";
    internal const string MotionFoundationFactName = "WorkspaceAndDedicatedCheckboxMotionWired";
    internal const string MainWindowIssue362PolishFactName = "MainWindowPopupAxesFilterPreferencesHeaderAndMotion";
    internal const string MainWindowIssue363PolishFactName = "MainWindowNoteEditorSearchBatchAndGroupMotion";
    internal const string MainWindowIssue364PolishFactName = "MainTagPaletteChipsGhostActionsHeroAndStatus";
    internal const string Issue365ScrollContextFactName = "FloatingStickyDateStripAndSharedScrollContextHint";
    internal const string DuskFactName = "FloatingDuskWorkdayReadingAndContrast";
    internal const string Issue366CountdownClosureFactName = "FloatingWorkdayCompletionCeremonySecondaryRailsAndStableEarnings";

    private const string ViewportFactMeaning =
        "两个列表的首次、筛选无结果与分段无内容空态在首选、工作区缩小、720×560 与 DPI 变化窗口里都没有虚假滚动范围，" +
        "在列表实际视口居中且滚进窗口后完整可见（#248）";
    private const string GuidanceFactMeaning =
        "首次空态给说明与只聚焦表单、保留草稿的轻量填写引导，筛选无结果只给重置且重置恢复结果，" +
        "分段无内容说明记录在另一分段，空态里没有写着「添加」的第二个入口（#248）";
    private const string OverflowFactMeaning =
        "两个列表真实溢出时保留滚动条，滚轮、thumb 与 PageDown 能滚动并到底，末行与每行操作都能滚进视口（#248）";
    private const string FloatingSmokeFactMeaning =
        "悬浮窗在隔离桌面完成首帧，并能按自动化标识找到“打开管理窗口”按钮（#297）";
    private const string FloatingNoteSearchFactMeaning =
        "悬浮窗从 Ctrl+F、搜索按钮和提示条词钮展开搜索都在布局后聚焦输入框，连续触发不在入口返回前重入；" +
        "#366 补齐 14x14 放大镜、32 DIP 文本/占位、非空 28x28 清除与清空保焦、28 DIP 底栏蜜桃激活槽、" +
        "140 字无断行词末尾可达且不被清除钮遮碰、101 字提示 310 DIP 省略及可中断高度揭示，共享搜索词与 Esc 语义不变";
    private const string ReminderCenterSmokeFactMeaning =
        "提醒中心在隔离桌面完成首帧，并能按自动化标识找到“全部知道了”按钮（#297）";
    private const string ReminderCenterLongTitleFactMeaning =
        "长标题在真实提醒中心收起为两行省略，键盘展开/收起显示全文并同步可访问名，整行保留完整正文；" +
        "相对时间原位更新不改展开状态、焦点或滚动（#321）";
    private const string ReminderCenterTwoRowLayoutFactMeaning =
        "提醒中心在默认 460 与最小 400 DIP 宽度下动作区恰为两行，两行左缘对齐、互不重叠且不裁切，第二行保持固有宽度；" +
        "条目不预创建自定义稍后控件，首次选「自定义」才创建并展开日期、时分与确认按钮，无效自定义时间错误紧邻其下（#320）";
    private const string ReminderCenterSnoozeMenuFactMeaning =
        "提醒中心稍后提醒菜单应用 #360 纯暖瓷 Surface/透明安全槽/暖棕阴影与菜单项透明零框，五项齐全且「明天 09:00」与「自定义」之间有不可聚焦 1 DIP 暖粉分隔线；" +
        "角色为 Menu/MenuItem，支持方向键/Enter/Esc 与 Esc 回焦，选预设一次完成稍后；送达、失败重试与关闭语义不变（#320/#360）";
    private const string ReminderCenterLeftAxisFlowAndMotionMenuFactMeaning =
        "提醒中心便签来源 40x40 DIP 容器带 1 DIP 暖边，文档 18x18 等比居中，打开来源 14x14 等比缩放；" +
        "原计划时间在 460 DIP 同行、400 DIP 将「（北京时间）」整体换行，标题、计划时间、两行动作与自定义稍后表单共享左轴；" +
        "稍后菜单使用 MotionContextMenu，真实 140/90ms 锚定缩放与淡入淡出、顶层 HWND、键盘 Enter/Esc 回焦及 reduced-motion 即时路径均通过（#367）";
    private const string ReminderCenterCreamPolishAndRightAxisFactMeaning =
        "提醒中心采用暖奶油窗底与清透暖瓷卡片色温层级、顶栏计数胶囊与幽灵收起、12/8 DIP 同心圆角、紧凑主次与第二行幽灵延伸动作及 460x520 首屏双卡容量；" +
        "外置窄轨纵向滚动槽按可见性动态同步 12/2 DIP 右边距，使单条无溢出与十条以上溢出在 460/400 DIP 宽度下卡片右外缘均与收起按钮右外缘对齐在 0.5 DIP 内，" +
        "静止浅陶土滑块保 8 DIP 间隙、悬停命中轨或拖动展开点亮强调色并适配系统对比度与边缘渐隐（#370/#375）";
    private const string ReminderRulesEditorSmokeFactMeaning =
        "规则编辑器在隔离桌面完成首帧，并能按自动化标识找到“提醒规则类型”下拉框（#297）";
    private const string ConfirmationDialogSmokeFactMeaning =
        "确认框在隔离桌面完成首帧，并能按自动化标识找到“取消”按钮（#297）";
    private const string RuleEditorPrimaryAndDirtyFactMeaning =
        "规则编辑器仅窗口级「完成」使用实心主行动，表单提交为次级按钮；有未提交输入时点「完成」自动提交有效输入、拦住无效输入并保留草稿，不悄悄丢弃（#322）";
    private const string RuleEditorLayoutAndReachabilityFactMeaning =
        "规则编辑器在少规则与多规则下列表按内容取高、超上限后列表内滚动、列表与表单间距不超过区块间距、初始高度随内容且不超上限，688/826/1032 DIP 工作区高度下底部按钮与缩放手柄均可达，且取消、8 条上限与字段校验位置不变（#322）";
    private const string ReminderRulesEditorHeaderCardsPlaceholdersAndUnitsFactMeaning =
        "提醒规则编辑器标题保留并将 0/8 条计数胶囊化，36x36 DIP 关闭按钮排除拖拽命中且与底部取消/Esc 一样放弃草稿；" +
        "空态暖白浅卡、规则卡与独立暖白表单卡分层，无 min/max 窗口样式；月日 13x13 glyph 与「选择月份/选择日期」静默占位在未选、选择及清空恢复时正确，" +
        "固定间隔和倒计时提前量显示分钟，日历周期单位实时切换天/周/个月/年（#367）";
    private const string RuleEditorPlainLabelsFactMeaning =
        "规则编辑器表单不再出现“日历频率 / 重复间隔 / 日历选择”等实现用语，改用最终日常词表；字段可访问名与可见标签一致且 LabeledBy 关系保持完整；四个规则类型名、类型化领域记录、规则 ID 与持久化 JSON 不变（#323）";
    private const string RuleEditorLivePreviewFactMeaning =
        "规则编辑器表单中的一句话预览随所有输入实时更新，在四类规则与各日历周期下均与保存后规则行摘要完全一致，并在输入未补全或越界时给出清晰提示、适配系统高对比度（#323）";
    private const string FloatingQuickAddErrorLayoutFactMeaning =
        "悬浮窗快速新增使用 319 DIP 纯暖白固定闭环外壳、四边 1 DIP/6 DIP 圆角/12 DIP 阴影、24 DIP 顶壳与固定 18x3 珊瑚短标；" +
        "字段区接入共享滚动渐隐而底栏及 1 DIP 分隔固定；提醒按钮含铃铛和动态条数，零规则摘要折叠，显隐复用可中断 HeightRevealMotion；" +
        "原有出错可达、展开回顶、170 DIP 限高与 Tab 顺序不变（#318/#366）";
    private const string SecondaryDwmSupportedFactMeaning =
        "提醒中心与规则编辑器改为不透明无边框窗口，支持系统窗铬时请求系统圆角、投影与 1 DIP 暖色边框并随系统对比度切换同步更新；提醒中心不抢焦点/不置顶/头部拖动/右上首次放置保留手动位置，规则编辑器居中/夹取/高度与缩放手柄可达均保持不变（#324）";
    private const string SecondaryDwmFallbackFactMeaning =
        "系统不支持 DWM 圆角、投影或边框色时（较旧 Windows、DWM 返回失败或抛出异常），提醒中心与规则编辑器均照常显示并可操作，保持非分层不透明与直角回退，由内容边界承担 1 DIP 暖边，并写出与管理窗口同类的回退诊断事件（#324）";
    private const string MainWindowDwmBorderFactMeaning =
        "管理窗口首个 HWND 初始化在支持环境请求 DWMWA_BORDER_COLOR=当前 PeachLineColor 的原生 1 DIP 暖粉边；不支持系统不调用，仅边框返回失败时保留既有圆角/投影、记录 MainWindowDwmBorderColorFallback 且不抛异常（#360）";
    private const string ConfirmationDialogTitleFactMeaning =
        "确认框标题在可见树只出现一次，窗口名称不变；危险删除/退出使用砖红警示圆标、普通完成使用暖珊瑚对勾圆标，均不进入自动化朗读树，正文行高 24 DIP；" +
        "取消仍是唯一安全默认、Enter/Esc 不执行危险动作且自动化标识不变（#314/#368）";
    private const string ConfirmationDialogResourcesFactMeaning =
        "连续打开多个确认框复用同一份局部 WPF-UI 资源字典，WPF-UI 资源不进入应用级资源；运行中切换系统对比度配色后已开与新开确认框配色正确、纯装饰语义圆标隐藏，" +
        "关闭系统对比度后圆标与暖粉日间配色恢复（#314/#368）";
    private const string ConfirmationDialogNativeChromeFactMeaning =
        "危险删除/退出与普通完成确认在支持 DWM 时请求系统圆角、柔和阴影与 PeachLine COLORREF 原生 1 DIP 暖边；不支持或仅原生暖边失败时由唯一内容根承担 8 DIP 圆角与 1 DIP 暖边，无框套框；" +
        "危险/完成语义圆标不进入自动化树、正文 24 DIP、取消保持 Enter/Esc 安全默认（#368）";
    private const string StartupDialogsNativeChromeFactMeaning =
        "设置恢复与单实例激活失败窗请求 DWM 圆角、阴影与 FloatingCoastRule 原生边框。回退时内容根绘制 8 DIP 圆角与单层 1 DIP 边框。" +
        "靛蓝主按钮与珍珠白次按钮用 9 DIP 圆角，只有标题空白可拖动。恢复窗初始聚焦退出，核对备份读回、失败回滚、恢复播报及已有实例唤起（#368/#406）";
    private const string DuskFactMeaning =
        "夏季工作日 16:31:24 显示 01 时 28 分 36 秒，下一秒原位更新。核对实际工时车位、分段光照、补班与休息日、跨年日历恢复、焦点和系统对比度（#382/#383）";
    private const string MainTagRenameSyncFactMeaning =
        "标签管理改名后，管理窗口倒计时行、便签卡、筛选标签与标签选择器立即显示新名称，倒计时行同步更新标签名称与颜色且行的其他内容、键盘焦点和滚动位置不变（#298）";
    private const string InputFocusAndErrorFactMeaning =
        "文本框、下拉框与日期框使用 #357 InputSlotHoverBorderBrush 悬停边和主行动色焦点；倒计时编辑器的有效焦点、错误无焦点与错误有焦点" +
        "分别为 2/1/2 DIP 且不挤布局，首错聚焦、修正即清、帮助文本与礼貌播报保持，系统对比度映射不同系统角色（#303/#357）";
    private const string SharedScrollBarGeometryFactMeaning =
        "共享滚动条在管理窗口列表与窗口级滚动、提醒中心、规则编辑器与弹层内静止可见宽 4 DIP、悬停命中轨或拖动展开到 10 DIP、命中轨保持 10 DIP 且颜色对邻近表面对比度不低于 3:1，悬浮窗 4 DIP 滚动条不变（#306）";
    private const string SharedScrollBarMotionFactMeaning =
        "共享滚动条展开与收起仅以变换消费 MotionHoverDuration 缓出过渡并在系统关闭动画时直接到位，滚轮、拖动滑块、键盘翻页与点击轨道翻页照常可用（#306）";
    private const string FloatingBottomStatusAutomationFactMeaning =
        "悬浮窗底部状态以互斥的鼓励语无 peer 元素与可朗读/可调用状态元素进出自动化树；鼓励语不在树中，金额与日历状态名称同步，" +
        "遮罩态子树不泄密且指针与键盘均可切换；#366 金额显示/遮罩同为半角 ¥、同字族字重与宽度，至少 3ch 数字槽加空白区，" +
        "可点击时真实 hover 加深并在离开恢复，三模式往返同步，直播区播报正常工作（#316/#366）";
    private const string DisabledStateUnifiedFactMeaning =
        "全部受影响控件的禁用透明度与系统对比度分支收为单一可复用定义；日间与系统对比度（含换色与恢复）下禁用外观、分段样式继承保留与退出确认死代码删除均通过（#310）";
    private const string MainAlignmentAndNoteRowsFactMeaning =
        "管理窗口命令栏三枚命令按钮等高居中并与数量文字共用垂直中线、右缘对齐内容区右缘，页签对称槽保持 51 DIP 外部高度；" +
        "切页前后主标题水平位置不变并保留两页标题装饰；便签新增与编辑态正文列吸收剩余宽度、行尾留白等于行首留白且取消内边距与次级按钮一致（#304）";
    private const string MainWorkspaceSlidingPillFactMeaning =
        "管理窗口工作区页签使用 #362 的 216×50 对称暖边槽、共享 14x14 图标与底层 38/19 PinkTint 滑动胶囊；胶囊与 Surface 重合、不可命中且退出自动化树，" +
        "选中/未选中 hover、单层焦点环、reduced pointer 点击与 Ctrl+1/2/隐藏揭示的首个真实 Rendering 帧及系统对比度 2 DIP Highlight 往返均符合 #337，命令栏和内容区零漂移";
    private const string MainNotesSlidingPillGeometryFactMeaning =
        "便签未完成/已完成工具条保持 42 DIP 并与搜索同中线，对称 CardAlt/PeachLine 槽承载底层 32/16 PeachTint 滑动胶囊；" +
        "两段无 #707070 冷灰边，保留 #363 的 3×12/左距 11/圆角 1.5 暖橙短轨、完整数量徽章、hover、Tab 与可访问名，reduced pointer 点击后的首个真实 Rendering 帧即目标几何且无 Width/Translate 时钟，系统对比度 2 DIP Highlight 往返符合 #338";
    private const string MainNotesSlidingPillDynamicFactMeaning =
        "新增、完成、撤销与筛选让便签计数经过 0、9、113 等位数变化时，变更前订阅的首个真实 Rendering 帧即证明激活段自身 Width 与非激活兄弟变宽造成的 X 移动都即时清钟贴合，" +
        "不再播放 160ms，数量徽章始终完整位于胶囊内部（#338）";
    private const string MainEmptyAndHighContrastRibbonFactMeaning =
        "管理窗口首次空态填写引导常态可辨认为可点（暖粉底色、#357 SecondaryCapsuleBorderBrush 轻柔暖边、≥7:1 浓墨图文与方向提示、悬停/焦点/系统对比度），点击只聚焦表单输入不新增不清草稿；" +
        "系统对比度开启时装饰带布局空间收起不留空白，关闭后恢复原样（#304/#357）";
    private const string FloatingWorkdayCompletionFactMeaning =
        "下班收尾期间悬浮窗底部改为鼓励语并退出自动化树、不含金额文字；收尾卡内金额支持指针、键盘回车/空格与自动化 Invoke 切换遮罩且遮罩态子树与 ToolTip 不泄密、焦点环规范且状态不持久化；" +
        "月薪为零时折叠金额行、不复读底栏鼓励文案且不伪造金额或遮罩按钮，下班起点、北京时间次日零点终点、筛选与日历未覆盖当年守卫均保持不变（#317）";
    private const string RuleEditorFixedIntervalNumericFactMeaning =
        "规则编辑器固定间隔支持上下键与滚轮在 1 到 1440 整数范围内增减、超出范围或非法输入当场提示且错误文案不变；ViewModel 属性为可空数值且对外保存、脏态与预览行为不变（#330）";
    private const string RuleEditorFixedIntervalVisualFactMeaning =
        "规则编辑器固定间隔输入满足单层焦点描边、暖金焦点与危险错误边框（不挤布局）、对比度基线、系统对比度主题、可见标签 LabeledBy 关系，且 WPF-UI 资源不进入应用级资源、其他窗口外观不受影响（#330）";
    private const string OverlaySurfaceBordersFactMeaning =
        "筛选、标签管理、显示设置与标签选择四个业务弹层（含主窗两处与浮窗一处标签选择器）及共享下拉/日历均有左右 10、上 6、下 14 DIP 透明安全槽，" +
        "真实可视 Surface 为 #FFFFFE 配 1 DIP #E6CBC0 和 #1E3B190D/20/6/270° 暖棕弥散阴影，外槽尺寸比 Surface 增加 20×20 DIP；" +
        "系统高对比开启与换色时去阴影并映射 Window/WindowText 1 DIP 硬边，关闭后完整恢复（#360；沿用原事实 ID）";
    private const string FilterMatchModeAndFocusFactMeaning =
        "筛选弹层仅在已选不少于两个具体标签时显示并可聚焦匹配方式（默认任一匹配），0/1 个标签或「无标签」时完全折叠且不可聚焦；" +
        "「无标签」位于同标签芯片组并与具体标签互斥，筛选结果语义不变；四类弹层均保持打开聚焦首项、层内 Tab 循环与 Esc 关闭返焦生命周期（#305）";
    private const string DatePickerSingleBoxGeometryFactMeaning =
        "六处日期框均采用单一外框且与下拉框高度、圆角与箭头列宽一致，箭头位于边界之内、无内层双边与缝隙；" +
        "整框键盘焦点只画单层边界（有效暖金/错误危险色且不挤布局、系统对比度可区分、禁用态同步），箭头按钮仍为 Tab 停靠点（#312）";
    private const string DatePickerSingleBoxInteractionFactMeaning =
        "六处日期框均支持点击文字区与箭头打开主题化日历并渲染 7+6×7 月视图，保持只读中文日期格式、Esc 取消并还原旧日期、日历方向键导航与焦点归还，" +
        "且最长日期「2031 年 12 月 31 日」在全部六处完整无裁切（含规则编辑器最小宽与提醒中心最小宽）（#312）";
    private const string MainNoteSearchCoalesceFactMeaning =
        "管理窗口便签搜索连续输入合并约 150 毫秒后仅渲染一次，按 Enter 立即单次渲染无重复尾随，清除与悬浮窗共享筛选同步双向一致；" +
        "搜索不重建标签选择器、筛选标签和标签管理行，仅标签集合变化时更新（#302）";
    private const string MainHiddenDeferRefreshFactMeaning =
        "管理窗口隐藏期间多次工作区改动不重建行控件并保留未保存草稿与筛选条件，经提醒“打开来源”、悬浮窗入口和托盘菜单重新显示时在首帧前仅刷新一次且首帧内容与最新设置一致（#302）";
    private const string SpacingTokensWiredFactMeaning =
        "SpacingUnit/SpacingFieldRow/SpacingBlockGap/SpacingCardPadding 四个间距 token 在主窗口、悬浮窗、提醒中心、规则编辑器与标签选择器" +
        "的同值同义位置真正消费资源值，碰巧同值但语义不同的字面量保持不变，默认值几何与现役一致（#311）";
    private const string TagManagerAutoSaveFactMeaning =
        "标签管理行移除“保存”按钮并保留“删除”与新建流程；名称输入框按 Enter 与失焦各提交一次改名并同步四处界面，内容未变化（含仅首尾空白）不产生提交也不重建行（#308）";
    private const string TagManagerErrorsEscDeleteFactMeaning =
        "标签管理重名或空名失败时错误贴在该行、保留用户输入并把焦点放回该输入框，修正即清；Esc 放弃未提交改名并关闭弹层返焦，删除标签保持取消默认确认与只解除关联、不删记录语义（#308）";
    private const string FloatingNoteOverflowNativeAndLazyFactMeaning =
        "悬浮窗便签「…」懒创建并跨卡复用原生 ContextMenu / MenuItem；#360 菜单 Surface 为纯暖瓷+透明安全槽+暖棕阴影，" +
        "项常态透明零框、0,1/12,8 间距并带 14×14 铅笔/垃圾桶，危险聚焦为砖红+浅白且 ≥4.5:1；自动化角色、对象名、高对比去阴影与实拍保持完整";
    private const string FloatingNoteOverflowInteractionsAndMotionFactMeaning =
        "悬浮窗便签「…」支持方向键移动、Enter/空格激活编辑与删除（删除保持以取消为安全默认的确认框与 10 秒撤销，卡片 Delete 行为不变）、" +
        "Esc 立即关闭并把焦点还给「…」触发器、点外部关闭；危险项键盘高亮用 DangerBrush 且浅白字 ≥4.5:1（#360）；指针/键盘/减弱动画时序不变（#319）";
    private const string CountdownDeadlineTimeTypingFactMeaning =
        "管理窗口倒计时截止时刻改为单一可键入 HH:mm:ss 文本框：新增默认当前北京时间、直接键入与编辑保存保持精确领域值，" +
        "光标按时/分/秒分段支持上下键步进与边界回绕，复用 TimeInputBehavior 兼顾 HH:mm 格式（#328）";
    private const string CountdownDeadlineTimeValidationFactMeaning =
        "倒计时截止时刻在失焦与提交时校验空值、越界与非时刻文本，错误行贴字段下方且礼貌播报，提交失败聚焦时间框（含收起态重展开），" +
        "有效/出错无焦/出错有焦为 2/1/2 DIP 不挤布局且修正即清，保留可见标签 LabeledBy 与等价可访问名并适配系统对比度（#328）";
    private const string RuleEditorRepeatAndLeadNumericFactMeaning =
        "规则编辑器每隔几个周期（1..999）与提前分钟（0..5256000）均支持上下键/滚轮步进、范围校验、越界当场提示与不变错误文案，ViewModel 属性均为可空整数，且焦点、错误边、对比度、系统对比度与标签关系均符合契约（#331）";
    private const string MonthlySalaryDecimalAndDownstreamFactMeaning =
        "主窗口显示设置月薪支持两位小数与千位分隔显示、上下键与获焦滚轮步进、范围/格式校验及不变错误文案与位置、单层暖金焦点与 1/2 DIP 危险错误边（不挤布局）、对比度与系统对比度、LabeledBy 标签关系、零 WPF-UI 资源污染，且月薪为零时悬浮窗仍显示鼓励语等下游行为不变（#331）";
    private const string RuleEditorTimeInputFactMeaning =
        "规则编辑器首次提醒与日历本地时刻改为单一可键入 HH:mm 文本框：支持直接键入与上下键分段步进、失焦与提交校验、暖金/危险边框不挤布局、" +
        "实时规则预览同步与精确持久化领域值，保留 LabeledBy 标签关系并适配系统对比度（#329）";
    private const string ReminderCenterCustomSnoozeTimeInputFactMeaning =
        "提醒中心懒创建自定义稍后时间改为单一可键入 HH:mm 文本框：保留懒创建与默认值、支持直接键入与上下键步进、非法格式与不晚于当前北京时间错误紧贴下方且带错误边框、" +
        "合法稍后精确持久化，保留 LabeledBy 与系统对比度（#329）";
    private const string MainWorkHoursTimeInputFactMeaning =
        "管理窗口显示设置上下班时间接入可键入 HH:mm 与上下键分段步进：支持失焦与提交校验非法格式与下班不晚于上班、错误贴于对应字段下方并带错误边框、" +
        "保留 LabeledBy 标签关系，保存后精确持久化并驱动工作日计算（#329）";
    private const string SharedIconGeometriesFactMeaning =
        "全部图标几何集中为 App.xaml 冻结共享 Geometry 资源，同类图标跨窗口与代码复用同一冻结实例，管理窗实心齿轮与浮窗描边齿轮保留各自独立几何（#307）";
    private const string VectorizedTextGlyphIconsFactMeaning =
        "日历翻月、悬浮搜索清除、主窗添加按钮加号与悬浮便签「…」四处文本字形改为共享冻结矢量 Path，描边规格一致，可访问名、命中区、Tab 顺序、提示与 #319 原生菜单不变（#307）";
    private const string MainAndFloatingFormErrorBordersFactMeaning =
        "主窗口便签增改、显示设置多字段、标签管理新建与行改名、主/浮标签选择器与悬浮快速新增均按统一规则呈现 1/2 DIP 危险错误边框与 2 DIP 暖金焦点且零布局位移，" +
        "修正即清、提交聚焦首错、HelpText 同步、播报不变并区分系统对比度；悬浮搜索确认无校验错误态并保持暖金焦点（#313）";
    private const string SecondaryWindowsFormErrorBordersFactMeaning =
        "规则编辑器全部错误字段（含模式、首次日期/时刻、固定与自定义间隔、提前分钟、重复周期/间隔与按月按年选择器）及提醒中心自定义稍后日期/时间" +
        "均按统一规则呈现 1/2 DIP 危险边框与 2 DIP 暖金焦点且零布局位移，修正即清、提交聚焦首错、HelpText 同步、原有播报不变并区分系统对比度（#313）";
    private const string ViewModelSourceGeneratorsFactMeaning =
        "提醒中心与规则编辑器的全部 ViewModel 均改由 CommunityToolkit.Mvvm 源生成器生成属性与命令，不引入消息总线；" +
        "对外属性名、访问级别、PropertyChanged 通知时机、命令 CanExecute 条件与实时预览/脏态/校验行为保持不变（#332）";
    private const string FloatingNoteBodyWidthOptionBGeometryFactMeaning =
        "悬浮窗便签采用方案 B 上缘单行日期（319 DIP 卡宽内 36/245/36 列、正文可用 237 DIP、18 DIP 日期条与 4 DIP 间距、" +
        "RadiusChip 圆角、pastel 轮换、系统高对比度映射、有日期与无日期文案及 ≥36 DIP 命中区，520×390 外壳与玩偶/x≤396 安全区不变）（#335）";
    private const string FloatingNoteBodyWidthOptionBScrollSearchFactMeaning =
        "悬浮窗便签方案 B 下验证长便签自然折行、5 个标签绑定与筛选、唯一外层滚动与滚动提示、" +
        "视口裁切与搜索展开时的上缘单行粘性置顶不覆盖搜索槽/底部命令栏/勾选/…菜单且回顶归零（#335）";
    private const string FloatingVectorCardSurfacesFactMeaning =
        "悬浮窗倒计时次项与便签卡使用 #EBFFFDFB 半透明暖白、12 DIP 圆角和 1 DIP #F2DCD0 柔边；" +
        "次项右界≤396并保留54 DIP角色安全区，319 DIP便签卡与4 DIP滚动条保持净间距且正文不越界；" +
        "Ink/Body/Muted在合成底对比度达标且白字负控制可辨，系统高对比Window/WindowText直角硬边换色与关闭恢复（#359）";
    private const string ThemeLayeredControlSurfacesFactMeaning =
        "真实 TextBox/ComboBox/DatePicker、全局与管理窗口次级按钮及主行动模板逐层测量白槽/玫瑰边/1 DIP 顶缘、" +
        "软胶囊常态与 hover/pressed、浓墨图文对比、冻结纵向渐变/最亮端文字对比与 1 DIP 内高光；" +
        "系统高对比按 Window/WindowText/Highlight/HighlightText 实心映射并在关闭后恢复（#357）；共享下拉与日历天/月/年真实指针 hover 为 #FCEAE3，选中与今天描边优先（#360）";
    private const string FormControlSurfaceAlignmentFactMeaning =
        "全局基础按钮与管理窗口主次按钮可见面填满标称框，单层键盘焦点环宽 2 DIP，管理主行动外扩 4 DIP，其他按钮外扩 3 DIP，四边实际像素不被裁剪。" +
        "倒计时、筛选日期、标签新建与显示设置同行输入和动作顶底差不超过 0.5 DIP。便签正文 46 DIP，日期和保存取消 40 DIP，提醒和标签 41 DIP，顶对齐（#358/#363/#389）";
    private const string TextBoxSinglePaddingFactMeaning =
        "共享 TextBox 与日期文本宿主只消费一次 Padding；月薪、上下班、新标签/改名/搜索、便签、快速新增、提醒时刻与数值间隔实测文字左起点为 11..12 DIP，" +
        "倒计时名称/时刻与管理窗便签搜索的正文和 36 DIP 占位在 1 DIP 内重合，悬浮搜索正文/占位为 32 DIP，首字符切换不跳动且不遮碰图标（#358/#366）";
    private const string MotionFoundationFactMeaning =
        "管理窗口与悬浮窗指针切页真实 Rendering 中间帧为 Opacity 0.35→1 配同向 4 DIP 微滑，Ctrl+1、页签 Space 与程序切换首帧即时；" +
        "真实 MainTopmostCheck/MainNoteCompletionCheck 模板仅指针勾选产生 0.65→1 对勾中间帧，取消、Space 与程序刷新首帧无时钟（#361）";
    private const string MainWindowIssue362PolishFactMeaning =
        "管理窗口筛选和标签弹层在两工作区分别测量可视面与 10 DIP 透明外槽，两页右轴均距窗边 30 DIP。" +
        "筛选激活画刷/半粗体往返、日期清除 40 DIP 齐平与重置前 1 DIP 分隔线齐全；显式取消恢复持久化值、清错、关闭并返焦齿轮，" +
        "Esc/窗外轻触保留草稿。便签小屋 16x16、描边 1.5 DIP、标题 x=30、页签 14x14 图标、216 槽、工具区高 44。" +
        "指针切页 110ms、Ctrl+1/2 即时，更多选项两行可中断高度揭示且键盘即时（#362）";
    private const string MainWindowIssue363PolishFactMeaning =
        "管理窗口便签编辑卡标签去冗余图标，正文 46 DIP、日期和保存取消 40 DIP、提醒和标签 41 DIP，14x14 铃铛与第四列同行摘要回收列表视口。" +
        "搜索非空显示 24x24 清除且清空保焦；短轨 3x12/左距 11 且对比度≥3:1；蜜桃批量横幅有直播计数、对勾/垃圾桶和透明危险删除；" +
        "横幅、状态及日期分组复用可中断 HeightRevealMotion，键盘/reduced 首帧即时（#363）";
    private const string MainWindowIssue364PolishFactMeaning =
        "管理窗口四色单选支持中文可访问名、真实指针/键盘与按标签数轮换，管理行/选择器展示 10x10 暖边色块；" +
        "三处共享 # 标签芯片、双幽灵动作、首条未到期主角标题旁「最近期待」微章、完整 30 字标题不侵入剩余时间列、" +
        "空态/细删除线，以及底栏静默/筛选摘要/成功 3 秒加 200ms 淡出/悬停焦点暂停/错误常驻和 720+52 几何均符合 #364/#389";
    private const string Issue365ScrollContextFactMeaning =
        "16 张长便签在中段与底端真实滚动时，同步位移的同卡底护板覆盖日期条下沿外 2 DIP 且不漏正文残字，" +
        "sticky 日期条保持 100% 不透明；六个真实列表与虚拟化夹具按 offset/viewport/extent 在滚动 1.2 秒后显示上 0.18/下 0.10、" +
        "共享上下各 18 DIP、sticky 日期条下沿起 18 DIP 渐隐，sticky 另有独立不透明护板；边界立即归零，覆盖布局/内容/工作区重算、系统对比度往返及 0→30→0（#365）";
    private const string Issue366CountdownClosureFactMeaning =
        "下班系统卡使用指定暖金微光与柔边、30 DIP 内容边距与 24/15/13 排版，标题右侧蜜桃满行高徽章含 10x10 共享凹弧四芒星矢量，下班时刻与休息副文案沿左阅读轴对齐；" +
        "主次导轨分色，次项 2.5x20/55%/顶底 8 DIP 且剩余列保持 194；今日已赚显示与遮罩同为半角 ¥、同字族字重、" +
        "至少 3ch 数字槽加空白区且切换同宽，真实 hover 加深；系统卡不持久化、筛选退出且高对比隐藏装饰（#366）";

    private sealed record FactRegistration(
        string Name,
        string Meaning,
        int WeightMs,
        Func<(bool Passed, string Explanation)> Run,
        bool SleepHeavy = false,
        bool TimingSensitive = false);

    private static string? ParseFactFilterArgument(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (!string.Equals(args[i], "--fact", StringComparison.Ordinal))
            {
                continue;
            }

            if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]))
            {
                throw new ArgumentException("--fact 需要指定独立验证事实名称。");
            }

            return args[i + 1].Trim();
        }

        return null;
    }

    private static (int Index, int Total) ParseShardArguments(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (!string.Equals(args[i], "--fact-shard", StringComparison.Ordinal))
            {
                continue;
            }

            if (i + 1 >= args.Length)
            {
                throw new ArgumentException("--fact-shard 需要形如 <index>/<total> 的值。");
            }

            var parts = args[i + 1].Split('/');
            if (parts.Length != 2 ||
                !int.TryParse(parts[0], out var index) ||
                !int.TryParse(parts[1], out var total) ||
                total < 1 || index < 0 || index >= total)
            {
                throw new ArgumentException($"无效的 --fact-shard 参数：{args[i + 1]}");
            }

            return (index, total);
        }

        return (0, 1);
    }

    private static List<FactRegistration> SelectShardFacts(IReadOnlyList<FactRegistration> allFacts, int shardIndex, int shardTotal)
    {
        if (shardTotal <= 1)
        {
            return new List<FactRegistration>(allFacts);
        }

        if (shardTotal == 6)
        {
            // 6 分片错峰隔离排程：
            // 1) 桶 0 在 ApplicationValidation 跨过全部 300ms 弹层门禁（~33s）后即刻先行起步（Issue365#0 48s 纯 1.2s 睡眠 ~0.08 核），
            //    确保 ApplicationValidation 尾段（含 300ms 主窗参考帧动效门禁）几乎零额外 CPU 争抢；
            // 2) 桶 1/2/3/4/5 均在 ApplicationValidation 收口后同步起步：桶 1/4/5 头部为睡眠密集场景、桶 2/3 头部为 6 项 200ms 动效敏感场景，
            //    确保动效窗口内仅 2 路算力活跃；
            // 3) 常规场景按先发偏置（0 / 35s）LPT 均衡填入六桶，使六路几乎同步收口。
            var bucketLoad = new long[] { 0, 35000, 35000, 35000, 35000, 35000 };
            var buckets = Enumerable.Range(0, 6).Select(_ => new List<FactRegistration>()).ToArray();
            static int PickLightest6(long[] loads, int[] candidates)
            {
                var best = candidates[0];
                for (var i = 1; i < candidates.Length; i++)
                {
                    var candidate = candidates[i];
                    if (loads[candidate] < loads[best])
                    {
                        best = candidate;
                    }
                }
                return best;
            }

            var assigned = new bool[allFacts.Count];

            // 桶 0 固定先跑 Issue365#0（48s 纯 1.2s 睡眠）再跑 StartupDialogs；
            // 桶 1 固定先跑 Issue365#1（20s 纯 1.2s 睡眠）再跑 MainWindowIssue364（3s 睡眠）。
            foreach (var name in new[] { Issue365ScrollContextFactName + "#0", StartupDialogsNativeChromeFactName })
            {
                for (var i = 0; i < allFacts.Count; i++)
                {
                    if (string.Equals(allFacts[i].Name, name, StringComparison.Ordinal))
                    {
                        buckets[0].Add(allFacts[i]);
                        bucketLoad[0] += allFacts[i].WeightMs;
                        assigned[i] = true;
                        break;
                    }
                }
            }

            foreach (var name in new[] { Issue365ScrollContextFactName + "#1" })
            {
                for (var i = 0; i < allFacts.Count; i++)
                {
                    if (string.Equals(allFacts[i].Name, name, StringComparison.Ordinal))
                    {
                        buckets[1].Add(allFacts[i]);
                        bucketLoad[1] += allFacts[i].WeightMs;
                        assigned[i] = true;
                        break;
                    }
                }
            }

            // 其余 SleepHeavy 场景放入桶 1/4/5 头部，护航 t=75..91s 的 200ms 动效窗口。
            var lateSleepIndices = Enumerable.Range(0, allFacts.Count)
                .Where(i => !assigned[i] && allFacts[i].SleepHeavy)
                .OrderByDescending(i => allFacts[i].WeightMs)
                .ThenBy(i => i);
            int[] lateSleepBuckets = [1, 4, 5];
            foreach (var idx in lateSleepIndices)
            {
                var b = PickLightest6(bucketLoad, lateSleepBuckets);
                buckets[b].Add(allFacts[idx]);
                bucketLoad[b] += allFacts[idx].WeightMs;
                assigned[idx] = true;
            }

            // 全部 TimingSensitive 场景放入桶 2/3 头部。
            var timingIndices = Enumerable.Range(0, allFacts.Count)
                .Where(i => !assigned[i] && allFacts[i].TimingSensitive)
                .OrderByDescending(i => allFacts[i].WeightMs)
                .ThenBy(i => i);
            int[] timingBuckets = [2, 3];
            foreach (var idx in timingIndices)
            {
                var b = PickLightest6(bucketLoad, timingBuckets);
                buckets[b].Add(allFacts[idx]);
                bucketLoad[b] += allFacts[idx].WeightMs;
                assigned[idx] = true;
            }

            // 其余常规场景按 LPT 填满六桶。
            var regularIndices = Enumerable.Range(0, allFacts.Count)
                .Where(i => !assigned[i])
                .OrderByDescending(i => allFacts[i].WeightMs)
                .ThenBy(i => i);
            int[] allBucketsLateFirst = [2, 3, 4, 5, 0, 1];
            foreach (var idx in regularIndices)
            {
                var b = PickLightest6(bucketLoad, allBucketsLateFirst);
                buckets[b].Add(allFacts[idx]);
                bucketLoad[b] += allFacts[idx].WeightMs;
            }

            return buckets[shardIndex];
        }

        if (shardTotal == 5)
        {
            // 5 分片错峰隔离排程：
            // 1) 桶 0/1 在 ApplicationValidation 跨过全部 300ms 弹层/160ms 动效/主窗参考帧门禁后同步先发，
            //    提前吸收全部 1.2s/3s 纯睡眠场景（桶 0: Issue365#0 47.7s + StartupDialogs 23s；桶 1: Issue365#1 20s + ReminderCenterCream 22s）；
            // 2) 桶 2/3/4 在 ApplicationValidation 收口后同步起步：桶 2/3 头部独占全部 7 项 200ms/300ms 动效与弹层敏感场景（含 #364），
            //    桶 4 头部先跑 FloatingQuickAddError（15.3s 睡眠型）护航桶 2/3 开局动效窗；
            // 3) 常规场景按先发偏置（0 / 0 / 47s / 47s / 47s）LPT 均衡填入五桶，五路同步收口。
            var bucketLoad = new long[] { 16000, 0, 44000, 44000, 44000 };
            var buckets = Enumerable.Range(0, 5).Select(_ => new List<FactRegistration>()).ToArray();
            static int PickLightest5(long[] loads, int[] candidates)
            {
                var best = candidates[0];
                for (var i = 1; i < candidates.Length; i++)
                {
                    var candidate = candidates[i];
                    if (loads[candidate] < loads[best])
                    {
                        best = candidate;
                    }
                }
                return best;
            }

            var assigned = new bool[allFacts.Count];

            foreach (var name in new[] { Issue365ScrollContextFactName + "#0", StartupDialogsNativeChromeFactName })
            {
                for (var i = 0; i < allFacts.Count; i++)
                {
                    if (string.Equals(allFacts[i].Name, name, StringComparison.Ordinal))
                    {
                        buckets[0].Add(allFacts[i]);
                        bucketLoad[0] += allFacts[i].WeightMs;
                        assigned[i] = true;
                        break;
                    }
                }
            }

            foreach (var name in new[] { Issue365ScrollContextFactName + "#1", ReminderCenterCreamPolishAndRightAxisFactName })
            {
                for (var i = 0; i < allFacts.Count; i++)
                {
                    if (string.Equals(allFacts[i].Name, name, StringComparison.Ordinal))
                    {
                        buckets[1].Add(allFacts[i]);
                        bucketLoad[1] += allFacts[i].WeightMs;
                        assigned[i] = true;
                        break;
                    }
                }
            }

            var remainingSleepIndices = Enumerable.Range(0, allFacts.Count)
                .Where(i => !assigned[i] && allFacts[i].SleepHeavy)
                .OrderByDescending(i => allFacts[i].WeightMs)
                .ThenBy(i => i);
            foreach (var idx in remainingSleepIndices)
            {
                buckets[4].Add(allFacts[idx]);
                bucketLoad[4] += allFacts[idx].WeightMs;
                assigned[idx] = true;
            }

            var timingIndices = Enumerable.Range(0, allFacts.Count)
                .Where(i => !assigned[i] && allFacts[i].TimingSensitive)
                .OrderByDescending(i => allFacts[i].WeightMs)
                .ThenBy(i => i);
            int[] timingBuckets = [2, 3];
            foreach (var idx in timingIndices)
            {
                var b = PickLightest5(bucketLoad, timingBuckets);
                buckets[b].Add(allFacts[idx]);
                bucketLoad[b] += allFacts[idx].WeightMs;
                assigned[idx] = true;
            }

            var regularIndices = Enumerable.Range(0, allFacts.Count)
                .Where(i => !assigned[i])
                .OrderByDescending(i => allFacts[i].WeightMs)
                .ThenBy(i => i);
            int[] allBucketsLateFirst = [4, 2, 3, 0, 1];
            foreach (var idx in regularIndices)
            {
                var b = PickLightest5(bucketLoad, allBucketsLateFirst);
                buckets[b].Add(allFacts[idx]);
                bucketLoad[b] += allFacts[idx].WeightMs;
            }

            return buckets[shardIndex];
        }

        if (shardTotal == 4)
        {
            // 4 分片三波错峰隔离排程：
            // 1) 桶 0 在 ApplicationValidation 跨过弹层门禁后（t≈44s）独自先发，承接纯多段 1.2s 睡眠场景（~83s），
            //    既不挤占 ApplicationValidation 尾段，也不压成全套最慢尾桶；
            // 2) 桶 2/3 在 ApplicationValidation 收口后（t≈92s）同步启动：
            //    - 桶 2 首位固定 FloatingDusk（首步即测 200/250ms 到站动画），
            //    - 桶 3 首位固定 MotionInterruption409（最严 160/110ms 连续反向中间帧），
            //    其余短时序敏感项按时长升序紧随其后，全数落在 ~25s 低并发护航窗内完成；
            // 3) 桶 1 在护航窗结束后（t≈105s）启动消化剩余常规场景；按 09831e81 实测偏置（0 / 52s / 54s / 52s）LPT 均衡四桶收尾时刻。
            var bucketLoad = new long[] { 0, 52000, 54000, 52000 };
            var buckets = Enumerable.Range(0, 4).Select(_ => new List<FactRegistration>()).ToArray();
            static int PickLightest(long[] loads, int[] candidates)
            {
                var best = candidates[0];
                for (var i = 1; i < candidates.Length; i++)
                {
                    var candidate = candidates[i];
                    if (loads[candidate] < loads[best])
                    {
                        best = candidate;
                    }
                }
                return best;
            }

            var sleepIndices = Enumerable.Range(0, allFacts.Count)
                .Where(i => allFacts[i].SleepHeavy)
                .OrderByDescending(i => allFacts[i].WeightMs)
                .ThenBy(i => i);
            foreach (var idx in sleepIndices)
            {
                buckets[0].Add(allFacts[idx]);
                bucketLoad[0] += allFacts[idx].WeightMs;
            }

            var assigned = new HashSet<int>();
            int FindFactIndex(string factName)
            {
                for (var i = 0; i < allFacts.Count; i++)
                {
                    if (string.Equals(allFacts[i].Name, factName, StringComparison.Ordinal))
                    {
                        return i;
                    }
                }
                return -1;
            }
            // 桶 2 首位先以 2.0s 的 MonthlySalaryDecimalAndDownstream 完成 MainWindow、FloatingWindow 与
            // PreferencesPopup（DecimalBox/TimeInput/ComboBox）冷 JIT 与模板预热，紧随其后在 ~25s 低并发护航窗内
            // 连续完成 FloatingNoteOverflowInteractionsAndMotion（含 #387 300ms 打开显示设置弹层）与 FloatingDusk
            // 首步 0..3s 到站动画，既杜绝冷 JIT 超时，又避免拖到高并发期触发弹层超时。
            var warmupIdx = FindFactIndex(MonthlySalaryDecimalAndDownstreamFactName);
            if (warmupIdx >= 0 && assigned.Add(warmupIdx))
            {
                buckets[2].Add(allFacts[warmupIdx]);
                bucketLoad[2] += allFacts[warmupIdx].WeightMs;
            }
            var overflowMotionIdx = FindFactIndex(FloatingNoteOverflowInteractionsAndMotionFactName);
            if (overflowMotionIdx >= 0 && assigned.Add(overflowMotionIdx))
            {
                buckets[2].Add(allFacts[overflowMotionIdx]);
                bucketLoad[2] += allFacts[overflowMotionIdx].WeightMs;
            }
            var duskIdx = FindFactIndex(DuskFactName);
            if (duskIdx >= 0 && assigned.Add(duskIdx))
            {
                buckets[2].Add(allFacts[duskIdx]);
                bucketLoad[2] += allFacts[duskIdx].WeightMs;
            }
            var motion409Idx = FindFactIndex(MotionInterruptionReducedMotionAndIdleGateScenario.FactName);
            if (motion409Idx >= 0 && assigned.Add(motion409Idx))
            {
                buckets[3].Add(allFacts[motion409Idx]);
                bucketLoad[3] += allFacts[motion409Idx].WeightMs;
            }
            var timingIndices = Enumerable.Range(0, allFacts.Count)
                .Where(i => !allFacts[i].SleepHeavy && allFacts[i].TimingSensitive && !assigned.Contains(i))
                .OrderBy(i => allFacts[i].WeightMs)
                .ThenBy(i => i);
            int[] cpuBuckets = [3, 2];
            foreach (var idx in timingIndices)
            {
                var b = PickLightest(bucketLoad, cpuBuckets);
                buckets[b].Add(allFacts[idx]);
                bucketLoad[b] += allFacts[idx].WeightMs;
                assigned.Add(idx);
            }

            var regularIndices = Enumerable.Range(0, allFacts.Count)
                .Where(i => !allFacts[i].SleepHeavy && !allFacts[i].TimingSensitive && !assigned.Contains(i))
                .OrderByDescending(i => allFacts[i].WeightMs)
                .ThenBy(i => i);
            int[] allBucketsLateFirst = [1, 2, 3, 0];
            foreach (var idx in regularIndices)
            {
                var b = PickLightest(bucketLoad, allBucketsLateFirst);
                buckets[b].Add(allFacts[idx]);
                bucketLoad[b] += allFacts[idx].WeightMs;
            }

            return buckets[shardIndex];
        }

        var defaultLoad = new long[shardTotal];
        var assignedBucket = new int[allFacts.Count];
        var order = Enumerable.Range(0, allFacts.Count)
            .OrderByDescending(i => allFacts[i].WeightMs)
            .ThenBy(i => i)
            .ToArray();
        foreach (var idx in order)
        {
            var best = 0;
            for (var b = 1; b < shardTotal; b++)
            {
                if (defaultLoad[b] < defaultLoad[best])
                {
                    best = b;
                }
            }

            assignedBucket[idx] = best;
            defaultLoad[best] += allFacts[idx].WeightMs;
        }

        var selected = new List<FactRegistration>();
        for (var i = 0; i < allFacts.Count; i++)
        {
            if (assignedBucket[i] == shardIndex)
            {
                selected.Add(allFacts[i]);
            }
        }

        return selected;
    }

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args.Length >= 2 && string.Equals(args[0], "--validate-standalone-batch-a", StringComparison.Ordinal))
        {
            return ValidationReport.RunStandaloneBatchACli(args[1], args.Length >= 3 ? args[2] : null);
        }

        if (args.Length >= 3 && string.Equals(args[0], "--validate-standalone-batch-b", StringComparison.Ordinal))
        {
            return ValidationReport.RunStandaloneBatchBCli(
                args[1],
                args[2],
                args.Length >= 4 ? args[3] : null,
                args.Length >= 5 ? args[4] : null);
        }

        if (args.Length >= 2 && string.Equals(args[0], "--validate-standalone-batch-c", StringComparison.Ordinal))
        {
            return ValidationReport.RunStandaloneBatchCCli(args[1]);
        }

        if (!args.Any(a => string.Equals(a, "--fact-shard", StringComparison.Ordinal) ||
                           string.Equals(a, "--fact", StringComparison.Ordinal)) &&
            ValidationEntryPoint.IsRequested(args))
        {
            return ValidationEntryPoint.Run(args);
        }

        var factFilter = ParseFactFilterArgument(args);
        var (shardIndex, shardTotal) = ParseShardArguments(args);
        ApplicationValidation.PrepareRuntime();
        var facts = new Dictionary<string, bool>();
        var failures = new List<string>();
        var progressPath = Environment.GetEnvironmentVariable("MINMIN_WINDOW_VERIFICATION_PROGRESS");
        void Trace(string message)
        {
            if (!string.IsNullOrWhiteSpace(progressPath))
            {
                File.AppendAllText(progressPath, $"[window-fact] {DateTimeOffset.UtcNow:o} {message}{Environment.NewLine}");
            }
        }

        var registered = new List<FactRegistration>();
        void Register(
            string name,
            string meaning,
            Func<(bool Passed, string Explanation)> run,
            int weightMs = 1500,
            bool sleepHeavy = false,
            bool timingSensitive = false)
        {
            registered.Add(new FactRegistration(name, meaning, weightMs, run, sleepHeavy, timingSensitive));
        }

        void ExecuteFact(FactRegistration entry)
        {
            Trace($"START {entry.Name}");
            try
            {
                var result = entry.Run();
                facts[entry.Name] = result.Passed;
                Trace($"END {entry.Name} passed={result.Passed}");
                if (!result.Passed)
                {
                    failures.Add(result.Explanation);
                }
            }
            catch (Exception exception)
            {
                facts[entry.Name] = false;
                Trace($"ERROR {entry.Name} {exception.GetType().Name}");
                failures.Add($"{entry.Meaning}；{exception}");
            }
        }

        try
        {
            var app = new App();
            app.InitializeComponent();
            var productionStartup = typeof(App).GetMethod(
                "OnStartup",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                ?.CreateDelegate<StartupEventHandler>(app)
                ?? throw new MissingMethodException(typeof(App).FullName, "OnStartup");
            // App.xaml 的事件接线只服务生产宿主；独立 runner 加载资源后解除它，避免误进生产启动。
            app.Startup -= productionStartup;
            using var theme = new ApplicationTheme(app.Resources);
            theme.Apply();

            if (shardTotal > 1)
            {
                Register(MainCoastFactName + "#0", "管理窗口海岸页头、最近目标与快速录入（#389，分片 0）", () => MainCoastScenario.RunPart(theme, 0), 14900);
                Register(MainCoastFactName + "#1", "管理窗口海岸页头、最近目标与快速录入（#389，分片 1）", () => MainCoastScenario.RunPart(theme, 1), 14500);
                Register(MainCoastFactName + "#2", "管理窗口海岸页头、最近目标与快速录入（#389，分片 2）", () => MainCoastScenario.RunPart(theme, 2), 14500);
                Register(MainCoastFactName + "#3", "管理窗口海岸页头、最近目标与快速录入（#389，分片 3）", () => MainCoastScenario.RunPart(theme, 3), 14500);
                Register(MainCoastFactName + "#4", "管理窗口海岸页头、最近目标与快速录入（#389，分片 4）", () => MainCoastScenario.RunPart(theme, 4), 12900);
                Register(MainCoastFactName + "#5", "管理窗口海岸页头、最近目标与快速录入（#389，分片 5）", () => MainCoastScenario.RunPart(theme, 5), 12900);
                Register(MainCoastFactName + "#6", "管理窗口海岸页头、最近目标与快速录入（#389，分片 6）", () => MainCoastScenario.RunPart(theme, 6), 12900);
            }
            else
            {
                Register(MainCoastFactName, "管理窗口海岸页头、最近目标与快速录入（#389）", () => MainCoastScenario.Run(theme), 63000);
            }

            Register(ViewportFactName, ViewportFactMeaning, () =>
            {
                var probe = EmptyStateScenario.RunViewport();
                return (probe.Passed, probe.Explain(ViewportFactMeaning));
            }, 3500);
            Register(GuidanceFactName, GuidanceFactMeaning, () =>
            {
                var probe = EmptyStateScenario.RunGuidance();
                return (probe.AllPassed, probe.Explain(GuidanceFactMeaning));
            }, 2500);
            Register(OverflowFactName, OverflowFactMeaning, () =>
            {
                var probe = EmptyStateOverflowScenario.Run();
                return (probe.AllPassed, probe.Explain(OverflowFactMeaning));
            }, 2500);
            Register(FloatingSmokeFactName, FloatingSmokeFactMeaning, () =>
            {
                WindowSmokeScenario.RunFloating();
                return (true, FloatingSmokeFactMeaning);
            }, 800);
            Register(FloatingNoteSearchFactName, FloatingNoteSearchFactMeaning, () =>
            {
                FloatingNoteSearchScenario.Run(theme);
                return (true, FloatingNoteSearchFactMeaning);
            }, 2500);
            Register(ReminderCenterSmokeFactName, ReminderCenterSmokeFactMeaning, () =>
            {
                WindowSmokeScenario.RunReminderCenter();
                return (true, ReminderCenterSmokeFactMeaning);
            }, 800);
            Register(ReminderCenterLongTitleFactName, ReminderCenterLongTitleFactMeaning, () =>
            {
                ReminderCenterLongTitleScenario.Run();
                return (true, ReminderCenterLongTitleFactMeaning);
            }, 2500);
            Register(ReminderCenterTwoRowLayoutFactName, ReminderCenterTwoRowLayoutFactMeaning, () =>
            {
                ReminderCenterSnoozeMenuScenario.RunTwoRowLayoutAndLazyCustomSnooze();
                return (true, ReminderCenterTwoRowLayoutFactMeaning);
            }, 2000);
            Register(ReminderCenterSnoozeMenuFactName, ReminderCenterSnoozeMenuFactMeaning, () =>
            {
                ReminderCenterSnoozeMenuScenario.RunSnoozeMenuBehaviorAndDomainSemantics();
                return (true, ReminderCenterSnoozeMenuFactMeaning);
            }, 3000);
            Register(ReminderCenterLeftAxisFlowAndMotionMenuFactName, ReminderCenterLeftAxisFlowAndMotionMenuFactMeaning, () =>
            {
                ReminderCenterSnoozeMenuScenario.RunIssue367VisualFlowAndMotionMenu(theme);
                return (true, ReminderCenterLeftAxisFlowAndMotionMenuFactMeaning);
            }, 3000);
            Register(
                ReminderCenterCreamPolishAndRightAxisFactName,
                ReminderCenterCreamPolishAndRightAxisFactMeaning,
                () => ReminderCenterCreamPolishAndRightAxisScenario.Run(
                    theme,
                    ReminderCenterCreamPolishAndRightAxisFactMeaning), 22000);
            Register(ReminderRulesEditorSmokeFactName, ReminderRulesEditorSmokeFactMeaning, () =>
            {
                WindowSmokeScenario.RunReminderRulesEditor();
                return (true, ReminderRulesEditorSmokeFactMeaning);
            }, 800);
            Register(ConfirmationDialogSmokeFactName, ConfirmationDialogSmokeFactMeaning, () =>
            {
                WindowSmokeScenario.RunConfirmationDialog();
                return (true, ConfirmationDialogSmokeFactMeaning);
            }, 800);
            Register(
                RuleEditorPrimaryAndDirtyFactName,
                RuleEditorPrimaryAndDirtyFactMeaning,
                () => ReminderRulesEditorScenario.RunSinglePrimaryActionAndDirtyAccept(
                    RuleEditorPrimaryAndDirtyFactMeaning), 2000);
            Register(
                RuleEditorLayoutAndReachabilityFactName,
                RuleEditorLayoutAndReachabilityFactMeaning,
                () => ReminderRulesEditorScenario.RunContentSizedListAndReachableActions(
                    RuleEditorLayoutAndReachabilityFactMeaning), 2500);
            Register(
                ReminderRulesEditorHeaderCardsPlaceholdersAndUnitsFactName,
                ReminderRulesEditorHeaderCardsPlaceholdersAndUnitsFactMeaning,
                () => ReminderRulesEditorScenario.RunIssue367HeaderCardsPlaceholdersAndUnits(
                    ReminderRulesEditorHeaderCardsPlaceholdersAndUnitsFactMeaning), 16300);
            Register(
                RuleEditorPlainLabelsFactName,
                RuleEditorPlainLabelsFactMeaning,
                () => ReminderRulesEditorCopyAndPreviewScenario.RunPlainLanguageLabelsAndAccessibility(
                    RuleEditorPlainLabelsFactMeaning), 2000);
            Register(
                RuleEditorLivePreviewFactName,
                RuleEditorLivePreviewFactMeaning,
                () => ReminderRulesEditorCopyAndPreviewScenario.RunLivePreviewMatchesSavedSummary(
                    RuleEditorLivePreviewFactMeaning), 2000);
            Register(
                FloatingQuickAddErrorLayoutFactName,
                FloatingQuickAddErrorLayoutFactMeaning,
                () => FloatingQuickAddErrorLayoutScenario.Run(
                    theme,
                    FloatingQuickAddErrorLayoutFactMeaning), 15300, sleepHeavy: true);
            Register(
                SecondaryDwmSupportedFactName,
                SecondaryDwmSupportedFactMeaning,
                () => SecondaryWindowDwmChromeScenario.RunSupportedDwmChrome(
                    SecondaryDwmSupportedFactMeaning), 1500);
            Register(
                SecondaryDwmFallbackFactName,
                SecondaryDwmFallbackFactMeaning,
                () => SecondaryWindowDwmChromeScenario.RunUnsupportedDwmChromeFallback(
                    SecondaryDwmFallbackFactMeaning), 1500);
            Register(
                MainWindowDwmBorderFactName,
                MainWindowDwmBorderFactMeaning,
                () => SecondaryWindowDwmChromeScenario.RunMainWindowBorderColor(
                    MainWindowDwmBorderFactMeaning), 1500);
            Register(ConfirmationDialogTitleFactName, ConfirmationDialogTitleFactMeaning, () =>
            {
                WindowSmokeScenario.RunConfirmationDialogTitle();
                return (true, ConfirmationDialogTitleFactMeaning);
            }, 800);
            Register(ConfirmationDialogResourcesFactName, ConfirmationDialogResourcesFactMeaning, () =>
            {
                WindowSmokeScenario.RunConfirmationDialogResources();
                return (true, ConfirmationDialogResourcesFactMeaning);
            }, 800);
            Register(
                ConfirmationDialogNativeChromeFactName,
                ConfirmationDialogNativeChromeFactMeaning,
                () => ConfirmationStartupChromeScenario.RunConfirmationNativeChrome(
                    ConfirmationDialogNativeChromeFactMeaning), 1500);
            Register(
                StartupDialogsNativeChromeFactName,
                StartupDialogsNativeChromeFactMeaning,
                () => ConfirmationStartupChromeScenario.RunStartupNativeChromeAndStyles(
                    StartupDialogsNativeChromeFactMeaning), 23000);
            Register(
                MainTagRenameSyncFactName,
                MainTagRenameSyncFactMeaning,
                () => TagRenameSyncScenario.Run(MainTagRenameSyncFactMeaning), 2000);
            Register(InputFocusAndErrorFactName, InputFocusAndErrorFactMeaning, () =>
            {
                InputFocusAndErrorScenario.Run();
                return (true, InputFocusAndErrorFactMeaning);
            }, 2500);
            Register(
                SharedScrollBarGeometryFactName,
                SharedScrollBarGeometryFactMeaning,
                () => SharedScrollBarScenario.RunRestingThinAndExpandBehavior(
                    theme,
                    SharedScrollBarGeometryFactMeaning), 13300);
            Register(
                SharedScrollBarMotionFactName,
                SharedScrollBarMotionFactMeaning,
                () => SharedScrollBarScenario.RunMotionAndInteractions(
                    theme,
                    SharedScrollBarMotionFactMeaning), 7100, timingSensitive: true);
            Register(FloatingBottomStatusAutomationFactName, FloatingBottomStatusAutomationFactMeaning, () =>
            {
                FloatingBottomStatusAutomationScenario.Run();
                return (true, FloatingBottomStatusAutomationFactMeaning);
            }, 2500);
            Register(
                DisabledStateUnifiedFactName,
                DisabledStateUnifiedFactMeaning,
                () => DisabledStateScenario.Run(
                    theme,
                    DisabledStateUnifiedFactMeaning), 3000);
            Register(
                MainAlignmentAndNoteRowsFactName,
                MainAlignmentAndNoteRowsFactMeaning,
                () => MainWindowAlignmentAndPolishScenario.RunCommandBarHeaderAndNoteRows(
                    MainAlignmentAndNoteRowsFactMeaning), 2500);
            Register(
                MainWorkspaceSlidingPillFactName,
                MainWorkspaceSlidingPillFactMeaning,
                () => MainWindowAlignmentAndPolishScenario.RunWorkspaceSlidingPill(
                    theme,
                    MainWorkspaceSlidingPillFactMeaning), 3000);
            Register(
                MainNotesSlidingPillGeometryFactName,
                MainNotesSlidingPillGeometryFactMeaning,
                () => MainWindowAlignmentAndPolishScenario.RunNotesSlidingPillGeometry(
                    theme,
                    MainNotesSlidingPillGeometryFactMeaning), 3000);
            Register(
                MainNotesSlidingPillDynamicFactName,
                MainNotesSlidingPillDynamicFactMeaning,
                () => MainWindowAlignmentAndPolishScenario.RunNotesSlidingPillDynamicCounts(
                    theme,
                    MainNotesSlidingPillDynamicFactMeaning), 10000);
            Register(
                MainEmptyAndHighContrastRibbonFactName,
                MainEmptyAndHighContrastRibbonFactMeaning,
                () => MainWindowAlignmentAndPolishScenario.RunEmptyStateAndHighContrastRibbon(
                    theme,
                    MainEmptyAndHighContrastRibbonFactMeaning), 2500);
            Register(FloatingWorkdayCompletionFactName, FloatingWorkdayCompletionFactMeaning, () =>
            {
                FloatingWorkdayCompletionScenario.Run();
                return (true, FloatingWorkdayCompletionFactMeaning);
            }, 3000);
            Register(
                RuleEditorFixedIntervalNumericFactName,
                RuleEditorFixedIntervalNumericFactMeaning,
                () => ReminderRulesFixedIntervalScenario.RunFixedIntervalNumericInput(
                    RuleEditorFixedIntervalNumericFactMeaning), 1500);
            Register(
                RuleEditorFixedIntervalVisualFactName,
                RuleEditorFixedIntervalVisualFactMeaning,
                () => ReminderRulesFixedIntervalScenario.RunFixedIntervalVisualAndIsolation(
                    RuleEditorFixedIntervalVisualFactMeaning), 2000);
            Register(
                OverlaySurfaceBordersFactName,
                OverlaySurfaceBordersFactMeaning,
                () => OverlayBorderAndFilterMatchModeScenario.RunOverlayBordersAndContrast(
                    theme,
                    OverlaySurfaceBordersFactMeaning), 7600);
            Register(
                FilterMatchModeAndFocusFactName,
                FilterMatchModeAndFocusFactMeaning,
                () => OverlayBorderAndFilterMatchModeScenario.RunFilterMatchModeAndFocusLifecycle(
                    theme,
                    FilterMatchModeAndFocusFactMeaning), 8900);
            Register(
                DatePickerSingleBoxGeometryFactName,
                DatePickerSingleBoxGeometryFactMeaning,
                () => DatePickerSingleBoxScenario.RunGeometryAndFocus(
                    theme,
                    DatePickerSingleBoxGeometryFactMeaning), 2000);
            Register(
                DatePickerSingleBoxInteractionFactName,
                DatePickerSingleBoxInteractionFactMeaning,
                () => DatePickerSingleBoxScenario.RunInteractionAndLongestDateFit(
                    theme,
                    DatePickerSingleBoxInteractionFactMeaning), 2500);
            Register(
                MainNoteSearchCoalesceFactName,
                MainNoteSearchCoalesceFactMeaning,
                () => MainWindowRefreshScenario.RunNoteSearchAndTagControls(
                    MainNoteSearchCoalesceFactMeaning), 2000, timingSensitive: true);
            Register(
                MainHiddenDeferRefreshFactName,
                MainHiddenDeferRefreshFactMeaning,
                () => MainWindowRefreshScenario.RunHiddenDeferAndFirstFrameRefresh(
                    MainHiddenDeferRefreshFactMeaning), 2000);
            Register(
                SpacingTokensWiredFactName,
                SpacingTokensWiredFactMeaning,
                () => SpacingTokenWiringScenario.Run(SpacingTokensWiredFactMeaning), 1500);
            Register(
                TagManagerAutoSaveFactName,
                TagManagerAutoSaveFactMeaning,
                () => TagManagerAutoSaveScenario.RunAutoSaveOnEnterAndBlur(
                    TagManagerAutoSaveFactMeaning), 2000);
            Register(
                TagManagerErrorsEscDeleteFactName,
                TagManagerErrorsEscDeleteFactMeaning,
                () => TagManagerAutoSaveScenario.RunErrorsEscDiscardAndDelete(
                    TagManagerErrorsEscDeleteFactMeaning), 2000);
            Register(
                FloatingNoteOverflowNativeAndLazyFactName,
                FloatingNoteOverflowNativeAndLazyFactMeaning,
                () => FloatingNoteOverflowMenuScenario.RunNativeAndLazy(
                    theme,
                    FloatingNoteOverflowNativeAndLazyFactMeaning), 2000);
            Register(
                FloatingNoteOverflowInteractionsAndMotionFactName,
                FloatingNoteOverflowInteractionsAndMotionFactMeaning,
                () => FloatingNoteOverflowMenuScenario.RunInteractionsAndMotion(
                    theme,
                    FloatingNoteOverflowInteractionsAndMotionFactMeaning), 14200, timingSensitive: true);
            Register(
                CountdownDeadlineTimeTypingFactName,
                CountdownDeadlineTimeTypingFactMeaning,
                () => CountdownDeadlineTimeInputScenario.RunTypingAndStepping(
                    CountdownDeadlineTimeTypingFactMeaning), 2000);
            Register(
                CountdownDeadlineTimeValidationFactName,
                CountdownDeadlineTimeValidationFactMeaning,
                () => CountdownDeadlineTimeInputScenario.RunValidationAndAccessibility(
                    CountdownDeadlineTimeValidationFactMeaning), 2000);
            Register(
                RuleEditorRepeatAndLeadNumericFactName,
                RuleEditorRepeatAndLeadNumericFactMeaning,
                () => ExtendedNumericInputsScenario.RunRuleEditorRepeatAndLeadInputs(
                    RuleEditorRepeatAndLeadNumericFactMeaning), 1500);
            Register(
                MonthlySalaryDecimalAndDownstreamFactName,
                MonthlySalaryDecimalAndDownstreamFactMeaning,
                () => ExtendedNumericInputsScenario.RunMonthlySalaryDecimalInputAndDownstream(
                    MonthlySalaryDecimalAndDownstreamFactMeaning), 2000);
            Register(
                RuleEditorTimeInputFactName,
                RuleEditorTimeInputFactMeaning,
                () => TimeInputSpreadScenario.RunRuleEditorTimeInput(
                    RuleEditorTimeInputFactMeaning), 1500);
            Register(
                ReminderCenterCustomSnoozeTimeInputFactName,
                ReminderCenterCustomSnoozeTimeInputFactMeaning,
                () => TimeInputSpreadScenario.RunReminderCenterCustomSnoozeTimeInput(
                    ReminderCenterCustomSnoozeTimeInputFactMeaning), 1500);
            Register(
                MainWorkHoursTimeInputFactName,
                MainWorkHoursTimeInputFactMeaning,
                () => TimeInputSpreadScenario.RunWorkHoursTimeInput(
                    MainWorkHoursTimeInputFactMeaning), 1500);
            Register(
                SharedIconGeometriesFactName,
                SharedIconGeometriesFactMeaning,
                () => IconGeometryAndVectorIconsScenario.RunSharedGeometries(
                    SharedIconGeometriesFactMeaning), 1000);
            Register(
                VectorizedTextGlyphIconsFactName,
                VectorizedTextGlyphIconsFactMeaning,
                () => IconGeometryAndVectorIconsScenario.RunVectorizedTextGlyphIcons(
                    VectorizedTextGlyphIconsFactMeaning), 2000);
            Register(
                MainAndFloatingFormErrorBordersFactName,
                MainAndFloatingFormErrorBordersFactMeaning,
                () => FormErrorBordersSpreadScenario.RunMainAndFloating(
                    MainAndFloatingFormErrorBordersFactMeaning), 7600);
            Register(
                SecondaryWindowsFormErrorBordersFactName,
                SecondaryWindowsFormErrorBordersFactMeaning,
                () => FormErrorBordersSpreadScenario.RunSecondaryWindows(
                    SecondaryWindowsFormErrorBordersFactMeaning), 2500);
            Register(
                ViewModelSourceGeneratorsFactName,
                ViewModelSourceGeneratorsFactMeaning,
                () => ViewModelSourceGeneratorScenario.Run(
                    ViewModelSourceGeneratorsFactMeaning), 800);
            Register(
                FloatingNoteBodyWidthOptionBGeometryFactName,
                FloatingNoteBodyWidthOptionBGeometryFactMeaning,
                () => FloatingNoteBodyWidthOptionBScenario.RunGeometryAndDateStrip(
                    FloatingNoteBodyWidthOptionBGeometryFactMeaning), 2000);
            Register(
                FloatingNoteBodyWidthOptionBScrollSearchFactName,
                FloatingNoteBodyWidthOptionBScrollSearchFactMeaning,
                () => FloatingNoteBodyWidthOptionBScenario.RunScrollSearchTagsAndSticky(
                    FloatingNoteBodyWidthOptionBScrollSearchFactMeaning), 3000);
            Register(
                FloatingVectorCardSurfacesFactName,
                FloatingVectorCardSurfacesFactMeaning,
                () => FloatingVectorCardSurfaceScenario.Run(FloatingVectorCardSurfacesFactMeaning), 2000);
            Register(
                ThemeLayeredControlSurfacesFactName,
                ThemeLayeredControlSurfacesFactMeaning,
                () => ThemeLayeredControlSurfaceScenario.Run(
                    theme,
                    ThemeLayeredControlSurfacesFactMeaning), 3500);
            Register(
                FormControlSurfaceAlignmentFactName,
                FormControlSurfaceAlignmentFactMeaning,
                () => ControlBoxModelScenario.RunFormAlignment(FormControlSurfaceAlignmentFactMeaning), 2000);
            Register(
                TextBoxSinglePaddingFactName,
                TextBoxSinglePaddingFactMeaning,
                () => ControlBoxModelScenario.RunTextPadding(theme, TextBoxSinglePaddingFactMeaning), 2000);
            Register(MotionFoundationFactName, MotionFoundationFactMeaning, () =>
            {
                var passed = MotionFoundationScenario.Run(theme);
                return (passed, MotionFoundationFactMeaning);
            }, 3500, timingSensitive: true);
            Register(
                MainWindowIssue362PolishFactName,
                MainWindowIssue362PolishFactMeaning,
                () => MainWindowIssue362PolishScenario.Run(theme, MainWindowIssue362PolishFactMeaning), 11900, timingSensitive: true);
            Register(
                MainWindowIssue363PolishFactName,
                MainWindowIssue363PolishFactMeaning,
                () => MainWindowIssue363PolishScenario.Run(theme, MainWindowIssue363PolishFactMeaning), 4500, timingSensitive: true);
            Register(
                MainWindowIssue364PolishFactName,
                MainWindowIssue364PolishFactMeaning,
                () => MainWindowIssue364PolishScenario.Run(theme, MainWindowIssue364PolishFactMeaning), 29900, timingSensitive: true);
            if (shardTotal > 1)
            {
                Register(
                    Issue365ScrollContextFactName + "#0",
                    Issue365ScrollContextFactMeaning + "（双窗分片）",
                    () => Issue365ScrollContextScenario.RunDualWindowPart(Issue365ScrollContextFactMeaning), 47700, sleepHeavy: true);
                Register(
                    Issue365ScrollContextFactName + "#1",
                    Issue365ScrollContextFactMeaning + "（次级与虚拟列表分片）",
                    () => Issue365ScrollContextScenario.RunSecondaryAndVirtualizedPart(Issue365ScrollContextFactMeaning), 20000, sleepHeavy: true);
            }
            else
            {
                Register(
                    Issue365ScrollContextFactName,
                    Issue365ScrollContextFactMeaning,
                    () => Issue365ScrollContextScenario.Run(Issue365ScrollContextFactMeaning), 67700, sleepHeavy: true);
            }

            Register(DuskFactName, DuskFactMeaning, () => FloatingDuskScenario.Run(theme), 38400, timingSensitive: true);
            Register(
                Issue366CountdownClosureFactName,
                Issue366CountdownClosureFactMeaning,
                () => FloatingIssue366CountdownScenario.Run(Issue366CountdownClosureFactMeaning), 4000);
            Register(
                CrossWindowVisualParityScenario.FactName,
                CrossWindowVisualParityScenario.FactMeaning,
                () => CrossWindowVisualParityScenario.Run(theme), 4500);
            Register(
                CrossDpiScreenReaderAndHighContrastScenario.FactName,
                CrossDpiScreenReaderAndHighContrastScenario.FactMeaning,
                () => CrossDpiScreenReaderAndHighContrastScenario.Run(theme), 20100);
            Register(
                MotionInterruptionReducedMotionAndIdleGateScenario.FactName,
                MotionInterruptionReducedMotionAndIdleGateScenario.FactMeaning,
                () => MotionInterruptionReducedMotionAndIdleGateScenario.Run(theme), 15900, timingSensitive: true);
            Register(
                ColorEmojiRenderingScenario.FactName,
                ColorEmojiRenderingScenario.FactMeaning,
                () => ColorEmojiRenderingScenario.Run(theme), 4000);
            Register(
                CountdownPointerDragReorderScenario.FactName,
                CountdownPointerDragReorderScenario.FactMeaning,
                () => CountdownPointerDragReorderScenario.Run(theme), 6000);
            Register(
                CountdownKeyboardBadgeAndResetScenario.FactName,
                CountdownKeyboardBadgeAndResetScenario.FactMeaning,
                () => CountdownKeyboardBadgeAndResetScenario.Run(theme), 6000);
            Register(
                CountdownCrossWindowSyncAndRestartScenario.FactName,
                CountdownCrossWindowSyncAndRestartScenario.FactMeaning,
                () => CountdownCrossWindowSyncAndRestartScenario.Run(theme), 7000);

            var selected = factFilter is not null
                ? registered.Where(entry => string.Equals(entry.Name, factFilter, StringComparison.Ordinal)).ToList()
                : SelectShardFacts(registered, shardIndex, shardTotal);
            if (factFilter is not null && selected.Count == 0)
            {
                failures.Add($"未找到指定独立验证事实：{factFilter}");
            }
            foreach (var entry in selected)
            {
                facts[entry.Name] = false;
            }

            foreach (var entry in selected)
            {
                ExecuteFact(entry);
            }
        }
        catch (Exception exception)
        {
            failures.Add($"独立窗口验证宿主初始化失败：{exception}");
        }

        Console.Out.Write(JsonSerializer.Serialize(facts));
        foreach (var failure in failures)
        {
            Console.Error.WriteLine(failure);
        }

        return facts.Count > 0 && facts.Values.All(passed => passed) ? 0 : 1;
    }
}
