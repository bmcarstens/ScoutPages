"""Multi-unit deployment checks (DEPLOYMENT_MODE=multi), against a running API with a fresh, empty database.

    BASE_URL=http://localhost:5091 python3 tests/multi_unit_test.py

Run the API with DOMAIN_VERIFICATION=skip (test-only): custom domains are then verified without their DNS TXT record.
"""
import json, os, sys, uuid, urllib.parse, urllib.request

B = os.environ.get("BASE_URL", "http://localhost:5091")
ok = True


def req(method, path, body=None, token=None, org=None, host=None, raw=False, headers=None):
    headers = dict(headers or {})
    data = None
    if body is not None:
        data = json.dumps(body).encode(); headers["Content-Type"] = "application/json"
    if token: headers["Authorization"] = "Bearer " + token
    if org: headers["X-Org"] = org
    if host: headers["Host"] = host
    r = urllib.request.Request(B + path, data=data, method=method, headers=headers)
    try:
        with urllib.request.urlopen(r) as resp:
            b = resp.read(); return resp.status, (b if raw else (json.loads(b) if b else None))
    except urllib.error.HTTPError as e:
        b = e.read()
        try: return e.code, json.loads(b)
        except Exception: return e.code, b


# Each new unit's claim (from its registerUrl): only a registration with it becomes the unit's first account.
CLAIMS = {}
_req = req
def req(method, path, body=None, token=None, org=None, host=None, raw=False, headers=None):
    s, b = _req(method, path, body, token, org, host, raw, headers)
    if method == "POST" and path == "/api/units" and s == 200:
        CLAIMS[b["unit"]["slug"]] = urllib.parse.parse_qs(urllib.parse.urlsplit(b["registerUrl"]).query)["claim"][0]
    return s, b


def check(name, cond, extra=""):
    global ok
    print(("PASS " if cond else "FAIL ") + name, "" if cond else extra)
    ok = ok and bool(cond)


def register(org, email, name, t=4, rank=None):
    s, b = req("POST", "/api/auth/register", {"email": email, "password": "Password1234", "displayName": name, "userType": t,
                                               "dateOfBirth": "2012-01-01" if t == 1 else "1980-01-01", "gender": "Female", "rankId": rank,
                                               "claim": CLAIMS.get(org)}, org=org)
    assert s == 200, (s, b)
    return b["token"]


me = lambda t: req("GET", "/api/auth/me", token=t)[1]

# The site and its units
ctx = req("GET", "/api/units/context")[1]
check("multi-unit mode, no unit chosen", ctx["mode"] == "multi" and ctx["unit"] is None and ctx["hasSystemAdmin"] is False, ctx)
check("no units yet", req("GET", "/api/units")[1] == [])
s, b = req("GET", "/api/lookups")
check("unit data needs a unit", s == 400 and b.get("unitRequired") is True, b)
check("a reserved slug is refused", req("POST", "/api/units", {"name": "Events", "slug": "events", "unitType": 1})[0] == 400)
check("a badly shaped slug is refused", req("POST", "/api/units", {"name": "Bad", "slug": "-Bad Slug-", "unitType": 1})[0] == 400)
check("slugs need at least 3 characters", req("POST", "/api/units", {"name": "Council Office", "slug": "hq", "unitType": 1})[0] == 400)
s, b = req("POST", "/api/units", {"name": "Council Office", "slug": "council", "unitType": 1})
check("the first unit created is the System Admin unit, of type Custom", s == 200 and b["unit"]["isSystemAdmin"] is True and b["unit"]["unitType"] == 4
      and b["registerUrl"].startswith("/council/register?claim="), b)
check("the System Admin unit has only No Rank, no positions, awards or lists", (lambda l: l["unitType"] == 4 and [r["title"] for r in l["ranks"]] == ["No Rank"] and l["positions"] == []
      and l["awards"] == [])(req("GET", "/api/lookups", org="council")[1]))
check("no other unit can be type Admin", req("POST", "/api/units", {"name": "Fake Admin", "slug": "fake-admin", "unitType": 3})[0] == 400)
s, b = req("POST", "/api/units", {"name": "Troop 12", "unitType": 1})
check("a troop, with a slug made from its name", s == 200 and b["unit"]["slug"] == "troop-12" and not b["unit"]["isSystemAdmin"], b)
s, b = req("POST", "/api/units", {"name": "Pack 7", "slug": "pack-7", "unitType": 2, "city": " Springfield ", "state": "IL"})
check("a pack, with its location", s == 200 and b["unit"]["unitType"] == 2 and b["unit"]["city"] == "Springfield" and b["unit"]["state"] == "IL", b)
check("slugs are unique", req("POST", "/api/units", {"name": "Troop 12 again", "slug": "troop-12", "unitType": 1})[0] == 400)
c = req("GET", "/api/units/context")[1]
check("an address naming no unit gets the System Admin unit as the front page", c["unit"]["slug"] == "council" and c["isDefault"] is True, c)
check("...but a named unit isn't the default", req("GET", "/api/units/context?org=troop-12")[1]["isDefault"] is False)
check("public data with no unit named is the System Admin unit's", req("GET", "/api/public/events")[0] == 200 and req("GET", "/api/pages/home")[0] == 200)
check("the units page lists them, but not the System Admin unit", [u["slug"] for u in req("GET", "/api/units")[1]] == ["pack-7", "troop-12"])

# Each unit's own catalog, by its type
tl = req("GET", "/api/lookups", org="troop-12")[1]
pl = req("GET", "/api/lookups", org="pack-7")[1]
check("the troop has Scouts BSA ranks and positions with emblems", tl["unitType"] == 1 and "Eagle" in [r["title"] for r in tl["ranks"]]
      and all(r["iconUrl"] for r in tl["ranks"] if r["title"] != "No Rank") and "Senior Patrol Leader" in [p["title"] for p in tl["positions"]], tl["ranks"])
check("the pack has Cub Scout ranks and positions", pl["unitType"] == 2 and "Wolf" in [r["title"] for r in pl["ranks"]]
      and "Cubmaster" in [p["title"] for p in pl["positions"]] and not any(r["title"] == "Eagle" for r in pl["ranks"]), pl["ranks"])
check("both have the common awards", len(tl["awards"]) == 50 and len(pl["awards"]) == 50)
check("icons load without a unit (images can't send one)", req("GET", tl["ranks"][-1]["iconUrl"], raw=True)[0] == 200)
check("the subdomain chooses the unit", req("GET", "/api/units/context", host="pack-7.localhost")[1]["unit"]["slug"] == "pack-7")
check("?org= chooses the unit", req("GET", "/api/units/context?org=troop-12")[1]["unit"]["slug"] == "troop-12")

# Accounts belong to a unit; the same email can have one in each
s, b = req("POST", "/api/auth/register", {"email": "squatter@x.org", "password": "Password1234", "displayName": "Squatter", "userType": 4}, org="troop-12")
check("a new unit's first account needs the claim from creating it", s == 400, (s, b))
s, b = req("POST", "/api/auth/register", {"email": "squatter@x.org", "password": "Password1234", "displayName": "Squatter", "userType": 4,
                                          "claim": CLAIMS["pack-7"]}, org="troop-12")
check("...for that unit (another unit's claim doesn't do)", s == 400, (s, b))
T = register("troop-12", "leader@x.org", "Troop Leader")
P = register("pack-7", "leader@x.org", "Pack Leader")
check("the first account in each unit gets every role", "System Manager" in me(T)["roles"] and "System Manager" in me(P)["roles"])
check("same email, separate accounts", me(T)["id"] != me(P)["id"] and me(T)["displayName"] == "Troop Leader")
s, b = req("POST", "/api/auth/login", {"email": "leader@x.org", "password": "Password1234"}, org="pack-7")
check("signing in on a unit's page signs in to that unit", s == 200 and me(b["token"])["displayName"] == "Pack Leader", b)
check("an account doesn't sign in on another unit's page", req("POST", "/api/auth/login", {"email": "leader@x.org", "password": "Password1234"}, org="council")[0] == 401)
check("the second account in a unit waits for approval", me(register("troop-12", "s@x.org", "Scout One", 1, tl["ranks"][1]["id"]))["isApproved"] is False)

# Isolation: one unit's data never shows in another
ev = {"title": "Troop campout", "startDateTime": "2027-03-01T15:00:00Z", "endDateTime": "2027-03-03T15:00:00Z", "rsvpUserTypes": 5,
      "isPublic": True, "driversNeeded": False, "costs": [], "questions": [], "unitIds": [], "documentIds": []}
s, b = req("POST", "/api/events", ev, T); eid = b["id"]
check("the troop creates an event", s == 200, b)
check("the pack doesn't see it in its list", all(e["id"] != eid for e in req("GET", "/api/events", token=P)[1]))
check("...or by id", req("GET", f"/api/events/{eid}", token=P)[0] == 404)
check("...and can't change it", req("PUT", f"/api/events/{eid}", {**ev, "title": "Taken"}, P)[0] == 404)
check("public events are per unit", any(e["id"] == eid for e in req("GET", "/api/public/events", org="troop-12")[1])
      and not any(e["id"] == eid for e in req("GET", "/api/public/events", org="pack-7")[1]))
check("a signed-in token's unit wins over the address", all(e["id"] != eid for e in req("GET", "/api/events", token=P, org="troop-12")[1]))
check("members are per unit", {u["displayName"] for u in req("GET", "/api/users/roster", token=P)[1]} >= {"Pack Leader"}
      and "Troop Leader" not in {u["displayName"] for u in req("GET", "/api/users/roster", token=P)[1]})
check("the pack can't open the troop leader's profile", req("GET", f"/api/users/{me(T)['id']}", token=P)[0] in (403, 404))
req("PUT", "/api/branding", {"siteName": "Troop Twelve", "colors": {}, "features": {"messaging": True, "equipment": True}}, T)
check("branding is per unit", req("GET", "/api/branding", org="troop-12")[1]["siteName"] == "Troop Twelve"
      and req("GET", "/api/branding", org="pack-7")[1]["siteName"] == "Pack 7")

# A unit's own settings
s, b = req("PUT", "/api/units/current", {"name": "Troop 12 Springfield", "slug": "troop-12", "unitType": 1}, T)
check("a System Manager renames their unit", s == 200 and b["name"] == "Troop 12 Springfield", b)
check("...not someone else's", req("PUT", "/api/units/current", {"name": "x", "slug": "council", "unitType": 1}, P)[0] == 400)

# Pack defaults: Cub Scout blue and gold, Messaging off for Scouts
pb, tb = req("GET", "/api/branding", org="pack-7")[1], req("GET", "/api/branding", org="troop-12")[1]
card = next(u for u in req("GET", "/api/units")[1] if u["slug"] == "pack-7")
check("the units page shows each unit's location, title and header colors", card["city"] == "Springfield" and card["title"] == "Pack 7"
      and card["headerBackground"] == "#003f87" and card["headerText"] == "#fcc419" and card["logoUrl"] is None, card)
s, b = req("PUT", "/api/units/current", {"name": "Pack 7", "slug": "pack-7", "unitType": 2, "city": "Shelbyville", "state": ""}, P)
check("a System Manager changes the unit's location (blank clears it)", s == 200 and b["city"] == "Shelbyville" and b["state"] is None, b)
check("a new pack starts in blue and gold", pb["colors"].get("headerBackground") == "#003f87" and pb["colors"].get("headerText") == "#fcc419", pb["colors"])
check("a troop keeps the default colors", tb["colors"] == {}, tb["colors"])
check("the System Admin unit starts in burgundy", req("GET", "/api/branding", org="council")[1]["colors"].get("headerBackground") == "#6d1a36")
check("a pack has Messaging off for Scouts by default", pb["features"]["messaging"] is True and pb["features"]["messagingUserTypes"] == 30, pb["features"])
check("a troop has Messaging for everyone by default", tb["features"]["messagingUserTypes"] == 31, tb["features"])
check("a pack can turn Messaging on for Scouts", req("PUT", "/api/branding", {"siteName": None, "colors": pb["colors"], "features": {"messaging": True, "equipment": True, "messagingUserTypes": 31}}, P)[0] == 204
      and req("GET", "/api/branding", org="pack-7")[1]["features"]["messagingUserTypes"] == 31)
req("PUT", "/api/branding", {"siteName": None, "colors": pb["colors"], "features": {"messaging": True, "equipment": True, "messagingUserTypes": 30}}, P)

# A custom domain for a unit (www works too)
unit = {"name": "Troop 12 Springfield", "slug": "troop-12", "unitType": 1}
s, b = req("PUT", "/api/units/current", {**unit, "customDomain": "https://www.Troop12.org/"}, T)
check("a new custom domain waits for its TXT record (saved without the scheme, path or www)", s == 200 and b["customDomain"] is None
      and b["pendingDomain"] == {"domain": "troop12.org", "recordName": "_scoutpages-verify.troop12.org", "recordValue": b["pendingDomain"]["recordValue"]}
      and b["pendingDomain"]["recordValue"].startswith("scoutpages-verify="), b)
check("...and doesn't reach the unit yet", req("GET", "/api/units/context", host="troop12.org")[1]["isDefault"] is True)
check("...and isn't shown on the units page", next(u for u in req("GET", "/api/units")[1] if u["slug"] == "troop-12")["customDomain"] is None
      and "pendingDomain" not in next(u for u in req("GET", "/api/units")[1] if u["slug"] == "troop-12"))
check("only the unit's System Manager sees the record", req("GET", "/api/units/current/domain", token=T)[1]["pendingDomain"]["domain"] == "troop12.org"
      and req("GET", "/api/units/current/domain", token=P)[1]["pendingDomain"] is None)
s, b = req("POST", "/api/units/current/verify-domain", {}, T)
check("verifying it (DOMAIN_VERIFICATION=skip) makes it the unit's custom domain", s == 200 and b["customDomain"] == "troop12.org", b)
check("the custom domain chooses the unit", (req("GET", "/api/units/context", host="troop12.org")[1]["unit"] or {}).get("slug") == "troop-12")
check("...and its www form", (req("GET", "/api/units/context", host="www.troop12.org")[1]["unit"] or {}).get("slug") == "troop-12")
check("...and with a port", (req("GET", "/api/units/context", host="troop12.org:8443")[1]["unit"] or {}).get("slug") == "troop-12")
check("an unknown domain gets the site's front page (the System Admin unit)", (lambda c: c["unit"]["slug"] == "council" and c["isDefault"] is True)(req("GET", "/api/units/context", host="example.net")[1]))
check("the units page shows it", next(u for u in req("GET", "/api/units")[1] if u["slug"] == "troop-12")["customDomain"] == "troop12.org")
check("another unit can't take the same domain", req("PUT", "/api/units/current", {"name": "Pack 7", "slug": "pack-7", "unitType": 2, "customDomain": "www.troop12.org"}, P)[0] == 400)
check("a badly shaped domain is refused", req("PUT", "/api/units/current", {"name": "Pack 7", "slug": "pack-7", "unitType": 2, "customDomain": "not a domain"}, P)[0] == 400)
check("the site's own host (and its subdomains) can't be a custom domain", req("PUT", "/api/units/current", {"name": "Pack 7", "slug": "pack-7", "unitType": 2, "customDomain": "troop-12.localhost"}, P)[0] == 400)
check("signing in on the custom domain signs in to that unit", req("POST", "/api/auth/login", {"email": "leader@x.org", "password": "Password1234"}, host="www.troop12.org")[0] == 200
      and me(req("POST", "/api/auth/login", {"email": "leader@x.org", "password": "Password1234"}, host="troop12.org")[1]["token"])["displayName"] == "Troop Leader")
check("a blank custom domain removes it", req("PUT", "/api/units/current", {**unit, "customDomain": ""}, T)[1]["customDomain"] is None
      and req("GET", "/api/units/context", host="troop12.org")[1]["isDefault"] is True)
req("PUT", "/api/units/current", {**unit, "customDomain": "troop12.org"}, T)
check("...and a domain removed has to be verified again", req("GET", "/api/units/current/domain", token=T)[1]["pendingDomain"]["domain"] == "troop12.org")
req("POST", "/api/units/current/verify-domain", {}, T)

# Each unit's files are in its own storage folder, named by its organization id
if os.environ.get("STORAGE_DIR"):
    ids = {u["slug"]: u["id"] for u in req("GET", "/api/units")[1]}
    top = set(os.listdir(os.environ["STORAGE_DIR"]))
    # (config/ holds the site's unit type files, shared by every unit.)
    check("storage has a folder per unit (its id) and nothing else at the top", {str(ids["troop-12"]), str(ids["pack-7"])} <= top
          and all(t.isdigit() or t == "config" for t in top), top)
    check("a unit's icons are in its folder", os.path.isdir(os.path.join(os.environ["STORAGE_DIR"], str(ids["pack-7"]), "icons", "ranks")))

# The System Admin unit
A = register("council", "admin@x.org", "Site Admin")
check("only the System Admin unit sees how the server is set up", req("GET", "/api/system/environment", token=T)[0] == 403
      and req("GET", "/api/system/server", token=T)[0] == 403)
s, b = req("GET", "/api/system/server", token=A)
check("...which the System Admin unit does", s == 200 and b["multiUnit"] is True and b["storage"] and req("GET", "/api/system/environment", token=A)[0] == 200, b)
check("a unit's own settings page has no server details", "storage" not in req("GET", "/api/system", token=T)[1])
check("only the System Admin unit's System Managers see every unit", req("GET", "/api/units/admin", token=T)[0] == 403)
s, units = req("GET", "/api/units/admin", token=A)
troop = next(u for u in units if u["slug"] == "troop-12") if s == 200 else {}
check("the System Admin screen lists the other units and their System Managers", s == 200 and {u["slug"] for u in units} == {"troop-12", "pack-7"}
      and [m["displayName"] for m in troop["systemManagers"]] == ["Troop Leader"] and troop["members"] == 2, units)
scout_id = next(u["id"] for u in req("GET", "/api/users/pending-approval", token=T)[1])
check("only System Managers can be emulated from there", req("POST", f"/api/units/admin/emulate/{scout_id}", token=A)[0] == 400)
check("another unit's System Manager can't emulate across units", req("POST", f"/api/units/admin/emulate/{me(P)['id']}", token=T)[0] == 403)
s, b = req("POST", f"/api/units/admin/emulate/{troop['systemManagers'][0]['id']}", token=A)
check("a System Admin emulates another unit's System Manager", s == 200 and b["unit"]["slug"] == "troop-12", b)
E = b.get("token")
m = me(E) if E else {}
check("the emulated session is that unit's System Manager, flagged with the admin", m.get("displayName") == "Troop Leader"
      and m.get("emulatedBy", {}).get("displayName") == "Site Admin", m)
check("...and sees that unit's data", any(e["id"] == eid for e in req("GET", "/api/events", token=E)[1]))
check("emulated sessions can't use the System Admin screen", req("GET", "/api/units/admin", token=E)[0] == 403)

# Single-unit features are refused in multi-unit mode where they don't apply
check("units can't be created without a name", req("POST", "/api/units", {"name": "", "unitType": 1})[0] == 400)

# A custom unit: its own ranks, positions and groups instead of the official ones
s, b = req("POST", "/api/units", {"name": "Crew 9", "slug": "crew-9", "unitType": 4})
check("a custom unit", s == 200 and b["unit"]["unitType"] == 4, b)
cl = req("GET", "/api/lookups", org="crew-9")[1]
check("...starts with just No Rank, no positions or awards", [r["title"] for r in cl["ranks"]] == ["No Rank"] and cl["positions"] == [] and cl["awards"] == [], cl)
C = register("crew-9", "crew@x.org", "Crew Advisor")
check("...its first account gets every role", "User Manager" in me(C)["roles"])
check("...and it adds its own ranks, in order", req("POST", "/api/lookups/ranks", {"title": "Apprentice"}, C)[0] == 200
      and req("POST", "/api/lookups/ranks", {"title": "Journeyman"}, C)[0] == 200
      and [r["title"] for r in req("GET", "/api/lookups", token=C)[1]["ranks"]] == ["No Rank", "Apprentice", "Journeyman"])
check("a rank name is used once", req("POST", "/api/lookups/ranks", {"title": "Apprentice"}, C)[0] == 400)
check("official rank sets aren't for a custom unit", req("POST", "/api/lookups/ranks/defaults?set=scouts", token=C)[0] == 400)
check("a custom unit has no common awards", req("POST", "/api/lookups/awards/defaults", token=C)[0] == 400 and req("GET", "/api/lookups", token=C)[1]["awards"] == [])
appr = next(r for r in req("GET", "/api/lookups", token=C)[1]["ranks"] if r["title"] == "Apprentice")
check("a scout signs up with the unit's own rank", me(register("crew-9", "youth@x.org", "Crew Youth", 1, appr["id"]))["displayName"] == "Crew Youth")
check("one rank can be removed", req("DELETE", f"/api/lookups/ranks/{appr['id']}", token=C)[0] == 204
      and [r["title"] for r in req("GET", "/api/lookups", token=C)[1]["ranks"]] == ["No Rank", "Journeyman"])
check("...and comes back when added again", req("POST", "/api/lookups/ranks", {"title": "Apprentice"}, C)[1]["id"] == appr["id"])
check("saving a custom unit's settings keeps it custom", req("PUT", "/api/units/current", {"name": "Crew 9", "slug": "crew-9", "unitType": 4}, C)[1]["unitType"] == 4)
check("Scoutbook sync isn't offered to a custom unit", req("GET", "/api/scoutbook/session", token=C)[0] == 403)

# A district: committee positions with emblems, district recognitions, its own logo and colors, no ranks or Scoutbook sync
s, b = req("POST", "/api/units", {"name": "Lakeside District", "slug": "lakeside", "unitType": 5})
check("a district", s == 200 and b["unit"]["unitType"] == 5, b)
dl = req("GET", "/api/lookups", org="lakeside")[1]
dpos = {p["title"]: p for p in dl["positions"]}
check("...has the district committee positions, with emblems", all(t in dpos for t in ("District Chair", "District Commissioner", "Unit Commissioner",
      "Roundtable Commissioner", "District Executive", "District Membership Chair")) and all(p["iconUrl"] for p in dl["positions"]), list(dpos))
check("...district recognitions, and just No Rank", "District Award of Merit" in [a["title"] for a in dl["awards"]]
      and "Arrow of Light" not in [a["title"] for a in dl["awards"]] and [r["title"] for r in dl["ranks"]] == ["No Rank"], dl["awards"][:3])
check("...its type's words", dl["unitTypeInfo"]["key"] == "district" and dl["unitTypeInfo"]["words"]["group"] == "committee", dl["unitTypeInfo"])
dbr = req("GET", "/api/branding", org="lakeside")[1]
check("...its own logo and colors", dbr.get("logoUrl") and dbr["colors"].get("headerBackground") == "#1f3b5c", dbr)
DI = register("lakeside", "chair@x.org", "District Chair")
check("...no Scoutbook sync", req("GET", "/api/scoutbook/session", token=DI)[0] == 403)
check("...official ranks for a district: none", req("POST", "/api/lookups/ranks/defaults", token=DI)[0] == 400)
check("...adding the official positions again adds nothing", req("POST", "/api/lookups/positions/defaults", token=DI)[1]["added"] == 0)
check("an unknown unit type is refused", req("POST", "/api/units", {"name": "Odd", "slug": "odd-unit", "unitType": 77})[0] == 400)

# Unlisted units, and the front page's title
c = req("GET", "/api/units/context")[1]
check("the front page is the default (System Admin) unit's, with its name", c["isDefault"] is True and c["unit"]["name"] == "Council Office", c)
pack = {"name": "Pack 7", "slug": "pack-7", "unitType": 2}
s, b = req("PUT", "/api/units/current", {**pack, "unlisted": True}, P)
check("a unit can be left off the units page", s == 200 and b["unlisted"] is True and all(u["slug"] != "pack-7" for u in req("GET", "/api/units")[1]), b)
check("...but still opens at its own address", req("GET", "/api/units/context?org=pack-7")[1]["unit"]["slug"] == "pack-7")
check("leaving it out of a save keeps it unlisted", req("PUT", "/api/units/current", pack, P)[1]["unlisted"] is True)
check("...and it can be listed again", req("PUT", "/api/units/current", {**pack, "unlisted": False}, P)[0] == 200
      and any(u["slug"] == "pack-7" for u in req("GET", "/api/units")[1]))

# Deleting a unit: its System Manager, after confirming who they are and typing its address; never the System Admin unit.
def reauth(token, org):
    s, b = req("POST", "/api/auth/reauth", {"password": "Password1234"}, token, org=org)
    return {"X-Reauth": b["ticket"]} if s == 200 and b.get("ticket") else {}
s, b = req("POST", "/api/units", {"name": "Troop 99", "slug": "troop-99", "unitType": 1})
gone_id = b["unit"]["id"]
D = register("troop-99", "gone@x.org", "Leaving Leader")
D2 = register("troop-99", "gone-parent@x.org", "Leaving Parent", t=2)
check("the unit to delete has its type's ranks, lists and stored emblems", len(req("GET", "/api/lookups", org="troop-99")[1]["ranks"]) > 5
      and len(req("GET", "/api/lists", token=D, org="troop-99")[1]) == 2)
check("the System Admin unit can't be deleted",
      req("POST", "/api/system/delete-site", {"confirm": "council"}, A, org="council", headers=reauth(A, "council"))[0] == 400)
check("only a System Manager deletes a unit", req("POST", "/api/system/delete-site", {"confirm": "troop-99"}, D2, org="troop-99", headers=reauth(D2, "troop-99"))[0] == 403)
check("the unit's address must be typed", req("POST", "/api/system/delete-site", {"confirm": "troop-12"}, D, org="troop-99", headers=reauth(D, "troop-99"))[0] == 400)
s, b = req("POST", "/api/system/delete-site", {"confirm": "troop-99"}, D, org="troop-99")
check("deleting needs the identity confirmed", s == 403 and b.get("reauthRequired"), b)
s, b = req("POST", "/api/system/delete-site", {"confirm": "Troop-99"}, D, org="troop-99", headers=reauth(D, "troop-99"))
check("a System Manager deletes their unit, with its stored files", s == 200 and b["rows"] > 100 and b["files"] > 0 and b["filesFailed"] == 0, b)
check("the unit is gone from the site", all(u["slug"] != "troop-99" for u in req("GET", "/api/units")[1])
      and (req("GET", "/api/units/context?org=troop-99")[1].get("unit") or {}).get("slug") != "troop-99")
check("its members' sign-ins stop working", req("GET", "/api/auth/me", token=D, org="troop-99")[0] in (400, 401, 404)
      and req("GET", "/api/auth/me", token=D2)[0] in (400, 401, 404))
if os.environ.get("STORAGE_DIR"):
    left = [f for f in __import__("glob").glob(os.path.join(os.environ["STORAGE_DIR"], str(gone_id), "**", "*"), recursive=True) if os.path.isfile(f)]
    check("nothing of it is left in storage", left == [], left[:5])
check("other units are untouched", len(req("GET", "/api/lookups", org="troop-12")[1]["ranks"]) > 5 and me(P)["displayName"] == "Pack Leader")
check("the System Admin unit's audit log records it",
      any(l["action"] == "UnitDeleted" and "troop-99" in (l["detail"] or "") for l in req("GET", "/api/audit?take=50", token=A, org="council")[1]["rows"]))
s, b = req("POST", "/api/units", {"name": "Troop 99", "slug": "troop-99", "unitType": 1})
check("its address can be used again, by a new unit with its own setup", s == 200 and len(req("GET", "/api/lookups", org="troop-99")[1]["ranks"]) > 5, b)

print("ALL OK" if ok else "SOME FAILED")
sys.exit(0 if ok else 1)
