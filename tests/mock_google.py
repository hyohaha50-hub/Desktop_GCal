# 가짜 구글 서버(시험용). OAuth 데스크톱 흐름(PKCE)과 캘린더 API 일부를 흉내 냅니다.
import base64, hashlib, json, sys, threading, urllib.parse, urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

STATE = {"challenge": None, "redirect": None, "access": None, "n": 0, "refresh_ok": True, "problems": [], "reqs": []}
PRIMARY = json.load(open("tests/data/primary_events.json", encoding="utf-8"))["items"]
HOLIDAY = json.load(open("tests/data/holiday_events.json", encoding="utf-8"))["items"]
HOLIDAY_ID = "ko.south_korea#holiday@group.v.calendar.google.com"

def problem(msg):
    STATE["problems"].append(msg); print("PROBLEM:", msg, flush=True)

class H(BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def send_json(self, code, obj):
        body = json.dumps(obj, ensure_ascii=False).encode("utf-8")
        self.send_response(code); self.send_header("Content-Type", "application/json; charset=UTF-8")
        self.send_header("Content-Length", str(len(body))); self.end_headers(); self.wfile.write(body)
    def authed(self):
        tok = self.headers.get("Authorization", "")
        if STATE["access"] and tok == "Bearer " + STATE["access"]: return True
        self.send_json(401, {"error": {"code": 401, "message": "Invalid Credentials"}}); return False
    def do_GET(self):
        if self.path == "/inserted": return self.send_json(200, {"items": STATE.get("inserted", [])})
        u = urllib.parse.urlsplit(self.path); q = urllib.parse.parse_qs(u.query); path = urllib.parse.unquote(u.path)
        STATE["reqs"].append(self.path)
        if path == "/auth":
            for k in ("client_id", "redirect_uri", "response_type", "scope", "code_challenge", "code_challenge_method", "state"):
                if k not in q: problem("auth: missing " + k)
            if q.get("client_id") != ["test-client"]: problem("auth: client_id")
            if q.get("response_type") != ["code"]: problem("auth: response_type")
            if q.get("code_challenge_method") != ["S256"]: problem("auth: method")
            RO = "https://www.googleapis.com/auth/calendar.readonly"; RW = RO + " https://www.googleapis.com/auth/calendar.events.owned"
            if q.get("scope") not in ([RO], [RW]): problem("auth: scope %r" % q.get("scope"))
            STATE["scope"] = q.get("scope", [""])[0]
            red = q["redirect_uri"][0]
            if not red.startswith("http://127.0.0.1:"): problem("auth: redirect not loopback ip: " + red)
            if len(q["code_challenge"][0]) != 43: problem("auth: challenge length")
            STATE["challenge"] = q["code_challenge"][0]; STATE["redirect"] = red
            # 브라우저가 보낼 법한 다른 요청과, state 가 틀린 요청을 먼저 보냅니다.
            for extra in ("/favicon.ico", "/?state=WRONG&code=EVIL"):
                try: urllib.request.urlopen(red + extra, timeout=5).read()
                except Exception as e: pass
            loc = red + "/?state=" + urllib.parse.quote(q["state"][0]) + "&code=" + urllib.parse.quote("4/0Acode-1") + "&scope=" + urllib.parse.quote(q["scope"][0])
            self.send_response(302); self.send_header("Location", loc); self.send_header("Content-Length", "0"); self.end_headers(); return
        if path == "/test/expire-access":
            STATE["access"] = None; return self.send_json(200, {})
        if path == "/test/revoke-refresh":
            STATE["access"] = None; STATE["refresh_ok"] = False; return self.send_json(200, {})
        if path == "/test/problems":
            return self.send_json(200, {"problems": STATE["problems"], "reqs": STATE["reqs"]})
        if not path.startswith("/calendar/v3/"): return self.send_json(404, {})
        if not self.authed(): return
        rest = path[len("/calendar/v3/"):]
        if rest == "users/me/calendarList":
            return self.send_json(200, {"items": [
                {"id": "fam@group.calendar.google.com", "summary": "가족", "colorId": "3", "backgroundColor": "#f83a22", "selected": False},
                {"id": "me@example.com", "summary": "me@example.com", "colorId": "14", "backgroundColor": "#9fe1e7", "selected": True, "primary": True},
                {"id": "work@group.calendar.google.com", "summary": "업무", "backgroundColor": "#039be5", "selected": True},
                {"id": HOLIDAY_ID, "summary": "대한민국의 휴일", "colorId": "8", "backgroundColor": "#16a765", "selected": True}]})
        if rest.startswith("calendars/"):
            parts = rest.split("/")
            cid = parts[1]
            if "%23" not in u.path and "#" in cid: problem("calendar id not escaped")
            if len(parts) == 2:
                if q.get("eventLabelVersion") != ["1"]: problem("calendars.get without eventLabelVersion")
                return self.send_json(200, {"kind": "calendar#calendar", "id": cid, "summary": "x",
                    "labelProperties": {"eventLabels": [{"id": "lab-1", "backgroundColor": "#ab47bc", "name": "중요"}]}})
            if parts[2] == "events":
                if q.get("singleEvents") != ["true"]: problem("events: singleEvents")
                for k in ("timeMin", "timeMax"):
                    v = q.get(k, [""])[0]
                    if len(v) != 25 or v[10] != "T" or v[19] not in "+-": problem("events: %s format %r" % (k, v))
                labels = q.get("eventLabelVersion") == ["1"]
                if cid == "me@example.com": return self.send_json(200, {"items": PRIMARY})
                if cid == HOLIDAY_ID:
                    if labels: problem("label pass on holiday calendar")
                    return self.send_json(200, {"items": HOLIDAY})
                if cid == "work@group.calendar.google.com":
                    if "pageToken" not in q:
                        it = {"id": "w1", "status": "confirmed", "summary": "사용자 지정 색 일정",
                              "start": {"dateTime": "2026-12-22T14:00:00+09:00"}, "end": {"dateTime": "2026-12-22T15:30:00+09:00"}}
                        if labels: it["eventLabelId"] = "lab-1"
                        return self.send_json(200, {"items": [it, {"id": "wc", "status": "cancelled"}], "nextPageToken": "p2"})
                    return self.send_json(200, {"items": [{"id": "w2", "status": "confirmed", "summary": "둘째 쪽 일정",
                              "start": {"dateTime": "2026-12-28T01:00:00Z"}, "end": {"dateTime": "2026-12-28T02:00:00Z"}}]})
                if cid == "fam@group.calendar.google.com": problem("unselected calendar was read")
                return self.send_json(404, {"error": {"code": 404, "message": "Not Found"}})
        self.send_json(404, {})
    def do_POST(self):
        n = int(self.headers.get("Content-Length", "0")); rawbody = self.rfile.read(n).decode("utf-8")
        if self.path == "/calendar/v3/calendars/primary/events":
            # events.insert: 쓰기 권한으로 로그인했을 때만 받아 줍니다.
            if not STATE["access"] or self.headers.get("Authorization") != "Bearer " + STATE["access"]:
                return self.send_json(401, {"error": {"code": 401, "message": "Invalid Credentials"}})
            if "calendar.events.owned" not in STATE.get("scope", ""):
                return self.send_json(403, {"error": {"code": 403, "message": "Request had insufficient authentication scopes."}})
            if not self.headers.get("Content-Type", "").startswith("application/json"): problem("insert: content type %r" % self.headers.get("Content-Type"))
            try: b = json.loads(rawbody)
            except Exception as e: problem("insert: body is not JSON"); return self.send_json(400, {"error": {"code": 400, "message": "Parse Error"}})
            STATE.setdefault("inserted", []).append(b)
            if set(b.keys()) != {"summary", "start", "end", "colorId", "reminders"}: problem("insert: keys %r" % sorted(b.keys()))
            if list(b["start"].keys()) != ["date"] or list(b["end"].keys()) != ["date"]: problem("insert: not an all-day event")
            if b["reminders"] != {"useDefault": False, "overrides": []}: problem("insert: reminders %r" % b["reminders"])
            return self.send_json(200, dict(b, id="new-%d" % len(STATE["inserted"]), status="confirmed"))
        f = urllib.parse.parse_qs(rawbody)
        g = lambda k: f.get(k, [""])[0]
        if self.path == "/revoke": return self.send_json(200, {})
        if self.path != "/token": return self.send_json(404, {})
        if g("client_id") != "test-client" or g("client_secret") != "test-secret": problem("token: client")
        if g("grant_type") == "authorization_code":
            if g("code") != "4/0Acode-1": problem("token: code %r" % g("code"))
            if g("redirect_uri") != STATE["redirect"]: problem("token: redirect mismatch")
            ch = base64.urlsafe_b64encode(hashlib.sha256(g("code_verifier").encode("ascii")).digest()).decode().rstrip("=")
            if ch != STATE["challenge"]:
                problem("token: PKCE verifier does not match challenge"); return self.send_json(400, {"error": "invalid_grant"})
            STATE["n"] += 1; STATE["access"] = "access-%d" % STATE["n"]
            return self.send_json(200, {"access_token": STATE["access"], "expires_in": 3599, "refresh_token": "refresh-1", "scope": STATE.get("scope", ""), "token_type": "Bearer"})
        if g("grant_type") == "refresh_token":
            if g("refresh_token") != "refresh-1" or not STATE["refresh_ok"]:
                return self.send_json(400, {"error": "invalid_grant", "error_description": "Token has been expired or revoked."})
            STATE["n"] += 1; STATE["access"] = "access-%d" % STATE["n"]
            return self.send_json(200, {"access_token": STATE["access"], "expires_in": 3599, "token_type": "Bearer"})
        self.send_json(400, {"error": "unsupported_grant_type"})

srv = ThreadingHTTPServer(("127.0.0.1", int(sys.argv[1])), H)
srv.serve_forever()
