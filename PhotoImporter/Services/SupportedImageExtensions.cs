namespace PhotoImporter.Services;

public static class SupportedImageExtensions
{
    public static readonly string[] All =
    {
        ".jpg", ".jpeg", ".png", ".tif", ".tiff", ".dng",
        ".nef", // Nikon RAW
        ".cr2", ".cr3" // Canon RAW
    };
}
