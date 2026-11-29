<div align="center">

<img src=".github/images/icon.png" width="128" alt="QuackTV icon: a duck on a little TV">

# QuackTV

An IPTV player with a TV guide. You bring the playlist.

[![Latest release](https://img.shields.io/github/v/release/alexspbraz/quacktv?label=download&color=2563C9)](https://github.com/alexspbraz/quacktv/releases/latest)
[![Desktop: MIT license](https://img.shields.io/badge/desktop-MIT-FFD23F)](LICENSE)
[![Android: GPL-3.0 license](https://img.shields.io/badge/android-GPL--3.0-FFD23F)](android/LICENSE)

<img src=".github/images/main.png" width="900" alt="QuackTV for Windows with channel groups, a channel list showing programme progress, video and programme details">

</div>

QuackTV is free, needs no account and sends no telemetry. It comes with no channels or content. It reads M3U playlists and Xtream Codes logins, shows a TV guide with programme reminders, and groups films and series with their posters.

| Platform | Folder | State |
|---|---|---|
| Windows 10 and 11 | [`windows/`](windows/README.md) | ready, download from [Releases](https://github.com/alexspbraz/quacktv/releases/latest) |
| Android, Android TV and Google TV | [`android/`](android/README.md) | new, download from [Releases](https://github.com/alexspbraz/quacktv/releases/latest) |
| Linux (Ubuntu, Debian, Fedora, Arch) | [`linux/`](linux/README.md) | new, download from [Releases](https://github.com/alexspbraz/quacktv/releases/latest), [install notes](linux/README.md#install) |

The Windows and Linux apps share their core code, which lives in [`shared/`](shared). The [feature table](docs/FEATURES.md) shows what each app has.

## Translations

Adding a language takes one file and no programming. See [translating the Windows and Linux apps](windows/docs/TRANSLATING.md) or [translating the Android app](android/TRANSLATING.md).

## License

The desktop code is under the [MIT License](LICENSE). The Android app in `android/` is under [GPL-3.0](android/LICENSE), because the FFmpeg decoders it uses are GPL. See the third-party notices for [Windows](windows/THIRD-PARTY-NOTICES.md), [Linux](linux/THIRD-PARTY-NOTICES.md) and [Android](android/THIRD-PARTY-NOTICES.md).
