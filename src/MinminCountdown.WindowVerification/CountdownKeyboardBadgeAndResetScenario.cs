using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #414：在真实隔离桌面管理窗口上验证未到期倒计时行内键盘调序（Alt+↑/↓/Home、连发抑制、
// 边界静默无写盘、重建保焦与礼貌播报）、禁用守卫、主角卡「最近期待」/「优先关注」徽章切换与
// 864/720 DIP 30 字长标题布局、命令栏「恢复时间排序」条件显隐与 10 秒撤销（悬停/聚焦暂停、
// 自定义序删除+撤销还原位次、写盘失败原子保留）及系统对比度与减弱动画往返。
internal static class CountdownKeyboardBadgeAndResetScenario
{
    internal const string FactName = "CountdownKeyboardBadgeAndReset";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Single(FactName, FactMeaning, Run, weightMs: 6000)
    ];

    internal const string FactMeaning =
        "管理窗口未到期倒计时支持行内焦点 Alt+↑/↓/Home 键盘调序（抑制长按连发、边界静默无写盘、重建后焦点留在原触发按钮并礼貌播报新位次、" +
        "拖拽或筛选/提醒来源/内联编辑/少于两条时禁用）、主角卡「最近期待」与「优先关注」徽章切换（含 864/720 DIP 30 字长标题零裁切不侵入剩余列）、" +
        "命令栏「恢复时间排序」条件显隐与 10 秒撤销（含悬停/聚焦暂停计时、自定义序下删除再撤销还原位次及写盘失败原子保留）及系统对比度与减弱动画往返（#414）";

    private static readonly DateTimeOffset FixtureUtc = new(2038, 8, 12, 2, 0, 0, TimeSpan.Zero);

    private static readonly ApplicationTheme.SystemContrastPalette DarkHighContrast = new(
        Window: Colors.Black,
        WindowText: Colors.White,
        Control: Color.FromRgb(0x1B, 0x1B, 0x1B),
        ControlText: Colors.White,
        Highlight: Color.FromRgb(0x1A, 0xEB, 0xFF),
        HighlightText: Colors.Black,
        GrayText: Color.FromRgb(0x3F, 0xF2, 0x3F));

    private const uint WmMouseMove = 0x0200;
    private const uint WmLButtonDown = 0x0201;
    private const uint WmMouseLeave = 0x02A3;
    private static readonly IntPtr MkLButton = new(0x0001);

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme)
    {
        var failures = new List<string>();
        try
        {
            VerifyKeyboardReorderFocusAnnouncementRepeatAndBoundaries(failures);
            VerifyKeyboardReorderGuards(failures);
            VerifyHeroBadgeSwitchingAndLongTitleGeometry(failures);
            VerifyResetButtonConditionalVisibilityAndNarrowLayout(failures);
            VerifyResetUndoDeleteRestoreAndFailureRecovery(failures);
            VerifyHighContrastAndReducedMotionRoundTrip(theme, failures);
        }
        catch (Exception exception)
        {
            failures.Add($"键盘调序/主角徽章/恢复时间排序场景抛出异常：{exception}");
        }
        finally
        {
            theme.Apply();
        }

        return failures.Count == 0
            ? (true, FactMeaning)
            : (false, $"{FactMeaning}；失败：{string.Join(" | ", failures)}");
    }

    // =========================================================================
    // AC1：Alt+Up / Alt+Down / Alt+Home、重建后焦点保持在原触发按钮、
    //      读屏礼貌播报新位次、IsRepeat 抑制、边界静默无写盘、拖拽期抑制
    // =========================================================================
    private static void VerifyKeyboardReorderFocusAnnouncementRepeatAndBoundaries(List<string> failures)
    {
        using var fixture = ScenarioFixture.Create(FixtureUtc);
        var idA = fixture.AddCountdown("目标甲", FixtureUtc.AddDays(1));
        var idB = fixture.AddCountdown("目标乙", FixtureUtc.AddDays(3));
        var idC = fixture.AddCountdown("目标丙", FixtureUtc.AddDays(6));
        var idD = fixture.AddCountdown("目标丁", FixtureUtc.AddDays(10));
        var idExpired = fixture.AddCountdown("已到期甲", FixtureUtc.AddDays(-2));
        fixture.Settle();

        var announcements = new List<(TextBlock Target, string Text, AutomationLiveSetting Live)>();
        void OnAnnounced(TextBlock target) =>
            announcements.Add((target, target.Text, AutomationProperties.GetLiveSetting(target)));

        UiAccessibility.Announced += OnAnnounced;
        try
        {
            // 边界静默无写盘（ByDeadline 态）：首项 Alt+Up / Alt+Home、末项 Alt+Down、已到期项 Alt+Up 均静默不切模式不写盘
            var commitsBeforeBoundary = fixture.Files.CommitCount;
            announcements.Clear();
            var editA = FindRowButton(fixture.Main, idA, "编辑");
            FocusElement(fixture.Main, editA);
            var topUpHandled = RaiseAltKey(editA, Key.Up, useSystemKey: true);
            var topHomeHandled = RaiseAltKey(editA, Key.Home, useSystemKey: true);
            fixture.Settle();
            Check(
                failures,
                "AC1 首项在按截止时间模式下按 Alt+Up/Alt+Home 必须静默无写盘且不切入自定义顺序",
                topUpHandled && topHomeHandled &&
                fixture.Files.CommitCount == commitsBeforeBoundary &&
                fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
                VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idA, idB, idC, idD]) &&
                ReferenceEquals(Keyboard.FocusedElement, editA) &&
                !announcements.Any(item => ReferenceEquals(item.Target, fixture.Main.StatusText)),
                $"commits={fixture.Files.CommitCount - commitsBeforeBoundary}, mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, status='{fixture.Main.StatusText.Text}'");

            var editD = FindRowButton(fixture.Main, idD, "编辑");
            FocusElement(fixture.Main, editD);
            var bottomDownHandled = RaiseAltKey(editD, Key.Down, useSystemKey: true);
            fixture.Settle();
            Check(
                failures,
                "AC1 末项未到期在按截止时间模式下按 Alt+Down 必须静默无写盘且不越界到已到期区",
                bottomDownHandled &&
                fixture.Files.CommitCount == commitsBeforeBoundary &&
                fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
                VisibleAllIds(fixture.Main).SequenceEqual([idA, idB, idC, idD, idExpired]) &&
                !announcements.Any(item => ReferenceEquals(item.Target, fixture.Main.StatusText)),
                $"commits={fixture.Files.CommitCount - commitsBeforeBoundary}, order=[{string.Join(',', VisibleAllIds(fixture.Main))}]");

            var editExpired = FindRowButton(fixture.Main, idExpired, "编辑");
            FocusElement(fixture.Main, editExpired);
            _ = RaiseAltKey(editExpired, Key.Up, useSystemKey: true);
            _ = RaiseAltKey(editExpired, Key.Home, useSystemKey: true);
            fixture.Settle();
            Check(
                failures,
                "AC1 已到期倒计时行按 Alt+Up/Alt+Home 必须无写盘且保持在底部已到期区",
                fixture.Files.CommitCount == commitsBeforeBoundary &&
                fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
                VisibleAllIds(fixture.Main).SequenceEqual([idA, idB, idC, idD, idExpired]),
                $"commits={fixture.Files.CommitCount - commitsBeforeBoundary}, mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}");

            // 1) 编辑按钮获焦按真实 Key.System (Alt+Up)：目标丙从第 3 位升至第 2 位，焦点留在目标丙的新编辑按钮并礼貌播报
            announcements.Clear();
            var editC = FindRowButton(fixture.Main, idC, "编辑");
            FocusElement(fixture.Main, editC);
            var commitsBeforeUp = fixture.Files.CommitCount;
            var upHandled = RaiseAltKey(editC, Key.Up, useSystemKey: true);
            fixture.Settle();
            var newEditC = FindRowButton(fixture.Main, idC, "编辑");
            var upAnnouncement = announcements.LastOrDefault(item => ReferenceEquals(item.Target, fixture.Main.StatusText));
            var persistedAfterUp = DesktopWorkspace.Load(fixture.SettingsPath, new SettingsStore(clock: fixture.Clock));
            Check(
                failures,
                "AC1 编辑按钮按 Alt+Up（Key.System）应上移一位、落盘自定义顺序、焦点留在目标丙新编辑按钮且读屏礼貌播报",
                upHandled &&
                fixture.Files.CommitCount == commitsBeforeUp + 1 &&
                VisibleAllIds(fixture.Main).SequenceEqual([idA, idC, idB, idD, idExpired]) &&
                persistedAfterUp.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.Custom &&
                persistedAfterUp.Snapshot.Settings.CustomCountdownOrderIds.SequenceEqual([idA, idC, idB, idD]) &&
                !ReferenceEquals(newEditC, editC) &&
                ReferenceEquals(Keyboard.FocusedElement, newEditC) &&
                KeyboardFocusPolicy.KeyboardFocusDrawnOnce(newEditC) &&
                upAnnouncement.Target is not null &&
                upAnnouncement.Live == AutomationLiveSetting.Polite &&
                upAnnouncement.Text.Contains("目标丙", StringComparison.Ordinal) &&
                upAnnouncement.Text.Contains("第 2 位", StringComparison.Ordinal),
                $"handled={upHandled}, commits={fixture.Files.CommitCount - commitsBeforeUp}, order=[{string.Join(',', VisibleAllIds(fixture.Main))}], focused={DescribeFocused(fixture.Main)}, drawn={KeyboardFocusPolicy.KeyboardFocusDrawnOnce(newEditC)}, announce='{upAnnouncement.Text}'/{upAnnouncement.Live}");

            // 2) 删除按钮获焦按 Alt+Down：目标丙从第 2 位降至第 3 位，焦点必须精确保持在目标丙的新删除按钮
            announcements.Clear();
            var deleteC = FindRowButton(fixture.Main, idC, "删除");
            FocusElement(fixture.Main, deleteC);
            var downHandled = RaiseAltKey(deleteC, Key.Down, useSystemKey: false);
            fixture.Settle();
            var newDeleteC = FindRowButton(fixture.Main, idC, "删除");
            var downAnnouncement = announcements.LastOrDefault(item => ReferenceEquals(item.Target, fixture.Main.StatusText));
            Check(
                failures,
                "AC1 删除按钮按 Alt+Down 应下移一位、焦点精确留在目标丙新删除按钮并礼貌播报第 3 位",
                downHandled &&
                VisibleAllIds(fixture.Main).SequenceEqual([idA, idB, idC, idD, idExpired]) &&
                !ReferenceEquals(newDeleteC, deleteC) &&
                ReferenceEquals(Keyboard.FocusedElement, newDeleteC) &&
                KeyboardFocusPolicy.KeyboardFocusDrawnOnce(newDeleteC) &&
                downAnnouncement.Target is not null &&
                downAnnouncement.Live == AutomationLiveSetting.Polite &&
                downAnnouncement.Text.Contains("目标丙", StringComparison.Ordinal) &&
                downAnnouncement.Text.Contains("第 3 位", StringComparison.Ordinal),
                $"handled={downHandled}, order=[{string.Join(',', VisibleAllIds(fixture.Main))}], focused={DescribeFocused(fixture.Main)}, announce='{downAnnouncement.Text}'");

            // 3) Alt+Home 一键移至首位：目标丁从第 4 位直接升至第 1 位并接管主角卡，焦点留在目标丁编辑按钮
            announcements.Clear();
            var editDBeforeHome = FindRowButton(fixture.Main, idD, "编辑");
            FocusElement(fixture.Main, editDBeforeHome);
            var homeHandled = RaiseAltKey(editDBeforeHome, Key.Home, useSystemKey: true);
            fixture.Settle();
            var newEditD = FindRowButton(fixture.Main, idD, "编辑");
            var heroCardD = FindCard(fixture.Main, idD);
            var homeAnnouncement = announcements.LastOrDefault(item => ReferenceEquals(item.Target, fixture.Main.StatusText));
            Check(
                failures,
                "AC1 Alt+Home 应一键移至首位接管主角卡、焦点留在目标丁新编辑按钮并礼貌播报第 1 位",
                homeHandled &&
                VisibleAllIds(fixture.Main).SequenceEqual([idD, idA, idB, idC, idExpired]) &&
                Math.Abs(heroCardD.MinHeight - 158) <= 0.5 &&
                ReferenceEquals(Keyboard.FocusedElement, newEditD) &&
                KeyboardFocusPolicy.KeyboardFocusDrawnOnce(newEditD) &&
                homeAnnouncement.Target is not null &&
                homeAnnouncement.Live == AutomationLiveSetting.Polite &&
                homeAnnouncement.Text.Contains("目标丁", StringComparison.Ordinal) &&
                homeAnnouncement.Text.Contains("第 1 位", StringComparison.Ordinal),
                $"handled={homeHandled}, order=[{string.Join(',', VisibleAllIds(fixture.Main))}], heroMinH={heroCardD.MinHeight}, focused={DescribeFocused(fixture.Main)}, announce='{homeAnnouncement.Text}'");

            // 4) IsRepeat 抑制：首按 Alt+Up + 连续 3 次 IsRepeat=true 仅移动 1 位、仅写盘 1 次
            var editCForRepeat = FindRowButton(fixture.Main, idC, "编辑");
            FocusElement(fixture.Main, editCForRepeat);
            var commitsBeforeRepeatBurst = fixture.Files.CommitCount;
            var firstMove = RaiseAltKey(editCForRepeat, Key.Up, useSystemKey: true, isRepeat: false);
            fixture.Settle();
            var focusedAfterFirst = (UIElement)Keyboard.FocusedElement;
            var repeat1 = RaiseAltKey(focusedAfterFirst, Key.Up, useSystemKey: true, isRepeat: true);
            var repeat2 = RaiseAltKey(focusedAfterFirst, Key.Up, useSystemKey: false, isRepeat: true);
            var repeat3 = RaiseAltKey(focusedAfterFirst, Key.Home, useSystemKey: true, isRepeat: true);
            fixture.Settle();
            Check(
                failures,
                "AC1 按住组合键的 IsRepeat 重复触发必须被抑制为单次移动且只写盘一次",
                firstMove && repeat1 && repeat2 && repeat3 &&
                fixture.Files.CommitCount == commitsBeforeRepeatBurst + 1 &&
                VisibleAllIds(fixture.Main).SequenceEqual([idD, idA, idC, idB, idExpired]) &&
                ReferenceEquals(Keyboard.FocusedElement, FindRowButton(fixture.Main, idC, "编辑")),
                $"first={firstMove}, repeats={repeat1}/{repeat2}/{repeat3}, commits={fixture.Files.CommitCount - commitsBeforeRepeatBurst}, order=[{string.Join(',', VisibleAllIds(fixture.Main))}]");

            // 5) 自定义顺序下的边界无写盘（首项 Alt+Up/Alt+Home、末项未到期 Alt+Down）
            var commitsBeforeCustomBoundary = fixture.Files.CommitCount;
            announcements.Clear();
            var heroEdit = FindRowButton(fixture.Main, idD, "编辑");
            FocusElement(fixture.Main, heroEdit);
            _ = RaiseAltKey(heroEdit, Key.Up, useSystemKey: true);
            _ = RaiseAltKey(heroEdit, Key.Home, useSystemKey: true);
            var lastActiveEdit = FindRowButton(fixture.Main, idB, "编辑");
            FocusElement(fixture.Main, lastActiveEdit);
            _ = RaiseAltKey(lastActiveEdit, Key.Down, useSystemKey: true);
            fixture.Settle();
            Check(
                failures,
                "AC1 自定义顺序下首项继续上移或末项未到期继续下移必须静默无写盘",
                fixture.Files.CommitCount == commitsBeforeCustomBoundary &&
                VisibleAllIds(fixture.Main).SequenceEqual([idD, idA, idC, idB, idExpired]) &&
                !announcements.Any(item => ReferenceEquals(item.Target, fixture.Main.StatusText)),
                $"commits={fixture.Files.CommitCount - commitsBeforeCustomBoundary}, status='{fixture.Main.StatusText.Text}'");

            // 6) 长可滚列表中底端未到期按 Alt+Home 必须移至首位、滚入视口并保焦
            var extraIds = new List<string>();
            for (var i = 0; i < 6; i++)
            {
                extraIds.Add(fixture.AddCountdown($"长表倒计时{i + 1}", FixtureUtc.AddDays(20 + i)));
            }

            fixture.Settle();
            var scroller = fixture.Main.CountdownListRegion;
            scroller.ScrollToBottom();
            fixture.Settle();
            var bottomId = extraIds[^1];
            var bottomEdit = FindRowButton(fixture.Main, bottomId, "编辑");
            FocusElement(fixture.Main, bottomEdit);
            _ = RaiseAltKey(bottomEdit, Key.Home, useSystemKey: true);
            fixture.Settle();
            var movedTopCard = FindCard(fixture.Main, bottomId);
            var movedTopBounds = Bounds(movedTopCard, scroller);
            Check(
                failures,
                "AC1 长列表中按 Alt+Home 移至首位后必须滚动可见且焦点留在新首项编辑按钮",
                VisibleActiveIds(fixture.Main, fixture.Workspace)[0] == bottomId &&
                movedTopBounds.Top >= -1.0 &&
                movedTopBounds.Top < scroller.ViewportHeight &&
                ReferenceEquals(Keyboard.FocusedElement, FindRowButton(fixture.Main, bottomId, "编辑")),
                $"topId={VisibleActiveIds(fixture.Main, fixture.Workspace)[0]}, bounds={movedTopBounds}, viewportH={scroller.ViewportHeight:F1}, focused={DescribeFocused(fixture.Main)}");

            // 7) 指针拖拽进行中必须抑制键盘调序且不破坏拖拽态
            var orderBeforeDrag = VisibleActiveIds(fixture.Main, fixture.Workspace);
            var commitsBeforeDrag = fixture.Files.CommitCount;
            var dragCard = FindCard(fixture.Main, idA);
            var dragStart = ElementCenterInRoot(fixture.Main, FindTitleText(dragCard));
            var dragStep = new Point(dragStart.X, dragStart.Y + SystemParameters.MinimumVerticalDragDistance + 18);
            var source = PresentationSource.FromVisual(fixture.Main) as HwndSource
                ?? throw new InvalidOperationException("MainWindow 缺少 HwndSource。");
            var savedKeys = new byte[256];
            var hasSavedKeys = GetKeyboardState(savedKeys);
            var keys = hasSavedKeys ? (byte[])savedKeys.Clone() : new byte[256];
            fixture.Main.Activate();
            SetCapture(source.Handle);
            try
            {
                keys[1] = 0x80;
                SetKeyboardState(keys);
                SendPointerMessage(source, WmLButtonDown, MkLButton, dragStart);
                fixture.Settle();
                SendPointerMessage(source, WmMouseMove, MkLButton, dragStep);
                fixture.Settle();

                var editDuringDrag = FindRowButton(fixture.Main, idC, "编辑");
                FocusElement(fixture.Main, editDuringDrag);
                var handledDuringDrag = RaiseAltKey(editDuringDrag, Key.Up, useSystemKey: true);
                fixture.Settle();
                Check(
                    failures,
                    "AC1 指针拖拽激活期间键盘调序必须被抑制且零写盘",
                    !handledDuringDrag &&
                    fixture.Files.CommitCount == commitsBeforeDrag &&
                    VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual(orderBeforeDrag),
                    $"handledDuringDrag={handledDuringDrag}, commits={fixture.Files.CommitCount - commitsBeforeDrag}");

                // 用 Escape 干净取消拖拽
                WindowValidationInput.RaisePreviewKey(fixture.Main, Key.Escape);
                fixture.Settle();
            }
            finally
            {
                if (hasSavedKeys)
                {
                    SetKeyboardState(savedKeys);
                }

                if (GetCapture() == source.Handle)
                {
                    ReleaseCapture();
                }

                SendMessage(source.Handle, WmMouseLeave, IntPtr.Zero, IntPtr.Zero);
                fixture.Settle();
            }

            // 8) 聚焦中的未到期卡片在按 Alt+Up 前恰好到期（早于下一次 UpdateTime 刷新）-> 重建落入已到期区且焦点留在重建行按钮
            using (var expiryFocusFixture = ScenarioFixture.Create(FixtureUtc))
            {
                var expA = expiryFocusFixture.AddCountdown("到期保焦甲", FixtureUtc.AddDays(1));
                var expTarget = expiryFocusFixture.AddCountdown("到期保焦目标", FixtureUtc.AddSeconds(5));
                var expB = expiryFocusFixture.AddCountdown("到期保焦乙", FixtureUtc.AddDays(3));
                expiryFocusFixture.Settle();

                Apply(
                    expiryFocusFixture.Workspace,
                    new ReorderCountdownsChange([expA, expTarget, expB]),
                    expiryFocusFixture.Main.Dispatcher);
                expiryFocusFixture.Settle();

                var expTargetEdit = FindRowButton(expiryFocusFixture.Main, expTarget, "编辑");
                FocusElement(expiryFocusFixture.Main, expTargetEdit);
                var commitsBeforeExpiredKey = expiryFocusFixture.Files.CommitCount;

                // 推进时钟使聚焦卡片立即过期，但不先调用 UpdateTime，随后直接按 Alt+Up。
                expiryFocusFixture.Clock.UtcNow = expiryFocusFixture.Clock.UtcNow.AddSeconds(10);
                var expiredUpHandled = RaiseAltKey(expTargetEdit, Key.Up, useSystemKey: true);
                expiryFocusFixture.Settle();

                var rebuiltExpiredEdit = FindRowButton(expiryFocusFixture.Main, expTarget, "编辑");
                Check(
                    failures,
                    "AC1 获焦未到期卡片在 Alt+Up 触发前恰好到期时，重建后焦点必须留在已到期行的原动作按钮且不写盘",
                    expiredUpHandled &&
                    expiryFocusFixture.Files.CommitCount == commitsBeforeExpiredKey &&
                    VisibleAllIds(expiryFocusFixture.Main).SequenceEqual([expA, expB, expTarget]) &&
                    !ReferenceEquals(rebuiltExpiredEdit, expTargetEdit) &&
                    ReferenceEquals(Keyboard.FocusedElement, rebuiltExpiredEdit) &&
                    KeyboardFocusPolicy.KeyboardFocusDrawnOnce(rebuiltExpiredEdit),
                    $"handled={expiredUpHandled}, commits={expiryFocusFixture.Files.CommitCount - commitsBeforeExpiredKey}, order=[{string.Join(',', VisibleAllIds(expiryFocusFixture.Main))}], focused={DescribeFocused(expiryFocusFixture.Main)}, drawn={KeyboardFocusPolicy.KeyboardFocusDrawnOnce(rebuiltExpiredEdit)}");
            }
        }
        finally
        {
            UiAccessibility.Announced -= OnAnnounced;
        }
    }

    // =========================================================================
    // AC2：筛选条件、提醒中心打开来源临时揭示、内联编辑（含草稿保护）、
    //      弹层打开与少于两条未到期时键盘调序均禁用
    // =========================================================================
    private static void VerifyKeyboardReorderGuards(List<string> failures)
    {
        using var fixture = ScenarioFixture.Create(FixtureUtc);
        var tagWork = fixture.AddTag("工作", "#FBAE90");
        var idA = fixture.AddCountdown("守卫甲", FixtureUtc.AddDays(1), [tagWork]);
        var idB = fixture.AddCountdown("守卫乙", FixtureUtc.AddDays(3), [tagWork]);
        var idC = fixture.AddCountdown("守卫丙", FixtureUtc.AddDays(6));
        fixture.Settle();

        // 1) 筛选激活时禁用
        fixture.Workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with
        {
            CountdownStatus = CountdownStatusFilter.Active
        });
        fixture.Settle();
        var commitsBeforeFilter = fixture.Files.CommitCount;
        var editBFiltered = FindRowButton(fixture.Main, idB, "编辑");
        FocusElement(fixture.Main, editBFiltered);
        var filterUp = RaiseAltKey(editBFiltered, Key.Up, useSystemKey: true);
        var filterDown = RaiseAltKey(editBFiltered, Key.Down, useSystemKey: true);
        var filterHome = RaiseAltKey(editBFiltered, Key.Home, useSystemKey: true);
        fixture.Settle();
        Check(
            failures,
            "AC2 存在筛选条件时键盘调序组合键必须被禁用且不写盘",
            !filterUp && !filterDown && !filterHome &&
            fixture.Files.CommitCount == commitsBeforeFilter &&
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
            VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idA, idB, idC]),
            $"handled={filterUp}/{filterDown}/{filterHome}, commits={fixture.Files.CommitCount - commitsBeforeFilter}");
        fixture.Workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
        fixture.Settle();

        // 2) 提醒中心打开来源临时揭示时禁用
        var revealed = fixture.Main.OpenReminderSource(ReminderSourceKind.Countdown, idB);
        fixture.Settle();
        var commitsBeforeReveal = fixture.Files.CommitCount;
        var editBRevealed = FindRowButton(fixture.Main, idB, "编辑");
        FocusElement(fixture.Main, editBRevealed);
        var revealUp = RaiseAltKey(editBRevealed, Key.Up, useSystemKey: true);
        var revealHome = RaiseAltKey(editBRevealed, Key.Home, useSystemKey: true);
        fixture.Settle();
        Check(
            failures,
            "AC2 提醒中心来源临时揭示时键盘调序必须被禁用且不写盘",
            revealed && !revealUp && !revealHome &&
            fixture.Files.CommitCount == commitsBeforeReveal &&
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
            VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idA, idB, idC]),
            $"revealed={revealed}, handled={revealUp}/{revealHome}, commits={fixture.Files.CommitCount - commitsBeforeReveal}");
        fixture.Main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
        fixture.Main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
        fixture.Settle();

        // 3) 内联编辑态禁用，且不干扰输入草稿（聚焦文本框与其他卡片行按钮均禁用）
        var editB = FindRowButton(fixture.Main, idB, "编辑");
        WindowValidationInput.InvokeButton(editB);
        fixture.Settle();
        fixture.Main.CountdownName.Text = "未保存的草稿标题";
        fixture.Settle();
        var commitsBeforeInlineEdit = fixture.Files.CommitCount;
        FocusElement(fixture.Main, fixture.Main.CountdownName);
        var draftTextAltUp = RaiseAltKey(fixture.Main.CountdownName, Key.Up, useSystemKey: true);
        var editCWhileEditing = FindRowButton(fixture.Main, idC, "编辑");
        FocusElement(fixture.Main, editCWhileEditing);
        var otherRowAltUp = RaiseAltKey(editCWhileEditing, Key.Up, useSystemKey: true);
        var otherRowAltHome = RaiseAltKey(editCWhileEditing, Key.Home, useSystemKey: true);
        fixture.Settle();
        Check(
            failures,
            "AC2 任一倒计时处于内联编辑态时键盘调序必须被禁用且完整保留输入草稿",
            !draftTextAltUp && !otherRowAltUp && !otherRowAltHome &&
            fixture.Files.CommitCount == commitsBeforeInlineEdit &&
            string.Equals(fixture.Main.EditingCountdownId, idB, StringComparison.Ordinal) &&
            string.Equals(fixture.Main.CountdownName.Text, "未保存的草稿标题", StringComparison.Ordinal) &&
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
            VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idA, idB, idC]),
            $"handled={draftTextAltUp}/{otherRowAltUp}/{otherRowAltHome}, editing={fixture.Main.EditingCountdownId}, draft='{fixture.Main.CountdownName.Text}'");
        WindowValidationInput.InvokeButton(fixture.Main.CancelCountdownEdit);
        fixture.Settle();

        // 4) 业务弹层打开时（!MainShortcutScopeIsSafe）禁用
        PopupMotionBehavior.Open(fixture.Main.FilterPopup, immediate: true);
        fixture.Settle();
        var commitsBeforePopup = fixture.Files.CommitCount;
        var editCPopup = FindRowButton(fixture.Main, idC, "编辑");
        var popupAltUp = RaiseAltKey(editCPopup, Key.Up, useSystemKey: true);
        fixture.Settle();
        Check(
            failures,
            "AC2 弹层打开时键盘调序必须被禁用",
            !popupAltUp &&
            fixture.Files.CommitCount == commitsBeforePopup &&
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline,
            $"handled={popupAltUp}, commits={fixture.Files.CommitCount - commitsBeforePopup}");
        PopupMotionBehavior.Close(fixture.Main.FilterPopup, immediate: true);
        fixture.Settle();

        // 5) 未到期倒计时少于两条（1 条未到期 + 1 条已到期）时禁用
        using var singleActiveFixture = ScenarioFixture.Create(FixtureUtc);
        var onlyActive = singleActiveFixture.AddCountdown("唯一未到期", FixtureUtc.AddDays(2));
        _ = singleActiveFixture.AddCountdown("唯二已到期", FixtureUtc.AddDays(-1));
        singleActiveFixture.Settle();
        var commitsBeforeSingle = singleActiveFixture.Files.CommitCount;
        var onlyEdit = FindRowButton(singleActiveFixture.Main, onlyActive, "编辑");
        FocusElement(singleActiveFixture.Main, onlyEdit);
        var singleUp = RaiseAltKey(onlyEdit, Key.Up, useSystemKey: true);
        var singleDown = RaiseAltKey(onlyEdit, Key.Down, useSystemKey: true);
        var singleHome = RaiseAltKey(onlyEdit, Key.Home, useSystemKey: true);
        singleActiveFixture.Settle();
        Check(
            failures,
            "AC2 未到期倒计时少于两条时键盘调序必须被禁用且不切入自定义顺序",
            !singleUp && !singleDown && !singleHome &&
            singleActiveFixture.Files.CommitCount == commitsBeforeSingle &&
            singleActiveFixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline,
            $"handled={singleUp}/{singleDown}/{singleHome}, commits={singleActiveFixture.Files.CommitCount - commitsBeforeSingle}");
    }

    // =========================================================================
    // AC3：主角卡徽章「最近期待」<->「优先关注」切换，30 字长标题在 864 DIP 与
    //      720 DIP 窄窗口下均单行紧随标题、不可命中、无裁切且不侵入剩余时间列；
    //      同序切回 ByDeadline / Undo 亦即时刷新徽章文案
    // =========================================================================
    private static void VerifyHeroBadgeSwitchingAndLongTitleGeometry(List<string> failures)
    {
        using var fixture = ScenarioFixture.Create(FixtureUtc);
        const string longTitle30 = "年末海湾音乐会暨跨年烟火特别企划完整纪念倒计时三十字超长标题";
        Check(failures, "AC3 夹具长标题字数必须为 30 字", longTitle30.Length == 30, $"length={longTitle30.Length}");
        var idShort = fixture.AddCountdown("近期目标", FixtureUtc.AddDays(2));
        var idLong = fixture.AddCountdown(longTitle30, FixtureUtc.AddDays(30));
        fixture.Settle();

        // 1) 按截止时间模式：首位「近期目标」显示「最近期待」，次卡无徽章
        var initialHero = FindCard(fixture.Main, idShort);
        var initialSecond = FindCard(fixture.Main, idLong);
        Check(
            failures,
            "AC3 按截止时间模式下首位主角卡应显示「最近期待」而非「优先关注」，次卡无徽章",
            HasBadgeText(initialHero, "最近期待") &&
            !HasBadgeText(initialHero, "优先关注") &&
            !HasBadgeText(initialSecond, "最近期待") &&
            !HasBadgeText(initialSecond, "优先关注"),
            $"heroBadges=[{DescribeBadges(initialHero)}], secondBadges=[{DescribeBadges(initialSecond)}]");

        // 2) 通过键盘 Alt+Home 将 30 字长标题置首进入自定义顺序 -> 徽章切换为「优先关注」
        var editLong = FindRowButton(fixture.Main, idLong, "编辑");
        FocusElement(fixture.Main, editLong);
        _ = RaiseAltKey(editLong, Key.Home, useSystemKey: true);
        fixture.Settle();

        foreach (var (width, height, label) in new[] { (864d, 1000d, "864 DIP 首选窗宽"), (720d, 640d, "720 DIP 窄窗宽") })
        {
            fixture.Main.Width = width;
            fixture.Main.Height = height;
            fixture.Settle();

            var heroCard = FindCard(fixture.Main, idLong);
            var secondCard = FindCard(fixture.Main, idShort);
            VerifyHeroBadgeGeometry(
                heroCard,
                expectedBadgeText: "优先关注",
                forbiddenBadgeText: "最近期待",
                label: $"AC3 {label} 30 字长标题主角卡",
                failures);
            Check(
                failures,
                $"AC3 {label} 降级后的次卡不得残留主角徽章",
                !HasBadgeText(secondCard, "优先关注") && !HasBadgeText(secondCard, "最近期待"),
                $"secondBadges=[{DescribeBadges(secondCard)}]");
        }

        // 恢复首选宽度并验证：即使自定义顺序恰好与截止时间顺序一致，点击「恢复时间排序」与撤销仍即时切换徽章
        fixture.Main.Width = 864;
        fixture.Main.Height = 1000;
        fixture.Settle();

        var editShortToTop = FindRowButton(fixture.Main, idShort, "编辑");
        FocusElement(fixture.Main, editShortToTop);
        _ = RaiseAltKey(editShortToTop, Key.Home, useSystemKey: true);
        fixture.Settle();

        var sameOrderCustomHero = FindCard(fixture.Main, idShort);
        Check(
            failures,
            "AC3 自定义顺序下即使条目顺序与截止时间相同，主角卡仍应显示「优先关注」",
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.Custom &&
            VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idShort, idLong]) &&
            HasBadgeText(sameOrderCustomHero, "优先关注") &&
            !HasBadgeText(sameOrderCustomHero, "最近期待"),
            $"mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, badges=[{DescribeBadges(sameOrderCustomHero)}]");

        var resetButton = FindResetButton(fixture.Main, failures);
        if (resetButton is null)
        {
            return;
        }

        WindowValidationInput.InvokeButton(resetButton);
        fixture.Settle();
        var afterResetHero = FindCard(fixture.Main, idShort);
        Check(
            failures,
            "AC3 同序条件下恢复按截止时间排序后，主角卡徽章必须即时变回「最近期待」",
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
            HasBadgeText(afterResetHero, "最近期待") &&
            !HasBadgeText(afterResetHero, "优先关注"),
            $"mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, badges=[{DescribeBadges(afterResetHero)}]");

        WindowValidationInput.InvokeButton(fixture.Main.MainStatusUndoButton);
        fixture.Settle();
        var afterUndoHero = FindCard(fixture.Main, idShort);
        Check(
            failures,
            "AC3 同序条件下撤销恢复时间排序后，主角卡徽章必须即时变回「优先关注」",
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.Custom &&
            HasBadgeText(afterUndoHero, "优先关注") &&
            !HasBadgeText(afterUndoHero, "最近期待"),
            $"mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, badges=[{DescribeBadges(afterUndoHero)}]");
    }

    // =========================================================================
    // AC4：命令栏「筛选」左侧条件显示「恢复时间排序」：
    //      ByDeadline / 便签页折叠，Custom + 倒计时页可见，720 DIP 不裁切且键盘可达
    // =========================================================================
    private static void VerifyResetButtonConditionalVisibilityAndNarrowLayout(List<string> failures)
    {
        using var fixture = ScenarioFixture.Create(FixtureUtc);
        var idA = fixture.AddCountdown("栏位甲", FixtureUtc.AddDays(1));
        var idB = fixture.AddCountdown("栏位乙", FixtureUtc.AddDays(4));
        fixture.Settle();

        var resetButton = FindResetButton(fixture.Main, failures);
        if (resetButton is null)
        {
            return;
        }

        var filterBoundsByDeadline = Bounds(fixture.Main.FilterButton, fixture.Main.MainCommandBarZone);
        Check(
            failures,
            "AC4 按截止时间模式下「恢复时间排序」按钮必须处于 Collapsed，不增加可见元素",
            resetButton.Visibility == Visibility.Collapsed &&
            !resetButton.IsVisible &&
            Math.Abs(resetButton.ActualWidth) <= 0.5 &&
            string.Equals(AutomationProperties.GetAutomationId(resetButton), "ResetCountdownOrderButton", StringComparison.Ordinal) &&
            string.Equals(AutomationProperties.GetName(resetButton), "恢复时间排序", StringComparison.Ordinal),
            $"visibility={resetButton.Visibility}, width={resetButton.ActualWidth:F1}, autoId='{AutomationProperties.GetAutomationId(resetButton)}', name='{AutomationProperties.GetName(resetButton)}'");

        // 通过键盘调序进入自定义顺序 -> 按钮在倒计时页显示于「筛选」左侧
        var editB = FindRowButton(fixture.Main, idB, "编辑");
        FocusElement(fixture.Main, editB);
        _ = RaiseAltKey(editB, Key.Up, useSystemKey: true);
        fixture.Settle();

        foreach (var (width, height, label) in new[] { (864d, 1000d, "864 DIP"), (720d, 640d, "720 DIP 窄窗") })
        {
            fixture.Main.Width = width;
            fixture.Main.Height = height;
            fixture.Settle();

            var bar = fixture.Main.MainCommandBarZone;
            var resetRect = Bounds(resetButton, bar);
            var filterRect = Bounds(fixture.Main.FilterButton, bar);
            var tagRect = Bounds(fixture.Main.TagManagerButton, bar);
            var prefRect = Bounds(fixture.Main.PreferencesButton, bar);
            var countRect = Bounds(fixture.Main.RecordCountText, bar);
            var resetText = VisualDescendants<TextBlock>(resetButton)
                .FirstOrDefault(block => string.Equals(block.Text, "恢复时间排序", StringComparison.Ordinal));
            var filterText = fixture.Main.FilterButtonText;
            var textFits = resetText is not null &&
                           MeasureTextWidth(resetText) <= resetText.ActualWidth + 0.5 &&
                           resetText.DesiredSize.Width - resetText.Margin.Left - resetText.Margin.Right <= resetText.ActualWidth + 0.5;
            var filterTextFits = MeasureTextWidth(filterText) <= filterText.ActualWidth + 0.5 &&
                                 filterText.DesiredSize.Width - filterText.Margin.Left - filterText.Margin.Right <= filterText.ActualWidth + 0.5;

            Check(
                failures,
                $"AC4 {label} 下「恢复时间排序」必须位于「筛选」左侧相隔 SpacingUnit(8 DIP)、高 36、零裁切且不与命令栏兄弟重叠",
                resetButton.Visibility == Visibility.Visible &&
                resetButton.IsVisible &&
                Math.Abs(resetRect.Height - 36) <= 0.5 &&
                Math.Abs(filterRect.Left - resetRect.Right - 8) <= 0.5 &&
                Math.Abs(resetRect.Top - filterRect.Top) <= 0.5 &&
                countRect.Right <= resetRect.Left + 0.5 &&
                filterRect.Right <= tagRect.Left + 0.5 &&
                tagRect.Right <= prefRect.Left + 0.5 &&
                prefRect.Right <= bar.ActualWidth + 0.5 &&
                Math.Abs(bar.ActualHeight - 44) <= 0.5 &&
                textFits && filterTextFits,
                $"reset={resetRect}, filter={filterRect}, count={countRect}, bar={bar.ActualWidth:F1}x{bar.ActualHeight:F1}, textFits={textFits}/{filterTextFits}");
        }

        // 键盘 Tab 可达性核验（含单层键盘焦点环）
        var tabStops = CollectTabCycleControls(fixture.Main, fixture.Main.CountdownTab, maxStops: 40);
        var reachedResetByTab = tabStops.Contains(resetButton);
        FocusElement(fixture.Main, resetButton);
        fixture.Settle();
        Check(
            failures,
            "AC4 「恢复时间排序」在自定义顺序下必须键盘 Tab 可达且呈现单层键盘焦点环",
            reachedResetByTab &&
            ReferenceEquals(Keyboard.FocusedElement, resetButton) &&
            KeyboardFocusPolicy.KeyboardFocusDrawnOnce(resetButton),
            $"reachedByTab={reachedResetByTab}, focused={DescribeFocused(fixture.Main)}, drawn={KeyboardFocusPolicy.KeyboardFocusDrawnOnce(resetButton)}");

        // 切到便签页：即使仍为自定义顺序也必须立即折叠；切回倒计时页再次可见
        fixture.Main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
        fixture.Settle();
        Check(
            failures,
            "AC4 切换到便签页时即使处于自定义顺序也必须折叠隐藏「恢复时间排序」",
            resetButton.Visibility == Visibility.Collapsed &&
            !resetButton.IsVisible &&
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.Custom,
            $"visibility={resetButton.Visibility}, mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}");

        fixture.Main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
        fixture.Settle();
        Check(
            failures,
            "AC4 从便签页切回倒计时页后「恢复时间排序」必须恢复可见",
            resetButton.Visibility == Visibility.Visible && resetButton.IsVisible,
            $"visibility={resetButton.Visibility}");

        // 恢复按截止时间排序后，筛选按钮回到原位（零常态新增视觉元素）
        fixture.Main.Width = 864;
        fixture.Main.Height = 1000;
        fixture.Settle();
        WindowValidationInput.InvokeButton(resetButton);
        fixture.Settle();
        var filterBoundsRestored = Bounds(fixture.Main.FilterButton, fixture.Main.MainCommandBarZone);
        Check(
            failures,
            "AC4 恢复按截止时间排序后「恢复时间排序」折叠且筛选按钮位置与初始常态一致",
            resetButton.Visibility == Visibility.Collapsed &&
            Math.Abs(filterBoundsRestored.Left - filterBoundsByDeadline.Left) <= 0.5 &&
            Math.Abs(filterBoundsRestored.Width - filterBoundsByDeadline.Width) <= 0.5,
            $"before={filterBoundsByDeadline}, after={filterBoundsRestored}, resetVis={resetButton.Visibility}");
    }

    // =========================================================================
    // AC5：点击/键盘激活「恢复时间排序」、10 秒底栏撤销（悬停/聚焦暂停，移开续计）、
    //      撤销恢复自定义顺序与「优先关注」、自定义序下删除+10秒撤销还原自定义位次、
    //      键盘重排/重置/撤销写盘失败原子保留原序与撤销槽
    // =========================================================================
    private static void VerifyResetUndoDeleteRestoreAndFailureRecovery(List<string> failures)
    {
        using var fixture = ScenarioFixture.Create(FixtureUtc);
        var idA = fixture.AddCountdown("复位甲", FixtureUtc.AddDays(1));
        var idB = fixture.AddCountdown("复位乙", FixtureUtc.AddDays(4));
        var idC = fixture.AddCountdown("复位丙", FixtureUtc.AddDays(9));
        var noteId = fixture.AddNote("用于验证写盘失败保留旧撤销槽的便签");
        fixture.Settle();

        var resetButton = FindResetButton(fixture.Main, failures);
        if (resetButton is null)
        {
            return;
        }

        // 进入自定义顺序：[丙, 甲, 乙]
        var editC = FindRowButton(fixture.Main, idC, "编辑");
        FocusElement(fixture.Main, editC);
        _ = RaiseAltKey(editC, Key.Home, useSystemKey: true);
        fixture.Settle();
        Check(
            failures,
            "AC5 前置应处于自定义顺序 [丙, 甲, 乙]",
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.Custom &&
            VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idC, idA, idB]),
            $"order=[{string.Join(',', VisibleActiveIds(fixture.Main, fixture.Workspace))}]");

        // 1) 键盘激活「恢复时间排序」（先验证 IsRepeat 抑制，再正常触发）
        FocusElement(fixture.Main, resetButton);
        fixture.Settle();
        var commitsBeforeReset = fixture.Files.CommitCount;
        var repeatSpaceHandled = RaiseKeyWithRepeat(resetButton, Key.Space, ModifierKeys.None, isRepeat: true);
        fixture.Settle();
        Check(
            failures,
            "AC5 「恢复时间排序」按钮的 Space IsRepeat 必须被抑制且不触发重置",
            repeatSpaceHandled &&
            fixture.Files.CommitCount == commitsBeforeReset &&
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.Custom,
            $"repeatHandled={repeatSpaceHandled}, commits={fixture.Files.CommitCount - commitsBeforeReset}");

        WindowValidationInput.InvokeButton(resetButton);
        fixture.Settle();
        var undoButton = fixture.Main.MainStatusUndoButton;
        Check(
            failures,
            "AC5 激活「恢复时间排序」后立即切回按截止时间排序、隐藏按钮、恢复「最近期待」、开启底栏撤销且不丢焦点",
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
            VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idA, idB, idC]) &&
            resetButton.Visibility == Visibility.Collapsed &&
            HasBadgeText(FindCard(fixture.Main, idA), "最近期待") &&
            undoButton.IsVisible &&
            string.Equals(AutomationProperties.GetName(undoButton), "撤销恢复按截止时间排序", StringComparison.Ordinal) &&
            string.Equals(fixture.Main.StatusText.Text, "已恢复按截止时间排序。", StringComparison.Ordinal) &&
            Keyboard.FocusedElement is not null,
            $"mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, undoVis={undoButton.IsVisible}, undoName='{AutomationProperties.GetName(undoButton)}', status='{fixture.Main.StatusText.Text}', focused={DescribeFocused(fixture.Main)}");

        // 2) 10 秒撤销计时：走 4s（剩 6s）-> 悬停暂停 15s -> 移开走 2s（剩 4s）-> 键盘聚焦暂停 15s -> 移开走 3.9s（剩 0.1s）仍有效
        fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddSeconds(4);
        fixture.Workspace.ExpireUndoIfDue();
        fixture.Settle();
        Check(failures, "AC5 重置后 4 秒内撤销入口应保持可见", undoButton.IsVisible, $"undoVis={undoButton.IsVisible}");

        RaiseMouseEvent(undoButton, Mouse.MouseEnterEvent);
        fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddSeconds(15);
        fixture.Workspace.ExpireUndoIfDue();
        fixture.Settle();
        Check(failures, "AC5 鼠标悬停撤销按钮期间必须暂停 10 秒计时", undoButton.IsVisible, $"undoVis={undoButton.IsVisible}");

        RaiseMouseEvent(undoButton, Mouse.MouseLeaveEvent);
        fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddSeconds(2); // 剩余 4s
        fixture.Workspace.ExpireUndoIfDue();
        fixture.Settle();
        Check(failures, "AC5 移开悬停再走 2 秒（剩 4 秒）撤销仍应有效", undoButton.IsVisible, $"undoVis={undoButton.IsVisible}");

        FocusElement(fixture.Main, undoButton);
        fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddSeconds(15);
        fixture.Workspace.ExpireUndoIfDue();
        fixture.Settle();
        Check(failures, "AC5 键盘聚焦撤销按钮期间必须暂停计时", undoButton.IsVisible, $"undoVis={undoButton.IsVisible}");

        FocusElement(fixture.Main, fixture.Main.StatusText);
        fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddMilliseconds(3900); // 剩余 0.1s
        fixture.Workspace.ExpireUndoIfDue();
        fixture.Settle();
        Check(failures, "AC5 失焦后按剩余时间继续（剩 0.1 秒）撤销仍应有效", undoButton.IsVisible, $"undoVis={undoButton.IsVisible}");

        // 在剩余 0.1s 时点击撤销 -> 立即恢复自定义顺序 [丙, 甲, 乙] 与「优先关注」徽章
        WindowValidationInput.InvokeButton(undoButton);
        fixture.Settle();
        Check(
            failures,
            "AC5 点击撤销必须立即恢复先前自定义顺序、「优先关注」徽章与「恢复时间排序」按钮",
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.Custom &&
            VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idC, idA, idB]) &&
            HasBadgeText(FindCard(fixture.Main, idC), "优先关注") &&
            resetButton.Visibility == Visibility.Visible &&
            !undoButton.IsVisible &&
            string.Equals(fixture.Main.StatusText.Text, "已恢复自定义倒计时顺序。", StringComparison.Ordinal),
            $"mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, order=[{string.Join(',', VisibleActiveIds(fixture.Main, fixture.Workspace))}], status='{fixture.Main.StatusText.Text}'");

        // 3) 校验 10 秒准确过期收起
        WindowValidationInput.InvokeButton(resetButton);
        fixture.Settle();
        fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddSeconds(10);
        fixture.Workspace.ExpireUndoIfDue();
        fixture.Settle();
        Check(
            failures,
            "AC5 未悬停未聚焦时满 10 秒撤销入口必须自动收起并保持按截止时间排序",
            !undoButton.IsVisible &&
            fixture.Workspace.UndoOffer is null &&
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline,
            $"undoVis={undoButton.IsVisible}, offer={fixture.Workspace.UndoOffer}, mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}");

        // 重建自定义顺序 [丙, 甲, 乙] 以验证自定义序下删除 + 10 秒撤销还原原自定义位次
        var editCAgain = FindRowButton(fixture.Main, idC, "编辑");
        FocusElement(fixture.Main, editCAgain);
        _ = RaiseAltKey(editCAgain, Key.Home, useSystemKey: true);
        fixture.Settle();

        // 4) 自定义顺序 [丙, 甲, 乙] 下删除中间项「复位甲」（位次 1，尽管截止时刻最早！）并在 10 秒内撤销 -> 精确回到位次 1！
        var deleteA = FindRowButton(fixture.Main, idA, "删除");
        ConfirmNextDialogAndInvoke(fixture.Main, deleteA, confirm: true);
        fixture.Settle();
        Check(
            failures,
            "AC5 自定义顺序下删除中间项后列表保持自定义顺序并开启 10 秒撤销",
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.Custom &&
            VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idC, idB]) &&
            undoButton.IsVisible &&
            string.Equals(AutomationProperties.GetName(undoButton), "撤销删除倒计时「复位甲」", StringComparison.Ordinal),
            $"mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, order=[{string.Join(',', VisibleActiveIds(fixture.Main, fixture.Workspace))}], undoName='{AutomationProperties.GetName(undoButton)}'");

        WindowValidationInput.InvokeButton(undoButton);
        fixture.Settle();
        var persistedAfterDeleteUndo = DesktopWorkspace.Load(fixture.SettingsPath, new SettingsStore(clock: fixture.Clock));
        Check(
            failures,
            "AC5 自定义顺序下 10 秒内撤销删除必须将记录恢复回删除前的自定义位次（第 2 位）",
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.Custom &&
            VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idC, idA, idB]) &&
            persistedAfterDeleteUndo.Snapshot.Settings.CustomCountdownOrderIds.SequenceEqual([idC, idA, idB]) &&
            HasBadgeText(FindCard(fixture.Main, idC), "优先关注") &&
            !undoButton.IsVisible,
            $"order=[{string.Join(',', VisibleActiveIds(fixture.Main, fixture.Workspace))}], persisted=[{string.Join(',', persistedAfterDeleteUndo.Snapshot.Settings.CustomCountdownOrderIds)}]");

        // 5) 写盘失败恢复：键盘重排失败、重置失败（含保留既有撤销槽）、撤销重置失败后重试成功
        var orderBeforeFailures = VisibleActiveIds(fixture.Main, fixture.Workspace);

        // 5a) 键盘重排写盘失败
        var editBForFail = FindRowButton(fixture.Main, idB, "编辑");
        FocusElement(fixture.Main, editBForFail);
        fixture.Files.FailNextWrite = true;
        try
        {
            _ = RaiseAltKey(editBForFail, Key.Up, useSystemKey: true);
            fixture.Settle();
        }
        finally
        {
            fixture.Files.FailNextWrite = false;
        }

        Check(
            failures,
            "AC5 键盘调序写盘失败必须展示明确错误、完整保留原序与自定义模式且焦点保留在目标按钮",
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.Custom &&
            VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual(orderBeforeFailures) &&
            fixture.Main.StatusText.Text.Contains("倒计时排序保存失败", StringComparison.Ordinal) &&
            BrushMatchesResource(fixture.Main.StatusText.Foreground, fixture.Main, "DangerBrush") &&
            ReferenceEquals(Keyboard.FocusedElement, FindRowButton(fixture.Main, idB, "编辑")),
            $"status='{fixture.Main.StatusText.Text}', order=[{string.Join(',', VisibleActiveIds(fixture.Main, fixture.Workspace))}], focused={DescribeFocused(fixture.Main)}");

        // 5b) 重置写盘失败时必须保留原顺序、模式以及既有撤销槽！
        var seededUndo = fixture.Workspace.ApplyWithUndo(
            new SetNoteCompletionChange(noteId, true),
            WorkspaceUndoSurface.Main);
        fixture.Settle();
        Check(
            failures,
            "AC5 重置失败回归前置应建立既有便签完成撤销槽",
            seededUndo.Succeeded &&
            fixture.Workspace.UndoOffer is { Surface: WorkspaceUndoSurface.Main, Payload: CompletedNoteUndo } &&
            undoButton.IsVisible,
            $"offer={fixture.Workspace.UndoOffer}");

        fixture.Files.FailNextWrite = true;
        try
        {
            WindowValidationInput.InvokeButton(resetButton);
            fixture.Settle();
        }
        finally
        {
            fixture.Files.FailNextWrite = false;
        }

        Check(
            failures,
            "AC5 点击「恢复时间排序」写盘失败必须显示错误且完整保留自定义顺序、「优先关注」、按钮与既有撤销槽",
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.Custom &&
            VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual(orderBeforeFailures) &&
            resetButton.Visibility == Visibility.Visible &&
            HasBadgeText(FindCard(fixture.Main, idC), "优先关注") &&
            fixture.Main.StatusText.Text.Contains("恢复时间排序失败", StringComparison.Ordinal) &&
            BrushMatchesResource(fixture.Main.StatusText.Foreground, fixture.Main, "DangerBrush") &&
            fixture.Workspace.UndoOffer is { Surface: WorkspaceUndoSurface.Main, Payload: CompletedNoteUndo } &&
            undoButton.IsVisible,
            $"mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, status='{fixture.Main.StatusText.Text}', offer={fixture.Workspace.UndoOffer}");

        // 5c) 正常重置后，撤销写盘失败保留重置撤销槽；解除故障后再次撤销成功恢复自定义顺序
        WindowValidationInput.InvokeButton(resetButton);
        fixture.Settle();
        fixture.Files.FailNextWrite = true;
        try
        {
            WindowValidationInput.InvokeButton(undoButton);
            fixture.Settle();
        }
        finally
        {
            fixture.Files.FailNextWrite = false;
        }

        Check(
            failures,
            "AC5 撤销恢复时间排序写盘失败必须显示错误、保持按截止时间模式并保留原撤销槽供重试",
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
            fixture.Workspace.UndoOffer is { Surface: WorkspaceUndoSurface.Main, Payload: ResetCountdownOrderUndo } &&
            undoButton.IsVisible &&
            fixture.Main.StatusText.Text.Contains("撤销失败", StringComparison.Ordinal) &&
            BrushMatchesResource(fixture.Main.StatusText.Foreground, fixture.Main, "DangerBrush"),
            $"mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, offer={fixture.Workspace.UndoOffer}, status='{fixture.Main.StatusText.Text}'");

        WindowValidationInput.InvokeButton(undoButton);
        fixture.Settle();
        Check(
            failures,
            "AC5 写盘故障恢复后再次点击撤销必须成功恢复先前自定义顺序与「优先关注」徽章",
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.Custom &&
            VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual(orderBeforeFailures) &&
            HasBadgeText(FindCard(fixture.Main, idC), "优先关注") &&
            resetButton.Visibility == Visibility.Visible &&
            !undoButton.IsVisible,
            $"mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, order=[{string.Join(',', VisibleActiveIds(fixture.Main, fixture.Workspace))}]");

        // 6) 指针/UIA 激活「恢复时间排序」与底栏「撤销」（无键盘焦点环态）-> 焦点平稳移交不落 null，且不冒出残留键盘焦点环
        fixture.Main.Activate();
        KeyboardFocusPolicy.FocusFromPointer(resetButton);
        fixture.Settle();
        var pointerFocusedResetBefore = ReferenceEquals(Keyboard.FocusedElement, resetButton) &&
            !FocusVisualState.GetIsKeyboardFocusVisible(resetButton);
        WindowValidationInput.InvokeButton(resetButton);
        fixture.Settle();
        Check(
            failures,
            "AC5 指针/UIA 激活「恢复时间排序」隐藏按钮后焦点不得落空，且不得显示残留键盘焦点环",
            pointerFocusedResetBefore &&
            resetButton.Visibility == Visibility.Collapsed &&
            ReferenceEquals(Keyboard.FocusedElement, fixture.Main.FilterButton) &&
            !FocusVisualState.GetIsKeyboardFocusVisible(fixture.Main.FilterButton) &&
            !KeyboardFocusPolicy.KeyboardFocusDrawnOnce(fixture.Main.FilterButton),
            $"before={pointerFocusedResetBefore}, focused={DescribeFocused(fixture.Main)}, focusVis={FocusVisualState.GetIsKeyboardFocusVisible(fixture.Main.FilterButton)}, drawn={KeyboardFocusPolicy.KeyboardFocusDrawnOnce(fixture.Main.FilterButton)}");

        KeyboardFocusPolicy.FocusFromPointer(undoButton);
        fixture.Settle();
        var pointerFocusedUndoBefore = ReferenceEquals(Keyboard.FocusedElement, undoButton) &&
            !FocusVisualState.GetIsKeyboardFocusVisible(undoButton);
        WindowValidationInput.InvokeButton(undoButton);
        fixture.Settle();
        Check(
            failures,
            "AC5 指针/UIA 激活底栏「撤销」恢复自定义排序后焦点必须落回「恢复时间排序」且不显示残留键盘焦点环",
            pointerFocusedUndoBefore &&
            !undoButton.IsVisible &&
            resetButton.Visibility == Visibility.Visible &&
            ReferenceEquals(Keyboard.FocusedElement, resetButton) &&
            !FocusVisualState.GetIsKeyboardFocusVisible(resetButton) &&
            !KeyboardFocusPolicy.KeyboardFocusDrawnOnce(resetButton),
            $"before={pointerFocusedUndoBefore}, focused={DescribeFocused(fixture.Main)}, focusVis={FocusVisualState.GetIsKeyboardFocusVisible(resetButton)}, drawn={KeyboardFocusPolicy.KeyboardFocusDrawnOnce(resetButton)}");

        // 指针/UIA 激活删除倒计时撤销 -> 焦点平稳落回 StatusText 且不显示残留键盘焦点环
        var deleteBForPointerUndo = FindRowButton(fixture.Main, idB, "删除");
        ConfirmNextDialogAndInvoke(fixture.Main, deleteBForPointerUndo, confirm: true);
        fixture.Settle();
        KeyboardFocusPolicy.FocusFromPointer(undoButton);
        fixture.Settle();
        var pointerFocusedDeleteUndoBefore = ReferenceEquals(Keyboard.FocusedElement, undoButton) &&
            !FocusVisualState.GetIsKeyboardFocusVisible(undoButton);
        WindowValidationInput.InvokeButton(undoButton);
        fixture.Settle();
        Check(
            failures,
            "AC5 指针/UIA 激活删除撤销后焦点必须平稳落回状态文本且不显示残留键盘焦点环",
            pointerFocusedDeleteUndoBefore &&
            !undoButton.IsVisible &&
            ReferenceEquals(Keyboard.FocusedElement, fixture.Main.StatusText) &&
            !FocusVisualState.GetIsKeyboardFocusVisible(fixture.Main.StatusText),
            $"before={pointerFocusedDeleteUndoBefore}, focused={DescribeFocused(fixture.Main)}, focusVis={FocusVisualState.GetIsKeyboardFocusVisible(fixture.Main.StatusText)}");
    }

    // =========================================================================
    // AC6：系统对比度主题与系统减弱动画开启/关闭往返期间，
    //      「恢复时间排序」按钮、主角卡「优先关注」徽章、键盘焦点环与底栏撤销反馈
    //      均保持对比度与清晰状态，无残留动画或焦点丢失
    // =========================================================================
    private static void VerifyHighContrastAndReducedMotionRoundTrip(ApplicationTheme theme, List<string> failures)
    {
        using var fixture = ScenarioFixture.Create(FixtureUtc);
        var idA = fixture.AddCountdown("主题甲", FixtureUtc.AddDays(1));
        var idB = fixture.AddCountdown("主题乙", FixtureUtc.AddDays(5));
        fixture.Settle();

        var resetButton = FindResetButton(fixture.Main, failures);
        if (resetButton is null)
        {
            return;
        }

        // 进入自定义顺序：[乙, 甲]
        var editB = FindRowButton(fixture.Main, idB, "编辑");
        FocusElement(fixture.Main, editB);
        _ = RaiseAltKey(editB, Key.Up, useSystemKey: true);
        fixture.Settle();

        FocusElement(fixture.Main, resetButton);
        fixture.Settle();

        // 1) 系统对比度开启 -> 检查按钮、主角卡「优先关注」徽章、键盘焦点环、底栏撤销条 -> 关闭后检查日间恢复
        using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
        {
            contrast.ChangeColors(DarkHighContrast);
            fixture.Settle();

            resetButton.ApplyTemplate();
            var resetSurface = resetButton.Template.FindName("Surface", resetButton) as Border;
            var resetRing = resetButton.Template.FindName("FocusRing", resetButton) as Border;
            var hcHeroCard = FindCard(fixture.Main, idB);
            var hcBadgeText = FindBadgeText(hcHeroCard, "优先关注");
            var hcBadgeBorder = hcBadgeText?.Parent as Border;

            Check(
                failures,
                "AC6 系统对比度下「恢复时间排序」按钮、焦点环与焦点保持必须清晰可读且满足对比度",
                ReferenceEquals(Keyboard.FocusedElement, resetButton) &&
                KeyboardFocusPolicy.KeyboardFocusDrawnOnce(resetButton) &&
                resetSurface is not null &&
                BrushIs(resetSurface.Background, DarkHighContrast.Window) &&
                BrushIs(resetSurface.BorderBrush, DarkHighContrast.WindowText) &&
                BrushIs(resetButton.Foreground, DarkHighContrast.WindowText) &&
                ApplicationTheme.MeetsContrast(resetSurface.Background, resetButton.Foreground, 4.5) &&
                resetRing is not null &&
                BrushIs(resetRing.BorderBrush, DarkHighContrast.Highlight) &&
                resetRing.BorderThickness == new Thickness(2),
                $"focused={DescribeFocused(fixture.Main)}, bg={DescribeBrush(resetSurface?.Background)}, border={DescribeBrush(resetSurface?.BorderBrush)}, fg={DescribeBrush(resetButton.Foreground)}, ring={DescribeBrush(resetRing?.BorderBrush)}");

            Check(
                failures,
                "AC6 系统对比度下主角卡「优先关注」徽章必须保持文字对比度与清晰轮廓",
                hcBadgeText is not null && hcBadgeBorder is not null &&
                BrushIs(hcBadgeBorder.Background, DarkHighContrast.Window) &&
                BrushIs(hcBadgeText.Foreground, DarkHighContrast.WindowText) &&
                hcBadgeBorder.BorderThickness == new Thickness(1) &&
                BrushIs(hcBadgeBorder.BorderBrush, DarkHighContrast.WindowText) &&
                ApplicationTheme.MeetsContrast(hcBadgeBorder.Background, hcBadgeText.Foreground, 4.5),
                $"badgeText={hcBadgeText?.Text}, bg={DescribeBrush(hcBadgeBorder?.Background)}, fg={DescribeBrush(hcBadgeText?.Foreground)}, border={hcBadgeBorder?.BorderThickness}/{DescribeBrush(hcBadgeBorder?.BorderBrush)}");

            // 系统对比度下执行键盘调序，验证移动后单层 Highlight 焦点环与焦点保留
            var hcEditA = FindRowButton(fixture.Main, idA, "编辑");
            FocusElement(fixture.Main, hcEditA);
            _ = RaiseAltKey(hcEditA, Key.Up, useSystemKey: true);
            fixture.Settle();
            var movedEditA = FindRowButton(fixture.Main, idA, "编辑");
            movedEditA.ApplyTemplate();
            var movedRing = movedEditA.Template.FindName("FocusRing", movedEditA) as Border;
            Check(
                failures,
                "AC6 系统对比度下键盘调序后焦点必须保留在原触发按钮且呈现 Highlight 单层焦点环",
                ReferenceEquals(Keyboard.FocusedElement, movedEditA) &&
                KeyboardFocusPolicy.KeyboardFocusDrawnOnce(movedEditA) &&
                movedRing is not null &&
                BrushIs(movedRing.BorderBrush, DarkHighContrast.Highlight),
                $"focused={DescribeFocused(fixture.Main)}, ring={DescribeBrush(movedRing?.BorderBrush)}");

            // 系统对比度下激活「恢复时间排序」并核对底栏与撤销按钮高对比映射及焦点环
            WindowValidationInput.InvokeButton(resetButton);
            fixture.Settle();
            var undoButton = fixture.Main.MainStatusUndoButton;
            FocusElement(fixture.Main, undoButton);
            fixture.Settle();
            undoButton.ApplyTemplate();
            var undoSurface = undoButton.Template.FindName("Surface", undoButton) as Border;
            var undoRing = undoButton.Template.FindName("FocusRing", undoButton) as Border;
            var statusSurface = fixture.Main.MainStatusBarSurface;
            Check(
                failures,
                "AC6 系统对比度下底栏撤销反馈与撤销按钮焦点环必须清晰可辨且满足对比度",
                undoButton.IsVisible &&
                ReferenceEquals(Keyboard.FocusedElement, undoButton) &&
                KeyboardFocusPolicy.KeyboardFocusDrawnOnce(undoButton) &&
                BrushIs(statusSurface.Background, DarkHighContrast.Window) &&
                BrushIs(fixture.Main.StatusText.Foreground, DarkHighContrast.WindowText) &&
                ApplicationTheme.MeetsContrast(statusSurface.Background, fixture.Main.StatusText.Foreground, 4.5) &&
                undoSurface is not null &&
                BrushIs(undoSurface.Background, DarkHighContrast.Window) &&
                BrushIs(undoSurface.BorderBrush, DarkHighContrast.WindowText) &&
                BrushIs(undoButton.Foreground, DarkHighContrast.WindowText) &&
                ApplicationTheme.MeetsContrast(undoSurface.Background, undoButton.Foreground, 4.5) &&
                undoRing is not null &&
                BrushIs(undoRing.BorderBrush, DarkHighContrast.Highlight),
                $"statusBg={DescribeBrush(statusSurface.Background)}, statusFg={DescribeBrush(fixture.Main.StatusText.Foreground)}, undoBg={DescribeBrush(undoSurface?.Background)}, undoRing={DescribeBrush(undoRing?.BorderBrush)}");

            // 高对比度下键盘触发撤销 -> 切回自定义顺序并保焦不丢失
            WindowValidationInput.InvokeButton(undoButton);
            fixture.Settle();
            Check(
                failures,
                "AC6 系统对比度下撤销恢复时间排序后必须回到自定义顺序且无焦点丢失",
                fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.Custom &&
                resetButton.IsVisible &&
                ReferenceEquals(Keyboard.FocusedElement, resetButton) &&
                KeyboardFocusPolicy.KeyboardFocusDrawnOnce(resetButton),
                $"mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, focused={DescribeFocused(fixture.Main)}");
        }

        // 关闭系统对比度后恢复暮蓝金霞日间色板，且焦点保留在 resetButton 不丢失
        fixture.Settle();
        resetButton.ApplyTemplate();
        var dayResetSurface = resetButton.Template.FindName("Surface", resetButton) as Border;
        var dayHeroCard = FindCard(fixture.Main, idA);
        var dayBadgeText = FindBadgeText(dayHeroCard, "优先关注");
        var dayBadgeBorder = dayBadgeText?.Parent as Border;
        Check(
            failures,
            "AC6 关闭系统对比度后按钮、主角卡渐变、「优先关注」徽章与焦点必须完整恢复暮蓝金霞日间态",
            ReferenceEquals(Keyboard.FocusedElement, resetButton) &&
            KeyboardFocusPolicy.KeyboardFocusDrawnOnce(resetButton) &&
            dayResetSurface is not null &&
            BrushMatchesResource(dayResetSurface.Background, fixture.Main, "SecondaryCapsuleBrush") &&
            BrushMatchesResource(dayResetSurface.BorderBrush, fixture.Main, "SecondaryCapsuleBorderBrush") &&
            dayHeroCard.Background is LinearGradientBrush &&
            dayBadgeBorder is not null &&
            dayBadgeBorder.BorderThickness == new Thickness(0) &&
            BrushMatchesResource(dayBadgeBorder.Background, fixture.Main, "MainCoastTintBrush") &&
            BrushMatchesResource(dayBadgeText!.Foreground, fixture.Main, "InkBrush"),
            $"focused={DescribeFocused(fixture.Main)}, resetBg={DescribeBrush(dayResetSurface?.Background)}, heroBg={dayHeroCard.Background?.GetType().Name}, badgeBorder={dayBadgeBorder?.BorderThickness}");

        // 2) 系统减弱动画开启 -> 关闭往返：无残留动画时钟，按钮、徽章与底栏撤销即时到位且不丢焦点
        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
        {
            theme.Apply();
            fixture.Settle();

            Check(
                failures,
                "AC6 减弱动画开启时有效悬停与状态淡出时长必须归零",
                ApplicationTheme.GetEffectiveMotionDuration(MotionTokens.HoverDuration) == TimeSpan.Zero &&
                ApplicationTheme.GetEffectiveMotionDuration(MotionTokens.StatusSuccessFadeDuration) == TimeSpan.Zero,
                $"hover={ApplicationTheme.GetEffectiveMotionDuration(MotionTokens.HoverDuration)}, fade={ApplicationTheme.GetEffectiveMotionDuration(MotionTokens.StatusSuccessFadeDuration)}");

            WindowValidationInput.InvokeButton(resetButton);
            fixture.Settle();
            var reducedUndoButton = fixture.Main.MainStatusUndoButton;
            FocusElement(fixture.Main, reducedUndoButton);
            fixture.Settle();
            WindowValidationInput.InvokeButton(reducedUndoButton);
            fixture.Settle();

            resetButton.ApplyTemplate();
            var reducedSurface = resetButton.Template.FindName("Surface", resetButton) as Border;
            Check(
                failures,
                "AC6 减弱动画下重置与撤销往返必须直达终态、无残留动画属性且不丢失键盘焦点",
                fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.Custom &&
                resetButton.IsVisible &&
                ReferenceEquals(Keyboard.FocusedElement, resetButton) &&
                !fixture.Main.StatusText.HasAnimatedProperties &&
                reducedSurface is not null && !reducedSurface.HasAnimatedProperties &&
                !reducedUndoButton.HasAnimatedProperties,
                $"focused={DescribeFocused(fixture.Main)}, statusAnim={fixture.Main.StatusText.HasAnimatedProperties}, surfaceAnim={reducedSurface?.HasAnimatedProperties}, undoAnim={reducedUndoButton.HasAnimatedProperties}");
        }

        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
        {
            theme.Apply();
            fixture.Settle();
            Check(
                failures,
                "AC6 恢复系统动画后动效时长 token 必须还原且焦点与自定义顺序完好",
                ApplicationTheme.GetEffectiveMotionDuration(MotionTokens.HoverDuration) == MotionTokens.HoverDuration &&
                ApplicationTheme.GetEffectiveMotionDuration(MotionTokens.StatusSuccessFadeDuration) == MotionTokens.StatusSuccessFadeDuration &&
                ReferenceEquals(Keyboard.FocusedElement, resetButton) &&
                fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.Custom,
                $"hover={ApplicationTheme.GetEffectiveMotionDuration(MotionTokens.HoverDuration)}, focused={DescribeFocused(fixture.Main)}");
        }
    }

    private static Button? FindResetButton(MainWindow main, List<string> failures)
    {
        if (main.FindName("ResetCountdownOrderButton") is Button button)
        {
            return button;
        }

        failures.Add("MainWindow 缺少条件命令栏按钮 ResetCountdownOrderButton。");
        return null;
    }

    private static void VerifyHeroBadgeGeometry(
        Border card,
        string expectedBadgeText,
        string forbiddenBadgeText,
        string label,
        List<string> failures)
    {
        var badgeText = FindBadgeText(card, expectedBadgeText);
        var forbidden = FindBadgeText(card, forbiddenBadgeText);
        var title = FindTitleText(card);
        var remaining = VisualDescendants<TextBlock>(card)
            .Single(text => text.Tag is MainCountdownBlocksHost);
        var gradient = card.Background as LinearGradientBrush;
        var titleBounds = Bounds(title, card);
        var remainingBounds = Bounds(remaining, card);
        var formattedTitle = new FormattedText(
            title.Text,
            CultureInfo.CurrentCulture,
            title.FlowDirection,
            new Typeface(title.FontFamily, title.FontStyle, title.FontWeight, title.FontStretch),
            title.FontSize,
            Brushes.Black,
            VisualTreeHelper.GetDpi(title).PixelsPerDip)
        {
            MaxTextWidth = Math.Max(1.0, title.ActualWidth)
        };

        var badgeOk = badgeText?.Parent is Border capsule &&
                      title.Parent is DockPanel titleRow &&
                      DockPanel.GetDock(capsule) == Dock.Right &&
                      ReferenceEquals(title.Parent, capsule.Parent) &&
                      !capsule.IsHitTestVisible &&
                      !capsule.Focusable &&
                      badgeText.TextWrapping == TextWrapping.NoWrap &&
                      badgeText.DesiredSize.Width <= badgeText.ActualWidth + 0.5 &&
                      badgeText.ActualHeight <= 24.0 &&
                      capsule.CornerRadius.TopLeft >= capsule.ActualHeight / 2.0 - 0.5 &&
                      title.TextWrapping == TextWrapping.Wrap &&
                      title.TextTrimming == TextTrimming.None &&
                      title.ActualWidth > 0 &&
                      title.ActualHeight + 0.5 >= formattedTitle.Height &&
                      Bounds(capsule, card) is var capsuleBounds &&
                      capsuleBounds.Left >= titleBounds.Right + 3.5 &&
                      Math.Abs((capsuleBounds.Top + capsuleBounds.Bottom) -
                               (titleBounds.Top + titleBounds.Bottom)) <= 1.5 &&
                      titleBounds.Right <= remainingBounds.Left + 0.5 &&
                      capsuleBounds.Right <= remainingBounds.Left + 0.5 &&
                      capsuleBounds.Right <= Bounds(titleRow, card).Right + 0.5;

        Check(
            failures,
            $"{label} 应显示「{expectedBadgeText}」（非「{forbiddenBadgeText}」）、单行不可命中紧随完整 30 字标题、无裁切且不侵入剩余时间列",
            forbidden is null && gradient is not null && badgeOk,
            $"expectedFound={badgeText is not null}, forbiddenFound={forbidden is not null}, gradient={gradient is not null}, " +
            $"titleBounds={titleBounds}, formattedH={formattedTitle.Height:F1}, badgeSize={badgeText?.ActualWidth:F1}x{badgeText?.ActualHeight:F1}/{badgeText?.DesiredSize.Width:F1}, " +
            $"remaining={remainingBounds}");
    }

    private static double MeasureTextWidth(TextBlock text)
    {
        var formatted = new FormattedText(
            text.Text,
            CultureInfo.CurrentCulture,
            text.FlowDirection,
            new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch),
            text.FontSize,
            Brushes.Black,
            VisualTreeHelper.GetDpi(text).PixelsPerDip);
        return formatted.WidthIncludingTrailingWhitespace + Math.Max(0, formatted.OverhangTrailing);
    }

    private static bool HasBadgeText(Border card, string text) => FindBadgeText(card, text) is not null;

    private static TextBlock? FindBadgeText(Border card, string text) =>
        VisualDescendants<TextBlock>(card)
            .SingleOrDefault(block => string.Equals(block.Text, text, StringComparison.Ordinal));

    private static string DescribeBadges(Border card) =>
        string.Join(
            ",",
            VisualDescendants<TextBlock>(card)
                .Where(block => block.Text is "最近期待" or "优先关注")
                .Select(static block => block.Text));

    private static Border FindCard(MainWindow main, string countdownId) =>
        (Border)WindowScenarioAccess.FindMainCountdownRow(main, countdownId);

    private static Button FindRowButton(MainWindow main, string countdownId, string content) =>
        VisualDescendants<Button>(FindCard(main, countdownId))
            .Single(button => string.Equals(button.Content as string, content, StringComparison.Ordinal));

    private static TextBlock FindTitleText(Border card) =>
        VisualDescendants<TextBlock>(card)
            .Single(block => block.Uid == "CountdownRowTitleText");

    private static string[] VisibleAllIds(MainWindow main)
    {
        var ids = new List<string>();
        foreach (var child in main.CountdownRows.Children.OfType<Border>())
        {
            var edit = VisualDescendants<Button>(child)
                .FirstOrDefault(button => string.Equals(button.Content as string, "编辑", StringComparison.Ordinal));
            if (edit?.Tag is string id)
            {
                ids.Add(id);
            }
        }

        return ids.ToArray();
    }

    private static string[] VisibleActiveIds(MainWindow main, DesktopWorkspace workspace)
    {
        var nowUtc = workspace.Snapshot.UtcNow;
        var activeIds = workspace.Snapshot.Settings.Countdowns
            .Where(record => record.TargetUtc > nowUtc)
            .Select(static record => record.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return VisibleAllIds(main)
            .Where(activeIds.Contains)
            .ToArray();
    }

    private static void FocusElement(MainWindow main, UIElement target)
    {
        main.Activate();
        FocusManager.SetFocusedElement(main, target);
        target.Focus();
        Keyboard.Focus(target);
        if (target is FrameworkElement frameworkElement)
        {
            KeyboardFocusPolicy.ShowForKeyboardInput(frameworkElement);
        }

        SettleLayout(main);
    }

    private static bool RaiseAltKey(UIElement target, Key key, bool useSystemKey, bool isRepeat = false)
    {
        var source = PresentationSource.FromVisual(target);
        if (source is null)
        {
            return false;
        }

        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        };
        if (useSystemKey)
        {
            MarkKeyEventAsSystem(args);
        }

        if (isRepeat)
        {
            SetKeyEventRepeat(args, true);
        }

        using (MainShortcutInput.InjectModifiers(args, ModifierKeys.Alt))
        {
            target.RaiseEvent(args);
        }

        return args.Handled;
    }

    private static bool RaiseKeyWithRepeat(UIElement target, Key key, ModifierKeys modifiers, bool isRepeat)
    {
        var source = PresentationSource.FromVisual(target);
        if (source is null)
        {
            return false;
        }

        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        };
        if (isRepeat)
        {
            SetKeyEventRepeat(args, true);
        }

        using (MainShortcutInput.InjectModifiers(args, modifiers))
        {
            target.RaiseEvent(args);
        }

        return args.Handled;
    }

    private static void MarkKeyEventAsSystem(KeyEventArgs args)
    {
        var markSystem = typeof(KeyEventArgs).GetMethod("MarkSystem", BindingFlags.Instance | BindingFlags.NonPublic);
        if (markSystem is not null)
        {
            markSystem.Invoke(args, null);
            return;
        }

        var keyField = typeof(KeyEventArgs).GetField("_key", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("无法设置 KeyEventArgs._key 为 Key.System。");
        keyField.SetValue(args, Key.System);
    }

    private static void SetKeyEventRepeat(KeyEventArgs args, bool isRepeat)
    {
        var setRepeat = typeof(KeyEventArgs).GetMethod("SetRepeat", BindingFlags.Instance | BindingFlags.NonPublic);
        if (setRepeat is not null)
        {
            setRepeat.Invoke(args, [isRepeat]);
            return;
        }

        var field = typeof(KeyEventArgs).GetField("_isRepeat", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("无法设置 KeyEventArgs._isRepeat。");
        field.SetValue(args, isRepeat);
    }

    private static void RaiseMouseEvent(UIElement target, RoutedEvent routedEvent)
    {
        var args = new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
        {
            RoutedEvent = routedEvent
        };
        target.RaiseEvent(args);
    }

    private static HashSet<UIElement> CollectTabCycleControls(MainWindow main, UIElement start, int maxStops)
    {
        var visited = new HashSet<UIElement>();
        FocusElement(main, start);
        for (var step = 0; step < maxStops; step++)
        {
            if (Keyboard.FocusedElement is not UIElement current)
            {
                break;
            }

            if (!visited.Add(current) && step > 0)
            {
                break;
            }

            if (!current.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)))
            {
                break;
            }

            SettleLayout(main);
        }

        return visited;
    }

    private static void ConfirmNextDialogAndInvoke(MainWindow main, Button trigger, bool confirm)
    {
        ValidationExercises.QueueConfirmationDialogResponse(main, confirm);
        WindowValidationInput.InvokeButton(trigger);
    }

    private static Point ElementCenterInRoot(MainWindow main, FrameworkElement element)
    {
        var root = (Visual)main.Content;
        return element.TransformToAncestor(root).Transform(
            new Point(element.RenderSize.Width / 2.0, element.RenderSize.Height / 2.0));
    }

    private static void SendPointerMessage(HwndSource source, uint message, IntPtr wParam, Point rootPoint)
    {
        var devicePoint = source.CompositionTarget.TransformToDevice.Transform(rootPoint);
        var x = unchecked((ushort)(short)(int)Math.Round(devicePoint.X));
        var y = unchecked((ushort)(short)(int)Math.Round(devicePoint.Y));
        SendMessage(source.Handle, message, wParam, new IntPtr((y << 16) | x));
    }

    private static bool BrushIs(Brush? brush, Color color) =>
        brush is SolidColorBrush solid && solid.Color == color;

    private static bool BrushMatchesResource(Brush? brush, FrameworkElement host, string resourceKey) =>
        host.TryFindResource(resourceKey) is SolidColorBrush expected &&
        brush is SolidColorBrush actual &&
        actual.Color == expected.Color;

    private static string DescribeBrush(Brush? brush) =>
        brush is SolidColorBrush solid ? solid.Color.ToString() : brush?.GetType().Name ?? "null";

    private static string DescribeFocused(MainWindow main) =>
        Keyboard.FocusedElement switch
        {
            null => "null",
            Button button => $"Button('{button.Content}', tag='{button.Tag}', name='{button.Name}')",
            FrameworkElement fe => $"{fe.GetType().Name}(name='{fe.Name}')",
            var other => other.GetType().Name
        };

    private static void Check(List<string> failures, string description, bool condition, string detail)
    {
        if (!condition)
        {
            failures.Add($"{description}（{detail}）");
        }
    }

    private sealed class ScenarioFixture : IDisposable
    {
        private readonly IDisposable _monitorOverride;
        private readonly IDisposable _trackingOverride;
        private readonly HolidayCalendar _calendar;

        internal string SettingsPath { get; }
        internal string DiagnosticPath { get; }
        internal MutableClock Clock { get; }
        internal RecordingFaultFileOperations Files { get; }
        internal DesktopWorkspace Workspace { get; }
        internal MainWindow Main { get; }

        private ScenarioFixture(
            string settingsPath,
            string diagnosticPath,
            MutableClock clock,
            RecordingFaultFileOperations files,
            DesktopWorkspace workspace,
            HolidayCalendar calendar,
            IDisposable monitorOverride,
            IDisposable trackingOverride,
            MainWindow main)
        {
            SettingsPath = settingsPath;
            DiagnosticPath = diagnosticPath;
            Clock = clock;
            Files = files;
            Workspace = workspace;
            _calendar = calendar;
            _monitorOverride = monitorOverride;
            _trackingOverride = trackingOverride;
            Main = main;
        }

        internal static ScenarioFixture Create(DateTimeOffset initialUtc)
        {
            var settingsPath = Path.Combine(
                Path.GetTempPath(),
                $"MinminCountdown-keyboard-badge-reset-414-{Guid.NewGuid():N}.settings.json");
            var diagnosticPath = settingsPath + ".diagnostic.jsonl";
            var clock = new MutableClock(initialUtc);
            var files = new RecordingFaultFileOperations(settingsPath);
            var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(fileOperations: files, clock: clock));
            var calendar = new HolidayCalendar(AppContext.BaseDirectory);
            var monitorOverride = MonitorWorkAreaResolver.OverrideForValidation(
                new MonitorWorkArea(new Rect(0, 0, 1920, 1032), 1, 1));
            var main = new MainWindow(workspace, calendar, new DiagnosticLogger(diagnosticPath), AppContext.BaseDirectory)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = 40,
                Top = 20
            };
            var trackingOverride = ValidationExercises.OverrideWindowTrackingCapacityForValidation(
                main,
                new Size(3840, 2160));
            main.Show();
            main.Activate();
            SettleLayout(main);
            return new ScenarioFixture(
                settingsPath,
                diagnosticPath,
                clock,
                files,
                workspace,
                calendar,
                monitorOverride,
                trackingOverride,
                main);
        }

        internal string AddTag(string name, string color)
        {
            Apply(Workspace, new CreateTagChange(name, color), Main.Dispatcher);
            return Workspace.Snapshot.Settings.Tags.Single(tag => tag.Name == name).Id;
        }

        internal string AddCountdown(string name, DateTimeOffset targetUtc, IReadOnlyList<string>? tagIds = null)
        {
            Apply(
                Workspace,
                new SaveCountdownChange(
                    null,
                    name,
                    targetUtc,
                    tagIds ?? Array.Empty<string>(),
                    Array.Empty<ReminderRule>()),
                Main.Dispatcher);
            return Workspace.Snapshot.Settings.Countdowns.Single(record => record.Name == name).Id;
        }

        internal string AddNote(string text)
        {
            Apply(
                Workspace,
                new SaveNoteChange(
                    null,
                    text,
                    Workspace.Snapshot.BeijingNow.Date,
                    false,
                    Array.Empty<string>(),
                    Array.Empty<ReminderRule>()),
                Main.Dispatcher);
            return Workspace.Snapshot.Settings.Notes.Single(note => note.Text == text).Id;
        }

        internal void Settle() => SettleLayout(Main);

        public void Dispose()
        {
            Main.Close();
            WindowValidationInput.Pump(Main.Dispatcher);
            _trackingOverride.Dispose();
            _monitorOverride.Dispose();
            _calendar.Dispose();
            DeleteSettingsFiles(SettingsPath);
            if (File.Exists(DiagnosticPath))
            {
                File.Delete(DiagnosticPath);
            }
        }
    }

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }

    private sealed class RecordingFaultFileOperations(string settingsPath) : ISettingsFileOperations
    {
        private static readonly System.Text.UTF8Encoding Utf8NoBom = new(false);
        private readonly string _settingsFullPath = Path.GetFullPath(settingsPath);

        public bool FailNextWrite { get; set; }
        public int CommitCount { get; private set; }

        private bool IsPrimarySettingsTarget(string path) =>
            string.Equals(Path.GetFullPath(path), _settingsFullPath, StringComparison.OrdinalIgnoreCase);

        public SettingsPathState GetPathState(string path)
        {
            try
            {
                var attributes = File.GetAttributes(path);
                return (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0
                    ? SettingsPathState.Occupied
                    : SettingsPathState.RegularFile;
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
            {
                return SettingsPathState.Absent;
            }
        }

        public bool FileExists(string path) => File.Exists(path);
        public string ReadUtf8Text(string path) => File.ReadAllText(path, Utf8NoBom);
        public byte[] ReadFileBytes(string path) => File.ReadAllBytes(path);
        public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);

        public void WriteUtf8NoBomText(string path, string content)
        {
            if (FailNextWrite)
            {
                throw new IOException("模拟磁盘写入失败");
            }

            File.WriteAllText(path, content, Utf8NoBom);
        }

        public void CopyFile(string sourcePath, string destinationPath, bool overwrite) =>
            File.Copy(sourcePath, destinationPath, overwrite);

        public void MoveFile(string sourcePath, string destinationPath, bool overwrite)
        {
            if (FailNextWrite)
            {
                throw new IOException("模拟磁盘写入失败");
            }

            File.Move(sourcePath, destinationPath, overwrite);
            if (IsPrimarySettingsTarget(destinationPath))
            {
                CommitCount++;
            }
        }

        public void ReplaceFile(string sourcePath, string destinationPath, string? backupPath, bool ignoreMetadataErrors)
        {
            if (FailNextWrite)
            {
                throw new IOException("模拟磁盘写入失败");
            }

            File.Replace(sourcePath, destinationPath, backupPath, ignoreMetadataErrors);
            if (IsPrimarySettingsTarget(destinationPath))
            {
                CommitCount++;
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
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SetCapture(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetCapture();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetKeyboardState(byte[] lpKeyState);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetKeyboardState(byte[] lpKeyState);
}
