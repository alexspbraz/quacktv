# Troubleshooting

Start with the log (Settings → Open log folder) and **Copy diagnostics**. Logs keep only the host and file type of each address, so they are safe to share; check them anyway.

## The program does not start

- **A message about .NET:** the small download needs the [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0). Or use the `standalone` download.
- **"Playback engine unavailable":** `libmpv-2.dll` is missing from the program folder. Extract the whole zip. When running from source, run `tools\fetch-libmpv.ps1`.
- **Windows warns about an unknown publisher:** the program is not code-signed. Compare the download with `SHA256SUMS.txt`.

## A channel does not play

| What you see | Likely cause |
|---|---|
| "Can't play this stream: loading failed" | the server is down, the address has expired, or it refuses your region or app. Try the address in a browser or VLC. |
| "Reconnecting… (attempt n of 5)" | a live stream broke or went silent for 15 seconds |
| "… is protected (DRM)" and a lock in the list | the broadcaster encrypts the channel; not supported, by design. Use its official website or app. |
| Black picture on a channel with no lock | it may be encrypted without the playlist saying so |
| "That address is not a supported stream or file" | the address uses a protocol QuackTV does not accept |

## Picture or sound problems

- **Stutter or black picture:** Settings → Hardware decoding → "Off". If that helps, try another decoding method or graphics card.
- **Frequent buffering:** raise the network buffer to 5 or 10 seconds.
- **No sound:** check the mute button, then Settings → Audio output.
- **Wrong shape:** gear/sliders button → Picture.

## Playlist or guide

| Message | Meaning |
|---|---|
| "This is a web page, not a playlist" | the address returns an error or login page |
| "This is a single stream, not a channel list" | paste it into the address box instead |
| "N unsafe addresses skipped" | entries used protocols or paths a playlist may not use |
| "XZ compressed guides are not supported" | use the `.gz` or plain XML address |
| "The guide has no programmes for the coming days" | the guide is out of date; the previous one is kept |
| Guide matches few channels | the guide may not cover them. Right-click a channel → Choose guide channel. |
| Programme times are off by whole hours | the playlist's `tvg-shift`, or a guide with missing time zones (treated as UTC) |

## Starting over

Close QuackTV and delete (or rename) its data folder; see [CONFIGURATION.md](CONFIGURATION.md).
