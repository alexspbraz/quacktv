#!/usr/bin/env bash
# Builds linux/dist/QuackTV-<version>-linux-x64.tar.gz. Run on Linux with the .NET 10 SDK.
# .NET is inside the package; libmpv comes from the distribution.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
linux=$(cd "$here/../.." && pwd)
repo=$(cd "$linux/.." && pwd)
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$linux/QuackTV.Linux/QuackTV.Linux.csproj")
name=QuackTV-$version-linux-x64
dist=$linux/dist
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT

dotnet publish "$linux/QuackTV.Linux" -c Release -r linux-x64 --self-contained true -o "$stage/$name/app" --nologo \
    -p:DebugType=none -p:DebugSymbols=false
cp "$here/install.sh" "$here/quacktv.desktop" "$stage/$name/"
cp "$repo/.github/images/icon.png" "$stage/$name/quacktv.png"
cp "$repo/LICENSE" "$linux/THIRD-PARTY-NOTICES.md" "$linux/README.md" "$stage/$name/"
chmod +x "$stage/$name/install.sh" "$stage/$name/app/quacktv"

mkdir -p "$dist"
tar -C "$stage" -czf "$dist/$name.tar.gz" "$name"
(cd "$dist" && sha256sum "$name.tar.gz" > SHA256SUMS.txt)
ls -lh "$dist"
