import http.client
import json
import os
import smtplib
import ssl
import sys
from datetime import datetime
from email.message import EmailMessage
from email.utils import formatdate, make_msgid


MAIL = "https://ssmp.8.216.29.23.sslip.io/v1/mail"
ISSUES = "JadeWithinInk/Silksong-Multiplayer/issues"
STATUS = {"closed": "已关闭", "reopened": "已重新打开"}


def smtp_send(email, subject, body):
    user = os.environ["SSMP_SMTP_USER"]
    sender = os.environ.get("SSMP_SMTP_FROM") or user
    message = EmailMessage()
    message["From"] = sender
    message["To"] = email
    message["Subject"] = subject
    message["Date"] = formatdate()
    message["Message-ID"] = make_msgid(domain=sender.rsplit("@", 1)[-1])
    message.set_content(body, cte="base64")
    with smtplib.SMTP_SSL(os.environ["SSMP_SMTP_HOST"], int(os.environ.get("SSMP_SMTP_PORT", "465")),
                          timeout=15, context=ssl.create_default_context()) as client:
        client.login(user, os.environ["SSMP_SMTP_PASSWORD"])
        client.send_message(message, from_addr=sender, to_addrs=[email])


def timeline(github, issue):
    page = 1
    while True:
        events = github.request(f"/repos/{ISSUES}/{issue}/timeline?per_page=100&page={page}")
        if not isinstance(events, list) or not all(isinstance(item, dict) for item in events):
            raise ValueError
        yield from events
        if len(events) < 100:
            return
        page += 1


def updates(github, row, now):
    seen = set(json.loads(row["cursor"]))
    parts = []
    status = ""
    wait = 0
    for item in timeline(github, row["issue"]):
        event = item.get("event")
        if event == "commented":
            owner = isinstance(item.get("user"), dict) and item["user"].get("login") == "JadeWithinInk"
            if not owner and item.get("author_association") not in ("OWNER", "MEMBER", "COLLABORATOR"):
                continue
        elif event not in STATUS:
            continue
        if type(item.get("id")) is not int or item["id"] <= 0:
            raise ValueError
        key = f"{event}-{item['id']}"
        if key in seen:
            continue
        seen.add(key)
        if event == "commented":
            if not isinstance(item.get("body"), str):
                raise ValueError
            parts.append("维护者回复\n" + item["body"].strip())
            if item.get("created_at"):
                created = int(datetime.fromisoformat(item["created_at"]).timestamp())
                wait = max(wait, created + 60 - now)
        else:
            status = STATUS[event]
            parts.append("反馈" + status)
    if wait > 0 and not status:
        return None, row["cursor"], now + min(wait, 60)
    if not parts:
        return None, row["cursor"], now + 300
    issue = row["issue"]
    parts.append(f"查看反馈\nhttps://github.com/{ISSUES}/{issue}")
    return (f"SSMP 反馈 #{issue} {status or '有新回复'}", "\n\n".join(parts)), json.dumps(sorted(seen)), now + 300


def work(db, github, send, now):
    cutoff = now - 30 * 86400
    row = db.execute("""SELECT s.*, r.issue FROM subscriptions s JOIN reports r USING(receipt)
                        WHERE r.issue>0 AND r.created>? AND s.due<=? AND (s.invited=0 OR s.confirmed>0)
                        ORDER BY s.confirmed>0, s.due, s.rowid LIMIT 1""", (cutoff, now)).fetchone()
    if not row:
        return False
    unsubscribe, invited, cursor = row["unsubscribe"], row["invited"], row["cursor"]
    try:
        if row["confirmed"]:
            message, cursor, due = updates(github, row, now)
        else:
            message = (f"请确认订阅 SSMP 反馈 #{row['issue']}",
                       f"有人在提交 SSMP 反馈 #{row['issue']} 时填写了此邮箱。\n"
                       "若是你本人提交，请在 48 小时内打开以下链接确认订阅。确认后会收到维护者回复和状态变更，"
                       "通知将在反馈提交 30 天后结束。若不是你提交的，请忽略本邮件。\n\n"
                       f"{MAIL}/confirm/{row['token']}")
            invited, due = now, 0
        if message:
            if not db.execute("""SELECT 1 FROM subscriptions JOIN reports USING(receipt)
                                 WHERE unsubscribe=? AND confirmed=? AND invited=? AND created>?""",
                              (unsubscribe, row["confirmed"], row["invited"], cutoff)).fetchone():
                return True
            subject, body = message
            send(row["email"], subject, body + f"\n\n取消订阅\n{MAIL}/unsubscribe/{unsubscribe}")
    except (OSError, http.client.HTTPException, ValueError, TypeError, KeyError) as error:
        if not row["failures"]:
            print("Mail retry:", type(error).__name__, file=sys.stderr)
        due = now + min(3600, 60 * 2 ** min(row["failures"], 6))
        with db:
            db.execute("UPDATE subscriptions SET due=?, failures=failures+1 WHERE unsubscribe=?", (due, unsubscribe))
        return True
    with db:
        db.execute("UPDATE subscriptions SET invited=?, cursor=?, due=?, failures=0 WHERE unsubscribe=?",
                   (invited, cursor, due, unsubscribe))
    return True
