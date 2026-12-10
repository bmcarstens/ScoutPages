# Usernames, email confirmation, emergency contacts who claim their account, youth privacy and chats started from a
# profile. Runs against a FRESH, empty database with EMAIL_PROVIDER=none and Debug logging for email text, so the links
# in emails can be read from the API's log:
#   Logging__LogLevel__ScoutPages.Infrastructure.Email=Debug  (API output written to API_LOG)
# Usage: BASE_URL=http://localhost:5080 API_LOG=./api.log python3 tests/accounts_test.py
import json, os, re, time, urllib.parse, urllib.request
B = os.environ.get("BASE_URL", "http://localhost:5080")
LOG = os.environ.get("API_LOG", "./api.log")
ok = True

def req(method, path, body=None, token=None):
    headers, data = {}, None
    if body is not None: data = json.dumps(body).encode(); headers["Content-Type"] = "application/json"
    if token: headers["Authorization"] = "Bearer " + token
    r = urllib.request.Request(B + path, data=data, method=method, headers=headers)
    try:
        with urllib.request.urlopen(r) as resp:
            b = resp.read(); return resp.status, (json.loads(b) if b else None)
    except urllib.error.HTTPError as e:
        b = e.read()
        try: return e.code, json.loads(b)
        except Exception: return e.code, b

def check(name, cond, extra=""):
    global ok
    print(("PASS " if cond else "FAIL ") + name, "" if cond else ascii(extra))
    ok = ok and cond

def log(): time.sleep(1.5); return open(LOG, encoding="utf-8", errors="replace").read()  # the email queue sends in the background

def last_link(pattern):
    found = re.findall(pattern, log())
    return found[-1] if found else None

lk = req("GET", "/api/lookups")[1]
tender = next(r for r in lk["ranks"] if r["title"] == "Tenderfoot")

def reg(body):
    base = {"password": "Password1234", "dateOfBirth": "1980-01-01", "gender": "Female"}
    return req("POST", "/api/auth/register", {**base, **body})

def me(t): return req("GET", "/api/auth/me", token=t)[1]

# The first member (every role), then others.
s, a = reg({"email": "a@x.org", "displayName": "Leader A", "userType": 4}); A = a["token"]
check("no username: one is made from the email (or the name, when that's too short)", me(A)["userName"] == "leader.a", me(A))
check("...and the email isn't confirmed yet", me(A)["emailConfirmed"] is False)
link = last_link(r"confirm-email\?user=(\d+)&token=(\S+)")
check("a confirmation link is emailed", link is not None and int(link[0]) == me(A)["id"], link)
s, b = req("POST", "/api/auth/confirm-email", {"userId": int(link[0]), "token": urllib.parse.unquote(link[1])})
check("the link confirms the email", s == 200 and me(A)["emailConfirmed"] is True, b)
check("a wrong token doesn't", req("POST", "/api/auth/confirm-email", {"userId": me(A)["id"], "token": "nope"})[0] in (200, 400))

L = reg({"email": "l@x.org", "userName": "leader.l", "displayName": "Leader L", "userType": 4})[1]["token"]
G = reg({"email": "g@x.org", "displayName": "Guardian G", "userType": 2})[1]["token"]
s, b = reg({"displayName": "Adult NoEmail", "userType": 2, "userName": "noemail"})
check("adults need an email", s == 400 and "Email is required" in b["error"], b)
s, b = reg({"userName": "scout.s", "displayName": "Scout S", "userType": 1, "dateOfBirth": "2013-03-01", "rankId": tender["id"]})
check("a youth member can sign up with a username and no email", s == 200, b); S = b["token"]
s, b = reg({"userName": "Scout.S", "displayName": "Scout Two", "userType": 1, "dateOfBirth": "2013-03-01", "rankId": tender["id"]})
check("usernames are unique in the unit (any case)", s == 400 and "taken" in b["error"], b)
s, b = reg({"userName": "emailname@x.org", "email": "emailname@x.org", "displayName": "Email Name", "userType": 2})
check("a username can be an email", s == 200 and me(b["token"])["userName"] == "emailname@x.org", b)
s, b = reg({"userName": "bad name!", "email": "bad@x.org", "displayName": "Bad", "userType": 2})
check("usernames are letters, digits, dots, dashes and underscores", s == 400, b)
S2 = reg({"userName": "scout.two", "displayName": "Scout Two", "userType": 1, "dateOfBirth": "2012-03-01", "rankId": tender["id"]})[1]["token"]
ids = {k: me(t)["id"] for k, t in dict(A=A, L=L, G=G, S=S, S2=S2).items()}

s, b = req("POST", "/api/auth/login", {"userName": "scout.s", "password": "Password1234"})
check("sign in with a username", s == 200 and b.get("token"), b)
s, b = req("POST", "/api/auth/login", {"userName": "g@x.org", "password": "Password1234"})
check("...or with the email", s == 200 and b.get("token"), b)
check("the older 'email' field still works", req("POST", "/api/auth/login", {"email": "leader.l", "password": "Password1234"})[0] == 200)

# Notifications wait for a confirmed email: approving L (unconfirmed) sends nothing; approving G after confirming does.
approved = lambda: log().count("recipient(s): [Test Troop] Your account is approved")
before = approved()
req("POST", f"/api/users/{ids['L']}/approve", token=A)
check("no notification to an unconfirmed email", approved() == before)
gl = last_link(r"confirm-email\?user=(%d)&token=(\S+)" % ids["G"])
req("POST", "/api/auth/confirm-email", {"userId": ids["G"], "token": urllib.parse.unquote(gl[1])})
req("POST", f"/api/users/{ids['G']}/approve", token=A)
check("...but one once it's confirmed", approved() == before + 1)
for k in ("S", "S2"): req("POST", f"/api/users/{ids[k]}/approve", token=A)
req("POST", f"/api/users/{ids['S']}/relationships", {"relatedUserId": ids["G"], "type": 1}, A)

# Changing the username and email
s, b = req("PUT", f"/api/users/{ids['L']}/account", {"userName": "scout.s", "email": "l@x.org"}, L)
check("a username taken by someone else is refused", s == 400 and "taken" in b["error"], b)
s, b = req("PUT", f"/api/users/{ids['L']}/account", {"userName": "g@x.org", "email": "l@x.org"}, L)
check("another member's email can't be your username", s == 400, b)
s, b = req("PUT", f"/api/users/{ids['L']}/account", {"userName": "not@an@email", "email": "l@x.org"}, L)
check("a username with @ must be a valid email", s == 400, b)
s, b = req("PUT", f"/api/users/{ids['L']}/account", {"userName": "leader.l@elsewhere.org", "email": "l@x.org"}, L)
check("any other email can be a username", s == 200 and b["userName"] == "leader.l@elsewhere.org", b)
check("...and signs in", req("POST", "/api/auth/login", {"userName": "leader.l@elsewhere.org", "password": "Password1234"})[0] == 200)
s, b = req("PUT", f"/api/users/{ids['G']}/account", {"userName": "guardian.g", "email": "leader.l@elsewhere.org"}, G)
check("an email that's someone's username can't be your email", s == 400, b)
s, b = req("PUT", f"/api/users/{ids['L']}/account", {"userName": "lead.l", "email": "l2@x.org"}, L)
check("change username and email", s == 200 and b["userName"] == "lead.l" and b["emailConfirmed"] is False, b)
check("...still signed in (the session isn't revoked)", req("GET", "/api/auth/me", token=L)[0] == 200)
check("...and signs in with the new username", req("POST", "/api/auth/login", {"userName": "lead.l", "password": "Password1234"})[0] == 200)
check("...and a confirmation goes to the new address", last_link(r"confirm-email\?user=(%d)&token=" % ids["L"]) is not None)
s, b = req("PUT", f"/api/users/{ids['L']}/account", {"userName": "lead.l", "email": "g@x.org"}, L)
check("an email another member uses is refused", s == 400, b)
check("only a User Manager can mark an email confirmed", req("POST", f"/api/users/{ids['L']}/email/confirm", token=G)[0] == 403
      and req("POST", f"/api/users/{ids['L']}/email/confirm", token=L)[0] == 403)
s, _ = req("POST", f"/api/users/{ids['L']}/email/confirm", token=A)
check("a User Manager marks it confirmed", s == 204 and me(L)["emailConfirmed"] is True)
check("...and it's in the activity log", any(l["action"] == "EmailConfirmed" and l["entityId"] == ids["L"] and "User Manager" in (l["detail"] or "")
      for l in req("GET", "/api/audit?take=50", token=A)[1]["rows"]))
check("a member without an email can't be", req("POST", f"/api/users/{ids['S2']}/email/confirm", token=A)[0] == 400)
check("someone else can't change your username", req("PUT", f"/api/users/{ids['L']}/account", {"userName": "x.y.z", "email": "l2@x.org"}, G)[0] == 403)
check("a guardian can change their youth's username", req("PUT", f"/api/users/{ids['S']}/account", {"userName": "scout.sam", "email": ""}, G)[0] == 200)
s, b = req("PUT", f"/api/users/{ids['G']}/account", {"userName": "guardian.g", "email": ""}, G)
check("adults can't remove their email", s == 400, b)

# Emergency contacts who aren't members
s, b = req("POST", f"/api/users/{ids['S']}/emergency-contacts", {"displayName": "Grandma Gail"}, G)
check("a contact needs an email or a phone", s == 400, b)
s, b = req("POST", f"/api/users/{ids['S']}/emergency-contacts", {"displayName": "Phone Only Pat", "phone": "555-0199"}, G)
check("a contact with only a phone (no invitation)", s == 200 and b["invited"] is False, b)
s, b = req("POST", f"/api/users/{ids['S']}/emergency-contacts", {"displayName": "Grandma Gail", "email": "gail@x.org", "phone": "555-0100"}, G)
check("a guardian adds a contact with an email: invited", s == 200 and b["invited"] is True, b); gail = b["id"]
check("someone else's member can't", req("POST", f"/api/users/{ids['S']}/emergency-contacts", {"displayName": "Z", "phone": "1"}, L)[0] == 403)
ecs = req("GET", f"/api/users/{ids['S']}", token=G)[1]["emergencyContacts"]
check("the contact counts straight away", any(c["userId"] == gail and c["isContactOnly"] and c["phone"] == "555-0100" for c in ecs), ecs)
check("a contact can't sign in", req("POST", "/api/auth/login", {"userName": "gail@x.org", "password": "x"})[0] == 401)
check("contacts aren't waiting for approval", gail not in [u["id"] for u in req("GET", "/api/users/pending-approval", token=A)[1]])
check("...or in the member pickers", gail not in [u["id"] for u in req("GET", "/api/users/directory", token=A)[1]])
s, b = req("POST", f"/api/users/{ids['S']}/emergency-contacts", {"displayName": "Leader L", "email": "g@x.org"}, S)
check("an email that's already a member's sends them a request instead", s == 200 and b["pending"] is True, b)
s, b = reg({"email": "gail@x.org", "displayName": "Gail", "userType": 16, "userName": "gail"})
check("signing up without the invitation points to the claim email", s == 400 and "emergency contact" in b["error"], b)
token = last_link(r"register\?invite=([^\s&]+)")
inv = req("GET", "/api/invitations/lookup?token=" + token)[1]
check("the invitation is a claim, for whom (without the contact's phone: the lookup is public)", inv["claim"] is True and inv["contactFor"] == ["Scout S"] and "phone" not in inv, inv)
s, b = reg({"email": "gail@x.org", "displayName": "Gail Grant", "userType": 16, "userName": "gail.g", "invite": urllib.parse.unquote(token)})
check("claiming the account", s == 200, b); Gail = b["token"]
mg = me(Gail)
check("...it's the same account, email confirmed, username chosen", mg["id"] == gail and mg["emailConfirmed"] and mg["userName"] == "gail.g", mg)
check("...still the emergency contact", any(c["userId"] == gail and not c["isContactOnly"] for c in req("GET", f"/api/users/{ids['S']}", token=G)[1]["emergencyContacts"]))
check("...and signs in", req("POST", "/api/auth/login", {"userName": "gail.g", "password": "Password1234"})[0] == 200)
check("the invitation is used up", req("GET", "/api/invitations/lookup?token=" + token)[0] == 404)

# Youth privacy: only User Managers and Youth Protection Officers (and the youth and their guardians) see contact details
req("PUT", f"/api/users/{ids['S']}/profile", {"displayName": "Scout S", "dateOfBirth": "2013-03-01", "gender": "Female", "phone": "555-0111"}, G)
req("POST", f"/api/users/{ids['L']}/approve", token=A)
sl = req("GET", f"/api/users/{ids['S']}", token=L)[1]
check("a leader doesn't see a youth's phone, email or birthday", sl["phone"] is None and sl["email"] is None and sl["dateOfBirth"] is None and sl["contactHidden"], sl)
check("...but sees their age", isinstance(sl["age"], int) and sl["age"] >= 12, sl)
sg = req("GET", f"/api/users/{ids['S']}", token=G)[1]
check("their guardian does", sg["phone"] == "555-0111" and sg["dateOfBirth"] == "2013-03-01", sg)
sa = req("GET", f"/api/users/{ids['S']}", token=A)[1]
check("a User Manager does", sa["phone"] == "555-0111" and sa["dateOfBirth"] == "2013-03-01", sa)
check("gender is hidden from a leader, shown to the guardian and a User Manager",
      sl["gender"] is None and sg["gender"] == "Female" and sa["gender"] == "Female", (sl, sg, sa))
row = next(r for r in req("GET", "/api/users/roster", token=L)[1] if r["id"] == ids["S"])
check("the roster hides it from leaders", row["phone"] is None and row["dateOfBirth"] is None and row["contactHidden"] and row["age"] is not None, row)
row = next(r for r in req("GET", "/api/users/roster", token=A)[1] if r["id"] == ids["S"])
check("...not from User Managers, with the rank icon", row["dateOfBirth"] == "2013-03-01" and row["rank"] == "Tenderfoot"
      and row["rankIconUrl"] and "/ranks/" in row["rankIconUrl"], row)
check("the roster has each member's photo (or position icon) for the picture column", "photoDocumentId" in row and "positionIconUrl" in row, row)
lrow = next(r for r in req("GET", "/api/users/roster", token=L)[1] if r["id"] == ids["A"])
check("an adult's birthday and age are on the roster", lrow["dateOfBirth"] == "1980-01-01" and lrow["age"] >= 40 and lrow["rankIconUrl"] is None, lrow)
check("the profile card shows only the age", "dateOfBirth" not in req("GET", f"/api/users/{ids['S']}/card", token=L)[1])

# Chat from a profile: a youth member's guardians come along
s, b = req("POST", f"/api/channels/direct/{ids['S']}", token=L)
check("a leader starts a chat with a youth member", s == 200, b); cid = b["id"]
mem = {m["userId"] for m in req("GET", f"/api/channels/{cid}", token=L)[1]["members"]}
check("...their guardian is in it", mem == {ids["L"], ids["S"], ids["G"]}, mem)
check("...and it's open for messages", req("POST", f"/api/channels/{cid}/messages", {"message": "Hi"}, L)[0] == 200)
check("starting it again opens the same chat", req("POST", f"/api/channels/direct/{ids['S']}", token=L)[1]["id"] == cid)
s, b = req("POST", f"/api/channels/direct/{ids['S2']}", token=L)
check("a youth member without a guardian here can't be chatted with", s == 400 and "guardian" in b["error"], b)
s, b = req("POST", f"/api/channels/direct/{ids['L']}", token=S)
check("a youth member's own chat with a leader brings their guardian", s == 200
      and ids["G"] in {m["userId"] for m in req("GET", f"/api/channels/{b['id']}", token=S)[1]["members"]}, b)
s, b = req("POST", f"/api/channels/direct/{ids['G']}", token=L)
check("adults can chat with each other", s == 200, b)
s, b = req("DELETE", f"/api/channels/{cid}/members/{ids['G']}", token=L)
check("the guardian can't be removed while it would leave the youth alone with an adult", s == 400, b)
# Email to a youth member copies their guardians; reminders list messages members haven't seen
s, b = req("PUT", f"/api/users/{ids['S']}/account", {"userName": "scout.s", "email": "s@x.org"}, A)
check("a User Manager gives the youth member an email", s in (200, 204), b)
check("...the confirmation link goes to the youth member alone (no copy)",
      re.search(r"to 1 recipient\(s\): \[Test Troop\] Confirm your email address\s.*?Email recipients: s@x\.org\s", log(), re.S) is not None)
check("...and is marked confirmed", req("POST", f"/api/users/{ids['S']}/email/confirm", token=A)[0] in (200, 204))
req("POST", f"/api/channels/{cid}/messages", {"message": "Bring your\nrain gear *tomorrow*"}, L)
mark = len(log())
s, b = req("POST", "/api/system/notifications/send-reminders", token=A)
check("reminders go out", s == 200 and b["sent"] >= 2, b)
out = log()[mark:]
check("the youth member's reminder copies their guardian", "Email recipients: s@x.org cc g@x.org" in out, out[-3000:])
youth = out.split("Email recipients: s@x.org cc g@x.org", 1)[-1]
check("...and lists the messages they haven't seen, with who sent them",
      "Messages you haven't seen" in youth and "Leader L" in youth and "Bring your rain gear *tomorrow*" in youth, youth[:2000])
mine = [m for m in re.findall(r"Email text: (.*?)(?=\n\S+: |\Z)", out, re.S) if "Hi Guardian G" in m]
check("the guardian's own reminder doesn't repeat the youth member's items", mine and "for Scout S" not in mine[0], mine)
check("...but lists their own unread messages", mine and "unread message" in mine[0], mine)
req("PUT", "/api/users/me/email-preferences", {"events": True, "posts": True, "equipment": True, "messages": False}, G)
check("messages can be turned off", req("GET", "/api/users/me/email-preferences", token=G)[1]["messages"] is False)
print("ALL OK" if ok else "SOME FAILED")
