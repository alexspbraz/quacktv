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
