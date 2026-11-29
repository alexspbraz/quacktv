# QuackTV for Linux

The Linux app is being built. It runs, but it is not ready to use as your player yet, and there is no download.

## What has been tried

- Adding, renaming and removing playlists
- Categories, search, favourites, moving a channel to another category, channel logos
- Playing channels and stream addresses, typing channel numbers, next channel
- Seeking in a film with the slider and arrow keys, picture shape
- The protected-channel message, fullscreen with the controls below the video
- Programme details under the video, from an XMLTV guide
- The settings window: theme, keep on top, copying diagnostics, clearing the watch history
- English and Portuguese (Portugal), following the system language or the `Language` setting

This was on Ubuntu 26.04 under WSL and on a virtual display, with test streams. No real Linux desktop, graphics card decoding or other distribution has been tried.

## Built but not tried yet

Audio tracks and subtitles, playback speed, network buffer, hiding channels and categories, the VOD and Radio tabs, the file picker, and the other settings (audio output, preferred languages, start-up options, opening the data and log folders).

## Not there yet

The full-screen TV guide, editing many categories at once, choosing a channel's guide match, the mini player and downloads.

## Run it from source

You need the .NET 10 SDK and libmpv. On Ubuntu:

```bash
sudo apt install dotnet-sdk-10.0 libmpv2
git clone https://github.com/alexspbraz/quacktv
cd quacktv
dotnet run --project linux/QuackTV.Linux -c Release
```

Package names differ on other distributions. The video needs X11, so on a Wayland desktop XWayland must be available.

Data is kept in `~/.local/share/QuackTV`. Saved playlist and guide addresses are encrypted with a key file that only your user can read, which protects less than the Windows version does: a program running as you could read it.

## Packaging

The plan is one app for Ubuntu, Debian, Fedora, Arch and other distributions. Each kind of package that needs its own build files will get its own subfolder here.

## Licences

See [third-party notices](THIRD-PARTY-NOTICES.md).
