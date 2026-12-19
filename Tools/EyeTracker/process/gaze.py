import numpy as np
from process.config import Config

# 射线与球体的相交测试
def intersect_ray_sphere(origin, dir, center, radius):
    """
    判断一条射线是否与球体相交，并返回最近的交点参数 t。

    参数:
        origin (np.ndarray): 射线起点坐标，形如 (3,)。
        dir (np.ndarray): 射线方向向量，形如 (3,)。
        center (np.ndarray): 球心坐标，形如 (3,)。
        radius (float): 球体半径。

    返回:
        float 或 None: 若有交点，返回最近交点到摄像机的距离 t ；否则返回 None。
    ???何意味，有必要加这个函数吗???
    为什么要拆出这么多文件，要不是我添加调试使得None报错，我都不知道还有这玩意要写。
    (第二天补充：这不是板块A就要写的吗？我现在读到板块B才知道)
    """
    #TODO 你需要按照上面的参数说明自行完成该函数
    pass


def compute_gaze(x, y, eyeball_model = Config.EYEBALL_MODEL):
    """
    根据瞳孔在图像中的位置，计算视线在三维空间中的旋转角度和方向向量。

    参数:
        x (float): 瞳孔在图像中的 x 坐标。
        y (float): 瞳孔在图像中的 y 坐标。
        eyeball_model: 眼球模型参数(默认使用 Config.EYEBALL_MODEL)。

    返回:
        tuple 或 None: 
            - (x_rot, y_rot): 视线在 x 轴和 y 轴的旋转角度（单位：度）。
            - gaze_dir: 归一化后的三维视线方向向量 (dx, dy, dz)。
            如果无法计算则返回 None。
    """
    # 将坐标转换到眼球模型的坐标系
    x = x - eyeball_model[0][0]
    y = y - eyeball_model[0][1]

    # 假定球心在原点
    sphere_center = np.array([0.0, 0.0, 0.0])
    R = eyeball_model[1]
    # 相机到眼球距离（像素）由 R 推算，与分辨率无关：
    # R = R_proj * pixel_ratio 且 camera_z = offset * pixel_ratio
    # => camera_z / R = offset / R_proj（常量），320x240 下自动缩放。
    camera_z_pixels = R * (Config.CAMERA_OFFSET / Config.EYEBALL_RADIUS_PROJ)
    camera_position = np.array([0.0, 0.0, camera_z_pixels])  # 这个坐标可以微调
    pupil_proj = np.array([x, y, 0.0])

    ray_dir = pupil_proj - camera_position
    ray_dir /= np.linalg.norm(ray_dir)
    a = 1.0
    b = 2.0 * np.dot(ray_dir, camera_position)
    c = np.dot(camera_position, camera_position) - R**2
    delta = b**2 - 4*a*c
    if delta < 0:
        print("判别式小于0，射线确实与球体不相交")
        return None
    t1 = (-b - np.sqrt(delta)) / (2*a)
    t2 = (-b + np.sqrt(delta)) / (2*a)
    t = t1 if t1 > 0 else t2
    if t <= 0:
        print("求出的 t 为负数，交点都在射线反方向")
        return None
    intersection_point = camera_position + t * ray_dir

    # 计算视线方向
    gaze_dir = intersection_point - sphere_center
    gaze_dir /= np.linalg.norm(gaze_dir)

    # 计算旋转角度
    x_rot = np.arctan2(gaze_dir[1], np.sqrt(gaze_dir[0]**2 + gaze_dir[2]**2))
    y_rot = np.arctan2(gaze_dir[0], gaze_dir[2])
    return (np.degrees(x_rot), np.degrees(y_rot)), gaze_dir
