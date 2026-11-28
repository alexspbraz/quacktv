# Downloads the pinned LGPL libmpv build into native\libmpv-2.dll.
# zhongfly prunes old releases: if the URL 404s, bump $tag/$name/$sha from their latest release.
$ErrorActionPreference = 'Stop'
$tag  = '2026-11-28-1eab28e7b5'
$name = 'mpv-dev-lgpl-x86_64-20261128-git-1eab28e7b5.7z'
$sha  = 'dea8e927e319983f6fb1d509e58816db64857addc3d4cfe8014e11d06ff3960b'

$native = Join-Path $PSScriptRoot '..\native'
$work = Join-Path ([IO.Path]::GetTempPath()) "quacktv-libmpv-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory $work, "$work\out", $native -Force | Out-Null
try {
    $archive = Join-Path $work $name
    Invoke-WebRequest "https://github.com/zhongfly/mpv-winbuild/releases/download/$tag/$name" -OutFile $archive
    $actual = (Get-FileHash $archive -Algorithm SHA256).Hash
    if ($actual -ne $sha) { throw "SHA256 mismatch: expected $sha, got $actual" }
    tar -xf $archive -C "$work\out" libmpv-2.dll
    if ($LASTEXITCODE) { throw 'Extracting libmpv-2.dll failed' }
    Copy-Item "$work\out\libmpv-2.dll" $native -Force
    Write-Host "libmpv-2.dll ($tag) verified and placed in $native"
}
finally { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
