"""待机 / 被拎起 两段绿幕视频 -> 循环序列帧。

和走路的 extract_walk.py 同一套思路：
  抠绿（只在边缘去绿） -> 全视频统一缩放 -> 平移对齐 -> 自相似搜索循环点 -> 抽 N 帧
区别只在对齐基线：
  · 待机（idle）脚踩地，底部贴 FOOT_Y，和四视图立绘完全对齐，切换不跳；
  · 被拎起（lift）人是悬空的，底部上浮 LIFT_PX，渲染出来自然离地。
"""
import os
import cv2
import numpy as np
from PIL import Image

CANVAS = (512, 768)
TARGET_H = 720
FOOT_Y = 752
CENTER_X = 256
TOP_Y = 30          # align="top" 时头顶的纵坐标

JOBS = [
    dict(
        src=r"E:\桌宠\素材\待机与拖动\raw_idle.mp4",
        out=r"E:\桌宠\DeskPet\assets\oc_idle",
        prefix="idle",
        frames=10,
        lift_px=0,
        cycle_hint=(20, 60),
    ),
    dict(
        src=r"E:\桌宠\素材\待机与拖动\raw_lift.mp4",
        out=r"E:\桌宠\DeskPet\assets\oc_lift",
        prefix="lift",
        frames=8,
        lift_px=30,          # 离地：底边上浮，渲染出来就悬着了
        cycle_hint=(16, 40),
    ),
    # 正面朝镜头走 / 背对镜头走：上下方向移动时用，脚同样踩地
    dict(
        src=r"E:\桌宠\素材\行走三向\raw_front.mp4",
        out=r"E:\桌宠\DeskPet\assets\oc_walk_front",
        prefix="wfront",
        frames=12,
        lift_px=0,
        cycle_hint=(16, 44),
    ),
    dict(
        src=r"E:\桌宠\素材\行走三向\raw_back.mp4",
        out=r"E:\桌宠\DeskPet\assets\oc_walk_back",
        prefix="wback",
        frames=12,
        lift_px=0,
        cycle_hint=(16, 44),
    ),
    # 坐在秋千上（素材自带木板和两根吊绳）：整段直接用，代码不再自己画板。
    # 不能按 bbox 高缩放——bbox 顶是绳子伸出画面的那一截，按它缩放人会被压小一半，
    # 所以用 human_top 只按"头顶到脚底"算人高。
    dict(
        src=r"E:\桌宠\素材\坐姿\_raw.mp4",
        out=r"E:\桌宠\DeskPet\assets\oc_sit",
        prefix="sit",
        frames=12,
        lift_px=0,
        cycle_hint=(14, 44),
        human_top=True,
    ),
    # 贴屏幕左右边框往上爬：人是悬空的，脚还在动，所以不能按脚底对齐，
    # 改成"头顶固定"（头发是整段视频里最稳的参照），水平仍按下半身重心
    dict(
        src=r"E:\桌宠\素材\攀爬与秋千\raw_climb2.mp4",
        out=r"E:\桌宠\DeskPet\assets\oc_climb",
        prefix="climb",
        frames=12,
        lift_px=0,
        cycle_hint=(14, 40),
        align="top",
        largest=True,
    ),
]


def knock_halo(rgba):
    """压掉人物外缘那圈浅色轮廓光。

    视频里人物边上自带一条比身体亮的描边（生成时打的光），抠绿之后它就留在轮廓上，
    深色桌面上看就是一圈白边。分两种：
      · 轮廓最外 1~3 px 的实心亮边（头顶、耳侧那一圈）—— 只改颜色，把像素往内部实心色拉，
        不动 alpha，免得把轮廓削细；
      · 半透明的过渡像素 —— 同样往内部色混，并把 alpha 压薄，避免边缘泛白起毛。
    """
    a = rgba[:, :, 3].astype(np.float32) / 255.0
    lum = cv2.cvtColor(rgba[:, :, :3], cv2.COLOR_BGR2GRAY).astype(np.float32)
    rgb = rgba[:, :, :3].astype(np.float32)

    # 距透明区多远；只有足够深的像素才算"内部"，用来当颜色和亮度的参照
    dt = cv2.distanceTransform((a > 0.5).astype(np.uint8), cv2.DIST_L2, 3)
    deep = (dt > 14.0).astype(np.float32)
    wsum = cv2.blur(deep, (11, 11))
    if wsum.max() < 0.05:
        return rgba

    ref = cv2.blur(lum * deep, (11, 11)) / np.maximum(wsum, 0.05)
    inner = cv2.blur(rgb * deep[..., None], (11, 11)) / np.maximum(wsum[..., None], 0.05)

    # 一、实心亮描边：比内部亮 22 以上就当成描边光，颜色换成内部色（alpha 保持）
    rim = (dt > 0.4) & (dt < 9.0) & (a > 0.30) & (lum > ref + 14)
    if rim.any():
        k = (rim * 0.90)[..., None].astype(np.float32)
        rgb = rgb * (1 - k) + inner * k

    # 二、半透明过渡带：颜色往内部靠，alpha 压到 45%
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
    # 边缘软一点，别是硬边
    soft = cv2.GaussianBlur(alpha, (0, 0), 0.6)
    rgba[:, :, 3] = soft
    return knock_halo(rgba)


def bbox(rgba):
    ys, xs = np.where(rgba[:, :, 3] > 24)
    return xs.min(), ys.min(), xs.max() + 1, ys.max() + 1


def drop_vertical_line(rgba, lim=420):
    """绿幕上画来当"墙"的那条竖线，有些帧会跟手连成一块，连通块切不开，
    但它形状上就是一根很细很长的竖条：按"列方向连续不透明长度"把它找出来清掉。"""
    a = rgba[:, :, 3] > 40
    h, w = a.shape
    lim = min(h, lim)
    cur = np.zeros(w, np.int32)
    best = np.zeros(w, np.int32)
    for y in range(lim):
        cur = np.where(a[y], cur + 1, 0)
        best = np.maximum(best, cur)

    for x in range(w):
        if best[x] < 90:
            continue
        left = best[max(0, x - 5):max(0, x - 2)]
        right = best[x + 3:x + 6]
        if (left.size == 0 or left.max() < 35) and (right.size == 0 or right.max() < 35):
            rgba[0:min(h, lim + 80), max(0, x - 1):x + 2, 3] = 0

    # 再来一遍"按段"的：线有时候有一两个像素宽，上面逐个列判会互相挡住，
    # 这里把连续的高列当成一根线，整段（含两侧各留 1 px）一起清。
    tall = best >= 90
    x = 0
    while x < w:
        if not tall[x]:
            x += 1
            continue
        x2 = x
        while x2 + 1 < w and tall[x2 + 1]:
            x2 += 1
        if x2 - x + 1 <= 7:
            rgba[0:min(h, lim + 80), max(0, x - 1):x2 + 2, 3] = 0
        x = x2 + 1
    return rgba


def keep_largest(rgba):
    """只留最大的一块。攀爬那段视频的绿幕上画了一条竖线当"墙"，抠完绿它变成一条灰线，
    和人物不连通，这里直接当碎屑丢掉。"""
    a = (rgba[:, :, 3] > 40).astype(np.uint8)
    n, lab, st, _ = cv2.connectedComponentsWithStats(a, 8)

    # 先清"又细又长"的竖条——绿幕上那条墙线偶尔会跟手连在一起，
    # 单独按形状清掉，比只留最大块更稳。
    for i in range(1, n):
        w_, h_ = st[i, cv2.CC_STAT_WIDTH], st[i, cv2.CC_STAT_HEIGHT]
        if h_ >= 200 and w_ <= 8:
            rgba[lab == i, 3] = 0

    a = (rgba[:, :, 3] > 40).astype(np.uint8)
    n, lab, st, _ = cv2.connectedComponentsWithStats(a, 8)
    if n <= 1:
        return rgba
    idx = 1 + int(np.argmax(st[1:, cv2.CC_STAT_AREA]))
    rgba[lab != idx, 3] = 0
    return rgba


def run(job):
    cap = cv2.VideoCapture(job["src"])
    raw = []
    while True:
        ok, fr = cap.read()
        if not ok:
            break
        one = cut_green(fr)
        if job.get("largest"):
            one = drop_vertical_line(one)
            one = keep_largest(one)
        raw.append(one)
    cap.release()
    fps = 24.0

    boxes = [bbox(f) for f in raw]
    if job.get("human_top"):
        # 素材上方还挂着两根细吊绳，按 bbox 顶量人高会把人压成一半；
        # 逐行看 alpha 的宽度，第一个宽过"最宽行的 15%"的行就是头发顶（绳只有十来个像素宽）。
        Hs = []
        for f, b in zip(raw, boxes):
            row = (f[b[1]:b[3], b[0]:b[2], 3] > 40).sum(axis=1).astype(np.float32)
            thr = row.max() * 0.15
            top = b[1] + int(np.argmax(row >= thr))
            Hs.append(b[3] - top)
    else:
        Hs = [b[3] - b[1] for b in boxes]
    H = float(np.median(Hs))
    scale = TARGET_H / H

    base_y = FOOT_Y - job["lift_px"]
    frames = []
    for f, b in zip(raw, boxes):
        x0, y0, x1, y1 = b
        cut = f[y0:y1, x0:x1]
        nw = max(1, round((x1 - x0) * scale))
        nh = max(1, round((y1 - y0) * scale))
        small = cv2.resize(cut, (nw, nh), interpolation=cv2.INTER_AREA)
        lower = small[int(nh * 0.6):, :, 3]
        cols = lower.sum(axis=0).astype(np.float64)
        cx = int((cols * np.arange(len(cols))).sum() / cols.sum()) if cols.sum() else nw // 2
        canvas = np.zeros((CANVAS[1], CANVAS[0], 4), np.uint8)
        ox = CENTER_X - cx
        oy = TOP_Y if job.get("align") == "top" else base_y - nh
        xs0, ys0 = max(0, ox), max(0, oy)
        xs1, ys1 = min(CANVAS[0], ox + nw), min(CANVAS[1], oy + nh)
        canvas[ys0:ys1, xs0:xs1] = small[ys0 - oy:ys1 - oy, xs0 - ox:xs1 - ox]
        frames.append(canvas)

    thumb = [cv2.resize(cv2.cvtColor(f, cv2.COLOR_BGRA2GRAY).astype(np.float32), (48, 72),
                        interpolation=cv2.INTER_AREA) for f in frames]
    n = len(thumb)
    lo, hi = job["cycle_hint"]
    best = None
    for p in range(lo, min(hi, n // 2)):
        for s in range(4, n - p - 4):
            d = float(np.abs(thumb[s] - thumb[s + p]).mean())
            if best is None or d < best[0]:
                best = (d, s, p)
    dist, s, p = best
    print(f"{job['prefix']}: {n} 帧，统一缩放 {scale:.3f}，循环起点 {s} 周期 {p} 帧（{p / fps:.2f}s），首尾差 {dist:.2f}")

    picks = [s + round(i * p / job["frames"]) for i in range(job["frames"])]
    picks = [min(i, n - 1) for i in picks]

    os.makedirs(job["out"], exist_ok=True)
    for name in os.listdir(job["out"]):
        pth = os.path.join(job["out"], name)
        if os.path.isfile(pth) and name.lower().endswith(".png"):
            os.remove(pth)
    for i, idx in enumerate(picks):
        Image.fromarray(cv2.cvtColor(frames[idx], cv2.COLOR_BGRA2RGBA)).save(
            os.path.join(job["out"], f"{job['prefix']}_{i}.png"))
    print(f"{job['prefix']}: 输出 {job['frames']} 帧 -> {job['out']}，推荐每轮 {p / fps:.3f} 秒")


if __name__ == "__main__":
    import sys

    only = set(sys.argv[1:])
    for job in JOBS:
        if not only or job["prefix"] in only:
            run(job)



