using System.IO;

namespace Essentials.Tools.FileSearch;

/// <summary>A drive that can be searched.</summary>
public sealed record Drive(string Root, string Name, string Format, bool IsFixed, bool IsNetwork)
{
    public bool IsNtfs => Format.Equals("NTFS", StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<Drive> All()
    {
        var drives = new List<Drive>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Network)) continue;
            try
            {
                if (!drive.IsReady) continue;
                var label = drive.VolumeLabel.Length > 0 ? drive.VolumeLabel : drive.DriveType switch
                {
                    DriveType.Removable => "Removable drive",
                    DriveType.Network => "Network drive",
                    _ => "Local drive",
                };
                drives.Add(new Drive(drive.Name, $"{label} ({drive.Name.TrimEnd('\\')})", drive.DriveFormat,
                    drive.DriveType == DriveType.Fixed, drive.DriveType == DriveType.Network));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { } // pulled out just now
        }
        return drives;
    }
}
