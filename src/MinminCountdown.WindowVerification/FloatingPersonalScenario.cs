using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

internal static partial class FloatingDuskScenario
{
    // #386 复用日历旅程已加载的 2030 年。7 月 20 日是夹具指定的补班日，下一周六才休息。
    private static void VerifyPersonalCountdowns(DualWindowValidationFixture fixture, JourneyClock clock, string folder)
    {
        var workspace = fixture.Workspace;
        var window = fixture.Floating;
        var saved = workspace.Snapshot;
        var original = saved.Settings.Countdowns.Single();
        var preferences = saved.Settings.Preferences;
        var focus = Keyboard.FocusedElement;
        var offset = window.FloatingBodyScroller.VerticalOffset;
        var saturday = Start.AddDays(10).AddHours(9);
        var tag = workspace.Apply(new CreateTagChange("生活", null)).CreatedTag
            ?? throw new InvalidOperationException("普通目标夹具无法创建标签");
        void Save(DesktopWorkspaceChange change) => Apply(workspace, change, window.Dispatcher);
        void At(DateTimeOffset now)
        {
            clock.UtcNow = now;
            window.UpdateTime(now);
            window.UpdateLayout();
        }

        try
        {
            Require(fixture.Calendar.StateFor(saturday) == "Ready" &&
                fixture.Calendar.GetWorkdayEndUtc(saturday.AddSeconds(-1), preferences) is null &&
                !fixture.Calendar.IsWorkdayComplete(saturday, preferences), "7 月 27 日未加载休息日事实");
            At(saturday.AddSeconds(-1));
            Save(new DeleteCountdownChange(original.Id));
            VerifyPersonalEmpty(window, folder, constrained: false);

            At(Now);
            Save(new SaveCountdownChange("exhibition", "插画展闭幕", Now.AddDays(9).AddHours(1).AddMinutes(28).AddSeconds(36), [tag.Id]));
            Save(new SaveCountdownChange("beach", "周末去看海", Now.AddDays(1).AddHours(16).AddMinutes(28).AddSeconds(36), [tag.Id]));
            Save(new SaveCountdownChange("camera", "取相机", Now.AddHours(1), []));
            Require(PersonalRows(window).FirstOrDefault().Name?.StartsWith("主要倒计时 距离下班，", StringComparison.Ordinal) == true,
                "筛选前缺工作日主项");
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with { SelectedTagIds = [tag.Id] });
            window.SettleScrollContextForValidation();
            // 16:31:24 工作日车位与静止位置只差 0.25 DIP，工时中点则差 32 DIP。
            At(Start.AddMinutes(270));
            VerifyTram(window, folder, "personal-filtered-no-progress", 206);
            At(Now);
            VerifyTram(window, folder, "03-filtered", 206);
            Require(window.FloatingFilterSummaryClearButton.IsVisible &&
                window.FloatingFilterSummaryText.Text == "生活" &&
                window.FloatingFilterClearSuffix.Text == " · 清除筛选" &&
                !window.CoastSignature.IsVisible &&
                !Bounds(window.FloatingFilterSummaryClearButton, window.TaskWrap)
                    .IntersectsWith(Bounds(window.FloatingIncome, window.TaskWrap)),
                "稿 03 筛选匹配态缺少可见「生活 · 清除筛选」入口或与底栏收入重叠");
            ValidationReport.MeasureClockContrast(window.TaskWrap, [window.FloatingFilterSummaryText, window.FloatingFilterClearSuffix]);
            VerifyPersonalOrder(window, "周末去看海", "插画展闭幕");
            var reading = VerifyPersonalReading(window, "7 月 19 日 09:00", "1 天 16 小时 28 分钟 36 秒", "1 天 16 时 28 分 36 秒", 46);
            VerifyPersonalClipping(window, folder, reading);

            var notes = DesktopWorkspaceFilter.Empty with
            {
                MatchMode = TagMatchMode.All, NoteStatus = NoteStatusFilter.Completed, NoteSearch = "保留搜索", NoteDate = "2030-07-17"
            };
            workspace.ApplyFilter(notes with { SelectedTagIds = [tag.Id], CountdownStatus = CountdownStatusFilter.Expired });
            window.SettleScrollContextForValidation();
            VerifyPersonalEmpty(window, folder, constrained: true);
            Require(workspace.Snapshot.Filter == notes, "清除后仍有倒计时约束或丢失便签条件、标签匹配模式");
            VerifyPersonalOrder(window, "取相机", "周末去看海", "插画展闭幕");

            At(saturday.AddSeconds(-1));
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
            Save(new SaveCountdownChange("tide", "周日观潮", saturday.AddDays(1), []));
            Save(new SaveCountdownChange("departure", "出发", saturday, []));
            VerifyPersonalOrder(window, "出发", "周日观潮");
            VerifyPersonalReading(window, "7 月 27 日 18:00", "0 天 00 小时 00 分钟 01 秒", "00 时 00 分 01 秒", 62);
            VerifyPersonalHandoff(window, folder, () => At(saturday));
            VerifyPersonalPrecision(window, folder, saturday, preferences, Save, At);
            VerifyPersonalList(window, folder, saturday, Save, At);
        }
        finally
        {
            window.ScrollBodyForValidation(offset);
            clock.UtcNow = saved.UtcNow;
            foreach (var record in workspace.Snapshot.Settings.Countdowns.Where(row => row.Id != original.Id))
                Save(new DeleteCountdownChange(record.Id));
            Save(new DeleteTagChange(tag.Id));
            Save(new SaveCountdownChange(original.Id, original.Name, original.TargetUtc, original.TagIds, original.ReminderRules));
            Save(new SavePreferencesChange(preferences.DisplayPrecision, preferences.MonthlySalary, preferences.WorkStart, preferences.WorkEnd));
            workspace.ApplyFilter(saved.Filter);
            At(saved.UtcNow);
            if (focus is DependencyObject target) Window.GetWindow(target)?.Activate();
            if (focus is null) Keyboard.ClearFocus();
            else Keyboard.Focus(focus);
            window.ScrollBodyForValidation(offset);
            Require(workspace.Snapshot.Filter == saved.Filter && workspace.Snapshot.Settings.Countdowns.Single().Id == original.Id &&
                workspace.Snapshot.Settings.Preferences == preferences && Keyboard.FocusedElement == focus &&
                window.FloatingBodyScroller.VerticalOffset == offset, "未还原日历场景的筛选、读数偏好、焦点或偏移");
        }
    }

    private static void VerifyPersonalEmpty(FloatingWindow window, string folder, bool constrained)
    {
        var label = constrained ? "没有匹配的倒计时。" : "没有未到期的倒计时。";
        var text = VisualDescendants<TextBlock>(window.FloatingRows).Single(t => t.IsVisible && t.Text == label);
        var clear = VisualDescendants<Button>(window).SingleOrDefault(b => b.IsVisible && AutomationProperties.GetName(b) == "清除倒计时筛选");
        Require(window.FloatingCountdownCount == 0 && PersonalRows(window).Length == 0 &&
            !VisualDescendants<Grid>(window.TaskWrap).Any(g => g.IsVisible && Equals(g.Tag, FloatingWindow.RemainingBlocksTag)) &&
            (clear != null) == constrained, $"{label} 仍有读数或清除动作不符");
        CaptureEvidence(window.TaskWrap, folder, constrained ? "personal-no-match" : "personal-empty");
        ValidationReport.MeasureClockContrast(window.TaskWrap, [text]);
        if (clear != null)
        {
            window.Activate();
            Click(window, clear);
            window.UpdateLayout();
        }
    }

    private static void VerifyPersonalHandoff(FloatingWindow window, string folder, Action expire)
    {
        // 两拍均为全景且光照已到暮色端点。只比较列车和站房所在带，避开会变化的读数和列表。
        static byte[] Station(BitmapSource frame)
        {
            var band = new Int32Rect(195, 205, 310, 78);
            var pixels = new byte[band.Width * band.Height * 4];
            frame.CopyPixels(band, pixels, band.Width * 4, 0);
            return pixels;
        }
        using var theme = new ApplicationTheme(Application.Current.Resources);
        try
        {
            using var motion = ApplicationTheme.OverrideAnimationPreferenceForValidation(true);
            theme.Apply();
            var before = Station(VerifyTram(window, folder, "personal-before", 206));
            var watch = Stopwatch.StartNew();
            expire();
            VerifyPersonalOrder(window, "周日观潮");
            var sample = WindowValidationInput.PumpRenderedFrames(window.Dispatcher, 500, () =>
            {
                Require(!window.DuskTram.HasAnimatedProperties && !window.DuskStation.HasAnimatedProperties &&
                    !window.DuskTram.RenderTransform.HasAnimatedProperties, "普通目标接棒触发了列车或站房动画");
                return watch.ElapsedMilliseconds >= 60;
            });
            Require(sample.Completed && watch.ElapsedMilliseconds < 200, $"普通接棒中间帧采样超时 {watch.ElapsedMilliseconds} ms");
            Require(before.SequenceEqual(Station(VerifyTram(window, folder, "personal-handoff", 206))), "休息日到期改变了列车或站房像素");
        }
        finally { theme.Apply(); }
    }
}
