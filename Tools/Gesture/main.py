"""手势识别宿主：摄像头 + MediaPipe GestureRecognizer → UDP → Unity GestureLink(9755)。

与眼动仪（Tools/EyeTracker）同构的宿主模式：识别每帧手势 → 3 帧防抖 →
每帧向 127.0.0.1:9755 发一条 UDP JSON：
    {"g": "Open_Palm", "conf": 0.86, "ts": 1699999999.9}
g 为英文类别（Unity 按字符串匹配）：Closed_Fist / Open_Palm / Pointing_Up /
Thumb_Down / Thumb_Up / Victory / ILoveYou / None（无手或不在映射表内）。
Unity 端接收见 Assets/_Project/Scripts/Core/GestureLink.cs，
当前玩法映射：Open_Palm=拿起纵目面具，Closed_Fist=戴上面具（两步佩戴）。

运行：
    python main.py --cam 1 --headless    # 无窗口模式，供 Unity 启动器自动拉起
    python main.py --cam 1               # 带窗口调试，画面上叠放当前手势名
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


def main():
    ap = argparse.ArgumentParser(description="手势识别（UDP → Unity:9755）")
    ap.add_argument("--cam", type=int, default=1, help="摄像头编号（默认 1，避开眼动仪的 0）")
    ap.add_argument("--headless", action="store_true", help="无窗口模式：只识别并发 UDP，供 Unity 自动拉起")
    args = ap.parse_args()

    try:
        import cv2
        import mediapipe as mp
        from mediapipe.tasks import python as mp_python
        from mediapipe.tasks.python import vision
    except ImportError as e:
        print(f"[手势] 缺少依赖 {e.name} —— 先安装：pip install mediapipe opencv-python", flush=True)
        sys.exit(1)

    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    debouncer = GestureDebouncer()

    def send_packet(gesture_en, conf):
        packet = {"g": gesture_en, "conf": round(float(conf), 3), "ts": time.time()}
        try:
            sock.sendto(json.dumps(packet).encode("ascii"), UDP_TARGET)
        except OSError:
            pass
        return packet

    last_result = {"g": "None", "conf": 0.0}

    def on_result(result, output_image, timestamp_ms):
        current, conf = "None", 0.0
        if result is not None and result.gestures and result.gestures[0]:
            current = result.gestures[0][0].category_name
            conf = result.gestures[0][0].score
        changed = debouncer.update(current)
        if changed:
            print(f"[手势] 确认：{GESTURE_MAP.get(debouncer.confirmed, debouncer.confirmed)}"
                  f"（{debouncer.confirmed}）", flush=True)
        last_result["g"] = debouncer.confirmed
        last_result["conf"] = conf
        send_packet(debouncer.confirmed, conf)

    options = vision.GestureRecognizerOptions(
        base_options=mp_python.BaseOptions(model_asset_path="gesture_recognizer.task"),
        running_mode=vision.RunningMode.LIVE_STREAM,
        result_callback=on_result,
    )
    recognizer = vision.GestureRecognizer.create_from_options(options)

    cap = cv2.VideoCapture(args.cam, cv2.CAP_DSHOW)
    if not cap.isOpened():
        print(f"[手势] 摄像头 {args.cam} 打不开 —— 换 --cam N 试试（0/1/2…）", flush=True)
        return
    print(f"[手势] 已启动：摄像头 {args.cam}，UDP → {UDP_TARGET[0]}:{UDP_TARGET[1]}，"
          f"{'无窗口' if args.headless else '调试窗口'}模式。Ctrl+C 退出。", flush=True)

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

            if not args.headless:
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
        if not args.headless:
            cv2.destroyAllWindows()
        recognizer.close()
        print(f"[手势] 宿主退出，共处理 {frame_count} 帧", flush=True)


if __name__ == "__main__":
    main()
