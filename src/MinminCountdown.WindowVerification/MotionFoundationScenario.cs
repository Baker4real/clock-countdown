using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using MinminCountdown.Core;
using MinminCountdown.WindowVerification;
using WpfPath = System.Windows.Shapes.Path;

namespace MinminCountdown;

// #361：工具 harness 证明原语帧行为；这里证明双窗与专用模板确实调用这些原语。
internal static class MotionFoundationScenario
{
    internal const string FactName = "WorkspaceAndDedicatedCheckboxMotionWired";
    internal const string FactMeaning =
        "管理窗口与悬浮窗指针切页真实 Rendering 中间帧为 Opacity 0.35→1 配同向 4 DIP 微滑，Ctrl+1、页签 Space 与程序切换首帧即时；" +
        "真实 MainTopmostCheck/MainNoteCompletionCheck 模板仅指针勾选产生 0.65→1 对勾中间帧，取消、Space 与程序刷新首帧无时钟（#361）";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Single(
            FactName,
            FactMeaning,
            theme => (Run(theme), FactMeaning),
            weightMs: 3500,
            profile: FactCostProfile.TimingSensitive)
    ];

    internal static bool Run(ApplicationTheme theme)
    {
        try
        {
            return DualWindowValidationFixture.Run("motion-foundation", fixture =>
            {
                using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
                {
                    theme.Apply();
                    var note = fixture.Workspace.Apply(new SaveNoteChange(
                        null,
                        "动效接线便签",
                        fixture.Workspace.Snapshot.BeijingNow.Date,
                        false,
                        Array.Empty<string>(),
                        Array.Empty<ReminderRule>()));
                    Require(note.Succeeded, "无法建立动效接线便签夹具。");
                    fixture.ShowWindows();
                    VerifyWorkspaceEntries(fixture);
                    VerifyDedicatedCheckBoxTemplates(fixture);
                    fixture.Floating.ShowWorkspace(WorkspaceKind.Notes);
                    VerifyNoteCompletions(fixture, pointer: false);
                }
                foreach (var enabled in new[] { false, true })
                {
                    using var preference = ApplicationTheme.OverrideAnimationPreferenceForValidation(enabled);
                    theme.Apply();
                    VerifyNoteCompletions(fixture, pointer: true);
                }
                return true;
            });
        }
        finally
        {
            theme.Apply();
        }
    }

    private static void VerifyWorkspaceEntries(DualWindowValidationFixture fixture)
    {
        var main = fixture.Main;
        var notesPage = (FrameworkElement)main.FindName("NotesWorkspace");
        PointerClick((ButtonBase)main.FindName("NotesTab"));
        RequireIntermediate(notesPage, expectedFromX: 4, "管理窗口指针切入便签页");

        main.Activate();
        var countdownPage = (FrameworkElement)main.FindName("CountdownWorkspace");
        WindowValidationInput.RaisePreviewKey(main, Key.D1, ModifierKeys.Control);
        RequireImmediateNextFrame(countdownPage, "管理窗口 Ctrl+1 中断切页");
        var notesTab = (ButtonBase)main.FindName("NotesTab");
        Keyboard.Focus(notesTab);
        WindowValidationInput.RaisePreviewKey(notesTab, Key.Space);
        WindowValidationInput.RaiseKey(notesTab, Key.Space);
        RequireImmediateNextFrame(notesPage, "管理窗口页签 Space 切页");

        var floating = fixture.Floating;
        var floatingBody = (FrameworkElement)floating.FindName("FloatingBodyScroller");
        PointerClick((ButtonBase)floating.FindName("FloatingNotesButton"));
        RequireIntermediate(floatingBody, expectedFromX: 4, "悬浮窗指针切入便签页");
        floating.ShowWorkspace(WorkspaceKind.Countdowns);
        RequireImmediateNextFrame(floatingBody, "悬浮窗程序切换中断切页");
    }

    private static void VerifyDedicatedCheckBoxTemplates(DualWindowValidationFixture fixture)
    {
        var projection = (FrameworkElement)fixture.Main.FindName("MainContentProjection");
        var topmostStyle = (Style)projection.FindResource("MainTopmostCheck");
        var noteStyle = (Style)projection.FindResource("MainNoteCompletionCheck");
        var topmost = new CheckBox { Style = topmostStyle, Content = "窗口置顶" };
        var completion = new CheckBox { Style = noteStyle, Width = 28, Height = 28 };
        var probe = new Window
        {
            Title = "Motion foundation dedicated checkbox templates",
            Width = 320,
            Height = 160,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20_000,
            Top = -20_000,
            Opacity = 0,
            Content = new StackPanel { Children = { topmost, completion } }
        };
        try
        {
            probe.Show();
            WindowValidationInput.Pump(probe.Dispatcher);
            VerifyCheckBox(probe, topmost, "MainTopmostCheck");
            VerifyCheckBox(probe, completion, "MainNoteCompletionCheck");
        }
        finally
        {
            probe.Close();
            WindowValidationInput.Pump(probe.Dispatcher);
        }
    }

    private static void VerifyCheckBox(Window probe, CheckBox check, string label)
    {
        check.ApplyTemplate();
        var tick = (System.Windows.Shapes.Path)check.Template.FindName("Tick", check);
        PointerToggle(check);
        var sampled = WindowValidationInput.PumpRenderedFrames(probe.Dispatcher, 300, () =>
        {
            var scale = Scale(tick);
            return check.IsChecked == true && scale is not null &&
                scale.ScaleX > 0.65 && scale.ScaleX < 1 &&
                scale.ScaleY > 0.65 && scale.ScaleY < 1 &&
                scale.HasAnimatedProperties;
        });
        Require(sampled.Completed, label + "：指针勾选没有真实 0.65→1 对勾中间帧。");

        PointerToggle(check);
        RequireImmediateTickNextFrame(probe, check, tick, expectedChecked: false, label + " 指针取消");
        probe.Activate();
        Keyboard.Focus(check);
        WindowValidationInput.RaisePreviewKey(check, Key.Space);
        WindowValidationInput.RaiseKey(check, Key.Space);
        RequireImmediateTickNextFrame(probe, check, tick, expectedChecked: true, label + " 键盘 Space");
        check.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
        RequireImmediateTickNextFrame(probe, check, tick, expectedChecked: false, label + " 程序刷新");
    }

    // #354：真实完成会同步重建列表。指针中间帧必须来自离场层原勾选位置，已脱树的模板不算。
    private static void VerifyNoteCompletions(DualWindowValidationFixture fixture, bool pointer)
    {
        var noteId = fixture.Workspace.Snapshot.Settings.Notes.Single().Id;
        var enabled = ApplicationTheme.ClientAreaAnimationEnabled;
        var missing = new List<string>();
        foreach (var surface in new[] { WorkspaceUndoSurface.Main, WorkspaceUndoSurface.Floating })
        {
            var main = surface == WorkspaceUndoSurface.Main;
            Window window = main ? fixture.Main : fixture.Floating;
            var viewport = main ? fixture.Main.NotesListRegion : fixture.Floating.FloatingBodyScroller;
            var label = (main ? "管理窗" : "悬浮窗") + (!pointer ? " Space" : enabled ? "指针" : "关闭动画指针");
            window.Activate();
            WindowValidationInput.Pump(window.Dispatcher);
            var check = WindowScenarioAccess.VisualDescendants<CheckBox>(viewport)
                .Single(box => box.Tag as string == noteId && box.IsVisible);
            check.BringIntoView();
            Keyboard.Focus(check);
            WindowValidationInput.Pump(window.Dispatcher);
            var slot = check.TransformToAncestor(viewport).TransformBounds(new Rect(check.RenderSize));
            var original = (WpfPath)check.Template.FindName("Tick", check);
            var checkmark = original.Data;
            if (pointer) PointerToggle(check);
            else
            {
                WindowValidationInput.RaisePreviewKey(check, Key.Space);
                WindowValidationInput.RaiseKey(check, Key.Space);
            }

            // 首次泵帧前即应完成事务和落盘；不能靠延迟提交保住旧行。
            Require(fixture.Workspace.Snapshot.Settings.Notes.Single().IsCompleted &&
                new SettingsStore().Load(fixture.SettingsPath).Settings.Notes.Single().IsCompleted,
                label + "：便签完成没有在输入返回前提交并写盘。");
            var sampled = WindowValidationInput.PumpRenderedFrames(window.Dispatcher, 300, () =>
            {
                var exit = AdornerLayer.GetAdornerLayer(viewport)?.GetAdorners(viewport)?
                    .OfType<NoteCompletionExit>().SingleOrDefault();
                var tick = exit is null ? null : WindowScenarioAccess.VisualDescendants<WpfPath>(exit)
                    .SingleOrDefault(path => ReferenceEquals(path.Data, checkmark));
                if (!pointer || !enabled)
                {
                    Require((enabled || exit is null) && AtRest(original) && (tick is null || AtRest(tick)),
                        label + "：完成首帧仍有对勾缩放或活动时钟。");
                    return true;
                }

                if (exit is not { IsVisible: true, Opacity: > 0 } ||
                    tick is not { IsVisible: true, Opacity: > 0, ActualWidth: > 0, ActualHeight: > 0, Stroke: { Opacity: > 0 } } ||
                    tick.RenderTransformOrigin != new Point(0.5, 0.5) ||
                    Scale(tick) is not { HasAnimatedProperties: true, ScaleX: > 0.65 and < 1, ScaleY: > 0.65 and < 1 })
                    return false;
                var bounds = tick.TransformToAncestor(exit).TransformBounds(new Rect(tick.RenderSize));
                return slot.Contains(bounds) && new Rect(exit.RenderSize).Contains(bounds);
            });
            if (!sampled.Completed) missing.Add(label);
            Require(fixture.Workspace.Undo(surface).Succeeded, label + "：无法撤销完成以复原夹具。");
        }
        Require(missing.Count == 0, string.Join("、", missing) + (pointer && enabled
            ? "：便签提交后原勾选位置没有可见的 0.65→1 对勾中间帧。"
            : "：未取得便签完成首帧。"));

        static bool AtRest(WpfPath path) => Scale(path) is null or { ScaleX: 1, ScaleY: 1, HasAnimatedProperties: false };
    }

    private static void RequireIntermediate(FrameworkElement entering, double expectedFromX, string label)
    {
        var sampled = WindowValidationInput.PumpRenderedFrames(entering.Dispatcher, 300, () =>
        {
            var move = Translation(entering);
            return entering.Opacity > 0.35 && entering.Opacity < 1 &&
                move is not null && move.HasAnimatedProperties &&
                (expectedFromX > 0
                    ? move.X > 0 && move.X < expectedFromX
                    : move.X < 0 && move.X > expectedFromX);
        });
        Require(sampled.Completed, label + "：没有取得 110ms Opacity/4 DIP 真实中间帧。");
    }

    private static void RequireImmediateNextFrame(FrameworkElement entering, string label)
    {
        var immediate = false;
        var sampled = WindowValidationInput.PumpRenderedFrames(entering.Dispatcher, 300, () =>
        {
            var move = Translation(entering);
            immediate = entering.Opacity == 1 && move is not null && move.X == 0 &&
                !entering.HasAnimatedProperties && !move.HasAnimatedProperties;
            return true;
        });
        Require(sampled.Completed && immediate, label + "：首个真实帧仍有活动切页时钟或未到终态。");
    }

    private static void RequireImmediateTickNextFrame(
        Window probe,
        CheckBox check,
        System.Windows.Shapes.Path tick,
        bool expectedChecked,
        string label)
    {
        var immediate = false;
        var sampled = WindowValidationInput.PumpRenderedFrames(probe.Dispatcher, 300, () =>
        {
            var scale = Scale(tick);
            immediate = check.IsChecked == expectedChecked && scale is not null &&
                scale.ScaleX == 1 && scale.ScaleY == 1 && !scale.HasAnimatedProperties;
            return true;
        });
        Require(sampled.Completed && immediate, label + "：首个真实帧仍有对勾时钟或未到终态。");
    }

    private static void PointerClick(ButtonBase button)
    {
        button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent
        });
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static void PointerToggle(CheckBox check)
    {
        // 释放后由调用方先核对同步提交，再观察第一个 Rendering 帧。
        Require(WindowValidationInput.ClickForFocusValidation(check, pumpAfterRelease: false),
            "复选框未处理真实指针按下、获焦与释放。");
    }

    private static TranslateTransform? Translation(FrameworkElement element) =>
        element.RenderTransform is TranslateTransform direct
            ? direct
            : element.RenderTransform is TransformGroup group
                ? group.Children.OfType<TranslateTransform>().LastOrDefault()
                : null;

    private static ScaleTransform? Scale(FrameworkElement element) =>
        element.RenderTransform is ScaleTransform direct
            ? direct
            : element.RenderTransform is TransformGroup group
                ? group.Children.OfType<ScaleTransform>().LastOrDefault()
                : null;

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
