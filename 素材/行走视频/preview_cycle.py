import os
from PIL import Image

d = r"E:\桌宠\DeskPet\assets\oc_side"
files = [f"cycle_{i}.png" for i in range(12)]
imgs = [Image.open(os.path.join(d, f)).convert("RGBA") for f in files]
imgs.append(imgs[0])  # 末尾再放一次第 0 帧，检查 11 -> 0 接得顺不顺

scale = 0.62
tw, th = int(512 * scale), int(768 * scale)
sheet = Image.new("RGB", (tw * 13, th), (40, 44, 52))
for i, im in enumerate(imgs):
    bg = Image.new("RGBA", im.size, (40, 44, 52, 255))
    bg.alpha_composite(im)
    sheet.paste(bg.convert("RGB").resize((tw, th), Image.LANCZOS), (i * tw, 0))
sheet.save(r"E:\桌宠\_视频抽帧预览.png")
print(sheet.size)
