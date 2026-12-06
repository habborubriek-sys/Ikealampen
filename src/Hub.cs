using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace IkeaLampen
{
    // ------------------------------------------------------------------
    // JSON-hulpjes
    // ------------------------------------------------------------------
    static class Json
    {
        static readonly JavaScriptSerializer S = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        public static object Parse(string s) { return string.IsNullOrWhiteSpace(s) ? null : S.DeserializeObject(s); }
        public static string Write(object o) { return S.Serialize(o); }

        public static Dictionary<string, object> Obj(object o, string key)
        {
            var d = o as Dictionary<string, object>;
            object v;
            return d != null && d.TryGetValue(key, out v) ? v as Dictionary<string, object> : null;
        }
        public static object Get(Dictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }
        public static string Str(Dictionary<string, object> d, string key)
        {
            var v = Get(d, key); return v == null ? null : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
        }
        public static double? Num(Dictionary<string, object> d, string key)
        {
            var v = Get(d, key);
            if (v == null || v is string || v is bool) return null;
            try { return Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); } catch { return null; }
        }
        public static bool Bool(Dictionary<string, object> d, string key, bool def)
        {
            var v = Get(d, key); return v is bool ? (bool)v : def;
        }
        public static IEnumerable<Dictionary<string, object>> List(object o)
        {
            var arr = o as object[];
            if (arr == null) yield break;
            foreach (var x in arr) { var d = x as Dictionary<string, object>; if (d != null) yield return d; }
        }
    }

    // ------------------------------------------------------------------
    // Instellingen (in %APPDATA%\IkeaLampen\config.json)
    // ------------------------------------------------------------------
    class Config
    {
        public string Ip;
        public string Token;
        public bool TrayHintShown;
        public bool Compact, TopMost;
        public List<string> SceneOrder = new List<string>();
        public string FullBounds, CompactBounds; // "x,y,b,h"

        static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "IkeaLampen"); } }
        static string FilePath { get { return Path.Combine(Dir, "config.json"); } }

        public static Config Load()
        {
            var c = new Config();
            try
            {
                if (File.Exists(FilePath))
                {
                    var d = Json.Parse(File.ReadAllText(FilePath)) as Dictionary<string, object>;
                    c.Ip = Json.Str(d, "ip");
                    c.Token = Unprotect(Json.Str(d, "token"));
                    c.TrayHintShown = Json.Bool(d, "trayHintShown", false);
                    c.Compact = Json.Bool(d, "compact", false);
                    c.TopMost = Json.Bool(d, "topMost", false);
                    c.FullBounds = Json.Str(d, "fullBounds");
                    c.CompactBounds = Json.Str(d, "compactBounds");
                    var order = Json.Get(d, "sceneOrder") as object[];
                    if (order != null) c.SceneOrder = order.Select(x => Convert.ToString(x)).ToList();
                }
            }
            catch { }
            return c;
        }

        public void Save()
        {
            Directory.CreateDirectory(Dir);
            var d = new Dictionary<string, object>
            {
                { "ip", Ip }, { "token", Protect(Token) }, { "trayHintShown", TrayHintShown },
                { "compact", Compact }, { "topMost", TopMost }, { "fullBounds", FullBounds }, { "compactBounds", CompactBounds },
                { "sceneOrder", SceneOrder.ToArray() },
            };
            File.WriteAllText(FilePath, Json.Write(d));
        }

        // De toegangscode wordt versleuteld met Windows (DPAPI): alleen jouw Windows-account kan hem lezen.
        static string Protect(string token)
        {
            if (string.IsNullOrEmpty(token)) return null;
            try { return "dpapi:" + Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser)); }
            catch { return token; }
        }

        static string Unprotect(string stored)
        {
            if (string.IsNullOrEmpty(stored) || !stored.StartsWith("dpapi:")) return stored;
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored.Substring(6)), null, DataProtectionScope.CurrentUser)); }
            catch { return null; }
        }

        public bool HasHub { get { return !string.IsNullOrEmpty(Ip) && !string.IsNullOrEmpty(Token); } }
    }

    // ------------------------------------------------------------------
    // Gegevens van één lamp of stopcontact
    // ------------------------------------------------------------------
    class Lamp
    {
        public string Id, Type, Name, RoomId, RoomName, ColorMode;
        public List<string> Sets = new List<string>(); // groepen (device sets) waar dit apparaat in zit
        public bool Reachable, IsOn;
        public double? Level, Temp, TempMin, TempMax, Hue, Sat;

        static double? ToKelvin(double? v)
        {
            if (v == null) return null;
            return v > 0 && v < 1000 ? Math.Round(1000000.0 / v.Value) : v; // sommige lampen geven mireds
        }

        public static Lamp From(Dictionary<string, object> d)
        {
            var type = Json.Str(d, "deviceType");
            if (type != "light" && type != "outlet") return null;
            var a = Json.Obj(d, "attributes");
            var caps = Json.Obj(d, "capabilities");
            var recv = new HashSet<string>(Json.Get(caps, "canReceive") is object[]
                ? ((object[])Json.Get(caps, "canReceive")).Select(x => Convert.ToString(x)) : new string[0]);
            var room = Json.Obj(d, "room");
            var l = new Lamp
            {
                Id = Json.Str(d, "id"),
                Type = type,
                Name = Json.Str(a, "customName"),
                RoomId = Json.Str(room, "id") ?? "_none",
                RoomName = Json.Str(room, "name") ?? "Zonder kamer",
                Reachable = Json.Bool(d, "isReachable", true),
                IsOn = Json.Bool(a, "isOn", false),
                ColorMode = Json.Str(a, "colorMode"),
            };
            if (string.IsNullOrEmpty(l.Name)) l.Name = "Naamloos";
            foreach (var set in Json.List(Json.Get(d, "deviceSet"))) { var sid = Json.Str(set, "id"); if (sid != null) l.Sets.Add(sid); }
            if (recv.Contains("lightLevel")) l.Level = Json.Num(a, "lightLevel");
            if (recv.Contains("colorTemperature"))
            {
                l.Temp = Json.Num(a, "colorTemperature");
                var k1 = ToKelvin(Json.Num(a, "colorTemperatureMin"));
                var k2 = ToKelvin(Json.Num(a, "colorTemperatureMax"));
                if (k1 != null && k2 != null) { l.TempMin = Math.Min(k1.Value, k2.Value); l.TempMax = Math.Max(k1.Value, k2.Value); }
                if (l.Temp == null || l.TempMin == null) l.Temp = null;
            }
            if (recv.Contains("colorHue"))
            {
                l.Hue = Json.Num(a, "colorHue") ?? 0;
                l.Sat = Json.Num(a, "colorSaturation") ?? 1;
            }
            return l;
        }

        public string Signature { get { return Id + "|" + RoomId + "|" + Name + "|" + Reachable + "|" + (Level != null) + (Temp != null) + (Hue != null); } }
    }

    // Een scène met de apparaten die hij aanstuurt
    class Scene
    {
        public string Id, Name;
        public List<string> OnTargets = new List<string>();   // apparaten (of groepen) die de scène AAN zet
        public List<string> AllTargets = new List<string>();  // alle apparaten (of groepen) in de scène
        public DateTime? LastTriggered, LastUndo;
    }

    // ------------------------------------------------------------------
    // Verbinding met de DIRIGERA-hub (lokale REST-interface, poort 8443)
    // ------------------------------------------------------------------
    class HubClient
    {
        readonly string ip, token;

        static HubClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)12288; } catch { } // TLS 1.3 waar Windows dat kent
            ServicePointManager.Expect100Continue = false;
            ServicePointManager.DefaultConnectionLimit = 16;
            // De hub gebruikt een eigen (zelfondertekend) certificaat. Dat accepteren we alleen voor poort 8443.
            ServicePointManager.ServerCertificateValidationCallback = (sender, cert, chain, errors) =>
            {
                if (errors == System.Net.Security.SslPolicyErrors.None) return true;
                var req = sender as HttpWebRequest;
                return req != null && req.RequestUri.Port == 8443;
            };
        }

        public HubClient(string ip, string token) { this.ip = ip; this.token = token; }

        static string Send(string method, string url, string body, string contentType, string token, int timeoutMs, bool keepAlive = true)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = method;
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.KeepAlive = keepAlive;
                req.Proxy = null; // de hub staat in je eigen netwerk: nooit via een proxy
                if (token != null) req.Headers["Authorization"] = "Bearer " + token;
                if (body != null)
                {
                    var bytes = Encoding.UTF8.GetBytes(body);
                    req.ContentType = contentType;
                    req.ContentLength = bytes.Length;
                    using (var st = req.GetRequestStream()) st.Write(bytes, 0, bytes.Length);
                }
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return r.ReadToEnd();
            }
            catch (WebException ex)
            {
                var resp = ex.Response as HttpWebResponse;
                if (resp == null) throw new HubException(Explain(ex, url), 0);
                int code = (int)resp.StatusCode;
                string detail = "";
                try
                {
                    using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) detail = r.ReadToEnd();
                    detail = detail.Replace("\r", " ").Replace("\n", " ").Trim();
                    if (detail.Length > 160) detail = detail.Substring(0, 160) + "…";
                }
                catch { }
                try { resp.Close(); } catch { }
                var msg = code == 401 || code == 403 ? "De hub weigert de toegang (" + code + ")." : "De hub gaf een fout (" + code + ").";
                throw new HubException(msg, code) { Detail = detail };
            }
            catch (HubException) { throw; }
            catch (Exception ex)
            {
                throw new HubException("Verbinding met de hub mislukt. (technisch: " + ex.GetType().Name + ": " + ex.Message + ")", 0);
            }
        }

        static string Explain(WebException ex, string url)
        {
            var host = new Uri(url).Host;
            var detail = ex.Message;
            var inner = ex.InnerException;
            while (inner != null) { detail += " → " + inner.Message; inner = inner.InnerException; }
            switch (ex.Status)
            {
                case WebExceptionStatus.SecureChannelFailure:
                case WebExceptionStatus.TrustFailure:
                    return "De hub op " + host + " is bereikbaar, maar de beveiligde verbinding mislukt. (technisch: " + ex.Status + ": " + detail + ")";
                case WebExceptionStatus.Timeout:
                case WebExceptionStatus.ConnectFailure:
                    return "Geen antwoord van " + host + " op poort 8443. Klopt het IP-adres en zit je pc op hetzelfde netwerk als de hub? (technisch: " + ex.Status + ")";
                default:
                    return "Verbinding met " + host + " mislukt. (technisch: " + ex.Status + ": " + detail + ")";
            }
        }

        string Url(string path) { return "https://" + ip + ":8443/v1" + path; }

        public virtual List<Lamp> GetLamps()
        {
            var data = Json.Parse(Send("GET", Url("/devices"), null, null, token, 8000));
            return Json.List(data).Select(Lamp.From).Where(l => l != null).ToList();
        }

        public virtual List<Scene> GetScenes()
        {
            var data = Json.Parse(Send("GET", Url("/scenes"), null, null, token, 8000));
            return Json.List(data)
                .Where(s => Json.Str(s, "type") == "userScene")
                .Select(ParseScene)
                .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        static DateTime? Time(Dictionary<string, object> d, string key)
        {
            var t = Json.Str(d, key);
            DateTime v;
            if (t != null && DateTime.TryParse(t, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out v))
                return v;
            return null;
        }

        static Scene ParseScene(Dictionary<string, object> s)
        {
            var sc = new Scene
            {
                Id = Json.Str(s, "id"),
                Name = Json.Str(Json.Obj(s, "info"), "name") ?? "Scène",
                LastTriggered = Time(s, "lastTriggered"),
                LastUndo = Time(s, "lastUndo"),
            };
            foreach (var a in Json.List(Json.Get(s, "actions")))
            {
                if (!Json.Bool(a, "enabled", true)) continue;
                var id = Json.Str(a, "id") ?? Json.Str(a, "deviceId");
                if (id == null) continue;
                sc.AllTargets.Add(id);
                var attrs = Json.Obj(a, "attributes");
                if (Json.Bool(attrs, "isOn", false)) sc.OnTargets.Add(id);
            }
            return sc;
        }

        public virtual void SetAttributes(string id, Dictionary<string, object> attributes)
        {
            var body = Json.Write(new object[] { new Dictionary<string, object> { { "attributes", attributes } } });
            Send("PATCH", Url("/devices/" + id), body, "application/json", token, 8000);
        }

        public virtual void TriggerScene(string id)
        {
            Send("POST", Url("/scenes/" + id + "/trigger"), "", "application/json", token, 8000);
        }

        // ---------------- Koppelen (OAuth met PKCE, zoals de IKEA-app) ----------------
        const string Alphabet = "_-~.abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

        public static string NewVerifier()
        {
            var bytes = new byte[128];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            var sb = new StringBuilder();
            foreach (var b in bytes) sb.Append(Alphabet[b % Alphabet.Length]);
            return sb.ToString();
        }

        static string Challenge(string verifier)
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.ASCII.GetBytes(verifier));
                return Convert.ToBase64String(hash).TrimEnd(new[] { '=' }).Replace('+', '-').Replace('/', '_');
            }
        }

        public static string StartPairing(string ip, string verifier)
        {
            var url = "https://" + ip + ":8443/v1/oauth/authorize?audience=homesmart.local&response_type=code&code_challenge="
                      + Challenge(verifier) + "&code_challenge_method=S256";
            var d = Json.Parse(Send("GET", url, null, null, null, 8000, false)) as Dictionary<string, object>;
            var code = Json.Str(d, "code");
            if (string.IsNullOrEmpty(code)) throw new HubException("Onverwacht antwoord van de hub.", 0);
            return code;
        }

        public static string FinishPairing(string ip, string code, string verifier)
        {
            var body = "code=" + Uri.EscapeDataString(code) + "&name=" + Uri.EscapeDataString(Environment.MachineName)
                       + "&grant_type=authorization_code&code_verifier=" + Uri.EscapeDataString(verifier);
            var d = Json.Parse(Send("POST", "https://" + ip + ":8443/v1/oauth/token", body,
                                    "application/x-www-form-urlencoded", null, 8000, false)) as Dictionary<string, object>;
            var t = Json.Str(d, "access_token");
            if (string.IsNullOrEmpty(t)) throw new HubException("Geen toegangscode ontvangen.", 0);
            return t;
        }

        // ---------------- Hub zoeken: apparaten in je netwerk met poort 8443 open ----------------
        public class Found { public string Ip, Name, Note, Code, Verifier; public bool Confirmed; }

        static bool IsPrivate(byte[] b)
        {
            return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
        }
        public class DiscoverResult { public List<string> Subnets = new List<string>(); public List<Found> Hubs = new List<Found>(); }

        public static DiscoverResult Discover()
        {
            var result = new DiscoverResult();
            var candidates = new List<string>();
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var b = ua.Address.GetAddressBytes();
                    if (!IsPrivate(b)) continue; // alleen je eigen (thuis)netwerk doorzoeken
                    var prefix = b[0] + "." + b[1] + "." + b[2] + ".";
                    if (!result.Subnets.Contains(prefix + "x")) result.Subnets.Add(prefix + "x");
                    for (int i = 1; i < 255; i++)
                    {
                        var ip = prefix + i;
                        if (ip != ua.Address.ToString() && !candidates.Contains(ip)) candidates.Add(ip);
                    }
                }
            }

            // Alle verbindingen tegelijk proberen (asynchroon), dan 1,5 seconde wachten.
            var open = new List<string>();
            var clients = new List<TcpClient>();
            foreach (var ip in candidates)
            {
                try
                {
                    var c = new TcpClient();
                    clients.Add(c);
                    var ipCopy = ip;
                    c.BeginConnect(ip, 8443, ar =>
                    {
                        try { c.EndConnect(ar); lock (open) open.Add(ipCopy); } catch { }
                    }, null);
                }
                catch { }
            }
            Thread.Sleep(1500);
            foreach (var c in clients) { try { c.Close(); } catch { } }
            Thread.Sleep(50);
            open = open.Distinct().ToList();

            // Controleer of het echt een DIRIGERA is: die beantwoordt de koppel-URL.
            Parallel.ForEach(open, ip =>
            {
                var f = new Found { Ip = ip };
                try { f.Name = System.Net.Dns.GetHostEntry(ip).HostName; } catch { }
                // Let op: de hub staat maar één openstaand koppelverzoek toe. Daarom bewaren we
                // de code van dit verzoek en gebruiken we die bij het koppelen opnieuw.
                try { f.Verifier = NewVerifier(); f.Code = StartPairing(ip, f.Verifier); f.Confirmed = true; }
                catch (HubException ex)
                {
                    bool looksLikeHub = f.Name != null && f.Name.StartsWith("gw2-", StringComparison.OrdinalIgnoreCase);
                    f.Note = looksLikeHub && ex.Status == 404
                        ? "Dit is waarschijnlijk je hub, maar er staat nog een eerder koppelverzoek open. Wacht 2 minuten en zoek opnieuw."
                        : ex.Status > 0 ? "Reageert, maar is geen DIRIGERA (antwoord " + ex.Status + ")." : ex.Message;
                }
                catch (Exception ex) { f.Note = ex.Message; }
                lock (result.Hubs) result.Hubs.Add(f);
            });
            result.Hubs = result.Hubs.OrderByDescending(h => h.Confirmed).ThenBy(h => h.Ip, StringComparer.Ordinal).ToList();
            return result;
        }
    }

    class HubException : Exception
    {
        public int Status;
        public string Detail = "";
        public string Full { get { return Message + (string.IsNullOrEmpty(Detail) ? "" : " (antwoord van de hub: " + Detail + ")"); } }
        public HubException(string msg, int status) : base(msg) { Status = status; }
    }

    // ------------------------------------------------------------------
    // Verstuurt hooguit ~4 opdrachten per seconde tijdens het schuiven,
    // en altijd de laatste waarde.
    // ------------------------------------------------------------------
    class Throttler
    {
        readonly object gate = new object();
        Action pending;
        bool running;
        DateTime last = DateTime.MinValue;
        readonly int intervalMs;
        readonly Action<Exception> onError;

        public Throttler(int intervalMs, Action<Exception> onError) { this.intervalMs = intervalMs; this.onError = onError; }

        public void Push(Action a)
        {
            lock (gate)
            {
                pending = a;
                if (running) return;
                running = true;
            }
            ThreadPool.QueueUserWorkItem(_ => Loop());
        }

        void Loop()
        {
            while (true)
            {
                var wait = intervalMs - (int)(DateTime.UtcNow - last).TotalMilliseconds;
                if (wait > 0) Thread.Sleep(wait);
                Action a;
                lock (gate)
                {
                    a = pending; pending = null;
                    if (a == null) { running = false; return; }
                }
                last = DateTime.UtcNow;
                try { a(); } catch (Exception ex) { onError(ex); }
            }
        }
    }
}
