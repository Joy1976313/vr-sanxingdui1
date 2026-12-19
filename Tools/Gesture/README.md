# 手势识别（MediaPipe → UDP → Unity）

摄像头手势识别宿主，与眼动仪（`Tools/EyeTracker`）同构的"Python 宿主 + UDP + Unity 接收端"模式。
来源：桌面 `taskC/src.py`（MediaPipe GestureRecognizer + 3 帧防抖），改造成无窗口 UDP 宿主。

## 架构

```
摄像头 → MediaPipe GestureRecognizer（gesture_recognizer.task，LIVE_STREAM）
      → 3 帧防抖（连续 3 帧一致才确认切换）
      → UDP 127.0.0.1:9755，每帧一条 JSON {"g":"Open_Palm","conf":0.86,"ts":…}
      → Unity GestureLink.cs（Assets/_Project/Scripts/Core/GestureLink.cs）
```

`g` 为英文类别：`Closed_Fist`（握拳）/ `Open_Palm`（张开）/ `Pointing_Up` / `Thumb_Down` /
`Thumb_Up` / `Victory` / `ILoveYou` / `None`（无手或不在表内）。Python 端防抖确认后持续发送，
Unity 端不做二次防抖，玩法侧自己做"边沿"判定（当前值 ≠ 上一帧值）。

## 玩法映射（当前）

| 手势 | 玩法动作 |
|---|---|
| `Open_Palm` 五指张开 | 拿起纵目面具（面具试炼祭台 2.8m 内） |
| `Closed_Fist` 握拳 | 戴上面具（举起动画后直接佩戴） |
| 手离开画面（`None` 持续 ~1.5s） | 面具放回祭台 |

键盘 Q/R 与手柄扳机路径不受影响，手势是并联的第三条输入通道（`GoldenMaskWearable`）。

## 运行

- **推荐**：Unity 编辑器 Play 时由 `GestureHostLauncher` 自动拉起
  （菜单 Tools > 手势识别 > 启动器设置：Python 路径 / 摄像头编号 / 自动开关，
  窗口里有 **"扫描可用摄像头"** 按钮可枚举本机可用编号），退出 Play 自动结束。
- 手动调试：`python main.py` **弹出摄像头选择界面**（与眼动追踪同款下拉框）；
  `python main.py --cam 1` 跳过选窗直接开始（带窗口，画面叠放手势名）；
  `--headless` 为无窗口模式（必须配合 `--cam`）。默认建议摄像头 1（避开眼动仪的 0）。
- 链路自检（不接摄像头）：`python send_test_packets.py`，游戏内左下角手势状态条应变、
  面具应依次拿起→戴上。

## 依赖

```bash
# 与眼动仪共用 conda 环境 3DTracker 时：
D:\anaconda\envs\3DTracker\python.exe -m pip install -r requirements.txt
```

模型 `gesture_recognizer.task`（MediaPipe 官方内置手势模型）已随目录入库。

## 常见问题

- **无手势识别**：先跑 `send_test_packets.py` 分辨 Unity 链路与识别链路；
  再带窗口跑 `main.py` 看画面与叠放文字。
- **摄像头占用/编号**：眼动仪默认 0、手势默认 1；两个宿主同时跑时注意分配不同摄像头。
- **端口**：9755 为手势专用（眼动 9751、旧手柄 UDP 方案 9752 已弃用），冲突可在
  `main.py` 的 `UDP_TARGET` 与 `GestureLink` 的监听端口两端同步改。
