"""验证眼神跟随：把鼠标摆在桌宠的左/右/上/下方各拍一张，拼成一条对照图。

用法：python eyetest.py <pid> <out.png>
"""
import ctypes
import ctypes.wintypes as wt
import sys
import time

from PIL import Image, ImageGrab

ctypes.windll.shcore.SetProcessDpiAwareness(2)
user32 = ctypes.windll.user32

pid = int(sys.argv[1]) if len(sys.argv) > 1 else 0
out = sys.argv[2] if len(sys.argv) > 2 else r"E:\桌宠\截图\实机_眼神.png"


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


win = find_window()
if not win:
    print("窗口没找到")
    sys.exit(1)
_, r = win
cx, cy = (r.left + r.right) // 2, (r.top + r.bottom) // 2
w, h = r.right - r.left, r.bottom - r.top
faceY = r.top + int(h * 0.30)

# 鼠标离人物越远，眼珠越偏；四个方向各给一个明显的偏移
targets = [
    ("左", (r.left - 260, faceY)),
    ("右", (r.right + 260, faceY)),
    ("上", (cx, r.top - 220)),
    ("下", (cx, r.bottom + 60)),
]

shots = []
for name, (x, y) in targets:
    user32.SetCursorPos(int(x), int(y))
    time.sleep(0.55)  # 等弹簧稳下来
    win2 = find_window()
    _, rr = win2
    img = ImageGrab.grab(bbox=(rr.left, rr.top, rr.right, rr.bottom), all_screens=True).convert("RGB")
    shots.append((name, img))
    print(name, "->", (x, y), img.size)

cw, ch = shots[0][1].size
sheet = Image.new("RGB", (cw * len(shots), ch), (32, 36, 44))
for i, (name, im) in enumerate(shots):
    sheet.paste(im, (i * cw, 0))
sheet.save(out)
print(out, sheet.size)
