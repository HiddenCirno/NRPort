---
name: nightreign-sekiro-boss-port
description: "《只狼》Boss →《艾尔登法环：黑夜君临》(Nightreign) 离线 me3 MOD 的实战移植与排错工作流，提炼自剑圣苇名一心 c5400→c6390 项目，以及永真 c7400→c6392 的 NR 原生行为图/根运动与投技受身案例。用于/触发：只狼Boss移植、只狼→黑夜君临、把一心/其他只狼 Boss 做成可召唤或守夜 Boss、单招全链路验收、ID 与 SpEffect 审计、战斗 AI/TAE/行为图迁移、NR 原生行为图、卡 anim 0/NPC 待机、根运动丢失、剑戟 Kengeki、打防变招、距离变招、投技/双人同步/ThrowParam/玩家受身/共享玩家槽位、攻击复读与技能冷却、转阶段与地图事件/对话、守夜结算、投射体/Judge、削韧与跨游戏属性枚举、Havok 布料、单包发布回读。English: port Sekiro bosses to Nightreign offline me3 mod or extend/repair an existing Sekiro boss port with evidence-first combat, TAE, AI, native behavior graph/root motion, distance/guard branch, throw pairing/victim sync/retarget, cloth and release verification. For non-Sekiro sources or generic Nightreign modding use nightreign-boss-port / nightreign-modding."
---

# 只狼 Boss → 黑夜君临：实战移植工作流

这是从剑圣·苇名一心（`c5400 → c6390`）项目提炼的**可迁移流程与排错顺序**。文中具体编号、阈值、文件哈希都属于**一心案例**，不能直接复制给下一位 Boss；下一位必须重新做源审计与目标冲突检查。

## 0. 开始前：来源、权限与证据边界

- **来源核验**：移植任何新来源游戏/DLC 前，先联网核实它已正式、公开发售并可合法获取；未发售、泄露版、测试版、来源不明时拒绝。只狼本身已正式发售；新来源仍要重新核验。原创模型或自有资产不受此条限制。
- **离线非商业**：只制作免费、离线、非商业模组；不要带到官方在线/匹配环境，不做 EAC 规避。合作测试仅限私有 Seamless Co-op，各端版本和加载顺序一致。
- **代理边界**：代理不启动游戏、不改存档、不碰用户已安装的 live me3 目录、不覆盖已验收或冻结的包；在隔离目录构建新产物，由用户负责安装与训练场/实机测试。共享文件一次只有一个写入者。
- **玩家脚本**：不要修改玩家 `c0000.hks`。优先只改 Boss 自己的资源与参数；需要底层玩家行为时，先证明没有替代路径并取得用户明确同意。
- **证据分层**：`[game]` 玩家实机确认 > `[data]` 文件/离线回读与复算 > `[sim]` 宿主离线模拟 > `[inferred]` 推断。四者不能互相替代。`[回读] 通过`≠`[实机] 通过`；单机通过≠多人通过。没有测过的分支必须写“未测”。

## 1. 工作流总览

| 阶段 | 做什么 | 过关条件（证据） | 深入读 |
|---|---|---|---|
| 0 立项 | 回答五问：源实体/版本、目标模式与供体、保留机制、阶段结构、验收版本；锁输入哈希 | 范围、边界、ID 台账、回退方式写入 plan | `references/pipeline-assets.md` §1 |
| 1 源解析 | 只读提取源与目标；按完整动画 ID 建逐招表（选择器、片段、时长、根运动、判定/发射/事件/音画） | 每招可定位到实际源文件；导出带哈希 | `references/pipeline-assets.md` §2 |
| 2 ID/效果 | 原版+整合包+有效覆盖层+项目预留四份索引；建 `源表/ID/语义 → 目标表/ID` 映射 | 无未解释冲突、孤立引用、覆盖歧义；SpEffect 读写两端都通 | `references/pipeline-assets.md` §3 |
| 3 角色壳与物理 | 容器、骨架、动画集、行为图、FLVER/材质/贴图、Dummy、受击体/攻击体、常驻效果与参数行 | 可召唤、锁定、被打、死亡、再召唤；外观与碰撞分层验证 | `references/pipeline-assets.md` §2、`references/cloth-motion.md` |
| 4 动作/TAE/判定 | 选真实选择器与偏移；补需要的状态/叶子；按目标模板转换 TAE、Behavior、Atk/Bullet；修发射/判定链与投技/受身配对 | 单招点播与自然选招都能完整退出再进入；无重复伤害/漏伤 | `references/pipeline-assets.md` §4、`references/throw-sync.md` |
| 5 AI/战斗分支 | 源 Lua → 目标 Goal；普通选招、Interrupt、Kengeki、玩家打防、距离变招、投技追击、冷却分开；离线固定输入对照 | 注册→回调→条件→清队/派发→动作播放逐层有证据 | `references/combat-ai-branches.md`、`references/throw-sync.md` |
| 6 阶段/事件/对话 | 先训练场后地图；按最小方案决定是否要 EMEVD；TalkID→ESD→TalkParam→字幕/语音分链核对 | 自然过线、跨线、受击、远离、死亡、重开、二次出击 | `references/nightlord-release.md` §1–2 |
| 7 守夜/平衡/润色 | 夜次槽与结算、奖励、夜二传送；伤害/削韧/属性枚举/异常/冷却/转身/布料/血迹 | 训练场与出击各自验收；数值有来源或明确标为适配 | `references/nightlord-release.md` §3、`references/cloth-motion.md` |
| 8 回归发布 | 单包构建；回读差异可逆还原；启动器预检；实际部署核对；归档与回退 | 从最终 ZIP 回拆复检通过；只含计划内差异；旧包保留 | `references/nightlord-release.md` §4 |

**单招优先**：先做一刀、一发远程（如有）、一次受击、一次死亡，再扩招表。**一次只改一个原因**；每个新实验放新目录/新输出路径，不覆盖通过版。

## 2. 三条独立链，必须分开留证

```text
决策：MSB 实体 → ThinkParam → logicId / battleGoalID → 注册表 → Activate / Interrupt → 子目标
动作：攻击请求 → HKS / 行为图 → 动画集分支 → aNNN 叶子 → HKX + TAE → BehaviorParam → Atk / Bullet
演出：地图 Event 0 → 本地/公共事件 → 旗或 SpEffect → 实体 TalkID → ESD → TalkParam → 字幕 / 语音
```

三条链靠显式标记衔接；**文件被请求 ≠ 已注册 ≠ 已调度 ≠ 已播放 ≠ 造成伤害**。不要用相邻动画、动作探针或口头描述证明 Lua 回调次数。

### 特效分支必须闭合的信号链

```text
producer（TAE 66/67、NpcParam 常驻、Atk/Bullet、周期/链式 SpEffect、脚本/事件）
  → SpEffect 行的真实字段/语义 → 目标观察（Observe）与激活/消失中断
  → 距离/方向/阶段/随机/持有条件 → ClearSubGoal → 目的攻击（目标动作/Judge 存在）
```

只看到 Lua 分支、TAE 事件或行为图状态，单独都不够。还要确认 producer 所在动作能由**主线 Act/Kengeki** 实际进入。

## 3. 不可省略的工程规则

### ID 与 SpEffect

- 检测对象是 `命名空间 + 表 + ID + 语义 + 最终来源`，不是“这个数字搜不到”。
- 四次检查：选号前全量索引 → 移植时语义映射（新增/同义复用/刻意替换/禁用并改调用方）→ 构建后从写出的文件重新读依赖 → 启动后核对 `content-variants.json` 的 `Source / InstalledSha256` 与日志。
- 同号异义、空行已有消费者、Lua `g_LogicTable`/`g_GoalTable` 重名、`variationId + behaviorJudgeId` 组合、事件号≠旗号，都要单独查。
- 迁移 SpEffect 时**写入端和读取端一起迁**：只迁 `AddObserveSpecialEffectAttribute` 或只迁施加都会出现“效果正常、派生消失”。
- 检查 `effectEndurance / stateInfo / spCategory / categoryPriority / effectTargetSelf/AI / animIdOffset / replaceSpEffectId / cycleOccurrenceSpEffectId` 等字段；只做信号 token 时从已验证的空效果复制并清掉无关行为，不要整行清零或照搬另一用途。
- 源中的悬空引用要登记处置，不自动补同号空壳；不要覆盖 NR 共享效果（例如一心项目里 `5032` 与铁眼技能相关）。新 Boss 重新查。

### 动作、TAE 与行为图

- 先列实际选择器和 `animIdOffset`：`a000`、`a001` 偏移 `1,000,000`、`a100` 偏移 `100,000,000` 都可能是不同动作，不要假设同名编号通用。替换片段前列出所有导入它的 TAE。
- 新动作需要状态入口、过渡、CMSG 选择器、`aNNN_<id>` 叶子、实际 HKX 与 TAE 同时存在；只有状态名或只有 HKX 都不够。保留播放模式（循环/单播）。
- **不要直接把只狼整张行为图转成 hk2018 后套在 NR 角色壳上。** 先按 NR 公共 HKS 的 `ExecMove / ExecTurn / ExecAIAttack / ExecStep` 契约审计动作槽（走跑 `2000–2003/2100`、转身 `5000–5003`、步法 `6001–6003`、攻击 `W_AttackN` 状态/事件）；优先用已验证的 NR 原生行为图与角色 HKS 底座，按槽位接入源动作、TAE 与 AI。只改 `Idle_SM.startStateId`、加 `pcall` 或在 `Interrupt` 空队强插攻击不能替代槽位契约审计（永真 P1 0.2.5 案例）。
- TAE 按源/目标两份模板逐字段转换；先看事件类型、长度、枚举、单位、速度；`params=null` 是未解码，不是 0。保留负值哨兵和必要填充，未知字段不要批量清零。
- `type 1` 判定窗、`type 2` 发射、`type 66/67` SpEffect、`type 96` 演出/音效、`type 129` 等分别核对；96 一心的 32B 记录与 129 单次播放模式不是通用猜测。
- 释放/AI 窗口（`224` 朝向、JT23/78/79/86/122 等）依据源意图与实际根转动/末段，不是统一贴到最后一次命中；过早截断、过迟停顿。根运动 `<= 29.7s / 892 reference samples`（NR 安全经验）。转换模板必须带 `hkaDefaultAnimatedReferenceFrame`；用不含参考帧的 idle 模板会把 `m_extractedMotion` 置空，使跑、转身与攻击位移静默丢失。回读末位移/末旋转后再判定通过。
- 转身滑步先分离“选错动作/转不到位/接招过早”：按实际 HKX 根旋转读最后变化帧，再对照源时间；窗口晚于转到位，不凭左右对称补没有源事件的片段。

### 攻击判定与跨游戏字段

- 递归追：`TAE type 1 → BehaviorJudgeID → BehaviorParam → AtkParam_Npc` 或 `type 2 → Bullet → HitBulletID / intervalCreateBulletId → AtkParam_Npc`。`0 / -1` 不一定无伤害；共享节点与多条父路径要保留。
- 同一招可以同时有近战、外观弹、周期生成链；逐条边验证，不要因画面像剑气就删/加 bullet。`BehaviorParam.refId` 不是 Judge。
- **同名字段跨游戏不可直接套值**：读取 `ATKPARAM_ATKATTR_TYPE.json` 的 SDT/NR 枚举与两份 PARAMDEF。`AtkParam_Npc.atkAttribute` 与 `Bullet.atkAttribute` 是不同字段。
- 一心案例转换仅作方法参考：SDT Slash/Light Hit/Thrust/Neutral `1/2/3/4` → NR `0/1/2/3`；`Light Shoot 9`（剑气/枪弹）按载荷逐行适配；NR `Bullet.atkAttribute` 默认 `254 None`，`0` 不是 None。面对新 Boss 重新按枚举映射。
- `guardCutCancelRate` 是通用格挡减伤修正，必须按源值/平衡设计决定，不能用固定规则修改。削韧 `atkSuperArmor`、`atkStam`、`atkSa_JustGuard`、血量、异常抗性不是同一个东西；一心 2.0.x 的 10/30 阈值只是当时设计，不推广。

### AI、回调与变招

- 还原源决策前，先读取实际运行的公共 AI 与角色 AI；点名 API 签名、返回值和目标版本差异。同名 HKS 函数不等于同接口（例如 `SetThrowFlag` 参数个数/类型可能不同）。
- `RegisterTableGoal` 会改全局与当前 Goal；按实际签名调用 `self`/`ai`/`goal`。普通 `Activate` 的距离权重是**起手选招**，不是中途 Interrupt 变招；`Kengeki` 入口执行≠已选中；玩家用物品中断单独分类。
- `Goal.Interrupt` 返回 true 必须对应有意消费的事件；不要无条件吞掉受击/防御/转场中断。转场中避免双排；没有候选时返回 false，不清队不强插。
- 每 Boss 状态优先用实体自己的 Number/Timer/`StringIndexedNumber`；Lua 全局/上变量在多实例间共享，旧项目 `ISSHIN_PHASE` 不是新项目模板。
- 方向：本项目实测 NR 左右判定不可靠，玩家打防就**降维到单侧**，不照搬源左右两套硬直/权重；新项目仍要训练场验证方向判定。
- 离线测试固定输入（近/中/远、侧后、高低差、边界、双入口竞态、受击、死亡、多个实体），比较队列前后与动态动作序列；区分“排入了”“动作请求了”“实际播放了”。

### 玩家打防变招（Guard / Kengeki）

1. 先分清谁出刀、谁防住：Boss 防玩家是 Boss 自身防御交接；玩家防住 Boss 才走“打防后改招”。
2. 信号要与版本绑定并全量扫描实际包：一心案例用攻击者侧 `INTERUPT_ReboundByOpponentGuard=17` 和目标侧观察 `707030/707053` 等多路信号；不能从一个武器/普通格挡外推。普通举盾或 `IsTargetGuard` 不单独证明接触。
3. 逐刀资格从写出动画的真实 `type 1` 窗口与 Judge 生成：
   `目标 TAE type 1 → BehaviorJudgeID → 源/目标 BehaviorParam → 源 justDeflectedAction 与目标 AtkParam 允许防御条件 → 仅在合格刀追加私有 token/callback 窗口`。保留源窗口容差，不按动作名整招放行，也不给全招共享一个固定 9 秒锁。
4. 窗口/记忆/计数按交锋实例管理；转阶段重置，只让“实际已改排”累计；考虑冷却与候选耗尽。目标侧回调不含可靠攻击者身份时，必须写明距离/阶段等限制和可能的误归因。
5. 测试：固定短连段正例、无资格刀负例、空举/挥空、不同盾与被动、连续交锋；训练场通过后再测阶段与出击。

### 距离触发变招（Distance Interrupt）

1. 对每个源距离分支先列完整五段：`source TAE producer → SpEffect 周期/瞬时 → 映射与 Observe → 距离/角度/状态/随机条件 → ClearSubGoal/AddSubGoal 目标`。
2. 还要证明 producer 可由主线进入。例：一心 P1 `205032` 来自 3006/3007/3072；而 3010 的 `205028/5029`、3032 的 `type66 5028`、3103 的 `5025`、3084 的 `5037` 虽有部分 producer/代码，却未证实在 P1 540000 主线（Act/Kengeki/Interrupt）可达，不能硬接。
3. 只改已证明缺口，不把可触发动作凭空塞进招池；已存在的 consumer（如 `5034` 且常驻 200050/639316、P2/P3 `5027/5031/5034`）先回读再决定，不重复添加或叠加私有 token。
4. 周期必须从真正的周期行复制/新建：一心 OPT202 用私有 `639323`（`motionInterval=0.3`，`cycleOccurrenceSpEffectId=639304`），目标用 `Isshin_GuardSignalToSource` 把 `639304 → 5032`，P1 `dist ≤ 3 − hitRadius` 时清队并排 3077；不要覆盖全局 5032、源 205032 或玩家脚本。
5. 只改 TAE 已有 `type 67` 载荷中对应窗口的 4-byte 效果 ID（或按源精确新增）；保持时间、载荷其余字段与其他事件。写入后回读：新效果行、周期子 ID、阈值、目的动作 Judge/行为行均存在；移除新增行后 regulation 可逐字节还原。
6. 不凭“有分支/有事件”宣称实机可用。训练场做正控（在窗口内满足距离/角度）、负控（超距/窗口外/方向不对）、已出刀后靠近、侧背接近；记录实际动作号与时间。

### 投技与双人同步（Throw / victim sync）

1. **四条链一起闭**：`起手 Atk（throwFlag=1 / throwTypeId）→ 私有 ThrowParam → 攻击方 atkAnimId（type304 第二整数→结算 Judge；type67→投中信号）→ 玩家 defAnimId → AI 追击`。抓取行只抓取，结算 Judge 只结算一次；警告/命中信号不等于伤害（永真 3025/4100 案例）。
2. 私有 `ThrowParam` 核对 `AtkChrId/DefChrId/throwTypeId/atkAnimId/defAnimId/atkSorbDmyId` 与引用唯一性；不要覆盖其它角色的配对或照搬源 `throwTypeId`。目标行为图已有投技槽时按目标语义映射。
3. **玩家入口先审计再复用**：查行为图选择器、旧 `ThrowParam`、TAE 导入、HKS/脚本与整合包/底包引用；共享槽不是永久空闲。受身按目标骨架**骨名与父级**重定向，保留源帧数、根运动与时长；不要因时长相近代用别的角色动作。离线误差不替代实机姿势、落点与起身。
4. **不改 `c0000.hks`/玩家行为图/骨架；共享玩家文件最小改动**：仅原地修改目标动作的时间表/指针与动画成员，其它动作、事件组与成员逐字节不变；锁定底包哈希，整文件覆盖须声明不合并及更新后复检。不要整份重写 TAE。
5. 预警可保留源危字/原声并叠加平台特色音与 FX；FX 挂**本角色真实手 Dummy**，吸附点/受击点不等同手挂点。预演层移除抓取判定，正式版恢复。
6. **投中追击有界**：`type67` 转私有 token 后用短 timer + flag 锁存；`IsThrowing()` 时先 Wait 再返回，不重入；仅非投技/非爬梯/双方 HP>0 才清队排一次追击（如 3026），抓空/过期/死亡不排；投技中屏蔽冲突信号，中断遍历全部 `GetSpecialEffectActivateInterruptType(i)`。先固定单招实机确认，再接自然 Kengeki/冷却；离线模拟只证明 Lua 状态机。

### 复读、请求路由与冷却

- 先区分两个问题：**AI 为什么又可再选这招**（权重/阶段/冷却）与**已发请求为什么又被消费/重起**（HKS 路由/状态上报/过渡）。冷却已亮仍立刻重起 → 先查请求路由，不要先延长 CD。
- 新动画状态若已达到目标公共脚本的编号范围，优先补齐行为图/叶子让原生 `ExecAttack` 路径处理；不要自写 `Fire` 绕过 `ResetRequest`。对照加载的实际 `cXXXX.hks` 与公共脚本，不硬改 `c9997.hks`/玩家脚本。
- 冷却以“起手挂自体 token”实现时，给该组所有实际执行的完整动画（含偏移动作）在起手窗施加，并审查普通/追击/剑戟/中断全部调用点；冷却内权重写 1 仍可能必选，必要时清权重或回退到合法候选；过期只是恢复候选资格，不是定时必出。
- 验收记录完整动作号与进度回落，不把相邻帧、同动作两波剑气、一次连段算成多次起手；HUD/探针计数不能替代实际排招。

### 阶段、地图事件与对话

- 先选最小方案：单套 AI 不要造 P2；残血加权在同一 Activate 改权重；换武器/动画集用同一决策框架 + TAE 持久标记；只有同实体确实承接两套源决策才拆分派；只有需要地图演出/外部条件才加 EMEVD。阈值只保留一个权威。
- 训练场先验证战斗；出击先不改决策只替换必要资源；需要地图控制时将请求/标记/台词逐层加入。避免 `Set Character AI ID` 这类历史方案，除非有隔离实验证明。
- EMEVD 定义≠运行：确认 Event 0 可达、slot、初始化、重入与复位；旗和事件号不是同一张表。请求→Lua→TAE 状态→地图后续动作要分层留证，定义死亡/超时/取消退出。
- 对话链独立：`MSB TalkID` ≠ `TalkParam 行号`；`TalkID → 对应 ESD 成员 → 入口/模板组 → bank/id 参数(TalkParam 行) → msgId→FMG + voiceId→bank/媒体`。`CallDone` 只是子调用返回，不代表音频播完；可读/可见/可听分别验，避免 TAE 与 Talk 同时说同一句。

### 守夜 Boss 与平衡

- 用实际胜出 `regulation.bin` 查 `LotResultPlayAreaParam.bossId1/2`、`SmallBaseMapVariationParam`，再核对 MSB 实体/组/夜次；文件名和 part 名不可靠。
- 守夜显形常是挂点+时间轴两层；`2006[03]`/事件动画状态存在不等于有动作，要查对应 HKX/TAE 与 fixed point Dummy。死亡是真实致死/尸体逻辑，不要用固定秒禁用冒充。
- 奖励链 `rewardItemLot_2 → ItemLotParam_enemy → ItemTableParam/装备池`；只改经验证的发放字段，不整行搬供体抗性/倍率/免疫。第二夜是换排期和结算事件实参，不只是对调 bossId；不要强写完成旗掩盖结算失败；改动会全局影响该地图槽，需说明随机池限制。
- 平衡数值先建立“实际启用 attack 行”的标尺（区分引用次数、五系、防御、多段、独立弹体、成长/深度/人数），阈值为设计选择必须写明来源；1.70/1.85 等是项目版本，不通用。

### 布料、外观与性能

- 先分层：绑定姿势/蒙皮错误（骨名/父级/权重/palette）≠ 布料求解问题（`700 *_c.hkx`、`1200 *_c.clm2`、双位置流、约束图）≠ 材质/显示问题。757 节点≠199 动画骨；300 布娃娃≠衣物模拟。
- 只转换实际可达的衣物对象图；保留共享引用/对象身份。CLM2 下标与 FLVER 连续下标不同，subType 不能混；约束 ID 按局部静态数组。只对已证明可等价替换且全覆盖/依赖正确的算子做 PN 适配（如一心第二组 3–5），否则停。
- 最终优先修改锁定基线的原始文件/成员，不把通用写入器的规范化输出直接当验收；检查所有状态/过渡、远近、急停、重载、死亡。预览写出文件后再装；FX 只改数值槽；隐私/日志/旧包不打包。
- 残留血迹等视觉问题先区分：游戏血迹系统、模型/材质贴图、特效/遮罩；另行实验，不与布娃娃/布料混为一谈。

### 发布与复检

- 冻结只读输入并记录 SHA-256；新包从固定基线 + 经验证的差量构建，不把旧主包整份带回来。共享文件是整文件覆盖，不会按行自动合并；写入口先断言旧值/哈希。
- 发布只包含计划内文件：核对 manifest `relativeRoot=mod`（避免 `mod/mod/` 嵌套）、35 项内容/39 项 ZIP 等按项目模板的实际数字、单份 DLL、语言/署名、隐私扫描。最终 ZIP 解包后重新读取验证：哈希、CRC、成员、逐行差异、TAE 窗口、参数反还原、非目标文件逐字节一致。
- `content-variants.json` 的 `Path / Source / InstalledSha256`、`source-profile.me3`、`me3-live.log`、`Logs/<ID>.summary.json` 才说明实际挂载；导入列表/覆盖路径不能证明来源。
- 从最终成品独立回拆复验；保留旧包与回退步骤。报告明确「已构建」「已安装回读」「玩家看到」「玩家接受」「多人验证」是哪一层。

## 4. 症状 → 第一检查点

| 症状 | 先查 | 不要先做 |
|---|---|---|
| 技能莫名触发 / 同包互撞 | 命名空间、最终胜出文件、ID/效果四查 | 假设数字空就连表套 |
| 有刀光无伤害 / 只出一段剑气 | 实际播放完整动作、TAE type 1/2、Behavior、Bullet 树、Dummy | 先调伤害或加 cap |
| 近身伤害翻倍 | 同帧近战+子弹、父弹多击、命中间隔、重复事件 | 先砍攻击行 |
| 有伤无光/音画错位 | 实际 SfxResBankId 的 fxr/bank、TAE 与 Talk 音源是否重复 | 重造整套 FX |
| 待机/不追击/P2 不启动 | 07 决策树：胜出文件→脚本请求→注册→回调→阶段→候选→子目标→播放→伤害 | 叠定时器/强制动作 |
| 召唤后停 anim 0（NPC 待机）/ 整图转换后不出招 | 是否用 NR 原生行为图底座；`ExecMove/ExecTurn/ExecAIAttack/ExecStep` 槽位与图内状态/事件/叶子；自然 AI 契约 | 只改 `Idle_SM.startStateId`、加 `pcall`、空队强插；整张源图直套 |
| 动作能播但原地滑/不位移/不转身 | 实际 `m_extractedMotion` 是否为 null；模板是否带 `hkaDefaultAnimatedReferenceFrame`；末位移/末旋转与骨映射 | 只看轨道数或 HKX 可读；为源无位移片段补造根运动 |
| 同一招反复起手 | 先 HKS 请求路由/状态上报/过渡，再 AI 冷却/权重 | 直接延长 CD |
| 打防没变招/误触发 | 先分敌我攻防与多路信号；逐刀资格、窗口、单侧、冷却、候选、误归因 | 把所有盾/格挡当同一事件 |
| 距离变招不触发 | producer 可达/周期/映射/观察/阈值/目的动作存在/窗口正负控 | 凭 consumer 硬接 |
| 投技姿势不对/抓空也追击 | `type304` 结算 Judge、`ThrowParam` 配对、共享玩家入口选择器、受身骨名/父级/帧数、`type67` 锁存与 `IsThrowing` 等待 | 因时长相近借用其它角色动作；全局替换共享槽；Activate 直接排追击 |
| 玩家受身卡住/其它玩家动作异常 | 目标动作时间表/释放事件类型、行为图入口、是否整份重写并改动其它动作/成员、底包基线 | 改 `c0000.hks`；照搬源事件；整份重写共享容器 |
| 过线无反应/卡过场 | Event 0、slot、旗锁存/复位、标记施加与观察目标、TAE 标记、主 Goal | 同时改地图和 Lua, 强写旗 |
| 台词没声/重叠 | TalkID→ESD→TalkParam→msgId→FMG、voiceId→bank/media、CallDone 当结束 | 直接换语音文件 |
| 守夜黑雾/死亡/夜二不结算 | 真实槽与夜次、组、实体、事件链、旗、奖励字段、PlayArea | 用隐藏角色/固定禁用 |
| 破韧后起身怪/转身滑步 | 阶段实际选择器偏移、起身动作、根运动、TAE 末段/转向帧 | 改 AI 权重/冷却掩盖 |
| 布料拉伸/不动/切远异常 | 先静态蒙皮 vs 求解器，再看 CLM2/材质/显示绑定/状态图 | 重刷权重或删节点 |
| 改完像没生效 | `content-variants.json` 的 InstalledSha256 + 重启/加载顺序 | 继续叠代码推测 |
| 两个近似版本一个行一个不行 | 对照实际胜出文件字节、大小/数量/路径，先与工作版对齐 | 造第三套理论 |

## 5. 交付报告格式

完成分析或构建后，用简洁格式回复：

1. **结论**：一句话诊断/修复与触发时机。
2. **证据**：逐条链路，标 `[回读]/[模拟]/[实机]`，说明排除了哪些替代解释。
3. **改动**：文件、表/行/字段、TAE 事件与新增私有 ID 的精确清单；写清未改什么。
4. **验证边界**：已做的文件级/模拟检查；用户仍需做的训练场正负控与联机；不要把计划内说成已完成。
5. **产物与回退**：路径、SHA-256、安装/卸载、旧包保留。

遇到信息不足的日志：先说明缺失哪种证据（堆栈行、挂载文件、动作号、时间），再给出下一项最小可观测检查，不要捏造模组名或根因。

## 6. 按需深入

按当前阶段只加载需要的文件，避免一次读完：

| 需要 | 参考 |
|---|---|
| 立项、目录、角色壳/物理、ID 台账、攻击/投射体、跨游戏枚举 | `references/pipeline-assets.md` |
| Lua AI、回调与冷启动、打防/距离变招、Kengeki、冷却/复读、阶段迁移 | `references/combat-ai-branches.md` |
| 投技配对、玩家受身重定向、共享玩家文件、预警与投后追击 | `references/throw-sync.md` |
| 地图事件、Talk/语音字幕、守夜接入与结算、平衡、发布/联调 | `references/nightlord-release.md` |
| 姿态/转身/起身、布料、血迹与画面性能 | `references/cloth-motion.md` |
| 症状排查表、验收矩阵、决策树 | `references/symptom-routing.md` |
| 新项目登记表模板与测试记录模板 | `assets/templates/` |

更完整的案例见本仓库 `workflow/`（23 章手册）及 `JiMiLaw/docs/SekiroBossPort/`（21 章项目原始现场记录）；只作为案例参考，不要把其中一心或永真的 ID、阈值、哈希当通用常量。
