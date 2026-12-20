// 구글 로그인(OAuth 2.0 데스크톱 앱 방식: 루프백 주소 + PKCE)
// 근거: https://developers.google.com/identity/protocols/oauth2/native-app
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace DesktopGCal
{
    // 다시 로그인해야 할 때 던지는 예외
    public class AuthRequiredException : Exception
    {
        public AuthRequiredException(string message) : base(message) { }
    }

    public class OAuthClient
    {
        public string ClientId = "";
        public string ClientSecret = "";
    }

    public static class GoogleAuth
    {
        // 시험할 때만 바꿉니다.
        public static string AuthEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
        public static string TokenEndpoint = "https://oauth2.googleapis.com/token";
        public static string RevokeEndpoint = "https://oauth2.googleapis.com/revoke";
        public static Action<string> OpenBrowser = DefaultOpenBrowser;

        // 기본은 읽기 전용 권한만 요청합니다.
        public const string Scope = "https://www.googleapis.com/auth/calendar.readonly";
        // 일정 적기를 켰을 때만 더 요청하는 권한: 내가 주인인 캘린더의 일정 관리.
        // (events.insert 가 받는 권한 가운데 범위가 가장 좁은 것)
        public const string WriteScope = "https://www.googleapis.com/auth/calendar.events.owned";
        // 로그인하기 직전에 설정 창이 정합니다.
        public static bool RequestWrite = false;

        static string RequestedScope { get { return RequestWrite ? Scope + " " + WriteScope : Scope; } }

        // 지금 로그인에 일정 쓰기 권한이 들어 있는지(구글이 돌려준 권한 목록으로 판단)
        public static bool CanWrite
        {
            get
            {
                if (!HasToken) return false;
                try
                {
                    if (!File.Exists(AppPaths.ScopeFile)) return false;
                    foreach (string s in File.ReadAllText(AppPaths.ScopeFile).Split(new char[] { ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (s == WriteScope
                            || s == "https://www.googleapis.com/auth/calendar.events"
                            || s == "https://www.googleapis.com/auth/calendar") return true;
                    }
                }
                catch (Exception ex) { Log.Error("권한 목록 읽기", ex); }
                return false;
            }
        }

        static readonly object Gate = new object();
        static string accessToken;
        static DateTime accessExpiresUtc = DateTime.MinValue;

        static void DefaultOpenBrowser(string url)
        {
            Process.Start(url);
        }

        // ---------------- 클라이언트 파일 ----------------

        public static bool HasClient { get { return LoadClient() != null; } }
        public static bool HasToken { get { return !string.IsNullOrEmpty(LoadRefreshToken()); } }

        public static OAuthClient LoadClient()
        {
            try
            {
                string json = Secret.ReadFile(AppPaths.ClientFile);
                if (string.IsNullOrEmpty(json)) return null;
                OAuthClient c = J.FromJson<OAuthClient>(json);
                if (c == null || string.IsNullOrEmpty(c.ClientId)) return null;
                return c;
            }
            catch (Exception ex)
            {
                Log.Error("클라이언트 정보 읽기", ex);
                return null;
            }
        }

        // 구글 클라우드에서 받은 "OAuth 클라이언트" JSON 파일을 읽어 보관합니다.
        public static void ImportClientFile(string path)
        {
            string text = File.ReadAllText(path, Encoding.UTF8);
            OAuthClient c = ParseClientJson(text);
            Secret.WriteFile(AppPaths.ClientFile, J.ToJson(c));
            // 클라이언트가 바뀌면 예전 로그인은 쓸 수 없습니다.
            ClearToken();
        }

        public static OAuthClient ParseClientJson(string text)
        {
            object root;
            try { root = J.Parse(text); }
            catch (Exception) { throw new InvalidDataException("JSON 파일이 아닙니다. 구글 클라우드에서 내려받은 클라이언트 파일을 골라 주세요."); }

            object installed = J.Get(root, "installed");
            if (installed == null)
            {
                if (J.Get(root, "web") != null)
                    throw new InvalidDataException("이 파일은 '웹 애플리케이션' 유형입니다. 애플리케이션 유형을 '데스크톱 앱'으로 만든 클라이언트 파일이 필요합니다.");
                throw new InvalidDataException("클라이언트 파일 형식이 아닙니다(\"installed\" 항목이 없습니다).");
            }
            OAuthClient c = new OAuthClient();
            c.ClientId = J.Str(installed, "client_id") ?? "";
            c.ClientSecret = J.Str(installed, "client_secret") ?? "";
            if (c.ClientId.Length == 0) throw new InvalidDataException("파일에 client_id 가 없습니다.");
            return c;
        }

        // ---------------- 토큰 보관 ----------------

        static string LoadRefreshToken()
        {
            try { return Secret.ReadFile(AppPaths.TokenFile); }
            catch { return ""; }
        }

        static void SaveRefreshToken(string token)
        {
            Secret.WriteFile(AppPaths.TokenFile, token);
        }

        static void ClearToken()
        {
            lock (Gate)
            {
                accessToken = null;
                accessExpiresUtc = DateTime.MinValue;
            }
            try { if (File.Exists(AppPaths.TokenFile)) File.Delete(AppPaths.TokenFile); }
            catch (Exception ex) { Log.Error("토큰 지우기", ex); }
            try { if (File.Exists(AppPaths.ScopeFile)) File.Delete(AppPaths.ScopeFile); }
            catch (Exception ex) { Log.Error("토큰 지우기", ex); }
        }

        // 연결 끊기: 구글 쪽 권한도 되돌리고(가능하면) 저장한 토큰을 지웁니다.
        public static void Logout()
        {
            string refresh = LoadRefreshToken();
            if (!string.IsNullOrEmpty(refresh))
            {
                try
                {
                    Dictionary<string, string> form = new Dictionary<string, string>();
                    form["token"] = refresh;
                    Http.PostForm(RevokeEndpoint, form);
                }
                catch (Exception ex) { Log.Error("권한 되돌리기", ex); }
            }
            ClearToken();
        }

        // ---------------- 액세스 토큰 ----------------

        public static string GetAccessToken()
        {
            lock (Gate)
            {
                if (accessToken != null && DateTime.UtcNow < accessExpiresUtc.AddSeconds(-90)) return accessToken;

                OAuthClient client = LoadClient();
                if (client == null) throw new AuthRequiredException("클라이언트 파일이 아직 없습니다.");
                string refresh = LoadRefreshToken();
                if (string.IsNullOrEmpty(refresh)) throw new AuthRequiredException("구글 로그인이 필요합니다.");

                Dictionary<string, string> form = new Dictionary<string, string>();
                form["client_id"] = client.ClientId;
                if (client.ClientSecret.Length > 0) form["client_secret"] = client.ClientSecret;
                form["grant_type"] = "refresh_token";
                form["refresh_token"] = refresh;
                HttpResult r = Http.PostForm(TokenEndpoint, form);
                if (!r.Ok)
                {
                    string err = ErrorCode(r.Body);
                    Log.Write("토큰 갱신 실패: HTTP " + r.Status + " " + err);
                    if (err == "invalid_grant" || err == "invalid_client" || err == "unauthorized_client" || err == "deleted_client")
                    {
                        // 로그인이 만료됐거나 권한이 취소된 경우
                        throw new AuthRequiredException("구글 로그인이 만료됐습니다. 다시 로그인해 주세요.");
                    }
                    throw new NetworkException("구글 토큰 서버 오류(HTTP " + r.Status + ")", null);
                }
                object o = J.Parse(r.Body);
                string token = J.Str(o, "access_token");
                if (string.IsNullOrEmpty(token)) throw new NetworkException("토큰 응답에 access_token 이 없습니다.", null);
                accessToken = token;
                accessExpiresUtc = DateTime.UtcNow.AddSeconds(J.Int(o, "expires_in", 3600));
                // 구글이 새 refresh token 을 주면 바꿔 둡니다.
                string newRefresh = J.Str(o, "refresh_token");
                if (!string.IsNullOrEmpty(newRefresh) && newRefresh != refresh) SaveRefreshToken(newRefresh);
                return accessToken;
            }
        }

        // 서버가 401 을 주면 메모리의 액세스 토큰을 버리고 다시 받게 합니다.
        public static void InvalidateAccessToken()
        {
            lock (Gate)
            {
                accessToken = null;
                accessExpiresUtc = DateTime.MinValue;
            }
        }

        static string ErrorCode(string body)
        {
            try { return J.Str(J.Parse(body), "error") ?? ""; }
            catch { return ""; }
        }

        // ---------------- 로그인 ----------------

        // 기본 브라우저를 열어 로그인하고, 127.0.0.1 로 돌아오는 응답을 받습니다.
        // 시간이 걸리므로 화면 스레드가 아닌 곳에서 부르세요. cancel() 이 true 를 돌려주면 그만둡니다.
        public static void Login(Func<bool> cancel)
        {
            OAuthClient client = LoadClient();
            if (client == null) throw new AuthRequiredException("먼저 클라이언트 파일을 골라 주세요.");

            string verifier = Base64Url(RandomBytes(32));
            string challenge = Base64Url(Sha256(Encoding.ASCII.GetBytes(verifier)));
            string state = Base64Url(RandomBytes(16));

            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                string redirect = "http://127.0.0.1:" + port;

                string url = AuthEndpoint
                    + "?client_id=" + Uri.EscapeDataString(client.ClientId)
                    + "&redirect_uri=" + Uri.EscapeDataString(redirect)
                    + "&response_type=code"
                    + "&scope=" + Uri.EscapeDataString(RequestedScope)
                    + "&code_challenge=" + challenge
                    + "&code_challenge_method=S256"
                    + "&state=" + state;
                OpenBrowser(url);

                string code = WaitForCode(listener, state, cancel);

                Dictionary<string, string> form = new Dictionary<string, string>();
                form["client_id"] = client.ClientId;
                if (client.ClientSecret.Length > 0) form["client_secret"] = client.ClientSecret;
                form["code"] = code;
                form["code_verifier"] = verifier;
                form["grant_type"] = "authorization_code";
                form["redirect_uri"] = redirect;
                HttpResult r = Http.PostForm(TokenEndpoint, form);
                if (!r.Ok)
                {
                    Log.Write("코드 교환 실패: HTTP " + r.Status + " " + ErrorCode(r.Body));
                    throw new InvalidOperationException("구글이 로그인을 받아 주지 않았습니다(" + ErrorCode(r.Body) + "). 클라이언트 파일이 '데스크톱 앱' 유형인지 확인해 주세요.");
                }
                object o = J.Parse(r.Body);
                string refresh = J.Str(o, "refresh_token");
                string access = J.Str(o, "access_token");
                if (string.IsNullOrEmpty(refresh))
                    throw new InvalidOperationException("구글이 계속 쓸 수 있는 토큰(refresh token)을 주지 않았습니다. 구글 계정의 '서드 파티 앱 및 서비스'에서 이 앱을 지운 뒤 다시 로그인해 주세요.");
                SaveRefreshToken(refresh);
                // 구글이 실제로 허용한 권한 목록을 적어 둡니다(동의 화면에서 일부만 허용할 수 있음).
                try { File.WriteAllText(AppPaths.ScopeFile, J.Str(o, "scope") ?? ""); }
                catch (Exception ex) { Log.Error("권한 목록 저장", ex); }
                lock (Gate)
                {
                    accessToken = access;
                    accessExpiresUtc = DateTime.UtcNow.AddSeconds(J.Int(o, "expires_in", 3600));
                }
                Log.Write("구글 로그인 완료" + (CanWrite ? " (일정 쓰기 권한 포함)" : " (읽기 권한만)"));
            }
            finally
            {
                try { listener.Stop(); } catch { }
            }
        }

        static string WaitForCode(TcpListener listener, string expectedState, Func<bool> cancel)
        {
            DateTime deadline = DateTime.UtcNow.AddMinutes(10);
            while (true)
            {
                if (cancel != null && cancel()) throw new OperationCanceledException("로그인을 취소했습니다.");
                if (DateTime.UtcNow > deadline) throw new TimeoutException("10분 안에 로그인이 끝나지 않았습니다. 다시 시도해 주세요.");
                if (!listener.Pending())
                {
                    Thread.Sleep(150);
                    continue;
                }
                using (TcpClient tcp = listener.AcceptTcpClient())
                {
                    tcp.ReceiveTimeout = 5000;
                    tcp.SendTimeout = 5000;
                    NetworkStream ns = tcp.GetStream();
                    string requestLine;
                    try { requestLine = ReadRequestLine(ns); }
                    catch (IOException) { continue; }
                    if (requestLine == null) continue;

                    // 예: GET /?state=...&code=... HTTP/1.1
                    string[] parts = requestLine.Split(' ');
                    string target = parts.Length >= 2 ? parts[1] : "";
                    Dictionary<string, string> q = ParseQuery(target);

                    string gotState, code, error;
                    q.TryGetValue("state", out gotState);
                    q.TryGetValue("code", out code);
                    q.TryGetValue("error", out error);

                    if (code == null && error == null)
                    {
                        // 파비콘 같은 다른 요청
                        Respond(ns, "404 Not Found", "<p>이 주소에는 내용이 없습니다.</p>");
                        continue;
                    }
                    if (gotState != expectedState)
                    {
                        Respond(ns, "400 Bad Request", "<h2>요청이 맞지 않습니다.</h2><p>프로그램에서 다시 로그인해 주세요.</p>");
                        continue;
                    }
                    if (error != null)
                    {
                        Respond(ns, "200 OK", "<h2>연결하지 않았습니다.</h2><p>프로그램으로 돌아가 다시 시도할 수 있습니다. 이 창은 닫아도 됩니다.</p>");
                        if (error == "access_denied") throw new OperationCanceledException("구글 화면에서 허용하지 않았습니다.");
                        throw new InvalidOperationException("구글 로그인 오류: " + error);
                    }
                    Respond(ns, "200 OK", "<h2>구글 캘린더가 연결됐습니다.</h2><p>이 창은 닫아도 됩니다. 잠시 뒤 바탕화면 달력에 일정이 나타납니다.</p>");
                    return code;
                }
            }
        }

        static string ReadRequestLine(NetworkStream ns)
        {
            // 헤더 끝(빈 줄)까지 읽되 16KB 를 넘기지 않습니다.
            MemoryStream ms = new MemoryStream();
            byte[] buf = new byte[2048];
            while (ms.Length < 16384)
            {
                int n = ns.Read(buf, 0, buf.Length);
                if (n <= 0) break;
                ms.Write(buf, 0, n);
                string sofar = Encoding.ASCII.GetString(ms.GetBuffer(), 0, (int)ms.Length);
                if (sofar.IndexOf("\r\n\r\n", StringComparison.Ordinal) >= 0) break;
            }
            string text = Encoding.ASCII.GetString(ms.GetBuffer(), 0, (int)ms.Length);
            int eol = text.IndexOf("\r\n", StringComparison.Ordinal);
            if (eol <= 0) return null;
            string line = text.Substring(0, eol);
            return line.StartsWith("GET ", StringComparison.Ordinal) ? line : null;
        }

        static void Respond(NetworkStream ns, string status, string bodyHtml)
        {
            string html = "<!DOCTYPE html><html lang=\"ko\"><head><meta charset=\"utf-8\"><title>바탕화면 구글 캘린더</title></head>"
                + "<body style=\"font-family:'Malgun Gothic',sans-serif;margin:48px\">" + bodyHtml + "</body></html>";
            byte[] body = Encoding.UTF8.GetBytes(html);
            string head = "HTTP/1.1 " + status + "\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: " + body.Length
                + "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
            byte[] h = Encoding.ASCII.GetBytes(head);
            try
            {
                ns.Write(h, 0, h.Length);
                ns.Write(body, 0, body.Length);
                ns.Flush();
            }
            catch (IOException) { }
        }

        public static Dictionary<string, string> ParseQuery(string target)
        {
            Dictionary<string, string> q = new Dictionary<string, string>();
            int i = target.IndexOf('?');
            if (i < 0) return q;
            string query = target.Substring(i + 1);
            int hash = query.IndexOf('#');
            if (hash >= 0) query = query.Substring(0, hash);
            foreach (string pair in query.Split('&'))
            {
                if (pair.Length == 0) continue;
                int eq = pair.IndexOf('=');
                string k = eq < 0 ? pair : pair.Substring(0, eq);
                string v = eq < 0 ? "" : pair.Substring(eq + 1);
                try { q[Uri.UnescapeDataString(k.Replace('+', ' '))] = Uri.UnescapeDataString(v.Replace('+', ' ')); }
                catch (UriFormatException) { }
            }
            return q;
        }

        static byte[] RandomBytes(int n)
        {
            byte[] b = new byte[n];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            return b;
        }

        static byte[] Sha256(byte[] data)
        {
            using (SHA256 sha = SHA256.Create()) return sha.ComputeHash(data);
        }

        public static string Base64Url(byte[] data)
        {
            return Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }
    }
}
