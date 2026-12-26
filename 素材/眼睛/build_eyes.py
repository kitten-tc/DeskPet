# -*- coding: utf-8 -*-
"""
眼神跟随的素材拆分：把正面帧里的「瞳孔 + 高光」抠出来，做成两张贴片。

为什么不动整个眼珠：这张素材的上眼睑压着虹膜上沿，把虹膜整块抹白就会
把眼型糊掉（睫毛、眼白渐变全没了）。只挪瞳孔和高光就不存在这个问题——
它们四周都是虹膜，抹掉再按邻近颜色补回去完全不留痕，而"瞳孔+高光
往哪边偏"人眼读出来就是"眼神往哪看"，这也是 Live2D 里最常用的做法。

产出（放在 assets\\eye\\）：
  <name>_base.png  整画布透明图，只在「瞳孔/高光」及周围几像素有像素（补好的虹膜）
  <name>_dots.png  整画布透明图，只在「瞳孔/高光」有像素（带软边）
渲染顺序：原帧 → base（原地盖掉旧的瞳孔高光）→ dots（按鼠标方向平移）。

用法：python build_eyes.py [oc4|oc_idle|all]
"""
import os
import sys
import numpy as np
import cv2
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ASSETS = os.path.normpath(os.path.join(HERE, '..', '..', 'DeskPet', 'assets'))
OUT = os.path.join(ASSETS, 'eye')


def read(path):
    """cv2 读不了中文路径，走 PIL。"""
    return np.array(Image.open(path).convert('RGBA'))


def write(arr, path):
    # 全透明的像素把 RGB 也清零，否则 PNG 会老老实实把整幅 inpaint 结果压进去，
    # 一张贴片 290 KB，22 张就是 9 MB。
    a = arr[:, :, 3]
    arr[:, :, :3][a == 0] = 0
    Image.fromarray(arr, 'RGBA').save(path)


def find_eyes(arr):
    """
    找两只眼。虹膜在这张素材上是"高饱和琥珀 + 中间有深色瞳孔"，
    但待机帧里脸的腮红也很饱和，大块腮红会和眼睛连成一个巨大的连通域。
    所以：先按严格条件挑出"宽度像眼睛"的连通域，挑不到两只就按人脸中线
    （序列帧中心 x=256、立绘中心 x=192）镜像补一只再就地修一下圆心。
    """
    h, w = arr.shape[:2]
    bgr = arr[:, :, :3][:, :, ::-1]
    hsv = cv2.cvtColor(bgr, cv2.COLOR_BGR2HSV)
    H, S, V = hsv[:, :, 0], hsv[:, :, 1], hsv[:, :, 2]

    m = ((H >= 12) & (H <= 38) & (S >= 130) & (V >= 90) & (V <= 242)).astype(np.uint8)
    roi = np.zeros_like(m)
    roi[int(h * 0.20):int(h * 0.44), int(w * 0.28):int(w * 0.72)] = 1
    m &= roi
    m = cv2.morphologyEx(m, cv2.MORPH_CLOSE, np.ones((5, 5), np.uint8))

    n, lab, stats, cents = cv2.connectedComponentsWithStats(m, 8)
    eyes = []
    for i in range(1, n):
        ww, hh = stats[i, cv2.CC_STAT_WIDTH], stats[i, cv2.CC_STAT_HEIGHT]
        area = stats[i, cv2.CC_STAT_AREA]
        if area < 100 or not (11 <= ww <= 36) or not (11 <= hh <= 46):
            continue
        x, y = stats[i, cv2.CC_STAT_LEFT], stats[i, cv2.CC_STAT_TOP]
        r = max(ww, hh) * 0.5 * 1.02
        eyes.append((x + ww / 2.0, y + r * 0.92, r, area))
    eyes.sort(key=lambda e: -e[3])
    eyes = eyes[:2]

    if len(eyes) == 1:
        # 按中线镜像补另一只（待机帧人物脚底在 256，立绘在 192）
        cx0, cy0, r0, _ = eyes[0]
        mid = w * 0.5
        mx = 2 * mid - cx0
        # 在镜像点附近 12px 内用掩膜质心微调
        x0, x1 = max(0, int(mx - 12)), min(w, int(mx + 13))
        y0, y1 = max(0, int(cy0 - r0 * 1.6)), min(h, int(cy0 + r0 * 1.6))
        sub = m[y0:y1, x0:x1]
        if sub.sum() >= 60:
            ys, xs = np.nonzero(sub)
            mx = x0 + float(xs.mean())
            cy0 = y0 + float(ys.mean()) + r0 * 0.12
        eyes.append((mx, cy0, r0, 999))

    return [(e[0], e[1], e[2]) for e in eyes]


def build_one(src_path, base_path, dots_path):
    arr = read(src_path)
    rgb = arr[:, :, :3]
    alpha = arr[:, :, 3].astype(np.float32) / 255.0
    hsv = cv2.cvtColor(rgb[:, :, ::-1], cv2.COLOR_BGR2HSV)
    S, V = hsv[:, :, 1].astype(np.float32), hsv[:, :, 2].astype(np.float32)

    eyes = find_eyes(arr)
    if not eyes:
        print('  !! 没找到眼睛: ' + os.path.basename(src_path))
        return False

    h, w = rgb.shape[:2]
    yy, xx = np.mgrid[0:h, 0:w]
    dot = np.zeros((h, w), np.uint8)

    for (cx, cy, r) in eyes:
        inside = ((xx - cx) ** 2 + (yy - cy) ** 2) <= (r * 1.05) ** 2
        # 高光：又亮又淡的小块；瞳孔：虹膜中心那块很深的
        hl = ((V >= 210) & (S <= 95) & inside).astype(np.uint8)
        pp = ((V <= 100) & inside).astype(np.uint8)
        for layer in (hl, pp):
            layer = cv2.morphologyEx(layer, cv2.MORPH_OPEN, np.ones((2, 2), np.uint8))
            n, lab, stats, _ = cv2.connectedComponentsWithStats(layer, 8)
            for i in range(1, n):
                if stats[i, cv2.CC_STAT_AREA] >= 6:
                    dot[lab == i] = 1

    if dot.sum() < 20:
        print('  !! 瞳孔/高光太少: ' + os.path.basename(src_path))
        return False

    # ── 补掉原位置的瞳孔/高光：洞周围就是虹膜本身，inpaint 半径 3 就够 ──
    hole = cv2.dilate(dot, np.ones((3, 3), np.uint8))
    filled = cv2.inpaint(rgb[:, :, ::-1].copy(), hole, 3, cv2.INPAINT_TELEA)[:, :, ::-1]

    # 补丁只在洞外扩 2px 内生效，其余全透明，绝不碰睫毛和眼白
    patch = np.clip(cv2.GaussianBlur(hole.astype(np.float32), (0, 0), 1.6), 0, 1)
    base = np.dstack([filled, (alpha * 255 * patch).round().astype(np.uint8)])
    write(base, base_path)

    # ── 瞳孔/高光本体：软边外扩一点，平移时不露锯齿 ──
    core = cv2.dilate(dot, np.ones((3, 3), np.uint8))
    soft = np.clip(cv2.GaussianBlur(core.astype(np.float32), (0, 0), 0.9), 0, 1)
    write(np.dstack([rgb, (alpha * 255 * soft).round().astype(np.uint8)]), dots_path)
    print('  ok  %-14s 眼 %s  点像素 %d'
          % (os.path.basename(src_path),
             ' '.join('(%.0f,%.0f r%.0f)' % e for e in eyes), int(dot.sum())))
    return True


def main():
    global ASSETS, OUT
    which = sys.argv[1] if len(sys.argv) > 1 else 'all'
    # 可选：指定素材目录 / 输出目录，这样形象包（skins\xxx）也能直接复用这套算法
    if len(sys.argv) > 2:
        ASSETS = os.path.abspath(sys.argv[2])
    if len(sys.argv) > 3:
        OUT = os.path.abspath(sys.argv[3])
    os.makedirs(OUT, exist_ok=True)
    jobs = []
    if which in ('oc4', 'all'):
        jobs.append((os.path.join(ASSETS, 'oc4', 'front.png'), 'front'))
    if which in ('oc_idle', 'all'):
        for i in range(10):
            jobs.append((os.path.join(ASSETS, 'oc_idle', 'idle_%d.png' % i), 'idle_%d' % i))
    for src, name in jobs:
        if not os.path.exists(src):
            print('  跳过: ' + src)
            continue
        build_one(src, os.path.join(OUT, name + '_base.png'),
                  os.path.join(OUT, name + '_dots.png'))


if __name__ == '__main__':
    main()
