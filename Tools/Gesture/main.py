"""手势识别宿主：摄像头 + MediaPipe GestureRecognizer → UDP → Unity GestureLink(9755)。

与眼动仪（Tools/EyeTracker）同构的宿主模式：识别每帧手势 → 3 帧防抖 →
每帧向 127.0.0.1:9755 发一条 UDP JSON：
    {"g": "Open_Palm", "conf": 0.86, "ts": 1699999999.9}
g 为英文类别（Unity 按字符串匹配）：Closed_Fist / Open_Palm / Pointing_Up /
Thumb_Down / Thumb_Up / Victory / ILoveYou / None（无手或不在映射表内）。
Unity 端接收见 Assets/_Project/Scripts/Core/GestureLink.cs，
当前玩法映射：Open_Palm=拿起纵目面具，Closed_Fist=戴上面具（两步佩戴）。

运行：
    python main.py                        # 弹出摄像头选择界面（与眼动追踪同款）
    python main.py --cam 1 --headless     # 无窗口模式，供 Unity 启动器自动拉起
    python main.py --cam 1                # 带窗口调试，画面上叠放当前手势名
依赖：pip install mediapipe opencv-python
"""
import argparse
import json
import socket
import sys
import time

UDP_TARGET = ("127.0.0.1", 9755)   # 与 GestureLink.DefaultPort 一致
STABLE_FRAMES = 3                  # 防抖：连续 3 帧一致才确认（沿用 taskC/src.py）

GESTURE_MAP = {
    "Closed_Fist": "握拳",
    "Open_Palm":   "五指张开",
    "Pointing_Up": "食指向上",
    "Thumb_Down":  "拇指向下",
    "Thumb_Up":    "拇指向上",
    "Victory":     "剪刀手",
    "ILoveYou":    "我爱你手势",
    "None":        "无手势",
}


class GestureDebouncer:
    """连续 STABLE_FRAMES 帧相同才切换确认手势（taskC/src.py 原版）。"""

    def __init__(self, stable_frames=STABLE_FRAMES):
        self.stable_frames = stable_frames
        self.confirmed = "None"
        self.candidate = "None"
        self.count = 0

    def update(self, gesture_en):
        if not gesture_en or gesture_en not in GESTURE_MAP:
            gesture_en = "None"
        if gesture_en == self.candidate:
            self.count += 1
        else:
            self.candidate = gesture_en
            self.count = 1
        if self.count >= self.stable_frames and self.candidate != self.confirmed:
            self.confirmed = self.candidate
            return True
        return False


def detect_cameras(max_cams=6):
    """枚举 0..max_cams-1 里能打开的摄像头编号（与实际采集同用 DSHOW 后端）。"""
    import cv2
    available = []
    for i in range(max_cams):
        cap = cv2.VideoCapture(i, cv2.CAP_DSHOW)
        if cap.isOpened():
            available.append(i)
            cap.release()
    return available


def selection_gui():
    """无 --cam 时的摄像头选择界面（与眼动追踪同款 tkinter 下拉框）。"""
    import tkinter as tk
    from tkinter import ttk
    try:
        cameras = detect_cameras()
    except ImportError as e:
        print(f"[手势] 缺少依赖 {e.name} —— 先安装：pip install mediapipe opencv-python", flush=True)
        sys.exit(1)

    root = tk.Tk()
    root.title("选择输入源")
    root.geometry("360x230")
    root.minsize(300, 200)
    tk.Label(root, text="手势识别", font=("Microsoft YaHei", 12, "bold")).pack(pady=10)
    tk.Label(root, text="选择摄像头:").pack(pady=5)

    selected = tk.StringVar()
    selected.set(str(cameras[0]) if cameras else "未找到摄像头")
    ttk.Combobox(root, textvariable=selected,
                 values=[str(c) for c in cameras]).pack(pady=5)

    def start():
        try:
            cam = int(selected.get())
        except ValueError:
            print("[手势] 未找到可用摄像头 —— 请检查设备连接", flush=True)
            root.destroy()
            return
        root.destroy()
        run(cam, headless=False)

    tk.Button(root, text="开始识别", font=("Microsoft YaHei", 10), command=start).pack(pady=8)
    tk.Button(root, text="退出", font=("Microsoft YaHei", 10), command=root.destroy).pack(pady=2)
    root.mainloop()


def run(cam_index, headless=False):
    import cv2
    import mediapipe as mp
    from mediapipe.tasks import python as mp_python
    from mediapipe.tasks.python import vision

    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    debouncer = GestureDebouncer()

    def send_packet(gesture_en, conf, has_hand):
        packet = {"g": gesture_en, "h": 1 if has_hand else 0,
                  "conf": round(float(conf), 3), "ts": time.time()}
        try:
            sock.sendto(json.dumps(packet).encode("ascii"), UDP_TARGET)
        except OSError:
            pass
        return packet

    last_result = {"g": "None", "conf": 0.0, "h": 0}
    last_gesture = "None"

    def on_result(result, output_image, timestamp_ms):
        current, conf = "None", 0.0
        has_hand = bool(result is not None and result.hand_landmarks)
        if result is not None and result.gestures and result.gestures[0]:
            current = result.gestures[0][0].category_name
            conf = result.gestures[0][0].score
        changed = debouncer.update(current)
        if changed:
            print(f"[手势] 确认：{GESTURE_MAP.get(debouncer.confirmed, debouncer.confirmed)}"
                  f"（{debouncer.confirmed}）", flush=True)
        confirmed = debouncer.confirmed
        # 手还在画面但手势分类抖成 None（握拳/手型极端时常见）：保持上一个手势，
        # 避免状态与玩法在"有手/没手"之间高频跳变；手真正离开画面才发 None。
        if confirmed == "None" and has_hand and last_gesture != "None":
            confirmed = last_gesture
        last_gesture = confirmed
        last_result["g"] = confirmed
        last_result["conf"] = conf
        last_result["h"] = 1 if has_hand else 0
        send_packet(confirmed, conf, has_hand)

    options = vision.GestureRecognizerOptions(
        base_options=mp_python.BaseOptions(model_asset_path="gesture_recognizer.task"),
        running_mode=vision.RunningMode.LIVE_STREAM,
        result_callback=on_result,
    )
    recognizer = vision.GestureRecognizer.create_from_options(options)

    cap = cv2.VideoCapture(cam_index, cv2.CAP_DSHOW)
    if not cap.isOpened():
        print(f"[手势] 摄像头 {cam_index} 打不开 —— 尝试自动枚举可用摄像头…", flush=True)
        available = detect_cameras()
        if not available:
            print("[手势] 未找到任何可用摄像头 —— 请检查设备连接", flush=True)
            return
        cam_index = available[0]
        cap = cv2.VideoCapture(cam_index, cv2.CAP_DSHOW)
        if not cap.isOpened():
            print("[手势] 自动枚举的摄像头仍打不开", flush=True)
            return
        print(f"[手势] 已自动改用摄像头 {cam_index}", flush=True)
    print(f"[手势] 已启动：摄像头 {cam_index}，UDP → {UDP_TARGET[0]}:{UDP_TARGET[1]}，"
          f"{'无窗口' if headless else '调试窗口'}模式。Ctrl+C 退出。", flush=True)

    frame_count = 0
    try:
        while cap.isOpened():
            ok, frame = cap.read()
            if not ok:
                break
            rgb = cv2.cvtColor(frame, cv2.COLOR_BGR2RGB)
            mp_image = mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb)
            recognizer.recognize_async(mp_image, frame_count)
            frame_count += 1

            if not headless:
                label = f"{GESTURE_MAP.get(last_result['g'], last_result['g'])} ({last_result['g']})" \
                        f"  conf={last_result['conf']:.2f}"
                cv2.putText(frame, label, (12, 34), cv2.FONT_HERSHEY_SIMPLEX, 0.8, (0, 255, 120), 2)
                cv2.imshow("Gesture Recognition", frame)
                if cv2.waitKey(1) & 0xFF == 27:   # Esc
                    break
    except KeyboardInterrupt:
        pass
    finally:
        cap.release()
        if not headless:
            cv2.destroyAllWindows()
        recognizer.close()
        print(f"[手势] 宿主退出，共处理 {frame_count} 帧", flush=True)


def main():
    ap = argparse.ArgumentParser(description="手势识别（UDP → Unity:9755）")
    ap.add_argument("--cam", type=int, help="摄像头编号；提供后跳过选择界面直接开始")
    ap.add_argument("--headless", action="store_true",
                    help="无窗口模式：只识别并发 UDP，供 Unity 自动拉起（需配合 --cam）")
    args = ap.parse_args()
    if args.cam is not None:
        run(args.cam, headless=args.headless)
    elif args.headless:
        print("[手势] --headless 必须配合 --cam N（Unity 自动拉起模式必须固定摄像头）", flush=True)
        sys.exit(1)
    else:
        selection_gui()


if __name__ == "__main__":
    main()
