"""实机采样并打印窗口坐标：看清"甩出去"到底沿什么轨迹飞。

用法：python track.py <pid> <帧数> <间隔> <out.png>
"""
import ctypes
import ctypes.wintypes as wt
import sys
import time

from PIL import Image, ImageGrab

ctypes.windll.shcore.SetProcessDpiAwareness(2)
user32 = ctypes.windll.user32

pid = int(sys.argv[1]) if len(sys.argv) > 1 else 0
count = int(sys.argv[2]) if len(sys.argv) > 2 else 8
gap = float(sys.argv[3]) if len(sys.argv) > 3 else 0.2
out = sys.argv[4] if len(sys.argv) > 4 else r"E:\桌宠\_track.png"

VX = ctypes.windll.user32.GetSystemMetrics(0)
VY = ctypes.windll.user32.GetSystemMetrics(1)


def find_window():
    result = []

    @ctypes.WINFUNCTYPE(wt.BOOL, wt.HWND, wt.LPARAM)
    def cb(hwnd, _):
        p = wt.DWORD()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(p))
        if p.value == pid and user32.IsWindowVisible(hwnd):
            rect = wt.RECT()
            user32.GetWindowRect(hwnd, ctypes.byref(rect))
            if rect.right - rect.left > 20 and rect.bottom - rect.top > 20:
                result.append((hwnd, rect))
        return True

    user32.EnumWindows(cb, 0)
    if not result:
        return None
    result.sort(key=lambda r: (r[1].right - r[1].left) * (r[1].bottom - r[1].top), reverse=True)
    return result[0]


shots = []
times = []
start = time.time()
for i in range(count):
    win = find_window()
    if not win:
        print("窗口没找到")
        sys.exit(1)
    _, r = win
    img = ImageGrab.grab(bbox=(r.left, r.top, r.right, r.bottom), all_screens=True)
    shots.append(img)
    t = time.time() - start
    times.append(t)
    print(f"[{i}] t={t:.2f}  rect=({r.left},{r.top}) size=({r.right - r.left}x{r.bottom - r.top})")
    time.sleep(gap)

w, h = shots[0].size
sheet = Image.new("RGB", (w * len(shots), h), (32, 36, 44))
for i, im in enumerate(shots):
    sheet.paste(im.convert("RGB"), (i * w, 0))
sheet.save(out)
print(out, sheet.size, "屏幕", VX, "x", VY)
