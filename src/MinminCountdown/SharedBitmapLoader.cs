using System.Windows.Media.Imaging;

namespace MinminCountdown;

internal static class SharedBitmapLoader
{
    internal static BitmapImage? Load(string path, int decodePixelWidth = 0, int decodePixelHeight = 0)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        if (decodePixelWidth > 0)
        {
            image.DecodePixelWidth = decodePixelWidth;
        }

        if (decodePixelHeight > 0)
        {
            image.DecodePixelHeight = decodePixelHeight;
        }

        image.UriSource = new Uri(path, UriKind.Absolute);
        image.EndInit();
        image.Freeze();
        return image;
    }
}
