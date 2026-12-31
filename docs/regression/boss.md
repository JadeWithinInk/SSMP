# 首领与竞技场回归用例

## 首领重战

- `GameManager.CreateSaveGameData` 会先调用 `PlayerData.OnBeforeSave`，可在准备阶段切换临时纹章。重战直接序列化当前角色和场景，只把 `GameManager.PlayTime` 写入副本。用 `--rematch-session` 检查，实测还要对照取消准备、通关和断线后的纹章、工具和游玩时间。
- 首领重战用 `--rematch-session` 核对全员确认、跨场取消、断线和原快存，用 `--rematch-scores` 核对成绩分组，用 `--boss-party` 核对等候大厅。`ChallengeUsed` 和 `ChallengeTold` 控制本场挑战点和开场，屏蔽冒险记录时仍要放行。实测黑寡妇时让两人错开进触发区，幻影战后检查装备和操作恢复。详见[首领重战验收](../../ProtocolCheck/TeamRematch.md)。

## 等候大厅与首领房

- 用 `--boss-party` 核对跳蚤庆典的领奖确认。`Aqueduct_05` 和附加场景 `Aqueduct_05_festival` 都有 `Caravan_States/Conditions`。网络包保留主场景名，查找庆典节点时须指定附加场景。三人实测错开与主持人对话和领取苍白油的时间，确认最后一人领完才进入 `Festival Outro Finish`，三端都能结束庆祝。
- 用 `--boss-party` 核对控制器切换中漏收的 `BATTLE START` 和 `JUDGE DEFEATED`，用 `--scene-handoff` 核对原参战者恢复席位后先收到开战、再收到本场胜利确认。让已有击败记录的 A 先回房，B 发出胜利后 C 再起身，核对 A 的确认与大厅放行。
- 用 `--boss-party` 核对 F9 和钢魂回档时的等候名单、失败退出、同名场景重进与重新开战。等候者离开时，在队伍锁外关闭连接，发送线程超时也会进入离场处理。用 `--coop-event-order` 和 `--scene-handoff` 核对开房失败重试、首包和单次离线通知。
- 用 `--boss-party` 核对 `heart_death_outro` 发出文字后的返回。壳王卡汗结局的 `End Dialogue` 与开战前的同名对白要按子状态机实例区分。双端错开读完对白的时间，另试一人已离开意境，核对原生 `Return`、画面恢复和随后快读。
- 用 `--boss-party` 核对同房连续切磋。双端在 `Greymoor_08_mapper` 打完第一场不离房，等一人读完下一场对白，另一人才与沙克拉交谈。交换先后顺序，另试拒绝后再邀、离房重进和上一场的准备消息迟到。`Library_09` 加蒙德的对白和开战在子、父对象上，若能同房脱战再邀，也要核对双方等待和开战。

## 竞技场与关门机关

- 用 `--encounter-catchup` 核对 `Ant_05b` 末波清场时交接。让后来者在末波出场前、仅剩一只和清空后分别接任，核对原版清点、胜利和双门。日志的波次从 0 计，剩余数为 0 时仍需检查波次下的实际对象。
- 用 `--encounter-catchup` 核对竞技场先放行、再关门、胜利后重开。灰沼 `Greymoor_04` 普通世界的两扇门在 `Idle` 同时接收开关事件，须核对 `Gate.isClosed` 和 `activated`。双端实测时另查 `Dust_Chef` 的战斗结束事件和 `Room_CrowCourt` 的拉杆，后者不能在胜利时自动开门。
- 远野 `Bone_East_LavaChallenge` 的 `Battle Scene` 没有入场触发器，开战协程通过 `activeDuringBattle` 启用 `Roof Blocker`。用 `--encounter-catchup` 核对角色整体越过挡板下沿后才封口。双端实测时交换先手，分别让队友在战斗中和获胜后从上方落下。
- 用 `--encounter-catchup` 核对独立关门机关。双端实测 `Under_18` 拉环时队友分别留在左门外和下层通道，`Bay_Ship_06` 餐厅从两侧进场，另试嘲讽。让队友同房等到胜利后再走进 `Cog_10_Destroyed`、`Library_02` 首战和餐厅的触发区。`Clover_19` 相机范围延伸到两道实体门外，需分别站在左右门外和门框内核对等待与开战。

## 特定房间

- 生质迪亚（`Bay_Cave_10`）用 `--bay-encounters` 和 `--rescue-cocoon` 核对。被抓者的 `Grab Cutscene Control` 进入 `Kill Hero` 时，过场把角色藏在场外，只有 `Release Hero` 会发出 `GRAB HERO END`。双端实测交换被抓者，分别试致死、正常脱身和旁人倒地。核对 `Blue Angel grab rescue` 的落茧位置、救起后再次抓取和 Boss 实际扣血。
- `Bay_Cave_11` 最后一波团灭时，用 `--bay-encounters` 核对重型海盗从 `Hornet Dead` 返回 `Attack Choice` 的条件。实测时交换场景主机，分开验证团灭、单人放弃救援和重试，检查 `Loop count exceeded` 与 Steam 发送队列。
- `Bay_Ship_07` 的四组喷火口由各端的 `TimedTicker` 计时，用 `--room-clocks` 核对对齐过程。喷火动画长 2.75 秒，追赶时最多快进 0.5 秒，差得更多就等下一轮。节拍平台和跳蚤节计分也用 `TimedTicker`，只对齐相位不够，不要直接纳入。
