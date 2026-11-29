#!/usr/bin/env bash
# Installs QuackTV for the current user (no root needed). Run again to update; "install.sh --remove" to uninstall.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
data=${XDG_DATA_HOME:-$HOME/.local/share}
target=$HOME/.local/opt/quacktv
bin=$HOME/.local/bin
entry=$data/applications/quacktv.desktop
icon=$data/icons/hicolor/256x256/apps/quacktv.png

if [ "${1:-}" = --remove ]; then
    rm -rf "$target"
    rm -f "$bin/quacktv" "$entry" "$icon"
    echo "QuackTV removed. Your playlists and settings are still in $data/QuackTV."
    exit 0
fi

mkdir -p "$bin" "$data/applications" "$(dirname "$icon")"
rm -rf "$target"
mkdir -p "$target"
cp -R "$here/app/." "$target/"
chmod +x "$target/quacktv"
ln -sf "$target/quacktv" "$bin/quacktv"
cp "$here/quacktv.png" "$icon"
sed "s|@EXEC@|$target/quacktv|" "$here/quacktv.desktop" > "$entry"

echo "QuackTV is installed. Start it from your applications menu, or run: $bin/quacktv"
# The video engine is the one thing the package does not carry.
if ! { ldconfig -p 2>/dev/null || /sbin/ldconfig -p 2>/dev/null; } | grep -q 'libmpv\.so\.2'; then
    echo
    echo "One more thing: install libmpv, or no video will play."
    echo "  Ubuntu, Debian:  sudo apt install libmpv2"
    echo "  Fedora:          sudo dnf install mpv-libs"
    echo "  Arch:            sudo pacman -S mpv"
fi
echo
echo "For decoding on the graphics card: NVIDIA needs its own driver; AMD and Intel need VA-API."
echo "See 'Graphics cards' in README.md."
