# Troubleshooting (Windows)

For the Android app, see [its troubleshooting page](../../android/docs/TROUBLESHOOTING.md).

Look at the log first (**Settings**, then **Open log folder**). **Copy diagnostics** on the same screen collects version and graphics details. Logs shorten addresses to the server name and file type, but read them before you share them.

## QuackTV does not start

- "Playback engine unavailable": `libmpv-2.dll` is missing from the program folder. Extract the whole zip. From source, run `windows\tools\fetch-libmpv.ps1`.
- Windows warns about an unknown publisher: the program is not code-signed. Compare your download with `SHA256SUMS.txt`.

## A channel does not play

| What you see | Likely cause |
|---|---|
| "Can't reach this stream." | the server is down, the address has expired, or it refuses your region or app. Try the address in a browser or VLC. |
| "Reconnecting in … (attempt n of 5)" | a stream that was playing broke or went silent for 15 seconds. The count starts over only after two minutes of steady playback |
| "Reconnecting in … (attempt 1 of 1)" | the stream did not open; it is tried once more |
| "… is protected (DRM)" and a lock in the list | the channel is encrypted. It plays only with a license your provider gives you, entered under **Protected channels** in the playlist's settings. Otherwise use the broadcaster's website or app. |
| A black picture and no lock | the channel may be encrypted without the playlist saying so |
| "That address is not a supported stream or file." | the address uses a protocol QuackTV does not accept |

## Picture or sound

- To see what is happening, turn on **Playback statistics** in the options button (dropped and late frames, audio/video offset).
- Stutter or a black picture: set **Settings**, **Hardware decoding** to "Off". If that helps, try another decoding method or graphics card.
- Frequent buffering: raise the network buffer to 5 or 10 seconds.
- No sound: check the mute button, then **Settings**, **Audio output**.
- Wrong shape: open the options button (the sliders) and choose **Picture**.

## Playlist or guide

| Message | Meaning |
|---|---|
| "This is a web page, not a playlist." | the address returns an error or login page |
| "The server refused the login. Check the username and password." | the Xtream provider did not accept the account |
| "This account has expired." | renew it with your provider, then refresh |
| "This server does not answer like an Xtream server." | check the server address; if you have an M3U link, add it as one |
| "This is a single stream, not a channel list." | paste it into the address box instead |
| "… unsafe addresses skipped" | some entries used protocols or paths a playlist may not use |
| "This XZ guide needs more than 64 MB of memory to unpack." | use the `.gz` or plain XML address |
| "The guide has no programmes for the coming days." | the guide is out of date; the old one is kept |
| Few channels have a guide | the guide may not cover them. Right-click a channel and choose **Choose guide channel**. |
| Times are off by whole hours | the playlist's `tvg-shift`, or a guide without time zones (read as UTC) |
| A channel is in the wrong tab | right-click it and move it to Live TV, VOD or Radio |

## Starting over

Close QuackTV and rename or delete its data folder. [Configuration](CONFIGURATION.md) says where that is.
