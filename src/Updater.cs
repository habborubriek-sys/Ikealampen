using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;

namespace IkeaLampen
{
    // ------------------------------------------------------------------
    // Updates via de repository github.com/habborubriek-sys/Ikealampen (map release/).
    // Werkwijze: nieuwe exe downloaden naast de huidige, de draaiende exe
    // hernoemen naar .old (dat mag in Windows), de nieuwe op zijn plek
    // zetten en opnieuw starten. De .old wordt bij de volgende start opgeruimd.
    // ------------------------------------------------------------------
    static class Updater
    {
        const string Repo = "habborubriek-sys/Ikealampen";
        const string AssetName = "IkeaLampen.exe";

        public class Release { public Version Version; public string Tag, Notes, DownloadUrl, PageUrl, Sha256; }

        public static Version Current { get { return Assembly.GetExecutingAssembly().GetName().Version; } }

        public static string CurrentText { get { var v = Current; return v.Major + "." + v.Minor + (v.Build > 0 ? "." + v.Build : ""); } }

        static string Get(string url, string accept)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "IkeaLampen/" + CurrentText;
            req.Accept = accept;
            req.Timeout = 15000;
            req.ReadWriteTimeout = 15000;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return r.ReadToEnd();
        }

        public static Version ParseTag(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return null;
            var t = tag.TrimStart('v', 'V').Trim();
            var parts = t.Split('.').Select(p => new string(p.TakeWhile(char.IsDigit).ToArray())).Where(p => p.Length > 0).ToList();
            while (parts.Count < 2) parts.Add("0");
            Version v;
            return Version.TryParse(string.Join(".", parts.Take(4)), out v) ? v : null;
        }

        // Leest release/latest.json uit de repository, bijv.:
        // { "version": "1.3.1", "notes": "...", "url": "https://raw.githubusercontent.com/.../IkeaLampen.exe", "sha256": "..." }
        // Geeft de release terug als die nieuwer is dan deze versie, anders null.
        public static Release CheckForUpdate()
        {
            var url = "https://raw.githubusercontent.com/" + Repo + "/main/release/latest.json?t=" + DateTime.UtcNow.Ticks;
            var json = Json.Parse(Get(url, "application/json")) as Dictionary<string, object>;
            if (json == null) return null;
            var rel = new Release
            {
                Tag = Json.Str(json, "version"),
                Notes = Json.Str(json, "notes") ?? "",
                DownloadUrl = Json.Str(json, "url"),
                Sha256 = Json.Str(json, "sha256"),
                PageUrl = "https://github.com/" + Repo,
            };
            rel.Version = ParseTag(rel.Tag);
            if (rel.Version == null || string.IsNullOrEmpty(rel.DownloadUrl)) return null;
            if (!rel.DownloadUrl.StartsWith("https://raw.githubusercontent.com/" + Repo + "/", StringComparison.OrdinalIgnoreCase)) return null; // alleen uit onze eigen repository
            return Normalize(rel.Version) > Normalize(Current) ? rel : null;
        }

        static Version Normalize(Version v)
        {
            return new Version(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build), Math.Max(0, v.Revision));
        }

        // Downloadt en installeert de update. Geeft het pad van de nieuwe exe terug.
        public static string Install(Release rel) { return Install(rel, Process.GetCurrentProcess().MainModule.FileName); }

        public static string Install(Release rel, string exe)
        {
            var dir = Path.GetDirectoryName(exe);
            var newPath = Path.Combine(dir, "IkeaLampen.exe.new");
            var oldPath = exe + ".old";

            var req = WebRequest.Create(rel.DownloadUrl);
            req.Timeout = 60000;
            var http = req as HttpWebRequest;
            if (http != null) { http.UserAgent = "IkeaLampen/" + CurrentText; http.ReadWriteTimeout = 60000; http.AllowAutoRedirect = true; }
            using (var resp = req.GetResponse())
            using (var src = resp.GetResponseStream())
            using (var dst = File.Create(newPath))
                src.CopyTo(dst);

            // Controle: is het een echt Windows-programma?
            var head = new byte[2];
            using (var f = File.OpenRead(newPath)) f.Read(head, 0, 2);
            if (new FileInfo(newPath).Length < 20000 || head[0] != 'M' || head[1] != 'Z')
            {
                File.Delete(newPath);
                throw new Exception("De gedownloade update is ongeldig.");
            }

            // Controle: klopt de vingerafdruk met wat in latest.json staat?
            if (!string.IsNullOrEmpty(rel.Sha256))
            {
                string hash;
                using (var sha = System.Security.Cryptography.SHA256.Create())
                using (var f = File.OpenRead(newPath))
                    hash = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
                if (!string.Equals(hash, rel.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(newPath);
                    throw new Exception("De gedownloade update is beschadigd (controle mislukt). Probeer het later opnieuw.");
                }
            }

            if (File.Exists(oldPath)) File.Delete(oldPath);
            File.Move(exe, oldPath);           // draaiende exe opzij zetten
            try { File.Move(newPath, exe); }   // nieuwe op zijn plek
            catch { File.Move(oldPath, exe); throw; }
            return exe;
        }

        // Bij het opstarten: overblijfsel van een vorige update opruimen.
        public static void CleanupOld()
        {
            try
            {
                var exe = Process.GetCurrentProcess().MainModule.FileName;
                foreach (var p in new[] { exe + ".old", Path.Combine(Path.GetDirectoryName(exe), "IkeaLampen.exe.new") })
                    if (File.Exists(p)) File.Delete(p);
            }
            catch { }
        }

        // Kan de app in zijn eigen map schrijven? (Niet in bijv. C:\Program Files.)
        public static bool CanWriteOwnFolder()
        {
            try
            {
                var dir = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName);
                var test = Path.Combine(dir, ".write-test");
                File.WriteAllText(test, "x"); File.Delete(test);
                return true;
            }
            catch { return false; }
        }
    }
}
