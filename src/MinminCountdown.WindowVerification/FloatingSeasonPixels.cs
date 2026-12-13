namespace MinminCountdown.WindowVerification;

// 对照同一 16:31:24 的整窗 Pbgra32 实拍，先保护信息区，再分别查两个山坡、近景和三段雪檐。
internal static class FloatingSeasonPixels
{
    internal static string Compare(string season, byte[] summer, byte[] frame)
    {
        if (summer.Length != 520 * 390 * 4 || frame.Length != summer.Length)
            throw new InvalidOperationException("四季实拍尺寸不符");

        int left = 0, right = 0, foreground = 0, ridge = 0, gable = 0, eave = 0;
        for (var y = 0; y < 390; y++)
        for (var x = 0; x < 520; x++)
        {
            var i = 4 * (y * 520 + x);
            if (summer[i + 3] != frame[i + 3])
                throw new InvalidOperationException($"{season} 轮廓改变 {x},{y}");
            int r = frame[i + 2], g = frame[i + 1], b = frame[i];
            var change = Math.Max(Math.Abs(r - summer[i + 2]), Math.Max(Math.Abs(g - summer[i + 1]), Math.Abs(b - summer[i])));
            if (change == 0) continue;
            // 二倍图缩到 1 px/DIP 时山坡边缘留一个采样像素，避开起点车身。
            var hill = y is >= 190 and < 226 && (x is >= 23 and < 129 or >= 420 and < 497);
            var garden = x is >= 108 and < 412 && y is >= 265 and < 300;
            var roof = season == "winter" && x is >= 346 and < 422 && y is >= 204 and < 243 &&
                !(x is >= 360 and < 375 && y is >= 228 and < 242);
            if (season == "summer" || !(hill || garden || roof))
                throw new InvalidOperationException($"{season} 越出点缀区 {x},{y}，差 {change}");
            if (change <= 20) continue;
            var matches = season switch
            {
                "spring" => r > g + 23 && b > g + 6,
                "autumn" => r > b + 49 && g > b + 10,
                "winter" => b > r + 8 && g > 130,
                _ => false
            };
            if (matches)
            {
                if (x is >= 31 and < 109 && y is >= 195 and < 215) left++;
                if (x is >= 453 and < 491 && y is >= 194 and < 216) right++;
                if (x is >= 186 and < 321 && y is >= 275 and < 294) foreground++;
            }
            if (roof && r > 195 && g > 200 && b > 210)
            {
                if (x is >= 365 and < 405 && y is >= 208 and < 222) ridge++;
                if (x is >= 349 and < 358 && y is >= 218 and < 237) gable++;
                if (x is >= 386 and < 416 && y is >= 231 and < 239) eave++;
            }
        }
        var counts = $"{season} left={left} right={right} foreground={foreground} ridge={ridge} gable={gable} eave={eave}";
        if (season != "summer" && (left < 300 || right < 240 || foreground < 100))
            throw new InvalidOperationException($"未合成当季远景和前景 {counts}");
        if (season == "winter" && (ridge < 180 || gable < 20 || eave < 40))
            throw new InvalidOperationException($"雪檐不全 {counts}");
        return counts;
    }
}
