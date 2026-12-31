# 怪物与伤害回归用例

## 血量与伤害结算

- 用 `--combat-health-baseline` 检查灵丝风暴、连发弹和炸弹的连击。原版在实际扣血前就会更新计数，队友的零伤回放也不能续期。实测保持人数和倍率相同，先单人出手再交替命中，对照每人的首击、连发弹和炸弹的第二击、风暴的第五和第六击，分开记录原生伤害与合击追加伤害。
- 同一敌人上的毒、盐、电击用 `--combat-health-baseline` 对照。队友的展示效果与本机首击可能共享同一个 `DamageTagInfo`，原生刷新会保留旧时刻和较多的剩余次数。实测先上两跳毒，再让队友施加一跳，交换先手，逐端核对首跳时间与发送次数。毒尘爆炸的核心和后续毒云是两种效果，需分开记录。
- 第三幕用 `--combat-health-baseline` 对照手动预热和实际启动。原版 `BlackThreadState.OnStart` 可以先写 `hasStarted`，Unity `Start` 才调用 `SetupThreaded(true)`。分别测试主客机先激活、血量先到、首击先到、原生设血和后段重置。实机核对首次变黑丝与受击，尤其单击大于原始血量时的原生死亡回调。
- 用 `--combat-health-baseline` 和 `--creature-replay-snapshot` 分开核对召唤物未生成、已生成但状态机未启动和等待出波。接任者补发尸体后的复活血量仍是入场快照，保留空的 FSM 名和状态名，用死亡次数对齐，复活动作放在 `Names`。实测复活前后各命中一次，再让同名回血动作执行第二次，核对阶段号和个人掉落。
- 用 `--combat-health-baseline` 检查同一生命的多来源致死击和交叉命中，用 `--creature-replay-snapshot` 检查等波、抓捕、复活中接任与后来者的死亡快照。实测让敌人剩 3 点血，两人分别打 3 点和 1 点，再试两人都致死。逐端核对实际死亡回调、碎片、图鉴和共享进度，按攻击者连接区分相同编号。
- 用 `--combat-health-baseline` 核对召唤物和部件的进房血量、转伤及接任。实测在第三幕初始化、分批启动和部件生成前后分别命中，比较本体和部件血量、阶段、致死回调与图鉴。原生额外伤害直接扣部件，普通命中按实际转伤目标结算。
- 用 `--combat-health-baseline` 检查怪物已启动、进房血量尚未应用时的命中和转阶段。原版额外伤害可能在进入损血计算前就读了血量，须在伤害入口先应用就绪的快照。

## 抓取与接任

- 用 `--creature-lifecycle` 核对腐殖渠巴纳克的两次抓取和最后一口。`Grab Start` 和 `Grab` 都会跳过原生检查，`Kill Hornet` 没有后续转移，需结束跟随并继续屏蔽旁观者的扣血。双端实测时交换先手，分别试挣脱、队友斩断触须、同时被抓和被咬倒地后获救，检查双方能否继续移动和再次被抓。
- 领招者离场用 `--creature-lifecycle` 核对原生读丝事件。整台 FSM 的 `Finished` 和单个状态已经发出 `FINISHED` 是两个条件。复测先到的 `NO SILK` 与掉线后才到的 `FINISHED`，分别让 `Control` 和 `Silk Suck` 先更新。不能重进 `Tick`，也不能把来自兄弟状态机的信号改成本机自发事件。
- 用 `--creature-lifecycle` 核对直接抓取与关联状态机先后解除保护。侍女在 `Silk Suck.Tick` 才执行 `TakeSilk`，`Spin End` 发送停止事件。测试时让目标在 `Range In` 后、首次 `Tick` 前断开，旁观者另做被本机真正抓住的对照。已转向队友的字段和原本禁用的动作要分别核对。
- 用 `--creature-lifecycle` 核对接任时的停用、结束、切换、重启和侍女读丝目标，用 `--creature-motion` 核对抓取后多来源回放。三人实测 `Song_04` 时让旁观者在 `Spin Wind Down` 期间收到另一只侍女的步骤，检查收招跟随者与实际扣丝者。按每条消息的发送者和收件人解释目标，名单中找不到的队友可能已掉线。
- 用 `--creature-lifecycle` 核对 `Greymoor_20c` 剪刀怪抓取。队友倒地后不再是追踪目标，随后仍可能收到其主导的 `Start Hero` 或 `Pre Grab Check`。实测交换场景主机，核对旁观者、真实本机抓取、`Snap Cancel`、破茧和战后控制。
- `Clam Goomba`、`Dustroach`、`Dustroach Pollywog`、`Swamp Shaman` 和 `Gloomfly` 的 `Grab Start` 都调用 `grab_hero_damage_start`。用 `--creature-lifecycle` 分开核对队友主导的抓取和场景主机发来的步骤。双端实测 `Bay_Island_Clam` 时让被抓者倒地，再让旁观者真正被抓，检查取消、吐出和恢复操作。

## 动作、前摇与弹幕

- 用 `--creature-motion` 核对重型海盗停跑。主机在切换前写入横坐标与速度，客机只在同向、同层且到达停跑点后才可发原生事件。实测对照 `windup-sync`、`run-stop` 和起跳时的 `snap to host`，区分跑过头和本机先停。前摇中换目标、同一 FSM 的随机次数不同或已受击时，不能直接抢先出招。
- 用 `--creature-motion` 对照连续弹幕。完整的蓝塔射击在同一发射点连续三轮应保留 3、4、4 批的节奏。蜈蚣的地面两路起始延迟不同，要分开数。实测交换主客机帧率，分开记录发射、碰撞和扣血。念珠大盗的 `Spawn Time` 取决于实际偷走的念珠数，不能按固定间隔处理。
- `--creature-motion` 核对补播时的出招帧。蛤蜊怪 `Charge Antic` 在 12 fps 的第 5 帧触发冲锋，骨猎蜂刺击为 12 fps 的第 4 帧，海盗 Boss 上勾拳为 24 fps 的第 8 帧，均从 0 计数。实测抓取结束后紧接冲锋，对齐前摇首帧、原生事件、首次可伤和实际扣血。动画后段循环时不能等整段播放结束。
- 用 `--creature-step-targets` 与 `--fsm-roll-counts` 核对竹节虫后退和歌唱朝圣者待机的随机冷却。入场前的计数与实际抽取增量分别放在 `Amounts` 和 `WishValues`。实测时分别在同态和异态进房后换主，观察下一轮是否多抽或漏抽相邻的等待。
- 用 `--creature-step-targets` 核对原版时限和普通时长。双端错开启动时间，复测 `Shellwood_15` 竹节虫后退、`Dock_02` 攻击结束和 `Song_01` 警戒。在动作中途进房，核对剩余时间和下次自然进入。`--position-sync` 分开检查追击外推用的游戏时间和样本过期用的实时时钟。
- 用 `--creature-motion` 复验超时补播和本地跳跃后的前摇。分别看 `Bay_Cave_11` 踩踏与连斩、`Cog_08` 出刺、`Library_02` 冲锋、`Song_Tower_01` 下刺。进前摇后暂停再恢复，核对目标切换、预警时长和首次可伤帧。开启伤害源本身不证明玩家扣血。
- 用 `--player-relay` 核对航海者两阶段的冲刺斩映射。游戏 1.1.33404 中航海者的 `DashStab` 为空，`Dash Attack Slash` 的刀光来自纹章下的 `Dash Stab`，撕裂另用 `Dash Attack Tear`。实测时分开核对刀光和命中回传。
- 用 `--creature-step-targets` 检查未加载的房间模板和克隆状态。PlayMaker 的 `Fsm.Initialized` 早于各状态加载，读取 `Actions` 会触发加载，克隆动作也可能还没有 `State`。用 `--creature-motion` 分别核对小水母发射前后的转向和海盗预警，用 `--delayed-spawn` 区分同名炮弹错配与单发偏差。Tink 挂钩按英雄坐标读取和原生分支核对，局部变量编号会随游戏构建变化。
- 同一房间分屏时，把 `snap to host` 与同帧的状态机和追击误差对照，分开统计进场定位、飞行动画和攻击。用 `--creature-motion` 检查。船长交任务后的离场在 `Bay_Fort_12` 的 `Leave Antic`，实测时错开两端读完第二段对话的时间，核对跳走和第一波出怪的先后。
- 钩爪海盗的 `Get Ring` 按本机英雄选环，同一帧就离开，目标环要随 `Hook Throw Angle` 之后等房主的那一步下发，用 `--creature-step-targets` 核对。`GetTrackTriggerClosestObject` 也用于念珠大盗和友方 NPC，只有按玩家位置挑选的变量才同步。双端实测 `Bay_Fort_06` 时让两人站在不同的环附近，检查两端挂上的是否为同一只环。

## 投射物与判定

- 用 `--hitstop-debt` 核对十字绣的原生碰撞和状态机直接发出的 `PARRIED`。发送者取自进入 `Parry Clash` 前的事件记录，后续动作会替换它。蟹的斩击可触发共御，虾怪的两种直属斩击只补怪物顿帧。水中跳斩看 `Water Control`，地面有同名状态。盐弹、身体接触和组合技主动触发要分别对照。实测按编号比对 `clash-local`、`clash-peer` 与 `clash-peer-end`。
- 用 `--delayed-spawn` 对照首次建池、已有池扩容和复用。原版首次建池会重进 Spawn，耗尽时又可能先执行 OnEnable 再命名。实测按 `damage-source-on` 的完整投射物编号对照 `bulletScale`，结合速率和飞行阶段核对根缩放。蓝血弹另查撞击时的子级伤害圈。
- 用 `--combat-survey` 核对同组件的嵌套 `RunFSM` 和原版伤害条件，用 `--delayed-spawn` 核对乱序、截断和跨房攻击配对。`damage-gate-sample` 记录帧末条件，首次可伤仍需物理碰撞证据。诊断时钟的去重和缺批处理不得改变拼刀、护盾及组合技使用的时钟。
