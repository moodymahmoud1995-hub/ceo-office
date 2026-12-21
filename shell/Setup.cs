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
                try
                {
                    string folder = Environment.GetFolderPath(f);
                    if (string.IsNullOrEmpty(folder)) continue;
                    Directory.CreateDirectory(folder);
                    MakeLink(Path.Combine(folder, name));
                    Log.Info("icon in " + folder);
                }
                catch (Exception ex) { Log.Error("icon in " + f, ex); }
            }
        }

        // IShellLinkW + IPersistFile write the .lnk in Unicode; WScript.Shell turns an Arabic name into "????".
        static void MakeLink(string lnk)
        {
            var link = (IShellLinkW)new ShellLink();
            try
            {
                link.SetPath(Exe);
                link.SetWorkingDirectory(Dir);
                link.SetIconLocation(Exe, 0);
                link.SetDescription(App.Title);
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(lnk, true);
            }
            finally { Marshal.FinalReleaseComObject(link); }
            if (!File.Exists(lnk)) throw new IOException("the icon file was not written: " + lnk);
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszFile, int cch, IntPtr pfd, int fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszName, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszDir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszArgs, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszIconPath, int cch, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
            void Resolve(IntPtr hwnd, int fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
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
            // only once its icon is really there, so the user never loses the way to open the office
            if (!File.Exists(Path.Combine(desk, App.Title + ".lnk"))) { Log.Info("kept the copy on the desktop: no icon was made"); return; }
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
