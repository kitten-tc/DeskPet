# -*- coding: utf-8 -*-
"""
生成侧身走路循环：5 张关键帧 + 相邻帧 50% 混合出的 5 张补间 = 10 帧。
补间不是"补画"，是经典的 cross-dissolve 中间帧：在 160×208 的实际显示尺寸下，
它会把 7fps 的定格感变成运动模糊，看起来顺很多；放大看会有轻微双影，属正常代价。
"""
import os
import sys

from PIL import Image

sys.path.insert(0, r"E:\桌宠\素材\侧身行走")
from prepare_walk_frames import SRC, flood_background, normalize, to_alpha  # noqa: E402

KEY_ORDER = ["01", "02", "06", "04", "05"]  # 左脚接触 / 并拢 / 抬脚前摆 / 右脚接触 / 并拢
DST = r"E:\桌宠\DeskPet\assets\oc_side"
OUT_NAME = "cycle_{}.png"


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
        im.save(os.path.join(DST, OUT_NAME.format(i)))

    print(f"生成 {len(out)} 帧")
    for i in range(len(out)):
        print(i, Image.open(os.path.join(DST, OUT_NAME.format(i))).getbbox())


if __name__ == "__main__":
    main()
