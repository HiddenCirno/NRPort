# 02｜ID 与 SpEffect 冲突检查

[总目录](README.md) · [登记模板](templates/ids.csv) · [效果模板](templates/effects.csv)

## 一、先确定“在哪个表里唯一”

同一个整数出现在两张表上通常只是引用关系，不自动构成冲突；同一个参数行没有重名，也可能因效果分类、状态语义或文件覆盖发生冲突。**检测对象是命名空间、作用域、ID、含义和最终来源的组合。**

| 命名空间 | 一起查什么 | 容易遗漏 |
|---|---|---|
| `cXXXX` / 资源路径 | 原版目录、角色模型行、所有已启用包、BND 内部成员 | 同名资源被后加载包整体遮蔽；SFX bank 不一定等于模型号 |
| 各 PARAM 表 | 行 ID、目标版本定义、引用者、排序、`disableParam_NT` | 供体行被改写；空行已有消费者；新增行插到末尾 |
| `BehaviorParam` | 行号以及 `variationId + behaviorJudgeId` 组合、类型与 refId | 行号换了但运行时仍按旧 variation 查；玩家表与 NPC 表混用 |
| AI | `logicId`、主 Goal、AfterAttackAct、辅助 Goal、文件 stem、注册名、`.luagnl` | `g_LogicTable` 和 `g_GoalTable` 不同；同一 Goal 可供多个实体使用，但不同定义不能互相覆盖 |
| 动作 | 角色、动作集、基础 ID、完整 ID、行为状态、Dummy、Judge | 同一基础 ID 在不同动画集可能是两招；不同包内的成员 ID 不是全局 ID |
| 地图 | 地图版本、EntityID、实体组、事件 ID、事件 slot、事件旗、旗区间 | 事件号与旗不是一张表，但事件完成状态可能占同号旗；检查公共事件实参及范围操作 |
| 对话 | TalkID、ESD 名/组、TalkParam、FMG 容器与行、voiceId、Wwise 事件与媒体 | 同句不同 ID；重复使用语音键但媒体不同；不同语言缺行 |
| 特效与声音 | FXR ID、资源清单、模型/纹理、SoundBank、事件短 ID 和媒体 ID | 单个 bank 内不重号不代表同时加载的 bank 之间不冲突 |

## 二、四次检查，不能只查“这个数字搜不到”

1. **选号前**：采集原版、整合主包、有效覆盖层、项目已预留 ID 四份索引。按表建 `row → 所有者/散列/用途`，同时建 `被引用键 → 生产者与消费者`。保留候选段而不是宣称一大段永久空闲。`scripts/check_ids.py` 只做部分角色和参数候选检查，不能替代下列全审计。
2. **移植时**：建 `源表+源ID+语义 → 目标表+目标ID` 映射。区分 `新增`、`复用同义`、`刻意替换`、`禁用并改调用方`。替换必须钉住旧行指纹，复用必须逐字段确认语义。保留 NR 通用效果须有理由，禁止全项目数字替换。
3. **构建后**：从写出的 regulation、Lua binder、TAE、MSB、EMEVD、ESD、FMG 和 bank 重新读依赖，不只检查补丁源代码。逐表 diff 新增/删除/修改的行与字段；检查引用闭合、重复键、排序、孤儿和循环。跨表 `0/-1` 是否为空须看本字段定义。
4. **启动后**：按 `content-variants.json` 逐路径比对 `Source` 与 `InstalledSha256`，再查 `me3-live.log` 和注册回执。若同名 Lua 确实被请求，仍要检查顶层是否执行、ID 对应的表/函数是否为本项目，再看真实 `Activate`。

伪代码（不是可直接运行的校验器）：

```text
for edit in planned:
    key = (scope, table_or_registry, id)
    if key already claimed and edit is ADD: STOP 并重新选号
    if edit is REPLACE and current_hash != expected_hash: STOP 并重做差量
    if edit is REUSE and semantics differ: STOP
for edge in read_back(final_files):
    if required(edge) and not resolves_in_target(edge): STOP 并列出完整引用链
for every conflict across files: record the winning source and why it is intended
```

二进制内搜索小端整数只能做初筛，可能误命中浮点，也会漏掉参数化指令、表达式与范围引用。对事件必须还原 `Event.Parameters` 的指令索引、目标字节、来源偏移和长度；对 Lua 同时查符号常量、裸数、计算值和新建的注册表项。

## 三、SpEffectId 单独做一轮语义审计

### 先分用途，再看数值

| 用途 | 写入者 → 读取者 | 判断标准 |
|---|---|---|
| 瞬时派生信号 | TAE 66/67、攻击命中 → Observe / Interrupt | 施加给自己还是敌人；激活/消失事件；窗口是否跨过采样帧 |
| 持久阶段 | 地图或 TAE → AI 分支、地图等待、行为选择 | 哪一步置位、何时清除、是否能被同类替换、重开能否复位 |
| 伤害与异常 | Atk、Bullet、关联效果 → 命中目标 | 伤害修正、异常积累、属性、伤害目标、重复叠加和附带诅咒 |
| 系统标记 | NR 自带效果 → 公共逻辑、动作、队伍或玩家状态 | 复用需保留目标游戏语义；不能把玩家身上的判定擅自改为 Boss 私有标记 |

**生产者全搜**：NpcParam 常驻效果、SpEffectSet、TAE、AtkParam_Npc、Bullet 所有槽、效果间替换/周期/结束链、事件和脚本。**消费者全搜**：AI 的 Observe、Has、激活/消失中断、Kengeki 映射、HKS、EMEVD、ESD 和其他表。只迁移添加端或只迁移判断端，都会出现“特效正常、派生消失”。

检查字段：`effectEndurance`、`spCategory`、`categoryPriority` 及分组、`stateInfo`、`animIdOffset`、`effectTargetSelf/AI`、`replaceSpEffectId`、`cycleOccurrenceSpEffectId`、关联行为、冷却/倍率/免疫和状态槽。**换了行号不代表换了行为语义。** 对同分类效果做 A→B、B→A、重复、消失、死亡重置测试；倍率的中性值经常是 1，不要将整行清零。只需要 token 时从验证过的目标空效果建立，禁用无关行为并回读。

### 一心案例，编号不可直接借用

- `[回读]` `900900` 在原版已有 VaristorTest 定义，`900901` 明确为其 AfterAttackAct。不要按“主 ID + 1”分配 P2。项目沿用测试 ID 是历史选择，不表示适合新 Boss。
- `[历史审计]` SDT `5032` 在 NR 被识别为铁眼技能相关效果；项目为该信号规划 `639304`。即使 NR 同号行空名也不作空闲处理。其他 Boss 要重新查自身底包。
- `[回读]` `639360` 是地图写入的过线请求；`639340` 是拔枪时间轴施加的持久动画偏移，两者不要混同。`639340` 的 `animIdOffset=100000000`、`stateInfo=271` 仅为这个案例的实装值，不能推广为通用阶段效果。
- `639202` 是一心防御交接信号，Lua 将其翻译为源语义 `200210`。这不代表要在 NR 再给角色添加原始 `200210`。命中对手的 token 则应由正确目标读取，如项目对 `639347` 的观察使用 `TARGET_ENE_0`。

**阻断条件**：未经允许的覆盖、缺失效果行、源游戏专属语义未核对、永久效果没有清理策略、读写目标不一致、重试会重复叠加。对源数据本身的悬空引用也要登记处置，不自动补一个同号空壳。
