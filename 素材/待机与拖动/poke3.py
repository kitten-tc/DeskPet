"""点一下桌宠，然后立刻连拍，看"被戳之后的反应"是不是立刻转头。

用法：python poke3.py <pid> <out.png> [帧数] [间隔]
点的是窗口内相对位置（宽 0.56、高 0.58），也就是右半边躯干——
桌宠在走的时候窗口会移动，所以点击前一刻才取 rect。
"""
import ctypes
import ctypes.wintypes as wt
import sys
import time

from PIL import Image, ImageGrab

ctypes.windll.shcore.SetProcessDpiAwareness(2)
user32 = ctypes.windll.user32

pid = int(sys.argv[1])
out = sys.argv[2] if len(sys.argv) > 2 else r"E:\桌宠\_poke.png"
count = int(sys.argv[3]) if len(sys.argv) > 3 else 7
gap = float(sys.argv[4]) if len(sys.argv) > 4 else 0.12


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
                result.append(rect)
        return True

    user32.EnumWindows(cb, 0)
    if not result:
        return None
    result.sort(key=lambda r: (r.right - r.left) * (r.bottom - r.top), reverse=True)
    return result[0]


r = find_window()
if r is None:
    print("窗口没找到")
    sys.exit(1)

w, h = r.right - r.left, r.bottom - r.top
cx = r.left + int(w * 0.56)
cy = r.top + int(h * 0.58)
user32.SetCursorPos(cx, cy)
time.sleep(0.05)

r2 = find_window()
w2, h2 = r2.right - r2.left, r2.bottom - r2.top
cx = r2.left + int(w2 * 0.56)
cy = r2.top + int(h2 * 0.58)
user32.SetCursorPos(cx, cy)
time.sleep(0.03)
user32.mouse_event(0x0002, 0, 0, 0, 0)
time.sleep(0.04)
user32.mouse_event(0x0004, 0, 0, 0, 0)
print(f"click ({cx},{cy})")

shots, times, start = [], [], time.time()
for i in range(count):
    rr = find_window()
    img = ImageGrab.grab(bbox=(rr.left, rr.top, rr.right, rr.bottom), all_screens=True)
    shots.append(img)
    times.append(time.time() - start)
    print(f"[{i}] t={times[i]:.2f} rect=({rr.left},{rr.top})")
    time.sleep(gap)

sw, sh = shots[0].size
sheet = Image.new("RGB", (sw * len(shots), sh), (32, 36, 44))
for i, im in enumerate(shots):
    sheet.paste(im.convert("RGB"), (i * sw, 0))
sheet.save(out)
print(out, sheet.size)
