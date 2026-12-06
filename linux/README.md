# QuackTV for Linux

> **Version 1.0.2 is the last QuackTV for Linux.** Linux support ends with it: there will be no further versions or fixes. The Windows and Android apps carry on. Because no newer Linux version is coming, this one no longer checks for new versions.

An IPTV player with a TV guide. You bring the playlist; it comes with no channels or content.

It does what the Windows app does: programme reminders (shown only while QuackTV is running), playlists (M3U or an Xtream Codes login), films as a poster grid or a list, series by show and season (Backspace goes back), categories, favourites, the TV guide with a timeline (XMLTV, plain, `.gz` or `.xz`, up to five guides per playlist), a settings window, a mini player and backup. A stream that never opens is retried once and reported as unreachable, and one that keeps dying is given up after five tries. The category editor can select or unselect all listed categories. The L key goes back to the channel watched before, and the options button has a sleep timer. The options button also has stream information over the picture. Licensed playback of protected channels is not available on Linux yet. The [feature table](../docs/FEATURES.md) compares the three apps.

## Which Linux

- A 64-bit Intel or AMD PC. There is no 32-bit or ARM version.
- glibc 2.34 or newer and `libmpv.so.2` (mpv 0.35 or newer).
- X11, or Wayland with XWayland.

It has played video on Ubuntu 26.04 and 24.04, Debian 13 and 12, Fedora 44 and Arch Linux. Ubuntu 22.04 and older, and Debian 11 and older, do not work.

## Install

Download `QuackTV-<version>-linux-x64.tar.gz` (64-bit PCs) from the [desktop releases](https://github.com/alexspbraz/quacktv/releases?q=desktop&expanded=true). .NET is inside it; the video engine, libmpv, comes from your distribution. .NET also uses the ICU and OpenSSL libraries, which desktop distributions already have.

1. Install libmpv:

   | Distribution | Command |
   |---|---|
   | Ubuntu, Debian and relatives | `sudo apt install libmpv2` |
   | Fedora | `sudo dnf install mpv-libs` |
   | Arch and relatives | `sudo pacman -S mpv` |

2. Unpack the download and run the installer. It needs no administrator rights.

   ```bash
   tar -xzf QuackTV-*-linux-x64.tar.gz
   ./QuackTV-*-linux-x64/install.sh
   ```

3. Start QuackTV from your applications menu.

To remove it, run `install.sh --remove`. Your playlists and settings stay.

## Graphics cards

QuackTV decodes video on the graphics card when the driver offers it, and on the processor when not. Settings, **Hardware decoding**, can also force one way.

| Card | Uses | Install |
|---|---|---|
| NVIDIA | NVDEC | NVIDIA's own driver (the open `nouveau` driver usually can't) |
| AMD | VA-API | Ubuntu, Debian: `mesa-va-drivers`. Arch: `libva-mesa-driver` or `mesa`. Fedora: `mesa-va-drivers-freeworld` from RPM Fusion, because Fedora's own build leaves out H.264 and HEVC |
| Intel | VA-API | Ubuntu, Debian: `intel-media-va-driver`. Arch: `intel-media-driver`. Fedora: `intel-media-driver` from RPM Fusion |

The app has been seen decoding with NVDEC (`nvdec-copy`) on an NVIDIA card under WSL. The AMD and Intel paths have not been tried, because VA-API does not start under WSL. The control bar shows which decoder is in use.

## What has been tried

The package was installed and played a test video on Ubuntu 26.04 and 24.04, Debian 13 and 12, Fedora 44 and Arch Linux, all running under WSL on a virtual display. Versions 1.0.0 and 1.0.1 were installed and played again on Ubuntu 26.04 only.

On Ubuntu under the same conditions, these were also tried: adding, renaming and removing playlists; categories and the category editor; search, favourites and logos; the guide, the timeline and guide matching; seeking, picture shape, fullscreen and the mini player; the settings window; English and Portuguese.

Not tried: a real Linux desktop (GNOME, KDE and so on), sound, real IPTV streams, audio tracks and subtitles, the file pickers, saving or restoring a backup through the window, and, of what is newer: the unreachable message, select and unselect all, the last channel and the sleep timer. Stream information was seen over a test video.

## Notes

- Streams with a bad security certificate are refused. Settings has a switch for providers whose certificate is broken.
- The video needs X11. On a Wayland desktop this means XWayland, which the common desktops include.
- Data is kept in `~/.local/share/QuackTV`.
- Saved playlist and guide addresses are encrypted with a key file that only your user can read. This protects less than the Windows version does: a program running as you could read the key.

## Build from source

You need the .NET 10 SDK and libmpv.

```bash
git clone https://github.com/alexspbraz/quacktv
cd quacktv
dotnet run --project linux/QuackTV.Linux -c Release
bash linux/packaging/tarball/build.sh    # the download, into linux/dist
```

Each kind of package that needs its own build files has its own folder under [`packaging/`](packaging).

## Licences

See [third-party notices](THIRD-PARTY-NOTICES.md).
