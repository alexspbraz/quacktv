# Local test media and streams, no provider needed. Requires ffmpeg and python on PATH.
#   .\test-streams.ps1          make the files, then serve HLS and UDP until Ctrl+C
#   .\test-streams.ps1 -Files   only make the files
# HLS: http://127.0.0.1:8765/live.m3u8      UDP: udp://127.0.0.1:12345
param([switch]$Files)
$ErrorActionPreference = 'Stop'
$dir = Join-Path $PSScriptRoot 'testdata'
New-Item -ItemType Directory -Force $dir, "$dir\hls" | Out-Null

$src = '-f', 'lavfi', '-i', 'testsrc2=size=1920x1080:rate=30', '-f', 'lavfi', '-i', 'sine=frequency=440'
$h264 = '-c:v', 'libx264', '-preset', 'veryfast', '-pix_fmt', 'yuv420p', '-g', '60'
$media = @{
    'h264.mp4' = $h264 + @('-c:a', 'aac')
    'hevc.mkv' = '-c:v', 'libx265', '-preset', 'veryfast', '-pix_fmt', 'yuv420p', '-c:a', 'ac3'
    'av1.webm' = '-c:v', 'libsvtav1', '-preset', '8', '-pix_fmt', 'yuv420p', '-c:a', 'libopus'
}
foreach ($m in $media.GetEnumerator()) {
    $out = Join-Path $dir $m.Key
    if (-not (Test-Path $out)) {
        $codec = $m.Value
        ffmpeg -loglevel error @src -t 60 @codec $out
        if ($LASTEXITCODE) { throw "ffmpeg failed for $($m.Key)" }
    }
}
if ($Files) { return }

$jobs = @(
    Start-Process python -ArgumentList '-m', 'http.server', '8765', '--bind', '127.0.0.1', '--directory', "`"$dir\hls`"" -PassThru -WindowStyle Hidden
    Start-Process ffmpeg -ArgumentList (@('-loglevel', 'error', '-re', '-stream_loop', '-1', '-i', "`"$dir\h264.mp4`"", '-c', 'copy', '-f', 'hls', '-hls_time', '2', '-hls_list_size', '5', '-hls_flags', 'delete_segments', "`"$dir\hls\live.m3u8`"")) -PassThru -WindowStyle Hidden
    Start-Process ffmpeg -ArgumentList (@('-loglevel', 'error', '-re', '-stream_loop', '-1', '-i', "`"$dir\h264.mp4`"", '-c', 'copy', '-f', 'mpegts', 'udp://127.0.0.1:12345?pkt_size=1316')) -PassThru -WindowStyle Hidden
)
try {
    Write-Host 'Serving. Ctrl+C to stop.'
    Wait-Process -Id $jobs.Id
}
finally { $jobs | Where-Object { -not $_.HasExited } | Stop-Process -Force }
