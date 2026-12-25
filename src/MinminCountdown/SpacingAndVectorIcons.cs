using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xaml;

namespace MinminCountdown;

// #307：全部图标共享冻结 Geometry（App.xaml 的 StreamGeometry 资源）的统一读取入口。
// XAML 与 C# 复用同一冻结实例，不再在代码里手写 Geometry.Parse 副本；缺失或未冻结时失败闭锁。
internal static class IconGeometries
{
    public const string Minimize = "IconMinimizeGeometry";
    public const string Close = "IconCloseGeometry";
    public const string DropdownTriangle = "IconDropdownTriangleGeometry";
    public const string Calendar = "IconCalendarGeometry";
    public const string ChevronDown = "IconChevronDownGeometry";
    public const string Clock = "IconClockGeometry";
    public const string Tag = "IconTagGeometry";
    public const string Pencil = "IconPencilGeometry";
    public const string Checkmark = "IconCheckmarkGeometry";
    public const string MainGear = "IconMainGearGeometry";
    public const string FloatingGearOutline = "IconFloatingGearOutlineGeometry";
    public const string Plus = "IconPlusGeometry";
    public const string Home = "IconHomeGeometry";
    public const string TitleHeart = "IconTitleHeartGeometry";
    public const string TitleHouse = "IconTitleHouseGeometry";
    public const string FilterFunnel = "IconFilterFunnelGeometry";
    public const string UpArrow = "IconUpArrowGeometry";
    public const string BellOutline = "IconBellOutlineGeometry";
    public const string BellFilled = "IconBellFilledGeometry";
    public const string StickyNote = "IconStickyNoteGeometry";
    public const string ReminderNoteDocument = "IconReminderNoteDocumentGeometry";
    public const string Search = "IconSearchGeometry";
    public const string Trash = "IconTrashGeometry";
    public const string ExternalLink = "IconExternalLinkGeometry";
    public const string OverflowDots = "IconOverflowDotsGeometry";
    public const string Sparkle = "IconSparkleGeometry";

    public static Geometry Resolve(FrameworkElement element, string resourceKey) =>
        element.TryFindResource(resourceKey) is Geometry elementGeometry
            ? EnsureFrozen(resourceKey, elementGeometry)
            : Resolve(resourceKey);

    public static Geometry Resolve(string resourceKey) =>
        Application.Current?.TryFindResource(resourceKey) is Geometry appGeometry
            ? EnsureFrozen(resourceKey, appGeometry)
            : throw new InvalidOperationException($"缺少共享图标几何资源 {resourceKey}。");

    private static Geometry EnsureFrozen(string resourceKey, Geometry geometry) =>
        geometry.IsFrozen
            ? geometry
            : throw new InvalidOperationException($"共享图标几何资源 {resourceKey} 未冻结。");
}

// #311：间距 token（App.xaml 的 sys:Double 资源）的统一读取入口与 XAML 包装扩展。
// XAML 与 C# 共享同一真源；缺失 token 直接失败闭锁，不静默回退到硬编码副本。
internal static class SpacingTokens
{
    public const string Unit = "SpacingUnit";
    public const string FieldRow = "SpacingFieldRow";
    public const string BlockGap = "SpacingBlockGap";
    public const string CardPadding = "SpacingCardPadding";

    public static double Resolve(FrameworkElement element, string resourceKey) =>
        element.TryFindResource(resourceKey) is double elementValue
            ? elementValue
            : ResolveApplication(resourceKey);

    public static double Resolve(object? targetObject, object? rootObject, string resourceKey)
    {
        if (targetObject is FrameworkElement element && element.TryFindResource(resourceKey) is double elementValue)
        {
            return elementValue;
        }

        if (targetObject is FrameworkContentElement contentElement &&
            contentElement.TryFindResource(resourceKey) is double contentValue)
        {
            return contentValue;
        }

        if (rootObject is FrameworkElement rootElement &&
            rootElement.TryFindResource(resourceKey) is double rootElementValue)
        {
            return rootElementValue;
        }

        if (rootObject is Application rootApp &&
            rootApp.TryFindResource(resourceKey) is double rootAppValue)
        {
            return rootAppValue;
        }

        return ResolveApplication(resourceKey);
    }

    internal static double ResolveEdge(object? value, object? targetObject, object? rootObject)
    {
        if (value is null)
        {
            return 0;
        }

        if (value is double numeric)
        {
            return numeric;
        }

        if (value is string text)
        {
            var trimmed = text.Trim();
            if (trimmed.Length == 0)
            {
                return 0;
            }

            if (double.TryParse(
                    trimmed,
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var parsed))
            {
                return parsed;
            }

            return Resolve(targetObject, rootObject, trimmed);
        }

        throw new InvalidOperationException($"Unsupported spacing edge value '{value}'.");
    }

    private static double ResolveApplication(string resourceKey)
    {
        if (Application.Current?.TryFindResource(resourceKey) is double appValue)
        {
            return appValue;
        }

        throw new InvalidOperationException($"Spacing token '{resourceKey}' is not defined in application resources.");
    }
}

[MarkupExtensionReturnType(typeof(Thickness))]
public sealed class SpacingThicknessExtension : MarkupExtension
{
    public SpacingThicknessExtension() { }

    public SpacingThicknessExtension(object all)
    {
        All = all;
    }

    public object? All { get; set; }
    public object? Left { get; set; }
    public object? Top { get; set; }
    public object? Right { get; set; }
    public object? Bottom { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var target = serviceProvider.GetService(typeof(IProvideValueTarget)) as IProvideValueTarget;
        if (target?.TargetObject?.GetType().FullName == "System.Windows.SharedDp")
        {
            return this;
        }

        var root = (serviceProvider.GetService(typeof(IRootObjectProvider)) as IRootObjectProvider)?.RootObject;
        if (All is not null)
        {
            var uniform = SpacingTokens.ResolveEdge(All, target?.TargetObject, root);
            return new Thickness(
                Left is not null ? SpacingTokens.ResolveEdge(Left, target?.TargetObject, root) : uniform,
                Top is not null ? SpacingTokens.ResolveEdge(Top, target?.TargetObject, root) : uniform,
                Right is not null ? SpacingTokens.ResolveEdge(Right, target?.TargetObject, root) : uniform,
                Bottom is not null ? SpacingTokens.ResolveEdge(Bottom, target?.TargetObject, root) : uniform);
        }

        return new Thickness(
            SpacingTokens.ResolveEdge(Left, target?.TargetObject, root),
            SpacingTokens.ResolveEdge(Top, target?.TargetObject, root),
            SpacingTokens.ResolveEdge(Right, target?.TargetObject, root),
            SpacingTokens.ResolveEdge(Bottom, target?.TargetObject, root));
    }
}

[MarkupExtensionReturnType(typeof(GridLength))]
public sealed class SpacingGridLengthExtension : MarkupExtension
{
    public SpacingGridLengthExtension() { }

    public SpacingGridLengthExtension(string key)
    {
        Key = key;
    }

    public string? Key { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        if (string.IsNullOrWhiteSpace(Key))
        {
            throw new InvalidOperationException("SpacingGridLength requires a spacing token key.");
        }

        var target = serviceProvider.GetService(typeof(IProvideValueTarget)) as IProvideValueTarget;
        if (target?.TargetObject?.GetType().FullName == "System.Windows.SharedDp")
        {
            return this;
        }

        var root = (serviceProvider.GetService(typeof(IRootObjectProvider)) as IRootObjectProvider)?.RootObject;
        return new GridLength(SpacingTokens.Resolve(target?.TargetObject, root, Key.Trim()));
    }
}
