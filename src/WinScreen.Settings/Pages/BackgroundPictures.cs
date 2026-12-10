using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;
using WinScreen.Glass;

namespace WinScreen.SettingsApp.Pages;

// Pictures of chosen files, read once each: Windows' own thumbnail, which for a video is the frame File Explorer shows,
// and the file's own size for fits that keep it. A link isn't fetched.
internal sealed class BackgroundPictures
{
    internal sealed record Picture(ImageSource Source, int Width, int Height);

    private readonly Dictionary<string, Task<Picture?>> _made = new(StringComparer.OrdinalIgnoreCase);

    // On the UI thread.
    internal Task<Picture?> Of(string file, uint size)
    {
        string key = size + "|" + file;
        if (!_made.TryGetValue(key, out Task<Picture?>? made)) _made[key] = made = Read(file, size);
        return made;
    }

    internal void Forget() => _made.Clear();

    private static async Task<Picture?> Read(string file, uint size)
    {
        if (file.Length == 0 || BackdropText.IsLinkText(file)) return null;
        try
        {
            StorageFile storage = await StorageFile.GetFileFromPathAsync(file);
            using StorageItemThumbnail? thumbnail = await storage.GetThumbnailAsync(ThumbnailMode.SingleItem, size, ThumbnailOptions.ResizeThumbnail);
            if (thumbnail is null) return null;
            var source = new BitmapImage();
            await source.SetSourceAsync(thumbnail);
            (int width, int height) = (source.PixelWidth, source.PixelHeight);
            if (BackdropText.IsVideoText(file))
            {
                VideoProperties video = await storage.Properties.GetVideoPropertiesAsync();
                if (video.Width > 0 && video.Height > 0) (width, height) = ((int)video.Width, (int)video.Height);
            }
            else
            {
                ImageProperties image = await storage.Properties.GetImagePropertiesAsync();
                if (image.Width > 0 && image.Height > 0) (width, height) = ((int)image.Width, (int)image.Height);
            }
            return width > 0 && height > 0 ? new Picture(source, width, height) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or COMException)
        {
            Diagnostics.Log.Swallowed(e); // Gone, or not a picture Windows can read: shown without one.
            return null;
        }
    }
}
