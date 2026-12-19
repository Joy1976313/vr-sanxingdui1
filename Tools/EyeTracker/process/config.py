import numpy as np


# 假设有一个球心在原点、半径为radius的球体，在(0, 0, offset)点处有一光源
# 该函数用于求解球在z=0平面的投影半径
def radius_projected(radius, offset):
    return radius * offset / np.sqrt(offset**2 - radius**2)


# 以下各种参数的配置选手可以自行调整
class Config:
    # 算法基准分辨率：所有像素参数（ROI、R 等）都按这个分辨率写，
    # 实际处理时按实际帧高/480 自动缩放，因此 320x240@120fps 与 640x480 都适用。
    BASE_H = 480
    BASE_W = 640

    # 相机采集参数（GC0308 黑白红外 320x240@120fps 需 MJPG；640x480 只有 30fps）
    CAM_WIDTH = 320
    CAM_HEIGHT = 240
    CAM_FPS = 120
    CAM_FOURCC = "MJPG"
    CAM_MANUAL_EXPOSURE = False   # True 时用 CAM_EXPOSURE/CAM_GAIN 固定曝光（需按环境调）
    CAM_AUTO_EXPOSURE = 0.25      # MSMF: 0.25 = 手动曝光
    CAM_EXPOSURE = -5.0           # 约 1/32s 以下，按环境微调
    CAM_GAIN = 0.0

    # 相机所拍摄图像的尺寸（单位：像素）
    # 该图像在OpenGL的世界坐标系下对应一块“屏幕”
    H = 480
    W = 640
    WH_RATIO = W / H # 宽高比

    # 眼球到相机的距离（单位为眼球半径）。按实测眼球投影半径约 118px 反推：
    # R = H / (2*tan(FOV/2)*sqrt(offset^2-1)) = 579.4/sqrt(offset^2-1)
    # offset=3 -> R=205px（偏大近一倍）；offset=5 -> R=118px（与画面实际眼球大小相符）
    CAMERA_OFFSET = 5.0 # 眼球到相机的距离（以下若无特别说明均处于OpenGL的世界坐标系下）
    FOV_ANGLE_Y = 45.0 # 相机的垂直视野角度
    SCREEN_HEIGHT = CAMERA_OFFSET * 2 * np.tan(np.radians(FOV_ANGLE_Y / 2)) # 屏幕高度
    SCREEN_WIDTH = SCREEN_HEIGHT * WH_RATIO # 屏幕宽度
    PIXEL_WORLD_RATIO = H / SCREEN_HEIGHT # 单位像素与世界坐标下单位长度的比例

    EYEBALL_RADIUS = 1.0 # 眼球半径
    PUPIL_RADIUS = 0.17 # 眼球上瞳孔的半径（实测瞳孔半径约 20px / R≈118px ≈ 0.17）
    EYEBALL_RADIUS_PROJ = radius_projected(EYEBALL_RADIUS, CAMERA_OFFSET) # 眼球在z=0平面的投影半径
    R = EYEBALL_RADIUS_PROJ * PIXEL_WORLD_RATIO # 眼球在图像上显示的半径（单位：像素）

    # 图像中眼球模型=(中心点坐标, 半径)（单位：像素）
    EYEBALL_MODEL = ((W//2, H//2), R)

    # Unity 眼动数据接收端（UDP，本机）。对应 GazeTracker.cs 的 listenPort。
    GAZE_UDP_TARGET = ("127.0.0.1", 9751)

    # 摄像头安装方向校正（按顺序依次施加在原始帧上）。
    # 可选值: "rot90cw" / "rot90ccw" / "rot180" / "flip_h" / "flip_v"
    # 当前镜框安装位: 原始画面上下翻转后即为正向（横屏 640x480，与 Config.W/H 一致）。
    # 再换安装位置时只改这里，ROI 等下游参数按新方向同步。
    FRAME_TRANSFORMS = ("flip_v",)
