"""角膜反射点(glint)检测。

红外补光 LED 会在角膜上形成一个高亮小亮斑（Purkinje 反射）。
特征 = 瞳孔中心 - glint 中心：当相机与眼睛之间发生整体平移（手持眼镜的抖动/移动）时，
瞳孔和 glint 在画面里近似同步移动，两者的差向量近似不变——
这正是商用眼动仪采用的方案，也是对"手持眼镜导致眼球偏离画面中心"的对症解。

本模组左右各有一颗红外 LED，会形成两个亮斑。这里**只跟踪其中一颗**：
优先延续上一帧选中的那颗（按亮度×距离加权），只有它消失时才切到另一颗。
不要取两点中点——两颗灯偶尔一闪一灭会让中点来回跳，标定落点会剧烈抖动。

检测不到 glint 时返回 None，上层（process.py）自动回退到几何方向特征（gm=0）。
"""
import cv2
import numpy as np

_LAST_GLINT = None  # 上一帧选中的 glint (x, y)，用于保持同一颗 LED 的连续性


def find_glint(gray, pupil_cx, pupil_cy, pupil_axes, max_radius=90, scale=1.0):
    """在瞳孔附近的小邻域内找最亮的小亮斑，并在左右两颗 LED 之间保持连续跟踪。

    参数:
        gray: 灰度图（与 process() 内一致）
        pupil_cx, pupil_cy: 瞳孔中心（像素）
        pupil_axes: 拟合椭圆的 (axis1, axis2)，用于确定搜索半径
        max_radius: 640x480 下的搜索半径上限（像素），按 scale 缩放
        scale: 实际帧高 / Config.BASE_H
    返回:
        (gx, gy) 当前跟踪的那颗 LED 的 glint 亚像素质心像素坐标；找不到返回 None
    """
    global _LAST_GLINT
    major = max(pupil_axes[0], pupil_axes[1])
    h, w = gray.shape[:2]
    # 搜索半径：瞳孔长轴的 1.6 倍、上限随分辨率缩放（320x240 约 50px，640x480 约 98px）
    radius = int(min(major * 1.6, max_radius * max(scale, 0.5))) + max(4, int(8 * scale))
    x0 = max(0, int(pupil_cx) - radius)
    x1 = min(w, int(pupil_cx) + radius)
    y0 = max(0, int(pupil_cy) - radius)
    y1 = min(h, int(pupil_cy) + radius)
    if x1 - x0 < 8 or y1 - y0 < 8:
        return None
    roi = gray[y0:y1, x0:x1]

    # glint 是画面里最亮的小区域之一：阈值取 ROI 最高亮度的高比例，下限 170。
    # 320x240 下亮斑可能只有 1~2 像素，必须用连通域“像素个数”而不是轮廓面积做筛选
    # （单像素轮廓的 cv2.contourArea 为 0，会被误过滤）。
    peak = float(roi.max())
    if peak < 150.0:
        return None
    thr = max(170.0, peak * 0.82)
    bright = (roi >= thr).astype(np.uint8)
    num, labels, stats, _ = cv2.connectedComponentsWithStats(bright, connectivity=8)

    min_pixels = 1.0
    # 亮斑面积上限随分辨率平方缩放：320x240 约 300px、640x480 约 1200px
    # （阈值化后的亮斑可能带一圈光晕，合并双 LED 时更大；再大的是镜片/镜框反光）
    max_pixels = max(250.0, 1200.0 * scale * scale)
    cands = []
    for i in range(1, num):
        pixels = float(stats[i, cv2.CC_STAT_AREA])
        if pixels < min_pixels or pixels > max_pixels:
            continue
        ys, xs = np.where(labels == i)
        if len(xs) == 0:
            continue
        weights = roi[ys, xs].astype(np.float64)
        wsum = weights.sum()
        # 亮度加权亚像素质心（对 1~2 像素亮斑也能给出稳定亚像素位置）
        bx = float((xs * weights).sum() / wsum) + x0
        by = float((ys * weights).sum() / wsum) + y0
        if np.hypot(bx - pupil_cx, by - pupil_cy) > radius:
            continue
        # 面积×平均亮度作为候选权重，优先真实亮斑而不是暗淡噪点
        weight = pixels * (wsum / pixels) / 255.0
        cands.append((weight, pixels, bx, by))
    if not cands:
        return None

    # 始终跟踪同一颗 LED：上一帧选中的 glint 若仍在附近，优先延续它（按亮度权重×距离代价）；
    # 只有它消失/被遮挡时才切到当前最亮的另一颗，避免帧间在左右两颗 LED 之间来回跳。
    cands.sort(key=lambda t: t[0], reverse=True)
    top_weight = cands[0][0]
    chosen = cands[0]
    if _LAST_GLINT is not None:
        lx, ly = _LAST_GLINT
        max_jump = max(40.0 * max(scale, 0.5), 12.0)  # 120fps 下同一 glint 单帧移动远小于此
        best_cost = None
        for cand in cands:
            weight, pixels, bx, by = cand
            if weight < 0.20 * top_weight:  # 太暗的噪点不参与延续
                continue
            dist = float(np.hypot(bx - lx, by - ly))
            if dist > max_jump:
                continue
            cost = dist / max(weight, 1e-6)
            if best_cost is None or cost < best_cost:
                best_cost = cost
                chosen = cand
    _LAST_GLINT = (chosen[2], chosen[3])
    return (chosen[2], chosen[3])
