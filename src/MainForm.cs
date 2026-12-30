using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace MidnightSync
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool first;
            using (Mutex single = new Mutex(true, "MidnightSync.SingleInstance", out first))
            {
                if (!first) { MessageBox.Show("Midnight Sync is already open.", "Midnight Sync"); return; }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
        }
    }

    // Standard disabled buttons draw near-black text, which vanishes on a dark window.
    class DarkButton : Button
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Enabled) return;
            e.Graphics.Clear(BackColor);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Color.FromArgb(130, 137, 160),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    public class MainForm : Form
    {
        static readonly Color Back = Color.FromArgb(18, 21, 33), Panel = Color.FromArgb(32, 37, 56),
            Ink = Color.FromArgb(236, 238, 246), Dim = Color.FromArgb(158, 165, 188), Gold = Color.FromArgb(240, 190, 90);

        readonly Settings settings = Settings.Load();
        readonly TrueClock clock = new TrueClock();
        readonly object gate = new object();        // guards engine and vlc between the window and the worker
        readonly System.Windows.Forms.Timer ui = new System.Windows.Forms.Timer { Interval = 100 };

        TextBox movieBox, sceneBox;
        DateTimePicker targetBox;
        NumericUpDown lagBox;
        CheckBox fullBox;
        Button browse, find, useCurrent, earlier, later, arm, rehearse, stop;
        Label big, caption, status, startInfo, clockInfo, powerInfo;

        Vlc vlc;
        Engine engine;
        DateTime engineTarget;
        string engineMovie;
        bool rehearsing;
        DateTime relaunchAt = DateTime.MinValue;
        volatile bool closing;

        public MainForm()
        {
            Text = "Midnight Sync";
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(760, 560);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Back;
            ForeColor = Ink;
            Font = new Font("Segoe UI", 10f);

            MakeLabel("Movie", 24, 24, 100, Dim);
            movieBox = MakeText(settings.Movie, 150, 20, 480);
            movieBox.ReadOnly = true;
            browse = MakeButton("Browse", 640, 19, 96, false);

            MakeLabel("Scene time", 24, 66, 100, Dim);
            sceneBox = MakeText(settings.Scene, 150, 62, 110);
            earlier = MakeButton("-0.1", 268, 61, 56, false);
            later = MakeButton("+0.1", 328, 61, 56, false);
            find = MakeButton("Open in VLC", 396, 61, 140, false);
            useCurrent = MakeButton("Use current moment", 544, 61, 192, false);

            MakeLabel("Lands at", 24, 108, 100, Dim);
            targetBox = new DateTimePicker
            {
                Format = DateTimePickerFormat.Custom, CustomFormat = "d MMM yyyy   HH:mm:ss",
                Location = new Point(150, 104), Width = 232
            };
            targetBox.Value = settings.Target;
            Controls.Add(targetBox);

            MakeLabel("Screen delay", 24, 150, 122, Dim);
            lagBox = new NumericUpDown
            {
                Minimum = -5000, Maximum = 5000, Increment = 10, Value = settings.LagMs, Location = new Point(150, 146),
                Width = 90, BackColor = Panel, ForeColor = Ink, BorderStyle = BorderStyle.FixedSingle
            };
            Controls.Add(lagBox);
            MakeLabel("ms, for a slow TV or Bluetooth speaker", 250, 150, 480, Dim);

            fullBox = new CheckBox { AccessibleName = "Go fullscreen when the movie starts", Checked = settings.Fullscreen, Location = new Point(150, 184), Size = new Size(20, 24) };
            Controls.Add(fullBox);
            Label fullText = MakeLabel("Go fullscreen when the movie starts", 174, 184, 440, Ink);
            fullText.Click += delegate { if (fullBox.Enabled) fullBox.Checked = !fullBox.Checked; };

            startInfo = MakeLabel("", 24, 224, 712, Gold);
            startInfo.Font = new Font("Segoe UI Semibold", 11.5f);
            startInfo.Height = 28;
            startInfo.TextAlign = ContentAlignment.MiddleCenter;

            big = MakeLabel("", 24, 258, 712, Ink);
            big.Font = new Font("Segoe UI Light", 48f);
            big.Height = 92;
            big.TextAlign = ContentAlignment.MiddleCenter;
            caption = MakeLabel("", 24, 350, 712, Dim);
            caption.TextAlign = ContentAlignment.MiddleCenter;
            status = MakeLabel("", 24, 378, 712, Ink);
            status.Height = 44;
            status.TextAlign = ContentAlignment.MiddleCenter;

            arm = MakeButton("Arm", 24, 432, 340, true);
            rehearse = MakeButton("Rehearse (2 min)", 374, 432, 206, false);
            stop = MakeButton("Sync off", 590, 432, 146, false);
            arm.Height = rehearse.Height = stop.Height = 44;

            clockInfo = MakeLabel("Checking the PC clock against internet time...", 24, 492, 712, Dim);
            powerInfo = MakeLabel("", 24, 518, 712, Dim);

            browse.Click += delegate { Browse(); };
            find.Click += delegate { OpenForScene(); };
            useCurrent.Click += delegate { UseCurrent(); };
            earlier.Click += delegate { Nudge(-0.1); };
            later.Click += delegate { Nudge(0.1); };
            arm.Click += delegate { Start(false); };
            rehearse.Click += delegate { Start(true); };
            stop.Click += delegate { SyncOff(); };
            FormClosing += OnClosing;
            ui.Tick += delegate { Draw(); };
            Shown += delegate
            {
                new Thread(ClockLoop) { IsBackground = true }.Start();
                new Thread(SyncLoop) { IsBackground = true }.Start();
                ui.Start();
            };
            Draw();
        }

        Label MakeLabel(string text, int x, int y, int width, Color color)
        {
            Label l = new Label { Text = text, Location = new Point(x, y), Size = new Size(width, 24), ForeColor = color };
            Controls.Add(l);
            return l;
        }

        TextBox MakeText(string text, int x, int y, int width)
        {
            TextBox t = new TextBox { Text = text, Location = new Point(x, y), Width = width, BackColor = Panel, ForeColor = Ink, BorderStyle = BorderStyle.FixedSingle };
            Controls.Add(t);
            return t;
        }

        Button MakeButton(string text, int x, int y, int width, bool primary)
        {
            Button b = new DarkButton
            {
                Text = text, Location = new Point(x, y), Size = new Size(width, 28), FlatStyle = FlatStyle.Flat,
                BackColor = primary ? Gold : Panel, ForeColor = primary ? Back : Ink
            };
            b.FlatAppearance.BorderSize = 0;
            if (primary) b.Font = new Font("Segoe UI Semibold", 12f);
            Controls.Add(b);
            return b;
        }

        // ---- background work ----

        void ClockLoop()
        {
            while (!closing)
            {
                bool ok = clock.Refresh();
                // Check again every 5 minutes, or at once if the PC clock gets changed or the PC wakes up.
                System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
                DateTime began = DateTime.UtcNow;
                while (!closing && watch.Elapsed.TotalSeconds < (ok ? 300 : 30))
                {
                    Thread.Sleep(500);
                    if (Math.Abs((DateTime.UtcNow - began - watch.Elapsed).TotalSeconds) > 0.1) break;
                }
            }
        }

        void SyncLoop()
        {
            while (!closing)
            {
                try
                {
                    lock (gate)
                    {
                        if (engine != null)
                        {
                            ReopenIfNeeded();
                            engine.Step(clock.UtcNow, vlc);
                        }
                    }
                }
                catch (Exception e) { System.Diagnostics.Trace.WriteLine(e); }
                Thread.Sleep(80);
            }
        }

        // Nobody may be watching during the countdown, so if VLC closes then, bring it back.
        void ReopenIfNeeded()
        {
            if (engine.Phase != Phase.Countdown || vlc.Running) return;
            DateTime now = DateTime.UtcNow;
            if (relaunchAt == DateTime.MinValue) { relaunchAt = now.AddSeconds(5); return; }
            if (now < relaunchAt) return;
            relaunchAt = DateTime.MinValue;
            vlc.Launch(engineMovie, "");
        }

        // ---- buttons ----

        void Browse()
        {
            using (OpenFileDialog d = new OpenFileDialog { Title = "Pick the movie", Filter = "Video files|*.mkv;*.mp4;*.avi;*.mov;*.m4v;*.ts;*.m2ts;*.webm;*.wmv;*.mpg;*.mpeg|All files|*.*" })
            {
                if (File.Exists(movieBox.Text)) d.InitialDirectory = Path.GetDirectoryName(movieBox.Text);
                if (d.ShowDialog(this) == DialogResult.OK) { movieBox.Text = d.FileName; Remember(); }
            }
        }

        void Nudge(double by)
        {
            double t;
            if (!TimeText.TryParse(sceneBox.Text, out t)) return;
            sceneBox.Text = TimeText.Format(t + by, 2);
        }

        void Remember()
        {
            settings.Movie = movieBox.Text;
            settings.Scene = sceneBox.Text.Trim();
            settings.Target = targetBox.Value;
            settings.LagMs = (int)lagBox.Value;
            settings.Fullscreen = fullBox.Checked;
            settings.Save();
        }

        bool Prepare()
        {
            if (!File.Exists(movieBox.Text)) { Complain("Pick a movie file first."); return false; }
            if (vlc != null) return true;
            string exe = File.Exists(settings.Vlc) ? settings.Vlc : Vlc.Find();
            if (exe == null)
            {
                MessageBox.Show(this, "VLC wasn't found. If it's installed, point to vlc.exe next. If not, get it from videolan.org.", Text);
                using (OpenFileDialog d = new OpenFileDialog { Title = "Find vlc.exe", Filter = "VLC|vlc.exe" })
                {
                    if (d.ShowDialog(this) != DialogResult.OK) return false;
                    exe = d.FileName;
                }
                settings.Vlc = exe;
            }
            vlc = new Vlc(exe);
            return true;
        }

        void Complain(string text) { MessageBox.Show(this, text, Text, MessageBoxButtons.OK, MessageBoxIcon.Information); }

        void OpenForScene()
        {
            if (!Prepare()) return;
            Remember();
            double t;
            string from = TimeText.TryParse(sceneBox.Text, out t) && t > 10 ? "--start-time=" + (int)(t - 10) : "";
            LaunchVlc(from);
        }

        bool LaunchVlc(string extra)
        {
            Cursor = Cursors.WaitCursor;
            try { lock (gate) vlc.Launch(movieBox.Text, extra); return true; }
            catch (Exception e) { Complain("VLC couldn't be opened: " + e.Message); return false; }
            finally { Cursor = Cursors.Default; }
        }

        void UseCurrent()
        {
            PlayerStatus s = null;
            if (vlc != null) lock (gate) s = vlc.Read();
            if (s == null || !s.Loaded) { Complain("Click \"Open in VLC\" first, then pause VLC on the exact moment."); return; }
            sceneBox.Text = TimeText.Format(s.Time, 2);
            Remember();
        }

        void Start(bool rehearsal)
        {
            double scene;
            if (!TimeText.TryParse(sceneBox.Text, out scene) || scene <= 0) { Complain("Enter the scene's time in the movie, like 2:22:38.95."); return; }
            DateTime target = rehearsal ? clock.UtcNow.AddSeconds(125) : targetBox.Value.ToUniversalTime();
            if (target <= clock.UtcNow.AddSeconds(5)) { Complain("That moment has already passed. Pick a later one."); return; }
            if (!Prepare()) return;
            Remember();
            if (!LaunchVlc("")) return;
            lock (gate)
            {
                engineTarget = target;
                engineMovie = movieBox.Text;
                rehearsing = rehearsal;
                relaunchAt = DateTime.MinValue;
                engine = new Engine(target, scene, (double)lagBox.Value / 1000, fullBox.Checked);
            }
        }

        void SyncOff()
        {
            lock (gate) if (engine != null) engine.SyncOff(vlc);
        }

        void OnClosing(object sender, FormClosingEventArgs e)
        {
            bool active = engine != null && (engine.Phase == Phase.Countdown || engine.Phase == Phase.Syncing);
            if (active && e.CloseReason == CloseReason.UserClosing
                && MessageBox.Show(this, "The movie won't stay in sync if you close this. Close anyway?", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) { e.Cancel = true; return; }
            closing = true;
            ui.Stop();
            Remember();
            KeepAwake.Set(false);
            lock (gate) if (active && engine.Phase == Phase.Syncing) engine.SyncOff(vlc);
        }

        // ---- display ----

        void Draw()
        {
            DateTime now = clock.UtcNow;
            Engine e = engine;
            bool active = e != null && (e.Phase == Phase.Countdown || e.Phase == Phase.Syncing);

            foreach (Control c in new Control[] { movieBox, sceneBox, targetBox, lagBox, fullBox, browse, find, useCurrent, earlier, later, rehearse })
                if (c.Enabled == active) c.Enabled = !active;
            stop.Enabled = active;
            bool canRearm = !active || (e.Phase == Phase.Syncing && vlc != null && !vlc.Running);
            arm.Enabled = canRearm && !(active && rehearsing);
            arm.Text = active ? (canRearm ? "Reopen VLC and resync" : "Armed") : "Arm";
            arm.BackColor = arm.Enabled ? Gold : Panel;
            KeepAwake.Set(active);

            double scene;
            bool haveScene = TimeText.TryParse(sceneBox.Text, out scene) && scene > 0;
            if (active)
            {
                startInfo.Text = (rehearsing ? "Rehearsal: the scene lands at " : "The scene lands at ") + engineTarget.ToLocalTime().ToString("HH:mm:ss");
                if (e.Phase == Phase.Countdown) { SetBig(e.StartTime - now, "until the movie starts, at " + e.StartTime.ToLocalTime().ToString("HH:mm:ss")); }
                else SetBig(engineTarget - now, "until the scene");
                status.Text = e.Phase == Phase.Syncing && !vlc.Running ? "VLC was closed. Reopen it and it picks up at the right spot." : e.Message;
            }
            else
            {
                DateTime start = targetBox.Value.AddSeconds(-(scene + (double)lagBox.Value / 1000));
                startInfo.Text = haveScene ? "The movie starts at " + start.ToString("HH:mm:ss.f 'on' d MMM") : "Pick a movie and a scene time";
                if (haveScene) SetBig(start.ToUniversalTime() - now, start.ToUniversalTime() > now ? "until the movie starts" : "It should already be running. Arm it and it joins at the right spot.");
                else { big.Text = "--:--:--"; caption.Text = ""; }
                status.Text = e != null ? e.Message : "Not armed yet.";
            }

            double off = clock.Correction.TotalSeconds;
            clockInfo.Text = !clock.Known ? "Internet time not reached yet, using the PC clock."
                : Math.Abs(off) < 0.05 ? "PC clock matches internet time."
                : string.Format("PC clock is {0:0.00} s {1}. Corrected automatically.", Math.Abs(off), off > 0 ? "slow" : "fast");
            bool battery = SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline;
            powerInfo.Text = battery ? "On battery: plug in before the movie." : active ? "Keeping the PC awake. Leave the lid open." : "While armed, the PC won't go to sleep.";
            powerInfo.ForeColor = battery ? Gold : Dim;
        }

        void SetBig(TimeSpan left, string text)
        {
            if (left < TimeSpan.Zero) left = TimeSpan.Zero;
            big.Text = (left.Days > 0 ? left.Days + "d " : "") + string.Format("{0:00}:{1:00}:{2:00}", left.Hours, left.Minutes, left.Seconds);
            caption.Text = text;
        }
    }
}
