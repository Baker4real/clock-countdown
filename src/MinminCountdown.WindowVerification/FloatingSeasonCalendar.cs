namespace MinminCountdown.WindowVerification;

internal static class FloatingSeasonCalendar
{
    internal static void Verify()
    {
        string?[] months = ["winter", "winter", "spring", "spring", "spring", null, null, null,
            "autumn", "autumn", "autumn", "winter"];
        foreach (var year in new[] { 2027, 2028 })
        {
            for (var month = 1; month <= 12; month++)
            {
                // 以 UTC 月末 16:00 为独立样例，覆盖平年、闰日和年界。
                var midnight = new DateTimeOffset(year, month, DateTime.DaysInMonth(year, month), 16, 0, 0, TimeSpan.Zero);
                Check(midnight.AddTicks(-1), months[month - 1]);
                Check(midnight, months[month % 12]);
                Check(midnight.ToOffset(TimeSpan.FromHours(-7)), months[month % 12]);
            }
        }

        static void Check(DateTimeOffset instant, string? expected)
        {
            var actual = FloatingCoastSeason.OverlayAt(instant);
            if (actual != expected)
                throw new InvalidOperationException($"{instant:O} 海湾点缀应为 {expected ?? "夏季原图"}，实际为 {actual ?? "夏季原图"}");
        }
    }
}
