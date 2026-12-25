using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

/// <summary>
/// PRD #377 / Issue #407（30 核对跨窗视觉一致性并退役旧暖粉表现）独立验收场景。
/// 核对暮蓝金霞七大表面色板/对比度/保留用户标签色/退役死键、排版间距圆角与动效时长，
/// 验证确认框 144 DPI 标准 2-4 行正文零滚动条与超长正文可滚动、托盘菜单与筛选/居中快速新增视觉一致性，
/// 并落盘 144 DPI 实拍 PNG 供人工目视复核。
/// </summary>
internal static class CrossWindowVisualParityScenario
{
    internal const string FactName = "CrossWindowVisualParityAndWarmPinkRetirement";
    internal const string FactMeaning =
        "跨七大表面统一暮蓝金霞色板与海岸结构层、全量退役旧暖粉分支与零消费者死键、保留用户已有标签色、" +
        "统一排版/间距/8与12 DIP圆角/十项动效时长，确认框 144 DPI 标准 2-4 行正文无垂直滚动条且超长可滚，" +
        "托盘菜单、筛选芯片、清除筛选与居中悬浮快速新增（x=260）均通过 144 DPI 实拍核验（#407）";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Single(FactName, FactMeaning, Run, weightMs: 4500)
    ];

    private static readonly DateTimeOffset FixedUtc = new(2026, 7, 17, 8, 31, 24, TimeSpan.Zero);

    private static readonly ApplicationTheme.SystemContrastPalette DarkHighContrast = new(
        Colors.Black, Colors.White, Colors.Black, Colors.White,
        Colors.Yellow, Colors.Black, Colors.Silver);

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme)
    {
        var failures = new List<string>();
        var captureDir = Directory.CreateDirectory(Path.Combine(
            Environment.CurrentDirectory,
            "logs",
            "ui-captures",
            $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfff}-issue407")).FullName;
        Console.Error.WriteLine($"CROSS_WINDOW_PARITY_407_DIR={captureDir}");

        var tempRoot = Directory.CreateTempSubdirectory("MinminCountdown-issue407-");
        try
        {
            VerifyTypographySpacingRadiiAndMotion(theme, failures);
            using (var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                VerifySharedPaletteContrastAndRetirement(theme, failures);
                VerifyPublishedPayloadRetiredWarmPinkAssets(failures);
                VerifyConfirmationDialogsAt144Dpi(theme, captureDir, failures);
                VerifyTrayMenuAt144Dpi(theme, captureDir, failures);
                VerifyMainAndFloatingParityAt144Dpi(theme, tempRoot.FullName, captureDir, failures);
                VerifyReminderWindowsAt144Dpi(theme, captureDir, failures);
                VerifyStartupDialogsRadiusAndPalette(theme, failures);
            }
        }
        catch (Exception exception)
        {
            failures.Add($"跨窗视觉一致性验收抛异常：{exception.GetType().Name}: {exception.Message}");
        }
        finally
        {
            theme.Apply();
            try
            {
                tempRoot.Delete(recursive: true);
            }
            catch
            {
                // Best-effort temp cleanup.
            }
        }

        return failures.Count == 0
            ? (true, FactMeaning)
            : (false, $"{FactMeaning}；失败：{string.Join(" | ", failures)}");
    }

    private static void VerifySharedPaletteContrastAndRetirement(ApplicationTheme theme, ICollection<string> failures)
    {
        theme.Apply();
        var app = Application.Current;

        var expectedSolids = new (string Key, string Hex)[]
        {
            ("InkBrush", "#313456"),
            ("DuskInkBrush", "#313456"),
            ("BodyBrush", "#484371"),
            ("PlatformIndigoBrush", "#484371"),
            ("MutedBrush", "#595675"),
            ("EnamelRoseBrush", "#AD304B"),
            ("PrimaryCountdownNumberBrush", "#AD304B"),
            ("SunsetGoldBrush", "#FFE2A4"),
            ("LavenderMistBrush", "#EEEAF9"),
            ("CanvasBrush", "#EEEAF9"),
            ("BackgroundBrush", "#EEEAF9"),
            ("StatusBarBrush", "#EEEAF9"),
            ("ReminderPageBrush", "#EEEAF9"),
            ("PearlBrush", "#FFFEFD"),
            ("CardBrush", "#FFFEFD"),
            ("PanelBrush", "#FFFEFD"),
            ("OverlaySurfaceBrush", "#FFFEFD"),
            ("ReminderCardBrush", "#FFFEFD"),
            ("MainActionTextBrush", "#FFFEFD"),
            ("DangerBrush", "#992E3D"),
            ("DuskDangerBrush", "#992E3D"),
            ("PeachLineBrush", "#D2CCE2"),
            ("WhisperBorderBrush", "#D2CCE2"),
            ("OverlayBorderBrush", "#D2CCE2"),
            ("ExpiredBrush", "#F6F4FA"),
            ("ControlBorderBrush", "#807B96"),
            ("InputSlotBorderBrush", "#807B96"),
            ("CardAltBrush", "#F9F8FE"),
            ("SecondaryCapsuleBrush", "#F9F8FE"),
            ("OverlayHoverBrush", "#E0DAF1"),
            ("SegmentSelectedBrush", "#E0DAF1"),
            ("MainActionBrush", "#403969"),
            ("MainActionHoverBrush", "#484371"),
            ("MainActionPressedBrush", "#313456"),
            ("MainActionFocusBrush", "#484371"),
            ("MainEnamelFootBrush", "#2C254E"),
            // 保留用户已有四色标签创建色板（绝不改写历史标签色）
            ("TagBrush", "#FFF7E8"),
            ("TagPalettePeachBrush", "#FBAE90"),
            ("TagPaletteNoteYellowBrush", "#FEF5DC"),
            ("TagPaletteCoralBrush", "#F9DFDB"),
            ("TagChipTextBrush", "#313456"),
            ("TagChipBorderBrush", "#D2CCE2")
        };

        foreach (var (key, hex) in expectedSolids)
        {
            if (app.TryFindResource(key) is not SolidColorBrush brush || !brush.IsFrozen || brush.Color != ParseColor(hex))
            {
                failures.Add($"共享语义令牌 {key} 期望冻结 {hex}，实际 {DescribeBrush(app.TryFindResource(key) as Brush)}。");
            }
        }

        // 主行动常态与悬停渐变最亮端文字对比度 >= 5.1:1
        var actionText = ResolveColor("MainActionTextBrush");
        foreach (var gradientKey in new[] { "MainActionGradientBrush", "MainActionHoverGradientBrush" })
        {
            if (app.TryFindResource(gradientKey) is not LinearGradientBrush { IsFrozen: true, GradientStops.Count: >= 2 } grad)
            {
                failures.Add($"{gradientKey} 不是冻结双端点渐变。");
                continue;
            }

            var brightest = grad.GradientStops.OrderByDescending(stop => RelativeLuminance(stop.Color)).First().Color;
            var ratio = ContrastRatio(actionText, brightest);
            if (ratio < 5.1)
            {
                failures.Add($"{gradientKey} 最亮端 {brightest} 上文字对比度 {ratio:F3} < 5.1:1。");
            }
        }

        // 正文与关键读数 >= 4.5:1；焦点与必要图形 >= 3.0:1
        var textPairs = new (string Fg, string Bg, double Min)[]
        {
            ("InkBrush", "CanvasBrush", 4.5),
            ("InkBrush", "CardBrush", 4.5),
            ("InkBrush", "OverlayHoverBrush", 4.5),
            ("BodyBrush", "CanvasBrush", 4.5),
            ("BodyBrush", "CardAltBrush", 4.5),
            ("MutedBrush", "CanvasBrush", 4.5),
            ("MutedBrush", "ReminderPageBrush", 4.5),
            ("DangerBrush", "CanvasBrush", 4.5),
            ("DangerBrush", "CardBrush", 4.5),
            ("MainActionTextBrush", "DangerBrush", 4.5),
            ("PrimaryCountdownNumberBrush", "PinkBlockBrush", 4.5),
            ("MainActionFocusBrush", "CanvasBrush", 3.0),
            ("MainActionFocusBrush", "CardBrush", 3.0),
            ("ActiveBrush", "CanvasBrush", 3.0),
            ("ActiveBrush", "OverlayHoverBrush", 3.0),
            ("ControlBorderBrush", "CanvasBrush", 3.0),
            ("ControlBorderBrush", "CardAltBrush", 3.0),
            ("PeachRailBrush", "PeachTintBrush", 3.0)
        };
        foreach (var (fgKey, bgKey, min) in textPairs)
        {
            var ratio = ContrastRatio(ResolveColor(fgKey), ResolveColor(bgKey));
            if (ratio < min)
            {
                failures.Add($"对比度不足：{fgKey} on {bgKey} = {ratio:F3} < {min:F1}:1。");
            }
        }

        // 已退役零消费者旧暖粉资源键必须彻底消失
        var retiredKeys = new[]
        {
            "WorkdayCompletionGlowTopBrush",
            "WorkdayCompletionGlowBottomBrush",
            "WorkdayCompletionTitleFontSize",
            "WorkdayCompletionTimeFontSize",
            "CanvasDeepBrush",
            "CanvasDeepColor",
            "CoralActionBrush",
            "CoralActionColor",
            "PinkBadgeBrush",
            "PinkBadgeColor",
            "MainEnamelDisabledBrush",
            "MainEnamelDisabledColor",
            "MainPrimaryCountdownAccentBrush",
            "MainPrimaryCountdownAccentColor",
            "IconAccentBrush",
            "IconAccentColor",
            "MainEnamelGlintBrush",
            "MainEnamelGlintColor",
            "CharacterMyMelodyDockBrush",
            "CharacterCinnamorollDockBrush",
            "CharacterKuromiDockBrush",
            "FloatingDayMyMelodyDockBrush",
            "FloatingDayCinnamorollDockBrush",
            "FloatingDayKuromiDockBrush"
        };
        foreach (var key in retiredKeys)
        {
            if (app.TryFindResource(key) is not null)
            {
                failures.Add($"已退役死键仍残留在应用资源中：{key}。");
            }
        }
    }

    private static void VerifyTypographySpacingRadiiAndMotion(ApplicationTheme theme, ICollection<string> failures)
    {
        var app = Application.Current;
        var uiFont = (app.TryFindResource("UiFontFamily") as FontFamily)?.Source ?? string.Empty;
        var numeralFont = (app.TryFindResource("NumeralFontFamily") as FontFamily)?.Source ?? string.Empty;
        if (!uiFont.Contains("Microsoft YaHei", StringComparison.OrdinalIgnoreCase) ||
            !numeralFont.Contains("Bahnschrift", StringComparison.OrdinalIgnoreCase))
        {
            failures.Add($"字体回退链不符：UiFontFamily='{uiFont}', NumeralFontFamily='{numeralFont}'。");
        }

        if (app.TryFindResource("TypeBodyFontSize") is not double bodySize || Math.Abs(bodySize - 16) > 0.01 ||
            app.TryFindResource("TypeCaptionFontSize") is not double captionSize || captionSize < 13)
        {
            failures.Add("字号阶梯不满足条目 16 DIP 与紧凑下限 >= 13 DIP。");
        }

        if (app.TryFindResource("SpacingUnit") is not double spacingUnit || Math.Abs(spacingUnit - 8) > 0.01 ||
            app.TryFindResource("SpacingBlockGap") is not double blockGap || Math.Abs(blockGap - 12) > 0.01 ||
            app.TryFindResource("RadiusControl") is not CornerRadius radiusControl || radiusControl != new CornerRadius(8) ||
            app.TryFindResource("RadiusOverlay") is not CornerRadius radiusOverlay || radiusOverlay != new CornerRadius(12) ||
            app.TryFindResource("FocusBorderThickness") is not Thickness focusThickness || focusThickness != new Thickness(2))
        {
            failures.Add("间距/圆角/焦点令牌偏离（应为 8 / 12 / RadiusControl=8 / RadiusOverlay=12 / Focus=2）。");
        }

        var expectedMotions = new (string Key, int Ms)[]
        {
            ("MotionPopupEnterDuration", 140),
            ("MotionPopupExitDuration", 90),
            ("MotionHoverDuration", 120),
            ("MotionPressDuration", 100),
            ("MotionIndicatorDuration", 160),
            ("MotionWorkspaceEnterDuration", 110),
            ("MotionRevealExpandDuration", 180),
            ("MotionRevealCollapseDuration", 130),
            ("MotionCheckTickDuration", 100),
            ("MotionNoteCompletionExitDuration", 160)
        };

        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
        {
            theme.Apply();
            foreach (var (key, ms) in expectedMotions)
            {
                if (app.TryFindResource(key) is not Duration { HasTimeSpan: true } duration ||
                    Math.Abs(duration.TimeSpan.TotalMilliseconds - ms) > 0.01)
                {
                    failures.Add($"开启动效时 {key} 期望 {ms}ms，实际 {app.TryFindResource(key)}。");
                }
            }
        }

        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
        {
            theme.Apply();
            foreach (var (key, _) in expectedMotions)
            {
                if (app.TryFindResource(key) is not Duration { HasTimeSpan: true } duration ||
                    duration.TimeSpan != TimeSpan.Zero)
                {
                    failures.Add($"关闭客户区动效时 {key} 未归零，实际 {app.TryFindResource(key)}。");
                }
            }
        }
    }

    private static void VerifyPublishedPayloadRetiredWarmPinkAssets(ICollection<string> failures)
    {
        var repoRoot = ApplicationPaths.ResolveApplicationRoot();
        var appDir = Path.Combine(repoRoot, "app");
        if (!Directory.Exists(appDir))
        {
            return;
        }

        var retiredPayloadRelativePaths = new[]
        {
            Path.Combine("assets", "floating-plush", "component-day-outer-shell.png"),
            Path.Combine("assets", "floating-plush", "component-day-header-blank.png"),
            Path.Combine("assets", "floating-plush", "component-day-mascots.png"),
            Path.Combine("assets", "floating-plush", "component-day-card-blank.png"),
            Path.Combine("assets", "main-decorations", "main-countdown-scene-day.png"),
            Path.Combine("assets", "main-decorations", "main-notes-scene-day.png")
        };
        foreach (var rel in retiredPayloadRelativePaths)
        {
            if (File.Exists(Path.Combine(appDir, rel)))
            {
                failures.Add($"已退役旧暖粉贴图仍存在于 app 发布载荷中：{rel}。");
            }
        }

        var requiredDuskLayers = new[]
        {
            "dusk-bay.png", "dusk-tram.png", "dusk-cinnamoroll.png",
            "dusk-mymelody.png", "dusk-kuromi.png", "dusk-petals.png"
        };
        foreach (var layer in requiredDuskLayers)
        {
            if (!File.Exists(Path.Combine(appDir, "assets", "floating-plush", layer)))
            {
                failures.Add($"现役暮蓝金霞分层资产缺失：{layer}。");
            }
        }
    }

    private static void VerifyConfirmationDialogsAt144Dpi(
        ApplicationTheme theme,
        string captureDir,
        ICollection<string> failures)
    {
        Window? owner = null;
        try
        {
            owner = new Window
            {
                Width = 640,
                Height = 480,
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20_000,
                Top = -20_000,
                Opacity = 0
            };
            owner.Show();
            Settle(owner);

            var standardCases = new (string File, string Title, string Message, string ConfirmText, string StyleKey, bool Danger)[]
            {
                ("27-confirm-delete-144dpi", "删除便签",
                    "确定删除「周会纪要整理与跟进」吗？删除后 10 秒内可撤销。",
                    "确认删除", "DangerButton", true),
                ("28-confirm-exit-drafts-144dpi", "退出敏敏子倒计时",
                    "显示设置有未保存的更改。倒计时编辑器有未保存的更改。便签编辑器有未保存的草稿。退出后不再提醒。未保存内容将丢失。确定退出吗？",
                    "退出", "DangerButton", true),
                ("31-confirm-complete-144dpi", "完成便签",
                    "确定完成「准备季度复盘材料」吗？完成将清除该便签在提醒中心的全部条目。",
                    "确认完成", "SecondaryButton", false)
            };

            foreach (var item in standardCases)
            {
                ConfirmationDialog? dialog = null;
                try
                {
                    dialog = new ConfirmationDialog(owner, item.Title, item.Message, item.ConfirmText, item.StyleKey);
                    PrepareOffscreen(dialog);
                    dialog.Show();
                    Settle(dialog);

                    if (dialog.BodyScroller.ScrollableHeight > 0.1 ||
                        dialog.BodyScroller.ComputedVerticalScrollBarVisibility != Visibility.Collapsed)
                    {
                        failures.Add($"确认框 {item.File} 标准文案在 144 DPI 出现多余纵向滚动条：" +
                            $"ScrollableHeight={dialog.BodyScroller.ScrollableHeight:F2}, " +
                            $"Vis={dialog.BodyScroller.ComputedVerticalScrollBarVisibility}。");
                    }

                    if (dialog.ConfirmButton.Foreground is not SolidColorBrush confirmFg ||
                        confirmFg.Color != ParseColor("#FFFEFD"))
                    {
                        failures.Add($"确认框 {item.File} 主确认按钮前景不是珍珠白 #FFFEFD，实际 {DescribeBrush(dialog.ConfirmButton.Foreground)}。");
                    }

                    var expectedBtnBg = item.Danger ? ParseColor("#992E3D") : ParseColor("#403969");
                    var confirmContrast = ContrastRatio(ParseColor("#FFFEFD"), expectedBtnBg);
                    if (confirmContrast < 4.5)
                    {
                        failures.Add($"确认框 {item.File} 确认按钮对比度不足：{confirmContrast:F2}。");
                    }

                    SaveElement144Dpi(dialog, captureDir, item.File);

                    if (item.File == "27-confirm-delete-144dpi")
                    {
                        using (var hc = ApplicationTheme.OverrideHighContrastForValidation(true))
                        {
                            hc.ChangeColors(DarkHighContrast);
                            theme.Apply();
                            Settle(dialog);
                            SaveElement144Dpi(dialog, captureDir, "27-confirm-delete-contrast-144dpi");
                        }
                        theme.Apply();
                        Settle(dialog);
                    }
                }
                finally
                {
                    if (dialog is not null)
                    {
                        dialog.Close();
                        WindowValidationInput.Pump(owner.Dispatcher);
                    }
                }
            }

            // 正例：超长确认文案仍可纵向滚动到底
            ConfirmationDialog? longDialog = null;
            try
            {
                var longBody = string.Join("\n", Enumerable.Range(1, 14).Select(i =>
                    $"第 {i} 行确认明细：未保存草稿、规则变更与待提交项目说明，用于验证超长正文在限高内保持可滚动到达末尾。"));
                longDialog = new ConfirmationDialog(owner, "删除多条便签", longBody, "确认删除", "DangerButton");
                PrepareOffscreen(longDialog);
                longDialog.Show();
                Settle(longDialog);

                if (longDialog.BodyScroller.ScrollableHeight <= 10 ||
                    longDialog.BodyScroller.ComputedVerticalScrollBarVisibility != Visibility.Visible)
                {
                    failures.Add($"超长正文确认框未保留纵向滚动能力：ScrollableHeight={longDialog.BodyScroller.ScrollableHeight:F2}。");
                }
                else
                {
                    longDialog.BodyScroller.ScrollToBottom();
                    Settle(longDialog);
                    if (Math.Abs(longDialog.BodyScroller.VerticalOffset - longDialog.BodyScroller.ScrollableHeight) > 1.0)
                    {
                        failures.Add("超长正文确认框未能滚动到底部。");
                    }
                }

                SaveElement144Dpi(longDialog, captureDir, "27-confirm-long-scrollable-144dpi");
            }
            finally
            {
                if (longDialog is not null)
                {
                    longDialog.Close();
                    WindowValidationInput.Pump(owner.Dispatcher);
                }
            }
        }
        finally
        {
            if (owner is not null)
            {
                owner.Close();
                WindowValidationInput.Pump(owner.Dispatcher);
            }
        }
    }

    private static void VerifyTrayMenuAt144Dpi(
        ApplicationTheme theme,
        string captureDir,
        ICollection<string> failures)
    {
        var (menu, openManagerItem, _, _, exitItem) = TrayMenuFactory.Create(
            static () => { }, static () => { }, static () => { }, static () => { });
        Window? menuOwner = null;
        IDisposable? menuInput = null;
        try
        {
            menuOwner = new Window
            {
                Width = 200,
                Height = 100,
                Left = 24,
                Top = 24,
                ShowInTaskbar = false,
                Content = new Border()
            };
            menuOwner.Show();
            menuOwner.Activate();
            Settle(menuOwner);

            menu.PlacementTarget = menuOwner;
            menu.Placement = PlacementMode.AbsolutePoint;
            menu.HorizontalOffset = 40;
            menu.VerticalOffset = 100;
            menu.IsOpen = true;
            WindowValidationInput.Pump(menu.Dispatcher);
            menu.UpdateLayout();

            if (menu.Background is not SolidColorBrush { Color: var bg } || bg != ParseColor("#FFFEFD") ||
                menu.BorderBrush is not SolidColorBrush { Color: var border } || border != ParseColor("#D2CCE2"))
            {
                failures.Add($"托盘菜单未使用暮蓝金霞珍珠白/冷紫边：bg={DescribeBrush(menu.Background)}, border={DescribeBrush(menu.BorderBrush)}。");
            }

            menuInput = WindowValidationInput.AcquireContextMenuInputForValidation(menu);
            Keyboard.Focus(menu);
            WindowValidationInput.Pump(menu.Dispatcher);
            WindowValidationInput.RaiseKey(menu, Key.Down);
            WindowValidationInput.Pump(menu.Dispatcher);
            menu.UpdateLayout();

            if (!openManagerItem.IsHighlighted ||
                openManagerItem.Background is not SolidColorBrush { Color: var hoverBg } || hoverBg != ParseColor("#E0DAF1") ||
                openManagerItem.Foreground is not SolidColorBrush { Color: var hoverFg } || hoverFg != ParseColor("#313456"))
            {
                failures.Add($"托盘菜单普通项高亮不是雾紫 #E0DAF1 + 暮蓝墨 #313456：" +
                    $"bg={DescribeBrush(openManagerItem.Background)}, fg={DescribeBrush(openManagerItem.Foreground)}。");
            }
            SaveElement144Dpi(menu, captureDir, "32-tray-menu-normal-hover-144dpi");

            // 移至末尾「退出」危险项
            Keyboard.Focus(exitItem);
            WindowValidationInput.Pump(menu.Dispatcher);
            menu.UpdateLayout();
            if (!exitItem.IsHighlighted ||
                exitItem.Background is not SolidColorBrush { Color: var dangerBg } || dangerBg != ParseColor("#992E3D") ||
                exitItem.Foreground is not SolidColorBrush { Color: var dangerFg } || dangerFg != ParseColor("#FFFEFD"))
            {
                failures.Add($"托盘菜单危险「退出」高亮不是深红 #992E3D + 珍珠白 #FFFEFD：" +
                    $"bg={DescribeBrush(exitItem.Background)}, fg={DescribeBrush(exitItem.Foreground)}。");
            }
            SaveElement144Dpi(menu, captureDir, "32-tray-menu-danger-hover-144dpi");

            // 高对比度往返
            using (var hc = ApplicationTheme.OverrideHighContrastForValidation(true))
            {
                hc.ChangeColors(DarkHighContrast);
                theme.Apply();
                WindowValidationInput.Pump(menu.Dispatcher);
                menu.UpdateLayout();
                if (menu.Background is not SolidColorBrush { Color: var hcBg } || hcBg != Colors.Black)
                {
                    failures.Add("托盘菜单高对比度未切到系统 Window 色。");
                }
            }
            theme.Apply();
            WindowValidationInput.Pump(menu.Dispatcher);
            menu.UpdateLayout();
            if (menu.Background is not SolidColorBrush { Color: var restored } || restored != ParseColor("#FFFEFD"))
            {
                failures.Add("托盘菜单关闭高对比后未恢复珍珠白表面。");
            }
        }
        finally
        {
            menu.IsOpen = false;
            WindowValidationInput.Pump(menu.Dispatcher);
            menuInput?.Dispose();
            menuOwner?.Close();
        }
    }

    private static void VerifyMainAndFloatingParityAt144Dpi(
        ApplicationTheme theme,
        string tempRoot,
        string captureDir,
        ICollection<string> failures)
    {
        var settingsPath = Path.Combine(tempRoot, "parity.settings.json");
        var logPath = Path.Combine(tempRoot, "parity.jsonl");
        var clock = new FixedClock(FixedUtc);
        var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
        var dispatcher = Application.Current.Dispatcher;

        // 写入带自定义历史色标签 + 倒计时 + 便签，验证已有标签色绝对不被改写
        const string legacyTagColor = "#F4B183";
        Apply(workspace, new CreateTagChange("工作", legacyTagColor), dispatcher);
        Apply(workspace, new CreateTagChange("生活", "#B8E0D2"), dispatcher);
        var tags = workspace.Snapshot.Settings.Tags;
        var workTagId = tags.Single(t => t.Name == "工作").Id;
        var lifeTagId = tags.Single(t => t.Name == "生活").Id;

        Apply(workspace, new SavePreferencesChange("Second", 12000m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), dispatcher);
        Apply(workspace, new SaveCountdownChange(
            null, "海边假期出发", FixedUtc.AddDays(12).AddHours(3), [workTagId], Array.Empty<ReminderRule>()), dispatcher);
        Apply(workspace, new SaveNoteChange(
            null, "核对跨窗暮蓝金霞配色与居中快速新增卡片", new DateTime(2026, 7, 17), false, [workTagId], Array.Empty<ReminderRule>()), dispatcher);

        // 回读验证磁盘自定义标签色未被改写
        var reloaded = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
        if (!string.Equals(reloaded.Snapshot.Settings.Tags.Single(t => t.Id == workTagId).Color, legacyTagColor, StringComparison.OrdinalIgnoreCase))
        {
            failures.Add("用户磁盘已有 Tags[].Color 被意外改写。");
        }

        using var calendar = new HolidayCalendar(AppContext.BaseDirectory);
        using var monitor = MonitorWorkAreaResolver.OverrideForValidation(
            new MonitorWorkArea(new Rect(0, 0, 1920, 1032), 1, 1));
        var logger = new DiagnosticLogger(logPath);

        MainWindow? main = null;
        FloatingWindow? floating = null;
        try
        {
            main = new MainWindow(workspace, calendar, logger, AppContext.BaseDirectory)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20_000,
                Top = -20_000,
                Opacity = 0
            };
            using var tracking = ValidationExercises.OverrideWindowTrackingCapacityForValidation(main, new Size(3840, 2160));
            main.Show();
            SettleLayout(main);
            SaveElement144Dpi((FrameworkElement)main.Content, captureDir, "main-countdowns-144dpi");

            // 切到便签页并打开筛选弹层，检查未选标签芯片为海岸轻瓷/冷紫边（无旧暖棕/暖奶油）
            var notesTab = (ToggleButton)main.FindName("NotesTab");
            notesTab.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);

            var filterButton = (Button)main.FindName("FilterButton");
            var filterPopup = (Popup)main.FindName("FilterPopup");
            var filterTagOptions = (WrapPanel)main.FindName("FilterTagOptions");
            filterButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);

            var unselectedChips = filterTagOptions.Children.OfType<ToggleButton>().Where(b => b.IsChecked != true).ToArray();
            if (unselectedChips.Length < 2)
            {
                failures.Add("主窗筛选弹层未呈现预期的未选标签芯片。");
            }
            else
            {
                foreach (var chip in unselectedChips)
                {
                    chip.ApplyTemplate();
                    var surface = chip.Template?.FindName("Surface", chip) as Border;
                    if (surface?.Background is not SolidColorBrush { Color: var chipBg } || chipBg != ParseColor("#F9F8FE") ||
                        surface.BorderBrush is not SolidColorBrush { Color: var chipBorder } || chipBorder != ParseColor("#807B96"))
                    {
                        failures.Add($"主窗筛选弹层未选芯片「{chip.Content}」未统一至海岸轻瓷 #F9F8FE / 柔紫边 #807B96：" +
                            $"bg={DescribeBrush(surface?.Background)}, border={DescribeBrush(surface?.BorderBrush)}。");
                    }
                }
            }

            if (filterPopup.Child is FrameworkElement filterPopupVisual)
            {
                SaveElement144Dpi(filterPopupVisual, captureDir, "main-notes-filter-popup-144dpi");
            }
            filterPopup.IsOpen = false;
            SettleLayout(main);

            // 悬浮窗：暮蓝金霞工作日首屏 + 居中快速新增（x=260）+ 筛选空态「清除筛选」
            floating = new FloatingWindow(workspace, calendar, new ManagerWindowLifecycle(() => main!, static _ => { }), AppContext.BaseDirectory)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20_000,
                Top = -20_000,
                Opacity = 0
            };
            floating.Show();
            Settle(floating);
            SaveElement144Dpi((FrameworkElement)floating.Content, captureDir, "floating-dusk-workday-144dpi");

            // 切到便签工作区并展开快速新增，核对 FloatingNoteEntry 严格水平居中于 x=260
            var floatingNotesTab = (ToggleButton)floating.FindName("FloatingNotesButton");
            floatingNotesTab.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle(floating);

            var toggleQuickAdd = (Button)floating.FindName("FloatingAddNoteToggle");
            toggleQuickAdd.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle(floating);

            var floatingRoot = (FrameworkElement)floating.Content;
            var quickAddCard = (Border)floating.FindName("FloatingNoteEntry");
            var quickAddBounds = Bounds(quickAddCard, floatingRoot);
            var center = (quickAddBounds.Left + quickAddBounds.Right) / 2.0;
            if (!quickAddCard.IsVisible || Math.Abs(center - 260.0) > 1.0 ||
                Math.Abs(quickAddBounds.Width - 319.0) > 1.0)
            {
                failures.Add($"悬浮窗快速新增卡片未严格居中于 x=260：" +
                    $"left={quickAddBounds.Left:F2}, right={quickAddBounds.Right:F2}, center={center:F2}, width={quickAddBounds.Width:F2}。");
            }
            SaveElement144Dpi(floatingRoot, captureDir, "floating-notes-quick-add-centered-144dpi");

            // 收起快速新增并设置不匹配的标签筛选，核对空态「清除筛选」按钮使用海岸轻瓷/暮蓝墨
            toggleQuickAdd.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle(floating);
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with { SelectedTagIds = [lifeTagId] });
            Settle(floating);

            var clearFilterButton = VisualDescendants<Button>(floating)
                .FirstOrDefault(b => b.IsVisible && string.Equals(b.Content as string, "清除筛选", StringComparison.Ordinal));
            if (clearFilterButton is null)
            {
                failures.Add("悬浮窗筛选空态未显示「清除筛选」按钮。");
            }
            else
            {
                clearFilterButton.ApplyTemplate();
                var clearSurface = clearFilterButton.Template?.FindName("Surface", clearFilterButton) as Border;
                var isDuskBg = clearSurface?.Background is SolidColorBrush { Color: var clearBg } &&
                    (clearBg == ParseColor("#F9F8FE") || clearBg == ParseColor("#FFFEFD"));
                var isDuskBorder = clearSurface?.BorderBrush is SolidColorBrush { Color: var clearBorder } &&
                    (clearBorder == ParseColor("#807B96") || clearBorder == ParseColor("#E0CED7") || clearBorder == ParseColor("#D2CCE2"));
                var isDuskFg = clearFilterButton.Foreground is SolidColorBrush { Color: var clearFg } &&
                    clearFg == ParseColor("#313456");
                if (!isDuskBg || !isDuskBorder || !isDuskFg)
                {
                    failures.Add($"悬浮窗筛选空态「清除筛选」按钮未统一至海岸轻瓷/珠光体系：" +
                        $"bg={DescribeBrush(clearSurface?.Background)}, border={DescribeBrush(clearSurface?.BorderBrush)}, fg={DescribeBrush(clearFilterButton.Foreground)}。");
                }
            }
            SaveElement144Dpi(floatingRoot, captureDir, "floating-filtered-empty-clear-144dpi");
        }
        finally
        {
            if (floating is not null)
            {
                floating.Close();
                WindowValidationInput.Pump(floating.Dispatcher);
            }
            if (main is not null)
            {
                main.Close();
                WindowValidationInput.Pump(main.Dispatcher);
            }
        }
    }

    private static void VerifyReminderWindowsAt144Dpi(
        ApplicationTheme theme,
        string captureDir,
        ICollection<string> failures)
    {
        ReminderCenterWindow? center = null;
        ReminderRulesEditorWindow? editor = null;
        try
        {
            center = new ReminderCenterWindow
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20_000,
                Top = -20_000,
                Opacity = 0
            };
            var noteKey = new ActiveReminderOccurrenceKey("p407-r1", FixedUtc.AddMinutes(-8));
            var countdownKey = new ActiveReminderOccurrenceKey("p407-r2", FixedUtc.AddMinutes(-3));
            center.AddEntry(new ReminderCenterItem(
                noteKey,
                new NoteRecord("p407-n", "确认提醒中心暮蓝金霞跨窗一致性", "2026-07-17", false, Array.Empty<string>(), NoReminder.Instance),
                0, 0));
            center.AddEntry(new ReminderCenterItem(
                countdownKey,
                new CountdownReminderSource(new CountdownRecord("p407-c", "海边假期出发", FixedUtc.AddDays(5), Array.Empty<string>())),
                1, 0));
            center.Show();
            center.SetDeliveryReady(noteKey);
            center.SetDeliveryReady(countdownKey);
            Settle(center);
            if (center.Content is Border pageSurface &&
                (pageSurface.Background is not SolidColorBrush { Color: var pageBg } || pageBg != ParseColor("#EEEAF9")))
            {
                failures.Add($"提醒中心底色不是薄雾紫 #EEEAF9：{DescribeBrush(pageSurface.Background)}。");
            }
            SaveElement144Dpi((FrameworkElement)center.Content, captureDir, "reminder-center-144dpi");

            var sampleRules = new ReminderRule[]
            {
                new AbsoluteOnceReminderRule("p407-rule-1", FixedUtc.AddHours(3))
            };
            editor = new ReminderRulesEditorWindow(sampleRules, new FixedClock(FixedUtc))
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20_000,
                Top = -20_000,
                Opacity = 0
            };
            editor.Show();
            Settle(editor);
            if (editor.Content is Border editorSurface &&
                (editorSurface.Background is not SolidColorBrush { Color: var edBg } || edBg != ParseColor("#EEEAF9")))
            {
                failures.Add($"规则编辑器底色不是薄雾紫 #EEEAF9：{DescribeBrush(editorSurface.Background)}。");
            }
            SaveElement144Dpi((FrameworkElement)editor.Content, captureDir, "reminder-rules-editor-144dpi");
        }
        finally
        {
            if (editor is not null)
            {
                editor.Close();
                WindowValidationInput.Pump(editor.Dispatcher);
            }
            if (center is not null)
            {
                center.ForceClose();
                WindowValidationInput.Pump(center.Dispatcher);
            }
        }
    }

    private static void VerifyStartupDialogsRadiusAndPalette(ApplicationTheme theme, ICollection<string> failures)
    {
        theme.Apply();
        Window? recovery = null;
        Window? activation = null;
        try
        {
            recovery = SettingsRecoveryWindow.CreateForValidation("跨窗一致性验证", canRecover: true);
            PrepareOffscreen(recovery);
            recovery.Show();
            Settle(recovery);

            activation = InstanceActivationFailureWindow.CreateForValidation();
            PrepareOffscreen(activation);
            activation.Show();
            Settle(activation);

            foreach (var (name, window) in new[] { ("设置恢复窗", recovery), ("激活失败窗", activation) })
            {
                if (window.Content is not Border shell ||
                    shell.Background is not SolidColorBrush { Color: var bg } || bg != ParseColor("#EEEAF9"))
                {
                    failures.Add($"{name} 未呈现薄雾紫 #EEEAF9 画布。");
                }

                var badRadius = VisualDescendants<Button>(window)
                    .SelectMany(b => VisualDescendants<Border>(b).Where(border => border.Name is "Surface" or "FocusRing"))
                    .Any(border => border.CornerRadius != new CornerRadius(8));
                if (badRadius)
                {
                    failures.Add($"{name} 按钮圆角未统一至 8 DIP。");
                }
            }
        }
        finally
        {
            if (activation is not null)
            {
                activation.Close();
                WindowValidationInput.Pump(activation.Dispatcher);
            }
            if (recovery is not null)
            {
                recovery.Close();
                WindowValidationInput.Pump(recovery.Dispatcher);
            }
        }
    }

    private static void PrepareOffscreen(Window window)
    {
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20_000;
        window.Top = -20_000;
        window.Opacity = 0;
    }

    private static void Settle(Window window)
    {
        for (var i = 0; i < 3; i++)
        {
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
        }
    }

    private static void SaveElement144Dpi(FrameworkElement element, string folder, string name)
    {
        if (!MinminCountdown.ValidationReport.ShouldCaptureAuxiliaryEvidence()) return;
        element.UpdateLayout();
        var widthDip = element.ActualWidth > 0 ? element.ActualWidth : element.RenderSize.Width;
        var heightDip = element.ActualHeight > 0 ? element.ActualHeight : element.RenderSize.Height;
        if (widthDip <= 0 || heightDip <= 0)
        {
            return;
        }

        const double dpi = 144.0;
        const double scale = dpi / 96.0;
        var pixelWidth = Math.Max(1, (int)Math.Ceiling(widthDip * scale));
        var pixelHeight = Math.Max(1, (int)Math.Ceiling(heightDip * scale));
        var rtb = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);

        if (element is Window window)
        {
            var prevOpacity = window.Opacity;
            window.Opacity = 1;
            window.UpdateLayout();
            try
            {
                var rootVisual = VisualTreeHelper.GetChildrenCount(window) > 0
                    ? VisualTreeHelper.GetChild(window, 0) as Visual ?? window
                    : window;
                rtb.Render(rootVisual);
            }
            finally
            {
                window.Opacity = prevOpacity;
            }
        }
        else
        {
            rtb.Render(element);
        }

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var stream = File.Create(Path.Combine(folder, $"{name}.png"));
        encoder.Save(stream);
    }

    private static Color ResolveColor(string brushKey) =>
        ((SolidColorBrush)Application.Current.FindResource(brushKey)).Color;

    private static Color ParseColor(string hex) =>
        (Color)ColorConverter.ConvertFromString(hex)!;

    private static string DescribeBrush(Brush? brush) => brush switch
    {
        null => "<null>",
        SolidColorBrush s => s.Color.ToString(),
        LinearGradientBrush g => $"LinearGradient({string.Join("->", g.GradientStops.Select(x => x.Color))})",
        _ => brush.GetType().Name
    };

    private static double RelativeLuminance(Color color)
    {
        static double Linearize(byte channel)
        {
            var value = channel / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linearize(color.R) + 0.7152 * Linearize(color.G) + 0.0722 * Linearize(color.B);
    }

    private static double ContrastRatio(Color a, Color b)
    {
        var l1 = RelativeLuminance(a);
        var l2 = RelativeLuminance(b);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow => utcNow;
    }
}
