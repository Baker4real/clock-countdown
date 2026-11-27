using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MinminCountdown.Core;

namespace MinminCountdown;

// #361：工具 harness 证明原语帧行为；这里证明双窗与专用模板确实调用这些原语。
internal static class MotionFoundationScenario
{
    internal static bool Run(ApplicationTheme theme)
    {
        try
        {
            using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
            {
                theme.Apply();
                return DualWindowValidationFixture.Run("motion-foundation", fixture =>
                {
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
                    return true;
                });
            }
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
        check.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent
        });
        typeof(ToggleButton).GetMethod("OnToggle", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(check, null);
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
