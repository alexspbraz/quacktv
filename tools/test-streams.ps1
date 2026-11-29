# Serves fixtures/ over HTTP and loops a live HLS, a UDP and an RTP stream. Ctrl+C stops everything.
# Run tools/make-fixtures.py first.
#   .\tools\test-streams.ps1                                      emulator, with: adb reverse tcp:8765 tcp:8765  (10.0.2.2 corrupted 3 of 4 downloads when tested)
#   .\tools\test-streams.ps1 -Bind 0.0.0.0 -Udp 239.1.1.1:1234 -Rtp 239.1.1.2:5000    real devices on the LAN
# A real device also needs a Windows Firewall rule for TCP 8765. The emulator cannot receive multicast.
# After killing this script, stale HLS segments still play for about 6 s and then buffer: that is not an app bug.
param([string]$Bind = '127.0.0.1', [string]$Udp = '', [string]$Rtp = '')
$ErrorActionPreference = 'Stop'
$dir = Join-Path (Split-Path $PSScriptRoot) 'fixtures'
$input = "`"$dir\h264.mp4`""
$loop = @('-loglevel', 'error', '-re', '-stream_loop', '-1', '-i', $input, '-c', 'copy')

$jobs = @(
    Start-Process python -ArgumentList '-m', 'http.server', '8765', '--bind', $Bind, '--directory', "`"$dir`"" -PassThru -WindowStyle Hidden
    Start-Process ffmpeg -ArgumentList ($loop + @('-f', 'hls', '-hls_time', '2', '-hls_list_size', '5', '-hls_flags', 'delete_segments', "`"$dir\hls\live.m3u8`"")) -PassThru -WindowStyle Hidden
    if ($Udp) { Start-Process ffmpeg -ArgumentList ($loop + @('-f', 'mpegts', "udp://${Udp}?pkt_size=1316")) -PassThru -WindowStyle Hidden }
    if ($Rtp) { Start-Process ffmpeg -ArgumentList ($loop + @('-f', 'rtp_mpegts', "rtp://$Rtp")) -PassThru -WindowStyle Hidden }
)
try {
    Write-Host 'Serving. Ctrl+C to stop.'
    Wait-Process -Id $jobs.Id
}
finally { $jobs | Where-Object { -not $_.HasExited } | Stop-Process -Force }
