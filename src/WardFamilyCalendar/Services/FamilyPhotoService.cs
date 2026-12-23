using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.UI.Xaml.Media.Imaging;

namespace WardFamilyCalendar.Services;

internal static class FamilyPhotoService
{
    private const string SettingKey = "FamilyPhotoFile";
    private const string DisplayFileName = "family-photo-display.png";
    private static readonly string[] AllowedExtensions = [".jpg", ".jpeg", ".png", ".heic", ".heif"];

    public static async Task<StorageFile?> GetDisplayFileAsync()
    {
        try
        {
            StorageFolder local = ApplicationData.Current.LocalFolder;
            if (await FileExistsAsync(local, DisplayFileName))
            {
                return await local.GetFileAsync(DisplayFileName);
            }

            string? storedName = ReadStoredName();
            if (string.IsNullOrWhiteSpace(storedName) || !await FileExistsAsync(local, storedName))
            {
                return null;
            }

            return await local.GetFileAsync(storedName);
        }
        catch
        {
            return null;
        }
    }

    public static async Task<BitmapImage?> LoadBitmapAsync()
    {
        StorageFile? file = await GetDisplayFileAsync();
        if (file == null)
        {
            return null;
        }

        try
        {
            var bitmap = new BitmapImage();
            using IRandomAccessStream stream = await file.OpenReadAsync();
            await bitmap.SetSourceAsync(stream);
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    public static async Task<bool> PickAndSaveAsync()
    {
        var picker = new FileOpenPicker
        {
            ViewMode = PickerViewMode.Thumbnail,
            SuggestedStartLocation = PickerLocationId.PicturesLibrary
        };
        picker.FileTypeFilter.Add(".jpg");
        picker.FileTypeFilter.Add(".jpeg");
        picker.FileTypeFilter.Add(".png");
        picker.FileTypeFilter.Add(".heic");
        picker.FileTypeFilter.Add(".heif");

        StorageFile? picked = await picker.PickSingleFileAsync();
        if (picked == null)
        {
            return false;
        }

        string extension = Path.GetExtension(picked.Name).ToLowerInvariant();
        if (!AllowedExtensions.Contains(extension))
        {
            throw new InvalidOperationException("Choose a JPG, PNG, or HEIC photo.");
        }

        await DeleteStoredFilesAsync();

        string storedName = "family-photo" + (extension == ".jpeg" ? ".jpg" : extension);
        StorageFile copied = await picked.CopyAsync(
            ApplicationData.Current.LocalFolder,
            storedName,
            NameCollisionOption.ReplaceExisting);

        await WriteDisplayCopyAsync(copied);
        ApplicationData.Current.LocalSettings.Values[SettingKey] = storedName;
        return true;
    }

    public static async Task RemoveAsync()
    {
        await DeleteStoredFilesAsync();
        try
        {
            ApplicationData.Current.LocalSettings.Values.Remove(SettingKey);
        }
        catch
        {
        }
    }

    private static string? ReadStoredName()
    {
        try
        {
            if (ApplicationData.Current.LocalSettings.Values.TryGetValue(SettingKey, out object? value) &&
                value is string name)
            {
                return name;
            }
        }
        catch
        {
        }

        return null;
    }

    private static async Task WriteDisplayCopyAsync(StorageFile source)
    {
        using IRandomAccessStream input = await source.OpenReadAsync();
        BitmapDecoder decoder = await BitmapDecoder.CreateAsync(input);
        SoftwareBitmap softwareBitmap = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied);

        StorageFile display = await ApplicationData.Current.LocalFolder.CreateFileAsync(
            DisplayFileName,
            CreationCollisionOption.ReplaceExisting);
        using IRandomAccessStream output = await display.OpenAsync(FileAccessMode.ReadWrite);
        BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
        encoder.SetSoftwareBitmap(softwareBitmap);
        await encoder.FlushAsync();
    }

    private static async Task DeleteStoredFilesAsync()
    {
        StorageFolder local = ApplicationData.Current.LocalFolder;
        foreach (string name in new[]
                 {
                     "family-photo.jpg",
                     "family-photo.png",
                     "family-photo.heic",
                     "family-photo.heif",
                     DisplayFileName
                 })
        {
            try
            {
                if (await FileExistsAsync(local, name))
                {
                    StorageFile file = await local.GetFileAsync(name);
                    await file.DeleteAsync();
                }
            }
            catch
            {
            }
        }
    }

    private static async Task<bool> FileExistsAsync(StorageFolder folder, string name)
    {
        try
        {
            await folder.GetFileAsync(name);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
