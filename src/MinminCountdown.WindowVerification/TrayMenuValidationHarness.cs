using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MinminCountdown;

namespace MinminCountdown.WindowVerification;

internal sealed class TrayMenuRowEvidence
{
    public string Header { get; set; } = string.Empty;
    public bool Highlighted { get; set; }
    public double[] Bounds { get; set; } = [];
    public string Foreground { get; set; } = string.Empty;
    public string Background { get; set; } = string.Empty;
    public double FontSize { get; set; }
    public double ContrastRatio { get; set; }
    public bool TextFits { get; set; }
    public bool TextUsesInk { get; set; }
    public int TextPixels { get; set; }
    public int WarmBackgroundPixels { get; set; }
    public bool WarmBackgroundRendered { get; set; }
    public bool Readable { get; set; }
}

internal sealed class TrayMenuCaptureEvidence
{
    public string State { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string SHA256 { get; set; } = string.Empty;
    public string Reference96Path { get; set; } = string.Empty;
    public string Reference96SHA256 { get; set; } = string.Empty;
    public int Width { get; set; }
    public int Height { get; set; }
    public double DpiX { get; set; }
    public double DpiY { get; set; }
    public int NonTransparentPixels { get; set; }
    public int WarmSurfacePixels { get; set; }
    public string SurfaceForeground { get; set; } = string.Empty;
    public string SurfaceBackground { get; set; } = string.Empty;
    public List<TrayMenuRowEvidence> Rows { get; } = [];
}

internal sealed class TrayMenuActionEvidence
{
    public string Header { get; set; } = string.Empty;
    public bool PointerPressHandled { get; set; }
    public bool PointerReleaseHandled { get; set; }
    public bool FocusedOnPress { get; set; }
    public bool PointerInputHandled { get; set; }
    public int[] CallbackDeltas { get; set; } = [];
    public bool RoutedOnlyToExpectedCallback { get; set; }
    public bool MenuClosedByAction { get; set; }
    public bool Passed { get; set; }
}

internal sealed class TrayMenuFocusEvidence
{
    public string Stage { get; set; } = string.Empty;
    public string? KeyboardFocusRequestReturned { get; set; }
    public bool? MoveFocusReturned { get; set; }
    public string FocusedElement { get; set; } = string.Empty;
    public string? FocusedElementHwnd { get; set; }
    public string? MenuHwnd { get; set; }
    public string MouseOverElement { get; set; } = string.Empty;
    public string? MouseOverHwnd { get; set; }
    public string NativeCaptureHwnd { get; set; } = string.Empty;
    public bool OwnerIsActive { get; set; }
    public bool MenuIsOpen { get; set; }
    public bool MenuIsKeyboardFocusWithin { get; set; }
    public bool FirstItemIsKeyboardFocused { get; set; }
    public bool FirstItemIsKeyboardFocusWithin { get; set; }
    public bool FirstItemIsHighlighted { get; set; }
}

internal sealed class TrayMenuSourceActivationEvidence
{
    public string? MenuHwnd { get; set; }
    public double[]? MenuBlankPoint { get; set; }
    public int[]? HwndPoint { get; set; }
    public bool BlankPointOutsideItems { get; set; }
    public string CaptureBefore { get; set; } = string.Empty;
    public string? CaptureAfterActivation { get; set; }
    public bool NativeCaptureAcquired { get; set; }
    public bool MouseMoveSent { get; set; }
    public int[]? CallbackDeltas { get; set; }
    public string? CaptureAfterCleanup { get; set; }
    public bool CaptureRestored { get; set; }
}

internal sealed class TrayMenuVerificationEvidence
{
    public string Factory { get; } = "MinminCountdown.TrayMenuFactory.Create";
    public string InputPath { get; } = "WindowValidationInput.RaisePickerPointer: down/up, callback and close observed before input cleanup";
    public string HighlightInputPath { get; } = "Own menu HWND: SetCapture + WM_MOUSEMOVE(blank); DispatcherPriority.Input: Keyboard.Focus(menu), then menu.MoveFocus(First)";
    public bool ShellRegistrationPerformed { get; }
    public bool ShellDoubleClickValidated { get; }
    public bool ControllerBehaviorValidated { get; }
    public bool SettingsAccessPerformed { get; }
    public string CaptureScope { get; } = "WPF ContextMenu client visual; native Shell opening and system shadow are not covered";
    public bool KeyboardHighlightReached { get; set; }
    public bool SharedContextMenuStyleApplied { get; set; }
    public bool SharedMenuItemStyleApplied { get; set; }
    public bool DisabledDayUsesSharedOpacity { get; set; }
    public bool WarmOverlayMaterialApplied { get; set; }
    public bool MenuItemsTransparentAndZeroBorder { get; set; }
    public bool SharedSeparatorGeometryApplied { get; set; }
    public bool ExitDangerContrast { get; set; }
    public bool RoundedTrayMenuRestored { get; set; }
    public TrayMenuSourceActivationEvidence? SourceActivation { get; set; }
    public List<TrayMenuFocusEvidence> KeyboardFocusSteps { get; } = [];
    public List<TrayMenuCaptureEvidence> Captures { get; } = [];
    public List<TrayMenuActionEvidence> Actions { get; } = [];
    public List<string> Failures { get; } = [];
    public bool Passed => Failures.Count == 0 && Captures.Count == 2 && Actions.Count == 4;
}

internal static class TrayMenuValidationHarness
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    // #360/#407：实拍期望值对应暮蓝金霞 OverlaySurface / OverlayHover / Danger / MainActionText 的现行色值。
    private static readonly Color Ink = Color.FromRgb(0x31, 0x34, 0x56);
    private static readonly Color Surface = Color.FromRgb(0xFF, 0xFE, 0xFD);
    private static readonly Color Highlight = Color.FromRgb(0xE0, 0xDA, 0xF1);
    private static readonly Color Danger = Color.FromRgb(0x99, 0x2E, 0x3D);
    private static readonly Color HighlightInk = Color.FromRgb(0xFF, 0xFE, 0xFD);

    internal static int RunCli(string evidenceDirectory)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        try
        {
            ApplicationValidation.PrepareRuntime(allowUnisolatedOverride: false);
            var fullEvidenceDir = Path.GetFullPath(evidenceDirectory);
            if (!Directory.Exists(fullEvidenceDir))
            {
                throw new DirectoryNotFoundException($"证据目录不存在：{fullEvidenceDir}");
            }

            var app = ApplicationValidation.InitializeValidationApp();
            using var theme = new ApplicationTheme(app.Resources);
            theme.Apply();

            var result = Run(fullEvidenceDir);
            Console.Out.Write(JsonSerializer.Serialize(result, JsonOptions));
            return result.Passed ? 0 : 1;
        }
        catch (Exception exception)
        {
            CliOutput.WriteError($"{exception.GetType().FullName}: {exception.Message}");
            return 1;
        }
    }

    private static TrayMenuVerificationEvidence Run(string evidenceDirectory)
    {
        var result = new TrayMenuVerificationEvidence();
        Window? owner = null;
        ContextMenu? menu = null;
        try
        {
            var counts = new int[4];
            var (createdMenu, openManager, restore, resetPosition, exit) = TrayMenuFactory.Create(
                () => counts[0]++,
                () => counts[1]++,
                () => counts[2]++,
                () => counts[3]++);
            menu = createdMenu;
            MenuItem[] items = [openManager, restore, resetPosition, exit];
            string[] expectedHeaders = ["打开管理窗口", "打开悬浮窗", "复位窗口位置", "退出"];
            if (menu.Items.Count != 5 ||
                !items.Select(item => item.Header as string).SequenceEqual(expectedHeaders) ||
                !ReferenceEquals(menu.Items[0], items[0]) ||
                !ReferenceEquals(menu.Items[1], items[1]) ||
                !ReferenceEquals(menu.Items[2], items[2]) ||
                menu.Items[3] is not Separator ||
                !ReferenceEquals(menu.Items[4], items[3]))
            {
                throw new InvalidOperationException("生产菜单必须依次包含三项常规动作、共享分隔线、危险退出，且四个动作顺序不变。");
            }

            result.SharedContextMenuStyleApplied = menu.Style is not null && menu.Style.TargetType == typeof(ContextMenu);

            owner = new Window
            {
                Title = "MinminCountdown Tray Menu Validation",
                Width = 160,
                Height = 80,
                Left = 20,
                Top = 20,
                ShowInTaskbar = false,
                Content = new Border()
            };
            owner.Show();
            owner.Activate();
            WindowValidationInput.Pump(owner.Dispatcher);
            menu.PlacementTarget = owner;
            menu.Placement = PlacementMode.AbsolutePoint;
            menu.HorizontalOffset = 40;
            menu.VerticalOffset = 110;

            Open(menu);
            result.SharedMenuItemStyleApplied =
                items[0].Style is not null &&
                items[0].Style.TargetType == typeof(MenuItem) &&
                items.Take(3).All(item => ReferenceEquals(item.Style, items[0].Style)) &&
                ReferenceEquals(items[3].Style?.BasedOn, items[0].Style);
            if (!result.SharedContextMenuStyleApplied || !result.SharedMenuItemStyleApplied)
            {
                result.Failures.Add("#360 托盘必须复用共享 ContextMenu / MenuItem 样式，退出只可派生危险样式。");
            }

            foreach (var item in items)
            {
                item.ApplyTemplate();
            }

            var menuSurface = Descendants<Border>(menu).FirstOrDefault();
            var shadow = menuSurface?.Effect as DropShadowEffect;
            result.WarmOverlayMaterialApplied = menuSurface is not null &&
                menuSurface.Margin == new Thickness(10, 6, 10, 14) &&
                menuSurface.CornerRadius == (CornerRadius)Application.Current.FindResource("RadiusOverlay") &&
                BrushColor(menu.Background) == Surface &&
                BrushColor(menu.BorderBrush) == Color.FromRgb(0xD2, 0xCC, 0xE2) &&
                !menu.HasDropShadow &&
                shadow is not null &&
                shadow.Color == Color.FromArgb(0x1E, 0x31, 0x34, 0x56) &&
                shadow.BlurRadius == 20 &&
                shadow.ShadowDepth == 6 &&
                shadow.Direction == 270;
            result.MenuItemsTransparentAndZeroBorder = items.All(item =>
                BrushColor(item.Background).A == 0 &&
                item.BorderThickness == new Thickness(0) &&
                item.Margin == new Thickness(0, 1, 0, 1) &&
                item.Padding == new Thickness(12, 8, 12, 8));
            result.RoundedTrayMenuRestored = items.All(item =>
                Descendants<Border>(item).FirstOrDefault()?.CornerRadius ==
                (CornerRadius)Application.Current.FindResource("RadiusControl"));
            var separator = (Separator)menu.Items[3];
            separator.ApplyTemplate();
            var separatorLine = Descendants<Border>(separator).FirstOrDefault();
            result.SharedSeparatorGeometryApplied =
                !separator.Focusable &&
                !KeyboardNavigation.GetIsTabStop(separator) &&
                separatorLine is not null &&
                separatorLine.Height == 1 &&
                separatorLine.Margin == new Thickness(0, 4, 0, 4) &&
                ReferenceEquals(separatorLine.Background, Application.Current.FindResource("PeachLineBrush"));
            if (!result.WarmOverlayMaterialApplied ||
                !result.MenuItemsTransparentAndZeroBorder ||
                !result.SharedSeparatorGeometryApplied ||
                !result.RoundedTrayMenuRestored)
            {
                result.Failures.Add("#360 托盘暖瓷 Surface/安全槽/阴影、透明零框、共享分隔线或统一圆角不成立。");
            }

            items[1].IsEnabled = false;
            WindowValidationInput.Pump(menu.Dispatcher);
            result.DisabledDayUsesSharedOpacity = items[1].Opacity == 0.45;
            items[1].IsEnabled = true;
            WindowValidationInput.Pump(menu.Dispatcher);
            if (!result.DisabledDayUsesSharedOpacity)
            {
                result.Failures.Add("#309 共享菜单项的普通禁用态未复用 0.45 透明度。");
            }

            TryCapture("tray-menu-open", menu, items, evidenceDirectory, result);
            result.KeyboardFocusSteps.Add(ReadFocusState("after-open", owner, menu, items[0]));
            var captureBefore = WindowValidationInput.PickerNativeInput.GetCapture();
            var countsBeforeKeyboard = (int[])counts.Clone();
            var activation = new TrayMenuSourceActivationEvidence { CaptureBefore = DescribeHwnd(captureBefore) };
            result.SourceActivation = activation;
            try
            {
                ActivateMenuInputSource(menu, items, activation);
                WindowValidationInput.Pump(menu.Dispatcher);
                result.KeyboardFocusSteps.Add(ReadFocusState("after-source-activation", owner, menu, items[0]));
                // WPF navigation owns selection/highlight; the fixture never assigns either state.
                IInputElement? focusReturned = null;
                menu.Dispatcher.BeginInvoke(
                    DispatcherPriority.Input,
                    new Action(() => focusReturned = Keyboard.Focus(menu)));
                WindowValidationInput.Pump(menu.Dispatcher);
                var focusedMenu = ReadFocusState("after-menu-focus", owner, menu, items[0]);
                focusedMenu.KeyboardFocusRequestReturned = DescribeFocus(focusReturned);
                result.KeyboardFocusSteps.Add(focusedMenu);
                var moveFocusReturned = false;
                menu.Dispatcher.BeginInvoke(
                    DispatcherPriority.Input,
                    new Action(() => moveFocusReturned = menu.MoveFocus(
                        new TraversalRequest(FocusNavigationDirection.First))));
                WindowValidationInput.Pump(menu.Dispatcher);
                var navigated = ReadFocusState("after-first-navigation", owner, menu, items[0]);
                navigated.MoveFocusReturned = moveFocusReturned;
                result.KeyboardFocusSteps.Add(navigated);
            }
            catch (Exception exception)
            {
                result.Failures.Add("菜单 HWND 输入源激活/键盘导航异常：" + exception.Message);
            }
            finally
            {
                activation.CallbackDeltas = counts.Select((count, i) => count - countsBeforeKeyboard[i]).ToArray();
                if (activation.CallbackDeltas.Any(count => count != 0))
                {
                    result.Failures.Add("菜单空白输入源激活/键盘导航意外触发了业务回调。");
                }

                result.KeyboardHighlightReached = items[0].IsKeyboardFocusWithin && items[0].IsHighlighted;
                if (!result.KeyboardHighlightReached)
                {
                    result.Failures.Add("通过隔离菜单的键盘焦点未进入首项高亮态。");
                }

                Keyboard.Focus(items[3]);
                WindowValidationInput.Pump(menu.Dispatcher);
                result.ExitDangerContrast =
                    items[3].IsKeyboardFocused &&
                    items[3].IsHighlighted &&
                    BrushColor(items[3].Background) == Danger &&
                    BrushColor(items[3].Foreground) == HighlightInk &&
                    Contrast(BrushColor(items[3].Foreground), BrushColor(items[3].Background)) >= 4.5;
                if (!result.ExitDangerContrast)
                {
                    result.Failures.Add("#360 托盘退出的真实危险聚焦态不是砖红+浅白，或对比度低于 4.5:1。");
                }

                Keyboard.Focus(items[0]);
                WindowValidationInput.Pump(menu.Dispatcher);
                // Save the observed frame before restoring capture or closing the fixture.
                TryCapture("tray-menu-keyboard-highlight", menu, items, evidenceDirectory, result);
                if (WindowValidationInput.PickerNativeInput.GetCapture() != captureBefore)
                {
                    if (captureBefore == IntPtr.Zero)
                    {
                        WindowValidationInput.PickerNativeInput.ReleaseCapture();
                    }
                    else
                    {
                        WindowValidationInput.PickerNativeInput.SetCapture(captureBefore);
                    }
                }

                activation.CaptureAfterCleanup = DescribeHwnd(WindowValidationInput.PickerNativeInput.GetCapture());
                activation.CaptureRestored = WindowValidationInput.PickerNativeInput.GetCapture() == captureBefore;
                if (!activation.CaptureRestored)
                {
                    result.Failures.Add("菜单输入源激活后的原生捕获未恢复。");
                }
            }

            menu.IsOpen = false;
            WindowValidationInput.Pump(menu.Dispatcher);

            for (var index = 0; index < items.Length; index++)
            {
                var action = new TrayMenuActionEvidence { Header = expectedHeaders[index] };
                var before = (int[])counts.Clone();
                try
                {
                    Open(menu);
                    items[index].BringIntoView();
                    WindowValidationInput.Pump(menu.Dispatcher);
                    using (new WindowValidationInput.PickerPointerState())
                    {
                        action.PointerPressHandled = WindowValidationInput.RaisePickerPointer(
                            items[index],
                            UIElement.PreviewMouseLeftButtonDownEvent);
                        WindowValidationInput.Pump(menu.Dispatcher);
                        action.FocusedOnPress = items[index].IsKeyboardFocusWithin;
                        action.PointerReleaseHandled = WindowValidationInput.RaisePickerPointer(
                            items[index],
                            UIElement.PreviewMouseLeftButtonUpEvent);
                        WindowValidationInput.Pump(menu.Dispatcher);
                        action.PointerInputHandled = action.PointerPressHandled && action.PointerReleaseHandled;
                        action.CallbackDeltas = counts.Select((count, i) => count - before[i]).ToArray();
                        action.RoutedOnlyToExpectedCallback = action.CallbackDeltas
                            .Select((count, i) => count == (i == index ? 1 : 0)).All(matches => matches);
                        action.MenuClosedByAction = !menu.IsOpen;
                    }

                    // A leaf MenuItem can invoke on release without taking
                    // keyboard focus on press. Keep focus as an observation;
                    // its pointer, exact callback and own close are required.
                    action.Passed =
                        action.PointerInputHandled &&
                        action.RoutedOnlyToExpectedCallback &&
                        action.MenuClosedByAction;
                    if (!action.Passed)
                    {
                        result.Failures.Add("真实菜单点击路由或关闭失败：" + action.Header);
                    }
                }
                catch (Exception exception)
                {
                    result.Failures.Add("菜单点击异常 " + action.Header + "：" + exception.Message);
                }
                finally
                {
                    result.Actions.Add(action);
                    // Cleanup is recorded after MenuClosedByAction; it cannot make that verdict pass.
                    menu.IsOpen = false;
                    WindowValidationInput.Pump(menu.Dispatcher);
                }
            }
        }
        catch (Exception exception)
        {
            result.Failures.Add("托盘菜单验证异常：" + exception.Message);
        }
        finally
        {
            if (menu is not null)
            {
                menu.IsOpen = false;
            }

            owner?.Close();
            WindowValidationInput.Pump(Dispatcher.CurrentDispatcher);
        }

        return result;
    }

    private static void ActivateMenuInputSource(
        ContextMenu menu,
        MenuItem[] items,
        TrayMenuSourceActivationEvidence evidence)
    {
        menu.Dispatcher.VerifyAccess();
        if (PresentationSource.FromVisual(menu) is not HwndSource source ||
            source.RootVisual is not Visual root ||
            source.CompositionTarget is null)
        {
            throw new InvalidOperationException("菜单输入源不是当前夹具的真实 HWND。");
        }

        evidence.MenuHwnd = DescribeHwnd(source.Handle);
        var itemBounds = items.Select(item => item.TransformToAncestor(menu)
            .TransformBounds(new Rect(item.RenderSize))).ToArray();
        var topGap = itemBounds.Min(bounds => bounds.Top);
        var point = new Point(menu.RenderSize.Width / 2, topGap / 2);
        evidence.MenuBlankPoint = [point.X, point.Y];
        evidence.BlankPointOutsideItems = topGap > 0 &&
            new Rect(menu.RenderSize).Contains(point) &&
            itemBounds.All(bounds => !bounds.Contains(point));
        if (!evidence.BlankPointOutsideItems)
        {
            throw new InvalidOperationException("菜单顶部没有可用于输入源激活的真实空白区。");
        }

        var rootPoint = menu.TransformToAncestor(root).Transform(point);
        var devicePoint = source.CompositionTarget.TransformToDevice.Transform(rootPoint);
        var x = (int)Math.Round(devicePoint.X);
        var y = (int)Math.Round(devicePoint.Y);
        evidence.HwndPoint = [x, y];
        // Match RaisePickerPointer's isolated input-source activation, without
        // a button press, a menu-item target, physical cursor movement, or global input.
        WindowValidationInput.PickerNativeInput.SetCapture(source.Handle);
        evidence.CaptureAfterActivation = DescribeHwnd(WindowValidationInput.PickerNativeInput.GetCapture());
        evidence.NativeCaptureAcquired = WindowValidationInput.PickerNativeInput.GetCapture() == source.Handle;
        if (!evidence.NativeCaptureAcquired)
        {
            throw new InvalidOperationException("隔离菜单 HWND 未能取得自身输入捕获。");
        }

        WindowValidationInput.PickerNativeInput.SendMessage(
            source.Handle,
            0x0200,
            IntPtr.Zero,
            new IntPtr((y << 16) | (x & 0xffff)));
        evidence.MouseMoveSent = true;
    }

    private static TrayMenuFocusEvidence ReadFocusState(
        string stage,
        Window owner,
        ContextMenu menu,
        MenuItem firstItem)
    {
        var source = PresentationSource.FromVisual(menu) as HwndSource;
        return new TrayMenuFocusEvidence
        {
            Stage = stage,
            FocusedElement = DescribeFocus(Keyboard.FocusedElement),
            FocusedElementHwnd = InputElementHwnd(Keyboard.FocusedElement),
            MenuHwnd = source is null ? null : DescribeHwnd(source.Handle),
            MouseOverElement = DescribeFocus(Mouse.DirectlyOver),
            MouseOverHwnd = InputElementHwnd(Mouse.DirectlyOver),
            NativeCaptureHwnd = DescribeHwnd(WindowValidationInput.PickerNativeInput.GetCapture()),
            OwnerIsActive = owner.IsActive,
            MenuIsOpen = menu.IsOpen,
            MenuIsKeyboardFocusWithin = menu.IsKeyboardFocusWithin,
            FirstItemIsKeyboardFocused = firstItem.IsKeyboardFocused,
            FirstItemIsKeyboardFocusWithin = firstItem.IsKeyboardFocusWithin,
            FirstItemIsHighlighted = firstItem.IsHighlighted
        };
    }

    private static string DescribeHwnd(IntPtr handle) =>
        "0x" + handle.ToInt64().ToString("X", CultureInfo.InvariantCulture);

    private static string? InputElementHwnd(IInputElement? element)
    {
        var source = element is Visual visual
            ? PresentationSource.FromVisual(visual) as HwndSource
            : null;
        return source is null ? null : DescribeHwnd(source.Handle);
    }

    private static string DescribeFocus(IInputElement? element)
    {
        if (element is null)
        {
            return "(null)";
        }

        var detail = element is MenuItem item ? item.Header as string : (element as FrameworkElement)?.Name;
        return element.GetType().FullName + (string.IsNullOrEmpty(detail) ? string.Empty : ":" + detail);
    }

    private static void Open(ContextMenu menu)
    {
        menu.IsOpen = true;
        WindowValidationInput.Pump(menu.Dispatcher);
        menu.ApplyTemplate();
        menu.UpdateLayout();
        if (!menu.IsOpen ||
            !menu.IsVisible ||
            menu.ActualWidth <= 0 ||
            menu.ActualHeight <= 0 ||
            PresentationSource.FromVisual(menu) is null)
        {
            throw new InvalidOperationException("菜单未形成真实可见、正尺寸的隔离 HWND 内容。");
        }
    }

    private static void TryCapture(
        string state,
        ContextMenu menu,
        MenuItem[] items,
        string evidenceDirectory,
        TrayMenuVerificationEvidence result)
    {
        try
        {
            // 保留固定 96 DPI 对照图。原生菜单的字形按当前 DPI 栅格化，缩小后细笔画可能没有实色像素。
            var reference = ValidationReport.CaptureVisual(menu, includePopupSlot: false);
            var referencePath = Path.Combine(evidenceDirectory, state + "-96dpi.png");
            var referenceHash = ValidationReport.WriteNewPng(referencePath, reference);
            var dpi = VisualTreeHelper.GetDpi(menu);
            var bitmap = new RenderTargetBitmap(
                (int)Math.Ceiling(menu.ActualWidth * dpi.DpiScaleX),
                (int)Math.Ceiling(menu.ActualHeight * dpi.DpiScaleY),
                dpi.PixelsPerInchX,
                dpi.PixelsPerInchY,
                PixelFormats.Pbgra32);
            bitmap.Render(menu);
            bitmap.Freeze();
            Rect Physical(Rect bounds) => new(
                bounds.X * dpi.DpiScaleX,
                bounds.Y * dpi.DpiScaleY,
                bounds.Width * dpi.DpiScaleX,
                bounds.Height * dpi.DpiScaleY);
            var path = Path.Combine(evidenceDirectory, state + ".png");
            var pixels = new Pixels(bitmap);
            var measured = new TrayMenuCaptureEvidence
            {
                State = state,
                Path = path,
                SHA256 = ValidationReport.WriteNewPng(path, bitmap),
                Reference96Path = referencePath,
                Reference96SHA256 = referenceHash,
                Width = bitmap.PixelWidth,
                Height = bitmap.PixelHeight,
                DpiX = bitmap.DpiX,
                DpiY = bitmap.DpiY,
                NonTransparentPixels = pixels.NonTransparent,
                WarmSurfacePixels = pixels.Count(new Rect(0, 0, bitmap.PixelWidth, bitmap.PixelHeight), Surface),
                SurfaceForeground = BrushColor(menu.Foreground).ToString(),
                SurfaceBackground = BrushColor(menu.Background).ToString()
            };
            // Preserve the raw frame even when its subsequent geometry or colour checks fail.
            result.Captures.Add(measured);
            if (measured.NonTransparentPixels == 0 ||
                measured.WarmSurfacePixels < 10 ||
                BrushColor(menu.Background) != Surface)
            {
                result.Failures.Add(state + "：客户区未渲染出生产暖白背景。");
            }

            foreach (var item in items)
            {
                var header = item.Header as string ?? string.Empty;
                var text = Descendants<TextBlock>(item)
                    .SingleOrDefault(block => block.IsVisible && block.Text == header);
                if (text is null)
                {
                    result.Failures.Add(state + "：菜单文案未形成唯一可见 TextBlock：" + header);
                    continue;
                }

                var itemBounds = item.TransformToAncestor(menu).TransformBounds(new Rect(item.RenderSize));
                var textBounds = text.TransformToAncestor(menu).TransformBounds(new Rect(text.RenderSize));
                var itemPixels = Physical(itemBounds);
                var dangerItem = string.Equals(header, "退出", StringComparison.Ordinal);
                var background = item.IsHighlighted ? (dangerItem ? Danger : Highlight) : Surface;
                var foreground = BrushColor(text.Foreground);
                var formatted = new FormattedText(
                    text.Text,
                    CultureInfo.InvariantCulture,
                    text.FlowDirection,
                    new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch),
                    text.FontSize,
                    text.Foreground,
                    VisualTreeHelper.GetDpi(text).PixelsPerDip);
                var row = new TrayMenuRowEvidence
                {
                    Header = header,
                    Highlighted = item.IsHighlighted,
                    Bounds = [itemBounds.X, itemBounds.Y, itemBounds.Width, itemBounds.Height],
                    Foreground = foreground.ToString(),
                    Background = BrushColor(item.Background).ToString(),
                    FontSize = text.FontSize,
                    ContrastRatio = Math.Round(Contrast(foreground, background), 6),
                    TextFits = text.ActualWidth > 0 && text.ActualHeight > 0 &&
                        text.ActualWidth + 0.5 >= formatted.WidthIncludingTrailingWhitespace &&
                        text.ActualHeight + 0.5 >= formatted.Height &&
                        itemBounds.Contains(textBounds) &&
                        new Rect(menu.RenderSize).Contains(itemBounds),
                    TextUsesInk = foreground == (item.IsHighlighted ? (dangerItem ? HighlightInk : Ink) : (dangerItem ? Danger : Ink)),
                    TextPixels = pixels.Count(Physical(textBounds), foreground),
                    WarmBackgroundPixels = pixels.Count(itemPixels, background)
                };
                row.WarmBackgroundRendered =
                    (item.IsHighlighted ? BrushColor(item.Background) == background : BrushColor(item.Background).A == 0) &&
                    row.WarmBackgroundPixels >= Math.Max(10, itemPixels.Width * itemPixels.Height * 0.1);
                row.Readable = row.TextFits && row.TextPixels > 0 && row.ContrastRatio >= 4.5;
                measured.Rows.Add(row);
                if (!row.Readable || !row.WarmBackgroundRendered || !row.TextUsesInk)
                {
                    result.Failures.Add(state + "：" + header +
                        " 可读性/暖粉实拍检查失败，contrast=" + row.ContrastRatio.ToString(CultureInfo.InvariantCulture) +
                        ", textPixels=" + row.TextPixels + ", dpi=" + measured.DpiX + "x" + measured.DpiY);
                }
            }
        }
        catch (Exception exception)
        {
            result.Failures.Add(state + " 捕获异常：" + exception.Message);
        }
    }

    private static Color BrushColor(Brush? brush)
    {
        if (brush is SolidColorBrush solid)
        {
            return solid.Color;
        }

        throw new InvalidOperationException("菜单文字或背景不是预期的纯色画刷。");
    }

    private static double Contrast(Color first, Color second)
    {
        static double Linear(byte value)
        {
            var channel = value / 255d;
            return channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
        }

        static double Luminance(Color color) =>
            0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);

        var a = Luminance(first);
        var b = Luminance(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var descendant in Descendants<T>(child))
            {
                yield return descendant;
            }
        }
    }

    private sealed class Pixels
    {
        private readonly byte[] _bytes;
        private readonly int _width;
        private readonly int _height;
        public int NonTransparent { get; }

        public Pixels(BitmapSource bitmap)
        {
            if (bitmap.Format != PixelFormats.Pbgra32 && bitmap.Format != PixelFormats.Bgra32)
            {
                throw new InvalidOperationException("菜单原帧必须为 32-bit BGRA。");
            }

            _width = bitmap.PixelWidth;
            _height = bitmap.PixelHeight;
            _bytes = new byte[_width * _height * 4];
            bitmap.CopyPixels(_bytes, _width * 4, 0);
            for (var index = 3; index < _bytes.Length; index += 4)
            {
                if (_bytes[index] != 0)
                {
                    NonTransparent++;
                }
            }
        }

        public int Count(Rect bounds, Color color)
        {
            var count = 0;
            for (var y = Math.Max(0, (int)Math.Floor(bounds.Top)); y < Math.Min(_height, (int)Math.Ceiling(bounds.Bottom)); y++)
            {
                for (var x = Math.Max(0, (int)Math.Floor(bounds.Left)); x < Math.Min(_width, (int)Math.Ceiling(bounds.Right)); x++)
                {
                    var offset = (y * _width + x) * 4;
                    if (_bytes[offset + 3] == 255 &&
                        Math.Abs(_bytes[offset] - color.B) <= 3 &&
                        Math.Abs(_bytes[offset + 1] - color.G) <= 3 &&
                        Math.Abs(_bytes[offset + 2] - color.R) <= 3)
                    {
                        count++;
                    }
                }
            }

            return count;
        }
    }
}
