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
# 以下 ROI 参数用相对画面宽高的比例表示，320x240 / 640x480 通用
# 默认 ROI 基本覆盖全幅；动态搜索窗围绕上一帧瞳孔中心
DEFAULT_ROI_FRAC = (20 / 480.0, 460 / 480.0, 20 / 640.0, 620 / 640.0)
ROI_SEARCH_HALF_H_FRAC = 160 / 480.0
ROI_SEARCH_HALF_W_FRAC = 210 / 640.0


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


def find_pupil_contour(gray, roi, prev_center=None, scale=1.0):
    """多阈值搜索 + 凸包/局部对比度评分，定位抗虚焦/小瞳孔的瞳孔轮廓。

    单阈值在虚焦时会把瞳孔和虹膜/眼睑阴影粘连、在反光(glint)压到瞳孔边缘时
    又会被啃出一个缺口。这里对 35~105 的多个阈值分别提取暗区（先开运算去噪，
    再闭运算填平 glint 缺口），再用凸包圆形度/填充度/局部对比度/面积/与上一帧
    的距离综合打分选出最像瞳孔的候选。
    """
    # 轻量反锐化，补偿虚焦导致的边缘变软
    sharp = cv2.addWeighted(gray, 1.5, cv2.GaussianBlur(gray, (0, 0), max(1.0, 2.0 * scale)), -0.5, 0)
    h, w = gray.shape
    mask = np.zeros((h, w), np.uint8)
    r0, r1, c0, c1 = roi
    mask[r0:r1, c0:c1] = 255
    ks = max(1, int(round(11 * scale)) | 1)  # 320x240 下用 5x5，640x480 下用 11x11
    k_open = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (3, 3))
    k_close = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (ks, ks))
    min_area = max(20.0, 150.0 * scale * scale)
    max_area = max(400.0, 12000.0 * scale * scale)
    best = None
    for thresh in range(35, 106, 10):
        dark = (sharp < thresh).astype(np.uint8) * 255
        dark = cv2.bitwise_and(dark, mask)
        dark = cv2.morphologyEx(dark, cv2.MORPH_OPEN, k_open)
        dark = cv2.morphologyEx(dark, cv2.MORPH_CLOSE, k_close)
        contours, _ = cv2.findContours(dark, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
        for c in contours:
            area = cv2.contourArea(c)
            if area < min_area or area > max_area:  # 面积按分辨率平方缩放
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
# UDP 无连接、开销极低；任何网络异常都不影响眼动主流程。
_GAZE_UDP = None
_GAZE_SENT = 0
_GAZE_SEQ = 0
_LAST_LOST_SENT = 0.0


def _udp_send(payload):
    global _GAZE_UDP
    try:
        if _GAZE_UDP is None:
            _GAZE_UDP = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
            print(f"UDP 通道已开启: 视线数据 -> {Config.GAZE_UDP_TARGET[0]}:{Config.GAZE_UDP_TARGET[1]}")
        _GAZE_UDP.sendto(json.dumps(payload).encode("ascii"), Config.GAZE_UDP_TARGET)
        return True
    except Exception as e:
        if _GAZE_SENT == 0:
            print("UDP 发送失败(不影响眼动主流程):", e)
        return False


def send_gaze_udp(gaze_dir, feature, glint_mode):
    """把视线数据实时发给 Unity（GazeTracker.cs 监听本机 9751 端口）。

    协议 v3 字段：
      gx/gy/gz        几何眼球模型的三维方向（兼容旧接收端）
      fx/fy           标定特征：glint 模式 = (瞳孔中心-glint 中点)/R，几何模式 = 方向 x/y 分量
      gm              特征来源：1=glint（对手持抖动不敏感，优先），0=几何回退
      f               1=有效跟踪；0=本帧瞳孔丢失（眨眼/遮挡），Unity 据此立即进入短暂保持
      seq             递增包序号，Unity 只对新包更新滤波，避免高刷新率下重复平滑
    任何网络异常都不影响眼动主流程。
    """
    global _GAZE_SENT, _GAZE_SEQ
    _GAZE_SEQ += 1
    payload = {
        "gx": float(gaze_dir[0]), "gy": float(gaze_dir[1]), "gz": float(gaze_dir[2]),
        "fx": float(feature[0]), "fy": float(feature[1]),
        "gm": int(glint_mode), "f": 1, "seq": _GAZE_SEQ, "ts": time.time()}
    if _udp_send(payload):
        _GAZE_SENT += 1
        if _GAZE_SENT % 120 == 1:  # ~1~4 秒打印一次，确认链路活着
            print(f"UDP->Unity 已发 {_GAZE_SENT} 包, 特征 gm={glint_mode} "
                  f"fx={feature[0]:+.3f} fy={feature[1]:+.3f}")


def send_lost_udp():
    """瞳孔丢失时主动通知 Unity（限频约 30Hz），避免等 staleSeconds 才发现眨眼。"""
    global _GAZE_SEQ, _LAST_LOST_SENT
    now = time.time()
    if now - _LAST_LOST_SENT < 0.03:
        return
    _LAST_LOST_SENT = now
    _GAZE_SEQ += 1
    _udp_send({"gx": 0.0, "gy": 0.0, "gz": 1.0, "fx": 0.0, "fy": 0.0,
               "gm": 0, "f": 0, "seq": _GAZE_SEQ, "ts": now})

def process(frame, debug_mode, draw_preview=False):
    #用于过滤的变量
    global LAST_PUPIL_CENTER, LAST_ELLIPSE, LAST_ROI_MISS, LAST_EYE_CENTER
    if frame is None:
        raise FileNotFoundError("找不到 capture_test.jpg，请确认路径")
    gray = cv2.cvtColor(frame, cv2.COLOR_BGR2GRAY)
    h, w = gray.shape
    scale = h / float(Config.BASE_H)  # 320x240 -> 0.5；参数随实际分辨率缩放
    r_eye = Config.R * scale
    def out():
        # 调试模式0不做任何绘制；headless 用 debug=1（只算不画可直接改这里）
        return to_bgr(frame) if debug_mode >= 1 else frame

    # 动态 ROI：优先围绕上一帧瞳孔位置的小窗口搜索（抗手持眼镜的抖动/移动），
    # 瞳孔连续丢失 ROI_MISS_RESET 帧后回退到默认大 ROI 重新全局搜索
    if LAST_PUPIL_CENTER is not None and LAST_ROI_MISS < ROI_MISS_RESET:
        pcx, pcy = LAST_PUPIL_CENTER
        half_h = ROI_SEARCH_HALF_H_FRAC * h
        half_w = ROI_SEARCH_HALF_W_FRAC * w
        r0 = max(0, int(pcy - half_h)); r1 = min(h, int(pcy + half_h))
        c0 = max(0, int(pcx - half_w)); c1 = min(w, int(pcx + half_w))
    else:
        r0 = int(DEFAULT_ROI_FRAC[0] * h); r1 = min(h, int(DEFAULT_ROI_FRAC[1] * h))
        c0 = int(DEFAULT_ROI_FRAC[2] * w); c1 = min(w, int(DEFAULT_ROI_FRAC[3] * w))
    if r1 - r0 < 16 or c1 - c0 < 16:  # 异常分辨率兜底为全幅
        r0, r1, c0, c1 = 0, h, 0, w
    pupil_contour = find_pupil_contour(gray, (r0, r1, c0, c1), LAST_PUPIL_CENTER, scale)

    if pupil_contour is None:
        LAST_ROI_MISS += 1
        if LAST_ROI_MISS >= ROI_MISS_RESET:
            LAST_PUPIL_CENTER = None  # 下一帧回退到默认大 ROI 全局搜索
            LAST_ROI_MISS = 0
        send_lost_udp()  # 主动告知 Unity：本帧瞳孔丢失（眨眼/遮挡），不要等超时
        return out()
    LAST_ROI_MISS = 0

    ellipse = None
    if len(pupil_contour) >= 5:
        try:
            ellipse = cv2.fitEllipse(pupil_contour)
            (cx, cy), (axis1, axis2), angle = ellipse
            major_axis = max(axis1, axis2)
            minor_axis = min(axis1, axis2)
            if minor_axis < 1e-5:
                send_lost_udp()
                return out()
            axis_ratio = major_axis / minor_axis
            #设定阈值：如果长短轴比例大于 2.9，说明太扁（或者太细），直接视为误检
            if axis_ratio > 2.9:
                if LAST_ELLIPSE is not None:
                    ellipse = LAST_ELLIPSE
                else:
                    send_lost_udp()
                    return out()

            # 防抖过滤：单帧移动距离过大视为误检，沿用上一帧椭圆
            current_center = ellipse[0]
            if LAST_PUPIL_CENTER is not None:
                dist = np.linalg.norm(np.array(current_center) - np.array(LAST_PUPIL_CENTER))
                if dist > 200 * scale:
                    if LAST_ELLIPSE is not None:
                        ellipse = LAST_ELLIPSE
                else:
                    LAST_PUPIL_CENTER = current_center
                    LAST_ELLIPSE = ellipse
            else:
                LAST_PUPIL_CENTER = current_center
                LAST_ELLIPSE = ellipse
        except Exception:
            send_lost_udp()
            return out()
    else:
        send_lost_udp()
        return out()

    # 标定特征：优先 glint 向量（瞳孔中心-glint 中点，对手持抖动不敏感），
    # 检测不到 glint 时回退几何方向；算法处理不再受 debug_mode 控制。
    glint = find_glint(gray, ellipse[0][0], ellipse[0][1], ellipse[1], scale=scale)
    # 眼球模型中心：优先 glint（眼镜/相机相对眼球平移时它跟着动），
    # 其次上一帧中心，否则回退画面中心。
    if glint is not None:
        model_center = (glint[0], glint[1])
    elif LAST_EYE_CENTER is not None:
        model_center = LAST_EYE_CENTER
    else:
        model_center = (w // 2, h // 2)
    model = (model_center, r_eye)
    gaze = compute_gaze(ellipse[0][0], ellipse[0][1], model)
    if gaze is None:
        # 瞳孔落在模型球投影外：把球心移到瞳孔处，保证后续帧仍能输出
        model = ((ellipse[0][0], ellipse[0][1]), r_eye)
        gaze = compute_gaze(ellipse[0][0], ellipse[0][1], model)
    LAST_EYE_CENTER = model[0]

    feature = None
    glint_mode = 0
    if glint is not None:
        feature = ((ellipse[0][0] - glint[0]) / r_eye, (ellipse[0][1] - glint[1]) / r_eye)
        glint_mode = 1
    elif gaze is not None:
        feature = (gaze[1][0], gaze[1][1])
        glint_mode = 0

    if gaze is not None and feature is not None:
        if debug_mode >= 1:
            update_sphere_rotation(gaze[0][0], gaze[0][1])
        send_gaze_udp(gaze[1], feature, glint_mode)
        if debug_mode >= 2:
            test_landing_point(gaze[1])
        if debug_mode <= 0 and not draw_preview:
            return frame
    elif debug_mode <= 0:
        send_lost_udp()
        return frame

    # 蓝圈以 glint 为眼球中心基准（红线 = 瞳孔远离 glint 的方向, 与 glint 特征一致）；
    # 无 glint 时退回画面中心假设
    circle = ((glint[0], glint[1]), r_eye) if glint is not None else (model_center, r_eye)
    if draw_preview and debug_mode == 0:
        # Use the actual fitted pupil and reflection point from this frame.
        preview = frame.copy()
        cv2.ellipse(preview, ellipse, (95, 235, 115), 2, cv2.LINE_AA)
        pupil = tuple(int(round(v)) for v in ellipse[0])
        cv2.circle(preview, pupil, 3, (65, 65, 255), -1, cv2.LINE_AA)
        if glint is not None:
            cv2.circle(preview, tuple(int(round(v)) for v in glint[:2]), 4, (30, 225, 255), 1, cv2.LINE_AA)
        return preview
    return to_bgr(frame, ellipse=ellipse, circle=circle) if debug_mode >= 1 else frame
