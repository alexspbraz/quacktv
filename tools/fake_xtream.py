#!/usr/bin/env python3
"""A pretend Xtream Codes provider for testing. No real service is involved.

    python tools/fake_xtream.py --port 8790 --fixtures android/fixtures

Log in with demo / demo. expired / demo is an expired account; anything else is refused.
Answers are untidy on purpose, as real panels are: numbers as strings, nulls, missing fields, "info": [].
Guides: /xmltv.php (needs the login), /guide2.xml.xz (a second, xz-compressed guide).
"""
import argparse
import gzip
import json
import lzma
import os
import re
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import parse_qs, urlsplit

CATEGORIES = {
    "live": [{"category_id": "1", "category_name": "News"}, {"category_id": 2, "category_name": "Sport"}],
    "vod": [{"category_id": "10", "category_name": "Action"}, {"category_id": "11", "category_name": "Drama"}],
    "series": [{"category_id": "20", "category_name": "Comedy"}],
}


def lists(films=3):
    live = [
        {"num": 1, "name": "Fake News", "stream_id": 101, "stream_icon": "", "epg_channel_id": "news.fake", "category_id": "1"},
        {"num": "2", "name": "Fake Sport", "stream_id": "102", "stream_icon": None, "epg_channel_id": None, "category_id": 2},
        {"name": "No Number", "stream_id": 103, "category_id": "99"},
    ]
    vod = [{"num": n, "name": f"Film {n:05d}", "stream_id": 200 + n, "stream_icon": "/poster.png",
            "category_id": "10" if n % 2 else "11", "container_extension": "mp4"} for n in range(1, films + 1)]
    series = [{"num": 1, "name": "The Fake Show", "series_id": "300", "cover": "/poster.png", "category_id": "20"},
              {"name": "Empty Show", "series_id": 301, "cover": None, "category_id": None}]
    return live, vod, series


def series_info(series_id):
    if series_id != "300":
        return {"info": [], "episodes": []}
    episode = lambda i, s, e: {"id": str(i), "episode_num": e if e % 2 else str(e), "season": s,
                               "title": f"The Fake Show - S{s:02d}E{e:02d}", "container_extension": "mp4",
                               "info": [] if e == 2 else {"plot": "Nothing happens.", "movie_image": None}}
    return {"info": {"name": "The Fake Show"},
            "episodes": {"1": [episode(401, 1, 1), episode(402, 1, 2)], "2": [episode(403, 2, 1)]}}


def guide(channel_ids, label):
    now = int(time.time()) // 1800 * 1800
    stamp = lambda t: time.strftime("%Y%m%d%H%M%S +0000", time.gmtime(t))
    out = ['<?xml version="1.0" encoding="UTF-8"?><tv>']
    out += [f'<channel id="{c}"><display-name>{c}</display-name></channel>' for c in channel_ids]
    for c in channel_ids:
        for i in range(48):
            start = now + (i - 2) * 1800
            out.append(f'<programme start="{stamp(start)}" stop="{stamp(start + 1800)}" channel="{c}">'
                       f"<title>{label} {i} on {c}</title></programme>")
    return ("".join(out) + "</tv>").encode()


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    fixtures = "."
    films = 3

    def send(self, body, kind="application/json", status=200, compress=False):
        if compress and "gzip" in (self.headers.get("Accept-Encoding") or ""):
            body = gzip.compress(body)
            encoding = "gzip"
        else:
            encoding = None
        self.send_response(status)
        self.send_header("Content-Type", kind)
        self.send_header("Content-Length", str(len(body)))
        if encoding:
            self.send_header("Content-Encoding", encoding)
        self.end_headers()
        if self.command != "HEAD":
            self.wfile.write(body)

    def file(self, name):
        path = os.path.join(self.fixtures, name)
        size = os.path.getsize(path)
        start, end = 0, size - 1
        match = re.match(r"bytes=(\d+)-(\d*)", self.headers.get("Range") or "")
        if match:
            start = int(match[1])
            end = min(int(match[2]) if match[2] else end, end)
        self.send_response(206 if match else 200)
        self.send_header("Content-Type", "video/mp2t" if name.endswith(".ts") else "video/mp4")
        self.send_header("Accept-Ranges", "bytes")
        self.send_header("Content-Length", str(max(end - start + 1, 0)))
        if match:
            self.send_header("Content-Range", f"bytes {start}-{end}/{size}")
        self.end_headers()
        if self.command != "HEAD":
            with open(path, "rb") as f:
                f.seek(start)
                self.wfile.write(f.read(end - start + 1))

    def do_GET(self):
        url = urlsplit(self.path)
        query = {k: v[0] for k, v in parse_qs(url.query).items()}
        if url.path == "/player_api.php":
            return self.api(query)
        if url.path == "/xmltv.php" and (query.get("username"), query.get("password")) == ("demo", "demo"):
            return self.send(guide(["news.fake"], "Bulletin"), "application/xml", compress=True)
        if url.path == "/guide2.xml.xz":
            # news.fake is also in /xmltv.php, so the first guide must win for it.
            return self.send(lzma.compress(guide(["news.fake", "sport.fake"], "Second")), "application/x-xz")
        if url.path == "/poster.png":
            return self.send(bytes.fromhex(
                "89504e470d0a1a0a0000000d4948445200000001000000010806000000"
                "1f15c4890000000d49444154789c63f8cfc0f01f0005000001ff89993d1d0000000049454e44ae426082"), "image/png")
        match = re.fullmatch(r"/(live|movie|series)/demo/demo/\d+\.\w+", url.path)
        if match:
            return self.file("h264.ts" if match[1] == "live" else "h264.mp4")
        self.send(b"not found", "text/plain", 404)

    do_HEAD = do_GET

    def api(self, query):
        user, password = query.get("username"), query.get("password")
        if password != "demo" or user not in ("demo", "expired"):
            return self.send(json.dumps({"user_info": {"auth": 0}}).encode())
        action = query.get("action")
        live, vod, series = lists(self.films)
        answers = {
            None: {"user_info": {"auth": "1" if user == "demo" else 1, "status": "Active" if user == "demo" else "Expired",
                                 "exp_date": None if user == "demo" else "1000000000"}, "server_info": {}},
            "get_live_categories": CATEGORIES["live"], "get_vod_categories": CATEGORIES["vod"],
            "get_series_categories": CATEGORIES["series"], "get_live_streams": live, "get_vod_streams": vod,
            "get_series": series, "get_series_info": series_info(query.get("series_id")),
        }
        self.send(json.dumps(answers.get(action, [])).encode(), compress=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--port", type=int, default=8790)
    parser.add_argument("--bind", default="127.0.0.1")
    parser.add_argument("--fixtures", default="android/fixtures")
    parser.add_argument("--films", type=int, default=3, help="use 20000 to try a big library")
    args = parser.parse_args()
    Handler.fixtures, Handler.films = args.fixtures, args.films
    ThreadingHTTPServer((args.bind, args.port), Handler).serve_forever()
