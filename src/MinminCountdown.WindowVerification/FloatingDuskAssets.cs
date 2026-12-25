using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

internal static partial class FloatingDuskScenario
{
    private static readonly string[] Parts = ["bay", "tram", "cinnamoroll", "mymelody", "kuromi", "petals"];

    private static void VerifyFallbacks(string folder)
    {
        var context = MonitorGeometryValidation.EnterPerMonitorV2ThreadDpiContextForValidation();
        Require(context != IntPtr.Zero, "未进入 PerMonitorV2");
        try
        {
            foreach (var allMissing in new[] { false, true })
            {
                DualWindowValidationFixture.Run("floating-dusk-missing", fixture =>
                {
                    var dispatcher = Dispatcher.CurrentDispatcher;
                    Apply(fixture.Workspace, new SavePreferencesChange("Second", 4910.04m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), dispatcher);
                    fixture.WriteTemporaryFile("holiday-cache/2030.json", FloatingIssue366CountdownScenario.BuildWeekdayCalendarJson(2030));
                    var refresh = fixture.Calendar.RefreshAsync(Now, CancellationToken.None);
                    Require(WindowValidationInput.WaitUntil(dispatcher, () => refresh.IsCompletedSuccessfully, 5000), "缺图日历未加载");
                    const string bay = "assets/floating-plush/dusk-bay.png";
                    if (!allMissing)
                        foreach (var part in Parts) fixture.CopyTemporaryAsset($"assets/floating-plush/dusk-{part}.png");
                    fixture.ShowWindows(assetRoot: fixture.RootPath, deferAssets: true);
                    var window = fixture.Floating;
                    window.UpdateTime(Now);
                    Require(window.DuskBay.Source is null, "延迟加载前已解码海湾");
                    window.LoadDeferredAssets();
                    window.UpdateLayout();
                    if (!allMissing)
                    {
                        VerifyLoaded(window);
                        CaptureEvidence(window.TaskWrap, folder, "dpi-before");
                        fixture.WriteTemporaryFile(bay, "invalid PNG");
                        ChangeDpi(window, 1.5, folder);
                    }

                    var name = allMissing ? "missing" : "dpi-missing";
                    CaptureEvidence(window.TaskWrap, folder, name);
                    var warnings = File.ReadAllLines(fixture.Logger.Path).Where(line => line.Contains("FloatingCoastAssetMissing-")).ToArray();
                    File.WriteAllLines(Path.Combine(folder, name + ".txt"), warnings);
                    Require(Parts.All(part => warnings.Any(line => line.Contains($"FloatingCoastAssetMissing-{part}")) == (allMissing || part == "bay")),
                        "缺图未按损坏图层记录");
                    var visible = VisualDescendants<Image>(window).Count(i => i.IsVisible);
                    Require(window.FloatingThemeBackdrop.Background is SolidColorBrush { Color.A: 255 } && visible == 0 &&
                        VisualDescendants<TextBlock>(window.FloatingRows).Any(t => t.Text == "36" && t.IsVisible && t.FontSize == 62),
                        $"{name} 缺图底色或读数不可用，承托 {window.FloatingThemeBackdrop.Background}，残层 {visible}");
                    ExpectFailure(folder, name, "美术验收", () => VerifyLoaded(window));
                    ValidationReport.MeasureClockContrast(window.TaskWrap, VisualDescendants<TextBlock>(window.FloatingRows)
                        .Append(window.FloatingIncome).Append(window.FloatingTitle));
                    VerifyFallbackCommands(fixture);
                    if (!allMissing)
                    {
                        fixture.CopyTemporaryAsset(bay);
                        ChangeDpi(window, 1 / 1.5, folder);
                        VerifyLoaded(window);
                        CaptureEvidence(window.TaskWrap, folder, "dpi-restored");
                    }
                    return true;
                }, store: new SettingsStore(clock: new FixedClock(Now)));
            }
        }
        finally { MonitorGeometryValidation.RestoreThreadDpiContextForValidation(context); }
    }

    private static void ChangeDpi(FloatingWindow window, double factor, string folder)
    {
        var change = MonitorGeometryValidation.InjectDpiChangeForValidation(window, factor);
        File.AppendAllText(Path.Combine(folder, "dpi.txt"), change + Environment.NewLine);
        Require(change is { Reached: true } && change.BeforePixelsPerInch != change.AfterPixelsPerInch,
            $"WM_DPICHANGED 未到目标 {change}");
        Require(window.DuskTram.Source is BitmapSource tram && tram.PixelWidth == Math.Ceiling(122 * change!.Target / 96d),
            "列车未按事件新 DPI 解码");
    }

    private static void VerifyLoaded(FloatingWindow window)
    {
        var scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
        var layers = VisualDescendants<SilentDecorativeImage>(window).ToArray();
        Require(layers.Length == 6 && layers.All(i => i.IsVisible && i.Source is BitmapSource { IsFrozen: true } bitmap &&
            bitmap.PixelWidth == Math.Ceiling(i.ActualWidth * scale)) && window.FloatingThemeBackdrop.Background == Brushes.Transparent,
            "海湾或其他图层缺失，不能通过美术验收");
    }

    private static void VerifyFallbackCommands(DualWindowValidationFixture fixture)
    {
        var window = fixture.Floating;
        var drag = window.DragProbe.Capture();
        var position = new Point(window.Left, window.Top);
        try
        {
            var handle = window.FloatingDragHandle;
            var center = handle.TranslatePoint(new Point(handle.ActualWidth / 2, handle.ActualHeight / 2), window.TaskWrap);
            var hit = window.TaskWrap.InputHitTest(center) as UIElement;
            Require(hit != null && WindowScenarioAccess.IsVisualDescendantOf(hit, handle), "拖动手柄不可达");
            hit!.RaiseEvent(WindowScenarioAccess.CreateMouseLeftButtonDownGesture());
            Require(window.DragProbe.Capture().NativeWindowDragRequestCount == drag.NativeWindowDragRequestCount + 1, "缺图窗口无法发起拖动");
        }
        finally { window.DragProbe.Restore(drag, position.X, position.Y); }
        OpenManager(fixture);
        var tray = false;
        window.MinimizeToTrayRequested += (_, _) => tray = true;
        Click(window, window.MinimizeToTrayButton);
        Require(tray, "缺图时托盘不可用");
        Click(window, window.FloatingNotesButton);
        Require(window.FloatingNotesCommandArea.IsVisible && window.FloatingNotesButton.IsChecked == true, "缺图时便签不可用");
        Click(window, window.FloatingCountdownsButton);
        Require(window.FloatingCountdownsButton.IsChecked == true && !window.FloatingNotesCommandArea.IsVisible, "缺图时倒计时不可用");
    }

    private static void Click(FloatingWindow window, Control button, bool pump = true)
    {
        var center = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), window.TaskWrap);
        Require(window.TaskWrap.InputHitTest(center) is DependencyObject hit && WindowScenarioAccess.IsVisualDescendantOf(hit, button) &&
            WindowValidationInput.ClickForFocusValidation(button, pump), $"{button.Name} 未命中或未处理指针按下与释放");
    }

    private static void OpenManager(DualWindowValidationFixture fixture)
    {
        fixture.Main.Hide();
        Require(!fixture.Main.IsVisible, "管理窗口未隐藏");
        Click(fixture.Floating, fixture.Floating.OpenManagerButton);
        Require(fixture.Main.IsVisible && fixture.Main.WindowState == WindowState.Normal, "管理入口未打开主窗口");
        fixture.Floating.Activate();
    }
}
