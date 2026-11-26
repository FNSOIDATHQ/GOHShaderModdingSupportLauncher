using Avalonia.Automation;
using Avalonia.Media.Imaging;

namespace GOHShaderModdingSupportLauncher;

public partial class WorkshopPublishingPage
{
    private CancellationTokenSource? coverLoad;
    private string? coverErrorKey;

    private void RefreshCover()
    {
        ClearCover();
        string? path = preview.Text?.Trim();
        if (!active || closed || string.IsNullOrEmpty(path)) return;
        var source = new CancellationTokenSource();
        coverLoad = source;
        _ = LoadCoverAsync(path, source);
    }

    private async Task LoadCoverAsync(string path, CancellationTokenSource source)
    {
        Bitmap? bitmap = null;
        try
        {
            var token = source.Token;
            await Task.Delay(150, token);
            if (!Path.IsPathFullyQualified(path)) throw new InvalidDataException();
            bitmap = await Task.Run(() => ModLocalPreviewFiles.ReadSelectedImage(new FileInfo(path), 720, 360, token), token);
            token.ThrowIfCancellationRequested();
            coverImage.Source = bitmap;
            bitmap = null;
            coverImage.IsVisible = true;
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!source.IsCancellationRequested)
            {
                coverErrorKey = ex is ModLocalPreviewFiles.PreviewTooLargeException ? "MP_TooLarge" : "MP_ReadError";
                LocalizeCover();
            }
        }
        finally
        {
            bitmap?.Dispose();
            if (coverLoad == source) coverLoad = null;
            source.Dispose();
        }
    }

    private void LocalizeCover()
    {
        AutomationProperties.SetName(coverImage, T("Preview"));
        coverError.Text = coverErrorKey is null ? null : LocalizedStrings.Instance.Get(coverErrorKey);
        coverError.IsVisible = coverErrorKey is not null;
    }

    private void ClearCover()
    {
        coverLoad?.Cancel();
        var previous = coverImage.Source as Bitmap;
        coverImage.Source = null;
        coverImage.IsVisible = false;
        previous?.Dispose();
        coverErrorKey = null;
        coverError.IsVisible = false;
    }
}
