import cv2
from eye_preview import EyePreview
import time
import numpy as np
import ctypes
ctypes.windll.shcore.SetProcessDpiAwareness(1)
import tkinter as tk
from tkinter import ttk, filedialog
from process.gl_sphere import start_gl_window, get_gl_image
from process.process import process, apply_orientation
from process.config import Config
import process.process as pp  # 读取 LAST_PUPIL_CENTER 用于 GL 球对位
#from cv2_enumerate_cameras import enumerate_cameras

## 枚举所有可用的摄像头
#for camera_info in enumerate_cameras():
    #print(f"Index: {camera_info.index}, Name: {camera_info.name}")

# 调试模式
DEBUG_MODE = 2
# 模式0：仅显示摄像头或视频画面的处理结果
# 模式1：在模式0的基础上叠加OpenGL渲染的结果
# 模式2：在模式1的基础上增加视线落点的测试窗口

# 从摄像头获取视频流并处理（GUI 路径：使用界面选择的摄像头）
def process_camera():
    global selected_camera
    run_camera(int(selected_camera.get()), headless=False)


def configure_camera(cap):
    """按 Config 请求采集参数，并回读驱动实际生效的值。"""
    if Config.CAM_FOURCC:
        cap.set(cv2.CAP_PROP_FOURCC, cv2.VideoWriter_fourcc(*Config.CAM_FOURCC))
    cap.set(cv2.CAP_PROP_FRAME_WIDTH, Config.CAM_WIDTH)
    cap.set(cv2.CAP_PROP_FRAME_HEIGHT, Config.CAM_HEIGHT)
    cap.set(cv2.CAP_PROP_FPS, Config.CAM_FPS)
    cap.set(cv2.CAP_PROP_BUFFERSIZE, 1)
    if Config.CAM_MANUAL_EXPOSURE:
        cap.set(cv2.CAP_PROP_AUTO_EXPOSURE, Config.CAM_AUTO_EXPOSURE)
        cap.set(cv2.CAP_PROP_EXPOSURE, Config.CAM_EXPOSURE)
        cap.set(cv2.CAP_PROP_GAIN, Config.CAM_GAIN)


def camera_actual(cap):
    """回读当前真正生效的采集参数（OpenCV 只能回读协商结果，不能枚举全部支持模式）。"""
    def safe_get(prop):
        try:
            return cap.get(prop)
        except Exception:
            return -1.0
    fourcc = int(safe_get(cv2.CAP_PROP_FOURCC))
    fourcc_s = "".join(chr((fourcc >> 8 * i) & 0xFF) for i in range(4)) if fourcc > 0 else "?"
    return {
        "w": int(safe_get(cv2.CAP_PROP_FRAME_WIDTH)),
        "h": int(safe_get(cv2.CAP_PROP_FRAME_HEIGHT)),
        "fps": safe_get(cv2.CAP_PROP_FPS),
        "fourcc": fourcc_s,
    }


def measure_fps(cap, frames=24):
    """实测真实出帧率（兼容驱动谎报 CAP_PROP_FPS）。"""
    import time as _time
    t0 = _time.perf_counter()
    n = 0
    for _ in range(frames):
        ok, _f = cap.read()
        if not ok:
            break
        n += 1
    dt = _time.perf_counter() - t0
    return (n / dt) if dt > 0 and n > 0 else 0.0


def open_camera(cam_index):
    cap = cv2.VideoCapture(cam_index, cv2.CAP_MSMF)
    if not cap.isOpened():
        return None
    configure_camera(cap)
    return cap


def run_camera(cam_index, headless=False):
    """按编号打开摄像头并进入处理循环。
    headless=True（供 Unity 自动拉起）：不显示任何窗口，只跑算法并 UDP 发送视线方向。"""
    print(f"尝试打开摄像头: {cam_index}")
    cap = open_camera(cam_index)
    if cap is None:
        print("无法打开摄像头")
        return
    debug = 0 if headless else DEBUG_MODE  # headless 不绘制任何调试画面，只跑算法并 UDP 发送，省 CPU 保帧率
    actual = camera_actual(cap)
    print(f"请求参数: {Config.CAM_WIDTH}x{Config.CAM_HEIGHT}@{Config.CAM_FPS} {Config.CAM_FOURCC} | "
          f"驱动实际: {actual['w']}x{actual['h']}@{actual['fps']:.1f} {actual['fourcc']}")
    if (actual["w"], actual["h"]) != (Config.CAM_WIDTH, Config.CAM_HEIGHT):
        print(f"[相机] 警告: 分辨率不是请求的 {Config.CAM_WIDTH}x{Config.CAM_HEIGHT}，"
              f"算法会按实际帧高自动缩放，但 ROI/像素参数可能需复查")
    if actual["fps"] > 0 and actual["fps"] < Config.CAM_FPS * 0.85:
        print(f"[相机] 警告: 驱动报告的帧率 {actual['fps']:.1f} 低于请求 {Config.CAM_FPS}；"
              f"确认使用 MJPG、USB2.0 直连，并在相机工具里选 320x240 120fps")
    # 预热丢掉自动曝光尚未稳定的前几帧
    for _ in range(5):
        cap.read()
    real_fps = measure_fps(cap)
    print(f"摄像头 {cam_index} 已打开 | 实测帧率 {real_fps:.1f} fps | {actual['w']}x{actual['h']} "
          f"| headless={headless} | debug_mode={debug}")
    last_t = time.perf_counter()
    n_frames = 0
    preview = EyePreview()
    try:
        while True:
            ret, frame = cap.read()
            if not ret:
                print("无法读取帧，可能摄像头已断开")
                break
            if len(frame.shape) == 2:
                frame = cv2.cvtColor(frame, cv2.COLOR_GRAY2BGR)
            frame = apply_orientation(frame)  # 摄像头安装方向校正（Config.FRAME_TRANSFORMS）
            preview_due = preview.frame_due()
            frame_final = process(frame.copy(), debug, draw_preview=preview_due)
            if preview_due:
                preview.publish(frame_final)
            n_frames += 1
            if n_frames % 300 == 0:
                now = time.perf_counter()
                if now - last_t > 0.5:
                    print(f"[相机] 运行中实测 {n_frames / (now - last_t):.1f} fps "
                          f"| 帧 {frame.shape[1]}x{frame.shape[0]}")
                last_t, n_frames = now, 0
            if headless:
                continue
            cv2.imshow("Eye Tracker", frame_final)
            if DEBUG_MODE >= 1:
                gl_image = get_gl_image()
                if gl_image.shape[:2] != frame_final.shape[:2]:  # 窗口尺寸与画面不一致时对齐
                    gl_image = cv2.resize(gl_image, (frame_final.shape[1], frame_final.shape[0]))
                if pp.LAST_PUPIL_CENTER is not None:  # 把 GL 球平移到实际瞳孔位置（两球对齐）
                    h_, w_ = frame_final.shape[:2]
                    dx = int(pp.LAST_PUPIL_CENTER[0] - w_ / 2)
                    dy = int(pp.LAST_PUPIL_CENTER[1] - h_ / 2)
                    gl_image = cv2.warpAffine(gl_image, np.float32([[1, 0, dx], [0, 1, dy]]), (w_, h_))
                blended = cv2.addWeighted(frame_final, 0.6, gl_image, 0.4, 0)
                cv2.imshow("Eye Tracker + GL Sphere", blended)
            key = cv2.waitKey(1) & 0xFF
            if key == ord('q'):
                break
            elif key == ord(' '):
                cv2.waitKey(0)
            elif key == 13:
                cv2.imwrite("capture.jpg", frame)
    finally:
        preview.close()
        cap.release()
    cv2.destroyAllWindows()


# 从视频文件获取视频流并处理
def process_video():
    # 选择视频文件
    video_path = filedialog.askopenfilename(filetypes=[("Video Files", "*.mp4;*.avi")])

    if not video_path:
        print("视频文件路径无效")
        return

    cap = cv2.VideoCapture(video_path)

    if not cap.isOpened():
        print("无法打开视频文件")
        return

    while True:
        ret, frame = cap.read()
        if not ret:
            break

        # 如果视频本身就是单通道，转成 3 通道；如果是 3 通道，直接用
        if len(frame.shape) == 2:
            frame = cv2.cvtColor(frame, cv2.COLOR_GRAY2BGR)
        #废弃frame = cv2.cvtColor(frame, cv2.COLOR_BGR2GRAY)
        frame = apply_orientation(frame)
        #下一行去看process.py
        frame_final = process(frame.copy(), DEBUG_MODE)
        cv2.imshow("Eye Tracker", frame_final)

        if DEBUG_MODE >= 1:
            gl_image = get_gl_image()
            if gl_image.shape[:2] != frame_final.shape[:2]:  # 窗口尺寸与画面不一致时对齐
                gl_image = cv2.resize(gl_image, (frame_final.shape[1], frame_final.shape[0]))
            if pp.LAST_PUPIL_CENTER is not None:  # 把 GL 球平移到实际瞳孔位置（两球对齐）
                h_, w_ = frame_final.shape[:2]
                dx = int(pp.LAST_PUPIL_CENTER[0] - w_ / 2)
                dy = int(pp.LAST_PUPIL_CENTER[1] - h_ / 2)
                gl_image = cv2.warpAffine(gl_image, np.float32([[1, 0, dx], [0, 1, dy]]), (w_, h_))
            blended = cv2.addWeighted(frame_final, 0.6, gl_image, 0.4, 0)
            cv2.imshow("Eye Tracker + GL Sphere", blended)

        key = cv2.waitKey(1) & 0xFF
        if key == ord('q'):
            break
        elif key == ord(' '):
            cv2.waitKey(0)
        elif key == 13:
            cv2.imwrite("capture.jpg", frame)

    cap.release()
    cv2.destroyAllWindows()


# 检查编号从0到max_cams-1中哪些摄像头可用，返回可用摄像头列表
def detect_cameras(max_cams=5):
    available_cameras = []
    for i in range(max_cams):
        # 改用 MSMF 后端
        cap = cv2.VideoCapture(i, cv2.CAP_MSMF) 
        #cap = cv2.VideoCapture(i, cv2.CAP_DSHOW) # 尝试打开编号为i的摄像头
        if cap.isOpened(): # 如果摄像头成功打开，则认为该摄像头可用
            available_cameras.append(i)
            cap.release() # 释放摄像头资源
    return available_cameras


# 选择相机和视频的GUI界面
def selection_gui():
    global selected_camera
    cameras = detect_cameras() # 获取可用的摄像头列表

    # 创建tkinter窗口
    root = tk.Tk()
    root.title("选择输入源")
    root.geometry("400x400") # 设置初始大小为宽400 x 高400
    root.minsize(300, 300)   # 限制最小不能被拉伸到这个尺寸以下
    tk.Label(root, text="眼动追踪", font=("Arial", 12, "bold")).pack(pady=10)
    tk.Label(root, text="选择摄像头:").pack(pady=5)

    # 选择摄像头的下拉框，并将用户选择的摄像头保存在全局的selected_camera变量中
    selected_camera = tk.StringVar()
    selected_camera.set(str(cameras[0]) if cameras else "未找到摄像头")

    camera_dropdown = ttk.Combobox(root, textvariable=selected_camera, values=[str(cam) for cam in cameras])
    camera_dropdown.pack(pady=5)

    # 用户选择摄像时，执行process_camera函数
    #已调整字体tk.Button(root, text="开始摄像", command=lambda: [root.destroy(), process_camera()]).pack(pady=5)
    # 用户选择视频时，执行process_video函数
    #已调整字体tk.Button(root, text="浏览视频", command=lambda: [root.destroy(), process_video()]).pack(pady=5)
    tk.Button(root, text="开始摄像", font=("Microsoft YaHei", 10), command=lambda: [root.destroy(), process_camera()]).pack(pady=5)
    tk.Button(root, text="浏览视频", font=("Microsoft YaHei", 10), command=lambda: [root.destroy(), process_video()]).pack(pady=5)
    # 如果调试模式为1或2，启动OpenGL窗口
    if DEBUG_MODE >= 1:
        start_gl_window() 

    # 运行tkinter窗口主循环
    root.mainloop()


def probe_camera(cam_index):
    """打印指定摄像头的实际协商参数与实测帧率，用于确认模组工作模式。"""
    cap = open_camera(cam_index)
    if cap is None:
        print(f"摄像头 {cam_index} 打开失败")
        return
    for _ in range(5):
        cap.read()
    actual = camera_actual(cap)
    fps = measure_fps(cap, frames=36)
    ret, frame = cap.read()
    shape = frame.shape if ret else None
    print(f"probe cam {cam_index}: requested={Config.CAM_WIDTH}x{Config.CAM_HEIGHT}@{Config.CAM_FPS} "
          f"{Config.CAM_FOURCC} | actual={actual} | measured_fps={fps:.1f} | frame_shape={shape}")
    cap.release()


if __name__ == "__main__":
    import argparse
    ap = argparse.ArgumentParser(description="眼动追踪（视线方向 UDP → Unity:9751）")
    ap.add_argument("--cam", type=int, help="摄像头编号；提供后跳过选择界面直接开始")
    ap.add_argument("--headless", action="store_true", help="无窗口模式：只处理图像并 UDP 发送，供 Unity 自动拉起")
    ap.add_argument("--probe", action="store_true", help="只打印摄像头实际协商参数/实测帧率后退出")
    args = ap.parse_args()
    if args.probe and args.cam is not None:
        probe_camera(args.cam)
    elif args.cam is not None:
        run_camera(args.cam, headless=args.headless)
    else:
        selection_gui()
