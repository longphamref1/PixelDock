using System.IO;
using System.Threading;
using System.Windows.Media.Imaging;

namespace PixelDock.Services;

public static class ImageRotationService
{
    public static readonly string[] RotatableExtensions = { ".jpg", ".jpeg", ".png", ".tif", ".tiff" };

    private static readonly HashSet<string> InProgressPaths = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object InProgressLock = new();

    /// <summary>Physically rotates the pixels of a JPG/PNG/TIFF file and overwrites it in place.
    /// RAW files (NEF/CR2/CR3/DNG) are intentionally not supported here - re-encoding would destroy
    /// the original sensor data, so callers should check <see cref="RotatableExtensions"/> first.</summary>
    public static void RotateAndSave(string filePath, int angleDegrees)
    {
        lock (InProgressLock)
        {
            if (!InProgressPaths.Add(filePath))
            {
                throw new InvalidOperationException("Ảnh này đang được xoay, vui lòng đợi thao tác trước hoàn tất rồi thử lại.");
            }
        }

        try
        {
            BitmapFrame originalFrame;
            int orientationAngle;
            using (var inputStream = File.OpenRead(filePath))
            {
                var decoder = BitmapDecoder.Create(inputStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                originalFrame = decoder.Frames[0];
                orientationAngle = ImageOrientation.ReadClockwiseAngle(originalFrame);
            }

            // The saved file carries no Orientation tag, so bake the tag's rotation into the pixels
            // too - otherwise a tagged portrait would end up turned relative to what the user saw.
            var totalAngle = ((orientationAngle + angleDegrees) % 360 + 360) % 360;
            var rotated = new TransformedBitmap(originalFrame, new System.Windows.Media.RotateTransform(totalAngle));

            BitmapEncoder encoder = System.IO.Path.GetExtension(filePath).ToLowerInvariant() switch
            {
                ".png" => new PngBitmapEncoder(),
                ".tif" or ".tiff" => new TiffBitmapEncoder(),
                _ => new JpegBitmapEncoder { QualityLevel = 95 }
            };
            encoder.Frames.Add(BitmapFrame.Create(rotated));

            // Unique temp file name (instead of a fixed "<file>.rotate.tmp") so a stale leftover
            // from a previous failed attempt can never collide with the current one.
            var tempPath = filePath + "." + Guid.NewGuid().ToString("N") + ".rotate.tmp";

            WithRetry(() =>
            {
                using var outputStream = new FileStream(tempPath, FileMode.Create);
                encoder.Save(outputStream);
            });

            WithRetry(() => File.Replace(tempPath, filePath, null));
        }
        finally
        {
            lock (InProgressLock)
            {
                InProgressPaths.Remove(filePath);
            }
        }
    }

    /// <summary>Retries a file operation a few times with a short delay - antivirus, Windows Search
    /// Indexer or cloud-sync tools (OneDrive) can briefly lock a file right after it's created.</summary>
    private static void WithRetry(Action action)
    {
        const int maxAttempts = 5;
        const int delayMilliseconds = 200;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (IOException) when (attempt < maxAttempts)
            {
                Thread.Sleep(delayMilliseconds);
            }
        }
    }
}
