using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using MinminCountdown.Core;
using MinminCountdown.WindowVerification;
using static MinminCountdown.WindowValidationInput;

namespace MinminCountdown;

internal static partial class ValidationReport
{
    // #387 复用参考帧的卡片绑定和实际合成像素。#365 仍逐像素比较有无正文的护板，
    // #319 仍走菜单方向键、Delete 正反例、Esc 返焦及 Enter 的编辑与删除确认。
    internal static class FloatingReadingScenario
    {
        private static readonly DateTimeOffset Now = new(2030, 7, 17, 8, 31, 24, TimeSpan.Zero);
        private const string Mask = "今日已赚 ¥••••";

        internal static void RunCards(ApplicationTheme theme) => Run(theme, (fixture, store, seed, folder) =>
        {
            var window = fixture.Floating;
            var cards = CaptureFloatingNoteCardBindings(window.FloatingRows, seed.Notes.ToDictionary(n => n.Id));
            Require(cards.Count == 14 && CalendarIndexStampTexts(cards[^1].Card).SequenceEqual(["无日期"]), "便签数量或无日期状态错误");
            var errors = new List<string>();
            void Probe(Action probe)
            {
                try { probe(); }
                catch (InvalidOperationException error) { errors.Add(error.Message); }
            }
            Snapshot(window, folder, "04-cards");
            Probe(() => VerifyVisibleWidth(window, cards[0], folder, "top"));
            Probe(() => VerifyColumns(cards, window.TaskWrap, seed.Tags));
            Probe(() => Require(cards.All(c => c.Card.Background is SolidColorBrush { Color: { R: 255, G: 254, B: 253, A: 255 } } &&
                c.BodyText.Foreground is SolidColorBrush { Color: { R: 49, G: 52, B: 86, A: 255 } }), "便签应为珍珠白纸面与暮蓝正文"));
            Probe(() => VerifyHandoff(window, cards, folder));
            Probe(() => VerifyVisibleWidth(window, cards[6], folder, "middle"));
            var scroll = window.FloatingBodyScroller;
            var reminder = cards[6].ReminderText ?? throw new InvalidOperationException("缺少提醒");
            window.ScrollBodyForValidation(scroll.VerticalOffset + BoundsIn(reminder, scroll).Top - 28);
            Snapshot(window, folder, "04-reminders");
            Probe(() => VerifyEdges(window, folder, "04-reminders"));
            Probe(() => VerifyReachableLines(window, cards.Skip(6).Take(2), folder));
            window.ScrollBodyForValidation(window.FloatingBodyScroller.ScrollableHeight);
            Snapshot(window, folder, "04-last");
            Probe(() => VerifyVisibleWidth(window, cards[^1], folder, "bottom"));
            Probe(() => VerifyMenuInterruption(window, More(cards[^1]), folder));
            if (!window.IsVisible) window.Show();
            window.Activate();
            window.CloseNoteOverflowMenu(immediate: true);
            Probe(() => VerifyCompletion(fixture, store, folder));
            Probe(() => VerifyLaterReminderEdit(fixture, seed.Notes[6]));
            if (errors.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
        });

        private static void Run(ApplicationTheme theme, Action<DualWindowValidationFixture, SettingsStore, CountdownSettings, string> exercise)
        {
            var seed = Seed();
            var store = new SettingsStore(clock: new ValidationClock(Now));
            try
            {
                using var motion = ApplicationTheme.OverrideAnimationPreferenceForValidation(true);
                theme.Apply();
                DualWindowValidationFixture.Run("floating-reading", fixture =>
                {
                    fixture.WriteTemporaryFile("holiday-cache/2030.json", FloatingIssue366CountdownScenario.BuildWeekdayCalendarJson(2030));
                    var load = fixture.Calendar.RefreshAsync(Now, CancellationToken.None);
                    Require(WaitUntil(Application.Current.Dispatcher, () => load.IsCompletedSuccessfully, 5000) &&
                        fixture.Calendar.State == "Ready", "隔离日历未就绪");
                    fixture.ShowWindows();
                    var window = fixture.Floating;
                    window.Activate();
                    window.UpdateTime(Now);
                    window.SettleScrollContextForValidation();
                    var folder = Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, "logs", "ui-captures",
                        $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfff}-issue387")).FullName;
                    try
                    {
                        SelectTab(window, window.FloatingNotesButton);
                        exercise(fixture, store, seed, folder);
                        return true;
                    }
                    finally
                    {
                        window.CloseNoteOverflowMenu(immediate: true);
                        ClosePopupForCleanup(fixture.Main.PreferencesPopup);
                    }
                }, store, seed);
            }
            finally { theme.Apply(); }
        }

        private static CountdownSettings Seed()
        {
            var tags = new[] { "周末计划", "胶片相机", "海边散步", "随身物品", "返程时间" }
                .Select((name, i) => new TagRecord($"tag-{i}", name, null)).ToArray();
            var notes = Enumerable.Range(1, 14).Select(i => new NoteRecord($"trip-{i}", i switch
            {
                1 => "去看海，记得带上胶片相机。",
                2 => "回家路上取冲洗好的照片。",
                7 or 8 => string.Concat(Enumerable.Repeat(i == 7 ? "沿着海岸慢慢走到车站" : "晚霞落下之前拍张合照", 14)),
                14 => "找回旧相册",
                _ => $"海边旅行清单第 {i} 项"
            }, i == 14 ? null : $"2030-07-{20 - i:00}", false, i == 7 ? tags.Select(t => t.Id).ToArray() : [],
                i switch
                {
                    1 => [new AbsoluteOnceReminderRule("camera", new DateTimeOffset(2030, 7, 18, 12, 0, 0, TimeSpan.Zero))],
                    2 => [new AbsoluteOnceReminderRule("photo", new DateTimeOffset(2030, 7, 17, 9, 45, 0, TimeSpan.Zero))],
                    7 => [new AbsoluteOnceReminderRule("return", new DateTimeOffset(2030, 7, 20, 11, 0, 0, TimeSpan.Zero)),
                          new AbsoluteOnceReminderRule("outbound", new DateTimeOffset(2030, 7, 19, 10, 0, 0, TimeSpan.Zero))],
                    _ => []
                })).ToList();
            notes.Add(new NoteRecord("done", "已完成的旧行程", "2030-07-21", true, [], NoReminder.Instance));
            return new CountdownSettings([], notes, tags, new CountdownPreferences("Second", 4910.04m,
                TimeSpan.FromHours(9), TimeSpan.FromHours(18)));
        }

        private static void VerifyReading(FloatingWindow window, CountdownSettings seed, string folder)
        {
            var root = window.TaskWrap;
            var scroll = window.FloatingBodyScroller;
            var rows = window.FloatingRows;
            var cards = CaptureFloatingNoteCardBindings(rows, seed.Notes.ToDictionary(n => n.Id));
            var viewport = Descendants<ScrollContentPresenter>(scroll).Single();
            var location = new Point(window.Left, window.Top);
            Require(cards.Select(c => c.Note.Id).SequenceEqual(seed.Notes.Take(14).Select(n => n.Id)) &&
                Descendants<CheckBox>(rows).Count() == 14 && !Descendants<ScrollViewer>(rows).Any() &&
                CalendarIndexStampTexts(cards[^1].Card).SequenceEqual(["无日期"]), "未完成列表、日期顺序或无日期状态错误");
            Require(scroll.ScrollableHeight > scroll.ViewportHeight && scroll.VerticalOffset == 0 &&
                FloatingLongNoteAnchorReachable(cards[0].Body, viewport, "Top"), "未从首卡开始阅读");
            var income = window.FloatingIncome;
            Require(income.IsInvokable && income.Text.Contains('¥') && income.Text != Mask &&
                Keyboard.Focus(income) == income, "已赚金额入口不可用");
            RaiseKey(income, Key.Space);
            window.SettleScrollContextForValidation();
            Require(scroll.VerticalOffset == 0, "切换遮罩带动列表滚动");
            var footer = Footer(window);
            var rail = RequiredFloatingScrollBarParts(scroll).HitRail;
            void Capture(string name)
            {
                Snapshot(window, folder, name);
                VerifyCoastComposition(window);
                var scene = CapturePlushScene(window.FloatingPlushScene);
                var visible = BoundsIn(viewport, root);
                Require(root.RenderSize == new Size(520, 390) && window.DuskPetals.IsVisible &&
                    new Point(window.Left, window.Top) == location && Footer(window).SequenceEqual(footer) &&
                    visible.Bottom <= footer.Min(r => r.Top) && rail.IsVisible && rail.IsHitTestVisible &&
                    AlphaAvoids(scene, [visible, BoundsIn(rail, root), .. footer], 32), $"{name} 阅读区或底栏漂移、被前景遮挡");
            }
            Capture("04-top");
            MeasureClockContrast(root, [cards[0].BodyText, income]);
            VerifyColumns(cards, root, seed.Tags);

            VerifyHandoff(window, cards, folder);
            Capture("04-middle");
            var trigger = More(cards[6]);
            RequireHit(window, trigger);
            Require(Keyboard.Focus(trigger) == trigger, "中段更多按钮未获焦");
            window.SettleScrollContextForValidation();
            var saved = scroll.VerticalOffset;
            SelectTab(window, window.FloatingCountdownsButton);
            Require(window.IncomeText == Mask, "切至倒计时泄露金额");
            SelectTab(window, window.FloatingNotesButton);
            window.UpdateTime(Now.AddSeconds(1));
            window.SettleScrollContextForValidation();
            Require(Keyboard.FocusedElement is Button { Tag: "trip-7" } focused &&
                WindowScenarioAccess.IsVisualDescendantOf(focused, rows) && Math.Abs(scroll.VerticalOffset - saved) <= .5,
                $"切回便签丢失中段更多按钮的焦点或位置 {saved} -> {scroll.VerticalOffset}");
            window.ScrollBodyForValidation(scroll.ScrollableHeight);
            Capture("04-bottom");
            var last = rows.Children.OfType<Border>().Last();
            Require(Math.Abs(scroll.VerticalOffset - scroll.ScrollableHeight) <= .5 &&
                FloatingLongNoteAnchorReachable(last, viewport, "Bottom"), "末卡不可达");
            VerifyMenuInterruption(window, Descendants<Button>(last).Single(), folder);
        }

        private static void VerifyHandoff(FloatingWindow window, IReadOnlyList<FloatingNoteCardBinding> cards, string folder)
        {
            var scroll = window.FloatingBodyScroller;
            var viewport = Descendants<ScrollContentPresenter>(scroll).Single();
            var current = cards[6];
            var next = cards[7];
            var middle = BoundsIn(current.Card, viewport).Top + 48;
            var edge = BoundsIn(current.Card, viewport).Bottom - current.DateStamp.ActualHeight / 2;
            var after = BoundsIn(next.Card, viewport).Top + 48;
            foreach (var offset in new[] { middle, edge, after, edge, middle })
            {
                window.ScrollBodyForValidation(offset);
                Require(Math.Abs(scroll.VerticalOffset - offset) <= .5, $"滚动未到达 {offset}");
                var first = offset == after ? next : current;
                var stamp = BoundsIn(first.DateStamp, viewport);
                var card = BoundsIn(first.Card, viewport);
                Require(card.Contains(stamp) && (offset == edge ? stamp.Top < 0 && stamp.Bottom <= card.Bottom : Math.Abs(stamp.Top) <= .5),
                    $"{first.Note.Id} 日期未随本卡交接 offset={offset} stamp={stamp} card={card}");
                if (offset == edge)
                    Require(BoundsIn(next.DateStamp, viewport).Top >= BoundsIn(next.Card, viewport).Top, "下一张日期越过本卡顶缘");
            }
            Snapshot(window, folder, "04-sticky");
            VerifyEdges(window, folder, "04-sticky");
        }

        private static void VerifyEdges(FloatingWindow window, string folder, string name)
        {
            var presenter = Descendants<ScrollContentPresenter>(window.FloatingBodyScroller).Single();
            var root = window.TaskWrap;
            var view = BoundsIn(presenter, root);
            var (pixels, stride) = GetBgra32Pixels(RenderVisualToBitmap(root, 520, 390));
            var rows = Enumerable.Range((int)Math.Floor(view.Bottom) - 3, 3).Select(y =>
                Enumerable.Range((int)Math.Ceiling(view.Left), (int)view.Width - 1).Count(x =>
                {
                    var i = y * stride + 4 * x;
                    return pixels[i + 3] > 192 && pixels[i] + pixels[i + 1] + pixels[i + 2] < 570;
                })).ToArray();
            var details = $"{name} viewport={view} bottomInk=[{string.Join(",", rows)}]";
            File.AppendAllText(Path.Combine(folder, "layout.txt"), details + Environment.NewLine);
            Require(rows.All(count => count == 0), $"视口下沿露出文字或标签残边 {details}");
        }

        private static void VerifyReachableLines(FloatingWindow window, IEnumerable<FloatingNoteCardBinding> cards, string folder)
        {
            var scroll = window.FloatingBodyScroller;
            var root = window.TaskWrap;
            var viewport = BoundsIn(Descendants<ScrollContentPresenter>(scroll).Single(), root);
            foreach (var card in cards)
            {
                var spans = new List<Rect>();
                foreach (var block in card.Body.Children.OfType<TextBlock>().Where(t => t.IsVisible))
                {
                    var bounds = BoundsIn(block, card.Body);
                    var lines = (int)Math.Round(bounds.Height / block.LineHeight);
                    Require(lines >= 2, $"长卡应有多行 {block.Text}");
                    for (var i = 0; i < lines; ++i)
                        spans.Add(new Rect(bounds.X, bounds.Y + i * block.LineHeight, bounds.Width, block.LineHeight));
                }
                var tags = Descendants<Border>(card.Body).Where(b => AutomationProperties.GetAutomationId(b) == "SharedTagChip");
                spans.AddRange(tags.Select(tag => BoundsIn(tag, card.Body)));
                var origin = BoundsIn(card.Body, scroll).Y + scroll.VerticalOffset;
                foreach (var span in spans)
                {
                    window.ScrollBodyForValidation(origin + span.Top - 34);
                    var row = card.Body.TransformToAncestor(root).TransformBounds(span);
                    Require(row.Top > BoundsIn(card.DateStamp, root).Bottom && viewport.Contains(row), $"行超出阅读区 {row}");
                    var (pixels, stride) = GetBgra32Pixels(RenderVisualToBitmap(root, 520, 390));
                    var ink = 0;
                    for (var y = (int)Math.Ceiling(row.Top) + 2; y < row.Bottom - 2; ++y)
                    for (var x = (int)Math.Ceiling(row.Left); x < row.Right; ++x)
                    {
                        var p = y * stride + x * 4;
                        if (pixels[p] + pixels[p + 1] + pixels[p + 2] < 480) ink++;
                    }
                    Require(ink > 5, $"{card.Note.Id} 正文、提醒或标签笔画不可达 {row} ink={ink}");
                }
                File.AppendAllText(Path.Combine(folder, "layout.txt"), $"{card.Note.Id} readable={spans.Count}\n");
            }
        }

        private static void VerifyVisibleWidth(FloatingWindow window, FloatingNoteCardBinding card, string folder, string state)
        {
            var root = window.TaskWrap;
            var scroll = window.FloatingBodyScroller;
            var presenter = Descendants<ScrollContentPresenter>(scroll).Single();
            var bar = RequiredFloatingScrollBarParts(scroll);
            var view = BoundsIn(presenter, root);
            var details = new List<string> { $"{state} {card.Note.Id} offset={scroll.VerticalOffset:0.###}/{scroll.ScrollableHeight:0.###} dpi={VisualTreeHelper.GetDpi(root).PixelsPerInchX}" };
            for (FrameworkElement? parent = card.Card; parent is not null; parent = VisualTreeHelper.GetParent(parent) as FrameworkElement)
            {
                var bounds = BoundsIn(parent, root);
                var clip = VisualTreeHelper.GetClip(parent);
                if (parent.ClipToBounds) view.Intersect(bounds);
                if (clip is not null) view.Intersect(parent.TransformToVisual(root).TransformBounds(clip.Bounds));
                details.Add($"{parent.GetType().Name} {parent.Name} bounds={bounds} min={parent.MinWidth} margin={parent.Margin} clipToBounds={parent.ClipToBounds} clip={clip?.Bounds} visible={view}");
                if (parent == root) break;
            }
            var rail = BoundsIn(bar.HitRail, root);
            var more = More(card);
            var paper = BoundsIn(card.Card, root);
            var check = BoundsIn(card.Completion, root);
            var trigger = BoundsIn(more, root);
            details.Add($"scrollbar={BoundsIn(bar.ScrollBar, root)} min={bar.ScrollBar.MinWidth} rail={rail} body={BoundsIn(card.Body, root)} check={check} more={trigger}");
            var missed = new List<Point>();
            foreach (var target in new FrameworkElement[] { card.Completion, more })
            {
                var command = BoundsIn(target, root);
                foreach (var x in new[] { command.Left + 1, command.Left + command.Width / 2, command.Right - 1 })
                foreach (var y in new[] { command.Top + 1, command.Top + command.Height / 2, command.Bottom - 1 })
                {
                    var point = new Point(x, y);
                    if (root.InputHitTest(point) is not DependencyObject hit || !WindowScenarioAccess.IsVisualDescendantOf(hit, target))
                        missed.Add(point);
                }
            }
            var center = (paper.Left + paper.Right) / 2;
            var result = $"{state} center={center:0.###} paperWidth={paper.Width:0.###} visibleWidth={view.Width:0.###} railGap={rail.Left-paper.Right:0.###} missed={missed.Count}/18 {string.Join(" ", missed)}";
            details.Add(result);
            File.AppendAllLines(Path.Combine(folder, "layout.txt"), details);
            Require(missed.Count == 0 && view.Contains(check) && view.Contains(trigger) &&
                new[] { check, trigger }.All(r => r.Width >= 36 && r.Height >= 36) && Math.Abs(check.Y - trigger.Y) <= .5 &&
                Math.Abs(center - root.ActualWidth / 2) <= .5 && Math.Abs(paper.Width - 319) <= .5 &&
                view.Width >= paper.Width - .5 && rail.Left > paper.Right && bar.ScrollBar.IsVisible &&
                (state != "top" || scroll.VerticalOffset == 0 && view.Top <= paper.Top + .5) &&
                (state != "bottom" || Math.Abs(scroll.VerticalOffset - scroll.ScrollableHeight) <= .5 && view.Bottom >= paper.Bottom - .5),
                $"纸面或操作区错位、裁切或无法命中 {result}");
        }

        private static void VerifyColumns(IReadOnlyList<FloatingNoteCardBinding> cards, Grid root, IReadOnlyList<TagRecord> tags)
        {
            var axis = BoundsIn(cards[0].BodyText, root);
            var paper = BoundsIn(cards[0].Card, root);
            foreach (var item in cards)
            {
                var card = BoundsIn(item.Card, root);
                var body = BoundsIn(item.BodyText, root);
                var check = BoundsIn(item.Completion, root);
                var more = BoundsIn(More(item), root);
                Require(Math.Abs(card.Left - paper.Left) <= .5 && Math.Abs(card.Right - paper.Right) <= .5 &&
                    Math.Abs(body.Left - axis.Left) <= .5 && Math.Abs(body.Right - axis.Right) <= .5 &&
                    check.Right <= body.Left + .5 && body.Right <= more.Left + .5 && card.Contains(body) &&
                    item.BodyText.FontSize >= 13 && item.BodyText.IsVisible && !item.DateStamp.IsHitTestVisible,
                    $"{item.Note.Id} 正文或两侧命令错位 {check} {body} {more}");
            }
            var longCard = cards[6];
            var text = longCard.BodyText;
            var reminder = longCard.ReminderText;
            var chips = Descendants<Border>(longCard.Body).Where(b => AutomationProperties.GetAutomationId(b) == "SharedTagChip").ToArray();
            Require(text.Text.Length == 140 && text.TextWrapping == TextWrapping.Wrap && TextWouldNaturallyWrap(text) &&
                reminder is { IsVisible: true, TextWrapping: TextWrapping.Wrap } && reminder.Text.Contains("7 月 19 日 18:00") &&
                reminder.Text.Contains("7 月 20 日 19:00") && TextWouldNaturallyWrap(reminder) &&
                BoundsIn(text, root).Bottom <= BoundsIn(reminder, root).Top &&
                chips.Select(c => c.Uid).Order().SequenceEqual(tags.Select(t => t.Id).Order()) &&
                chips.All(c => c.IsVisible && BoundsIn(c, root).Top >= BoundsIn(reminder, root).Bottom &&
                    BoundsIn(longCard.Body, root).Contains(BoundsIn(c, root))) &&
                chips.Select(c => BoundsIn(c, root).Top).Distinct().Count() > 1,
                $"140 字正文、双提醒或多标签未完整换行：{text.Text.Length} 字，{reminder?.Text}，{chips.Length} 标签");
        }

        private static Button More(FloatingNoteCardBinding card) => Descendants<Button>(card.Card).Single();

        private static Rect[] Footer(FloatingWindow window)
        {
            var income = window.FloatingIncome;
            Require(income.Text == Mask && AutomationProperties.GetName(income) == Mask && income.IsInvokable,
                "金额遮罩或朗读未保持");
            var commands = new FrameworkElement[] { window.FloatingAddNoteToggle, window.FloatingSearchNotes, window.FloatingOpenSettings, income };
            foreach (var command in commands) RequireHit(window, command);
            var bounds = commands.Select(c => BoundsIn(c, window.TaskWrap)).ToArray();
            Require(bounds[0].Right <= bounds[1].Left && bounds[1].Right <= bounds[2].Left &&
                bounds.Take(3).All(r => r.Height >= 36 && r.Bottom <= bounds[3].Top), "底栏命令与金额入口重叠");
            return bounds;
        }

        private static void RequireHit(FloatingWindow window, FrameworkElement command)
        {
            var root = window.TaskWrap;
            var bounds = BoundsIn(command, root);
            var center = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
            Require(command.IsVisible && command.IsEnabled && new Rect(root.RenderSize).Contains(bounds) &&
                root.InputHitTest(center) is DependencyObject hit && WindowScenarioAccess.IsVisualDescendantOf(hit, command),
                $"{AutomationProperties.GetName(command)} 未命中 {bounds}");
        }

        private static void SelectTab(FloatingWindow window, ToggleButton tab)
        {
            RequireHit(window, tab);
            Require(Keyboard.Focus(tab) == tab, "无法聚焦页签");
            RaisePreviewKey(tab, Key.Space);
            RaiseKey(tab, Key.Space);
            window.SettleScrollContextForValidation();
            Require(tab.IsChecked == true && window.FloatingNotesButton.IsChecked != window.FloatingCountdownsButton.IsChecked, "键盘未切页");
        }

        private static void VerifyMenuInterruption(FloatingWindow window, Button trigger, string folder)
        {
            RequireHit(window, trigger);
            Require(Keyboard.Focus(trigger) == trigger, "末卡菜单无法获焦");
            RaiseKey(trigger, Key.Enter);
            window.SettleScrollContextForValidation();
            var menu = FloatingNoteOverflowMenuScenario.FindOpenContextMenu() ?? throw new InvalidOperationException("末卡没有原生菜单");
            Require(menu.PlacementTarget == trigger && menu.Items.OfType<MenuItem>().Select(i => i.Header).SequenceEqual(["编辑", "删除"]),
                "末卡菜单对象或命令错误");
            using (AcquireContextMenuInputForValidation(menu))
            {
                var edit = menu.Items.OfType<MenuItem>().First();
                if (!edit.IsKeyboardFocused)
                {
                    Keyboard.Focus(menu);
                    RaiseKey(menu, Key.Down);
                    window.SettleScrollContextForValidation();
                }
                Require(edit.IsKeyboardFocused && edit.IsHighlighted, "末卡菜单首项未获得焦点");
                WriteNewPng(Path.Combine(folder, "33-menu.png"), RenderVisualToBitmap(menu,
                    (int)Math.Ceiling(menu.ActualWidth), (int)Math.Ceiling(menu.ActualHeight)));
                window.Hide();
                window.SettleScrollContextForValidation();
                Require(!menu.IsOpen && menu.PlacementTarget is null && !menu.IsMouseCaptureWithin &&
                    !menu.IsKeyboardFocusWithin && window.FindActiveNoteOverflowMenu() is null,
                    $"隐藏后菜单仍持有命中层或焦点 open={menu.IsOpen} placement={menu.PlacementTarget} capture={menu.IsMouseCaptureWithin} focus={menu.IsKeyboardFocusWithin}");
            }
            window.Show();
            window.Activate();
            window.SettleScrollContextForValidation();
            Require(window.FindActiveNoteOverflowMenu() is null, "恢复后重新打开了旧菜单");
            RequireHit(window, window.FloatingAddNoteToggle);
        }

        private static void VerifyCompletion(DualWindowValidationFixture fixture, SettingsStore store, string folder)
        {
            var window = fixture.Floating;
            window.ScrollBodyForValidation(0);
            var rows = window.FloatingRows;
            NoteCompletionExit? Exit() => AdornerLayer.GetAdornerLayer(window.FloatingBodyScroller)?
                .GetAdorners(window.FloatingBodyScroller)?.OfType<NoteCompletionExit>().SingleOrDefault();
            var first = rows.Children.OfType<Border>().First();
            var check = Descendants<CheckBox>(first).Single();
            RequireHit(window, check);
            var blocker = fixture.SettingsPath + ".tmp";
            Directory.CreateDirectory(blocker);
            try
            {
                Require(ClickForFocusValidation(check, pumpAfterRelease: false) && Exit() is null, "完成指针未命中或失败时提前离场");
                window.SettleScrollContextForValidation();
                var error = AutomationProperties.GetHelpText(check);
                Require(check.IsChecked == false && check.IsKeyboardFocused && rows.Children.Contains(first) &&
                    !string.IsNullOrWhiteSpace(error) && Descendants<TextBlock>(first).Any(t => t.IsVisible && t.Text == error) &&
                    fixture.Workspace.UndoOffer is null && !store.Load(fixture.SettingsPath).Settings.Notes.Single(n => n.Id == "trip-1").IsCompleted &&
                    Exit() is null,
                    "写入失败未保留原卡、错误和重试焦点，或提前离场");
                Snapshot(window, folder, "04-write-error");
            }
            finally { Directory.Delete(blocker, recursive: false); }

            var oldTop = BoundsIn(first, window.FloatingBodyScroller).Top;
            Require(ClickForFocusValidation(check, pumpAfterRelease: false) && Exit() is { IsHitTestVisible: false }, "无法从原卡重试或未产生离场层");
            Require(WaitUntil(window.Dispatcher, () => Exit() is null), "完成后离场未结束");
            window.SettleScrollContextForValidation();
            var next = rows.Children.OfType<Border>().First();
            var top = BoundsIn(next, window.FloatingBodyScroller).Top;
            Snapshot(window, folder, "04-completed");
            Require(store.Load(fixture.SettingsPath).Settings.Notes.Single(n => n.Id == "trip-1").IsCompleted &&
                fixture.Workspace.UndoOffer?.Surface == WorkspaceUndoSurface.Floating, "重试未落盘或未提供撤销");
            Require(Descendants<CheckBox>(rows).Count() == 13 && Descendants<CheckBox>(next).Single().Tag is "trip-2", "重试后补位顺序错误");
            Require(Math.Abs(top - oldTop) <= .5, $"重试后次卡未原位补齐 {oldTop} -> {top}");
            Require(InvokeButton(window.FloatingDeleteUndoButton), "无法撤销完成");
            window.SettleScrollContextForValidation();
            Require(Descendants<CheckBox>(rows).Count() == 14, "撤销未恢复原列表");
        }

        private static void VerifyLaterReminderEdit(DualWindowValidationFixture fixture, NoteRecord original)
        {
            var window = fixture.Floating;
            var workspace = fixture.Workspace;
            var updated = new AbsoluteOnceReminderRule("return", new DateTimeOffset(2030, 7, 20, 13, 15, 0, TimeSpan.Zero));
            EmptyStateScenarioSupport.Apply(workspace, new SaveNoteChange(original.Id, original.Text, new DateTime(2030, 7, 13),
                false, original.TagIds, [updated, original.ReminderRules[1]]), window.Dispatcher);
            var cards = CaptureFloatingNoteCardBindings(window.FloatingRows, workspace.Snapshot.Settings.Notes.ToDictionary(n => n.Id));
            var summary = cards.Single(c => c.Note.Id == original.Id).ReminderText?.Text;
            Require(summary is not null && summary.StartsWith("下次提醒：7 月 19 日 18:00", StringComparison.Ordinal) &&
                summary.Contains("7 月 20 日 21:15") && !summary.Contains("19:00"), $"仅编辑第二条提醒未刷新 {summary}");
            var count = window.FloatingNextReminderComputationCountForValidation;
            window.UpdateTime(Now.AddSeconds(2));
            Require(window.FloatingNextReminderComputationCountForValidation == count, "同一分钟稳定刷新重算了提醒");
        }

        private static void VerifyEmptyAndCommands(DualWindowValidationFixture fixture, SettingsStore store, string folder)
        {
            var window = fixture.Floating;
            var workspace = fixture.Workspace;
            EmptyStateScenarioSupport.Apply(workspace, new SetNotesCompletionChange(
                workspace.Snapshot.VisibleActiveNotes.Select(n => n.Id).ToArray(), true), window.Dispatcher);
            window.SettleScrollContextForValidation();
            Require(!Descendants<CheckBox>(window.FloatingRows).Any() && !Descendants<Button>(window.FloatingRows).Any() &&
                Descendants<TextBlock>(window.FloatingRows).Single(t => t.IsVisible).Text == "还没有待办便签。", "空列表出现伪记录");
            Footer(window);
            Snapshot(window, folder, "04-empty");
            Require(InvokeButton(window.FloatingAddNoteToggle), "无法打开新增");
            window.SettleScrollContextForValidation();
            Require(window.FloatingNoteText.IsVisible, "未展开便签表单");
            window.FloatingNoteText.Text = "预约冲洗照片";
            RequireHit(window, window.FloatingAddNote);
            Require(InvokeButton(window.FloatingAddNote), "无法新增便签");
            window.SettleScrollContextForValidation();
            Require(store.Load(fixture.SettingsPath).Settings.Notes.Single(n => !n.IsCompleted).Text == "预约冲洗照片" &&
                InvokeButton(window.FloatingSearchNotes), "新增未写入或搜索未打开");
            window.SettleScrollContextForValidation();
            Require(window.FloatingNoteSearch.IsKeyboardFocused && RaisePreviewKey(window.FloatingNoteSearch, Key.Escape), "搜索未聚焦或未收起");
            window.SettleScrollContextForValidation();
            fixture.Main.Hide();
            Require(InvokeButton(window.FloatingOpenSettings) && WaitUntil(window.Dispatcher, () =>
                fixture.Main.IsVisible && fixture.Main.PreferencesPopup.IsOpen), "设置未打开管理窗口的显示设置");
        }

        private static void Snapshot(FloatingWindow window, string folder, string name) =>
            WriteNewPng(Path.Combine(folder, name + ".png"), RenderVisualToBitmap(window.TaskWrap, 520, 390));

        private static void Require(bool condition, string error)
        {
            if (!condition) throw new InvalidOperationException($"#387 {error}");
        }
    }
}
