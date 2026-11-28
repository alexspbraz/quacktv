"""Writes test playlists into tools/testdata: demo.m3u (the local test media) and big.m3u (50,000 channels)."""
from pathlib import Path

out = Path(__file__).resolve().parent / "testdata"
out.mkdir(exist_ok=True)

def entry(name, group, url, tvg_id=""):
    return f'#EXTINF:-1 tvg-id="{tvg_id}" group-title="{group}",{name}\n{url}\n'

demo = [entry("Local H.264", "Files", out / "h264.mp4", "h264"), entry("Local HEVC", "Files", out / "hevc.mkv", "hevc"),
        entry("Local AV1", "Files", out / "av1.webm", "av1"), entry("Live HLS", "Live", "http://127.0.0.1:8765/live.m3u8", "hls"),
        entry("Live UDP", "Live", "udp://127.0.0.1:12345", "udp"), entry("Chaîne Télé", "Live", "http://127.0.0.1:8765/missing.m3u8")]
(out / "demo.m3u").write_text("#EXTM3U\n" + "".join(demo), encoding="utf-8")
(out / "big.m3u").write_text("#EXTM3U\n" + "".join(
    entry(f"Channel {i} HD", f"Group {i % 200:03}", f"http://127.0.0.1:8765/live/user/pass/{i}.ts", f"ch{i}.tv")
    for i in range(50_000)), encoding="utf-8")
print(f"wrote demo.m3u and big.m3u to {out}")
