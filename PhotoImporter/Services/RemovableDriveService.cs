using System.IO;

namespace PhotoImporter.Services;

public record RemovableDrive(string RootPath, string DisplayName)
{
    public override string ToString() => DisplayName;
}

public static class RemovableDriveService
{
    public static List<RemovableDrive> GetRemovableDrives()
    {
        var result = new List<RemovableDrive>();

        foreach (var drive in DriveInfo.GetDrives())
        {
            if (!drive.IsReady)
            {
                continue;
            }

            if (drive.DriveType != DriveType.Removable)
            {
                continue;
            }

            var label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "Thẻ nhớ" : drive.VolumeLabel;
            var display = $"{label} ({drive.Name})";
            result.Add(new RemovableDrive(drive.RootDirectory.FullName, display));
        }

        return result;
    }
}
