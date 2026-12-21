using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace CEOOffice
{
    /// <summary>The WebView2 dlls are embedded in the exe; they are unpacked once per SDK build and loaded from there.</summary>
    static class Deps
    {
        public static string Dir;

        static readonly string[] Names = { "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll", "WebView2Loader.dll" };

        public static void Setup()
        {
            var asm = Assembly.GetExecutingAssembly();
            byte[] core = Read(asm, "dep." + Names[0]);
            if (core == null)
            {
                // a build that ships the dlls next to the exe (local checks)
                Dir = Path.GetDirectoryName(App.Exe);
                return;
            }
            Dir = Path.Combine(Paths.Bin, Hash.Sha256(core).Substring(0, 12));
            Directory.CreateDirectory(Dir);
            foreach (string n in Names)
            {
                string target = Path.Combine(Dir, n);
                if (File.Exists(target)) continue;
                byte[] b = Read(asm, "dep." + n);
                if (b == null) throw new FileNotFoundException("missing embedded " + n);
                string tmp = target + "." + Guid.NewGuid().ToString("N").Substring(0, 6) + ".tmp";
                File.WriteAllBytes(tmp, b);
                try { File.Move(tmp, target); } catch { File.Delete(tmp); }
            }
            try { SetDllDirectory(Dir); } catch { }
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                string p = Path.Combine(Dir, new AssemblyName(e.Name).Name + ".dll");
                return File.Exists(p) ? Assembly.LoadFrom(p) : null;
            };
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        static extern bool SetDllDirectory(string path);

        public static byte[] Read(Assembly asm, string name)
        {
            using (Stream s = asm.GetManifestResourceStream(name))
            {
                if (s == null) return null;
                using (var ms = new MemoryStream()) { s.CopyTo(ms); return ms.ToArray(); }
            }
        }
    }

    /// <summary>The office page lives in %LOCALAPPDATA%\CEOOffice\ui\&lt;version&gt;; current.txt names the one in use.</summary>
    static class Ui
    {
        public static string CurrentVersion { get; private set; }

        public static string CurrentDir { get { return Path.Combine(Paths.UiRoot, CurrentVersion); } }

        static string Pointer { get { return Path.Combine(Paths.UiRoot, "current.txt"); } }

        public static void EnsureLocal()
        {
            string cur = File.Exists(Pointer) ? File.ReadAllText(Pointer).Trim() : null;
            bool ok = !string.IsNullOrEmpty(cur) && File.Exists(Path.Combine(Paths.UiRoot, cur, "index.html"));
            byte[] zip = Deps.Read(Assembly.GetExecutingAssembly(), "ui.zip");
            string embedded = zip != null ? VersionOf(zip) : null;
            if (zip != null && (!ok || Ver.Cmp(embedded, cur) > 0))
            {
                Install(zip, embedded);
                SetCurrent(embedded);
                Log.Info("page " + embedded + " unpacked from the exe");
            }
            else if (ok) CurrentVersion = cur;
            else throw new InvalidOperationException("no office page");
        }

        public static string VersionOf(byte[] zip)
        {
            using (var z = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
            {
                var e = z.Entries.FirstOrDefault(x => x.FullName.Replace('\\', '/') == "version.json");
                if (e == null) throw new InvalidDataException("version.json missing in the page bundle");
                using (var r = new StreamReader(e.Open())) return Json.Str(Json.Obj(r.ReadToEnd()), "ui");
            }
        }

        public static void Install(byte[] zip, string version)
        {
            string tmp = Path.Combine(Paths.UiRoot, version + ".tmp-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            string full = Path.GetFullPath(tmp) + Path.DirectorySeparatorChar;
            try
            {
                using (var z = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
                {
                    foreach (var e in z.Entries)
                    {
                        string rel = e.FullName.Replace('\\', '/');
                        if (rel.EndsWith("/")) continue;
                        string dst = Path.GetFullPath(Path.Combine(tmp, rel.Replace('/', Path.DirectorySeparatorChar)));
                        if (!dst.StartsWith(full, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("bad path in bundle: " + rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(dst));
                        using (Stream src = e.Open())
                        using (FileStream o = File.Create(dst)) src.CopyTo(o);
                    }
                }
                if (!File.Exists(Path.Combine(tmp, "index.html"))) throw new InvalidDataException("index.html missing in the page bundle");
            }
            catch
            {
                try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
                throw;
            }
            string final = Path.Combine(Paths.UiRoot, version);
            if (Directory.Exists(final)) Directory.Delete(final, true);
            Directory.Move(tmp, final);
        }

        public static void SetCurrent(string version)
        {
            string prev = CurrentVersion;
            File.WriteAllText(Pointer, version);
            CurrentVersion = version;
            // keep the one in use and the one before it; drop older ones
            foreach (string d in Directory.GetDirectories(Paths.UiRoot))
            {
                string n = Path.GetFileName(d);
                if (n == version || n == prev) continue;
                try { Directory.Delete(d, true); } catch { }
            }
        }
    }

    static class Ver
    {
        public static int Cmp(string a, string b)
        {
            Version x, y;
            bool ha = Version.TryParse(a ?? "", out x), hb = Version.TryParse(b ?? "", out y);
            if (!ha && !hb) return 0;
            if (!ha) return -1;
            if (!hb) return 1;
            return x.CompareTo(y);
        }
    }

    static class Hash
    {
        public static string Sha256(byte[] b)
        {
            using (var h = SHA256.Create()) return string.Concat(h.ComputeHash(b).Select(x => x.ToString("x2")));
        }
    }

    static class Json
    {
        public static Dictionary<string, object> Obj(string s)
        {
            return new JavaScriptSerializer().DeserializeObject(s) as Dictionary<string, object> ?? new Dictionary<string, object>();
        }

        public static Dictionary<string, object> Obj(Dictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) ? v as Dictionary<string, object> : null;
        }

        public static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) && v != null ? Convert.ToString(v) : null;
        }

        public static string Quote(string s)
        {
            return new JavaScriptSerializer().Serialize(s ?? "");
        }
    }

    static class Http
    {
        static Http()
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
        }

        public static byte[] Get(string url, int timeoutMs)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "CEOOffice/" + App.Version;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.AllowAutoRedirect = true;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var s = resp.GetResponseStream())
            using (var ms = new MemoryStream())
            {
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }
    }
}
