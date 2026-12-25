"""从绿幕行走视频抽帧 -> 抠绿 -> 全局统一缩放对齐 -> 自动找步态周期 -> 输出 12 帧循环。

要点：
- 缩放比例全视频统一（用 bbox 高度中位数），避免抬腿帧 bbox 变矮导致人忽大忽小
- 每帧只做平移：bbox 底贴 FOOT_Y，下半身重心贴 CENTER_X
- 循环点用自相似度搜索：找 (起点 s, 周期 p) 让首尾帧最像，解决"接不上"
"""
import cv2, os
import numpy as np
from PIL import Image

SRC = r"E:\桌宠\素材\行走视频\raw_walk.mp4"
OUT = r"E:\桌宠\DeskPet\assets\oc_side"
CANVAS = (512, 768)
TARGET_H = 720
FOOT_Y = 752
CENTER_X = 256
N_FRAMES = 12


def cut_green(bgr):
    b, g, r = [c.astype(np.int16) for c in cv2.split(bgr)]
    dom = g - np.maximum(r, b)
    alpha_f = np.clip((8 - dom) * 22, 0, 255)
    alpha = alpha_f.astype(np.uint8)
    edge = (alpha_f > 8) & (alpha_f < 246)
    cap = (np.maximum(r, b).astype(np.float32) * 0.96 + 8)
    gg = np.where(edge, np.minimum(g.astype(np.float32), cap), g.astype(np.float32))
    out = np.dstack([b, gg, r]).clip(0, 255).astype(np.uint8)
    rgba = cv2.cvtColor(out, cv2.COLOR_BGR2BGRA)
    rgba[:, :, 3] = alpha
    return rgba


def bbox(rgba):
    ys, xs = np.where(rgba[:, :, 3] > 24)
    return xs.min(), ys.min(), xs.max() + 1, ys.max() + 1


def main():
    cap = cv2.VideoCapture(SRC)
    raw = []
    while True:
        ok, fr = cap.read()
        if not ok:
            break
        raw.append(cut_green(fr))
    cap.release()
    fps = 24.0

    boxes = [bbox(f) for f in raw]
    heights = [b[3] - b[1] for b in boxes]
    H = float(np.median(heights))
    scale = TARGET_H / H
    print(f"帧数 {len(raw)}  bbox 高中位数 {H:.1f}  统一缩放 {scale:.3f}")

    frames = []
    for f, b in zip(raw, boxes):
        x0, y0, x1, y1 = b
        cut = f[y0:y1, x0:x1]
        nw = max(1, round((x1 - x0) * scale))
        nh = max(1, round((y1 - y0) * scale))
        small = cv2.resize(cut, (nw, nh), interpolation=cv2.INTER_AREA)
        lower = small[int(nh * 0.55):, :, 3]
        cols = lower.sum(axis=0).astype(np.float64)
        cx = int((cols * np.arange(len(cols))).sum() / cols.sum()) if cols.sum() else nw // 2
        canvas = np.zeros((CANVAS[1], CANVAS[0], 4), np.uint8)
        ox, oy = CENTER_X - cx, FOOT_Y - nh
        xs0, ys0 = max(0, ox), max(0, oy)
        xs1, ys1 = min(CANVAS[0], ox + nw), min(CANVAS[1], oy + nh)
        canvas[ys0:ys1, xs0:xs1] = small[ys0 - oy:ys1 - oy, xs0 - ox:xs1 - ox]
        frames.append(canvas)

    # 自相似度：找接得最顺的一处循环
    thumb = [cv2.resize(cv2.cvtColor(f, cv2.COLOR_BGRA2GRAY).astype(np.float32), (48, 72),
                        interpolation=cv2.INTER_AREA) for f in frames]
    n = len(thumb)
    best = None
    for p in range(16, 40):
        for s in range(6, n - p - 6):
            d = float(np.abs(thumb[s] - thumb[s + p]).mean())
            if best is None or d < best[0]:
                best = (d, s, p)
    dist, s, p = best
    print(f"最佳循环：起点 {s}，周期 {p} 帧（{p / fps:.2f} 秒），首尾差 {dist:.2f}")

    picks = [s + round(i * p / N_FRAMES) for i in range(N_FRAMES)]
    picks = [min(i, n - 1) for i in picks]

    for name in os.listdir(OUT):
        path = os.path.join(OUT, name)
        if os.path.isfile(path) and name.lower().endswith(".png"):
            os.remove(path)
    for i, idx in enumerate(picks):
        Image.fromarray(cv2.cvtColor(frames[idx], cv2.COLOR_BGRA2RGBA)).save(
            os.path.join(OUT, f"cycle_{i}.png"))
    print("输出", N_FRAMES, "帧，取帧序号", picks)
    print(f"程序里 cycleSeconds 建议 = {p / fps:.3f}")


if __name__ == "__main__":
    main()
