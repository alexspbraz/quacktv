# Building and installing

Run the commands on this page from the `android` folder.

## Tools

Android Studio (its bundled Java is used), SDK Platform 37.2, build-tools 36, platform-tools. Point `JAVA_HOME` at
`C:\Program Files\Android\Android Studio\jbr` and create `local.properties` with `sdk.dir=...` if Studio has not.

## Build

```
./gradlew check                 # unit tests and lint
./gradlew :app:assembleDebug    # app/build/outputs/apk/debug/
./gradlew :app:assembleRelease  # one APK per CPU type plus a universal one
./gradlew :app:bundleRelease    # .aab for Google Play (run it on its own, not together with assemble)
```

## Signing a release

Make a key once and keep it somewhere safe outside the repository. Losing it means existing installs cannot be updated.

```
keytool -genkeypair -v -keystore C:\keys\quacktv.jks -alias quacktv -keyalg RSA -keysize 4096 -validity 10000
```

Then create `keystore.properties` in the `android` folder (git ignores it):

```
storeFile=C:/keys/quacktv.jks
storePassword=...
keyAlias=quacktv
keyPassword=...
```

Without that file, release APKs are built unsigned and will not install.

## Version

`versionName` is set in `app/build.gradle.kts`; `versionCode` is the git commit count.

## Install on a TV box, phone or tablet

1. Enable Developer options (tap the build number 7 times) and USB or wireless debugging.
2. `adb connect <ip>:<port>` (wireless debugging may ask for `adb pair` first).
3. `adb install app-arm64-v8a-release.apk` (older boxes: `armeabi-v7a`; unsure: `universal`).

TV boxes also accept the APK through "Send files to TV" or a downloader app.

## Tests on a device or emulator

```
python tools/make-fixtures.py                 # emulator
.\tools\test-streams.ps1                      # keep running
adb reverse tcp:8780 tcp:8780
./gradlew :app:connectedDebugAndroidTest
adb logcat -d -s MATRIX:I TIMING:I            # codec matrix and timings
```

For a real device generate the fixtures with `--host <PC address>:8780`, start the streams with
`-Bind 0.0.0.0 -Udp 239.1.1.1:1234 -Rtp 239.1.1.2:5000`, allow TCP 8780 through the firewall and pass
`-Pandroid.testInstrumentationRunnerArguments.host=<PC address>:8780`.

Note that `connectedDebugAndroidTest` uninstalls the debug app afterwards.

## Google Play, if wanted later

Target API 36, TV banner and leanback launcher are in place. Still needed: a privacy policy ("no data collected"),
store listing that says the app contains no content, TV screenshots, and the source offer the GPL requires.
