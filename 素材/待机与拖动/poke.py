import ctypes, sys, time
u = ctypes.windll.user32
pid = int(sys.argv[1]); x = int(sys.argv[2]); y = int(sys.argv[3])
u.SetCursorPos(x, y)
time.sleep(0.08)
u.mouse_event(0x0002, 0, 0, 0, 0)
time.sleep(0.05)
u.mouse_event(0x0004, 0, 0, 0, 0)
print("clicked", x, y)
