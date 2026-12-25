import glob, numpy as np, cv2
from PIL import Image
files = sorted(glob.glob(r"E:\桌宠\DeskPet\assets\oc_pat\pat_*.png"), key=lambda p: int(p.split("_")[-1].split(".")[0]))
cols, cw, ch = 10, 150, 224
rows = (len(files)+cols-1)//cols
sheet = np.zeros((rows*ch, cols*cw, 3), np.uint8)
sheet[:] = (34, 38, 44)
tops = []
for i, f in enumerate(files):
    a = np.array(Image.open(f).convert("RGBA"))
    b = a[:, :, 3] > 24
    ys, xs = np.where(b)
    tops.append((ys.min(), xs.min(), xs.max(), ys.max()))
    r, c = divmod(i, cols)
    small = cv2.resize(cv2.cvtColor(a, cv2.COLOR_RGBA2BGRA), (cw, ch), interpolation=cv2.INTER_AREA)
    al = small[:, :, 3:4].astype(np.float32)/255.0
    patch = sheet[r*ch:(r+1)*ch, c*cw:(c+1)*cw].astype(np.float32)
    sheet[r*ch:(r+1)*ch, c*cw:(c+1)*cw] = (small[:, :, :3]*al + patch*(1-al)).astype(np.uint8)
Image.fromarray(cv2.cvtColor(sheet, cv2.COLOR_BGR2RGB)).save(r"E:\桌宠\素材\摸头\_sheet.png")
print("top y:", [t[0] for t in tops])
print("bottom y:", [t[3] for t in tops])
print("x:", [(t[1], t[2]) for t in tops][:10])
