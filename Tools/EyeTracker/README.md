# 眼动追踪宿主（ESP32-C5 头显配套）

把装在 VR 眼镜镜框上的红外摄像头画面处理成视线方向，通过 UDP 实时发给 Unity
（`Assets/_Project/Scripts/Core/GazeTracker.cs` 监听 `127.0.0.1:9751`），
用于关卡①-③「注视定身」等注视类玩法。

## 架构

```
红外摄像头 → OpenCV 瞳孔检测/椭圆拟合 → glint 角膜反射点匹配
    → 标定特征 (fx, fy) ──UDP JSON──> Unity GazeTracker
                                        ├─ 9 点标定（F3）：特征 → 屏幕落点 仿射映射
                                        ├─ 屏幕准星 + 3D 落点标记（F11 显隐）
                                        └─ GuardianCtrl 注视判定（眼动在线时替代头部朝向）
```

协议（每帧一条 UDP JSON，瞳孔丢失时停发）：

| 字段 | 含义 |
|---|---|
| `gx/gy/gz` | 几何眼球模型的三维视线方向（兼容旧接收端） |
| `fx/fy` | **标定特征**：glint 模式 = (瞳孔中心−glint)/眼球半径；几何回退 = 方向 x/y 分量 |
| `gm` | 特征来源：1 = glint（对手持抖动不敏感，优先），0 = 几何回退 |
| `f` | 特征字段有效性（Unity 只在 f=1 时用于标定采样） |
| `ts` | 发送时间戳 |

## 运行

### 方式一：Unity 自动拉起（推荐）
Unity 进入 Play 时由 `GazeHostLauncher`（编辑器）自动以无窗口模式启动本程序，
退出 Play 自动结束。设置在 **Tools > 眼动追踪 > 启动器设置**（Python 路径、程序目录、摄像头编号）。
默认 Python：conda 环境 `3DTracker`（见下方依赖）。

### 方式二：手动（带窗口，便于调参）
```powershell
conda activate 3DTracker
python main.py            # 弹出选择界面，选摄像头后"开始摄像"
python main.py --cam 0 --headless   # 命令行直启（无窗口，只发 UDP）
```

### 依赖
```powershell
conda env create -f 3DTracker.yml        # 或
pip install -r requirements.txt
```

## 标定（重要）

准确性的关键一步：Unity 中按 **F3** 开始 9 点标定，依次注视屏幕上的金色圆点
（每点 2 秒），完成后仿射映射自动保存。**每次重新佩戴/换人后都建议重标。**

## 常见问题

| 现象 | 排查 |
|---|---|
| Unity 状态栏"未收到数据" | 本程序是否在运行；控制台有无"UDP 通道已开启" |
| 控制台无 "UDP->Unity 已发 N 包" | 瞳孔没检测到：看 Eye Tracker 窗口有无椭圆；调 `process.py` 的 `thresh`/动态 ROI |
| 准星方向反/偏 | GazeTracker Inspector 的 flipX/flipY/flipZ（几何模式）或重标定 |
| 标定提示"几何回退特征" | 没检测到 glint：确认红外补光点亮、画面里有高亮小斑点；准度受限 |
| 链路自检 | `python send_test_packets.py`（不接摄像头发假视线包，准星应绕圈） |

## 录制眼动演示

进入 Play 后，按 **F3** 完成标定，再按 **F11** 打开录制叠层（再次按 F11 关闭）。录制 Unity Game 窗口即可同时看到：

- 红点随真实眼动移动。跟踪丢失时红点隐藏。
- 右上角显示眼部摄像头和本帧瞳孔拟合结果。绿色描边是瞳孔轮廓，红点是瞳孔中心，黄色小圈是识别到的角膜反光点。
- 注视铜像时显示实际的两秒判定进度。录制模式下长时间丢失视线会重置进度。

预览按需通过本机回环 UDP 传输（端口 9757），不写入磁盘。旧调试落点用 **Shift+F11** 切换。

## 参数调优（process.py）

- `thresh = 60`：二值化阈值，红外亮度变化时调整
- `DEFAULT_ROI = (110, 400, 150, 530)`：默认搜索区（动态 ROI 失效后的兜底），按摄像头实际视野改
- `glint.py` 的面积/亮度阈值：glint 误检/漏检时调整

## 目录

```
main.py               入口（GUI / --cam N --headless）
process/process.py    主处理流程：检测→椭圆→glint→UDP 发送
process/glint.py      角膜反射点检测
process/gaze.py       几何眼球模型（旧路线，作回退特征）
process/contours.py   轮廓筛选
process/config.py     参数与 UDP 目标
process/gl_sphere.py  PyQt 调试球（仅带窗口模式）
send_test_packets.py  Unity 链路自检（无需摄像头）
3DTracker.yml         conda 环境定义
```
