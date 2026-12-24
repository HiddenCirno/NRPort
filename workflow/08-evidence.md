# 08｜工具入口、数据来源与 D83 / D86 回归锚点

当前打防基线：[D86 实机记录、文件指纹及复建依赖](09-guard-branches.md) · [打包时的逐刀表](examples/D86-strikes.csv)。以下 D83 快照保留为“转阶段后能否恢复主动攻击”的早期对照；不要将两版覆盖层叠装。

[总目录](README.md) · [项目模板](templates/README.md)

下列是 `JiMiLaw` 内的相对位置，不要求手册 ZIP 附带游戏文件。`ISS/` = `bosses/isshin/`。旧文档的当前版本指写作当天，优先级为：同场玩家与日志、最终实装回读、离线模拟、历史方案。旧 gate 目录有清理记录，不假设随时可重跑。

## 工具路线

| 任务 | 项目位置 | 用法边界 |
|---|---|---|
| 资产盘点、动作目录 | `ISS/scripts/README.md`、`inventory_isshin.py`、`build_catalogue.py`、`asset_census.py` | 先查项目内硬编码路径、输出位置和候选 ID；不要直接对新 Boss 原地运行 |
| 模型与骨架 | `ISS/scripts/` 下 `ChrInspect`、`FlverInfo`、`FlverBuild`、`TpfBuild`、`HkxMeta` | 先读后写；保留源/供体版本与骨名映射 |
| 行为与时间轴 | `ISS/scripts/IsshinBuild/P2Patch.cs`、`TaeBuild`、`TaeDump`、`BehDump` | 选择器、动画集与 ID 列表是一心特定逻辑，不可整表复用 |
| 参数 | `ISS/scripts/check_ids.py`、`ParamTool`、`ParamPatch`；`tools/Smithbox/src/Smithbox.Data/Assets/PARAM/NR/Defs/` | 只读查询用 ParamTool；补丁器内的历史命令不是通用安全写入接口 |
| AI 与事件 | `ISS/scripts/S3Debug/`、`HksCompile`、`PackAssets`；`ISS/work/tmp/p1p2_audit/tools/` 下 `BndExtract`、`EmevdDump`、`BehInspect` | 先提取和回读；脚本文本、编译输出与 BND 成员逐一核实 |
| HUD 与模拟 | `ISS/work/tmp/isshin_diag83/make83.py`、`check83.py`、`package83.py` | 引用 D82、B3.78 模拟夹具、PRELOAD 与本地运行库；不要把旧战斗机制带回来 |

### 已核对的命令形状（占位符须替换，输出只用新目录）

```text
BndExtract.exe <角色.anibnd.dcx> .tae <临时目录>
TaeDump.exe --tae <解出的.tae> --anibnd <角色.anibnd.dcx> --template <NR模板.xml> --out <输出目录>
ParamTool.exe dump <regulation.bin> NpcThinkParam <Defs/NpcThinkParam.xml> 63900100
ParamTool.exe dump <regulation.bin> BehaviorParam <Defs/BehaviorParam.xml> 263900275
ParamTool.exe dump <regulation.bin> Bullet <Defs/Bullet.xml> 63900275
ParamTool.exe dump <regulation.bin> AtkParam_Npc <Defs/AtkParam.xml> 6390270
ParamTool.exe dump <regulation.bin> SpEffectParam <Defs/SpEffectParam.xml> 639340
ParamTool.exe dump <regulation.bin> TalkParam <Defs/TalkParam.xml> 63940002
EmevdDump.exe <地图.emevd.dcx> 0 49249001
BndExtract.exe <AI.luabnd.dcx> .lua <输出目录>
HksCompile.exe <输入.lua> <校验输出.hks>
PackAssets.exe luabnd <模板.luabnd.dcx> <实际打包输入.lua> <新输出.luabnd.dcx> <oldStem> <newStem>
```

工具路径以本地编译结果为准，本次 `TaeDump` 在 `bin/Debug/net10.0`，`ParamTool` 在 `bin/Release/net10.0`。命令行按路径逐个传参；Windows 路径有空格须引用。`EmevdDump` 给原始操作码/字节，公共事件仍需参数替换表。`TaeDump` 本次能数出目标 189 个动画、189 个 HKX 匹配，但部分 `params=null`；不要把空解析当成 0 值。另用源 TAE、目标原始字段及参数表核对。

## 哪些本地记录值得回看

| `ISS/` 相对路径 | 应看什么，不应照搬什么 |
|---|---|
| `S0/id_registry.md`、`S0/source_inventory.md`、`S2/STATE.md` | 最初选址、源清单、骨架/物理与参数排序教训；早期“空闲”不是现状 |
| `work/analysis/actions.csv`、`work/analysis/tae/tae_actions.json` | 源动作、时长、Judge、导入关系，特别是两套 3015 |
| `S4/B3_12_SPEFFECT_TOKEN_AUDIT.md`、`S4/B3_44_P2_FINAL_AUDIT.md` | 同号异义、命中目标和残余引用；旧统计需要按最终包重查 |
| `S4/B3_15_BULLET_AUDIT.md`、`S4/3045_PROJECTILE_FX_ALIGNMENT_AUDIT.md`、`S4/3044_DRAGON_FLASH_AUDIT.md` | 近战与 Bullet 区别、类型布局、双发射链及 FX 依赖 |
| `S4/EVENT_LAYER_PHASE_TALK_RESEARCH.md`、`S4/B3_66_TEST_AND_DIALOGUE_ROOT_CAUSE.md` | 地图入口、对话参考、子调用返回与播放完成不同 |
| `S4/GATE_S4B3_67.md`、`S4/GATE_S4B3_68.md` | 前者看战吼媒体；后者看单向 ESD、两句与锁存。**旧 009 切 AI 指令不保留** |
| `S4/AI_P2_SWITCH_NAMELESS_KING_RESEARCH.md`、`S4/B3_78_ARTORIAS_P2_AND_B352_COMPARISON.md` | 不同阶段架构；后者曾写错 a100，`5401` 实为 a001 |
| `work/tmp/p1p2_audit/unbnd/760000_dec.lua` | 第 94、319、696 行的两层分支。`46304` 配合永夜 NpcParam，不能直接说普通版必进第三阶段 |
| `S4/GATE_S4B3_83.md` | 实机最终恢复证据、诊断限制、实际胜出文件清单，优先于旧假设 |

## D83 快照（不是可安装的整合包）

固定模板 196、第一夜 4924。成功场 `2bac9ec1752c4e77b8488f5813cf7c19`。`Data/Runs/<ID>/me3-live.log:936–941` 两个战斗文件均有请求。`KimiParryHintProbe.log` 原始记录按 UTC+8：

- `189250` 21:58:02.040 首次渲染 3015；`189275` 21:58:08.343 队列出现 `41000 + 100003000`；随后渲染 100003027、100003013、100003009。
- `189731–189733` 100008400 → 100003032；另三次防御后见 100003011、100005201、100003011。不能仅凭相邻动作证明具体回调。
- `190265` 22:02:20.223 仍见 100003055。观察段内记录 24 种不同的 100003xxx 渲染动作。D83 六页数字未留存，不补填。

| 内容 | SHA-256 前 16 位 | 说明 |
|---|---|---|
| 地图 MSB | `50a4021152e91747` | 与 TEST01 同图 |
| EMEVD | `142c4bb45529fe49` | D83 13 条阶段事件及 HUD |
| 900900 | `5a93c68380a93328` | D83 入口探针 |
| 639900 | `bc4cba97bd05ba17` | 成功场仍为 D82 脚本，不在 D83 ZIP 中 |
| 简中 menu | `4392a38e2997303a` | D83 HUD 文本；不改原 TalkMsg |
| regulation | `6a3bd6228650383a` | 第一夜 |
| 地图 Talk BND | `b49db138e296dea5` | 已验的 B3.68 两句结构 |

D83 开发层 ZIP SHA-256：`688b71e3e97e239e5f449049e22f3c752c89b73902e29255abd6a2a3f70ac1e5`。复现用完整散列和实装来源，不用上表短指纹作自动放行依据。D83 证明成功组合，未证明需要预加载，也未证明去 HUD 后的最小发布版。
