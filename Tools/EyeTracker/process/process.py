import cv2
import json
import socket
import time
import numpy as np
from process.visualize import to_bgr
from process.gaze import compute_gaze
from process.glint import find_glint
from process.gl_sphere import update_sphere_rotation
from process.config import Config
from process.test import test_landing_point
# 用于保存上一帧的瞳孔中心坐标
LAST_PUPIL_CENTER = None
# 用于保存上一帧估计的眼球模型中心（图像坐标）
LAST_EYE_CENTER = None
# 用于保存上一帧的椭圆参数（可选，如果跳变严重时想保持上一帧画面）
LAST_ELLIPSE = None
# 动态 ROI：瞳孔连续丢失多少帧后，回退到默认大 ROI 重新全局搜索
LAST_ROI_MISS = 0
ROI_MISS_RESET = 15
# 默认 ROI（按方向校正后的图像坐标，横屏 480x640）：[高起点:高终点, 宽起点:宽终点]
# 眼球位于画面上半部居中，搜索区放宽到近全幅（动态 ROI 锁定后自动收窄跟随）
DEFAULT_ROI = (20, 460, 20, 620)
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


def local_contrast(gray, contour, bbox):
    """轮廓内部与外圈邻域的亮度差：真瞳孔外圈是较亮的虹膜，背景暗斑外圈也暗。"""
    x, y, bw, bh = bbox
    pad = max(6, int(0.30 * max(bw, bh)))
    h, w = gray.shape
    x0 = max(0, x - pad); y0 = max(0, y - pad)
    x1 = min(w, x + bw + pad); y1 = min(h, y + bh + pad)
    patch = gray[y0:y1, x0:x1]
    m = np.zeros(patch.shape, np.uint8)
    cv2.drawContours(m, [contour - np.array([[[x0, y0]]], dtype=np.int32)], -1, 255, -1)
    if m.sum() == 0 or (m == 0).sum() == 0:
        return 0.0
    return float(patch[m == 0].mean()) - float(patch[m > 0].mean())


def find_pupil_contour(gray, roi, prev_center=None):
    """多阈值搜索 + 凸包/局部对比度评分，定位抗虚焦/小瞳孔的瞳孔轮廓。

    单阈值在虚焦时会把瞳孔和虹膜/眼睑阴影粘连、在反光(glint)压到瞳孔边缘时
    又会被啃出一个缺口。这里对 35~105 的多个阈值分别提取暗区（先开运算去噪，
    再闭运算填平 glint 缺口），再用凸包圆形度/填充度/局部对比度/面积/与上一帧
    的距离综合打分选出最像瞳孔的候选。
    """
    # 轻量反锐化，补偿虚焦导致的边缘变软
    sharp = cv2.addWeighted(gray, 1.5, cv2.GaussianBlur(gray, (0, 0), 2.0), -0.5, 0)
    h, w = gray.shape
    mask = np.zeros((h, w), np.uint8)
    r0, r1, c0, c1 = roi
    mask[r0:r1, c0:c1] = 255
    k_open = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (3, 3))
    k_close = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (11, 11))
    best = None
    for thresh in range(35, 106, 10):
        dark = (sharp < thresh).astype(np.uint8) * 255
        dark = cv2.bitwise_and(dark, mask)
        dark = cv2.morphologyEx(dark, cv2.MORPH_OPEN, k_open)
        dark = cv2.morphologyEx(dark, cv2.MORPH_CLOSE, k_close)
        contours, _ = cv2.findContours(dark, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
        for c in contours:
            area = cv2.contourArea(c)
            if area < 150 or area > 12000:  # 面积下限放宽到小瞳孔；上限排除大片眼睑阴影
                continue
            x, y, bw, bh = cv2.boundingRect(c)
            if bw == 0 or bh == 0:
                continue
            # 贴着 ROI/画面边界的暗区是背景或遮挡物，不是瞳孔（瞳孔被边界截断也无法拟合）
            if x <= c0 + 2 or y <= r0 + 2 or x + bw >= c1 - 2 or y + bh >= r1 - 2:
                continue
            aspect = max(bw / bh, bh / bw)
            if aspect > 2.0:
                continue
            # 用凸包评估形状：glint 缺口/毛刺不会把圆度拉低
            hull = cv2.convexHull(c)
            hull_area = cv2.contourArea(hull)
            hull_perimeter = cv2.arcLength(hull, True)
            if hull_perimeter <= 0:
                continue
            hull_circularity = 4 * np.pi * hull_area / (hull_perimeter ** 2)
            hull_fill = hull_area / (bw * bh)
            if hull_circularity < 0.60 or hull_fill < 0.55:
                continue
            m = cv2.moments(c)
            if m["m00"] == 0:
                continue
            cx, cy = m["m10"] / m["m00"], m["m01"] / m["m00"]
            if not (c0 <= cx <= c1 and r0 <= cy <= r1):
                continue
            contrast = local_contrast(sharp, c, (x, y, bw, bh))
            score = (1.2 * hull_circularity + 0.8 * hull_fill
                     - 0.00002 * area + 0.02 * min(max(contrast, 0.0), 80.0))
            if prev_center is not None:
                dist = np.hypot(cx - prev_center[0], cy - prev_center[1])
                score += 0.6 * max(0.0, 1.0 - dist / 200.0)  # 适度优先上一帧附近，避免锁死在误检上
            else:
                score += min(area, 2500) / 2500.0 * 0.15
            if best is None or score > best[0]:
                best = (score, c)
    return best[1] if best is not None else None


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
    global LAST_PUPIL_CENTER, LAST_ELLIPSE, LAST_ROI_MISS, LAST_EYE_CENTER
    if frame is None:
        raise FileNotFoundError("找不到 capture_test.jpg，请确认路径")
    # 将图像灰度化
    gray = cv2.cvtColor(frame, cv2.COLOR_BGR2GRAY)
    #调试print("彩色图尺寸：", frame.shape)
    #调试print("灰度图尺寸：", gray.shape)
    # 多阈值暗区分割 + 凸包评分找瞳孔（抗虚焦、小瞳孔、glint 缺口）
    # 动态 ROI：优先围绕上一帧瞳孔位置的小窗口搜索（抗手持眼镜的抖动/移动），
    # 瞳孔连续丢失 ROI_MISS_RESET 帧后回退到默认大 ROI 重新全局搜索
    h, w = gray.shape
    if LAST_PUPIL_CENTER is not None and LAST_ROI_MISS < ROI_MISS_RESET:
        pcx, pcy = LAST_PUPIL_CENTER
        r0 = max(0, int(pcy) - ROI_SEARCH_HALF_H); r1 = min(h, int(pcy) + ROI_SEARCH_HALF_H)
        c0 = max(0, int(pcx) - ROI_SEARCH_HALF_W); c1 = min(w, int(pcx) + ROI_SEARCH_HALF_W)
    else:
        r0, r1, c0, c1 = DEFAULT_ROI
    pupil_contour = find_pupil_contour(gray, (r0, r1, c0, c1), LAST_PUPIL_CENTER)

    if pupil_contour is None:
        LAST_ROI_MISS += 1
        if LAST_ROI_MISS >= ROI_MISS_RESET:
            LAST_PUPIL_CENTER = None  # 下一帧回退到默认大 ROI 全局搜索
            LAST_ROI_MISS = 0
        return to_bgr(frame)
    LAST_ROI_MISS = 0

    # TODO 拟合椭圆（分割阶段已用闭运算填平轮廓，直接对轮廓拟合最稳）
    ellipse = None
    if len(pupil_contour) >= 5:
        try:
            ellipse = cv2.fitEllipse(pupil_contour)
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
        print("瞳孔轮廓点不足 5 个，无法拟合。")
        return to_bgr(frame)
    glint = None
    if debug_mode >= 1:
        # 标定特征：优先 glint 向量（瞳孔中心-glint，对手持抖动不敏感），检测不到回退几何方向
        glint = find_glint(gray, ellipse[0][0], ellipse[0][1], ellipse[1])
        # 眼球模型中心：优先 glint（眼镜/相机相对眼球平移时它跟着动），
        # 其次上一帧中心，否则回退画面中心。
        if glint is not None:
            model_center = (glint[0], glint[1])
        elif LAST_EYE_CENTER is not None:
            model_center = LAST_EYE_CENTER
        else:
            model_center = (frame.shape[1] // 2, frame.shape[0] // 2)
        model = (model_center, Config.R)
        gaze = compute_gaze(ellipse[0][0], ellipse[0][1], model)
        if gaze is None:
            # 瞳孔落在模型球投影外（眼球不在画面中心时可能发生）：把球心移到瞳孔处，
            # 等价于正视方向，保证后续帧仍能输出数据而不是整帧丢弃
            model = ((ellipse[0][0], ellipse[0][1]), Config.R)
            gaze = compute_gaze(ellipse[0][0], ellipse[0][1], model)
        LAST_EYE_CENTER = model[0]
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