# QuackTV

Lightweight Windows IPTV player (C# / .NET 10 / WPF, playback by libmpv). Plays only streams and files you provide.

**Status: early.** Playback works. Playlists, EPG, settings and installer are not built yet.

## Build and run

Needs Windows 10/11 x64 and the .NET 10 SDK. No Visual Studio.

```powershell
.\tools\fetch-libmpv.ps1                      # once: downloads and verifies libmpv-2.dll into native\
dotnet test                                   # run after fetch-libmpv
dotnet run --project src\QuackTV.App -c Release
```

An optional argument plays a file or stream address on start: `QuackTV.exe udp://127.0.0.1:12345`.

Local test streams (needs ffmpeg and python): `.\tools\test-streams.ps1`.

## Keys

| Key | Action |
|---|---|
| Space | Play / pause |
| S | Stop |
| M | Mute |
| + / - | Volume |
| F, F11 | Fullscreen (Esc leaves) |
| Ctrl+O | Open file |
| Enter | Play the typed address |

Fullscreen only: double-click leaves, mouse wheel changes volume.
