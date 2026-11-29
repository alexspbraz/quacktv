"""Writes test data into tools/testdata: demo.m3u (the local test media), big.m3u (50,000 channels) and
big-guide.xml.gz (a week of programmes for the 2,000 guide channels those share)."""
import gzip
import time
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
    entry(f"Channel {i} HD", f"Group {i % 200:03}", f"http://127.0.0.1:8765/live/user/pass/{i}.ts", f"ch{i % 2000}.tv")
    for i in range(50_000)), encoding="utf-8")
start = int(time.time()) // 3600 * 3600 - 3600
stamp = lambda hour: time.strftime("%Y%m%d%H%M%S +0000", time.gmtime(start + hour * 3600))
with gzip.open(out / "big-guide.xml.gz", "wt", encoding="utf-8", compresslevel=1) as guide:
    guide.write("<tv>")
    for c in range(2000):
        guide.write(f'<channel id="ch{c}.tv"><display-name>Guide {c}</display-name></channel>')
    for c in range(2000):
        for h in range(168):
            guide.write(f'<programme channel="ch{c}.tv" start="{stamp(h)}" stop="{stamp(h + 1)}"><title>Show {h} on {c}</title></programme>')
    guide.write("</tv>")
print(f"wrote demo.m3u, big.m3u and big-guide.xml.gz to {out}")
