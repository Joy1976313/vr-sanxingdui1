import cv2
import time
import numpy as np
import ctypes
ctypes.windll.shcore.SetProcessDpiAwareness(1)
import tkinter as tk
from tkinter import ttk, filedialog
from process.gl_sphere import start_gl_window, get_gl_image
from process.process import process, apply_orientation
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


def run_camera(cam_index, headless=False):
    """按编号打开摄像头并进入处理循环。
    headless=True（供 Unity 自动拉起）：不显示任何窗口，只跑算法并 UDP 发送视线方向。"""
    print(f"尝试打开摄像头: {cam_index}")
    cap = cv2.VideoCapture(cam_index, cv2.CAP_MSMF)
    if not cap.isOpened():
        print("无法打开摄像头")
        return
    debug = 1 if headless else DEBUG_MODE  # headless 下跳过落点测试窗口，保留视线计算与 UDP 发送
    print(f"摄像头 {cam_index} 已打开 | headless={headless} | debug_mode={debug}")
    while True:
        ret, frame = cap.read()
        if not ret:
            print("无法读取帧，可能摄像头已断开")
            break
        if len(frame.shape) == 2:
            frame = cv2.cvtColor(frame, cv2.COLOR_GRAY2BGR)
        frame = apply_orientation(frame)  # 摄像头安装方向校正（Config.FRAME_TRANSFORMS）
        frame_final = process(frame.copy(), debug)
        if headless:
            time.sleep(0.005)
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


if __name__ == "__main__":
    import argparse
    ap = argparse.ArgumentParser(description="眼动追踪（视线方向 UDP → Unity:9751）")
    ap.add_argument("--cam", type=int, help="摄像头编号；提供后跳过选择界面直接开始")
    ap.add_argument("--headless", action="store_true", help="无窗口模式：只处理图像并 UDP 发送，供 Unity 自动拉起")
    args = ap.parse_args()
    if args.cam is not None:
        run_camera(args.cam, headless=args.headless)
    else:
        selection_gui()
