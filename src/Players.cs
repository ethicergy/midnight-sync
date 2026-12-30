// Finding the installed players, and what every player adapter has in common.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace MidnightSync
{
    /// <summary>A media player program that this app opens and controls.</summary>
    public abstract class PlayerApp : IPlayer
    {
        protected readonly string Exe;
        protected Process Process;

        protected PlayerApp(string exe) { Exe = exe; }

        public bool Running
        {
            get { try { return Process != null && !Process.HasExited; } catch { return false; } }
        }

        /// <summary>Opens the movie paused, at the given position if the player can.</summary>
        public void Launch(string movie, double startAt)
        {
            Close();
            Open(movie, startAt);
        }

        protected void Run(string arguments)
        {
            Process = Process.Start(new ProcessStartInfo(Exe, arguments)
            {
                UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(Exe)
            });
        }

        /// <summary>Closes only the window this app opened.</summary>
        public virtual void Close()
        {
            if (Running)
            {
                try { AskToClose(); if (!Process.WaitForExit(3000)) Process.Kill(); } catch { }
            }
            Process = null;
        }

        DateTime lastToggle = DateTime.MinValue;

        /// <summary>For players that can only toggle fullscreen: true once the window fills the screen. Call until then.</summary>
        protected bool ToggleUntilFullscreen(IntPtr window, Action toggle)
        {
            if (window == IntPtr.Zero) return false;
            if (Native.FillsScreen(window)) return true;
            // Leave time for the change to show, or a second toggle would undo the first.
            if ((DateTime.UtcNow - lastToggle).TotalSeconds > 1.5) { lastToggle = DateTime.UtcNow; toggle(); }
            return false;
        }

        protected abstract void Open(string movie, double startAt);
        protected abstract void AskToClose();
        public abstract PlayerStatus Read();
        public abstract void Play();
        public abstract void Pause();
        public abstract void Seek(double seconds);
        public abstract void SetRate(double rate);
        public abstract bool Fullscreen();
        public virtual double SmallestStep { get { return 0.01; } }
    }

    public class PlayerChoice
    {
        public string Name, Exe;
        public override string ToString() { return Name; }

        class Kind
        {
            public string Name;
            public string[] Files;      // program names, best first
            public string[] Folders;    // usual places below Program Files and similar
            public Func<string, PlayerApp> Create;
        }

        static readonly Kind[] Kinds =
        {
            new Kind { Name = "VLC", Files = new[] { "vlc.exe" }, Folders = new[] { @"VideoLAN\VLC" }, Create = e => new Vlc(e) },
            new Kind { Name = "mpv", Files = new[] { "mpv.exe" }, Folders = new[] { "mpv", @"mpv\current" }, Create = e => new Mpv(e, false) },
            new Kind { Name = "mpv.net", Files = new[] { "mpvnet.exe" }, Folders = new[] { "mpv.net", @"mpv.net\current" }, Create = e => new Mpv(e, true) },
            new Kind { Name = "MPC-HC", Files = new[] { "mpc-hc64.exe", "mpc-hc.exe" }, Folders = new[] { "MPC-HC", "MPC-HC64", @"K-Lite Codec Pack\MPC-HC64", @"mpc-hc-fork\current" }, Create = e => new Mpc(e) },
            new Kind { Name = "MPC-BE", Files = new[] { "mpc-be64.exe", "mpc-be.exe" }, Folders = new[] { "MPC-BE", "MPC-BE x64", @"mpc-be\current" }, Create = e => new Mpc(e) },
            new Kind { Name = "PotPlayer", Files = new[] { "PotPlayerMini64.exe", "PotPlayer64.exe", "PotPlayerMini.exe", "PotPlayer.exe" }, Folders = new[] { @"DAUM\PotPlayer", @"PotPlayer", @"potplayer\current" }, Create = e => new PotPlayer(e) }
        };

        static Kind KindOf(string exe)
        {
            string file = Path.GetFileName(exe);
            foreach (Kind k in Kinds)
                foreach (string f in k.Files)
                    if (string.Equals(f, file, StringComparison.OrdinalIgnoreCase)) return k;
            return null;
        }

        /// <summary>Null when the program isn't a supported player.</summary>
        public static PlayerChoice From(string exe)
        {
            Kind k = File.Exists(exe) ? KindOf(exe) : null;
            return k == null ? null : new PlayerChoice { Name = k.Name, Exe = exe };
        }

        public PlayerApp Create() { return KindOf(Exe).Create(Exe); }

        public static string Supported
        {
            get { List<string> n = new List<string>(); foreach (Kind k in Kinds) n.Add(k.Name); return string.Join(", ", n); }
        }

        public static List<PlayerChoice> FindInstalled()
        {
            List<PlayerChoice> found = new List<PlayerChoice>();
            foreach (Kind k in Kinds)
            {
                string exe = Find(k);
                if (exe != null) found.Add(new PlayerChoice { Name = k.Name, Exe = exe });
            }
            return found;
        }

        static string Find(Kind kind)
        {
            foreach (string file in kind.Files)
            {
                foreach (RegistryHive hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
                    foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                    {
                        string path = ReadRegistry(hive, view, @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + file, "");
                        if (path != null && File.Exists(path)) return path;
                    }
                foreach (string root in Roots())
                    foreach (string folder in kind.Folders)
                    {
                        string path = Path.Combine(root, folder, file);
                        if (File.Exists(path)) return path;
                    }
                foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
                {
                    try { string path = Path.Combine(dir.Trim().Trim('"'), file); if (dir.Trim() != "" && File.Exists(path)) return path; }
                    catch (ArgumentException) { }
                }
            }
            return null;
        }

        static IEnumerable<string> Roots()
        {
            foreach (string name in new[] { "ProgramW6432", "ProgramFiles", "ProgramFiles(x86)" })
            {
                string dir = Environment.GetEnvironmentVariable(name);
                if (!string.IsNullOrEmpty(dir)) yield return dir;
            }
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"scoop\apps");
        }

        static string ReadRegistry(RegistryHive hive, RegistryView view, string path, string name)
        {
            try
            {
                using (RegistryKey root = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey key = root.OpenSubKey(path))
                {
                    string value = key == null ? null : key.GetValue(name) as string;
                    return value == null ? null : value.Trim('"');
                }
            }
            catch (System.Security.SecurityException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (IOException) { return null; }
        }
    }

    /// <summary>The few Windows calls needed to talk to players that are controlled by window messages.</summary>
    static class Native
    {
        public delegate bool EnumProc(IntPtr window, IntPtr data);
        [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] public struct CopyData { public IntPtr Kind; public int Size; public IntPtr Data; }

        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder text, int size);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr window);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window, int message, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr w, IntPtr l, int flags, int timeout, out IntPtr result);
        [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr w, ref CopyData l, int flags, int timeout, out IntPtr result);

        public static IntPtr FindWindow(int process, string classStart)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows((w, d) =>
            {
                int owner;
                GetWindowThreadProcessId(w, out owner);
                if (owner != process) return true;
                StringBuilder name = new StringBuilder(256);
                GetClassName(w, name, name.Capacity);
                if (!name.ToString().StartsWith(classStart, StringComparison.OrdinalIgnoreCase)) return true;
                found = w;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        public static bool FillsScreen(IntPtr window)
        {
            Rect r;
            if (!GetWindowRect(window, out r)) return false;
            System.Drawing.Rectangle screen = System.Windows.Forms.Screen.FromHandle(window).Bounds;
            return r.Left <= screen.Left && r.Top <= screen.Top && r.Right >= screen.Right && r.Bottom >= screen.Bottom
                && r.Right - r.Left <= screen.Width + 2;     // a maximised window sticks out further than this
        }
    }
}
