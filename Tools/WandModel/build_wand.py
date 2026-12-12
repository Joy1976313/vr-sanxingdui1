"""黄金权杖 3D 打印模型生成脚本（Blender >= 4.x，无界面运行）。

用法:
    D:/blender/blender.exe --background --python Tools/WandModel/build_wand.py

产物（同目录）:
    Wand_Body.stl   杖身（电子仓通道+杖杆+太阳轮安装盘，一体打印，免支撑）
    Wand_Lid.stl    后盖板（4 颗 M3 自攻螺丝开合）
    SunWheel.stl    太阳轮杖头（外环+五辐+圆顶毂，平放打印）
    preview.png     三件预览渲染图

单位: STL 坐标即毫米（建模数字=毫米）。
"""
import bpy
import bmesh
import math

OUT_DIR = bpy.path.abspath("//") if bpy.data.filepath else ""
import os
OUT_DIR = os.path.dirname(os.path.abspath(__file__))

# ---------------- 场景清空 ----------------
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene


# ---------------- 工具函数 ----------------
def new_mesh_obj(name, verts, faces):
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    me.update()
    ob = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(ob)
    return ob


def box(name, x0, x1, y0, y1, z0, z1):
    v = [(x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0),
         (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)]
    f = [(0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)]
    return new_mesh_obj(name, v, f)


def cyl_z(name, r, z0, z1, x=0.0, y=0.0, seg=96):
    bpy.ops.mesh.primitive_cylinder_add(vertices=seg, radius=r, depth=z1 - z0,
                                        location=(x, y, (z0 + z1) / 2))
    ob = bpy.context.active_object
    ob.name = name
    return ob


def cyl_y(name, r, y0, y1, x=0.0, z=0.0, seg=64):
    bpy.ops.mesh.primitive_cylinder_add(vertices=seg, radius=r, depth=y1 - y0,
                                        location=(x, (y0 + y1) / 2, z),
                                        rotation=(math.pi / 2, 0, 0))
    ob = bpy.context.active_object
    ob.name = name
    return ob


def boolean(obj, other, op):
    m = obj.modifiers.new("b", 'BOOLEAN')
    m.object = other
    m.operation = op
    m.solver = 'EXACT'
    bpy.ops.object.select_all(action='DESELECT')
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.modifier_apply(modifier="b")
    bpy.data.objects.remove(other, do_unlink=True)


def move(obj, dx=0, dy=0, dz=0, rz_deg=0):
    obj.location.x += dx
    obj.location.y += dy
    obj.location.z += dz
    obj.rotation_euler.z += math.radians(rz_deg)


def volume_cm3(obj):
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    v = abs(bm.calc_volume())
    bm.free()
    return v / 1000.0  # mm^3 -> cm^3


def export_stl(obj, path):
    for o in bpy.context.selected_objects:
        o.select_set(False)
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    try:
        bpy.ops.wm.stl_export(filepath=path, export_selected_objects=True)
    except AttributeError:
        bpy.ops.export_mesh.stl(filepath=path, use_selection=True)


# ---------------- 尺寸参数（毫米） ----------------
# 电子仓通道: 外 40x32, 壁厚 3; 长度 175
CH = dict(x=20.0, y=16.0, wall=3.0, z0=0.0, z1=175.0)
STICK_HOLE_Z = 53.0     # 摇杆孔高度
BTN1_Z, BTN2_Z = 30.0, 76.0   # 两个按键孔高度
POST_X = 12.0           # 内部螺丝柱中心
SHAFT_LEN = 120.0       # 杖杆长度

# ---------------- 零件 1: 杖身（通道+杖杆+安装盘） ----------------
b = box("Wand_Body", -CH["x"], CH["x"], -CH["y"], CH["y"], CH["z0"], CH["z1"])
boolean(b, box("ci", -17, 17, -13, 13, -1, CH["z1"] + 1), 'DIFFERENCE')       # 掏内腔(+Y 面整个开放)

# 前壁(-Y)开孔: 摇杆 + 两个按键
boolean(b, cyl_y("h_stick", 6.5, -25, -5, x=0, z=STICK_HOLE_Z), 'DIFFERENCE')
boolean(b, cyl_y("h_btn1", 3.8, -25, -5, x=0, z=BTN1_Z), 'DIFFERENCE')
boolean(b, cyl_y("h_btn2", 3.8, -25, -5, x=0, z=BTN2_Z), 'DIFFERENCE')

# 内部螺丝柱（贴左右侧壁, 竖板, 沿 Y 全深), 让中部留出 28mm 通宽安装空间, 带引孔
boolean(b, box("p1", 14.0, 17.0, -13, 13, 0, CH["z1"]), 'UNION')
boolean(b, box("p2", -17.0, -14.0, -13, 13, 0, CH["z1"]), 'UNION')
for zz in (50.0, 130.0):
    for sx in (15.5, -15.5):
        boolean(b, cyl_y("pp", 1.3, 8, 20, x=sx, z=zz), 'DIFFERENCE')

# 底端出线孔（沿 Z 轴打穿底板，USB 线从杖尾引出）
boolean(b, box("ep", -17, 17, -13, 13, 0, 3), 'UNION')
boolean(b, cyl_z("cable", 4.0, -1, 5, x=0, y=-6), 'DIFFERENCE')

# 顶部法兰 + 杖杆 + 太阳轮安装盘
boolean(b, box("fl", -CH["x"], CH["x"], -CH["y"], CH["y"], CH["z1"], CH["z1"] + 3), 'UNION')
sz0 = CH["z1"] + 3
boolean(b, cyl_z("shaft", 11.0, sz0, sz0 + SHAFT_LEN), 'UNION')
boolean(b, cyl_z("shaft_i", 8.0, sz0 - 1, sz0 + SHAFT_LEN + 1), 'DIFFERENCE')
pz0 = sz0 + SHAFT_LEN
boolean(b, cyl_z("plate", 17.0, pz0, pz0 + 3), 'UNION')
boolean(b, cyl_z("plate_i", 8.5, pz0 - 1, pz0 + 4), 'DIFFERENCE')
for ang in (90, 210, 330):
    hx, hy = 14.0 * math.cos(math.radians(ang)), 14.0 * math.sin(math.radians(ang))
    boolean(b, cyl_z("ph", 1.7, pz0 - 1, pz0 + 4, x=hx, y=hy), 'DIFFERENCE')

export_stl(b, os.path.join(OUT_DIR, "Wand_Body.stl"))
body_vol = volume_cm3(b)

# ---------------- 零件 2: 后盖板 ----------------
l = box("Wand_Lid", -CH["x"], CH["x"], 13, 16, 0, CH["z1"])
for zz in (50.0, 130.0):
    for sx in (15.5, -15.5):
        boolean(l, cyl_y("lh", 1.7, 11, 18, x=sx, z=zz), 'DIFFERENCE')
export_stl(l, os.path.join(OUT_DIR, "Wand_Lid.stl"))
lid_vol = volume_cm3(l)

# ---------------- 零件 3: 太阳轮杖头 ----------------
w = cyl_z("ring_o", 50.0, 0, 5)
boolean(w, cyl_z("ring_i", 40.0, -1, 6), 'DIFFERENCE')
for k in range(5):
    s = box(f"sp{k}", 14, 42, -4, 4, 0, 5)
    move(s, rz_deg=72 * k)
    boolean(w, s, 'UNION')
boolean(w, cyl_z("hub", 20.0, 0, 5), 'UNION')
# 圆顶: 球体压扁后单独与圆柱求交得到圆顶帽, 再并入轮体
dome = bpy.ops.mesh.primitive_uv_sphere_add(segments=48, ring_count=24, radius=24,
                                            location=(0, 0, -4))
d = bpy.context.active_object
d.name = "dome"
d.scale = (1.0, 1.0, 0.5)
bpy.ops.object.transform_apply(scale=True)
boolean(d, cyl_z("dcut", 20.0, -1, 12), 'INTERSECT')
boolean(w, d, 'UNION')
for ang in (90, 210, 330):
    hx, hy = 14.0 * math.cos(math.radians(ang)), 14.0 * math.sin(math.radians(ang))
    boolean(w, cyl_z("wh", 1.7, -1, 6, x=hx, y=hy), 'DIFFERENCE')
export_stl(w, os.path.join(OUT_DIR, "SunWheel.stl"))
wheel_vol = volume_cm3(w)

# ---------------- 体积/价格报告 ----------------
PLA_DENSITY = 1.24  # g/cm3
for name, vol in (("Wand_Body", body_vol), ("Wand_Lid", lid_vol), ("SunWheel", wheel_vol)):
    print(f"[VOL] {name}: {vol:.1f} cm3  实心≈{vol * PLA_DENSITY:.0f} g  PLA≈{vol * PLA_DENSITY:.0f} 元")
total = body_vol + lid_vol + wheel_vol
print(f"[VOL] 总计 {total:.1f} cm3, 实心 PLA ≈ {total * PLA_DENSITY:.0f} 元（空心/填充后通常为其 40~60%）")

# ---------------- 预览渲染 ----------------
for ob in bpy.data.objects:
    ob.select_set(False)
# 把三件摆开, 3/4 视角展示
b.location = (-130, 0, 0)
b.rotation_euler = (0, 0, math.radians(-30))
l.location = (0, 0, 60)
l.rotation_euler = (math.radians(90), 0, math.radians(20))
w.location = (120, 0, 55)
w.rotation_euler = (math.radians(90), 0, math.radians(-25))

cam_data = bpy.data.cameras.new("Cam")
cam = bpy.data.objects.new("Cam", cam_data)
bpy.context.collection.objects.link(cam)
cam.location = (0, -700, 300)
cam.rotation_euler = (math.radians(78), 0, 0)
cam_data.lens = 45
scene.camera = cam

# 环境背景（灰色）提供环境光, 让物体各面都被照亮
world = bpy.data.worlds.new("World")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.75, 0.75, 0.78, 1.0)
world.node_tree.nodes["Background"].inputs[1].default_value = 1.0
scene.world = world

light_data = bpy.data.lights.new("Sun", 'SUN')
light_data.energy = 3.0
light = bpy.data.objects.new("Sun", light_data)
bpy.context.collection.objects.link(light)
light.rotation_euler = (math.radians(-40), math.radians(15), math.radians(30))

scene.render.engine = 'CYCLES'
scene.cycles.device = 'CPU'
scene.cycles.samples = 32
scene.render.resolution_x = 1600
scene.render.resolution_y = 900
scene.render.filepath = os.path.join(OUT_DIR, "preview.png")
bpy.ops.render.render(write_still=True)
print("[DONE] preview + STL 导出完成")
