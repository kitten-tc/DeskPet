# -*- coding: utf-8 -*-
r"""四视角原画 -> 透明立绘（第二版，保守版）。

第一版（build_sprites.py）在"手"和"白毛绒拖鞋"上翻车了：
  · 它把 alpha 又乘了一个 `dist / 16.8` 的系数，本意是压灰边，
    但白色拖鞋、米白罗纹、手这种"颜色本来就接近浅灰背景"的地方，
    dist 很小 → alpha 被压到 0.45 → 深色桌面上就成了半透明的白斑；
  · 接着还有一步"反混合"会除以 alpha（下限 0.35），alpha 越小颜色被放得越亮，
    于是手整个变成一块纯白。

这一版的原则：**alpha 只由"离背景多远"决定，不再二次打折**；
颜色只做"边缘取内侧颜色"，不再做除 alpha 的反混合。
背景判定仍然要求"从画面四边灌得进来"，这样被身体包住的浅色（瞳孔高光、白拖鞋内部）不会被啃掉。

输出仍然是 384×768、人高 720、脚底 (192, 752)，和程序里所有素材对齐。
"""
from __future__ import annotations

from pathlib import Path

import cv2
import numpy as np
from PIL import Image

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
SRC = ROOT / "四视角拆分"
OUT = ROOT / "DeskPet" / "assets" / "oc4"
PREVIEW = ROOT / "_work" / "sprite_preview"

VIEWS = [
    ("front", "01_正面.png"),
    ("three_quarter", "02_四分之三侧.png"),
    ("side", "03_侧面.png"),
    ("back", "04_背面.png"),
]

CANVAS_W, CANVAS_H = 384, 768
CHAR_H = 720
BASELINE = 752

LOWER_THRESH = 14.0     # 下半身：白拖鞋和浅灰底几乎同色，只能放这么宽
UPPER_THRESH = 26.0     # 上半身：深色头发/衣服，可以宽一点，把原画的浅色描边也判成背景
EDGE_SOFT = 1.9         # 边缘羽化宽度（像素）
NEAR_BG = 9             # 与背景色差小于它的像素直接当背景（补腿缝）
EDGE_SHRINK = 0.8       # 轮廓内缩（像素）：原画在裤腿/头发外面有一圈浅色描边，不收一点在深底上就是白线


def row_background(a: np.ndarray, k: int = 10) -> np.ndarray:
    h, w, _ = a.shape
    left = a[:, 1:1 + k].mean(axis=1)
    right = a[:, -1 - k:-1].mean(axis=1)
    t = np.linspace(0.0, 1.0, w, dtype=np.float32)[None, :, None]
    return left[:, None, :] * (1.0 - t) + right[:, None, :] * t


def connected_from_border(bgmask: np.ndarray) -> np.ndarray:
    h, w = bgmask.shape
    flags = bgmask.astype(np.uint8).copy()
    ffmask = np.zeros((h + 2, w + 2), np.uint8)
    seeds = [(x, 0) for x in range(w)] + [(x, h - 1) for x in range(w)]
    seeds += [(0, y) for y in range(1, h - 1)] + [(w - 1, y) for y in range(1, h - 1)]
    for sx, sy in seeds:
        if flags[sy, sx] == 1:
            cv2.floodFill(flags, ffmask, (sx, sy), 2)
    return flags == 2


def cut_out(rgb: Image.Image) -> Image.Image:
    a = np.asarray(rgb).astype(np.float32)
    h, w, _ = a.shape

    bg = row_background(a)
    dist = np.sqrt(((a - bg) ** 2).sum(axis=2))

    # 脚底那圈灰蓝投影也算背景
    r, g, b = a[:, :, 0], a[:, :, 1], a[:, :, 2]
    mx = a.max(axis=2)
    mn = a.min(axis=2)
    sat = (mx - mn) / np.maximum(mx, 1.0)
    val = mx / 255.0
    yy = np.arange(h, dtype=np.float32)[:, None]
    shadow = (yy > 0.86 * h) & (sat < 0.13) & (val > 0.40) & (val < 0.82) & (b >= r - 4)

    rows = np.arange(h, dtype=np.float32)[:, None]
    upper = np.clip((0.58 * h - rows) / (0.18 * h), 0.0, 1.0)
    thr = LOWER_THRESH * (1.0 - upper) + UPPER_THRESH * upper

    bgmask = (dist < thr) | shadow
    outside = connected_from_border(bgmask)

    # 腿缝这类被前景包住的狭窄背景连不到画布边界，按颜色单独补一刀；
    # 但只认"又高又窄"的连通块，不然白拖鞋上那些接近底色的绒毛会被啃成筛子
    diff = np.abs(a - bg)
    cand = (diff.max(axis=2) < NEAR_BG) & ~outside
    if cand.any():
        cn, clab, cst, _ = cv2.connectedComponentsWithStats(cand.astype(np.uint8), 8)
        for i in range(1, cn):
            cx, cy, cw, chh, _area = cst[i]
            if chh >= 110 and cw <= 52:
                outside |= (clab == i)

    fg = ~outside

    # 只留最大的一块，碎屑丢掉
    n, lab, stats, _ = cv2.connectedComponentsWithStats(fg.astype(np.uint8), 8)
    if n > 1:
        idx = 1 + int(np.argmax(stats[1:, cv2.CC_STAT_AREA]))
        fg = lab == idx

    # alpha 只看"离背景多远"：内部立刻满、边缘 1.9px 羽化
    dt = cv2.distanceTransform(fg.astype(np.uint8), cv2.DIST_L2, 5)
    alpha = np.clip((dt - EDGE_SHRINK + 0.4) / EDGE_SOFT, 0.0, 1.0)
    alpha[dt >= EDGE_SHRINK + EDGE_SOFT] = 1.0
    alpha[~fg] = 0.0      # 背景必须是全透明，不然整张图会蒙一层灰

    # 颜色：轮廓最外几像素如果比内侧明显亮（原画自带的浅色描边光），换成内侧色；
    # 不做除以 alpha 的反混合——那正是上一版把手烧成白色的元凶
    deep = fg & (dt >= 6.0)
    rgb_f = a.copy()
    if deep.any():
        dmask = (~deep).astype(np.uint8)
        _, l2 = cv2.distanceTransformWithLabels(dmask, cv2.DIST_L2, 5, labelType=cv2.DIST_LABEL_PIXEL)
        pts = np.argwhere(dmask == 0)
        flat = np.clip(l2.ravel().astype(np.int32) - 1, 0, len(pts) - 1)
        ny = pts[flat, 0].reshape(l2.shape)
        nx = pts[flat, 1].reshape(l2.shape)
        near = a[ny, nx]

        lum = a.mean(axis=2)
        nlum = near.mean(axis=2)
        # 只动"正在羽化的那 1~2 像素"，内部满 alpha 的像素一律不碰，
        # 否则白拖鞋那种"亮色但有花纹"的地方会被当成描边吃掉，出现黑窟窿
        band = np.clip((0.98 - alpha) / 0.30, 0.0, 1.0) * fg
        bright = np.clip((lum - nlum - 2.0) / 18.0, 0.0, 1.0)
        wa = (band * bright)[..., None]
        rgb_f = a * (1.0 - wa) + near * wa

        # 低饱和的"死白"再压一道（原画描边 + 抠图残留都长这样）
        mxc = rgb_f.max(axis=2)
        mnc = rgb_f.min(axis=2)
        whitish = ((mxc > 195.0) & ((mxc - mnc) < 32.0)).astype(np.float32)
        wb = (band * whitish * 0.92)[..., None]
        rgb_f = rgb_f * (1.0 - wb) + near * wb

    rgba = np.zeros((h, w, 4), np.uint8)
    rgba[:, :, :3] = rgb_f.clip(0, 255).astype(np.uint8)
    rgba[:, :, 3] = (alpha * 255.0).round().astype(np.uint8)
    rgba[rgba[:, :, 3] == 0, :3] = 0
    return Image.fromarray(rgba, "RGBA")


def normalize(rgba: Image.Image) -> tuple[Image.Image, dict[str, float]]:
    arr = np.array(rgba)
    alpha = arr[:, :, 3]
    ys, xs = np.where(alpha > 8)
    x0, x1, y0, y1 = xs.min(), xs.max() + 1, ys.min(), ys.max() + 1
    w, h = x1 - x0, y1 - y0

    fy0 = y1 - int(h * 0.08)
    sub = alpha[fy0:y1, x0:x1].astype(np.float32)
    gy, gx = np.mgrid[fy0:y1, x0:x1]
    foot_x = float((gx * sub).sum() / sub.sum())

    sc = CHAR_H / h
    nw, nh = max(1, round(w * sc)), CHAR_H
    scaled = (Image.fromarray(arr, "RGBA").crop((x0, y0, x1, y1))
              .convert("RGBa").resize((nw, nh), Image.LANCZOS).convert("RGBA"))

    canvas = Image.new("RGBA", (CANVAS_W, CANVAS_H), (0, 0, 0, 0))
    dest_x = round(CANVAS_W / 2 - (foot_x - x0) * sc)
    dest_y = BASELINE - nh
    canvas.alpha_composite(scaled, (dest_x, dest_y))

    # 缩放会重新造出"极淡的白雾"，再过一遍清理
    out = np.array(canvas)
    al = out[:, :, 3].astype(np.float32) / 255.0
    graded = (al ** 1.9) * 255.0
    graded[al < 0.05] = 0.0
    out[:, :, 3] = np.where(al > 0, graded, out[:, :, 3]).clip(0, 255).astype(np.uint8)
    out[out[:, :, 3] == 0, :3] = 0

    return Image.fromarray(out, "RGBA"), {
        "bbox": (int(x0), int(y0), int(x1), int(y1)),
        "foot_x": foot_x,
        "placed": (dest_x, dest_y, nw, nh),
    }


def make_previews(images: dict[str, Image.Image]) -> None:
    PREVIEW.mkdir(parents=True, exist_ok=True)
    order = [k for k, _ in VIEWS]
    w = sum(images[k].width for k in order)
    h = images[order[0]].height
    sheet = Image.new("RGBA", (w, h), (34, 40, 52, 255))
    x = 0
    for k in order:
        sheet.alpha_composite(images[k], (x, 0))
        x += images[k].width
    sheet.convert("RGB").save(PREVIEW / "四视图_深色底.png")

    # 桌宠实际大小（240px 高）* 2 倍，模拟"大型 / 巨型"档，方便看边缘
    aw, ah = CANVAS_W * 2 // 3, CANVAS_H * 2 // 3
    strip = Image.new("RGB", (aw * 4, ah), (34, 40, 52))
    for i, k in enumerate(order):
        tile = Image.new("RGBA", (aw, ah), (34, 40, 52, 255))
        tile.alpha_composite(images[k].convert("RGBa").resize((aw, ah), Image.LANCZOS).convert("RGBA"))
        strip.paste(tile.convert("RGB"), (i * aw, 0))
    strip.save(PREVIEW / "四视图_大尺寸.png")


def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    images: dict[str, Image.Image] = {}
    for key, filename in VIEWS:
        src = Image.open(SRC / filename).convert("RGB")
        cut = cut_out(src)
        final, info = normalize(cut)
        final.save(OUT / f"{key}.png", optimize=True)
        images[key] = final
        print(f"{key:14s} bbox={info['bbox']} foot_x={info['foot_x']:.1f} -> {info['placed']}")
    make_previews(images)
    print("done:", OUT)


if __name__ == "__main__":
    main()



