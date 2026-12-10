# Email failover and a unit's own email provider. Runs a small fake SMTP server and needs a FRESH, empty database with:
#   EMAIL_PROVIDER=smtp SMTP_HOST=127.0.0.1 SMTP_PORT=<a port nothing listens on>
#   SMTP_BACKUP_SERVERS='[{"host":"127.0.0.1","port":<FAKE_SMTP_PORT>}]'
# Usage: BASE_URL=http://localhost:5095 FAKE_SMTP_PORT=2526 python3 tests/email_test.py
import json, os, socketserver, threading, time, urllib.request, urllib.error

B = os.environ.get("BASE_URL", "http://localhost:5095")
PORT = int(os.environ.get("FAKE_SMTP_PORT", "2526"))
received = []  # (mail from, data)


class Smtp(socketserver.StreamRequestHandler):
    """Just enough SMTP to accept a message: no TLS, no sign-in."""
    def handle(self):
        say = lambda s: (self.wfile.write((s + "\r\n").encode()), self.wfile.flush())
        say("220 fake ESMTP")
        sender, data = None, None
        while line := self.rfile.readline():
            cmd = line.decode(errors="replace").strip()
            up = cmd.upper()
            if data is not None:
                if cmd == ".": received.append((sender, "\n".join(data))); data = None; say("250 queued")
                else: data.append(cmd)
            elif up.startswith("EHLO"): say("250-fake"); say("250 8BITMIME")
            elif up.startswith("HELO"): say("250 fake")
            elif up.startswith("MAIL FROM:"): sender = cmd[10:].strip(); say("250 ok")
            elif up.startswith("RCPT TO:"): say("250 ok")
            elif up == "DATA": data = []; say("354 go")
            elif up == "QUIT": say("221 bye"); return
            else: say("250 ok")


class Server(socketserver.ThreadingTCPServer):
    allow_reuse_address = True
    daemon_threads = True


srv = Server(("127.0.0.1", PORT), Smtp)
threading.Thread(target=srv.serve_forever, daemon=True).start()


def req(method, path, body=None, token=None, headers=None):
    headers = dict(headers or {})
    data = json.dumps(body).encode() if body is not None else None
    if data: headers["Content-Type"] = "application/json"
    if token: headers["Authorization"] = "Bearer " + token
    r = urllib.request.Request(B + path, data=data, method=method, headers=headers)
    try:
        with urllib.request.urlopen(r) as resp:
            b = resp.read(); return resp.status, (json.loads(b) if b else None)
    except urllib.error.HTTPError as e:
        b = e.read()
        try: return e.code, json.loads(b)
        except Exception: return e.code, b


ok = True
def check(name, cond, extra=""):
    global ok
    print(("PASS " if cond else "FAIL ") + name, "" if cond else extra)
    ok = ok and cond


def reg(email, name):
    s, b = req("POST", "/api/auth/register", {"email": email, "password": "Password1234", "displayName": name, "userType": 4,
                                              "dateOfBirth": "1980-01-01", "gender": "Female"})
    assert s == 200, (s, b); return b["token"]


def confirm(token):
    s, b = req("POST", "/api/auth/reauth", {"password": "Password1234"}, token)
    return {"X-Reauth": b["ticket"]}


def wait_for(n):
    for _ in range(50):
        if len(received) >= n: return True
        time.sleep(0.1)
    return False


A = reg("sm@x.org", "Sam Manager")      # the first account: System Manager
G = reg("member@x.org", "Gail Member")

s, b = req("POST", "/api/system/test-email", {"to": "someone@example.org"}, A)
check("when the email provider fails, a backup SMTP server sends it", s == 200 and b["sent"] and wait_for(1), (s, b, received))
check("...from the unit's sender", received and "noreply" in (received[-1][0] or ""), received[-1:] if received else None)

# The unit's own provider
check("only System Managers see the unit's email provider", req("GET", "/api/system/email-provider", token=G)[0] == 403)
s, b = req("GET", "/api/system/email-provider", token=A)
check("a unit uses the site's email until it has its own", s == 200 and b["own"] is None and b["site"] == "smtp", b)
own = {"provider": "smtp", "fromAddress": "troop12@example.org", "fromName": "Troop 12", "smtpHost": "127.0.0.1", "smtpPort": PORT,
       "smtpSecurity": "none", "smtpUsername": "troop", "smtpPassword": "s3cret!",
       "backups": [{"host": "smtp2.example.org", "port": 587, "security": "starttls", "username": "b", "password": "bpass"}]}
s, b = req("PUT", "/api/system/email-provider", own, A)
check("saving the unit's own provider needs the identity confirmed", s == 403 and b.get("reauthRequired"), (s, b))
check("...and is for System Managers", req("PUT", "/api/system/email-provider", own, G, headers=confirm(G))[0] == 403)
for name, bad in [("a from address", {"fromAddress": "nope"}), ("an SMTP server", {"smtpHost": ""}),
                  ("a known provider", {"provider": "postfix"}), ("SMTP security", {"smtpSecurity": "tls1"}),
                  ("Mailgun's own API address", {"provider": "mailgun", "apiKey": "k", "apiDomain": "mg.example.org", "apiBaseUrl": "http://10.0.0.1"}),
                  ("an API key", {"provider": "sendgrid", "apiKey": ""}),
                  ("at most 5 backups", {"backups": [{"host": f"s{i}.example.org", "port": 25} for i in range(6)]})]:
    check(f"the unit's provider needs {name}", req("PUT", "/api/system/email-provider", {**own, **bad}, A, headers=confirm(A))[0] == 400)
s, b = req("PUT", "/api/system/email-provider", own, A, headers=confirm(A))
o = (b or {}).get("own") or {}
check("a System Manager sets the unit's own SMTP server with a backup", s == 200 and o.get("smtpHost") == "127.0.0.1" and o.get("hasSmtpPassword")
      and o["backups"][0]["host"] == "smtp2.example.org" and o["backups"][0]["hasPassword"] and b["from"] == "Troop 12 <troop12@example.org>", (s, b))
check("...passwords are never sent back", "s3cret!" not in json.dumps(b) and "bpass" not in json.dumps(b))
check("the unit's sender is its own address", req("GET", "/api/system", token=A)[1]["emailFrom"] == "Troop 12 <troop12@example.org>")

# A blank password keeps the saved one for the same server only.
s, b = req("PUT", "/api/system/email-provider", {**own, "smtpPassword": "", "backups": [{**own["backups"][0], "password": ""}]}, A, headers=confirm(A))
check("a blank password keeps the saved one", s == 200 and b["own"]["hasSmtpPassword"] and b["own"]["backups"][0]["hasPassword"], b)
s, b = req("PUT", "/api/system/email-provider", {**own, "smtpHost": "smtp.other.example.org", "smtpPassword": ""}, A, headers=confirm(A))
check("...but not for a different server", s == 200 and not b["own"]["hasSmtpPassword"], b)
req("PUT", "/api/system/email-provider", {**own, "backups": []}, A, headers=confirm(A))

# A unit's relay on the server's own network is refused; the site's email is used instead.
before = len(received)
s, b = req("POST", "/api/system/test-email", {"to": "someone@example.org"}, A)
check("a unit's own relay can't be on the server's private network; the site's email sends instead", s == 200 and wait_for(before + 1)
      and "noreply" in (received[-1][0] or ""), (s, b, received[-1:]))

# Back to the site's
check("only System Managers stop using their own provider", req("DELETE", "/api/system/email-provider", token=G)[0] == 403)
check("a System Manager goes back to the site's email", req("DELETE", "/api/system/email-provider", token=A)[0] == 204
      and req("GET", "/api/system/email-provider", token=A)[1]["own"] is None
      and "noreply" in req("GET", "/api/system", token=A)[1]["emailFrom"])

srv.shutdown()
print("ALL OK" if ok else "SOME FAILED")
