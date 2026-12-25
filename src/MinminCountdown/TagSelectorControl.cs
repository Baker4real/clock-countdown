using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MinminCountdown.Core;

namespace MinminCountdown;

internal static class TagColorSwatch
{
    internal static Border Create(FrameworkElement scope, TagRecord tag, string automationId)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(tag);
        var swatch = new Border
        {
            Uid = tag.Id,
            Width = 10,
            Height = 10,
            CornerRadius = new CornerRadius(3),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Focusable = false
        };
        AutomationProperties.SetAutomationId(swatch, automationId);
        swatch.SetResourceReference(Border.BorderBrushProperty, "ControlBorderBrush");
        if (TryParseBrush(tag.Color) is { } saved)
        {
            ApplicationTheme.ApplyContrastAwareBrush(swatch, Border.BackgroundProperty, saved, "TagBrush");
        }
        else
        {
            swatch.SetResourceReference(Border.BackgroundProperty, "TagBrush");
        }

        return swatch;
    }

    internal static Brush? TryParseBrush(string? color)
    {
        if (string.IsNullOrWhiteSpace(color)) return null;
        try
        {
            return new BrushConverter().ConvertFromString(color) as Brush;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

internal static class SharedTagChip
{
    // #153：标签芯片单行不折字，集合由 WrapPanel 先折行；超长芯片按此上限省略并以 ToolTip 提供全文。
    internal const double TagChipMaxWidth = 148;

    internal static void Populate(
        FrameworkElement scope,
        WrapPanel panel,
        IReadOnlyList<TagRecord> availableTags,
        IReadOnlyList<string> tagIds,
        double rowGap = 0)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(panel);
        panel.Children.Clear();
        foreach (var tag in availableTags.Where(tag => tagIds.Contains(tag.Id, StringComparer.OrdinalIgnoreCase)))
        {
            // #364：三个表面共享同一 '# '、8/2、全圆角、深暖墨与 1 DIP 暖细边。
            // 单枚仍不折字，长标签省略并保留全文 ToolTip；集合由 WrapPanel 折行。
            var text = new TextBlock
            {
                FontSize = (double)scope.FindResource("TypeCaptionFontSize"),
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            ColorEmojiText.SetText(text, $"# {tag.Name}");
            text.SetResourceReference(TextBlock.ForegroundProperty, "TagChipTextBrush");
            var chip = new Border
            {
                Uid = tag.Id,
                MaxWidth = TagChipMaxWidth,
                Margin = new Thickness(0, rowGap, 4, 0),
                Padding = new Thickness(8, 2, 8, 2),
                BorderThickness = new Thickness(1),
                Child = text,
                ToolTip = tag.Name,
                SnapsToDevicePixels = true,
                UseLayoutRounding = true
            };
            AutomationProperties.SetAutomationId(chip, "SharedTagChip");
            chip.SetResourceReference(Border.CornerRadiusProperty, "RadiusPill");
            chip.SetResourceReference(Border.BorderBrushProperty, "TagChipBorderBrush");
            if (TagColorSwatch.TryParseBrush(tag.Color) is { } saved)
            {
                ApplicationTheme.ApplyContrastAwareBrush(chip, Border.BackgroundProperty, saved, "TagBrush");
            }
            else
            {
                chip.SetResourceReference(Border.BackgroundProperty, "TagBrush");
            }

            panel.Children.Add(chip);
        }
    }
}

internal sealed class TagSelector : Grid
{
    private readonly Button _trigger;
    private readonly Popup _popup;
    private readonly Border _surface;
    private readonly TextBox _search;
    private readonly TextBlock _error;
    private readonly Button _create;
    private readonly StackPanel _items;
    private readonly TextBlock _triggerText;
    private FrameworkElement? _popupHostSurface;
    private bool _fitSummaryToTriggerWidth;
    private IReadOnlyList<TagRecord> _tags = Array.Empty<TagRecord>();
    private bool _rendering;

    public TagSelector()
    {
        _triggerText = new TextBlock
        {
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Text = "选择标签"
        };
        var triggerContent = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
        var tagGlyph = new System.Windows.Shapes.Path
        {
            Width = 20,
            Height = 20,
            Data = IconGeometries.Resolve(this, IconGeometries.Tag),
            StrokeThickness = 1.6,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            VerticalAlignment = VerticalAlignment.Center
        };
        tagGlyph.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "MutedBrush");
        triggerContent.Children.Add(tagGlyph);
        triggerContent.Children.Add(_triggerText);
        _trigger = UiAccessibility.Name(
            new Button
            {
                Content = triggerContent,
                MinWidth = 116,
                Padding = new Thickness(16, 0, 8, 0),
                Style = (Style)FindResource("SecondaryButton")
            },
            "选择标签");
        Children.Add(_trigger);

        var unitSpacing = SpacingTokens.Resolve(this, SpacingTokens.Unit);
        _search = UiAccessibility.Name(
            new TextBox { MaxLength = 30, Margin = new Thickness(0, 0, 0, unitSpacing) },
            "搜索或新建标签");
        _search.TextChanged += (_, _) =>
        {
            ClearCreateError();
            RenderItems();
        };

        _error = new TextBlock
        {
            Margin = new Thickness(0, 0, 0, unitSpacing),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed
        };
        _error.SetResourceReference(TextBlock.FontSizeProperty, "TypeCaptionFontSize");
        _error.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        AutomationProperties.SetAutomationId(_error, "TagSelectorCreateError");
        UiAccessibility.MarkLive(_error);

        _create = UiAccessibility.Name(
            new Button
            {
                Content = "新建标签",
                IsDefault = false,
                Visibility = Visibility.Collapsed,
                Style = (Style)FindResource("PrimaryButton"),
                Margin = new Thickness(0, unitSpacing, 0, 0)
            },
            "新建当前搜索标签");
        _create.Click += (_, _) =>
        {
            var name = _search.Text.Trim();
            if (name.Length > 0)
            {
                CreateRequested?.Invoke(this, name);
            }
            else
            {
                ShowCreateError("请输入标签名称。");
            }
        };

        _items = new StackPanel();
        var panel = new StackPanel { Margin = new Thickness(10) };
        panel.Children.Add(_search);
        panel.Children.Add(_error);
        var itemsScroller = new ScrollViewer
        {
            Content = _items,
            MaxHeight = 220,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        itemsScroller.SetResourceReference(FocusVisualStyleProperty, "MainKeyboardFocusVisual");
        panel.Children.Add(itemsScroller);
        panel.Children.Add(_create);

        _surface = new Border
        {
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, unitSpacing, 0, 0),
            Child = panel,
            MinWidth = 230
        };
        // #360：标签选择浮层与四个业务弹层共享纯暖瓷 Surface、透明安全槽和弥散阴影。
        _popup = new Popup
        {
            PlacementTarget = _trigger,
            Placement = PlacementMode.Bottom,
            AllowsTransparency = true,
            StaysOpen = false,
            PopupAnimation = PopupAnimation.None,
            Child = _surface
        };
        OverlaySurfaceMaterial.Apply(_popup);
        // 原 Surface.Margin.Top=SpacingUnit(8)；安全槽已占 6，补 2 DIP 保持可视顶缘不动。
        _popup.VerticalOffset = 2;
        _popup.Opened += (_, _) => UpdatePopupVerticalPlacement();
        _popup.Closed += (_, _) => ClearCreateError();
        PopupMotionBehavior.Attach(_popup);
        PopupFocusLifecycle.Attach(_popup, _trigger, () => _search);
        var triggerKeyboardInitiated = false;
        _trigger.PreviewKeyDown += (_, args) =>
        {
            if (args.Key is Key.Space or Key.Enter)
            {
                UpdatePopupVerticalPlacement();
                if (MainShortcutInput.ResolveModifiers(args) == ModifierKeys.None)
                {
                    triggerKeyboardInitiated = true;
                }
            }
        };
        _trigger.PreviewMouseLeftButtonDown += (_, _) =>
        {
            triggerKeyboardInitiated = false;
            UpdatePopupVerticalPlacement();
        };
        _trigger.LostKeyboardFocus += (_, _) => triggerKeyboardInitiated = false;
        _trigger.Unloaded += (_, _) => triggerKeyboardInitiated = false;
        _trigger.Click += (_, _) =>
        {
            var immediate = triggerKeyboardInitiated;
            triggerKeyboardInitiated = false;
            PopupMotionBehavior.ToggleWithMode(_popup, immediate);
        };
        SizeChanged += (_, _) => UpdateSummary();
        Loaded += (_, _) => UpdateSummary();
        Children.Add(_popup);
    }

    public event EventHandler? SelectionChanged;

    public event Action<object?, string>? CreateRequested;

    internal event EventHandler? CreateErrorCleared;

    /// <summary>
    /// 是否按触发按钮当前可用像素宽主动压缩多选摘要（供宽按钮避免硬裁切）；
    /// 默认关闭，仅按 18 字符预算与 TextTrimming 省略以保留紧凑按钮的双标签语义。
    /// </summary>
    internal bool FitSummaryToTriggerWidth
    {
        get => _fitSummaryToTriggerWidth;
        set
        {
            if (_fitSummaryToTriggerWidth == value)
            {
                return;
            }

            _fitSummaryToTriggerWidth = value;
            UpdateSummary();
        }
    }

    /// <summary>
    /// 绑定弹层宿主表面：水平夹取至宿主边界（或指定右轴），并在下方空间不足时自动向触发器上方翻折。
    /// </summary>
    internal void ConfigurePopupHost(FrameworkElement hostSurface, FrameworkElement? rightAxisTarget = null)
    {
        ArgumentNullException.ThrowIfNull(hostSurface);
        _popupHostSurface = hostSurface;
        PopupFocusLifecycle.ClipToCanvas(_popup, hostSurface, rightAxisTarget);
    }

    internal static string FormatSummary(
        IReadOnlyList<string> selectedNames,
        double availableTextWidthDip,
        Func<string, double>? measureWidth = null)
    {
        ArgumentNullException.ThrowIfNull(selectedNames);
        if (selectedNames.Count == 0)
        {
            return "选择标签";
        }

        const int maxChars = 18;
        bool Fits(string candidate) =>
            candidate.Length <= maxChars &&
            (measureWidth is null || availableTextWidthDip <= 0 || measureWidth(candidate) <= availableTextWidthDip);

        static string TrimTo(string value, int limit)
        {
            if (limit <= 1)
            {
                return "…";
            }

            return value.Length <= limit ? value : ColorEmojiText.TruncateSafe(value, limit);
        }

        string FitSingle(string value)
        {
            if (Fits(value))
            {
                return value;
            }

            var upper = Math.Min(value.Length, maxChars);
            for (var length = upper; length >= 2; length--)
            {
                var candidate = ColorEmojiText.TruncateSafe(value, length);
                if (Fits(candidate))
                {
                    return candidate;
                }
            }

            return value.Length > 0 ? ColorEmojiText.FirstTextElement(value) + "…" : "…";
        }

        if (selectedNames.Count == 1)
        {
            return FitSingle(selectedNames[0]);
        }

        if (selectedNames.Count == 2)
        {
            var first = selectedNames[0];
            var second = selectedNames[1];
            var direct = $"{first}、{second}";
            if (Fits(direct))
            {
                return direct;
            }

            var maxTotalChars = maxChars - 1;
            for (var total = maxTotalChars; total >= 4; total--)
            {
                var firstBudget = Math.Min(first.Length, Math.Max(2, (total + 1) / 2));
                var secondBudget = Math.Min(second.Length, Math.Max(2, total - firstBudget));
                var leftover = total - firstBudget - secondBudget;
                if (leftover > 0)
                {
                    if (first.Length > firstBudget)
                    {
                        var give = Math.Min(leftover, first.Length - firstBudget);
                        firstBudget += give;
                        leftover -= give;
                    }

                    if (leftover > 0 && second.Length > secondBudget)
                    {
                        secondBudget += Math.Min(leftover, second.Length - secondBudget);
                    }
                }

                var candidate = $"{TrimTo(first, firstBudget)}、{TrimTo(second, secondBudget)}";
                if (Fits(candidate))
                {
                    return candidate;
                }
            }

            return FitSingle(direct);
        }

        var suffix = string.Create(CultureInfo.InvariantCulture, $" +{selectedNames.Count - 1}");
        var firstName = selectedNames[0];
        var combined = firstName + suffix;
        if (Fits(combined))
        {
            return combined;
        }

        var maxHeadChars = Math.Max(2, maxChars - suffix.Length);
        var headUpper = Math.Min(firstName.Length, maxHeadChars);
        for (var length = headUpper; length >= 2; length--)
        {
            var head = length < firstName.Length ? ColorEmojiText.TruncateSafe(firstName, length) : firstName;
            var candidate = head + suffix;
            if (Fits(candidate))
            {
                return candidate;
            }
        }

        return (firstName.Length > 0 ? ColorEmojiText.FirstTextElement(firstName) + "…" : "…") + suffix;
    }

    internal void ShowCreateError(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            ClearCreateError();
            return;
        }

        UiAccessibility.Announce(_error, message, block =>
        {
            AutomationProperties.SetHelpText(block, message);
            block.Visibility = Visibility.Visible;
        });
        AutomationProperties.SetHelpText(_search, message);
        InputErrorState.SetHasError(_search, true);
        if (_popup.IsOpen && !PopupMotionBehavior.IsClosing(_popup))
        {
            _search.Focus();
            Keyboard.Focus(_search);
            _search.CaretIndex = _search.Text.Length;
        }
    }

    internal void ClearCreateError()
    {
        var previousMessage = _error.Text;
        if (string.IsNullOrEmpty(previousMessage) &&
            _error.Visibility != Visibility.Visible &&
            !InputErrorState.GetHasError(_search))
        {
            return;
        }

        UiAccessibility.Announce(_error, string.Empty, block =>
        {
            AutomationProperties.SetHelpText(block, string.Empty);
            block.Visibility = Visibility.Collapsed;
        });
        InputErrorState.SetHasError(_search, false);
        if (!string.IsNullOrEmpty(previousMessage) &&
            string.Equals(
                AutomationProperties.GetHelpText(_search),
                previousMessage,
                StringComparison.Ordinal))
        {
            AutomationProperties.SetHelpText(_search, string.Empty);
        }

        CreateErrorCleared?.Invoke(this, EventArgs.Empty);
    }

    public HashSet<string> SelectedTagIds { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsPopupOpen
    {
        get => _popup.IsOpen;
        set
        {
            if (value)
            {
                UpdatePopupVerticalPlacement();
                PopupMotionBehavior.Open(_popup);
            }
            else
            {
                PopupMotionBehavior.Close(_popup);
            }
        }
    }

    public bool CreateActionVisible => _create.Visibility == Visibility.Visible;

    public string SummaryText => _triggerText.Text;

    public bool CreateButtonIsDefault => _create.IsDefault;

    internal Popup Popup => _popup;

    internal Button PopupTrigger => _trigger;

    internal TextBox PopupInitialFocus => _search;

    internal bool PopupSurfaceFollowsActiveTheme =>
        ReferenceEquals(_surface.Background, Application.Current.FindResource("OverlaySurfaceBrush")) &&
        ReferenceEquals(_surface.BorderBrush, Application.Current.FindResource("OverlayBorderBrush"));

    public bool ProbeCreateAction(string query)
    {
        _search.Text = query;
        return _create.Visibility == Visibility.Visible;
    }

    public void SetTags(IReadOnlyList<TagRecord> tags)
    {
        _tags = tags;
        SelectedTagIds.RemoveWhere(id => !_tags.Any(
            tag => string.Equals(tag.Id, id, StringComparison.OrdinalIgnoreCase)));
        RenderItems();
        UpdateSummary();
    }

    public void SetSelection(IEnumerable<string> tagIds)
    {
        SelectedTagIds.Clear();
        foreach (var id in tagIds)
        {
            SelectedTagIds.Add(id);
        }

        RenderItems();
        UpdateSummary();
    }

    private void RenderItems()
    {
        if (_rendering)
        {
            return;
        }

        _rendering = true;
        try
        {
            _items.Children.Clear();
            var query = _search.Text.Trim();
            var visibleTags = _tags.Where(tag =>
                query.Length == 0 ||
                tag.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase));
            foreach (var tag in visibleTags)
            {
                var content = new StackPanel { Orientation = Orientation.Horizontal };
                var swatch = TagColorSwatch.Create(this, tag, "TagSelectorColorSwatch");
                swatch.Margin = new Thickness(0, 0, 6, 0);
                content.Children.Add(swatch);
                var tagNameText = new TextBlock
                {
                    VerticalAlignment = VerticalAlignment.Center
                };
                ColorEmojiText.SetText(tagNameText, tag.Name);
                content.Children.Add(tagNameText);
                var checkBox = UiAccessibility.Name(
                    new CheckBox
                    {
                        Content = content,
                        IsChecked = SelectedTagIds.Contains(tag.Id),
                        Tag = tag.Id,
                        Uid = tag.Id,
                        Margin = new Thickness(2, 3, 2, 3)
                    },
                    $"标签 {tag.Name}");
                checkBox.Checked += OnTagChecked;
                checkBox.Unchecked += OnTagChecked;
                _items.Children.Add(checkBox);
            }

            _create.Visibility =
                query.Length > 0 &&
                !_tags.Any(tag => string.Equals(tag.Name, query, StringComparison.OrdinalIgnoreCase))
                    ? Visibility.Visible
                    : Visibility.Collapsed;
        }
        finally
        {
            _rendering = false;
        }
    }

    private void OnTagChecked(object sender, RoutedEventArgs eventArgs)
    {
        if (_rendering || sender is not CheckBox { Tag: string id } checkBox)
        {
            return;
        }

        if (checkBox.IsChecked == true)
        {
            SelectedTagIds.Add(id);
        }
        else
        {
            SelectedTagIds.Remove(id);
        }

        UpdateSummary();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdatePopupVerticalPlacement()
    {
        if (_popupHostSurface is not { ActualHeight: > 0 } hostSurface ||
            !_trigger.IsVisible ||
            _trigger.ActualHeight <= 0)
        {
            return;
        }

        Point triggerTopLeft;
        Point triggerBottomLeft;
        try
        {
            triggerTopLeft = _trigger.TranslatePoint(new Point(0, 0), hostSurface);
            triggerBottomLeft = _trigger.TranslatePoint(new Point(0, _trigger.ActualHeight), hostSurface);
        }
        catch (InvalidOperationException)
        {
            return;
        }

        var surface = OverlaySurfaceMaterial.ResolveVisibleSurface(_popup);
        var estimatedHeight = surface.ActualHeight;
        if (estimatedHeight <= 0)
        {
            surface.Measure(new Size(460, 420));
            estimatedHeight = surface.DesiredSize.Height;
        }

        if (estimatedHeight <= 0)
        {
            estimatedHeight = 260;
        }

        var spaceBelow = hostSurface.ActualHeight - triggerBottomLeft.Y;
        var spaceAbove = triggerTopLeft.Y;
        if (spaceBelow < estimatedHeight + 16 && spaceAbove > spaceBelow)
        {
            _popup.Placement = PlacementMode.Top;
            _popup.VerticalOffset = surface.Margin.Bottom - 6;
        }
        else
        {
            _popup.Placement = PlacementMode.Bottom;
            _popup.VerticalOffset = 2;
        }
    }

    private double ResolveAvailableSummaryWidth()
    {
        if (!_fitSummaryToTriggerWidth)
        {
            return 0;
        }

        var buttonWidth = _trigger.ActualWidth > 0
            ? _trigger.ActualWidth
            : !double.IsNaN(Width) && Width > 0
                ? Width
                : _trigger.MinWidth;
        return Math.Max(
            48,
            buttonWidth - _trigger.Padding.Left - _trigger.Padding.Right - 2 - 20 - _triggerText.Margin.Left - 2);
    }

    private double MeasureSummaryText(string text)
    {
        var dpi = VisualTreeHelper.GetDpi(_triggerText).PixelsPerDip;
        if (dpi <= 0)
        {
            dpi = 1.0;
        }

        var typeface = new Typeface(
            _triggerText.FontFamily,
            _triggerText.FontStyle,
            _triggerText.FontWeight,
            _triggerText.FontStretch);
        var fontSize = _triggerText.FontSize > 0 ? _triggerText.FontSize : 13.0;
        return new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            _triggerText.FlowDirection,
            typeface,
            fontSize,
            Brushes.Black,
            dpi).WidthIncludingTrailingWhitespace;
    }

    private void UpdateSummary()
    {
        var names = _tags
            .Where(tag => SelectedTagIds.Contains(tag.Id))
            .Select(tag => tag.Name)
            .ToArray();
        var availableWidth = ResolveAvailableSummaryWidth();
        if (availableWidth > 0)
        {
            _triggerText.MaxWidth = availableWidth;
        }
        else
        {
            _triggerText.ClearValue(MaxWidthProperty);
        }

        var text = availableWidth > 0
            ? FormatSummary(names, availableWidth, MeasureSummaryText)
            : FormatSummary(names, availableTextWidthDip: 0);

        var fullSelection = string.Join("、", names);
        ColorEmojiText.SetText(_triggerText, text);
        _trigger.ToolTip = names.Length == 0 ? "选择标签" : $"已选标签：{fullSelection}";
        UiAccessibility.Name(_trigger, names.Length == 0 ? "选择标签" : $"已选标签：{fullSelection}");
    }
}
