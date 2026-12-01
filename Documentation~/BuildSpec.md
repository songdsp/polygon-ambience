# Polygon Ambience（多边形环境声）Build Spec

- 状态：Draft v1（2026-12-01）
- 目标引擎：Unity 6000.5.10f1 · URP 17.5 · Netcode for Entities 6.5
- 音频中间件：Wwise 2025.1.11.9262，Unity Integration v21（`AkUnitySoundEngine` API）
- 范围：Phase 1 运行时组件 + 默认五角星；Phase 2 编辑器多边形绘制工具

---

## 0. 目标与非目标

### 目标
1. 在场景中以一个点（GameObject 的 Transform）为中心放置一个 **XZ 平面上的多边形区域**。
2. **玩家在多边形内**：环境声为 **2D**（Speaker Panning，无方位感、无距离衰减）。
3. **玩家在多边形外**：环境声为 **3D**，声源位于 **多边形边界上离玩家最近的点**。
4. **凹多边形**：当玩家处在凹口里（例如五角星两只角之间）时，把 **离玩家最近的两条边上的最近点** 同时作为声源。
5. Phase 1 默认形状为 **五角星**，大小可按 X / Y（世界 X / Z）分别缩放。
6. Phase 2：编辑器内的 **画布绘制工具**，只允许保存 **闭合、简单（不自交）的多边形**，放入场景后大小可调。

### 非目标（本期不做）
- 多个多边形区域之间的叠加/互斥逻辑（每个实例独立工作）。
- Wwise Spatial Audio（Room / Portal / Diffraction）集成。场景当前没有 AkRoom。
- 网络同步：该组件是 **纯客户端表现层**，不进 Ghost、不在服务器运行。
- 带孔洞的多边形（polygon with holes）。

---

## 1. 工程现状（调研结论）

| 项 | 结论 | 证据 |
|---|---|---|
| 音频管线 | **Wwise**。`Assets/Scripts/Audio/*`（SoundSystem / SoundEmitter）是 Unity 原生 AudioSource 体系，本功能 **不使用**。 | `WeaponData.cs:44` 使用 `AK.Wwise.Event` |
| 监听器 | MainMenu 场景的 `Main Camera` 上挂 `AkAudioListener`（`isDefaultListener: 1`）。该相机由 `MainCameraSingleton` 持有，`MainCameraSystem`（ECS, ClientSimulation, PresentationSystemGroup）每帧把它移到本地玩家的第一人称相机位置。 | `MainMenu.unity`, `MainCameraSystem.cs`, `MainCameraSingleton.cs` |
| 推论 | **监听器位置 = 玩家位置**，组件只需读默认 Listener 的 Transform，**无需接触 ECS**。 | — |
| GameScene | 自身没有 `AkAudioListener`（Editor 中直接打开 GameScene Play 时没有监听器）。可见几何包围盒约 47 m × 37 m，中心 ≈ (2, 8, −13.6)。 | `eval_file` 场景检查 |
| Wwise 工程 | 只有 1 个武器 Event、1 个 SoundBank `SFX`，**没有任何环境声内容**、没有 Game Parameter。 | `GeneratedSoundBanks/Windows/SFX.txt` |
| 预编译符号 | 定义了 `WWISE_2024_OR_LATER`；**未定义** `WWISE_AUDIO_SUPPORTED`。GhostBridge 中以该符号包裹的 Wwise 代码是样例遗留的死代码。新组件 **不得** 依赖 `WWISE_AUDIO_SUPPORTED`。 | `ProjectSettings.asset` |
| GhostSpawner | 编辑期会从 Ghost 预制体上剥离 `AkEvent` / `AkAmbient`。新组件 **不能放在 Ghost 预制体上**，只放在普通场景对象上。 | `GhostSpawner.cs:321` |
| 编译基线 | Editor `recompile_status`：`idle`，`failed: false`，0 errors。 | `unity cmd recompile_status` |

---

## 2. Wwise 行为依据（来自本机 Wwise 2025.1.11 SDK / Authoring 帮助）

> 在线文档（audiokinetic.com public-library）对自动抓取返回 403，以下内容摘自本机安装的
> `SDK/Help/WwiseSDK-Windows.chm`、`Authoring/Help/WwiseHelp_en.chm` 与 `AkSoundEngine.h`。

### 2.1 多位置：`SetMultiplePositions` + `MultiDirections`
- `SetMultiplePositions()`："Setting multiple positions on a single game object is a way to simulate multiple emission sources while using the resources of only one voice."
- **MultiSources**："the different sound volumes are added … increases the chance of clipping."
- **MultiDirections**："the volume played in each speaker is the maximum in each direction … guarantees that there will be no clipping."
- 区域声（area sounds）的官方推荐做法就是 **MultiDirections + Spread + 距离衰减**。
- "Calling `SetMultiplePositions()` with only one position is the same as calling `SetPosition()`."
- 开启 Diffraction 的声音一律按 MultiDirections 处理。

**决策**：使用 `AkMultiPositionType.MultiPositionType_MultiDirections`。凹口处两个点到玩家距离相近时，不会因为叠加而突然变响（MultiSources 会叠出约 +3 dB），只会变宽，这正是"两边都有声"的预期。

### 2.2 2D ↔ 3D：Speaker Panning / 3D Spatialization Mix
- "If the 3D Spatialization is not set to None, then the Speaker Panning / 3D Spatialization Mix slider becomes available. **At 0, there is no 3D Spatialization; at 100, there is no Speaker Panning.** All values in between … produce a relative combination."
- 官方示例就是用 RTPC 驱动该滑杆，实现"车内 2D 音乐 → 车外 3D"的平滑过渡。
- 代价：过渡区内两种定位都要计算，CPU 略增（可忽略）。

**决策**：不切换 Event、不做两份 2D/3D 素材，而是 **一个 3D 声音 + 一个 RTPC 驱动 Mix 滑杆**。RTPC 按 **game object 作用域** 设置，多个多边形互不干扰。

### 2.3 Integration 层注意点（读源码确认）
- `AkGameObj.Update()` 会在 Transform 变化时调用 `SetObjectPosition()`（单点），**会覆盖** 我们设置的多位置。社区问答里"MultiDirections 只生效最后一个位置"的问题也是这个原因。
- `AkUnitySoundEngine.extensions.cs` 的 `PreGameObjectAPICallUserHook`：任何以 GameObject 为参数的 API（包括 `Event.Post`），如果该对象 **不在已注册列表**，会 **自动 AddComponent<AkGameObj>**。
- **决策**：组件在启用时 **自己调用 `AkUnitySoundEngine.RegisterGameObj(go, name)`**。注册后该 ID 进入 `RegisteredGameObjects`，自动注册钩子不会再添加 `AkGameObj`，位置 **完全由本组件掌控**。禁用时 `UnregisterGameObj`。
- 已注册对象默认使用 Default Listeners（MainMenu 相机上的 `AkAudioListener`），无需 `SetListeners`。
- `AkPositionArray` 持有非托管内存：**预分配**（容量 = MaxEmitters）、每帧 `Reset()` 复用、`OnDestroy` 时 `Dispose()`。`Add(AkVector64, forward, up)` 中 forward/up 必须是归一化向量。

---

## 3. 架构

### 3.1 分发与集成标准（UPM Git 包）

> 2026-12-01 决定：本功能做成 **独立 Git 仓库 = 一个 UPM 包**，任何 Unity 6 工程都能通过 git URL 安装；
> 安装后从菜单 **Component → Audio → Polygon Ambience** 或 **GameObject → Audio → Polygon Ambience** 直接放入场景。
> FPS-Demo 只是这个包的一个 **消费工程 / 测试工程**。

#### 3.1.1 仓库布局（仓库根 = 包根）

```
polygon-ambience/                                   ← git 仓库根目录
├── package.json
├── README.md  CHANGELOG.md  LICENSE.md
├── Runtime/
│   ├── PolygonAmbience.asmdef                      核心层：无 Wwise 依赖
│   ├── PolygonMath.cs  StarShapeGenerator.cs       纯几何（第 1 步已完成）
│   ├── PolygonShape.cs                             ScriptableObject：归一化顶点
│   └── PolygonAmbienceArea.cs                      形状 / 大小 / Gizmo / 几何查询
├── Runtime/Wwise/
│   ├── PolygonAmbience.Wwise.asmdef                defineConstraints: ["WWISE_2024_OR_LATER"]
│   │                                               references（按名称）: AK.Wwise.Unity.API,
│   │                                               AK.Wwise.Unity.API.WwiseTypes, AK.Wwise.Unity.MonoBehaviour
│   └── PolygonAmbienceWwiseEmitter.cs              [RequireComponent(PolygonAmbienceArea)]，几何 → Wwise
├── Editor/
│   ├── PolygonAmbience.Editor.asmdef
│   ├── PolygonAmbienceAreaEditor.cs                Inspector + SceneView 缩放手柄
│   ├── PolygonAmbienceMenuItems.cs                 GameObject → Audio → Polygon Ambience Area
│   └── Designer/PolygonShapeDesignerWindow.cs      Phase 2
├── Editor/Wwise/
│   ├── PolygonAmbience.Wwise.Editor.asmdef         同样受 WWISE_2024_OR_LATER 约束
│   └── PolygonAmbienceWwiseMenuItems.cs            GameObject → Audio → Polygon Ambience (Wwise)
├── Tests/Editor/
│   ├── PolygonAmbience.Tests.asmdef                第 1 步的 14 个测试
│   └── PolygonMathTests.cs
├── Samples~/StarDemo/                              演示场景（平面 + 飞行相机 + AkAudioListener + 五角星）
└── Documentation~/BuildSpec.md                     本文档
```

#### 3.1.2 关键规则

| 规则 | 说明 |
|---|---|
| **核心层与 Wwise 层分离** | 几何、形状、Gizmo、编辑器工具都不依赖任何音频中间件。Wwise 只出现在 `*.Wwise` 两个程序集里。以后加 FMOD / Unity Audio 适配器时，只需要再加一个同级程序集。 |
| **Wwise 依赖用 define 约束，不写进 package.json** | Wwise Integration 通常以 `Assets/Wwise` 方式安装，不是 UPM 包，`package.json` 的 `dependencies` 和 asmdef 的 `versionDefines` 都探测不到它。Wwise Setup Wizard 会写入 `WWISE_2024_OR_LATER`（见 `AkWwiseSetupWizard.cs:37`），因此 `*.Wwise.asmdef` 设置 `defineConstraints: ["WWISE_2024_OR_LATER"]`：**没装 Wwise 的工程会静默跳过这个程序集，不报编译错**，核心层照常可用。 |
| **asmdef 按名称引用** | `"references"` 写程序集名，**不用 GUID**（GUID 在每个工程里不同）。 |
| **最低版本** | `package.json` 中 `"unity": "6000.0"`；Wwise Integration ≥ 2024.1（`AkUnitySoundEngine` API）。已在 2025.1.11 上验证。 |
| **命名空间** | `PolygonAmbience`（Wwise 层 `PolygonAmbience.Wwise`）。不用 FPS-Demo 的 `Unity.MP_FPS`，也不以 `Unity.` 开头。 |
| **不含工程特定代码** | 不引用 Netcode / ECS / FPS-Demo 的任何类型。监听器统一通过 `AkAudioListener.DefaultListeners` 获取，或用 `listenerOverride` 指定。 |
| **Wwise 工程内容不进包** | Event、RTPC、Attenuation 由使用者在自己的 Wwise 工程里建。组件上用 `AK.Wwise.Event` / `AK.Wwise.RTPC` 字段选择；README 写明设置步骤（§6）。可选：提供一个 WAAPI "一键创建" 编辑器按钮。 |

#### 3.1.3 菜单入口

| 入口 | 实现 | 行为 |
|---|---|---|
| 顶部菜单 **Component → Audio → Polygon Ambience → Area / Wwise Emitter**，以及 Inspector 的 Add Component 搜索 | 组件类上加 `[AddComponentMenu("Audio/Polygon Ambience/...")]` | 给 **当前选中的** GameObject 添加组件（没选中时 Unity 会把菜单置灰，这是 Unity 的行为） |
| 顶部菜单 **GameObject → Audio → Polygon Ambience (Wwise)**，以及 Hierarchy 右键菜单 | `[MenuItem("GameObject/Audio/Polygon Ambience (Wwise)", false, 10)]` | **新建** GameObject：放在 SceneView 视点处、挂 Area + Wwise Emitter、默认五角星 8×8 m、`Undo.RegisterCreatedObjectUndo`、自动选中、名称去重；右键时以右键的对象为父物体 |
| 同上，**GameObject → Audio → Polygon Ambience Area** | 同上 | 只挂 Area，不带音频（没有 Wwise 的工程也能用） |

组件的默认值写在 `Reset()` 里，无论从哪个入口添加，得到的都是同一个默认五角星。

#### 3.1.4 安装方式（写进 README）

```
Package Manager → + → Add package from git URL…
https://github.com/<owner>/polygon-ambience.git#v0.1.0
```
或在 `Packages/manifest.json` 中加入：
```json
"com.<owner>.polygon-ambience": "https://github.com/<owner>/polygon-ambience.git#v0.1.0"
```
- 需要本机 PATH 上有 git。私有仓库请用 SSH 地址（`git@github.com:<owner>/polygon-ambience.git#v0.1.0`）。
- `#v0.1.0` 是 git tag；按 SemVer 发版并同步 `package.json` 的 `version` 和 CHANGELOG。
- 在消费工程里跑包内测试：在 `manifest.json` 中加 `"testables": ["com.<owner>.polygon-ambience"]`。
- 示例场景：Package Manager → Polygon Ambience → Samples → Import "Star Demo"。

#### 3.1.5 开发方式

- 仓库独立放在 FPS-Demo 之外（建议 `E:\polygon-ambience`）。
- FPS-Demo 的 `manifest.json` 用本地路径引用：`"com.<owner>.polygon-ambience": "file:../../polygon-ambience"`（路径相对于 `Packages/` 目录）。本地 `file:` 包可以直接编辑，改动后 Editor 会实时重编译，而且 FPS-Demo 的用法与别人从 git 安装时完全一致。
- 同时在 FPS-Demo 的 manifest 加 `testables`，继续用 `unity cmd run_tests` 跑测试。
- 第 1 步的代码从 `Assets/Scripts/Audio/PolygonAmbience/` 连同 `.meta` 一起迁入包内，再删除 Assets 下的旧目录。

### 3.2 数据模型

**`PolygonShape : ScriptableObject`**
| 字段 | 类型 | 说明 |
|---|---|---|
| `points` | `Vector2[]` | **归一化** 顶点：以包围盒中心为原点、最大半边长 = 1（保持宽高比），**逆时针（CCW）** 顺序，不重复首点 |
| `sourceCanvasSize` | `Vector2` | 仅供 Phase 2 编辑器回显 |

**`PolygonAmbienceArea`（核心层）+ `PolygonAmbienceWwiseEmitter`（Wwise 层）**：下表的 Shape / Sources / Debug 字段归 Area，Audio / Listener 字段归 Wwise Emitter。两者都是 `[DisallowMultipleComponent]`；Area 用 `[ExecuteAlways]` 只为绘制 Gizmo。

> 第 2 步实现时的调整（2026-12-01）：`blendDistance` 归 **Area**，Area 直接输出与中间件无关的 `SpatialBlend`（0 = 2D，1 = 3D），各音频后端自己把它映射到 RTPC（Wwise 映射为 0–100）。Area 的对外接口：
> ```csharp
> PolygonAmbienceQuery Query(Vector3 listenerWorld, Span<Vector3> worldSources);
> // → SignedDistance（世界米，内负外正）、SpatialBlend（0..1）、SourceCount、IsInside
> ```
> 几何在 **世界 XZ** 上计算（缓存世界顶点，Transform / 形状 / 资源版本变化时重建），所以 Transform 的缩放与旋转都不会影响"米"的含义。内部时只返回 1 个最近边界点，保证跨越边界时位置连续。
| 分组 | 字段 | 默认值 | 说明 |
|---|---|---|---|
| Shape | `shapeSource` | `BuiltInStar` | `BuiltInStar` / `Asset` |
| | `starPoints` | 5 | n 角星的角数（3–12） |
| | `starInnerRatio` | 0.382 | 内/外半径比。正五角星 = cos72°/cos36° ≈ 0.382 |
| | `shapeAsset` | null | `PolygonShape` |
| | `size` | (8, 8) | **米**。归一化坐标 × size → 本地 X / Z。**X、Y 分别缩放**的入口 |
| | `height` | 0 | 0 = 无限高棱柱；>0 时声源 Y 被夹在 [baseY, baseY+height] |
| Audio | `playEvent` | — | `AK.Wwise.Event`，如 `Play_Polygon_Ambience` |
| | `stopEvent` | — | 可选；为空则 `StopAll(gameObject)` |
| | `spatialMixRtpc` | — | `AK.Wwise.RTPC`，如 `Polygon_SpatialMix` |
| | `blendDistance` | 2.0 m | 边界外 0→blendDistance 内 Mix 从 0 线性升到 100 |
| | `rtpcSlewMs` | 100 | `SetValue` 插值时长 |
| Sources | `maxEmitters` | 2 | 1–4。需求是 2 |
| | `secondaryDistanceRatio` | 2.0 | 次声源距离 ≤ 最近距离 × ratio 才保留 |
| | `requireLineOfSight` | true | 玩家→候选点的线段不得穿过多边形内部 |
| Listener | `listenerOverride` | null | 为空则取 `AkAudioListener.DefaultListeners.ListenerList[0]` |
| Debug | `drawDebug` | true | Gizmo + 运行时连线 |

缩放既支持 `size`，也兼容 Transform 的非均匀缩放与 Y 轴旋转。世界坐标统一由
`transform.TransformPoint(new Vector3(p.x * size.x, 0, p.y * size.y))` 得出。

---

## 4. 几何算法（`PolygonMath`）

所有计算在 **组件本地空间的 XZ 平面**（2D）进行：先 `InverseTransformPoint(listener)`，取 (x, z)，算完再变回世界坐标。

### 4.1 内外判定
- 偶奇规则（crossing number）射线法，O(n)。
- 有符号距离：`s = inside ? -d : d`，其中 d 为到边界的最短距离。

### 4.2 候选声源：边界距离函数的 **局部极小点**
天真的"取最近的两条边"在凸角处会失效：五角星尖角外侧，最近的两条边共享尖角顶点，两个"最近点"是同一个点；而在长直边旁边，"第二近的边"会是一个毫无意义的点。

正确的定义是：沿多边形周长，"到玩家距离"是连续函数，**取它的局部极小点**。这些点就是"从各个方向朝向玩家的那块边界"。

对每条边 i（Aᵢ→Aᵢ₊₁）求投影参数 tᵢ ∈ [0,1] 及最近点 Qᵢ：
1. `ε < tᵢ < 1−ε` → Qᵢ 落在边内部，是局部极小 → 候选。
2. `tᵢ ≤ ε` 且上一条边 `tᵢ₋₁ ≥ 1−ε` → 顶点 Aᵢ 是两侧边共同的最近点（凸角外侧），是局部极小 → 候选（只算一次）。
3. 其余情况（例如最近点落在凹角顶点、但相邻边内部有更近点）不是局部极小，丢弃。

筛选：
1. 按距离升序；第一个是主声源（距离 d₀）。
2. 去重：与已选点距离 < 0.05 m 的合并。
3. `requireLineOfSight`：玩家→候选点线段与多边形其它边（候选点所在边除外）有交点则丢弃。避免声音"穿过"星形的另一只角。
4. 保留 `d ≤ d₀ × secondaryDistanceRatio` 的点，最多 `maxEmitters` 个。

复杂度 O(n)（开启视线检查时为 O(n·k)），n ≤ 几百时每帧开销可忽略；零 GC（预分配缓冲）。

### 4.3 原型验证（Python，R = 8 m，r/R = 0.382）

| 玩家位置 | 在内部 | 声源 |
|---|---|---|
| 尖角外 4 m | 否 | 1 个：尖角顶点 (0, 8)，4.00 m |
| 两角之间的凹口中部 | 否 | **2 个，对称**，各 1.48 m |
| 刚出凹口 | 否 | 2 个，各 0.37 m |
| 偏一侧（两角之间，非对称） | 否 | 2 个，4.45 m / 4.53 m |
| 中心 | 是 | （2D 模式，位置不影响听感） |

结论：凹口里两侧出声，尖角外单点出声，与需求一致。实现后必须用 EditMode 单测固化这些用例（见 §8）。

### 4.4 五角星生成（`StarShapeGenerator`）
`2n` 个顶点，第 k 个（k = 0…2n−1）：θₖ = 90° + k·180°/n，半径 ρₖ = (k 为偶数 ? 1 : `innerRatio`)，点 = (ρₖ·cos θₖ, ρₖ·sin θₖ)。k = 0 为朝 +Y（世界 +Z）的尖角，角度递增即 CCW。输出已是归一化坐标，直接乘 `size`。

### 4.5 高度
- 内外判定只看 XZ。
- 声源 Y：`height == 0` 时 = 玩家 Y（垂直方向不产生额外衰减，像一面无限高的墙）；否则 `clamp(listenerY, baseY, baseY + height)`。

---

## 5. 运行时驱动（`PolygonAmbienceEmitter`）

### 5.1 生命周期
| 时机 | 行为 |
|---|---|
| `OnEnable` | 若 `!AkUnitySoundEngine.IsInitialized()` 或在 `UNITY_SERVER` / batchmode 下 → 禁用自身。否则 `RegisterGameObj(gameObject, name)`，构建本地顶点缓存，预分配 `AkPositionArray(maxEmitters)`，**先设置一次位置和 RTPC，再 `playEvent.Post(gameObject)`**（避免首帧从原点出声）。 |
| `LateUpdate` | 计算并推送（见 5.2）。 |
| `OnDisable` | `stopEvent.Post` 或 `AkUnitySoundEngine.StopAll(gameObject)`，再 `UnregisterGameObj`。 |
| `OnDestroy` | `positionArray.Dispose()`。 |
| `OnValidate` / shape 或 size 变化 | 标记顶点缓存 dirty。 |

时序说明：`MainCameraSystem` 在 ECS PresentationSystemGroup 中移动监听器，与 MonoBehaviour `LateUpdate` 同处 PreLateUpdate 阶段，先后不确定，**最多 1 帧延迟**，听感上可以接受。

### 5.2 每帧计算
```
L      = listener 世界坐标 → 本地 XZ
s      = signedDistance(L)                  // 内部为负
mix    = clamp01(max(s, 0) / blendDistance) * 100
pts    = selectSources(L)                   // §4.2；内部时取最近 1 个点即可
→ 若 pts 与上帧差异 < 1 cm 且 mix 变化 < 0.5：跳过推送
positionArray.Reset()
foreach p in pts: positionArray.Add(world(p), forward = normalize(L - p) 或 Vector3.forward, up = Vector3.up)
AkUnitySoundEngine.SetMultiplePositions(gameObject, positionArray, (ushort)pts.Count,
                                        AkMultiPositionType.MultiPositionType_MultiDirections)
spatialMixRtpc.SetValue(gameObject, mix)   // 带 rtpcSlewMs 插值
```

为什么边界处不会"啪"一下：
- 恰好在边界上（s = 0）时 mix = 0，纯 2D，此时声源方向无定义也无所谓。
- 往外走 `blendDistance` 米内才逐渐过渡到纯 3D。
- 同时 Attenuation 的 Spread 曲线在 0 m 处为 100%（见 §6），近距离本就是"包围感"。两个机制叠加，过渡连续。

### 5.3 调试可视化
- Gizmo（编辑态与运行态）：多边形描边，内部半透明填充，中心点图标。
- 运行时：玩家 → 每个声源点画线（主声源绿色、次声源黄色），并在 Scene 视图标出 Mix 值与内/外状态。
- 可选：用 `Debug.Log` 节流输出（每 0.5 s），供 `unity cmd console` 读取做自动化验证。

---

## 6. Wwise 工程配置（Authoring）

| 对象 | 名称 | 设置 |
|---|---|---|
| Game Parameter | `Polygon_SpatialMix` | Range 0–100，Default 0，Interpolation 可选 Slew Rate |
| Sound（Loop） | `Polygon_Ambience_Test` | **Phase 1 占位素材**：Tone Generator 插件的 Pink Noise（方向感最容易听辨），或用户提供的环境声 wav。Loop = Infinite |
| Positioning | — | Listener Relative Routing ✔；**3D Spatialization = Position**；3D Position = **Emitter**；Speaker Panning / 3D Spatialization Mix = **RTPC(`Polygon_SpatialMix`)**，线性 0→0、100→100 |
| Attenuation ShareSet | `Polygon_Ambience_Att` | Max Distance 40 m（覆盖场景约 47 m 宽）；Volume：0 m 处 0 dB → 40 m 处 −40 dB（自定义曲线）；**Spread：0 m 100% → 5 m 60% → 20 m 15%**；Focus 默认 |
| Event | `Play_Polygon_Ambience` / `Stop_Polygon_Ambience` | Play / Stop（Stop 带 0.5 s 淡出） |
| SoundBank | `Ambience`（新建） | 包含以上 Event；Unity 侧用 `AkBank` 或 Addressables 加载（沿用工程现有 `WwiseData/Bank` 流程） |

可选：WAAPI 已在工程设置里开启（`127.0.0.1:8080`），可以写一个 WAAPI 脚本自动创建以上对象，避免手工步骤。需要 Wwise Authoring 处于打开状态。

---

## 7. 场景集成与测试场景

> **已实现（2026-12-01）**：FPS-Demo 中的 `Assets/Scenes/Test/PolygonAmbienceTest.unity`：100 × 100 m 网格地面；Starter Assets 第一人称玩家 `NestedParent_Unpack`（出生点 (0, 0, −16)，面向 +Z，正对下方凹口）；原点处 8 × 8 m 五角星 + `PolygonAmbienceVisualizer`。
> 试听点 = 渲染相机（`Camera.main`，即玩家第一人称相机）。场景内对预制体实例做了两处修正（不改预制体资源、不改工程设置）：
> - `PlayerCapsule` 层级 8 → `Ignore Raycast`：FPS-Demo 把第 8 层定义为 `FirstPersonOverlay`，且该层**不与 Default 碰撞**，原层下玩家会穿过地面坠落。
> - `PlayerFollowCamera` 的 `TrackingTarget` 补为 `PlayerCameraRoot`：Starter Assets 升级到 Cinemachine 3 后该引用为空，相机停在原点。
> Play 模式实测：出生点 2 个声源（两个下尖角，各 10.63 m）；中心在内部 2D、1 个声源；上方凹口 2 个声源（2.47 / 2.48 m，分别在两臂上）。

1. **测试场景**：新建 `Assets/Scenes/Test/PolygonAmbienceTest.unity`，包含平面地面、一个 `AkAudioListener`（默认监听器）+ 简单 WASD 飞行相机、一个五角星 Emitter（size 8×8）。理由：GameScene 本身没有监听器，必须经 MainMenu → 联机流程才能听到，迭代太慢。
2. **GameScene 集成**：在 GameScene（非 Ghost、非 SubScene 烘焙对象）放一个 `PolygonAmbience_Star`，中心放在开阔区（可视包围盒中心 ≈ (2, y, −13.6) 附近，按地面高度调整），通过 MainMenu 正常进入游戏验证。
3. Dedicated Server（`ServerScene` / `UNITY_SERVER`）：组件自我禁用，不注册任何 Wwise 对象。

---

## 8. 验收标准与验证方法

### 8.1 编译与单测（通过 Unity CLI 驱动 live Editor）
- `unity cmd recompile_status` → `completed` / `up_to_date`，`failed: false`。
- 以 cursor 限定范围读取控制台：`unity --json cmd console -- --since $CUR --level error` → 0 条。
- `ls Library/ScriptAssemblies/PolygonAmbience.*.dll` 均存在且 mtime 为本次构建时间。
- EditMode 单测 `PolygonMathTests` 全部通过，至少覆盖：
  - 内外判定：凸 / 凹 / 顶点上 / 边上。
  - 尖角外 → 1 个声源且等于尖角顶点。
  - 凹口中线上 → 2 个声源，距离相等，且关于凹口中线对称。
  - 远离且无凹口（正方形外）→ 1 个声源。
  - `size = (2, 1)` 非均匀缩放后，最近点仍在缩放后的边上（误差 < 1e-4）。
  - 视线过滤：被另一只角挡住的候选点被剔除。
  - 退化：< 3 个顶点、零长边 → 不抛异常，返回 0 个声源。

### 8.2 运行时（Play Mode，测试场景）
| # | 操作 | 期望 |
|---|---|---|
| R1 | 站在星形中心 | Wwise Profiler → Game Object 3D Viewer：RTPC `Polygon_SpatialMix` = 0；听感无方位 |
| R2 | 从中心沿直线走出一只角的侧边 | Mix 在边界外 2 m 内从 0 平滑升到 100，无爆音或跳变 |
| R3 | 站在两只角之间的凹口 | 3D Viewer 中该 game object 显示 **2 个位置**，分别在两侧边上；左右两边都能听到 |
| R4 | 站在尖角正前方远处 | 1 个位置，位于尖角顶点 |
| R5 | 绕星形外圈走一圈 | 声源点沿边界连续滑动，声源数在 1 与 2 之间切换时无明显爆音 |
| R6 | Inspector 中运行时改 `size` 为 (12, 6) | Gizmo 与声源点立即跟随 |
| R7 | 禁用/启用组件 | 声音停止/重新开始；无 "Game object not registered" 报错；`AkGameObj` **未** 被自动添加 |
| R8 | Profiler 中查看 Voices | 无论几个声源，始终 **1 个 voice** |

---

## 9. Phase 2：多边形绘制工具（Polygon Shape Designer）

### 9.1 入口与技术选型
- 菜单 `Window/Audio/Polygon Shape Designer`；`PolygonShape` 资源 Inspector 上提供 "Open in Designer" 按钮。
- **UI Toolkit EditorWindow**。画布是一个自定义 `VisualElement`，在 `generateVisualContent` 回调中通过 `MeshGenerationContext.painter2D` 绘制：`BeginPath / MoveTo / LineTo / ClosePath / Fill / Stroke`。Unity 6000.x 官方 API，矢量抗锯齿，无需自己生成网格。
- 输入用 `PointerDownEvent / PointerMoveEvent / PointerUpEvent`，配合 `CapturePointer`。

### 9.2 工具
| 工具 | 行为 |
|---|---|
| **Pen（点击落点）** | 每次点击加一个顶点。点击在首顶点 10 px 吸附半径内 → **闭合**；也可以按 Enter 或点 "Close" 按钮闭合 |
| **Freehand（自由画笔）** | 按住拖动采样，松开后用 Ramer–Douglas–Peucker 简化（容差滑杆，默认 4 px）。松开时如果终点距起点 ≤ 吸附半径则自动闭合，否则提示"未闭合"并提供 "Auto-close" |
| Select / Move | 拖动顶点；Shift 多选 |
| Insert | 在边上点击插入顶点 |
| Delete | 删除选中顶点（不允许少于 3 个） |
| Grid / Snap | 网格显示与吸附开关，网格间距可调 |
| Presets | 从五角星 / 正 n 边形 / 矩形开始 |

### 9.3 "只能是闭合多边形"的强制规则
保存（Save / Place in Scene）按钮仅在以下全部满足时可用；不满足时画布中对应部分标红，并在状态栏说明原因：
1. 已闭合。
2. 顶点数 ≥ 3。
3. **简单多边形**：任意两条不相邻的边不相交（O(n²) 线段相交检测；n 通常 < 200）。
4. 无零长边（相邻顶点距离 > 1 px），面积 > 阈值。
5. 保存时自动统一为 **CCW** 顺序，并归一化到 [-1, 1]（保持宽高比）。

### 9.4 输出与放置
- **Save**：写入或覆盖 `PolygonShape` 资源（默认目录 `Assets/Audio/PolygonShapes/`），支持 `Undo`。
- **Place in Scene**：在 SceneView pivot 处（向下射线落到地面）创建 `PolygonAmbience_<名称>`，挂 `PolygonAmbienceEmitter`，`shapeSource = Asset`，`size` 初值按画布尺寸 ÷ 网格比例换算，并选中。
- **放入场景后大小可调**：
  - Inspector 的 `size` (X, Y)。
  - SceneView 自定义手柄（`PolygonAmbienceEmitterEditor.OnSceneGUI`）：包围盒四边中点的 X / Z 拖拽手柄，四角为等比缩放手柄。
  - 也兼容 Transform 缩放与旋转。

### 9.5 Phase 2 验收
- 画一个"C"形凹多边形并放入场景：站在 C 的开口里，3D Viewer 显示 2 个声源，分别在上下两臂上。
- 尝试画 "8" 字形（自交）→ 无法保存，交点标红。
- 未闭合的笔画 → 无法保存。
- 修改已保存资源后，场景中引用它的所有 Emitter 实时更新。

---

## 10. 实施计划

| 步骤 | 内容 | 验证 |
|---|---|---|
| 1 ✅ | Runtime / Tests asmdef + `PolygonMath` + `StarShapeGenerator` + 14 个 EditMode 单测（Editor asmdef 推迟到第 2 步） | 2026-12-01：编译 `completed, failed:false`；`run_tests` 14/14 通过 |
| 2 | `PolygonShape`、`PolygonAmbienceArea`（Gizmo、Inspector、X/Z 尺寸手柄、Scene 视图试听点预览）、Editor asmdef、GameObject / Component 菜单，不接 Wwise | Scene 视图可见星形，`size` 可调；新增 EditMode 测试通过 |
| 3 | Wwise 工程：GP / Sound / Attenuation / Event / Bank（手工或 WAAPI） | 生成 SoundBank |
| 4 | Emitter 接入 Wwise（注册、多位置、RTPC、生命周期） | §8.2 R1–R8 |
| 5 | 测试场景 + GameScene 放置 | 实机试听 |
| 6 | Phase 2：Designer 窗口 + SceneView 缩放手柄 | §9.5 |

每一步都以 live Editor 的 `recompile_status` 和 cursor 限定的控制台结果为准，不以"源码改完"作为完成标志。

---

## 11. 风险与待定问题

| # | 问题 | 建议 / 默认 |
|---|---|---|
| Q1 | 环境声素材 | **已定（2026-12-01）**：使用用户已建的 SoundBank `Music` / Event `Play_Ambience_Playlist`（无限循环）。第 4 步需在其 Positioning 上开启 3D Spatialization 并挂 `Polygon_SpatialMix` RTPC |
| Q2 | 多边形是否需要高度（棱柱）？ | **已定**：无限高。`height` 字段本期不实现 |
| Q3 | 次声源判定参数（ratio 2.0、视线过滤） | 先按默认值做，实测后调 |
| Q4 | 将来接入 Spatial Audio（Diffraction）后 | 文档说明开启 Diffraction 后强制 MultiDirections，与本设计兼容；但需要验证 `SetMultiplePositions` 与 `AkRoomAwareObject` 的交互 |
| Q5 | 多个多边形重叠时是否互斥 | 本期各自独立；如需"同时只响一个"，后续加一个 Manager |
| R1 | `AkGameObj` 被其它代码意外加到 Emitter 上会覆盖多位置 | `OnEnable` 检测到 `AkGameObj` 时打警告；R7 用例覆盖 |
| R2 | 监听器取不到（直接打开 GameScene Play） | 组件 Warning 一次并静默，不报错刷屏 |

---

## 12. 参考
- 本机 Wwise SDK 帮助 `SDK/Help/WwiseSDK-Windows.chm` → *Integration Details – 3D Positions → Setting multiple positions for a single game object*
- 本机 Wwise Authoring 帮助 `Authoring/Help/WwiseHelp_en.chm` → *Defining positioning → Crossfading speaker panning and 3D spatialization*
- `SDK/include/AK/SoundEngine/Common/AkSoundEngine.h`（`SetMultiplePositions`、`SetPosition`）
- Integration 源码：`Assets/Wwise/API/Runtime/AkUnitySoundEngine.extensions.cs`（自动注册钩子）、`Assets/Wwise/MonoBehaviour/Runtime/AkGameObj.cs`（`Update → SetObjectPosition`）、`Assets/Wwise/MonoBehaviour/Runtime/AkAmbient.cs`（官方多位置用法参考）
- Audiokinetic Blog: [Positioning Revamped in Wwise 2018.1](https://www.audiokinetic.com/en/blog/out-with-the-old-in-with-the-new-positioning-revamped-in-wwise-2018.1/)
- Audiokinetic Q&A: [SetMultiplePositions multidirection only applying the last position](https://www.audiokinetic.com/qa/1595/setmultiplepositions-multidirection-applying-position)、[How do I simulate a sound that is not a point sound source?](https://www.audiokinetic.com/qa/1177/how-do-i-simulate-a-sound-that-is-not-a-point-sound-source)
- Unity: [MeshGenerationContext (6000.5)](https://docs.unity.com/en-us/engine/6000.5/script-reference/unityengine/uielements/meshgenerationcontext)、[MeshGenerationContext.painter2D](https://docs.unity3d.com/ScriptReference/UIElements.MeshGenerationContext-painter2D.html)
