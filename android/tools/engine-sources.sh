#!/usr/bin/env bash
# Downloads the source of the native libraries inside the APKs, into android/dist/sources/.
# Attach those files to every Android release: the APKs are GPL, so the source must be offered beside them.
# The versions are the ones NextLib's ffmpeg/setup.sh pins at the tag below; re-read it when upgrading NextLib.
set -euo pipefail
android=$(cd "$(dirname "$0")/.." && pwd)
nextlib=1.11.1-0.19.0
grep -q "^nextlib = \"$nextlib\"" "$android/gradle/libs.versions.toml" || {
    echo "NextLib changed: update the versions in $0 first." >&2
    exit 1
}
out="$android/dist/sources"
mkdir -p "$out"

get() { # file name, address
    [ -s "$out/$1" ] && return
    curl --fail --location --silent --show-error --retry 3 "$2" -o "$out/$1.part"
    mv "$out/$1.part" "$out/$1"
}

get "nextlib-$nextlib.tar.gz" "https://github.com/anilbeesetti/nextlib/archive/refs/tags/v$nextlib.tar.gz"
get ffmpeg-9.0.1.tar.gz https://ffmpeg.org/releases/ffmpeg-9.0.1.tar.gz
get dav1d-1.5.4.tar.gz https://github.com/videolan/dav1d/archive/refs/tags/1.5.4.tar.gz
get mbedtls-3.6.7.tar.bz2 https://github.com/Mbed-TLS/mbedtls/releases/download/mbedtls-3.6.7/mbedtls-3.6.7.tar.bz2
get libass-0.17.5.tar.xz https://github.com/libass/libass/releases/download/0.17.5/libass-0.17.5.tar.xz
get freetype-2.14.1.tar.xz https://download.savannah.gnu.org/releases/freetype/freetype-2.14.1.tar.xz
get fribidi-1.0.16.tar.xz https://github.com/fribidi/fribidi/releases/download/v1.0.16/fribidi-1.0.16.tar.xz
get harfbuzz-14.4.0.tar.xz https://github.com/harfbuzz/harfbuzz/releases/download/14.4.0/harfbuzz-14.4.0.tar.xz
get fontconfig-2.16.0.tar.xz https://www.freedesktop.org/software/fontconfig/release/fontconfig-2.16.0.tar.xz
get expat-2.8.4.tar.xz https://github.com/libexpat/libexpat/releases/download/R_2_8_4/expat-2.8.4.tar.xz
get libunibreak-7.0.tar.gz https://github.com/adah1972/libunibreak/releases/download/libunibreak_7_0/libunibreak-7.0.tar.gz
# io.antmedia:rtmp-client 3.2.0 (librtmp, used for rtmp:// streams)
get rtmp-client-3.2.0.tar.gz https://github.com/ant-media/LibRtmp-Client-for-Android/archive/6ab56766b9dd77e9a7ce78653f1988fcf2047004.tar.gz

for f in "$out"/*.tar.*; do
    case $f in
        *.gz) gzip -t "$f" ;;
        *.bz2) bzip2 -t "$f" ;;
        *.xz) xz -t "$f" ;;
    esac
done
# One file to attach.
tar -cf "$android/dist/QuackTV-android-library-sources.tar" -C "$out" $(cd "$out" && ls *.tar.*)
ls -lh "$android/dist/QuackTV-android-library-sources.tar"
