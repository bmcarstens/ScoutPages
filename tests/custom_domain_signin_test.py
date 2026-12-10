"""Social sign-in on a unit's own domain: it goes through the site's main address (PUBLIC_URL, whose callback is the one
registered with Google, Microsoft, Apple and Facebook) and comes back to the domain.

Run after multi_unit_test.py, on its database (troop-12 has the custom domain troop12.org), with the API restarted with
AUTH_GOOGLE_CLIENT_ID (any value) and the default PUBLIC_URL:

    BASE_URL=http://localhost:5091 python3 tests/custom_domain_signin_test.py
"""
import os, urllib.error, urllib.parse, urllib.request

B = os.environ.get("BASE_URL", "http://localhost:5091")
ok = True


def check(name, cond, extra=""):
    global ok
    print(("PASS " if cond else "FAIL ") + name, "" if cond else extra)
    ok = ok and cond


class _NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *a, **k): return None


def location(path, host=None):
    """The status and Location of a redirect (not followed)."""
    r = urllib.request.Request(B + path, headers={"Host": host} if host else {})
    try: urllib.request.build_opener(_NoRedirect).open(r); return None, None
    except urllib.error.HTTPError as e: return e.code, e.headers.get("Location")


st, loc = location("/api/auth/external/Google", host="troop12.org")
q = urllib.parse.parse_qs(urllib.parse.urlsplit(loc or "").query)
check("social sign-in on a custom domain starts at the site's main address", st == 302 and loc.startswith("http://localhost:8080/api/auth/external/Google?")
      and q.get("org") == ["troop-12"] and q.get("returnHost") == ["troop12.org"], loc)
st, loc = location("/api/auth/external/Google?org=troop-12&returnHost=troop12.org")
redirect_uri = urllib.parse.parse_qs(urllib.parse.urlsplit(loc or "").query).get("redirect_uri", [""])[0]
check("...whose callback is the one the provider knows", st == 302 and loc.startswith("https://accounts.google.com/")
      and urllib.parse.urlsplit(redirect_uri).hostname == "localhost" and "troop12" not in redirect_uri, loc)
st, loc = location("/api/auth/external/Google?org=troop-12&returnHost=evil.example")
check("...and only comes back to one of the unit's own addresses", st == 302 and "evil" not in loc and loc.endswith("/login?error=external"), loc)
st, loc = location("/api/auth/external/Google?org=troop-12&returnHost=troop12.org&linkStart=forged")
check("...a forged link pass is refused", st == 302 and loc == "http://troop12.org/profile?linkError=expired", loc)

print("ALL OK" if ok else "SOME FAILED")
