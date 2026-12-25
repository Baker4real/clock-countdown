using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace MinminCountdown;

/// <summary>
/// #408/#424：全应用唯一的静默装饰插画基元（统一原 SilentDecorativeImage / MainCoastImage /
/// ReminderCoastImage / CoastLayer）。不产生 ImageAutomationPeer 且默认不可命中、不可聚焦，
/// 避免讲述人在 UIA 内容视图中读出无意义的纯视觉图片节点。
/// </summary>
public sealed class SilentDecorativeImage : System.Windows.Controls.Image
{
    public SilentDecorativeImage()
    {
        IsHitTestVisible = false;
        Focusable = false;
    }

    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}

internal sealed class SilentDecorativeBorder : Border
{
    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}
