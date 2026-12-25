from PIL import Image
import os
d = r"E:\桌宠\DeskPet\assets\oc_side"
src = [Image.open(os.path.join(d, f"cycle_{i}.png")).convert("RGBA") for i in range(5)]
out = []
for k in range(5):
    out.append(src[k])
    nxt = src[(k + 1) % 5]
    out.append(Image.blend(src[k], nxt, 0.5))
for i in range(5):
    os.remove(os.path.join(d, f"cycle_{i}.png"))
for i, im in enumerate(out):
    im.save(os.path.join(d, f"cycle_{i}.png"))
print(len(out), "frames")
for i in range(len(out)):
    print(i, Image.open(os.path.join(d, f"cycle_{i}.png")).getbbox())
