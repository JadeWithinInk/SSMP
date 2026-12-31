# 联机会话与存档回归用例

## 剧情与存档合并

- 用 `--host-sync` 核对已有个人图鉴的客机加入未接 `Journal` 的房主。原版 `Halfway_01` 努努的 `Convo Choice` 对未接任务没有出口。双端分别试拒绝、再谈、共同接取和重连，检查图鉴条目、祈愿和工具袋。
- 用 `--host-sync` 核对旧档客机坐长椅后的 NPC 状态。原版 `TimePasses` 会用个人地图、旋律、技能和见面记录推进共享剧情，跨区时还会调用 `TimePassesElsewhere`。实测让买齐沙克拉 14 张地图、有两首旋律和飞针的客机加入新档，在骸底镇先坐长椅，分别核对 `Bone_04` 的沙克拉、`Ant_Merchant` 的蚂蚁商人和夏尔玛的位置。再由房主正常推进，另查客机在 `Song_08` 救出格林德尔后能否同步。
- 用 `--host-sync` 核对「终末狂欢」。`FleaGamesCanStart` 只开放开场，`FleaGamesStarted` 写入后原版才在 `Begin Quest Quick?` 检查正式任务。双端实测错开读完团长对白的时间，检查恢复操作和重连后 `Flea Games Pre` 已完成、`Flea Games` 仍需打三项小游戏。回档到开场前再试，庆典结束后不能重开任务。
- 用 `--host-sync` 核对跳蚤旅团迁往灰沼后仍在进行的 `Save the Fleas Pre`。在 `Bone_10` 见团长前已救够跳蚤时，原版可只完成前置就出发。双端分别试先接祈愿和救够后直接见面，核对进行中列表、重连和回档。已完成页仍可能保留旧介绍，不能据此补发正式愿望或奖励。
- 用 `--bay-world` 核对避雷珠的共享消耗和出航资格。`Boatbug_gaveLightningShield` 需同时列入实时剧情同步和存档合并的 `or` 列表。实测时分别由房主和客机交付，让另一人在不重连的情况下选择前往 `Bay_Island`。
- 监狱状态以房主存档为准，用 `--host-sync` 核对。被抓时纹章变为 `Cloakless`，念珠和碎片转入 `TempGeoStore`、`TempShellShardStore`，原版只在 `Slab_16` 归还。房主未被关押时，合并存档要让队友恢复纹章并取回钱财。房主被关押而队友自由时不剥夺队友装备。
- 游戏编译参考版本在 SSMP/DlcReference.targets 中维护。存档优先写入运行中游戏的版本和修订号，读不到版本时才回退到 GameVersion.BuiltFor。用 --host-sync 和 --version-mismatch 分别核对存档与模组握手。

## 快存、读档与回档

- F9 和钢魂回档要先清掉上一局的离场记录，再按读入的剧情标记登记已离场 NPC。用 `--quick-save-session` 和 `--steel-soul-decision` 检查，回到更早的存档时，新离场仍须等全员满足条件。
- 普通死亡先写入零血进度，再在长椅复活。用 `--slot-continuation` 核对 F9 的零血校验，用 `--quick-save-session` 核对起身回传。快存编号取位置记录的 `SavedUtc.Ticks`，后台保存会更新文件时间，不能据此判断位置是否过期。
- `Bay_Cave_11` 回传时用 `dreamGate` 定位，实际开战才按各自保存的实体门登记断线检查点。用 `--slot-continuation` 核对入口归属。兼容性脚本检查反弹前的 Unity 空值判断和 `TagDamageTaker.Tick` 的循环出口。盐伤致死会在 `OnHit` 内清空标签，核对伤害时分别看本地扣血、发包和对端结算。
- 用 `--slot-continuation` 核对旧快照中的 `isInventoryOpen` 和 `disablePause`。快捷地图由英雄的 `Map Control` 收起，背包地图由 `Inventory Control` 处理 `INVENTORY CANCEL`。双端分别让客机按住快捷地图、打开背包地图和停在其他背包页时由房主关房，在同一进程重进并快读，检查移动、攻击、暂停、再次看图和保存位置。

## 场景交接

- 用 `--scene-handoff` 核对摘掉超时连接后、离线回调前的同名重连，以及通知发给第一人、第二人之间的新握手。等候大厅同一包会先处理新加入，再处理旧离线。按连接 ID 核对准备状态，重连者重新准备，已准备者向它补送一次，本机始终在首行。
- 三人损血取证用 `-p:TraceSceneHandoff=true -- --scene-handoff` 核对发送者、收件人和实际派发，另用常规版核对日志静默。拼刀顿帧也会写 `Took`，统计损血须限定 `CoopHitKind.Object`。进房时同时检查血量快照 25 和状态 9 的血量写回。详见 [交接与血量记录](../../ProtocolCheck/SceneHandoff.md)。
- 用 `--scene-handoff` 核对同包换房、进出房分包倒序、连接与断线、旧重传和读档隔离。三人实测时让刚接任的队友立即重进，确认旧任命不覆盖新名单，重进后的新任命仍有效。

## 传输与直连

- 离场末击用 `--coop-event-order` 对照一位队友已发包、另一位仍在排队时的顺序。UDP 主动退出的编号补发最多占两个最大帧的长度，优先最早和最新的未确认编号。核对普通重传已经编码、写出中途退出和写出抛错，同一击只派发一次。实际写入中的那次传输无法撤回。用 `--direct-scheduling` 核对正常调度。
- 用 `--direct-scheduling` 检查超长更新、旧帧重发中断、65,535 字节正文、UDP 重传头和读档代次。用 `--coop-event-order` 在死亡、68 个存档分片、长椅重置和下一次击杀之间检查顺序，并覆盖重置时中继和直连互切。实测时分别查当前房间、异地房间和过场结束后的敌人状态。
- 用 `--position-sync` 核对暂停恢复、折返和不同帧率下的停步。用 `--player-relay` 核对 0 号包回绕、可靠命中排队、进房重传及新旧名单。位置和朝向独立比较，旧移动包里的攻击与地图消息仍须处理。
- 用 `--coop-event-order` 单独发送竞技场和 Boss 房消息并倒序重复投递。与命中、存档同包会掩盖 UDP 漏编号，必须覆盖单独成帧。
- 用 `--direct-scheduling` 核对拥塞后换连接的发包间隔。Steam 续链时同一局应暂缓发送，退出重连后不应继续等待旧链路。
- 用 `--steam-direct-punch` 核对房主 NAT 换端口后的直连。客机连接前要先收打洞包，记下实际来源端口，提前 `Connect` 会让系统丢掉其他端口来的包。客机优先绑定 `UdpPort`，停止尝试时要立即释放，否则接着开房会占住监听端口。双端实测时交换房主，在日志里搜 `answers from another port` 和 `direct link active`。
