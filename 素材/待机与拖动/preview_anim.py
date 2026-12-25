import os
from PIL import Image

for d, pref, n in [
    (r"E:\桌宠\DeskPet\assets\oc_idle", "idle", 10),
    (r"E:\桌宠\DeskPet\assets\oc_lift", "lift", 8),
]:
    imgs = [Image.open(os.path.join(d, f"{pref}_{i}.png")).convert("RGBA") for i in range(n)]
    scale = 0.55
    tw, th = int(512 * scale), int(768 * scale)
    sheet = Image.new("RGB", (tw * n, th), (40, 44, 52))
    for i, im in enumerate(imgs):
        bg = Image.new("RGBA", im.size, (40, 44, 52, 255))
        bg.alpha_composite(im)
        sheet.paste(bg.convert("RGB").resize((tw, th), Image.LANCZOS), (i * tw, 0))
    out = rf"E:\桌宠\_anim_{pref}.png"
    sheet.save(out)
    print(out, sheet.size, [im.getbbox() for im in imgs][:3])
