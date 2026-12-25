"""实机蹲点：等桌宠自己随机去爬屏幕左右边框，把贴边的那些帧挑出来拼图。

用法：python climb_watch.py <pid> <输出png> [抓多少次 默认180] [间隔 默认0.35]
"""
import ctypes
import ctypes.wintypes as wt
import sys
import time

from PIL import Image, ImageGrab

ctypes.windll.shcore.SetProcessDpiAwareness(2)
user32 = ctypes.windll.user32
pid = int(sys.argv[1])
out = sys.argv[2] if len(sys.argv) > 2 else r"E:\桌宠\_climb_live.png"
rounds = int(sys.argv[3]) if len(sys.argv) > 3 else 180
gap = float(sys.argv[4]) if len(sys.argv) > 4 else 0.35

screen_w = user32.GetSystemMetrics(0)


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


def grab(rect):
    return ImageGrab.grab(bbox=(rect.left, rect.top, rect.right, rect.bottom), all_screens=True)


if not find_window():
    print("窗口没找到")
    sys.exit(1)

hits = []
for i in range(rounds):
    win = find_window()
    if not win:
        break
    _, r = win
    wall = r.left <= 12 or r.right >= screen_w - 12
    if wall:
        hits.append((grab(r), (r.left, r.top)))
        print(f"[{i}] 贴边 x={r.left} y={r.top}")
    time.sleep(gap)

print("贴边帧", len(hits))
if not hits:
    sys.exit(0)

keep = hits[:14]
w0 = max(h[0].size[0] for h in keep)
h0 = max(h[0].size[1] for h in keep)
sheet = Image.new("RGB", (w0 * len(keep), h0), (32, 36, 44))
for i, (im, pos) in enumerate(keep):
    sheet.paste(im.convert("RGB"), (i * w0, 0))
sheet.save(out)
print(out, sheet.size)
