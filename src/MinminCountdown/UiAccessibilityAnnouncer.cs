using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace MinminCountdown;

internal static class UiAccessibility
{
    public static T Name<T>(T element, string name)
        where T : FrameworkElement
    {
        AutomationProperties.SetName(element, FoldAccessibleName(name));
        return element;
    }

    internal static string FoldAccessibleName(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return name ?? string.Empty;
        }

        var builder = new StringBuilder(name.Length);
        var pendingSpace = false;
        foreach (var ch in name)
        {
            if (char.IsWhiteSpace(ch))
            {
                pendingSpace = true;
                continue;
            }

            if (pendingSpace && builder.Length > 0)
            {
                builder.Append(' ');
            }

            builder.Append(ch);
            pendingSpace = false;
        }

        return builder.ToString();
    }

    public static void MarkLive(TextBlock textBlock)
    {
        AutomationProperties.SetLiveSetting(textBlock, AutomationLiveSetting.Polite);
    }

    // #216：全仓直播区文本的唯一更新入口。文本真正变化后才改可访问名并触发
    // LiveRegionChanged；相同文本（分钟级刷新、重复筛选摘要）不重复播报。
    // XAML 已写上初值时，补齐尚未设置的可访问名并只播报这一次。
    internal static event Action<TextBlock>? Announced;
    public static void Announce(TextBlock target, string text, Action<TextBlock>? afterText = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (string.Equals(ColorEmojiText.GetSourceText(target), text, StringComparison.Ordinal))
        {
            if (!string.Equals(AutomationProperties.GetName(target), text, StringComparison.Ordinal))
            {
                AutomationProperties.SetName(target, text);
                afterText?.Invoke(target);
                RaiseLiveRegionChanged(target);
                Announced?.Invoke(target);
                return;
            }

            afterText?.Invoke(target);
            return;
        }

        if (ColorEmojiEngine.MayContainColorEmoji(text))
        {
            ColorEmojiText.SetText(target, text);
        }
        else
        {
            ColorEmojiText.ResetToPlainText(target, text);
            target.Text = text;
        }
        AutomationProperties.SetName(target, text);
        afterText?.Invoke(target);
        RaiseLiveRegionChanged(target);
        Announced?.Invoke(target);
    }

    private static void RaiseLiveRegionChanged(TextBlock target)
    {
        var peer = UIElementAutomationPeer.FromElement(target)
            ?? UIElementAutomationPeer.CreatePeerForElement(target);
        if (peer is null)
        {
            return;
        }

        if (!HasAutomationProvider(target, peer) && Window.GetWindow(target) is Window owner)
        {
            owner.UpdateLayout();
            var windowPeer = UIElementAutomationPeer.FromElement(owner)
                ?? UIElementAutomationPeer.CreatePeerForElement(owner);
            if (windowPeer is not null)
            {
                RealizeAutomationTree(windowPeer);
            }

            peer = UIElementAutomationPeer.FromElement(target) ?? peer;
        }

        peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    // #316：通过受保护的公开框架 API AutomationPeer.ProviderFromPeer 探测 provider，不再反射非公开成员。
    private static bool HasAutomationProvider(UIElement target, AutomationPeer peer) =>
        new AutomationProviderProbePeer(target).HasProvider(peer);

    private sealed class AutomationProviderProbePeer(UIElement owner) : UIElementAutomationPeer(owner)
    {
        internal bool HasProvider(AutomationPeer target) =>
            ProviderFromPeer(target.EventsSource ?? target) is not null;
    }

    public static void BindAnnouncedText(
        TextBlock target,
        INotifyPropertyChanged source,
        string propertyName,
        Func<string?> readText)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(readText);

        void Push() => Announce(target, readText() ?? string.Empty);

        source.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is null ||
                string.Equals(args.PropertyName, propertyName, StringComparison.Ordinal))
            {
                Push();
            }
        };
        Push();
    }

    private static void RealizeAutomationTree(AutomationPeer peer)
    {
        IReadOnlyList<AutomationPeer>? children;
        try
        {
            children = peer.GetChildren();
        }
        catch (ElementNotAvailableException)
        {
            return;
        }

        if (children is null)
        {
            return;
        }

        foreach (var child in children)
        {
            RealizeAutomationTree(child);
        }
    }
}

/// <summary>
/// #156：退出控件朗读的文本（Web aria-hidden 的 WPF 映射——不产生自动化 peer，元素整体
/// 不进 UIA 树，装饰手写体与分段裸数字因此不再被当作独立内容控件朗读）。
/// 不携带信息语义：信息一律由携带可访问名的宿主控件（如图标按钮、分段按钮名）承担。
/// 渲染与 <see cref="TextBlock"/> 完全一致，只影响自动化树。
/// </summary>
internal sealed class SilentTextBlock : TextBlock
{
    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}
