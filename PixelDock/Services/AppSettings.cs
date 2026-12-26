using System.IO;
using System.Text.Json;
using PixelDock.Models;

namespace PixelDock.Services;

public class AppSettings
{
    public string DestinationRoot { get; set; } = @"D:\Photos";
    public string LastSourceFolder { get; set; } = "";
    public string PathTemplate { get; set; } = PathTemplateResolver.DefaultTemplate;
    public Dictionary<string, string> LibraryDisplayNames { get; set; } = new();

    /// <summary>When each library (path relative to DestinationRoot) last received newly imported
    /// files - the sidebar lists the most recently imported libraries first.</summary>
    public Dictionary<string, DateTime> LibraryImportedAt { get; set; } = new();
    public string LikeKeyName { get; set; } = "D";
    public string MarkDeleteKeyName { get; set; } = "F";
    public double SidebarWidth { get; set; } = 280;
    public bool CompressJpgEnabled { get; set; } = false;
    public int CompressJpgQuality { get; set; } = 75;

    /// <summary>Liked / marked-for-delete state, keyed by photo path relative to DestinationRoot.</summary>
    public Dictionary<string, PhotoState> PhotoStates { get; set; } = new();

    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "PixelDock",
        "settings.json");

    // Pre-rebrand location (app used to be called PhotoImporter). Read from here if the
    // new path has nothing yet, so existing library names / like-delete state carry over.
    private static readonly string LegacySettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "PhotoImporter",
        "settings.json");

    public static AppSettings Load()
    {
        try
        {
            var path = File.Exists(SettingsPath) ? SettingsPath
                : File.Exists(LegacySettingsPath) ? LegacySettingsPath
                : null;
            if (path != null)
            {
                var json = File.ReadAllText(path);
                var settings = JsonSerializer.Deserialize<AppSettings>(json);
                if (settings != null)
                {
                    return settings;
                }
            }
        }
        catch
        {
            // Fall back to defaults if the settings file is missing or corrupt.
        }

        return new AppSettings();
    }

    public void Save()
    {
        var directory = Path.GetDirectoryName(SettingsPath)!;
        Directory.CreateDirectory(directory);
        var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(SettingsPath, json);
    }
}
