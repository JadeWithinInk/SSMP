# 战斗同步采样

在参加测试的每台客户端启动一次 Mod，在 `BepInEx/config/ssmp.cfg` 的 `[Diagnostics]` 段将 `CombatSurvey` 改为 `true`，然后重启。复测结束后改回 `false`。每次运行分别写入 `BepInEx/SSMPCombatSurvey/<run>/`。请按机器保留整个目录，并在采样记录中注明游戏与 Mod 版本、场景、敌人、房主、场景主机、目标玩家、实际使用的网络路径和注入条件。一次运行只测一种条件，便于比较。

```powershell
python tools/summarize_combat.py "D:\captures\host-run" "D:\captures\guest-run"
```

输出是每个运行目录各自的 JSON 摘要。空样本的分位数为 `null`。模板行按实例和状态取最后一次观测，转移次数及指标按批次累加。覆盖率的分母是该端已发现的实例状态数。可以分别看到模板可读、动作列表完整初始化、真正进入的状态数。全游戏模板总数未知。同名对象的不同实例分别计数。生产逻辑没有求值的规则留空；即使 `looked_up_by` 有值，仍需跟踪变量在后续攻击中的用途才能确认 D 类。

等待发生率的分母是走到客机本地决策点的 B 类候选数。主机指令先到且客机从未走到该决策点的动作没有候选记录。已结束等待的 P50、P95 使用样本权重和最近秩。退出、换主等中止另列，最后一批落盘时尚未结算的等待保留在 `open_at_last_flush`。位置纠正以世界坐标单位计，按出招、进房和死亡等来源分别列出。帧间隔来自场景主机的连续渲染帧，包含游戏和系统的影响。

Steam 自动 UDP 直连的字节数取自该进程收发的游戏载荷。速率的分母是此次观测的总时长，包含大厅与中继时段。手动填写 IP 的连接应另用传输日志取证。强制结束进程可能丢失尚未落盘的批次。

## 玩家位置读取抽查

`metrics.csv` 的 `target_action_enter` 记录已登记 FSM 实例进入了哪个目标动作。`player_position_read` 记录取值成功的次数，通过 `instance`、`fsm` 和 `state` 可以回查模板。原版 `GetPosition.DoGetPosition` 仅在读到本机或队友角色根对象的位置后计数，`detail` 末段区分世界坐标和局部坐标。每帧取值的动作可以在一次进入后多次读取。`estimated_camera` 则是 SSMP 用队友坐标推算相机位置的一次改写。原版方法的 IL 与探针不匹配时，日志会提示该项无法观测。两种计数都不能单独证明读数参与了出招。

从本机游戏的 `Assembly-CSharp.dll` 独立抽查了两个未列入 `action-registry.json` 目标重绑定表的动作。程序集 MVID 为 `d16b7df8-836a-4f56-9471-1c32983a4eee`，SHA-256 为 `70713BB2B1F1B0C4C6B7007FA6A8446CF79818CB5E308C48C094C4D1DE7114BB`。可在该程序集的 `HutongGames.PlayMaker.Actions` 命名空间核对。

| 动作 | 游戏代码中的数据去向 | 仍需场景样本确认 |
| --- | --- | --- |
| `DamageHeroDirectly.OnEnter` | 有施害者时，比较施害者与本机角色的世界坐标 X，据此把不同的受击侧传给 `HeroController.TakeDamage`。SSMP 的 `FsmReader.PlayerActionNames` 已识别该动作。 | 哪个怪物的哪个状态实际走到这条分支。受击侧属于本机受击语义，本次未发现它改变敌人的攻击方向。 |
| `GetPosition2dAs3d.OnEnter` | 从 `SourceXY` 取世界坐标 XY，从 `SourceZ` 取 Z，两者各自为空时用零，最后写入 `StoreVector`。 | 具体绑定是否为玩家，以及 `StoreVector` 之后流向攻击方向、伤害体还是特效。单凭这次读取不能判定漏判。 |

## 双端画面与判伤

各端分别录制珊瑚塔大水母、第二幕末 Boss、壳木林投矛小怪。稳定直连和 Steam 中继分别留样，注入延时、抖动、乱序或丢包时记录注入位置和数值。地刺、蒺藜在持续生效时另做进房试验。

- 每次出招给同一段双端录像登记对象、动作、轮次、帧率或帧时间戳。各自在本地标出预警首次可见帧和碰撞探针首次允许判伤帧，用两帧的本地时间差比较有效前摇。没有碰撞探针证据时将判伤帧记为未知。
- 对照匀速、急停和折返。用同一次可识别事件作为录像锚点，标出双端对齐误差。在目标轨迹上取与锁定时刻误差区间相交的样本，给出锁定点偏离目标的范围。记录目标截面处横向偏差、碰撞体宽度、锁定后目标是否移动。不能对齐时保留未定。
- 对未登记的动作抽样，沿动作读取的玩家位置追踪到目标、方向、伤害体或特效。记录场景、对象路径、动作类型、变量写入、后续读取和碰撞表现。仅用于特效的读数单列。
- 录制下劈当帧和下一次冲刺或攀墙输入。并发致死时逐端记死亡回调、个人掉落及日志、共享旗标和计数；晚进房时核对生命、阶段、在场召唤物和危险物首次可见帧。读档前已发出的命中和奖励分别检查。

跨来源损血要能在三机记录中确认收件人和快照边界。D 类要有至少两次独立的安全侧误判并排除锁定后移动与视角误差。只有夹角、空表或单端录像时，保留原判断。完整门槛见 [#91 执行计划](https://github.com/JadeWithinInk/SSMP/issues/91#issuecomment-7516769584)。

有双端录像和对应的碰撞调试标记时，可将观测整理为 UTF-8 CSV，再运行 `python tools/compare_combat_windows.py markers.csv`。表头如下。

```csv
topology,object,action,attempt,role,warning_ms,first_damageable_ms,damage_evidence
```

同一轮出招在两端使用相同的前四列，每端一行，角色填 `host`（场景主机）或 `guest`。时间列使用各端自己的录像时间轴，单位毫秒。`damage_evidence` 填碰撞调试记录或受控探针对应的帧号；仅看到掉血时留空。输出分别给出本端前摇和客机相比主机的差值，按拓扑、对象和招式列出配对数量、P50、P95。负的本端间隔表示采样中伤害先于预警，负的差值表示客机窗口较短。缺一端或缺判伤标记的轮次列为未定。

## 锁定点到玩家的距离

运行 `python tools/compare_combat_locks.py locks.json`。每个样本对应同一轮出招。记录场景主机锁定时的点，以及目标玩家在自己录像里经过的位置。两端都换算到同一场景坐标系。按 `steady`（匀速）、`stop`（急停）、`reverse`（折返）分别采样。下面的虚构数据仅用于演示文件格式。

```json
{
  "samples": [{
    "scene": "arena", "object": "jelly", "action": "charge", "attempt": "1",
    "topology": "direct", "motion": "reverse", "unit": "world_units",
    "coordinate_evidence": "两端逐帧读同一场景世界坐标",
    "clock_drift_ppm": 100, "track_time_error_ms": 2,
    "speed_limit_per_s": 20, "speed_evidence": "示例受控移动整个片段限速 20",
    "lock": {"host_ms": 1020, "time_error_ms": 2, "x": 5, "y": 1,
             "position_error": 0.05, "evidence": "主机锁定调试标记，第 61 帧"},
    "anchors": [{"id": "flash-1", "host_ms": 1000, "guest_ms": 5000,
                 "host_error_ms": 2, "guest_error_ms": 2, "evidence": "同一外部闪光进入两路采集画面"}],
    "trajectory": [{"guest_ms": 5000, "x": 5.8, "y": 1, "position_error": 0.05},
                   {"guest_ms": 5020, "x": 6.0, "y": 1, "position_error": 0.05},
                   {"guest_ms": 5040, "x": 5.8, "y": 1, "position_error": 0.05}]
  }]
}
```

锚点要标出同一物理瞬间在两端各自的时间，并把采集和识别延迟计入误差。经网络转发的动作在两端可以先后出现，只有动作编号时应留空锚点。时钟漂移填写两路采集时钟在片段内的相对速率误差上限。位置误差填写二维欧氏距离上限；视频像素需先校准尺度和镜头移动。速度单位为每秒客机录像时间经过的场景单位。先换算游戏时间倍率和录像变速，再取能覆盖两帧之间冲刺、急停和折返的上限。仅从相邻样本计算出的平均速度无法证明这个上限。

结果里的 `guest_time_ms` 是锁定时刻在玩家录像上的可能时间区间，`distance` 是锁定点到玩家位置的距离界。这两个界限以标注、速度上限和误差依据成立为前提。先看每组的有效轮次和未定轮次，再看上下界各自的分位数。区间宽度反映当前证据能分辨的精度。要判断玩家是否被前摇误导，还需同一轮的预警、碰撞体和实际攻击轨迹。
