import ctypes, sys
from ctypes import wintypes
u = ctypes.windll.user32
h = int(sys.argv[1])
r = wintypes.RECT()
u.GetWindowRect(h, ctypes.byref(r))
print(r.left, r.top, r.right - r.left, r.bottom - r.top)
