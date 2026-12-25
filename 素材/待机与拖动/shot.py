"""实机采样：按 pid 找到桌宠窗口，连拍若干帧，拼成对照条带。"""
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
out = sys.argv[4] if len(sys.argv) > 4 else r"E:\桌宠\_sample.png"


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
    # 同一进程还有右键菜单之类的小弹窗，取面积最大的那个才是桌宠本体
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
    times.append(time.time() - start)
    time.sleep(gap)

w, h = shots[0].size
sheet = Image.new("RGB", (w * len(shots), h), (32, 36, 44))
for i, im in enumerate(shots):
    sheet.paste(im.convert("RGB"), (i * w, 0))
sheet.save(out)
print(out, sheet.size, "窗口", w, "x", h, "时间", [f"{t:.2f}" for t in times])

