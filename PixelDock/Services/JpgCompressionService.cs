using System.IO;
using System.Threading;
using System.Windows.Media.Imaging;

namespace PixelDock.Services;

public static class JpgCompressionService
{
    /// <summary>Subfolder name (next to the originals) that compressed JPG exports are written into.
    /// Shared with LibraryDiscoveryService/PhotoViewerService so it never shows up as its own library
    /// or gets mixed into the main photo grid.</summary>
    public const string CompressedSubfolderName = "Nén";

    public static readonly string[] CompressibleExtensions = { ".jpg", ".jpeg" };

    /// <summary>Re-encodes a JPG at a lower quality into a brand-new file. The source file is only
    /// ever read, never modified - callers keep the original untouched alongside this output.</summary>
    public static void CompressTo(string sourceFilePath, string destinationPath, int qualityLevel)
    {
        BitmapFrame frame;
        using (var inputStream = File.OpenRead(sourceFilePath))
        {
            var decoder = BitmapDecoder.Create(inputStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            frame = decoder.Frames[0];
        }

        var encoder = new JpegBitmapEncoder { QualityLevel = qualityLevel };
        encoder.Frames.Add(frame);

        var destinationDirectory = Path.GetDirectoryName(destinationPath)!;
        Directory.CreateDirectory(destinationDirectory);

        // Unique temp file name so a stale leftover from a previous failed attempt can never
        // collide with the current one (same defensive approach as ImageRotationService).
        var tempPath = destinationPath + "." + Guid.NewGuid().ToString("N") + ".tmp";

        WithRetry(() =>
        {
            using var outputStream = new FileStream(tempPath, FileMode.Create);
            encoder.Save(outputStream);
        });

        WithRetry(() => File.Move(tempPath, destinationPath, overwrite: true));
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
