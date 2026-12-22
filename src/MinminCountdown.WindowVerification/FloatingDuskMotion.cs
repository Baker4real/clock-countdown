using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

internal static partial class FloatingDuskScenario
{
    private static void VerifySwitching(FloatingWindow window, string folder, ApplicationTheme theme)
    {
        var root = window.TaskWrap;
        var tab = window.FloatingCountdownsButton;
        var notes = window.FloatingNotesButton;
        var pill = window.CoastIndicator;
        var body = window.FloatingBodyScroller;
        var translate = (TranslateTransform)pill.RenderTransform;
        TranslateTransform Slide() => body.RenderTransform is TranslateTransform move ? move :
            ((TransformGroup)body.RenderTransform).Children.OfType<TranslateTransform>().Last();

        bool AtRest(ToggleButton target)
        {
            var slot = Bounds(target, root);
            var bounds = Bounds(pill, root);
            var center = new Point(slot.Left + slot.Width / 2, slot.Top + slot.Height / 2);
            return tab.IsChecked == (target == tab) && notes.IsChecked == (target == notes) &&
                window.FloatingNotesCommandArea.IsVisible == (target == notes) &&
                bounds.Contains(center) && Math.Abs(bounds.Left + bounds.Width / 2 - center.X) <= 1 &&
                Math.Abs(bounds.Top + bounds.Height / 2 - center.Y) <= 1 && Math.Abs(bounds.Height - slot.Height + 4) <= 1 &&
                Math.Abs(bounds.Width - slot.Width + 4) <= 1 && !translate.HasAnimatedProperties && !pill.HasAnimatedProperties &&
                body.Opacity == 1 && !body.HasAnimatedProperties && Slide().X == 0 && !Slide().HasAnimatedProperties;
        }

        void Immediate(ToggleButton target, string name)
        {
            var final = false;
            var sample = WindowValidationInput.PumpRenderedFrames(window.Dispatcher, 500, () =>
            {
                final = AtRest(target);
                return true;
            });
            Require(sample.Completed && final, $"{name} 首帧未到位或仍有活动时钟");
            var frame = Capture(root, folder, name);
            if (target == tab) VerifySelection(window, frame, false);
        }

        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(true))
        {
            theme.Apply();
            window.UpdateLayout();
            Require(((Duration)window.FindResource("MotionIndicatorDuration")).TimeSpan.TotalMilliseconds == 160 &&
                ((Duration)window.FindResource("MotionWorkspaceEnterDuration")).TimeSpan.TotalMilliseconds == 110, "切页时长错误");
            var start = translate.X;
            Click(window, notes, pump: false);
            var sample = WindowValidationInput.PumpRenderedFrames(window.Dispatcher, 500, () =>
                translate.HasAnimatedProperties && translate.X > start && translate.X < Bounds(notes, window.FloatingHeaderGrid).Left + 2 &&
                body.Opacity is > .35 and < 1 && Slide() is { X: > 0 and < 4, HasAnimatedProperties: true });
            Require(sample.Completed, "未取得指针切页胶囊和内容的同步中间帧");
            var mid = $"indicator=160ms content=110ms elapsed={sample.ElapsedMilliseconds:F2} x={translate.X:F3} width={pill.Width:F3} opacity={body.Opacity:F4} slide={Slide().X:F3}";
            CaptureEvidence(root, folder, "pointer");
            File.WriteAllText(Path.Combine(folder, "motion.txt"), mid);
            Require(WindowValidationInput.WaitUntil(window.Dispatcher, () => AtRest(notes), 1000) &&
                VisualDescendants<TextBlock>(window.FloatingRows).Any(t => t.IsVisible && t.Text == "还没有待办便签。"), "切页终态与正文不一致");
            CaptureEvidence(root, folder, "notes");
            Keyboard.Focus(tab);
            WindowValidationInput.RaisePreviewKey(tab, Key.Space);
            WindowValidationInput.RaiseKey(tab, Key.Space);
            Immediate(tab, "keyboard");

            Click(window, notes, pump: false);
            Require(WindowValidationInput.PumpRenderedFrames(window.Dispatcher, 500, () =>
                translate.X > start && translate.HasAnimatedProperties && body.Opacity is > .35 and < 1).Completed, "没有可中断的切页帧");
            Keyboard.Focus(tab);
            WindowValidationInput.RaisePreviewKey(tab, Key.Space);
            WindowValidationInput.RaiseKey(tab, Key.Space);
            Immediate(tab, "interrupted");
        }
        using (ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
        {
            theme.Apply();
            Click(window, notes, pump: false);
            Immediate(notes, "reduced-notes");
            var originalY = translate.Y;
            try
            {
                translate.Y += 3;
                ExpectFailure(folder, "indicator-y", "垂直错位", () => Require(AtRest(notes), "胶囊垂直错位"));
            }
            finally { translate.Y = originalY; }
            Click(window, tab, pump: false);
            Immediate(tab, "reduced-workday");
        }
        theme.Apply();
    }
}
