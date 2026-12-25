r"""摸头（被摸头反应）绿幕视频 -> 插过帧的循环序列帧。

和 素材\待机与拖动\make_anim.py 同一套抠绿 / 对齐思路，区别只有两点：

1. 不按帧缩放。被摸头时头顶在动，逐帧按 bbox 高缩放会让人一会儿大一会儿小，
   变成"整体在抽"。这里用全视频的中位身高统一缩放，只把脚底和下半身重心对齐。
2. 插帧。循环点落在两个视频帧之间时，用 Farneback 光流把相邻两帧 warp 到
   中间时刻再融合，输出每一帧都落在精确相位上 —— 24fps 的素材抽 20 帧仍然顺，
   不会再出现"某一步突然跳一下"。

输出：E:\桌宠\DeskPet\assets\oc_pat\pat_{i}.png（512×768，脚底 (256,752)）
"""
import os
import sys

import cv2
import numpy as np
from PIL import Image

CANVAS = (512, 768)
TARGET_H = 720
FOOT_Y = 752
CENTER_X = 256
FPS = 24.0

SRC = r"E:\桌宠\素材\摸头\raw_pat5.mp4"
OUT = r"E:\桌宠\DeskPet\assets\oc_pat"
PREFIX = "pat"
OUT_FRAMES = 40
CYCLE_HINT = (16, 70)


def knock_halo(rgba):
    """压掉人物外缘那圈浅色轮廓光（和 make_anim.py 一致）。"""
    a = rgba[:, :, 3].astype(np.float32) / 255.0
    lum = cv2.cvtColor(rgba[:, :, :3], cv2.COLOR_BGR2GRAY).astype(np.float32)
    rgb = rgba[:, :, :3].astype(np.float32)

    dt = cv2.distanceTransform((a > 0.5).astype(np.uint8), cv2.DIST_L2, 3)
    deep = (dt > 14.0).astype(np.float32)
    wsum = cv2.blur(deep, (11, 11))
    if wsum.max() < 0.05:
        return rgba

    ref = cv2.blur(lum * deep, (11, 11)) / np.maximum(wsum, 0.05)
    inner = cv2.blur(rgb * deep[..., None], (11, 11)) / np.maximum(wsum[..., None], 0.05)

    rim = (dt > 0.4) & (dt < 9.0) & (a > 0.30) & (lum > ref + 14)
    if rim.any():
        k = (rim * 0.90)[..., None].astype(np.float32)
        rgb = rgb * (1 - k) + inner * k

    ring = (a > 0.06) & (a < 0.99) & (wsum > 0.02) & (lum > ref + 16)
    if ring.any():
        k = (ring * 0.85)[..., None].astype(np.float32)
        rgb = rgb * (1 - k) + inner * k
        al = rgba[:, :, 3].astype(np.float32)
        rgba[:, :, 3] = np.where(ring, al * 0.45, al).clip(0, 255).astype(np.uint8)

    rgba[:, :, :3] = rgb.clip(0, 255).astype(np.uint8)
    return rgba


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
    soft = cv2.GaussianBlur(alpha, (0, 0), 0.6)
    rgba[:, :, 3] = soft
    return knock_halo(rgba)


def bbox(rgba):
    ys, xs = np.where(rgba[:, :, 3] > 24)
    return int(xs.min()), int(ys.min()), int(xs.max()) + 1, int(ys.max()) + 1


def lower_center(small):
    nh, nw = small.shape[:2]
    lower = small[int(nh * 0.55):, :, 3]
    cols = lower.sum(axis=0).astype(np.float64)
    return int((cols * np.arange(nw)).sum() / cols.sum()) if cols.sum() else nw // 2


def place(cut, scale):
    """按统一缩放放到 512×768 画布上：脚底贴 FOOT_Y，下半身重心对 CENTER_X。"""
    nw = max(1, round(cut.shape[1] * scale))
    nh = max(1, round(cut.shape[0] * scale))
    small = cv2.resize(cut, (nw, nh), interpolation=cv2.INTER_AREA)
    cx = lower_center(small)
    canvas = np.zeros((CANVAS[1], CANVAS[0], 4), np.uint8)
    ox = CENTER_X - cx
    oy = FOOT_Y - nh
    xs0, ys0 = max(0, ox), max(0, oy)
    xs1, ys1 = min(CANVAS[0], ox + nw), min(CANVAS[1], oy + nh)
    canvas[ys0:ys1, xs0:xs1] = small[ys0 - oy:ys1 - oy, xs0 - ox:xs1 - ox]
    return canvas


def warp(prev, nxt, t):
    """把 prev / nxt 用双向光流 warp 到中间时刻，再按 t 融合（彩色和时间都按 alpha 加权）。"""
    p = cv2.cvtColor(prev[:, :, :3], cv2.COLOR_BGR2GRAY)
    n = cv2.cvtColor(nxt[:, :, :3], cv2.COLOR_BGR2GRAY)
    # 光流要在有像素的地方算；先把透明区域填成边上颜色，避免大片 0 值干扰
    pf = p.copy()
    nf = n.copy()
    pf[p == 0] = int(p.mean())
    nf[n == 0] = int(n.mean())
    flow_pn = cv2.calcOpticalFlowFarneback(pf, nf, None, 0.5, 4, 21, 5, 7, 1.5, 0)
    flow_np = cv2.calcOpticalFlowFarneback(nf, pf, None, 0.5, 4, 21, 5, 7, 1.5, 0)

    xx, yy = np.meshgrid(np.arange(prev.shape[1]), np.arange(prev.shape[0]))
    # prev 上每点朝 nxt 走 t
    mx = (xx + flow_pn[..., 0] * t).astype(np.float32)
    my = (yy + flow_pn[..., 1] * t).astype(np.float32)
    a = cv2.remap(prev, mx, my, cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE)
    # nxt 上每点朝 prev 走 (1-t)
    mx2 = (xx + flow_np[..., 0] * (1.0 - t)).astype(np.float32)
    my2 = (yy + flow_np[..., 1] * (1.0 - t)).astype(np.float32)
    b = cv2.remap(nxt, mx2, my2, cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE)

    # 预乘后融合，避免半透明边缘被黑色拖脏
    out = np.zeros((a.shape[0], a.shape[1], 3), np.float32)
    for c in range(3):
        out[:, :, c] = (a[:, :, c].astype(np.float32) * a[:, :, 3] * (1 - t)
                        + b[:, :, c].astype(np.float32) * b[:, :, 3] * t) / 255.0
    alpha = a[:, :, 3].astype(np.float32) * (1 - t) + b[:, :, 3].astype(np.float32) * t
    al = np.maximum(alpha, 1.0)[..., None]
    rgb = out / al * 255.0
    res = np.dstack([rgb.clip(0, 255), alpha.clip(0, 255)]).astype(np.uint8)
    return res


def main():
    cap = cv2.VideoCapture(SRC)
    raw, boxes = [], []
    while True:
        ok, fr = cap.read()
        if not ok:
            break
        one = cut_green(fr)
        raw.append(one)
        boxes.append(bbox(one))
    cap.release()
    n = len(raw)
    print(f"读到 {n} 帧")

    Hs = [b[3] - b[1] for b in boxes]
    H = float(np.median(Hs))
    scale = TARGET_H / H
    print(f"中位身高 {H:.1f}px，统一缩放 {scale:.3f}（波动 {min(Hs)}~{max(Hs)}）")

    frames = []
    for f, b in zip(raw, boxes):
        frames.append(place(f[b[1]:b[3], b[0]:b[2]], scale))

    thumb = [cv2.resize(cv2.cvtColor(f, cv2.COLOR_BGRA2GRAY).astype(np.float32), (48, 72),
                        interpolation=cv2.INTER_AREA) for f in frames]
    lo, hi = CYCLE_HINT
    best = None
    for p in range(lo, min(hi, n // 2)):
        # 周期越短越"好演"，但短周期常常是半个动作；对短周期轻微惩罚
        pen = 0.0 if p >= 24 else (24 - p) * 0.35
        for s in range(4, n - p - 4):
            d = float(np.abs(thumb[s] - thumb[s + p]).mean()) + pen
            if best is None or d < best[0]:
                best = (d, s, p)
    dist, s, p = best
    print(f"循环：起点 {s}，周期 {p} 帧（{p / FPS:.3f}s），首尾差 {dist:.2f}")

    if os.path.isdir(OUT):
        for name in os.listdir(OUT):
            if name.lower().endswith(".png"):
                os.remove(os.path.join(OUT, name))
    os.makedirs(OUT, exist_ok=True)

    for i in range(OUT_FRAMES):
        pos = s + i * p / OUT_FRAMES
        i0 = int(np.floor(pos))
        t = pos - i0
        i1 = min(i0 + 1, n - 1)
        frame = frames[i0] if t < 0.02 else warp(frames[i0], frames[i1], t)
        Image.fromarray(cv2.cvtColor(frame, cv2.COLOR_BGRA2RGBA)).save(
            os.path.join(OUT, f"{PREFIX}_{i}.png"))

    print(f"输出 {OUT_FRAMES} 帧 -> {OUT}")
    print(f"渲染用 cycle={p / FPS:.3f}s")


if __name__ == "__main__":
    main()
