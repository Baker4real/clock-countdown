using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #365：真实滚动与 RenderTargetBitmap 验收 sticky 顶缘护板和共享滚动上下文提示。
internal static class Issue365ScrollContextScenario
{
    internal const string FactName = "FloatingStickyDateStripAndSharedScrollContextHint";
    internal const string FactMeaning =
        "16 张长便签在中段与底端真实滚动时，同步位移的同卡底护板覆盖日期条下沿外 2 DIP 且不漏正文残字，" +
        "sticky 日期条保持 100% 不透明；六个真实列表与虚拟化夹具按 offset/viewport/extent 在滚动 1.2 秒后显示上 0.18/下 0.10、" +
        "共享上下各 18 DIP、sticky 日期条下沿起 18 DIP 渐隐，sticky 另有独立不透明护板；边界立即归零，覆盖布局/内容/工作区重算、系统对比度往返及 0→30→0（#365）";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Split(
            FactName,
            FactMeaning,
            _ => Run(FactMeaning),
            wholeWeightMs: 67700,
            splitUnits:
            [
                new FactExecutionUnit(
                    FactName + "#0",
                    FactMeaning + "（双窗分片）",
                    47700,
                    _ => RunDualWindowPart(FactMeaning),
                    FactCostProfile.SleepHeavy),
                new FactExecutionUnit(
                    FactName + "#1",
                    FactMeaning + "（次级与虚拟列表分片）",
                    20000,
                    _ => RunSecondaryAndVirtualizedPart(FactMeaning),
                    FactCostProfile.SleepHeavy)
            ],
            profile: FactCostProfile.SleepHeavy)
    ];

    private static readonly DateTimeOffset FixtureUtc = new(2032, 3, 5, 1, 0, 0, TimeSpan.Zero);

    internal static (bool Passed, string Explanation) Run(string meaning)
    {
        var dual = RunDualWindowPart(meaning);
        var secondary = RunSecondaryAndVirtualizedPart(meaning);
        if (dual.Passed && secondary.Passed)
        {
            return dual;
        }

        var parts = new List<string>();
        if (!dual.Passed) parts.Add(dual.Explanation);
        if (!secondary.Passed) parts.Add(secondary.Explanation);
        return (false, string.Join(" | ", parts));
    }

    internal static (bool Passed, string Explanation) RunDualWindowPart(string meaning)
    {
        var failures = new List<string>();
        var evidenceDirectory = CreateEvidenceDirectory("dual");
        try
        {
            using var workArea = MonitorWorkAreaResolver.OverrideForValidation(
                new MonitorWorkArea(new Rect(0, 0, 2560, 2000), 1, 1));
            DualWindowValidationFixture.Run("issue-365-sticky-pixels", fixture =>
            {
                fixture.ShowWindows(WorkspaceKind.Notes);
                var floating = fixture.Floating;
                floating.Opacity = 1;
                var noteIds = CreateLongNotes(fixture.Workspace, floating);
                Settle(floating);
                var scroller = Required<ScrollViewer>(floating, "FloatingBodyScroller");
                Check(scroller.ExtentHeight > scroller.ViewportHeight + 100 && scroller.ScrollableHeight > 100,
                    $"16 张长便签必须产生真实 overflow，actual offset={scroller.VerticalOffset:0.##}, viewport={scroller.ViewportHeight:0.##}, extent={scroller.ExtentHeight:0.##}",
                    failures);
                if (scroller.ScrollableHeight <= 100)
                {
                    return true;
                }

                VerifyStickyFrame(floating, scroller, noteIds[0], scroller.ScrollableHeight / 2, "middle", evidenceDirectory, failures);
                VerifyStickyFrame(floating, scroller, noteIds[0], scroller.ScrollableHeight, "bottom", evidenceDirectory, failures);
                VerifySharedDualWindows(fixture, noteIds, evidenceDirectory, failures);
                return true;
            }, store: new SettingsStore(clock: new FixedClock(FixtureUtc)));
        }
        catch (Exception exception)
        {
            failures.Add($"#365 sticky 场景异常：{exception}");
        }

        foreach (var failure in failures)
        {
            Console.Error.WriteLine($"ISSUE365_FAILURE: {failure}");
        }

        var evidence = evidenceDirectory is null ? string.Empty : $"；实拍={evidenceDirectory}";
        return failures.Count == 0
            ? (true, meaning + evidence)
            : (false, $"{meaning}；{string.Join(" | ", failures)}{evidence}");
    }

    internal static (bool Passed, string Explanation) RunSecondaryAndVirtualizedPart(string meaning)
    {
        var failures = new List<string>();
        var evidenceDirectory = CreateEvidenceDirectory("secondary");
        try
        {
            using var workArea = MonitorWorkAreaResolver.OverrideForValidation(
                new MonitorWorkArea(new Rect(0, 0, 2560, 2000), 1, 1));
            VerifyReminderCenter(evidenceDirectory, failures);
            VerifyRulesEditor(evidenceDirectory, failures);
            VerifyVirtualizedSharedHint(evidenceDirectory, failures);
        }
        catch (Exception exception)
        {
            failures.Add($"#365 次级与虚拟列表场景异常：{exception}");
        }

        foreach (var failure in failures)
        {
            Console.Error.WriteLine($"ISSUE365_FAILURE: {failure}");
        }

        var evidence = evidenceDirectory is null ? string.Empty : $"；实拍={evidenceDirectory}";
        return failures.Count == 0
            ? (true, meaning + evidence)
            : (false, $"{meaning}；{string.Join(" | ", failures)}{evidence}");
    }

    private static void ApplyNoPump(DesktopWorkspace workspace, DesktopWorkspaceChange change)
    {
        var result = workspace.Apply(change);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"#365 探针写入失败：{result.Error}");
        }
    }

    private static void VerifySharedDualWindows(
        DualWindowValidationFixture fixture,
        IReadOnlyList<string> noteIds,
        string? evidenceDirectory,
        ICollection<string> failures)
    {
        var main = fixture.Main;
        var floating = fixture.Floating;
        var workspace = fixture.Workspace;
        main.Opacity = 1;
        var mainCountdowns = Required<ScrollViewer>(main, "CountdownListRegion");
        var mainNotes = Required<ScrollViewer>(main, "NotesListRegion");
        var floatingBody = Required<ScrollViewer>(floating, "FloatingBodyScroller");

        main.ShowWorkspace(WorkspaceKind.Countdowns);
        floating.ShowWorkspace(WorkspaceKind.Countdowns);
        Settle(main);
        CheckNoOverflow("main-countdowns-0", mainCountdowns, failures);
        CheckNoOverflow("floating-countdowns-0", floatingBody, failures);

        var countdownIds = new List<string>();
        for (var index = 0; index < 30; index++)
        {
            var name = $"共享滚动倒计时 {index:00}";
            ApplyNoPump(workspace, new SaveCountdownChange(
                null, name, workspace.Snapshot.UtcNow.AddDays(index + 1), [], []));
            countdownIds.Add(workspace.Snapshot.Settings.Countdowns.Single(record => record.Name == name).Id);
        }

        main.ShowWorkspace(WorkspaceKind.Countdowns);
        floating.ShowWorkspace(WorkspaceKind.Countdowns);
        Settle(main);
        VerifyOverflowSurface("main-countdowns", main, mainCountdowns, false, evidenceDirectory, failures);
        VerifyNearBottom("main-countdowns", main, mainCountdowns,
            Required<Panel>(main, "CountdownRows").Children.OfType<Border>().Last(), false, failures);
        VerifyOverflowSurface("floating-countdowns", floating, floatingBody, false, evidenceDirectory, failures);

        main.ShowWorkspace(WorkspaceKind.Notes);
        floating.ShowWorkspace(WorkspaceKind.Notes);
        Settle(main);
        VerifyOverflowSurface("main-notes", main, mainNotes, false, evidenceDirectory, failures);
        VerifyNearBottom("main-notes", main, mainNotes,
            VisualDescendants<NoteSelectionCard>(mainNotes).Last(card => card.IsVisible), false, failures);
        VerifyOverflowSurface("floating-notes", floating, floatingBody, true, evidenceDirectory, failures);

        // 主角只进入倒计时区；便签工作区不得复用“最近期待”徽章。
        main.ShowWorkspace(WorkspaceKind.Countdowns);
        Settle(main);
        Check(VisualDescendants<TextBlock>(main).Count(text => text.IsVisible && text.Text == "最近期待") == 1,
            "首条未到期主角应仅出现一次且位于倒计时区。", failures);
        main.ShowWorkspace(WorkspaceKind.Notes);
        Settle(main);
        Check(VisualDescendants<TextBlock>(main).All(text => !text.IsVisible || text.Text != "最近期待"),
            "便签工作区不得出现倒计时主角徽章。", failures);

        foreach (var id in countdownIds)
        {
            ApplyNoPump(workspace, new DeleteCountdownChange(id));
        }
        ApplyNoPump(workspace, new DeleteNotesChange(noteIds));

        main.ShowWorkspace(WorkspaceKind.Countdowns);
        floating.ShowWorkspace(WorkspaceKind.Countdowns);
        Settle(main);
        CheckNoOverflow("main-countdowns-30-to-0", mainCountdowns, failures);
        CheckNoOverflow("floating-countdowns-30-to-0", floatingBody, failures);
        main.ShowWorkspace(WorkspaceKind.Notes);
        floating.ShowWorkspace(WorkspaceKind.Notes);
        Settle(main);
        CheckNoOverflow("main-notes-to-0", mainNotes, failures);
        CheckNoOverflow("floating-notes-to-0", floatingBody, failures);

        var draft = Required<TextBox>(floating, "FloatingNoteText");
        var commandScroller = Required<ScrollViewer>(floating, "FloatingNotesCommandScroller");
        try
        {
            floating.SetQuickAddExpanded(true);
            draft.Text = new string('敏', 60);
            Settle(floating);
            var fields = Required<Border>(floating, "FloatingNoteFields");
            VerifyNearBottom("floating-quick-add", floating, commandScroller,
                (FrameworkElement)fields.Child, false, failures);
        }
        finally
        {
            commandScroller.ScrollToHome();
            Settle(floating);
            draft.Clear();
            floating.CollapseQuickAddForValidation();
        }
    }

    private static void VerifyReminderCenter(string? evidenceDirectory, ICollection<string> failures)
    {
        var center = new ReminderCenterWindow();
        var keys = new List<ActiveReminderOccurrenceKey>();
        try
        {
            PrepareSecondary(center);
            center.Show();
            Settle(center);
            var scroller = VisualDescendants<ScrollViewer>(center).Single(candidate =>
                AutomationProperties.GetName(candidate) == "提醒条目列表");
            CheckNoOverflow("reminder-center-0", scroller, failures);
            for (var index = 0; index < 8; index++)
            {
                var key = new ActiveReminderOccurrenceKey($"issue365-center-{index}", FixtureUtc.AddMinutes(-index));
                keys.Add(key);
                center.AddEntry(new ReminderCenterItem(
                    key,
                    new NoteRecord(
                        $"issue365-center-note-{index}",
                        $"提醒中心共享渐隐条目 {index:00}：使用真实条目高度产生纵向溢出。",
                        "2032-03-05",
                        false,
                        [],
                        []),
                    index,
                    0));
                center.SetDeliveryReady(key);
            }
            center.UpdateTime(FixtureUtc);
            Settle(center);
            VerifyOverflowSurface("reminder-center", center, scroller, false, evidenceDirectory, failures);
            VerifyNearBottom("reminder-center", center, scroller,
                VisualDescendants<Border>(scroller).Last(card => card.Tag is ActiveReminderOccurrenceKey), false, failures);
        }
        finally
        {
            center.ForceClose();
            WindowValidationInput.Pump(center.Dispatcher);
        }
    }

    private static void VerifyRulesEditor(string? evidenceDirectory, ICollection<string> failures)
    {
        var empty = new ReminderRulesEditorWindow([], new FixedClock(FixtureUtc));
        try
        {
            PrepareSecondary(empty);
            empty.Show();
            Settle(empty);
            var emptyScroller = VisualDescendants<ScrollViewer>(empty).Single(candidate =>
                AutomationProperties.GetName(candidate) == "已配置提醒规则");
            CheckNoOverflow("rules-editor-0", emptyScroller, failures);
        }
        finally
        {
            empty.Close();
            WindowValidationInput.Pump(empty.Dispatcher);
        }

        var rules = Enumerable.Range(0, 8)
            .Select(index => (ReminderRule)new AbsoluteOnceReminderRule(
                $"issue365-editor-{index}",
                FixtureUtc.AddDays(index + 1)))
            .ToArray();
        var editor = new ReminderRulesEditorWindow(rules, new FixedClock(FixtureUtc));
        try
        {
            PrepareSecondary(editor);
            editor.Show();
            Settle(editor);
            var scroller = VisualDescendants<ScrollViewer>(editor).Single(candidate =>
                AutomationProperties.GetName(candidate) == "已配置提醒规则");
            VerifyOverflowSurface("rules-editor", editor, scroller, false, evidenceDirectory, failures);
            // 规则列表末卡无尾距，同样的 5 DIP 仍是卡片本身，不能一律关掉下缘渐隐。
            VerifyNearBottom("rules-editor", editor, scroller,
                ((Panel)scroller.Content).Children.OfType<Border>().Last(), true, failures);
        }
        finally
        {
            editor.Close();
            WindowValidationInput.Pump(editor.Dispatcher);
        }
    }

    private static void VerifyVirtualizedSharedHint(string? evidenceDirectory, ICollection<string> failures)
    {
        var window = new Window
        {
            Width = 420,
            Height = 300,
            Title = "共享虚拟滚动验证"
        };
        var list = new ListBox();
        VirtualizingStackPanel.SetIsVirtualizing(list, true);
        VirtualizingStackPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
        window.Content = list;
        IDisposable? hint = null;
        try
        {
            PrepareSecondary(window);
            window.Show();
            Settle(window);
            var scroller = VisualDescendants<ScrollViewer>(list).Single();
            CheckNoOverflow("virtualized-0", scroller, failures);
            hint = new ScrollContextHint(scroller);
            list.ItemsSource = Enumerable.Range(0, 30).Select(index => $"虚拟业务项 {index:00}").ToArray();
            Settle(window);
            Check(VirtualizingStackPanel.GetIsVirtualizing(list) && scroller.ScrollableHeight > 0.5,
                $"0→30 虚拟化列表应可滚动，actual viewport={scroller.ViewportHeight:0.##}，extent={scroller.ExtentHeight:0.##}",
                failures);
            VerifyOverflowSurface("virtualized-list", window, scroller, false, evidenceDirectory, failures);
            list.ItemsSource = null;
            Settle(window);
            CheckNoOverflow("virtualized-30-to-0", scroller, failures);
        }
        finally
        {
            hint?.Dispose();
            window.Close();
            WindowValidationInput.Pump(window.Dispatcher);
        }
    }

    private static void VerifyOverflowSurface(
        string label,
        Window window,
        ScrollViewer scroller,
        bool stickyProfile,
        string? evidenceDirectory,
        ICollection<string> failures)
    {
        Check(scroller.ExtentHeight > scroller.ViewportHeight + 0.5 && scroller.ViewportHeight > 0,
            $"{label} 应有真实业务溢出，actual viewport={scroller.ViewportHeight:0.##}，extent={scroller.ExtentHeight:0.##}",
            failures);
        if (scroller.ScrollableHeight <= 0.5)
        {
            return;
        }

        scroller.ScrollToVerticalOffset(0);
        Settle(window);
        ExpectMask(label + "-top", window, scroller, false, true, false, null, evidenceDirectory, failures);

        var middle = scroller.ScrollableHeight / 2;
        var watch = Stopwatch.StartNew();
        scroller.ScrollToVerticalOffset(middle);
        Settle(window);
        ExpectMask(label + "-middle", window, scroller, true, true, stickyProfile, watch, evidenceDirectory, failures);
        Check(scroller.VerticalOffset > 0.5 && scroller.VerticalOffset < scroller.ScrollableHeight - 0.5,
            $"{label} 中段必须来自真实 offset，actual={scroller.VerticalOffset:0.##}/{scroller.ScrollableHeight:0.##}",
            failures);

        scroller.ScrollToVerticalOffset(scroller.ScrollableHeight);
        Settle(window);
        // 到底时下缘必须即时归零，不等 1.2 秒 reveal 定时器。
        var bottomMask = MaskGradient(scroller);
        Check(bottomMask is null || bottomMask.GradientStops.OrderBy(stop => stop.Offset).Last().Color.A == byte.MaxValue,
            $"{label} 到底后下缘渐隐未立即清除：{DescribeMask(scroller)}",
            failures);
        ExpectMask(label + "-bottom", window, scroller, true, false, stickyProfile, null, evidenceDirectory, failures);

        scroller.ScrollToVerticalOffset(middle);
        Settle(window);
        ExpectMask(label + "-before-contrast", window, scroller, true, true, stickyProfile, null, null, failures);
        using (ApplicationTheme.OverrideHighContrastForValidation(true))
        {
            Settle(window);
            Check(Presenter(scroller)?.OpacityMask is null,
                $"{label} 系统高对比必须立即清除半透明渐隐，actual={DescribeMask(scroller)}",
                failures);
            CaptureSurface(window, evidenceDirectory, $"shared-{label}-high-contrast.png");
        }
        Settle(window);
        ExpectMask(label + "-contrast-restored", window, scroller, true, true, stickyProfile, null, null, failures);
    }

    private static void VerifyNearBottom(
        string label,
        Window window,
        ScrollViewer scroller,
        FrameworkElement lastItem,
        bool contentBelow,
        ICollection<string> failures)
    {
        var originalOffset = scroller.VerticalOffset;
        try
        {
            scroller.ScrollToVerticalOffset(scroller.ScrollableHeight - 5);
            Settle(window);
            var presenter = Presenter(scroller) ?? throw new InvalidOperationException($"{label} 缺少实际滚动内容呈现器。");
            var remaining = scroller.ScrollableHeight - scroller.VerticalOffset;
            var bottom = Bounds(lastItem, presenter).Bottom;
            Check(Math.Abs(remaining - 5) <= 0.5 && lastItem.IsVisible && bottom > 0 &&
                  (contentBelow ? bottom > presenter.ActualHeight + 0.5 : bottom <= presenter.ActualHeight + 0.5),
                $"{label} 距底 5 DIP 场景不符：剩余={remaining:0.##}，末项底={bottom:0.##}，视口高={presenter.ActualHeight:0.##}。",
                failures);

            // 必须等到上缘渐隐出现，不能把滚动后短暂的无遮罩当作下缘已清除。
            ExpectMask(label + (contentBelow ? "-trailing-content" : "-trailing-blank"),
                window, scroller, true, contentBelow, false, null, null, failures);
        }
        finally
        {
            scroller.ScrollToVerticalOffset(originalOffset);
            Settle(window);
        }
    }

    private static void ExpectMask(
        string state,
        Window window,
        ScrollViewer scroller,
        bool above,
        bool below,
        bool stickyProfile,
        Stopwatch? delayWatch,
        string? evidenceDirectory,
        ICollection<string> failures)
    {
        var reached = WindowValidationInput.WaitUntil(window.Dispatcher, () =>
        {
            var mask = MaskGradient(scroller);
            if (mask is null)
            {
                return !above && !below;
            }

            var stops = mask.GradientStops.OrderBy(stop => stop.Offset).ToArray();
            return stops[0].Color.A < byte.MaxValue == above &&
                   stops[^1].Color.A < byte.MaxValue == below;
        }, 2200);
        delayWatch?.Stop();
        if (delayWatch is not null)
        {
            Check(reached && delayWatch.ElapsedMilliseconds >= 1050,
                $"{state} 新渐隐应在滚动后约 1.2 秒出现，actual={delayWatch.ElapsedMilliseconds}ms，reached={reached}",
                failures);
        }
        else
        {
            Check(reached, $"{state} 未等到期望边缘，actual={DescribeMask(scroller)}", failures);
        }

        var mask = MaskGradient(scroller);
        if (!reached || mask is null)
        {
            Check(!above && !below && Presenter(scroller)?.OpacityMask is null,
                $"{state} 无溢出边缘时不应挂遮罩，actual={DescribeMask(scroller)}", failures);
            return;
        }

        var stops = mask.GradientStops.OrderBy(stop => stop.Offset).ToArray();
        var height = mask.EndPoint.Y - mask.StartPoint.Y;
        // CanContentScroll=true 时 ScrollViewer.ViewportHeight 是逻辑项数；遮罩 DIP 必须对齐呈现器实际高度。
        var viewportDip = Presenter(scroller)?.ActualHeight ?? scroller.ViewportHeight;
        Check(mask.MappingMode == BrushMappingMode.Absolute && Math.Abs(height - viewportDip) <= 0.75,
            $"{state} 遮罩必须绑定实际 viewport DIP，actual height={height:0.##}，viewportDip={viewportDip:0.##}，logicalViewport={scroller.ViewportHeight:0.##}",
            failures);
        if (above)
        {
            var expectedAlpha = (byte)Math.Round(byte.MaxValue * (stickyProfile ? 0.4 : 0.18));
            Check(Math.Abs(stops[0].Color.A - expectedAlpha) <= 1,
                $"{state} 上缘 alpha 错误，actual={stops[0].Color.A}，expected={expectedAlpha}", failures);
            if (stickyProfile)
            {
                var edgeOffsets = stops.Where(stop => stop.Color.A == expectedAlpha)
                    .Select(stop => stop.Offset).OrderBy(offset => offset).ToArray();
                var coverDip = edgeOffsets.Length == 2 ? edgeOffsets[^1] * height : double.NaN;
                var composite = (Presenter(scroller)?.OpacityMask as DrawingBrush)?.Drawing as DrawingGroup;
                var opaqueGuard = composite?.Children.OfType<GeometryDrawing>().LastOrDefault();
                var guardRect = (opaqueGuard?.Geometry as RectangleGeometry)?.Rect;
                var guardOpaque = opaqueGuard?.Brush is SolidColorBrush guardBrush && guardBrush.Color == Colors.Black;
                Check(edgeOffsets.Length == 2 &&
                      stops.Any(stop => stop.Color.A == byte.MaxValue &&
                          Math.Abs((stop.Offset - edgeOffsets[^1]) * height - 18) <= 0.75) &&
                      guardOpaque && guardRect.HasValue && Math.Abs(guardRect.Value.Height - coverDip) <= 0.75,
                    $"{state} sticky 必须在日期条下沿起 18 DIP 渐隐，并以独立不透明护板覆盖日期条，" +
                    $"coverDip={coverDip:0.##}，guard={guardRect}，actual={DescribeMask(scroller)}", failures);
            }
            else
            {
                Check(stops.Any(stop => stop.Color.A == byte.MaxValue && Math.Abs(stop.Offset * height - 18) <= 0.75),
                    $"{state} 共享上缘应为 alpha 0.18 到 18 DIP 处全不透明，不得另加 22+28 挡板，actual={DescribeMask(scroller)}", failures);
            }
        }
        if (below)
        {
            const byte expectedAlpha = 26;
            Check(Math.Abs(stops[^1].Color.A - expectedAlpha) <= 1 &&
                  stops.Any(stop => stop.Color.A == byte.MaxValue && Math.Abs((1 - stop.Offset) * height - 18) <= 0.75),
                $"{state} 共享下缘应在 18 DIP 前全不透明、边缘 alpha 0.10，不得另加 22+28 挡板，actual={DescribeMask(scroller)}",
                failures);
        }
        if (evidenceDirectory is not null)
        {
            CaptureSurface(window, evidenceDirectory, $"shared-{state}.png");
        }
    }

    private static void CheckNoOverflow(string state, ScrollViewer scroller, ICollection<string> failures)
    {
        Check(scroller.ScrollableHeight <= 0.5 && scroller.ExtentHeight <= scroller.ViewportHeight + 0.5 &&
              scroller.VerticalOffset <= 0.5 && Presenter(scroller)?.OpacityMask is null,
            $"{state} 0 项/无溢出必须归零：offset={scroller.VerticalOffset:0.##}，viewport={scroller.ViewportHeight:0.##}，extent={scroller.ExtentHeight:0.##}，mask={DescribeMask(scroller)}",
            failures);
    }

    private static ScrollContentPresenter? Presenter(ScrollViewer scroller)
    {
        scroller.ApplyTemplate();
        return scroller.Template?.FindName("PART_ScrollContentPresenter", scroller) as ScrollContentPresenter;
    }

    private static LinearGradientBrush? MaskGradient(ScrollViewer scroller) =>
        MaskGradient(Presenter(scroller)?.OpacityMask);

    private static LinearGradientBrush? MaskGradient(Brush? brush)
    {
        if (brush is LinearGradientBrush gradient)
        {
            return gradient;
        }
        return brush is DrawingBrush { Drawing: DrawingGroup group }
            ? group.Children.OfType<GeometryDrawing>().Select(drawing => drawing.Brush).OfType<LinearGradientBrush>().FirstOrDefault()
            : null;
    }

    private static void CaptureSurface(Window window, string? directory, string fileName)
    {
        if (directory is null || window.Content is not FrameworkElement root)
        {
            return;
        }
        Save(Capture(root), directory, fileName);
    }

    private static void PrepareSecondary(Window window)
    {
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20_000;
        window.Top = -20_000;
        window.Opacity = 1;
        window.Topmost = false;
    }

    private static string[] CreateLongNotes(DesktopWorkspace workspace, FloatingWindow floating)
    {
        var ids = new List<string>();
        for (var index = 0; index < 16; index++)
        {
            var text = $"第 {index + 1:00} 张长便签：滚动时只允许正文在日期条下方渐隐，日期条上方的九 DIP 顶距、圆角缝与护板覆盖区不得漏出半行字。" +
                       "继续补充正文以形成多行真实像素，并在中段和底端核对日期印记仍然清晰。";
            var date = workspace.Snapshot.BeijingNow.Date.AddDays(16 - index);
            ApplyNoPump(workspace, new SaveNoteChange(null, text, date, false, [], []));
            ids.Add(workspace.Snapshot.Settings.Notes.Single(note => note.Text == text).Id);
        }

        WindowValidationInput.Pump(floating.Dispatcher);
        return ids.ToArray();
    }

    private static void VerifyStickyFrame(
        FloatingWindow floating,
        ScrollViewer scroller,
        string firstNoteId,
        double requestedOffset,
        string state,
        string? evidenceDirectory,
        ICollection<string> failures)
    {
        scroller.ScrollToVerticalOffset(requestedOffset);
        Settle(floating);
        Check(WindowValidationInput.WaitUntil(floating.Dispatcher, () => Presenter(scroller)?.OpacityMask is not null, 1800),
            $"{state} sticky 状态必须在滚动延迟结束后仍有实际上下文遮罩。",
            failures);
        Check(Math.Abs(scroller.VerticalOffset - requestedOffset) <= 0.5,
            $"{state} 必须到达真实滚动 offset={requestedOffset:0.##}，actual={scroller.VerticalOffset:0.##}，viewport={scroller.ViewportHeight:0.##}，extent={scroller.ExtentHeight:0.##}",
            failures);

        var rows = Required<StackPanel>(floating, "FloatingRows");
        var candidates = rows.Children.OfType<Border>()
            .Select(card => new
            {
                Card = card,
                Layout = card.Child as Grid,
                Stamp = card.Child is Grid grid
                    ? grid.Children.OfType<Border>().SingleOrDefault(FloatingWindow.IsNoteCardDateStamp)
                    : null
            })
            .Where(item => item.Layout is not null && item.Stamp?.RenderTransform is TranslateTransform { Y: > 0.5 })
            .ToArray();
        var target = candidates.FirstOrDefault(item =>
            item.Card.ActualHeight > scroller.ViewportHeight / 2 &&
            VisualDescendants<CheckBox>(item.Card).Any(box => string.Equals(box.Tag as string, firstNoteId, StringComparison.Ordinal)))
            ?? candidates.FirstOrDefault();
        Check(target is not null, $"{state} 未找到真实 sticky 日期条。", failures);
        if (target?.Layout is null || target.Stamp is null)
        {
            return;
        }

        var root = (FrameworkElement)floating.Content;
        var body = target.Layout.Children.OfType<StackPanel>().Single(panel => Grid.GetColumn(panel) == 1);
        var stampBounds = Bounds(target.Stamp, root);
        var cardBounds = Bounds(target.Card, root);
        var actual = Capture(root);
        Save(actual, evidenceDirectory, $"sticky-{state}.png");

        // 右端没有日期文字；这些内部像素必须等于不透明的 pastel 日期条，而不是祖先 OpacityMask 的合成色。
        var expectedStamp = (target.Stamp.Background as SolidColorBrush)?.Color ?? Colors.Transparent;
        foreach (var y in new[] { stampBounds.Top + 3, stampBounds.Top + 8, stampBounds.Top + 14 })
        {
            var pixel = ReadPixel(actual, root, new Point(stampBounds.Right - 20, y));
            Check(pixel.A == byte.MaxValue && ColorNear(pixel, expectedStamp, 4),
                $"{state} sticky 日期条被洗白：point=({stampBounds.Right - 20:0.##},{y:0.##})，actual={pixel}，expected={expectedStamp}，opacityMask={DescribeMask(scroller)}",
                failures);
        }

        // 负控制保持布局不变，只去掉正文墨水。护板覆盖区内两帧若有差异，就是残字穿透；区域延伸到日期条下沿外 2 DIP。
        var guardTop = Math.Max(0, cardBounds.Top);
        var guard = Rect.Intersect(
            new Rect(stampBounds.Left, guardTop, stampBounds.Width, Math.Max(0, stampBounds.Bottom + 2 - guardTop)),
            new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        var previousBodyOpacity = body.Opacity;
        body.Opacity = 0;
        Settle(floating);
        var withoutBodyInk = Capture(root);
        Save(withoutBodyInk, evidenceDirectory, $"sticky-{state}-without-body.png");
        body.Opacity = previousBodyOpacity;
        Settle(floating);
        var leakedPixels = CountDifferentPixels(actual, withoutBodyInk, root, guard, tolerance: 8);
        Check(guard.Width > 20 && guard.Height >= 18 && leakedPixels == 0,
            $"{state} sticky 护板区域漏出正文残字：guard={guard}，stamp={stampBounds}，card={cardBounds}，differentPixels={leakedPixels}，bounds={DescribeDifferentPixels(actual, withoutBodyInk, root, guard, 8)}",
            failures);

        var guards = target.Layout.Children.OfType<Border>()
            .Where(border => AutomationProperties.GetAutomationId(border) == "FloatingNoteDateStampGuard")
            .ToArray();
        Check(guards.Length == 1 &&
              !guards[0].IsHitTestVisible && !guards[0].Focusable,
            $"{state} 必须有同步位移、不可命中且不可聚焦的顶缘护板，actual={guards.Length}",
            failures);
        if (guards.Length == 1)
        {
            var guardBounds = Bounds(guards[0], root);
            // #350：日期条和正文都让出右侧 8 DIP，护板须覆盖整个列槽。
            var bodySlot = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(body);
            var columnBounds = target.Layout.TransformToAncestor(root).TransformBounds(bodySlot);
            Check(Math.Abs(guardBounds.Right - columnBounds.Right) <= 0.5,
                $"{state} sticky 护板右缘必须覆盖正文列留白且不侵入更多操作列：guard={guardBounds}，column={columnBounds}",
                failures);
            Check(Math.Abs(guardBounds.Top - (cardBounds.Top + target.Card.BorderThickness.Top)) <= 0.5 &&
                  guardBounds.Left <= stampBounds.Left + 0.5 && guardBounds.Right >= stampBounds.Right - 0.5 &&
                  guardBounds.Bottom >= stampBounds.Bottom + 1.5,
                $"{state} 护板未铺满正文列或覆盖不足：guard={guardBounds}，stamp={stampBounds}",
                failures);
        }
    }

    private static RenderTargetBitmap Capture(FrameworkElement root)
    {
        root.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(root);
        var bitmap = new RenderTargetBitmap(
            Math.Max(1, (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX)),
            Math.Max(1, (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY)),
            dpi.PixelsPerInchX,
            dpi.PixelsPerInchY,
            PixelFormats.Pbgra32);
        bitmap.Render(root);
        bitmap.Freeze();
        return bitmap;
    }

    private static Color ReadPixel(BitmapSource bitmap, FrameworkElement root, Point dipPoint)
    {
        var dpi = VisualTreeHelper.GetDpi(root);
        var x = Math.Clamp((int)Math.Round(dipPoint.X * dpi.DpiScaleX), 0, bitmap.PixelWidth - 1);
        var y = Math.Clamp((int)Math.Round(dipPoint.Y * dpi.DpiScaleY), 0, bitmap.PixelHeight - 1);
        var bytes = new byte[4];
        bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), bytes, 4, 0);
        return Color.FromArgb(bytes[3], bytes[2], bytes[1], bytes[0]);
    }

    private static int CountDifferentPixels(
        BitmapSource actual,
        BitmapSource reference,
        FrameworkElement root,
        Rect region,
        int tolerance)
    {
        if (region.IsEmpty || region.Width < 1 || region.Height < 1)
        {
            return 0;
        }

        var dpi = VisualTreeHelper.GetDpi(root);
        var left = Math.Clamp((int)Math.Floor(region.Left * dpi.DpiScaleX), 0, actual.PixelWidth - 1);
        var top = Math.Clamp((int)Math.Floor(region.Top * dpi.DpiScaleY), 0, actual.PixelHeight - 1);
        var right = Math.Clamp((int)Math.Ceiling(region.Right * dpi.DpiScaleX), left + 1, actual.PixelWidth);
        var bottom = Math.Clamp((int)Math.Ceiling(region.Bottom * dpi.DpiScaleY), top + 1, actual.PixelHeight);
        var width = right - left;
        var height = bottom - top;
        var stride = width * 4;
        var actualBytes = new byte[stride * height];
        var refBytes = new byte[stride * height];
        var pixelRect = new Int32Rect(left, top, width, height);
        actual.CopyPixels(pixelRect, actualBytes, stride, 0);
        reference.CopyPixels(pixelRect, refBytes, stride, 0);
        var count = 0;
        for (var i = 0; i < actualBytes.Length; i += 4)
        {
            if (Math.Abs(actualBytes[i] - refBytes[i]) > tolerance ||
                Math.Abs(actualBytes[i + 1] - refBytes[i + 1]) > tolerance ||
                Math.Abs(actualBytes[i + 2] - refBytes[i + 2]) > tolerance ||
                Math.Abs(actualBytes[i + 3] - refBytes[i + 3]) > tolerance)
            {
                count++;
            }
        }

        return count;
    }

    private static string DescribeDifferentPixels(
        BitmapSource actual,
        BitmapSource reference,
        FrameworkElement root,
        Rect region,
        int tolerance)
    {
        var dpi = VisualTreeHelper.GetDpi(root);
        var left = Math.Clamp((int)Math.Floor(region.Left * dpi.DpiScaleX), 0, actual.PixelWidth - 1);
        var top = Math.Clamp((int)Math.Floor(region.Top * dpi.DpiScaleY), 0, actual.PixelHeight - 1);
        var right = Math.Clamp((int)Math.Ceiling(region.Right * dpi.DpiScaleX), left + 1, actual.PixelWidth);
        var bottom = Math.Clamp((int)Math.Ceiling(region.Bottom * dpi.DpiScaleY), top + 1, actual.PixelHeight);
        var width = right - left;
        var height = bottom - top;
        var stride = width * 4;
        var actualBytes = new byte[stride * height];
        var refBytes = new byte[stride * height];
        var pixelRect = new Int32Rect(left, top, width, height);
        actual.CopyPixels(pixelRect, actualBytes, stride, 0);
        reference.CopyPixels(pixelRect, refBytes, stride, 0);
        var samples = new List<string>();
        for (var row = 0; row < height && samples.Count < 8; row++)
        for (var col = 0; col < width && samples.Count < 8; col++)
        {
            var idx = row * stride + col * 4;
            var before = Color.FromArgb(actualBytes[idx + 3], actualBytes[idx + 2], actualBytes[idx + 1], actualBytes[idx]);
            var after = Color.FromArgb(refBytes[idx + 3], refBytes[idx + 2], refBytes[idx + 1], refBytes[idx]);
            if (!ColorNear(before, after, tolerance))
            {
                samples.Add($"({(left + col) / dpi.DpiScaleX:0.##},{(top + row) / dpi.DpiScaleY:0.##}) {before}->{after}");
            }
        }

        return string.Join("；", samples);
    }

    private static bool ColorNear(Color actual, Color expected, int tolerance) =>
        Math.Abs(actual.A - expected.A) <= tolerance &&
        Math.Abs(actual.R - expected.R) <= tolerance &&
        Math.Abs(actual.G - expected.G) <= tolerance &&
        Math.Abs(actual.B - expected.B) <= tolerance;

    private static string DescribeMask(ScrollViewer scroller)
    {
        scroller.ApplyTemplate();
        return scroller.Template.FindName("PART_ScrollContentPresenter", scroller) is ScrollContentPresenter { OpacityMask: LinearGradientBrush mask }
            ? string.Join(",", mask.GradientStops.Select(stop => $"{stop.Offset:0.###}:{stop.Color.A}"))
            : "none";
    }

    private static void Save(BitmapSource bitmap, string? directory, string fileName)
    {
        if (directory is null)
        {
            return;
        }

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new FileStream(Path.Combine(directory, fileName), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        encoder.Save(stream);
    }

    private static string? CreateEvidenceDirectory(string suffix)
    {
        if (!ValidationReport.ShouldCaptureAuxiliaryEvidence())
        {
            return null;
        }

        var sourceRoot = Environment.GetEnvironmentVariable("MINMIN_COUNTDOWN_VISUAL_SOURCE_ROOT");
        if (string.IsNullOrWhiteSpace(sourceRoot) || !Directory.Exists(sourceRoot))
        {
            return null;
        }

        var directory = Path.Combine(
            Path.GetFullPath(sourceRoot),
            "logs",
            "ui-captures",
            $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfff}-p{Environment.ProcessId}-issue365-scroll-context-{suffix}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void Settle(Window window)
    {
        for (var pass = 0; pass < 3; pass++)
        {
            WindowValidationInput.Pump(window.Dispatcher);
            window.UpdateLayout();
        }
    }

    private static T Required<T>(FrameworkElement host, string name) where T : FrameworkElement =>
        host.FindName(name) as T ?? throw new InvalidOperationException($"找不到 {name}。");

    private static void Check(bool condition, string message, ICollection<string> failures)
    {
        if (!condition)
        {
            failures.Add(message);
        }
    }
}
