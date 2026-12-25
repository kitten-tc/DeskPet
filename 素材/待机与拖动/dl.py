import os, time, urllib.request

pairs = [
    ("https://aka.doubaocdn.com/s/eWFDdzxRMc", r"E:\桌宠\素材\待机与拖动\raw_idle.mp4"),
    ("https://aka.doubaocdn.com/s/tB0AZu13lt", r"E:\桌宠\素材\待机与拖动\raw_lift.mp4"),
]
os.makedirs(r"E:\桌宠\素材\待机与拖动", exist_ok=True)

for url, dst in pairs:
    if os.path.exists(dst):
        os.remove(dst)
    for attempt in range(6):
        try:
            req = urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0"})
            with urllib.request.urlopen(req, timeout=120) as r, open(dst, "wb") as f:
                total = int(r.headers.get("Content-Length") or 0)
                while True:
                    chunk = r.read(65536)
                    if not chunk:
                        break
                    f.write(chunk)
            size = os.path.getsize(dst)
            print(os.path.basename(dst), "size", size, "expect", total)
            if total == 0 or size >= total:
                break
        except Exception as e:
            print("fail", e)
        time.sleep(2)
