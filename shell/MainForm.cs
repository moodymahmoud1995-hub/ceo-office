using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace CEOOffice
{
    sealed class MainForm : Form
    {
        const string Host = "ceo.app";
        const string Home = "https://ceo.app/index.html";
        readonly WebView2 web;
        readonly System.Windows.Forms.Timer updTimer = new System.Windows.Forms.Timer();
        string injectId;
        string pendingToast;
        bool selfTestRan;
        bool checking;

        public MainForm()
        {
            Text = App.Title;
            BackColor = Color.FromArgb(22, 25, 28);
            StartPosition = FormStartPosition.Manual;
            MinimumSize = new Size(820, 560);
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
                    if (s != null) Icon = new Icon(s);
            }
            catch { }
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            if (Program.SelfTest != null) Bounds = new Rectangle(wa.Left, wa.Top, Math.Min(1280, wa.Width), Math.Min(800, wa.Height));
            else
            {
                var sz = new Size(Math.Min(1440, (int)(wa.Width * .86)), Math.Min(900, (int)(wa.Height * .86)));
                bool max;
                Bounds = WindowPlace.Restore(new Rectangle(wa.Left + (wa.Width - sz.Width) / 2, wa.Top + (wa.Height - sz.Height) / 2, sz.Width, sz.Height), out max);
                if (max) WindowState = FormWindowState.Maximized;
            }
            web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(22, 25, 28) };
            Controls.Add(web);
            Shown += async (s, e) => await Start();
            FormClosing += (s, e) => { if (Program.SelfTest == null) WindowPlace.Save(this); };
            if (Program.ShowSignal != null)
            {
                var t = new Thread(() =>
                {
                    while (true)
                    {
                        Program.ShowSignal.WaitOne();
                        try { BeginInvoke((Action)BringUp); } catch { return; }
                    }
                }) { IsBackground = true };
                t.Start();
            }
            if (Program.SelfTest != null)
            {
                var watchdog = new System.Windows.Forms.Timer { Interval = 150000 };
                watchdog.Tick += (s, e) => { Log.Info("selftest timed out"); Program.ExitCode = 9; Close(); };
                watchdog.Start();
            }
        }

        void BringUp()
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        async Task Start()
        {
            try
            {
                try { CoreWebView2Environment.SetLoaderDllFolderPath(Deps.Dir); }
                catch (InvalidOperationException) { }
                string ver;
                try { ver = CoreWebView2Environment.GetAvailableBrowserVersionString(); }
                catch (WebView2RuntimeNotFoundException) { ver = null; }
                if (string.IsNullOrEmpty(ver)) { NoRuntime(); return; }
                Log.Info("WebView2 runtime " + ver);
                // Our own page only: let the city fall back to software drawing on machines whose graphics card is blocked.
                var opts = new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments = "--enable-unsafe-swiftshader" };
                var env = await CoreWebView2Environment.CreateAsync(null, Paths.WebData, opts);
                await web.EnsureCoreWebView2Async(env);
                CoreWebView2 cw = web.CoreWebView2;
                CoreWebView2Settings set = cw.Settings;
                set.IsStatusBarEnabled = false;
                set.IsZoomControlEnabled = false;
                set.IsPinchZoomEnabled = false;
                set.IsSwipeNavigationEnabled = false;
                set.IsGeneralAutofillEnabled = false;
                set.IsPasswordAutosaveEnabled = false;
                set.AreDefaultContextMenusEnabled = false;
                set.AreBrowserAcceleratorKeysEnabled = false;
                set.AreDevToolsEnabled = false;
                cw.NewWindowRequested += (s, e) => { e.Handled = true; OpenOutside(e.Uri); };
                cw.NavigationStarting += (s, e) =>
                {
                    if (!e.Uri.StartsWith("https://" + Host + "/", StringComparison.OrdinalIgnoreCase)) { e.Cancel = true; OpenOutside(e.Uri); }
                };
                cw.NavigationCompleted += OnLoaded;
                cw.ProcessFailed += (s, e) => Log.Info("browser process failed: " + e.ProcessFailedKind + " " + e.Reason);
                if (Program.SelfTest != null)
                    await cw.AddScriptToExecuteOnDocumentCreatedAsync("window.__errs=[];addEventListener('error',e=>__errs.push(String(e.message)));addEventListener('unhandledrejection',e=>__errs.push(String(e.reason)));");
                await Inject();
                Map();
                cw.Navigate(Home);
                if (Program.SelfTest == null)
                {
                    updTimer.Interval = 60 * 60 * 1000;
                    updTimer.Tick += async (s, e) => await CheckUpdates();
                    updTimer.Start();
                    var first = CheckUpdates();
                }
            }
            catch (Exception ex)
            {
                Log.Error("start", ex);
                if (Program.SelfTest != null) { Program.ExitCode = 5; Close(); return; }
                MessageBox.Show(this, "البرنامج مقدرش يفتح المكتب:\n" + ex.Message, App.Title, MessageBoxButtons.OK, MessageBoxIcon.Error, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
            }
        }

        void NoRuntime()
        {
            Log.Info("WebView2 runtime missing");
            if (Program.SelfTest != null) { Program.ExitCode = 6; Close(); return; }
            var r = MessageBox.Show(this, "البرنامج محتاج «Microsoft Edge WebView2» من مايكروسوفت، وده مش متسطّب عندك.\nأفتحلك صفحة التحميل الرسمية؟ بعد ما يتسطّب افتح المكتب تاني.", App.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
            if (r == DialogResult.Yes) OpenOutside("https://go.microsoft.com/fwlink/p/?LinkId=2124703");
            Close();
        }

        async Task Inject()
        {
            CoreWebView2 cw = web.CoreWebView2;
            if (injectId != null) cw.RemoveScriptToExecuteOnDocumentCreated(injectId);
            injectId = await cw.AddScriptToExecuteOnDocumentCreatedAsync("window.CEO_APP={shell:" + Json.Quote(App.Version) + ",ui:" + Json.Quote(Ui.CurrentVersion) + ",news:" + Updater.News.ForPage(Ui.CurrentVersion) + "};");
        }

        void Map()
        {
            CoreWebView2 cw = web.CoreWebView2;
            try { cw.ClearVirtualHostNameToFolderMapping(Host); } catch { }
            cw.SetVirtualHostNameToFolderMapping(Host, Ui.CurrentDir, CoreWebView2HostResourceAccessKind.Allow);
        }

        async void OnLoaded(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            Log.Info("page " + Ui.CurrentVersion + " loaded: " + (e.IsSuccess ? "ok" : e.WebErrorStatus.ToString()));
            if (pendingToast != null && e.IsSuccess)
            {
                string m = pendingToast;
                pendingToast = null;
                await Task.Delay(900);
                await Script("window.ceoToast&&ceoToast(" + Json.Quote(m) + ")");
            }
            if (Program.SelfTest != null && !selfTestRan)
            {
                selfTestRan = true;
                await RunSelfTest(e.IsSuccess);
            }
        }

        async Task CheckUpdates()
        {
            if (checking || web.CoreWebView2 == null) return;
            checking = true;
            try
            {
                Updater.Result r = await Task.Run(() => Updater.Check(Updater.Feed));
                if (r.UiUpdated)
                {
                    pendingToast = "اتحد\u0651ث المكتب للنسخة " + r.Ui + (string.IsNullOrEmpty(r.UiNotes) ? "" : ": " + r.UiNotes);
                    await Inject();
                    Map();
                    web.CoreWebView2.Navigate(Home);
                }
                if (r.ShellStaged)
                {
                    string m = "نزلت نسخة جديدة من البرنامج نفسه (" + r.Shell + ")" + (string.IsNullOrEmpty(r.ShellNotes) || r.ShellNotes == r.UiNotes ? "" : ": " + r.ShellNotes) + "، وهتشتغل أول ما تقفل المكتب وتفتحه تاني";
                    if (r.UiUpdated) pendingToast += ". " + m;
                    else await Script("window.ceoToast&&ceoToast(" + Json.Quote(m) + ")");
                }
            }
            catch (Exception ex) { Log.Error("CheckUpdates", ex); }
            finally { checking = false; }
        }

        async Task<string> Script(string js)
        {
            try { return await web.CoreWebView2.ExecuteScriptAsync(js); }
            catch (Exception ex) { Log.Error("script", ex); return null; }
        }

        /// <summary>Runs a script and returns its value decoded from JSON (string, bool, number, or null).</summary>
        async Task<object> Eval(string js)
        {
            string r = await Script(js);
            if (r == null) return null;
            try { return new JavaScriptSerializer().DeserializeObject(r); } catch { return r; }
        }

        async Task<bool> WaitFor(string js, int ms)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                if (Equals(await Eval(js), true)) return true;
                await Task.Delay(250);
            }
            return false;
        }

        static void OpenOutside(string uri)
        {
            if (string.IsNullOrEmpty(uri) || !(uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase))) return;
            try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch (Exception ex) { Log.Error("open " + uri, ex); }
        }

        // --selftest <dir>: proves on a real Windows machine that the page draws and that «دخول» and «خروج» work.
        async Task RunSelfTest(bool loaded)
        {
            string dir = Program.SelfTest.Length > 0 ? Program.SelfTest : Paths.Root;
            Directory.CreateDirectory(dir);
            var rep = new Dictionary<string, object>();
            rep["shell"] = App.Version;
            rep["ui"] = Ui.CurrentVersion;
            rep["loaded"] = loaded;
            bool ok = loaded;
            try
            {
                rep["drawn"] = await WaitFor("!!document.querySelector('#stage canvas')||document.getElementById('stage').classList.contains('nogl')", 20000);
                await Task.Delay(2500);
                rep["webgl"] = await Eval("!!document.querySelector('#stage canvas')&&!document.getElementById('stage').classList.contains('nogl')");
                rep["title"] = await Eval("document.getElementById('place').textContent");
                rep["app"] = await Eval("JSON.stringify(window.CEO_APP||null)");
                rep["version line"] = await Eval("(document.querySelector('#side .ver')||{}).textContent||''");
                await Shot(dir, "1-city.png");
                await Script("document.getElementById('demo').click()");
                await Task.Delay(800);
                await Script("document.querySelector('[data-act=sel][data-id=maknasa]').click()");
                rep["tag shown"] = await WaitFor("!document.getElementById('tag').hidden", 15000);
                await Task.Delay(400);
                rep["tag"] = await Eval("document.getElementById('tag').innerText");
                await Shot(dir, "2-selected.png");
                await Script("document.getElementById('tag-in').click()");
                rep["went inside"] = await WaitFor("document.getElementById('place').textContent.includes('مكنسة')&&!document.getElementById('out').hidden&&getComputedStyle(document.getElementById('fade')).opacity==='0'", 20000);
                await Task.Delay(800);
                rep["inside"] = await Eval("document.getElementById('place').textContent");
                await Shot(dir, "3-inside.png");
                await Script("document.getElementById('out').click()");
                rep["came out"] = await WaitFor("document.getElementById('place').textContent.includes('مكتب')&&document.getElementById('out').hidden", 20000);
                await Task.Delay(800);
                await Shot(dir, "4-out.png");
                rep["errors"] = await Eval("JSON.stringify(window.__errs||[])");
                ok = ok && Equals(rep["drawn"], true) && Equals(rep["webgl"], true) && Equals(rep["tag shown"], true)
                     && Equals(rep["went inside"], true) && Equals(rep["came out"], true) && Equals(rep["errors"], "[]");
            }
            catch (Exception ex)
            {
                rep["error"] = ex.ToString();
                ok = false;
            }
            rep["ok"] = ok;
            Program.ExitCode = ok ? 0 : 1;
            try
            {
                File.WriteAllText(Path.Combine(dir, "report.json"), new JavaScriptSerializer().Serialize(rep), new System.Text.UTF8Encoding(false));
                File.Copy(Path.Combine(Paths.Logs, "ceo.log"), Path.Combine(dir, "ceo.log"), true);
            }
            catch (Exception ex) { Log.Error("report", ex); }
            Close();
        }

        async Task Shot(string dir, string name)
        {
            try
            {
                using (FileStream fs = File.Create(Path.Combine(dir, name)))
                    await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
            }
            catch (Exception ex) { Log.Error("shot " + name, ex); }
        }
    }

    /// <summary>Remembers where the window was.</summary>
    static class WindowPlace
    {
        static string FilePath { get { return Path.Combine(Paths.Root, "window.txt"); } }

        public static Rectangle Restore(Rectangle fallback, out bool max)
        {
            max = false;
            try
            {
                if (!File.Exists(FilePath)) return fallback;
                string[] p = File.ReadAllText(FilePath).Split(',');
                var r = new Rectangle(int.Parse(p[0]), int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3]));
                max = p.Length > 4 && p[4] == "1";
                foreach (Screen s in Screen.AllScreens)
                    if (s.WorkingArea.IntersectsWith(r) && r.Width >= 600 && r.Height >= 400) return r;
            }
            catch { }
            return fallback;
        }

        public static void Save(Form f)
        {
            try
            {
                Rectangle r = f.WindowState == FormWindowState.Normal ? f.Bounds : f.RestoreBounds;
                File.WriteAllText(FilePath, r.X + "," + r.Y + "," + r.Width + "," + r.Height + "," + (f.WindowState == FormWindowState.Maximized ? "1" : "0"));
            }
            catch { }
        }
    }
}
