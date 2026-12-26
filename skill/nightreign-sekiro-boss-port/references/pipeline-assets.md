# 管线、资产与 ID 审计

## 1. 立项五问与项目骨架

1. **源身份**：源角色在哪张地图、哪个 Entity、哪个剧情版本？同模型可挂不同 ThinkParam，本体/心中版/剧情替身不能只靠 `cXXXX` 区分。
2. **目标模式**：训练场、野外、守夜还是夜王？按体型、持械方式、地面运动、死亡方式选 NR 供体；模型、行为图、AI、物理和地图槽可分别选供体。
3. **机制范围**：只狼的架势、忍杀、危技、雷反没有天然的一一对应；逐项标记保留、替代或取消。
4. **阶段结构**：普通单 AI、同 AI 强化、同实体两套决策，还是两个身体接力？先画源地图/脚本关系，不要默认做 P1→P2。
5. **验收环境**：哪个 NR/整合包/语言/离线配置？读取真实胜出文件；保留不装此 Boss 也能正常结算的对照。

建议目录（项目隔离，名字可换）：

```text
bosses/<代号>/
  plan/             范围、来源、ID 台账、差异说明
  work/source/      原件清单、只读导出与散列
  work/target/      NR 原版、整合底包与供体分开
  work/analysis/    逐招表、引用图、异常清单
  scripts/          可重放转换、补丁、回读与测试
  work/stage/       本轮必要差量；不长期囤整包
  verified/         已通过的版本清单、测试记录、复建说明
```

所有输入先记版本与 SHA-256；每次变更只产出一个新目录/新输出路径，不覆盖 frozen/verified 包。

## 2. 源解析、角色壳与物理

先建逐招表：每个完整动画 ID 记录动画集/基础动作/选择器/引入链/原始片段/时长/位移和转角/判定窗/发射窗/特效/音频/SpEffect/派生与释放窗口。用姿势、轨迹、判定与 AI 调用共同定用途，不凭文件名猜。

角色壳过关顺序：

1. **容器与路径**：保留供体成员 ID、内部路径规则、标志和压缩；回读能找到目标 `cXXXX`，不能只对源 DCX 改名。
2. **骨架/绑定/动画集**：同系保留源骨序、Master 和根运动；核对绑定姿势、父子、缩放、轴向。一心的 199 骨、hk2016→hk2018 是案例不是常量。检查 HKX 类型信息、相对数组 PTCH 与 compendium 依赖。**根运动由模板的 `hkaDefaultAnimatedReferenceFrame` 承载**；若转换器使用不含参考帧的 idle 模板，`m_extractedMotion` 会变成空，跑/转身/攻击的位移与旋转会静默丢失。转换后回读末位移/末旋转，不为源无位移片段补造根运动。
3. **模型与材质**：FLVER 权重/骨索引/网格节点/材质槽/UV/切线/剔除/显示遮罩/包围盒；TPF 纹理名/格式/mip/远近版本；区分移动碰撞、玩家打 Boss 受击体、Boss 打玩家攻击体、锁定点与部位倍率。
4. **物理与布料分开**：死亡飞散先查骨索引/物理映射；袖摆黏连按 `cloth-motion.md` 查蒙皮/CLM/显示链，不先改 AI。
5. **参数行**：补齐实际需要的 `ChrModelParam`、`NpcParam`、`NpcThinkParam`、名称 FMG、锁定相机、部位行；检查模型、`behaviorVariationId`、`SfxResBankId`、常驻效果与 AI 指向。新行按 ID 排序并重复读取；不继承供体剧情效果。

**验收 A**：隔离配置里能召唤、锁定、被打、死亡、再次召唤。模型可见不是完整通过。

### 2.1 行为图：优先用 NR 原生底座，不要整图替换

只狼源行为图整图转成 hk2018 后直接套在 NR 角色壳上，外观可能正常、待机也能播，但 NR 公共 `c9997` 的动作请求会失配：`ExecMove` 需要走跑 `2000–2003 / 2100`，`ExecTurn` 需要 `5000–5003`，`ExecStep` 需要 `6001–6003`，`ExecAIAttack` 通过 `Fire("W_AttackN")` 需要 `Attack_SM` 中对应状态与事件；源图的编号、状态名和通用 Run/Step 槽并不相同。先列 NR 公共 HKS 的请求契约与目标图内的真实状态/事件/叶子，再决定缺什么。

优先保留已验证的 NR 原生行为图与角色 HKS 壳，按上述槽位映射并接入源动作、TAE、判定与自然 AI。只改 `Idle_SM.startStateId`、加 `pcall` 吞错或在 `Interrupt` 中空队强插攻击，不能弥补契约不匹配。永真 P1 的完整排查与槽位表见工作流第 22 章（`workflow/22-native-behavior-graph.md`）。

## 3. ID 与 SpEffect 审计

### 3.1 检测单位

检测的是 `命名空间 + 作用域 + ID + 含义 + 最终来源`，不是“这个数字搜不到”。

| 命名空间 | 同查项/易漏项 |
|---|---|
| `cXXXX`/资源路径 | 原版、角色行、已启用包、BND 成员；后加载整文件会遮蔽同名资源 |
| 各 PARAM | 行 ID、目标版本定义、引用者、排序、`disableParam_NT`；空行可能已有消费者，供体行可能被改写 |
| BehaviorParam | 行号与 `variationId + behaviorJudgeId` 组合、类型、refId；玩家/NPC 分开 |
| AI | `logicId`、主 Goal、AfterAttackAct、辅助 Goal、文件 stem、注册名、`.luagnl`；`g_LogicTable` 与 `g_GoalTable` 不同 |
| 动作 | 角色/动画集/基础 ID/完整 ID/状态/Dummy/Judge；同一基础号在不同集可能是两招 |
| 地图 | 地图版本、EntityID、实体组、事件 ID、slot、旗与范围写；事件完成可能占同号旗 |
| 对话 | TalkID、ESD 名/组、TalkParam、FMG 容器/行、voiceId、Wwise 事件/媒体、各语言 |
| 特效/声音 | FXR ID、资源清单、模型/纹理、SoundBank、短 ID 与媒体号；同场 bank 之间也会冲突 |

### 3.2 四次检查

1. **选号前**：采集原版、整合主包、有效覆盖层、项目预留 ID 四份索引；同时建“被引用键 → 生产者与消费者”。保留候选段，不宣称一大段永久空闲。
2. **移植时**：建 `源表+源ID+语义 → 目标表+目标ID` 映射；动作必须区分新增、同义复用、刻意替换、禁用并改调用方。替换先钉旧行指纹。
3. **构建后**：从写出的 regulation/Lua binder/TAE/MSB/EMEVD/ESD/FMG/bank 重新读依赖；逐表 diff、查重复键排序、孤儿和循环。跨表 `0/-1` 是否为空看字段定义。
4. **启动后**：按 `content-variants.json` 比对 `Source` 与 `InstalledSha256`，再看 `me3-live.log` 和注册回执；同名 Lua 被请求也要确认顶层执行、表/函数身份并验证真实 `Activate`。

二进制小端搜索只作初筛；参数化指令、表达式、范围引用会漏。对 EMEVD 要还原 `Event.Parameters` 的指令索引、目标字节、来源偏移、长度；对 Lua 查符号常量、裸数、计算值与注册项。

### 3.3 SpEffect 语义审计

先分用途，再看数值：

| 用途 | 写入者 → 读取者 | 判断标准 |
|---|---|---|
| 瞬时派生信号 | TAE 66/67、命中 → Observe/Interrupt | 施加给自己还是敌人；激活/消失事件；窗是否跨采样帧 |
| 持久阶段 | 地图或 TAE → AI/地图等待/行为选择 | 哪步置位、何时清除、能否被替换、重开是否复位 |
| 伤害与异常 | Atk/Bullet/关联效果 → 命中目标 | 修正、异常积累、属性、目标、叠加、附带诅咒 |
| 系统标记 | NR 自带效果 → 公共逻辑/动作/队伍/玩家 | 复用保留目标语义；不把玩家身上的判定私自改私有 |

**生产者全搜**：NpcParam 常驻效果、SpEffectSet、TAE、AtkParam_Npc、Bullet 槽、效果替换/周期/结束链、事件与脚本。**消费者全搜**：AI Observe、Has、激活/消失中断、Kengeki 映射、HKS、EMEVD、ESD、其他表。只迁一端会导致“效果正常、派生消失”。

检查字段：`effectEndurance`、`spCategory`、`categoryPriority` 及分组、`stateInfo`、`animIdOffset`、`effectTargetSelf/AI`、`replaceSpEffectId`、`cycleOccurrenceSpEffectId`、关联行为、冷却/倍率/免疫/状态槽。换行号不等于换语义；只做 token 时从已验证目标空效果复制，清掉无关行为。源数据悬空引用要登记，不自动补空壳。

**一心案例（只作演练）**：P1 十字斩 `3006/3007/3072` 的 TAE type67 `205032` → 0.3s 周期 `5032` → P1 Interrupt `d ≤ 3 − hitRadius` → 3077；目标用私有 `639323→639304→5032`，不覆盖 NR 全局 `5032`（与铁眼技能相关）。`639360` 是地图过线请求；`639340` 是 TAE 持久姿态偏移，两者不要混。详见 `combat-ai-branches.md`。

## 4. 行为图、TAE、攻击与投射体

### 4.1 动作链

```text
Lua 子目标动作号 / 地图强制动作
 → 对应 HKS 事件与 W_Attack…/W_Event…
 → 状态机入口、过渡、CMSG 选择器及 animId
 → aNNN 叶子、内部动画索引、HKX/TAE 导入链
 → 命中、声音、状态、派生、释放、回待机
```

- 新增动作必须查事件、通配过渡、状态 ID、生成器、叶子、动画名索引；只有 HKX/TAE 不够。
- 动画偏移是选择器：`a000` 基础，`a001` 偏移 `1,000,000`，`a100` 偏移 `100,000,000`；核对实际选择器，不靠加法推断。
- 替换片段前列出所有导入该片段的 TAE 项（死亡条目常导入另一片段），避免破坏其他姿势。
- TAE 逐字段按 SDT/NR 模板转换；检查类型、字节长度、默认、枚举、时间单位、速度；`params=null` 表示工具未解码，不是事件无参数。保留哨兵、必要填充；未知字段不批量清零。
- 朝向/转身/重瞄/释放窗口看完整动作：`224` 朝向，JT `7/23/78/79/86/122` 等；窗口放源实际时刻（转到位/末段后），不统一贴到最后命中。强制演出另查霸体、失衡、死亡与打断退出。
- NR 经验：根运动 ≤ 29.7s / 892 reference samples；单动作过长会被引擎自身转动。检查动作寿命覆盖演出，并确认目标模板带 `hkaDefaultAnimatedReferenceFrame`（否则 `m_extractedMotion` 为空，运动静默丢失）。

### 4.2 判定与投射体

```text
NpcParam.behaviorVariationId + TAE.BehaviorJudgeID
  → BehaviorParam（核对 variationId、behaviorJudgeId、refType、refId）
    ├─ refType=0 → AtkParam_Npc → Hit 槽、半径、Dummy 对、伤害、效果
    └─ refType=1 → Bullet → HitBulletID / intervalCreateBulletId / …
                     → AtkParam_Npc → 状态、伤害、异常
显示：TAE FX / Bullet sfx → FXR → 纹理/模型/材质/资源清单
```

- `refId` 是引用行号，不是 Judge；不要用 Atk 行直接填发射事件。行为行号命名法（如 `200000000 + variationId×1000 + judge`）必须对照供体和实际字段，不能盲猜。
- 建立**终点在前的**投射体：先复用/建好同类 Atk/Bullet/Behavior，清供体遗留异常，再从末级父弹向上接 Behavior/TAE。发射 Dummy 必须在移植后 FLVER 存在且朝向正确；地面波用稳定参考骨/地面 dummy。
- 追 `HitBulletID`（命中路径）、`intervalCreateBulletId`（周期路径）、等待/间隔/生成条件、死亡/超时等引用；用路径栈查环、已读集合去重，保留多父节点边。`atkId_Bullet = 0 / -1` 不等于无伤害，子弹可能只生成下一层。
- 逐项核对 `life`、初速/加减速/重力/跟踪/半径/穿透/地形碰撞/发射角/弹数/间隔/最大存量；速度×寿命只是估算。规范事件载荷按目标模板字段写（一心案例：源 type 2 为 32B，目标模板为 24B；新招不可截断）。
- 验证因果：一次只开一条发射支路，固定距离/朝向/倍率，确认命中归属；再恢复近战/子弹/FXR。测平地、坡、墙、转身、远/近身、多人目标。确认精简包无测试弹。
- 一心 `3045` 案例：该招两条 type 2（Dummy 510、Judge 270/275）+ 一条 type 1；270→Bullet 63900270(命中)→63900271→Atk 6390270；275→周期父弹 63900275→63900272→63900273→63900274→Atk 6390270。**有节点不等于实机每发都触发**；需测碰撞/地面/命中间隔。
- 症状分流：无弹无伤先查实际完整动作/TAE/字段/Dummy/初始碰撞；有弹无伤查外观父弹、生成条件、Atk/阵营/目标；有伤无光查实际 `SfxResBankId` 对应 `sfxbnd`；声音错位分动作音/命中材质音/子弹音/Talk 语音。
- 投技不是普通近战判定：另配 `ThrowParam`、`throwFlag`、`type304` 结算 Judge 与玩家受身入口；配对、共享玩家槽位、受身重定向与投后追击见 `throw-sync.md`。

### 4.3 跨游戏攻击属性与削韧

- **先读枚举和两份定义**，再映射字段。Smithbox `Assets/PARAM/{SDT,NR}/Param Enums/ATKPARAM_ATKATTR_TYPE.json`、`Defs/AtkParam.xml`、`Defs/Bullet.xml` 是依据。不要对已映射过的表反复套规则。
- 一心案例映射：SDT 物理属性 `1 Slash / 2 Light Hit / 3 Thrust / 4 Neutral` → NR `0 Slash / 1 Strike / 2 Pierce / 3 Standard`；SDT `9 Light Shoot` 属越界适配，按剑气斩击或枪弹刺击逐行选择；NR 原生防御行保持 0。
- **`AtkParam_Npc.atkAttribute` 与 `Bullet.atkAttribute` 分开**。NR Bullet 默认 `254 None`（`0` 是 Slash，不是 None）；物理类型写在伤害 Atk 行。31 条一心弹体改造只动属性，不动子弹链/命中窗/共用资源。
- `guardCutCancelRate` 是通用格挡减伤率修正；`guardCutCancelRate=-30` 与 `guardCutCancelRate=0` 的盾防差异必须按源/设计验证，不把一心的“归零”当通用做法。
- `atkSuperArmor` 不能单独推断硬直；另查 `dmgLevel`、对玩家覆盖与目标状态。`atkStam`、`atkSa_JustGuard`、Boss 自身 SA 耐久与玩家精力分开。
- 削韧/伤害分档是**项目设计**：一心 82 条有效攻击行的 10/30（源值 2–143→10，≥144→30）只为该案例；不要复制阈值到其他 Boss。锐利通道一心保留在 NR 神圣通道，不等于所有来源都如此。

## 5. 工具与证据入口（项目内）

常用形状（占位符须替换，输出到新目录）：

```text
BndExtract.exe <角色.anibnd.dcx> .tae <临时目录>
TaeDump.exe --tae <解出的.tae> --anibnd <角色.anibnd.dcx> --template <NR模板.xml> --out <输出目录>
ParamTool.exe dump <regulation.bin> AtkParam_Npc <Defs/AtkParam.xml> <行号>
ParamTool.exe dump <regulation.bin> SpEffectParam <Defs/SpEffectParam.xml> <行号>
EmevdDump.exe <地图.emevd.dcx> 0 <事件号>
BndExtract.exe <AI.luabnd.dcx> .lua <输出目录>
HksCompile.exe <输入.lua> <校验输出.hks>
PackAssets.exe luabnd <模板.luabnd.dcx> <输入.lua> <输出> <oldStem> <newStem>
```

以项目实际编译路径与版本为准；工具 `params=null` 时要回到原始 TAE 载荷/参数行核对。优先用脚本做可重复的回读、反向还原与计数，不凭截图/印象判定。
