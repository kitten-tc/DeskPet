"""实机验证：抓住桌宠快速横向甩出去，连拍看翻滚 / 反弹 / 落地回正。

用法：python throw_shot.py <pid> <输出png> [方向 1|-1]
"""
import ctypes
import ctypes.wintypes as wt
import sys
import time

from PIL import Image, ImageGrab

ctypes.windll.shcore.SetProcessDpiAwareness(2)
user32 = ctypes.windll.user32
pid = int(sys.argv[1])
out = sys.argv[2] if len(sys.argv) > 2 else r"E:\桌宠\_throw_live.png"
direction = int(sys.argv[3]) if len(sys.argv) > 3 else 1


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


def move(x, y):
    user32.SetCursorPos(int(x), int(y))


win = find_window()
if not win:
    print("窗口没找到")
    sys.exit(1)

hwnd, r = win
cx, cy = (r.left + r.right) // 2, (r.top + r.bottom) // 2
print("窗口", r.left, r.top, r.right, r.bottom)

move(cx, cy)
time.sleep(0.15)
user32.mouse_event(0x0002, 0, 0, 0, 0)      # 左键按下
time.sleep(0.10)
move(cx, cy - 90)                            # 先拎起来一点
time.sleep(0.20)

# 快速横向甩：每 12ms 挪 55px，速度和真手甩差不多
for i in range(1, 7):
    move(cx + direction * 55 * i, cy - 90 - 12 * i)
    time.sleep(0.012)

user32.mouse_event(0x0004, 0, 0, 0, 0)      # 松开
time.sleep(0.03)

frames = []
for i in range(12):
    w = find_window()
    frames.append(grab(w[1] if w else r))
    time.sleep(0.09)

w0 = max(f.size[0] for f in frames)
h0 = max(f.size[1] for f in frames)
sheet = Image.new("RGB", (w0 * len(frames), h0), (32, 36, 44))
for i, im in enumerate(frames):
    sheet.paste(im.convert("RGB"), (i * w0, 0))
sheet.save(out)
print(out, sheet.size)
