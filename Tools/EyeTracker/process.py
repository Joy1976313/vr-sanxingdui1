import cv2
import json
import socket
import time
import numpy as np
from process.visualize import to_bgr
from process.contours import filter_contours, filter_contour_points
from process.gaze import compute_gaze
from process.glint import find_glint
from process.gl_sphere import update_sphere_rotation
from process.config import Config
from process.test import test_landing_point
# 用于保存上一帧的瞳孔中心坐标
LAST_PUPIL_CENTER = None
# 用于保存上一帧的椭圆参数（可选，如果跳变严重时想保持上一帧画面）
LAST_ELLIPSE = None
# 动态 ROI：瞳孔连续丢失多少帧后，回退到默认大 ROI 重新全局搜索
LAST_ROI_MISS = 0
ROI_MISS_RESET = 15
# 默认 ROI（按方向校正后的图像坐标）：[高起点:高终点, 宽起点:宽终点]
# 摄像头新机位下眼球偏画面左上, 故默认搜索区放宽到近全幅（动态 ROI 锁定后自动收窄跟随）
DEFAULT_ROI = (40, 600, 40, 440)
# 动态搜索窗（围绕上一帧瞳孔中心）的半径
ROI_SEARCH_HALF_H = 160
ROI_SEARCH_HALF_W = 210


def apply_orientation(frame):
    """按 Config.FRAME_TRANSFORMS 依次施加方向变换（适配摄像头安装方向）。"""
    for op in getattr(Config, "FRAME_TRANSFORMS", ()):
        if op == "rot90cw":
            frame = cv2.rotate(frame, cv2.ROTATE_90_CLOCKWISE)
        elif op == "rot90ccw":
            frame = cv2.rotate(frame, cv2.ROTATE_90_COUNTERCLOCKWISE)
        elif op == "rot180":
            frame = cv2.rotate(frame, cv2.ROTATE_180)
        elif op == "flip_h":
            frame = cv2.flip(frame, 1)
        elif op == "flip_v":
            frame = cv2.flip(frame, 0)
    return frame

# 把视线方向实时发给 Unity（GazeTracker.cs 监听本机 9751 端口）。
# UDP 无连接、开销极低；任何网络异常都不影响眼动主流程，瞳孔丢失时自然停发。
_GAZE_UDP = None
_GAZE_SENT = 0
def send_gaze_udp(gaze_dir, feature, glint_mode):
    """把视线数据实时发给 Unity（GazeTracker.cs 监听本机 9751 端口）。

    协议 v2 字段：
      gx/gy/gz        几何眼球模型的三维方向（兼容旧接收端）
      fx/fy           标定特征：glint 模式 = (瞳孔中心-glint)/R，几何模式 = 方向 x/y 分量
      gm              特征来源：1=glint（对手持抖动不敏感，优先），0=几何回退
      f               特征字段是否有效（Unity 据此决定标定采样）
    任何网络异常都不影响眼动主流程；瞳孔丢失时自然停发。
    """
    global _GAZE_UDP, _GAZE_SENT
    try:
        if _GAZE_UDP is None:
            _GAZE_UDP = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
            print(f"UDP 通道已开启: 视线数据 -> {Config.GAZE_UDP_TARGET[0]}:{Config.GAZE_UDP_TARGET[1]}")
        payload = json.dumps({
            "gx": float(gaze_dir[0]), "gy": float(gaze_dir[1]), "gz": float(gaze_dir[2]),
            "fx": float(feature[0]), "fy": float(feature[1]),
            "gm": int(glint_mode), "f": 1, "ts": time.time()})
        _GAZE_UDP.sendto(payload.encode("ascii"), Config.GAZE_UDP_TARGET)
        _GAZE_SENT += 1
        if _GAZE_SENT % 90 == 1:  # ~3 秒打印一次，确认链路活着
            print(f"UDP->Unity 已发 {_GAZE_SENT} 包, 特征 gm={glint_mode} "
                  f"fx={feature[0]:+.3f} fy={feature[1]:+.3f}")
    except Exception as e:
        if _GAZE_SENT == 0:
            print("UDP 发送失败(不影响眼动主流程):", e)

def process(frame, debug_mode):
    #用于过滤的变量
    global LAST_PUPIL_CENTER, LAST_ELLIPSE, LAST_ROI_MISS
    if frame is None:
        raise FileNotFoundError("找不到 capture_test.jpg，请确认路径")
    # 将图像灰度化
    gray = cv2.cvtColor(frame, cv2.COLOR_BGR2GRAY)
    #调试print("彩色图尺寸：", frame.shape)
    #调试print("灰度图尺寸：", gray.shape)
    # TODO 二值化图像
    thresh = 60
    _, frame_binary = cv2.threshold(gray, thresh, 255, cv2.THRESH_BINARY)

    # TODO 膨胀操作，去除噪点，选手自行调整膨胀核大小和迭代次数
    kernel = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (4, 4))
    frame_dilated = cv2.dilate(frame_binary, kernel, iterations=1)

    # TODO 获取图像中所有轮廓
    #先反转
    frame_for_contours = cv2.bitwise_not(frame_dilated)
    #加ROI掩膜
    # 动态 ROI：优先围绕上一帧瞳孔位置的小窗口搜索（抗手持眼镜的抖动/移动），
    # 瞳孔连续丢失 ROI_MISS_RESET 帧后回退到默认大 ROI 重新全局搜索
    h, w = frame_for_contours.shape
    mask = np.zeros_like(frame_for_contours)
    if LAST_PUPIL_CENTER is not None and LAST_ROI_MISS < ROI_MISS_RESET:
        pcx, pcy = LAST_PUPIL_CENTER
        r0 = max(0, int(pcy) - ROI_SEARCH_HALF_H); r1 = min(h, int(pcy) + ROI_SEARCH_HALF_H)
        c0 = max(0, int(pcx) - ROI_SEARCH_HALF_W); c1 = min(w, int(pcx) + ROI_SEARCH_HALF_W)
    else:
        r0, r1, c0, c1 = DEFAULT_ROI  # 在中心画一个白色矩形，白框内的保留，白框外的全黑
    mask[r0:r1, c0:c1] = 255
    frame_for_contours = cv2.bitwise_and(frame_for_contours, mask)
    #然后再找轮廓
    contours, _ = cv2.findContours(frame_for_contours, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
    #调试print(f"共检测到{len(contours)}个轮廓")
    for i, c in enumerate(contours):
        area = cv2.contourArea(c)
        perimeter = cv2.arcLength(c, True)
        # 圆形度：越接近 1 越圆，瞳孔通常比较圆
        circularity = 4 * np.pi * area / (perimeter ** 2) if perimeter > 0 else 0
        x, y, w, h = cv2.boundingRect(c)
        aspect = w / h if h > 0 else 0  # 长宽比，接近 1 说明接近正方形/圆形
        #调试print(f"轮廓{i}: 面积={area:.1f}, 周长={perimeter:.1f}, "
        #    f"圆形度={circularity:.2f}, 长宽比={aspect:.2f}, 外接框=({x},{y},{w},{h})")

    # TODO 通过面积与宽高比筛选出瞳孔轮廓，选手自行调整面积的上下限，以及宽高比上限
    pupil_contour = filter_contours(
        contours,
        #注意观察大眼睛能不能检测到
        min_area=500,      
        max_area=7000,     
        max_ratio=2.5,
    )
    if pupil_contour is not None:
        #调试print(f"瞳孔轮廓上共{len(pupil_contour)}个点")
        pass
    else:
        #调试print("未找到符合条件的瞳孔轮廓。")
        pass

    if pupil_contour is None:
        LAST_ROI_MISS += 1
        if LAST_ROI_MISS >= ROI_MISS_RESET:
            LAST_PUPIL_CENTER = None  # 下一帧回退到默认大 ROI 全局搜索
            LAST_ROI_MISS = 0
        return to_bgr(frame)
    LAST_ROI_MISS = 0
    # print(get_area_and_ratioWH(pupil_contour))
     
    # TODO 通过检测角度过滤掉非椭圆上的点，选手自行调整选点的间隔、角度的下限以及最少点数
    # 注意这里的gap_frac与间隔的倒数成正比，如gap_frac=9时表示gap=轮廓点总数//9+1，对应的是360/9=40度的角度间隔
    filtered_pupil_contour = filter_contour_points(
        pupil_contour,
        gap_frac=5,
        angle_thresh=30,
        min_point=6
    )

    if filtered_pupil_contour is not None:
        #调试print(f"过滤完还剩{len(filtered_pupil_contour)}个点")
        pass
    else:
        #调试print("过滤后点数太少，无法形成有效轮廓。")
        pass

    if filtered_pupil_contour is None:
        return to_bgr(frame)
    # print(len(filtered_pupil_contour))

    # TODO 拟合椭圆
    ellipse = None
    if filtered_pupil_contour is not None and len(filtered_pupil_contour) >= 5:
        try:
            ellipse = cv2.fitEllipse(filtered_pupil_contour)
            #调试print("椭圆参数（中心点坐标，长短轴长，旋转角度）：")
            #调试print(ellipse)

            #新增：形状过滤逻辑开始
            (cx, cy), (axis1, axis2), angle = ellipse
            major_axis = max(axis1, axis2)
            minor_axis = min(axis1, axis2)
            #避免除以 0 
            if minor_axis < 1e-5:
                return to_bgr(frame)
            axis_ratio = major_axis / minor_axis
            #设定阈值：如果长短轴比例大于 2.9，说明太扁（或者太细），直接视为误检
            if axis_ratio > 2.9: 
                print(f"过滤极扁椭圆: 比例 {axis_ratio:.2f}")
                #使用上一帧的结果
                if LAST_ELLIPSE is not None:
                    ellipse = LAST_ELLIPSE
                else:
                    return to_bgr(frame)
            #---形状过滤逻辑结束---

            #新增：防抖过滤逻辑开始
            current_center = ellipse[0] #当前椭圆中心 (x, y)
            if LAST_PUPIL_CENTER is not None:
                #计算当前中心和上一帧中心的距离
                dist = np.linalg.norm(np.array(current_center) - np.array(LAST_PUPIL_CENTER))
                # 如果单帧移动距离超过200像素（可以调），说明发生了跳变
                if dist > 200:
                    #视为误检，直接使用上一帧的椭圆参数
                    if LAST_ELLIPSE is not None:
                        ellipse = LAST_ELLIPSE
                        print("检测到跳变，使用上一帧的椭圆参数。")
                else:
                    # 移动距离正常，更新历史记录
                    LAST_PUPIL_CENTER = current_center
                    LAST_ELLIPSE = ellipse
            else:
                # 第一帧，直接记录
                LAST_PUPIL_CENTER = current_center
                LAST_ELLIPSE = ellipse
            #---防抖过滤逻辑结束---
        except Exception as e:
            #调试print("拟合椭圆失败:", e)
            pass
            return to_bgr(frame)
    else:
        print("过滤后的点不足 5 个，无法拟合。")
    glint = None
    if debug_mode >= 1:
        # 眼球模型中心 = 当前(方向校正后)画面的中心
        model = ((frame.shape[1] // 2, frame.shape[0] // 2), Config.R)
        gaze = compute_gaze(ellipse[0][0], ellipse[0][1], model)
        # 标定特征：优先 glint 向量（瞳孔中心-glint，对手持抖动不敏感），检测不到回退几何方向
        glint = find_glint(gray, ellipse[0][0], ellipse[0][1], ellipse[1])
        if glint is not None:
            feature = ((ellipse[0][0] - glint[0]) / Config.R, (ellipse[0][1] - glint[1]) / Config.R)
            glint_mode = 1
        elif gaze is not None:
            feature = (gaze[1][0], gaze[1][1])
            glint_mode = 0
        else:
            feature = None
            glint_mode = 0
        if gaze is not None:
            update_sphere_rotation(gaze[0][0], gaze[0][1])
            if feature is not None:
                send_gaze_udp(gaze[1], feature, glint_mode)
            # 当调试模式为2时，显示视线落点测试窗口
            if debug_mode >= 2:
                test_landing_point(gaze[1])

    # 蓝圈以 glint 为眼球中心基准（红线 = 瞳孔远离 glint 的方向, 与 glint 特征一致）；
    # 无 glint 时退回画面中心假设
    circle = ((glint[0], glint[1]), Config.R) if glint is not None else Config.EYEBALL_MODEL
    return to_bgr(frame, ellipse=ellipse, circle=circle)