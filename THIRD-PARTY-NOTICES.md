# Parts made by other people

Essentials uses these unmodified libraries. The licences below cover those parts only.

## In this repository, as compiled DLLs

| Part | Licence | Source |
|---|---|---|
| FFmpeg (`src/Tools/Essentials.Tools.Clips/Native`) | LGPL 2.1 or later | [commit d54a7f7](https://github.com/FFmpeg/FFmpeg/tree/d54a7f72202e186fa0e575fd24f6a083a4140938) |
| 7-Zip 26.07 (`src/Tools/Essentials.Tools.Archives/Native`) | LGPL 2.1 or later, with the unRAR restriction on the RAR code, and BSD | [commit c1cca6e](https://github.com/ip7z/7zip/tree/c1cca6e5e2f62b5db537c5ab7c2d918e6718cc9b) |

The FFmpeg DLLs also contain dav1d, OpenH264, Intel VPL, zlib and MinGW-w64 runtime code. Each `Native` folder has the
full licence text, the exact source commits and the script that builds the DLLs. You can replace the DLLs with your own
build. The FFmpeg and 7-Zip source is also attached to each release, next to the download.

The unRAR restriction means that the RAR code may not be used to make a program that creates RAR archives.

## Fetched from NuGet when building, and included in the download

| Part | Licence | Source |
|---|---|---|
| .NET 10 runtime and Windows Desktop runtime | MIT | https://github.com/dotnet/dotnet |
| FFmpeg.AutoGen 9.0.1 | MIT | https://github.com/Ruslan-B/FFmpeg.AutoGen |
| Magick.NET 15.1.2 | Apache 2.0 | https://github.com/dlemstra/Magick.NET |
| ImageMagick and its picture libraries, inside Magick.NET (some are LGPL) | See `licenses/ImageMagick-Notice.txt` in the download | https://github.com/dlemstra/Magick.Native |
| LibreHardwareMonitorLib 0.9.6 | MPL 2.0 | https://github.com/LibreHardwareMonitor/LibreHardwareMonitor |
| DiskInfoToolkit 1.1.2 | MPL 2.0 | https://github.com/Blacktempel/DiskInfoToolkit |
| RAMSPDToolkit-NDD 1.4.2 | MPL 2.0 | https://github.com/Blacktempel/RAMSPDToolkit |
| BlackSharp.Core 1.0.7 | MPL 2.0 | https://github.com/Blacktempel/BlackSharp |
| HidSharp 2.6.4 | Apache 2.0 | https://software.seekye.com/hidsharp |
| Mono.Posix.NETStandard 1.0.0 | MIT | https://github.com/mono/mono |
| Microsoft.Diagnostics.Tracing.TraceEvent 4.0.2 | MIT | https://github.com/microsoft/perfview |
| [NSIS](https://nsis.sourceforge.io/License) 3.09, which the setup file is made with | zlib/libpng, and CPL 1.0 for its LZMA part | https://nsis.sourceforge.io |

MPL 2.0: https://www.mozilla.org/MPL/2.0/

The event numbers for reading frame times follow [PresentMon](https://github.com/GameTechDev/PresentMon) by Intel, MIT.
