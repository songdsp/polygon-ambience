# Polygon Ambience（多边形环境声）Build Spec

- 状态：**v2 — Phase 1 完成**（2026-12-02）。v1 草案（2026-12-01）中被实现推翻的部分已改写，并在 §4.5 记录了演进过程。
- 目标引擎：Unity 6000.5.10f1 · URP 17.5 · Netcode for Entities 6.5（消费工程 FPS-Demo）
- 音频中间件：Wwise 2025.1.11.9262，Unity Integration v21（`AkUnitySoundEngine` API）
- 分发形式：UPM Git 包 `com.songyuan.polygon-ambience`（仓库 `E:\polygon-ambience`，MIT），FPS-Demo 以 `file:` 路径引用
- 范围：Phase 1 运行时组件 + Wwise 接入 + 调试工具（已完成）；Phase 2 编辑器多边形绘制工具（未开始）

---

## 0. 目标与非目标

### 目标
1. 在场景中以一个点（GameObject 的 Transform）为中心放置一个 **XZ 平面上的多边形区域**，**无限高**。
2. **玩家在多边形内**：环境声为 **2D**（Speaker Panning，无方位感）。
3. **玩家在多边形外**：环境声为 **3D**，声源位于 **多边形边界上离玩家最近的点**。
4. **凹口**：玩家站在某个凹口的 **口区** 里、并且能看到凹口的两面墙时，两面墙上的最近点 **同时** 作为声源（§4.3）。
5. 声源数量变化、声源跳到不相邻的边时都有 **平滑过渡**，同一个 voice 永远不跳变（§5.2）。
6. 默认形状：**上半为正六边形、下半为五角星下半（两个尖角）**，X / Z 可分别缩放。
7. Phase 2：编辑器内的 **画布绘制工具**，只允许保存 **闭合、简单（不自交）的多边形**，放入场景后大小可调。

### 非目标（本期不做）
- 多个区域之间的叠加 / 互斥逻辑（每个实例独立工作）。
- Wwise Spatial Audio（Room / Portal / Diffraction）与场景几何遮挡。
- 网络同步：组件是 **纯客户端表现层**，不进 Ghost、不在服务器运行。
- 带孔洞的多边形；有高度限制的棱柱（v1 中的 `height` 字段已取消）。
- 多于 2 个声源（v1 中的 `maxEmitters` 已取消）。

---

## 1. 工程现状（调研结论，含 Phase 1 中的修正）

| 项 | 结论 | 证据 |
|---|---|---|
| 音频管线 | **Wwise**。`Assets/Scripts/Audio/*`（SoundSystem / SoundEmitter）是 Unity 原生 AudioSource 体系，本功能 **不使用**。 | `WeaponData.cs:44` 使用 `AK.Wwise.Event` |
| 监听器（原状） | MainMenu 的 `Main Camera` 挂 `AkAudioListener`（默认监听器）。v1 以为 `MainCameraSystem` 会把它移到玩家处——**实际不会**：该系统依赖 `MainCamera` ECS 组件，而对应的 `MainCameraAuthoring` 是禁用的、也不在 SubScene 里，系统从不运行。进入游戏后监听器停在菜单俯视位置。 | Play 模式实测 |
| 第一人称相机 | 玩家生成时由 `PlayerGhost.CreateClientCamera()` 从 `Assets/Prefabs/PlayerGhosts/MainCamera.prefab` 实例化 `MainCamera_N`（tag `MainCamera`）。 | `PlayerGhost.cs` |
| 监听器（修正后） | `MainCamera.prefab` 加 `AkAudioListener`；`CreateClientCamera()` 关闭其它所有 `AkAudioListener`。**监听器 = 玩家第一人称相机**。 | §7.3 |
| GameScene | 自身没有相机和监听器，只能经 MainMenu → Host / Join 流程进入。 | `eval_file` 场景检查 |
| 预编译符号 | 定义了 `WWISE_2024_OR_LATER`；**未定义** `WWISE_AUDIO_SUPPORTED`（GhostBridge 中以它包裹的 Wwise 代码是死代码）。 | `ProjectSettings.asset` |
| Ghost 预制体 | `GhostGameObjectLifetimeSystem` 同时运行在服务器与客户端 World，**每个 World 各实例化一份** Ghost GameObject（`[Server]` / `[Client]`）。区域组件放在 Ghost 上，Host 模式会注册两个 Wwise game object、播放两遍；而且 Ghost 随连接生成 / 销毁，Transform 每帧由同步驱动。组件 **不能放在 Ghost 预制体上**。（`GhostSpawner.cs:321` 的 `AkEvent` / `AkAmbient` 剥离只用于编辑器预览清理，且受未定义的 `WWISE_AUDIO_SUPPORTED` 约束，不是原因。） | `GhostGameObjectLifetimeSystem.cs:58, 152` |
| SubScene | SubScene 内容在烘焙时转换为 ECS 实体，没有 `Baker` 的 MonoBehaviour 会被丢弃。区域组件放进 SubScene，编辑时可见，运行时不存在（无声且不报错）。GameScene 含 `Battlefield`、`GameResourcesSubScene` 两个 SubScene。 | Entities 烘焙机制 |
| Wwise Integration 兼容性 | `AkGameObjectInspector` 通过反射读 `UnityEditor.Tools.s_Hidden`；Unity 6000.5 把它从字段改成属性，反射返回 null → 选中带 `AkGameObj` 的物体时抛 NRE，开着 Error Pause 时会把 Play 暂停在启动阶段。已在 FPS-Demo 内打补丁（§7.3）。 | `AkGameObjectInspector.cs:35` |

---

## 2. Wwise 行为依据（来自本机 Wwise 2025.1.11 SDK / Authoring 帮助）

> 在线文档（audiokinetic.com public-library）对自动抓取返回 403，以下内容摘自本机安装的
> `SDK/Help/WwiseSDK-Windows.chm`、`Authoring/Help/WwiseHelp_en.chm` 与 `AkSoundEngine.h`。

### 2.1 多位置：`SetMultiplePositions` + `MultiDirections`
- "Setting multiple positions on a single game object is a way to simulate multiple emission sources while using the resources of only one voice."
- **MultiSources**："the different sound volumes are added … increases the chance of clipping."
- **MultiDirections**："the volume played in each speaker is the maximum in each direction … guarantees that there will be no clipping."
- 区域声（area sounds）的官方推荐做法就是 **MultiDirections + Spread + 距离衰减**。

**决策**：`AkMultiPositionType.AkMultiPositionType_MultiDirections`。两个声源同时出现时声音变宽而不是变响。

### 2.2 2D ↔ 3D：Speaker Panning / 3D Spatialization Mix
- "**At 0, there is no 3D Spatialization; at 100, there is no Speaker Panning.** All values in between … produce a relative combination."
- 官方示例即用 RTPC 驱动该滑杆，实现"车内 2D → 车外 3D"。

**决策**：一个 3D 声音 + 一个 RTPC 驱动 Mix 滑杆；RTPC 按 **game object 作用域** 设置，多个区域互不干扰。

### 2.3 Integration 层注意点（读源码确认）
- `AkGameObj.Update()` 在 Transform 变化时调用 `SetObjectPosition()`（单点），**会覆盖** 多位置。
- `PreGameObjectAPICallUserHook`：任何以 GameObject 为参数的 API（包括 `Event.Post`），若对象 **不在已注册列表**，会 **自动 AddComponent&lt;AkGameObj&gt;**。
- **决策**：Emitter 自己调用 `AkUnitySoundEngine.RegisterGameObj(go, name)`，注册后自动注册钩子不再添加 `AkGameObj`，位置完全由组件掌控；若对象上已有 `AkGameObj`，`Awake` 打警告。
- `AkPositionArray` 持有非托管内存：预分配（容量 2）、每帧 `Reset()` 复用、`OnDestroy` 时 `Dispose()`。

---

## 3. 架构

### 3.1 分发与集成标准（UPM Git 包）

本功能是 **独立 Git 仓库 = 一个 UPM 包**，任何 Unity 6 工程都能通过 git URL 安装；安装后从菜单
**GameObject → Audio → Polygon Ambience …** 或 **Component → Audio → Polygon Ambience → …** 放入场景。
FPS-Demo 只是它的一个消费工程 / 测试工程。

#### 3.1.1 仓库布局（仓库根 = 包根，现状）

```
polygon-ambience/
├── package.json  README.md  CHANGELOG.md  LICENSE.md  .gitattributes  .gitignore
├── Runtime/                                  程序集 PolygonAmbience（无音频中间件依赖）
│   ├── PolygonMath.cs                        纯几何：内外、距离、凹口、口区、可见性、声源选择
│   ├── DefaultShapeGenerator.cs              内置形状：上半正六边形 + 下半五角星
│   ├── PolygonShape.cs                       ScriptableObject：归一化顶点（CCW）
│   ├── PolygonAmbienceArea.cs                区域：形状 / 大小 / 世界缓存 / Query / Gizmo
│   ├── SourceTransition.cs                   声源过渡：数量渐变 + 换边滑动
│   └── PolygonAmbienceVisualizer.cs          Play 模式可视化：轮廓、光柱、HUD、边距离面板
├── Runtime/Wwise/                            程序集 PolygonAmbience.Wwise
│   └── PolygonAmbienceWwiseEmitter.cs        几何 → Wwise（多位置 + 3 个 RTPC）
├── Editor/                                   程序集 PolygonAmbience.Editor
│   ├── PolygonAmbienceAreaEditor.cs          Inspector + Scene 视图 X/Z 尺寸手柄 + 试听点读数
│   └── PolygonAmbienceMenuItems.cs           GameObject → Audio → Polygon Ambience Area
├── Editor/Wwise/                             程序集 PolygonAmbience.Wwise.Editor
│   └── PolygonAmbienceWwiseMenuItems.cs      GameObject → Audio → Polygon Ambience Area (Wwise)
├── Tests/Editor/                             程序集 PolygonAmbience.Tests（43 个 EditMode 测试）
│   ├── PolygonMathTests.cs
│   └── PolygonAmbienceAreaTests.cs
└── Documentation~/BuildSpec.md               本文档
```

尚未提供：`Samples~/`（演示场景目前只在 FPS-Demo 里）、Phase 2 的 Designer 窗口。

#### 3.1.2 关键规则

| 规则 | 说明 |
|---|---|
| **核心层与 Wwise 层分离** | 几何、形状、过渡、Gizmo、编辑器工具都不依赖音频中间件。Wwise 只出现在 `*.Wwise` 两个程序集。以后加 FMOD / Unity Audio 适配器只需再加一个同级程序集，复用 `Area.Query` + `SourceTransition`。 |
| **Wwise 依赖用 define 约束** | Wwise Integration 通常以 `Assets/Wwise` 方式安装，`package.json` 依赖探测不到它。`*.Wwise.asmdef` 设 `defineConstraints: ["WWISE_2024_OR_LATER", "!UNITY_SERVER"]`：没装 Wwise 或服务器构建时静默跳过，核心层照常可用。 |
| **asmdef 按名称引用** | 不用 GUID（GUID 在每个工程里不同）。 |
| **`.meta` 必须入库** | git 安装的包是只读的，Unity 无法为其生成 `.meta`。 |
| **最低版本** | `"unity": "6000.0"`；Wwise Integration ≥ 2024.1。已在 Unity 6000.5.10f1 + Wwise 2025.1.11 上验证。 |
| **命名空间** | `PolygonAmbience` / `PolygonAmbience.Wwise` / `PolygonAmbience.Editor`。 |
| **不含工程特定代码** | 不引用 Netcode / ECS / FPS-Demo 类型。监听器取 `AkAudioListener.DefaultListeners` 中第一个启用的，或 `Listener Override`。 |
| **Wwise 工程内容不进包** | Event / Game Parameter / RTPC 曲线由使用者在自己的 Wwise 工程里建（§6）。 |

#### 3.1.3 菜单入口

| 入口 | 行为 |
|---|---|
| **GameObject → Audio → Polygon Ambience Area**（含 Hierarchy 右键） | 新建 GameObject，放在 Scene 视图 pivot（向下射线落地），挂 Area，默认形状 8 × 8 m，Undo、选中、名称去重；右键时以右键对象为父物体 |
| **GameObject → Audio → Polygon Ambience Area (Wwise)** | 同上，并挂 Wwise Emitter |
| **Component → Audio → Polygon Ambience → Area / Visualizer / Wwise Emitter** | 给选中的 GameObject 添加组件（`[AddComponentMenu]`） |

默认值写在 `Reset()` 里，无论从哪个入口添加都得到同一个默认形状。

### 3.2 数据模型（现状）

**`PolygonShape : ScriptableObject`**：`Vector2[] points`，归一化（包围盒中心为原点、最大半边长 = 1、保持宽高比）、CCW、不重复首点；`Version` 在修改时递增，Area 据此重建缓存。

**`PolygonAmbienceArea`**（核心层，`[DisallowMultipleComponent]`）

| 分组 | 字段 | 默认 | 说明 |
|---|---|---|---|
| Shape | `Shape Source` | `BuiltIn` | `BuiltIn`（§4.6）/ `Asset` |
| | `Star Inner Ratio` | 0.382 | 内置形状星形部分的内/外半径比；越小凹口越深，1 = 无凹口 |
| | `Shape Asset` | null | `PolygonShape` |
| | `Size` | (8, 8) | **米**，归一化 X → 本地 X、归一化 Y → 本地 Z；X / Z 分别缩放的入口 |
| Spatialization | `Blend Distance` | 2 m | 边界外 0 → Blend Distance 内 SpatialBlend 从 0 线性升到 1 |
| | `Transition Time` | 0.5 s | 声源过渡时长（§5.2）。曾名 `Secondary Transition Time`，用 `FormerlySerializedAs` 兼容 |
| Debug | `Gizmo Color`、`Debug Listener` | — | Debug Listener 为空时取 `Camera.main`（仅用于可视化，不影响音频） |

对外接口：

```csharp
PolygonAmbienceQuery Query(Vector3 listenerWorld, Span<Vector3> worldSources);
// SignedDistance（世界米，内负外正）、SpatialBlend（0..1）、SourceCount（0–2）、
// PrimaryEdge / SecondaryEdge（每个声源所在边号）、IsInside
ReadOnlySpan<Vector2> WorldPolygonXZ;  ReadOnlySpan<bool> NotchVertices;
ReadOnlySpan<Notch> Notches;  int NotchCount;  ReadOnlySpan<Vector3> WorldOutline;
```

几何在 **世界 XZ** 上计算：缓存世界顶点、凹口顶点和凹口列表，Transform / 形状 / 资源版本变化时重建。Transform 的平移、Y 轴旋转、非均匀缩放都不影响"米"的含义。声源 Y = 玩家 Y（无限高）。

**`PolygonAmbienceWwiseEmitter`**（Wwise 层，`[RequireComponent(PolygonAmbienceArea)]`）

| 字段 | 说明 |
|---|---|
| `Bank` | 开始时加载、销毁时卸载；为空表示由别处加载 |
| `Event` | 循环环境声事件 |
| `Play On Start` | 默认开 |
| `Spatial Mix Rtpc` | 收到 SpatialBlend × 100（0 = 内部 2D，100 = 全 3D） |
| `Volume Rtpc`（可选） | 收到"贴近度"：内部 / 边界上 100，边界外 `Volume Falloff Distance`（默认 40 m）处降到 0 |
| `Secondary Rtpc`（可选） | 收到次声源权重 × 100（0 = 一个声源，100 = 两个） |
| `Listener Override` | 为空时取第一个启用的默认 `AkAudioListener`，再退回 `Camera.main` |

**`PolygonAmbienceVisualizer`**（调试，仅 Play 模式）：地面轮廓、每个声源一根光柱（绿 = 主、黄 = 次，跟随过渡滑动）、左上角 HUD、边距离 / 口区判定面板、最近两条边高亮与边编号标签。

---

## 4. 几何算法（`PolygonMath`）

全部为无 GC 的静态函数，输入任意绕序的简单多边形。

### 4.1 内外判定与距离
- 偶奇规则射线法；有符号距离 `s = inside ? -d : d`。
- 最近点：逐边投影求最近点，跳过零长边。

### 4.2 凹口（形状确定时预计算，游戏中不变）
1. **凹口顶点**（`FindNotchVertices`）：按多边形绕序，前后相邻（跳过重复点）的转向为反向的顶点；近似共线（相对容差 1e-4）不算。
2. **凹口**（`FindNotches`）：在每个 **凸顶点** 处把边界切开，由两条以上的边组成的一段就是一个凹口；它的 **首边和尾边是两面墙**。
   - 五角星凹口：两面墙在凹口顶点相交。
   - C 形开口：两面墙是上下两条臂，后墙夹在中间。
3. **口区**（`InMouth`）：玩家同时位于两面墙的 **外侧半平面**（`FacesPoint`），即"正对着凹口"。口区边界是两面墙的延长线，选中 Area 时 Gizmo 会画出来。

### 4.3 声源选择（`FindSources`，每帧）
1. 先求离玩家最近的边界点，作为默认的单个声源。
2. 若玩家在多边形 **内部**，或输出缓冲只有 1 个位置 → 返回 1 个。
3. 遍历所有凹口，保留满足以下全部条件的：
   - 玩家在其口区内；
   - 两面墙上的最近点都 **可见**（`IsVisible`：玩家到该点的线段不穿过多边形其它边）；
   - 两个点相距大于合并距离（0.05 m，例如都落在凹口顶点上时算一个）。
4. 有多个凹口满足时，取 **两面墙距离之和最小** 的那个。
5. 有结果 → 2 个声源（近的在前）；否则 → 1 个声源（第 1 步的最近点）。

复杂度：O(n) 求最近点 + O(凹口数 × n) 可见性检查；n 为数百时每帧开销可忽略。

### 4.4 可行性数据（默认形状 8 m，形状外 6 m 内约 6800 个采样点）

| 指标 | 口区方案（采用） |
|---|---|
| 三个凹口前方"能同时看到两面墙"的扇形区域内判定为 2 个声源 | 100% |
| 六边形一侧（凸部分）误判为 2 个声源 | 0 / 2833 |
| 次声源被形状挡住 | 0 |
| 次声源距离 > 主声源 3 倍 | 856（见 §9 已知边界） |
| 左右镜像位置的判定一致 | 是（单测覆盖） |

### 4.5 设计演进（被否决的方案）

| 版本 | 规则 | 问题（数据） |
|---|---|---|
| v1 | 沿周长的距离局部极小点 + 次声源距离比 + 视线过滤 + 数量上限 | 参数多、不直观；用户要求改为"按凹口判定" |
| v2 | 最近两条边属于同一凹口 → 2 个 | 站在凹口里稍偏一侧时，**身边细尖角的背面** 比对面的墙更近，凹口扇形内只有 37–40% 判定为 2 个 |
| v3 | v2 + 只比较正面朝向玩家的边 + 可见性 + 顶点并列 | 扇形内 100%，但尖角外侧大量出现远处次声源；被用户撤销 |
| v4（分析未实现） | v2 + 不成凹口时再看两条边的相邻边 | 扇形内 100%，但六边形一侧误判 846 / 2833、次声源被遮挡 896 次，只看一层相邻边也覆盖不了多段墙 |
| **v5（采用）** | **口区 + 可见性**（§4.3） | 见 §4.4 |

### 4.6 默认形状（`DefaultShapeGenerator`）
9 个顶点，CCW，外接半径 1，中心在原点（+Y → 世界 +Z）：

| 顶点 | 位置 | 说明 |
|---|---|---|
| v0–v3 | 正六边形 0°、60°、120°、180° | 上半部分，全为凸角 |
| v4 | 198°，半径 = innerRatio | 凹口（六边形左侧与左尖角之间） |
| v5 | 234°，半径 1 | 左下尖角 |
| v6 | 270°，半径 = innerRatio | 凹口（两尖角之间） |
| v7 | 306°，半径 1 | 右下尖角 |
| v8 | 342°，半径 = innerRatio | 凹口（右尖角与六边形右侧之间） |

边 Ei = vi → vi+1。三个凹口的墙：E3+E4、E5+E6、E7+E8。

---

## 5. 运行时驱动

### 5.1 Wwise Emitter 生命周期

| 时机 | 行为 |
|---|---|
| `Awake` | 取 Area，预分配 `AkPositionArray(2)`；发现 `AkGameObj` 时打警告 |
| `Start` | `Play On Start` 时 `Play()` |
| `Play()` | 声音引擎未初始化 → 返回 false，`LateUpdate` 中重试（`AkInitializer` 可能晚于本组件启动）。否则 `RegisterGameObj` → 加载 Bank → **先推一次位置与 RTPC** → `Event.Post`（带 `AK_EndOfEvent` 回调） |
| `LateUpdate` | 每帧推送（§5.3） |
| `OnDestroy` | `Event.Stop` → `UnregisterGameObj` → 卸载自己加载的 Bank → `Dispose` 位置数组 |

### 5.2 声源过渡（`SourceTransition`，核心层，Emitter 与 Visualizer 各持一份）
- **数量变化**（进入 / 离开口区）：次声源权重 0 ↔ 1 线性变化，时长 = `Transition Time`。次声源位置从主声源方向绕玩家滑到自己的位置（权重 0 时两点重合，听感等于一个声源）。权重 × 100 发给 `Secondary Rtpc`。
- **换边**：按 **边号** 判断，不看移动距离。与上一帧 **同一条边或共享顶点的相邻边**（跳过零长边，`PolygonMath.EdgesTouch`）→ 本来就连续，直接跟随；**不相邻** → 从当前听到的位置绕玩家滑到新位置（方向角插值 + 距离插值），时长同上。
- **角色保持**：两个声源各自对应一个槽位，按"仍在原边或其相邻边上"匹配；只有边号无法区分时才用距离。两个变一个、而剩下的是原次声源时，交换槽位，让另一个淡出，避免主声源跳变。
- 首帧直接到位，不做过渡。

### 5.3 每帧推送
```
L        = 监听器世界坐标
q        = area.Query(L, sources)                 // §4.3
count    = transition.Apply(L, sources, q, area.WorldPolygonXZ, dt, area.TransitionTime)
positions.Reset(); 每个声源 Add(位置, 朝向玩家的水平方向, up)
SetMultiplePositions(gameObject, positions, count, AkMultiPositionType_MultiDirections)
Spatial Mix RTPC = q.SpatialBlend × 100           // 值变化时才发
Volume RTPC      = (1 − clamp01(max(q.SignedDistance, 0) / VolumeFalloffDistance)) × 100
Secondary RTPC   = transition.SecondaryWeight × 100
```

边界处不跳变：边界上 SpatialBlend = 0（纯 2D），向外 `Blend Distance` 米内才过渡到全 3D；内部只返回 1 个最近点，跨边界时位置连续。

### 5.4 调试可视化
- **Gizmo**：轮廓（选中时不透明）；监听器 → 每个声源的连线（绿 / 黄）；选中时凹口顶点小方块 + 口区边界射线。
- **Inspector**：凹口数量；当前使用的调试监听器；Scene 视图读数（内外、3D 百分比、声源数）。
- **Visualizer 面板**：每条边的距离、正面 / 背面、属于哪个凹口；每个凹口是否在口区、两面墙是否可见、距离和；最终判定。面板数据直接来自 `FindSources`，与音频一致。

---

## 6. Wwise 工程配置（FPS-Demo 现状）

| 对象 | 设置 |
|---|---|
| Event / Bank | `Play_Ambience_Playlist`（Music Playlist Container `Ambience Playlist`，无限循环）/ SoundBank `Music` |
| Positioning | **3D Spatialization = Position**；输出到 Main Audio Bus |
| Game Parameter `Spatial_Mix` | 0–100，初始 0 → RTPC：Speaker Panning / 3D Spatialization Mix，(0, 0) → (100, 100)，Log3 |
| Game Parameter `Volume_Attenuation` | 0–100，初始 100 → RTPC：Volume，(0, −200 dB) → (100, 0 dB)，Exp1 |
| Game Parameter `Secondary_Blend` | 0–100，初始 0 → RTPC：Volume，(0, 0 dB) → (100, −3 dB)，线性（两个方向同时出声时略压音量，按听感再调） |
| Attenuation / Spread | 未使用（距离衰减由 `Volume_Attenuation` 驱动） |

`Secondary_Blend` 与 RTPC 曲线通过 WAAPI（HTTP，`127.0.0.1:8090`）创建；SoundBank 通过 WAAPI / `WwiseConsole generate-soundbank` 生成。

---

## 7. 场景集成（FPS-Demo）

### 7.1 测试场景 `Assets/Scenes/Test/PolygonAmbienceTest.unity`
- 100 × 100 m 网格地面；Starter Assets 第一人称玩家，出生点 (0, 0, −16)；原点 8 × 8 m 默认形状 + Visualizer + Wwise Emitter。
- 预制体实例上的两处修正（不改资源）：`PlayerCapsule` 层改为 `Ignore Raycast`（第 8 层 `FirstPersonOverlay` 不与 Default 碰撞，会穿地坠落）；`PlayerFollowCamera.TrackingTarget` 补为 `PlayerCameraRoot`（Cinemachine 3 升级后丢失）。

### 7.2 GameScene
- 普通场景对象 `Polygon Ambience Area`（非 Ghost、非 SubScene），位置 (−2.72, 0, −13.99)，挂 Area + Visualizer + Wwise Emitter。需经 MainMenu → Host / Join 进入。

### 7.3 FPS-Demo 内的配套修改（不属于包）
| 文件 | 修改 |
|---|---|
| `Assets/Prefabs/PlayerGhosts/MainCamera.prefab` | 加 `AkAudioListener`；加 `CameraFieldOfView` |
| `Assets/Scripts/Gameplay/Player/PlayerGhost/PlayerGhost.cs` | `CreateClientCamera()`：继承 MainMenu `Main Camera` 的 FOV；关闭其它 `AkAudioListener` |
| `Assets/Scripts/Gameplay/GameCamera/CameraFieldOfView.cs` | 新增：Inspector 可调 FOV（20–120°） |
| `Assets/Wwise/MonoBehaviour/Editor/AkGameObjectInspector.cs` | `DefaultHandles.Hidden` 改用 `UnityEditor.Tools.hidden`（Wwise 升级后需重打） |

---

## 8. 验收与验证结果

### 8.1 编译与单测（Unity CLI 驱动 live Editor）
- `recompile_status`：`completed`，`failed: false`。
- **43 / 43 EditMode 测试通过**，覆盖：
  - 默认形状：顶点、绕序、凹口位置、innerRatio = 1 时无凹口。
  - 内外判定与有符号距离；非均匀缩放；Transform 平移 / 旋转 / 缩放。
  - 凹口与口区：`FindNotches`（星形凹口、C 形开口）、`InMouth`。
  - 声源选择：凹口内对称两个声源、偏离中线仍为两个、尖角外看进侧凹口、六边形一侧只有一个、C 形开口两个、C 形外侧一个。
  - 全局约束：被遮挡的墙永不成为声源；左右镜像位置判定一致。
  - 退化输入：少于 3 个顶点、零长边。
  - 过渡：数量渐入渐出、不相邻换边滑动、同边 / 相邻边直接跟随（含跨下标 0）、次声源换墙不掉音量、剩下的是原次声源时交换槽位、角色翻转保持。
  - Area：资源变化重建缓存、空资源、SpatialBlend 斜坡。

### 8.2 Play 模式实测
| # | 操作 | 结果 |
|---|---|---|
| R1 | 测试场景：中心 / 尖角外 1 m / 出生点 | Spatial_Mix 0 / 50 / 100；Unity 发出值与 Wwise `GetRTPCValue` 读回值一致 |
| R2 | 各凹口内、偏离中线 | 2 个声源，面板与 Emitter 判定一致 |
| R3 | 六边形上方 / 两侧 | 1 个声源 |
| R4 | 进出凹口（过渡时间调为 8 s 采样） | Secondary_Blend 14 → 42 → 70 → 98，离开 86 → 58 → 30；主声源不动 |
| R5 | 瞬移到形状另一侧（E0 → E2，不相邻） | 主声源绕玩家滑过 (6.8, 2.0) → (2.8, 1.0) → (−4.9, 1.4) → (−6.8, 2.0) |
| R6 | 尖角外横移（次声源 E3 → E6，不相邻；主声源 E4 → E5，相邻） | 次声源滑动、Secondary_Blend 保持 100；主声源停在尖角 |
| R7 | 同一条边上移动 | 直接跟随，无过渡 |
| R8 | MainMenu → Host 进入 GameScene | 唯一启用的 `AkAudioListener` 是 `MainCamera_0`；事件在播放；`AkGameObj` 未被自动添加；控制台无错误 |

### 8.3 尚未验证
- 主观试听（方向感、过渡是否自然、`Secondary_Blend` −3 dB 是否合适）。
- Wwise Profiler 中确认始终只有 **1 个 voice**、3D Game Object Viewer 中的位置显示。
- 运行时修改 `Size` / 形状资源后的过渡表现（缓存会重建，边号可能整体变化）。

---

## 9. 已知边界

1. **只看 XZ 平面、无限高**；Transform 的 X / Z 轴旋转会被投影到 XZ，不应倾斜放置。
2. **最多 2 个声源**；多段墙的深凹口（如 C 形）只在两面侧墙上出声，后墙不会成为声源。
3. **口区无限延伸**：离凹口很远时次声源可能比主声源远很多（§4.4 中 856 个采样点超过 3 倍），听感会变宽。尚未设距离上限。
4. **可见性只考虑多边形自身**，不考虑场景几何；没有遮挡、衍射、房间。
5. **同一 voice 内无法单独调某个声源的音量**；`Secondary_Blend` 只能整体补偿。
6. **滑动过渡沿方向角插值**：相差接近 180° 时滑动方向不确定，过程中会经过中间方向。
7. 多个区域各自独立，重叠时两个都会响；无优先级 / 互斥。
8. 监听器取第一个启用的默认 `AkAudioListener`，不支持分屏多监听器。
9. 多边形需为 **简单多边形**（不自交）；`PolygonShape` 目前只检查面积非零，不检查自交（Phase 2 Designer 负责）。
10. 回到主菜单后，菜单相机上的 `AkAudioListener` 不会自动重新启用（与项目原有 `AudioListener` 处理一致）。
11. CLI 截图拍不到 OnGUI 面板，调试面板需在 Game 视图里人工查看。

---

## 10. Phase 2：多边形绘制工具（Polygon Shape Designer）

### 10.1 入口与技术选型
- 菜单 `Window/Audio/Polygon Shape Designer`；`PolygonShape` 资源 Inspector 上提供 "Open in Designer" 按钮。
- **UI Toolkit EditorWindow**。画布为自定义 `VisualElement`，在 `generateVisualContent` 中用 `MeshGenerationContext.painter2D` 绘制（`BeginPath / MoveTo / LineTo / ClosePath / Fill / Stroke`）。
- 输入用 `PointerDownEvent / PointerMoveEvent / PointerUpEvent` + `CapturePointer`。

### 10.2 工具
| 工具 | 行为 |
|---|---|
| **Pen（点击落点）** | 每次点击加一个顶点；点击首顶点 10 px 吸附半径内 → 闭合；也可按 Enter 或 "Close" |
| **Freehand（自由画笔）** | 按住拖动采样，松开后 Ramer–Douglas–Peucker 简化（容差滑杆，默认 4 px）；终点距起点 ≤ 吸附半径自动闭合，否则提示并提供 "Auto-close" |
| Select / Move | 拖动顶点；Shift 多选 |
| Insert / Delete | 边上插入顶点 / 删除顶点（不少于 3 个） |
| Grid / Snap | 网格显示与吸附 |
| Presets | 默认形状 / 正 n 边形 / 矩形 |
| **凹口预览**（新增） | 画布上标出凹口顶点、两面墙与口区，与运行时 `FindNotches` 一致 |

### 10.3 "只能是闭合多边形"的强制规则
Save / Place in Scene 仅在以下全部满足时可用，不满足时标红并说明原因：
1. 已闭合；2. 顶点数 ≥ 3；3. **简单多边形**（不相邻边不相交，O(n²)）；4. 无零长边、面积 > 阈值；5. 保存时统一为 CCW 并归一化到 [−1, 1]。

### 10.4 输出与放置
- **Save**：写入 / 覆盖 `PolygonShape` 资源（默认 `Assets/Audio/PolygonShapes/`），支持 Undo。
- **Place in Scene**：复用 `PolygonAmbienceMenuItems.CreateZone`，`Shape Source = Asset`，`Size` 按画布尺寸换算并选中。
- 放入场景后大小可调：Inspector `Size`、Scene 视图 X / Z 手柄（已实现），兼容 Transform 缩放与旋转。

### 10.5 Phase 2 验收
- 画 C 形并放入场景：站在开口里有 2 个声源，分别在上下两臂上（Phase 1 已有单测覆盖该几何）。
- 画 "8" 字形（自交）→ 无法保存，交点标红；未闭合笔画 → 无法保存。
- 修改已保存资源后，场景中引用它的所有区域实时更新（`PolygonShape.Version` 已支持）。
- 手绘形状经 RDP 简化后，凹口判定稳定（多段墙按 §4.2 合并为一个凹口）。

---

## 11. 实施计划

| 步骤 | 内容 | 状态 |
|---|---|---|
| 1 | 几何核心 + 单测 | ✅ 2026-12-01 |
| 2 | `PolygonShape`、`PolygonAmbienceArea`、Inspector、尺寸手柄、菜单 | ✅ 2026-12-01 |
| 3 | 测试场景、试听点 = 第一人称相机、`PolygonAmbienceVisualizer` | ✅ 2026-12-01 |
| 4 | Wwise 工程配置（GP / RTPC / Bank）与 Wwise Emitter | ✅ 2026-12-02 |
| 5 | FPS-Demo 集成：玩家相机监听器、GameScene 放置、FOV、Wwise Inspector 补丁 | ✅ 2026-12-02 |
| 6 | 次声源规则迭代（§4.5）、默认形状调整、边距离面板 | ✅ 2026-12-02（口区方案） |
| 7 | 声源过渡：数量渐变、按边号判定的换边滑动 | ✅ 2026-12-02 |
| 8 | 主观试听、Profiler 确认单 voice | ⬜ 待用户 |
| 9 | 发版：`Samples~`、v0.1.0 tag、推送 GitHub、替换 README 中的 `<owner>` | ⬜ 待用户确认 |
| 10 | Phase 2：Designer 窗口 | ⬜ |

每一步以 live Editor 的 `recompile_status`、测试结果和 Play 模式探针为准，不以"源码改完"作为完成标志。

---

## 12. 待定问题

| # | 问题 | 现状 |
|---|---|---|
| Q1 | 次声源是否需要距离上限（例如超过主声源 N 倍不出现） | 待试听后决定（§9-3） |
| Q2 | 换边滑动是否需要一个 RTPC（例如滑动期间略压音量） | 未实现，可按需加 |
| Q3 | 接入 Spatial Audio（Diffraction）后 | 开启 Diffraction 时 Wwise 强制 MultiDirections，与本设计兼容；需验证 `SetMultiplePositions` 与 `AkRoomAwareObject` 的交互 |
| Q4 | 多个区域重叠时是否互斥 | 本期各自独立；如需要，后续加 Manager |

---

## 13. 参考
- 本机 Wwise SDK 帮助 `SDK/Help/WwiseSDK-Windows.chm` → *Integration Details – 3D Positions → Setting multiple positions for a single game object*
- 本机 Wwise Authoring 帮助 `Authoring/Help/WwiseHelp_en.chm` → *Defining positioning → Crossfading speaker panning and 3D spatialization*
- `SDK/include/AK/SoundEngine/Common/AkSoundEngine.h`（`SetMultiplePositions`、`SetPosition`）
- Integration 源码：`Assets/Wwise/API/Runtime/AkUnitySoundEngine.extensions.cs`（自动注册钩子）、`Assets/Wwise/MonoBehaviour/Runtime/AkGameObj.cs`（`Update → SetObjectPosition`）、`Assets/Wwise/MonoBehaviour/Runtime/AkAmbient.cs`（官方多位置用法参考）
- Audiokinetic Blog: [Positioning Revamped in Wwise 2018.1](https://www.audiokinetic.com/en/blog/out-with-the-old-in-with-the-new-positioning-revamped-in-wwise-2018.1/)
- Audiokinetic Q&A: [SetMultiplePositions multidirection only applying the last position](https://www.audiokinetic.com/qa/1595/setmultiplepositions-multidirection-applying-position)
- Unity: [MeshGenerationContext.painter2D](https://docs.unity3d.com/ScriptReference/UIElements.MeshGenerationContext-painter2D.html)
