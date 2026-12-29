// MicPause: pauses (or mutes) media while any app is using the microphone.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Windows.Foundation;
using Windows.Media.Control;

static class MicPause
{
    public const string Version = "1.4.0";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\MicPause";

    static readonly string dir = AppDomain.CurrentDomain.BaseDirectory;
    static readonly string iniPath = Path.Combine(dir, "settings.ini");
    static readonly string logPath = Path.Combine(dir, "log.txt");
    static readonly string installDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\MicPause");
    static readonly string shortcutPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "MicPause.lnk");

    public static volatile bool Enabled = true, Mute = true, Startup = true;
    public static volatile string[] Ignore = new[] { "zoom", "obs64", "resolve.exe", "teams" };
    public static volatile string Status = "Waiting for your mic";
    public static volatile bool Talking = false;
    static volatile bool quit = false;
    // Recording apps (.exe names, "name*" matches the start). While one of them uses the mic, nothing is muted.
    public static volatile string[] Recorders = { "cap.exe", "cap-cli.exe", "cap-muxer.exe", "obs64.exe", "obs32.exe",
        "snippingtool.exe", "voicerecorder.exe", "soundrec.exe", "windowscamera.exe", "gamebar.exe", "broadcastdvrserver.exe",
        "camtasia*", "camrec*", "bdcam.exe", "sharex.exe", "ffmpeg.exe", "audacity.exe", "loom.exe", "resolve.exe" };
    // Window titles that mean "this is a call": the start of the title, or "*text" for anywhere in it.
    public static volatile string[] Calls = { "meet - ", "meet \u2013 ", "google meet", "*zoom meeting", "*| microsoft teams" };
    static readonly AutoResetEvent wake = new AutoResetEvent(false);
    static Dashboard window;

    [DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();

    [STAThread]
    static void Main(string[] args)
    {
        var a = new List<string>(args);
        SetProcessDPIAware();
        Application.EnableVisualStyles();

        int s = a.IndexOf("--snapshot"); // renders the window to a PNG (used to check the design)
        if (s >= 0 && s + 1 < a.Count) { Load(); Snapshot(a[s + 1]); return; }

        int w = a.IndexOf("--wait");
        if (w >= 0 && w + 1 < a.Count)
            try { Process.GetProcessById(int.Parse(a[w + 1])).WaitForExit(10000); } catch (ArgumentException) { }

        bool first;
        var show = new EventWaitHandle(false, EventResetMode.AutoReset, "MicPause_Show");
        var stop = new EventWaitHandle(false, EventResetMode.AutoReset, "MicPause_Quit");
        using (var mutex = new Mutex(true, "MicPause_SingleInstance", out first))
        {
            if (a.Contains("--uninstall"))
            {
                if (!first)
                {
                    stop.Set();
                    try { first = mutex.WaitOne(8000); } catch (AbandonedMutexException) { first = true; }
                }
                Load();
                Uninstall();
                return;
            }
            if (!first && !Installed)
            {
                // A freshly downloaded copy takes over from the running one, so updating is one double-click.
                stop.Set();
                try { first = mutex.WaitOne(8000); } catch (AbandonedMutexException) { first = true; }
                stop.Reset();
            }
            if (!first) { show.Set(); return; } // already running: just open its window
            Load();
            ApplyStartup();

            var tray = BuildTray();
            var ui = new System.Windows.Forms.Timer { Interval = 300 };
            ui.Tick += delegate
            {
                if (show.WaitOne(0)) ShowWindow();
                if (stop.WaitOne(0)) Application.Exit();
            };
            ui.Start();
            var watcher = new Thread(Watch) { IsBackground = true };
            watcher.Start();
            if (!a.Contains("--tray")) ShowWindow();
            Application.Run();
            quit = true;
            wake.Set();
            watcher.Join(3000); // lets it resume anything it paused
            tray.Visible = false;
        }
    }

    // ---------- tray and window ----------
    static NotifyIcon BuildTray()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open MicPause", null, delegate { ShowWindow(); });
        var on = new ToolStripMenuItem("Enabled");
        on.Click += delegate { SetEnabled(!Enabled); };
        menu.Items.Add(on);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, delegate { Application.Exit(); });
        menu.Opening += delegate { on.Checked = Enabled; };

        var tray = new NotifyIcon { Icon = AppIcon(), Text = "MicPause", ContextMenuStrip = menu, Visible = true };
        tray.MouseClick += delegate(object o, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowWindow(); };
        return tray;
    }

    static void ShowWindow()
    {
        if (window == null || window.IsDisposed) window = new Dashboard();
        window.Show();
        window.WindowState = FormWindowState.Normal;
        window.Activate();
    }

    public static Icon AppIcon()
    {
        return Icon.ExtractAssociatedIcon(Application.ExecutablePath);
    }

    static void Snapshot(string path)
    {
        using (var f = new Dashboard())
        {
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(-3000, -3000);
            f.Show();
            Application.DoEvents();
            using (var bmp = new Bitmap(f.Width, f.Height))
            {
                f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                bmp.Save(path);
            }
        }
    }

    // ---------- settings ----------
    static void Load()
    {
        if (!File.Exists(iniPath)) return;
        foreach (var line in File.ReadAllLines(iniPath))
        {
            var p = line.Split(new[] { '=' }, 2);
            if (p.Length != 2) continue;
            string k = p[0].Trim().ToLowerInvariant(), v = p[1].Trim();
            if (k == "enabled") Enabled = v == "1";
            if (k == "mutesound") Mute = v == "1";
            if (k == "startwithwindows") Startup = v == "1";
            if (k == "calls") Calls = v.ToLowerInvariant().Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (k == "recorders") Recorders = v.ToLowerInvariant().Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (k == "ignore") Ignore = v.ToLowerInvariant().Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
        }
    }

    public static void Save()
    {
        try
        {
            File.WriteAllLines(iniPath, new[] {
                "enabled=" + (Enabled ? "1" : "0"),
                "mutesound=" + (Mute ? "1" : "0"),
                "startwithwindows=" + (Startup ? "1" : "0"),
                "ignore=" + string.Join(",", Ignore),
                "calls=" + string.Join(",", Calls),
                "recorders=" + string.Join(",", Recorders) });
        }
        catch (Exception e) { Log("could not save settings: " + e.Message); }
    }

    public static void SetEnabled(bool v) { Enabled = v; Save(); wake.Set(); }

    public static void ApplyStartup()
    {
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            if (Startup) k.SetValue("MicPause", "\"" + Application.ExecutablePath + "\" --tray");
            else k.DeleteValue("MicPause", false);
        }
    }

    public static void Log(string s)
    {
        try
        {
            if (File.Exists(logPath) && new FileInfo(logPath).Length > 100000) File.Delete(logPath);
            File.AppendAllText(logPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + s + Environment.NewLine);
        }
        catch (IOException) { }
    }

    // ---------- install / uninstall (current user only, no admin) ----------
    public static bool Installed
    {
        get { return string.Equals(dir.TrimEnd('\\'), installDir, StringComparison.OrdinalIgnoreCase); }
    }

    public static void Install()
    {
        Directory.CreateDirectory(installDir);
        var exe = Path.Combine(installDir, "MicPause.exe");
        File.Copy(Application.ExecutablePath, exe, true);
        Save();
        if (File.Exists(iniPath)) File.Copy(iniPath, Path.Combine(installDir, "settings.ini"), true);

        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic link = shell.CreateShortcut(shortcutPath);
        link.TargetPath = exe;
        link.WorkingDirectory = installDir;
        link.Save();

        using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            k.SetValue("DisplayName", "MicPause");
            k.SetValue("DisplayVersion", Version);
            k.SetValue("Publisher", "MicPause");
            k.SetValue("DisplayIcon", exe);
            k.SetValue("InstallLocation", installDir);
            k.SetValue("UninstallString", "\"" + exe + "\" --uninstall");
            k.SetValue("NoModify", 1);
            k.SetValue("NoRepair", 1);
        }
        Process.Start(exe, "--wait " + Process.GetCurrentProcess().Id);
        Application.Exit();
    }

    public static void Uninstall()
    {
        if (MessageBox.Show("Remove MicPause from this PC?", "MicPause", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        Startup = false;
        ApplyStartup();
        Registry.CurrentUser.DeleteSubKey(UninstallKey, false);
        File.Delete(shortcutPath);
        if (Installed)
        {
            // A running .exe cannot delete itself, so a short delayed command removes only our own files.
            var files = "\"" + Application.ExecutablePath + "\" \"" + iniPath + "\" \"" + logPath + "\"";
            Process.Start(new ProcessStartInfo("cmd.exe",
                "/c ping 127.0.0.1 -n 4 >nul & del /f /q " + files + " & rmdir \"" + installDir + "\"")
            { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
        }
        Application.Exit();
    }

    // ---------- mic watching ----------
    // Asks the Windows audio system which apps have a recording stream open right now.
    // Finding the devices is the slow part, so that list is kept and refreshed every few seconds.
    [ThreadStatic] static List<IAudioSessionManager2> managers;
    [ThreadStatic] static Stopwatch age;

    static List<IAudioSessionManager2> Managers()
    {
        if (managers != null && age.ElapsedMilliseconds < 3000) return managers;
        if (managers != null) foreach (var m in managers) Marshal.ReleaseComObject(m);
        managers = new List<IAudioSessionManager2>();
        age = Stopwatch.StartNew();
        var en = (IMMDeviceEnumerator)new DeviceEnumerator();
        IMMDeviceCollection devices;
        Marshal.ThrowExceptionForHR(en.EnumAudioEndpoints(1 /* recording */, 1 /* active */, out devices));
        int count; devices.GetCount(out count);
        for (int d = 0; d < count; d++)
        {
            IMMDevice dev; devices.Item(d, out dev);
            var iid = typeof(IAudioSessionManager2).GUID;
            object o;
            if (dev.Activate(ref iid, 23, IntPtr.Zero, out o) == 0) managers.Add((IAudioSessionManager2)o);
            Marshal.ReleaseComObject(dev);
        }
        Marshal.ReleaseComObject(devices);
        Marshal.ReleaseComObject(en);
        return managers;
    }

    public static List<string> MicApps(bool activeOnly)
    {
        var result = new List<string>();
        foreach (var manager in Managers())
        {
            IAudioSessionEnumerator sessions;
            if (manager.GetSessionEnumerator(out sessions) != 0) continue;
            int n; sessions.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                IAudioSessionControl2 session;
                if (sessions.GetSession(i, out session) != 0) continue;
                int state; uint pid;
                session.GetState(out state);
                session.GetProcessId(out pid);
                if (pid != 0 && (!activeOnly || state == 1)) result.Add(AppPath((int)pid));
                Marshal.ReleaseComObject(session);
            }
            Marshal.ReleaseComObject(sessions);
        }
        return result;
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<int, string> paths = new System.Collections.Concurrent.ConcurrentDictionary<int, string>();

    static string AppPath(int pid)
    {
        return paths.GetOrAdd(pid, FindPath);
    }

    static string FindPath(int pid)
    {
        try
        {
            using (var p = Process.GetProcessById(pid))
            {
                try { return p.MainModule.FileName; }
                catch (Exception) { return p.ProcessName + ".exe"; } // protected or elevated process
            }
        }
        catch (ArgumentException) { return "unknown"; }
    }

    public static string ShortName(string app) { return Path.GetFileName(app); }

    static bool Ignored(string app)
    {
        var p = app.ToLowerInvariant();
        foreach (var i in Ignore) if (i.Trim().Length > 0 && p.Contains(i.Trim())) return true;
        return false;
    }

    delegate bool WindowProc(IntPtr hwnd, IntPtr p);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowProc proc, IntPtr p);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, System.Text.StringBuilder text, int max);

    // Call apps in a browser hold the mic for the whole meeting, so they are recognised by their window title.
    static bool CallWindowOpen()
    {
        bool found = false;
        var sb = new System.Text.StringBuilder(256);
        EnumWindows(delegate(IntPtr h, IntPtr p)
        {
            if (!IsWindowVisible(h) || GetWindowText(h, sb, sb.Capacity) == 0) return true;
            var title = sb.ToString().ToLowerInvariant();
            foreach (var c in Calls)
                if (c.StartsWith("*") ? title.Contains(c.Substring(1)) : title.StartsWith(c)) found = true;
            return !found;
        }, IntPtr.Zero);
        return found;
    }

    static bool IsRecorder(string app)
    {
        var file = Path.GetFileName(app).ToLowerInvariant();
        foreach (var entry in Recorders)
        {
            var r = entry.Trim();
            if (r.EndsWith("*") ? file.StartsWith(r.TrimEnd('*')) : file == r) return true;
        }
        return false;
    }

    static void Watch()
    {
        bool active = false, inCall = false, recording = false;
        // Apps already holding the mic at launch are usually always-on tools: skip until they release it.
        HashSet<string> stale = null;
        Predicate<string> counts = x => !stale.Contains(x) && !Ignored(x);

        while (!quit)
        {
            try
            {
                var apps = MicApps(true);
                if (stale == null) stale = new HashSet<string>(apps);
                stale.IntersectWith(apps);
                bool micOn = apps.Exists(counts);
                // Once a call is seen it stays a call until the mic is released, even if you switch tabs.
                if (!micOn) inCall = false;
                else if (!inCall && CallWindowOpen()) { inCall = true; Log("call detected, sound left on"); }
                bool wasRecording = recording;
                recording = apps.Exists(IsRecorder);
                if (recording && !wasRecording) Log("recording detected, sound left on");
                bool now = Enabled && micOn && !inCall && !recording;

                if (!now && !active && apps.Count == 0) paths.Clear(); // process ids get reused
                if (now && !active) { active = true; Silence(apps.FindAll(counts)); }
                else if (!now && active)
                {
                    if (!quit && Enabled) Thread.Sleep(400); // ride out quick mic restarts
                    if (quit || !Enabled || inCall || recording || !MicApps(true).Exists(counts)) { active = false; Restore(); }
                }
                Talking = active;
                if (!Enabled) Status = "Turned off";
                else if (!active) Status = recording ? "Recording: sound stays on" : inCall ? "In a call: sound stays on" : "Waiting for your mic";
            }
            catch (Exception e) { Log("error: " + e.Message); managers = null; paths.Clear(); }

            wake.WaitOne(60);
        }
        if (active) Restore();
    }

    // ---------- media ----------
    static readonly List<GlobalSystemMediaTransportControlsSession> paused = new List<GlobalSystemMediaTransportControlsSession>();
    static IAudioEndpointVolume mutedByUs; // the exact speakers we muted, so we unmute the same ones

    static T Wait<T>(IAsyncOperation<T> op)
    {
        var sw = Stopwatch.StartNew();
        while (op.Status == AsyncStatus.Started && sw.ElapsedMilliseconds < 3000) Thread.Sleep(10);
        return op.GetResults();
    }

    static void Silence(List<string> apps)
    {
        var who = string.Join(", ", apps.ConvertAll(ShortName));
        Status = "Listening: " + who;
        if (Mute)
        {
            var v = Speakers();
            bool was; v.GetMute(out was);
            if (!was) { var g = Guid.Empty; v.SetMute(true, ref g); mutedByUs = v; }
            Log("mic on (" + who + "), muted");
            return;
        }
        var manager = Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
        foreach (var s in manager.GetSessions())
            if (s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                && Wait(s.TryPauseAsync()))
                paused.Add(s);
        Log("mic on (" + who + "), paused " + paused.Count);
    }

    static void Restore()
    {
        if (mutedByUs != null) { var g = Guid.Empty; mutedByUs.SetMute(false, ref g); mutedByUs = null; }
        int n = 0;
        foreach (var s in paused)
        {
            try
            {
                if (s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused
                    && Wait(s.TryPlayAsync())) n++;
            }
            catch (Exception e) { Log("resume failed: " + e.Message); }
        }
        paused.Clear();
        Log("mic off, resumed " + n);
    }

    // ---------- Core Audio (mute option) ----------
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class DeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection devices);
        int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        int GetCount(out int count);
        int Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        int a(); int b();
        int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        int GetCount(out int count);
        int GetSession(int index, out IAudioSessionControl2 session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        int GetState(out int state);
        int b(); int c(); int d(); int e(); int f(); int g(); int h(); int i(); int j(); int k();
        int GetProcessId(out uint pid);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        int a(); int b(); int c(); int d(); int e(); int f(); int g(); int h(); int i(); int j(); int k();
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    static IAudioEndpointVolume Speakers()
    {
        var en = (IMMDeviceEnumerator)new DeviceEnumerator();
        IMMDevice dev;
        Marshal.ThrowExceptionForHR(en.GetDefaultAudioEndpoint(0, 1, out dev));
        var iid = typeof(IAudioEndpointVolume).GUID;
        object o;
        Marshal.ThrowExceptionForHR(dev.Activate(ref iid, 23, IntPtr.Zero, out o));
        return (IAudioEndpointVolume)o;
    }
}
