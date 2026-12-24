# 自制工具链

本目录只收录这次只狼→黑夜君临离线 Boss 移植过程中**本项目自行编写**的工具源码。
不包含游戏原生资产、已解密参数/模型/动画/音频、任何第三方开源工具的源码或二进制，
也不包含已构建的 MOD、DLL 或游戏日志。

> 工具中出现的具体 Boss 编号、动作号、表名与补丁步骤带有案例色彩（剑圣一心 / `c6390`）。
> 请把它们当作**可迁移方法的参考实现**：换成新 Boss 时先重做源审计、目标冲突检查与回读。

## 目录

```text
toolchain/
├── python/
│   ├── inventory_isshin.py      源文件只读清单与 SHA-256
│   ├── build_catalogue.py       合并 TAE / HKX / 行为图审计为逐招目录
│   ├── check_ids.py             候选角色/实体/参数 ID 交叉检查
│   ├── asset_census.py          源→目标资产与动作/行为图覆盖统计
│   ├── s4a_tae_extract.py       TAE 事件/转向/跳跃表/效果提取
│   ├── s4a_events_audit.py      SpEffect / 跳转 / 音效事件审计
│   ├── s4a_build_plan.py        从源 TAE 生成目标 TAE 补丁计划（v1）
│   ├── s4b2_build_plan.py       生成缺失 P1 动作的 TAE 补丁计划
│   ├── s4b_ai_audit.py          源 Lua AI 与目标适配差异审计
│   ├── s4b_hks_audit.py         源/目标 HKS 与行为图缺口审计
│   └── sound/                   音效库解析、构建与校验（外部解码器不随仓库提供）
├── csharp/
│   ├── Directory.Build.props    外部库根目录约定（仅属性，不含库）
│   ├── ChrInspect/              容器/BND/FLVER/TAE/TPF 概览
│   ├── TaeDump/ TaeBuild/       TAE 解析、审计、转换、打包与哈希
│   ├── BehDump/                 行为图节点/事件/选择器导出
│   ├── FlverInfo/ FlverBuild/ FlverRetag/   FLVER 检查、构建、重标记
│   ├── TpfBuild/ TpfRetag/ TexConv/ TexDump/ 贴图容器与纹理处理
│   ├── HkxMeta/                 HKX 时长/帧数/根运动/骨架元数据
│   ├── IsshinBuild/             骨架/Havok 动画/行为图转换与动作补丁
│   ├── MsgTool/                 FMG/信息 BND 读写
│   ├── NRGameExtract/           BHD/BDT 指定路径提取
│   ├── ParamTool/ ParamPatch/   PARAM 读取检查与受控行级克隆/编辑
│   └── PackAssets/              BND4/DCX 包构建
└── map-lock/                    固定地图模板的离线原生模块（仅源码）
```

## 外部依赖边界

这些工具在作者环境中依赖若干外部格式库/构建工具来完成 BND、PARAM、Havok、纹理和编译工作。
**本仓库不包含、也不重新分发它们的源码、二进制、补丁或资源数据。** 工程文件中的
`$(ExternalToolsRoot)` 只是给使用者自行准备的依赖目录占位：

```text
<ExternalToolsRoot>/SoulsFormatsNEXT/...
<ExternalToolsRoot>/Smithbox/...        # 仅作为构建期外部类型/项目依赖
```

使用前请自行获取这些依赖并遵守其各自许可证。`IsshinBuild` 的工程文件引用了几份外部
Havok 序列化源码路径（`SplineCompressed*.cs`）；请自行提供对应文件，或按实际依赖调整工程。
`ParamTool` / `ParamPatch` 的 PARAM 定义目录通过环境变量提供：

```text
NR_PARAM_DEF_DIR       # 目标游戏 PARAM 的 ParamDef XML 目录
SDT_PARAM_DEF_DIR      # （ParamPatch 可选）源游戏 ParamDef 目录
SEKIRO_GAMEPARAM       # （ParamPatch 可选）源 param 文件路径
```

Python 工具只使用标准库（`sound/` 里的构建脚本可调用使用者自备的外部解码 CLI）；
代码中的 `<SEKIRO_ROOT>`、`<NR_MOD_ROOT>`、`<PROJECT_ROOT>`、`<...>` 是**路径占位**，
运行前请替换为本地合法副本路径，输出请指向新的临时/工作目录。

## 构建与运行

- .NET 工具目标框架为 `net10.0`（以各 `.csproj` 为准）。在该目录下设置外部依赖位置：

  ```bash
  dotnet build csharp/TaeBuild/TaeBuild.csproj -c Release \
    -p:ExternalToolsRoot=/path/to/external
  ```

- 需要 `BCnEncoder.Net` 的纹理工具按其 `PackageReference` 由 NuGet 解析，仓库不分发该包。
- Python 工具要求 Python 3；使用 `python -B` 禁止写 `__pycache__`，也请在启用 `assert` 的模式下运行：

  ```bash
  python -B python/build_catalogue.py
  python -B python/check_ids.py
  ```

- 部分脚本把路径写成模块级常量（例如 `s4a_*` / `asset_census.py`），按你的目录布局修改后再运行；
  分析工具只读源/目标提取物，补丁工具只写你指定的新输出文件。

## 工具与工作流的对应

| 工作流阶段 | 工具 |
|---|---|
| 源/目标盘点、逐招目录 | `inventory_isshin.py`、`build_catalogue.py`、`asset_census.py` |
| 容器/模型/贴图/骨架 | `ChrInspect`、`FlverInfo`、`FlverBuild`、`TpfBuild`、`TexConv`、`HkxMeta`、`IsshinBuild` |
| 动作与 TAE | `TaeDump`、`TaeBuild`、`BehDump`、`HkxMeta` |
| 攻击判定、参数与 ID | `ParamTool`、`ParamPatch`、`check_ids.py` |
| AI / HKS / 差距审计 | `s4b_ai_audit.py`、`s4b_hks_audit.py`、`s4a_*` |
| 文本/音频/包 | `MsgTool`、`python/sound/*`、`PackAssets`、`NRGameExtract` |
| 发布复检与地图锁定 | `PackAssets`、`map-lock`、工作流第 07/21 章的验证清单 |

发布/回读类工作以工作流文档和其检查清单为准；案例专用的临时构建脚本不在本仓库重复分发。
所有二进制、游戏提取物、参数导出和实际测试日志均被排除。
