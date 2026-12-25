import ctypes, sys, time
u = ctypes.windll.user32
# 先把鼠标放到人物左上角之外，让它平常朝那边看
u.SetCursorPos(300, 300)
time.sleep(0.5)
# 再点右半边身体，看它是不是立刻把头转向右
u.SetCursorPos(int(sys.argv[1]), int(sys.argv[2]))
time.sleep(0.06)
u.mouse_event(0x0002,0,0,0,0); time.sleep(0.04); u.mouse_event(0x0004,0,0,0,0)
print("click", sys.argv[1], sys.argv[2])
