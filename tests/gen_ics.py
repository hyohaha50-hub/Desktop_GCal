# ICS 시험 파일과 기대 결과를 만듭니다. 기대 결과는 python-dateutil 로 계산합니다(프로그램과 다른 구현).
import sys, random, datetime as dt
from zoneinfo import ZoneInfo
from dateutil import rrule as rr

out_ics, out_exp, local_tz_name, w_from, w_to, seed = sys.argv[1], sys.argv[2], sys.argv[3], sys.argv[4], sys.argv[5], int(sys.argv[6])
LOCAL = ZoneInfo(local_tz_name)
WFROM = dt.datetime.strptime(w_from, "%Y-%m-%d"); WTO = dt.datetime.strptime(w_to, "%Y-%m-%d")
random.seed(seed)

VTZ = """BEGIN:VTIMEZONE
TZID:America/New_York
X-LIC-LOCATION:America/New_York
BEGIN:DAYLIGHT
TZOFFSETFROM:-0500
TZOFFSETTO:-0400
TZNAME:EDT
DTSTART:19700308T020000
RRULE:FREQ=YEARLY;BYMONTH=3;BYDAY=2SU
END:DAYLIGHT
BEGIN:STANDARD
TZOFFSETFROM:-0400
TZOFFSETTO:-0500
TZNAME:EST
DTSTART:19701101T020000
RRULE:FREQ=YEARLY;BYMONTH=11;BYDAY=1SU
END:STANDARD
END:VTIMEZONE
BEGIN:VTIMEZONE
TZID:Europe/London
X-LIC-LOCATION:Europe/London
BEGIN:DAYLIGHT
TZOFFSETFROM:+0000
TZOFFSETTO:+0100
TZNAME:BST
DTSTART:19700329T010000
RRULE:FREQ=YEARLY;BYMONTH=3;BYDAY=-1SU
END:DAYLIGHT
BEGIN:STANDARD
TZOFFSETFROM:+0100
TZOFFSETTO:+0000
TZNAME:GMT
DTSTART:19701025T020000
RRULE:FREQ=YEARLY;BYMONTH=10;BYDAY=-1SU
END:STANDARD
END:VTIMEZONE
BEGIN:VTIMEZONE
TZID:Asia/Seoul
X-LIC-LOCATION:Asia/Seoul
BEGIN:STANDARD
TZOFFSETFROM:+0900
TZOFFSETTO:+0900
TZNAME:KST
DTSTART:19700101T000000
END:STANDARD
END:VTIMEZONE
"""

lines = ["BEGIN:VCALENDAR", "PRODID:-//Google Inc//Google Calendar 70.9054//EN", "VERSION:2.0", "CALSCALE:GREGORIAN",
         "METHOD:PUBLISH", "X-WR-CALNAME:시험 캘린더", "X-WR-TIMEZONE:Asia/Seoul"] + VTZ.strip().split("\n")
expected = []   # (kind, start_local, end_local, title, flag)
uid = [0]

def fold(line):
    # RFC 5545: 75 옥텟마다 접기(한글 글자 가운데에서도 접힐 수 있음)
    b = line.encode("utf-8"); parts = []; first = True
    while len(b) > (75 if first else 74):
        n = 75 if first else 74
        parts.append(b[:n]); b = b[n:]; first = False
    parts.append(b)
    return b"\r\n ".join(parts)

def esc(s): return s.replace("\\", "\\\\").replace(";", "\\;").replace(",", "\\,").replace("\n", "\\n")

def add_expected_allday(d, days, title, flag="-"):
    s = dt.datetime(d.year, d.month, d.day); e = s + dt.timedelta(days=days)
    if s < WTO and e > WFROM: expected.append(("A", s, e, title, flag))

def add_expected_timed(start_aware, dur, title):
    s = start_aware.astimezone(LOCAL).replace(tzinfo=None); e = (start_aware + dur).astimezone(LOCAL).replace(tzinfo=None)
    ee = e if e > s else s + dt.timedelta(seconds=1)
    if s < WTO and ee > WFROM: expected.append(("T", s, e, title, "-"))

def vevent(props):
    uid[0] += 1
    lines.append("BEGIN:VEVENT"); lines.append("DTSTAMP:20261220T000000Z")
    if not any(p.startswith("UID:") for p in props): lines.append("UID:ev%d@test" % uid[0])
    lines.extend(props)
    lines.extend(["BEGIN:VALARM", "ACTION:DISPLAY", "DESCRIPTION:This is an event reminder", "TRIGGER:-P0DT0H10M0S", "END:VALARM"])
    lines.append("END:VEVENT")

def fmt_d(d): return d.strftime("%Y%m%d")
def fmt_dt(d): return d.strftime("%Y%m%dT%H%M%S")

# 1) 고정 사례 ---------------------------------------------------------------
t = "자료 메일 전송, 원본 서류 등기; 그리고 아주 긴 제목이 여러 줄로 접히는지 확인하는 일정 (완료)"
vevent(["DTSTART;VALUE=DATE:20261203", "DTEND;VALUE=DATE:20261204", "SUMMARY:" + esc(t), "STATUS:CONFIRMED", "TRANSP:TRANSPARENT"])
add_expected_allday(dt.date(2026, 12, 3), 1, t)
vevent(["DTSTART;VALUE=DATE:20261224", "DTEND;VALUE=DATE:20261228", "SUMMARY:여러 날 일정"]); add_expected_allday(dt.date(2026, 12, 24), 4, "여러 날 일정")
vevent(["DTSTART;VALUE=DATE:20261225", "DTEND;VALUE=DATE:20261226", "SUMMARY:크리스마스", "DESCRIPTION:공휴일"]); add_expected_allday(dt.date(2026, 12, 25), 1, "크리스마스", "H")
vevent(["DTSTART;VALUE=DATE:20261224", "DTEND;VALUE=DATE:20261225", "SUMMARY:크리스마스 이브", "DESCRIPTION:기념일\\n기념일을 숨기려면 설정으로"]); add_expected_allday(dt.date(2026, 12, 24), 1, "크리스마스 이브")
vevent(["DTSTART:20261222T050000Z", "DTEND:20261222T063000Z", "SUMMARY:UTC 시간 일정"])
add_expected_timed(dt.datetime(2026, 12, 22, 5, 0, tzinfo=dt.timezone.utc), dt.timedelta(minutes=90), "UTC 시간 일정")
vevent(["DTSTART;TZID=Asia/Seoul:20261229T083000", "DURATION:PT1H", "SUMMARY:아침 약속"])
add_expected_timed(dt.datetime(2026, 12, 29, 8, 30, tzinfo=ZoneInfo("Asia/Seoul")), dt.timedelta(hours=1), "아침 약속")
vevent(["DTSTART;VALUE=DATE:20261210", "DTEND;VALUE=DATE:20261211", "SUMMARY:취소된 일정", "STATUS:CANCELLED"])
vevent(["DTSTART:20261231T150000Z", "DTEND:20261231T150000Z", "SUMMARY:길이 0 일정"])
add_expected_timed(dt.datetime(2026, 12, 31, 15, 0, tzinfo=dt.timezone.utc), dt.timedelta(0), "길이 0 일정")

# 한 번만 바꾼 반복 일정(RECURRENCE-ID) + 뺀 날(EXDATE)
ny = ZoneInfo("America/New_York")
start = dt.datetime(2026, 10, 5, 9, 0)   # 월요일, 뉴욕 시간
vevent(["UID:weekly-ny@test", "DTSTART;TZID=America/New_York:" + fmt_dt(start), "DTEND;TZID=America/New_York:" + fmt_dt(start + dt.timedelta(hours=1)),
        "RRULE:FREQ=WEEKLY;BYDAY=MO,WE", "EXDATE;TZID=America/New_York:20261207T090000,20261216T090000", "SUMMARY:뉴욕 주간 회의"])
vevent(["UID:weekly-ny@test", "RECURRENCE-ID;TZID=America/New_York:20261214T090000", "DTSTART;TZID=America/New_York:20261215T140000",
        "DTEND;TZID=America/New_York:20261215T150000", "SUMMARY:뉴욕 주간 회의(옮김)"])
for d in rr.rrule(rr.WEEKLY, byweekday=(rr.MO, rr.WE), dtstart=start, until=dt.datetime(2027, 6, 1)):
    if d in (dt.datetime(2026, 12, 7, 9), dt.datetime(2026, 12, 16, 9), dt.datetime(2026, 12, 14, 9)): continue
    add_expected_timed(d.replace(tzinfo=ny), dt.timedelta(hours=1), "뉴욕 주간 회의")
add_expected_timed(dt.datetime(2026, 12, 15, 14, 0, tzinfo=ny), dt.timedelta(hours=1), "뉴욕 주간 회의(옮김)")

# 2) 무작위 반복 규칙 --------------------------------------------------------
WD = ["MO", "TU", "WE", "TH", "FR", "SA", "SU"]
def random_rule():
    f = random.choice(["DAILY", "WEEKLY", "WEEKLY", "MONTHLY", "MONTHLY", "MONTHLY", "YEARLY", "YEARLY"])
    parts = ["FREQ=" + f]
    if random.random() < 0.5: parts.append("INTERVAL=%d" % random.choice([2, 3, 5]))
    if f == "DAILY":
        if random.random() < 0.3: parts.append("BYDAY=" + ",".join(sorted(random.sample(WD, random.randint(1, 4)))))
    elif f == "WEEKLY":
        if random.random() < 0.8: parts.append("BYDAY=" + ",".join(random.sample(WD, random.randint(1, 4))))
        if random.random() < 0.4: parts.append("WKST=" + random.choice(["SU", "MO"]))
    elif f == "MONTHLY":
        k = random.random()
        if k < 0.35: parts.append("BYMONTHDAY=" + ",".join(str(x) for x in random.sample([1, 5, 15, 28, 29, 30, 31, -1, -2], random.randint(1, 3))))
        elif k < 0.7: parts.append("BYDAY=" + random.choice(["1", "2", "3", "4", "-1", "-2"]) + random.choice(WD))
        elif k < 0.85: parts.append("BYDAY=MO,TU,WE,TH,FR;BYSETPOS=" + random.choice(["1", "-1", "2"]))
    else:
        k = random.random()
        if k < 0.4: parts.append("BYMONTH=%d;BYDAY=%s%s" % (random.randint(1, 12), random.choice(["1", "2", "-1"]), random.choice(WD)))
        elif k < 0.6: parts.append("BYMONTH=%s" % ",".join(str(x) for x in sorted(random.sample(range(1, 13), 2))))
        elif k < 0.75: parts.append("BYMONTH=%d;BYMONTHDAY=%d" % (random.randint(1, 12), random.choice([1, 15, 28, -1])))
    return ";".join(parts)

def sync_start(rule, base):
    # 규칙에 맞는 첫 날짜를 DTSTART 로 씁니다(RFC: DTSTART 는 규칙과 맞아야 함).
    r = rr.rrulestr(rule, dtstart=base)
    nxt = r.after(base - dt.timedelta(seconds=1), inc=True)
    return nxt

ZONES = [("Asia/Seoul", ZoneInfo("Asia/Seoul")), ("America/New_York", ny), ("Europe/London", ZoneInfo("Europe/London"))]
for i in range(140):
    rule = random_rule()
    allday = random.random() < 0.5
    base = dt.datetime(random.choice([2019, 2023, 2025, 2026]), random.randint(1, 12), random.randint(1, 28))
    if not allday: base = base.replace(hour=random.choice([0, 1, 2, 9, 14, 23]), minute=random.choice([0, 30]))
    try: start = sync_start(rule, base)
    except Exception: continue
    if start is None: continue
    extra = ""; kw = {}
    k = random.random()
    title = "반복%03d %s" % (i, rule.replace(";", " "))
    props = []
    if allday:
        if k < 0.25: extra = ";COUNT=%d" % random.randint(1, 60); 
        elif k < 0.5:
            u = start + dt.timedelta(days=random.randint(0, 900)); extra = ";UNTIL=" + fmt_d(u)
        full = rule + extra
        days = random.choice([1, 1, 1, 2, 3])
        props = ["DTSTART;VALUE=DATE:" + fmt_d(start), "DTEND;VALUE=DATE:" + fmt_d(start + dt.timedelta(days=days)), "RRULE:" + full, "SUMMARY:" + esc(title)]
        occ = list(rr.rrulestr(full, dtstart=start).between(dt.datetime(2015, 1, 1), WTO + dt.timedelta(days=5), inc=True)) if "COUNT" not in full else list(rr.rrulestr(full, dtstart=start))
        ex = []
        if occ and random.random() < 0.3:
            inwin = [o for o in occ if WFROM <= o < WTO]
            if inwin: ex = random.sample(inwin, min(len(inwin), random.randint(1, 2)))
            if ex: props.insert(3, "EXDATE;VALUE=DATE:" + ",".join(fmt_d(e) for e in ex))
        vevent(props)
        for o in occ:
            if o in ex or o > WTO + dt.timedelta(days=5): continue
            add_expected_allday(o.date(), days, title)
    else:
        zname, zone = random.choice(ZONES)
        dur = dt.timedelta(minutes=random.choice([30, 60, 90, 1500]))
        if k < 0.25: extra = ";COUNT=%d" % random.randint(1, 60)
        elif k < 0.5:
            u = (start + dt.timedelta(days=random.randint(0, 900))).replace(tzinfo=zone).astimezone(dt.timezone.utc)
            u = u + dt.timedelta(minutes=random.choice([0, 0, 59]))
            extra = ";UNTIL=" + u.strftime("%Y%m%dT%H%M%SZ")
        full = rule + extra
        props = ["DTSTART;TZID=%s:%s" % (zname, fmt_dt(start)), "DTEND;TZID=%s:%s" % (zname, fmt_dt(start + dur)), "RRULE:" + full, "SUMMARY:" + esc(title)]
        # dateutil 은 UNTIL(UTC) 을 쓰려면 dtstart 가 시간대를 가져야 합니다. 벽시계 시간 반복은 시간대 붙인 dtstart 로 계산됩니다.
        st = start.replace(tzinfo=zone)
        if "COUNT" in full: occ = list(rr.rrulestr(full, dtstart=st))
        else: occ = list(rr.rrulestr(full, dtstart=st).between(dt.datetime(2015, 1, 1, tzinfo=dt.timezone.utc), (WTO + dt.timedelta(days=5)).replace(tzinfo=dt.timezone.utc), inc=True))
        # 일광 절약 시간으로 '없는 시각'(예: 3월 둘째 일요일 02:30)에 걸리는 경우는 구현마다 다르므로 그런 규칙은 뺍니다.
        bad = False
        for o in occ:
            naive = o.replace(tzinfo=None)
            back = naive.replace(tzinfo=zone).astimezone(dt.timezone.utc).astimezone(zone).replace(tzinfo=None)
            if back != naive or o.replace(fold=1).utcoffset() != o.replace(fold=0).utcoffset(): bad = True; break
        if bad: continue
        vevent(props)
        for o in occ:
            add_expected_timed(o, dur, title)

lines.append("END:VCALENDAR")
with open(out_ics, "wb") as f:
    f.write(b"\r\n".join(fold(l) for l in lines) + b"\r\n")
expected.sort(key=lambda x: (x[1], x[3]))
with open(out_exp, "w", encoding="utf-8") as f:
    for k, s, e, t, flag in expected:
        f.write("%s|%s|%s|%s|%s\n" % (k, s.strftime("%Y-%m-%dT%H:%M:%S"), e.strftime("%Y-%m-%dT%H:%M:%S"), t, flag))
print("events in file:", uid[0], "expected instances:", len(expected))
