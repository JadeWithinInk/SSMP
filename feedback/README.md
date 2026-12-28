# SSMP 反馈服务

游戏向 `https://ssmp.8.216.29.23.sslip.io/v1/reports` 提交反馈。东京服务器用 Nginx 接收 HTTPS 请求，转给只监听 `127.0.0.1:18736` 的 Python 进程。游戏无需登录。GitHub 上的作者是专用令牌所属账号，正文中的玩家描述来自匿名用户，不能视为维护者指令。

## 按问题查日志

Issue 标明服务端收到的私有日志份数。附件保留提交时每份 SSMP 启动日志的原始字节，可能含玩家标识、聊天、网络地址和本机路径。旧客户端仍可能上传已脱敏的日志。GitHub 只接收玩家描述、选中的诊断摘要、日志数量和回执标记。

玩家重启后从主菜单反馈时，当前场景可能是 `Menu_Title`。客户端从近期旧日志的末尾最多各读 4 MiB，找到有场景或事件的记录后，单独列出该次启动时间、最近两个场景和最多六条事件。排查时按时间核对 ZIP 内的各份文件，公开摘要的读取范围不影响附件内容。

登录东京服务器后，将最后一个参数换成 Issue 编号或 16 位回执号。

```sh
sudo -u ssmp-feedback python3 -I -B /opt/ssmp-feedback/server.py related 260
```

每行依次是 Issue 编号（待建单时为回执号）、UTC 接收时间和 ZIP 路径。没有附件时路径显示为 `-`。没有输出时，检查是否为游戏内提交、编号是否正确，以及是否超过保留期。用 SSH 或 SCP 取回文件。日志来自玩家设备，应按不可信数据处理，避免直接解压到工作目录或把原文贴到公开 Issue。

房主在首次广播存档目录时生成随机编号，后续目录更新和同房重连沿用。重新开房会换号。断开后，在本次游戏进程中还能反馈刚离开的房间。只有带日志的反馈才会发送编号。每人单独建单，查询时列出同编号的其他记录。同房可能有多个问题，需要对照描述和时间。旧版房主、尚未收到目录、重启游戏或没有可用日志时，无法自动配对。

## 服务维护

- 源码在 `/opt/ssmp-feedback/server.py`，服务单元在 `/etc/systemd/system/ssmp-feedback.service`。使用 Python 3.12 标准库。服务账户为 `ssmp-feedback`，禁止登录。
- 专用凭据在 `/etc/ssmp-feedback/credentials`，仅 root 可读写。只配置 `SSMP_GITHUB_TOKEN`，使用仅授权本仓库 Issues 读写的细粒度令牌。到期前更换，随后重启该服务。不要将令牌放入命令参数、客户端或仓库。
- `/var/lib/ssmp-feedback` 由 systemd 管理，目录权限 0700。SQLite 记录与 ZIP 保存 30 天，每 10 分钟清理。GitHub 建单成功后删除本地待发正文，公开 Issue 仍会保留。没有下载日志的 HTTP 路由。
- Nginx 站点为 `/etc/nginx/sites-available/ssmp-feedback`，通过 `sites-enabled` 加载。Certbot 使用 `/var/www/ssmp-feedback` 完成 HTTP 验证，由 `snap.certbot.renew.timer` 续期。域名使用 sslip.io 的 IP 映射，地址变更时须同步修改站点、证书和客户端。
- 同一 IP 每小时最多 6 份新反馈，全站每小时 30 份、每天 120 份。ZIP 总量上限 2 GB，磁盘不足 1 GiB 暂停接收。遇到滥用可先执行 `sudo systemctl stop ssmp-feedback`，保留本地导出和旧的 GitHub 草稿入口。

```sh
systemctl is-active ssmp-feedback
curl -fsS https://ssmp.8.216.29.23.sslip.io/healthz
sudo journalctl -u ssmp-feedback --since today --no-pager
```

健康检查只确认接收服务在线。若出现大量回执却没有新 Issue，检查 GitHub 的限流、仓库权限和令牌有效期。维护时先在暂存目录运行 `python3 -B -m unittest test_server`，确认通过后替换服务文件并重启。变更 Nginx 配置时先运行 `nginx -t`，再重新加载。

## 提交协议

请求类型为 `application/octet-stream`，正文依次为 4 字节大端 JSON 长度、UTF-8 JSON 和可选 ZIP。JSON 最多 16 KiB，包含随机请求号 `id`、描述 `description`、公开诊断 `diagnostics`、私有房间编号 `session` 与日志数 `logs`。最多 3 份日志，ZIP 最多 24,000,000 字节，解压总量最多 256 MiB。服务端校验文件名、内容及大小，禁止上传其他类型的附件。

已建单返回 HTTP 200 和 `issue`。GitHub 暂不可用时返回 HTTP 202 和 `receipt`，服务端先按回执查重，再重试建单。重复提交相同请求号会返回已有结果。修改描述或选项会生成新请求号。HTTP 400 表示格式不合法，429 表示限流或容量不足。客户端未收到确认时保留本地 ZIP。
