# Contributing

Help is welcome.

To translate QuackTV, follow [windows/docs/TRANSLATING.md](windows/docs/TRANSLATING.md) for Windows and Linux, or [android/TRANSLATING.md](android/TRANSLATING.md) for Android. Each is one JSON file and needs no programming.

To report a bug, open an issue that says what you did, what you expected and what happened. The details from **Settings**, **Copy diagnostics** help. Don't paste your playlist address, because it often contains your password.

To change the code, build and test as the [Windows README](windows/README.md#build-from-source) describes (Linux: [linux/README.md](linux/README.md#run-it-from-source); Android: [android/docs/BUILD.md](android/docs/BUILD.md)). Keep each change small and add a test for new logic.

Features that bypass DRM or a provider's restrictions, or that supply channels or content, will not be accepted.
