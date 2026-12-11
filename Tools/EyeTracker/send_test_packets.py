"""链路自检工具：不接摄像头，直接向 Unity 的 GazeTracker 发送假视线包（绕圈扫视）。

用途：二分定位"游戏里没有金色准星"的问题——
  1. Unity 按 Play（任意场景），运行本脚本： python send_test_packets.py
  2. 若游戏画面出现金色准星绕圈 -> Unity 端链路正常，问题出在眼动检测链路
     （摄像头画面/瞳孔检测），回到 main.py 检查；
  3. 若状态栏一直显示"未收到数据" -> Unity 端/端口问题（看 Console 里 [眼动] 日志）。

只用标准库，任何 Python 3 都能跑。
"""
import json
import math
import socket
import sys
import time

PORT = int(sys.argv[1]) if len(sys.argv) > 1 else 9751
TARGET = ("127.0.0.1", PORT)

sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
print(f"向 {TARGET[0]}:{TARGET[1]} 发送测试视线包（绕圈扫视），Ctrl+C 退出")
print("请保持 Unity 处于 Play 模式，观察画面右上角状态栏与金色准星")

t0 = time.time()
n = 0
try:
    while True:
        a = time.time() - t0
        # 单位方向向量在相机系的摆动；按 GazeTracker 默认映射（y 取反、z 取反）绕圈
        gx = math.sin(a * 1.1) * 0.7
        gy = math.sin(a * 0.8) * 0.45
        gz = -1.0
        norm = math.sqrt(gx * gx + gy * gy + gz * gz)
        gx, gy, gz = gx / norm, gy / norm, gz / norm
        sock.sendto(json.dumps({"gx": gx, "gy": gy, "gz": gz, "ts": time.time()}).encode("ascii"), TARGET)
        n += 1
        if n % 30 == 0:
            rate = n / (time.time() - t0)
            print(f"已发送 {n} 包 ({rate:.0f}/s)  方向=({gx:+.2f},{gy:+.2f},{gz:+.2f})")
        time.sleep(1 / 30)
except KeyboardInterrupt:
    print(f"结束，共发送 {n} 包")
