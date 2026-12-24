# 03｜近战判定、投射体生成与特效

[总目录](README.md) · [逐招表](templates/moves.csv) · [子弹边表](templates/bullets.csv)

## 先证明是哪种判定

看源 TAE 和目标参数，不能凭画面判断。刀气可能是长胶囊、移动 Bullet、延迟生成的一列子弹，也可能只有 FXR。一个动作可以同时有近身刀判和两条独立发射链。

```text
NpcParam.behaviorVariationId + TAE.BehaviorJudgeID
  → BehaviorParam（核对 variationId、behaviorJudgeId、refType、refId）
    ├─ 本例 refType=0 → AtkParam_Npc → Hit 槽、半径、Dummy 对、伤害及效果
    └─ 本例 refType=1 → Bullet → 命中子弹 / 周期子弹 / 其他有条件的子弹
                              → 有效 atkId_Bullet → AtkParam_Npc → 状态与伤害
显示另查：TAE 特效事件 / Bullet 的 sfxId… → 对应 FXR → 纹理、模型、材质等依赖
```

本项目常规 NPC 行号按 `200000000 + variationId × 1000 + judge` 查找，必须同时核对实际字段与供体规则。`refId` 是引用行号，不是 Judge，也不保证与行为行尾数相同。不要拿 Atk 行直接填发射事件。

**跨游戏必查：[20 削韧、格挡与物理属性](20-attack-attributes.md)。** 先查两套 PARAM 枚举，再转换同名字段。分开核验 `AtkParam_Npc.atkAttribute`、`Bullet.atkAttribute`、五系 HP 伤害与 `guardCutCancelRate`；不要套用源值或按编号全表减一。

## 建一发可测的投射体

1. **还原源发射。** 对每个完整动画 ID 找 type 2 `BulletBehavior`，记录起止秒、DummyPolyID、AttackIndex、BehaviorJudgeID、AttachmentType、Source、Offset、Enable、StateInfo。另列同帧 type 1、纯特效、声音以及脚本补发。没找到 type 2 时，继续追派生效果、事件或近战长判定。
2. **先建终点。** 在目标游戏选同类 NPC 弹和攻击行，分配不撞号的 Atk、Bullet、Behavior。先填实际伤害行的属性、阵营、部位、削韧、命中间隔、格挡、特效槽。清除供体遗留异常。再从最末级子弹向上建立父弹，最后接入 Behavior 与 TAE。
3. **分别建发射与碰撞。** 确认发射 Dummy 在移植后的 FLVER 中存在且朝向正确。枪口跟武器骨，地面波需要稳定的参考点。逐项核对 `life`、初速、加减速、重力、跟踪、半径、穿透、地形/角色碰撞、发射角、弹数、间隔和最大并存量。速度 × 寿命仅是匀速无碰撞估算，不能代替实测。
4. **沿每条边递归。** `HitBulletID` 是命中路径，`intervalCreateBulletId` 是周期路径；查起始等待、间隔、生成条件、死亡/超时等其他引用。记录“当前路径栈”查环，另用已读集合去重，保留多个父节点指向同一子项的边。`atkId_Bullet=0/-1` 不足以判定无伤害，子弹可能只负责生成下一层。
5. **写 NR 格式事件。** SDT 一心早期审计中的 type 2 原始载荷为 32 B，NR 此模板为 24 B。这个样本尾部为额外字段；新招逐字段按目标模板序列化，不能把截断当通则。记录自然射出时点；一帧窗高速播放可能漏发，先测基线再单改窗口，不盲目拉长导致连发。
6. **验证因果。** 临时只开一条发射支路，固定距离、朝向和伤害倍率，用一次命中记录确认归属；分别恢复子弹、近战、FXR。单测平地、上下坡、贴墙、转身、远端、近身和多人目标。最终确认精简包没有测试弹或调试效果。

## 实例：一心 `3045` 不是一颗子弹

`[回读]` 一心 `behaviorVariationId=63900`。目标 `3045` 在 2.0667–2.1667 秒有两条 type 2，2.1000–2.1667 秒另有一条 type 1。源审计对应 Dummy 510、Judge 270/275；目标 TAE 中两组 `510 / 0 / 270`、`510 / 0 / 275` 原始字段各命中一次。NR 模板导出若只给出时间而 `params=null`，必须再看原始载荷和原记录，不要假装字段解码成功。

```text
3045 · Dummy 510
  270 → Behavior 263900270 → Bullet 63900270
        └─ HitBulletID → 63900271 → AtkParam_Npc 6390270
  275 → Behavior 263900275 → Bullet 63900275
        └─ intervalCreateBulletId → 63900272
              └─ HitBulletID → 63900273
                    └─ HitBulletID → 63900274 → AtkParam_Npc 6390270
```

| Bullet | life (s) | 初速 | hitRadius | 核对项 |
|---|---:|---:|---:|---|
| 63900270 | 0.25 | 40 | 0.1 | `sfxId_Bullet=900654003`，命中链起点 |
| 63900271 | 0.55 | 40 | 0.3 | 伤害行 6390270 |
| 63900275 | 0.8 | 40 | 0.3 | `intervalCreateTimeMin/Max=0.1`、等待 0；`shootInterval=0` 是另一个字段 |
| 63900272 | 0.05 | 40 | 0.1 | 继续追 273，不能因寿命短直接删除 |
| 63900273 | 1.3 | 0 | 0.1 | 继续追 274，初速 0 不等于无功能 |
| 63900274 | 0.2 | 0 | 1.2 | `sfxId_Bullet=900654005`，伤害行 6390270 |

两条末端的 `spEffectId2/3/4` 均指向 `639320/321/322`。**表里能追通不等于所有子弹实机都触发**：命中事件和地面碰撞条件要实测。反例：`3044` 有 type 1，`263900240 → refType 0 → 6390240`，不要因为也有刀光就照搬 `3045`。

## 画面、音效与故障分流

- **无弹无伤**：先确认实际播放的完整动作和 TAE，再查事件字段、variation、Dummy 和初始碰撞。出生即撞地时，先看枪口位置与地图碰撞，不先加射程。
- **有弹无伤**：检查是否仅触发外观父弹、子弹是否满足生成条件、Atk 行和效果是否存在、阵营与攻击对象。**近身翻倍**：隔离同帧 type 1 与 type 2、父子弹多击、重复事件和命中间隔。
- **有伤无光**：按 `NpcParam.SfxResBankId` 找真正加载的 `sfxbnd`，核对 FXR、资源清单、内部成员、外部模型/纹理依赖。一心为 `6390`。可见特效不应比真实伤害范围窄。改亮度优先最小数值差量，保留节点结构；逐层测发光、密集弹帧耗和战后残留。
- **声音错位**：区分动作音效、命中材质音、子弹音和 [Talk 语音](06-event-talk.md)。按实际动作速度试听；不要同时在 TAE 和 Talk 状态机播放同一条台词。
