using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #413：在真实隔离桌面管理窗口上验证整卡指针拖拽排序、边缘自动滚动、边界夹紧、
// 安全取消、并发刷新与保存失败保护、前置禁用守卫及系统对比度/减弱动画适配。
internal static class CountdownPointerDragReorderScenario
{
    internal const string FactName = "CountdownPointerDragReorder";

    internal const string FactMeaning =
        "管理窗口未到期倒计时支持整卡任意非按钮区域指针拖拽排序（含主角卡与边缘自动滚动）、已到期不可拖且边界夹紧、" +
        "取消与零位移不写盘、拖拽期每秒刷新不打断及到期/保存失败安全回退，并在筛选/提醒来源/内联编辑/少于两条时禁用且适配系统对比度与减弱动画（#413）";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Single(FactName, FactMeaning, Run, weightMs: 6000)
    ];

    private static readonly DateTimeOffset FixtureUtc = new(2038, 7, 10, 2, 0, 0, TimeSpan.Zero);

    private const uint WmMouseMove = 0x0200;
    private const uint WmLButtonDown = 0x0201;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmRButtonDown = 0x0204;
    private const uint WmRButtonUp = 0x0205;
    private const uint WmMouseLeave = 0x02A3;
    private static readonly IntPtr MkLButton = new(0x0001);
    private static readonly IntPtr MkRButton = new(0x0002);

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme)
    {
        var failures = new List<string>();
        try
        {
            VerifyWholeCardRegionsHeroButtonsAndSubThreshold(failures);
            VerifyEdgeAutoScrollExpiredProtectionAndClamping(failures);
            VerifySafeCancellationsAndDropAtOrigin(failures);
            VerifyConcurrentTicksMidDragExpiryAndSaveFailure(failures);
            VerifyDragBlocksGlobalShortcutsAndCancelsOnExternalMutation(failures);
            VerifyReminderSourceRevealPreservesCustomOrderHeroAndPartition(failures);
            VerifyGuardsHighContrastAndReducedMotion(theme, failures);
        }
        catch (Exception exception)
        {
            failures.Add($"整卡指针拖拽场景抛出异常：{exception}");
        }

        return failures.Count == 0
            ? (true, FactMeaning)
            : (false, $"{FactMeaning}；失败：{string.Join(" | ", failures)}");
    }

    private static void VerifyWholeCardRegionsHeroButtonsAndSubThreshold(List<string> failures)
    {
        using var fixture = ScenarioFixture.Create(FixtureUtc);
        var tagId = fixture.AddTag("重点", "#FBAE90");
        var idA = fixture.AddCountdown("目标甲", FixtureUtc.AddDays(1), [tagId]);
        var idB = fixture.AddCountdown("目标乙", FixtureUtc.AddDays(3), [tagId]);
        var idC = fixture.AddCountdown("目标丙", FixtureUtc.AddDays(6), [tagId]);
        var idD = fixture.AddCountdown("目标丁", FixtureUtc.AddDays(10), [tagId]);
        fixture.Settle();

        // AC2: 子阈值点击释放不进入拖拽态、不切入 Custom、不写盘。
        var commitsBeforeSubThreshold = fixture.Files.CommitCount;
        var cardB = FindCard(fixture.Main, idB);
        var subThresholdStart = ElementPointInRoot(fixture.Main, cardB, cardB.RenderSize.Width * 0.4, cardB.RenderSize.Height * 0.5);
        var subThresholdDelta = Math.Max(1.0, SystemParameters.MinimumVerticalDragDistance - 1.5);
        var sawAdornerDuringSubThreshold = false;
        fixture.RunPointerSequence(
            subThresholdStart,
            new Point(subThresholdStart.X, subThresholdStart.Y - subThresholdDelta),
            onMidDrag: () => sawAdornerDuringSubThreshold = HasDragAdorner(fixture.Main));
        Check(
            failures,
            "AC2 子阈值按下并轻微移动后释放不得起拖、不得切换自定义顺序且不得写盘",
            !sawAdornerDuringSubThreshold &&
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
            fixture.Files.CommitCount == commitsBeforeSubThreshold &&
            VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idA, idB, idC, idD]),
            $"adorner={sawAdornerDuringSubThreshold}, mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, commits={fixture.Files.CommitCount - commitsBeforeSubThreshold}");

        // AC2: 点击编辑按钮只触发编辑态，绝不起拖。
        var commitsBeforeEditClick = fixture.Files.CommitCount;
        var editButton = FindRowButton(fixture.Main, idB, "编辑");
        var editPoint = ElementCenterInRoot(fixture.Main, editButton);
        var sawAdornerOnEdit = false;
        fixture.RunPointerSequence(
            editPoint,
            editPoint,
            onMidDrag: () => sawAdornerOnEdit = HasDragAdorner(fixture.Main));
        Check(
            failures,
            "AC2 点击编辑按钮只进入内联编辑态、不起拖且不切换排序模式",
            !sawAdornerOnEdit &&
            string.Equals(fixture.Main.EditingCountdownId, idB, StringComparison.Ordinal) &&
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
            fixture.Files.CommitCount == commitsBeforeEditClick,
            $"adorner={sawAdornerOnEdit}, editingId={fixture.Main.EditingCountdownId}, mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}");
        fixture.Main.ResetCountdownEditor();
        fixture.Settle();

        // AC2: 在删除按钮上按下并拖动超过阈值也不得起拖；点击删除按钮触发原确认对话框动作。
        var commitsBeforeDelete = fixture.Files.CommitCount;
        var deleteButton = FindRowButton(fixture.Main, idB, "删除");
        var deletePoint = ElementCenterInRoot(fixture.Main, deleteButton);
        var sawAdornerOnDeleteDrag = false;
        fixture.RunPointerSequence(
            deletePoint,
            new Point(deletePoint.X, deletePoint.Y - 40),
            onMidDrag: () => sawAdornerOnDeleteDrag = HasDragAdorner(fixture.Main));
        Check(
            failures,
            "AC2 在删除按钮上按住并拖动超过阈值绝不起拖也不写盘",
            !sawAdornerOnDeleteDrag &&
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
            fixture.Files.CommitCount == commitsBeforeDelete,
            $"adorner={sawAdornerOnDeleteDrag}, mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}");

        var deleteDialogOpened = false;
        var closeDialogTimer = new DispatcherTimer(DispatcherPriority.Send, fixture.Main.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(40)
        };
        closeDialogTimer.Tick += (_, _) =>
        {
            var dialog = Application.Current.Windows.OfType<ConfirmationDialog>().FirstOrDefault();
            if (dialog is null)
            {
                return;
            }

            deleteDialogOpened = true;
            closeDialogTimer.Stop();
            dialog.DialogResult = false;
            dialog.Close();
        };
        closeDialogTimer.Start();
        try
        {
            fixture.RunPointerSequence(deletePoint, deletePoint);
        }
        finally
        {
            closeDialogTimer.Stop();
        }

        Check(
            failures,
            "AC2 点击删除按钮正常触发原删除确认动作且不进入拖拽",
            deleteDialogOpened &&
            !HasDragAdorner(fixture.Main) &&
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
            fixture.Files.CommitCount == commitsBeforeDelete,
            $"dialogOpened={deleteDialogOpened}, mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}");

        // AC1: 分别从普通卡的标题、月日印记、剩余时间区域、标签芯片、留白以及顶部主角卡本身起拖，均应成功调序并呈现浮起预览与插入指示线。
        VerifyDragHitRegion(
            fixture,
            failures,
            label: "普通卡标题",
            draggedId: idC,
            pickStartPoint: card => ElementCenterInRoot(fixture.Main, FindTitleText(card)),
            pickDropPoint: () => TopSlotPoint(fixture.Main, idA),
            expectedOrder: [idC, idA, idB, idD]);

        VerifyDragHitRegion(
            fixture,
            failures,
            label: "普通卡月日印记",
            draggedId: idB,
            pickStartPoint: card => ElementPointInRoot(fixture.Main, card, 38, card.RenderSize.Height * 0.5),
            pickDropPoint: () => TopSlotPoint(fixture.Main, idC),
            expectedOrder: [idB, idC, idA, idD]);

        VerifyDragHitRegion(
            fixture,
            failures,
            label: "普通卡剩余时间区",
            draggedId: idD,
            pickStartPoint: card => ElementPointInRoot(fixture.Main, card, card.RenderSize.Width - 110, 26),
            pickDropPoint: () => TopSlotPoint(fixture.Main, idB),
            expectedOrder: [idD, idB, idC, idA]);

        VerifyDragHitRegion(
            fixture,
            failures,
            label: "普通卡标签芯片",
            draggedId: idA,
            pickStartPoint: card => ElementCenterInRoot(fixture.Main, FindFirstTagChip(card)),
            pickDropPoint: () => TopSlotPoint(fixture.Main, idD),
            expectedOrder: [idA, idD, idB, idC]);

        VerifyDragHitRegion(
            fixture,
            failures,
            label: "普通卡留白区",
            draggedId: idC,
            pickStartPoint: card => ElementPointInRoot(fixture.Main, card, 12, 12),
            pickDropPoint: () => TopSlotPoint(fixture.Main, idA),
            expectedOrder: [idC, idA, idD, idB]);

        VerifyDragHitRegion(
            fixture,
            failures,
            label: "顶部大主角卡本身",
            draggedId: idC,
            pickStartPoint: card => ElementCenterInRoot(fixture.Main, FindTitleText(card)),
            pickDropPoint: () => BelowCardPoint(fixture.Main, idD),
            expectedOrder: [idA, idD, idC, idB]);

        var newHeroCard = FindCard(fixture.Main, idA);
        var demotedCard = FindCard(fixture.Main, idC);
        var reloaded = DesktopWorkspace.Load(fixture.SettingsPath, new SettingsStore(clock: fixture.Clock));
        Check(
            failures,
            "AC1 拖拽松手后顺序已持久化且新首位接管大主角卡样式",
            reloaded.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.Custom &&
            reloaded.Snapshot.Settings.CustomCountdownOrderIds.SequenceEqual([idA, idD, idC, idB]) &&
            Math.Abs(newHeroCard.MinHeight - 158) <= 0.5 &&
            Math.Abs(demotedCard.MinHeight - 100) <= 0.5,
            $"reloadedMode={reloaded.Snapshot.Settings.CountdownOrderMode}, persisted=[{string.Join(',', reloaded.Snapshot.Settings.CustomCountdownOrderIds)}], heroMinH={newHeroCard.MinHeight}, demotedMinH={demotedCard.MinHeight}");
    }

    private static void VerifyEdgeAutoScrollExpiredProtectionAndClamping(List<string> failures)
    {
        using var fixture = ScenarioFixture.Create(FixtureUtc);
        var activeIds = new List<string>();
        for (var i = 0; i < 8; i++)
        {
            activeIds.Add(fixture.AddCountdown($"长列表目标{i + 1}", FixtureUtc.AddDays(i + 1)));
        }

        var expired1 = fixture.AddCountdown("已过期甲", FixtureUtc.AddDays(-2));
        var expired2 = fixture.AddCountdown("已过期乙", FixtureUtc.AddDays(-1));
        fixture.Settle();

        var scroller = fixture.Main.CountdownListRegion;
        Check(
            failures,
            "AC3 长列表场景必须存在可滚动高度以验证边缘自动滚动",
            scroller.ScrollableHeight > 150,
            $"scrollableHeight={scroller.ScrollableHeight:F1}");

        // 1) 滚动到底部后，抓起下方未到期卡片拖近视口顶部边缘，自动滚动到顶并落位首位接管主角卡。
        scroller.ScrollToBottom();
        fixture.Settle();
        var startOffset = scroller.VerticalOffset;
        var draggedLowerId = activeIds[6];
        var lowerCard = FindCard(fixture.Main, draggedLowerId);
        var startPoint = ElementCenterInRoot(fixture.Main, lowerCard);
        var topEdgePoint = ElementPointInRoot(fixture.Main, scroller, scroller.ActualWidth * 0.5, 10);
        var scrolledToTop = false;
        var sawAdornerAfterAutoScroll = false;

        fixture.RunPointerSequence(
            startPoint,
            topEdgePoint,
            onMidDrag: () =>
            {
                scrolledToTop = WindowValidationInput.WaitUntil(
                    fixture.Main.Dispatcher,
                    () => scroller.VerticalOffset <= 0.5,
                    timeoutMilliseconds: 2500);
                sawAdornerAfterAutoScroll = HasDragAdorner(fixture.Main);
            });

        var expectedAfterUp = new[]
        {
            activeIds[6], activeIds[0], activeIds[1], activeIds[2],
            activeIds[3], activeIds[4], activeIds[5], activeIds[7]
        };
        var promotedHero = FindCard(fixture.Main, draggedLowerId);
        var promotedTitle = FindTitleText(promotedHero);
        Check(
            failures,
            "AC3 拖近顶部边缘应自动平滑滚动到顶并落位首位接管大主角卡样式",
            startOffset > 150 &&
            scrolledToTop &&
            sawAdornerAfterAutoScroll &&
            VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual(expectedAfterUp) &&
            VisibleAllIds(fixture.Main).SequenceEqual(expectedAfterUp.Concat([expired1, expired2])) &&
            Math.Abs(promotedHero.MinHeight - 158) <= 0.5 &&
            Math.Abs(promotedTitle.FontSize - 24) <= 0.1,
            $"startOffset={startOffset:F1}, scrolledToTop={scrolledToTop}, offsetAfter={scroller.VerticalOffset:F1}, adorner={sawAdornerAfterAutoScroll}, heroMinH={promotedHero.MinHeight}, heroFont={promotedTitle.FontSize}");

        // 2) 从顶部拖近视口底部边缘自动滚到底，再拖过已到期区时插入线夹紧在未到期末尾，松手后不越入已到期区。
        scroller.ScrollToTop();
        fixture.Settle();
        var topCard = FindCard(fixture.Main, draggedLowerId);
        var downStart = ElementCenterInRoot(fixture.Main, topCard);
        var bottomEdgePoint = ElementPointInRoot(fixture.Main, scroller, scroller.ActualWidth * 0.5, scroller.ActualHeight - 10);
        var scrolledToBottom = false;
        var indicatorClampedAboveExpired = false;
        var endDropPoint = bottomEdgePoint;

        fixture.RunCustomPointerSession(session =>
        {
            session.MoveHover(downStart);
            session.PressLeft(downStart);
            session.DragTo(bottomEdgePoint);
            scrolledToBottom = WindowValidationInput.WaitUntil(
                fixture.Main.Dispatcher,
                () => scroller.VerticalOffset >= scroller.ScrollableHeight - 1.0,
                timeoutMilliseconds: 2500);

            var expired2Card = FindCard(fixture.Main, expired2);
            var expired1Card = FindCard(fixture.Main, expired1);
            endDropPoint = ElementCenterInRoot(fixture.Main, expired2Card);
            session.DragTo(endDropPoint);

            var adorner = InspectDragAdorner(fixture.Main);
            if (adorner.Indicator is not null)
            {
                var indicatorBounds = adorner.Indicator
                    .TransformToVisual(scroller)
                    .TransformBounds(new Rect(new Point(0, 0), adorner.Indicator.RenderSize));
                var expired1Bounds = Bounds(expired1Card, scroller);
                indicatorClampedAboveExpired = indicatorBounds.Bottom <= expired1Bounds.Top + 2.0;
            }

            session.ReleaseLeft(endDropPoint);
        });

        var expectedAfterDown = new[]
        {
            activeIds[0], activeIds[1], activeIds[2], activeIds[3],
            activeIds[4], activeIds[5], activeIds[7], activeIds[6]
        };
        Check(
            failures,
            "AC3 拖近底部边缘应自动滚到底并在拖过已到期区时将插入位置夹紧在未到期最后一条之后",
            scrolledToBottom &&
            indicatorClampedAboveExpired &&
            VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual(expectedAfterDown) &&
            VisibleAllIds(fixture.Main).SequenceEqual(expectedAfterDown.Concat([expired1, expired2])),
            $"scrolledToBottom={scrolledToBottom}, indicatorClamped={indicatorClampedAboveExpired}, allOrder=[{string.Join(',', VisibleAllIds(fixture.Main))}]");

        // 3) 已到期卡片不可起拖且不写盘。
        scroller.ScrollToBottom();
        fixture.Settle();
        var commitsBeforeExpiredDrag = fixture.Files.CommitCount;
        var expiredCard = FindCard(fixture.Main, expired1);
        var expiredStart = ElementCenterInRoot(fixture.Main, expiredCard);
        var sawAdornerOnExpired = false;
        fixture.RunPointerSequence(
            expiredStart,
            new Point(expiredStart.X, expiredStart.Y - 90),
            onMidDrag: () => sawAdornerOnExpired = HasDragAdorner(fixture.Main));
        Check(
            failures,
            "AC3 已到期倒计时卡片绝不可起拖且不触发写盘",
            !sawAdornerOnExpired &&
            fixture.Files.CommitCount == commitsBeforeExpiredDrag &&
            VisibleAllIds(fixture.Main).SequenceEqual(expectedAfterDown.Concat([expired1, expired2])),
            $"adorner={sawAdornerOnExpired}, commitsDelta={fixture.Files.CommitCount - commitsBeforeExpiredDrag}");
    }

    private static void VerifySafeCancellationsAndDropAtOrigin(List<string> failures)
    {
        using var fixture = ScenarioFixture.Create(FixtureUtc);
        var idA = fixture.AddCountdown("取消测试甲", FixtureUtc.AddDays(1));
        var idB = fixture.AddCountdown("取消测试乙", FixtureUtc.AddDays(3));
        var idC = fixture.AddCountdown("取消测试丙", FixtureUtc.AddDays(6));
        var idD = fixture.AddCountdown("取消测试丁", FixtureUtc.AddDays(9));
        fixture.Settle();

        var initialOrder = new[] { idA, idB, idC, idD };
        var commitsBefore = fixture.Files.CommitCount;

        // 1) 按 Esc 取消
        var sawDragBeforeEsc = false;
        var cleanedAfterEsc = false;
        var opacityRestoredAfterEsc = false;
        fixture.RunCustomPointerSession(session =>
        {
            var cardC = FindCard(fixture.Main, idC);
            var start = ElementCenterInRoot(fixture.Main, cardC);
            var overA = TopSlotPoint(fixture.Main, idA);
            session.MoveHover(start);
            session.PressLeft(start);
            session.DragTo(overA);
            sawDragBeforeEsc = HasDragAdorner(fixture.Main) && cardC.Opacity < 0.5;
            _ = WindowValidationInput.RaisePreviewKey(fixture.Main, Key.Escape);
            fixture.Settle();
            cleanedAfterEsc = !HasDragAdorner(fixture.Main);
            opacityRestoredAfterEsc = Math.Abs(cardC.Opacity - 1.0) < 0.01;
            session.ReleaseLeft(overA);
        });
        Check(
            failures,
            "AC4 拖动途中按 Esc 立即撤下预览与指示线、恢复原序、不写盘且保持按截止时间模式",
            sawDragBeforeEsc &&
            cleanedAfterEsc &&
            opacityRestoredAfterEsc &&
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
            fixture.Files.CommitCount == commitsBefore &&
            VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual(initialOrder),
            $"before={sawDragBeforeEsc}, cleaned={cleanedAfterEsc}, opacity={opacityRestoredAfterEsc}, mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, commitsDelta={fixture.Files.CommitCount - commitsBefore}");

        // 2) 点击鼠标右键取消
        var sawDragBeforeRightClick = false;
        var cleanedAfterRightClick = false;
        fixture.RunCustomPointerSession(session =>
        {
            var cardC = FindCard(fixture.Main, idC);
            var start = ElementCenterInRoot(fixture.Main, cardC);
            var overA = TopSlotPoint(fixture.Main, idA);
            session.MoveHover(start);
            session.PressLeft(start);
            session.DragTo(overA);
            sawDragBeforeRightClick = HasDragAdorner(fixture.Main);
            session.RightClick(overA);
            cleanedAfterRightClick = !HasDragAdorner(fixture.Main) && Math.Abs(cardC.Opacity - 1.0) < 0.01;
            session.ReleaseLeft(overA);
        });
        Check(
            failures,
            "AC4 拖动途中右键点击立即取消、撤下预览且不写盘不切模式",
            sawDragBeforeRightClick &&
            cleanedAfterRightClick &&
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
            fixture.Files.CommitCount == commitsBefore &&
            VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual(initialOrder),
            $"before={sawDragBeforeRightClick}, cleaned={cleanedAfterRightClick}, mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, commitsDelta={fixture.Files.CommitCount - commitsBefore}");

        // 3) 丢失鼠标捕获取消
        var sawDragBeforeLostCapture = false;
        var cleanedAfterLostCapture = false;
        fixture.RunCustomPointerSession(session =>
        {
            var cardC = FindCard(fixture.Main, idC);
            var start = ElementCenterInRoot(fixture.Main, cardC);
            var overA = TopSlotPoint(fixture.Main, idA);
            session.MoveHover(start);
            session.PressLeft(start);
            session.DragTo(overA);
            sawDragBeforeLostCapture = HasDragAdorner(fixture.Main) &&
                ReferenceEquals(Mouse.Captured, fixture.Main.CountdownRows);
            Mouse.Capture(null);
            fixture.Settle();
            cleanedAfterLostCapture = !HasDragAdorner(fixture.Main) && Math.Abs(cardC.Opacity - 1.0) < 0.01;
            session.ReleaseLeft(overA);
        });
        Check(
            failures,
            "AC4 拖动途中丢失鼠标捕获立即取消、撤下预览且不写盘不切模式",
            sawDragBeforeLostCapture &&
            cleanedAfterLostCapture &&
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
            fixture.Files.CommitCount == commitsBefore &&
            VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual(initialOrder),
            $"before={sawDragBeforeLostCapture}, cleaned={cleanedAfterLostCapture}, mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, commitsDelta={fixture.Files.CommitCount - commitsBefore}");

        // 4) 窗口失焦（Deactivated）取消
        var sawDragBeforeDeactivate = false;
        var cleanedAfterDeactivate = false;
        fixture.RunCustomPointerSession(session =>
        {
            var cardC = FindCard(fixture.Main, idC);
            var start = ElementCenterInRoot(fixture.Main, cardC);
            var overA = TopSlotPoint(fixture.Main, idA);
            session.MoveHover(start);
            session.PressLeft(start);
            session.DragTo(overA);
            sawDragBeforeDeactivate = HasDragAdorner(fixture.Main);

            var competitor = new Window
            {
                Width = 80,
                Height = 80,
                Left = 600,
                Top = 20,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None
            };
            try
            {
                competitor.Show();
                competitor.Activate();
                fixture.Settle();
                cleanedAfterDeactivate = !HasDragAdorner(fixture.Main) && Math.Abs(cardC.Opacity - 1.0) < 0.01;
            }
            finally
            {
                competitor.Close();
                fixture.Main.Activate();
                fixture.Settle();
            }

            session.ReleaseLeft(overA);
        });
        Check(
            failures,
            "AC4 拖动途中窗口失焦立即取消、撤下预览且不写盘不切模式",
            sawDragBeforeDeactivate &&
            cleanedAfterDeactivate &&
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
            fixture.Files.CommitCount == commitsBefore &&
            VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual(initialOrder),
            $"before={sawDragBeforeDeactivate}, cleaned={cleanedAfterDeactivate}, mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, commitsDelta={fixture.Files.CommitCount - commitsBefore}");

        // 5) 拖离后又拖回原位松手
        var sawDragAway = false;
        fixture.RunCustomPointerSession(session =>
        {
            var cardB = FindCard(fixture.Main, idB);
            var origin = ElementCenterInRoot(fixture.Main, cardB);
            var away = ElementCenterInRoot(fixture.Main, FindCard(fixture.Main, idD));
            session.MoveHover(origin);
            session.PressLeft(origin);
            session.DragTo(away);
            sawDragAway = HasDragAdorner(fixture.Main);
            session.DragTo(origin);
            session.ReleaseLeft(origin);
        });
        Check(
            failures,
            "AC4 拖离后拖回原位松手立即撤下预览、保持原序、不写盘且保持按截止时间模式",
            sawDragAway &&
            !HasDragAdorner(fixture.Main) &&
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
            fixture.Files.CommitCount == commitsBefore &&
            VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual(initialOrder),
            $"sawAway={sawDragAway}, adornerNow={HasDragAdorner(fixture.Main)}, mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, commitsDelta={fixture.Files.CommitCount - commitsBefore}");
    }

    private static void VerifyConcurrentTicksMidDragExpiryAndSaveFailure(List<string> failures)
    {
        // 1) 拖拽期间每秒时钟刷新不打断或重建卡片，同时剩余时间仍正常刷新，松手仍正常提交。
        using (var fixture = ScenarioFixture.Create(FixtureUtc))
        {
            var idSoon = fixture.AddCountdown("将近项", FixtureUtc.AddSeconds(15));
            var idMid = fixture.AddCountdown("中期项", FixtureUtc.AddDays(1));
            var idFar = fixture.AddCountdown("远期项", FixtureUtc.AddDays(5));
            fixture.Settle();

            var sawTickNoRebuild = false;
            var sawSameCardInstance = false;
            var sawRemainingTextUpdated = false;
            var sawStillDraggingAfterTicks = false;

            fixture.RunCustomPointerSession(session =>
            {
                var cardFar = FindCard(fixture.Main, idFar);
                var start = ElementCenterInRoot(fixture.Main, cardFar);
                var topSlot = TopSlotPoint(fixture.Main, idSoon);
                session.MoveHover(start);
                session.PressLeft(start);
                session.DragTo(topSlot);

                var genBefore = fixture.Main.CountdownRowRebuildGenerationForValidation;
                var remainingBefore = fixture.Main.CountdownRemainingTextsForValidation[idSoon].Text;

                for (var sec = 1; sec <= 2; sec++)
                {
                    fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddSeconds(1);
                    fixture.Main.UpdateTime(ChinaStandardTime.ToBeijingTime(fixture.Clock.UtcNow));
                    fixture.Settle();
                }

                sawStillDraggingAfterTicks = HasDragAdorner(fixture.Main);
                sawTickNoRebuild = fixture.Main.CountdownRowRebuildGenerationForValidation == genBefore;
                sawSameCardInstance = ReferenceEquals(FindCard(fixture.Main, idFar), cardFar);
                sawRemainingTextUpdated = !string.Equals(
                    fixture.Main.CountdownRemainingTextsForValidation[idSoon].Text,
                    remainingBefore,
                    StringComparison.Ordinal);

                session.ReleaseLeft(topSlot);
            });

            Check(
                failures,
                "AC5 拖拽期间每秒时钟刷新不得打断或重建正在拖动的卡片且松手仍可正常提交",
                sawStillDraggingAfterTicks &&
                sawTickNoRebuild &&
                sawSameCardInstance &&
                sawRemainingTextUpdated &&
                fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.Custom &&
                VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idFar, idSoon, idMid]),
                $"stillDragging={sawStillDraggingAfterTicks}, noRebuild={sawTickNoRebuild}, sameCard={sawSameCardInstance}, textUpdated={sawRemainingTextUpdated}, order=[{string.Join(',', VisibleActiveIds(fixture.Main, fixture.Workspace))}]");
        }

        // 2) 被拖倒计时在松手前恰好自然到期 -> 拖拽中暂缓重建；松手时中止重排（零写盘、不切模式）并立即刷新落入底部已到期区。
        using (var fixture = ScenarioFixture.Create(FixtureUtc))
        {
            var idExpiring = fixture.AddCountdown("即将到期目标", FixtureUtc.AddSeconds(3));
            var idSecond = fixture.AddCountdown("保持有效甲", FixtureUtc.AddDays(1));
            var idThird = fixture.AddCountdown("保持有效乙", FixtureUtc.AddDays(3));
            fixture.Settle();

            var commitsBefore = fixture.Files.CommitCount;
            var deferredDuringDrag = false;
            fixture.RunCustomPointerSession(session =>
            {
                var cardExpiring = FindCard(fixture.Main, idExpiring);
                var start = ElementCenterInRoot(fixture.Main, cardExpiring);
                var belowThird = BelowCardPoint(fixture.Main, idThird);
                session.MoveHover(start);
                session.PressLeft(start);
                session.DragTo(belowThird);

                var genBefore = fixture.Main.CountdownRowRebuildGenerationForValidation;
                fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddSeconds(5);
                fixture.Main.UpdateTime(ChinaStandardTime.ToBeijingTime(fixture.Clock.UtcNow));
                fixture.Settle();
                deferredDuringDrag = HasDragAdorner(fixture.Main) &&
                    fixture.Main.CountdownRowRebuildGenerationForValidation == genBefore;

                session.ReleaseLeft(belowThird);
            });

            var allIdsAfterDrop = VisibleAllIds(fixture.Main);
            var activeIdsAfterDrop = VisibleActiveIds(fixture.Main, fixture.Workspace);
            var expiredText = fixture.Main.CountdownRemainingTextsForValidation[idExpiring].Text;
            Check(
                failures,
                "AC5 被拖倒计时松手前自然到期时中止重排、不写盘并立即刷新落回底部已到期区",
                deferredDuringDrag &&
                !HasDragAdorner(fixture.Main) &&
                fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
                fixture.Files.CommitCount == commitsBefore &&
                activeIdsAfterDrop.SequenceEqual([idSecond, idThird]) &&
                allIdsAfterDrop.SequenceEqual([idSecond, idThird, idExpiring]) &&
                string.Equals(expiredText, "已到期", StringComparison.Ordinal),
                $"deferred={deferredDuringDrag}, mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, commitsDelta={fixture.Files.CommitCount - commitsBefore}, all=[{string.Join(',', allIdsAfterDrop)}], remaining='{expiredText}'");
        }

        // 3) 模拟落盘失败 -> 展示明确错误提示并完整保留原顺序、排序模式与磁盘设置字节。
        using (var fixture = ScenarioFixture.Create(FixtureUtc))
        {
            var idA = fixture.AddCountdown("保存失败甲", FixtureUtc.AddDays(1));
            var idB = fixture.AddCountdown("保存失败乙", FixtureUtc.AddDays(3));
            var idC = fixture.AddCountdown("保存失败丙", FixtureUtc.AddDays(6));
            fixture.Settle();

            var commitsBefore = fixture.Files.CommitCount;
            var diskBytesBefore = File.ReadAllBytes(fixture.SettingsPath);
            fixture.RunCustomPointerSession(session =>
            {
                var cardC = FindCard(fixture.Main, idC);
                var start = ElementCenterInRoot(fixture.Main, cardC);
                var topSlot = TopSlotPoint(fixture.Main, idA);
                session.MoveHover(start);
                session.PressLeft(start);
                session.DragTo(topSlot);
                fixture.Files.FailNextWrite = true;
                try
                {
                    session.ReleaseLeft(topSlot);
                }
                finally
                {
                    fixture.Files.FailNextWrite = false;
                }
            });

            var statusText = fixture.Main.StatusText.Text;
            var statusColor = (fixture.Main.StatusText.Foreground as SolidColorBrush)?.Color;
            var dangerColor = (fixture.Main.FindResource("DangerBrush") as SolidColorBrush)?.Color;
            var diskBytesAfter = File.ReadAllBytes(fixture.SettingsPath);
            Check(
                failures,
                "AC5 模拟保存失败时展示明确危险错误提示并完整保留原顺序、排序模式与磁盘设置",
                !HasDragAdorner(fixture.Main) &&
                !string.IsNullOrWhiteSpace(statusText) &&
                statusText.Contains("失败", StringComparison.Ordinal) &&
                statusColor == dangerColor &&
                fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
                fixture.Files.CommitCount == commitsBefore &&
                VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idA, idB, idC]) &&
                diskBytesAfter.SequenceEqual(diskBytesBefore),
                $"status='{statusText}', colorMatch={statusColor == dangerColor}, mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, commitsDelta={fixture.Files.CommitCount - commitsBefore}, order=[{string.Join(',', VisibleActiveIds(fixture.Main, fixture.Workspace))}]");
        }

        // 4) 无关倒计时在拖拽期间到期（尚未触发下一次 UpdateTime tick）且松手结果为无位移 no-op -> 松手瞬间立即刷新将其移入已到期区。
        using (var fixture = ScenarioFixture.Create(FixtureUtc))
        {
            var idSoon = fixture.AddCountdown("无关将到期", FixtureUtc.AddSeconds(3));
            var idA = fixture.AddCountdown("有效甲", FixtureUtc.AddDays(1));
            var idB = fixture.AddCountdown("有效乙", FixtureUtc.AddDays(3));
            fixture.Settle();

            var commitsBefore = fixture.Files.CommitCount;
            fixture.RunCustomPointerSession(session =>
            {
                var cardA = FindCard(fixture.Main, idA);
                var start = ElementCenterInRoot(fixture.Main, cardA);
                var topSlot = TopSlotPoint(fixture.Main, idSoon);
                session.MoveHover(start);
                session.PressLeft(start);
                session.DragTo(topSlot);

                // 时钟推进让无关项 idSoon 到期，但故意不调用 UpdateTime（模拟松手早于下一次 1s tick）。
                fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddSeconds(5);
                session.ReleaseLeft(topSlot);
            });

            var allIdsAfterNoOp = VisibleAllIds(fixture.Main);
            var activeIdsAfterNoOp = VisibleActiveIds(fixture.Main, fixture.Workspace);
            var expiredText = fixture.Main.CountdownRemainingTextsForValidation[idSoon].Text;
            var newHeroCard = FindCard(fixture.Main, idA);
            Check(
                failures,
                "AC5 无关倒计时拖拽中到期且落点收敛为无变化时，松手瞬间必须立即刷新并将其移入已到期区",
                !HasDragAdorner(fixture.Main) &&
                fixture.Files.CommitCount == commitsBefore &&
                fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
                activeIdsAfterNoOp.SequenceEqual([idA, idB]) &&
                allIdsAfterNoOp.SequenceEqual([idA, idB, idSoon]) &&
                string.Equals(expiredText, "已到期", StringComparison.Ordinal) &&
                Math.Abs(newHeroCard.MinHeight - 158) <= 0.5,
                $"commitsDelta={fixture.Files.CommitCount - commitsBefore}, mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, all=[{string.Join(',', allIdsAfterNoOp)}], remaining='{expiredText}', heroMinH={newHeroCard.MinHeight}");
        }

        // 5) 无关倒计时在拖拽期间到期（尚未触发 UpdateTime）且提交写盘失败 -> 展示错误并立即刷新将其移入已到期区。
        using (var fixture = ScenarioFixture.Create(FixtureUtc))
        {
            var idSoon = fixture.AddCountdown("失败场景无关将到期", FixtureUtc.AddSeconds(3));
            var idA = fixture.AddCountdown("失败场景有效甲", FixtureUtc.AddDays(1));
            var idB = fixture.AddCountdown("失败场景有效乙", FixtureUtc.AddDays(3));
            fixture.Settle();

            var commitsBefore = fixture.Files.CommitCount;
            fixture.RunCustomPointerSession(session =>
            {
                var cardB = FindCard(fixture.Main, idB);
                var start = ElementCenterInRoot(fixture.Main, cardB);
                var topSlot = TopSlotPoint(fixture.Main, idSoon);
                session.MoveHover(start);
                session.PressLeft(start);
                session.DragTo(topSlot);

                fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddSeconds(5);
                fixture.Files.FailNextWrite = true;
                try
                {
                    session.ReleaseLeft(topSlot);
                }
                finally
                {
                    fixture.Files.FailNextWrite = false;
                }
            });

            var allIdsAfterFail = VisibleAllIds(fixture.Main);
            var expiredText = fixture.Main.CountdownRemainingTextsForValidation[idSoon].Text;
            Check(
                failures,
                "AC5 无关倒计时拖拽中到期且保存失败时，必须提示失败并立即刷新将其移入已到期区",
                !HasDragAdorner(fixture.Main) &&
                fixture.Files.CommitCount == commitsBefore &&
                fixture.Main.StatusText.Text.Contains("失败", StringComparison.Ordinal) &&
                fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
                allIdsAfterFail.SequenceEqual([idA, idB, idSoon]) &&
                string.Equals(expiredText, "已到期", StringComparison.Ordinal),
                $"commitsDelta={fixture.Files.CommitCount - commitsBefore}, status='{fixture.Main.StatusText.Text}', all=[{string.Join(',', allIdsAfterFail)}], remaining='{expiredText}'");
        }
    }

    private static void VerifyDragBlocksGlobalShortcutsAndCancelsOnExternalMutation(List<string> failures)
    {
        // a) 拖拽激活期间阻断全局快捷键（Ctrl+Z / Ctrl+2 / Ctrl+F），不执行撤销、切页或打开筛选弹层。
        using (var fixture = ScenarioFixture.Create(FixtureUtc))
        {
            var idA = fixture.AddCountdown("快捷阻断甲", FixtureUtc.AddDays(1));
            var idB = fixture.AddCountdown("快捷阻断乙", FixtureUtc.AddDays(3));
            var idC = fixture.AddCountdown("快捷阻断丙", FixtureUtc.AddDays(6));
            var idDeleted = fixture.AddCountdown("可撤销删除项", FixtureUtc.AddDays(9));
            fixture.Settle();

            var deleteResult = fixture.Workspace.ApplyWithUndo(
                new DeleteCountdownChange(idDeleted),
                WorkspaceUndoSurface.Main);
            fixture.Settle();
            Check(
                failures,
                "快捷阻断前置应已激活主窗口删除撤销槽",
                deleteResult.Succeeded &&
                fixture.Workspace.UndoOffer is { Surface: WorkspaceUndoSurface.Main } &&
                fixture.Main.MainStatusUndoButton.IsVisible,
                $"succeeded={deleteResult.Succeeded}, offer={fixture.Workspace.UndoOffer}");

            var commitsBeforeDrag = fixture.Files.CommitCount;
            var scopeUnsafeDuringDrag = false;
            var ctrlZBlocked = false;
            var ctrl2Blocked = false;
            var ctrlFBlocked = false;
            var stillDraggingAfterShortcuts = false;

            fixture.RunCustomPointerSession(session =>
            {
                var cardC = FindCard(fixture.Main, idC);
                var start = ElementCenterInRoot(fixture.Main, cardC);
                var topSlot = TopSlotPoint(fixture.Main, idA);
                session.MoveHover(start);
                session.PressLeft(start);
                session.DragTo(topSlot);

                scopeUnsafeDuringDrag = !fixture.Main.MainShortcutScopeIsSafe;

                var zHandled = WindowValidationInput.RaisePreviewKey(fixture.Main, Key.Z, ModifierKeys.Control);
                fixture.Settle();
                ctrlZBlocked = !zHandled &&
                    fixture.Workspace.UndoOffer is { Surface: WorkspaceUndoSurface.Main } &&
                    !fixture.Workspace.Snapshot.Settings.Countdowns.Any(item => item.Id == idDeleted);

                var tab2Handled = WindowValidationInput.RaisePreviewKey(fixture.Main, Key.D2, ModifierKeys.Control);
                fixture.Settle();
                ctrl2Blocked = !tab2Handled &&
                    fixture.Main.CountdownWorkspace.Visibility == Visibility.Visible &&
                    fixture.Main.NotesWorkspace.Visibility != Visibility.Visible;

                var filterHandled = WindowValidationInput.RaisePreviewKey(fixture.Main, Key.F, ModifierKeys.Control);
                fixture.Settle();
                ctrlFBlocked = !filterHandled && !fixture.Main.FilterPopup.IsOpen;

                stillDraggingAfterShortcuts = HasDragAdorner(fixture.Main);

                _ = WindowValidationInput.RaisePreviewKey(fixture.Main, Key.Escape);
                fixture.Settle();
                session.ReleaseLeft(topSlot);
            });

            Check(
                failures,
                "拖拽激活期间必须阻断 Ctrl+Z / Ctrl+2 / Ctrl+F 全局快捷键且不触发撤销、切页、弹层或写盘",
                scopeUnsafeDuringDrag &&
                ctrlZBlocked &&
                ctrl2Blocked &&
                ctrlFBlocked &&
                stillDraggingAfterShortcuts &&
                fixture.Files.CommitCount == commitsBeforeDrag &&
                fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
                VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idA, idB, idC]),
                $"scopeUnsafe={scopeUnsafeDuringDrag}, ctrlZ={ctrlZBlocked}, ctrl2={ctrl2Blocked}, ctrlF={ctrlFBlocked}, stillDragging={stillDraggingAfterShortcuts}, commitsDelta={fixture.Files.CommitCount - commitsBeforeDrag}");
        }

        // b) 拖拽激活期间发生外部/后台工作区倒计时结构变化 -> 立即取消拖拽，随后松手不得以过期拖拽卡片覆盖最新工作区提交。
        using (var fixture = ScenarioFixture.Create(FixtureUtc))
        {
            var idA = fixture.AddCountdown("外部变更甲", FixtureUtc.AddDays(1));
            var idB = fixture.AddCountdown("外部变更乙", FixtureUtc.AddDays(3));
            var idC = fixture.AddCountdown("外部变更丙", FixtureUtc.AddDays(6));
            fixture.Settle();

            var canceledOnExternalMutation = false;
            var opacityRestoredOnExternalMutation = false;
            var commitsAfterExternalBeforeRelease = 0;
            string? externalId = null;

            fixture.RunCustomPointerSession(session =>
            {
                var cardC = FindCard(fixture.Main, idC);
                var start = ElementCenterInRoot(fixture.Main, cardC);
                var topSlot = TopSlotPoint(fixture.Main, idA);
                session.MoveHover(start);
                session.PressLeft(start);
                session.DragTo(topSlot);

                // 外部工作区提交一条新倒计时并写入自定义顺序，触发 RefreshAll 结构变化保护。
                externalId = fixture.AddCountdown("外部插入丁", FixtureUtc.AddDays(2));
                fixture.Settle();

                canceledOnExternalMutation = !HasDragAdorner(fixture.Main);
                opacityRestoredOnExternalMutation = Math.Abs(cardC.Opacity - 1.0) < 0.01;
                commitsAfterExternalBeforeRelease = fixture.Files.CommitCount;

                // 松手时拖拽已被取消，绝不可覆盖外部提交。
                session.ReleaseLeft(topSlot);
            });

            Check(
                failures,
                "拖拽期间发生外部工作区结构变化必须立即取消拖拽，且后续松手不得产生过期覆盖提交",
                externalId is not null &&
                canceledOnExternalMutation &&
                opacityRestoredOnExternalMutation &&
                fixture.Files.CommitCount == commitsAfterExternalBeforeRelease &&
                fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
                VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idA, externalId, idB, idC]),
                $"canceled={canceledOnExternalMutation}, opacity={opacityRestoredOnExternalMutation}, commitsAfterRelease={fixture.Files.CommitCount - commitsAfterExternalBeforeRelease}, mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}, order=[{string.Join(',', VisibleActiveIds(fixture.Main, fixture.Workspace))}]");
        }
    }

    private static void VerifyReminderSourceRevealPreservesCustomOrderHeroAndPartition(List<string> failures)
    {
        using var fixture = ScenarioFixture.Create(FixtureUtc);
        // 故意先创建已到期倒计时，使其位于底层存储数组索引 0，验证来源揭示绝不退化为未排序存储数组。
        var idExpiredEarlier = fixture.AddCountdown("早建已到期", FixtureUtc.AddDays(-2));
        var idA = fixture.AddCountdown("揭示甲", FixtureUtc.AddDays(1));
        var idB = fixture.AddCountdown("揭示乙", FixtureUtc.AddDays(3));
        var idC = fixture.AddCountdown("揭示丙", FixtureUtc.AddDays(6));
        fixture.Settle();

        Apply(
            fixture.Workspace,
            new ReorderCountdownsChange([idC, idA, idB]),
            fixture.Main.Dispatcher);
        fixture.Settle();

        var revealed = fixture.Main.OpenReminderSource(ReminderSourceKind.Countdown, idB);
        fixture.Settle();

        var allIds = VisibleAllIds(fixture.Main);
        var activeIds = VisibleActiveIds(fixture.Main, fixture.Workspace);
        var heroCard = FindCard(fixture.Main, idC);
        var demotedCard = FindCard(fixture.Main, idA);
        var expiredCard = FindCard(fixture.Main, idExpiredEarlier);
        var heroHasCustomBadge = VisualDescendants<TextBlock>(heroCard)
            .Any(block => string.Equals(block.Text, "优先关注", StringComparison.Ordinal));
        var expiredHasHeroBadge = VisualDescendants<TextBlock>(expiredCard)
            .Any(block => block.Text is "优先关注" or "最近期待");

        Check(
            failures,
            "提醒中心来源揭示必须在底层含更早创建的已到期项时仍严格保持自定义顺序、主角卡归属与未到期优先于已到期硬分区",
            revealed &&
            activeIds.SequenceEqual([idC, idA, idB]) &&
            allIds.SequenceEqual([idC, idA, idB, idExpiredEarlier]) &&
            Math.Abs(heroCard.MinHeight - 158) <= 0.5 &&
            Math.Abs(demotedCard.MinHeight - 100) <= 0.5 &&
            heroHasCustomBadge &&
            !expiredHasHeroBadge,
            $"revealed={revealed}, all=[{string.Join(',', allIds)}], heroMinH={heroCard.MinHeight}, demotedMinH={demotedCard.MinHeight}, heroBadge={heroHasCustomBadge}, expiredBadge={expiredHasHeroBadge}");
    }

    private static void VerifyGuardsHighContrastAndReducedMotion(ApplicationTheme theme, List<string> failures)
    {
        // 1) 守卫禁用：筛选态、提醒来源临时揭示态、内联编辑态（含未保存草稿保护）
        using (var fixture = ScenarioFixture.Create(FixtureUtc))
        {
            var idA = fixture.AddCountdown("守卫甲", FixtureUtc.AddDays(1));
            var idB = fixture.AddCountdown("守卫乙", FixtureUtc.AddDays(3));
            var idC = fixture.AddCountdown("守卫丙", FixtureUtc.AddDays(6));
            fixture.Settle();

            var initialOrder = new[] { idA, idB, idC };
            var commitsBefore = fixture.Files.CommitCount;

            // 1a) 筛选态禁用
            fixture.Main.SetCountdownFilter(CountdownStatusFilter.Active);
            fixture.Settle();
            var canReorderUnderFilter = fixture.Main.CanReorderCountdowns(
                fixture.Workspace.Snapshot,
                fixture.Workspace.Snapshot.UtcNow);
            var sawAdornerUnderFilter = false;
            var cardC = FindCard(fixture.Main, idC);
            fixture.RunPointerSequence(
                ElementCenterInRoot(fixture.Main, cardC),
                TopSlotPoint(fixture.Main, idA),
                onMidDrag: () => sawAdornerUnderFilter = HasDragAdorner(fixture.Main));
            Check(
                failures,
                "AC6 存在任意筛选条件时必须禁用指针拖拽且不写盘",
                !canReorderUnderFilter &&
                !sawAdornerUnderFilter &&
                fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
                fixture.Files.CommitCount == commitsBefore &&
                VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual(initialOrder),
                $"canReorder={canReorderUnderFilter}, adorner={sawAdornerUnderFilter}, mode={fixture.Workspace.Snapshot.Settings.CountdownOrderMode}");
            fixture.Main.ClearFilters();
            fixture.Settle();

            // 1b) 提醒中心来源临时揭示态禁用
            var revealed = fixture.Main.OpenReminderSource(ReminderSourceKind.Countdown, idB);
            fixture.Settle();
            var canReorderUnderReveal = fixture.Main.CanReorderCountdowns(
                fixture.Workspace.Snapshot,
                fixture.Workspace.Snapshot.UtcNow);
            var sawAdornerUnderReveal = false;
            cardC = FindCard(fixture.Main, idC);
            fixture.RunPointerSequence(
                ElementCenterInRoot(fixture.Main, cardC),
                TopSlotPoint(fixture.Main, idA),
                onMidDrag: () => sawAdornerUnderReveal = HasDragAdorner(fixture.Main));
            Check(
                failures,
                "AC6 提醒来源临时揭示态必须禁用指针拖拽且不写盘",
                revealed &&
                !canReorderUnderReveal &&
                !sawAdornerUnderReveal &&
                fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
                fixture.Files.CommitCount == commitsBefore &&
                VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual(initialOrder),
                $"revealed={revealed}, canReorder={canReorderUnderReveal}, adorner={sawAdornerUnderReveal}");
            fixture.Main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            fixture.Main.ShowWorkspace(WorkspaceKind.Countdowns, immediateIndicator: true);
            fixture.Settle();

            // 1c) 内联编辑态禁用且保护未保存草稿
            var recordB = fixture.Workspace.Snapshot.Settings.Countdowns.Single(item => item.Id == idB);
            fixture.Main.BeginEditCountdown(recordB);
            const string unsavedDraft = "正在编辑未保存的倒计时草稿";
            fixture.Main.CountdownName.Text = unsavedDraft;
            fixture.Settle();
            var canReorderUnderEdit = fixture.Main.CanReorderCountdowns(
                fixture.Workspace.Snapshot,
                fixture.Workspace.Snapshot.UtcNow);
            var sawAdornerUnderEdit = false;
            cardC = FindCard(fixture.Main, idC);
            fixture.RunPointerSequence(
                ElementCenterInRoot(fixture.Main, cardC),
                TopSlotPoint(fixture.Main, idA),
                onMidDrag: () => sawAdornerUnderEdit = HasDragAdorner(fixture.Main));
            Check(
                failures,
                "AC6 内联编辑态必须禁用指针拖拽且不破坏未保存草稿",
                !canReorderUnderEdit &&
                !sawAdornerUnderEdit &&
                string.Equals(fixture.Main.EditingCountdownId, idB, StringComparison.Ordinal) &&
                string.Equals(fixture.Main.CountdownName.Text, unsavedDraft, StringComparison.Ordinal) &&
                fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
                fixture.Files.CommitCount == commitsBefore,
                $"canReorder={canReorderUnderEdit}, adorner={sawAdornerUnderEdit}, editingId={fixture.Main.EditingCountdownId}, draft='{fixture.Main.CountdownName.Text}'");
            fixture.Main.ResetCountdownEditor();
            fixture.Settle();

            // 2) 系统对比度主题下预览边框与插入指示线采用系统高亮色、去阴影、清晰可辨并实时响应换色。
            var paletteOne = new ApplicationTheme.SystemContrastPalette(
                Window: Color.FromRgb(0x00, 0x00, 0x00),
                WindowText: Color.FromRgb(0xFF, 0xFF, 0xFF),
                Control: Color.FromRgb(0x10, 0x10, 0x10),
                ControlText: Color.FromRgb(0xFF, 0xFF, 0xFF),
                Highlight: Color.FromRgb(0x00, 0xFF, 0xFF),
                HighlightText: Color.FromRgb(0x00, 0x00, 0x00),
                GrayText: Color.FromRgb(0x80, 0x80, 0x80));
            var paletteTwo = paletteOne with { Highlight = Color.FromRgb(0xFF, 0xFF, 0x00) };

            using (var contrast = ApplicationTheme.OverrideHighContrastForValidation(true))
            {
                contrast.ChangeColors(paletteOne);
                theme.Apply();
                fixture.Settle();

                var hcFirstMatched = false;
                var hcSecondMatched = false;
                fixture.RunCustomPointerSession(session =>
                {
                    var dragged = FindCard(fixture.Main, idC);
                    var start = ElementCenterInRoot(fixture.Main, dragged);
                    var overA = TopSlotPoint(fixture.Main, idA);
                    session.MoveHover(start);
                    session.PressLeft(start);
                    session.DragTo(overA);

                    var adorner1 = InspectDragAdorner(fixture.Main);
                    var previewBorderColor1 = (adorner1.Preview?.BorderBrush as SolidColorBrush)?.Color;
                    var indicatorColor1 = (adorner1.Indicator?.Background as SolidColorBrush)?.Color;
                    hcFirstMatched =
                        adorner1.HasPreview &&
                        adorner1.HasIndicator &&
                        adorner1.Preview!.Effect is null &&
                        Math.Abs(adorner1.Preview.Opacity - 1.0) < 0.01 &&
                        adorner1.Preview.BorderThickness.Top >= 2.0 &&
                        previewBorderColor1 == paletteOne.Highlight &&
                        indicatorColor1 == paletteOne.Highlight;

                    contrast.ChangeColors(paletteTwo);
                    theme.Apply();
                    fixture.Settle();

                    var adorner2 = InspectDragAdorner(fixture.Main);
                    var previewBorderColor2 = (adorner2.Preview?.BorderBrush as SolidColorBrush)?.Color;
                    var indicatorColor2 = (adorner2.Indicator?.Background as SolidColorBrush)?.Color;
                    hcSecondMatched =
                        previewBorderColor2 == paletteTwo.Highlight &&
                        indicatorColor2 == paletteTwo.Highlight;

                    _ = WindowValidationInput.RaisePreviewKey(fixture.Main, Key.Escape);
                    fixture.Settle();
                    session.ReleaseLeft(overA);
                });

                Check(
                    failures,
                    "AC6 系统对比度主题下拖拽预览边框与插入指示线必须采用系统高亮色、去阴影并随配色实时更新",
                    hcFirstMatched && hcSecondMatched,
                    $"first={hcFirstMatched}, second={hcSecondMatched}");
            }

            theme.Apply();
            fixture.Settle();

            // 3) 系统减弱动画开启时，预览、插入指示线与落位反馈直达终态（零活动动画时钟）。
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                fixture.Settle();

                var previewImmediate = false;
                var indicatorImmediate = false;
                fixture.RunCustomPointerSession(session =>
                {
                    var dragged = FindCard(fixture.Main, idC);
                    var start = ElementCenterInRoot(fixture.Main, dragged);
                    var overB = TopSlotPoint(fixture.Main, idB);
                    var overA = TopSlotPoint(fixture.Main, idA);
                    session.MoveHover(start);
                    session.PressLeft(start);
                    session.DragTo(overB);

                    var adorner = InspectDragAdorner(fixture.Main);
                    var previewScale = (adorner.Preview?.RenderTransform as TransformGroup)?
                        .Children.OfType<ScaleTransform>().FirstOrDefault();
                    previewImmediate =
                        adorner.HasPreview &&
                        !adorner.Preview!.HasAnimatedProperties &&
                        Math.Abs(adorner.Preview.Opacity - 0.88) < 0.01 &&
                        previewScale is not null &&
                        !previewScale.HasAnimatedProperties &&
                        Math.Abs(previewScale.ScaleX - 1.0) < 0.001;

                    session.DragTo(overA);
                    var indicatorHost = VisualTreeHelper.GetParent(adorner.Indicator!) as FrameworkElement;
                    var indicatorTranslate = indicatorHost?.RenderTransform as TranslateTransform;
                    indicatorImmediate =
                        indicatorTranslate is not null &&
                        !indicatorTranslate.HasAnimatedProperties;

                    session.ReleaseLeft(overA);
                });

                var movedCard = FindCard(fixture.Main, idC);
                var dropImmediate = !movedCard.HasAnimatedProperties &&
                    (movedCard.RenderTransform is null || movedCard.RenderTransform.Value.IsIdentity);
                Check(
                    failures,
                    "AC6 系统减弱动画开启时预览、插入指示线与落位反馈必须直达终态且无活动动画时钟",
                    previewImmediate &&
                    indicatorImmediate &&
                    dropImmediate &&
                    VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idC, idA, idB]),
                    $"previewImmediate={previewImmediate}, indicatorImmediate={indicatorImmediate}, dropImmediate={dropImmediate}");
            }

            theme.Apply();
            fixture.Settle();

            // 3b) 正向对照：开启动画时预览与指示线启用受控过渡，落位后在动效时长内平滑收敛且零残留变换。
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
            {
                theme.Apply();
                fixture.Settle();

                var sawAnimatedPreview = false;
                var sawAnimatedIndicator = false;
                fixture.RunCustomPointerSession(session =>
                {
                    var dragged = FindCard(fixture.Main, idB);
                    var start = ElementCenterInRoot(fixture.Main, dragged);
                    var overA = TopSlotPoint(fixture.Main, idA);
                    var overC = TopSlotPoint(fixture.Main, idC);
                    session.MoveHover(start);
                    session.PressLeft(start);
                    session.DragTo(overA);

                    var adorner = InspectDragAdorner(fixture.Main);
                    sawAnimatedPreview = adorner.Preview is not null && adorner.Preview.HasAnimatedProperties;

                    session.DragTo(overC);
                    var indicatorHost = VisualTreeHelper.GetParent(adorner.Indicator!) as FrameworkElement;
                    var indicatorTranslate = indicatorHost?.RenderTransform as TranslateTransform;
                    sawAnimatedIndicator = indicatorTranslate is not null && indicatorTranslate.HasAnimatedProperties;

                    session.ReleaseLeft(overC);
                });

                var movedCard = FindCard(fixture.Main, idB);
                var settledCleanly = WindowValidationInput.WaitUntil(
                    fixture.Main.Dispatcher,
                    () => movedCard.RenderTransform is null || movedCard.RenderTransform.Value.IsIdentity,
                    timeoutMilliseconds: 500);
                Check(
                    failures,
                    "AC6 正向对照：开启动画时拖拽预览与指示线消费动效并在落位后平滑收敛至零残留变换",
                    sawAnimatedPreview &&
                    sawAnimatedIndicator &&
                    settledCleanly &&
                    VisibleActiveIds(fixture.Main, fixture.Workspace).SequenceEqual([idB, idC, idA]),
                    $"animatedPreview={sawAnimatedPreview}, animatedIndicator={sawAnimatedIndicator}, settled={settledCleanly}");
            }

            theme.Apply();
            fixture.Settle();
        }

        // 4) 少于两条未到期倒计时（空列表与仅 1 条未到期 + 2 条已到期）均禁用指针拖拽。
        using (var emptyFixture = ScenarioFixture.Create(FixtureUtc))
        {
            var canReorderEmpty = emptyFixture.Main.CanReorderCountdowns(
                emptyFixture.Workspace.Snapshot,
                emptyFixture.Workspace.Snapshot.UtcNow);
            Check(
                failures,
                "AC6 空列表时必须禁用倒计时拖拽排序",
                !canReorderEmpty,
                $"canReorderEmpty={canReorderEmpty}");

            var onlyActiveId = emptyFixture.AddCountdown("唯一未到期", FixtureUtc.AddDays(2));
            _ = emptyFixture.AddCountdown("过期一", FixtureUtc.AddDays(-2));
            _ = emptyFixture.AddCountdown("过期二", FixtureUtc.AddDays(-1));
            emptyFixture.Settle();

            var commitsBeforeSingle = emptyFixture.Files.CommitCount;
            var canReorderSingle = emptyFixture.Main.CanReorderCountdowns(
                emptyFixture.Workspace.Snapshot,
                emptyFixture.Workspace.Snapshot.UtcNow);
            var sawAdornerOnSingle = false;
            var onlyCard = FindCard(emptyFixture.Main, onlyActiveId);
            var start = ElementCenterInRoot(emptyFixture.Main, onlyCard);
            emptyFixture.RunPointerSequence(
                start,
                new Point(start.X, start.Y + 80),
                onMidDrag: () => sawAdornerOnSingle = HasDragAdorner(emptyFixture.Main));
            Check(
                failures,
                "AC6 仅有一条未到期倒计时时必须禁用指针拖拽且不写盘",
                !canReorderSingle &&
                !sawAdornerOnSingle &&
                emptyFixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.ByDeadline &&
                emptyFixture.Files.CommitCount == commitsBeforeSingle,
                $"canReorderSingle={canReorderSingle}, adorner={sawAdornerOnSingle}, mode={emptyFixture.Workspace.Snapshot.Settings.CountdownOrderMode}");
        }
    }

    private static void VerifyDragHitRegion(
        ScenarioFixture fixture,
        List<string> failures,
        string label,
        string draggedId,
        Func<Border, Point> pickStartPoint,
        Func<Point> pickDropPoint,
        string[] expectedOrder)
    {
        var card = FindCard(fixture.Main, draggedId);
        var start = pickStartPoint(card);
        var drop = pickDropPoint();
        var sawPreview = false;
        var sawIndicator = false;

        fixture.RunPointerSequence(
            start,
            drop,
            onMidDrag: () =>
            {
                var visual = InspectDragAdorner(fixture.Main);
                sawPreview = visual.HasPreview;
                sawIndicator = visual.HasIndicator;
            });

        var actualOrder = VisibleActiveIds(fixture.Main, fixture.Workspace);
        var adornerCleaned = !HasDragAdorner(fixture.Main);
        Check(
            failures,
            $"AC1 从「{label}」起拖应呈现预览与插入指示线并在松手后按预期重排",
            sawPreview &&
            sawIndicator &&
            adornerCleaned &&
            fixture.Workspace.Snapshot.Settings.CountdownOrderMode == CountdownOrderMode.Custom &&
            actualOrder.SequenceEqual(expectedOrder),
            $"preview={sawPreview}, indicator={sawIndicator}, cleaned={adornerCleaned}, actual=[{string.Join(',', actualOrder)}], expected=[{string.Join(',', expectedOrder)}]");
    }

    private static DragAdornerSnapshot InspectDragAdorner(MainWindow main)
    {
        var layer = AdornerLayer.GetAdornerLayer(main.CountdownListRegion);
        var adorners = layer?.GetAdorners(main.CountdownListRegion);
        if (adorners is null || adorners.Length == 0)
        {
            return default;
        }

        foreach (var adorner in adorners)
        {
            var preview = VisualDescendants<Border>(adorner)
                .FirstOrDefault(border => AutomationProperties.GetAutomationId(border) == "CountdownDragPreview");
            var indicator = VisualDescendants<Border>(adorner)
                .FirstOrDefault(border => AutomationProperties.GetAutomationId(border) == "CountdownDropIndicator");
            if (preview is not null || indicator is not null)
            {
                return new DragAdornerSnapshot(
                    HasPreview: preview is { Visibility: Visibility.Visible, ActualWidth: > 10, ActualHeight: > 10 },
                    HasIndicator: indicator is { Visibility: Visibility.Visible, ActualWidth: > 10, ActualHeight: >= 2 },
                    Preview: preview,
                    Indicator: indicator,
                    Adorner: adorner);
            }
        }

        return default;
    }

    private static bool HasDragAdorner(MainWindow main) =>
        InspectDragAdorner(main).Adorner is not null;

    private static Border FindCard(MainWindow main, string countdownId) =>
        (Border)WindowScenarioAccess.FindMainCountdownRow(main, countdownId);

    private static Button FindRowButton(MainWindow main, string countdownId, string content) =>
        VisualDescendants<Button>(FindCard(main, countdownId))
            .Single(button => string.Equals(button.Content as string, content, StringComparison.Ordinal));

    private static TextBlock FindTitleText(Border card) =>
        VisualDescendants<TextBlock>(card)
            .Single(block => block.Uid == "CountdownRowTitleText");

    private static Border FindFirstTagChip(Border card) =>
        VisualDescendants<Border>(card)
            .First(border => AutomationProperties.GetAutomationId(border) == "SharedTagChip");

    private static Point ElementCenterInRoot(MainWindow main, FrameworkElement element) =>
        ElementPointInRoot(main, element, element.RenderSize.Width / 2.0, element.RenderSize.Height / 2.0);

    private static Point ElementPointInRoot(MainWindow main, FrameworkElement element, double localX, double localY)
    {
        var root = (Visual)main.Content;
        return element.TransformToAncestor(root).Transform(new Point(localX, localY));
    }

    private static Point TopSlotPoint(MainWindow main, string topCardId)
    {
        var card = FindCard(main, topCardId);
        return ElementPointInRoot(main, card, card.RenderSize.Width * 0.5, 8);
    }

    private static Point BelowCardPoint(MainWindow main, string cardId)
    {
        var card = FindCard(main, cardId);
        return ElementPointInRoot(main, card, card.RenderSize.Width * 0.5, card.RenderSize.Height - 4);
    }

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

    private static void Check(List<string> failures, string description, bool condition, string detail)
    {
        if (!condition)
        {
            failures.Add($"{description}（{detail}）");
        }
    }

    private readonly record struct DragAdornerSnapshot(
        bool HasPreview,
        bool HasIndicator,
        Border? Preview,
        Border? Indicator,
        Adorner? Adorner);

    private sealed class PointerSession(ScenarioFixture fixture, HwndSource source, byte[] keys)
    {
        private bool _leftPressed;

        internal void MoveHover(Point pointInRoot)
        {
            SendMessage(source.Handle, WmMouseMove, IntPtr.Zero, PackPoint(ToDevicePoint(source, pointInRoot)));
            fixture.Settle();
        }

        internal void PressLeft(Point pointInRoot)
        {
            _leftPressed = true;
            keys[1] = 0x80;
            SetKeyboardState(keys);
            SendMessage(source.Handle, WmLButtonDown, MkLButton, PackPoint(ToDevicePoint(source, pointInRoot)));
            fixture.Settle();
        }

        internal void DragTo(Point pointInRoot)
        {
            var flags = _leftPressed ? MkLButton : IntPtr.Zero;
            SendMessage(source.Handle, WmMouseMove, flags, PackPoint(ToDevicePoint(source, pointInRoot)));
            fixture.Settle();
        }

        internal void RightClick(Point pointInRoot)
        {
            var downFlags = new IntPtr((_leftPressed ? MkLButton.ToInt64() : 0) | MkRButton.ToInt64());
            var upFlags = _leftPressed ? MkLButton : IntPtr.Zero;
            var packed = PackPoint(ToDevicePoint(source, pointInRoot));
            keys[2] = 0x80;
            SetKeyboardState(keys);
            SendMessage(source.Handle, WmRButtonDown, downFlags, packed);
            fixture.Settle();
            keys[2] = 0;
            SetKeyboardState(keys);
            SendMessage(source.Handle, WmRButtonUp, upFlags, packed);
            fixture.Settle();
        }

        internal void ReleaseLeft(Point pointInRoot)
        {
            _leftPressed = false;
            keys[1] = 0;
            SetKeyboardState(keys);
            SendMessage(source.Handle, WmLButtonUp, IntPtr.Zero, PackPoint(ToDevicePoint(source, pointInRoot)));
            fixture.Settle();
        }

        private static Point ToDevicePoint(HwndSource hwndSource, Point rootLogicalPoint) =>
            hwndSource.CompositionTarget.TransformToDevice.Transform(rootLogicalPoint);

        private static IntPtr PackPoint(Point devicePoint)
        {
            var x = unchecked((ushort)(short)(int)Math.Round(devicePoint.X));
            var y = unchecked((ushort)(short)(int)Math.Round(devicePoint.Y));
            return new IntPtr((y << 16) | x);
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
                $"MinminCountdown-pointer-drag-413-{Guid.NewGuid():N}.settings.json");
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

        internal void Settle() => SettleLayout(Main);

        internal void RunPointerSequence(
            Point startInRoot,
            Point endInRoot,
            Action? onMidDrag = null,
            bool releaseLeftButton = true)
        {
            RunCustomPointerSession(session =>
            {
                session.MoveHover(startInRoot);
                session.PressLeft(startInRoot);
                if (startInRoot != endInRoot)
                {
                    var midInRoot = new Point(
                        (startInRoot.X + endInRoot.X) / 2.0,
                        (startInRoot.Y + endInRoot.Y) / 2.0);
                    session.DragTo(midInRoot);
                    session.DragTo(endInRoot);
                }

                onMidDrag?.Invoke();

                if (releaseLeftButton)
                {
                    session.ReleaseLeft(endInRoot);
                }
            });
        }

        internal void RunCustomPointerSession(Action<PointerSession> run)
        {
            var source = PresentationSource.FromVisual(Main) as HwndSource
                ?? throw new InvalidOperationException("MainWindow 缺少 HwndSource。");
            var savedKeys = new byte[256];
            var hasSavedKeys = GetKeyboardState(savedKeys);
            var keys = hasSavedKeys ? (byte[])savedKeys.Clone() : new byte[256];
            Main.Activate();
            SetCapture(source.Handle);
            try
            {
                var session = new PointerSession(this, source, keys);
                run(session);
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
                Settle();
            }
        }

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
