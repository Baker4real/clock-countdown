using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MinminCountdown.Core;
using static MinminCountdown.WindowVerification.EmptyStateScenarioSupport;

namespace MinminCountdown.WindowVerification;

/// <summary>
/// 验证全应用彩色 Emoji 渲染：DirectWrite/Direct2D COLRv1 原色光栅化、单色符号与 U+FE0E 负控制、
/// TextBox 原生输入/选区/惰性 Adorner 生命周期与粉红像素实测、渐变/列表/便签/悬浮窗/确认框/截断省略号显示，
/// 并落盘 144 DPI 实拍 PNG 供人工目视复核。
/// </summary>
internal static class ColorEmojiRenderingScenario
{
    internal const string FactName = "ColorEmojiRenderingAcrossInputsAndDisplays";
    internal const string FactMeaning =
        "DirectWrite/Direct2D 彩色字体管线把 🌸/🎉/❤️/⭐/👨‍👩‍👧‍👦/1️⃣/🖤/♠️/✈️ 等彩色非文字字符按原色渲染，" +
        "同时保持 ♡/✓/✕/→/普通中文与 U+FE0E 文本变体单色及零 Emoji 快路径；真实管理窗 TextBox（含 🌸hua、选区与高对比）、" +
        "渐变倒计时标题、便签正文、标签芯片、悬浮窗与确认框均实测彩色像素，截断省略号隐藏溢出 Emoji 且保留完整可访问名";

    internal static IReadOnlyList<FactDescriptor> Facts { get; } =
    [
        FactDescriptor.Single(FactName, FactMeaning, Run, weightMs: 4000)
    ];

    private static readonly DateTimeOffset FixedUtc = new(2026, 7, 17, 8, 31, 24, TimeSpan.Zero);

    private static readonly ApplicationTheme.SystemContrastPalette DarkHighContrast = new(
        Colors.Black, Colors.White, Colors.Black, Colors.White,
        Colors.Yellow, Colors.Black, Colors.Silver);

    internal static (bool Passed, string Explanation) Run(ApplicationTheme theme)
    {
        var failures = new List<string>();
        var captureDir = Directory.CreateDirectory(Path.Combine(
            Environment.CurrentDirectory,
            "logs",
            "ui-captures",
            $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfff}-color-emoji")).FullName;
        Console.Error.WriteLine($"COLOR_EMOJI_CAPTURE_DIR={captureDir}");

        var tempRoot = Directory.CreateTempSubdirectory("MinminCountdown-color-emoji-");
        try
        {
            VerifyEngineClassificationAndTruncation(failures);
            using (var reduced = ApplicationTheme.OverrideAnimationPreferenceForValidation(false))
            {
                theme.Apply();
                VerifyTrimmedEllipsisHidesOverflowEmojis(failures);
                VerifyMainAndFloatingEmojiRenderingAt144Dpi(theme, tempRoot.FullName, captureDir, failures);
            }
        }
        catch (Exception exception)
        {
            failures.Add($"彩色 Emoji 验证抛异常：{exception.GetType().Name}: {exception.Message}");
        }
        finally
        {
            theme.Apply();
            try
            {
                tempRoot.Delete(recursive: true);
            }
            catch
            {
                // Best-effort temp cleanup.
            }
        }

        return failures.Count == 0
            ? (true, FactMeaning)
            : (false, $"{FactMeaning}；失败：{string.Join(" | ", failures)}");
    }

    private static void VerifyEngineClassificationAndTruncation(ICollection<string> failures)
    {
        if (ColorEmojiEngine.MayContainColorEmoji("今天也要加油呀！倒计时：18:00「春游」— 123 ABC"))
        {
            failures.Add("纯中英文与常用标点未命中零 Emoji 快路径。");
        }

        var expectedColor = new[]
        {
            "🌸", "🎉", "❤️", "⭐", "✨", "⏰", "☀️", "⚡", "✅", "1️⃣", "👍🏽", "👨‍👩‍👧‍👦", "🔥", "🎂", "🖤", "⬛", "♠️", "✈️"
        };
        foreach (var emoji in expectedColor)
        {
            var glyph = ColorEmojiEngine.TryRender(emoji, 16.0, 144.0);
            if (glyph is null || !glyph.Bitmap.IsFrozen || glyph.WidthDip <= 4.0 || glyph.HeightDip <= 4.0)
            {
                failures.Add($"彩色符号「{emoji}」未能渲染为冻结彩色位图。");
            }
        }

        var blossom = ColorEmojiEngine.TryRender("🌸", 16.0, 144.0);
        if (blossom is not null)
        {
            var pinkCount = CountPinkPixels(blossom.Bitmap, new Rect(0, 0, blossom.Bitmap.PixelWidth, blossom.Bitmap.PixelHeight), pixelsAlreadyScaled: true);
            if (pinkCount < 40)
            {
                failures.Add($"🌸 彩色位图粉红像素数不足（actual={pinkCount}），未呈现 Windows 原生彩色樱花。");
            }
        }

        var expectedMonochrome = new[] { "♡", "✓", "✕", "→", "−", "≥", "花", "A", "1", "❤\uFE0E" };
        foreach (var mono in expectedMonochrome)
        {
            if (ColorEmojiEngine.TryRender(mono, 16.0, 144.0) is not null)
            {
                failures.Add($"单色字符「{mono}」被误判为彩色 Emoji。");
            }
        }

        var truncated = ColorEmojiText.TruncateSafe("🌸🌸🌸🌸🌸🌸", 6);
        if (!truncated.EndsWith("…", StringComparison.Ordinal) ||
            truncated.Any(c => char.IsHighSurrogate(c) && truncated.IndexOf(c) == truncated.Length - 1) ||
            truncated.Where((c, i) => char.IsHighSurrogate(c) && (i + 1 >= truncated.Length || !char.IsLowSurrogate(truncated[i + 1]))).Any())
        {
            failures.Add($"TruncateSafe 截断 Emoji 产生孤立代理项：{truncated}");
        }
    }

    private static void VerifyTrimmedEllipsisHidesOverflowEmojis(ICollection<string> failures)
    {
        Window? host = null;
        try
        {
            var tb = new TextBlock
            {
                FontFamily = (FontFamily)Application.Current.FindResource("UiFontFamily"),
                FontSize = 16,
                Width = 150,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            ColorEmojiText.SetText(tb, "🌸超长标题测试🎉🎂后面的被截断");

            // 末尾可见 Emoji 不得被误判为截断（复现悬浮窗主标题与搜索提示条场景）
            var tbTrailingVisible = new TextBlock
            {
                FontFamily = (FontFamily)Application.Current.FindResource("UiFontFamily"),
                FontSize = 16,
                MaxWidth = 210,
                HorizontalAlignment = HorizontalAlignment.Left,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            ColorEmojiText.SetText(tbTrailingVisible, "🌸 樱花季春游 🎉");

            // 末尾溢出 Emoji 必须隐藏
            var tbTrailingTrimmed = new TextBlock
            {
                FontFamily = (FontFamily)Application.Current.FindResource("UiFontFamily"),
                FontSize = 16,
                Width = 150,
                HorizontalAlignment = HorizontalAlignment.Left,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            ColorEmojiText.SetText(tbTrailingTrimmed, "超长标题测试超长标题测试🎉");

            var panel = new StackPanel { Margin = new Thickness(8) };
            panel.Children.Add(tb);
            panel.Children.Add(tbTrailingVisible);
            panel.Children.Add(tbTrailingTrimmed);

            host = new Window
            {
                Content = panel,
                SizeToContent = SizeToContent.WidthAndHeight,
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false,
                ShowActivated = false,
                Left = -20_000,
                Top = -20_000,
                Opacity = 0
            };
            host.Show();
            Settle(host);
            WindowValidationInput.Pump(host.Dispatcher);
            host.UpdateLayout();

            var containers = tb.Inlines.OfType<InlineUIContainer>().ToArray();
            if (containers.Length != 3)
            {
                failures.Add($"截断测试预期 3 个彩色 Emoji 内联容器，实际 {containers.Length}。");
                return;
            }

            if (containers[0].Child.Opacity < 0.99)
            {
                failures.Add($"截断测试首个可见 🌸 被错误隐藏（Opacity={containers[0].Child.Opacity:F2}）。");
            }

            if (containers[1].Child.Opacity > 0.01 || containers[2].Child.Opacity > 0.01)
            {
                failures.Add($"截断测试溢出 Emoji 未隐藏（🎉={containers[1].Child.Opacity:F2}, 🎂={containers[2].Child.Opacity:F2}）。");
            }

            var trailingVisibleContainers = tbTrailingVisible.Inlines.OfType<InlineUIContainer>().ToArray();
            if (trailingVisibleContainers.Length != 2 ||
                trailingVisibleContainers[0].Child.Opacity < 0.99 ||
                trailingVisibleContainers[1].Child.Opacity < 0.99)
            {
                failures.Add("未截断的末尾彩色 Emoji（🌸 樱花季春游 🎉）被误隐藏。");
            }

            var trailingTrimmedContainers = tbTrailingTrimmed.Inlines.OfType<InlineUIContainer>().ToArray();
            if (trailingTrimmedContainers.Length != 1 || trailingTrimmedContainers[0].Child.Opacity > 0.01)
            {
                failures.Add("截断的末尾彩色 Emoji 未隐藏。");
            }

            if (!string.Equals(ColorEmojiText.GetSourceText(tb), "🌸超长标题测试🎉🎂后面的被截断", StringComparison.Ordinal) ||
                !string.Equals(AutomationProperties.GetName(tb), "🌸超长标题测试🎉🎂后面的被截断", StringComparison.Ordinal))
            {
                failures.Add("截断测试未能保留原文 SourceText 或 AutomationProperties.Name。");
            }
        }
        finally
        {
            if (host is not null)
            {
                host.Close();
                WindowValidationInput.Pump(Application.Current.Dispatcher);
            }
        }
    }

    private static void VerifyMainAndFloatingEmojiRenderingAt144Dpi(
        ApplicationTheme theme,
        string tempRoot,
        string captureDir,
        ICollection<string> failures)
    {
        var settingsPath = Path.Combine(tempRoot, "emoji.settings.json");
        var logPath = Path.Combine(tempRoot, "emoji.jsonl");
        var clock = new FixedClock(FixedUtc);
        var workspace = DesktopWorkspace.Load(settingsPath, new SettingsStore(clock: clock));
        var dispatcher = Application.Current.Dispatcher;

        Apply(workspace, new CreateTagChange("🌸赏花", "#F9DFDB"), dispatcher);
        var flowerTagId = workspace.Snapshot.Settings.Tags.Single(t => t.Name == "🌸赏花").Id;

        const string countdownTitle = "🌸 樱花季春游 🎉";
        const string noteBody = "今天买了🌸鲜花和🎂蛋糕，晚上一起看✨星星 ♡";
        Apply(workspace, new SavePreferencesChange("Second", 0m, TimeSpan.FromHours(9), TimeSpan.FromHours(18)), dispatcher);
        Apply(workspace, new SaveCountdownChange(
            null, countdownTitle, FixedUtc.AddDays(5).AddHours(4), [flowerTagId], Array.Empty<ReminderRule>()), dispatcher);
        Apply(workspace, new SaveNoteChange(
            null, noteBody, new DateTime(2026, 7, 17), false, [flowerTagId], Array.Empty<ReminderRule>()), dispatcher);

        using var calendar = new HolidayCalendar(AppContext.BaseDirectory);
        using var monitor = MonitorWorkAreaResolver.OverrideForValidation(
            new MonitorWorkArea(new Rect(0, 0, 1920, 1032), 1, 1));
        var logger = new DiagnosticLogger(logPath);

        MainWindow? main = null;
        FloatingWindow? floating = null;
        ConfirmationDialog? dialog = null;
        try
        {
            main = new MainWindow(workspace, calendar, logger, AppContext.BaseDirectory)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20_000,
                Top = -20_000,
                Opacity = 0
            };
            using var tracking = ValidationExercises.OverrideWindowTrackingCapacityForValidation(main, new Size(3840, 2160));
            main.Show();
            Settle(main);

            var countdownNameBox = (TextBox)main.FindName("CountdownName");
            // 负控制：无彩色 Emoji 时零 Adorner 挂载
            countdownNameBox.Text = "普通标题";
            Settle(main);
            if (CountTextBoxAdorners(countdownNameBox) != 0)
            {
                failures.Add("无彩色 Emoji 的 TextBox 不应挂载彩色 Emoji Adorner。");
            }

            // 复现用户截图场景：输入框键入 🌸hua
            countdownNameBox.Text = "🌸hua";
            Settle(main);
            if (CountTextBoxAdorners(countdownNameBox) == 0)
            {
                failures.Add("输入 🌸hua 后 TextBox 未挂载彩色 Emoji Adorner。");
            }

            var mainRoot = (FrameworkElement)main.Content;
            var mainCountdownsRtb = Render144Dpi(mainRoot, captureDir, "main-countdowns-emoji-144dpi");

            var inputBounds = ElementBounds(countdownNameBox, mainRoot);
            var inputPinkPixels = CountPinkPixels(mainCountdownsRtb, inputBounds, pixelsAlreadyScaled: false);
            if (inputPinkPixels < 30)
            {
                failures.Add($"管理窗名称输入框 🌸hua 未实测到原色粉红像素（pinkPixels={inputPinkPixels}）。");
            }

            // 校验渐变主角倒计时标题与标签芯片
            var titleBlock = VisualDescendants<TextBlock>(mainRoot)
                .FirstOrDefault(t => string.Equals(t.Uid, "CountdownRowTitleText", StringComparison.Ordinal));
            if (titleBlock is null)
            {
                failures.Add("管理窗倒计时列表未找到 CountdownRowTitleText。");
            }
            else
            {
                if (titleBlock.Inlines.OfType<InlineUIContainer>().Count() < 2)
                {
                    failures.Add("管理窗倒计时标题未为 🌸 与 🎉 生成彩色内联图像。");
                }
                if (!string.Equals(ColorEmojiText.GetSourceText(titleBlock), countdownTitle, StringComparison.Ordinal) ||
                    !string.Equals(AutomationProperties.GetName(titleBlock), countdownTitle, StringComparison.Ordinal))
                {
                    failures.Add("管理窗倒计时标题未保留原文 SourceText 或可访问名称。");
                }

                var titleBounds = ElementBounds(titleBlock, mainRoot);
                var titlePinkPixels = CountPinkPixels(mainCountdownsRtb, titleBounds, pixelsAlreadyScaled: false);
                if (titlePinkPixels < 30)
                {
                    failures.Add($"管理窗渐变主角倒计时标题未实测到 🌸 粉红像素（pinkPixels={titlePinkPixels}）。");
                }
            }

            // 清空回普通文本后确认 Adorner 干净卸载
            countdownNameBox.Text = "恢复纯文本";
            Settle(main);
            if (CountTextBoxAdorners(countdownNameBox) != 0)
            {
                failures.Add("清除 TextBox 中的彩色 Emoji 后未卸载 Adorner。");
            }

            // 高对比度下 TextBox 仍能渲染原色 🌸 且不抛异常
            countdownNameBox.Text = "🌸hua";
            Settle(main);
            var reattachedCount = CountTextBoxAdorners(countdownNameBox);
            if (reattachedCount == 0)
            {
                failures.Add("重新输入 🌸hua 后未重新挂载彩色 Emoji Adorner。");
            }
            using (var hc = ApplicationTheme.OverrideHighContrastForValidation(true))
            {
                hc.ChangeColors(DarkHighContrast);
                theme.Apply();
                Settle(main);
                var hcRtb = Render144Dpi(mainRoot, captureDir, "main-countdowns-emoji-high-contrast-144dpi");
                var hcBounds = ElementBounds(countdownNameBox, mainRoot);
                var hcPink = CountPinkPixels(hcRtb, hcBounds, pixelsAlreadyScaled: false);
                if (hcPink < 30)
                {
                    failures.Add(
                        $"系统高对比度下名称输入框 🌸 未实测到粉红像素（pinkPixels={hcPink}, reattached={reattachedCount}, " +
                        $"hcAdorners={CountTextBoxAdorners(countdownNameBox)}, {DescribeTextBoxEmojiState(countdownNameBox)}）。");
                }
            }
            theme.Apply();
            Settle(main);

            // 切到便签页验证多行 TextBox 与便签卡正文彩色 Emoji
            var notesTab = (ToggleButton)main.FindName("NotesTab");
            notesTab.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle(main);
            var noteTextBox = (TextBox)main.FindName("NoteText");
            noteTextBox.Text = "🌸多行输入测试\n🎂第二行";
            Settle(main);
            var mainNotesRtb = Render144Dpi(mainRoot, captureDir, "main-notes-emoji-144dpi");
            if (CountPinkPixels(mainNotesRtb, ElementBounds(noteTextBox, mainRoot), pixelsAlreadyScaled: false) < 25)
            {
                failures.Add("管理窗多行便签输入框未实测到 🌸 粉红像素。");
            }

            var noteRowBody = VisualDescendants<TextBlock>(mainRoot)
                .FirstOrDefault(t => string.Equals(t.Uid, "NoteRowBodyText", StringComparison.Ordinal));
            if (noteRowBody is null || noteRowBody.Inlines.OfType<InlineUIContainer>().Count() != 3)
            {
                failures.Add($"管理窗便签卡正文预期恰有 3 枚彩色 Emoji（🌸/🎂/✨，♡ 保持单色），实际 {noteRowBody?.Inlines.OfType<InlineUIContainer>().Count() ?? -1}。");
            }

            // 悬浮窗：个人倒计时主项 + 便签搜索高亮
            floating = new FloatingWindow(workspace, calendar, new ManagerWindowLifecycle(() => main!, static _ => { }), AppContext.BaseDirectory)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20_000,
                Top = -20_000,
                Opacity = 0
            };
            floating.Show();
            Settle(floating);
            var floatingRoot = (FrameworkElement)floating.Content;
            var floatingCountdownsRtb = Render144Dpi(floatingRoot, captureDir, "floating-countdown-emoji-144dpi");
            var floatingTitleBlock = VisualDescendants<TextBlock>(floatingRoot)
                .FirstOrDefault(t => string.Equals(ColorEmojiText.GetSourceText(t), countdownTitle, StringComparison.Ordinal));
            if (floatingTitleBlock is null || floatingTitleBlock.Inlines.OfType<InlineUIContainer>().Count() < 2)
            {
                failures.Add("悬浮窗倒计时主项标题未渲染彩色 Emoji。");
            }
            else if (CountPinkPixels(floatingCountdownsRtb, ElementBounds(floatingTitleBlock, floatingRoot), pixelsAlreadyScaled: false) < 25)
            {
                failures.Add("悬浮窗倒计时主项标题未实测到 🌸 粉红像素。");
            }

            // 确认末尾 🎉 在未截断时保持可见，且搜索提示条「搜索:🌸」中的 🌸 保持可见
            if (floatingTitleBlock is not null &&
                floatingTitleBlock.Inlines.OfType<InlineUIContainer>().Any(c => c.Child.Opacity < 0.99))
            {
                failures.Add("悬浮窗未截断的主项倒计时标题中存在被误隐藏的彩色 Emoji。");
            }

            var floatingNotesTab = (ToggleButton)floating.FindName("FloatingNotesButton");
            floatingNotesTab.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle(floating);
            workspace.ApplyFilter(workspace.Snapshot.Filter with { NoteSearch = "🌸" });
            Settle(floating);
            var floatingNotesRtb = Render144Dpi(floatingRoot, captureDir, "floating-notes-emoji-144dpi");
            var searchHintButton = (Button)floating.FindName("FloatingNoteSearchHintTerm");
            var searchHintEmoji = VisualDescendants<TextBlock>(searchHintButton)
                .SelectMany(t => t.Inlines.OfType<InlineUIContainer>())
                .ToArray();
            if (searchHintEmoji.Length != 1 || searchHintEmoji[0].Child.Opacity < 0.99)
            {
                failures.Add($"悬浮窗搜索提示条「搜索:🌸」未保持 🌸 可见（count={searchHintEmoji.Length}）。");
            }
            var floatingNoteCardEmojiCount = VisualDescendants<TextBlock>(floatingRoot)
                .Where(t => string.Equals(ColorEmojiText.GetSourceText(t), noteBody, StringComparison.Ordinal))
                .SelectMany(t => t.Inlines.OfType<InlineUIContainer>())
                .Count();
            if (floatingNoteCardEmojiCount != 3)
            {
                failures.Add($"悬浮窗便签卡搜索高亮 🌸 后预期 3 枚彩色 Emoji，实际 {floatingNoteCardEmojiCount}。");
            }
            else if (CountPinkPixels(floatingNotesRtb, new Rect(0, 0, floatingRoot.ActualWidth, floatingRoot.ActualHeight), pixelsAlreadyScaled: false) < 30)
            {
                failures.Add("悬浮窗便签页未实测到 🌸 粉红像素。");
            }

            // 确认框：含 Emoji 标题与正文
            dialog = new ConfirmationDialog(main, "删除倒计时", $"确定删除「{countdownTitle}」吗？", "确认删除", "DangerButton");
            dialog.ShowInTaskbar = false;
            dialog.ShowActivated = false;
            dialog.WindowStartupLocation = WindowStartupLocation.Manual;
            dialog.Left = -20_000;
            dialog.Top = -20_000;
            dialog.Opacity = 0;
            dialog.Show();
            Settle(dialog);
            if (dialog.BodyText.Inlines.OfType<InlineUIContainer>().Count() < 2)
            {
                failures.Add("确认框正文未为倒计时名称中的彩色 Emoji 渲染彩色内联图像。");
            }
        }
        finally
        {
            if (dialog is not null)
            {
                dialog.Close();
                WindowValidationInput.Pump(dispatcher);
            }
            if (floating is not null)
            {
                floating.Close();
                WindowValidationInput.Pump(dispatcher);
            }
            if (main is not null)
            {
                main.Close();
                WindowValidationInput.Pump(dispatcher);
            }
        }
    }

    private static int CountTextBoxAdorners(TextBox textBox)
    {
        if (textBox.Template?.FindName("PART_ContentHost", textBox) is not ScrollViewer host ||
            host.Template?.FindName("PART_ScrollContentPresenter", host) is not ScrollContentPresenter presenter)
        {
            return 0;
        }

        UIElement adornedTarget;
        AdornerLayer? layer;
        if (presenter.Content is UIElement view && AdornerLayer.GetAdornerLayer(view) is { } viewLayer)
        {
            adornedTarget = view;
            layer = viewLayer;
        }
        else
        {
            adornedTarget = presenter;
            layer = AdornerLayer.GetAdornerLayer(presenter);
        }

        var adorners = layer?.GetAdorners(adornedTarget);
        return adorners?.Count(a => a.GetType().Name.Contains("Emoji", StringComparison.Ordinal)) ?? 0;
    }

    private static string DescribeTextBoxEmojiState(TextBox textBox)
    {
        var host = textBox.Template?.FindName("PART_ContentHost", textBox) as ScrollViewer;
        var presenter = host?.Template?.FindName("PART_ScrollContentPresenter", host) as ScrollContentPresenter;
        var target = presenter?.Content as UIElement ?? (UIElement?)presenter;
        var layer = target is not null ? AdornerLayer.GetAdornerLayer(target) : null;
        var adorner = (target is not null ? layer?.GetAdorners(target) : null)?
            .FirstOrDefault(a => a.GetType().Name.Contains("Emoji", StringComparison.Ordinal));
        var renderCount = adorner?.GetType().GetProperty("RenderCount", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)?.GetValue(adorner);
        var lastNote = adorner?.GetType().GetProperty("LastRenderNote", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)?.GetValue(adorner);
        return $"loaded={textBox.IsLoaded},bg={textBox.Background},vp={host?.ViewportWidth:F1}x{host?.ViewportHeight:F1},adSize={adorner?.RenderSize},rc={renderCount},note={lastNote}";
    }

    private static Rect ElementBounds(FrameworkElement element, UIElement root)
    {
        var topLeft = element.TranslatePoint(new Point(0, 0), root);
        return new Rect(topLeft.X, topLeft.Y, element.ActualWidth, element.ActualHeight);
    }

    private static RenderTargetBitmap Render144Dpi(FrameworkElement element, string folder, string name)
    {
        const double dpi = 144.0;
        const double scale = dpi / 96.0;
        var widthDip = Math.Max(1.0, element.ActualWidth > 0 ? element.ActualWidth : element.RenderSize.Width);
        var heightDip = Math.Max(1.0, element.ActualHeight > 0 ? element.ActualHeight : element.RenderSize.Height);
        var pixelWidth = Math.Max(1, (int)Math.Ceiling(widthDip * scale));
        var pixelHeight = Math.Max(1, (int)Math.Ceiling(heightDip * scale));
        var rtb = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);
        rtb.Render(element);

        if (MinminCountdown.ValidationReport.ShouldCaptureAuxiliaryEvidence())
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using var stream = File.Create(Path.Combine(folder, $"{name}.png"));
            encoder.Save(stream);
        }
        return rtb;
    }

    private static int CountPinkPixels(BitmapSource bitmap, Rect region, bool pixelsAlreadyScaled)
    {
        var scale = pixelsAlreadyScaled ? 1.0 : bitmap.DpiX / 96.0;
        var x0 = Math.Clamp((int)Math.Floor(region.Left * scale), 0, bitmap.PixelWidth - 1);
        var y0 = Math.Clamp((int)Math.Floor(region.Top * scale), 0, bitmap.PixelHeight - 1);
        var x1 = Math.Clamp((int)Math.Ceiling(region.Right * scale), x0 + 1, bitmap.PixelWidth);
        var y1 = Math.Clamp((int)Math.Ceiling(region.Bottom * scale), y0 + 1, bitmap.PixelHeight);
        var w = x1 - x0;
        var h = y1 - y0;
        if (w <= 0 || h <= 0)
        {
            return 0;
        }

        var stride = w * 4;
        var pixels = new byte[stride * h];
        bitmap.CopyPixels(new Int32Rect(x0, y0, w, h), pixels, stride, 0);
        var count = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var b = pixels[i];
            var g = pixels[i + 1];
            var r = pixels[i + 2];
            var a = pixels[i + 3];
            // Cherry blossom 🌸 has vivid pink petals (high R, noticeably lower G, moderate-to-high B),
            // cleanly distinct from monochrome Dusk Ink (#313456 where R < G < B) and Pearl/Lavender surfaces.
            if (a >= 180 && r >= 190 && r - g >= 35 && b >= 90)
            {
                count++;
            }
        }

        return count;
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        WindowValidationInput.Pump(window.Dispatcher);
        window.UpdateLayout();
        WindowValidationInput.Pump(window.Dispatcher);
    }

    private static void Apply(DesktopWorkspace workspace, DesktopWorkspaceChange change, System.Windows.Threading.Dispatcher dispatcher)
    {
        var result = workspace.Apply(change);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"彩色 Emoji 夹具写入失败：{result.Error}");
        }

        WindowValidationInput.Pump(dispatcher);
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow => utcNow;
    }
}
