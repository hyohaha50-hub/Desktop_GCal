// 바탕화면 구글 캘린더 — 공통 도구 (경로, 로그, JSON, 비밀 값 보호, HTTP)
// C# 5 문법만 사용합니다. 윈도우에 들어 있는 csc.exe 로도 빌드되게 하기 위해서입니다.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace DesktopGCal
{
    public static class AppPaths
    {
        public const string AppName = "DesktopGCal";

        // 시험할 때는 환경 변수 DESKTOPGCAL_DATA 로 저장 위치를 바꿉니다.
        static string Root(Environment.SpecialFolder folder)
        {
            string over = Environment.GetEnvironmentVariable("DESKTOPGCAL_DATA");
            string dir = string.IsNullOrEmpty(over)
                ? Path.Combine(Environment.GetFolderPath(folder), AppName)
                : over;
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return dir;
        }

        public static string DataDir { get { return Root(Environment.SpecialFolder.ApplicationData); } }
        public static string LocalDir { get { return Root(Environment.SpecialFolder.LocalApplicationData); } }

        public static string WallDir
        {
            get
            {
                string dir = Path.Combine(LocalDir, "wall");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static string SettingsFile { get { return Path.Combine(DataDir, "settings.json"); } }
        public static string ClientFile { get { return Path.Combine(DataDir, "client.dat"); } }
        public static string TokenFile { get { return Path.Combine(DataDir, "token.dat"); } }
        // 로그인할 때 구글이 허용해 준 권한 목록(비밀 값이 아닙니다)
        public static string ScopeFile { get { return Path.Combine(DataDir, "scope.txt"); } }
        public static string CacheFile { get { return Path.Combine(LocalDir, "events.dat"); } }
        public static string LogFile { get { return Path.Combine(LocalDir, "log.txt"); } }

        public static bool IsWindows
        {
            get { return Environment.OSVersion.Platform == PlatformID.Win32NT; }
        }
    }

    public static class Log
    {
        static readonly object Gate = new object();

        public static void Write(string message)
        {
            try
            {
                lock (Gate)
                {
                    string file = AppPaths.LogFile;
                    FileInfo fi = new FileInfo(file);
                    if (fi.Exists && fi.Length > 1024 * 1024)
                    {
                        string old = file + ".old";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(file, old);
                    }
                    File.AppendAllText(file,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  " + message + Environment.NewLine,
                        Encoding.UTF8);
                }
            }
            catch { }
        }

        public static void Error(string where, Exception ex)
        {
            Write("[오류] " + where + ": " + ex.GetType().Name + ": " + ex.Message);
            // 원인을 찾을 수 있게 어디서 났는지도 남깁니다(주소·토큰 같은 값은 들어가지 않습니다).
            if (!(ex is NetworkException) && !(ex is AuthRequiredException)) Write(ex.ToString());
        }
    }

    // JavaScriptSerializer 로 읽은 값(Dictionary<string,object>, 배열)을 다루는 도우미
    public static class J
    {
        public static object Parse(string json)
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = int.MaxValue;
            return ser.DeserializeObject(json);
        }

        public static string ToJson(object value)
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = int.MaxValue;
            return ser.Serialize(value);
        }

        public static T FromJson<T>(string json)
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = int.MaxValue;
            return ser.Deserialize<T>(json);
        }

        public static object Get(object obj, string key)
        {
            IDictionary<string, object> d = obj as IDictionary<string, object>;
            if (d == null) return null;
            object v;
            return d.TryGetValue(key, out v) ? v : null;
        }

        public static string Str(object obj, string key)
        {
            object v = Get(obj, key);
            return v == null ? null : Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static bool Bool(object obj, string key, bool fallback)
        {
            object v = Get(obj, key);
            if (v is bool) return (bool)v;
            return fallback;
        }

        public static int Int(object obj, string key, int fallback)
        {
            object v = Get(obj, key);
            if (v == null) return fallback;
            try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }

        public static List<object> List(object obj, string key)
        {
            List<object> list = new List<object>();
            object v = Get(obj, key);
            IEnumerable e = v as IEnumerable;
            if (e == null || v is string) return list;
            foreach (object item in e) list.Add(item);
            return list;
        }
    }

    // 윈도우 DPAPI(현재 사용자) 로 비밀 값을 보호합니다. 다른 사용자·다른 PC 에서는 풀 수 없습니다.
    public static class Secret
    {
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("DesktopGCal.v1");

        public static string Protect(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return "";
            byte[] data = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(data);
        }

        public static string Unprotect(string protectedText)
        {
            if (string.IsNullOrEmpty(protectedText)) return "";
            try
            {
                byte[] data = ProtectedData.Unprotect(Convert.FromBase64String(protectedText), Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(data);
            }
            catch (Exception ex)
            {
                Log.Error("비밀 값 풀기", ex);
                return "";
            }
        }

        public static void WriteFile(string path, string plain)
        {
            File.WriteAllText(path, Protect(plain), Encoding.ASCII);
        }

        public static string ReadFile(string path)
        {
            if (!File.Exists(path)) return "";
            return Unprotect(File.ReadAllText(path, Encoding.ASCII).Trim());
        }
    }

    public class HttpResult
    {
        public int Status;
        public string Body;
        public bool Ok { get { return Status >= 200 && Status < 300; } }
    }

    // 네트워크가 안 될 때(오프라인, 시간 초과) 던지는 예외. 로그인 문제와 구분합니다.
    public class NetworkException : Exception
    {
        public NetworkException(string message, Exception inner) : base(message, inner) { }
    }

    public static class Http
    {
        static Http()
        {
            try
            {
                // TLS 1.2 (3072) 를 반드시 포함합니다.
                ServicePointManager.SecurityProtocol = ServicePointManager.SecurityProtocol | (SecurityProtocolType)3072;
                ServicePointManager.Expect100Continue = false;
            }
            catch { }
        }

        public static HttpResult Get(string url, string bearerToken)
        {
            HttpWebRequest req = Create(url);
            req.Method = "GET";
            if (!string.IsNullOrEmpty(bearerToken)) req.Headers["Authorization"] = "Bearer " + bearerToken;
            return Send(req);
        }

        // 글자로 바꾸지 않은 원래 바이트로 받습니다(ICS 줄 잇기를 바이트 단위로 풀기 위해).
        public static HttpResult GetBytes(string url, out byte[] data)
        {
            data = new byte[0];
            HttpWebRequest req = Create(url);
            req.Method = "GET";
            try
            {
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    HttpResult r = new HttpResult();
                    r.Status = (int)resp.StatusCode;
                    r.Body = "";
                    using (Stream s = resp.GetResponseStream())
                    using (MemoryStream ms = new MemoryStream())
                    {
                        byte[] buf = new byte[16384];
                        int n;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0)
                        {
                            ms.Write(buf, 0, n);
                            if (ms.Length > 64L * 1024 * 1024) throw new IOException("파일이 너무 큽니다.");
                        }
                        data = ms.ToArray();
                    }
                    return r;
                }
            }
            catch (WebException ex)
            {
                HttpWebResponse resp = ex.Response as HttpWebResponse;
                if (resp != null)
                {
                    using (resp) return Read(resp);
                }
                throw new NetworkException("서버에 연결하지 못했습니다: " + ex.Status, ex);
            }
            catch (IOException ex)
            {
                throw new NetworkException("응답을 읽지 못했습니다.", ex);
            }
        }

        public static HttpResult PostJson(string url, string json, string bearerToken)
        {
            byte[] body = Encoding.UTF8.GetBytes(json ?? "");
            HttpWebRequest req = Create(url);
            req.Method = "POST";
            req.ContentType = "application/json; charset=utf-8";
            req.ContentLength = body.Length;
            if (!string.IsNullOrEmpty(bearerToken)) req.Headers["Authorization"] = "Bearer " + bearerToken;
            try
            {
                using (Stream s = req.GetRequestStream()) s.Write(body, 0, body.Length);
            }
            catch (WebException ex)
            {
                throw new NetworkException("서버에 연결하지 못했습니다: " + ex.Status, ex);
            }
            catch (IOException ex)
            {
                throw new NetworkException("서버에 연결하지 못했습니다.", ex);
            }
            return Send(req);
        }

        public static HttpResult PostForm(string url, IDictionary<string, string> form)
        {
            StringBuilder sb = new StringBuilder();
            foreach (KeyValuePair<string, string> kv in form)
            {
                if (sb.Length > 0) sb.Append('&');
                sb.Append(Uri.EscapeDataString(kv.Key)).Append('=').Append(Uri.EscapeDataString(kv.Value ?? ""));
            }
            byte[] body = Encoding.UTF8.GetBytes(sb.ToString());
            HttpWebRequest req = Create(url);
            req.Method = "POST";
            req.ContentType = "application/x-www-form-urlencoded";
            req.ContentLength = body.Length;
            try
            {
                using (Stream s = req.GetRequestStream()) s.Write(body, 0, body.Length);
            }
            catch (WebException ex)
            {
                throw new NetworkException("서버에 연결하지 못했습니다: " + ex.Status, ex);
            }
            catch (IOException ex)
            {
                throw new NetworkException("서버에 연결하지 못했습니다.", ex);
            }
            return Send(req);
        }

        static HttpWebRequest Create(string url)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "DesktopGCal/1.0";
            req.Timeout = 30000;
            req.ReadWriteTimeout = 30000;
            req.AllowAutoRedirect = true;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            return req;
        }

        static HttpResult Send(HttpWebRequest req)
        {
            try
            {
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    return Read(resp);
                }
            }
            catch (WebException ex)
            {
                HttpWebResponse resp = ex.Response as HttpWebResponse;
                if (resp != null)
                {
                    using (resp) return Read(resp);
                }
                throw new NetworkException("서버에 연결하지 못했습니다: " + ex.Status, ex);
            }
            catch (IOException ex)
            {
                throw new NetworkException("응답을 읽지 못했습니다.", ex);
            }
        }

        static HttpResult Read(HttpWebResponse resp)
        {
            HttpResult r = new HttpResult();
            r.Status = (int)resp.StatusCode;
            using (Stream s = resp.GetResponseStream())
            using (StreamReader reader = new StreamReader(s, Encoding.UTF8))
            {
                r.Body = reader.ReadToEnd();
            }
            return r;
        }
    }

    public static class ColorUtil
    {
        public static Color Parse(string hex, Color fallback)
        {
            if (string.IsNullOrEmpty(hex)) return fallback;
            string h = hex.Trim().TrimStart('#');
            if (h.Length != 6) return fallback;
            int v;
            if (!int.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return fallback;
            return Color.FromArgb(255, (v >> 16) & 255, (v >> 8) & 255, v & 255);
        }

        public static string ToHex(Color c)
        {
            return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        }

        // 배경색 위에 놓을 글자색(흰색/검은색)을 밝기로 고릅니다.
        public static Color TextOn(Color background)
        {
            double lum = (0.299 * background.R + 0.587 * background.G + 0.114 * background.B) / 255.0;
            return lum > 0.62 ? Color.FromArgb(32, 33, 36) : Color.White;
        }

        public static Color Blend(Color a, Color b, double t)
        {
            return Color.FromArgb(255,
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }
    }
}
