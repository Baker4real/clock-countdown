using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

// #391：管理便签按状态、日期与正文稳定浏览（稿 10、14、15 · 故事 16、19、21、34）。
internal static class MainNotesCoastBrowseScenario
{
    private const double GeometryTolerance = 0.5;
    private const double PreferredNotesViewportFloor = 345;
    private const string NoMatchSearchTerm = "__coast_391_nomatch__";

    // 2026-07-17 16:31:24 +08:00（北京时间），与稿 10 / 12 / 14 / 15 基准时刻一致
    private static readonly DateTimeOffset BaseUtc = new(2026, 7, 17, 8, 31, 24, TimeSpan.Zero);

    // 精确 140 字真实中文长便签（含标点与长句）
    private static readonly string Long140CharBody =
        "确认摄影展的布展时间，给志愿者发一份新的场地图。入口改到临海的东门，先在服务台领取工作证，再去二楼核对展签和照片编号。" +
        "把需要补印的清单发给冲印店，提醒大家带好胶带和铅笔。散场前收回借用的相框，关好展厅的灯，最后一起去车站等回程的末班车。" +
        "沿途的声音也要录下来，留给下一次展览作片头。";

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme, string? assetRoot = null)
    {
        var path = Path.Combine(Path.GetTempPath(), $"notes-coast-browse-{Guid.NewGuid():N}.settings.json");
        var emptyPath = Path.Combine(Path.GetTempPath(), $"notes-coast-empty-{Guid.NewGuid():N}.settings.json");
        var output = Directory.CreateDirectory(Path.Combine(
            "logs",
            "ui-captures",
            $"{DateTime.UtcNow:yyyyMMddTHHmmssfffffffZ}-main-notes-coast"));
        MainWindow? main = null;
        MainWindow? emptyMain = null;
        try
        {
            var effectiveAssetRoot = assetRoot ?? AppContext.BaseDirectory;
            using var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false);
            theme.Apply();

            var clock = new MutableClock(BaseUtc);
            var workspace = DesktopWorkspace.Load(path, new SettingsStore(clock: clock));
            using var calendar = new HolidayCalendar(effectiveAssetRoot);
            using var monitor = MonitorWorkAreaResolver.OverrideForValidation(
                new MonitorWorkArea(new Rect(0, 0, 1920, 1032), 1, 1));

            var failures = new List<string>();
            void Check(bool condition, string message)
            {
                if (!condition)
                {
                    failures.Add(message);
                }
            }

            Check(Long140CharBody.Length == 140, $"夹具长正文长度应为 140 字，actual={Long140CharBody.Length}");

            // 标签：5 枚（含 30 字长标签）用于压力验证多标签换行与省略
            var tagSpecs = new (string Name, string Color)[]
            {
                ("生活", "#FEF5DC"),
                ("工作", "#E0DAF1"),
                ("旅行", "#F9DFDB"),
                ("音乐", "#FFF7E8"),
                ("海边小屋摄影展览志愿者现场协调与器材清点三十字长标签记录样本", "#FBAE90")
            };
            var tagIds = new List<string>();
            foreach (var (name, color) in tagSpecs)
            {
                var created = workspace.Apply(new CreateTagChange(name, color));
                Check(created.Succeeded && created.CreatedTag is not null, $"创建标签失败：{name}/{created.Error}");
                if (created.CreatedTag is not null)
                {
                    tagIds.Add(created.CreatedTag.Id);
                }
            }

            string TagAt(int i) => tagIds[i];

            // 14 条未完成便签：
            // - 2026-07-19（未来日期）：2 条
            // - 2026-07-17（今天）：5 条（按顺序 1..5 添加，验证同日逆序 5..1；含 140 字、5 标签、长提醒、周期提醒）
            // - 2026-07-10（过去日期）：4 条（含无提醒记录，验证不将便签日期当逾期或提醒）
            // - 无日期（null）：3 条（验证无日期分组排在最后）
            var expectedTodayOrder = new List<string>();
            var activeSeed = new (string Text, DateTime? Date, string[] Tags, ReminderRule[] Rules, bool TrackToday)[]
            {
                ("去海边记得带上胶片相机与备用电池。", new DateTime(2026, 7, 19), [TagAt(0)],
                    [new AbsoluteOnceReminderRule("c391-r1", new DateTimeOffset(2026, 7, 18, 12, 0, 0, TimeSpan.Zero))], false),
                ("查一下周日海湾渡轮的末班时刻表。", new DateTime(2026, 7, 19), [TagAt(2)],
                    Array.Empty<ReminderRule>(), false),

                // 今天组（添加顺序 1 -> 5；期望展示顺序 5 -> 1）
                ("今天第 1 条：把冲印好的照片按拍摄顺序放进相册。", new DateTime(2026, 7, 17), [TagAt(0)],
                    Array.Empty<ReminderRule>(), true),
                ("今天第 2 条：给展厅照明开关贴上清晰编号标签。", new DateTime(2026, 7, 17), [TagAt(1), TagAt(3)],
                    Array.Empty<ReminderRule>(), true),
                ("今天第 3 条：周期巡检提醒便签，验证分钟刷新只更新摘要。", new DateTime(2026, 7, 17), [TagAt(1)],
                    [new FixedIntervalReminderRule("c391-repeat", BaseUtc.AddMinutes(1), new ReminderInterval(30))], true),
                ("今天第 4 条：五枚标签与双规则长提醒压力验证样本。", new DateTime(2026, 7, 17),
                    tagIds.ToArray(),
                    [
                        new AbsoluteOnceReminderRule("c391-long-a", BaseUtc.AddHours(2)),
                        new CalendarReminderRule(
                            "c391-long-b",
                            CalendarFrequency.Weekly,
                            1,
                            new DateOnly(2026, 7, 17),
                            new TimeOnly(18, 30),
                            new WeeklyCalendarSelector([DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday]))
                    ], true),
                (Long140CharBody, new DateTime(2026, 7, 17), [TagAt(1), TagAt(4)],
                    [new AbsoluteOnceReminderRule("c391-140", BaseUtc.AddHours(1).AddMinutes(15))], true),

                // 过去日期组（无提醒：便签日期不能被视为逾期或提醒）
                ("过去日期第 1 条：整理上次写生的水彩草图。", new DateTime(2026, 7, 10), [TagAt(0)], Array.Empty<ReminderRule>(), false),
                ("过去日期第 2 条：归还借来的三脚架云台。", new DateTime(2026, 7, 10), [TagAt(1)], Array.Empty<ReminderRule>(), false),
                ("过去日期第 3 条：备份相机存储卡里的原始照片。", new DateTime(2026, 7, 10), [TagAt(2)], Array.Empty<ReminderRule>(), false),
                ("过去日期第 4 条：记录海边咖啡馆推荐的手冲豆子。", new DateTime(2026, 7, 10), Array.Empty<string>(), Array.Empty<ReminderRule>(), false),

                // 无日期组（必须排在最后）
                ("无日期第 1 条：把海边录音整理成一个夏日歌单。", null, [TagAt(3)], Array.Empty<ReminderRule>(), false),
                ("无日期第 2 条：冬天去雪檐小屋前补齐保暖手套。", null, [TagAt(2)], Array.Empty<ReminderRule>(), false),
                ("无日期第 3 条：整理一份轻装出门的常用检查清单。", null, [TagAt(0)], Array.Empty<ReminderRule>(), false)
            };

            foreach (var item in activeSeed)
            {
                var res = workspace.Apply(new SaveNoteChange(null, item.Text, item.Date, false, item.Tags, item.Rules));
                Check(res.Succeeded, $"写入未完成便签失败：{res.Error}");
                if (item.TrackToday)
                {
                    expectedTodayOrder.Insert(0, item.Text);
                }
            }

            // 3 条已完成便签（今天 2 条 + 昨天 1 条）
            var completedSeed = new (string Text, DateTime? Date, string[] Tags, ReminderRule[] Rules)[]
            {
                ("订好周末回海边的车票。", new DateTime(2026, 7, 17), [TagAt(2)], Array.Empty<ReminderRule>()),
                ("核对展览宣传折页的文字排版。", new DateTime(2026, 7, 17), [TagAt(1)],
                    [new AbsoluteOnceReminderRule("c391-done-rem", BaseUtc.AddHours(3))]),
                ("提交摄影展报名表与作品说明。", new DateTime(2026, 7, 16), [TagAt(1)], Array.Empty<ReminderRule>())
            };
            foreach (var item in completedSeed)
            {
                var res = workspace.Apply(new SaveNoteChange(null, item.Text, item.Date, true, item.Tags, item.Rules));
                Check(res.Succeeded, $"写入已完成便签失败：{res.Error}");
            }

            main = new MainWindow(workspace, calendar, new DiagnosticLogger(path + ".jsonl"), effectiveAssetRoot)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20_000,
                Top = -20_000,
                Opacity = 0
            };
            using var tracking = ValidationExercises.OverrideWindowTrackingCapacityForValidation(main, new Size(3840, 2160));
            main.Width = 864;
            main.Height = 1000;
            main.Show();
            main.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
            SettleLayout(main);

            var root = (FrameworkElement)main.Content;
            T Get<T>(string name) where T : FrameworkElement => (T)main.FindName(name);
            using var report = File.CreateText(Path.Combine(output.FullName, "measurements.txt"));

            void Capture(MainWindow target, string id)
            {
                if (!MinminCountdown.ValidationReport.ShouldCaptureAuxiliaryEvidence()) return;
                var targetRoot = (FrameworkElement)target.Content;
                var shot = new RenderTargetBitmap(
                    (int)Math.Round(targetRoot.ActualWidth),
                    (int)Math.Round(targetRoot.ActualHeight),
                    96,
                    96,
                    PixelFormats.Pbgra32);
                shot.Render(targetRoot);
                using var file = File.Create(Path.Combine(output.FullName, id + ".png"));
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(shot));
                encoder.Save(file);
            }

            // =====================================================================
            // AC1：状态分段并列与计数、对比度/灰度区分、日期分组排序与独立开合
            // =====================================================================
            var toolbar = Get<Grid>("NotesListToolbar");
            var listSurface = Get<Border>("NotesListSurface");
            var listRegion = Get<ScrollViewer>("NotesListRegion");
            var activeRows = Get<StackPanel>("ActiveNoteRows");
            var completedRows = Get<StackPanel>("CompletedNoteRows");
            var activeSegment = Get<ToggleButton>("ActiveNotesSegment");
            var completedSegment = Get<ToggleButton>("CompletedNotesSegment");
            var activeCount = Get<TextBlock>("ActiveNotesCount");
            var completedCount = Get<TextBlock>("CompletedNotesCount");
            var activeLabel = Get<TextBlock>("ActiveNotesLabel");
            var completedLabel = Get<TextBlock>("CompletedNotesLabel");
            var activeBadge = Get<Border>("ActiveNotesBadge");
            var completedBadge = Get<Border>("CompletedNotesBadge");
            var segmentHost = Get<Grid>("NotesSegmentHost");
            var segmentTrack = (Border)segmentHost.Parent;
            var segmentIndicator = Get<Border>("NotesSegmentIndicator");
            var activeRail = Get<Border>("ActiveNotesSegmentRail");
            var searchBox = Get<TextBox>("NoteSearch");

            var activeBounds = Bounds(activeSegment, toolbar);
            var completedBounds = Bounds(completedSegment, toolbar);
            Check(Math.Abs(activeBounds.Top - completedBounds.Top) <= GeometryTolerance &&
                  completedBounds.Left >= activeBounds.Right - GeometryTolerance,
                $"分段必须并列同排：active={activeBounds}, completed={completedBounds}");
            Check(activeCount.Text == "14" && completedCount.Text == "3" &&
                  activeSegment.IsChecked == true && completedSegment.IsChecked == false,
                $"分段计数错误：active={activeCount.Text}, completed={completedCount.Text}");

            // 分段色彩与去色可读性检查（独立计算 WCAG 相对亮度与灰度）
            var trackColor = BrushColor(segmentTrack.Background);
            var pillColor = BrushColor(segmentIndicator.Background);
            var railColor = BrushColor(activeRail.Background);
            var activeLabelColor = BrushColor(activeLabel.Foreground);
            var unselectedLabelColor = BrushColor(completedLabel.Foreground);
            var activeBadgeBg = BrushColor(activeBadge.Background);
            var activeBadgeFg = BrushColor(activeCount.Foreground);
            var mutedBadgeBg = BrushColor(completedBadge.Background);
            var mutedBadgeFg = BrushColor(completedCount.Foreground);

            var unselectedContrast = ContrastRatio(unselectedLabelColor, trackColor);
            var activeLabelContrast = ContrastRatio(activeLabelColor, pillColor);
            var railContrast = ContrastRatio(railColor, pillColor);
            var activeBadgeContrast = ContrastRatio(activeBadgeFg, activeBadgeBg);
            var mutedBadgeContrast = ContrastRatio(mutedBadgeFg, mutedBadgeBg);
            var pillGrayDelta = Math.Abs(Gray(trackColor) - Gray(pillColor));

            report.WriteLine($"segments: track={trackColor} pill={pillColor} rail={railColor} unselectedCR={unselectedContrast:F2} activeCR={activeLabelContrast:F2} railCR={railContrast:F2} badgeCR={activeBadgeContrast:F2}/{mutedBadgeContrast:F2} grayDelta={pillGrayDelta:F1}");
            Check(pillColor == Color.FromRgb(0xE5, 0xDF, 0xFD), $"选中胶囊底色应为暮色浅紫 #E5DFFD，actual={pillColor}");
            Check(railColor == Color.FromRgb(0x63, 0x54, 0x95), $"选中短轨色应为 #635495，actual={railColor}");
            Check(unselectedContrast >= 4.5, $"未选分段文字对槽底对比度必须 >= 4.5:1，actual={unselectedContrast:F2}");
            Check(activeLabelContrast >= 4.5, $"选中分段文字对胶囊底对比度必须 >= 4.5:1，actual={activeLabelContrast:F2}");
            Check(railContrast >= 3.0, $"选中短轨对胶囊底对比度必须 >= 3:1，actual={railContrast:F2}");
            Check(activeBadgeContrast >= 4.5 && mutedBadgeContrast >= 4.5,
                $"分段数量徽章对比度必须 >= 4.5:1，actual={activeBadgeContrast:F2}/{mutedBadgeContrast:F2}");
            Check(pillGrayDelta >= 15.0 && activeRail.IsVisible && activeLabel.FontWeight == FontWeights.SemiBold && completedLabel.FontWeight == FontWeights.Normal,
                $"去色后选中与未选分段必须清晰可辨（grayDelta={pillGrayDelta:F1}）");

            // 日期分组顺序：新到旧、无日期最后；同日逆序
            var sections = GetDateSections(activeRows);
            var sectionKeys = sections.Select(s => s.DateKey).ToArray();
            Check(sectionKeys.SequenceEqual(["2026-07-19", "2026-07-17", "2026-07-10", ""]),
                $"未完成日期分组应按新到旧且无日期最后，actual=[{string.Join(",", sectionKeys)}]");
            var todaySection = sections.Single(s => s.DateKey == "2026-07-17");
            var todayRenderedTexts = VisualDescendants<TextBlock>(todaySection.Rows)
                .Where(t => t.Uid == "NoteRowBodyText")
                .Select(t => t.Text)
                .ToArray();
            Check(todayRenderedTexts.SequenceEqual(expectedTodayOrder, StringComparer.Ordinal),
                $"今天组内应按同日后添加在前排列，actual=[{string.Join(" | ", todayRenderedTexts.Select(t => t[..Math.Min(10, t.Length)]))}]");

            // 过去日期无提醒便签不得被当成逾期或自动生成提醒
            var pastSection = sections.Single(s => s.DateKey == "2026-07-10");
            var pastTexts = VisualDescendants<TextBlock>(pastSection.Rows).Select(t => t.Text).ToArray();
            var pastSummaries = VisualDescendants<TextBlock>(pastSection.Rows)
                .Where(t => AutomationProperties.GetAutomationId(t) == MainWindow.NoteCardReminderSummaryAutomationId)
                .ToArray();
            Check(pastSummaries.Length == 0 && pastTexts.All(t => !t.Contains("已到期") && !t.Contains("逾期")),
                "过去日期且无提醒规则的便签不得被当成逾期或生成提醒摘要");

            // 各日期分组独立收起/展开，切分段与刷新后保留
            pastSection.Toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);
            Check(pastSection.RowsHost.Visibility == Visibility.Collapsed &&
                  todaySection.RowsHost.Visibility == Visibility.Visible &&
                  sections.Single(s => s.DateKey == "").RowsHost.Visibility == Visibility.Visible,
                "收起单个日期组不得影响其他日期组");

            completedSegment.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Keyboard.ClearFocus();
            SettleLayout(main);
            Capture(main, "main-notes-completed");

            // 验证已完成态：勾选框实心靛蓝+白勾、正文 MutedBrush 可读（>= 4.5:1）、1px 暮色细删除线只穿过正文不穿标签
            var completedCards = VisualDescendants<NoteSelectionCard>(completedRows).Where(c => c.IsVisible).ToArray();
            Check(completedCards.Length == 3, $"已完成分段应渲染 3 张卡片，actual={completedCards.Length}");
            foreach (var card in completedCards)
            {
                var box = VisualDescendants<CheckBox>(card).Single();
                var body = VisualDescendants<TextBlock>(card).Single(t => t.Uid == "NoteRowBodyText");
                var cardBg = BrushColor(card.Background);
                var bodyFg = BrushColor(body.Foreground);
                var completedBodyContrast = ContrastRatio(bodyFg, cardBg);
                Check(box.IsChecked == true, "已完成便签勾选框必须处于已勾选状态");
                Check(completedBodyContrast >= 4.5, $"已完成便签正文在珍珠纸面对比度必须 >= 4.5:1，actual={completedBodyContrast:F2}");
                Check(body.TextDecorations is { IsFrozen: true, Count: 1 } dec &&
                      dec[0].Location == TextDecorationLocation.Strikethrough &&
                      dec[0].Pen is { IsFrozen: true } pen &&
                      Math.Abs(pen.Thickness - 1.0) <= 0.01 &&
                      pen.Brush is SolidColorBrush strikeBrush &&
                      strikeBrush.Color == Color.FromArgb(0x80, 0x59, 0x56, 0x75),
                    $"已完成正文应具冻结 1px 暮色细删除线 #80595675，actual={body.TextDecorations?.FirstOrDefault()?.Pen?.Brush}");
                var chipTexts = VisualDescendants<Border>(card)
                    .Where(b => tagIds.Contains(b.Uid, StringComparer.OrdinalIgnoreCase))
                    .Select(b => b.Child as TextBlock)
                    .Where(t => t is not null)
                    .ToArray();
                Check(chipTexts.All(t => t!.TextDecorations is null || t.TextDecorations.Count == 0),
                    "已完成删除线不得穿过标签芯片");
            }

            // 切回未完成，确认过去日期组仍保持折叠
            activeSegment.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);
            sections = GetDateSections(activeRows);
            pastSection = sections.Single(s => s.DateKey == "2026-07-10");
            todaySection = sections.Single(s => s.DateKey == "2026-07-17");
            Check(pastSection.RowsHost.Visibility == Visibility.Collapsed &&
                  todaySection.RowsHost.Visibility == Visibility.Visible,
                "切换状态分段后日期组折叠状态未保留");

            // 展开回去以便拍摄 864x1000 全量浏览图
            pastSection.Toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Keyboard.ClearFocus();
            SettleLayout(main);
            listRegion.ScrollToTop();
            SettleLayout(main);
            Capture(main, "main-notes-coast-864");

            // =====================================================================
            // AC2：暮色珠光材质、去双层白卡、正文主次字号、悬停/焦点/选择、0 DIP 漂移
            // =====================================================================
            Check(BrushColor(listSurface.Background) == Color.FromRgb(0xEE, 0xEA, 0xF9) &&
                  listSurface.BorderThickness == new Thickness(0),
                $"NotesListSurface 应融合 #EEEAF9 薰衣草雾底且无外框双层嵌套，actual bg={listSurface.Background}, border={listSurface.BorderThickness}");

            var activeCards = VisualDescendants<NoteSelectionCard>(activeRows).Where(c => c.IsVisible).ToArray();
            Check(activeCards.Length == 14, $"未完成应全部展开 14 张卡，actual={activeCards.Length}");
            foreach (var card in activeCards)
            {
                var bg = BrushColor(card.Background);
                var border = BrushColor(card.BorderBrush);
                var body = VisualDescendants<TextBlock>(card).Single(t => t.Uid == "NoteRowBodyText");
                var summary = VisualDescendants<TextBlock>(card)
                    .SingleOrDefault(t => AutomationProperties.GetAutomationId(t) == MainWindow.NoteCardReminderSummaryAutomationId);
                var sheen = VisualDescendants<Border>(card).SingleOrDefault(b => b.Uid == "NotePaperSheen");
                Check(bg == Color.FromRgb(0xFF, 0xFE, 0xFD), $"便签卡底色应为不透明珠光白 #FFFEFD，actual={bg}");
                Check(border == Color.FromRgb(0xD2, 0xCC, 0xE2) && card.BorderThickness == new Thickness(1),
                    $"常规便签卡应为 1 DIP #D2CCE2 边，actual={border}/{card.BorderThickness}");
                Check(card.CornerRadius == new CornerRadius(8) && card.Effect is null,
                    $"便签卡应为 8 DIP 圆角且无逐卡外投影，radius={card.CornerRadius}");
                Check(sheen is { IsVisible: true, IsHitTestVisible: false, Focusable: false },
                    "日间常规便签卡应保留非交互顶底纸面微反光（NotePaperSheen）");
                Check(body.FontSize is >= 15.0 and <= 17.0,
                    $"便签正文应升级为主阅读字号 15-17 DIP，actual={body.FontSize}");
                Check(ContrastRatio(BrushColor(body.Foreground), bg) >= 4.5,
                    $"未完成正文对比度必须 >= 4.5:1");
                if (summary is not null)
                {
                    Check(summary.FontSize < body.FontSize - 1.0 && Math.Abs(summary.FontSize - 13.0) <= 0.01,
                        $"提醒摘要应明显小于正文（13 < {body.FontSize}），actual={summary.FontSize}");
                }
            }

            // 悬停编辑按钮不得把整张卡变成选中描边
            var probeCard = activeCards[0];
            var probeEdit = VisualDescendants<Button>(probeCard).Single(b => Equals(b.Content, "编辑"));
            var probeLayout = (Grid)probeCard.Child;
            var beforeSelectInner = SnapshotInnerBounds(probeCard, probeLayout);
            MainWindowAlignmentAndPolishScenario.WithPointerHover(main, probeEdit, () =>
            {
                Check(BrushColor(probeCard.Background) == Color.FromRgb(0xFF, 0xFE, 0xFD) &&
                      BrushColor(probeCard.BorderBrush) == Color.FromRgb(0xD2, 0xCC, 0xE2) &&
                      probeCard.BorderThickness == new Thickness(1),
                    "悬停行内操作时便签卡不得复用选中底色或 2 DIP 选中边框");
            });

            // 多选 2 张便签：#E5DFFD 淡紫底 + 2 DIP #635495 边 + 1 DIP 内边距补偿（0 DIP 漂移）
            main.Activate();
            Keyboard.Focus(activeCards[0]);
            WindowValidationInput.RaisePreviewKey(activeCards[0], Key.Space, ModifierKeys.Control);
            Keyboard.Focus(activeCards[1]);
            WindowValidationInput.RaisePreviewKey(activeCards[1], Key.Space, ModifierKeys.Control);
            SettleLayout(main);
            Capture(main, "main-notes-selected");

            var afterSelectInner = SnapshotInnerBounds(probeCard, probeLayout);
            var selectedBg = BrushColor(probeCard.Background);
            var selectedBorder = BrushColor(probeCard.BorderBrush);
            var selectedSheen = VisualDescendants<Border>(probeCard).SingleOrDefault(b => b.Uid == "NotePaperSheen");
            var batchBanner = Get<Border>("NoteBatchActionsBanner");
            var selectedCountText = Get<TextBlock>("SelectedNotesCount");
            Check(selectedBg == Color.FromRgb(0xE5, 0xDF, 0xFD), $"多选便签底色应为 #E5DFFD，actual={selectedBg}");
            Check(selectedBorder == Color.FromRgb(0x63, 0x54, 0x95) && probeCard.BorderThickness == new Thickness(2),
                $"多选便签边框应为 2 DIP #635495，actual={selectedBorder}/{probeCard.BorderThickness}");
            Check(ContrastRatio(selectedBorder, selectedBg) >= 3.0,
                $"选中轮廓对选中底对比度必须 >= 3:1，actual={ContrastRatio(selectedBorder, selectedBg):F2}");
            Check(Math.Abs(probeCard.Padding.Left - 13.0) <= 0.01 && selectedSheen is { IsVisible: false },
                $"选中卡必须以 1 DIP 内边距补偿 2 DIP 边框并隐藏纸面柔光，padding={probeCard.Padding}");
            Check(beforeSelectInner == afterSelectInner,
                $"多选不得引起卡内几何漂移：before={beforeSelectInner} | after={afterSelectInner}");
            Check(batchBanner.IsVisible && selectedCountText.Text == "已选择 2 条" &&
                  VisualDescendants<CheckBox>(probeCard).Single().IsChecked == false,
                "多选应显示批量横幅与数量且完成勾选框仍为空");

            // 取消选择，验证筛选无匹配 vs 真正空列表
            WindowValidationInput.RaisePreviewKey(activeCards[1], Key.Escape);
            SettleLayout(main);

            // =====================================================================
            // AC3：864x1000 视口 >= 345 DIP、720x560 滚至末项且工具条/搜索 0 DIP 漂移、
            //      140 字不挤操作、分钟与跨午夜刷新保活、无匹配 vs 空态、高对比往返
            // =====================================================================
            var noteRowsTop = Bounds(activeRows, listRegion).Top;
            var preferredRowsViewport = listRegion.ViewportHeight - noteRowsTop;
            report.WriteLine($"864x1000: listViewport={listRegion.ViewportHeight:F1} rowsTop={noteRowsTop:F1} rowsViewport={preferredRowsViewport:F1}");
            Check(preferredRowsViewport >= PreferredNotesViewportFloor,
                $"首选 864x1000 折叠态便签行视口必须 >= 345 DIP，actual={preferredRowsViewport:F1}");

            var toolbarBefore864 = Bounds(toolbar, root);
            var searchBefore864 = Bounds(searchBox, root);
            listRegion.ScrollToBottom();
            SettleLayout(main);
            var lastCard864 = activeCards[^1];
            var lastBounds864 = Bounds(lastCard864, listRegion);
            Check(listRegion.VerticalOffset > 0 &&
                  lastBounds864.Bottom <= listRegion.ViewportHeight + GeometryTolerance &&
                  Bounds(toolbar, root) == toolbarBefore864 &&
                  Bounds(searchBox, root) == searchBefore864,
                $"864x1000 滚至末项时末卡须完整可见且工具条/搜索 0 DIP 漂移：last={lastBounds864}");

            // 最小尺寸 720x560 压力：滚到末项、工具条与搜索 0 DIP 漂移、140 字正文与行内操作不重叠
            main.Width = 720;
            main.Height = 560;
            listRegion.ScrollToTop();
            Keyboard.ClearFocus();
            SettleLayout(main);
            Capture(main, "main-notes-coast-720");

            var toolbarBefore720 = Bounds(toolbar, root);
            var searchBefore720 = Bounds(searchBox, root);
            var longCard720 = activeCards.Single(c =>
                VisualDescendants<TextBlock>(c).Any(t => t.Uid == "NoteRowBodyText" && t.Text == Long140CharBody));
            var longBody720 = VisualDescendants<TextBlock>(longCard720).Single(t => t.Uid == "NoteRowBodyText");
            var longEdit720 = VisualDescendants<Button>(longCard720).Single(b => Equals(b.Content, "编辑"));
            var longDelete720 = VisualDescendants<Button>(longCard720).Single(b => Equals(b.Content, "删除"));
            var longBodyBounds720 = Bounds(longBody720, longCard720);
            var longEditBounds720 = Bounds(longEdit720, longCard720);
            var longDeleteBounds720 = Bounds(longDelete720, longCard720);
            Check(longBodyBounds720.Right <= longEditBounds720.Left - 11.5 &&
                  Math.Abs(longEdit720.ActualWidth - 64) <= GeometryTolerance &&
                  Math.Abs(longDelete720.ActualWidth - 64) <= GeometryTolerance &&
                  longDeleteBounds720.Right <= longCard720.ActualWidth - 10,
                $"720x560 下 140 字长便签行内编辑/删除不得挤压或与正文重叠：bodyR={longBodyBounds720.Right:F1}, editL={longEditBounds720.Left:F1}");

            listRegion.ScrollToBottom();
            SettleLayout(main);
            var lastCard720 = activeCards[^1];
            var lastBounds720 = Bounds(lastCard720, listRegion);
            report.WriteLine($"720x560: listViewport={listRegion.ViewportHeight:F1} offset={listRegion.VerticalOffset:F1} last={lastBounds720}");
            Check(listRegion.VerticalOffset > 0 &&
                  lastBounds720.Top >= -GeometryTolerance &&
                  lastBounds720.Bottom <= listRegion.ViewportHeight + GeometryTolerance &&
                  Bounds(toolbar, root) == toolbarBefore720 &&
                  Bounds(searchBox, root) == searchBefore720,
                $"720x560 最小尺寸须能完整滚到末条且固定工具条和搜索 0 DIP 漂移：last={lastBounds720}");

            // 回到 864x1000 验证分钟刷新与跨午夜刷新原位保活（焦点、选区、折叠、滚动）
            main.Width = 864;
            main.Height = 1000;
            SettleLayout(main);
            sections = GetDateSections(activeRows);
            var collapseBeforeTick = sections.Single(s => s.DateKey == "2026-07-10");
            collapseBeforeTick.Toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);

            var repeatCard = VisualDescendants<NoteSelectionCard>(activeRows).Single(c =>
                VisualDescendants<TextBlock>(c).Any(t => t.Uid == "NoteRowBodyText" && t.Text.Contains("周期巡检提醒便签")));
            var repeatSummary = VisualDescendants<TextBlock>(repeatCard)
                .Single(t => AutomationProperties.GetAutomationId(t) == MainWindow.NoteCardReminderSummaryAutomationId);
            var initialRepeatSummary = repeatSummary.Text;
            var todayHeadingBeforeMidnight = sections.Single(s => s.DateKey == "2026-07-17").Label.Text;

            var selectA = activeCards[2];
            var selectB = repeatCard;
            Keyboard.Focus(selectA);
            WindowValidationInput.RaisePreviewKey(selectA, Key.Space, ModifierKeys.Control);
            Keyboard.Focus(selectB);
            WindowValidationInput.RaisePreviewKey(selectB, Key.Space, ModifierKeys.Control);
            var focusedEdit = VisualDescendants<Button>(repeatCard).Single(b => Equals(b.Content, "编辑"));
            Keyboard.Focus(focusedEdit);
            listRegion.ScrollToVerticalOffset(120);
            SettleLayout(main);
            var offsetBeforeTick = listRegion.VerticalOffset;
            Check(ReferenceEquals(Keyboard.FocusedElement, focusedEdit) &&
                  offsetBeforeTick > 10 &&
                  selectedCountText.Text == "已选择 2 条",
                $"分钟/跨日刷新前置状态未建立：focus={Keyboard.FocusedElement}, offset={offsetBeforeTick:F1}, sel={selectedCountText.Text}");

            // 1) 分钟推进（跨越 c391-repeat 首次提醒 16:32 -> 下次 17:02）
            clock.UtcNow = BaseUtc.AddMinutes(2);
            main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
            SettleLayout(main);
            Check(repeatSummary.Text != initialRepeatSummary &&
                  ReferenceEquals(Keyboard.FocusedElement, focusedEdit) &&
                  VisualDescendants<Button>(activeRows).Contains(focusedEdit) &&
                  selectedCountText.Text == "已选择 2 条" &&
                  selectA.IsSelected && selectB.IsSelected &&
                  collapseBeforeTick.RowsHost.Visibility == Visibility.Collapsed &&
                  Math.Abs(listRegion.VerticalOffset - offsetBeforeTick) <= 0.1,
                $"分钟刷新须仅原位更新摘要并保留焦点/选区/折叠/滚动：before='{initialRepeatSummary}', after='{repeatSummary.Text}', offset={listRegion.VerticalOffset:F1}");

            // 2) 跨北京时间午夜（2026-07-17 23:59:30 -> 2026-07-18 00:00:30）
            clock.UtcNow = new DateTimeOffset(2026, 7, 17, 16, 0, 30, TimeSpan.Zero); // 2026-07-18 00:00:30 +08:00
            main.UpdateTime(ChinaStandardTime.ToBeijingTime(clock.UtcNow));
            SettleLayout(main);
            var todayHeadingAfterMidnight = sections.Single(s => s.DateKey == "2026-07-17").Label.Text;
            var calendarDayText = Get<TextBlock>("MainCalendarDay").Text;
            report.WriteLine($"midnight: '{todayHeadingBeforeMidnight}' -> '{todayHeadingAfterMidnight}', header='{calendarDayText}'");
            Check(todayHeadingBeforeMidnight.StartsWith("今天", StringComparison.Ordinal) &&
                  todayHeadingAfterMidnight.StartsWith("昨天", StringComparison.Ordinal) &&
                  calendarDayText.Contains("7 月 18 日", StringComparison.Ordinal) &&
                  ReferenceEquals(Keyboard.FocusedElement, focusedEdit) &&
                  VisualDescendants<Button>(activeRows).Contains(focusedEdit) &&
                  selectedCountText.Text == "已选择 2 条" &&
                  selectA.IsSelected && selectB.IsSelected &&
                  collapseBeforeTick.RowsHost.Visibility == Visibility.Collapsed &&
                  Math.Abs(listRegion.VerticalOffset - offsetBeforeTick) <= 0.1,
                $"跨午夜刷新须仅原位更新相对日期并保留焦点/选区/折叠/滚动：before='{todayHeadingBeforeMidnight}', after='{todayHeadingAfterMidnight}'");

            // 3) 系统高对比度往返：装饰/纸面微反光随系统对比度收起，退出后恢复暮色珠光与选中样式
            using (ApplicationTheme.OverrideHighContrastForValidation(true))
            {
                SettleLayout(main);
                var hcSheens = VisualDescendants<Border>(activeRows).Where(b => b.Uid == "NotePaperSheen").ToArray();
                Check(hcSheens.All(s => !s.IsVisible), "系统高对比度下便签纸面微反光必须收起");
                Check(selectedCountText.Text == "已选择 2 条" && collapseBeforeTick.RowsHost.Visibility == Visibility.Collapsed,
                    "系统高对比度切换不得丢失多选与日期组折叠状态");
            }
            theme.Apply();
            SettleLayout(main);
            Check(BrushColor(selectB.Background) == Color.FromRgb(0xE5, 0xDF, 0xFD) &&
                  BrushColor(selectB.BorderBrush) == Color.FromRgb(0x63, 0x54, 0x95) &&
                  BrushColor(activeCards[0].Background) == Color.FromRgb(0xFF, 0xFE, 0xFD) &&
                  VisualDescendants<Border>(activeCards[0]).SingleOrDefault(b => b.Uid == "NotePaperSheen") is { IsVisible: true },
                "退出系统高对比度后暮色珠光纸面、选中样式与微反光未完整恢复");

            // 清除选择并验证搜索无匹配状态
            Get<Button>("ClearSelectedNotesButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            searchBox.Text = NoMatchSearchTerm;
            WindowValidationInput.RaisePreviewKey(searchBox, Key.Enter);
            SettleLayout(main);
            Capture(main, "main-notes-nomatch");

            var emptyMsg = Get<TextBlock>("EmptyNotesMessage");
            var emptyHint = Get<TextBlock>("EmptyNotesHint");
            var addEmptyBtn = Get<Button>("AddEmptyNoteButton");
            var resetFilterBtn = Get<Button>("ResetEmptyNotesFiltersButton");
            Check(emptyMsg.IsVisible && emptyMsg.Text == "没有符合当前筛选条件的便签。" &&
                  !addEmptyBtn.IsVisible && resetFilterBtn.IsVisible,
                $"搜索无匹配应提示筛选无结果并提供重置入口：msg='{emptyMsg.Text}', add={addEmptyBtn.IsVisible}, reset={resetFilterBtn.IsVisible}");
            resetFilterBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            SettleLayout(main);
            Check(VisualDescendants<NoteSelectionCard>(activeRows).Count(c => c.IsVisible) == 14 - 4, // 2026-07-10 仍保持折叠
                "重置筛选后应恢复原有记录并保留已折叠日期组");

            // 独立空工作区验证「无记录」空态与「无匹配」区分
            var emptyWorkspace = DesktopWorkspace.Load(emptyPath, new SettingsStore(clock: new MutableClock(BaseUtc)));
            emptyMain = new MainWindow(emptyWorkspace, calendar, new DiagnosticLogger(emptyPath + ".jsonl"), effectiveAssetRoot)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20_000,
                Top = -20_000,
                Opacity = 0
            };
            using var emptyTracking = ValidationExercises.OverrideWindowTrackingCapacityForValidation(emptyMain, new Size(3840, 2160));
            emptyMain.Width = 864;
            emptyMain.Height = 1000;
            emptyMain.Show();
            emptyMain.ShowWorkspace(WorkspaceKind.Notes, immediateIndicator: true);
            emptyMain.UpdateTime(ChinaStandardTime.ToBeijingTime(BaseUtc));
            SettleLayout(emptyMain);
            Capture(emptyMain, "main-notes-empty");

            var emptyZeroMsg = (TextBlock)emptyMain.FindName("EmptyNotesMessage");
            var emptyZeroHint = (TextBlock)emptyMain.FindName("EmptyNotesHint");
            var emptyZeroAdd = (Button)emptyMain.FindName("AddEmptyNoteButton");
            var emptyZeroReset = (Button)emptyMain.FindName("ResetEmptyNotesFiltersButton");
            Check(emptyZeroMsg.IsVisible && emptyZeroMsg.Text == "还没有便签" &&
                  emptyZeroHint.IsVisible && emptyZeroAdd.IsVisible && !emptyZeroReset.IsVisible,
                $"零记录空态应区别于筛选无匹配并仅提供填写引导：msg='{emptyZeroMsg.Text}', add={emptyZeroAdd.IsVisible}, reset={emptyZeroReset.IsVisible}");

            report.WriteLine(failures.Count == 0 ? "PASS" : string.Join(Environment.NewLine, failures));
            return (failures.Count == 0, string.Join(" | ", failures));
        }
        finally
        {
            emptyMain?.Close();
            main?.Close();
            theme.Apply();
            DeleteSettingsFiles(path);
            DeleteSettingsFiles(emptyPath);
            if (File.Exists(path + ".jsonl")) File.Delete(path + ".jsonl");
            if (File.Exists(emptyPath + ".jsonl")) File.Delete(emptyPath + ".jsonl");
        }
    }

    private sealed record DateSectionHandle(string DateKey, Button Toggle, TextBlock Label, Border RowsHost, StackPanel Rows);

    private static DateSectionHandle[] GetDateSections(StackPanel container) =>
        container.Children.OfType<Grid>()
            .Where(g => g.Uid == "NoteDateTimelineSection")
            .Select(section =>
            {
                var toggle = VisualDescendants<Button>(section).Single(b => b.Uid == "NoteDateDisclosure");
                var label = VisualDescendants<TextBlock>(toggle).Single(t => t.Uid == "NoteDateLabel");
                var host = VisualDescendants<Border>(section).Single(b => b.Uid == "NoteDateRowsReveal");
                var rows = VisualDescendants<StackPanel>(host).Single(p => p.Uid == "NoteDateRows");
                return new DateSectionHandle((string)toggle.Tag, toggle, label, host, rows);
            })
            .ToArray();

    private static string SnapshotInnerBounds(NoteSelectionCard card, Grid layout)
    {
        var box = VisualDescendants<CheckBox>(card).Single();
        var body = VisualDescendants<TextBlock>(card).Single(t => t.Uid == "NoteRowBodyText");
        var edit = VisualDescendants<Button>(card).Single(b => Equals(b.Content, "编辑"));
        var delete = VisualDescendants<Button>(card).Single(b => Equals(b.Content, "删除"));
        static string Fmt(Rect r) => FormattableString.Invariant($"{r.Left:0.#},{r.Top:0.#},{r.Width:0.#},{r.Height:0.#}");
        return $"box={Fmt(Bounds(box, card))};body={Fmt(Bounds(body, card))};edit={Fmt(Bounds(edit, card))};del={Fmt(Bounds(delete, card))};layout={Fmt(Bounds(layout, card))}";
    }

    private static Color BrushColor(Brush? brush) =>
        brush is SolidColorBrush solid ? solid.Color : Colors.Transparent;

    private static double LinearChannel(byte channel)
    {
        var c = channel / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    private static double RelativeLuminance(Color c) =>
        0.2126 * LinearChannel(c.R) + 0.7152 * LinearChannel(c.G) + 0.0722 * LinearChannel(c.B);

    private static double ContrastRatio(Color first, Color second)
    {
        var l1 = RelativeLuminance(first);
        var l2 = RelativeLuminance(second);
        var bright = Math.Max(l1, l2);
        var dark = Math.Min(l1, l2);
        return (bright + 0.05) / (dark + 0.05);
    }

    private static double Gray(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
}
