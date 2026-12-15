using MinminCountdown.Core;

namespace MinminCountdown;

internal static class FloatingCoastSeason
{
    // 夏季沿用原海湾，不请求额外图层。其他季节的缺图由装图处报告。
    internal static string? OverlayAt(DateTimeOffset nowUtc) => ChinaStandardTime.ToBeijingTime(nowUtc).Month switch
    {
        3 or 4 or 5 => "spring",
        6 or 7 or 8 => null,
        9 or 10 or 11 => "autumn",
        _ => "winter"
    };
}
