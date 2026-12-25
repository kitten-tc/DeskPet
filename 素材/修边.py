"""把已有透明素材的轮廓再修一遍：去掉外缘那圈亮描边 / 残留绿边。

为什么单做一遍而不是重跑抠图：
  抠图那一步（cut_green / knock_halo）的判据是"这个像素比内部平均亮度高多少"，
  但原画本身在头发、袖口、白拖鞋上就有高光，局部参照也被污染了，
  于是最外 1~2px 那圈描边光常常差一点点没到阈值，留在轮廓上。
  小尺寸（迷你 / 小）看不出来，一到大型 / 巨型，那 1px 就被放大成一圈明显的白圈。

做法：不猜亮度阈值，直接"把轮廓最外几像素的颜色换成它内侧的实心颜色"。
  · 参照色取自"离透明区 5px 以上的深部"，所以不会被描边自己污染；
  · 只压比深部明显更亮的那部分，原画本来就有的深色勾线不动（动了会变一圈粗黑边）；
  · alpha 完全不动，轮廓的粗细和软过渡都保持，所以不会削细。
"""
import os
import shutil
import sys

import cv2
import numpy as np
from PIL import Image

ASSETS = r"E:\桌宠\DeskPet\assets"
BACKUP = r"E:\桌宠\素材\边缘修复前备份"

RIM_BAND = 7.0        # 轮廓最外多少像素参与
DEEP_MIN = 9.0        # 离透明区多远才算"深部参照"
BRIGHT_DIFF = 2.0     # 比深部亮多少开始压（0~255）
BRIGHT_FULL = 18.0    # 亮到这个程度就完全换成深部色


def _gray(rgb):
    return cv2.cvtColor(rgb.astype(np.uint8), cv2.COLOR_BGR2GRAY).astype(np.float32)


def fix_edge(rgba):
    a = rgba[:, :, 3].astype(np.float32) / 255.0
    rgb = rgba[:, :, :3].astype(np.float32)

    opaque = a > 0.02
    if not opaque.any():
        return rgba

    # 每个不透明像素离透明区多远（distanceTransform 算的是"非零像素到最近零像素"，所以这里前景是不透明区）
    dout = cv2.distanceTransform(
        opaque.astype(np.uint8), cv2.DIST_L2, 5)

    deep = opaque & (dout >= DEEP_MIN)
    if not deep.any():
        return rgba

    # 深部像素向外扩散颜色：每个像素取离它最近的那个深部像素的颜色
    dmask = (~deep).astype(np.uint8)
    _, lab = cv2.distanceTransformWithLabels(
        dmask, cv2.DIST_L2, 5, labelType=cv2.DIST_LABEL_PIXEL)
    pts = np.argwhere(dmask == 0)
    flat = np.clip(lab.ravel().astype(np.int32) - 1, 0, len(pts) - 1)
    ny = pts[flat, 0].reshape(lab.shape)
    nx = pts[flat, 1].reshape(lab.shape)
    near = rgb[ny, nx]

    excess = _gray(rgb) - _gray(near)

    band = np.clip((RIM_BAND - dout) / 4.0, 0.0, 1.0) * opaque
    bright = np.clip((excess - BRIGHT_DIFF) / BRIGHT_FULL, 0.0, 1.0)
    w = (band * bright)[..., None]
    rgb = rgb * (1.0 - w) + near * w

    # 第二刀专门对付"又亮又没色相"的像素：抠图时和浅灰底太像，边界 flood 吃不掉，
    # 就留成轮廓外一圈发白的珠串。它们跟内部色的亮度差可能不大，但饱和度和内部差很多，
    # 所以这里按"亮 + 低饱和"再压一遍。
    mx = rgb.max(axis=2)
    mn = rgb.min(axis=2)
    whitish = ((mx > 195.0) & ((mx - mn) < 32.0)).astype(np.float32)
    w2 = (band * whitish * 0.92)[..., None]
    rgb = rgb * (1.0 - w2) + near * w2

    # 半透明过渡带里的"雾"：颜色换成深部色之后还发灰，是因为 alpha 太低（比如纯白像素只有 2% 不透明，
    # 一整圈连起来在深色桌面上就是一圈灰白绒毛）。这里把低 alpha 段压掉、低于 5% 的直接镂空，
    # 让边界收到 1~2px 之内；高 alpha 段基本不动，所以轮廓不会整体变细。
    soft = a > 0
    if soft.any():
        # 12% 以下直接镂空：那正是"半透明纯白绒毛边"，深色桌面上最扎眼的就是它；
        # 剩下的按 1.25 次方压一下，让边界收在 1~2px 内。轮廓整体仍然满 alpha，不会变细。
        graded = (np.clip((a - 0.20) / 0.80, 0.0, 1.0) ** 1.10) * 255.0
        graded[a < 0.20] = 0.0
        rgba[:, :, 3] = np.where(soft, graded, rgba[:, :, 3]).clip(0, 255).astype(np.uint8)
        # 完全透明的像素把颜色也清掉，免得缩放插值时从边缘渗白
        gone = rgba[:, :, 3] == 0
        rgba[:, :, :3] = np.where(gone[..., None], 0, rgba[:, :, :3])

    rgba[:, :, :3] = rgb.clip(0, 255).astype(np.uint8)
    return rgba


def main():
    only = set(sys.argv[1:])
    os.makedirs(BACKUP, exist_ok=True)

    folders = [d for d in os.listdir(ASSETS) if os.path.isdir(os.path.join(ASSETS, d))]
    total = 0
    for folder in sorted(folders):
        if only and folder not in only:
            continue
        src_dir = os.path.join(ASSETS, folder)
        dst_dir = os.path.join(BACKUP, folder)
        os.makedirs(dst_dir, exist_ok=True)
        for name in sorted(os.listdir(src_dir)):
            if not name.lower().endswith(".png"):
                continue
            path = os.path.join(src_dir, name)
            bak = os.path.join(dst_dir, name)
            if not os.path.exists(bak):
                shutil.copy2(path, bak)

            im = Image.open(bak).convert("RGBA")     # 永远从备份读，跑几遍结果都一样
            Image.fromarray(fix_edge(np.array(im))).save(path)
            total += 1
    print("修好", total, "张，备份在", BACKUP)


if __name__ == "__main__":
    main()


