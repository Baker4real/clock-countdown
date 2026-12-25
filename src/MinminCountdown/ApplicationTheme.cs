using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MinminCountdown;

/// <summary>
/// 应用固定为单一日间主题；Windows 对比度模式开启时将语义画刷映射为系统色。
/// Tokens 配色表是全部色值的唯一来源：每行声明原色键、语义画刷键、日间色值和系统对比度角色，
/// 由它生成 *Color 原色、冻结的 *Brush 画刷、组件别名与对比度映射；App.xaml 不写色值。
/// 分层与可读性契约见 DESIGN.md §13。
/// </summary>
internal sealed class ApplicationTheme : IDisposable
{
    private static readonly ThemeToken[] Tokens =
    [
        // 画布与表面（暮蓝金霞现行色板）
        Token("CanvasColor", "CanvasBrush", "#EEEAF9", SystemColorRole.Window),
        Token("BackgroundColor", "BackgroundBrush", "#EEEAF9", SystemColorRole.Window),
        Token("CardColor", "CardBrush", "#FFFEFD", SystemColorRole.Window),
        Token("PanelColor", "PanelBrush", "#FFFEFD", SystemColorRole.Window),
        // #360/#407：浮层独立珍珠白 Surface、冷紫细边、暮蓝弥散阴影与雾紫 hover；高对比由 Surface 样式去阴影。
        Token("OverlaySurfaceColor", "OverlaySurfaceBrush", "#FFFEFD", SystemColorRole.Window),
        Token("OverlayBorderColor", "OverlayBorderBrush", "#D2CCE2", SystemColorRole.WindowText),
        Token("OverlayShadowColor", "OverlayShadowBrush", "#1E313456", SystemColorRole.WindowText),
        Token("OverlayHoverColor", "OverlayHoverBrush", "#E0DAF1", SystemColorRole.Control),
        Token("CardAltColor", "CardAltBrush", "#F9F8FE", SystemColorRole.Window),
        Token("StatusBarColor", "StatusBarBrush", "#EEEAF9", SystemColorRole.Window),
        Token("NoteColor", "NoteBrush", "#FFFEFD", SystemColorRole.Window),
        Token("NoteWhiteColor", "NoteWhiteBrush", "#FFFEFD", SystemColorRole.Window),
        Token("NoteLineColor", "NoteLineBrush", "#D2CCE2", SystemColorRole.WindowText),
        Token("NoteActiveRailColor", "NoteActiveRailBrush", "#635495", SystemColorRole.Highlight),
        Token("NoteCompletedRailColor", "NoteCompletedRailBrush", "#595675", SystemColorRole.WindowText),
        Token("NoteTimelineColor", "NoteTimelineBrush", "#D2CCE2", SystemColorRole.WindowText),

        // 暮蓝金霞核心色板与文字/结构线
        Token("DuskInkColor", "DuskInkBrush", "#313456", SystemColorRole.WindowText),
        Token("PlatformIndigoColor", "PlatformIndigoBrush", "#484371", SystemColorRole.WindowText),
        Token("EnamelRoseColor", "EnamelRoseBrush", "#AD304B", SystemColorRole.WindowText),
        Token("SunsetGoldColor", "SunsetGoldBrush", "#FFE2A4", SystemColorRole.HighlightText),
        Token("LavenderMistColor", "LavenderMistBrush", "#EEEAF9", SystemColorRole.Window),
        Token("PearlColor", "PearlBrush", "#FFFEFD", SystemColorRole.Window),
        Token("DuskDangerColor", "DuskDangerBrush", "#992E3D", SystemColorRole.WindowText),
        Token("FloatingCoastRuleColor", "FloatingCoastRuleBrush", "#E0CED7", SystemColorRole.WindowText),
        Token("EnamelTopColor", "EnamelTopBrush", "#585383", SystemColorRole.Highlight),
        Token("EnamelBaseColor", "EnamelBaseBrush", "#403969", SystemColorRole.Highlight),
        Token("InkColor", "InkBrush", "#313456", SystemColorRole.WindowText),
        Token("BodyColor", "BodyBrush", "#484371", SystemColorRole.WindowText),
        Token("MutedColor", "MutedBrush", "#595675", SystemColorRole.WindowText),
        Token("ActiveColor", "ActiveBrush", "#403969", SystemColorRole.Highlight),
        Token("ActiveHoverColor", "ActiveHoverBrush", "#313456", SystemColorRole.Highlight),
        // #151：文本选区高亮独立语义色（不得复用 1px 结构线色）。
        Token("SelectionColor", "SelectionBrush", "#635495", SystemColorRole.Highlight),
        // #357/#407：站台靛釉面主行动纯色与冻结纵向渐变（常态与悬停最亮端 #585383 对珍珠白 6.996:1，叠加悬停高光实测 >= 5.2:1 >= 5.1:1）。
        Token("MainActionColor", "MainActionBrush", "#403969", SystemColorRole.Highlight),
        Token("MainActionTopColor", "MainActionTopBrush", "#585383", SystemColorRole.Highlight),
        Token("MainActionHoverColor", "MainActionHoverBrush", "#484371", SystemColorRole.Highlight),
        Token("MainActionHoverTopColor", "MainActionHoverTopBrush", "#585383", SystemColorRole.Highlight),
        Token("MainActionPressedColor", "MainActionPressedBrush", "#313456", SystemColorRole.Highlight),
        Token("MainActionFocusColor", "MainActionFocusBrush", "#484371", SystemColorRole.Highlight),
        Token("MainActionTextColor", "MainActionTextBrush", "#FFFEFD", SystemColorRole.HighlightText),
        Token("MainActionInnerHighlightColor", "MainActionInnerHighlightBrush", "#14FFFFFF", SystemColorRole.HighlightText),
        Token("PeachLineColor", "PeachLineBrush", "#D2CCE2", SystemColorRole.WindowText),
        Token("ControlBorderColor", "ControlBorderBrush", "#807B96", SystemColorRole.WindowText),
        Token("WhisperBorderColor", "WhisperBorderBrush", "#D2CCE2", SystemColorRole.WindowText),
        Token("SecondaryCapsuleColor", "SecondaryCapsuleBrush", "#F9F8FE", SystemColorRole.Window),
        Token("SecondaryCapsuleBorderColor", "SecondaryCapsuleBorderBrush", "#807B96", SystemColorRole.WindowText),
        Token("SecondaryCapsuleHoverColor", "SecondaryCapsuleHoverBrush", "#FFFEFD", SystemColorRole.Window),
        Token("SecondaryCapsuleHoverBorderColor", "SecondaryCapsuleHoverBorderBrush", "#484371", SystemColorRole.Highlight),
        Token("SecondaryCapsulePressedColor", "SecondaryCapsulePressedBrush", "#E0DAF1", SystemColorRole.Window),
        Token("InputSlotColor", "InputSlotBrush", "#FFFFFFFF", SystemColorRole.Window),
        Token("InputSlotBorderColor", "InputSlotBorderBrush", "#807B96", SystemColorRole.WindowText),
        Token("InputSlotInsetColor", "InputSlotInsetBrush", "#E0DAF1", SystemColorRole.WindowText),
        Token("InputSlotHoverBorderColor", "InputSlotHoverBorderBrush", "#585383", SystemColorRole.Highlight),
        Token("DangerColor", "DangerBrush", "#992E3D", SystemColorRole.WindowText),
        Token("InlineActionEditColor", "InlineActionEditBrush", "#484371", SystemColorRole.WindowText),
        Token("InlineActionDangerColor", "InlineActionDangerBrush", "#992E3D", SystemColorRole.WindowText),
        Token("SuccessColor", "SuccessBrush", "#484371", SystemColorRole.Highlight),
        Token("StatusSuccessColor", "StatusSuccessBrush", "#FF2F6B4F", SystemColorRole.WindowText),
        // #407：保留用户已有四色标签创建色板，绝不改写历史标签颜色。
        Token("TagColor", "TagBrush", "#FFF7E8", SystemColorRole.Control),
        Token("TagPalettePeachColor", "TagPalettePeachBrush", "#FBAE90", SystemColorRole.Control),
        Token("TagPaletteNoteYellowColor", "TagPaletteNoteYellowBrush", "#FEF5DC", SystemColorRole.Control),
        Token("TagPaletteCoralColor", "TagPaletteCoralBrush", "#F9DFDB", SystemColorRole.Control),
        Token("TagChipTextColor", "TagChipTextBrush", "#313456", SystemColorRole.WindowText),
        Token("TagChipBorderColor", "TagChipBorderBrush", "#D2CCE2", SystemColorRole.WindowText),
        Token("ExpiredColor", "ExpiredBrush", "#F6F4FA", SystemColorRole.Window),
        Token("SegmentSelectedColor", "SegmentSelectedBrush", "#E0DAF1", SystemColorRole.Highlight),
        Token("SegmentSelectedForegroundColor", "SegmentSelectedForegroundBrush", "#313456", SystemColorRole.HighlightText),
        Token("WorkspacePanelColor", "WorkspacePanelBrush", "#00FFFEFD", SystemColorRole.Window),
        Token("WorkspacePanelLineColor", "WorkspacePanelLineBrush", "#00D2CCE2", SystemColorRole.WindowText),
        Token("FloatingVectorCardColor", "FloatingVectorCardBrush", "#EBFFFEFD", SystemColorRole.Window),

        // 强调与海岸结构层
        Token("PrimaryCountdownNumberColor", "PrimaryCountdownNumberBrush", "#AD304B", SystemColorRole.WindowText),
        Token("PinkTintColor", "PinkTintBrush", "#E0DAF1", SystemColorRole.Window),
        Token("PinkAccentStrongColor", "PinkAccentStrongBrush", "#403969", SystemColorRole.Highlight),
        Token("PinkBlockColor", "PinkBlockBrush", "#E0DAF1", SystemColorRole.Window),
        Token("PinkTintSoftColor", "PinkTintSoftBrush", "#F6E6ED", SystemColorRole.Window),
        Token("MainPrimaryCountdownTopColor", "MainPrimaryCountdownTopBrush", "#E4DEFB", SystemColorRole.Window),
        Token("MainPrimaryCountdownMiddleColor", "MainPrimaryCountdownMiddleBrush", "#F6E6ED", SystemColorRole.Window),
        Token("MainPrimaryCountdownBottomColor", "MainPrimaryCountdownBottomBrush", "#FFE4D4", SystemColorRole.Window),
        Token("MainCoastEdgeColor", "MainCoastEdgeBrush", "#D2CCE2", SystemColorRole.WindowText),
        Token("MainCoastMutedColor", "MainCoastMutedBrush", "#595675", SystemColorRole.WindowText),
        Token("MainCoastExpiredColor", "MainCoastExpiredBrush", "#F6F4FA", SystemColorRole.Window),
        Token("MainCoastFieldColor", "MainCoastFieldBrush", "#807B96", SystemColorRole.WindowText),
        Token("MainCoastCeramicColor", "MainCoastCeramicBrush", "#F9F8FE", SystemColorRole.Window),
        Token("MainCoastTintColor", "MainCoastTintBrush", "#E0DAF1", SystemColorRole.Window),
        Token("MainCoastWarmEdgeColor", "MainCoastWarmEdgeBrush", "#FFF3E7", SystemColorRole.Window),
        Token("MainEnamelFootColor", "MainEnamelFootBrush", "#2C254E", SystemColorRole.Highlight),
        Token("MainEnamelHoverGlintColor", "MainEnamelHoverGlintBrush", "#1EFFFFFF", SystemColorRole.HighlightText),
        Token("EmptyStateHaloColor", "EmptyStateHaloBrush", "#FFFEFD", SystemColorRole.Window),
        Token("CompletedNoteStrikeColor", "CompletedNoteStrikeBrush", "#80595675", SystemColorRole.WindowText),
        Token("SecondaryBlockColor", "SecondaryBlockBrush", "#F9F8FE", SystemColorRole.Window),
        Token("PeachTintColor", "PeachTintBrush", "#E5DFFD", SystemColorRole.Window),
        Token("PeachRailColor", "PeachRailBrush", "#635495", SystemColorRole.Highlight),
        Token("PeachBadgeColor", "PeachBadgeBrush", "#D5CCF3", SystemColorRole.Window),
        Token("PeachBadgeMutedColor", "PeachBadgeMutedBrush", "#EEEAF9", SystemColorRole.Window),

        // 便签与提醒
        Token("WarningAccentColor", "WarningAccentBrush", "#FFAD4A10", SystemColorRole.WindowText),
        Token("WarningTintColor", "WarningTintBrush", "#FDEDD8", SystemColorRole.Window),
        Token("ReminderCardColor", "ReminderCardBrush", "#FFFEFD", SystemColorRole.Window),
        Token("ReminderPageColor", "ReminderPageBrush", "#EEEAF9", SystemColorRole.Window),
        Token("SourceNoteIconColor", "SourceNoteIconBrush", "#E0DAF1", SystemColorRole.Window),
        Token("DecoTextColor", "DecoTextBrush", "#807B96", SystemColorRole.WindowText),
        Token("DecoTextSoftColor", "DecoTextSoftBrush", "#595675", SystemColorRole.WindowText),

        // 日期印记 pastel 轮换
        Token("StampPinkColor", "StampPinkBrush", "#FEEFF1", SystemColorRole.Window),
        Token("StampPinkTextColor", "StampPinkTextBrush", "#D41F57", SystemColorRole.WindowText),
        Token("StampBlueColor", "StampBlueBrush", "#EEF5FE", SystemColorRole.Window),
        Token("StampBlueTextColor", "StampBlueTextBrush", "#FF1D6BB0", SystemColorRole.WindowText),
        Token("StampGreenColor", "StampGreenBrush", "#EDF6E8", SystemColorRole.Window),
        Token("StampGreenTextColor", "StampGreenTextBrush", "#FF26732D", SystemColorRole.WindowText),

        // 兼容保留的已折叠容器语义与悬浮窗组件原色
        Token("CharacterPanelColor", "CharacterPanelBrush", "#EEEAF9", SystemColorRole.Window),
        Token("CharacterLineColor", "CharacterLineBrush", "#D2CCE2", SystemColorRole.WindowText),
        Token("FloatingDayPrimaryCountdownAccentColor", "FloatingDayPrimaryCountdownAccentBrush", "#AD304B", SystemColorRole.Highlight),
        Token("FloatingDayPlushGlowColor", "FloatingDayPlushGlowBrush", "#484371", SystemColorRole.Window)
    ];

    // Tokens 与组件别名生成冻结 SolidColorBrush；主按钮的独立渐变资源也只整枚替换，不就地改色。
    // 就地改色会让 WPF 渲染线程遍历共享画刷的监听者，曾因悬空监听者以 0xC0000409 崩溃。
    // 窗口内的 DynamicResource 自动重取；复制了画刷实例的局部字典与窗口树外的托盘菜单
    // 由各自登记的 PaletteChanged 处理按应用资源重取。
    private static readonly (string Brush, string Color)[] ComponentAliases =
    [
        ("FloatingClockInkBrush", "DuskInkColor"),
        ("FloatingClockSecondsBrush", "EnamelRoseColor"),
        ("FloatingDuskSurfaceBrush", "PearlColor"),
        ("FloatingDayPanelBrush", "CardColor"),
        ("FloatingDayBackdropBrush", "BackgroundColor"),
        ("FloatingDayBorderBrush", "PeachLineColor"),
        ("FloatingDayHeaderBrush", "NoteColor"),
        ("FloatingDayHeaderTextBrush", "InkColor"),
        ("FloatingDayHeaderDangerBrush", "DangerColor"),
        ("FloatingDayHeaderHoverBrush", "CardAltColor"),
        ("FloatingDayHeaderSelectedBrush", "PinkAccentStrongColor"),
        ("FloatingDayHeaderSelectedTextBrush", "MainActionTextColor"),
        ("FloatingDaySurfaceBrush", "CardColor"),
        ("FloatingDayNoteCardBrush", "NoteColor"),
        ("FloatingDayNoteInputBrush", "NoteColor"),
        ("FloatingDayNoteInputTextBrush", "InkColor"),
        ("FloatingDayErrorBrush", "DangerColor"),
        ("FloatingDayTextBrush", "InkColor"),
        ("FloatingDayMutedBrush", "MutedColor"),
        ("FloatingHeaderTextBrush", "InkColor"),
        ("FloatingHeaderDangerBrush", "DangerColor"),
        ("FloatingHeaderHoverBrush", "CardAltColor"),
        ("FloatingHeaderSelectedBrush", "PinkAccentStrongColor"),
        ("FloatingHeaderSelectedTextBrush", "MainActionTextColor"),
        ("FloatingNoteInputTextBrush", "InkColor"),
        ("FloatingErrorBrush", "DangerColor"),
        ("FloatingMutedBrush", "MutedColor")
    ];

    private static readonly List<ScopedPaletteHandle> ActiveScopedPalettes = [];
    private readonly ResourceDictionary _resources;
    private bool _disposed;
    private static bool? _validationAnimationPreference;
    private static bool? _validationHighContrast;
    private static SystemContrastPalette? _validationSystemColors;
    private static event EventHandler? SystemPreferenceChanged;
    internal static event EventHandler? PaletteChanged;

    internal static int ActiveScopedPaletteCount => ActiveScopedPalettes.Count;

    internal readonly record struct ScopedPaletteMapping(string LocalKey, string SourceKey);

    internal enum ScopedPaletteHighContrastMode
    {
        ClearLocalOverrides,
        SyncAliases
    }

    internal sealed class ScopedPaletteHandle : IDisposable
    {
        private readonly ResourceDictionary _target;
        private readonly IReadOnlyList<ScopedPaletteMapping> _mappings;
        private readonly ScopedPaletteHighContrastMode _highContrastMode;
        private readonly Window? _lifetimeOwner;
        private bool _disposed;

        internal ScopedPaletteHandle(
            ResourceDictionary target,
            IReadOnlyList<ScopedPaletteMapping> mappings,
            ScopedPaletteHighContrastMode highContrastMode,
            Window? lifetimeOwner)
        {
            _target = target;
            _mappings = mappings;
            _highContrastMode = highContrastMode;
            _lifetimeOwner = lifetimeOwner;
            if (_lifetimeOwner is not null)
            {
                _lifetimeOwner.Closed += OnOwnerClosed;
            }
        }

        internal Window? LifetimeOwner => _lifetimeOwner;

        internal ResourceDictionary Target => _target;

        internal int SyncCount { get; private set; }

        internal bool IsDisposed => _disposed;

        internal void Sync()
        {
            if (_disposed)
            {
                return;
            }

            SyncCount++;
            SyncScopedDictionary(_target, _mappings, _highContrastMode);
        }

        private void OnOwnerClosed(object? sender, EventArgs args) => Dispose();

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_lifetimeOwner is not null)
            {
                _lifetimeOwner.Closed -= OnOwnerClosed;
            }

            ActiveScopedPalettes.Remove(this);
        }
    }

    internal static ScopedPaletteHandle AttachScopedPalette(
        Window window,
        IReadOnlyList<ScopedPaletteMapping> mappings,
        ScopedPaletteHighContrastMode highContrastMode = ScopedPaletteHighContrastMode.ClearLocalOverrides)
    {
        ArgumentNullException.ThrowIfNull(window);
        return AttachScopedPalette(window, window.Resources, mappings, highContrastMode);
    }

    internal static ScopedPaletteHandle AttachScopedPalette(
        Window lifetimeOwner,
        ResourceDictionary target,
        IReadOnlyList<ScopedPaletteMapping> mappings,
        ScopedPaletteHighContrastMode highContrastMode = ScopedPaletteHighContrastMode.ClearLocalOverrides)
    {
        ArgumentNullException.ThrowIfNull(lifetimeOwner);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(mappings);
        DisposeMatchingScopedPalettes(lifetimeOwner, target);
        var handle = new ScopedPaletteHandle(target, mappings, highContrastMode, lifetimeOwner);
        ActiveScopedPalettes.Add(handle);
        try
        {
            handle.Sync();
        }
        catch
        {
            handle.Dispose();
            throw;
        }

        return handle;
    }

    internal static ScopedPaletteHandle RegisterSharedScopedPalette(
        ResourceDictionary target,
        IReadOnlyList<ScopedPaletteMapping> mappings,
        ScopedPaletteHighContrastMode highContrastMode = ScopedPaletteHighContrastMode.SyncAliases)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(mappings);
        DisposeMatchingScopedPalettes(lifetimeOwner: null, target);
        var handle = new ScopedPaletteHandle(target, mappings, highContrastMode, lifetimeOwner: null);
        ActiveScopedPalettes.Add(handle);
        try
        {
            handle.Sync();
        }
        catch
        {
            handle.Dispose();
            throw;
        }

        return handle;
    }

    internal static void ApplyDayScopedPalette(
        ResourceDictionary target,
        IReadOnlyList<ScopedPaletteMapping> mappings)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(mappings);
        SyncScopedDictionary(target, mappings, ScopedPaletteHighContrastMode.ClearLocalOverrides);
    }

    private static void DisposeMatchingScopedPalettes(Window? lifetimeOwner, ResourceDictionary target)
    {
        if (ActiveScopedPalettes.Count == 0)
        {
            return;
        }

        foreach (var existing in ActiveScopedPalettes.ToArray())
        {
            if (ReferenceEquals(existing.LifetimeOwner, lifetimeOwner) &&
                ReferenceEquals(existing.Target, target))
            {
                existing.Dispose();
            }
        }
    }
    public static readonly DependencyProperty IsSystemContrastProperty = DependencyProperty.RegisterAttached(
        "IsSystemContrast", typeof(bool), typeof(ApplicationTheme),
        new FrameworkPropertyMetadata(
            false,
            FrameworkPropertyMetadataOptions.Inherits,
            static (dependencyObject, _) => DisabledStateBehavior.OnSystemContrastChanged(dependencyObject)));
    public static bool GetIsSystemContrast(DependencyObject element) => (bool)element.GetValue(IsSystemContrastProperty);
    public static void SetIsSystemContrast(DependencyObject element, bool value) => element.SetValue(IsSystemContrastProperty, value);

    static ApplicationTheme()
    {
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) => ((Window)sender).SetResourceReference(IsSystemContrastProperty, "SystemContrastEnabled")));
    }

    internal static bool HighContrastEnabled => _validationHighContrast ?? SystemParameters.HighContrast;

    internal static Color DayColorFor(string brushKey) => Tokens.First(token => token.BrushKey == brushKey).Color;

    internal static string DayHexFor(string brushKey)
    {
        var color = DayColorFor(brushKey);
        return $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    }

    internal static HighContrastPreferenceScope OverrideHighContrastForValidation(bool enabled)
    {
        EnsureMotionValidationContext();
        if (_validationHighContrast.HasValue)
        {
            throw new InvalidOperationException("对比度验证偏好作用域不能嵌套。");
        }

        _validationHighContrast = enabled;
        SystemPreferenceChanged?.Invoke(null, EventArgs.Empty);
        return new HighContrastPreferenceScope();
    }

    internal sealed record SystemContrastPalette(Color Window, Color WindowText, Color Control,
        Color ControlText, Color Highlight, Color HighlightText, Color GrayText);

    internal sealed class HighContrastPreferenceScope : IDisposable
    {
        internal void ChangeColors(SystemContrastPalette colors)
        {
            EnsureMotionValidationContext();
            _validationSystemColors = colors;
            SystemPreferenceChanged?.Invoke(null, EventArgs.Empty);
        }

        public void Dispose()
        {
            Application.Current.Dispatcher.VerifyAccess();
            _validationHighContrast = null;
            _validationSystemColors = null;
            SystemPreferenceChanged?.Invoke(null, EventArgs.Empty);
        }
    }

    public ApplicationTheme(ResourceDictionary resources)
    {
        _resources = resources;
        SystemPreferenceChanged += OnSystemPreferenceChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    // App.xaml 不写色值：启动入口在任何窗口之前先写入日间色板，等同原先 XAML 声明的默认值；
    // 系统对比度映射、动效 token 与配色刷新仍由 Apply 负责。
    internal static void WriteDayPalette(ResourceDictionary resources)
    {
        resources.BeginInit();
        try
        {
            WritePalette(resources, static token => token.Color);
            WriteMainActionGradients(resources, highContrast: false);
            WriteIssue364Resources(resources, highContrast: false);
            WriteIssue366Resources(resources);
        }
        finally
        {
            resources.EndInit();
        }
    }

    public void Apply()
    {
        var systemColors = _validationSystemColors ?? new SystemContrastPalette(SystemColors.WindowColor,
            SystemColors.WindowTextColor, SystemColors.ControlColor, SystemColors.ControlTextColor,
            SystemColors.HighlightColor, SystemColors.HighlightTextColor, SystemColors.GrayTextColor);
        var highContrast = HighContrastEnabled;
        // 批量写入：逐键写入时每个键都会遍历全部窗口失效一次，EndInit 只遍历一次。
        _resources.BeginInit();
        try
        {
            _resources["SystemContrastEnabled"] = highContrast;
            SetBrush(_resources, "SystemContrastDisabledTextBrush", systemColors.GrayText);
            SetBrush(_resources, "SystemContrastControlBrush", systemColors.Control);
            WritePalette(_resources, token => highContrast ? SystemColorFor(token.SystemRole, systemColors) : token.Color);
            WriteMainActionGradients(_resources, highContrast);
            WriteIssue364Resources(_resources, highContrast);
            WriteIssue366Resources(_resources);
            ApplyMotionTokens();
        }
        finally
        {
            _resources.EndInit();
        }
        // 先同步全部声明式局部色板作用域（高对比自动卸载局部覆写，日间绑定冻结别名），
        // 再触发 PaletteChanged，确保 DwmWindowChrome 边框同步与各窗回调恒读到最新局部色板，不再依赖构造顺序。
        SyncScopedPalettes();
        PaletteChanged?.Invoke(this, EventArgs.Empty);
    }

    private static void SyncScopedPalettes()
    {
        if (ActiveScopedPalettes.Count == 0)
        {
            return;
        }

        foreach (var scope in ActiveScopedPalettes.ToArray())
        {
            scope.Sync();
        }
    }

    private static void SyncScopedDictionary(
        ResourceDictionary target,
        IReadOnlyList<ScopedPaletteMapping> mappings,
        ScopedPaletteHighContrastMode highContrastMode)
    {
        if (HighContrastEnabled && highContrastMode == ScopedPaletteHighContrastMode.ClearLocalOverrides)
        {
            // 不能用 BeginInit/EndInit 包裹存活 Window/FrameworkElement.Resources：
            // 重复 EndInit 在 WPF _ownerFEs 上不会广播单键移除通知，必须直接 Remove 触发 DynamicResource 重解析。
            foreach (var mapping in mappings)
            {
                if (target.Contains(mapping.LocalKey))
                {
                    target.Remove(mapping.LocalKey);
                }
            }

            return;
        }

        var app = Application.Current
            ?? throw new InvalidOperationException("同步局部色板需要已初始化的 WPF Application。");
        foreach (var mapping in mappings)
        {
            var resolved = app.TryFindResource(mapping.SourceKey)
                ?? throw new ResourceReferenceKeyNotFoundException($"未找到“{mapping.SourceKey}”资源。", mapping.SourceKey);
            if (!Equals(target[mapping.LocalKey], resolved))
            {
                target[mapping.LocalKey] = resolved;
            }
        }
    }

    private static void WritePalette(ResourceDictionary resources, Func<ThemeToken, Color> colorOf)
    {
        var colors = new Dictionary<string, Color>(StringComparer.Ordinal);
        foreach (var token in Tokens)
        {
            var color = colorOf(token);
            colors.Add(token.ColorKey, color);
            resources[token.ColorKey] = color;
            SetBrush(resources, token.BrushKey, color);
        }
        foreach (var alias in ComponentAliases)
        {
            SetBrush(resources, alias.Brush, colors[alias.Color]);
        }
    }

    private static void WriteMainActionGradients(ResourceDictionary resources, bool highContrast)
    {
        if (highContrast)
        {
            // 与纯色语义共享同一冻结系统画刷，真实模板中的 DynamicResource 会立即收敛为实心 Highlight。
            resources["FloatingEnamelBrush"] = resources["MainActionBrush"];
            resources["MainActionGradientBrush"] = resources["MainActionBrush"];
            resources["MainActionHoverGradientBrush"] = resources["MainActionHoverBrush"];
            return;
        }

        SetVerticalGradient(resources, "FloatingEnamelBrush", "EnamelTopColor", "EnamelBaseColor");
        SetVerticalGradient(resources, "MainActionGradientBrush", "MainActionTopColor", "MainActionColor");
        SetVerticalGradient(resources, "MainActionHoverGradientBrush", "MainActionHoverTopColor", "MainActionHoverColor");
    }

    private static void WriteIssue366Resources(ResourceDictionary resources)
    {
        // #366/#407：保留仍由暮色底栏与到站状态消费的 15 DIP 徽章字号，退役无消费者旧字号键。
        resources["WorkdayCompletionBadgeFontSize"] = 15d;
    }

    private static void WriteIssue364Resources(ResourceDictionary resources, bool highContrast)
    {
        if (highContrast)
        {
            resources["MainPrimaryCountdownGradientBrush"] = resources["CardBrush"];
        }
        else
        {
            var glaze = new LinearGradientBrush
            {
                EndPoint = new Point(1, 0),
                GradientStops =
                {
                    new((Color)resources["MainPrimaryCountdownTopColor"], 0),
                    new((Color)resources["MainPrimaryCountdownMiddleColor"], .55),
                    new((Color)resources["MainPrimaryCountdownBottomColor"], 1)
                }
            };
            glaze.Freeze();
            resources["MainPrimaryCountdownGradientBrush"] = glaze;
        }

        // #364：所有已完成便签共享同一枚冻结 1 DIP 删除线；主题切换整枚替换，不在渲染线程改色。
        var pen = new Pen((Brush)resources["CompletedNoteStrikeBrush"], 1)
        {
            StartLineCap = PenLineCap.Flat,
            EndLineCap = PenLineCap.Flat
        };
        pen.Freeze();
        var decoration = new TextDecoration
        {
            Location = TextDecorationLocation.Strikethrough,
            Pen = pen,
            PenThicknessUnit = TextDecorationUnit.Pixel,
            PenOffset = 0,
            PenOffsetUnit = TextDecorationUnit.Pixel
        };
        var decorations = new TextDecorationCollection { decoration };
        decorations.Freeze();
        resources["CompletedNoteStrikeDecoration"] = decorations;
    }

    private static void SetVerticalGradient(
        ResourceDictionary resources,
        string key,
        string topColorKey,
        string bottomColorKey)
    {
        var top = (Color)resources[topColorKey];
        var bottom = (Color)resources[bottomColorKey];
        if (resources[key] is LinearGradientBrush { IsFrozen: true } current &&
            current.StartPoint == new Point(0, 0) && current.EndPoint == new Point(0, 1) &&
            current.GradientStops.Count == 2 &&
            current.GradientStops[0].Offset == 0 && current.GradientStops[0].Color == top &&
            current.GradientStops[1].Offset == 1 && current.GradientStops[1].Color == bottom)
        {
            return;
        }

        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops = [new GradientStop(top, 0), new GradientStop(bottom, 1)]
        };
        brush.Freeze();
        resources[key] = brush;
    }

    private static void SetBrush(ResourceDictionary resources, string key, Color color)
    {
        if (resources[key] is SolidColorBrush { IsFrozen: true } current && current.Color == color) return;
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        resources[key] = brush;
    }

    internal static void ApplyContrastAwareBrush(System.Windows.Controls.Border surface,
        DependencyProperty property, Brush dayBrush, string contrastKey)
    {
        var style = new Style(typeof(System.Windows.Controls.Border), surface.Style);
        style.Setters.Add(new Setter(property, dayBrush));
        var trigger = new Trigger { Property = IsSystemContrastProperty, Value = true };
        trigger.Setters.Add(new Setter(property, new DynamicResourceExtension(contrastKey)));
        style.Triggers.Add(trigger);
        surface.Style = style;
    }

    internal static void ApplyFloatingVectorCardSurface(System.Windows.Controls.Border surface)
    {
        var style = new Style(typeof(System.Windows.Controls.Border), surface.Style);
        style.Setters.Add(new Setter(
            System.Windows.Controls.Border.BackgroundProperty,
            new DynamicResourceExtension("FloatingVectorCardBrush")));
        style.Setters.Add(new Setter(
            System.Windows.Controls.Border.BorderBrushProperty,
            new DynamicResourceExtension("WhisperBorderBrush")));
        style.Setters.Add(new Setter(System.Windows.Controls.Border.CornerRadiusProperty, new CornerRadius(12)));
        var contrast = new Trigger { Property = IsSystemContrastProperty, Value = true };
        contrast.Setters.Add(new Setter(System.Windows.Controls.Border.CornerRadiusProperty, new CornerRadius(0)));
        style.Triggers.Add(contrast);
        surface.Style = style;
        surface.BorderThickness = new Thickness(1);
    }

    private static Color SystemColorFor(SystemColorRole role, SystemContrastPalette palette) => role switch
    {
        SystemColorRole.Window => palette.Window,
        SystemColorRole.WindowText => palette.WindowText,
        SystemColorRole.Control => palette.Control,
        SystemColorRole.ControlText => palette.ControlText,
        SystemColorRole.Highlight => palette.Highlight,
        SystemColorRole.HighlightText => palette.HighlightText,
        _ => throw new ArgumentOutOfRangeException(nameof(role))
    };

    private void OnSystemParametersChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (string.IsNullOrEmpty(args.PropertyName) || args.PropertyName is nameof(SystemParameters.HighContrast) or nameof(SystemParameters.ClientAreaAnimation))
            OnSystemPreferenceChanged(sender, EventArgs.Empty);
    }

    private void OnUserPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs args)
    {
        if (args.Category is Microsoft.Win32.UserPreferenceCategory.Accessibility or
            Microsoft.Win32.UserPreferenceCategory.Color or Microsoft.Win32.UserPreferenceCategory.VisualStyle)
            OnSystemPreferenceChanged(sender, EventArgs.Empty);
    }

    private void OnSystemPreferenceChanged(object? sender, EventArgs args)
    {
        var dispatcher = Application.Current.Dispatcher;
        if (_disposed || dispatcher.HasShutdownStarted) return;
        if (!dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(() => { if (!_disposed) Apply(); });
            return;
        }
        Apply();
    }

    public void Dispose()
    {
        _disposed = true;
        SystemPreferenceChanged -= OnSystemPreferenceChanged;
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }

    private void ApplyMotionTokens()
    {
        var enabled = ClientAreaAnimationEnabled;
        _resources["MotionHoverDuration"] = new Duration(
            enabled ? MotionTokens.HoverDuration : TimeSpan.Zero);
        _resources["MotionPressDuration"] = new Duration(
            enabled ? MotionTokens.PressDuration : TimeSpan.Zero);
        _resources["MotionPopupEnterDuration"] = new Duration(
            enabled ? MotionTokens.PopupEnterDuration : TimeSpan.Zero);
        _resources["MotionPopupExitDuration"] = new Duration(
            enabled ? MotionTokens.PopupExitDuration : TimeSpan.Zero);
        _resources["MotionIndicatorDuration"] = new Duration(
            enabled ? MotionTokens.IndicatorDuration : TimeSpan.Zero);
        _resources["MotionRevealExpandDuration"] = new Duration(
            enabled ? MotionTokens.RevealExpandDuration : TimeSpan.Zero);
        _resources["MotionRevealCollapseDuration"] = new Duration(
            enabled ? MotionTokens.RevealCollapseDuration : TimeSpan.Zero);
        _resources["MotionWorkspaceEnterDuration"] = new Duration(
            enabled ? MotionTokens.WorkspaceEnterDuration : TimeSpan.Zero);
        _resources["MotionCheckTickDuration"] = new Duration(
            enabled ? MotionTokens.CheckTickDuration : TimeSpan.Zero);
        _resources["MotionNoteCompletionExitDuration"] = new Duration(
            enabled ? MotionTokens.NoteCompletionExitDuration : TimeSpan.Zero);
        _resources["MotionStatusSuccessFadeDuration"] = new Duration(
            enabled ? MotionTokens.StatusSuccessFadeDuration : TimeSpan.Zero);
        _resources["MotionEaseOut"] = MotionTokens.CreateEaseOut();
        _resources["MotionCubicEaseOut"] = new CubicEase
        {
            EasingMode = EasingMode.EaseOut
        };
    }

    internal static bool MeetsContrast(Brush background, Brush foreground, double minimum)
    {
        if (foreground is not SolidColorBrush foregroundBrush) return false;
        return background switch
        {
            SolidColorBrush backgroundBrush => MeetsContrast(backgroundBrush.Color, foregroundBrush.Color, minimum),
            LinearGradientBrush gradient => gradient.GradientStops.Count > 0 &&
                gradient.GradientStops.All(stop => MeetsContrast(stop.Color, foregroundBrush.Color, minimum)),
            _ => false
        };
    }

    internal static bool MeetsContrast(Color first, Color second, double minimum)
    {
        static double Luminance(Color color)
        {
            static double Channel(byte value)
            {
                var normalized = value / 255d;
                return normalized <= 0.04045
                    ? normalized / 12.92
                    : Math.Pow((normalized + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * Channel(color.R) +
                0.7152 * Channel(color.G) +
                0.0722 * Channel(color.B);
        }

        var firstLuminance = Luminance(first);
        var secondLuminance = Luminance(second);
        var ratio = (Math.Max(firstLuminance, secondLuminance) + 0.05) /
            (Math.Min(firstLuminance, secondLuminance) + 0.05);
        return ratio >= minimum;
    }

    // #194：所有动效的即时等价入口——读取系统「客户区动画」开关
    //（SystemParameters.ClientAreaAnimation）。系统关闭时每个动效 token 都变为零时长。
    internal static bool ClientAreaAnimationEnabled =>
        _validationAnimationPreference ?? SystemParameters.ClientAreaAnimation;

    internal static TimeSpan GetEffectiveMotionDuration(TimeSpan enabledDuration) =>
        ClientAreaAnimationEnabled ? enabledDuration : TimeSpan.Zero;

    internal static bool HasAnimationPreferenceOverrideForValidation =>
        _validationAnimationPreference.HasValue;

    internal static IDisposable OverrideAnimationPreferenceForValidation(bool enabled)
    {
        EnsureMotionValidationContext();
        if (_validationAnimationPreference.HasValue)
        {
            throw new InvalidOperationException("动效验证偏好作用域不能嵌套。");
        }

        _validationAnimationPreference = enabled;
        return new AnimationPreferenceScope(Application.Current.Dispatcher);
    }

    internal static void EnsureMotionValidationContext()
    {
        var application = Application.Current ??
            throw new InvalidOperationException("动效验证需要已初始化的 WPF Application。");
        application.Dispatcher.VerifyAccess();
        if (System.Threading.Thread.CurrentThread.GetApartmentState() != System.Threading.ApartmentState.STA ||
            string.Equals(Environment.GetEnvironmentVariable("MINMIN_SUITE_ALLOW_UNISOLATED"), "1",
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException("动效验证输入只允许 STA 隔离桌面，不能使用非隔离绕过。");
        }

    }

    private sealed class AnimationPreferenceScope(System.Windows.Threading.Dispatcher dispatcher) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            dispatcher.VerifyAccess();
            if (!_disposed)
            {
                _validationAnimationPreference = null;
                _disposed = true;
            }
        }
    }

    private static ThemeToken Token(
        string colorKey,
        string brushKey,
        string dayColor,
        SystemColorRole systemRole) =>
        new(colorKey, brushKey, ParseColor(dayColor), systemRole);

    private static Color ParseColor(string value) =>
        ColorConverter.ConvertFromString(value) is Color color
            ? color
            : throw new InvalidOperationException($"无法解析主题颜色：{value}");

    private sealed record ThemeToken(
        string ColorKey,
        string BrushKey,
        Color Color,
        SystemColorRole SystemRole);

    // 系统对比度模式下每个原色改用的系统色；与色值同行声明，漏写角色即编译失败。
    private enum SystemColorRole
    {
        Window,
        WindowText,
        Control,
        ControlText,
        Highlight,
        HighlightText
    }
}

internal static class MotionTokens
{
    internal static readonly TimeSpan HoverDuration = TimeSpan.FromMilliseconds(120);
    internal static readonly TimeSpan PressDuration = TimeSpan.FromMilliseconds(100);
    internal static readonly TimeSpan PopupEnterDuration = TimeSpan.FromMilliseconds(140);
    internal static readonly TimeSpan PopupExitDuration = TimeSpan.FromMilliseconds(90);
    internal static readonly TimeSpan IndicatorDuration = TimeSpan.FromMilliseconds(160);
    internal static readonly TimeSpan RevealExpandDuration = TimeSpan.FromMilliseconds(180);
    internal static readonly TimeSpan RevealCollapseDuration = TimeSpan.FromMilliseconds(130);
    internal static readonly TimeSpan WorkspaceEnterDuration = TimeSpan.FromMilliseconds(110);
    internal static readonly TimeSpan CheckTickDuration = TimeSpan.FromMilliseconds(100);
    internal static readonly TimeSpan NoteCompletionExitDuration = TimeSpan.FromMilliseconds(160);
    internal static readonly TimeSpan StatusSuccessFadeDuration = TimeSpan.FromMilliseconds(200);

    internal static PowerEase CreateEaseOut() => new()
    {
        EasingMode = EasingMode.EaseOut,
        Power = 4
    };
}
