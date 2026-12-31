# Lock / Slip 的 Telemetry fallback：完成报告（1.3.2）

设计：`docs/telemetry-fallback-design.md`。计划：`docs/telemetry-fallback-plan.md`。

## 结果

`FeedbackData` 没有可用抱死/打滑数据、但有 `GameRawData.WheelLock*` / `WheelSlip*` 的游戏，两种 Internal 类型自动使用后者。
范围和正负号自动检测，按游戏写入 `QAdvanceFeedback.SlipAngleSource.json`，也可以在设置页或文件里修改。

## 验证

用真实插件（mock host 的运行器，60 Hz）跑的场景，车速随刹车/给油变化：

| 场景 | 结果 |
|---|---|
| V1（声明 SlipScale，不写 slip），0-1 | Lock、Slip 都读 Telemetry；1.0 -> 100，0.5 -> 50 |
| V3（direct mode），0-100 | 识别为 0-100，结果同上 |
| V3，FeedbackData slip 有值 | Slip 用 FeedbackData；Lock 不再恒为 0，改读 Telemetry |
| 只有 Slip，负数是抱死，打滑到 1.5 | Lock 借用，写 `-1.0 *`；打滑截断到满值 |
| 只有 Slip，正数是抱死（到 3） | 符号判断正确，Lock 用正侧，Slip 用负侧 |
| WheelLock / WheelSlip 全为负数 | 识别为负，输出正确 |
| 没有任何遥测 | 仍用原有估算，不写文件 |
| 普通游戏（有轮速） | 分支与原来相同，不写文件 |

踩刹车时 Slip 的 Projected 都是 0。设置页（中英文）的提示行和范围框已截图检查。
测试结果见文末。

没有在真实 SimHub 和真实 External Sim 游戏中测试。

## 实现中补充的决定

独立审查发现 9 个问题，均已修复并加了测试（第 4 项依赖 SimHub，只测了可独立测试的部分）：

1. 后台保存前会再看一次文件；游戏运行时用户手改的来源不会被检测结果覆盖。
2. 在设置页输入的范围大于插件表达式的上限时，表达式一起放宽（`Min(100.0, ...)`）；输入负数端点（如 `-2, 0`）时改为直接读属性。
3. 在设置页改范围只固定范围：文件写 `lockRangeAuto: false`，正负号仍由插件判断。没有这个字段的行完全归用户。
4. SimHub 重启后还没开始驾驶时，设置页按文件里的来源显示，学习 key 与驾驶时一致。
5. 用户改了表达式里的属性名，即使还留着 `RangeAuto: true`，也按用户的来源处理。
6. 自动保存就地修改该游戏自己的行，保留 `note` 和未知字段。
7. 单帧异常值不会再让 0-1 的数据被当成 0-100。
8. 保存失败（如文件被占用）30 秒后重试。
9. “恢复所有默认设置”会丢弃未应用的范围输入。

## 已知限制

- 从不为负的 Slip 被 Lock 借用时，只能靠刹车区分抱死和打滑，所以刹车时 Slip 不震动。
- 判断正负号需要刹车时车速确实下降；车速不变时不下结论，也不写文件。
- FeedbackData 的 slip 一旦出现非零值就优先使用，Lock 也会回到读 FeedbackData 的分支（设计第 3 节）。
- 升级横幅只比较版本是否相同，所以在 1.3.2 发布之前，会提示“新版本 1.3.1.0”。这是原有行为，没有改动。

## 测试

- 最终 Release 构建：0 错误，0 警告。
- 最终代码的全套测试：3792 项全部运行，3791 项通过，1 项失败：
  `SaveSnapshotAndCalibrationResetTests.SaveSoon_writes_without_waiting_for_the_interval`（`IOException`，文件正被使用）。
  该测试在 `RuntimeStore` 后台写文件的同时轮询读取同一个文件，满负载并行时偶尔撞上；单独把这个测试类重复运行 5 次，全部通过。
  它与本次改动无关，没有修改。
- 上表的场景在最终代码上重跑过，结果一致。
- 之后修正了提示：Slip 正在读 SimHub 自己的打滑数据时，不再显示“后备计算”。修正后全套 3793 项测试全部通过。
