"""链路自检工具：不接摄像头，直接向 Unity 的 GestureLink 发送假手势包。

用途：二分定位"游戏里手势没反应"的问题——
  1. Unity 按 Play（面具试炼场景，F1 开调试），运行本脚本： python send_test_packets.py
  2. 脚本循环发 五指张开(1.5s) → 握拳(1.5s) → 无手势(0.6s)：
     若左下角手势状态条跟着变、面具依次"拿起→戴上" -> Unity 端链路正常，
     问题出在识别链路（摄像头画面/手势检测），回到 main.py 检查；
  3. 若状态条一直显示"未收到数据" -> Unity 端/端口问题（看 Console 里 [手势] 日志）。

只用标准库，任何 Python 3 都能跑。
"""
import json
import socket
import sys
import time

PORT = int(sys.argv[1]) if len(sys.argv) > 1 else 9755
TARGET = ("127.0.0.1", PORT)
CYCLE = [("Open_Palm", 1.5), ("Closed_Fist", 1.5), ("None", 0.6)]

sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
print(f"向 {TARGET[0]}:{TARGET[1]} 发送测试手势包（张开→握拳→无 循环），Ctrl+C 退出")
print("请保持 Unity 处于 Play 且 F1 调试开启，观察左下角手势状态条（手柄状态条上方）")

t0 = time.time()
n = 0
try:
    while True:
        elapsed = (time.time() - t0) % sum(d for _, d in CYCLE)
        acc = 0.0
        gesture = CYCLE[-1][0]
        for g, d in CYCLE:
            if elapsed < acc + d:
                gesture = g
                break
            acc += d
        sock.sendto(json.dumps({"g": gesture, "conf": 0.95, "ts": time.time()}).encode("ascii"), TARGET)
        n += 1
        if n % 30 == 0:
            print(f"已发送 {n} 包 ({n / (time.time() - t0):.0f}/s)  当前={gesture}")
        time.sleep(1 / 30)
except KeyboardInterrupt:
    print(f"结束，共发送 {n} 包")
