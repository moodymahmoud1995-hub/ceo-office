using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Forms;

namespace CEOOffice
{
    static class App
    {
        public const string Title = "مكتب المدير التنفيذي";

        public static string Version
        {
            get { var v = Assembly.GetExecutingAssembly().GetName().Version; return v.Major + "." + v.Minor + "." + v.Build; }
        }

        public static string Exe
        {
            get { return Process.GetCurrentProcess().MainModule.FileName; }
        }
    }

    static class Program
    {
        /// <summary>--selftest &lt;dir&gt;: open the office, walk into a building, save screenshots and a report, exit.</summary>
        public static string SelfTest;
        public static int ExitCode;
        public static EventWaitHandle ShowSignal;

        [STAThread]
        static int Main(string[] args)
        {
            string self = Arg(args, "--selftest");
            string upd = Arg(args, "--updatetest");
            string from = Arg(args, "--from");
            bool installOnly = Array.IndexOf(args, "--install-only") >= 0;
            string root = (self != null || upd != null) ? Path.Combine(Path.GetTempPath(), "CEOOffice-test-" + Guid.NewGuid().ToString("N").Substring(0, 8)) : null;
            Paths.Init(root);
            Log.Info("start " + App.Version + " at " + App.Exe + (self != null ? " (selftest)" : "") + (upd != null ? " (updatetest)" : "") + (installOnly ? " (install only)" : ""));
            if (installOnly)
                return Setup.Install() && File.Exists(Setup.Exe) ? 0 : 1;
            // opened from the desktop or Downloads: install, then let the installed copy open the office
            if (self == null && upd == null && !Setup.IsInstalledCopy(App.Exe) && Setup.Install() && Setup.Launch(App.Exe))
                return 0;
            try { Updater.CleanupOld(); } catch (Exception ex) { Log.Error("cleanup", ex); }
            if (from != null) Setup.RemoveDesktopCopy(from);
            if (upd != null)
                return Updater.Test(upd.Length > 0 ? upd : Updater.Feed);

            try { Deps.Setup(); }
            catch (Exception ex)
            {
                Log.Error("deps", ex);
                if (self == null) MessageBox.Show("مقدرتش أجهّز ملفات البرنامج:\n" + ex.Message, App.Title, MessageBoxButtons.OK, MessageBoxIcon.Error, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
                return 3;
            }
            try { Ui.EnsureLocal(); }
            catch (Exception ex)
            {
                Log.Error("ui", ex);
                if (self == null) MessageBox.Show("مقدرتش أفك صفحة المكتب:\n" + ex.Message, App.Title, MessageBoxButtons.OK, MessageBoxIcon.Error, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
                return 4;
            }

            bool first;
            using (var mutex = new Mutex(true, self != null ? @"Local\CEOOffice.SelfTest." + Guid.NewGuid().ToString("N") : @"Local\CEOOffice.Instance", out first))
            {
                if (!first)
                {
                    // already open: bring that window to the front instead of opening a second one
                    try { using (var ev = EventWaitHandle.OpenExisting(@"Local\CEOOffice.Show")) ev.Set(); } catch { }
                    return 0;
                }
                if (self == null) ShowSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\CEOOffice.Show");
                SelfTest = self;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += (s, e) => Log.Error("ui thread", e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Error("unhandled", e.ExceptionObject as Exception);
                RunMain();
                Log.Info("exit " + ExitCode);
                return ExitCode;
            }
        }

        // Kept apart so nothing from WebView2 is touched before Deps.Setup() can resolve it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void RunMain()
        {
            Application.Run(new MainForm());
        }

        static string Arg(string[] a, string name)
        {
            int i = Array.IndexOf(a, name);
            if (i < 0) return null;
            return (i + 1 < a.Length && !a[i + 1].StartsWith("--")) ? a[i + 1] : "";
        }
    }

    static class Paths
    {
        public static string Root, UiRoot, WebData, Bin, Logs;

        public static void Init(string root)
        {
            Root = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CEOOffice");
            UiRoot = Path.Combine(Root, "ui");
            WebData = Path.Combine(Root, "webview");
            Bin = Path.Combine(Root, "bin");
            Logs = Path.Combine(Root, "logs");
            foreach (var d in new[] { Root, UiRoot, WebData, Bin, Logs }) Directory.CreateDirectory(d);
        }
    }

    static class Log
    {
        static readonly object Gate = new object();

        public static void Info(string m) { Write("INFO", m); }

        public static void Error(string where, Exception ex) { Write("ERR ", where + ": " + (ex == null ? "?" : ex.GetType().Name + ": " + ex.Message)); }

        static void Write(string kind, string m)
        {
            try
            {
                lock (Gate)
                {
                    string p = Path.Combine(Paths.Logs, "ceo.log");
                    if (File.Exists(p) && new FileInfo(p).Length > 1000000) File.Delete(p);
                    File.AppendAllText(p, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + kind + " " + m + Environment.NewLine);
                }
            }
            catch { }
        }
    }
}
