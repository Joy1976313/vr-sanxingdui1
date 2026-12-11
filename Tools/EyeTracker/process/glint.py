"""角膜反射点(glint)检测。

红外补光 LED 会在角膜上形成一个高亮小亮斑（Purkinje 反射）。
特征 = 瞳孔中心 - glint 中心：当相机与眼睛之间发生整体平移（手持眼镜的抖动/移动）时，
瞳孔和 glint 在画面里近似同步移动，两者的差向量近似不变——
这正是商用眼动仪采用该方案的原因，也是对"手持眼镜导致眼球偏离画面中心"的对症解。

检测不到 glint 时返回 None，上层（process.py）自动回退到几何方向特征（gm=0）。
"""
import cv2
import numpy as np


def find_glint(gray, pupil_cx, pupil_cy, pupil_axes, max_radius=90):
    """在瞳孔附近的小邻域内找最亮的小亮斑。

    参数:
        gray: 灰度图（与 process() 内一致，已经过 main.py 的上下翻转）
        pupil_cx, pupil_cy: 瞳孔中心（像素）
        pupil_axes: 拟合椭圆的 (axis1, axis2)，用于确定搜索半径
        max_radius: 搜索半径上限（像素）
    返回:
        (gx, gy) glint 质心像素坐标；找不到返回 None
    """
    major = max(pupil_axes[0], pupil_axes[1])
    radius = int(min(major * 1.6, max_radius)) + 8
    h, w = gray.shape[:2]
    x0 = max(0, int(pupil_cx) - radius)
    x1 = min(w, int(pupil_cx) + radius)
    y0 = max(0, int(pupil_cy) - radius)
    y1 = min(h, int(pupil_cy) + radius)
    if x1 - x0 < 8 or y1 - y0 < 8:
        return None
    roi = gray[y0:y1, x0:x1]

    # glint 是画面里最亮的小区域之一：阈值取 ROI 最高亮度的高比例，下限 200
    thr = max(200.0, float(roi.max()) * 0.85)
    bright = (roi >= thr).astype(np.uint8)
    contours, _ = cv2.findContours(bright, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)

    best = None
    for c in contours:
        area = cv2.contourArea(c)
        if area < 2 or area > 400:   # glint 是很小的亮斑；太大的是镜面反光大块
            continue
        m = cv2.moments(c)
        if m["m00"] == 0:
            continue
        bx = m["m10"] / m["m00"] + x0
        by = m["m01"] / m["m00"] + y0
        if np.hypot(bx - pupil_cx, by - pupil_cy) > radius:
            continue
        if best is None or area > best[0]:
            best = (area, bx, by)
    if best is None:
        return None
    return (best[1], best[2])
