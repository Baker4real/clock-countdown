using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MinminCountdown;

internal static class FloatingCoastLight
{
    // 只在海湾按 DPI 解码时分色一次。沿用原图的星点、云纹与高光，
    // 靠近窗框、花坡时渐退；正文、车身和玩偶不是调色输入。
    internal static (ImageBrush Dawn, ImageBrush Pink) FromBay(BitmapSource bay)
    {
        var width = bay.PixelWidth;
        var height = bay.PixelHeight;
        var stride = width * 4;
        var dawn = new byte[stride * height];
        var pink = new byte[dawn.Length];
        new FormatConvertedBitmap(bay, PixelFormats.Bgra32, null, 0).CopyPixels(dawn, stride, 0);
        for (var y = 0; y < height; y++)
        {
            var top = y * 390d / height;
            var vertical = Math.Clamp(Math.Min((top - 51) / 18, (265 - top) / 58), 0, 1);
            for (var x = 0; x < width; x++)
            {
                var i = y * stride + x * 4;
                var edge = Math.Min(x, width - x - 1) * 520d / width;
                var weight = vertical * Math.Clamp((edge - 23) / 18, 0, 1);
                // 渐退写入颜色而非透明度，中点叠加时不会混入第二层清晨色。
                if (weight == 0 || dawn[i + 3] != 255)
                {
                    dawn[i + 3] = 0;
                    continue;
                }
                pink[i + 3] = 255;

                var b = dawn[i];
                var g = dawn[i + 1];
                var r = dawn[i + 2];
                var peak = Math.Max(r, Math.Max(g, b));
                byte Blend(byte source, int target) => (byte)Math.Round(source + (target - source) * weight);
                dawn[i] = Blend(b, (b + 9 * peak) / 10);
                dawn[i + 1] = Blend(g, (g + peak) / 2);
                dawn[i + 2] = Blend(r, Math.Max(0, g - (255 - g) / 4));
                pink[i] = Blend(b, (3 * g + 2 * b) / 5);
                pink[i + 1] = Blend(g, (3 * g + peak) / 4);
                pink[i + 2] = Blend(r, (r + 5 * peak) / 6);
            }
        }
        return (MakeBrush(dawn), MakeBrush(pink));

        ImageBrush MakeBrush(byte[] pixels)
        {
            var brush = new ImageBrush(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride));
            brush.Freeze();
            return brush;
        }
    }
}
