import cv2
import numpy as np

# 窗口的尺寸（单位像素）
H = 1920
W = 2880

# 下面的参数需要根据你的设备的物理尺寸进行调整
# 像素与物理尺寸的比例（推荐在最大化窗口后测量并计算）
PIXEL_WORLD_RATIO = 96.64429

# 窗口的物理尺寸（单位：厘米）
WINDOW_HEIGHT = H / PIXEL_WORLD_RATIO # 18.39cm
WINDOW_WIDTH = W / PIXEL_WORLD_RATIO # 30.10cm
# 窗口距离眼睛的距离（单位：厘米）
WINDOW_OFFSET = 34.0

# 测试视线落点
def test_landing_point(gaze_dir):
    #gaze_dir: 归一化后的三维视线方向向量 (dx, dy, dz), 无返回值
    #防止除以 0（如果视线完全平行于屏幕，或者指向屏幕反面）
    if gaze_dir[2] <= 0.0001:
        return
    #射线交点参数
    t = WINDOW_OFFSET / gaze_dir[2]
    #交点相对于屏幕中心的物理坐标（厘米）
    X_cm = gaze_dir[0] * t
    Y_cm = gaze_dir[1] * t
    #将物理坐标映射到像素坐标
    #屏幕中心像素是 (W//2, H//2)
    #TODO 你需要自行完成这部分逻辑，计算出视线落点(x,y)，落点按照常规二维坐标系定义，左上角为原点，向下(???)为x正方向
    #此处向右为x正方向
    x = int(W // 2 + X_cm * PIXEL_WORLD_RATIO)
    y = int(H // 2 + Y_cm * PIXEL_WORLD_RATIO)
    #TODO 接下来，你需要创建一个与屏幕大小相当的窗口，并在窗口中显示视线落点
    canvas = np.zeros((H, W, 3), dtype=np.uint8)
    # 如果计算出的点落在了屏幕范围之内，画一个红色的实心圆
    if 0 <= x < W and 0 <= y < H:
        cv2.circle(canvas, (x, y), 20, (0, 0, 255), -1) 
    else:
        # 如果落点在屏幕外
        print(f"视线落点超出屏幕: x={x}, y={y}")
    cv2.imshow("Landing Point Test", canvas)
    cv2.waitKey(1)

# 通过python -m process.test运行test测试，最大化黑色窗口，然后用尺子测量它的尺寸
if __name__ == "__main__":
    cv2.namedWindow("Landing Point Test", cv2.WINDOW_NORMAL)
    cv2.setWindowProperty("Landing Point Test", cv2.WND_PROP_FULLSCREEN, cv2.WINDOW_FULLSCREEN)
    # 伪造一个视线方向 (稍微偏右上)，测试坐标计算和红点显示
    # 如果红点没在屏幕中心，说明逻辑正常
    test_gaze_dir = (0.2, -0.1, 1.0) 
    while True:
        # 调用函数并显示
        test_landing_point(test_gaze_dir)
        # 按ESC退出
        if cv2.waitKey(1) & 0xFF == 27:
            break
    cv2.destroyAllWindows()
