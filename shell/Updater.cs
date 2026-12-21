using System;
using System.Collections.Generic;
using System.IO;

namespace CEOOffice
{
    /// <summary>
    /// Reads latest.json from the repo's fixed release (ceo-latest). A newer page is unpacked and used at once;
    /// a newer program file is swapped in place and runs from the next start. Both are checked against the sha256 in latest.json.
    /// </summary>
    static class Updater
    {
        public const string Feed = "https://github.com/moodymahmoud1995-hub/ceo-office/releases/download/ceo-latest/latest.json";

        public sealed class Result
        {
            public bool UiUpdated, ShellStaged;
            public string Ui, Shell, UiNotes, ShellNotes, Error;
        }

        /// <param name="testExe">update test only: always download the program, and write it here instead of replacing this one.</param>
        public static Result Check(string feed, string testExe = null)
        {
            var r = new Result();
            try
            {
                string json = System.Text.Encoding.UTF8.GetString(Http.Get(feed + (feed.Contains("?") ? "&" : "?") + "t=" + DateTime.UtcNow.Ticks, 20000));
                Dictionary<string, object> d = Json.Obj(json);
                Dictionary<string, object> ui = Json.Obj(d, "ui"), sh = Json.Obj(d, "shell");
                r.Ui = Json.Str(ui, "version");
                r.Shell = Json.Str(sh, "version");
                r.UiNotes = Json.Str(ui, "notes");
                r.ShellNotes = Json.Str(sh, "notes");
                string minShell = Json.Str(ui, "minShell");
                bool shellOk = string.IsNullOrEmpty(minShell) || Ver.Cmp(App.Version, minShell) >= 0;
                if (ui != null && shellOk && Ver.Cmp(r.Ui, Ui.CurrentVersion) > 0)
                {
                    byte[] zip = Download(Json.Str(ui, "url"), Json.Str(ui, "sha256"));
                    string inside = Ui.VersionOf(zip);
                    if (inside != r.Ui) throw new InvalidDataException("page bundle says " + inside + ", feed says " + r.Ui);
                    Ui.Install(zip, r.Ui);
                    Ui.SetCurrent(r.Ui);
                    News.Save(r.Ui, r.UiNotes);
                    r.UiUpdated = true;
                    Log.Info("page updated to " + r.Ui);
                }
                else if (ui != null && r.Ui == Ui.CurrentVersion && News.ForPage(r.Ui) == "null")
                    News.Save(r.Ui, r.UiNotes); // the page came from an older program or from the exe: still say what's in it
                if (sh != null && (testExe != null || Ver.Cmp(r.Shell, App.Version) > 0))
                {
                    byte[] exe = Download(Json.Str(sh, "url"), Json.Str(sh, "sha256"));
                    if (testExe != null) File.WriteAllBytes(testExe, exe);
                    else Place(App.Exe, exe);
                    r.ShellStaged = true;
                    Log.Info("program " + r.Shell + " is in place for the next start");
                }
            }
            catch (Exception ex)
            {
                r.Error = ex.Message;
                Log.Error("update check", ex);
            }
            return r;
        }

        /// <summary>What changed in the page now in use, so the office can say it (window.CEO_APP.news).</summary>
        public static class News
        {
            static string FilePath { get { return Path.Combine(Paths.Root, "whatsnew.json"); } }

            public static void Save(string ui, string notes)
            {
                try
                {
                    var d = new Dictionary<string, object> { { "ui", ui }, { "notes", notes ?? "" }, { "at", DateTime.Now.ToString("yyyy-MM-dd HH:mm") } };
                    File.WriteAllText(FilePath, new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(d), new System.Text.UTF8Encoding(false));
                }
                catch (Exception ex) { Log.Error("whatsnew", ex); }
            }

            /// <summary>JSON for the page, or "null" when the saved notes belong to another page version.</summary>
            public static string ForPage(string ui)
            {
                try
                {
                    if (!File.Exists(FilePath)) return "null";
                    string s = File.ReadAllText(FilePath);
                    return Json.Str(Json.Obj(s), "ui") == ui ? s : "null";
                }
                catch { return "null"; }
            }
        }

        static byte[] Download(string url, string sha)
        {
            if (string.IsNullOrEmpty(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("bad url in feed");
            byte[] b = Http.Get(url, 120000);
            string got = Hash.Sha256(b);
            if (!string.Equals(got, sha, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("sha256 mismatch for " + url);
            return b;
        }

        /// <summary>A running exe can be renamed but not overwritten: move it aside, put the new one in its place.</summary>
        public static void Place(string exe, byte[] fresh)
        {
            string neu = exe + ".new", old = exe + ".old";
            File.WriteAllBytes(neu, fresh);
            if (!File.Exists(exe)) { File.Move(neu, exe); return; }
            if (File.Exists(old)) { try { File.Delete(old); } catch { old = exe + "." + DateTime.Now.Ticks + ".old"; } }
            File.Move(exe, old);
            try { File.Move(neu, exe); }
            catch { File.Move(old, exe); throw; }
        }

        public static void CleanupOld()
        {
            string exe = App.Exe, dir = Path.GetDirectoryName(exe), name = Path.GetFileName(exe);
            foreach (string f in Directory.GetFiles(dir, name + "*.old"))
                try { File.Delete(f); } catch { }
            string neu = exe + ".new";
            if (File.Exists(neu)) try { File.Delete(neu); } catch { }
        }

        /// <summary>--updatetest: download everything the way the PC does, into a scratch folder, and check it.</summary>
        public static int Test(string feed)
        {
            try
            {
                Ui.SetCurrent("0.0.0");
                string fake = Path.Combine(Paths.Root, "CEOOffice-test.exe");
                var r = Check(feed, fake);
                Log.Info("updatetest ui=" + r.Ui + " shell=" + r.Shell + " uiUpdated=" + r.UiUpdated + " error=" + r.Error);
                bool ok = r.Error == null && r.UiUpdated && r.ShellStaged && File.Exists(Path.Combine(Ui.CurrentDir, "index.html")) && File.Exists(fake);
                if (ok)
                {
                    // the downloaded program must be a real build of this program with the version the feed promised
                    var n = System.Reflection.AssemblyName.GetAssemblyName(fake);
                    ok = n.Name == "CEOOffice" && Ver.Cmp(n.Version.Major + "." + n.Version.Minor + "." + n.Version.Build, r.Shell) == 0;
                    if (!ok) r.Error = "downloaded program is " + n.Name + " " + n.Version;
                }
                string log = Path.Combine(Paths.Logs, "ceo.log");
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "ceo-updatetest.txt"), (ok ? "OK" : "FAIL") + " ui=" + r.Ui + " shell=" + r.Shell + " error=" + r.Error + Environment.NewLine + (File.Exists(log) ? File.ReadAllText(log) : ""));
                return ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                Log.Error("updatetest", ex);
                return 2;
            }
        }
    }
}
