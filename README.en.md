# LivePhotoArchive

**Keep an iPhone Live Photo together after it leaves your iPhone.**

Export a Live Photo to a computer and it falls apart into two files: a still image (HEIC) and a short MOV. Move them, back them up, or send them to family, and sooner or later the pair gets separated — and the few seconds of motion, sound and life in that moment are lost.

LivePhotoArchive packs the still and the MOV back together, losslessly, into a single `.livepa` archive. One file is one complete Live Photo: store it, copy it, back it up as one thing.

## What it does

- **Lossless, no transcoding.** The original photo and original MOV are stored untouched. This is archiving, not compression and not conversion to a plain video.
- **Local pairing.** The app matches photo and MOV by the identifier inside the originals. No upload, no account.
- **Double-click to relive it.** Open a `.livepa` to see the still, press play for the motion, space to pause.
- **System previews.** Quick Look and thumbnails in macOS Finder; thumbnails and preview pane in Windows Explorer.
- **Lossless restore, any time.** Extract the original photo and MOV exactly as they were, or generate a `DCIM` folder layout to import back into iPhone Photos.
- **Open format, open source.** GPL-3.0, with a published format specification. Your photos are not locked in a black box — in an emergency, the originals can be recovered from a copy of the archive with ordinary ZIP tools.

## Download

| Platform | Package | Notes |
| --- | --- | --- |
| macOS 14+, Apple silicon | `LivePhotoArchive-0.6.0-macOS-arm64.dmg` | No Intel build |
| Windows 11 x64 | `LivePhotoArchive-0.5.0-Lite-Setup-x64.exe` | Installer registers Explorer preview; checks for the .NET 10 desktop runtime |
| Windows 11 x64, portable | `LivePhotoArchive-0.5.0-Windows-x64.zip` | Bundles .NET 10, larger download |
| Windows 11 x64, .NET Framework | `LivePhotoArchive-0.5.0-Windows-net48-x64.zip` | Uses .NET Framework 4.8 / 4.8.1 |

Get them from the [Releases](https://github.com/Congfeilee/LivePhotoArchive/releases) page, or try the sample first: the [project page](https://liyunshu.cn/livephotoarchive.html) has a demo `.livepa` you can download and double-click.

## Good to know

- Builds are not code-signed or notarized yet. On first launch macOS may warn that the developer cannot be verified; verify the download source and checksum before choosing "Open Anyway" in Privacy & Security settings. If your system reports actual malware or a damaged file, stop and re-download from the release page.
- Since 0.5.0 only `.livepa` archives are read and written. Older `.lpa` / `.livephotoarchive` files and other tools' `.livp` files are left as ordinary files — restore originals with an older version first, then re-archive. Keep your original backups.
- Archives preserve the originals' EXIF and location data. Nothing leaves your machine.
- HEIC/HEVC playback on Windows depends on system media extensions.

## Feedback

Pairing failures, import problems, or an export layout you wish existed — open an issue on GitHub. Reports are read.

*中文说明见 [README.md](README.md)。*
