# Third-party components

| Component | License | Source |
|---|---|---|
| libmpv (`libmpv-2.dll`, LGPL build, pinned in `tools/fetch-libmpv.ps1`) | LGPL-2.1-or-later | https://github.com/mpv-player/mpv, build: https://github.com/zhongfly/mpv-winbuild |
| FFmpeg (statically linked into libmpv) | LGPL-3.0 | https://ffmpeg.org |
| .NET 10 runtime and WPF | MIT | https://github.com/dotnet |
| Microsoft.Data.Sqlite, System.Security.Cryptography.ProtectedData | MIT | https://github.com/dotnet |
| SQLitePCLRaw (SQLite itself is public domain) | Apache-2.0 | https://github.com/ericsink/SQLitePCL.raw |
| xUnit (tests only) | Apache-2.0 | https://github.com/xunit |

`libmpv-2.dll` is dynamically loaded and can be replaced by any compatible build.
The build's maintainer does not guarantee that every LGPL-incompatible component is disabled;
verify before redistributing outside personal or open-source use.

The license texts for libmpv and FFmpeg are in `licenses/`. The library is built from
mpv commit `1eab28e7b5`; its build scripts and the exact source revisions of everything linked
into it are published at https://github.com/zhongfly/mpv-winbuild (release `2026-11-28-1eab28e7b5`).
The self-contained download also includes the .NET runtime (MIT).

A copy of the exact binary archive, with the mpv (`1eab28e7b5`) and FFmpeg (`67240ca40`) source it was built from, is kept in this project's `libmpv-2026-11-28` release.
The other libraries linked into the build are listed with their sources in the upstream build scripts.
