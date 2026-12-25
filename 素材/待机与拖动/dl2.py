import os, time, urllib.request
pairs = [
    ("https://aka.doubaocdn.com/s/9B41h0UscR", r"E:\桌宠\素材\待机与拖动\raw_idle.mp4"),
    ("https://aka.doubaocdn.com/s/dT5ICF8rvC", r"E:\桌宠\素材\待机与拖动\raw_lift.mp4"),
]
for url, dst in pairs:
    for attempt in range(6):
        try:
            req = urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0"})
            with urllib.request.urlopen(req, timeout=120) as r, open(dst, "wb") as f:
                total = int(r.headers.get("Content-Length") or 0)
                while True:
                    c = r.read(65536)
                    if not c:
                        break
                    f.write(c)
            if total and os.path.getsize(dst) >= total:
                print(os.path.basename(dst), "ok", os.path.getsize(dst)); break
        except Exception as e:
            print("retry", e); time.sleep(2)
