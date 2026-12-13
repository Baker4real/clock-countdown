using System.IO;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

internal static partial class FloatingDuskScenario
{
    private sealed class JourneyClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = Start;
    }

    private static void VerifyCalendarJourney(string folder)
    {
        var clock = new JourneyClock();
        DualWindowValidationFixture.Run("floating-dusk-calendar", fixture =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            var workspace = fixture.Workspace;
            var january = new DateTimeOffset(2031, 1, 1, 0, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime();
            Apply(workspace, new SavePreferencesChange("Second", 4910.04m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), dispatcher);
            Apply(workspace, new SaveCountdownChange(null, "海边散步", january.AddDays(8), []), dispatcher);
            fixture.ShowWindows();
            var window = fixture.Floating;

            void At(DateTimeOffset time)
            {
                clock.UtcNow = time;
                window.UpdateTime(time);
                window.UpdateLayout();
            }

            void Refresh(string state)
            {
                var load = fixture.Calendar.RefreshAsync(clock.UtcNow, CancellationToken.None);
                Require(WindowValidationInput.WaitUntil(dispatcher, () => load.IsCompletedSuccessfully, 5000) &&
                    fixture.Calendar.State == state, $"日历未进入 {state}");
                window.UpdateLayout();
            }

            void Check(string name, double x, string? system = null, string? status = null)
            {
                VerifyTram(window, folder, name, x);
                var rows = window.FloatingRows;
                var labels = VisualDescendants<TextBlock>(rows).Where(t => t.IsVisible).ToArray();
                var primary = (Border)rows.Children[0];
                var income = window.FloatingIncome;
                Require(labels.Any(t => t.Text == "海边散步") && rows.Children.Count == (system == null ? 1 : 2) &&
                    labels.Count(t => t.Text is "距离下班" or "下班啦") == (system == null ? 0 : 1) &&
                    (system == null ? AutomationProperties.GetName(primary.Child).StartsWith("主要倒计时 海边散步，", StringComparison.Ordinal) :
                        VisualDescendants<TextBlock>(primary).Any(t => t.Text == system && t.IsVisible)), $"{name} 个人目标或工作项不符");
                if (status != null)
                {
                    Require(income.IsVisible && !income.IsInvokable && !income.Focusable && income.Text == status &&
                        AutomationProperties.GetName(income) == status && !labels.Any(t => t.Text.Contains('¥')),
                        $"{name} 应只说明日历状态，实为 {income.Text}");
                    ValidationReport.MeasureClockContrast(window.TaskWrap, [income]);
                }
                File.AppendAllText(Path.Combine(folder, "calendar.txt"), $"{name} {clock.UtcNow:O} {system ?? "个人目标"} {income.Text}{Environment.NewLine}");
            }

            Check("loading", 206, status: "节假日日历正在加载");
            var calendar = FloatingIssue366CountdownScenario.BuildWeekdayCalendarJson(2030)
                .Replace("2030-07-18\",\"is_workday\":true", "2030-07-18\",\"is_workday\":false", StringComparison.Ordinal)
                .Replace("2030-07-20\",\"is_workday\":false", "2030-07-20\",\"is_workday\":true", StringComparison.Ordinal);
            fixture.WriteTemporaryFile("holiday-cache/2030.json", calendar);
            Refresh("Ready");
            Check("loaded", 126, "距离下班");
            VerifyPersonalCountdowns(fixture, clock, folder);
            At(Start.AddDays(1));
            Check("weekday-off", 206);
            At(Start.AddDays(1).AddHours(10));
            Check("weekday-off-evening", 206);
            At(Start.AddDays(3).AddMinutes(270));
            Check("makeup-saturday", 174, "距离下班");
            foreach (var (name, filter) in new[]
            {
                ("search", DesktopWorkspaceFilter.Empty with { NoteSearch = "海" }),
                ("status", DesktopWorkspaceFilter.Empty with { NoteStatus = NoteStatusFilter.Active }),
                ("date", DesktopWorkspaceFilter.Empty with { NoteDate = "2030-07-20" })
            })
            {
                workspace.ApplyFilter(filter);
                At(Start.AddDays(3));
                Check(name, 206);
                At(Start.AddDays(3).AddHours(10));
                Check(name + "-evening", 206);
            }
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty);
            At(january.AddSeconds(-1));
            Check("year-end", 222, "下班啦");
            At(january);
            Check("uncovered-year", 206, status: FloatingBottomStatus.CalendarUnavailableText);
            Refresh("Unavailable");
            Check("offline", 206, status: FloatingBottomStatus.CalendarUnavailableText);
            fixture.WriteTemporaryFile("holiday-cache/2031.json", FloatingIssue366CountdownScenario.BuildWeekdayCalendarJson(2031));
            At(january.AddHours(13.5));
            Refresh("Ready");
            Check("year-restored", 174, "距离下班");
            Require(window.FloatingIncome.IsInvokable && window.IncomeText.StartsWith("今日已赚 ¥", StringComparison.Ordinal), "日历恢复后未恢复收入");
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with { NoteSearch = "海" });
            Apply(workspace, new SaveCountdownChange(null, "清晨赶海", january.AddDays(9), []), dispatcher);
            Apply(workspace, new SaveCountdownChange(null, "回程", january.AddDays(10), []), dispatcher);
            VerifyCompactHeader(window, folder, false);
            return true;
        }, store: new SettingsStore(clock: clock));
    }
}
