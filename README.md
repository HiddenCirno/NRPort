# NRPort

《只狼》Boss →《艾尔登法环：黑夜君临》(ELDEN RING NIGHTREIGN) 离线 `me3` 移植的**工作流、Skill、自制工具链与移植摘要**参考库。

内容整理自剑圣·苇名一心 `c5400 → c6390` 的完整移植项目（训练场召唤 → 夜战守夜 → 转阶段/枪姿/打防/距离变招 → 第二夜结算 → 单包发布），以及柔剑·永真 `c7400 → c6392` 的训练场单阶段 P1 案例（0.2.5：NR 原生行为图、根运动恢复与自然 AI；0.2.18/1.0.0：投技配对、玩家受身重定向与自然战斗接入）。
目标不是提供一份“换编号就能用”的万能脚本，而是把实际踩过的坑沉淀为**可复用的判断顺序、证据链与验收边界**。

> **资产与第三方边界**
>
> 本仓库只包含本项目原创的文档、Skill 文本、自制工具源码与过程摘要。
> **不包含**《只狼》或《黑夜君临》的任何原生资产（模型、贴图、动画、音频、地图、字体、文件容器、解密后的游戏数据等），
> 也不包含已构建的 MOD/发布包、游戏日志、存档或用户配置。
> **不包含任何第三方开源工具的源码、二进制、补丁或派生数据。**
> 工具工程中出现的第三方库项目引用只是“自行提供依赖”的路径占位，仓库本身不重新分发这些库；使用时请自行获取并遵守其各自许可证。
> 所有对游戏文件的操作都应在合法持有的副本上、离线且非商业地进行，不用于官方在线或匹配环境。

## 目录

| 路径 | 内容 |
|---|---|
| [`workflow/`](workflow/README.md) | 23 章实战手册：立项、ID 审计、模型/行为图/TAE、判定与投射体、AI 与阶段、对话/守夜结算、打防/距离变招、冷却、布料、平衡枚举、发布复检，以及永真 P1 的 NR 原生行为图/根运动、投技/玩家受身与 1.0.0 整包案例；附登记模板与分析示例 |
| [`skill/nightreign-sekiro-boss-port/`](skill/nightreign-sekiro-boss-port/SKILL.md) | 从手册提炼的可安装 Agent Skill；按阶段加载参考文档，保留硬规则、症状分诊和交付格式 |
| [`toolchain/`](toolchain/README.md) | 本项目自行编写的分析、转换、校验工具源码（Python / C# / Rust），不含任何外部工具代码或游戏资产 |
| [`notes/porting-summary.md`](notes/porting-summary.md) | 移植过程摘要：阶段时间线、关键取舍、最终结果与验证边界 |
| [`LICENSE`](LICENSE) | 仓库许可证（AGPL-3.0，见文件正文） |

快速入口：

- 第一次接触 → 先读 [移植过程摘要](notes/porting-summary.md)，再浏览 [工作流目录](workflow/README.md)。
- 要直接开始新 Boss 移植 → 阅读 [Skill](skill/nightreign-sekiro-boss-port/SKILL.md) 并按其阶段顺序推进。
- 想看工具怎么配合流程 → 阅读 [自制工具链说明](toolchain/README.md)。
- 要按问题排查（“没伤害”“P2 不起”“打防/距离变招不触发”“布料拉伸”“召唤后停在 NPC 待机 anim 0 / 整图转换后不攻击”“投技姿势不对 / 抓空也追击 / 玩家受身卡住”）→ 看 [`workflow/04-ai.md`](workflow/04-ai.md)、[`workflow/07-qa.md`](workflow/07-qa.md)、[`workflow/09-guard-branches.md`](workflow/09-guard-branches.md)、[`workflow/18-havok-cloth.md`](workflow/18-havok-cloth.md)、[`workflow/21-distance-branches.md`](workflow/21-distance-branches.md)、[`workflow/22-native-behavior-graph.md`](workflow/22-native-behavior-graph.md)、[`workflow/23-throw-sync.md`](workflow/23-throw-sync.md) 或 Skill 的 `references/symptom-routing.md`。

## 这套工作流的核心

### 1. 三条链分开看

```text
决策：MSB 实体 → ThinkParam → logicId / battleGoalID → 注册表 → Activate / Interrupt → 子目标
动作：攻击请求 → HKS / 行为图 → 动画集选择器 → aNNN 叶子 → HKX + TAE → BehaviorParam → Atk / Bullet
演出：地图 Event 0 → 本地/公共事件 → 旗或 SpEffect → 实体 TalkID → ESD → TalkParam → 字幕 / 语音
```

三条链靠明确标记衔接。**文件被请求 ≠ 已注册 ≠ 已调度 ≠ 已播放 ≠ 造成伤害**；
“动画里看见派生”“行为图有状态”“日志里出现动作号”都不能单独证明某条链成立。

### 2. 信号必须闭合成链

对任何效果驱动的行为，至少追到这个程度再下结论：

```text
producer（TAE 66/67、NpcParam 常驻、Atk/Bullet、周期/链式效果、脚本/事件）
  → SpEffect 真实字段/语义
  → 目标映射与 Observe/Interrupt
  → 距离/角度/阶段/随机/持有条件
  → ClearSubGoal / AddSubGoal
  → 目的攻击在目标资源中存在（Judge → Behavior → Atk/Bullet）
```

还要确认 producer 所在动作能由**主线 Act / Kengeki / 阶段回调**实际进入；
只看到消费端分支或 TAE 里有事件，不足以证明该分支可达。

### 3. 变招分类不要混

- 普通 `Activate` 的距离权重：**起手选招**。
- 动作中的 `Interrupt`：按条件中途改派，含距离/角度/随机变招。
- 玩家防住 Boss 后的打防：玩家侧/攻击者侧信号 + 逐刀资格 + 剑戟候选。
- 玩家使用物品触发的中断：另一类条件。

一心项目的具体验证例（仅作参考，不可把编号当通用常量）：

- **距离变招**：P1 `3006/3007/3072` 的 TAE `type67 205032` → 0.3 s 周期 `5032` → P1 `dist ≤ 3 − hitRadius` 清队转 `3077`；目标以私有 `639323 → 639304 → 5032` 映射补齐。
  3010、3032、3103、3084 等虽有部分 producer/消费代码，但未证实 P1 主线可达，不硬接；枪姿 `5027/5031/5034` 已有独立 producer 与分支，不与 P1 混用。
- **玩家打防**：攻击者侧中断与目标侧效果多路输入；从源 `justDeflectedAction` 与目标 `disableGuard` 推导逐刀资格，只在合格刀开窗；
  NR 左右判定不可靠时统一单侧；不改玩家 `c0000.hks`，不复制左右硬直。
- **攻击复读与冷却**：先查 HKS 请求是否被消费（`ResetRequest`/状态上报），再查 `SetCoolTime` 与权重；
  在起手 TAE 上挂自体效果、Lua 阻断重新选招；以实际动作段/起手间隔验收，而不是只看 HUD 数字。
- **阶段**：能一个 AI 解决就不造 P2；阈值只保留一个权威（地图或 Lua）；避免靠切换角色 AI ID；全链用“请求 → 持久标记 → 下一轮决策/演出”交接。
- **布料**：先区分静态蒙皮、布料求解器（`700`/`1200`）、双位置流、材质与显示绑定；只转换可达对象图，PN 适配需证明全覆盖且后续全量重算。
- **发布**：从固定输入构建单层差量；从最终 ZIP 回拆验证可逆还原、成员/顺序/压缩、TAE 窗口、参数差量、清单/隐私；旧包保留，可停用回退。

### 4. 投技与玩家受身是另一条闭合链

```text
起手 Atk（throwFlag=1 / throwTypeId）
  → 私有 ThrowParam（AtkChrId → DefChrId，throwTypeId）
  → 攻击方 atkAnimId：type304 结算 Judge + type67 投中信号
  → 玩家 defAnimId（行为图入口 / TAE / 动画分包）
  → AI 有界锁存 + IsThrowing/HP/爬梯检查 → 一次追击
```

- **先单招再自然 AI**：预演层只留预警并移除抓取判定；固定单招确认配对、受身、单次伤害与恢复后，才接入普通剑戟与追击。
- **不要因时长相近借玩家动作**：永真 0.2.17 借用共享 `70120` 后实机姿势不匹配；0.2.18 改用源 `600400` 按目标骨名重定向到已有入口 `70670`。共享入口先审计引用，绝不全局替换或改 `c0000.hks`。
- **共享玩家文件最小改动**：锁定 MMV 基线；只改目标槽位的时间表/指针与动画成员，其它动作与成员逐字节不变；整文件覆盖须声明回退与底包更新后的重合并。

完整规则、失败案例与排查顺序见 [工作流](workflow/README.md) 与 [Skill](skill/nightreign-sekiro-boss-port/SKILL.md)。

## Skill 使用

`skill/nightreign-sekiro-boss-port/` 是可直接复制到 Agent Skills 目录的技能包：

```text
skill/nightreign-sekiro-boss-port/
├── SKILL.md                         # 触发描述、总流程、硬规则、症状分诊、交付格式
├── references/
│   ├── pipeline-assets.md           # 立项、资产壳、ID/SpEffect、判定/投射体、跨游戏枚举
│   ├── combat-ai-branches.md        # AI、打防/距离变招、Kengeki、冷却/复读、阶段
│   ├── throw-sync.md                # 投技配对、玩家受身重定向、共享玩家文件与 AI 追击
│   ├── nightlord-release.md         # 地图事件、对话、守夜接入、平衡、发布/联调
│   ├── cloth-motion.md              # 转身/起身、布料、视觉/性能
│   └── symptom-routing.md           # 症状→第一检查点、验收/发布模板
└── assets/templates/                # 新 Boss 登记表与单场测试记录模板
```

将它复制到你的 Skill 目录（如 Claude Code 的 `.claude/skills/` 或 Cherry Studio 的托管 Skills 目录）即可。
在对话中出现“只狼 Boss 移植”“只狼→黑夜君临”“打防变招”“距离变招”“绕开攻击复读/技能冷却”“布料/发布回读”等意图时加载；
具体触发词与证据约束在 `SKILL.md` 的 frontmatter 和正文中。

## 自制工具链

工具源码在 [`toolchain/`](toolchain/README.md)，按阶段分为：

- `python/`：源清单/逐招目录、ID 交叉检查、资产/行为图/AI/HKS 缺口审计、TAE 补丁计划、音效库解析校验。
- `csharp/`：`ChrInspect`、`TaeDump/TaeBuild`、`BehDump`、`FlverInfo/FlverBuild`、`TpfBuild/TexConv`、`HkxMeta`、`IsshinBuild`、`MsgTool`、`ParamTool/ParamPatch`、`PackAssets`、`NRGameExtract`。
- `map-lock/`：固定地图模板模块的源码（不附二进制）。

**不含任何第三方格式库、Havok 转换库、编译/解码工具或游戏资产的源码/二进制。**
工程文件中的外部项目引用仅保留位置约定；构建前请自备对应合法依赖并设置 `ExternalToolsRoot` 或说明中的环境变量。
工具里带有具体案例 ID 和补丁命令，使用前务必按自己的源/目标重新审计，不要把一心的编号直接套给下一个 Boss。

## 移植结果与边界

- 最终交付为单次导入的 **2.0.3 Final**（合入 2.0.2 的削韧/格挡/属性枚举调整，以及已通过训练场确认的 P1 十字斩纳近身变招）。
- **玩家确认**：P1 距离变招窄覆盖在训练场完全正确；此前夜战完整流程、布料解算等里程碑也有实机确认（详见手册）。
- **文件级验证**：2.0.3 整包回读与启动器预检通过；相对 2.0.2 只改变 `regulation.bin` 与 `c6390.anibnd.dcx`；
  新参数行可逆删除、TAE 仅改三个事件的 4-byte ID、39 项清单/35 个内容文件/唯一 DLL 保持完整。
- **未做本轮声明**：2.0.3 整包本身、P2/P3 除 P1 外的距离分支、多人/Seamless Co-op 未逐项实机验收。
  静态回读、模拟、单机训练场、整包与多人是不同证据层；不要互相替代。
- **另一案例：柔剑·永真 `c7400 → c6392` 训练场单阶段 P1（0.2.5）。** 以 0.1.6 的 NR 原生角色壳、行为图、HKS 与死亡层为底座，按 NR 槽位接入源走跑/转身/攻击/步法、TAE 判定与自然 P1 AI，并用带参考帧的模板恢复根运动；用户确认训练场战斗正常。
  最终包为 `Emma-c6392-P1Combat-0.2.5-DEV.zip`（SHA-256 `11b60599f952992c04d54e67387b7de9605f0b8560b78c12bc21629579a945cf`），回读 25 条目、63 TAE、53 条攻击/弹体事件、52 条根运动轨道、373 状态。
  音效/特效、完整剑戟/投技与数值平衡未验收；详见[第 22 章](workflow/22-native-behavior-graph.md)。
- **投技案例补充：柔剑·永真 `c7400 → c6392`（0.2.18 / 1.0.0）。** 0.2.18 以源受身 `600400` 重定向到既有玩家入口 `70670`，单招抱摔获玩家实机确认“完全正常”；`[回读]/[模拟]` 验证了私有 `ThrowParam 36392000`、`4100` 的 `type304 → J251` 单次结算、`639503` 投中信号、两段 NR 预警声与右手紫电，以及 1.0.0 两路 Kengeki/共享冷却/`IsThrowing` 等待/3026 追击。1.0.0 单包 `Emma-c6392-Training-MMV-1.0.0.zip`（SHA-256 `0d9435ad901d6466828d119dbd096383fc89df3e538f51297376d2ee973126ba`）已构建并回读；**自然抓取、抓空与 3026 追击待实机回归**，多人/致死/挣脱未测。详见[第 23 章](workflow/23-throw-sync.md)。

详细过程见 [移植过程摘要](notes/porting-summary.md)。

## 致谢与许可

本项目仅用于免费、非商业、离线的模组研究与交流。游戏名称、角色、招式等素材与商标归各自权利人所有；本仓库不包含这些素材。
第三方工具/库的名称仅用于说明外部依赖或接口，本仓库不包含它们的代码或二进制，也不对其分发承担责任。
本仓库内容按 [AGPL-3.0](LICENSE) 发布；引用的第三方项目请遵循其各自许可证。
