"""录制副屏（或指定显示器）画面到 MP4。

依赖现有 3DTracker 环境的 Pillow + OpenCV，不需要装 OBS/ffmpeg。
用法:
  python record_screen.py --list
  python record_screen.py                 # 默认录第 2 块屏幕(副屏)，15fps，最长不限，Ctrl+C 结束
  python record_screen.py --monitor 2 --fps 15 --out gaze_test.mp4 --duration 30
  python record_screen.py --monitor 2 --max-width 1920 --no-overlay
按 Ctrl+C 停止并正常收尾；--duration 秒数到点自动停止。
"""
import argparse
import ctypes
import ctypes.wintypes as wt
import os
import sys
import time

import cv2
import numpy as np
from PIL import ImageGrab


def set_dpi_aware():
    try:
        ctypes.windll.shcore.SetProcessDpiAwareness(2)  # PROCESS_PER_MONITOR_DPI_AWARE
    except Exception:
        try:
            ctypes.windll.user32.SetProcessDPIAware()
        except Exception:
            pass


def list_monitors():
    """返回 [(left, top, right, bottom), ...]，按 Windows 枚举顺序，第 1 个通常为主屏。"""
    set_dpi_aware()
    monitors = []
    user32 = ctypes.windll.user32
    MonitorEnumProc = ctypes.WINFUNCTYPE(
        ctypes.c_int, ctypes.c_void_p, ctypes.c_void_p, ctypes.POINTER(wt.RECT), ctypes.c_void_p)

    def _cb(hmonitor, hdc, lprect, lparam):
        r = lprect.contents
        monitors.append((int(r.left), int(r.top), int(r.right), int(r.bottom)))
        return 1

    user32.EnumDisplayMonitors(0, 0, MonitorEnumProc(_cb), 0)
    return monitors


def grab_bbox(bbox):
    """抓取指定 OS 物理像素区域。新 Pillow 支持直接 bbox；失败则退回全屏抓取后裁剪。"""
    try:
        return ImageGrab.grab(bbox=bbox)
    except Exception:
        mon = list_monitors()
        vx0 = min(m[0] for m in mon)
        vy0 = min(m[1] for m in mon)
        full = ImageGrab.grab(all_screens=True)
        x0, y0, x1, y1 = bbox
        return full.crop((x0 - vx0, y0 - vy0, x1 - vx0, y1 - vy0))


def main():
    ap = argparse.ArgumentParser(description="录制副屏/指定显示器画面到 MP4")
    ap.add_argument("--list", action="store_true", help="列出显示器后退出")
    ap.add_argument("--monitor", type=int, default=2, help="显示器编号（从 1 开始，默认 2=副屏）")
    ap.add_argument("--fps", type=float, default=15.0, help="目标帧率（屏幕抓取+编码，建议 10~20）")
    ap.add_argument("--out", default="second_screen.mp4", help="输出文件（.mp4；不支持时自动改 .avi）")
    ap.add_argument("--duration", type=float, default=0.0, help="录制秒数，0=不限（Ctrl+C 停止）")
    ap.add_argument("--max-width", type=int, default=1600, help="输出最大宽度，0=原始分辨率")
    ap.add_argument("--no-overlay", action="store_true", help="不叠加时间戳/帧号")
    args = ap.parse_args()

    monitors = list_monitors()
    if not monitors:
        print("未枚举到显示器")
        return
    if args.list:
        for i, (l, t, r, b) in enumerate(monitors, 1):
            print(f"[{i}] {r - l}x{b - t} @ ({l},{t})" + ("  (主屏)" if i == 1 else "  (副屏)" if i == 2 else ""))
        return
    if args.monitor < 1 or args.monitor > len(monitors):
        print(f"显示器编号 {args.monitor} 无效，当前共 {len(monitors)} 块：")
        for i, (l, t, r, b) in enumerate(monitors, 1):
            print(f"  [{i}] {r - l}x{b - t} @ ({l},{t})")
        return
    bbox = monitors[args.monitor - 1]
    src_w, src_h = bbox[2] - bbox[0], bbox[3] - bbox[1]
    scale = 1.0 if args.max_width <= 0 or src_w <= args.max_width else args.max_width / float(src_w)
    out_w, out_h = max(2, int(src_w * scale) // 2 * 2), max(2, int(src_h * scale) // 2 * 2)

    out = args.out
    fourcc = cv2.VideoWriter_fourcc(*"mp4v")
    writer = cv2.VideoWriter(out, fourcc, args.fps, (out_w, out_h))
    if not writer.isOpened():
        out = os.path.splitext(args.out)[0] + ".avi"
        writer = cv2.VideoWriter(out, cv2.VideoWriter_fourcc(*"MJPG"), args.fps, (out_w, out_h))
    if not writer.isOpened():
        print("无法创建视频文件，请检查输出路径/编码器")
        return

    print(f"录制显示器 {args.monitor}: {src_w}x{src_h} @ ({bbox[0]},{bbox[1]}) -> {out_w}x{out_h} @ {args.fps:g}fps")
    print(f"输出: {os.path.abspath(out)}  (Ctrl+C 结束)")
    t0 = time.perf_counter()
    n = 0
    period = 1.0 / max(args.fps, 1.0)
    next_t = t0
    own_count = 0  # 防止同目录同名输出被录进画面不影响功能
    try:
        while True:
            now = time.perf_counter()
            if args.duration > 0 and now - t0 >= args.duration:
                break
            im = grab_bbox(bbox).convert("RGB")
            # 把后续帧的睡眠放在抓屏前，尽量贴近目标帧率
            frame = cv2.cvtColor(np.asarray(im), cv2.COLOR_RGB2BGR)
            if (out_w, out_h) != (frame.shape[1], frame.shape[0]):
                frame = cv2.resize(frame, (out_w, out_h), interpolation=cv2.INTER_AREA)
            if not args.no_overlay:
                stamp = time.strftime("%H:%M:%S") + f".{int((time.time() % 1) * 1000):03d}"
                cv2.putText(frame, f"{stamp}  #{n}", (10, 26), cv2.FONT_HERSHEY_SIMPLEX, 0.65,
                            (0, 0, 0), 3, cv2.LINE_AA)
                cv2.putText(frame, f"{stamp}  #{n}", (10, 26), cv2.FONT_HERSHEY_SIMPLEX, 0.65,
                            (255, 255, 255), 1, cv2.LINE_AA)
            writer.write(frame)
            n += 1
            next_t += period
            sleep = next_t - time.perf_counter()
            if sleep > 0:
                time.sleep(sleep)
            else:
                next_t = time.perf_counter()  # 抓屏慢于目标帧率，不追帧，按实际速度录
    except KeyboardInterrupt:
        pass
    finally:
        writer.release()
        dt = max(1e-6, time.perf_counter() - t0)
        print(f"已停止：{n} 帧，{dt:.1f}s，实际 {n / dt:.1f} fps -> {os.path.abspath(out)}")


if __name__ == "__main__":
    main()
