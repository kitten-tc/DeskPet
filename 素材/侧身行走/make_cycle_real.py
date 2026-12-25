from PIL import Image
import os, sys
sys.path.insert(0, r"E:\桌宠\素材\侧身行走")
from prepare_walk_frames import SRC, flood_background, to_alpha

DST = r"E:\桌宠\DeskPet\assets\oc_side"
ORDER = ["01","m1","02","m2","06","m3","04","m4","05","m5"]
CANVAS = (512, 768)
TARGET_H = 720
FOOT_Y = 752
CENTER_X = 256

def normalize(img):
    bbox = img.getbbox()
    cut = img.crop(bbox)
    scale = TARGET_H / cut.height
    cut = cut.resize((max(1, round(cut.width*scale)), TARGET_H), Image.LANCZOS).transpose(Image.FLIP_LEFT_RIGHT)
    out = Image.new("RGBA", CANVAS, (0,0,0,0))
    out.alpha_composite(cut, (CENTER_X - cut.width//2, FOOT_Y - cut.height))
    return out

frames = []
for name in ORDER:
    img = Image.open(os.path.join(SRC, name + ".png")).convert("RGB")
    flood_background(img)
    frames.append(normalize(to_alpha(img)))

for name in os.listdir(DST):
    p = os.path.join(DST, name)
    if os.path.isfile(p) and name.lower().endswith(".png"):
        os.remove(p)
for i, im in enumerate(frames):
    im.save(os.path.join(DST, f"cycle_{i}.png"))
print(len(frames), "帧")
for i in range(len(frames)):
    print(i, ORDER[i], Image.open(os.path.join(DST, f"cycle_{i}.png")).getbbox())
