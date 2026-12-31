# SSMP 协作规则

本文件只放通用规则，控制在 12 KB 以内。Codex 默认只读取前 32 KiB，超出的内容会被丢弃。

## 仓库

- 提交、PR 和发版只针对 `origin`（JadeWithinInk/Silksong-Multiplayer），PR 目标分支为 `main`。未经用户明确要求，不向 `upstream`（Candy-649/SSMP）推送或提 PR。
- 提交信息、PR 标题和正文用中文。
- 代码风格见 `CONTRIBUTING.md`，但其中“必须写注释”不适用：非必要不加注释。
- SSMP 要支持任意《丝之歌》版本，不锁定特定游戏版本，也不设最低游戏版本。不得仅凭游戏版本号阻止 Mod 加载或联机。接口有差异时，按实际可用的游戏接口适配。
- 新增或修改 Mod 界面时，与游戏原生 UI 风格一致。参照同类原生界面，优先复用游戏的字体、图形和控件，遵循其配色、间距和交互反馈。

## 双人组合技能

- 设计或调整组合技时，先看[双人组合技设计与实机参考](docs/silk-combos.md)。文档按技能整理触发条件、视觉取舍、伤害判定和实现入口，保留暂时停用的十字绝杀供参考。
- [参考素材](docs/assets/silk-combos/)中的原速视频与关键帧图使用同名文件。图中帧号从成片第一帧 F000 算起，不能直接套用录制脚本的帧号。更新素材时同步核对图注、时间点和版本范围，区分实机画面、判定示意图和待打磨方案。

## 工作流程

1. **先查明根因。** 修复 Bug 时，在修改任何代码之前，先找到根本原因，用三行文字解释清楚，再动手修复。
2. **用测试复现错误。** 先编写一个能复现该错误的测试，确认它在修复前失败，再修复代码并确认测试通过。
3. **先计划，后动手。** 制定分步骤的计划，在编辑任何文件之前，等待用户明确许可。
4. **提前说明改动范围。** 在尚未做出任何修改时，列出计划修改的每个文件，逐一说明修改原因。
5. **严格自审。** 以一位准备驳回这次改动的高级工程师的标准，审查最终的 diff。
6. **简化代码，保持行为不变。** 重构时保留现有功能和行为，重构后运行相关测试。
7. **记录仓库经验。** 将从本仓库学到的经验写入对应的 `docs/regression/` 专题或相关文档。只有每次会话都用得上的规则才写进本文件。

## 验证

只验证本次 diff 影响到的内容。按下表选择，表中没有列出的检查默认不跑：

| 改动 | 本地验证 |
| --- | --- |
| 文档、`CHANGELOG.md`、`installer/INSTALL.txt` | 不跑测试 |
| `SSMP/`、`ProtocolCheck/` | `dotnet run --project ProtocolCheck/ProtocolCheck.csproj -c Release -- --regressions` |
| `feedback/` | `python -B -m unittest discover -s feedback -p "test_server.py"`（本机回环，模拟 GitHub 和邮件，真实 Gist 验证见[反馈服务](feedback/README.md#日志转发协议)） |
| `MMS/` | `dotnet build MMS/MMS.csproj -c Release` |
| `tools/*.py` | `python -B -m unittest discover -s tools` |
| `.github/workflows/build.yml`、`.github/scripts/*ci_scope.py` | `python -B -m unittest discover -s .github/scripts -p "test_ci_scope.py"` |
| `.github/scripts/nexus_*.py` | `python -B -m unittest discover -s .github/scripts -p "test_nexus*.py"` |
| `installer/release-changelog.ps1` | `pwsh -NoProfile -File installer/test-release-changelog.ps1` |
| `installer/pack-*.ps1`、`installer/upload-github.ps1` | 只运行被改的脚本，上传脚本必须加 `-DryRun` |
| Hook，或新增、修改对游戏成员的引用 | 另跑 `tools/Test-SilksongCompatibility.ps1 -GameRoot <游戏目录>` |

- 回归命令会先编译 SSMP，不必再单独 build。
- 改完后统一跑一轮。通过后代码没变就不重跑，后续小改只重跑受影响的项。
- 子代理只跑与自己改动对应的单项回归，例如 `-- --cloak-colours`。完整回归由主代理合并改动后跑一次。
- 提 PR 前，提交后运行一次 `python -B .github/scripts/check_format.py origin/main`。它只检查已提交的内容，结果以退出码为准。退出码为 0 时，输出中的 `WHITESPACE`、`CHARSET` 报错来自未改动的旧代码，不要去修。
- PR 始终检查格式，按改动选择构建、回归和工具测试。根目录的 `CHANGELOG.md` 会嵌入 SSMP，改动时 CI 也跑协议回归。跨目录改名要检查新旧两端，未知路径保留完整检查。
- PR 写入的 NuGet 缓存只能由同一 PR 复用。`main` 在依赖文件或构建工作流变化时预热共享缓存，修改缓存键时同步核对 `push.paths`。

### 默认不做

以下操作只在用户明确要求，或本次 diff 改了对应脚本的逻辑时进行：

- 用 `pack-npm.ps1`、`pack-nexus.ps1` 或 `upload-github.ps1 -DryRun` 试打包，检查 ZIP 内容，运行 Nexus 测试。推送版本 tag 后，`publish.yml` 和 `nexus.yml` 会完成打包、校验和同步。
- 启动游戏、安装 Mod 到游戏目录、录制或渲染预览。实机和联机测试由用户完成。

改 `INSTALL.txt` 的文字、改 C# 代码或增加嵌入 DLL 的资源，都不算打包逻辑改动。

### 回归用例

改动涉及下列内容时，先读对应专题，再选单项回归和实测步骤。已知选项名或场景名时，直接在 `docs/regression/` 中搜索。

| 改动涉及 | 先读 |
| --- | --- |
| 双人组合技、丝线连线、缠翅和守护 | [combos.md](docs/regression/combos.md) |
| 怪物动作、抓取、投射物、血量和伤害结算 | [combat.md](docs/regression/combat.md) |
| 存档合并、剧情同步、快存回档、场景交接、网络传输和直连 | [session.md](docs/regression/session.md) |
| 首领房、等候大厅、首领重战、竞技场和关门机关 | [boss.md](docs/regression/boss.md) |
| 合作动作、救援、钓鱼、装扮、地图、菜单、战报和反馈 | [coop-ui.md](docs/regression/coop-ui.md) |

- 联机时序、协议、存档和结算逻辑的改动可以补 ProtocolCheck 用例。文案、界面布局、资源替换和数值微调不补。
- `ProtocolCheck` 不带参数或选项拼错时，会运行耗时很长的状态空间搜索。选项名以 `ProtocolCheck/Program.cs` 为准。
- `ProtocolCheck` 用例失败时直接抛异常，由 `Main` 开头的兜底处理打印堆栈并以退出码 1 结束。不要移除，否则进程按崩溃退出（`0xe0434352`），Windows 可能弹出“应用程序错误”窗口。

### PR 中的验证说明

只写实际跑过且与改动有关的检查，不要为了充实这一节而多跑测试。需要实机确认的内容列入“待实测”。

## 更新日志

影响玩家的改动写入 `CHANGELOG.md` 的 `Unreleased`，每条以 `- ` 开头。首次联机流程有变化时，同步修改 `installer/INSTALL.txt`、`README.md` 和 `README.en.md`。

## 本地包与发版

- 用户要本地包时，先提交改动，再依次运行 `installer/pack-npm.ps1` 和 `installer/upload-github.ps1 -DryRun`，交付 `dist-github/` 中的 ZIP。前者会自行编译。
- 只有用户要求时才发版。步骤见 `installer/README.md`：更新版本号和更新日志，合并后向 `origin` 推送 `vX.Y.Z` tag，再确认 Release 和 Sync Nexus Mods 两个工作流成功。
- 发版只发 GitHub Release，并由工作流同步 Nexus。不发 npm，不运行 `release-npm.ps1`、`sync-mirror.ps1` 或 `upload-nexus.ps1`。
- 发版前按[发版核对清单](docs/release-checklist.md)检查更新日志、安装说明、组合技说明和反馈服务。
