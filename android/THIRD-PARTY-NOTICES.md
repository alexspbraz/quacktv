# Third-party software (Android)

| Component | License |
|---|---|
| AndroidX (Compose, TV Material, Room, Paging, WorkManager, DataStore, Media3, Activity, Lifecycle, Core) | Apache-2.0 |
| Kotlin and kotlinx.coroutines | Apache-2.0 |
| [NextLib](https://github.com/anilbeesetti/nextlib) media3ext (includes FFmpeg) | GPL-3.0 |
| LibRtmp-Client, through Media3's RTMP data source | LGPL-2.1 |
| OkHttp and Okio | Apache-2.0 |
| Coil | Apache-2.0 |
| [XZ for Java](https://tukaani.org/xz/java.html) | 0BSD |
| Gson | Apache-2.0 |
| Guava, through Media3 | Apache-2.0 |

Because of NextLib, a distributed build of QuackTV is covered by the GPL-3.0 (see `LICENSE`), and its source must be
offered with it. The APKs contain these native libraries, through NextLib 1.11.1-0.19.0 and Media3:

| Library | Version | License |
|---|---|---|
| FFmpeg (built with its version 3 option) | 9.0.1 | LGPL-3.0 |
| dav1d | 1.5.4 | BSD-2-Clause |
| Mbed TLS | 3.6.7 | Apache-2.0 or GPL-2.0-or-later |
| libass | 0.17.5 | ISC |
| FreeType | 2.14.1 | FreeType License or GPL-2.0 |
| FriBidi | 1.0.16 | LGPL-2.1-or-later |
| HarfBuzz | 14.4.0 | MIT |
| Fontconfig | 2.16.0 | MIT-style |
| Expat | 2.8.4 | MIT |
| libunibreak | 7.0 | zlib |
| librtmp, through io.antmedia:rtmp-client | 3.2.0 | LGPL-2.1 |

Every Android release has their source attached (`QuackTV-android-library-sources.tar`, made by
`tools/engine-sources.sh`), together with NextLib's source and build scripts. QuackTV's own source is this repository,
at the release's tag.
