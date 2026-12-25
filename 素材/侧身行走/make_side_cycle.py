# -*- coding: utf-8 -*-
"""
给新 OC（银瞳，四视角版本）生成侧身走路循环。

输入：素材\侧身行走\raw\*.png（同一角色的白底迈步原图，人物朝画面右）
输出：DeskPet\assets\oc_side\cycle_0..9.png（512×768，朝左，脚底 256,752，人高 720）

为什么要翻转：oc4\side.png 是朝左的，代码里"向右走"靠镜像，所以序列帧必须同样朝左。
10 帧 = 5 张关键帧 + 5 张相邻帧 50% 混合的补间（cross-dissolve），把定格感磨成运动模糊。
"""
import os
import sys

from PIL import Image

sys.path.insert(0, r"E:\桌宠\素材\侧身行走")
from prepare_walk_frames import SRC, flood_background, to_alpha  # noqa: E402

DST = r"E:\桌宠\DeskPet\assets\oc_side"
KEY_ORDER = ["01", "02", "06", "04", "05"]  # 左脚接触 / 并拢 / 抬脚前摆 / 右脚接触 / 并拢

CANVAS = (512, 768)
TARGET_H = 720
FOOT_Y = 752
CENTER_X = 256


def normalize(img: Image.Image) -> Image.Image:
    bbox = img.getbbox()
    if bbox is None:
        raise SystemExit("空图")
    cut = img.crop(bbox)
    scale = TARGET_H / cut.height
    size = (max(1, round(cut.width * scale)), TARGET_H)
    cut = cut.resize(size, Image.LANCZOS).transpose(Image.FLIP_LEFT_RIGHT)  # 原图朝右 → 转成朝左

    out = Image.new("RGBA", CANVAS, (0, 0, 0, 0))
    out.alpha_composite(cut, (CENTER_X - cut.width // 2, FOOT_Y - cut.height))
    return out


def main() -> None:
    frames = []
    for name in KEY_ORDER:
        img = Image.open(os.path.join(SRC, name + ".png")).convert("RGB")
        flood_background(img)
        frames.append(normalize(to_alpha(img)))

    out = []
    for k in range(len(frames)):
        out.append(frames[k])
        out.append(Image.blend(frames[k], frames[(k + 1) % len(frames)], 0.5))

    os.makedirs(DST, exist_ok=True)
    for name in os.listdir(DST):
        path = os.path.join(DST, name)
        if os.path.isfile(path) and name.lower().endswith(".png"):
            os.remove(path)

    for i, im in enumerate(out):
        im.save(os.path.join(DST, f"cycle_{i}.png"))

    print(f"生成 {len(out)} 帧")
    for i in range(len(out)):
        print(i, Image.open(os.path.join(DST, f"cycle_{i}.png")).getbbox())


if __name__ == "__main__":
    main()

