"""快速诊断 glint（红外角膜反射）检测：抓若干帧，打印瞳孔/glint 命中率与亮度，并保存标注图。
用法: python check_glint.py [cam_index]
输出 glint_check.jpg：绿椭圆=瞳孔，蓝圈=检出的 glint 参考点，黄圈=搜索半径。
"""
import sys
import cv2
import numpy as np

from process.config import Config
from process.process import apply_orientation, find_pupil_contour, DEFAULT_ROI_FRAC
from process.glint import find_glint


def main(cam_index):
    cap = cv2.VideoCapture(cam_index, cv2.CAP_MSMF)
    if not cap.isOpened():
        print(f"cam {cam_index} 打开失败")
        return
    if Config.CAM_FOURCC:
        cap.set(cv2.CAP_PROP_FOURCC, cv2.VideoWriter_fourcc(*Config.CAM_FOURCC))
    cap.set(cv2.CAP_PROP_FRAME_WIDTH, Config.CAM_WIDTH)
    cap.set(cv2.CAP_PROP_FRAME_HEIGHT, Config.CAM_HEIGHT)
    cap.set(cv2.CAP_PROP_FPS, Config.CAM_FPS)
    actual_w = int(cap.get(cv2.CAP_PROP_FRAME_WIDTH))
    actual_h = int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))
    actual_fps = cap.get(cv2.CAP_PROP_FPS)
    fourcc = int(cap.get(cv2.CAP_PROP_FOURCC))
    fourcc_s = "".join(chr((fourcc >> 8 * i) & 0xFF) for i in range(4))
    print(f"cam {cam_index}: requested {Config.CAM_WIDTH}x{Config.CAM_HEIGHT}@{Config.CAM_FPS} {Config.CAM_FOURCC} "
          f"| actual {actual_w}x{actual_h}@{actual_fps:.1f} {fourcc_s}")
    for _ in range(8):
        cap.read()

    frames = 60
    pupil_ok = glint_ok = 0
    peaks, glints = [], []
    last_annot = None
    for _ in range(frames):
        ret, frame = cap.read()
        if not ret:
            break
        frame = apply_orientation(frame)
        if len(frame.shape) == 2:
            frame = cv2.cvtColor(frame, cv2.COLOR_GRAY2BGR)
        gray = cv2.cvtColor(frame, cv2.COLOR_BGR2GRAY)
        h, w = gray.shape
        scale = h / float(Config.BASE_H)
        r0 = int(DEFAULT_ROI_FRAC[0] * h); r1 = min(h, int(DEFAULT_ROI_FRAC[1] * h))
        c0 = int(DEFAULT_ROI_FRAC[2] * w); c1 = min(w, int(DEFAULT_ROI_FRAC[3] * w))
        contour = find_pupil_contour(gray, (r0, r1, c0, c1), None, scale)
        if contour is None or len(contour) < 5:
            continue
        pupil_ok += 1
        ellipse = cv2.fitEllipse(contour)
        cx, cy = ellipse[0]
        glint = find_glint(gray, cx, cy, ellipse[1], scale=scale)
        major = max(ellipse[1])
        radius = int(min(major * 1.6, 90 * max(scale, 0.5))) + max(4, int(8 * scale))
        x0 = max(0, int(cx) - radius); x1 = min(w, int(cx) + radius)
        y0 = max(0, int(cy) - radius); y1 = min(h, int(cy) + radius)
        peak = float(gray[y0:y1, x0:x1].max()) if x1 > x0 and y1 > y0 else 0.0
        peaks.append(peak)
        if glint is not None:
            glint_ok += 1
            glints.append((glint[0] - cx, glint[1] - cy))
        annot = cv2.cvtColor(gray, cv2.COLOR_GRAY2BGR)
        cv2.ellipse(annot, ellipse, (0, 255, 0), 1)
        cv2.circle(annot, (int(cx), int(cy)), radius, (0, 220, 255), 1)
        if glint is not None:
            cv2.circle(annot, (int(glint[0]), int(glint[1])), 4, (255, 128, 0), -1)
        cv2.putText(annot, f"pupil=({cx:.1f},{cy:.1f}) glint={'YES' if glint is not None else 'NO'} peak={peak:.0f}",
                    (4, 14), cv2.FONT_HERSHEY_SIMPLEX, 0.35, (255, 255, 255), 1)
        last_annot = annot

    cap.release()
    print(f"瞳孔命中 {pupil_ok}/{frames}, glint 命中 {glint_ok}/{frames}")
    if peaks:
        print(f"瞳孔周边亮度峰值: min={min(peaks):.0f} mean={np.mean(peaks):.1f} max={max(peaks):.0f}")
    if glints:
        g = np.array(glints)
        print(f"glint 相对瞳孔中心偏移: mean=({g[:,0].mean():.1f},{g[:,1].mean():.1f}) px, "
              f"std=({g[:,0].std():.1f},{g[:,1].std():.1f}) px")
    if last_annot is not None:
        cv2.imwrite("glint_check.jpg", last_annot)
        print("已保存标注图 glint_check.jpg（绿椭圆=瞳孔，蓝点=glint，黄圈=搜索范围）")
    else:
        print("没有检测到瞳孔：请对着眼睛、调好焦距/距离后再测")


if __name__ == "__main__":
    main(int(sys.argv[1]) if len(sys.argv) > 1 else 0)
