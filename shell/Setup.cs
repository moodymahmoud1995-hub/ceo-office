using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace CEOOffice
{
    /// <summary>
    /// First run from anywhere (the desktop, Downloads): the program copies itself to %LOCALAPPDATA%\Programs\CEOOffice,
    /// puts its icon on the desktop and in the Start menu, and starts from there. Updates then replace that copy,
    /// out of the user's sight. A copy that was sitting on the desktop is removed once the icon is in its place.
    /// </summary>
    static class Setup
    {
        public static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "CEOOffice"); }
        }

        public static string Exe { get { return Path.Combine(Dir, "CEOOffice.exe"); } }

        public static bool IsInstalledCopy(string path)
        {
            try { return string.Equals(Path.GetFullPath(path), Path.GetFullPath(Exe), StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        /// <summary>Installs (or refreshes) the program. Returns false when it could not, so the caller just runs from where it is.</summary>
        public static bool Install()
        {
            string me = App.Exe;
            try
            {
                Directory.CreateDirectory(Dir);
                Version mine = Assembly.GetExecutingAssembly().GetName().Version, theirs = null;
                if (File.Exists(Exe)) { try { theirs = AssemblyName.GetAssemblyName(Exe).Version; } catch { } }
                if (theirs == null || mine > theirs)
                {
                    Updater.Place(Exe, File.ReadAllBytes(me));
                    Log.Info("installed " + App.Version + " to " + Exe + (theirs != null ? " (was " + theirs + ")" : ""));
                }
                else Log.Info("installed copy " + theirs + " is already up to date");
                Shortcuts();
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("install", ex);
                return false;
            }
        }

        /// <summary>Starts the installed copy, telling it where this one ran from.</summary>
        public static bool Launch(string from)
        {
            try
            {
                Process.Start(new ProcessStartInfo(Exe, "--from \"" + from + "\"") { UseShellExecute = false, WorkingDirectory = Dir });
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("launch installed copy", ex);
                return false;
            }
        }

        static void Shortcuts()
        {
            string name = App.Title + ".lnk";
            foreach (Environment.SpecialFolder f in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.Programs })
            {
                object sh = null;
                try
                {
                    string folder = Environment.GetFolderPath(f);
                    if (string.IsNullOrEmpty(folder)) continue;
                    Directory.CreateDirectory(folder);
                    sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                    dynamic lnk = ((dynamic)sh).CreateShortcut(Path.Combine(folder, name));
                    lnk.TargetPath = Exe;
                    lnk.WorkingDirectory = Dir;
                    lnk.IconLocation = Exe + ",0";
                    lnk.Description = App.Title;
                    lnk.Save();
                    Log.Info("icon in " + folder);
                }
                catch (Exception ex) { Log.Error("icon in " + f, ex); }
                finally { if (sh != null) try { Marshal.FinalReleaseComObject(sh); } catch { } }
            }
        }

        /// <summary>The copy the user opened from the desktop is replaced by the icon; copies elsewhere are left alone.</summary>
        public static void RemoveDesktopCopy(string from)
        {
            if (string.IsNullOrEmpty(from) || IsInstalledCopy(from)) return;
            string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            try
            {
                if (string.IsNullOrEmpty(desk) || !string.Equals(Path.GetDirectoryName(Path.GetFullPath(from)), Path.GetFullPath(desk).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
            }
            catch { return; }
            var t = new Thread(() =>
            {
                for (int i = 0; i < 60; i++)
                {
                    try
                    {
                        if (!File.Exists(from)) return;
                        if (AssemblyName.GetAssemblyName(from).Name != "CEOOffice") return;
                        File.Delete(from);
                        Log.Info("removed the copy on the desktop, the icon replaces it");
                        return;
                    }
                    catch (BadImageFormatException) { return; }
                    catch (Exception) { Thread.Sleep(250); }
                }
                Log.Info("could not remove " + from);
            }) { IsBackground = true };
            t.Start();
        }
    }
}
