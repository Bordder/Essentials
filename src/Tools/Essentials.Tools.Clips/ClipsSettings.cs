using System.Text.Json.Serialization;
using Essentials.Tools.Clips.Engine;

namespace Essentials.Tools.Clips;

public enum ComputerSound { Off, Everything, OnlyThisWindow }

public sealed class ClipsSettings
{
    public string Folder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyVideos) is { Length: > 0 } videos ? videos : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Essentials");
    /// <summary>Which screen, counted from the main one. Windows are not remembered because they come and go.</summary>
    public int Screen { get; set; }

    public int Fps { get; set; } = 60;
    /// <summary>Zero keeps the original size.</summary>
    public int MaxHeight { get; set; }
    public ClipQuality Quality { get; set; } = ClipQuality.High;
    public VideoCodec Codec { get; set; } = VideoCodec.H264;
    public bool Cursor { get; set; } = true;

    public ComputerSound Computer { get; set; } = ComputerSound.Everything;
    /// <summary>Off until the person turns it on, because it records their voice.</summary>
    public bool Microphone { get; set; }
    /// <summary>Null follows the Windows default.</summary>
    public string? MicrophoneId { get; set; }
    public double ComputerVolume { get; set; } = 1;
    public double MicrophoneVolume { get; set; } = 1;
    public bool SeparateTracks { get; set; }

    public bool Replay { get; set; }
    public int ReplaySeconds { get; set; } = 30;

    public string RecordKey { get; set; } = "Ctrl+Alt+R";
    public string ReplayKey { get; set; } = "Ctrl+Alt+S";
    public bool ShowNotices { get; set; } = true;

    public double PlayerVolume { get; set; } = 1;
    /// <summary>The size limit chosen last for clips to send. Discord takes 20 MB without Nitro since August 2026.</summary>
    public int ShareMegabytes { get; set; } = 20;

    /// <summary>Puts values from a hand-edited file back in range.</summary>
    public ClipsSettings Cleaned()
    {
        if (Fps is not (30 or 60 or 120)) Fps = 60;
        if (MaxHeight is not (0 or 720 or 1080 or 1440)) MaxHeight = 0;
        ReplaySeconds = Math.Clamp(ReplaySeconds, 3, 1200);
        ComputerVolume = Math.Clamp(ComputerVolume, 0, 2);
        MicrophoneVolume = Math.Clamp(MicrophoneVolume, 0, 2);
        ShareMegabytes = Math.Clamp(ShareMegabytes, 1, 2000);
        PlayerVolume = Math.Clamp(PlayerVolume, 0, 1.5);
        if (string.IsNullOrWhiteSpace(Folder)) Folder = new ClipsSettings().Folder;
        return this;
    }
}
