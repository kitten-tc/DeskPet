# -*- coding: utf-8 -*-
"""
把 AI 出的侧身走路原图（白底，1330x1773）处理成桌宠可用的透明分层帧：
  1) 从四角泛洪，只吃掉与画面边缘连通的白底，人物内部的白色（鞋面、袖口）不动
  2) 边缘一圈很亮的抗锯齿像素降 alpha，避免缩放后出现白边
  3) 按 alpha 包围盒统一缩放到同一高度、脚底对齐同一 y、水平居中
输出到 assets/oc_side/walk_XX.png（480x630，和正面分层同一张画布）
"""
import os
from collections import deque

from PIL import Image

SRC = r"E:\桌宠\素材\侧身行走\raw"
DST = r"E:\桌宠\DeskPet\assets\oc_side"
CANVAS = (480, 630)
TARGET_H = 550          # 和正面分层的整个人高一致
GROUND_Y = 595          # 脚底落在画布上的 y
CENTER_X = 240

FLOOD_TOL = 26          # 判定"还是白底"的容差
EDGE_LUM = 226          # 边缘比这还亮的像素算白边，降透明度


def flood_background(img: Image.Image) -> None:
    """从四条边向内泛洪，把外部白底涂成品红键色。"""
    w, h = img.size
    px = img.load()
    key = (255, 0, 255)
    seen = bytearray(w * h)
    q = deque()

    def push(x, y):
        i = y * w + x
        if seen[i]:
            return
        r, g, b = px[x, y][:3]
        if r >= 255 - FLOOD_TOL and g >= 255 - FLOOD_TOL and b >= 255 - FLOOD_TOL:
            seen[i] = 1
            q.append((x, y))

    for x in range(w):
        push(x, 0)
        push(x, h - 1)
    for y in range(h):
        push(0, y)
        push(w - 1, y)

    while q:
        x, y = q.popleft()
        px[x, y] = key
        if x > 0:
            push(x - 1, y)
        if x < w - 1:
            push(x + 1, y)
        if y > 0:
            push(x, y - 1)
        if y < h - 1:
            push(x, y + 1)


def to_alpha(img: Image.Image) -> Image.Image:
    """品红键色转透明；顺便把残留的一圈亮边压掉。"""
    img = img.convert("RGBA")
    w, h = img.size
    px = img.load()
    for y in range(h):
        for x in range(w):
            r, g, b, a = px[x, y]
            if r > 240 and g < 40 and b > 240:
                px[x, y] = (0, 0, 0, 0)
    # 去白边：不透明但很亮、且上下左右有一个透明邻居的像素，按亮度给半透明
    for y in range(h):
        for x in range(w):
            r, g, b, a = px[x, y]
            if a == 0:
                continue
            if r < EDGE_LUM or g < EDGE_LUM or b < EDGE_LUM:
                continue
            near_empty = (
                (x > 0 and px[x - 1, y][3] == 0)
                or (x < w - 1 and px[x + 1, y][3] == 0)
                or (y > 0 and px[x, y - 1][3] == 0)
                or (y < h - 1 and px[x, y + 1][3] == 0)
            )
            if near_empty:
                px[x, y] = (r, g, b, 90)
    return img


def normalize(img: Image.Image) -> Image.Image:
    bbox = img.getbbox()
    if bbox is None:
        raise SystemExit("空图")
    cut = img.crop(bbox)
    scale = TARGET_H / cut.height
    size = (max(1, round(cut.width * scale)), TARGET_H)
    cut = cut.resize(size, Image.LANCZOS)

    out = Image.new("RGBA", CANVAS, (0, 0, 0, 0))
    x = CENTER_X - cut.width // 2
    y = GROUND_Y - cut.height
    out.alpha_composite(cut, (x, y))
    return out


def main():
    os.makedirs(DST, exist_ok=True)
    for name in sorted(os.listdir(SRC)):
        if not name.lower().endswith(".png"):
            continue
        path = os.path.join(SRC, name)
        img = Image.open(path).convert("RGB")
        flood_background(img)
        alpha = to_alpha(img)
        out = normalize(alpha)
        target = os.path.join(DST, "walk_" + os.path.splitext(name)[0] + ".png")
        out.save(target)
        print(f"{name:8s} -> {os.path.basename(target)}  bbox={alpha.getbbox()}")


if __name__ == "__main__":
    main()

