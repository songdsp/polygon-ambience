# Polygon Ambience

Unity 的多边形环境声区域组件，音频后端为 Wwise。

- 玩家在多边形 **内部**：环境声为 **2D**（无方位感）。
- 玩家在多边形 **外部**：环境声变为 **3D**，声源位于边界上 **离玩家最近的点**。
- 玩家站在某个 **凹区** 里：两面墙上的最近点 **同时** 作为声源，听起来声音从两侧传来。
- 2D ↔ 3D、一个声源 ↔ 两个声源、声源跳到不相邻的边，RTPC **平滑过渡**，只占用 **一个 voice**。

---

## 安装

### 环境要求

| 环境 | 版本 |
|---|---|
| Unity | 6000.0 及以上（已在 6000.5.10f1 验证） |
| Wwise Unity Integration | 2024.1 及以上，可选（已在 2025.1.11 验证） |

包分两层：
- **核心层**（程序集 `PolygonAmbience`）：形状、几何、过渡、Gizmo、编辑器工具，不依赖任何音频中间件。
- **Wwise 层**（程序集 `PolygonAmbience.Wwise`）：只有在定义了 `WWISE_2024_OR_LATER` 时才编译（Wwise Setup Wizard 会自动添加），服务器构建（`UNITY_SERVER`）下自动排除。没装 Wwise 的工程也能正常编译，只是没有 Wwise 组件。

### Release:

Package Manager → **+** → **Add package from git URL…**：

```
https://github.com/songdsp/polygon-ambience.git#v0.1.0
```

或在 `Packages/manifest.json` 中加入：

```json
"com.songyuan.polygon-ambience": "https://github.com/songdsp/polygon-ambience.git#v0.1.0"
```

### Develop：

把仓库放在工程外，在 `Packages/manifest.json` 中用相对路径引用（相对于 `Packages/` 目录）：

```json
"com.songyuan.polygon-ambience": "file:../../polygon-ambience"
```

---

## Repo结构

仓库根目录就是 UPM 包的根目录。

```
polygon-ambience/
├── package.json                            清单
├── README.md / CHANGELOG.md / LICENSE.md
├── Runtime/                                核心层，程序集 PolygonAmbience，不依赖中间件
│   ├── PolygonMath.cs                      纯几何：内外判定、有符号距离、凹口识别、口区、可见性、声源选择
│   ├── DefaultShapeGenerator.cs            默认形状：上半正六边形 + 下半五角星（两个尖角）
│   ├── PolygonShape.cs                     ScriptableObject：自定义形状的归一化顶点
│   ├── PolygonAmbienceArea.cs              区域组件：形状、大小、世界坐标缓存、Query、Gizmo
│   ├── SourceTransition.cs                 声源过渡：数量渐变、跳到不相邻的边时绕玩家滑动
│   ├── PolygonAmbienceVisualizer.cs        调参用的可视化：地面轮廓、声源光柱、HUD、边距离面板
│   └── Wwise/                              Wwise 层
│       └── PolygonAmbienceWwiseEmitter.cs  把区域查询结果送进 Wwise：多位置 + 3 个 RTPC
├── Editor/                                 编辑器扩展，程序集 PolygonAmbience.Editor
│   ├── PolygonAmbienceAreaEditor.cs        Inspector、Scene 视图 X/Z 尺寸手柄、试听点读数
│   ├── PolygonAmbienceMenuItems.cs         GameObject
│   └── Wwise/                              程序集
│       └── PolygonAmbienceWwiseMenuItems.cs  GameObject(Audio)
├── Tests/
│   └── Editor/                             单元测试
│       ├── PolygonMathTests.cs             几何、凹口、口区、可见性、过渡
│       └── PolygonAmbienceAreaTests.cs     区域查询、Transform、形状资源
└── Documentation~/	
	├── demo.mp4						 演示小视频
    └── BuildSpec.md                        设计与实现文档
```

每个文件都带 `.meta`，必须一起提交：从 git 安装的包是只读的，Unity 无法为它生成 `.meta`。


## 运行

### 1. 放入场景

| 菜单 | 作用 |
|---|---|
| **GameObject → Audio → Polygon Ambience Area (Wwise)** | 新建一个可直接使用的区域（默认形状 8 × 8 m），放在 Scene 视图中心并落到地面 |
| **GameObject → Audio → Polygon Ambience Area** | 只有几何、不带音频 |
| **Component → Audio → Polygon Ambience → …** | 给选中的物体添加 Area / Visualizer / Wwise Emitter |

### 2. 调整形状和大小

在 **Polygon Ambience Area** 上：
- `Shape Source`：`BuiltIn`（或 `Asset`（`PolygonShape` 资源）。
- `Star Inner Ratio`：内置形状的凹口深度，0.382 为正五角星，越小越深，1 表示没有凹口。
- `Size`：X / Z 两个方向的大小（米），兼容 Transform 的缩放和 Y 轴旋转。
- `Blend Distance`：出了边界后，在多少米内从 2D 过渡到 3D（默认 10 m）。
- `Transition Time`：声源数量变化、换边时的过渡时长（默认 0.5 s）。

### 3. 配置 Wwise

Wwise 工程里准备：

1. 需要播放的 Event，所在声音对象的 **Positioning → 3D Spatialization = Position**。
2. 添加Game Parameter（0–100）及 RTPC：

| 组件字段 | 收到的值 | 建议映射 |
|---|---|---|
| `Spatial Mix Rtpc`（必需） | 0 = 内部 2D … 100 = 全 3D | **Speaker Panning / 3D Spatialization Mix**，递增曲线 (0, 0) → (100, 100) |
| `Volume Rtpc`（可选） | 100 = 内部 / 边界上 … 0 = 边界外 `Volume Falloff Distance`（默认 40 m） | Volume，例如 (0, −200 dB) → (100, 0 dB)。**初始值设为 100**，否则没收到值时会静音 |
| `Secondary Rtpc`（可选） | 0 = 一个声源 … 100 = 两个声源 | Volume，例如 (0, 0 dB) → (100, −3 dB)，补偿两个方向同时出声的响度 |

3. 生成 SoundBank，然后在Unity中添加 **Polygon Ambience Wwise Emitter** ，选择 `Bank`、`Event` 和上面的 RTPC。

### 4. 监听器

- Emitter 使用第一个启用的默认 `AkAudioListener`，也可以用 `Listener Override` 指定。
- **监听器必须跟着玩家走**。例如FPS 类项目把 `AkAudioListener` 放在第一人称相机上。

### 5. 调试

- **Gizmos**：监听器到每个声源的连线（绿 = 主声源，黄 = 次声源）。选中 Area 时，会显示凹口顶点和每个凹口的口区边界（黄色射线）。调试用的监听器默认是 `Camera.main`，可在 `Debug Listener` 中指定。
- **Polygon Ambience Visualizer**（Play 模式）：
  - 地面轮廓，以及每个声源一根光柱（跟随过渡滑动）。
  - 左上角 HUD：内 / 外、3D 百分比、声源数、过渡状态。
  - 调试面板：每条边的距离和朝向、每个凹口的口区判定和可见性、最终判定；场景中会高亮声源所在的边并标出边编号。

### 6. 运行测试

在消费工程的 `Packages/manifest.json` 中加入：

```json
"testables": ["com.songyuan.polygon-ambience"]
```

然后在 Test Runner 中运行 **PolygonAmbience.Tests**（EditMode，43 个测试）。

---

## 设计思路

### 凹口与口区：形状确定时预先算好

题目只说多边形区域，提到了凹面的情况，说明不一定是正多边形。而且没有规定游戏中形状是否需要实时变化。这里按“事先画好的静态图形”处理，因此可以提前计算出凹面是哪几个，简化了判断逻辑。

- 在每个凸顶点处把边界切开，由两条以上的边组成的一段就是一个 **凹口**，首尾两条边是它的 **两面墙**。五角星的凹口是两条边夹出的 V 形，C 形开口则是上下两条臂。
- 玩家同时在两面墙的外侧时，就站在这个凹口的 **口区** 里，也就是正对着凹口。
- 每帧判断：玩家在多边形外、在某个凹口的口区里、两面墙上的最近点都能直接看到（连线不穿过形状），就出两个声源；否则只有一个声源，在离玩家最近的边界点上。同时满足多个凹口时，选两面墙距离之和最小的那个。

这个规则是试过几种方案后定下的。Claude踩过的几个坑： [Build Spec §4.5](Documentation~/BuildSpec.md)。

### 只用一个 voice

题目只说两个声源，但如果生成两个voice，就会同时播放两个音乐响度叠加。因此整个区域只对应 **一个 Wwise game object**，事件只 Post 一次。每帧用 `SetMultiplePositions` 把 1–2 个声源位置传给它，类型为 **MultiDirections**：每个扬声器取各位置中的最大增益而不是相加，所以出现第二个声源时声音变宽、不变响。组件自己调用 `RegisterGameObj`，不使用 `AkGameObj`，否则 `AkGameObj` 每帧会用 Transform 位置覆盖多位置。

### 2D ↔ 3D 用一个 RTPC 交叉混合

不切换事件、不做两份素材。一个 3D 声音，用 RTPC 驱动 **Speaker Panning / 3D Spatialization Mix**（0 = 纯 2D，100 = 纯 3D）。在边界上为 0，向外 `Blend Distance` 米内升到 100；内部只给一个最近点，这样就可以实现跨越边界时丝滑过渡。

### 额外的过渡

为了实现更细腻的听感，定义了这两个行为：

- **声源数量变化**：第二个声源从主声源的方向绕玩家滑出（或滑回），权重 0–1 同时作为 RTPC 发给 Wwise。
- **声源换边**：按 **边号** 判断。同一条边或相邻的边本来就是连续的，直接跟随；跳到不相邻的边（例如从一个凹口的口区走到另一个）时，从当前听到的位置绕玩家滑到新位置。Claude最初的方案是检测声源移动距离，大于某个阈值后判定为跳边。但是对于复杂的多边情况（例如7，8条边连着围成一个凹口区）没法准确判断。

### 模块化处理
几何（`PolygonMath`）、区域查询（`PolygonAmbienceArea.Query`）和过渡（`SourceTransition`）都与音频中间件无关；Wwise 只出现在 `PolygonAmbienceWwiseEmitter` 里。以后如果要接 FMOD 直接用Unity原生，只需要再写一个同级的 Emitter。

---

## 已做过的可行性验证

| 验证 | 方法 | 结果 |
|---|---|---|
| Wwise 行为 | 查阅本机 Wwise 2025.1.11 SDK / Authoring 帮助、Integration 源码 | MultiDirections 不叠加音量；Mix 滑杆 0 / 100 语义；`AkGameObj` 会覆盖多位置；自动注册钩子会添加 `AkGameObj` → 自行注册可绕开 |
| 几何与过渡 | 43 个 EditMode 单测 | 全部通过：凹口识别、口区、可见性、镜像对称、退化输入、各种过渡情形 |
| 次声源规则选型 | 在默认形状外 6 m 内取约 6800 个点，对比多种规则 | 口区方案：凹口前方 100% 判定为两个声源；凸的部分 0 误判；被遮挡的声源 0 个 |
| Unity → Wwise 数据通路 | Play 模式中比较 Unity 发出的 RTPC 值与 Wwise `GetRTPCValue` 读回的值 | 一致（例如中心 0 / 边界外 1 m 50 / 远处 100） |
| 过渡 | 把过渡时间调长后逐帧采样 | 进出凹口时次声源权重平滑变化；跳到不相邻的边时绕玩家滑动；同边、相邻边直接跟随 |
| 实际游戏流程 | FPS-Demo：MainMenu → Host 进入 GameScene | 监听器切换到玩家第一人称相机；事件在播放；`AkGameObj` 未被自动添加；控制台无错误 |

---

## 一些取舍&已知边界

1. **只考虑 XZ 平面，区域无限高**。不要倾斜放置（X / Z 轴旋转会被投影到水平面）。
2. **运行时修改形状或大小会重建缓存，凹面计算也变复杂。**为了减少麻烦设计为固定形状，但我认为符合大多数游戏的设计要求。
3. **最多 2 个声源**。多段墙的深凹口（如 C 形）只在两面侧墙上出声，后墙不会成为声源。
4. **口区无限延伸**：离凹口很远时，次声源可能比主声源远很多，理论上听起来会变宽。但是离得远对听感几乎无影响。
5. **可见性只考虑多边形自身**，不考虑场景里的墙和物体；没有遮挡、衍射、房间（Spatial Audio）。
6. 同一个 voice 内无法单独调某个声源的音量，`Secondary Rtpc` 只能整体补偿，我认为符合设计要求中的“环境音”场景。
7. 滑动过渡按方向角插值。新旧方向相差接近 180° 时，滑动方向不确定，过程中会经过中间方向。
8. 如果放置多个多边形，区域各自独立，重叠时会同时响，没有优先级或互斥。
9. 包里没做演示场景，测试场景目前只在开发用的消费工程里。

---

## 文档

设计与实现细节：[`Documentation~/BuildSpec.md`](Documentation~/BuildSpec.md)。

演示视频（基于Unity自带FPS工程）：

<video src="Documentation~\Demo.mp4" controls=""></video>
