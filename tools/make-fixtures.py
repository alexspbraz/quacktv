"""Test media, a playlist and a guide with current times, in fixtures/. Needs ffmpeg on PATH.

  python tools/make-fixtures.py [--host 127.0.0.1:8780] [--big 50000]

For an emulator keep 127.0.0.1 and run `adb reverse tcp:8780 tcp:8780`; its own 10.0.2.2 network corrupts
downloads. For real devices pass the PC's LAN address.
"""
import argparse
import gzip
import subprocess
import time
from pathlib import Path

ap = argparse.ArgumentParser()
ap.add_argument("--host", default="127.0.0.1:8780")
ap.add_argument("--big", type=int, default=50000)
ap.add_argument("--guide-channels", type=int, default=2000)
args = ap.parse_args()
out = Path(__file__).resolve().parent.parent / "fixtures"
(out / "hls").mkdir(parents=True, exist_ok=True)

SRC = ["-f", "lavfi", "-i", "testsrc2=size=1280x720:rate=30", "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000"]
H264 = ["-c:v", "libx264", "-preset", "veryfast", "-pix_fmt", "yuv420p", "-g", "60"]
MEDIA = {
    "h264.mp4": H264 + ["-c:a", "aac"],
    "h264.ts": H264 + ["-c:a", "aac"],
    "hevc-ac3.mkv": ["-c:v", "libx265", "-preset", "veryfast", "-pix_fmt", "yuv420p", "-c:a", "ac3", "-ac", "6"],
    "h264-eac3.mkv": H264 + ["-c:a", "eac3", "-ac", "6"],
    "h264-dts.mkv": H264 + ["-c:a", "dca", "-strict", "-2", "-ac", "6", "-ar", "48000"],
    "mpeg2-mp2.ts": ["-c:v", "mpeg2video", "-b:v", "4M", "-c:a", "mp2"],
    "av1-opus.webm": ["-c:v", "libsvtav1", "-preset", "10", "-pix_fmt", "yuv420p", "-c:a", "libopus"],
    "vp9-vorbis.webm": ["-c:v", "libvpx-vp9", "-deadline", "realtime", "-cpu-used", "8", "-c:a", "libvorbis"],
    "mpeg4-mp3.avi": ["-c:v", "mpeg4", "-q:v", "5", "-c:a", "libmp3lame"],
    "h264.flv": H264 + ["-c:a", "aac"],
    "mpeg2.vob": ["-c:v", "mpeg2video", "-b:v", "4M", "-c:a", "ac3", "-f", "vob"],
    "wmv.wmv": ["-c:v", "wmv2", "-c:a", "wmav2"],
}
for name, codec in MEDIA.items():
    target = out / name
    if not target.exists():
        subprocess.run(["ffmpeg", "-loglevel", "error", *SRC, "-t", "20", *codec, str(target)], check=True)

if not (out / "radio.mp3").exists():
    subprocess.run(["ffmpeg", "-loglevel", "error", *SRC[4:], "-t", "60", "-c:a", "libmp3lame", str(out / "radio.mp3")], check=True)

# Long enough to try resuming in (a resume point needs 10 s watched and more than 30 s left).
if not (out / "film.mp4").exists():
    subprocess.run(["ffmpeg", "-loglevel", "error", "-stream_loop", "5", "-i", str(out / "h264.mp4"), "-c", "copy", str(out / "film.mp4")], check=True)

base = f"http://{args.host}"
channels = [("live", "HLS live", f"{base}/hls/live.m3u8", "Live")]
channels += [(n.split(".")[0] + "." + n.split(".")[-1], n, f"{base}/{n}", "Files") for n in MEDIA]
channels += [("film", "Test film", f"{base}/film.mp4", "Films")]
channels += [("radio", "Test radio", f"{base}/radio.mp3", "Rádios")]
channels += [("udp", "UDP multicast", "udp://@239.1.1.1:1234", "Multicast"), ("rtp", "RTP multicast", "rtp://@239.1.1.2:5000", "Multicast")]

lines = [f'#EXTM3U url-tvg="{base}/guide.xml.gz"']
for number, (cid, name, url, group) in enumerate(channels, 1):
    lines += [f'#EXTINF:-1 tvg-id="{cid}" tvg-chno="{number}" group-title="{group}",{name}', url]
(out / "test.m3u").write_text("\n".join(lines) + "\n", encoding="utf-8")


def stamp(t):
    return time.strftime("%Y%m%d%H%M%S +0000", time.gmtime(t))


start = int(time.time()) // 1800 * 1800 - 6 * 3600
guide = ['<?xml version="1.0" encoding="UTF-8"?>', "<tv>"]
guide += [f'<channel id="{cid}"><display-name>{name}</display-name></channel>' for cid, name, _, _ in channels]
for cid, name, _, _ in channels:
    t = start
    for i in range(80):
        length = (1800, 3600, 5400)[(i + len(cid)) % 3]
        guide.append(
            f'<programme start="{stamp(t)}" stop="{stamp(t + length)}" channel="{cid}">'
            f"<title>Show {i} on {name}</title><desc>A test programme.</desc><category>Test</category></programme>"
        )
        t += length
guide.append("</tv>")
with gzip.open(out / "guide.xml.gz", "wt", encoding="utf-8") as f:
    f.write("\n".join(guide))

with open(out / "big.m3u", "w", encoding="utf-8") as f:
    f.write("#EXTM3U\n")
    for i in range(args.big):
        f.write(f'#EXTINF:-1 tvg-id="c{i}" group-title="Group {i % 200}",Channel {i} HD\n{base}/h264.mp4?c={i}\n')

# A large guide for timing: a week for many channels, matching the ids in big.m3u.
midnight = int(time.time()) // 86400 * 86400
with gzip.open(out / "big-guide.xml.gz", "wt", encoding="utf-8", compresslevel=6) as f:
    f.write("<tv>\n")
    for c in range(args.guide_channels):
        f.write(f'<channel id="c{c}"><display-name>Channel {c}</display-name></channel>\n')
    for c in range(args.guide_channels):
        for slot in range(7 * 36):
            t = midnight + slot * 2400
            f.write(
                f'<programme start="{stamp(t)}" stop="{stamp(t + 2400)}" channel="c{c}"><title>Programme {slot} of channel {c}</title>'
                f"<desc>A reasonably long description of what happens in this programme, number {slot}.</desc>"
                f"<category>Test</category></programme>\n"
            )
    f.write("</tv>\n")

print("fixtures written to", out)
