# SSMP fork 协作规则

## 仓库

- 提交、PR 和发版只针对 `origin`（JadeWithinInk/SSMP），PR 目标分支为 `main`。未经用户明确要求，不向 `upstream`（Candy-649/SSMP）推送或提 PR。
- 提交信息、PR 标题和正文用中文。
- 代码风格见 `CONTRIBUTING.md`，但其中“必须写注释”不适用：非必要不加注释。
- SSMP 要支持任意《丝之歌》版本，不锁定特定游戏版本，也不设最低游戏版本。不得仅凭游戏版本号阻止 Mod 加载或联机。接口有差异时，按实际可用的游戏接口适配。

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
7. **记录仓库经验。** 每次会话中，将从本仓库学到的经验补充到 `AGENTS.md` 中。

## 验证

只验证本次 diff 影响到的内容。按下表选择，表中没有列出的检查默认不跑：

| 改动 | 本地验证 |
| --- | --- |
| 文档、`CHANGELOG.md`、`installer/INSTALL.txt` | 不跑测试 |
| `SSMP/`、`ProtocolCheck/` | `dotnet run --project ProtocolCheck/ProtocolCheck.csproj -c Release -- --regressions` |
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

- 用 `--host-sync` 核对已有个人图鉴的客机加入未接 `Journal` 的房主。原版 `Halfway_01` 努努的 `Convo Choice` 对未接任务没有出口。双端分别试拒绝、再谈、共同接取和重连，检查图鉴条目、祈愿和工具袋。
- 用 `--encounter-catchup` 核对 `Ant_05b` 末波清场时交接。让后来者在末波出场前、仅剩一只和清空后分别接任，核对原版清点、胜利和双门。日志的波次从 0 计，剩余数为 0 时仍需检查波次下的实际对象。
- 同一进程断开再加入两次，逐端检查一次挥针的动画和声音。兼容性脚本核对动画事件的订阅与注销。用 `--bug-report` 对照带昵称的快存拒绝和救援分支，核对附件时间是否覆盖事发时段。公开摘要里的最近场景只对应反馈时的记录。
- `GameManager.CreateSaveGameData` 会先调用 `PlayerData.OnBeforeSave`，可在准备阶段切换临时纹章。重战直接序列化当前角色和场景，只把 `GameManager.PlayTime` 写入副本。用 `--rematch-session` 检查，实测还要对照取消准备、通关和断线后的纹章、工具和游玩时间。
- 首领重战用 `--rematch-session` 核对全员确认、跨场取消、断线和原快存，用 `--rematch-scores` 核对成绩分组，用 `--boss-party` 核对等候大厅。`ChallengeUsed` 和 `ChallengeTold` 控制本场挑战点和开场，屏蔽冒险记录时仍要放行。实测黑寡妇时让两人错开进触发区，幻影战后检查装备和操作恢复。详见[首领重战验收](ProtocolCheck/TeamRematch.md)。
- 用 `--host-sync` 核对旧档客机坐长椅后的 NPC 状态。原版 `TimePasses` 会用个人地图、旋律、技能和见面记录推进共享剧情，跨区时还会调用 `TimePassesElsewhere`。实测让买齐沙克拉 14 张地图、有两首旋律和飞针的客机加入新档，在骸底镇先坐长椅，分别核对 `Bone_04` 的沙克拉、`Ant_Merchant` 的蚂蚁商人和夏尔玛的位置。再由房主正常推进，另查客机在 `Song_08` 救出格林德尔后能否同步。
- 用 `--boss-party` 核对跳蚤庆典的领奖确认。`Aqueduct_05` 和附加场景 `Aqueduct_05_festival` 都有 `Caravan_States/Conditions`。网络包保留主场景名，查找庆典节点时须指定附加场景。三人实测错开与主持人对话和领取苍白油的时间，确认最后一人领完才进入 `Festival Outro Finish`，三端都能结束庆祝。
- 「联机手册」从联机首页和联机暂停菜单进入。实测时分别用键鼠和手柄切章节、翻页、切设备、返回，再改绑合作键和快存键核对显示。合作键和放弃救援键默认同为 L3，须独立读取。另查重连入口、Steam 邀请、断线和钢魂结算时的焦点。
- 用 `--cocoon-rebirth` 核对个人破茧目标 5、7、9、11、13、13。初次 `RescueOffer` 的 `PartCount` 固定本次目标，蠕动和命中重发不能改写。实测交换被救者，多人合打到 12/13 后再补最后一下，核对额外回丝和起身的 4 格丝。分别检查换房、主动坐长椅、放弃后醒来和团灭。长椅的 `Start Rest` 和 `Start Rest NoTween` 与醒来的 `Init Resting` 不同。
- 用 `--coop-settings` 核对破茧递增开关的旧配置和中途加入。双端在 12/13 时关闭递增，救起后连续两次核对 5 下。再在固定的 4/5 时开启，下一次仍需 5 下，之后才是 7 下。另测关闭合作动作总开关。
- 生质迪亚（`Bay_Cave_10`）用 `--bay-encounters` 和 `--rescue-cocoon` 核对。被抓者的 `Grab Cutscene Control` 进入 `Kill Hero` 时，过场把角色藏在场外，只有 `Release Hero` 会发出 `GRAB HERO END`。双端实测交换被抓者，分别试致死、正常脱身和旁人倒地。核对 `Blue Angel grab rescue` 的落茧位置、救起后再次抓取和 Boss 实际扣血。
- 合作动作不显示头顶文字。双端实测抓取、抛掷、借力、牵引、援助和断丝。倒地后两端均不显示救援操作说明、茧上标签或屏边救援标记。核对队友状态栏的破茧进度、普通绣针指引、蠕动、观战和普通档放弃等待。首次开启合作动作的通知独立显示。
- 用 `--host-sync` 核对跳蚤旅团迁往灰沼后仍在进行的 `Save the Fleas Pre`。在 `Bone_10` 见团长前已救够跳蚤时，原版可只完成前置就出发。双端分别试先接祈愿和救够后直接见面，核对进行中列表、重连和回档。已完成页仍可能保留旧介绍，不能据此补发正式愿望或奖励。
- 用 `--creature-lifecycle` 核对腐殖渠巴纳克的两次抓取和最后一口。`Grab Start` 和 `Grab` 都会跳过原生检查，`Kill Hornet` 没有后续转移，需结束跟随并继续屏蔽旁观者的扣血。双端实测时交换先手，分别试挣脱、队友斩断触须、同时被抓和被咬倒地后获救，检查双方能否继续移动和再次被抓。
- 用 `--hitstop-debt` 核对十字绣的原生碰撞和状态机直接发出的 `PARRIED`。发送者取自进入 `Parry Clash` 前的事件记录，后续动作会替换它。蟹的斩击可触发共御，虾怪的两种直属斩击只补怪物顿帧。水中跳斩看 `Water Control`，地面有同名状态。盐弹、身体接触和组合技主动触发要分别对照。实测按编号比对 `clash-local`、`clash-peer` 与 `clash-peer-end`。
- 用 `--combat-health-baseline` 检查灵丝风暴、连发弹和炸弹的连击。原版在实际扣血前就会更新计数，队友的零伤回放也不能续期。实测保持人数和倍率相同，先单人出手再交替命中，对照每人的首击、连发弹和炸弹的第二击、风暴的第五和第六击，分开记录原生伤害与合击追加伤害。
- 同一敌人上的毒、盐、电击用 `--combat-health-baseline` 对照。队友的展示效果与本机首击可能共享同一个 `DamageTagInfo`，原生刷新会保留旧时刻和较多的剩余次数。实测先上两跳毒，再让队友施加一跳，交换先手，逐端核对首跳时间与发送次数。毒尘爆炸的核心和后续毒云是两种效果，需分开记录。
- 用 `--creature-motion` 核对重型海盗停跑。主机在切换前写入横坐标与速度，客机只在同向、同层且到达停跑点后才可发原生事件。实测对照 `windup-sync`、`run-stop` 和起跳时的 `snap to host`，区分跑过头和本机先停。前摇中换目标、同一 FSM 的随机次数不同或已受击时，不能直接抢先出招。
- 用 `--creature-motion` 对照连续弹幕。完整的蓝塔射击在同一发射点连续三轮应保留 3、4、4 批的节奏。蜈蚣的地面两路起始延迟不同，要分开数。实测交换主客机帧率，分开记录发射、碰撞和扣血。念珠大盗的 `Spawn Time` 取决于实际偷走的念珠数，不能按固定间隔处理。
- 用 `--delayed-spawn` 对照首次建池、已有池扩容和复用。原版首次建池会重进 Spawn，耗尽时又可能先执行 OnEnable 再命名。实测按 `damage-source-on` 的完整投射物编号对照 `bulletScale`，结合速率和飞行阶段核对根缩放。蓝血弹另查撞击时的子级伤害圈。
- 第三幕用 `--combat-health-baseline` 对照手动预热和实际启动。原版 `BlackThreadState.OnStart` 可以先写 `hasStarted`，Unity `Start` 才调用 `SetupThreaded(true)`。分别测试主客机先激活、血量先到、首击先到、原生设血和后段重置。实机核对首次变黑丝与受击，尤其单击大于原始血量时的原生死亡回调。
- `--creature-motion` 核对补播时的出招帧。蛤蜊怪 `Charge Antic` 在 12 fps 的第 5 帧触发冲锋，骨猎蜂刺击为 12 fps 的第 4 帧，海盗 Boss 上勾拳为 24 fps 的第 8 帧，均从 0 计数。实测抓取结束后紧接冲锋，对齐前摇首帧、原生事件、首次可伤和实际扣血。动画后段循环时不能等整段播放结束。
- 离场末击用 `--coop-event-order` 对照一位队友已发包、另一位仍在排队时的顺序。UDP 主动退出的编号补发最多占两个最大帧的长度，优先最早和最新的未确认编号。核对普通重传已经编码、写出中途退出和写出抛错，同一击只派发一次。实际写入中的那次传输无法撤回。用 `--direct-scheduling` 核对正常调度。
- 用 `--scene-handoff` 核对摘掉超时连接后、离线回调前的同名重连，以及通知发给第一人、第二人之间的新握手。等候大厅同一包会先处理新加入，再处理旧离线。按连接 ID 核对准备状态，重连者重新准备，已准备者向它补送一次，本机始终在首行。
- 用 `--combat-health-baseline` 和 `--creature-replay-snapshot` 分开核对召唤物未生成、已生成但状态机未启动和等待出波。接任者补发尸体后的复活血量仍是入场快照，保留空的 FSM 名和状态名，用死亡次数对齐，复活动作放在 `Names`。实测复活前后各命中一次，再让同名回血动作执行第二次，核对阶段号和个人掉落。
- 领招者离场用 `--creature-lifecycle` 核对原生读丝事件。整台 FSM 的 `Finished` 和单个状态已经发出 `FINISHED` 是两个条件。复测先到的 `NO SILK` 与掉线后才到的 `FINISHED`，分别让 `Control` 和 `Silk Suck` 先更新。不能重进 `Tick`，也不能把来自兄弟状态机的信号改成本机自发事件。
- 用 `--creature-lifecycle` 核对直接抓取与关联状态机先后解除保护。侍女在 `Silk Suck.Tick` 才执行 `TakeSilk`，`Spin End` 发送停止事件。测试时让目标在 `Range In` 后、首次 `Tick` 前断开，旁观者另做被本机真正抓住的对照。已转向队友的字段和原本禁用的动作要分别核对。
- 用 `--creature-lifecycle` 核对接任时的停用、结束、切换、重启和侍女读丝目标，用 `--creature-motion` 核对抓取后多来源回放。三人实测 `Song_04` 时让旁观者在 `Spin Wind Down` 期间收到另一只侍女的步骤，检查收招跟随者与实际扣丝者。按每条消息的发送者和收件人解释目标，名单中找不到的队友可能已掉线。
- 三人损血取证用 `-p:TraceSceneHandoff=true -- --scene-handoff` 核对发送者、收件人和实际派发，另用常规版核对日志静默。拼刀顿帧也会写 `Took`，统计损血须限定 `CoopHitKind.Object`。进房时同时检查血量快照 25 和状态 9 的血量写回。详见 [交接与血量记录](ProtocolCheck/SceneHandoff.md)。
- 用 `--combat-health-baseline` 检查同一生命的多来源致死击和交叉命中，用 `--creature-replay-snapshot` 检查等波、抓捕、复活中接任与后来者的死亡快照。实测让敌人剩 3 点血，两人分别打 3 点和 1 点，再试两人都致死。逐端核对实际死亡回调、碎片、图鉴和共享进度，按攻击者连接区分相同编号。
- 用 `--combat-survey` 核对同组件的嵌套 `RunFSM` 和原版伤害条件，用 `--delayed-spawn` 核对乱序、截断和跨房攻击配对。`damage-gate-sample` 记录帧末条件，首次可伤仍需物理碰撞证据。诊断时钟的去重和缺批处理不得改变拼刀、护盾及组合技使用的时钟。
- 用 `--creature-step-targets` 与 `--fsm-roll-counts` 核对竹节虫后退和歌唱朝圣者待机的随机冷却。入场前的计数与实际抽取增量分别放在 `Amounts` 和 `WishValues`。实测时分别在同态和异态进房后换主，观察下一轮是否多抽或漏抽相邻的等待。
- 用 `--boss-party` 核对控制器切换中漏收的 `BATTLE START` 和 `JUDGE DEFEATED`，用 `--scene-handoff` 核对原参战者恢复席位后先收到开战、再收到本场胜利确认。让已有击败记录的 A 先回房，B 发出胜利后 C 再起身，核对 A 的确认与大厅放行。
- 用 `--boss-party` 核对 F9 和钢魂回档时的等候名单、失败退出、同名场景重进与重新开战。等候者离开时，在队伍锁外关闭连接，发送线程超时也会进入离场处理。用 `--coop-event-order` 和 `--scene-handoff` 核对开房失败重试、首包和单次离线通知。
- 用 `--steel-rescue-team` 复查普通档连续倒地与钢魂团灭。普通档只忽略能确认属于上次救援的通知。用 `--twin-cocoon` 实测前先核对免伤判定，双端分别试先手敷丝完成后下劈免伤、同一攻击再次接触和投射物挡击。
- 用 `--direct-scheduling` 检查超长更新、旧帧重发中断、65,535 字节正文、UDP 重传头和读档代次。用 `--coop-event-order` 在死亡、68 个存档分片、长椅重置和下一次击杀之间检查顺序，并覆盖重置时中继和直连互切。实测时分别查当前房间、异地房间和过场结束后的敌人状态。
- 用 `--creature-step-targets` 核对原版时限和普通时长。双端错开启动时间，复测 `Shellwood_15` 竹节虫后退、`Dock_02` 攻击结束和 `Song_01` 警戒。在动作中途进房，核对剩余时间和下次自然进入。`--position-sync` 分开检查追击外推用的游戏时间和样本过期用的实时时钟。
- 用 `--combat-health-baseline` 核对召唤物和部件的进房血量、转伤及接任。实测在第三幕初始化、分批启动和部件生成前后分别命中，比较本体和部件血量、阶段、致死回调与图鉴。原生额外伤害直接扣部件，普通命中按实际转伤目标结算。
- 用 `--scene-handoff` 核对同包换房、进出房分包倒序、连接与断线、旧重传和读档隔离。三人实测时让刚接任的队友立即重进，确认旧任命不覆盖新名单，重进后的新任命仍有效。
- 用 `--position-sync` 核对暂停恢复、折返和不同帧率下的停步。用 `--player-relay` 核对 0 号包回绕、可靠命中排队、进房重传及新旧名单。位置和朝向独立比较，旧移动包里的攻击与地图消息仍须处理。
- 用 `--creature-motion` 复验超时补播和本地跳跃后的前摇。分别看 `Bay_Cave_11` 踩踏与连斩、`Cog_08` 出刺、`Library_02` 冲锋、`Song_Tower_01` 下刺。进前摇后暂停再恢复，核对目标切换、预警时长和首次可伤帧。开启伤害源本身不证明玩家扣血。
- 用 `--combat-health-baseline` 检查怪物已启动、进房血量尚未应用时的命中和转阶段。原版额外伤害可能在进入损血计算前就读了血量，须在伤害入口先应用就绪的快照。
- 用 `--coop-event-order` 单独发送竞技场和 Boss 房消息并倒序重复投递。与命中、存档同包会掩盖 UDP 漏编号，必须覆盖单独成帧。
- 用 `--direct-scheduling` 核对拥塞后换连接的发包间隔。Steam 续链时同一局应暂缓发送，退出重连后不应继续等待旧链路。
- 倒地观战用 `--rescue-view` 核对遮罩偏移和复原。原生 `Darkness Control` 在角色的 `Vignette` 上，`CameraController.SnapTo` 不会移动它。双端实测时让队友离茧超过一屏，在普通房和暗房分别检查切人、跳跃返回和观战中获救。
- 「角色装扮」在联机设置中左右分栏，暂停设置会把同一组控件挂到单栏容器。实测往返两处后检查间距、焦点和预览位置，角色放大时昵称应保持原字号。
- 用 `--cloak-colours` 核对戴帽配色、手动改色、摘帽和中途入房。帽子按动画帧名和画幅匹配 `hat-anchors.csv`，坐标从左下角起算，以双眼中点为基准，部分帧向角根偏移给帽檐留空。角度以向右为 0°，逆时针为正。实测时核对坐姿预览、转身时的字母方向、抱人和房主切换「允许斗篷和帽子」。
- 检查帽子时对照 `Hornet_slashes0007` 和 `Hornet_door_ente_front0006` 的前后帧，核对锚点是否落到角尖、朝向标记是否跳变。左右图集分别检查抬头和二段跳时帽檐是否遮眼。被抱起时用独立面具，共用贴图支点，不读取帧锚点。
- 用 `--encounter-catchup` 核对竞技场先放行、再关门、胜利后重开。灰沼 `Greymoor_04` 普通世界的两扇门在 `Idle` 同时接收开关事件，须核对 `Gate.isClosed` 和 `activated`。双端实测时另查 `Dust_Chef` 的战斗结束事件和 `Room_CrowCourt` 的拉杆，后者不能在胜利时自动开门。
- 远野 `Bone_East_LavaChallenge` 的 `Battle Scene` 没有入场触发器，开战协程通过 `activeDuringBattle` 启用 `Roof Blocker`。用 `--encounter-catchup` 核对角色整体越过挡板下沿后才封口。双端实测时交换先手，分别让队友在战斗中和获胜后从上方落下。
- 用 `--encounter-catchup` 核对独立关门机关。双端实测 `Under_18` 拉环时队友分别留在左门外和下层通道，`Bay_Ship_06` 餐厅从两侧进场，另试嘲讽。让队友同房等到胜利后再走进 `Cog_10_Destroyed`、`Library_02` 首战和餐厅的触发区。`Clover_19` 相机范围延伸到两道实体门外，需分别站在左右门外和门框内核对等待与开战。
- 用 `--mod-updates` 核对同次启动去重、「稍后再说」和跨启动跳过版本。进入联机页时原生菜单状态仍可能是 `MAIN_MENU`，实测要检查主菜单可见性、关闭弹窗后的手柄焦点和 Steam 自动进房。
- 用 `--encounter-dps` 核对联机无记录、有记录和离线时的战报入口。1.1.33404 的暂停菜单实测 `defaultHighlight` 为空，从 `Controls` 下的 `ContinueButton` 和 `OptionsButton` 定位。首战前和关闭 DPS 后打开「暂停 → 最近战报」，核对空页、多人翻页和返回焦点。8 秒速报结束不应清空完整战报。
- 用 `--bug-report` 分别核对公开的 Issue 内容与私下上传的日志。关闭诊断后标题也不能带出场景名，关闭日志后不能发送房间随机编号。实测从联机首页和暂停设置进入，检查中文输入、手柄翻页、返回焦点及提交失败后保留 ZIP 和重试。同一房间的两人分别提交时，应各有一条 Issue，只有维护者能用随日志上传的编号配对。
- 反馈附件按原始字节核对超长行、换行和末行。重启后从联机首页反馈，区分本次菜单和此前启动的场景。用 `python -B -m unittest discover -s feedback -p "test_server.py"` 核对附件计数和同局关联，排查时用 `related` 查私有附件。
- 用 `--boss-party` 核对 `heart_death_outro` 发出文字后的返回。壳王卡汗结局的 `End Dialogue` 与开战前的同名对白要按子状态机实例区分。双端错开读完对白的时间，另试一人已离开意境，核对原生 `Return`、画面恢复和随后快读。
- 用 `--creature-lifecycle` 核对 `Greymoor_20c` 剪刀怪抓取。队友倒地后不再是追踪目标，随后仍可能收到其主导的 `Start Hero` 或 `Pre Grab Check`。实测交换场景主机，核对旁观者、真实本机抓取、`Snap Cancel`、破茧和战后控制。
- `Clam Goomba`、`Dustroach`、`Dustroach Pollywog`、`Swamp Shaman` 和 `Gloomfly` 的 `Grab Start` 都调用 `grab_hero_damage_start`。用 `--creature-lifecycle` 分开核对队友主导的抓取和场景主机发来的步骤。双端实测 `Bay_Island_Clam` 时让被抓者倒地，再让旁观者真正被抓，检查取消、吐出和恢复操作。
- 用 `--boss-party` 核对同房连续切磋。双端在 `Greymoor_08_mapper` 打完第一场不离房，等一人读完下一场对白，另一人才与沙克拉交谈。交换先后顺序，另试拒绝后再邀、离房重进和上一场的准备消息迟到。`Library_09` 加蒙德的对白和开战在子、父对象上，若能同房脱战再邀，也要核对双方等待和开战。
- F9 和钢魂回档要先清掉上一局的离场记录，再按读入的剧情标记登记已离场 NPC。用 `--quick-save-session` 和 `--steel-soul-decision` 检查，回到更早的存档时，新离场仍须等全员满足条件。
- `Bay_Cave_11` 最后一波团灭时，用 `--bay-encounters` 核对重型海盗从 `Hornet Dead` 返回 `Attack Choice` 的条件。实测时交换场景主机，分开验证团灭、单人放弃救援和重试，检查 `Loop count exceeded` 与 Steam 发送队列。
- 用 `--player-relay` 核对航海者两阶段的冲刺斩映射。游戏 1.1.33404 中航海者的 `DashStab` 为空，`Dash Attack Slash` 的刀光来自纹章下的 `Dash Stab`，撕裂另用 `Dash Attack Tear`。实测时分开核对刀光和命中回传。
- 用 `--creature-step-targets` 检查未加载的房间模板和克隆状态。PlayMaker 的 `Fsm.Initialized` 早于各状态加载，读取 `Actions` 会触发加载，克隆动作也可能还没有 `State`。用 `--creature-motion` 分别核对小水母发射前后的转向和海盗预警，用 `--delayed-spawn` 区分同名炮弹错配与单发偏差。Tink 挂钩按英雄坐标读取和原生分支核对，局部变量编号会随游戏构建变化。
- 普通死亡先写入零血进度，再在长椅复活。用 `--slot-continuation` 核对 F9 的零血校验，用 `--quick-save-session` 核对起身回传。快存编号取位置记录的 `SavedUtc.Ticks`，后台保存会更新文件时间，不能据此判断位置是否过期。
- `Bay_Cave_11` 回传时用 `dreamGate` 定位，实际开战才按各自保存的实体门登记断线检查点。用 `--slot-continuation` 核对入口归属。兼容性脚本检查反弹前的 Unity 空值判断和 `TagDamageTaker.Tick` 的循环出口。盐伤致死会在 `OnHit` 内清空标签，核对伤害时分别看本地扣血、发包和对端结算。
- 同一房间分屏时，把 `snap to host` 与同帧的状态机和追击误差对照，分开统计进场定位、飞行动画和攻击。用 `--creature-motion` 检查。船长交任务后的离场在 `Bay_Fort_12` 的 `Leave Antic`，实测时错开两端读完第二段对话的时间，核对跳走和第一波出怪的先后。
- 用 `--bay-world` 核对避雷珠的共享消耗和出航资格。`Boatbug_gaveLightningShield` 需同时列入实时剧情同步和存档合并的 `or` 列表。实测时分别由房主和客机交付，让另一人在不重连的情况下选择前往 `Bay_Island`。
- 钓鱼用 `--fishing` 核对抢拾、取消乱序和重复结算。鱼线由 `Linecaster` 显示，鱼体由 `ReelbugEnemy` 跟踪。实测要交换钓鱼方，检查同时拾取、受击打断、鱼篓已满和切图。队友拾取成功后只向原鱼的 Control 发送 `PICKUP`，不能给钓鱼者再发一份。
- 监狱状态以房主存档为准，用 `--host-sync` 核对。被抓时纹章变为 `Cloakless`，念珠和碎片转入 `TempGeoStore`、`TempShellShardStore`，原版只在 `Slab_16` 归还。房主未被关押时，合并存档要让队友恢复纹章并取回钱财。房主被关押而队友自由时不剥夺队友装备。
- 联机时序、协议、存档和结算逻辑的改动可以补 ProtocolCheck 用例。文案、界面布局、资源替换和数值微调不补。
- `ProtocolCheck` 不带参数或选项拼错时，会运行耗时很长的状态空间搜索。选项名以 `ProtocolCheck/Program.cs` 为准。
- `ProtocolCheck` 用例失败时直接抛异常，由 `Main` 开头的兜底处理打印堆栈并以退出码 1 结束。不要移除，否则进程按崩溃退出（`0xe0434352`），Windows 可能弹出“应用程序错误”窗口。
- 地图头像要分别核对快捷地图、背包世界总览和放大地图。用兼容性脚本检查 `TryOpenQuickMap` 实际调用的罗盘方法，部分游戏会直接调用 `PositionCompassAndCorpseNoUpdate`。总览由 `InventoryWideMap.UpdatePositions` 单独定位，实测时让两人先站在同一处，再分区移动。
- 排查牵引中途断丝时，比较普通帧收到队友消息和物理帧读取消息的时间。用 `--tether-session` 覆盖同房远距选人、持续拉动及物理时钟落后 6.359 和 0.309 毫秒的情况。仅已确认的锚点可容忍一个未缩放物理步，最多 40 毫秒。用 `--tether-path` 核对直线拖拽和撞墙停滞，用 `--tether-motion` 检查收线和落地时序。双端实测隔平台发针、撞刺受伤和换房断丝。自动侧挂应沿用牵引的配对编号。风暴共御和救援爬行仍使用牵引文件里的碰撞检查。
- 交叉丝线的连线、缠翅和守护分别由 `--cross-silk`、`--silk-snare`、`--shared-guard` 覆盖。缠翅每波的时间窗和数量上限只控制捕获，不能跳过后续触线伤害或结束连线。
- 组合技的配对和轨迹由 `--silk-combo` 覆盖，护茧与溢出治疗由 `--twin-cocoon` 覆盖。房间设置按属性声明顺序写入网络包，新增合作开关放在两项掉落倍率之前，保留 `--enemy-drop-settings` 检查的包尾布局。
- 实测双生风暴时，分别记录施法时间、判定半径、外圈顶点和 `SilkStrike` 实际扣血。近距按 6、6.75、7.5、8.25 核对三次共同续放，满圈同步收招半径 9.4。录制全景时给上下外刃留足空间，散丝和光晕会超出判定。原生风暴也能伤敌，敌人总掉血不能直接当作合击伤害。
- 双生风暴优先配对仍在持续的两股风暴，穿云破阵按冲刺是否进入有效风暴配对。断弦斩和未连线结网使用 0.5 秒窗口。续放只能刷新有效期，旋转从首次合体连续计时。实测提前收招时用顶点数确认消失，Unity 清空网格后仍可能保留旧包围盒。
- 十字绝杀暂由 `SilkCombo.CrosscutEnabled` 关闭，保留枚举编号、轨迹判定与表现代码。恢复时要一起核对 `Select`、`AwaitCross`、`ComboShow.Read` 和 `--silk-combo` 中关于结网与穿云破阵优先级的预期。
- 双生蚕茧按后手实际扣丝时间判定，先手原生回血后 1.5 秒仍可接续。用 `--silk-combo` 核对边界、迟到包和移动后的距离，用 `--twin-cocoon` 核对残丝消散、先手挡击和蓝血接收方。实测时让先手回血后走近队友，分别在结茧前后受击。共享盾由场景主机按茧和施法编号裁决，客机收到拒绝时只回放一次原始伤害。
- 双生风暴双端实测时，在 6 单位内外分别核对千丝绞杀和万丝穿梭。远距外弧半径 2.8–4，伤害半径 1.65–2.7。分别试一人先停、受击打断和同步收招。再让先手自然收招后走开，后手等 0.7 秒起手，确认残丝共鸣锚定原风眼，约 0.46 秒后收向后手，后手提前停则提前结束。共鸣不扩圈、不触发终结。
- 双生风暴的亮光按 `StormMotion.GrowthAge` 计时，半径到上限后继续续放不应重播。检查收丝方向时按消息里的 A、B 顺序，`Mask = 1` 收向 B，`Mask = 2` 收向 A，与本地角色是哪一方无关。
- 用 `--silk-combo` 核对双生风暴、穿云破阵和贯天螺旋矛的残丝期限，取收招后 0.8 秒与有效起手后 0.45 秒的较晚者。双端实测时交替出招，确认 4 秒内只减速一次，迟到消息只补剩余时长。
- 穿云破阵从原生 Silk Charge 起手帧记录轨迹。核对空穿、穿过敌人后脱离、持续接触和断线。原生风暴留在原地，一次穿梭只携带一道半圈残丝。分别核对沿线三段（8、3、3）和绕身残丝（2、2、3）。检查第一段命中进入 Burst 后仍能打出后两段，比较空穿收招时的位移和墙前是否取消加速。重复消息不得重开计时或刷新预算。错开风暴仍可能触发天罗地网，统计伤害时分开计算。
- 野兽教堂的兽蝇在 `Ant_19`。试拍穿云破阵时，等 `Intro Roar` 结束后再用 `Charge Antic` 触发地面配合，用 `High Antic` 触发空中配合。开场撞门也会进入 `Charge`，不要按固定帧号起手。脚本队友的隔离录像不能当作双客户端联机验证。
- 兽蝇的终结镜头要保留最后一次命中前后的主血条和收招过程。击杀当帧敌人对象可能已失效，跟拍要能切回两名玩家。用 `Floor Slam` 对齐砸地，用实际扣血帧对齐合击，剪辑变速后按成片时间校准音效。
- 贯天螺旋矛只看原生丝之矛的去程入圈。实测时分开记录沿途贯穿和主目标钻击，对照场景主机每段 `SilkStrike` 前后的主血条。60 fps 隔离预览中，四段相对首击在第 0、3、6、9 帧。目标提前死亡时，核对矛尖是否恢复前进、剩余伤害是否取消，绘制前先确认目标仍存在。
- 风暴共御的 0.8 秒从十字绣架势开始算，三刀追击从 `Parry Catch` 收针开始算。用 `--silk-combo` 核对同一对施法只反击一次。实测时交换施法方，分别检查两人同时受击、隔墙连线和临崖落点，按场景主机的 `SilkStrike` 区分追加的 4、4、10 点伤害与原生弹反。
- 万象归墟按符文之怒起手时刻配对。实测时让风暴在爆点出现前自然收招，核对两端保留的风眼位置和实际回收的印记数。无有效印记时不应有冲击波。对照场景主机的 `SilkStrike`，确认同一主血条只受一次追加伤害，分开记录原生风暴和符文之怒的伤害。
- 双面绣按原生骨钉的序号结算。双端验收时让第一枚打空，第二、三枚应分别追加 4、6 点。交换施法方，按攻击编号核对原生扣血和场景主机的 `SilkStrike`，确认远端动画补播、消息重发和风暴续放都不会多接一针。
- 天罗地网要分别验证未连线双人施法和已连线单人施法。单人强化须核对施法时的连线标识，给双生风暴和穿云破阵保留后续配对机会。核对同帧到包、断线重连和续期时，区分普通线的 5 点伤害与强化后的 10 点伤害。
- 用 `--steam-direct-punch` 核对房主 NAT 换端口后的直连。客机连接前要先收打洞包，记下实际来源端口，提前 `Connect` 会让系统丢掉其他端口来的包。客机优先绑定 `UdpPort`，停止尝试时要立即释放，否则接着开房会占住监听端口。双端实测时交换房主，在日志里搜 `answers from another port` 和 `direct link active`。
- 钩爪海盗的 `Get Ring` 按本机英雄选环，同一帧就离开，目标环要随 `Hook Throw Angle` 之后等房主的那一步下发，用 `--creature-step-targets` 核对。`GetTrackTriggerClosestObject` 也用于念珠大盗和友方 NPC，只有按玩家位置挑选的变量才同步。双端实测 `Bay_Fort_06` 时让两人站在不同的环附近，检查两端挂上的是否为同一只环。
- `Bay_Ship_07` 的四组喷火口由各端的 `TimedTicker` 计时，用 `--room-clocks` 核对对齐过程。喷火动画长 2.75 秒，追赶时最多快进 0.5 秒，差得更多就等下一轮。节拍平台和跳蚤节计分也用 `TimedTicker`，只对齐相位不够，不要直接纳入。

### PR 中的验证说明

只写实际跑过且与改动有关的检查，不要为了充实这一节而多跑测试。需要实机确认的内容列入“待实测”。

## 更新日志

影响玩家的改动写入 `CHANGELOG.md` 的 `Unreleased`，每条以 `- ` 开头。首次联机流程有变化时，同步修改 `installer/INSTALL.txt`、`README.md` 和 `README.en.md`。

## 本地包与发版

- 用户要本地包时，先提交改动，再依次运行 `installer/pack-npm.ps1` 和 `installer/upload-github.ps1 -DryRun`，交付 `dist-github/` 中的 ZIP。前者会自行编译。
- 只有用户要求时才发版。步骤见 `installer/README.md`：更新版本号和更新日志，合并后向 `origin` 推送 `vX.Y.Z` tag，再确认 Release 和 Sync Nexus Mods 两个工作流成功。
- 整理发版日志时，对照上一个正式标签到 `origin/main` 的合并记录检查遗漏。游戏内更新摘要会取前三个分组的标题，优先写玩家最关心的变化。
- 反馈选项变更时，对照游戏内的开关和提交提示核对更新说明。区分提交时才上传的私有日志、公开的诊断摘要和实际收到的附件份数。
- 发版涉及一键反馈时，核对东京服务的 `/healthz` 和部署文件与待发版本是否一致。健康检查只说明接收服务在线。回执号表示已收件，GitHub 返回 Issue 编号才说明建单成功。见[反馈服务维护说明](feedback/README.md)。
- 一个 PR 合入多项修复时，展开合并记录核对各提交。#226 的非 Windows 直连握手修复没有单独写入 Unreleased。
- 核对组合技改动时，用上一版标签与待发提交对照判定数值。其他工作区未合入的强化和上一版已有的配合不列为本版新增。
- 发版只发 GitHub Release，并由工作流同步 Nexus。不发 npm，不运行 `release-npm.ps1`、`sync-mirror.ps1` 或 `upload-nexus.ps1`。
- 核对安装说明时区分两种包。GitHub 完整包自带加载器和更新器，Nexus 工作流按 `.github/scripts/nexus_package.py` 生成插件包，需要另装 Windows x64 版 BepInEx 5。
- 新增暂停菜单入口时，对照中英文 README 和 `installer/INSTALL.txt` 核对入口、适用存档和结算规则。首领重战按场次统计，同一首领可有多个场地。
- 发布前在中英文 README 和离线 INSTALL.txt 中核对组合技的触发条件与命中方式。设计文档保留的旧版录像可能与发版效果不同。
- 游戏编译参考版本在 SSMP/DlcReference.targets 中维护。存档优先写入运行中游戏的版本和修订号，读不到版本时才回退到 GameVersion.BuiltFor。用 --host-sync 和 --version-mismatch 分别核对存档与模组握手。
