using Android.Content;
using Android.Provider;
using ReunionLiterary.UI.Services;

namespace ReunionLiterary.Host.Maui;

/// <summary>
/// Saves an export to Android's shared Downloads (F-17, F-46, F-81). An app can't write there by path, and its own "Downloads" folder is
/// private, so the file goes through the media store (Android 10 and later, no permission needed). Older versions show the share sheet,
/// where the user picks what to do with the file.
/// </summary>
internal sealed class AndroidFileSaver : IFileSaver
{
    public async Task<string> SaveAsync(string fileName, string contentType, byte[] data, CancellationToken ct = default)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            var path = Path.Combine(FileSystem.CacheDirectory, fileName);
            await File.WriteAllBytesAsync(path, data, ct);
            await Share.Default.RequestAsync(new ShareFileRequest(fileName, new ShareFile(path, contentType)));
            return $"Choose where to send {fileName}.";
        }

        var resolver = Platform.AppContext.ContentResolver ?? throw new IOException("Android's file storage isn't available.");
        Android.Net.Uri? uri = null;
        try
        {
            using var values = new ContentValues();
            values.Put(MediaStore.IMediaColumns.DisplayName, fileName); // a name that is taken gets a number from Android
            values.Put(MediaStore.IMediaColumns.MimeType, contentType);
            uri = resolver.Insert(MediaStore.Downloads.ExternalContentUri, values) ?? throw new IOException("Android wouldn't create the file in Downloads.");
            await using var stream = resolver.OpenOutputStream(uri) ?? throw new IOException("Android wouldn't open the file in Downloads.");
            await stream.WriteAsync(data, ct);
            await stream.FlushAsync(ct);
        }
        catch (Exception ex) when (ex is Java.Lang.Throwable or IOException or OperationCanceledException)
        {
            if (uri is not null)
            {
                resolver.Delete(uri, null, null); // don't leave half a file
            }

            if (ex is Java.Lang.Throwable)
            {
                throw new IOException("The file couldn't be saved to Downloads.", ex);
            }

            throw;
        }

        return $"Saved {fileName} to Downloads.";
    }
}
