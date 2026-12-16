# 更新日志

这里记录 SSMP fork 每次发布中对玩家有影响的改动。

## [Unreleased]

- 新增六种组合技能。灵丝风暴持续期间，队友可释放同一招接成双生风暴，或用丝刃冲刺穿入风暴使出穿云破阵。其他丝技在 0.5 秒内配合可触发天罗地网或十字绝杀。连线后向两侧冲刺可使出断弦斩，靠近一起敷丝可结成双生蚕茧。房主可在「合作动作」中关闭组合技能，联机双方都需要更新。
- 穿云破阵改用虚空裂隙特效。丝刃冲刺穿入队友的灵丝风暴后，沿途撕开墨黑裂隙，命中时白光闪过，随后白丝缝合裂口。前方空间足够时加速，只擦到风暴外沿不会触发。
- 双生风暴接上时立即攻击，双方各自的施法时间和耗丝不变。靠近时，白丝绕两人交错旋转。离得远时，白丝在两人之间来回抽击。共同续放时亮光沿丝线扩散，一人先停时丝线收向另一人，同时收招时白弧随最后一击绽开。
- 交叉丝线连通后，任一方施放丝技都能将连线强化为天罗地网，持续 3 秒。未连线时仍可在 0.5 秒内配合结网。天罗地网改用「幽丝猎弦」特效，命中时墨弦绷紧，白色斜斩从触线处掠过。
- 扔出队友时，如果你的灵丝足够，队友会朝抛出的方向使出「丝刃冲刺」。只消耗你的灵丝，灵丝不足时照常抛出。
- 加强借力跳跃。下劈命中架针的队友时弹得更高，按住左或右还能跳得更远。
- 灵丝牵引改为单人发起。站稳后按合作键＋上，掷出织针把队友拉到身边。开启「抓起队友」且能安全抓取时，到身边就会自动抓起，再按一次合作键即可扔出。牵引途中双方都能按跳跃或合作键取消。
- 修复队友先读完对话后攻击 NPC，导致仍在对话的玩家卡在最后一句、无法操作或暂停的问题。
- 交叉丝线改为单人发起。按住合作键轻按攻击，自动连上同场景最近的空闲队友。连线不耗灵丝，不限朝向、距离和时长。隔墙、受伤或缠住飞怪都不会断线。任一方再按合作键即可断开。
- 修复游戏内更新日志的正文重叠、顺序颠倒和左右文字被裁切的问题。
- 新增双人完美格挡。两人在 0.3 秒内分别与同一敌人近战拼刀，金色丝线会在两人之间绽开。双方各回 1 点灵丝，再向敌人追加一次织针攻击。无需提前连线。
- 协同格挡和战报的格挡次数只认近战拼刀。弹开飞行道具和丝技格挡不计入，护丝也不会挡下飞行道具。拼刀成功后，6 单位内最近的队友可在 0.8 秒内挡住一次能拼刀的近战攻击，无冷却。交叉丝线连通时，保护两人中血量较少的一方 1 秒，蓝血也计入，同血优先队友。连线守护每人冷却 2 秒，挡下攻击时有灵丝的玩家各消耗 1 点，耗尽也不断线。最近战报新增「守护」，只统计替队友挡下的攻击。
- 强化缠翅坠地。同一条丝线可以反复缠住飞怪，每波最多 3 只普通飞怪，飞得越高，摔得越疼。趁金光亮起下劈，能借力弹高，把飞怪砸出一道灵丝冲击波。追坠伤害翻倍，落地束缚延长到 2 秒。
- 移除玩家对战、分队和相关伤害设置。队友仍可面对面挥针碰出火花，双方都不会受伤。
- 「我的皮肤」改为「斗篷颜色」，移除依赖 Silksong Customizer 的角色、刀光和附加皮肤选项。保留原版红和自定义色，新增靛蓝、铜金、湖青等八套配色。褶皱和亮部随布料一起变色，队友无需另装 Player Color。首次更新会沿用旧插件启用的颜色。与队友同色时，菜单会提醒你。
- 原来的念珠借还改为直接赠送。在「暂停 → 选项 → 赠送念珠」选好队友和数量，确认后对方自动收取。取消商店借差额、借款请求和还款。旧欠款不再结算，之前已扣款但尚未到账的念珠仍会补发。
- 昵称自动跟随斗篷配色，保留地图头像描边。移除战斗角色描边、昵称独立配色、加粗、速通计时器和 `/curse` 命令。
- 首领战和竞技场结束后，恢复操控时右上角显示 8 秒速报。完整战报从「暂停 → 最近战报」查看，地图键保留原版操作。
- 战报新增团队伤害、团队 DPS、竞技场波次和双人互救统计，移除称号和聊天致意。
- 移除房间聊天，Y 键不再打开聊天框。主菜单或游戏中按 `/` 打开本地命令栏，输入 `help` 查看命令。掉线、救援和念珠到账等提示仍在画面左下方显示。
- 移除房间管理员、踢人、公告、白名单和封禁功能。旧名单不再生效，房主仍可在菜单里更改房间设置。
- 移除 SSMP 的 Addon 扩展系统和 `/addon` 命令，依赖该接口的扩展不再加载。主客机直接校验 SSMP 版本和联机协议。
- 本次更新调整了联机协议，请所有队员一起更新。

## [0.7.4] - 2026-12-14

### 合作动作

- 新增多人合作动作，默认开启。房主可在「暂停 → 选项 → 房间设置 → 合作动作」全部或逐项关闭，合作键默认为 `G` 或按下左摇杆（L3），可在「暂停 → 联机存档 → 合作键」改绑。PvP、首领战和锁门遭遇战期间会停用相应动作。 [#140](https://github.com/JadeWithinInk/SSMP/issues/140)
- 借力跳跃：站稳后按住合作键和下方向，支撑者架起织针，队友下劈命中时被弹起，支撑者向上挑针。不造成伤害和击退，队友不回丝，落地后才能再次借力。
- 灵丝牵引：借力上台后，在台边按住合作键和上方向伸出灵丝，下方队友轻按合作键接丝，双方灵丝接合后拉紧，再腾空冲上平台。牵引不会穿过实体墙、锁门或换房边界，受伤、过场或断线会中断。
- 援助回血：按住合作键面向受伤队友，按回血键消耗一次敷丝的灵丝，最多为对方恢复两格。倒地的队友仍需破茧救援。
- 抓起队友：靠近队友轻按合作键即可直接抓起，队友会变成短角小黄蜂挂在身侧，再按一次朝面向的方向扔出去。被抓的人按跳跃或合作键可挣脱，挣脱或落地后有 0.8 秒不会被再次抓起。 [#154](https://github.com/JadeWithinInk/SSMP/pull/154)
- 协同格挡：贴近队友时，可替对方挡下同一击，最多抵消一次对应伤害，没有持续无敌。其他招式、地形伤害和本体碰撞照常判定。
- 交叉丝线：双方在 2 秒内分别按住合作键并轻按攻击即可连线，最远 19.2 个游戏单位，起手和每秒维持各耗 1 点灵丝。敌人触线受到 5 点基础伤害，命中的普通飞怪会被收丝缠翅、坠地束缚 1.2 秒。首领和没有安全落点的敌人只受触线伤害。 [#158](https://github.com/JadeWithinInk/SSMP/pull/158) [#159](https://github.com/JadeWithinInk/SSMP/pull/159)
- 救援茧蠕动：倒地后可左右蠕动、按上轻蹦，保留破茧进度。两名队友面对面挥针相碰时会有火花和音效，不造成伤害。 [#157](https://github.com/JadeWithinInk/SSMP/pull/157)
- 合奏共鸣：靠近队友合奏时增加丝线、粒子和短和声，PvP 中仅保留这一项特效。

### 队友状态与战报

- 倒地后可按跳跃键观战同房存活的队友，左右换人。救援者能在屏边看到茧的方向，靠近后看到队友名和全队破茧进度。 [#138](https://github.com/JadeWithinInk/SSMP/issues/138)
- 原版 HUD 下方显示同队队友的生命、灵丝和救援进度。可在「暂停 → 选项 → 个人设置」选择始终显示、仅战斗（默认）、仅低血量或关闭。 [#141](https://github.com/JadeWithinInk/SSMP/issues/141)
- 胜利或团灭后，可在「暂停 → 最近战报」回看最近一场的有效时长、各人伤害与占比、DPS、受伤、倒地、救援和格挡。新增「一丝不伤」「妙手回春」「孤军奋战」「命悬一线」「蝶舞穿花」五项展示称号，记录不完整时不评称号。多人合作破茧时，每名参与者各记一次救援。 [#142](https://github.com/JadeWithinInk/SSMP/issues/142)

### 联机祈愿板

- 客机可以看到并接取房主世界里已解锁的共享祈愿。队友接走任务或解锁新任务后，空闲的祈愿板会刷新，不用来回换图。 [#167](https://github.com/JadeWithinInk/SSMP/pull/167)

### 更新提醒和日志

- 联机菜单右下角的版本号可以点开了。最近五版的更新日志随模组一起安装，断网也能看。
- 发现新版本时，在联机首页提醒一次。个人设置里可以手动检查更新，也可以分别关闭自动检查、弹窗和更新后的日志展示。
- 和房主版本不一致时，会提示哪一方需要更新。如果版本号相同但构建不同，请全队换用同一份安装包。 [#145](https://github.com/JadeWithinInk/SSMP/pull/145)

### 联机战斗

- 蓝鲸 Boss 护头等辅助状态机不再在回放时拉动怪物本体。 [#160](https://github.com/JadeWithinInk/SSMP/pull/160)
- 同步 Woodtock 起步爬墙时的随机方向。 [#161](https://github.com/JadeWithinInk/SSMP/pull/161)
- 同步怪物起步时的随机偏角，补齐海盗钩爪怪的横向追击。 [#162](https://github.com/JadeWithinInk/SSMP/pull/162)
- 同步珊瑚雷点的碰撞位置，以及珊瑚塔地刺的角度和出现时机。 [#163](https://github.com/JadeWithinInk/SSMP/pull/163)
- 同步竹节虫的屏外落点和蓝鲸召唤的藤蔓。 [#164](https://github.com/JadeWithinInk/SSMP/pull/164)
- 修复 Cog_05 刺飞虫中途进房后巡逻方向与房主分叉的问题。 [#165](https://github.com/JadeWithinInk/SSMP/pull/165)
- 同步 Spinner 竖斩每一列的随机延迟。 [#166](https://github.com/JadeWithinInk/SSMP/pull/166)

### 联机兼容性

- 本版更新了联机协议，请房主和所有队友一起升级到 0.7.4。
- 合作动作和祈愿板同步已通过离线回归与隔离客户端的模拟队友测试，尚未进行双人实机验证，建议先用小范围联机试玩。

## [0.7.3] - 2026-12-14

### 首领战与竞技场 DPS

- 正式开战后，右上角会按队员显示名字和本场平均 DPS，实心菱形标记自己。开启速通计时时，DPS 会排在计时器下方。可在「暂停 → 选项 → 个人设置」中关闭显示。 [#137](https://github.com/JadeWithinInk/SSMP/pull/137)
- 只统计本场实际造成的有效伤害。转阶段和换波继续累计，全房暂停和过场不计时。战斗结束后保留 8 秒再淡出，团灭重试重新统计。普通探索不记录。

### 联机存档

- 修复加入房主的世界后，客机缺少商店地图、羽毛笔和罗盘，打开地图仍看不到已探索房间的问题。加入时会合并双方的探索和绘图记录，自定义标记的位置仍由各自保留。 [#136](https://github.com/JadeWithinInk/SSMP/pull/136)
- 客机会补齐房主已有的永久工具，包括商店购买的工具，以及针、工具袋、制作匣、面具和灵丝轴的升级。不同来源的升级会合并，重复加入不会重复计数。念珠、材料、消耗品和装备搭配仍由各自保管。

### 旧档续玩

- 本版更新了联机协议，请房主和队友一起升级到 0.7.3。选原来的联机槽重新加入即可补齐，无需开新档。完成度由游戏按实际获得的物品和升级重新计算。
- 已通过离线回归、四人伤害统计模拟和旧档模拟合并，尚未进行双人实机验证。

## [0.7.2] - 2026-12-13

### Boss 祈愿道具

- 任一队员捡到兽角碎片、育母之眼、格罗尔翎羽、腌淤秽蛆或王冠碎片，缺少这件道具的队友也会得到一份，即使当时不在同一房间。普通材料和消耗品仍由各自拾取。 [#135](https://github.com/JadeWithinInk/SSMP/pull/135)
- 旧档里只有一个人拿到道具时，全队更新后重新联机即可补齐。只要还有人持有，房主和客机都能补领。已交付的道具不会重复发放，全队都没捡到时也不会凭击杀记录生成道具。

### 战后对话

- 修复蕾丝战后同步对话时，游戏仍尝试访问已消失的首领而报错的问题。 [#133](https://github.com/JadeWithinInk/SSMP/pull/133)

### 联机兼容性

- 本版更新了联机协议，请房主和所有队友一起升级到 0.7.2。道具同步已通过离线回归，尚未进行双人实机验证。

## [0.7.1] - 2026-12-12

### 联机战斗

- 修复蕾丝二战圆斩拼刀时可能中断判定的异常。圆斩特效不再反复改写本体位置，抓取结束后也不会把已经完成的位移再播放一次。修正折返冲刺时两端方向不一致的问题。 [#132](https://github.com/JadeWithinInk/SSMP/pull/132)
- 修复部分怪物被辅助动作锁在原地、随后突然追上进度的问题。 [#129](https://github.com/JadeWithinInk/SSMP/pull/129)
- 修复本地没有原版茧记录时，倒地队友的救援茧可能看不见的问题。 [#130](https://github.com/JadeWithinInk/SSMP/pull/130)

### 暂停与计时

- 按 F8 暂停全房后，存档时长和速通计时也会暂停，恢复游戏后继续计时。 [#131](https://github.com/JadeWithinInk/SSMP/pull/131)

### 验证范围

- 本次战斗修复通过了离线回归，仍需双人实测。此前两次游戏卡死的原因尚未确认。

## [0.7.0] - 2026-12-12

### 海湾 DLC

- 适配《丝之歌》1.1.33339，修复游戏更新后联机模组初始化出错、受伤和倒地救援失效的问题。请房主和队友都更新到 0.7.0 再联机。 [#127](https://github.com/JadeWithinInk/SSMP/pull/127)
- 海湾的新怪物和 Boss 已接入联机同步。钓起蓝天使时，没下饵的队友也能一起参战。
- 队友现在能看到航海者纹章的钩刺和撕裂、抛出的鱼线和鱼饵，以及盐蚀和深海珍珠护盾的效果。

### 联机存档

- 续玩和快速回档时，先按游戏原有规则升级旧档，再合并联机进度。海湾机关、门锁、地图和任务奖励已加入同步，个人购买、钓获物和快递任务各自保留。
- 已通过离线回归。蓝天使首次入场、海盗剧情收尾和多人存档写回仍待双人实测，建议联机前备份存档。

### 其他修复

- 齿轮核心 Cog_08 的刺飞虫改由每位玩家的游戏各自处理。 [#126](https://github.com/JadeWithinInk/SSMP/pull/126)

## [0.6.5] - 2026-12-10

### 联机存档

- 修复 0.6.4 后，Boss 战倒地或阵亡时快速回档仍会浮空、穿过地板的问题。现在回档会先在最后坐过的长椅上醒来，站起来后再回到快速存档的位置，血量和丝保持存档时的数值。 [#125](https://github.com/JadeWithinInk/SSMP/pull/125)

## [0.6.4] - 2026-12-09

### 联机存档

- 修复 Boss 战中快速回档后，跳跃会浮空、需要坐一次长椅才能恢复的问题。 [#124](https://github.com/JadeWithinInk/SSMP/pull/124)

## [0.6.3] - 2026-12-09

### 联机房间

- 联机 Boss 战改为全队到齐后开场。先到的队友可以在触发区等候；开战后才连上的玩家可以选择等待或离开，等待期间不参与本场战斗和结算。 [#123](https://github.com/JadeWithinInk/SSMP/pull/123)
- 普通联机掉线后，客机可以在「开始联机」里回到上次的房间，离线游玩时也可以从暂停菜单「保存并回到房间」。 [#119](https://github.com/JadeWithinInk/SSMP/pull/119)
- 在选档界面首次以单人打开联机存档时，会先说明再次开房和加入别人时的进度规则。 [#117](https://github.com/JadeWithinInk/SSMP/pull/117)

### 联机战斗

- 修复客机上的爬虫在路尽头掉头后，又被场景主机较晚传来的巡逻动作转回去、倒着走的问题。怪物瞄准玩家或刚瞄准完开始冲刺时，仍会按场景主机的朝向校正。 [#118](https://github.com/JadeWithinInk/SSMP/pull/118)
- 修复 Boss 多部件动作和受击在客机上回放顺序错乱的问题。 [#120](https://github.com/JadeWithinInk/SSMP/pull/120)
- 修复 Boss 部件校正时串用随机与召唤计数的问题。 [#121](https://github.com/JadeWithinInk/SSMP/pull/121)
- 修复同一对象上有同名 PlayMaker 状态机时，联机回放可能选错状态机的问题。 [#122](https://github.com/JadeWithinInk/SSMP/pull/122)

### 性能

- 减少战斗回放、位置采样、聊天、联机消息解码、场景部件回放、血条绘制和动画片段查找中的重复计算与内存分配。 [#112](https://github.com/JadeWithinInk/SSMP/pull/112) · [#113](https://github.com/JadeWithinInk/SSMP/pull/113) · [#114](https://github.com/JadeWithinInk/SSMP/pull/114) · [#115](https://github.com/JadeWithinInk/SSMP/pull/115) · [#116](https://github.com/JadeWithinInk/SSMP/pull/116)

### 安装包

- 内置的 BepInEx 加载器升级到 5.4.23.6。修复 Unity 6 下游戏自身日志无法写入的问题，以及 Unity 日志回调被裁剪时所有插件都不加载的问题。

## [0.6.2] - 2026-12-09

### 联机房间

- 壳木林 `Shellwood_14` 中，一人救出跳蚤或取得心之碎片后，同房队友也能看到伏击起手。出怪后才进房的队友按原版重进房流程加入。 [#111](https://github.com/JadeWithinInk/SSMP/pull/111)
- 修复换房时部分怪物动作尚未就绪导致后续怪物入场处理被中断的问题。 [#110](https://github.com/JadeWithinInk/SSMP/pull/110)
- 减少进房时重复扫描怪物和计算部件路径的开销。房间日志保留候选数和总耗时，新增扫描准备耗时、状态机数和扩池数，便于对照相同房间的表现。 [#109](https://github.com/JadeWithinInk/SSMP/pull/109)
- 修复死亡演出结束后，倒地等待救援的玩家可能一直听不到房间声音的问题。 [#108](https://github.com/JadeWithinInk/SSMP/pull/108)

## [0.6.1] - 2026-12-09

### 联机战斗

- 客机收到怪物的下一步动作后，可以提前结束安全的原地等待，让普通攻击的起手按原版节奏播完。受击、抓取和死亡仍能打断动作。
- 修正部分飞行怪在客机上等待攻击范围确认时停止追击的问题，继续按场景主机给出的目标和速度移动。
- 默认拼刀和弹反保留出手者的半时长顿帧，随后按正常速度操作。同房队友可以看到对应怪物的短暂停顿。已确认抓取时，同一攻击不会再叠加一次拼刀顿帧。
- 安装包新增战斗日志导出入口。双人实机手感仍待验证，房主和客机可分别导出本机记录，用于对照起手、追击和连续拼刀。

### 房间规则

- 同房玩家可按 `F8` 暂停或恢复房间。房主可分别设置怪物的念珠和甲壳碎片掉落倍率，房间规则菜单同步调整。 [房间暂停](https://github.com/JadeWithinInk/SSMP/pull/104) · [掉落倍率](https://github.com/JadeWithinInk/SSMP/pull/105) · [菜单布局](https://github.com/JadeWithinInk/SSMP/pull/106)

## [0.6.0] - 2026-12-09

### 联机存档

- 客机重新加入原房间并选回原槽位时，如果本地槽位已空，且房主保留了匹配的检查点，可以恢复该客机的个人进度和位置。 [#93](https://github.com/JadeWithinInk/SSMP/pull/93)
- 联机回档会一并恢复游戏计时。支持的 Boss 房在全队到齐后默认尝试战前快存；钢魂回档询问默认开启，已保存的选择继续生效。 [#94](https://github.com/JadeWithinInk/SSMP/pull/94)

### 战斗与诊断

- 双人同场时，若末代裁决者的贴地后撤会扫到另一名玩家，屈膝前摇延长到 0.30 秒，方便背后的玩家看到后撤并躲避。 [#95](https://github.com/JadeWithinInk/SSMP/pull/95)
- 新增可选战斗采样，记录实际观察到的怪物状态、客机等待场景主机的时长和位置纠正幅度。默认关闭。 [采样说明](https://github.com/JadeWithinInk/SSMP/blob/v0.6.0/tools/combat-survey.md)
- 三人同时在场时，并发致死后的奖励次数、场景换主后旧步骤是否仍会改变怪物动作，以及 Steam 中继下玩家实际看到的躲避窗口，仍待实机验证。 [测试进展](https://github.com/JadeWithinInk/SSMP/issues/91)

### 版本兼容

- 房主与所有客机需要一起升级到 0.6.0。0.5 系列后续修复在独立的 [release/0.5 分支](https://github.com/JadeWithinInk/SSMP/tree/release/0.5) 维护。

## [0.5.40] - 2026-12-08

### 联机与战斗同步

- 修复队友移动时偶尔被拉回旧位置的问题。服务器会忽略迟到的位置，同时处理同一包中的其他有效更新。 [#89](https://github.com/JadeWithinInk/SSMP/pull/89)
- 三人及以上同房时，一次命中或敌人状态变化只需向房主上传一份，再由房主转发给相应队友。 [#90](https://github.com/JadeWithinInk/SSMP/pull/90)
- Steam 中继收到消息后，会将收包间隔从 17 毫秒缩短到 6 毫秒，通道空闲后恢复原间隔。 [#88](https://github.com/JadeWithinInk/SSMP/pull/88)
- Steam 自动 UDP 直连可用时，能独立发送的最新位置会优先发出。战斗事件按顺序处理，存档分块也会持续发送。 [#92](https://github.com/JadeWithinInk/SSMP/pull/92)

## [0.5.39] - 2026-12-08

### 联机存档与回档

- 联机时，房主按 F5 会保存当前槽位和全队位置。下次原班队员选回各自的槽位即可从这里继续，之后在长椅或其他存档点保存会更新继续位置。 [#86](https://github.com/JadeWithinInk/SSMP/pull/86)
- 暂停菜单「联机存档」、长按 F9 和钢魂回档都读取当前联机档。 [#86](https://github.com/JadeWithinInk/SSMP/pull/86)

### 战斗同步

- 拼刀和弹反默认只让出手者本机停顿，顿帧减半，结束后自动追帧。可在房间设置中关闭。 [#80](https://github.com/JadeWithinInk/SSMP/pull/80)
- 修复怪物已退场后，迟到的命中可能误伤同名怪物的问题。 [#81](https://github.com/JadeWithinInk/SSMP/pull/81)
- 修复三人联机换房后，仍在场的玩家可能被认成已离场队友的问题。 [#82](https://github.com/JadeWithinInk/SSMP/pull/82)

### 界面与联机

- Steam 联机菜单新增「自动 UDP 直连」开关，默认开启。关闭后，下次开房或加入时使用 Steam 中继。 [#83](https://github.com/JadeWithinInk/SSMP/pull/83)
- 速通计时使用原版念珠数字，移除背景底板。 [#85](https://github.com/JadeWithinInk/SSMP/pull/85)
- README 新增联机功能总览和常用命令。 [#84](https://github.com/JadeWithinInk/SSMP/pull/84)

### 下载与兼容性

- 正式安装包、版本标签和更新说明会同步到 Gitee。 [#87](https://github.com/JadeWithinInk/SSMP/pull/87)
- 联机握手已更新，房主和客机需要一起升级到 0.5.39。 [#86](https://github.com/JadeWithinInk/SSMP/pull/86)

## [0.5.38] - 2026-12-07

### 战斗同步

- 加入临时诊断日志（前缀 `[Diag]`），记录顿帧、拼刀、命中耗时、Boss 等待主机与位置校正和慢帧，用于定位失心蕾丝战中拼刀卡顿和客机冲刺攻击掉帧。定位后会移除。 [#79](https://github.com/JadeWithinInk/SSMP/pull/79)

### 存档与回档

- 快速回档后不再持续黑屏，等画面淡入后才恢复全队。 [#71](https://github.com/JadeWithinInk/SSMP/pull/71)
- 快速回档后本地角色恢复显示。 [#74](https://github.com/JadeWithinInk/SSMP/pull/74)
- F5 全队快速存档允许在地面跑动时使用。钢魂死亡结算只显示一个「全队回档」按钮，自动选最新有效档，最新档无效时退到上一份。 [#75](https://github.com/JadeWithinInk/SSMP/pull/75)

### 界面与联机

- 返回标题后再次点击「开始联机」不再无响应。 [#72](https://github.com/JadeWithinInk/SSMP/pull/72)
- 速通计时 HUD 的时间数字不再被截断。 [#73](https://github.com/JadeWithinInk/SSMP/pull/73)
- 接受 Steam 邀请或从好友列表加入后，自动打开联机界面进入候场，从邀请冷启动游戏也能直接加入。 [#77](https://github.com/JadeWithinInk/SSMP/pull/77)

### 日志

- 每次启动的日志单独保存到 `BepInEx\SSMP-logs\`，保留最近 10 天，重启游戏不再覆盖。导出诊断文件时附带本次日志。 [#78](https://github.com/JadeWithinInk/SSMP/pull/78)

### 兼容性

- 联机玩家需要一起升级到 0.5.38。

## [0.5.37] - 2026-12-07

### 战斗同步

- 主客机的怪物从同一招式走入不同分支后，客机跳过已经走过的旧步骤，避免倒回旧动作并留下攻击判定。 [#69](https://github.com/JadeWithinInk/SSMP/pull/69)
- 怪物在同一帧反复搜索落点时，合并循环中的日志和状态更新，减少场景主机的同步开销。怪物进入等待或离开循环时，客机会及时收到该步骤。 [#70](https://github.com/JadeWithinInk/SSMP/pull/70)

### 兼容性

- 联机玩家需要一起升级到 0.5.37。

## [0.5.36] - 2026-12-06

### 战斗同步

- 怪物起手对齐位置前会检查目标姿态。如果对齐后会碰到本机玩家，怪物会从原处出招，避免校准位置造成额外受伤。 [#60](https://github.com/JadeWithinInk/SSMP/pull/60)
- 联机时恢复受击者本机的一半受击停顿。女巫纹章敷丝命中也使用一半的本机停顿。 [#63](https://github.com/JadeWithinInk/SSMP/pull/63)
- 怪物按时间保留近期动作，减少迟到的同步消息把怪物拉回旧动作。强制切换状态后会清除该状态机的旧历史。 [#61](https://github.com/JadeWithinInk/SSMP/pull/61)
- 怪物抓住玩家期间，等待本体及附属部位上的抓取结束再应用远端动作，避免队友侧的状态更新打断抓取。 [#64](https://github.com/JadeWithinInk/SSMP/pull/64)
- 按同一发送者产生消息的顺序处理命中和联机存档事件，避免死亡消息先于前几次命中结算。 [#68](https://github.com/JadeWithinInk/SSMP/pull/68)

### 场景与机关

- 修复队友用过钉刺后离房时，已销毁的钉刺可能中断离房清理并留下玩家残影的问题。 [#59](https://github.com/JadeWithinInk/SSMP/pull/59)
- 竞技场已经关门、场景主机离房时，等待玩家会向接任者重发开战请求。超时仍会打开门。 [#62](https://github.com/JadeWithinInk/SSMP/pull/62)
- 玩家离房、退出存档或掉线时，释放该玩家占用的踏板、拉环、轨道齿轮、舱门和付费长椅。其他玩家的占用继续生效。 [#66](https://github.com/JadeWithinInk/SSMP/pull/66)

### 皮肤与内存

- 使用皮肤或关闭斗篷换色时，Player Color 首次进场只登记蒙版路径。实际使用换色时按需载入。 [#65](https://github.com/JadeWithinInk/SSMP/pull/65)
- 跨房间复用仍匹配当前皮肤文件的 Customizer 贴图，减少反复换房时的重复加载。 [#67](https://github.com/JadeWithinInk/SSMP/pull/67)

### 兼容性

- 联机消息格式已更新，房主和客机需要一起升级到 0.5.36。

## [0.5.35] - 2026-12-05

### 联机菜单

- 联机主菜单、Steam、直连、双人候场和设置页面改用《丝之歌》原生菜单控件，并调整手柄焦点和返回操作。 [#58](https://github.com/JadeWithinInk/SSMP/pull/58)

### 速通计时

- 可在「选项 → 个人设置」开启速通计时，选择 5 小时、24 小时或自定义目标。普通和钢魂存档在单人或联机时都能显示已用时间，以及距目标的剩余或超时时间。计时默认关闭。 [#57](https://github.com/JadeWithinInk/SSMP/pull/57)

### 修复

- 进入队友所在房间时，怪物显示前先应用已同步的位置和朝向，减少刚进房时看到怪物跳位。 [#56](https://github.com/JadeWithinInk/SSMP/pull/56)

### 兼容性

- 房主和客机需要一起升级到 0.5.35。

## [0.5.34] - 2026-12-05

### 钢魂联机

- 受到致命伤时进入救援茧，存活的队友攻击 5 次可救起。确认全队阵亡才进入永久死亡结算。开启回档询问时，房主在此时决定是否恢复全队快速档。掉线不计作阵亡。 [#55](https://github.com/JadeWithinInk/SSMP/pull/55)
- 回档界面采用深色底幕、原生装饰和选择光标。存档位置单独显示，碎档仍需二次确认，确认页默认选中「返回」。

### 联机暂停

- 房主或客机打开暂停菜单、背包或背包地图都会暂停房间。最后一个菜单关闭后恢复。玩家断线时清理该玩家的暂停状态。

### 兼容性

- 房主和客机需要一起升级到 0.5.34。

## [0.5.33] - 2026-12-05

### 兼容性

- 玩家位置的联机数据格式已更新，房主和客机需要一起升级到 0.5.33。 [#54](https://github.com/JadeWithinInk/SSMP/pull/54)

### 联机延时

- 命中、敌人招式和玩家动画可提前发送，无需等到下一次固定发送节拍。房主转发玩家动画时也可提前发送。
- 玩家位置恢复为每帧采样，此前在 60 帧下实际隔帧发送。
- 位置包带上玩家速度和停步信息，改善队友起步、转向和停步时的显示。位置修正时间上限从 0.2 秒降到 0.1 秒。
- 房间 ID 和 IP 直连下，默认发送档的重传超时下限从 200 毫秒降到 50 毫秒。已确定丢失的数据可以更早重传。

### Steam 房间 UDP 直连

- 直连时，命中和敌人招式等可靠数据也会通过 Steam 中继发送一份。接收端会去重，避免直连丢包时长时间等重传。
- 房主和客机互相打洞，双方都有公网 IPv6 时也会尝试通过 IPv6 直连。
- 直连失败或中途断开后会自动重试，不再整局停留在 Steam 中继；选存档时直连尚未就绪也会继续尝试。
- 直连比 Steam 中继明显更慢时继续使用中继。

### 更新器

- 修复 GitHub 仓库改名后，更新器能查到新版本却找不到安装包的问题。若旧包的 `UPDATE.bat` 报错，可下载本版 ZIP，解压后运行 `INSTALL.bat`。 [#53](https://github.com/JadeWithinInk/SSMP/pull/53)

## [0.5.32] - 2026-12-05

### 兼容性

- 房主和客机需要使用同一版本，请一起更新至 0.5.32。

### 战斗同步

- 队友已经打中泡泡等投射物时，如果你这边还没生成该物体，命中会等待最多 1 秒，并在物体生成后按顺序结算。 [#47](https://github.com/JadeWithinInk/SSMP/pull/47)
- 修复机杼舞者补同步随机选招时可能丢掉一拍的问题。 [#48](https://github.com/JadeWithinInk/SSMP/pull/48)
- 敌人动作落后时，可提前接过站桩等待或缩短部分前摇，减少下一招开始时的位置拉扯。前摇至少保留一半，按指定动画帧触发效果的招式照常播放。 [#49](https://github.com/JadeWithinInk/SSMP/pull/49)
- 修复高帧率下部分球形敌人刚起跳就被判定落地、两端动作因此错开的问题。 [#50](https://github.com/JadeWithinInk/SSMP/pull/50)
- 乌鸦横向追击时，两端使用决定出招的一方当时看到的玩家位置。 [#51](https://github.com/JadeWithinInk/SSMP/pull/51)

### 房间与首领开场

- 后进房间的玩家能看到队友已经压下的开门踏板和打开的门。监狱陷阱踏板会补同步踩住状态，避免在后来者那边重放陷阱。 [#46](https://github.com/JadeWithinInk/SSMP/pull/46)
- 在支持同步的首领挑战开场中，同房玩家会一起进入迎战演出，并在开打时恢复操作。倒在茧里的玩家保留倒地状态。 [#52](https://github.com/JadeWithinInk/SSMP/pull/52)

## [0.5.31] - 2026-12-04

### 兼容性

- 联机协议已更新。房主和客机需要使用同一版本 0.5.31。 [#38](https://github.com/JadeWithinInk/SSMP/pull/38)、[#40](https://github.com/JadeWithinInk/SSMP/pull/40)、[#43](https://github.com/JadeWithinInk/SSMP/pull/43)

### 新增

- Steam 房间自动探测公网 UDP 直连。房主和客机照常使用 Steam 邀请，无需填写 IP。探测失败或直连中断时继续使用 Steam 中继。 [#45](https://github.com/JadeWithinInk/SSMP/pull/45)
- 新增全队快速存读档。房主按 F5 保存，长按 F9 读档。也可从暂停菜单恢复上一份快速档，客机可向房主请求读档。 [#43](https://github.com/JadeWithinInk/SSMP/pull/43)
- 房主可在房间设置开启钢魂致死时询问回档。开启后，全队暂停等待房主决定是否恢复快速档。 [#43](https://github.com/JadeWithinInk/SSMP/pull/43)
- 新增游戏内问题反馈入口，可选择附带诊断信息。 [#44](https://github.com/JadeWithinInk/SSMP/pull/44)
- 联机地图自动显示自己的位置，玩家头像的描边使用各自的斗篷颜色。 [#27](https://github.com/JadeWithinInk/SSMP/pull/27)
- 新增红丝绣针队友指引，指向队友或通往队友房间的出口。共享位置的队友有多人时，可以选择追踪对象。 [#28](https://github.com/JadeWithinInk/SSMP/pull/28)
- 大厅和暂停菜单新增房间设置入口。房主可调整房间规则，所有玩家都能在暂停菜单调整个人设置。 [#31](https://github.com/JadeWithinInk/SSMP/pull/31)

### 调整

- 房间默认全员共享位置，无需装备罗盘。已有房主配置会自动启用这一默认值，之后保留房主重新作出的选择。 [#28](https://github.com/JadeWithinInk/SSMP/pull/28)
- 念珠借款移到暂停菜单的「念珠往来」。收到请求的玩家可以先继续战斗，暂停后再答复。 [#30](https://github.com/JadeWithinInk/SSMP/pull/30)
- 敌人的抓取、扑击和连砍按实际碰撞判定。多名玩家同时被抓时，各自在本机播放演出。 [#32](https://github.com/JadeWithinInk/SSMP/pull/32)
- 同房间玩家同步拼刀、弹反和暴击停顿。普通受伤仍会击退，联机时取消受伤者单独经历的短暂停顿。 [#38](https://github.com/JadeWithinInk/SSMP/pull/38)

### 修复

- 修复遭遇战大怪延迟死亡导致的提前结算。队友打出最后一击时也会播放结算慢放。 [#33](https://github.com/JadeWithinInk/SSMP/pull/33)、[#38](https://github.com/JadeWithinInk/SSMP/pull/38)
- 修正梦醒后的倒地姿态和过场中的头顶名字显示。 [#34](https://github.com/JadeWithinInk/SSMP/pull/34)
- 队友切换动作或倒地时及时收起灵丝风暴，避免迟到消息重新启动风暴。 [#35](https://github.com/JadeWithinInk/SSMP/pull/35)
- 敌人在关键招式起手时对齐位置，改善 Boss 节拍、血量、死亡朝向和中途加入时的状态同步。 [#36](https://github.com/JadeWithinInk/SSMP/pull/36)、[#40](https://github.com/JadeWithinInk/SSMP/pull/40)
- 普通悬挂落石由每位玩家在本机触发。同步房间机关的命中反馈和怪物出场，Boss 机关的后续瞄准采用场景主机记录的位置。 [#29](https://github.com/JadeWithinInk/SSMP/pull/29)、[#39](https://github.com/JadeWithinInk/SSMP/pull/39)、[#41](https://github.com/JadeWithinInk/SSMP/pull/41)
- 修正调试跳转的战斗入口、落点和 Boss 开场状态。 [#37](https://github.com/JadeWithinInk/SSMP/pull/37)

## [0.5.28] - 2026-12-02

### 修复

- 联机时，织针按房主出招时记录的目标位置瞄准，修复两边看到的针阵位置不一致的问题
- 修复落石等机关收到重复联机消息时多触发一轮的问题。连续施放的每一轮仍会正常出现

## [0.5.27] - 2026-12-02

### 新增

- 本分支首次发布 Windows 离线安装包，包含联机插件、加载器和斗篷改色。首页提供中英双语安装、联机和更新说明，安装器支持指定游戏目录

## 历史归档

[早期版本和上游改动记录](installer/CHANGES.txt)

[Unreleased]: https://github.com/JadeWithinInk/SSMP/compare/v0.5.38...main
[0.5.38]: https://github.com/JadeWithinInk/SSMP/releases/tag/v0.5.38
[0.5.37]: https://github.com/JadeWithinInk/SSMP/releases/tag/v0.5.37
[0.5.36]: https://github.com/JadeWithinInk/SSMP/releases/tag/v0.5.36
[0.5.35]: https://github.com/JadeWithinInk/SSMP/releases/tag/v0.5.35
[0.5.34]: https://github.com/JadeWithinInk/SSMP/releases/tag/v0.5.34
[0.5.33]: https://github.com/JadeWithinInk/SSMP/releases/tag/v0.5.33
[0.5.32]: https://github.com/JadeWithinInk/SSMP/releases/tag/v0.5.32
[0.5.31]: https://github.com/JadeWithinInk/SSMP/releases/tag/v0.5.31
[0.5.28]: https://github.com/JadeWithinInk/SSMP/releases/tag/v0.5.28
[0.5.27]: https://github.com/JadeWithinInk/SSMP/releases/tag/v0.5.27
