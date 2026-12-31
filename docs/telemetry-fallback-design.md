# Lock / Slip 的 Telemetry fallback：设计（1.3.2）

状态：owner 已批准（2026-12-30，含当日补充：借用时的正负号判断、默认写 NCalc 表达式）。标 **[call]** 的是实现方自己的决定，owner 可以改；其余是 owner 的要求或已确认的选择。

## 1. 目的

通过 SimHub External Sim 接口接入的游戏，Lock/Slip 可能完全没有输出。目标是让这些游戏自动用上自己的
`DataCorePlugin.GameRawData.WheelLock* / WheelSlip*`，数值范围自动检测，也可以按游戏手动修改。

反编译 `lib\SimHub.Plugins.dll`（9.13.2）得到的现状：

| Manifest | Slip | Lock |
|---|---|---|
| V1 | 声明 `SlipScale = 0.5`，但从不写 `FeedbackData.WheelSlip`，恒为 0 | 速度/转速估算 |
| V2 | 会写 `FeedbackData.WheelSlip`，但似乎没有声明 `WheelsSlip` 能力，插件很可能读不到（未在真实游戏中验证；读不到时由 Telemetry 接管） | 速度/转速估算 |
| V3，有 Slip 字段 | 正常（Precalibrated slip） | 选中 `DirectSlipFeedback` 分支，插件写死返回 0 |

External Sim 字段的官方约定是 0-1。属性名是 `DataCorePlugin.GameRawData.WheelLockFrontLeft` 等，与 owner 给出的一致。

**目标**：自动生效，不需要用户切换设置；只在原有来源不可用时启用；范围和来源按游戏保存。
**不做**：不新增源类型；不改 ShakeIt Built-in、Viper、Custom 的读取方式；Slip 不反向借用 Lock。
**不可接受**：现在正常的游戏输出发生变化；用户改过的范围被自动覆盖；Slip Angle 已学到的数据因 JSON 新字段而失效。

## 2. 方案

1. **放进 Layer 3 计算层，作为新分支。owner 选定。** 两种 Internal 类型和 Raw 后备都自动受益。代价：source 框仍显示插件自己的属性名。
2. 把四个 source 改写成 GameRawData 表达式：来源直接可见，但 source 设置不分游戏，且频道会变成 Custom。
3. 新增 Telemetry 源类型：最明确，但不是自动 fallback。

## 3. 选择顺序

Lock 和 Slip 各自判断：

1. **已知 tier / FeedbackData**：现有分支照旧，前提是它的输入是活的。
2. **Telemetry**：该游戏的 `lock` / `slip` 来源可用。
3. **现有估算**（速度/转速/踏板）。

**输入是否是活的**：分支所读的数组（WheelSlip、WheelRPS 或 WheelSpeed）本次会话中出现过非零值。能力标志不算证据。
- **这个判断只决定 Telemetry 能不能接管。**没有可用的 Telemetry 时，现有分支的输出完全不变（包括还没打滑时的 0），
  不会改走估算。唯一例外是下面的 `DirectSlipFeedback`。
- 已确认提供车轮速度/转速的游戏（`RatioConfirmed`），Raw Telemetry 这一层始终走第 1 步，因为它读的就是这些数据。
  Raw 层（Sensitivity Window、ShakeIt/Viper 的后备）仍按自己分支的输入判断。两层各自决定来源、学习 key 和提示。**[call]**
- 估算分支和 `NoBranchMatched` 没有车轮输入，视为不可用。
- `DirectSlipFeedback` 视为不可用。没有 Telemetry 时，跳过它继续选后面的分支，不再返回固定的 0。

**Telemetry 何时可用**：四个车轮都能读到有限数值，并且满足其一：JSON 里已有该游戏的来源；或行驶中（> 5 km/h）
累计 0.5 秒有非零值。一直为 0 的字段不会取代估算。**[call]**

FeedbackData 之后出现非零值时，立即回到第 1 步。

**读取中断**：按整个频道处理，不混用单个车轮的估算值。任何一轮读不到时，保持上一次的值最多 0.5 秒；仍未恢复，
整个频道退回第 1 或第 3 步，恢复后再切回。属性和脚本规则相同。**[call]**

**Lock 的来源**：优先 `WheelLock*`。四个 WheelLock 属性不存在时才借用 `WheelSlip*`。
属性存在但一直为 0 时不借用，继续用估算。**[call]**

**踏板过滤**（owner：踩了刹车 Slip 就不振；现有后处理能过滤的，源数据不重复处理）

现有后处理是 Normalized 层的触发阈值，未触发时输出 0：
- Lock：刹车 >= 20% 才触发。已经足够，**源数据不加刹车限制**，借用 Slip 时也一样。
- Slip：油门 >= 40% **或**刹车 >= 100% 才触发。只踩部分刹车时已被过滤，但有两种情况会漏过：刹车踩到 100%；
  刹车的同时油门 >= 40%。

因此只补这个缺口。**仅当以下条件全部成立时**，刹车 >= 2% 时 Slip 源数据为 0：
1. Slip 正在读 Telemetry；2. Lock 正在读 Telemetry，且是借用 Slip；3. 该 Slip 只有正数（两者读同一侧）；
4. 两者都是插件自己写的来源（用户改过表达式则以用户为准）。

有正负号的 Slip 已靠符号区分，不需要处理。现有阈值和其他游戏的行为不变。

## 4. 数值范围

### 换算

输出始终是 0-100，超出部分截断。

- 范围不跨 0：更接近 0 的一端输出 0，另一端输出 100。`-2, 0`：0 -> 0，-1 -> 50，-2 -> 100。
- 范围跨 0（如 `-1, 1`）：按绝对值，除以两端中较大的绝对值。**[call]**
- 之后套用 Raw Telemetry 现有的 0-20 km/h 渐入。灵敏度和 Start/End % 窗口不参与。**[call]**

范围作用于来源的**结果**：来源是表达式时，就是表达式算完之后的值。

### 自动检测

检测看的是**原始属性值**，只看行驶中的帧。S 是量程，1 或 100。轮速/车速类的数据，抱死侧最多到 1，打滑侧可以大于 1，
所以 `-1..1`、`-N..1`、`-1..N`、`0..N` 都要能识别。

- **量程**：默认 1。车速 >= 30 km/h 时 `|值| > 5` 累计 0.5 秒才改为 100（低速起步时轮速/车速本来就可能很大）。
  若有正负号，且抱死侧的峰值落在 0.5-1.05，则保持 1。
- **只有正数**：从未出现明显负数（`|值| > 0.05 S`，累计 0.5 秒）。Lock 和 Slip 都用正侧。
- **有正负号**：判断哪一侧是抱死，依次使用
  1. 踏板：刹车时（刹车 >= 10%、油门 < 10%、车速下降）的主要符号是抱死侧；给油时（油门 >= 30%、刹车 < 2%）的主要符号
     是打滑侧。各累计 1 秒且 80% 以上一致才有结论；只有一边有结论时，另一边取相反符号。
  2. 幅度：量程为 1 时，某一侧持续（累计 0.5 秒）大于 1.05，另一侧从未超过，则大于 1 的是打滑侧。
  3. 都没有结论：暂按“正数 = 打滑，负数 = 抱死”，不写入文件。
  踏板与幅度矛盾时以踏板为准。
- Lock 自己的 `WheelLock*` 若有正负号，用刹车时的主要符号。
- 超出量程的值（如打滑 1.8）由表达式截断到满值。

**何时算有结论（可以写入文件）**：读到 Telemetry 后累计行驶 30 秒，其中刹车和给油各至少 2 秒；若出现过负数，还要符号已有结论。
在此之前按当前推测正常输出。学习 key 由来源和范围决定，所以推测正确时，之前学到的数据直接沿用。**[call]**

阈值是 **[call]**，集中放在一个类的常量里。

### 自动值与用户值

- 用户在 UI 改过范围后，自动检测不再改范围；文件写 `xxxRangeAuto: false`，正负号仍由插件判断。范围超出表达式上限时放宽表达式，
  有负数端点时改为直接读属性。**[call]**
- 直接改 JSON 时，只要范围不是 `0,1`、`0,100` 之一，或表达式不是插件的固定写法，也按用户值处理。**[call]**
- 两个框都清空并 Apply：恢复自动检测。**[call]**

## 5. `QAdvanceFeedback.SlipAngleSource.json`

```json
{
  "id": "External_<guid>",
  "lock": [
    "Min(1.0, Max(0.0, -1.0 * [DataCorePlugin.GameRawData.WheelSlipFrontLeft]))",
    "...FrontRight", "...RearLeft", "...RearRight"
  ],
  "lockMin": 0,
  "lockMax": 1,
  "lockScriptType": "ncalc",
  "lockRangeAuto": true,
  "slip": [ "Min(1.0, Max(0.0, 1.0 * [DataCorePlugin.GameRawData.WheelSlipFrontLeft]))", "...", "...", "..." ],
  "slipMin": 0,
  "slipMax": 1,
  "slipScriptType": "ncalc",
  "slipRangeAuto": true
}
```

- 插件**一律写 NCalc 表达式**（owner）：`Min(S, Max(0.0, 符号 * [属性]))`，S 为 `1.0` 或 `100.0`，符号为 `1.0` 或 `-1.0`。
  范围相应是 `0,1` 或 `0,100`。
- 上例是借用 Slip 的 Lock；Lock 有自己的数据时用 `WheelLock*`。只写入正在用 Telemetry 的频道。
- 顺序固定为 FL、FR、RL、RR。`xxxRangeAuto` 是新增字段，表示范围由插件检测；用户在 UI 修改后为 `false`；没有该字段则整个来源归用户。**[call]**
- `xxxScriptType`：`property`、`javascript`、`ncalc`，不分大小写，四轮共用；缺省为 `property`。
- 所有类型的结果都按 min/max 换算到 0-100。用户的表达式若已输出 0-100，范围填 `0, 100`。
- 插件自己的固定写法由插件直接计算，结果与 NCalc 相同：不必每帧跑 8 次表达式引擎，引擎不可用时也能工作。
  其他表达式交给 SimHub 引擎。**[call]** 出错时按第 3 节“读取中断”处理。
- 用户写了来源，也仍然只在第 3 节第 2 步使用，不会压过已知 tier 或 FeedbackData。

**写入规则**
- 沿用现有匹配和 `Place` 规则。没有匹配时用当前游戏名新建一行；匹配到多游戏或通配符行时，把该游戏拆到自己的行，其余设置照抄。
- 设置完全相同的游戏仍会合并到同一行的 id 里；之后改其中一个会自动拆开，所以范围始终是 per-game 的。
- 首次检测有结论后写入；之后只在量程、符号或来源变化时再写。写文件在后台线程，不在数据线程。
- 文件无效时不写，检测结果只在内存里使用。
- 自动写入的借用行：以后游戏提供了 `WheelLock*`，则改用它并更新该行。
- 校验：四个来源齐全；min、max 要么都有且 min < max，要么都没有（= 自动检测）；脚本类型合法。通配符行允许只有 `lock` / `slip`。

**对 Slip Angle 的影响**
- 计算 Slip Angle 学习 key 的 `SettingsText` 不包含新字段，已学数据保留。合并判断则包含新字段。
- Slip Angle 页面的 Apply 和“恢复此游戏的来源”都保留 `lock` / `slip`。

## 6. 学习

- Telemetry 数据用单独的学习 key：在现有 Raw / Raw Telemetry 标识后加标记，包含来源、脚本类型和范围。
- 换来源或改范围后重新学习；改回去时，之前学到的还在。
- 估算值的旧数据不删除。冷启动参考值沿用 Raw 的（Lock 66 / Slip 64）。**[call]**
- 引擎、设置页和 ShakeIt 面板必须用同一个标识。Raw 后备路径（ShakeIt/Viper 不可用）同样带标记。
- 分支原生性表加入新分支，归为 Native，避免显示“估算”提示。

## 7. 界面

遵守 MVVM：规则放在不依赖 SimHub 的 view model，界面只做绑定。

**提示行**（现有 `FallbackWarningViewModel`，设置页和 ShakeIt 面板共用）

| 状态 | 中文 | English | 颜色 [call] |
|---|---|---|---|
| Telemetry | 正在使用此游戏的遥测数据作为源数据。 | Using this game's telemetry as the source data. | 白 |
| Lock 借用 Slip | 此游戏未提供抱死数据，正在借用遥测（Slip）作为源数据。 | This game reports no wheel lock. Borrowing its telemetry (Slip) as the source data. | 橙 |
| 读 FeedbackData 的 Slip（Raw Telemetry 源类型，已出现非零值） | 正在使用SimHub为此游戏提供的车轮打滑数据作为源数据。 | Using the wheel slip data SimHub provides for this game as the source data. | 白 |

Telemetry 生效时，这一行取代原有的估算提示。

**范围**（仅设置页，四个 source 下方）

```
源数据数值范围   [ 0 ]  [ 1 ]        Source value range   [ 0 ]  [ 1 ]
```

- 左边最小、右边最大，只有左侧一个标签。仅在当前游戏的该频道确实在读 Telemetry 时显示。
- “确实在读”包括 ShakeIt/Viper 不可用而退回 Raw、Raw 又在读 Telemetry 的情况：提示行和范围框都显示。
  所以 view model 要以实际来源为输入，不能只看源类型。**[call]**
- 自动检测的值会填入；正在编辑时不覆盖用户的输入。
- 点 Apply 才保存到 JSON，和 Slip Angle 来源编辑一致。最小值不小于最大值或只填一个时，显示错误且不保存。**[call]**
- 表达式来源同样可以改范围；框里是表达式算完之后的范围。

## 8. 其他

- 版本号改为 1.3.2.0。
- 更新 README 与 architecture（中英文），并在 mock-host 加入可模拟 V1、V3、仅 Slip、0-100、负数的 Telemetry 游戏。
- 测试覆盖：选择顺序（V1/V2/V3、已知 tier、全 0 数组、中途恢复）、换算、检测（`-1..1`、`-N..1`、`-1..N`、`0..N`、0-100、低速大值、只有一边有结论）、
  JSON（新建、拆行、合并、用户值不覆盖、无效文件、旧 key 不变）、学习标识一致、view model。现有测试需全部通过；
  断言 `DirectSlipFeedback` 恒为 0 的测试按第 3 节修改。
- 完成后写 `docs\telemetry-fallback-report.md`。

## 9. 留给实现方

类的划分、常量命名、后台写入的节流方式、诊断属性是否增加（若增加，只能追加在末尾）。
