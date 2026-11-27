"""Create a WeChat Official Account draft from the local DisplayHub article.

Usage:
  1. Put credentials in %USERPROFILE%\\wechat-credentials.json:
       {"appid": "wx...", "secret": "..."}
     The account's IP whitelist must include this computer's public IP.
  2. python wechat_draft.py

Only creates a draft. It never publishes.
"""

import html
import json
import os
import re
import sys
from pathlib import Path

import requests

ROOT = Path(__file__).resolve().parent
ARTICLE = ROOT / "displayhub-wechat.html"
CREDENTIALS = Path(os.environ.get("USERPROFILE", "")) / "wechat-credentials.json"
API = "https://api.weixin.qq.com/cgi-bin"


def fail(message):
    print("ERROR:", message)
    sys.exit(1)


def load_credentials():
    if not CREDENTIALS.exists():
        fail(f"missing credentials file: {CREDENTIALS}")
    data = json.loads(CREDENTIALS.read_text(encoding="utf-8"))
    if not data.get("appid") or not data.get("secret"):
        fail("credentials file needs appid and secret")
    return data["appid"], data["secret"]


def access_token(appid, secret):
    response = requests.get(
        f"{API}/token",
        params={"grant_type": "client_credential", "appid": appid, "secret": secret},
        timeout=20,
    )
    data = response.json()
    if "access_token" not in data:
        fail(f"token failed: {data}")
    return data["access_token"]


def upload_content_image(token, path):
    suffix = path.suffix.lower()
    mime = {
        ".png": "image/png",
        ".gif": "image/gif",
        ".jpg": "image/jpeg",
        ".jpeg": "image/jpeg",
    }.get(suffix, "application/octet-stream")
    with path.open("rb") as stream:
        response = requests.post(
            f"{API}/media/uploadimg",
            params={"access_token": token},
            files={"media": (path.name, stream, mime)},
            timeout=60,
        )
    data = response.json()
    if "url" not in data:
        fail(f"upload image failed for {path.name}: {data}")
    print("image", path.name, "->", data["url"])
    # The API often returns http://mmbiz.qpic.cn; the article page is https,
    # so mixed-content blocking leaves blank images.
    return data["url"].replace("http://", "https://")


def upload_cover(token, path):
    with path.open("rb") as stream:
        response = requests.post(
            f"{API}/material/add_material",
            params={"access_token": token, "type": "image"},
            files={"media": (path.name, stream, "image/png")},
            timeout=60,
        )
    data = response.json()
    if "media_id" not in data:
        fail(f"upload cover failed: {data}")
    print("cover media_id", data["media_id"])
    return data["media_id"]


def article_content(token):
    source = ARTICLE.read_text(encoding="utf-8")
    body = re.search(r"<body[^>]*>(.*)</body>", source, re.S | re.I)
    if not body:
        fail("cannot find <body> in article")
    content = body.group(1)

    def replace_image(match):
        src = match.group(1)
        image_path = ROOT / src
        if not image_path.exists():
            print("WARN missing image:", src)
            return match.group(0)
        return match.group(0).replace(src, upload_content_image(token, image_path))

    content = re.sub(r'<img[^>]+src="([^"]+)"[^>]*>', replace_image, content)
    return content


def main():
    appid, secret = load_credentials()
    token = access_token(appid, secret)
    content = article_content(token)
    cover_id = upload_cover(token, ROOT / "cover.png")

    payload = {
        "articles": [
            {
                "title": "把 AI 额度和北京时间，做进一块 240×240 的小屏",
                "author": "梁超",
                "digest": "Codex 配额、DeepSeek 费用、北京时间和电脑状态，一块 ESP32 小屏全放下。",
                "content": content,
                "content_source_url": "https://idcard.leongbro.top/",
                "thumb_media_id": cover_id,
                "need_open_comment": 0,
                "only_fans_can_comment": 0,
            }
        ]
    }
    response = requests.post(
        f"{API}/draft/add",
        params={"access_token": token},
        data=json.dumps(payload, ensure_ascii=False).encode("utf-8"),
        headers={"Content-Type": "application/json; charset=utf-8"},
        timeout=60,
    )
    data = response.json()
    if "media_id" not in data:
        fail(f"draft/add failed: {data}")
    print("DRAFT OK media_id:", data["media_id"])
    print("Open 公众号后台 → 草稿箱 to review and publish manually.")


if __name__ == "__main__":
    main()
