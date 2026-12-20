# -*- coding: utf-8 -*-
# 비공개 주소 방식 시험용 작은 서버: tests/data 의 일정으로 구글 형식과 비슷한 ICS 를 만들어 줍니다.
# 사용: python3 feed_server.py 포트
import json, os, sys
from http.server import BaseHTTPRequestHandler, HTTPServer

HERE = os.path.dirname(os.path.abspath(__file__))

def esc(s):
    return s.replace('\\', '\\\\').replace(';', '\\;').replace(',', '\\,').replace('\n', '\\n')

def fold(line):
    b = line.encode('utf-8')
    out = []
    while len(b) > 75:
        cut = 75
        while (b[cut] & 0xC0) == 0x80:
            cut -= 1
        out.append(b[:cut])
        b = b' ' + b[cut:]
    out.append(b)
    return b'\r\n'.join(out)

def ics(name, files, twice_same_day=False):
    lines = ['BEGIN:VCALENDAR', 'PRODID:-//Google Inc//Google Calendar 70.9054//EN', 'VERSION:2.0',
             'CALSCALE:GREGORIAN', 'METHOD:PUBLISH', 'X-WR-CALNAME:' + name, 'X-WR-TIMEZONE:Asia/Seoul']
    for f in files:
        items = json.load(open(os.path.join(HERE, 'data', f), encoding='utf-8'))['items']
        for it in items:
            lines.append('BEGIN:VEVENT')
            s, e = it['start'], it['end']
            if 'date' in s:
                lines.append('DTSTART;VALUE=DATE:' + s['date'].replace('-', ''))
                lines.append('DTEND;VALUE=DATE:' + e['date'].replace('-', ''))
            else:
                # +09:00 → UTC
                from datetime import datetime, timezone
                for key, v in (('DTSTART', s['dateTime']), ('DTEND', e['dateTime'])):
                    d = datetime.fromisoformat(v).astimezone(timezone.utc)
                    lines.append(key + ':' + d.strftime('%Y%m%dT%H%M%SZ'))
            lines.append('DTSTAMP:20261220T000000Z')
            lines.append('UID:' + it['id'] + '@google.com')
            if 'description' in it:
                lines.append('DESCRIPTION:' + esc(it['description']))
            lines.append('STATUS:CONFIRMED')
            lines.append('SUMMARY:' + esc(it['summary']))
            lines.append('TRANSP:TRANSPARENT')
            lines.append('END:VEVENT')
    if twice_same_day:
        # 한 캘린더 안에 정말로 똑같은 일정이 두 개 있는 경우(지우면 안 됨)
        for uid in ('same1', 'same2'):
            lines += ['BEGIN:VEVENT', 'DTSTART;VALUE=DATE:20261210', 'DTEND;VALUE=DATE:20261211',
                      'DTSTAMP:20261220T000000Z', 'UID:' + uid + '@google.com', 'SUMMARY:똑같은 일정 두 개', 'END:VEVENT']
    lines.append('END:VCALENDAR')
    return b'\r\n'.join(fold(l) for l in lines) + b'\r\n'

class H(BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def do_GET(self):
        p = self.path.split('?')[0]
        if p in ('/feed.ics', '/feed2.ics'):
            body, ctype, code = ics('내 일정', ['primary_events.json', 'extra_timed.json'], True), 'text/calendar; charset=UTF-8', 200
        elif p == '/holiday.ics':
            body, ctype, code = ics('대한민국의 휴일', ['holiday_events.json']), 'text/calendar; charset=UTF-8', 200
        elif p == '/html':
            body, ctype, code = b'<html><body>login</body></html>', 'text/html', 200
        else:
            body, ctype, code = b'not found', 'text/plain', 404
        self.send_response(code)
        self.send_header('Content-Type', ctype)
        self.send_header('Content-Length', str(len(body)))
        self.end_headers()
        self.wfile.write(body)

if __name__ == '__main__':
    HTTPServer(('127.0.0.1', int(sys.argv[1])), H).serve_forever()
