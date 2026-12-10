# End-to-end permission checks against a FRESH, empty database (registers the first user).
# Usage: BASE_URL=http://localhost:5080 STORAGE_DIR=./data/storage python3 tests/api_rules_test.py
import json, urllib.parse, urllib.request, sys, os, glob, uuid, re, base64
B = os.environ.get("BASE_URL", "http://localhost:5080")
def req(method, path, body=None, token=None, files=None, raw=False, headers=None):
    headers = dict(headers or {})
    data = None
    if files:
        bnd = uuid.uuid4().hex; parts = []
        for k, v in files.items():
            if isinstance(v, tuple):
                parts.append(f'--{bnd}\r\nContent-Disposition: form-data; name="{k}"; filename="{v[0]}"\r\nContent-Type: {v[2]}\r\n\r\n'.encode() + v[1] + b'\r\n')
            else:
                parts.append(f'--{bnd}\r\nContent-Disposition: form-data; name="{k}"\r\n\r\n{v}\r\n'.encode())
        data = b''.join(parts) + f'--{bnd}--\r\n'.encode()
        headers['Content-Type'] = f'multipart/form-data; boundary={bnd}'
    elif body is not None:
        data = json.dumps(body).encode(); headers['Content-Type'] = 'application/json'
    if token: headers['Authorization'] = 'Bearer ' + token
    r = urllib.request.Request(B + path, data=data, method=method, headers=headers)
    try:
        with urllib.request.urlopen(r) as resp:
            b = resp.read(); return resp.status, (b if raw else (json.loads(b) if b else None))
    except urllib.error.HTTPError as e:
        b = e.read()
        try: return e.code, json.loads(b)
        except: return e.code, b
ok = True

def make_png(w, h, pixel):
    """A real RGBA PNG; pixel(x, y) gives (r, g, b, a)."""
    import zlib, struct
    raw = b"".join(b"\x00" + bytes(c for x in range(w) for c in pixel(x, y)) for y in range(h))
    chunk = lambda t, d: struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xffffffff)
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(raw)) + chunk(b"IEND", b""))
png_size = lambda b: (int.from_bytes(b[16:20], "big"), int.from_bytes(b[20:24], "big"), b[25])  # width, height, color type
# Site images are kept at the top of the storage location: icons/<list>/ and logo/ (documents are under yyyy/MM/).
SITE_DIR = re.compile(r"[\\/](icons[\\/](ranks|awards|positions|units|listitems)|logo)[\\/][^\\/]+$")
site_files = lambda: [f for f in glob.glob(os.environ.get("STORAGE_DIR", "./data/storage") + "/**/*", recursive=True)
                      if os.path.isfile(f) and SITE_DIR.search(f)]
def check(name, cond, extra=""):
    global ok
    print(("PASS " if cond else "FAIL ") + name, "" if cond else extra)
    ok = ok and cond

def reg(email, name, t, dob="1980-01-01", rank=None, gender="Female"):
    s, b = req("POST", "/api/auth/register", {"email": email, "password": "Password1234", "displayName": name, "userType": t, "dateOfBirth": dob, "rankId": rank, "gender": gender})
    assert s == 200, (s, b); return b["token"]

lk = req("GET", "/api/lookups")[1]
troop = lk["ranks"]
check("lookups limited to the unit type (troop by default)", lk["unitType"] == 1 and all(r["orgType"] == 1 for r in troop) and all(p["orgType"] == 1 for p in lk["positions"]))
check("award catalog is seeded", {"Eagle Scout", "Arrow of Light", "Order of the Arrow", "Recruiter"} <= {a["title"] for a in lk["awards"]})
check("swim classifications aren't unit-specific", [x["title"] for x in lk["swimClassifications"]] == ["Non-Swimmer", "Beginner", "Swimmer"], lk["swimClassifications"])
star = next(r for r in troop if r["title"] == "Star"); tender = next(r for r in troop if r["title"] == "Tenderfoot")
s, setup = req("GET", "/api/units/setup")
check("before the first account, anyone sees how the site is deployed", s == 200 and setup["mode"] == "single" and setup["database"] == "sqlite"
      and setup["publicUrl"] and setup["apiUrl"].endswith("/api") and setup["unit"]["unitType"] == 1
      and any(x["label"] == "Email + password" for x in setup["signIn"]) and any(x["label"] == "Provider" for x in setup["email"])
      and {"label": "Encryption at rest", "value": "AES-256-GCM"} in setup["storage"], setup)
check("...without secrets or account names", os.environ.get("STORAGE_ENCRYPTION_KEY", "IE1+py4G") not in json.dumps(setup)
      and not any(x["label"] in ("Sign-in", "Credentials") for x in setup["email"] + setup["storage"]), setup)
A = reg("a@x.org", "Leader A", 4)
s, b = req("POST", "/api/auth/reauth", {"password": "Password1234"}, A)
check("the unit's only System Manager can't delete their account", req("DELETE", "/api/users/me", token=A, headers={"X-Reauth": b.get("ticket", "")})[0] == 400)
check("...and not once the first account exists", req("GET", "/api/units/setup")[0] == 404)
br = req("GET", "/api/branding")[1]
check("a troop calls a member's ID its Scoutbook ID by default", br["memberIdLabel"] == "Scoutbook ID" and br["customMemberIdLabel"] is None
      and br["defaultMemberIdLabel"] == "Scoutbook ID", br)
s, b = req("PUT", "/api/branding/member-id-label", {"label": "  BSA Member ID "}, A)
check("a System Manager renames it", s == 200 and b["memberIdLabel"] == "BSA Member ID" and req("GET", "/api/branding")[1]["memberIdLabel"] == "BSA Member ID", b)
check("...within 40 characters", req("PUT", "/api/branding/member-id-label", {"label": "x" * 41}, A)[0] == 400)
check("...and blank goes back to the default", req("PUT", "/api/branding/member-id-label", {"label": ""}, A)[1]["memberIdLabel"] == "Scoutbook ID")
Bt = reg("b@x.org", "Leader B", 4)
check("only System Managers rename the member ID", req("PUT", "/api/branding/member-id-label", {"label": "X"}, Bt)[0] == 403)
C = reg("c@x.org", "MBC C", 8)
S = reg("s@x.org", "Scout S", 1, "2012-05-01", tender["id"])
G = reg("g@x.org", "Guardian G", 2, None)
D = reg("d@x.org", "Leader D", 4)
me = lambda t: req("GET", "/api/auth/me", token=t)[1]
check("first user has all roles", len(me(A)["roles"]) == 7 and "System Manager" in me(A)["roles"], me(A)["roles"])
s, b = req("POST", "/api/auth/register", {"email": "nog@x.org", "password": "Password1234", "displayName": "No Gender", "userType": 1, "dateOfBirth": "2012-01-01", "rankId": tender["id"]})
check("gender required for scouts", s == 400 and "Gender" in b["error"], b)
s, b = req("POST", "/api/auth/register", {"email": "nog@x.org", "password": "Password1234", "displayName": "No Gender", "userType": 4, "dateOfBirth": "1980-01-01"})
check("gender required for registered leaders", s == 400 and "Gender" in b["error"], b)
check("second user has no roles", len(me(Bt)["roles"]) == 0)
ids = {k: me(t)["id"] for k, t in dict(A=A, B=Bt, C=C, S=S, G=G, D=D).items()}

# Member types: Scout, Unit Adult, Unit Registered Leader, External Registered Leader, External Adult
X = reg("x@x.org", "External Adult X", 16)
check("External Adult can register", me(X)["userType"] == 16)
req("POST", f"/api/users/{me(X)['id']}/approve", token=A)

# Approval
check("first account is approved", me(A)["isApproved"] is True)
check("new account waits for approval", me(Bt)["isApproved"] is False)
s, b = req("GET", "/api/events", token=Bt)
check("pending member can't see member content", s == 403 and b.get("pendingApproval") is True, (s, b))
check("pending member sees public content", req("GET", "/api/public/events", token=Bt)[0] == 200 and req("GET", "/api/lookups", token=Bt)[0] == 200)
check("pending member sees own profile", req("GET", f"/api/users/{ids['B']}", token=Bt)[0] == 200)
check("pending member edits own profile", req("PUT", f"/api/users/{ids['B']}/profile", {"displayName": "Leader B", "dateOfBirth": "1980-01-01", "gender": "Male"}, Bt)[0] == 204)
check("pending member can't open others' profiles", req("GET", f"/api/users/{ids['A']}", token=Bt)[0] == 403)
check("pending member can't use messaging", req("GET", "/api/channels", token=Bt)[0] == 403)
check("pending members aren't in pickers", ids["B"] not in [u["id"] for u in req("GET", "/api/users/directory", token=A)[1]])
check("UM sees the approval queue", {ids[k] for k in "BCSGD"} <= {u["id"] for u in req("GET", "/api/users/pending-approval", token=A)[1]})
check("non-UM can't approve", req("POST", f"/api/users/{ids['C']}/approve", token=Bt)[0] == 403)
for k in "BCSGD":
    req("POST", f"/api/users/{ids[k]}/approve", token=A)
check("UM approves", me(Bt)["isApproved"] is True and req("GET", "/api/events", token=Bt)[0] == 200)
check("approval queue empty", req("GET", "/api/users/pending-approval", token=A)[1] == [])

s, _ = req("POST", f"/api/users/{ids['S']}/relationships", {"relatedUserId": ids['G'], "type": 1}, Bt)
check("non-UM can't link guardian", s == 403)
s, b = req("POST", f"/api/users/{ids['S']}/relationships", {"relatedUserId": ids['G'], "type": 1}, A)
check("the first confirmed guardian becomes the scout's primary contact", req("GET", f"/api/users/{ids['S']}", token=A)[1]["primaryContactUserId"] == ids["G"])
check("a User Manager's guardian link counts straight away", s == 200 and b["pending"] is False
      and ids["S"] in [x["id"] for x in me(G)["scouts"]] and req("GET", "/api/users/relationship-requests", token=G)[1] == [], b)
s, b = req("POST", f"/api/users/{ids['S']}/relationships", {"relatedUserId": ids['C'], "type": 2}, S)
check("emergency contact request is pending", s == 200 and b["pending"] is True, b)
check("pending emergency contact isn't listed yet", req("GET", f"/api/users/{ids['S']}", token=S)[1]["emergencyContacts"] == [])
check("requester sees it waiting", [r["userId"] for r in req("GET", f"/api/users/{ids['S']}", token=S)[1]["pendingOutgoing"]] == [ids["C"]])
creqs = req("GET", "/api/users/relationship-requests", token=C)[1]
check("the named person sees the request", len(creqs) == 1 and creqs[0]["name"] == "Scout S" and creqs[0]["type"] == 2, creqs)
creq = creqs[0]
check("only the named person can answer", req("POST", f"/api/users/relationship-requests/{creq['id']}/confirm", token=S)[0] == 403)
s, b = req("POST", f"/api/users/{ids['S']}/relationships", {"relatedUserId": ids['D'], "type": 2}, S)
dreq = req("GET", "/api/users/relationship-requests", token=D)[1][0]
check("the named person confirms", req("POST", f"/api/users/relationship-requests/{dreq['id']}/confirm", token=D)[0] == 204)
s, b = req("POST", f"/api/users/{ids['B']}/relationships", {"relatedUserId": me(X)["id"], "type": 2}, A)
check("the first confirmed emergency contact becomes primary", req("GET", f"/api/users/{ids['B']}", token=A)[1]["primaryContactUserId"] == me(X)["id"])
check("a User Manager's emergency contact link counts straight away", s == 200 and b["pending"] is False
      and [c["name"] for c in req("GET", f"/api/users/{ids['B']}", token=A)[1]["emergencyContacts"]] == ["External Adult X"]
      and req("GET", "/api/users/relationship-requests", token=X)[1] == [], b)
ecf = req("GET", f"/api/users/{ids['D']}", token=D)[1]["emergencyContactFor"]
check("profile lists who you're an emergency contact for", [x["userId"] for x in ecf] == [ids["S"]], ecf)
check("contact can step down", req("DELETE", f"/api/users/{ids['S']}/relationships/{ecf[0]['id']}", token=D)[0] == 204
      and req("GET", f"/api/users/{ids['D']}", token=D)[1]["emergencyContactFor"] == [])
# Primary emergency contact (one of the member's guardians or emergency contacts)
check("only the member, their guardian or a User Manager sets the primary contact",
      req("PUT", f"/api/users/{ids['S']}/primary-contact", {"userId": ids['G']}, Bt)[0] == 403)
check("primary contact must be a guardian or emergency contact", req("PUT", f"/api/users/{ids['S']}/primary-contact", {"userId": ids['C']}, G)[0] == 400)
check("a guardian sets their scout's primary contact", req("PUT", f"/api/users/{ids['S']}/primary-contact", {"userId": ids['G']}, G)[0] == 204
      and req("GET", f"/api/users/{ids['S']}", token=S)[1]["primaryContactUserId"] == ids["G"])
check("a guardian updates their scout's profile", req("PUT", f"/api/users/{ids['S']}/profile",
      {"displayName": "Scout S", "dateOfBirth": "2012-05-01", "gender": "Female", "phone": "555-0101"}, G)[0] == 204
      and req("GET", f"/api/users/{ids['S']}", token=G)[1]["phone"] == "555-0101")
sm_pos = next(x for x in lk["positions"] if x["title"] == "Scoutmaster")
req("PUT", f"/api/users/{ids['D']}/positions", [sm_pos["id"]], A)
card = req("GET", f"/api/users/{ids['D']}/card", token=S)
check("any member can view a profile card", card[0] == 200 and set(card[1]) == {"id", "displayName", "photoDocumentId", "isYouth", "age", "positionIconUrl", "rank", "rankIconUrl", "unit", "unitIconUrl", "positions", "awards", "memberRecord", "ypt"}, card)
check("profile card has no private details", "email" not in card[1] and "phone" not in card[1])
eagle = next(a["id"] for a in lk["awards"] if a["title"] == "Eagle Scout")
check("non-UM can't give awards", req("POST", f"/api/users/{ids['D']}/awards", {"awardId": eagle}, S)[0] == 403)
s, b = req("POST", f"/api/users/{ids['D']}/awards", {"awardId": eagle, "dateEarned": "1998-06-01", "notes": "Troop 7"}, A)
check("UM gives an adult an award", s == 200, b)
check("awards on the profile and card", req("GET", f"/api/users/{ids['D']}", token=A)[1]["awards"][0]["title"] == "Eagle Scout"
      and req("GET", f"/api/users/{ids['D']}/card", token=S)[1]["awards"][0]["title"] == "Eagle Scout")
check("UM removes an award", req("DELETE", f"/api/users/{ids['D']}/awards/{b['id']}", token=A)[0] == 204
      and req("GET", f"/api/users/{ids['D']}", token=A)[1]["awards"] == [])
s, b = req("POST", "/api/lookups/awards", {"title": "Mile Swim"}, A)
check("UM adds an award to the catalog", s == 200 and any(a["title"] == "Mile Swim" for a in req("GET", "/api/lookups")[1]["awards"]))
check("UM removes it from the catalog", req("DELETE", f"/api/lookups/awards/{b['id']}", token=A)[0] == 204)
req("PUT", f"/api/users/{ids['D']}/admin", {"userType": 4, "rankId": star["id"], "isActive": True}, A)
check("rank only applies to scouts", req("GET", f"/api/users/{ids['D']}", token=A)[1]["rankId"] is None)
check("profile card lists positions", [x["title"] for x in card[1]["positions"]] == ["Scoutmaster"], card[1])
check("NYLT and OKPIK are default awards", {"NYLT", "OKPIK"} <= {a["title"] for a in lk["awards"]})
png_icon = bytes([0x89]) + b"PNG\r\n\x1a\n" + bytes(40)
icon_file = {"file": ("patch.png", png_icon, "image/png")}
# Rank buttons: remove all, add the official ranks with emblems
check("only User Managers remove ranks", req("DELETE", "/api/lookups/ranks", token=G)[0] == 403)
s, b = req("POST", "/api/lookups/ranks/defaults?set=scouts", token=A)
rk = req("GET", "/api/lookups")[1]["ranks"]
check("a new unit starts with the Scouts BSA ranks and their emblems (adding again changes nothing)", s == 200 and b["added"] == 0 and b["restored"] == 0
      and [r["title"] for r in rk if r["title"] != "No Rank"] == ["Scout", "Tenderfoot", "Second Class", "First Class", "Star", "Life", "Eagle"]
      and all(r["iconUrl"] for r in rk if r["title"] != "No Rank"), (b, rk))
check("the emblems are stored as PNGs with the white background removed",
      png_size(req("GET", next(r for r in rk if r["title"] == "Eagle")["iconUrl"], raw=True)[1])[2] == 6)
s, b = req("POST", "/api/lookups/ranks/defaults?set=cub", token=A)
check("a troop can't add Cub Scout ranks", s == 400 and "packs" in b["error"], b)
s, b = req("DELETE", "/api/lookups/ranks", token=A)
check("remove all ranks", s == 200 and b["removed"] == 8 and req("GET", "/api/lookups")[1]["ranks"] == [], b)
check("a scout's rank is hidden while ranks are removed", req("GET", f"/api/users/{ids['S']}", token=A)[1]["rank"] is None)
s, b = req("POST", "/api/lookups/ranks/defaults?set=scouts", token=A)
check("adding them again restores the same ranks, keeping their emblems", s == 200 and b["restored"] == 7 and b["added"] == 0 and b["icons"] == 0, b)
check("...and the scout's rank comes back", req("GET", f"/api/users/{ids['S']}", token=A)[1]["rank"] == "Tenderfoot")
check("unknown rank set rejected", req("POST", "/api/lookups/ranks/defaults?set=nope", token=A)[0] == 400)
check("only User Managers add official positions", req("POST", "/api/lookups/positions/defaults?set=scouts", token=G)[0] == 403)
s, b = req("POST", "/api/lookups/positions/defaults?set=scouts", token=A)
pl = {x["title"]: x for x in req("GET", "/api/lookups")[1]["positions"]}
scouts_bsa = ["Senior Patrol Leader", "Troop Guide", "Den Chief", "Junior Assistant Scoutmaster", "Webmaster", "Order of the Arrow Unit Representative",
              "Scoutmaster", "Chaplain", "Order of the Arrow Unit Adviser", "Chartered Organization Representative"]
check("a new unit starts with the Scouts BSA positions for youth and adults, with emblems", s == 200 and b["added"] == 0
      and all(t in pl and pl[t]["iconUrl"] for t in scouts_bsa) and pl["Webmaster"]["userType"] == 1 and pl["Chaplain"]["userType"] == 4, (b, sorted(pl)))
s, b = req("POST", "/api/lookups/positions/defaults?set=cub", token=A)
check("a troop can't add Cub Scout positions", s == 400 and "packs" in b["error"], b)
s, b = req("DELETE", "/api/lookups/positions", token=A)
check("remove all positions", s == 200 and b["removed"] == 24 and req("GET", "/api/lookups")[1]["positions"] == [], b)
s, b = req("POST", "/api/lookups/positions/defaults?set=scouts", token=A)
check("adding them again restores them", s == 200 and b["restored"] == 24 and b["added"] == 0, b)
check("only User Managers remove awards", req("DELETE", "/api/lookups/awards", token=G)[0] == 403)
s, b = req("DELETE", "/api/lookups/awards", token=A)
check("remove all awards", s == 200 and b["removed"] == 50 and req("GET", "/api/lookups")[1]["awards"] == [], b)
s, b = req("POST", "/api/lookups/awards/defaults", token=A)
aw = {x["title"]: x for x in req("GET", "/api/lookups")[1]["awards"]}
check("add the common awards with emblems (a new unit has them all; OKPIK has no emblem)", s == 200 and b["restored"] == 50 and b["added"] == 0 and len(aw) == 50
      and all(a["iconUrl"] for t, a in aw.items() if t != "OKPIK") and "50-Miler Award" in aw and "Firem'n Chit" in aw and "Military Service Award" in aw and "Scouter's Key" in aw and aw["Silver Buffalo"]["iconUrl"] and aw["Whitney M. Young Jr. Service Award"]["iconUrl"] and aw["Arrow of Light (Youth)"]["iconUrl"], (b, sorted(aw)))
white_bg = make_png(64, 64, lambda x, y: (200, 30, 30, 255) if 20 <= x < 44 and 20 <= y < 44 else (255, 255, 255, 255))
wid = next(r["id"] for r in req("GET", "/api/lookups")[1]["ranks"] if r["title"] == "Star")
s, b = req("PUT", f"/api/lookups/ranks/{wid}/icon", token=A, files={"file": ("w.png", white_bg, "image/png")})
w, h, ct = png_size(req("GET", b["iconUrl"], raw=True)[1]) if s == 200 else (0, 0, 0)
check("an uploaded icon's white background is removed and the margin trimmed", s == 200 and ct == 6 and w < 40 and h < 40, (s, w, h, ct))
check("non-UM can't set icons", req("PUT", f"/api/lookups/positions/{sm_pos['id']}/icon", token=S, files=icon_file)[0] == 403)
check("icons must be images", req("PUT", f"/api/lookups/positions/{sm_pos['id']}/icon", token=A, files={"file": ("x.png", b"not an image", "image/png")})[0] == 400)
for kind, item in [("positions", sm_pos["id"]), ("ranks", tender["id"]), ("awards", eagle)]:
    s, b = req("PUT", f"/api/lookups/{kind}/{item}/icon", token=A, files=icon_file)
    check(f"UM sets a {kind[:-1]} icon, served publicly", s == 200 and req("GET", b["iconUrl"], raw=True) == (200, png_icon), b)
# Position order (highest first) and the position icon in place of a missing photo
pl = req("GET", "/api/lookups")[1]["positions"]
check("positions come in their order, unit leaders first", pl[0]["title"] == "Scoutmaster" and [p["ordinal"] for p in pl] == sorted(p["ordinal"] for p in pl), [p["title"] for p in pl[:4]])
order = [p["id"] for p in pl]
check("only User Managers reorder positions", req("PUT", "/api/lookups/positions/order", order[::-1], G)[0] == 403)
check("a reorder must list every position once", req("PUT", "/api/lookups/positions/order", order[1:], A)[0] == 400
      and req("PUT", "/api/lookups/positions/order", order[:-1] + [order[0]], A)[0] == 400)
check("User Managers reorder positions", req("PUT", "/api/lookups/positions/order", order[::-1], A)[0] == 204
      and [p["id"] for p in req("GET", "/api/lookups")[1]["positions"]] == order[::-1])
req("PUT", "/api/lookups/positions/order", order, A)
sm_icon = next(p["iconUrl"] for p in req("GET", "/api/lookups")[1]["positions"] if p["id"] == sm_pos["id"])
asm = next(p for p in pl if p["title"] == "Assistant Scoutmaster")
req("PUT", f"/api/users/{ids['D']}/positions", [sm_pos["id"], asm["id"]], A)
check("a member without a photo shows their highest position's icon", req("GET", f"/api/users/{ids['D']}/card", token=S)[1]["positionIconUrl"] == sm_icon
      and me(D)["positionIconUrl"] == sm_icon and req("GET", f"/api/users/{ids['D']}", token=A)[1]["positionIconUrl"] == sm_icon)
req("PUT", "/api/lookups/positions/order", [asm["id"]] + [i for i in order if i != asm["id"]], A)
mu = req("GET", "/api/auth/my-units", token=A)[1]
check("my units give the current unit with its icon colors", mu["current"]["slug"] and set(mu["current"]["look"]) == {"logoUrl", "headerBackground", "headerText"}
      and mu["others"] == [], mu)
check("...which follows the positions' order", req("GET", f"/api/users/{ids['D']}/card", token=S)[1]["positionIconUrl"] == asm["iconUrl"] != sm_icon)
req("PUT", "/api/lookups/positions/order", order, A)
req("PUT", f"/api/users/{ids['D']}/positions", [sm_pos["id"]], A)
unit_id = req("POST", "/api/lookups/units", {"name": "Owl Patrol"}, A)[1]["id"]
s, b = req("PUT", f"/api/lookups/units/{unit_id}/icon", token=A, files=icon_file)
check("icons are kept in the storage location", sum(1 for f in site_files() if open(f, "rb").read() == png_icon) >= 3, site_files())
check("UM sets a patrol icon", s == 200 and any(u["iconUrl"] for u in req("GET", "/api/lookups")[1]["units"] if u["id"] == unit_id), b)
card2 = req("GET", f"/api/users/{ids['D']}/card", token=S)[1]
check("profile card shows position icon", card2["positions"][0]["iconUrl"], card2)
check("member page shows rank icon", req("GET", f"/api/users/{ids['S']}", token=A)[1]["rankIconUrl"])
check("UM removes an icon", req("DELETE", f"/api/lookups/ranks/{tender['id']}/icon", token=A)[0] == 204
      and req("GET", f"/api/users/{ids['S']}", token=A)[1]["rankIconUrl"] is None)
# Refresh unit type defaults: matching items get the file's details and emblems; the unit's own are left alone
check("only User Managers refresh the unit type defaults", req("POST", "/api/lookups/refresh-defaults", token=G)[0] == 403)
own_rank = req("POST", "/api/lookups/ranks", {"title": "Dragon"}, A)[1]["id"]
req("PUT", f"/api/lookups/ranks/{own_rank}/icon", token=A, files=icon_file)
before = {r["title"]: r["iconUrl"] for r in req("GET", "/api/lookups")[1]["ranks"]}
pos_before = {p["id"]: p["iconUrl"] for p in req("GET", "/api/lookups")[1]["positions"]}
s, b = req("POST", "/api/lookups/refresh-defaults", token=A)
L2 = req("GET", "/api/lookups")[1]
after = {r["title"]: r["iconUrl"] for r in L2["ranks"]}
pos_after = {p["id"]: p["iconUrl"] for p in L2["positions"]}
check("refreshing replaces the emblems of matching ranks, positions and awards (uploaded or removed)", s == 200 and b["icons"] == 4
      and b["ranks"] == 2 and b["positions"] == 1 and b["awards"] >= 1 and after["Star"] != before["Star"] and after["Tenderfoot"]
      and pos_after[sm_pos["id"]] != pos_before[sm_pos["id"]]
      and req("GET", after["Star"], raw=True)[1] != req("GET", before["Dragon"], raw=True)[1], (b, before, after))
check("...leaves the unit's own items as they are", after["Dragon"] == before["Dragon"] and req("GET", after["Dragon"], raw=True)[1] == png_icon)
check("...and a second refresh finds nothing to change", req("POST", "/api/lookups/refresh-defaults", token=A)[1]
      == {"ranks": 0, "positions": 0, "awards": 0, "healthForms": 0, "eventPositions": 0, "icons": 0})
req("DELETE", f"/api/lookups/ranks/{own_rank}", token=A)
check("full profile still restricted", req("GET", f"/api/users/{ids['D']}", token=S)[0] == 403)
check("contact declines", req("POST", f"/api/users/relationship-requests/{creq['id']}/decline", token=C)[0] == 204
      and req("GET", f"/api/users/{ids['S']}", token=S)[1]["emergencyContacts"] == [] and req("GET", "/api/users/relationship-requests", token=C)[1] == [])
prof = lambda uid, t: req("GET", f"/api/users/{uid}", token=t)[1]
base = {"displayName": "Scout S", "dateOfBirth": "2012-05-01", "gender": "Female"}
check("allergies are optional", req("PUT", f"/api/users/{ids['S']}/profile", base, G)[0] == 204 and prof(ids['S'], S)["allergies"] is None)
s, b = req("POST", "/api/auth/register", {"email": "said@x.org", "password": "Password1234", "displayName": "Has ID", "userType": 2, "scoutAccountId": " 123456789 "})
check("Scout Account ID is optional at registration and stored", s == 200 and req("GET", f"/api/users/{me(b['token'])['id']}", token=b["token"])[1]["scoutAccountId"] == "123456789", b)
# Allergies: only the member and Health Officers (and an event's Health Officer) see or change them. Address: only the
# member and User Managers. Others' saves leave both as they are.
check("a member records their own allergies and address", req("PUT", f"/api/users/{ids['S']}/profile", {**base, "allergies": "Peanuts (EpiPen)", "address": "1 Elm St"}, S)[0] == 204)
check("allergies on the profile", prof(ids['S'], S)["allergies"] == "Peanuts (EpiPen)" and prof(ids['S'], S)["address"] == "1 Elm St")
check("a guardian's profile save keeps them (they can't see either)", req("PUT", f"/api/users/{ids['S']}/profile", {**base, "allergies": "", "address": ""}, G)[0] == 204
      and (lambda u: u["allergies"] is None and u["allergiesHidden"] and u["address"] is None and u["addressHidden"])(prof(ids['S'], G))
      and prof(ids['S'], S)["allergies"] == "Peanuts (EpiPen)" and prof(ids['S'], S)["address"] == "1 Elm St")
check("leaders don't see allergies or addresses", (lambda u: u["allergies"] is None and u["address"] is None)(prof(ids['S'], Bt)))
check("a Health Officer sees allergies; a User Manager sees the address", (lambda u: u["allergies"] == "Peanuts (EpiPen)" and u["address"] == "1 Elm St")(prof(ids['S'], A)))

pdf = b"%PDF-1.4 secret health info"
HF = {h["shortTitle"]: h["id"] for h in req("GET", "/api/lookups")[1]["healthFormTypes"]}
check("a troop starts with the Annual Health and Medical Record A/B and A/B/C", {"A/B", "A/B/C"} <= set(HF), HF)
check("a health form needs its type", req("POST", f"/api/users/{ids['S']}/health-document", token=G,
      files={"file": ("health.pdf", pdf, "application/pdf"), "completedOn": "2026-01-15", "storageAuthorized": "true"})[0] == 400)
check("a health form needs the uploader's authorization to store it", req("POST", f"/api/users/{ids['S']}/health-document", token=G,
      files={"file": ("health.pdf", pdf, "application/pdf"), "completedOn": "2026-01-15", "typeId": str(HF["A/B/C"])})[0] == 400)
s, b = req("POST", f"/api/users/{ids['S']}/health-document", token=G, files={"file": ("health.pdf", pdf, "application/pdf"), "completedOn": "2026-01-15", "typeId": str(HF["A/B/C"]), "storageAuthorized": "true"})
check("guardian uploads scout health form", s == 200, b)
files = [f for f in glob.glob(os.environ.get("STORAGE_DIR", "./data/storage") + "/**/*", recursive=True) if os.path.isfile(f)]
check("health form encrypted at rest", all(b"secret health" not in open(f, "rb").read() for f in files) and len(files) > 0)
root = os.path.abspath(os.environ.get("STORAGE_DIR", "./data/storage"))
# (config/ holds the site's unit type files, shared by every unit.)
check("files are in the unit's folder (its organization id)", all(os.path.relpath(f, root).split(os.sep)[0] in ("1", "config") for f in files)
      and any(os.path.relpath(f, root).split(os.sep)[0] == "1" for f in files), [os.path.relpath(f, root) for f in files][:5])
check("unit type files are written to storage on first start, unencrypted", any(os.path.relpath(f, root).replace(os.sep, "/") == "config/unit-types/active/troop.json"
      and b'"key": "troop"' in open(f, "rb").read() for f in files) and any("config/unit-types/templates/district.json" in f.replace(os.sep, "/") for f in files))
rel = {os.path.relpath(f, root).replace(os.sep, "/") for f in files}
check("the emblems and list files that come with ScoutPages are copied beside the unit types",
      {"config/unit-types/active/icons/troop_eagle.jpg", "config/unit-types/active/icons/merit-badge_camping.png",
       "config/unit-types/active/lists/merit-badges.csv", "config/unit-types/active/lists/t-shirt-sizes.csv"} <= rel)
types = {t["key"]: t for t in req("GET", "/api/units/types")[1]}
check("each unit type names its lists", types["troop"]["lists"] == ["T-shirt sizes", "Merit badges"] and types["pack"]["lists"] == ["T-shirt sizes"], types.get("pack"))
def confirm(token, password="Password1234"):
    """Confirms identity (re-login) and returns the X-Reauth header for opening health forms."""
    s, b = req("POST", "/api/auth/reauth", {"password": password}, token)
    return {"X-Reauth": b["ticket"]} if s == 200 and b.get("ticket") else {}
s2, b2 = req("GET", f"/api/users/{ids['S']}/health-document", token=G)
check("opening a health form needs the identity confirmed", s2 == 403 and b2.get("reauthRequired"), b2)
check("a wrong password doesn't confirm it (and doesn't sign out)", req("POST", "/api/auth/reauth", {"password": "nope"}, G)[0] == 400)
check("a forged confirmation is refused", req("GET", f"/api/users/{ids['S']}/health-document", token=G, headers={"X-Reauth": "forged"})[0] == 403)
check("someone else's confirmation is refused", req("GET", f"/api/users/{ids['S']}/health-document", token=G, headers=confirm(A))[0] == 403)
check("guardian can download", req("GET", f"/api/users/{ids['S']}/health-document", token=G, raw=True, headers=confirm(G)) == (200, pdf))
check("scout (owner) can download", req("GET", f"/api/users/{ids['S']}/health-document", token=S, raw=True, headers=confirm(S))[0] == 200)
# Wrong passwords sent at the same time are each refused cleanly (no 500, no error details) and all counted.
from concurrent.futures import ThreadPoolExecutor as _Pool
with _Pool(4) as _p:
    _par = list(_p.map(lambda _: req("POST", "/api/auth/reauth", {"password": "nope"}, G), range(4)))
check("parallel wrong confirmations: all refused cleanly", all(r[0] == 400 for r in _par), _par)
check("...and no error details leak", not any("Exception" in json.dumps(r[1]) for r in _par), _par)
check("a right password afterwards still works (and the count starts over)", bool(confirm(G)))
check("other leader denied", req("GET", f"/api/users/{ids['S']}/health-document", token=Bt)[0] == 403 and not req("GET", f"/api/users/{ids['S']}/health-document", token=Bt)[1].get("reauthRequired"))
check("HO role can download", req("GET", f"/api/users/{ids['S']}/health-document", token=A, raw=True, headers=confirm(A))[0] == 200)
s, hd = req("PUT", f"/api/users/{ids['S']}/health-date", {"completedOn": "2026-03-01", "typeId": HF["A/B"]}, G)
check("a guardian saves the form type and date completed without a file", s == 200 and hd["healthDocumentDate"] == "2026-03-01"
      and (lambda u: u["healthDocumentDate"] == "2026-03-01" and u["healthFormTypeId"] == HF["A/B"] and u["healthFormType"] == "A/B")(req("GET", f"/api/users/{ids['S']}", token=G)[1]), hd)
check("...not someone else", req("PUT", f"/api/users/{ids['S']}/health-date", {"completedOn": "2026-03-01"}, Bt)[0] == 403)
check("...and not a future date", req("PUT", f"/api/users/{ids['S']}/health-date", {"completedOn": "2099-01-01"}, G)[0] == 400)
s, al = req("PUT", f"/api/users/{ids['S']}/allergies", {"allergies": "  Peanuts (EpiPen)  "}, S)
check("a member saves their allergies on their own", s == 200 and al["allergies"] == "Peanuts (EpiPen)"
      and req("GET", f"/api/users/{ids['S']}", token=S)[1]["allergies"] == "Peanuts (EpiPen)", al)
check("...not their guardian or a leader", req("PUT", f"/api/users/{ids['S']}/allergies", {"allergies": "x"}, G)[0] == 403
      and req("PUT", f"/api/users/{ids['S']}/allergies", {"allergies": "x"}, Bt)[0] == 403)
check("...but a Health Officer can", req("PUT", f"/api/users/{ids['S']}/allergies", {"allergies": "Peanuts (EpiPen)"}, A)[0] == 200)
docid = b["documentId"]
check("generic doc endpoint also denies leader", req("GET", f"/api/documents/{docid}", token=Bt)[0] == 403)
check("anonymous denied", req("GET", f"/api/documents/{docid}")[0] in (401, 403))

# Events
ev = {"title": "Campout", "startDateTime": "2027-03-01T15:00:00Z", "endDateTime": "2027-03-03T15:00:00Z", "rsvpUserTypes": 5,
      "isPublic": False, "driversNeeded": True, "minRankId": tender["id"],
      "costs": [{"label": "Early", "amount": 40, "appliesUntil": "2027-12-31T00:00:00Z", "appliesToUserTypes": 0}, {"label": "Late", "amount": 55, "appliesToUserTypes": 0}],
      "questions": [{"text": "T-shirt", "type": 2, "isRequired": True, "yesCost": 0, "choiceCount": 0, "options": [{"text": "S", "additionalCost": 0}, {"text": "XXL", "additionalCost": 3}]},
                    {"text": "250th badge", "type": 1, "isRequired": False, "yesCost": 5, "choiceCount": 0},
                    {"text": "Merit badges", "type": 4, "isRequired": False, "yesCost": 0, "choiceCount": 2, "options": [{"text": "Swimming", "additionalCost": 10}, {"text": "Cooking", "additionalCost": 0}, {"text": "Camping", "additionalCost": 0}]}]}
check("non-EM can't create event", req("POST", "/api/events", ev, Bt)[0] == 403)
s, b = req("POST", "/api/events", ev, A); eid = b["id"]
d = req("GET", f"/api/events/{eid}", token=G)[1]
qs = d["questions"]; shirt, badge, mb = qs
xxl = shirt["options"][1]["id"]
ans = [{"questionId": shirt["id"], "optionIds": [xxl]}, {"questionId": badge["id"], "boolValue": True}, {"questionId": mb["id"], "optionIds": [mb["options"][0]["id"], mb["options"][1]["id"]]}]
check("scout can't mark themselves going", req("POST", f"/api/events/{eid}/rsvp/{ids['S']}", {"status": 1, "answers": ans}, S)[0] == 403)
s, b = req("POST", f"/api/events/{eid}/rsvp/{ids['S']}", {"status": 3, "answers": ans}, S)
check("scout says want to go", s == 200 and b["status"] == 3, b)
check("scout's answer waits for a guardian", b["requiresGuardianConfirmation"] and b["guardianConfirmedAt"] is None)
gd = req("GET", f"/api/events/{eid}", token=G)[1]["people"]
check("guardian's event page lists them and their scout", [x["userId"] for x in gd] == [ids["G"], ids["S"]], [x["userId"] for x in gd])
check("other leader can't RSVP for scout", req("POST", f"/api/events/{eid}/rsvp/{ids['S']}", {"status": 2}, Bt)[0] == 403)
s, b = req("POST", f"/api/events/{eid}/rsvp/{ids['S']}", {"status": 1, "answers": []}, G)
check("required question enforced", s == 400, b)
s, b = req("POST", f"/api/events/{eid}/rsvp/{ids['S']}", {"status": 1, "answers": ans}, G)
check("guardian marks scout as going (confirmed)", s == 200 and b["status"] == 1 and b["guardianConfirmedAt"], b)
d = req("GET", f"/api/events/{eid}", token=S)[1]
p = d["people"][0]
check("cost = 40 + 3 + 5 + 10 = 58", float(p["cost"]) == 58.0, p["cost"])
s, b = req("POST", f"/api/events/{eid}/rsvp/{ids['S']}", {"status": 2, "answers": ans}, S)
check("scout can say no", s == 200 and b["status"] == 2, b)
s, b = req("POST", f"/api/events/{eid}/rsvp/{ids['S']}", {"status": 4, "answers": ans}, S)
check("scout can say interested", s == 200 and b["status"] == 4 and b["requiresGuardianConfirmation"], b)
check("interested doesn't count as attending", req("GET", f"/api/events/{eid}", token=S)[1]["people"][0]["cost"] == 0)
h = req("GET", f"/api/events/{eid}/rsvp/{ids['S']}/history", token=G)[1]
check("RSVP history kept (4 rows, 1 current)", len(h) == 4 and sum(1 for x in h if x["isCurrent"]) == 1, h)
req("POST", f"/api/events/{eid}/rsvp/{ids['S']}", {"status": 1, "answers": ans}, G)
gev = req("GET", f"/api/events/{eid}", token=G)[1]
check("no RSVP for member types the event doesn't ask for", {x["userId"]: x["forThisEvent"] for x in gev["people"]} == {ids["G"]: False, ids["S"]: True}, gev["people"])
check("the scout's RSVP defaults to their primary contact", next(x for x in gev["people"] if x["userId"] == ids["S"])["defaultEmergencyContactUserId"] == ids["G"])
check("a Unit Adult can't RSVP to an event for scouts and leaders", req("POST", f"/api/events/{eid}/rsvp/{ids['G']}", {"status": 1, "answers": []}, G)[0] == 400)
people = next(e for e in req("GET", "/api/events", token=G)[1] if e["id"] == eid)["people"]
check("events list offers RSVP for the people the event asks for", [x["userId"] for x in people] == [ids["S"]] and people[0]["status"] == 1, people)
check("quick status: scout can't mark themselves Yes", req("PUT", f"/api/events/{eid}/rsvp/{ids['S']}/status", {"status": 1}, S)[0] == 403)
s, b = req("PUT", f"/api/events/{eid}/rsvp/{ids['S']}/status", {"status": 4}, S)
check("quick status keeps the answers", s == 200 and b["status"] == 4 and len(b["answers"]) == 3, b)
s, b = req("PUT", f"/api/events/{eid}/rsvp/{ids['S']}/status", {"status": 1}, G)
check("quick Yes with the kept answers works", s == 200 and b["status"] == 1 and b["guardianConfirmedAt"], b)
# Ineligible scout: raise min rank
ev2 = dict(ev); ev2["minRankId"] = star["id"]
check("event update ok", req("PUT", f"/api/events/{eid}", ev2, A)[0] == 204)
check("min rank enforced", req("POST", f"/api/events/{eid}/rsvp/{ids['S']}", {"status": 1, "answers": ans}, G)[0] == 400)
check("event update 2 ok", req("PUT", f"/api/events/{eid}", ev, A)[0] == 204)
d2 = req("GET", f"/api/events/{eid}", token=A)[1]
check("questions replaced, not duplicated", len(d2["questions"]) == 3, len(d2["questions"]))
shirt, badge, mb = d2["questions"]; xxl = shirt["options"][1]["id"]
# Positions
EP = {p["title"]: p for p in req("GET", "/api/lookups")[1]["eventPositions"]}
check("a new troop has its unit type's event positions", set(EP) == {"Event Master", "Health Officer", "Senior Patrol Leader", "Assistant Senior Patrol Leader",
      "Patrol Leader", "Assistant Patrol Leader", "Quartermaster", "Grubmaster"}, sorted(EP))
check("Event Master and Health Officer are fixed and listed first; the others can be renamed or removed",
      [p["title"] for p in req("GET", "/api/lookups")[1]["eventPositions"]][:2] == ["Event Master", "Health Officer"]
      and EP["Event Master"]["fixed"] and not EP["Event Master"]["canRemove"] and not EP["Health Officer"]["canRemove"]
      and all(EP[t]["canRemove"] and not EP[t]["fixed"] for t in ["Quartermaster", "Patrol Leader", "Grubmaster"]), EP)
check("positions that give access at the event are marked", EP["Quartermaster"]["access"] and EP["Senior Patrol Leader"]["access"]
      and not EP["Grubmaster"]["access"] and not EP["Patrol Leader"]["access"], EP)
check("removing Event Master is refused", req("DELETE", f"/api/lookups/event-positions/{EP['Event Master']['id']}", token=A)[0] == 400)
check("renaming Health Officer is refused (the unit type names it)",
      req("PUT", f"/api/lookups/event-positions/{EP['Health Officer']['id']}", {"title": "Medic"}, A)[0] == 400)
EM, HO = EP["Event Master"]["id"], EP["Health Officer"]["id"]
req("POST", f"/api/events/{eid}/rsvp/{ids['B']}", {"status": 1, "answers": [{"questionId": shirt["id"], "optionIds": [xxl]}], "availableToDrive": True, "vehicleSeats": 4}, Bt)
check("positions only for attendees", req("POST", f"/api/events/{eid}/assignments", {"userId": ids['C'], "position": EM}, A)[0] == 400)
s, b = req("POST", f"/api/events/{eid}/rsvp/{ids['C']}", {"status": 1, "answers": [{"questionId": shirt["id"], "optionIds": [xxl]}]},A)  # an Event Manager signs the counselor up (skips the swim/age checks)
s, b = req("POST", f"/api/events/{eid}/assignments", {"userId": ids['C'], "position": EP["Grubmaster"]["id"]}, A)
check("event positions only for scouts and registered leaders (not an attending counselor)", s == 400 and "youth and registered leaders" in b["error"], b)
req("POST", f"/api/events/{eid}/rsvp/{ids['C']}", {"status": 2, "answers": []}, A)
check("unknown event position rejected", req("POST", f"/api/events/{eid}/assignments", {"userId": ids['B'], "position": 99999}, A)[0] == 400)
check("assign Event Master", req("POST", f"/api/events/{eid}/assignments", {"userId": ids['B'], "position": EM}, A)[0] == 204)
req("POST", f"/api/events/{eid}/rsvp/{ids['D']}", {"status": 1, "answers": [{"questionId": shirt["id"], "optionIds": [xxl]}]}, D)
check("only one Event Master", req("POST", f"/api/events/{eid}/assignments", {"userId": ids['D'], "position": EM}, A)[0] == 400)
ev_list = req("GET", "/api/events", token=Bt)[1]
check("events list shows your own response", next(e for e in req("GET", "/api/events", token=S)[1] if e["id"] == eid)["myStatus"] in (1, 2, 3, 4))
check("events list shows your position", any(p["isMe"] and p["position"] == EM and p["title"] == "Event Master" for e in ev_list if e["id"] == eid for p in e["positions"]), ev_list)
att = req("GET", f"/api/events/{eid}", token=G)[1]["attendees"]
check("event page lists attendees by unit with positions", {a["userId"] for a in att} >= {ids["S"], ids["B"], ids["D"]}
      and next(a for a in att if a["userId"] == ids["B"])["unit"] == "Adults"
      and [p["position"] for p in next(a for a in att if a["userId"] == ids["B"])["positions"]] == [EM], att)
s, r = req("GET", f"/api/events/{eid}/roster", token=Bt)
check("Event Master sees roster", s == 200, r)
check("Event Master can't download health", s == 200 and not r["canDownloadHealth"] and req("GET", f"/api/events/{eid}/health-forms", token=Bt)[0] == 403)
check("roster has health form type/date", any(x["healthFormDate"] for x in r["rows"]))
check("the Event Master's roster has no allergies", not r["seesAllergies"] and all(x["allergies"] is None for x in r["rows"]), r["rows"])
check("a Health Officer's roster shows them", (lambda h: h["seesAllergies"] and any(x["allergies"] == "Peanuts (EpiPen)" for x in h["rows"]))(req("GET", f"/api/events/{eid}/roster", token=A)[1]))
check("roster includes everyone's answers", [q["text"] for q in r["questions"]] == [q["text"] for q in d2["questions"]]
      and all(len(x["answers"]) == len(r["questions"]) for x in r["rows"]) and any(a for x in r["rows"] for a in x["answers"]), r)
s, rcsv = req("GET", f"/api/events/{eid}/roster?format=csv", token=Bt, raw=True)
check("roster download has a column per question", s == 200 and rcsv.decode("utf-8").splitlines()[0].endswith(
      ",".join('"' + q["text"] + '"' if "," in q["text"] else q["text"] for q in d2["questions"])), rcsv[:300])
check("...without an Allergies column for the Event Master", s == 200 and "Allergies" not in rcsv.decode("utf-8").splitlines()[0].split(","))
check("Event Master still blocked from health doc", req("GET", f"/api/users/{ids['S']}/health-document", token=Bt)[0] == 403)
req("POST", f"/api/events/{eid}/assignments", {"userId": ids['D'], "position": HO}, A)
check("roster lists position titles", any(x["positions"] == ["Health Officer"] for x in req("GET", f"/api/events/{eid}/roster", token=A)[1]["rows"]))
check("event Health Officer can download attendee form", req("GET", f"/api/users/{ids['S']}/health-document", token=D, raw=True, headers=confirm(D))[0] == 200)
check("event HO bundle needs the identity confirmed", req("GET", f"/api/events/{eid}/health-forms", token=D)[0] == 403)
check("event HO bundle", req("GET", f"/api/events/{eid}/health-forms", token=D, raw=True, headers=confirm(D))[0] == 200)
check("Health Officer role: any event's bundle", req("GET", f"/api/events/{eid}/health-forms", token=A, raw=True, headers=confirm(A))[0] == 200)
check("non-attending leader can't post event message", req("POST", f"/api/events/{eid}/messages", {"message": "hi", "expires": True}, A)[0] == 403)
check("attending leader posts event message", req("POST", f"/api/events/{eid}/messages", {"message": "Bus leaves 5pm", "expires": True}, Bt)[0] == 200)
opts = req("GET", f"/api/events/{eid}", token=S)[1]["people"][0]["contactOptions"]
check("RSVP contact choices are the scout's guardians/emergency contacts", [o["userId"] for o in opts] == [ids["G"]] and opts[0]["relation"] == "Guardian", opts)
ans2 = [{"questionId": shirt["id"], "optionIds": [xxl]}]
s, b = req("POST", f"/api/events/{eid}/rsvp/{ids['S']}", {"status": 1, "answers": ans2, "emergencyContactUserId": ids["D"]}, G)
check("RSVP rejects an unrelated emergency contact", s == 400, b)
s, b = req("POST", f"/api/events/{eid}/rsvp/{ids['S']}", {"status": 1, "answers": ans2, "emergencyContactUserId": ids["G"]}, G)
check("RSVP accepts a guardian as emergency contact", s == 200 and b["emergencyContactUserId"] == ids["G"], b)

# Channels
check("channel needs 2 adults", req("POST", "/api/channels", {"name": "x", "memberIds": [ids['S'], ids['A']]}, S)[0] == 400)
check("2 MBC-only not enough", req("POST", "/api/channels", {"name": "x", "memberIds": [ids['C']]}, S)[0] == 400)
s, b = req("POST", "/api/channels", {"name": "Patrol", "memberIds": [ids['S'], ids['B'], ids['C']]}, S)
check("RL + MBC channel ok", s == 200, b); cid = b["id"]
check("post message", req("POST", f"/api/channels/{cid}/messages", {"message": "hello"}, S)[0] == 200)
check("non-member can't read", req("GET", f"/api/channels/{cid}/messages", token=G)[0] == 403)
check("YPO can read without membership", req("GET", f"/api/channels/{cid}/messages", token=A)[0] == 200)
check("leader can't leave and break 2-deep", req("DELETE", f"/api/channels/{cid}/members/{ids['B']}", token=Bt)[0] == 400)
req("PUT", f"/api/users/{ids['B']}/admin", {"userType": 4, "isActive": False}, A)
c = req("GET", f"/api/channels/{cid}", token=S)[1]
check("channel disabled when leader deactivated", c["isDisabled"] is True, c)
check("posting blocked while disabled", req("POST", f"/api/channels/{cid}/messages", {"message": "x"}, S)[0] == 400)
check("deactivated user's token rejected", req("GET", "/api/auth/me", token=Bt)[0] == 401)
req("POST", f"/api/channels/{cid}/members", [ids['D']], S)
c = req("GET", f"/api/channels/{cid}", token=S)[1]
check("adding leader re-enables", c["isDisabled"] is False, c)
m = req("GET", f"/api/channels/{cid}/messages", token=D)[1]
check("new member sees full history", len(m) == 1)
unread = lambda t: req("GET", "/api/channels/unread", token=t)[1]["total"]
chan = lambda t: next(c for c in req("GET", "/api/channels", token=t)[1] if c["id"] == cid)
check("new member has the history as unread", unread(D) == 1 and chan(D)["unreadCount"] == 1, (unread(D), chan(D)))
check("mark read", req("POST", f"/api/channels/{cid}/read", token=D)[0] == 204 and unread(D) == 0 and chan(D)["lastReadAt"])
req("POST", f"/api/channels/{cid}/messages", {"message": "second"}, S)
check("new message is unread for others, not the sender", unread(D) == 1 and chan(S)["unreadCount"] == 0)
check("last seen shown to members", any(x["userId"] == ids["D"] and x["lastReadAt"] for x in req("GET", f"/api/channels/{cid}", token=S)[1]["members"]))
check("member favorites a channel", req("PUT", f"/api/channels/{cid}/favorite", {"favorite": True}, D)[0] == 204 and chan(D)["isFavorite"] and not chan(S)["isFavorite"])
check("non-member can't favorite", req("PUT", f"/api/channels/{cid}/favorite", {"favorite": True}, G)[0] == 403)
# Email a channel's members, or members chosen by name (A is a Youth Protection Officer and can send email).
em = lambda body, t: req("POST", "/api/email/preview", {"subject": "Hi", "body": "Hello", "copyMe": False, "userTypes": 0, **body}, t)
s, b = req("GET", "/api/email/channels", token=A)
check("senders list channels to email, with their members", s == 200 and any(c["id"] == cid and c["members"] == 3 for c in b), b)
s, b = em({"target": "channel", "channelId": cid}, A)
check("email to a channel reaches its active members", s == 200 and b["members"] == 3, b)
check("email to members chosen by name", (lambda r: r[0] == 200 and r[1]["members"] == 2)(em({"target": "people", "userIds": [ids['S'], ids['D'], ids['S']]}, A)))
check("choosing nobody is refused", em({"target": "people", "userIds": []}, A)[0] == 400 and em({"target": "channel"}, A)[0] == 400)
check("members who can't send email can't preview it", em({"target": "people", "userIds": [ids['D']]}, S)[0] == 403)
s, b = em({"target": "people", "userIds": [ids['D'], ids['S']]}, A)
check("email to chosen members names them (as kept under Sent)", s == 200 and b["audience"] == "Members: Leader D, Scout S", b)
check("...and to a channel names it", em({"target": "channel", "channelId": cid}, A)[1].get("audience") == "Channel: Patrol")
cw = next(r["id"] for r in req("GET", "/api/lookups")[1]["roles"] if r["title"] == "Content Writer")
req("PUT", f"/api/users/{ids['G']}/roles", [cw], A)
check("a sender only sees the channels they're in", cid not in [c["id"] for c in req("GET", "/api/email/channels", token=G)[1]])
check("...and can't email a channel they're not in", em({"target": "channel", "channelId": cid}, G)[0] == 400)
req("PUT", f"/api/users/{ids['G']}/roles", [], A)
req("POST", f"/api/channels/{cid}/members", [ids['G']], S)
check("any member can remove another member", req("DELETE", f"/api/channels/{cid}/members/{ids['G']}", token=S)[0] == 204)
check("removed member can't read the channel", req("GET", f"/api/channels/{cid}/messages", token=G)[0] == 403)
check("non-member can't remove members", req("DELETE", f"/api/channels/{cid}/members/{ids['S']}", token=G)[0] == 403)
s, b = req("POST", "/api/channels", {"name": "Short-lived", "memberIds": [ids['S'], ids['C'], ids['D']]}, S); dcid = b.get("id")
check("a channel to delete", s == 200, (s, b))
req("POST", f"/api/channels/{dcid}/messages", {"message": "unread for C"}, S)
check("whoever started a channel can delete it", req("GET", f"/api/channels/{dcid}", token=S)[1]["canDelete"] is True
      and req("GET", f"/api/channels/{dcid}", token=C)[1]["canDelete"] is False)
unread_before = req("GET", "/api/channels/unread", token=C)[1]["total"]
check("other members can't delete it", req("DELETE", f"/api/channels/{dcid}", token=C)[0] == 403)
check("the creator deletes the channel", req("DELETE", f"/api/channels/{dcid}", token=S)[0] == 204)
check("...it's gone from everyone's list, unread counts and view", all(c["id"] != dcid for c in req("GET", "/api/channels", token=C)[1])
      and req("GET", "/api/channels/unread", token=C)[1]["total"] == unread_before - 1
      and req("GET", f"/api/channels/{dcid}/messages", token=C)[0] == 403
      and all(c["id"] != dcid for c in req("GET", "/api/channels?all=true", token=A)[1]), unread_before)
check("...and it's in the activity log", any(l["action"] == "ChannelDeleted" and l["entityId"] == dcid for l in req("GET", "/api/audit?take=50", token=A)[1]["rows"]))
s, b = req("POST", "/api/lookups/event-positions", {"title": "Chaplain Aide"}, G)
check("only User/Event Managers add event positions", s == 403)
s, b = req("POST", "/api/lookups/event-positions", {"title": "Chaplain Aide"}, A)
check("add an event position", s == 200 and any(p["title"] == "Chaplain Aide" for p in req("GET", "/api/lookups")[1]["eventPositions"]), b)
check("no duplicate event positions", req("POST", "/api/lookups/event-positions", {"title": "Chaplain Aide"}, A)[0] == 400)
check("can't remove an event position that gives access", req("DELETE", f"/api/lookups/event-positions/{HO}", token=A)[0] == 400)
req("POST", f"/api/events/{eid}/assignments", {"userId": ids['S'], "position": b["id"]}, A)
check("remove an event position", req("DELETE", f"/api/lookups/event-positions/{b['id']}", token=A)[0] == 204
      and not any(p["title"] == "Chaplain Aide" for p in req("GET", "/api/lookups")[1]["eventPositions"]))
check("events that used a removed position still show it",
      any(a["title"] == "Chaplain Aide" for a in req("GET", f"/api/events/{eid}", token=A)[1]["assignments"]))
EP = {p["title"]: p for p in req("GET", "/api/lookups")[1]["eventPositions"]}
check("only User/Event Managers rename event positions", req("PUT", f"/api/lookups/event-positions/{EP['Quartermaster']['id']}", {"title": "Gear Guru"}, G)[0] == 403)
check("a rename can't take another position's title", req("PUT", f"/api/lookups/event-positions/{EP['Quartermaster']['id']}", {"title": "Grubmaster"}, A)[0] == 400)
check("rename a position that gives access", req("PUT", f"/api/lookups/event-positions/{EP['Quartermaster']['id']}", {"title": "Gear Guru"}, A)[0] == 204)
EP2 = {p["title"]: p for p in req("GET", "/api/lookups")[1]["eventPositions"]}
check("...it keeps its access", "Quartermaster" not in EP2 and EP2["Gear Guru"]["access"] and EP2["Gear Guru"]["id"] == EP["Quartermaster"]["id"], EP2)
check("remove a position from the unit type", req("DELETE", f"/api/lookups/event-positions/{EP['Grubmaster']['id']}", token=A)[0] == 204
      and "Grubmaster" not in {p["title"] for p in req("GET", "/api/lookups")[1]["eventPositions"]})
s, b = req("POST", "/api/lookups/event-positions/defaults", token=A)
EP2 = {p["title"]: p for p in req("GET", "/api/lookups")[1]["eventPositions"]}
check("adding the unit type's event positions brings back removed ones and leaves renamed ones", s == 200 and b["restored"] == 1 and b["added"] == 0
      and EP2["Grubmaster"]["id"] == EP["Grubmaster"]["id"] and "Gear Guru" in EP2 and "Quartermaster" not in EP2, (b, sorted(EP2)))
check("only User/Event Managers add the unit type's event positions", req("POST", "/api/lookups/event-positions/defaults", token=G)[0] == 403)
check("removal still keeps two adult leaders", req("DELETE", f"/api/channels/{cid}/members/{ids['C']}", token=S)[0] == 400)

# Documents
s, b = req("POST", "/api/documents", token=G, files={"file": ("flyer.pdf", b"%PDF-1.4 flyer", "application/pdf"), "documentType": "4", "visibility": "1"})
check("non-writer can't publish flyer", s == 403)
s, b = req("POST", "/api/documents", token=A, files={"file": ("flyer.pdf", b"%PDF-1.4 flyer v1", "application/pdf"), "documentType": "4", "visibility": "4"})
fid = b["id"]
pid = req("POST", "/api/posts", {"title": "Flyer", "description": "x", "audience": 0, "isPublic": False, "readRsvpRequired": True, "documentIds": [fid], "notify": False}, A)[1]["id"]
s, att = req("POST", "/api/documents", token=A, files={"file": ("trip.pdf", b"%PDF-1.4 trip", "application/pdf"), "title": "Trip info"})
pubid = req("POST", "/api/posts", {"title": "Public trip", "description": "x", "audience": 0, "isPublic": True, "readRsvpRequired": False, "documentIds": [att["id"]], "notify": False}, A)[1]["id"]
check("attachment uploaded while writing a public post becomes public", req("GET", f"/api/documents/{att['id']}", raw=True)[0] == 200
      and any(d["id"] == att["id"] for p in req("GET", "/api/public/posts")[1] if p["id"] == pubid for d in p["documents"]))
lib = lambda t: {d["documentType"] for d in req("GET", "/api/documents", token=t)[1]}
check("members see only forms and flyers in the library", lib(G) and all(x & 6 for x in lib(G)), lib(G))
check("Content Writers see every type", 1 in lib(A), lib(A))
jpg2 = bytes([0xFF, 0xD8, 0xFF, 0xE0]) + bytes(60)
s, fimg = req("POST", "/api/documents", token=A, files={"file": ("cover.jpg", jpg2, "image/jpeg"), "title": "Cover"})
fpost = {"title": "With focus", "description": "x", "audience": 0, "isPublic": True, "readRsvpRequired": False, "notify": False}
check("focus image must be attached", req("POST", "/api/posts", {**fpost, "documentIds": [], "focusDocumentId": fimg["id"]}, A)[0] == 400)
check("focus image must be an image", req("POST", "/api/posts", {**fpost, "documentIds": [att["id"]], "focusDocumentId": att["id"]}, A)[0] == 400)
s, b = req("POST", "/api/posts", {**fpost, "documentIds": [fimg["id"], att["id"]], "focusDocumentId": fimg["id"]}, A)
check("post saves a focus image", s == 200 and req("GET", f"/api/posts/{b['id']}", token=G)[1]["focusDocumentId"] == fimg["id"], b)
check("public post shows its public focus image", any(p.get("focusDocumentId") == fimg["id"] for p in req("GET", "/api/public/posts")[1]))
s, nimg = req("POST", f"/api/documents/{fimg['id']}/replace", token=A, files={"file": ("cover2.jpg", jpg2, "image/jpeg")})
check("replacing the image moves the focus", req("GET", f"/api/posts/{b['id']}", token=G)[1]["focusDocumentId"] == nimg["id"])
# Drafts
role_types = {r["title"]: r["userTypes"] for r in req("GET", "/api/lookups")[1]["roles"]}
check("role defaults", role_types == {"Content Writer": 31, "Event Manager": 4, "Health Officer": 4, "Quartermaster": 5,
      "System Manager": 4, "User Manager": 4, "Youth Protection Officer": 4}, role_types)
s, dp = req("POST", "/api/posts", {"title": "Draft post", "description": "x", "audience": 0, "isPublic": True, "readRsvpRequired": False,
                                    "documentIds": [], "notify": False, "isPublished": False}, A)
check("draft post hidden from members", s == 200 and req("GET", f"/api/posts/{dp['id']}", token=G)[0] == 404
      and not any(p["id"] == dp["id"] for p in req("GET", "/api/posts", token=G)[1])
      and not any(p["id"] == dp["id"] for p in req("GET", "/api/public/posts")[1]), dp)
check("draft post visible to its author, flagged", req("GET", f"/api/posts/{dp['id']}", token=A)[1]["isPublished"] is False)
check("publish the post", req("PUT", f"/api/posts/{dp['id']}", {"title": "Draft post", "description": "x", "audience": 0, "isPublic": True,
      "readRsvpRequired": False, "documentIds": [], "notify": False, "isPublished": True}, A)[0] == 204
      and req("GET", f"/api/posts/{dp['id']}", token=G)[0] == 200)
s, de = req("POST", "/api/events", {**ev, "title": "Draft event", "questions": [], "costs": [], "isPublished": False}, A)
check("draft event hidden from members", s == 200 and req("GET", f"/api/events/{de['id']}", token=S)[0] == 404
      and not any(e["id"] == de["id"] for e in req("GET", "/api/events", token=S)[1])
      and req("POST", f"/api/events/{de['id']}/rsvp/{ids['S']}", {"status": 3}, S)[0] == 404, de)
check("Event Manager sees the draft, flagged", next(e for e in req("GET", "/api/events", token=A)[1] if e["id"] == de["id"])["isPublished"] is False)
check("unpublish a post", req("PUT", f"/api/posts/{dp['id']}", {"title": "Draft post", "description": "x", "audience": 0, "isPublic": True,
      "readRsvpRequired": False, "documentIds": [], "notify": False, "isPublished": False}, A)[0] == 204
      and req("GET", f"/api/posts/{dp['id']}", token=G)[0] == 404 and req("GET", f"/api/posts/{dp['id']}", token=A)[1]["isPublished"] is False)
check("publish the event", req("PUT", f"/api/events/{de['id']}", {**ev, "title": "Draft event", "questions": [], "costs": [], "isPublished": True}, A)[0] == 204
      and req("GET", f"/api/events/{de['id']}", token=S)[0] == 200)
check("unpublish the event", req("PUT", f"/api/events/{de['id']}", {**ev, "title": "Draft event", "questions": [], "costs": [], "isPublished": False}, A)[0] == 204
      and req("GET", f"/api/events/{de['id']}", token=S)[0] == 404 and req("GET", f"/api/events/{de['id']}", token=A)[1]["isPublished"] is False)
check("guardian sees guardian-visible doc", req("GET", f"/api/documents/{fid}", token=G, raw=True)[0] == 200)
s, nb = req("POST", f"/api/documents/{fid}/replace", token=A, files={"file": ("flyer2.pdf", b"%PDF-1.4 flyer v2", "application/pdf")})
post = req("GET", f"/api/posts/{pid}", token=G)[1]
check("replace updates post reference", post["documents"][0]["id"] == nb["id"], post)
check("old version still retrievable (immutable)", req("GET", f"/api/documents/{fid}", token=A, raw=True)[1] == b"%PDF-1.4 flyer v1")

# Document types
up = lambda name, data, ctype="application/octet-stream": req("POST", "/api/documents", token=G, files={"file": (name, data, ctype)})
s, b = up("notes.docx", b"PK\x03\x04" + bytes(40), "application/octet-stream")
check("Word document accepted, type from the extension", s == 200 and b["extension"] == ".docx" and b["contentType"].endswith("wordprocessingml.document"), b)
check("program rejected", up("setup.exe", b"MZ" + bytes(40))[0] == 400)
check("renamed program rejected", up("budget.xlsx", b"MZ" + bytes(40))[0] == 400)
check("HTML rejected", up("page.html", b"<html><script>alert(1)</script></html>", "text/html")[0] == 400)
check("SVG rejected as a document", up("x.svg", b"<svg></svg>", "image/svg+xml")[0] == 400)
check("CSV accepted", up("roster.csv", b"name,rank\nA,Scout\n", "text/csv")[0] == 200)
jpg = bytes([0xFF, 0xD8, 0xFF, 0xE0]) + bytes(60)
s, img = up("camp.jpg", jpg, "image/jpeg")
check("image accepted with its type", s == 200 and img["contentType"] == "image/jpeg" and img["extension"] == ".jpg", img)
s, _ = req("GET", f"/api/documents/{img['id']}?inline=true", token=G, raw=True)
check("image can be shown inline", s == 200)
did = up("notes2.docx", b"PK\x03\x04" + bytes(40))[1]["id"]
r = urllib.request.Request(B + f"/api/documents/{did}?inline=true", headers={"Authorization": "Bearer " + G})
with urllib.request.urlopen(r) as resp:
    check("other types always download, even when inline is asked for", "attachment" in (resp.headers.get("Content-Disposition") or ""), resp.headers.get("Content-Disposition"))
check("profile photo must be an image", req("POST", f"/api/users/{ids['G']}/photo", token=G, files={"file": ("me.pdf", b"%PDF-1.4", "application/pdf")})[0] == 400)
check("profile photo image accepted", req("POST", f"/api/users/{ids['G']}/photo", token=G, files={"file": ("me.jpg", jpg, "image/jpeg")})[0] == 200)
check("...with no position icon in its place", me(G)["photoDocumentId"] and me(G)["positionIconUrl"] is None)
check("someone else can't remove a member's photo", req("DELETE", f"/api/users/{ids['G']}/photo", token=S)[0] == 403)
check("a member removes their photo", req("DELETE", f"/api/users/{ids['G']}/photo", token=G)[0] == 204 and me(G)["photoDocumentId"] is None)
req("POST", f"/api/posts/{pid}/rsvp", token=G)
check("post read ack", req("GET", f"/api/posts/{pid}", token=G)[1]["read"] is True)

# Post questions (surveys)
pq = {"title": "Trip survey", "description": "x", "audience": 0, "isPublic": False, "readRsvpRequired": False, "documentIds": [], "notify": False,
      "questions": [{"text": "Coming?", "type": 1, "isRequired": True, "choiceCount": 0, "options": []},
                    {"text": "Meal", "type": 2, "isRequired": False, "choiceCount": 0, "options": [{"text": "Pizza"}, {"text": "Tacos"}]},
                    {"text": "Rank activities", "type": 4, "isRequired": False, "choiceCount": 2, "options": [{"text": "Hike"}, {"text": "Swim"}, {"text": "Fish"}]}]}
check("only Content Writers add post questions", req("POST", "/api/posts", pq, G)[0] == 403)
check("a choice question needs options", req("POST", "/api/posts", {**pq, "questions": [{"text": "Meal", "type": 2, "isRequired": False, "choiceCount": 0, "options": []}]}, A)[0] == 400)
s, b = req("POST", "/api/posts", pq, A); sid = b["id"]
P = req("GET", f"/api/posts/{sid}", token=G)[1]
check("post has its questions in order", s == 200 and [q["text"] for q in P["questions"]] == ["Coming?", "Meal", "Rank activities"], P)
qs = {q["text"]: q for q in P["questions"]}
check("a post with questions isn't confirmed with the read button", req("POST", f"/api/posts/{sid}/rsvp", token=G)[0] == 400)
check("required post question enforced", req("POST", f"/api/posts/{sid}/responses", {"answers": []}, G)[0] == 400)
pizza = qs["Meal"]["options"][0]["id"]; hike, swim = [o["id"] for o in qs["Rank activities"]["options"][:2]]
ans_p = [{"questionId": qs["Coming?"]["id"], "boolValue": True}, {"questionId": qs["Meal"]["id"], "optionIds": [pizza]},
         {"questionId": qs["Rank activities"]["id"], "optionIds": [swim, hike]}]
check("answer a post's questions", req("POST", f"/api/posts/{sid}/responses", {"answers": ans_p}, G)[0] == 204)
P = req("GET", f"/api/posts/{sid}", token=G)[1]
check("answering marks the post read and keeps your answers", P["read"] and P["respondedAt"] and len(P["myAnswers"]) == 3, P)
pl = next(x for x in req("GET", "/api/posts", token=G)[1] if x["id"] == sid)
check("posts list shows the post answered", pl["hasQuestions"] and pl["read"], pl)
check("only Content Writers see responses", req("GET", f"/api/posts/{sid}/responses", token=G)[0] == 403)
pr = req("GET", f"/api/posts/{sid}/responses", token=A)[1]
check("responses: one row per member, one answer per question",
      [x["answers"] for x in pr["rows"]] == [["Yes", "Pizza", "1. Swim, 2. Hike"]] and pr["rows"][0]["displayName"] == "Guardian G"
      and all(x["id"] != ids["G"] for x in pr["notAnswered"]) and any(x["id"] == ids["S"] for x in pr["notAnswered"]), pr)
s, csvb = req("GET", f"/api/posts/{sid}/responses?format=csv", token=A, raw=True)
text = csvb.decode("utf-8-sig")
check("responses download has a column per question", s == 200 and text.splitlines()[0] == "Name,Email,Answered,Coming?,Meal,Rank activities"
      and '"1. Swim, 2. Hike"' in text, text)
req("POST", f"/api/posts/{sid}/responses", {"answers": [{"questionId": qs["Coming?"]["id"], "boolValue": False}]}, G)
check("answering again replaces the answers", req("GET", f"/api/posts/{sid}/responses", token=A)[1]["rows"][0]["answers"] == ["No", "", ""])
sq = {**pq, "title": "Scouts only survey", "questions": [{"text": "Favorite game?", "type": 1, "isRequired": True, "choiceCount": 0, "options": [], "forUserTypes": 1}]}
s, b = req("POST", "/api/posts", {**sq, "readRsvpRequired": True}, A); sqid = b["id"]
gp = req("GET", f"/api/posts/{sqid}", token=G)[1]
check("a scouts-only question isn't for a Unit Adult, who confirms reading instead", gp["questions"][0]["forMe"] is False
      and not next(x for x in req("GET", "/api/posts", token=G)[1] if x["id"] == sqid)["hasQuestions"]
      and req("POST", f"/api/posts/{sqid}/rsvp", token=G)[0] == 204, gp)
check("...and can't answer it", req("POST", f"/api/posts/{sqid}/responses", {"answers": [{"questionId": gp["questions"][0]["id"], "boolValue": True}]}, G)[0] == 400)
check("a scout answers it", req("GET", f"/api/posts/{sqid}", token=S)[1]["questions"][0]["forMe"] is True
      and req("POST", f"/api/posts/{sqid}/responses", {"answers": [{"questionId": gp["questions"][0]["id"], "boolValue": True}]}, S)[0] == 204)
no_q = {k: v for k, v in pq.items() if k != "questions"}
check("saving a post without sending questions keeps them", req("PUT", f"/api/posts/{sid}", no_q, A)[0] == 204
      and len(req("GET", f"/api/posts/{sid}", token=A)[1]["questions"]) == 3)
check("removing a question keeps the answers to the others", req("PUT", f"/api/posts/{sid}", {**pq, "questions": [
      {**qs["Coming?"], "options": []}]}, A)[0] == 204
      and req("GET", f"/api/posts/{sid}/responses", token=A)[1]["rows"][0]["answers"] == ["No"])

# Equipment
eq = req("POST", "/api/equipment", {"title": "Tent 1", "assetTag": "T1", "condition": 2}, A)[1]["id"]
check("non-QM can't checkout non-event gear", req("POST", "/api/equipment/checkout", {"equipmentId": eq}, S)[0] == 403)
check("gear can't be assigned to an event that doesn't need equipment", req("POST", f"/api/events/{eid}/equipment/{eq}", token=A)[0] == 400)
ev = {**ev, "equipmentRequired": True}
check("mark the event as needing equipment", req("PUT", f"/api/events/{eid}", ev, A)[0] == 204
      and req("GET", f"/api/events/{eid}", token=A)[1]["equipmentRequired"] is True)
req("POST", f"/api/events/{eid}/equipment/{eq}", token=A)
check("event page lists its equipment", [x["id"] for x in req("GET", f"/api/events/{eid}", token=S)[1]["equipment"]] == [eq])
s, b = req("POST", "/api/equipment/checkout", {"equipmentId": eq, "eventId": eid}, S)
check("member checks out event gear", s == 200, b)
check("double checkout blocked", req("POST", "/api/equipment/checkout", {"equipmentId": eq, "eventId": eid}, G)[0] == 400)
check("checkin with condition and notes", req("POST", f"/api/equipment/checkouts/{b['id']}/checkin", {"condition": 3, "notes": "Pole bag torn"}, S)[0] == 204)
eqh = req("GET", f"/api/equipment/{eq}/history", token=A)[1][0]
check("check-in notes kept in history", eqh["checkinCondition"] == 3 and eqh["checkinNotes"] == "Pole bag torn", eqh)
eq2 = req("POST", "/api/equipment", {"title": "Stove", "assetTag": "S1", "condition": 2}, A)[1]["id"]
req("POST", f"/api/events/{eid}/equipment/{eq2}", token=A)
check("member without a role or position can't check out for others", req("POST", "/api/equipment/checkout", {"equipmentId": eq2, "eventId": eid, "userId": ids['S']}, G)[0] == 403)
check("can't check out event gear to someone not attending", req("POST", "/api/equipment/checkout", {"equipmentId": eq2, "eventId": eid, "userId": ids['C']}, D)[0] == 400)
s, b = req("POST", "/api/equipment/checkout", {"equipmentId": eq2, "eventId": eid, "userId": ids['S']}, D)
check("registered leader checks out event gear for an attendee", s == 200, b)
check("...and checks it in", req("POST", f"/api/equipment/checkouts/{b['id']}/checkin", {"condition": 2}, D)[0] == 204)
check("event that no longer needs equipment hides it and refuses check-out",
      req("PUT", f"/api/events/{eid}", {**ev, "equipmentRequired": False}, A)[0] == 204
      and req("GET", f"/api/events/{eid}", token=S)[1]["equipment"] == []
      and req("POST", "/api/equipment/checkout", {"equipmentId": eq2, "eventId": eid}, S)[0] == 400)
check("...and shows it again once it does", req("PUT", f"/api/events/{eid}", ev, A)[0] == 204
      and len(req("GET", f"/api/events/{eid}", token=S)[1]["equipment"]) == 2)

# Equipment types, and unit equipment (only Quartermasters check it out; never on events)
check("new gear is members' checkout gear by default", next(g for g in req("GET", "/api/equipment", token=A)[1] if g["id"] == eq)["memberCheckout"] is True)
eq3 = req("POST", "/api/equipment", {"title": "Trailer", "assetTag": "TR1", "condition": 2, "type": " Trailer ", "memberCheckout": False}, A)[1]["id"]
g3 = next(g for g in req("GET", "/api/equipment", token=S)[1] if g["id"] == eq3)
check("an item has a type and can be unit equipment", g3["type"] == "Trailer" and g3["memberCheckout"] is False, g3)
req("PUT", f"/api/equipment/{eq}", {"title": "Tent 1", "assetTag": "T1", "condition": 2, "type": "Tent"}, A)
check("types in use are suggested", set(req("GET", "/api/equipment/types", token=A)[1]) == {"Tent", "Trailer"})
check("a type can be at most 100 characters", req("POST", "/api/equipment", {"title": "X", "condition": 2, "type": "x" * 101}, A)[0] == 400)
s, b = req("POST", f"/api/events/{eid}/equipment/{eq3}", token=A)
check("unit equipment can't be offered on an event", s == 400 and "unit equipment" in b["error"], b)
check("...or checked out by a member", req("POST", "/api/equipment/checkout", {"equipmentId": eq3, "eventId": eid}, S)[0] == 403)
s, b = req("POST", "/api/equipment/checkout", {"equipmentId": eq3, "userId": ids['D']}, A)
check("a Quartermaster checks it out", s == 200, b)
req("POST", f"/api/equipment/checkouts/{b['id']}/checkin", {"condition": 2}, A)
req("PUT", f"/api/equipment/{eq2}", {"title": "Stove", "assetTag": "S1", "condition": 2, "type": "Cooking", "memberCheckout": False}, A)
check("gear made unit equipment leaves events", [x["id"] for x in req("GET", f"/api/events/{eid}", token=S)[1]["equipment"]] == [eq])
check("...and members can't check it out there", req("POST", "/api/equipment/checkout", {"equipmentId": eq2, "eventId": eid}, S)[0] == 403)
req("PUT", f"/api/equipment/{eq2}", {"title": "Stove", "assetTag": "S1", "condition": 2, "type": "Cooking", "memberCheckout": True}, A)
req("POST", f"/api/events/{eid}/equipment/{eq2}", token=A)

# Questions marked for some member types only
aev = {**ev, "title": "Leaders' meal", "costs": [], "questions": [
    {"text": "Bringing a vehicle?", "type": 1, "isRequired": True, "yesCost": 0, "choiceCount": 0, "options": [], "forUserTypes": 4},
    {"text": "Any comments?", "type": 1, "isRequired": False, "yesCost": 0, "choiceCount": 0, "options": []}]}
s, b = req("POST", "/api/events", aev, A); aeid = b["id"]
aq = req("GET", f"/api/events/{aeid}", token=A)[1]["questions"]
check("event questions keep who they're for", [q["forUserTypes"] for q in aq] == [4, 0], aq)
check("a leaders-only required question isn't asked of a scout", req("POST", f"/api/events/{aeid}/rsvp/{ids['S']}", {"status": 1, "answers": []}, A)[0] == 200)
check("...but is of a leader", req("POST", f"/api/events/{aeid}/rsvp/{ids['D']}", {"status": 1, "answers": []}, D)[0] == 400
      and req("POST", f"/api/events/{aeid}/rsvp/{ids['D']}", {"status": 1, "answers": [{"questionId": aq[0]["id"], "boolValue": True}]}, D)[0] == 200)
check("a scout can't answer a leaders-only question", req("POST", f"/api/events/{aeid}/rsvp/{ids['S']}",
      {"status": 1, "answers": [{"questionId": aq[0]["id"], "boolValue": True}]}, A)[0] == 400)

# Lists (Event Managers) and questions that take their options from a list
defaults = {l["name"]: l for l in req("GET", "/api/lists", token=A)[1]}
check("default lists: T-shirt sizes and merit badges", "T-shirt sizes" in defaults and defaults.get("Merit badges", {}).get("itemCount") == 141, defaults)
mb_items = req("GET", f"/api/lists/{defaults['Merit badges']['id']}", token=A)[1]["items"]
check("every merit badge has its emblem; Eagle-required ones are marked",
      all(i["iconUrl"] for i in mb_items) and sum(1 for i in mb_items if (i["description"] or "").startswith("Eagle-required")) == 18
      and req("GET", next(i for i in mb_items if i["name"] == "Camping")["iconUrl"], raw=True)[1][:8] == png_icon[:8], mb_items[:2])
check("only Event Managers see lists", req("GET", "/api/lists", token=G)[0] == 403 and req("POST", "/api/lists", {"name": "x"}, G)[0] == 403)
s, b = req("POST", "/api/lists", {"name": "T-shirt sizes", "description": "Unit shirts",
                                  "items": [{"name": "Small", "cost": None}, {"name": "Medium", "cost": 0}, {"name": "XL", "description": "Extra large", "cost": 2.5}]}, A)
check("Event Manager creates a list with items", s == 200, b); lid = b["id"]
L = req("GET", f"/api/lists/{lid}", token=A)[1]
check("list items keep their order", [i["name"] for i in L["items"]] == ["Small", "Medium", "XL"] and L["items"][2]["cost"] == 2.5, L)
check("list item needs a name", req("PUT", f"/api/lists/{lid}", {"name": "T-shirt sizes", "items": [{"name": " "}]}, A)[0] == 400)
csv_bad = 'name,cost,icon\n"Hat",abc,\n,5,\n"Mug",3,notbase64!!\n'
s, b = req("POST", f"/api/lists/{lid}/csv", token=A, files={"file": ("bad.csv", csv_bad.encode(), "text/csv")})
check("bad CSV rejected with every problem, nothing saved", s == 400 and len(b["errors"]) == 3 and all(e.startswith("Row ") for e in b["errors"])
      and len(req("GET", f"/api/lists/{lid}", token=A)[1]["items"]) == 3, b)
icon64 = base64.b64encode(png_icon).decode()
csv_private = f'name,icon\nLocal,{B}/api/branding\nMetadata,http://169.254.169.254/latest/meta-data/\n'
s, b = req("POST", f"/api/lists/{lid}/csv", token=A, files={"file": ("p.csv", csv_private.encode(), "text/csv")})
check("icon addresses on the server's own network are refused, nothing saved", s == 400 and len(b["errors"]) == 2
      and all("public internet" in e for e in b["errors"]) and len(req("GET", f"/api/lists/{lid}", token=A)[1]["items"]) == 3, b)
csv_ok = f'icon,Name,Description,Cost\n{icon64},"XXL","Big, roomy",$4.00\n"data:image/png;base64,{icon64}",Youth M,,\n'
s, b = req("POST", f"/api/lists/{lid}/csv", token=A, files={"file": ("ok.csv", csv_ok.encode(), "text/csv")})
L = req("GET", f"/api/lists/{lid}", token=A)[1]
check("CSV adds items with descriptions, costs and icons (columns in any order)", s == 200 and b["added"] == 2 and b["icons"] == 2
      and [i["name"] for i in L["items"]] == ["Small", "Medium", "XL", "XXL", "Youth M"]
      and L["items"][3]["description"] == "Big, roomy" and L["items"][3]["cost"] == 4 and L["items"][4]["cost"] is None and L["items"][3]["iconUrl"], (b, L))
check("list item icons are served and kept unencrypted in icons/listitems",
      req("GET", L["items"][3]["iconUrl"], raw=True)[1] == png_icon and any("listitems" in f and open(f, "rb").read() == png_icon for f in site_files()))
flid = req("POST", "/api/lists", {"name": "Icon files", "items": []}, A)[1]["id"]
s, b = req("POST", f"/api/lists/{flid}/csv", token=A, files={"file": ("f.csv", b"name,icon\nNo such,merit-badge_nothing.png\n", "text/csv")})
check("an icon file name that isn't in the icons folder is a problem, nothing saved", s == 400 and "merit-badge_nothing.png" in b["errors"][0]
      and len(req("GET", f"/api/lists/{flid}", token=A)[1]["items"]) == 0, b)
s, b = req("POST", f"/api/lists/{flid}/csv", token=A, files={"file": ("f.csv", b"name,icon\nCamping patch,merit-badge_camping.png\n", "text/csv")})
FL = req("GET", f"/api/lists/{flid}", token=A)[1]
check("CSV icons can name an image in the unit types' icons folder", s == 200 and b["icons"] == 1 and FL["items"][0]["iconUrl"]
      and req("GET", FL["items"][0]["iconUrl"], raw=True)[0] == 200, (b, FL))
qev = {**ev, "title": "Shirt order", "costs": [], "questions": [
    {"text": "Shirt size", "type": 2, "isRequired": True, "yesCost": 0, "choiceCount": 0, "options": [{"text": "ignored", "additionalCost": 0}], "listId": lid}]}
s, b = req("POST", "/api/events", qev, A); qeid = b["id"]
q = req("GET", f"/api/events/{qeid}", token=A)[1]["questions"][0]
check("question takes its options from the list", q["listId"] == lid and [o["text"] for o in q["options"]] == ["Small", "Medium", "XL", "XXL", "Youth M"]
      and q["options"][2]["additionalCost"] == 2.5, q)
xl = q["options"][2]["id"]
s, b = req("POST", f"/api/events/{qeid}/rsvp/{ids['A']}", {"status": 1, "answers": [{"questionId": q["id"], "optionIds": [xl]}]}, A)
check("RSVP with an option from a list", s == 200, b)
items = [{"id": i["id"], "name": "X-Large" if i["name"] == "XL" else i["name"], "description": i["description"], "cost": i["cost"]}
         for i in L["items"] if i["name"] != "Small"] + [{"id": None, "name": "3XL", "cost": 6}]
check("edit the list's items", req("PUT", f"/api/lists/{lid}", {"name": "T-shirt sizes", "items": items}, A)[0] == 204)
q2 = req("GET", f"/api/events/{qeid}", token=A)[1]["questions"][0]
check("list changes reach the question and keep answered options", [o["text"] for o in q2["options"]] == ["Medium", "X-Large", "XXL", "Youth M", "3XL"]
      and q2["options"][1]["id"] == xl, q2)
check("the answer still points at the renamed option",
      req("GET", f"/api/events/{qeid}", token=A)[1]["people"][0]["rsvp"]["answers"][0]["optionIds"] == [xl])
check("lists show how many questions use them", next(l for l in req("GET", "/api/lists", token=A)[1] if l["id"] == lid)["questionCount"] == 1)
s, b = req("POST", f"/api/lists/{lid}/csv", token=A, files={"file": ("r.csv", b"name\nOnly\n", "text/csv"), "replace": "true"})
check("a CSV can replace the items", s == 200 and [i["name"] for i in req("GET", f"/api/lists/{lid}", token=A)[1]["items"]] == ["Only"], b)
q3 = req("GET", f"/api/events/{qeid}", token=A)[1]["questions"][0]
check("deleting a list keeps the questions' options", req("DELETE", f"/api/lists/{lid}", token=A)[0] == 204
      and (lambda x: x["listId"] is None and [o["text"] for o in x["options"]] == ["Only"])(req("GET", f"/api/events/{qeid}", token=A)[1]["questions"][0]), q3)

# Each event chooses which of a list's items it offers, and what they cost there.
s, b = req("POST", "/api/lists", {"name": "Badge sessions", "items": [{"name": "Camping", "cost": 10}, {"name": "Cooking", "cost": 10},
                                                                       {"name": "Swimming", "cost": 10}, {"name": "First Aid"}]}, A)
blid = b["id"]
bitems = {i["name"]: i["id"] for i in req("GET", f"/api/lists/{blid}", token=A)[1]["items"]}
def badge_q(qid=None, choices=None):
    return {"id": qid, "text": "Sessions", "type": 3, "isRequired": False, "yesCost": 0, "choiceCount": 0, "options": [], "listId": blid, "listItems": choices}
def badge_ev(title, q):
    return {**ev, "title": title, "costs": [], "questions": [q]}
def event_q(eid): return req("GET", f"/api/events/{eid}", token=A)[1]["questions"][0]
def bopts(q): return [(o["text"], o["additionalCost"]) for o in q["options"]]
pick = [{"itemId": bitems["Camping"], "included": True, "cost": 10}, {"itemId": bitems["Cooking"], "included": True, "cost": 15},
        {"itemId": bitems["Swimming"], "included": False, "cost": 10}, {"itemId": bitems["First Aid"], "included": False, "cost": 0}]
s, b = req("POST", "/api/events", badge_ev("Merit badge day", badge_q(choices=pick)), A); be1 = b["id"]
s, b = req("POST", "/api/events", badge_ev("Merit badge weekend", badge_q()), A); be2 = b["id"]
bq1, bq2 = event_q(be1), event_q(be2)
check("an event offers only the list items checked for it, at its own costs", bopts(bq1) == [("Camping", 10), ("Cooking", 15)]
      and [o["listItemId"] for o in bq1["options"]] == [bitems["Camping"], bitems["Cooking"]], bq1)
check("another event using the list offers every item at the list's costs",
      bopts(bq2) == [("Camping", 10), ("Cooking", 10), ("Swimming", 10), ("First Aid", 0)], bq2)
cooking = bq1["options"][1]["id"]
check("RSVP with a checked item costs this event's price", req("POST", f"/api/events/{be1}/rsvp/{ids['A']}", {"status": 1, "answers": [{"questionId": bq1["id"], "optionIds": [cooking]}]}, A)[0] == 200
      and req("GET", f"/api/events/{be1}", token=A)[1]["people"][0]["cost"] == 15, req("GET", f"/api/events/{be1}", token=A)[1]["people"][0])
blist = req("GET", f"/api/lists/{blid}", token=A)[1]
bedit = [{"id": i["id"], "name": i["name"], "description": i["description"], "cost": {"Camping": 12, "Cooking": 11}.get(i["name"], i["cost"])}
         for i in blist["items"]] + [{"id": None, "name": "Hiking", "cost": 5}]
check("edit the badge list's costs and add an item", req("PUT", f"/api/lists/{blid}", {"name": "Badge sessions", "items": bedit}, A)[0] == 204)
bq1, bq2 = event_q(be1), event_q(be2)
check("list cost changes reach items left at the list's cost but not costs set for the event; new items stay off where some are unchecked",
      bopts(bq1) == [("Camping", 12), ("Cooking", 15)], bq1)
check("an event offering the whole list gets new items", bopts(bq2) == [("Camping", 12), ("Cooking", 11), ("Swimming", 10), ("First Aid", 0), ("Hiking", 5)], bq2)
s, b = req("PUT", f"/api/events/{be1}", badge_ev("Merit badge day", badge_q(bq1["id"])), A)
check("saving an event without choices keeps them", s in (200, 204) and bopts(event_q(be1)) == [("Camping", 12), ("Cooking", 15)], (s, b))
bitems = {i["name"]: i["id"] for i in req("GET", f"/api/lists/{blid}", token=A)[1]["items"]}
off_cooking = [{"itemId": bitems["Camping"], "included": True, "cost": 12}, {"itemId": bitems["Cooking"], "included": False, "cost": 15},
               {"itemId": bitems["Swimming"], "included": True, "cost": None}]
s, b = req("PUT", f"/api/events/{be1}", badge_ev("Merit badge day", badge_q(bq1["id"], off_cooking)), A)
check("unchecking an answered item hides it; an item not sent is unchecked; a null cost is the list's",
      s in (200, 204) and bopts(event_q(be1)) == [("Camping", 12), ("Swimming", 10)], (s, b, event_q(be1)))
back = off_cooking[:1] + [{"itemId": bitems["Cooking"], "included": True, "cost": 15}] + off_cooking[2:]
req("PUT", f"/api/events/{be1}", badge_ev("Merit badge day", badge_q(bq1["id"], back)), A)
bq1 = event_q(be1)
check("checking it again brings back the same option, with its answer", bopts(bq1) == [("Camping", 12), ("Cooking", 15), ("Swimming", 10)]
      and bq1["options"][1]["id"] == cooking
      and req("GET", f"/api/events/{be1}", token=A)[1]["people"][0]["rsvp"]["answers"][0]["optionIds"] == [cooking], bq1)

# Rosters
check("scout can't see member roster", req("GET", "/api/users/roster", token=S)[0] == 403)
s, r = req("GET", "/api/users/roster", token=D)
check("leader sees member roster without health download", s == 200 and not any(x["canDownloadHealth"] for x in r))

# System Manager
roles = {r["title"]: r for r in req("GET", "/api/lookups")[1]["roles"]}
SM, UM, YPO = roles["System Manager"]["id"], roles["User Manager"]["id"], roles["Youth Protection Officer"]["id"]
check("non-SM can't see system settings", req("GET", "/api/system", token=D)[0] == 403)
check("a single-unit site can't be deleted (it runs the site)",
      req("POST", "/api/system/delete-site", {"confirm": "x"}, A, headers=confirm(A))[0] == 400)

# Refreshing the unit type files from the ones that come with ScoutPages (the site's System Managers)
ut_dir = os.path.join(root, "config", "unit-types")
seed_dir = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "src", "ScoutPages.Api", "SeedData", "unit-types")
troop_file, eagle_file, own_file = (os.path.join(ut_dir, "active", *p) for p in (["troop.json"], ["icons", "troop_eagle.jpg"], ["icons", "my-own.png"]))
edited = open(troop_file, "rb").read().replace(b'"name": "Troop"', b'"name": "Troop (edited)"', 1)
os.remove(troop_file); open(troop_file, "wb").write(edited)
os.remove(eagle_file)
open(own_file, "wb").write(png_icon)
check("only the site's System Managers refresh the unit type files", req("POST", "/api/system/unit-types/refresh", token=D)[0] == 403)
s, b = req("POST", "/api/system/unit-types/refresh", token=A)
check("refresh puts back the type files and emblems that come with ScoutPages", s == 200 and b["types"] == 1 and b["icons"] == 1 and b["lists"] == 0
      and open(troop_file, "rb").read() == open(os.path.join(seed_dir, "troop.json"), "rb").read()
      and open(eagle_file, "rb").read() == open(os.path.join(seed_dir, "icons", "troop_eagle.jpg"), "rb").read(), b)
check("...backing up the file it replaced, and leaving the site's own images alone", b["backup"] and os.path.isfile(own_file)
      and open(os.path.join(root, *b["backup"].rstrip("/").split("/"), "active", "troop.json"), "rb").read() == edited, b)
s, b = req("POST", "/api/system/unit-types/refresh", token=A)
check("refreshing again changes nothing", s == 200 and b["types"] == b["icons"] == b["lists"] == 0 and b["backup"] is None, b)
check("non-SM can't see the environment variables", req("GET", "/api/system/environment", token=D)[0] == 403)
s, env = req("GET", "/api/system/environment", token=A)
names = {v["name"] for v in env} if s == 200 else set()
check("environment lists every variable with a description", s == 200
      and {"DATABASE_PROVIDER", "STORAGE_ENCRYPTION_KEY", "UNIT_TYPE", "CORS_ORIGINS", "DATA_PROTECTION_PATH"} <= names
      and all(v["description"] and v["section"] for v in env), env)
check("environment never returns values", s == 200 and all(set(v) == {"name", "section", "description"} for v in env)
      and os.environ.get("STORAGE_KEY_VALUE", "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=") not in json.dumps(env))
s, info = req("GET", "/api/system/server", token=A)
check("SM sees storage, email relay and API URL", s == 200 and info["apiUrl"].endswith("/api") and info["storage"] and info["email"], info)
check("non-SM can't see the server setup", req("GET", "/api/system/server", token=D)[0] == 403)
check("role must apply to member type", req("PUT", f"/api/users/{ids['S']}/roles", [YPO], A)[0] == 400)
check("UM gives D User Manager", req("PUT", f"/api/users/{ids['D']}/roles", [UM], A)[0] == 204)
check("UM (not SM) can't grant System Manager", req("PUT", f"/api/users/{ids['C']}/roles", [SM], D)[0] == 403)
check("UM (not SM) can't remove System Manager", req("PUT", f"/api/users/{ids['A']}/roles", [UM], D)[0] == 403)
check("UM (not SM) can't deactivate a System Manager", req("PUT", f"/api/users/{ids['A']}/admin", {"userType": 4, "isActive": False}, D)[0] == 403)
check("UM (not SM) can't deactivate a System Manager with the button", req("PUT", f"/api/users/{ids['A']}/active", {"isActive": False}, D)[0] == 403)
check("UM can't deactivate themselves", req("PUT", f"/api/users/{ids['D']}/active", {"isActive": False}, D)[0] == 400)
Xt = reg("deact@x.org", "Deact X", 4); xid = me(Xt)["id"]
check("non-UM can't deactivate", req("PUT", f"/api/users/{xid}/active", {"isActive": False}, G)[0] == 403)
check("UM deactivates a member", req("PUT", f"/api/users/{xid}/active", {"isActive": False}, D)[0] == 204)
check("deactivated member's session ends", req("GET", "/api/auth/me", token=Xt)[0] == 401)
check("deactivated member can't sign in", req("POST", "/api/auth/login", {"email": "deact@x.org", "password": "Password1234"})[0] == 401)
x = req("GET", f"/api/users/{xid}", token=D)[1]
check("UM still sees the inactive member", x["isActive"] is False, x)
check("UM reactivates the member", req("PUT", f"/api/users/{xid}/active", {"isActive": True}, D)[0] == 204)
check("reactivated member signs in again", req("POST", "/api/auth/login", {"email": "deact@x.org", "password": "Password1234"})[0] == 200)
# Signing out revokes the token on the server; signing out everywhere ends every session.
t1 = req("POST", "/api/auth/login", {"email": "deact@x.org", "password": "Password1234"})[1]["token"]
t2 = req("POST", "/api/auth/login", {"email": "deact@x.org", "password": "Password1234"})[1]["token"]
check("signed-in token works", req("GET", "/api/auth/me", token=t1)[0] == 200)
check("sign out", req("POST", "/api/auth/logout", None, t1)[0] == 204)
check("a signed-out token is refused", req("GET", "/api/auth/me", token=t1)[0] == 401)
check("other sessions stay signed in", req("GET", "/api/auth/me", token=t2)[0] == 200)
check("sign out everywhere", req("POST", "/api/auth/logout-everywhere", None, t2)[0] == 204)
check("every session ends after signing out everywhere", req("GET", "/api/auth/me", token=t2)[0] == 401)
check("UM (not SM) can't change System Manager role types", req("PUT", f"/api/lookups/roles/{SM}", {"userTypes": 4}, D)[0] == 403)
a_roles = [r["id"] for t, r in roles.items() if t != "System Manager"]
check("last System Manager can't drop the role", req("PUT", f"/api/users/{ids['A']}/roles", a_roles, A)[0] == 400)
check("SM grants System Manager", req("PUT", f"/api/users/{ids['D']}/roles", [UM, SM], A)[0] == 204)
check("D is now System Manager", "System Manager" in me(D)["roles"])
s, b = req("POST", f"/api/users/{ids['C']}/health-document", token=D, files={"file": ("c.pdf", b"%PDF-1.4 c", "application/pdf"), "completedOn": "2026-02-01", "typeId": str(HF["A/B"]), "storageAuthorized": "true"})
check("User Manager uploads anyone's health form", s == 200, b)
check("...but still can't open it", req("GET", f"/api/users/{ids['C']}/health-document", token=D)[0] == 403)
stored = lambda: [f for f in glob.glob(os.environ.get("STORAGE_DIR", "./data/storage") + "/**/*", recursive=True) if os.path.isfile(f)]
check("only people who can upload a health form can remove it", req("DELETE", f"/api/users/{ids['C']}/health-document", token=S)[0] == 403)
n_files = len(stored())
check("a User Manager removes a health form", req("DELETE", f"/api/users/{ids['C']}/health-document", token=D)[0] == 204
      and req("GET", f"/api/users/{ids['C']}", token=D)[1]["hasHealthForm"] is False)
check("...and its file is deleted from storage", len(stored()) == n_files - 1, (n_files, len(stored())))
check("...but the form type and date stay", req("GET", f"/api/users/{ids['C']}", token=D)[1]["healthDocumentDate"] == "2026-02-01")
check("removing again: there's no form on file", req("DELETE", f"/api/users/{ids['C']}/health-document", token=D)[0] == 400)
check("User Manager records a swim test", req("PUT", f"/api/users/{ids['C']}/swim", {"swimClassificationId": lk["swimClassifications"][2]["id"], "swimClassificationDate": "2026-06-01"}, D)[0] == 204
      and req("GET", f"/api/users/{ids['C']}", token=D)[1]["swimClassification"] == "Swimmer")
check("swim test needs a date", req("PUT", f"/api/users/{ids['C']}/swim", {"swimClassificationId": lk["swimClassifications"][1]["id"]}, D)[0] == 400)
check("other members can't set swim tests", req("PUT", f"/api/users/{ids['C']}/swim", {"swimClassificationId": None}, G)[0] == 403)

# Youth Protection Training
import datetime as _dt
Yt = reg("ypo@x.org", "Ypo Officer", 4); yid = me(Yt)["id"]; req("POST", f"/api/users/{yid}/approve", token=A)
Qt = reg("lapse@x.org", "Lapsing Leader", 4); qid = me(Qt)["id"]; req("POST", f"/api/users/{qid}/approve", token=A)
check("SM gives the Youth Protection Officer role", req("PUT", f"/api/users/{yid}/roles", [YPO], A)[0] == 204)
check("UM gives the leader User Manager", req("PUT", f"/api/users/{qid}/roles", [UM], A)[0] == 204)
q = me(Qt)
check("YPT starts unknown, with full leader access", q["ypt"]["status"] == "unknown" and not q["ypt"]["lapsed"] and q["userType"] == 4
      and "User Manager" in q["roles"], q)
check("only a Youth Protection Officer sets YPT", req("PUT", f"/api/users/{qid}/ypt", {"expiresOn": "2020-01-01"}, D)[0] == 403
      and req("PUT", f"/api/users/{qid}/ypt", {"expiresOn": "2020-01-01"}, Qt)[0] == 403)
check("YPT is for adults only", req("PUT", f"/api/users/{ids['S']}/ypt", {"expiresOn": "2030-01-01"}, Yt)[0] == 400)
check("YPT date must be sensible", req("PUT", f"/api/users/{qid}/ypt", {"expiresOn": "1900-01-01"}, Yt)[0] == 400)
check("YPO records an expired YPT", req("PUT", f"/api/users/{qid}/ypt", {"expiresOn": "2020-01-01"}, Yt)[0] == 204)
q = me(Qt)
check("lapsed leader has a Unit Adult's access", q["userType"] == 2 and q["actualUserType"] == 4 and q["ypt"]["lapsed"]
      and q["ypt"]["status"] == "expired" and q["roles"] == [], q)
check("...so no leader-only pages", req("GET", "/api/users/roster", token=Qt)[0] == 403)
check("...and no User Manager powers", req("PUT", f"/api/users/{ids['G']}/swim", {"swimClassificationId": None}, Qt)[0] == 403)
check("...and they don't count toward two-deep leadership", req("POST", "/api/channels", {"name": "ypt", "memberIds": [ids['S'], qid, ids['C']]}, S)[0] == 400)
qp = req("GET", f"/api/users/{qid}", token=Yt)[1]
check("YPO sees and can edit YPT on the profile", qp["canEditYpt"] and qp["ypt"]["expiresOn"] == "2020-01-01" and qp["ypt"]["lapsed"]
      and "Ypo Officer" in (qp["ypt"]["source"] or ""), qp)
check("others can't edit it", req("GET", f"/api/users/{qid}", token=D)[1]["canEditYpt"] is False)
check("YPT is on the profile card for leaders", req("GET", f"/api/users/{qid}/card", token=A)[1]["ypt"]["status"] == "expired")
check("...not for other members", req("GET", f"/api/users/{qid}/card", token=G)[1]["ypt"] is None)
check("...and never for youth", req("GET", f"/api/users/{ids['S']}/card", token=A)[1]["ypt"] is None)
check("YPT change is audited", any(l["action"] == "YptChanged" and l["entityId"] == qid for l in req("GET", "/api/audit?take=50", token=A)[1]["rows"]))
soon = (_dt.date.today() + _dt.timedelta(days=30)).isoformat()
later = (_dt.date.today() + _dt.timedelta(days=700)).isoformat()
check("YPO renews it", req("PUT", f"/api/users/{qid}/ypt", {"expiresOn": soon}, Yt)[0] == 204)
q = me(Qt)
check("expiring soon still has full access", q["ypt"]["status"] == "expiring" and q["userType"] == 4 and "User Manager" in q["roles"], q)
req("PUT", f"/api/users/{qid}/ypt", {"expiresOn": later}, Yt)
check("current YPT", me(Qt)["ypt"]["status"] == "current")
check("renewed leader counts toward two-deep again", req("POST", "/api/channels", {"name": "ypt", "memberIds": [ids['S'], qid, ids['C']]}, S)[0] in (200, 201))
check("YPO clears it", req("PUT", f"/api/users/{qid}/ypt", {"expiresOn": None}, Yt)[0] == 204 and me(Qt)["ypt"]["status"] == "unknown")

s, t = req("POST", "/api/system/test-accounts", token=Bt)
check("non-SM can't generate test accounts", s in (401, 403))
s, t = req("POST", "/api/system/test-accounts", token=A)
check("test accounts: 6 roles + 10 scouts + 17 guardians + 2 external leaders + 3 external adults", s == 200 and t["created"] == 38 and len(t["accounts"]) == 38, (s, t))
units_now = {u["name"]: u["id"] for u in req("GET", "/api/lookups")[1]["units"]}
check("sample patrols created", {"Eagle Patrol", "Hawk Patrol", "Fox Patrol"} <= set(units_now), units_now)
scout_units = {req("GET", f"/api/users/{c['id']}", token=A)[1]["unit"] for c in t["accounts"] if c["userType"] == 1}
check("scouts spread over the patrols", scout_units == {"Eagle Patrol", "Hawk Patrol", "Fox Patrol"}, scout_units)
emails = {c["email"] for c in t["accounts"]}
check("test accounts use +Tag addresses", {"a+UserManager@x.org", "a+Youth3@x.org", "a+Youth3Guardian3@x.org", "a+MeritBadgeCounselor2@x.org"} <= emails, emails)
check("no test System Manager", "a+SystemManager@x.org" not in emails)
check("test accounts' usernames are their emails", all(c["userName"] == c["email"] for c in t["accounts"]), t["accounts"][:3])
pw = t["password"]
check("stored password is shown afterwards", req("GET", "/api/system/test-accounts", token=A)[1]["password"] == pw)
s3 = next(c for c in t["accounts"] if c["email"] == "a+Youth3@x.org")
check("scout 3 has 3 guardians", len(req("GET", f"/api/users/{s3['id']}", token=A)[1]["guardians"]) == 3)
s3p = req("GET", f"/api/users/{s3['id']}", token=A)[1]
check("sample scout 3 has an External Adult emergency contact and a primary contact", [c["name"] for c in s3p["emergencyContacts"]] == ["Test External Adult 3"]
      and s3p["primaryContactUserId"] == next(g["userId"] for g in s3p["guardians"] if g["name"] == "Test Guardian 1 of Youth 3"), s3p)
s4p = req("GET", f"/api/users/{next(c['id'] for c in t['accounts'] if c['email'] == 'a+Youth4@x.org')}", token=A)[1]
check("sample scout 4's primary contact is their External Adult", s4p["primaryContactUserId"] == s4p["emergencyContacts"][0]["userId"], s4p)
s1p = req("GET", f"/api/users/{next(c['id'] for c in t['accounts'] if c['email'] == 'a+Youth1@x.org')}", token=A)[1]
check("sample scouts have positions and awards", s1p["positions"] and {"Arrow of Light (Youth)"} <= {a["title"] for a in s1p["awards"]}, s1p)
check("...including Order of the Arrow", "Order of the Arrow" in {a["title"] for a in s3p["awards"]}, s3p["awards"])
um_id = next(c["id"] for c in t["accounts"] if c["email"] == "a+UserManager@x.org")
ump = req("GET", f"/api/users/{um_id}", token=A)[1]
check("sample leaders have positions and awards", ump["positions"] and ump["awards"], ump)
s, b = req("POST", "/api/auth/login", {"email": "a+UserManager@x.org", "password": pw})
check("test account signs in with the stored password", s == 200 and me(b["token"])["roles"] == ["User Manager"], b)
em = req("POST", "/api/auth/login", {"email": "a+EventManager@x.org", "password": pw})[1]["token"]
s, b = req("POST", "/api/documents", token=em, files={"file": ("map.pdf", b"%PDF-1.4 map", "application/pdf"), "isPublic": "true", "visibility": "1"})
check("Event Manager can upload a public attachment", s == 200 and b["isPublic"] is True, b)
check("Event Manager still can't publish a flyer", req("POST", "/api/documents", token=em, files={"file": ("f.pdf", b"%PDF-1.4 f", "application/pdf"), "documentType": "4", "isPublic": "true"})[0] == 403)
ho = req("POST", "/api/auth/login", {"email": "a+HealthOfficer@x.org", "password": pw})[1]["token"]
check("Health Officer opens member pages", req("GET", f"/api/users/{ids['G']}", token=ho)[0] == 200)
check("Health Officer records a swim test", req("PUT", f"/api/users/{ids['G']}/swim", {"swimClassificationId": lk["swimClassifications"][0]["id"], "swimClassificationDate": "2026-05-01"}, ho)[0] == 204)
check("Health Officer uploads a health form", req("POST", f"/api/users/{ids['G']}/health-document", token=ho, files={"file": ("g.pdf", b"%PDF-1.4 g", "application/pdf"), "completedOn": "2026-02-01", "typeId": str(HF["A/B"]), "storageAuthorized": "true"})[0] == 200)
# Who sees drafts: Content Writers (posts and events), Event Managers (events); nobody else.
cw = req("POST", "/api/auth/login", {"email": "a+ContentWriter@x.org", "password": pw})[1]["token"]
dpost = req("POST", "/api/posts", {"title": "CW draft", "description": "x", "audience": 0, "isPublic": False, "readRsvpRequired": False,
                                    "documentIds": [], "notify": False, "isPublished": False}, A)[1]["id"]
devent = req("POST", "/api/events", {**ev, "title": "EM draft", "questions": [], "costs": [], "isPublished": False}, A)[1]["id"]
check("Content Writer sees draft posts and events", req("GET", f"/api/posts/{dpost}", token=cw)[0] == 200 and req("GET", f"/api/events/{devent}", token=cw)[0] == 200)
check("Event Manager sees draft events but not draft posts", req("GET", f"/api/events/{devent}", token=em)[0] == 200 and req("GET", f"/api/posts/{dpost}", token=em)[0] == 404)
check("a Health Officer sees draft events (to look after health forms) but not draft posts",
      req("GET", f"/api/events/{devent}", token=ho)[0] == 200 and req("GET", f"/api/posts/{dpost}", token=ho)[0] == 404)
check("other members see no drafts", req("GET", f"/api/events/{devent}", token=S)[0] == 404 and req("GET", f"/api/posts/{dpost}", token=S)[0] == 404)
check("all test accounts share it", req("POST", "/api/auth/login", {"email": "a+Youth2Guardian2@x.org", "password": pw})[0] == 200)
s, t2 = req("POST", "/api/system/test-accounts", token=A)
check("second run reuses accounts and password", s == 200 and t2["created"] == 0 and t2["updated"] == 38 and t2["password"] == pw, t2)

# Emulation
s, b = req("POST", f"/api/system/emulate/{s3['id']}", token=Bt)
check("non-SM can't emulate", s in (401, 403))
check("can't emulate another System Manager", req("POST", f"/api/system/emulate/{ids['D']}", token=A)[0] == 400)
s, b = req("POST", f"/api/system/emulate/{ids['G']}", token=A)
check("SM emulates a member", s == 200, b); E = b["token"]
m = me(E)
check("emulated session is the member, flagged with the SM", m["id"] == ids["G"] and m["emulatedBy"]["id"] == ids["A"], m)
check("health forms can't be opened while emulating", req("GET", f"/api/users/{ids['S']}/health-document", token=E, headers=confirm(E))[0] == 403
      and req("POST", "/api/auth/reauth", {"password": "Password1234"}, E)[0] == 403)
check("emulated session can't use system pages", req("GET", "/api/system", token=E)[0] == 403)
check("emulation can't be chained", req("POST", f"/api/system/emulate/{ids['S']}", token=E)[0] == 403)
# Two-step verification (email-and-password sign-in only) with an authenticator app
import hashlib, hmac, struct, time as _time
def totp(key):
    k = key.replace(" ", "").upper(); k = base64.b32decode(k + "=" * (-len(k) % 8))
    h = hmac.new(k, struct.pack(">Q", int(_time.time() // 30)), hashlib.sha1).digest(); o = h[-1] & 15
    return "%06d" % ((struct.unpack(">I", h[o:o + 4])[0] & 0x7fffffff) % 1000000)
M = reg("mfa@x.org", "Mfa Member", 4)
s, st = req("POST", "/api/auth/mfa/authenticator/start", token=M)
check("authenticator setup gives a key and a QR code address", s == 200 and st["uri"].startswith("otpauth://totp/"), st)
s, on = req("POST", "/api/auth/mfa/authenticator/confirm", {"code": totp(st["key"])}, st["token"])
check("the app's code turns two-step verification on, with recovery codes", s == 200 and len(on["recoveryCodes"]) == 10, on)
s, b = req("POST", "/api/auth/login", {"email": "mfa@x.org", "password": "Password1234"})
check("a password sign-in then asks for a code instead of signing in", s == 200 and b.get("mfaRequired") and "token" not in b, b)
check("a wrong code is refused", req("POST", "/api/auth/login/mfa", {"mfaToken": b["mfaToken"], "code": "000000"})[0] == 401)
check("a recovery code works (without its dash, in lower case)", req("POST", "/api/auth/login/mfa",
      {"mfaToken": b["mfaToken"], "code": on["recoveryCodes"][0].replace("-", "").lower(), "recovery": True})[0] == 200)
s, b = req("POST", "/api/auth/login", {"email": "mfa@x.org", "password": "Password1234"})
s, b = req("POST", "/api/auth/login/mfa", {"mfaToken": b["mfaToken"], "code": totp(st["key"])})
check("the app's code signs in", s == 200 and b.get("token"), b)
check("it can't be changed while emulating", req("POST", "/api/auth/mfa/authenticator/start", token=E)[0] == 403)

# Forgot password: the answer never says whether the email has an account
s1, b1 = req("POST", "/api/auth/forgot-password", {"email": "d@x.org"})
s2, b2 = req("POST", "/api/auth/forgot-password", {"email": "nobody-here@x.org"})
check("forgot password answers the same for a member and a stranger", s1 == s2 == 200 and b1 == b2, (b1, b2))
check("...and needs a username or email", req("POST", "/api/auth/forgot-password", {"email": "  "})[0] == 400)
check("a reset with a made-up link is refused", req("POST", "/api/auth/reset-password", {"email": "d@x.org", "token": "made-up", "password": "NewPassword123"})[0] == 400
      and req("POST", "/api/auth/login", {"email": "d@x.org", "password": "Password1234"})[0] == 200)

# Linking Google / Microsoft / Facebook to an existing account (the provider round trip needs a configured provider)
s, b = req("POST", "/api/auth/link-ticket", token=D)
check("a link ticket needs the identity confirmed (a linked login skips the password and code)", s == 403 and b.get("reauthRequired"), b)
s, b = req("POST", "/api/auth/link-ticket", token=D, headers=confirm(D))
check("a signed-in member who confirmed it's them gets a short-lived link ticket", s == 200 and len(b.get("ticket", "")) > 40, b)
check("...not while emulating someone", req("POST", "/api/auth/link-ticket", token=E)[0] == 403)
check("...and not without signing in", req("POST", "/api/auth/link-ticket")[0] == 401)
check("unlinking a login that isn't linked", req("DELETE", "/api/auth/logins/Google", token=D)[0] == 404)
check("linking to an existing account needs a valid sign-in ticket", req("POST", "/api/auth/link-existing", {"ticket": "bogus", "password": "Password1234"})[0] == 400
      and req("GET", "/api/auth/ticket?ticket=bogus")[0] == 400)
check("the account lists its sign-in methods", (lambda m: m["logins"] == [] and m["hasPassword"] is True)(req("GET", "/api/auth/me", token=D)[1]))
check("normal session isn't flagged", me(A)["emulatedBy"] is None)

# Removing test accounts
s, b = req("DELETE", "/api/system/test-accounts", token=A)
check("remove all test accounts and their patrols", s == 200 and b["removed"] == 38 and b["units"] == 3, b)
check("sample patrols removed", not {"Eagle Patrol", "Hawk Patrol", "Fox Patrol"} & {u["name"] for u in req("GET", "/api/lookups")[1]["units"]})
check("test accounts gone", req("GET", "/api/system/test-accounts", token=A)[1]["accounts"] == [])
check("removed test account can't sign in", req("POST", "/api/auth/login", {"email": "a+UserManager@x.org", "password": pw})[0] == 401)
s, t3 = req("POST", "/api/system/test-accounts", token=A)
check("addresses are freed for regeneration, same password", s == 200 and t3["created"] == 38 and t3["password"] == pw, t3)

# Branding
b = req("GET", "/api/branding")[1]
check("branding is public with the default title", b["siteName"] == b["defaultSiteName"] and b["customSiteName"] is None and b["logoUrl"] is None, b)
check("non-SM can't change branding", req("PUT", "/api/branding", {"siteName": "X"}, S)[0] == 403)
check("emulated session can't change branding", req("PUT", "/api/branding", {"siteName": "X"}, E)[0] == 403)
check("bad color rejected", req("PUT", "/api/branding", {"colors": {"button": "red"}}, A)[0] == 400)
check("unknown color rejected", req("PUT", "/api/branding", {"colors": {"sparkle": "#123456"}}, A)[0] == 400)
check("SM saves title and colors", req("PUT", "/api/branding", {"siteName": "Troop 42", "colors": {"button": "#123456", "headerBackground": "#ABCDEF"}}, A)[0] == 204)
b = req("GET", "/api/branding")[1]
check("branding saved", b["siteName"] == "Troop 42" and b["colors"] == {"button": "#123456", "headerBackground": "#abcdef"}, b)
check("title used site-wide", req("GET", "/api/auth/providers")[1]["siteName"] == "Troop 42")
png = bytes([0x89]) + b"PNG\r\n\x1a\n" + bytes(64)
check("non-image logo rejected", req("POST", "/api/branding/logo", token=A, files={"file": ("logo.png", b"not an image", "image/png")})[0] == 400)
check("SVG with script rejected", req("POST", "/api/branding/logo", token=A, files={"file": ("x.svg", b"<svg><script>alert(1)</script></svg>", "image/svg+xml")})[0] == 400)
check("SM uploads logo", req("POST", "/api/branding/logo", token=A, files={"file": ("logo.png", png, "image/png")})[0] == 204)
check("logo is kept in the storage location", any(open(f, "rb").read() == png for f in site_files()), site_files())
b = req("GET", "/api/branding")[1]
check("logo served publicly", b["logoUrl"] and req("GET", b["logoUrl"], raw=True) == (200, png), b)
before = req("GET", "/api/branding")[1]
fb = before["features"]
check("messaging and equipment are on by default, messaging for every member type", fb == {"messaging": True, "equipment": True, "messagingUserTypes": 31, "healthUploads": True}, fb)
check("only a System Manager saves the features", req("PUT", "/api/branding/features", {"messaging": True, "equipment": True}, S)[0] == 403)
check("features save on their own, keeping the title and colors", req("PUT", "/api/branding/features", {"messaging": True, "equipment": True, "healthUploads": False}, A)[0] == 204
      and (lambda b: b["features"]["healthUploads"] is False and b["siteName"] == before["siteName"] and b["colors"] == before["colors"])(req("GET", "/api/branding")[1]))
check("...and back on", req("PUT", "/api/branding/features", {"messaging": True, "equipment": True, "healthUploads": True}, A)[0] == 204
      and req("GET", "/api/branding")[1]["features"]["healthUploads"] is True)
check("SM turns messaging off for scouts", req("PUT", "/api/branding", {"siteName": "Troop 42", "colors": {"button": "#123456"}, "features": {"messaging": True, "equipment": True, "messagingUserTypes": 30}}, A)[0] == 204
      and req("GET", "/api/branding")[1]["features"]["messagingUserTypes"] == 30)
s, b = req("GET", "/api/channels", token=S)
check("messaging off for scouts: a scout is refused", s == 404 and b["featureOff"] == "messaging" and "member type" in b["error"], (s, b))
check("messaging off for scouts: a guardian still has it", req("GET", "/api/channels", token=G)[0] == 200)
check("SM turns messaging back on for scouts", req("PUT", "/api/branding", {"siteName": "Troop 42", "colors": {"button": "#123456"}, "features": {"messaging": True, "equipment": True, "messagingUserTypes": 31}}, A)[0] == 204
      and req("GET", "/api/channels", token=S)[0] == 200)
check("SM turns messaging and equipment off", req("PUT", "/api/branding", {"siteName": "Troop 42", "colors": {"button": "#123456"}, "features": {"messaging": False, "equipment": False}}, A)[0] == 204)
s, b = req("GET", "/api/channels", token=A)
check("messaging off: channels refused", s == 404 and b["featureOff"] == "messaging", (s, b))
check("equipment off: equipment refused", req("GET", "/api/equipment", token=A)[0] == 404)
check("equipment off: event page lists no equipment", req("GET", f"/api/events/{eid}", token=A)[1]["equipment"] == [])
check("SM turns them back on", req("PUT", "/api/branding", {"siteName": "Troop 42", "colors": {"button": "#123456"}, "features": {"messaging": True, "equipment": True}}, A)[0] == 204
      and req("GET", "/api/channels", token=A)[0] == 200 and req("GET", "/api/equipment", token=A)[0] == 200)
check("SM removes logo", req("DELETE", "/api/branding/logo", token=A)[0] == 204 and req("GET", "/api/branding")[1]["logoUrl"] is None)

# Show-on / hide-after dates, and the end of RSVPs
import datetime as _dt
iso = lambda d: (_dt.datetime.now(_dt.timezone.utc) + _dt.timedelta(hours=d)).strftime("%Y-%m-%dT%H:%M:%SZ")
sched = {"title": "Coming soon", "description": "x", "audience": 0, "isPublic": True, "readRsvpRequired": False, "documentIds": [],
         "notify": True, "isPublished": True, "showOn": iso(48)}
s, b = req("POST", "/api/posts", sched, A); soon_id = b.get("id")
check("a post can wait for its show-on date", s == 200, b)
check("...hidden from members until then", all(p["id"] != soon_id for p in req("GET", "/api/posts", token=D)[1]) and req("GET", f"/api/posts/{soon_id}", token=D)[0] == 404)
check("...and from the public news", all(p["id"] != soon_id for p in req("GET", "/api/public/posts")[1]))
p_ = next((p for p in req("GET", "/api/posts", token=A)[1] if p["id"] == soon_id), None)
check("...while Content Writers see it, marked as not visible", p_ is not None and p_["isPublished"] is True and p_["isVisible"] is False and p_["showOn"], p_)
s, b = req("POST", "/api/posts", {**sched, "title": "Gone", "showOn": iso(-48), "hideAfter": iso(-1)}, A); gone_id = b.get("id")
check("a post is hidden after its hide-after date", s == 200 and all(p["id"] != gone_id for p in req("GET", "/api/posts", token=D)[1]))
check("hide-after must be after show-on", req("POST", "/api/posts", {**sched, "hideAfter": iso(24)}, A)[0] == 400)
check("moving show-on into the past shows it", req("PUT", f"/api/posts/{soon_id}", {**sched, "showOn": iso(-1)}, A)[0] == 204
      and any(p["id"] == soon_id for p in req("GET", "/api/posts", token=D)[1]))
for pid_ in (soon_id, gone_id): req("DELETE", f"/api/posts/{pid_}", token=A)

later = {**ev, "title": "Secret outing", "questions": [], "costs": [], "isPublished": True, "showOn": iso(48)}
s, b = req("POST", "/api/events", later, A); later_id = b.get("id")
check("an event can wait for its show-on date", s == 200 and all(e["id"] != later_id for e in req("GET", "/api/events", token=D)[1])
      and req("GET", f"/api/events/{later_id}", token=D)[0] == 404, b)
e_ = req("GET", f"/api/events/{later_id}", token=A)[1]
check("...Event Managers see it, marked as not visible", e_.get("isVisible") is False and e_.get("showOn"), e_)
check("...and nobody can RSVP through it", req("POST", f"/api/events/{later_id}/rsvp/{ids['D']}", {"status": 1}, D)[0] == 404)

just_over = {**ev, "title": "Just ended", "questions": [], "costs": [], "isPublished": True, "minRankId": None,
             "startDateTime": iso(-5), "endDateTime": iso(-2)}
s, b = req("POST", "/api/events", just_over, A); over_id = b.get("id")
e_ = next((e for e in req("GET", "/api/events", token=D)[1] if e["id"] == over_id), None)
check("an event stays under upcoming for 6 hours after it ends", e_ is not None and e_["ended"] is True and e_["rsvpOpen"] is False, e_)
check("...but nobody can RSVP to it, not even an Event Manager", req("POST", f"/api/events/{over_id}/rsvp/{ids['D']}", {"status": 1}, D)[0] == 403
      and req("POST", f"/api/events/{over_id}/rsvp/{ids['D']}", {"status": 1}, A)[0] == 403)
check("after the event an Event Manager can post event messages", req("GET", f"/api/events/{over_id}", token=A)[1]["permissions"]["postMessage"]
      and req("POST", f"/api/events/{over_id}/messages", {"message": "Thanks, everyone!", "expires": False}, A)[0] == 200)
check("...but not other members", req("POST", f"/api/events/{over_id}/messages", {"message": "x", "expires": False}, G)[0] == 403
      and req("GET", f"/api/events/{over_id}", token=G)[1]["permissions"]["postMessage"] is False)
s, b = req("POST", "/api/events", {**just_over, "title": "Long over", "startDateTime": iso(-12), "endDateTime": iso(-7)}, A); long_id = b.get("id")
check("after 6 hours it moves to past events", all(e["id"] != long_id for e in req("GET", "/api/events", token=D)[1])
      and any(e["id"] == long_id for e in req("GET", "/api/events?past=true", token=D)[1]))
for eid_ in (later_id, over_id, long_id): req("DELETE", f"/api/events/{eid_}", token=A)

# Attendance: Event Managers and the Event Master take it; members check themselves in when the event allows
att_ev = {**ev, "title": "Troop meeting", "questions": [], "costs": [], "isPublished": True, "minRankId": None,
          "startDateTime": iso(1), "endDateTime": iso(3), "attendanceEnabled": True, "selfCheckIn": True}
s, b = req("POST", "/api/events", att_ev, A); att_id = b.get("id")
check("an event can take attendance with self check-in", s == 200 and (lambda e: e["attendanceEnabled"] and e["selfCheckIn"] and e["selfCheckInOpen"])(req("GET", f"/api/events/{att_id}", token=D)[1]), b)
check("members can't see the attendance list", req("GET", f"/api/events/{att_id}/attendance", token=D)[0] == 403)
s, b = req("PUT", f"/api/events/{att_id}/attendance/{ids['D']}", {"present": True}, D)
check("a member checks themselves in", s == 200 and b["present"] is True and b["checkedInAt"], b)
check("...but can't check in someone else", req("PUT", f"/api/events/{att_id}/attendance/{ids['S']}", {"present": True}, D)[0] == 403)
check("an Event Manager marks someone present", req("PUT", f"/api/events/{att_id}/attendance/{ids['S']}", {"present": True}, A)[1]["present"] is True)
s, b = req("GET", f"/api/events/{att_id}/attendance", token=A)
byid = {p["userId"]: p for p in b.get("people", [])} if s == 200 else {}
check("the attendance list shows who's here and how", s == 200 and byid.get(ids['D'], {}).get("selfCheckIn") is True
      and byid.get(ids['S'], {}).get("recordedBy") == "Leader A" and all(o["id"] not in byid for o in b["others"]), b)
e_ = req("GET", f"/api/events/{att_id}", token=D)[1]
check("the event page shows your check-in", e_["myCheckIn"] and e_["canTakeAttendance"] is False and req("GET", f"/api/events/{att_id}", token=A)[1]["attendedCount"] == 2, e_)
s, csv_ = req("GET", f"/api/events/{att_id}/attendance?format=csv", token=A, raw=True)
check("attendance downloads as CSV", s == 200 and b"Scout S" in csv_ and b"Self check-in" in csv_, csv_[:200])
check("checking out again", req("PUT", f"/api/events/{att_id}/attendance/{ids['D']}", {"present": False}, D)[1]["present"] is False)
s, b = req("POST", "/api/events", {**att_ev, "title": "Later meeting", "startDateTime": iso(5), "endDateTime": iso(7)}, A); later_att = b.get("id")
check("self check-in opens 2 hours before the start", req("PUT", f"/api/events/{later_att}/attendance/{ids['D']}", {"present": True}, D)[0] == 400
      and req("PUT", f"/api/events/{later_att}/attendance/{ids['D']}", {"present": True}, A)[0] == 200)
s, b = req("POST", "/api/events", {**att_ev, "title": "Leaders only check-in", "selfCheckIn": False}, A); noself = b.get("id")
check("without self check-in, members can't check themselves in", req("PUT", f"/api/events/{noself}/attendance/{ids['D']}", {"present": True}, D)[0] == 403)
s, b = req("POST", "/api/events", {**att_ev, "title": "No attendance", "attendanceEnabled": False}, A); noatt = b.get("id")
check("events that don't take attendance refuse it", req("PUT", f"/api/events/{noatt}/attendance/{ids['D']}", {"present": True}, A)[0] == 400)
# The check-in station: any member runs one on a shared screen while check-in is open; people tap their name.
s, b = req("GET", f"/api/events/{att_id}/attendance/kiosk", token=G)
kby = {p["userId"]: p for p in b.get("people", [])} if s == 200 else {}
check("any member opens the check-in station, with every member's name", s == 200 and {ids[k] for k in "ADSG"} <= set(kby)
      and kby[ids['S']]["checkedInAt"] and kby[ids['S']]["canUndo"] is False and not kby[ids['D']]["checkedInAt"], b)
s, b = req("PUT", f"/api/events/{att_id}/attendance/kiosk/{ids['D']}", {"present": True}, G)
check("the station checks someone in", s == 200 and b["present"] is True and b["canUndo"] is True, b)
s, b = req("GET", f"/api/events/{att_id}/attendance", token=A)
check("...recorded as marked by whoever runs the station", s == 200 and {p["userId"]: p for p in b["people"]}[ids['D']]["recordedBy"] == "Guardian G", b)
check("the station can't undo a check-in it didn't make", req("PUT", f"/api/events/{att_id}/attendance/kiosk/{ids['S']}", {"present": False}, G)[0] == 403)
check("...but undoes its own (a tap on the wrong name)", req("PUT", f"/api/events/{att_id}/attendance/kiosk/{ids['D']}", {"present": False}, G)[1]["present"] is False)
check("the station is closed outside the check-in window", req("GET", f"/api/events/{later_att}/attendance/kiosk", token=G)[0] == 400
      and req("PUT", f"/api/events/{later_att}/attendance/kiosk/{ids['S']}", {"present": True}, G)[0] == 400
      and req("GET", f"/api/events/{later_att}/attendance/kiosk", token=A)[0] == 200)
check("there's no station without self check-in", req("GET", f"/api/events/{noself}/attendance/kiosk", token=A)[0] == 400
      and req("PUT", f"/api/events/{noself}/attendance/kiosk/{ids['S']}", {"present": True}, G)[0] == 400)
# Check-in links: the station without signing in, for a locked-down computer (Event Managers and the Event Master make them)
check("members can't make a check-in link", req("POST", f"/api/events/{att_id}/kiosk-link", {}, D)[0] == 403
      and req("GET", f"/api/events/{att_id}/kiosk-link", token=D)[0] == 403)
check("an event has no check-in link to start with", (lambda r: r[0] in (200, 204) and r[1] is None)(req("GET", f"/api/events/{att_id}/kiosk-link", token=A)))
s, kl = req("POST", f"/api/events/{att_id}/kiosk-link", {}, A)
ktok = kl.get("link", "").rsplit("/", 1)[-1] if s == 200 else ""
check("an Event Manager makes a check-in link", s == 200 and kl["link"].startswith("/checkin/") and kl["expiresAt"], kl)
check("...and gets the same link back", req("GET", f"/api/events/{att_id}/kiosk-link", token=A)[1]["link"] == kl["link"]
      and req("POST", f"/api/events/{att_id}/kiosk-link", {}, A)[1]["link"] == kl["link"])
s, st = req("GET", f"/api/kiosk/{ktok}")
kp = {p["userId"]: p for p in st.get("people", [])} if s == 200 else {}
check("the link opens the station without signing in", s == 200 and st["title"] == "Troop meeting" and {ids[k] for k in "ADSG"} <= set(kp)
      and all("email" not in p for p in st["people"]), st)
s, b = req("PUT", f"/api/kiosk/{ktok}/attendance/{ids['G']}", {"present": True})
check("the link checks someone in", s == 200 and b["present"] is True, b)
check("...recorded as marked by whoever made the link", {p["userId"]: p for p in req("GET", f"/api/events/{att_id}/attendance", token=A)[1]["people"]}[ids['G']]["recordedBy"] == "Leader A")
check("the link checks someone out", req("PUT", f"/api/kiosk/{ktok}/attendance/{ids['G']}", {"present": False})[1]["present"] is False)
check("a member without a photo has none to show", req("GET", f"/api/kiosk/{ktok}/photos/{ids['G']}")[0] == 404)
check("a wrong link opens nothing", req("GET", "/api/kiosk/not-a-real-token")[0] == 404
      and req("PUT", f"/api/kiosk/not-a-real-token/attendance/{ids['G']}", {"present": True})[0] == 404)
check("the link can't be used on other endpoints", req("GET", f"/api/events/{att_id}/attendance", headers={"Authorization": "Bearer " + ktok})[0] == 401)
check("members can't email the link", req("POST", f"/api/events/{att_id}/kiosk-link/send", {"emails": ["setup@x.org"]}, D)[0] == 403)
check("sending needs a valid address", req("POST", f"/api/events/{att_id}/kiosk-link/send", {"emails": ["not an email"]}, A)[0] == 400
      and req("POST", f"/api/events/{att_id}/kiosk-link/send", {"emails": []}, A)[0] == 400)
check("an Event Manager emails the link", (lambda r: r[0] == 200 and r[1]["sent"] == 2)(req("POST", f"/api/events/{att_id}/kiosk-link/send", {"emails": ["setup@x.org"], "userIds": [ids['D']]}, A)))
s, kl2 = req("POST", f"/api/events/{att_id}/kiosk-link", {"renew": True}, A)
check("a new link replaces the old one", s == 200 and kl2["link"] != kl["link"] and req("GET", f"/api/kiosk/{ktok}")[0] == 404
      and req("GET", f"/api/kiosk/{kl2['link'].rsplit('/', 1)[-1]}")[0] == 200, kl2)
check("turning the link off stops it", req("DELETE", f"/api/events/{att_id}/kiosk-link", token=A)[0] == 204
      and req("GET", f"/api/kiosk/{kl2['link'].rsplit('/', 1)[-1]}")[0] == 404 and req("GET", f"/api/events/{att_id}/kiosk-link", token=A)[1] is None)
check("no check-in link for an event without attendance", req("POST", f"/api/events/{noatt}/kiosk-link", {}, A)[0] == 400)
for eid_ in (att_id, later_att, noself, noatt): req("DELETE", f"/api/events/{eid_}", token=A)

# Calendar feeds (iCalendar): a private feed per member (the token is the key) and a public feed per unit
s, b = req("GET", "/api/calendar/token", token=D); cal_token = b.get("token", "")
check("a member gets a private calendar feed address", s == 200 and len(cal_token) >= 40, b)
check("...the same one each time", req("GET", "/api/calendar/token", token=D)[1]["token"] == cal_token)
s, b = req("POST", "/api/events", {**ev, "title": "Hidden draft trip", "questions": [], "costs": [], "isPublished": False}, A); draft_id = b.get("id")
s, ics = req("GET", f"/api/calendar/feed/{cal_token}.ics", raw=True)
ics_t = ics.decode("utf-8") if isinstance(ics, bytes) else ""
check("the feed opens without signing in, as iCalendar", s == 200 and ics_t.startswith("BEGIN:VCALENDAR\r\n") and ics_t.endswith("END:VCALENDAR\r\n")
      and "BEGIN:VEVENT" in ics_t and re.search(r"SUMMARY:\[[^\]]+\] Campout", ics_t), ics_t[:300])
check("...with the member's events but not drafts", "Hidden draft trip" not in ics_t)
check("...and lines folded to 75 octets", all(len(l.encode()) <= 75 for l in ics_t.split("\r\n")))
check("a wrong feed address finds nothing", req("GET", "/api/calendar/feed/not-a-real-token.ics", raw=True)[0] == 404)
s, pub = req("GET", "/api/calendar/public.ics", raw=True)
check("the public feed has only public events", s == 200 and b"BEGIN:VCALENDAR" in pub and b"SUMMARY:Campout" not in pub, pub[:200])
new_token = req("POST", "/api/calendar/token/reset", token=D)[1]["token"]
check("a new address stops the old one", new_token != cal_token and req("GET", f"/api/calendar/feed/{cal_token}.ics", raw=True)[0] == 404
      and req("GET", f"/api/calendar/feed/{new_token}.ics", raw=True)[0] == 200)
req("DELETE", f"/api/events/{draft_id}", token=A)
g_token = req("GET", "/api/calendar/token", token=G)[1]["token"]
check("each member has their own feed address", g_token != new_token)
s, gics = req("GET", f"/api/calendar/feed/{g_token}.ics", raw=True)
gics_t = gics.decode("utf-8") if isinstance(gics, bytes) else ""
check("a guardian's feed is named for them and shows their youth member's response",
      s == 200 and "X-WR-CALNAME:" in gics_t and "Guardian G" in gics_t and "Scout S:" in gics_t.replace("\r\n ", ""), gics_t[:600])
def vevent(cal, title):
    """The unfolded VEVENT whose summary ends with this title (after any [RSVP] prefix)."""
    flat = cal.replace("\r\n ", "")
    return next((v for v in flat.split("BEGIN:VEVENT")[1:] if re.search(r"SUMMARY:(\[[^\]]+\] )?" + re.escape(title) + "\r\n", v)), "")
RSVP_PREFIX = r"\[(Yes|No|Want to|Interested|No response)\] "
gcamp = vevent(gics_t, "Campout")
check("a guardian's event lists their youth member's response",
      "RSVPs:" in gcamp and re.search(r"Scout S: (Yes|No|Want to|Interested|No response)", gcamp), gcamp[:600])
check("...with no response prefix of their own when the event doesn't ask for them",
      "SUMMARY:Campout\r\n" in gcamp and "Guardian G: " not in gcamp, gcamp[:400])
check("the feed's descriptions are HTML (and X-ALT-DESC for Outlook)", re.search(r"DESCRIPTION:<p><b>RSVPs:</b><br>", gcamp)
      and "X-ALT-DESC;FMTTYPE=text/html:<html><body>" in gcamp and "Open the event" in gcamp, gcamp[:800])
_, aics = req("GET", f"/api/calendar/feed/{g_token}.ics", raw=True, headers={"User-Agent": "iOS/17.5 (21F79) dataaccessd/1.0"})
acamp = vevent(aics.decode("utf-8"), "Campout")
check("...but plain text for Apple Calendar, which shows the tags", re.search(r"DESCRIPTION:RSVPs:\\n", acamp)
      and "DESCRIPTION:<" not in acamp and "X-ALT-DESC" in acamp, acamp[:800])
s, b = req("GET", f"/api/calendar/token?userId={ids['S']}", token=G)
s_token = b.get("token", "") if isinstance(b, dict) else ""
check("a guardian gets their youth member's calendar address", s == 200 and len(s_token) >= 40 and s_token not in (g_token, new_token), b)
check("...the youth member's own one", req("GET", "/api/calendar/token", token=S)[1]["token"] == s_token)
cal_other = (req("GET", f"/api/calendar/token?userId={ids['S']}", token=D)[0], req("GET", f"/api/calendar/token?userId={ids['D']}", token=G)[0])
check("...but not someone else's", cal_other == (403, 403), cal_other)
s, sics = req("GET", f"/api/calendar/feed/{s_token}.ics", raw=True)
sics_t = sics.decode("utf-8") if isinstance(sics, bytes) else ""
check("the youth member's feed is theirs, starting each event with their RSVP", s == 200 and "Scout S" in sics_t
      and re.search("SUMMARY:" + RSVP_PREFIX + "Campout", vevent(sics_t, "Campout")), sics_t[:500])
s, b = req("POST", f"/api/calendar/token/reset?userId={ids['S']}", token=G)
check("a guardian can give their youth member's calendar a new address", s == 200 and b["token"] != s_token
      and req("GET", f"/api/calendar/feed/{s_token}.ics", raw=True)[0] == 404)
cal_other = req("POST", f"/api/calendar/token/reset?userId={ids['S']}", token=D)
check("...but not someone else's", cal_other[0] == 403, cal_other)
check("a deactivated member's feed has only public events", req("PUT", f"/api/users/{ids['D']}/active", {"isActive": False}, A)[0] in (200, 204)
      and (lambda r: r[0] == 200 and b"SUMMARY:Campout" not in r[1] and b"(public)" in r[1])(req("GET", f"/api/calendar/feed/{new_token}.ics", raw=True)))
req("PUT", f"/api/users/{ids['D']}/active", {"isActive": True}, A)
D = req("POST", "/api/auth/login", {"email": "d@x.org", "password": "Password1234"})[1]["token"]  # deactivating signed D out

# Pages: posts shown at /pages/{slug}, or (no slug) at the top of the home page
page = {"title": "About us", "description": "We meet on Tuesdays.", "audience": 0, "isPublic": True, "readRsvpRequired": False,
        "documentIds": [], "notify": False, "isPublished": True, "isPage": True, "pageSlug": "About-Us"}
s, b = req("POST", "/api/posts", page, A); about_id = b.get("id")
check("a Content Writer makes a page (slug stored lowercase)", s == 200 and req("GET", f"/api/posts/{about_id}", token=A)[1]["pageSlug"] == "about-us", b)
check("a page's slug is unique", req("POST", "/api/posts", {**page, "title": "Copy"}, A)[0] == 400)
check("a badly shaped page slug is refused", req("POST", "/api/posts", {**page, "pageSlug": "-bad slug-"}, A)[0] == 400)
s, b = req("GET", "/api/pages/about-us")
check("a public page opens without signing in", s == 200 and b["title"] == "About us" and b["description"] == "We meet on Tuesdays.", b)
s, b = req("POST", "/api/posts", {**page, "title": "Members info", "isPublic": False, "pageSlug": "members-info"}, A)
check("a members-only page is hidden from visitors", req("GET", "/api/pages/members-info")[0] == 404)
check("...and open to members", req("GET", "/api/pages/members-info", token=D)[0] == 200)
check("the list of pages shows what you can see", {p["pageSlug"] for p in req("GET", "/api/pages")[1]} == {"about-us"}
      and {p["pageSlug"] for p in req("GET", "/api/pages", token=D)[1]} >= {"about-us", "members-info"})
s, b = req("POST", "/api/posts", {**page, "title": "Welcome block", "pageSlug": None}, A); home_id = b.get("id")
check("a page without a slug is home page content", s == 200 and [p["title"] for p in req("GET", "/api/pages/home")[1]] == ["Welcome block"])
check("pages aren't in members' post list", not any(p.get("isPage") for p in req("GET", "/api/posts", token=D)[1]))
check("...but Content Writers see them there to edit", {p["id"] for p in req("GET", "/api/posts", token=A)[1] if p["isPage"]} >= {about_id, home_id})
check("pages aren't in the public news", all(p["id"] not in (about_id, home_id) for p in req("GET", "/api/public/posts")[1]))
check("a draft page is hidden", req("PUT", f"/api/posts/{about_id}", {**page, "isPublished": False}, A)[0] == 204 and req("GET", "/api/pages/about-us")[0] == 404)
check("turning a page back into a post clears its slug", req("PUT", f"/api/posts/{about_id}", {**page, "isPage": False}, A)[0] == 204
      and req("GET", f"/api/posts/{about_id}", token=A)[1]["pageSlug"] is None and req("GET", "/api/pages/about-us")[0] == 404)

# Sample content
check("non-SM can't add sample content", req("POST", "/api/system/sample-content", token=S)[0] == 403)
s, b = req("POST", "/api/system/sample-content", token=A)
check("sample events and posts added", s == 200 and b == {"events": 3, "posts": 3}, b)
check("sample content isn't duplicated", req("POST", "/api/system/sample-content", token=A)[1] == {"events": 0, "posts": 0})
titles = [e["title"] for e in req("GET", "/api/events", token=A)[1]]
check("sample events listed", "Spring Campout at Lorem Lake" in titles and "Court of Honor" in titles, titles)
check("sample public post visible anonymously", any(p["title"] == "Welcome to the new season" for p in req("GET", "/api/public/posts")[1]))

# Scoutbook sync (packs and troops; these checks never contact Scoutbook)
check("Scoutbook sync is only for User Managers and System Managers", req("GET", "/api/scoutbook/session", token=S)[0] == 403
      and req("POST", "/api/scoutbook/lookup", {"memberId": "1", "organizationGuid": "00000000-0000-0000-0000-000000000000"}, S)[0] == 403)
check("...not signed in to Scoutbook yet", req("GET", "/api/scoutbook/session", token=A)[1] == {"signedIn": False, "userId": None, "expiresAt": None})
check("...sign-in needs a username and password", req("POST", "/api/scoutbook/sign-in", {"username": "x"}, A)[0] == 400)
check("...a lookup needs a member ID and a unit", req("POST", "/api/scoutbook/lookup", {"memberId": ""}, A)[0] == 400
      and req("POST", "/api/scoutbook/lookup", {"memberId": "1", "organizationGuid": "not-a-guid"}, A)[0] == 400)
s, b = req("POST", "/api/scoutbook/lookup", {"memberId": "1", "organizationGuid": "00000000-0000-0000-0000-000000000000"}, A)
check("...and a Scoutbook sign-in", s == 400 and "Sign in again" in b["error"], b)
check("only User and System Managers sync a Member Record", req("POST", "/api/scoutbook/sync", {"memberId": "1", "organizationGuid": "00000000-0000-0000-0000-000000000000"}, S)[0] == 403)
check("...which also needs a Scoutbook sign-in", req("POST", "/api/scoutbook/sync", {"memberId": "1", "organizationGuid": "00000000-0000-0000-0000-000000000000"}, A)[0] == 400)
check("no Member Record on a profile card until one is synced", req("GET", f"/api/users/{ids['S']}/card", token=G)[1].get("memberRecord") is None)
check("only User and System Managers sync everyone", req("POST", "/api/scoutbook/sync-all", {"organizationGuid": "00000000-0000-0000-0000-000000000000"}, S)[0] == 403)
check("...which needs a unit and a Scoutbook sign-in", req("POST", "/api/scoutbook/sync-all", {"organizationGuid": "x"}, A)[0] == 400
      and req("POST", "/api/scoutbook/sync-all", {"organizationGuid": "00000000-0000-0000-0000-000000000000"}, A)[0] == 400)
req("PUT", f"/api/users/{ids['D']}/roles", [UM], A)   # D: User Manager only, for a moment
check("a User Manager (not System Manager) can use Scoutbook sync", req("GET", "/api/scoutbook/session", token=D)[0] == 200
      and req("POST", "/api/scoutbook/sync", {"memberId": "1", "organizationGuid": "00000000-0000-0000-0000-000000000000"}, D)[0] == 400)
req("PUT", f"/api/users/{ids['D']}/roles", [UM, SM], A)
check("the old Scoutbook test address is gone", req("GET", "/api/scoutbook-test/session", token=A)[0] == 404)
lk_type = req("GET", "/api/lookups", token=A)[1]["unitTypeInfo"]
check("the unit's type comes with its features", lk_type["key"] == "troop" and lk_type["features"]["scoutbookSync"] is True
      and lk_type["ranks"]["key"] == "scouts", lk_type)
types = {t["key"]: t for t in req("GET", "/api/units/types")[1]}
check("unit types are listed publicly: troop, pack, district and custom", all(k in types and types[k]["offered"] for k in ("troop", "pack", "district", "custom"))
      and types["district"]["id"] == 5 and types["district"]["features"]["scoutbookSync"] is False and types["pack"]["youthEmail"] is False, list(types))

# The user menu's link to another site
br = req("GET", "/api/branding")[1]
check("a troop links to Scoutbook in the user menu by default", br["externalLink"] == {"label": "Scoutbook", "url": "https://advancements.scouting.org/"}
      and br["externalLinkSetting"] == "default" and br["defaultExternalLink"] == br["externalLink"], br.get("externalLink"))
check("only a System Manager changes the link", req("PUT", "/api/branding/external-link", {"mode": "none"}, S)[0] == 403)
check("a custom link needs a name and a web address", req("PUT", "/api/branding/external-link", {"mode": "custom", "label": "X", "url": "javascript:alert(1)"}, A)[0] == 400
      and req("PUT", "/api/branding/external-link", {"mode": "custom", "label": "", "url": "https://example.org"}, A)[0] == 400
      and req("PUT", "/api/branding/external-link", {"mode": "sideways"}, A)[0] == 400)
s, b = req("PUT", "/api/branding/external-link", {"mode": "custom", "label": "Council site", "url": "https://council.example.org/"}, A)
check("the unit sets its own link", s == 200 and req("GET", "/api/branding")[1]["externalLink"] == {"label": "Council site", "url": "https://council.example.org/"}, b)
check("...or none", req("PUT", "/api/branding/external-link", {"mode": "none"}, A)[0] == 200 and req("GET", "/api/branding")[1]["externalLink"] is None)
check("...or back to the default", req("PUT", "/api/branding/external-link", {"mode": "default"}, A)[0] == 200
      and req("GET", "/api/branding")[1]["externalLink"]["label"] == "Scoutbook")
# The user menu's Links section: that link, then the unit's other links
check("no other links at first", req("GET", "/api/branding")[1]["menuLinks"] == [] and [l["label"] for l in req("GET", "/api/branding")[1]["links"]] == ["Scoutbook"])
check("only a System Manager sets the other links", req("PUT", "/api/branding/menu-links", {"links": []}, S)[0] == 403)
check("each link needs a name and a web address", req("PUT", "/api/branding/menu-links", {"links": [{"label": "", "url": "https://a.example/"}]}, A)[0] == 400
      and req("PUT", "/api/branding/menu-links", {"links": [{"label": "X", "url": "javascript:alert(1)"}]}, A)[0] == 400
      and req("PUT", "/api/branding/menu-links", {"links": [None]}, A)[0] == 400)
check("at most 20 links", req("PUT", "/api/branding/menu-links", {"links": [{"label": f"L{i}", "url": "https://a.example/"} for i in range(21)]}, A)[0] == 400)
s, b = req("PUT", "/api/branding/menu-links", {"links": [{"label": "Council", "url": "https://council.example.org/"}, {"label": "Photos", "url": "https://photos.example.org/troop"}]}, A)
check("other links are saved in order, after the default link", s == 200 and [l["label"] for l in req("GET", "/api/branding")[1]["links"]] == ["Scoutbook", "Council", "Photos"], b)
check("...and can all be removed", req("PUT", "/api/branding/menu-links", {"links": []}, A)[0] == 200 and req("GET", "/api/branding")[1]["menuLinks"] == [])
check("non-SM can't add sample equipment", req("POST", "/api/system/sample-equipment", token=S)[0] == 403)
s, b = req("POST", "/api/system/sample-equipment", token=A)
check("sample equipment added and attached to the campout", s == 200 and b == {"items": 12, "attachedToCampout": 5}, b)
check("sample equipment isn't duplicated", req("POST", "/api/system/sample-equipment", token=A)[1] == {"items": 0, "attachedToCampout": 0})
gear = req("GET", "/api/equipment", token=A)[1]
check("sample equipment listed", sum(1 for g in gear if (g.get("assetTag") or "").startswith("T-0")) == 3, gear[:3])
sample = {g["assetTag"]: g for g in gear}
check("sample gear has types; tents are members' checkout gear, the canoe is unit equipment",
      sample["T-01"]["type"] == "Tent" and sample["T-01"]["memberCheckout"] and sample["CN-01"]["type"] == "Boat" and not sample["CN-01"]["memberCheckout"], sample.get("T-01"))

# Invitations
import urllib.parse
tok = lambda link: urllib.parse.parse_qs(urllib.parse.urlparse(link).query)["invite"][0]
check("an invitation needs the new member's type", req("POST", "/api/invitations", {"email": "inv1@x.org"}, G)[0] == 400)
check("...the same as the sender's or less (a Unit Adult can't invite a leader)",
      req("POST", "/api/invitations", {"email": "inv1@x.org", "userType": 4}, G)[0] == 403)
s, b = req("POST", "/api/invitations", {"email": "inv1@x.org", "displayName": "Invited One", "userType": 2}, G)
check("any member can invite", s == 200 and b["link"].startswith("/register?invite="), b); t1 = tok(b["link"])
li = req("GET", f"/api/invitations/lookup?token={urllib.parse.quote(t1)}")[1]
check("invite lookup is public, with the member type", li["email"] == "inv1@x.org" and li["invitedBy"] == "Guardian G" and li["autoApprove"] is False
      and li["userType"] == 2, li)
check("signing up can't change the invitation's member type", req("POST", "/api/auth/register", {"email": "inv1@x.org", "password": "Password1234",
      "displayName": "X", "userType": 16, "invite": t1})[0] == 400)
check("invite only for the invited address", req("POST", "/api/auth/register", {"email": "other@x.org", "password": "Password1234", "displayName": "X", "userType": 2, "invite": t1})[0] == 400)
s, b = req("POST", "/api/auth/register", {"email": "inv1@x.org", "password": "Password1234", "displayName": "Invited One", "userType": 2, "invite": t1})
check("member's invitee still needs approval", s == 200 and b["pendingApproval"] is True and me(b["token"])["isApproved"] is False, b)
I1 = b["token"]
check("invite can't be reused", req("POST", "/api/auth/register", {"email": "inv1@x.org", "password": "Password1234", "displayName": "Again", "userType": 2, "invite": t1})[0] == 400)
check("pending member can't invite", req("POST", "/api/invitations", {"email": "zz@x.org", "userType": 2}, I1)[0] == 403)
s, b = req("POST", "/api/invitations", {"email": "inv2@x.org", "userType": 2}, A)
check("manager's invitation approves on sign-up", s == 200 and req("GET", f"/api/invitations/lookup?token={urllib.parse.quote(tok(b['link']))}")[1]["autoApprove"] is True, b)
s, b = req("POST", "/api/auth/register", {"email": "inv2@x.org", "password": "Password1234", "displayName": "Invited Two", "userType": 2, "invite": tok(b["link"])})
check("manager's invitee is approved straight away", s == 200 and b["pendingApproval"] is False and me(b["token"])["isApproved"] is True
      and req("GET", "/api/events", token=b["token"])[0] == 200, b)
check("can't invite an existing member", req("POST", "/api/invitations", {"email": "g@x.org", "userType": 2}, A)[0] == 400)
s, b = req("POST", "/api/invitations", {"email": "inv3@x.org", "userType": 4}, A); t3 = tok(b["link"])
check("a leader can invite a leader", s == 200, b)
check("revoke an invitation", req("DELETE", f"/api/invitations/{b['id']}", token=A)[0] == 204
      and req("GET", f"/api/invitations/lookup?token={urllib.parse.quote(t3)}")[0] == 404)
check("members see only their invitations", [i["email"] for i in req("GET", "/api/invitations", token=G)[1]] == ["inv1@x.org"])
check("managers see all invitations", {"inv1@x.org", "inv2@x.org"} <= {i["email"] for i in req("GET", "/api/invitations", token=A)[1]})
check("others can't revoke your invitation", req("DELETE", f"/api/invitations/{b['id']}", token=G)[0] in (403, 404))
# Copying an invitation's link again from the list (the same link that was emailed)
s, b = req("POST", "/api/invitations", {"email": "inv4@x.org", "userType": 1}, G); inv4, link4 = b.get("id"), b.get("link")
row4 = next((i for i in req("GET", "/api/invitations", token=G)[1] if i["id"] == inv4), {})
check("an open invitation's link can be copied from the list", row4.get("canCopyLink") is True, row4)
# A copied link is the token wrapped with the server's keys ("~..."), not the emailed token: it opens the same invitation,
# but signing up with it doesn't prove the address (whoever copied it saw it too).
invite_of = lambda link: req("GET", "/api/invitations/lookup?token=" + urllib.parse.quote(link.split("invite=", 1)[1]))[1]
copied4 = req("GET", f"/api/invitations/{inv4}/link", token=G)[1].get("link", "")
check("...as a shared link that opens the same invitation, not the emailed token",
      copied4.startswith("/register?invite=~") and invite_of(copied4).get("email") == "inv4@x.org", (copied4, invite_of(copied4)))
check("a manager can copy it too", invite_of(req("GET", f"/api/invitations/{inv4}/link", token=A)[1].get("link", "invite=x")).get("email") == "inv4@x.org")
check("other members can't copy someone's invitation link", req("GET", f"/api/invitations/{inv4}/link", token=S)[0] == 403)
s, b = req("POST", f"/api/invitations/{inv4}/resend", token=G)
check("after a resend, the old link stops working and the copied one is for the new token", s == 200 and b["link"] != link4
      and req("GET", "/api/invitations/lookup?token=" + urllib.parse.quote(link4.split("invite=", 1)[1]))[0] >= 400
      and invite_of(req("GET", f"/api/invitations/{inv4}/link", token=G)[1]["link"]).get("email") == "inv4@x.org", b)
link4 = b["link"]
used = next(i for i in req("GET", "/api/invitations", token=A)[1] if i["email"] == "inv1@x.org")
check("a used invitation's link can't be copied", not used["canCopyLink"] and req("GET", f"/api/invitations/{used['id']}/link", token=A)[0] == 400, used)
# Approving everyone who registers (off by default)
check("new members wait for approval by default", req("GET", "/api/system/sign-in", token=A)[1]["autoApprove"] is False
      and req("GET", "/api/invitations/settings", token=G)[1]["unitAutoApprove"] is False)
check("only System Managers change it", req("PUT", "/api/system/registration", {"autoApprove": True}, G)[0] == 403)
check("a System Manager turns on automatic approval", req("PUT", "/api/system/registration", {"autoApprove": True}, A)[0] == 204
      and req("GET", "/api/system/sign-in", token=A)[1]["autoApprove"] is True)
check("...so a member's invitation now says it's approved on sign-up", req("GET", f"/api/invitations/lookup?token={urllib.parse.quote(tok(link4))}")[1]["autoApprove"] is True)
s, b = req("POST", "/api/auth/register", {"email": "auto1@x.org", "password": "Password1234", "displayName": "Auto One", "userType": 2})
check("someone who registers is approved straight away", s == 200 and b["pendingApproval"] is False and me(b["token"])["isApproved"] is True
      and req("GET", "/api/events", token=b["token"])[0] == 200, b)
s, b = req("POST", "/api/auth/register", {"email": "auto-leader@x.org", "password": "Password1234", "displayName": "Auto Leader", "userType": 4,
                                          "dateOfBirth": "1980-01-01", "gender": "Male"})
check("...but a registered leader still waits for a User Manager", s == 200 and b["pendingApproval"] is True, b)
s, b = req("POST", "/api/auth/register", {"email": "auto-ext@x.org", "password": "Password1234", "displayName": "Auto Ext", "userType": 8})
check("...an external registered leader too", s == 200 and b["pendingApproval"] is True, b)
req("PUT", "/api/system/registration", {"autoApprove": False}, A)
s, b = req("POST", "/api/auth/register", {"email": "auto2@x.org", "password": "Password1234", "displayName": "Auto Two", "userType": 2})
check("turned off again, new members wait for approval", s == 200 and b["pendingApproval"] is True, b)
req("DELETE", f"/api/invitations/{inv4}", token=G)

check("non-SM can't add sample channels", req("POST", "/api/system/sample-channels", token=S)[0] == 403)
s, b = req("POST", "/api/system/sample-channels", token=A)
check("sample channels added with messages", s == 200 and b["channels"] == 3 and b["messages"] == 18 and b["skipped"] == [], b)
check("sample channels aren't duplicated", req("POST", "/api/system/sample-channels", token=A)[1]["channels"] == 0)
mine = [c for c in req("GET", "/api/channels", token=A)[1] if c["name"] == "Spring Campout Planning"]
check("sample channel has members, messages, and works", len(mine) == 1 and mine[0]["memberCount"] >= 3 and not mine[0]["isDisabled"]
      and len(req("GET", f"/api/channels/{mine[0]['id']}/messages", token=A)[1]) == 6, mine)
s, b = req("DELETE", "/api/system/sample-channels", token=A)
check("remove sample channels", s == 200 and b == {"channels": 3}
      and not any(c["name"] == "Spring Campout Planning" for c in req("GET", "/api/channels", token=A)[1]), b)
check("non-SM can't remove sample content", req("DELETE", "/api/system/sample-content", token=S)[0] == 403)
req("POST", "/api/events", {"title": "Court of Honor", "description": "Our real one", "startDateTime": "2027-05-01T23:00:00Z", "endDateTime": "2027-05-02T01:00:00Z", "rsvpUserTypes": 7, "isPublic": False, "driversNeeded": False}, A)
s, b = req("DELETE", "/api/system/sample-content", token=A)
check("remove sample events and posts", s == 200 and b == {"events": 3, "posts": 3}, b)
titles = [e["title"] for e in req("GET", "/api/events", token=A)[1]]
check("sample events gone, a real event with the same title kept", "Spring Campout at Lorem Lake" not in titles and titles.count("Court of Honor") == 1, titles)
check("sample posts gone", not any(p["title"] == "Welcome to the new season" for p in req("GET", "/api/public/posts")[1]))
s, b = req("DELETE", "/api/system/sample-equipment", token=A)
check("remove sample equipment", s == 200 and b == {"items": 12}, b)
check("sample equipment gone", not any((g.get("assetTag") or "") == "T-01" for g in req("GET", "/api/equipment", token=A)[1]))
check("sample content can be added again (skipping the real Court of Honor)", req("POST", "/api/system/sample-content", token=A)[1] == {"events": 2, "posts": 3}
      and req("POST", "/api/system/sample-equipment", token=A)[1]["items"] == 12)

# Deleting your own account
req("PUT", "/api/branding/features", {"messaging": True, "equipment": True, "healthUploads": True}, A)
X = reg("del@x.org", "Leaving Leader", 4)
xid = me(X)["id"]
req("POST", f"/api/users/{xid}/approve", token=A)
req("PUT", f"/api/users/{xid}/profile", {"displayName": "Leaving Leader", "phone": "555-0100", "address": "1 Main St", "timeZone": "America/Chicago",
    "dateOfBirth": "1980-01-01", "gender": "Female", "scoutAccountId": "12345", "allergies": "peanuts"}, X)
xphoto = req("POST", f"/api/users/{xid}/photo", token=X, files={"file": ("me.jpg", jpg, "image/jpeg")})[1]["photoDocumentId"]
s, _ = req("POST", f"/api/users/{xid}/health-document", token=X, files={"file": ("h.pdf", pdf, "application/pdf"), "completedOn": "2026-01-15",
    "typeId": str(HF["A/B/C"]), "storageAuthorized": "true"})
xhealth = req("GET", f"/api/users/{xid}", token=A)[1].get("healthDocumentId") or req("GET", f"/api/users/{xid}", token=X)[1].get("healthDocumentId")
req("PUT", f"/api/users/{xid}/positions", [sm_pos["id"]], A)
req("POST", f"/api/users/{xid}/awards", {"awardId": eagle}, A)
req("POST", f"/api/users/{ids['S']}/relationships", {"relatedUserId": xid, "type": 2}, A)
check("deleting your account needs your identity confirmed", (lambda r: r[0] == 403 and r[1].get("reauthRequired"))(req("DELETE", "/api/users/me", token=X)))
check("...not a stale or someone else's confirmation", req("DELETE", "/api/users/me", token=X, headers=confirm(G))[0] == 403)
check("...and not while emulating", req("DELETE", "/api/users/me", token=E)[0] == 403)
s, _ = req("DELETE", "/api/users/me", token=X, headers=confirm(X))
check("a member deletes their account", s == 204, s)
xu = req("GET", f"/api/users/{xid}", token=A)[1]
check("...keeping only their email and display name", xu["email"] == "del@x.org" and xu["displayName"] == "Leaving Leader" and xu["isActive"] is False
      and not any(xu.get(k) for k in ("phone", "address", "dateOfBirth", "gender", "scoutAccountId", "allergies", "timeZone", "photoDocumentId",
                                       "healthDocumentId", "healthDocumentDate", "rank", "unit")), xu)
check("...with no positions, awards, roles or family links", xu["positions"] == [] and xu["awards"] == [] and xu["roles"] == []
      and xid not in [x["userId"] for x in req("GET", f"/api/users/{ids['S']}", token=A)[1]["emergencyContacts"]], xu)
check("...their photo and health form are gone", req("GET", f"/api/documents/{xphoto}?inline=true", token=A)[0] == 404
      and (xhealth is None or req("GET", f"/api/documents/{xhealth}", token=A, headers=confirm(A))[0] == 404) and s == 204)
check("...they're signed out and can't sign in again", req("GET", "/api/auth/me", token=X)[0] == 401
      and req("POST", "/api/auth/login", {"email": "del@x.org", "password": "Password1234"})[0] in (400, 401, 403))
check("...and it's in the activity log", any(l["action"] == "AccountDeleted" and l["entityId"] == xid for l in req("GET", "/api/audit?take=50", token=A)[1]["rows"]))

# Adding a password (accounts that sign in only with a social login)
s, b = req("POST", "/api/auth/password", {"password": "AnotherPassword99"}, A)
check("adding a password to an account that has one is refused", s in (400, 403), b)
check("an account with a password can't add another", req("POST", "/api/auth/password", {"password": "AnotherPassword99"}, A, headers=confirm(A))[0] == 400)

# Site reset
check("non-SM can't reset", req("POST", "/api/system/reset", {"removeMembers": False}, S, headers=confirm(S))[0] == 403)
s, b = req("POST", "/api/system/reset", {"removeMembers": False}, A)
check("reset needs the identity confirmed", s == 403 and b.get("reauthRequired"), b)
check("emulated session can't reset", req("POST", "/api/system/reset", {"removeMembers": False}, E, headers=confirm(E))[0] == 403)
s, b = req("POST", "/api/system/reset", {"removeMembers": False}, A, headers=confirm(A))
check("reset content", s == 200 and b["counts"]["equipment"] >= 12 and b["counts"]["events"] >= 1 and b["counts"]["documents"] >= 1 and b["filesFailed"] == 0, b)
check("events gone", req("GET", f"/api/events/{eid}", token=A)[0] == 404)
check("posts gone", req("GET", f"/api/posts/{pid}", token=A)[0] == 404)
docs_left = [f for f in glob.glob(os.environ.get("STORAGE_DIR", "./data/storage") + "/**/*", recursive=True)
             if os.path.isfile(f) and not SITE_DIR.search(f) and "config" + os.sep + "unit-types" not in f.replace("/", os.sep)]
check("stored documents deleted, site images and unit type files kept", not docs_left and site_files(), docs_left)
check("members kept", me(G)["id"] == ids["G"])
s, b = req("POST", "/api/system/reset", {"removeMembers": True}, A, headers=confirm(A))
check("reset with members", s == 200 and b["counts"]["members"] >= 1, b)
check("other members gone", req("GET", "/api/auth/me", token=G)[0] == 401)
check("SM still signed in with roles", "System Manager" in me(A)["roles"])
check("no test password after full reset", req("GET", "/api/system/test-accounts", token=A)[1]["password"] is None)
check("branding survives a reset", req("GET", "/api/branding")[1]["siteName"] == "Troop 42")
print("ALL OK" if ok else "SOME FAILED")
