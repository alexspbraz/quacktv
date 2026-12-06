# Releasing

There are two release lines, so one platform can be updated without touching the other.

| Line | Tag | Title | Files |
|---|---|---|---|
| Desktop (Windows and Linux) | `desktop-vX.Y.Z` | QuackTV Desktop X.Y.Z | setup.exe, win-x64.zip, linux-x64.tar.gz, SHA256SUMS.txt, and the video engine files |
| Android | `android-vX.Y.Z` | QuackTV Android X.Y.Z | five APKs, SHA256SUMS.txt, QuackTV-android-library-sources.tar |

The README links to each line by searching the release page for "desktop" or "android". So do not write the other
line's word in a release's title or notes, and check both links after publishing.

## Version numbers

- Desktop: `<Version>` in `windows/QuackTV.App/QuackTV.App.csproj` and `linux/QuackTV.Linux/QuackTV.Linux.csproj`.
- Android: `versionName` in `android/app/build.gradle.kts`. `versionCode` is the commit count.

## Desktop

Desktop 1.0.2 is the last release with a Linux download. Its notes must say that Linux support ends with it, that there
will be no further Linux versions or fixes, and that earlier downloads stay available.

1. `windows\tools\fetch-libmpv.ps1`, then `windows\build\publish.ps1`.
2. On Linux (or WSL): `bash linux/packaging/tarball/build.sh`.
3. Make one `SHA256SUMS.txt` for the three downloads (each build script writes only its own).
4. Attach the engine files **to every release that first ships an engine**: the `mpv-dev-lgpl-…7z` that
   `fetch-libmpv.ps1` names, and the matching mpv and FFmpeg source archives. In the notes, say they are the video
   engine's source and nobody needs to download them. A later release with the same engine may link to them instead,
   so do not delete the release that holds them.
5. `gh release create desktop-vX.Y.Z --draft --title "QuackTV Desktop X.Y.Z" --notes-file notes.md <files>`

## Android

1. The signing key must be set up (`android/docs/BUILD.md`). Never commit it.
2. From `android/`: `./gradlew :core:test :app:assembleRelease`, then `bash tools/engine-sources.sh`.
3. Name the APKs `QuackTV-X.Y.Z-android-<processor>.apk` and make `SHA256SUMS.txt` for them.
4. `gh release create android-vX.Y.Z --draft --title "QuackTV Android X.Y.Z" --notes-file notes.md <files>`

Publish a draft only after downloading its files once and checking them.
