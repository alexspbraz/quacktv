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
offered with it. FFmpeg's source is at https://ffmpeg.org and the build scripts are in the NextLib repository.
