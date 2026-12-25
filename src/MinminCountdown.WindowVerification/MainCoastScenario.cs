using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Shell;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

internal static class MainCoastScenario
{
    internal const string FactName = "MainCoastWorkbenchAndNearestCountdown";
    internal const string FactMeaning = "管理窗口海岸页头、最近目标与快速录入（#389）";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Split(
            FactName,
            FactMeaning,
            theme => Run(theme),
            wholeWeightMs: 63000,
            splitUnits:
            [
                new FactExecutionUnit(FactName + "#0", "管理窗口海岸页头、最近目标与快速录入（#389，分片 0）", 14900, theme => RunPart(theme, 0)),
                new FactExecutionUnit(FactName + "#1", "管理窗口海岸页头、最近目标与快速录入（#389，分片 1）", 14500, theme => RunPart(theme, 1)),
                new FactExecutionUnit(FactName + "#2", "管理窗口海岸页头、最近目标与快速录入（#389，分片 2）", 14500, theme => RunPart(theme, 2)),
                new FactExecutionUnit(FactName + "#3", "管理窗口海岸页头、最近目标与快速录入（#389，分片 3）", 14500, theme => RunPart(theme, 3)),
                new FactExecutionUnit(FactName + "#4", "管理窗口海岸页头、最近目标与快速录入（#389，分片 4）", 12900, theme => RunPart(theme, 4)),
                new FactExecutionUnit(FactName + "#5", "管理窗口海岸页头、最近目标与快速录入（#389，分片 5）", 12900, theme => RunPart(theme, 5)),
                new FactExecutionUnit(FactName + "#6", "管理窗口海岸页头、最近目标与快速录入（#389，分片 6）", 12900, theme => RunPart(theme, 6))
            ])
    ];

    private static readonly string[] ExpectedLayers = ["bay", "tram", "cinnamoroll", "mymelody", "kuromi", "petals"];

    internal static (bool Loaded, bool Exclusive) InspectSharedScene(MainWindow main)
    {
        if (main.CountdownReferenceDecoration.Source is not DrawingImage { IsFrozen: true } scene ||
            !ReferenceEquals(scene, main.NotesReferenceDecoration.Source) || !main.MainReferenceDecorationsAreNonInteractive ||
            main.CountdownReferenceDecoration.Focusable || main.NotesReferenceDecoration.Focusable)
            return (false, false);
        var layers = ReadLayers(scene.Drawing).ToArray();
        return (layers.Length == 6 && layers.All(i => i is { PixelWidth: > 0, PixelHeight: > 0, IsFrozen: true }),
            HasOnlyExpectedLayers(layers));
    }

    private static bool HasOnlyExpectedLayers(IEnumerable<BitmapImage> layers) =>
        layers.Select(i => i.UriSource is { IsFile: true } file ? file.LocalPath : "")
            .Select(path => Path.GetFileName(Path.GetDirectoryName(path)) == "floating-plush" ? Path.GetFileName(path) : "")
            .SequenceEqual(ExpectedLayers.Select(name => $"dusk-{name}.png"), StringComparer.Ordinal);

    internal static void SaveNarrowFixture(MainWindow main, string part)
    {
        if (!ValidationReport.ShouldCaptureAuxiliaryEvidence())
        {
            return;
        }

        var root = (FrameworkElement)main.Content;
        var picture = new RenderTargetBitmap(720, 560, 96, 96, PixelFormats.Pbgra32);
        picture.Render(root);
        var dir = Directory.CreateDirectory(Path.Combine("logs", "ui-captures"));
        using var file = File.Create(Path.Combine(dir.FullName, $"{DateTime.UtcNow:yyyyMMddTHHmmssfffffffZ}-narrow-rows-{part}.png"));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        encoder.Save(file);
    }

    private sealed class Clock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 7, 17, 8, 31, 24, TimeSpan.Zero);
    }

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme, string? assetRoot = null)
    {
        var parts = new List<string>();
        for (var i = 0; i < 7; i++)
        {
            var result = RunPart(theme, i, assetRoot);
            if (!result.Passed)
            {
                parts.Add(result.Explanation);
            }
        }

        return parts.Count == 0 ? (true, string.Empty) : (false, string.Join(" | ", parts));
    }

    internal static (bool Passed, string Explanation) RunPart(ApplicationTheme theme, int partIndex, string? assetRoot = null)
    {
        var parts = new List<string>();
        switch (partIndex)
        {
            case 0:
            {
                var coast = RunCoast(theme, assetRoot);
                var addEdit = MainCountdownAddEditErrorScenario.Run(theme, assetRoot);
                var notesBrowse = MainNotesCoastBrowseScenario.Run(theme, assetRoot);
                if (!coast.Passed) parts.Add(coast.Explanation);
                if (!addEdit.Passed) parts.Add($"add-edit-error: {addEdit.Explanation}");
                if (!notesBrowse.Passed) parts.Add($"notes-coast-browse: {notesBrowse.Explanation}");
                break;
            }
            case 1:
            {
                var notesInlineEdit = MainNotesInlineEditAndDraftScenario.Run(theme, assetRoot);
                if (!notesInlineEdit.Passed) parts.Add($"notes-inline-edit-draft: {notesInlineEdit.Explanation}");
                break;
            }
            case 2:
            {
                var calendarTimeInput = MainCalendarAndTimeInputScenario.Run(theme, assetRoot);
                if (!calendarTimeInput.Passed) parts.Add($"calendar-time-input: {calendarTimeInput.Explanation}");
                break;
            }
            case 3:
            {
                var tagLifecycle = MainTagLifecycleAndPickerScenario.Run(theme, assetRoot);
                if (!tagLifecycle.Passed) parts.Add($"tag-lifecycle-picker: {tagLifecycle.Explanation}");
                break;
            }
            case 4:
            {
                var notesBatch = MainNotesBatchMultiSelectAndUndoScenario.Run(theme, assetRoot);
                if (!notesBatch.Passed) parts.Add($"notes-batch-multiselect-undo: {notesBatch.Explanation}");
                break;
            }
            case 5:
            {
                var preferencesRecalc = MainPreferencesAndWorkHoursRecalcScenario.Run(theme, assetRoot);
                var filterSync = MainAndFloatingFilterSyncScenario.Run(theme, assetRoot);
                if (!preferencesRecalc.Passed) parts.Add($"preferences-workhours-recalc: {preferencesRecalc.Explanation}");
                if (!filterSync.Passed) parts.Add($"main-floating-filter-sync: {filterSync.Explanation}");
                break;
            }
            case 6:
            {
                var crossWindowUndo = CrossWindowDeleteCompleteAndUndoScenario.Run(theme, assetRoot);
                if (!crossWindowUndo.Passed) parts.Add($"cross-window-delete-complete-undo: {crossWindowUndo.Explanation}");
                break;
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(partIndex), partIndex, "MainCoastScenario 仅支持 0..6 分段。");
        }

        return parts.Count == 0 ? (true, string.Empty) : (false, string.Join(" | ", parts));
    }

    private static (bool Passed, string Explanation) RunCoast(ApplicationTheme theme, string? assetRoot = null)
    {
        var path = Path.Combine(Path.GetTempPath(), $"coast-{Guid.NewGuid():N}.settings.json");
        var captureEvidence = ValidationReport.ShouldCaptureAuxiliaryEvidence();
        var output = captureEvidence
            ? Directory.CreateDirectory(Path.Combine("logs", "ui-captures", $"{DateTime.UtcNow:yyyyMMddTHHmmssfffffffZ}-p{Environment.ProcessId}-main-coast"))
            : null;
        var faultTempRoot = Path.Combine(Path.GetTempPath(), $"coast-fault-{Guid.NewGuid():N}");
        MainWindow? main = null;
        try
        {
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();
            var clock = new Clock();
            var workspace = DesktopWorkspace.Load(path, new SettingsStore(clock: clock));
            using var calendar = new HolidayCalendar(AppContext.BaseDirectory);
            using var monitor = MonitorWorkAreaResolver.OverrideForValidation(
                new MonitorWorkArea(new Rect(0, 0, 1920, 1032), 1, 1));
            main = new MainWindow(workspace, calendar, new DiagnosticLogger(path + ".jsonl"), assetRoot ?? AppContext.BaseDirectory)
            {
                ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20_000, Top = -20_000, Opacity = 0
            };
            using var tracking = ValidationExercises.OverrideWindowTrackingCapacityForValidation(main, new Size(3840, 2160));
            main.Show();
            SettleLayout(main);
            var probe = new MainWindowEmptyStateProbe(main);
            var failures = new List<string>();
            var root = (FrameworkElement)main.Content;
            T Get<T>(string name) where T : FrameworkElement => (T)main.FindName(name);
            RenderTargetBitmap Capture(string id)
            {
                var shot = new RenderTargetBitmap((int)Math.Round(root.ActualWidth), (int)Math.Round(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                shot.Render(root);
                if (output is not null)
                {
                    using var file = File.Create(Path.Combine(output.FullName, id + ".png"));
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(shot));
                    encoder.Save(file);
                }
                return shot;
            }
            void CaptureEvidence(string id)
            {
                if (output is not null)
                {
                    _ = Capture(id);
                }
            }
            void Check(bool pass, string message)
            {
                if (!pass) failures.Add(message);
            }
            using var report = output is not null ? File.CreateText(Path.Combine(output.FullName, "measurements.txt")) : TextWriter.Null;
            var images = new Dictionary<int, DrawingImage>();
            BitmapImage[]? decoded = null;
            foreach (var (width, height, coast) in new[] { (864, 1000, 174), (720, 560, 96), (864, 802, 174), (1120, 928, 174) })
            {
                main.Width = width;
                main.Height = height;
                byte[]? horizon = null;
                foreach (var page in new[] { WorkspaceKind.Countdowns, WorkspaceKind.Notes })
                {
                    probe.ShowWorkspace(page);
                    SettleLayout(main);
                    var id = $"{width}x{height}-{page}";
                    var shot = Capture(id);
                    var title = Get<TextBlock>("MainTitleText");
                    var tools = Bounds(Get<Grid>("MainCommandBarZone"), root);
                    if (Math.Abs(title.FontSize - 29) > .01 || Math.Abs(Bounds(title, root).Left - 30) > .5 ||
                        Math.Abs(tools.Top - coast - 8) > .5 || Math.Abs(tools.Right - width + 30) > .5)
                        failures.Add($"{id}: title={title.FontSize} tools={tools}");
                    var date = Get<TextBlock>("MainCalendarDay");
                    var tabs = Bounds(Get<Border>("MainTabStrip"), root);
                    var chrome = Bounds(Get<Grid>("MainWindowControls"), root);
                    Check(date.Text.Contains("7 月 17 日") && Math.Abs(Bounds(date, root).Left - 30) <= .5 &&
                        Math.Abs(tabs.Left - 30) <= .5 && tabs.Top >= Bounds(date, root).Bottom - .5 && tabs.Bottom <= tools.Top,
                        $"{id}: date={date.Text}/{Bounds(date, root)} tabs={tabs}");
                    var image = Get<Image>(page == WorkspaceKind.Countdowns ? "CountdownReferenceDecoration" : "NotesReferenceDecoration");
                    var frame = Bounds(image, root);
                    if (image.Source is DrawingImage scene)
                    {
                        Check(images.TryAdd(coast, scene) || ReferenceEquals(images[coast], scene), $"{id}: uncached scene");
                        var layers = ReadLayers(scene.Drawing).ToArray();
                        double scale = Math.Clamp(VisualTreeHelper.GetDpi(main).DpiScaleX, 1, 2);
                        int[] expected = [1040, Math.Min(244, (int)Math.Ceiling(165 * scale)), (int)Math.Ceiling(111 * scale),
                            (int)Math.Ceiling(109 * scale), (int)Math.Ceiling(92 * scale), Math.Min(1024, (int)Math.Ceiling(515 * scale))];
                        int[] heights = [780, 80, 126, 148, 186, 68];
                        report.WriteLine($"{id}: decode={string.Join(',', layers.Select(i => $"{i.PixelWidth}×{i.PixelHeight}"))}");
                        Check(layers.Length == 6 && layers.Select(i => i.PixelWidth).SequenceEqual(expected) &&
                            layers.Select((i, n) => i.IsFrozen && i.DecodePixelWidth == expected[n] && i.PixelHeight <= heights[n]).All(v => v) &&
                            (decoded is null || decoded.SequenceEqual(layers)), $"{id}: decode budget / layer cache");
                        Check(HasOnlyExpectedLayers(layers) && !HasOnlyExpectedLayers(layers.Where((_, n) => n != 3)) &&
                            !HasOnlyExpectedLayers(layers.Append(layers[2])) &&
                            !HasOnlyExpectedLayers(layers.Select((value, n) => n == 4 ? layers[3] : value)),
                            $"{id}: missing, extra or substituted mascot");
                        if (page == WorkspaceKind.Notes)
                            Check(InspectSharedScene(main) == (true, true), $"{id}: shared non-interactive artwork");
                        decoded = layers;
                    }
                    var host = Get<ScrollViewer>("MainWindowScrollHost");
                    var viewport = Bounds(VisualDescendants<ScrollContentPresenter>(host).First(), root);
                    report.WriteLine($"{id}: overflow={host.ScrollableWidth}×{host.ScrollableHeight} viewport={viewport}");
                    Check(host.ScrollableWidth <= .5 && host.ScrollableHeight <= .5 &&
                          Math.Abs(viewport.Right - width) <= .5 && frame.Right <= viewport.Right + .5 &&
                          Math.Abs(viewport.Bottom - height) <= .5, $"{id}: viewport {viewport}");
                    Check(image.Source is DrawingImage { IsFrozen: true } && image.IsVisible && !image.IsHitTestVisible && !image.Focusable &&
                        Math.Abs(frame.Bottom - coast - 8) <= .5 && Math.Abs(frame.Right - width) <= .5 &&
                        WindowChrome.GetWindowChrome(main).CaptionHeight >= coast - 6,
                        $"{id}: decoration={frame}");
                    foreach (var name in new[] { "CountdownTab", "NotesTab", "TopmostCheck", "MinimizeButton", "CloseButton", "PreferencesButton", "FilterButton", "TagManagerButton" })
                    {
                        var button = Get<ButtonBase>(name);
                        var target = Bounds(button, root);
                        var hit = root.InputHitTest(new Point(target.X + target.Width / 2, target.Y + target.Height / 2)) as DependencyObject;
                        Check(target.Left >= 0 && target.Right <= width && target.Height >= 28 && hit != null &&
                            (hit == button || button.IsAncestorOf(hit)) &&
                            (target.Top >= coast || WindowChrome.GetIsHitTestVisibleInChrome(button)), $"{id}: hit {name} {target}");
                    }
                    var pixels = new byte[shot.PixelWidth * shot.PixelHeight * 4];
                    shot.CopyPixels(pixels, shot.PixelWidth * 4, 0);
                    var current = pixels[..(width * coast * 4)];
                    for (var y = (int)tabs.Top; y < Math.Min(coast, Math.Ceiling(tabs.Bottom)); y++)
                        Array.Clear(current, (y * width + (int)tabs.Left - 2) * 4, ((int)tabs.Width + 4) * 4);
                    Check(horizon is null || current.SequenceEqual(horizon), $"{id}: page switch moved horizon/title/chrome");
                    horizon = current;
                    var shift = width - (coast == 96 ? 720 : 864);
                    (int, int)[] columns = coast == 96 ? [(6, 24), (256, 294), (545, 582)] : [(6, 24), (36, 224), (560 + shift, 640 + shift)];
                    var seam = Seam(pixels, width, coast, columns);
                    var edge = Seam(pixels, width, coast + 8, [(6, 24)]);
                    report.WriteLine($"{id} dpi={VisualTreeHelper.GetDpi(root).PixelsPerInchX} tabs={tabs} chrome={chrome} tools={tools} seam={seam} edge={edge}");
                    Check(!seam.Hard && !edge.Hard, $"{id}: seam={seam} edge={edge}");
                    Array.Clear(pixels, ((coast - 1) * width + columns[^1].Item1) * 4, (columns[^1].Item2 - columns[^1].Item1) * 4);
                    Check(Seam(pixels, width, coast, columns).Hard, $"{id}: missed bridge-only hard line");
                }
            }
            main.Width = 864;
            main.Height = 1000;
            probe.ShowWorkspace(WorkspaceKind.Countdowns);
            SettleLayout(main);
            var list = Get<ScrollViewer>("CountdownListRegion");
            var entry = Get<TextBox>("CountdownName");
            Check(Bounds(list, root).Bottom <= Bounds(entry, root).Top && list.ViewportHeight >= 525, "bottom entry / density");
            main.Activate();
            MainWindowIssue362PolishScenario.VerifyMinimumPopupRightAxes(main, workspace, failures);
            var save = Get<Button>("SaveCountdownButton");
            var box = Bounds(save, root);
            Border Part(string name) => (Border)save.Template.FindName(name, save);
            var face = Part("EnamelFace");
            var foot = Part("EnamelSupport");
            var glint = Part("InnerHighlight");
            var textLayer = Part("Surface");
            var ring = Part("FocusRing");
            void VerifyEnamel(string state)
            {
                var frame = Capture(state);
                var baseBox = Bounds(face, root);
                Check(Bounds(save, root) == box && Math.Abs(box.Width - 152) <= .5 &&
                    Math.Abs(Bounds(foot, root).Bottom - baseBox.Bottom - 2) <= .5, $"{state} bounds {box}");
                var color = ((SolidColorBrush)save.Foreground).Color;
                static double Channel(byte b)
                {
                    var c = b / 255d;
                    return c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4);
                }
                static double Luma(Color c) => .2126 * Channel(c.R) + .7152 * Channel(c.G) + .0722 * Channel(c.B);
                var area = new Int32Rect((int)box.Left + 12, (int)Math.Ceiling(box.Top), (int)box.Width - 24, 6);
                var pixels = new byte[area.Width * area.Height * 4];
                frame.CopyPixels(area, pixels, 4 * area.Width, 0);
                var peak = Enumerable.Range(0, pixels.Length / 4).Max(i => Luma(Color.FromRgb(pixels[4*i+2], pixels[4*i+1], pixels[4*i])));
                var contrast = (Luma(color) + .05) / (peak + .05);
                report.WriteLine($"{state} contrast={contrast:F3} foot={Bounds(foot, root)} face={baseBox}");
                Check(contrast >= 5.1 && glint.IsVisible && face.Background is LinearGradientBrush { IsFrozen: true }, $"{state} contrast {contrast}");
            }
            Keyboard.Focus(entry);
            SettleLayout(main);
            VerifyEnamel("normal");
            MainWindowAlignmentAndPolishScenario.WithPointerHover(main, save, () =>
            {
                Check(save.IsMouseOver, "missing real hover");
                VerifyEnamel("hover");
            });
            Keyboard.Focus(save);
            FocusVisualState.SetIsKeyboardFocusVisible(save, true);
            SettleLayout(main);
            CaptureEvidence("focus");
            Check(save.IsKeyboardFocused && ring.Margin == new Thickness(-4) && ring.BorderThickness == new Thickness(2) &&
                  ring.BorderBrush is SolidColorBrush { Color.A: 255 } && save.FocusVisualStyle == null, "single 2+2 focus");
            save.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(save), Environment.TickCount, Key.Space)
                { RoutedEvent = Keyboard.KeyDownEvent });
            SettleLayout(main);
            CaptureEvidence("press");
            Check(save.IsPressed && Bounds(save, root) == box && Math.Abs(Bounds(foot, root).Bottom - Bounds(face, root).Bottom - 1) <= .5 &&
                Math.Abs(textLayer.RenderTransform.Value.M11 - .97) < .001 && face.RenderTransform.Value.IsIdentity, "1 DIP press / label scale");
            Keyboard.Focus(entry);
            save.IsEnabled = false;
            SettleLayout(main);
            CaptureEvidence("disabled");
            Check(!foot.IsVisible && !glint.IsVisible && Bounds(save, root) == box, "flat disabled state");
            save.ClearValue(UIElement.IsEnabledProperty);
            FocusVisualState.SetIsKeyboardFocusVisible(save, false);
            SettleLayout(main);
            SaveCountdown(workspace, "周末去看海", 1, main.Dispatcher);
            SaveCountdown(workspace, "插画展闭幕", 9, main.Dispatcher);
            SaveCountdown(workspace, "小屋摄影展", 15, main.Dispatcher);
            SettleLayout(main);
            CaptureEvidence("before-deadline");
            var rows = Get<StackPanel>("CountdownRows");
            void VerifyOrder(params string[] names)
            {
                Check(rows.Children.Count == names.Length, "unexpected personal count");
                foreach (var (row, index) in rows.Children.OfType<Border>().Select((row, index) => (row, index)))
                {
                    var text = VisualDescendants<TextBlock>(row).Where(t => t.IsVisible).ToArray();
                    Check(text.Any(t => t.Text == names[index]) && text.All(t => t.Text != "距离下班"), $"order {index}");
                    Check(text.Count(t => t.Text == "最近期待") == (index == 0 ? 1 : 0) &&
                        (row.Background is LinearGradientBrush g && g.StartPoint.Y == g.EndPoint.Y) == (index == 0), $"glaze {index}");
                    if (index > 0) Check(text.Any(t => t.Text.EndsWith("月")) && text.Any(t => t.Text == "26" || t.Text == "01" || t.Text == "18"), $"month/day {index}");
                }
            }
            VerifyOrder("周末去看海", "插画展闭幕", "小屋摄影展");
            clock.UtcNow = clock.UtcNow.AddDays(1);
            main.UpdateTime(workspace.Snapshot.BeijingNow);
            SettleLayout(main);
            CaptureEvidence("after-deadline");
            VerifyOrder("插画展闭幕", "小屋摄影展", "周末去看海");
            Check(VisualDescendants<TextBlock>(rows.Children[2]).Any(t => t.Text == "已到期" && t.Opacity > 0), "missing expired state");
            workspace.ApplyFilter(DesktopWorkspaceFilter.Empty with { CountdownStatus = CountdownStatusFilter.Active, NoteSearch = "保留" });
            clock.UtcNow = clock.UtcNow.AddDays(8);
            main.UpdateTime(workspace.Snapshot.BeijingNow);
            SettleLayout(main);
            VerifyOrder("小屋摄影展");
            Check(Get<TextBlock>("RecordCountText").Text == "1 个倒计时" && Get<TextBlock>("StatusText").Text == "已筛选：1 个倒计时", "filtered footer");
            clock.UtcNow = clock.UtcNow.AddDays(6);
            main.UpdateTime(workspace.Snapshot.BeijingNow);
            SettleLayout(main);
            Get<Button>("ResetEmptyCountdownFiltersButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);
            Check(rows.Children.Count == 3 && workspace.Snapshot.Filter.NoteSearch == "保留" && !VisualDescendants<TextBlock>(rows).Any(t => t.Text == "最近期待"), "clear related filters / expired-only");
            for (int i = 0; i < 9; i++)
                SaveCountdown(workspace, i == 0 ? new string('夏', 30) : $"海边写生 {i}", 12 + i, main.Dispatcher);
            SettleLayout(main);
            var toolbar = Get<Grid>("MainCommandBarZone");
            var toolsBefore = Bounds(toolbar, root);
            var fieldBefore = Bounds(entry, root);
            var lastRow = (Border)rows.Children[11];
            var buttons = rows.Children.OfType<Border>().SelectMany(r => VisualDescendants<Button>(r)).ToArray();
            Check(rows.Children.Count == 12 && buttons.Length == 24 && buttons.All(b =>
                Math.Abs(b.ActualWidth - 64) <= .5 && Math.Abs(b.ActualHeight - 34) <= .5), "row action size/count");
            Check(buttons.Chunk(2).All(pair => Math.Abs(Bounds(pair[1], root).Left - Bounds(pair[0], root).Right - 8) <= .5 &&
                Math.Abs(Bounds(pair[1], root).Right - Bounds(buttons[1], root).Right) <= .5), "row command axes");
            CaptureEvidence("twelve-top");
            list.ScrollToBottom();
            SettleLayout(main);
            CaptureEvidence("twelve-bottom");
            var last = Bounds(lastRow, list);
            Check(list.VerticalOffset > 0 && last.Bottom <= list.ViewportHeight + .5 && last.Top >= -.5 &&
                Bounds(toolbar, root) == toolsBefore && Bounds(entry, root) == fieldBefore, $"scroll to last {last}");
            report.WriteLine($"list viewport={list.ViewportHeight}, scroll={list.VerticalOffset}, last={last}, tools={toolsBefore}, input={fieldBefore}");
            foreach (var fault in new[] { "missing", "invalid", "locked" })
            {
                var isolated = Directory.CreateDirectory(Path.Combine(output?.FullName ?? faultTempRoot, fault));
                var assets = isolated.CreateSubdirectory("assets");
                var bay = Path.Combine(assets.CreateSubdirectory("floating-plush").FullName, "dusk-bay.png");
                if (fault != "missing") File.WriteAllBytes(bay, [0, 7, 3, 4]);
                File.WriteAllBytes(Path.Combine(assets.FullName, "sanrio-official-cinnamoroll.png"), [3, 0, 2]);
                using var locked = fault == "locked" ? File.Open(bay, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null;
                var log = Path.Combine(isolated.FullName, "diagnostic.jsonl");
                var fallback = new MainWindow(workspace, calendar, new DiagnosticLogger(log), isolated.FullName)
                    { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
                try
                {
                    fallback.Show();
                    foreach (var page in new[] { WorkspaceKind.Countdowns, WorkspaceKind.Notes })
                    {
                        fallback.ShowWorkspace(page);
                        SettleLayout(fallback);
                        var input = (TextBox)fallback.FindName(page == WorkspaceKind.Countdowns ? "CountdownName" : "NoteText");
                        Check(input.IsVisible && input.IsEnabled && fallback.CurrentWorkspace == page &&
                            !fallback.MainReferenceDecorationsLoaded && fallback.MainReferenceDecorationsAreNonInteractive &&
                            fallback.Content is Grid { Background: SolidColorBrush { Color.A: 255 } }, $"{fault}/{page}: artwork fallback");
                    }
                    var text = File.ReadAllText(log);
                    Check(text.Contains("MainCoastUnavailable") && text.Contains("MainMascotUnavailable"), $"{fault}: diagnostic");
                }
                finally { fallback.Close(); }
            }
            report.WriteLine(string.Join(Environment.NewLine, failures));
            var coastPassed = failures.Count == 0;
            var coastMessage = string.Join(" | ", failures);
            return (coastPassed, coastMessage);
        }
        finally
        {
            main?.Close();
            theme.Apply();
            DeleteSettingsFiles(path);
            File.Delete(path + ".jsonl");
            if (Directory.Exists(faultTempRoot))
            {
                try { Directory.Delete(faultTempRoot, true); } catch { }
            }
        }
    }

    private static IEnumerable<BitmapImage> ReadLayers(Drawing drawing)
    {
        if (drawing is DrawingGroup group) return group.Children.SelectMany(ReadLayers);
        if (drawing is GeometryDrawing { Brush: ImageBrush { ImageSource: BitmapImage bay } }) return [bay];
        if (drawing is ImageDrawing { ImageSource: BitmapImage sprite }) return [sprite];
        return [];
    }

    private static (double Delta, double Median, bool Hard) Seam(byte[] pixels, int width, int y, (int Left, int Right)[] ranges)
    {
        var columns = ranges.SelectMany(r => Enumerable.Range(r.Left, r.Right - r.Left)).ToArray();
        double Mean(int row) => columns.Average(x =>
        {
            int i = (row * width + x) * 4;
            return Math.Round(.299 * pixels[i + 2] + .587 * pixels[i + 1] + .114 * pixels[i]);
        });
        double Diff(int row) => Math.Abs(Mean(row) - Mean(row - 1));
        var neighbors = Enumerable.Range(y - 8, 17).Where(i => i != y).Select(Diff).Order().ToArray();
        double median = (neighbors[7] + neighbors[8]) / 2;
        var delta = Diff(y);
        return (delta, median, delta > 8 && delta > 3 * median);
    }
}
