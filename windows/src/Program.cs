// ChutPub pour Windows - point d'entrée : une icône près de l'horloge, rien d'autre à faire.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("ChutPub")]
[assembly: System.Reflection.AssemblyProduct("ChutPub")]
[assembly: System.Reflection.AssemblyDescription("Coupe le son de Spotify / Deezer pendant les pubs")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.0.0")]

namespace ChutPub
{
    static class Program
    {
        public const string ProjectUrl = "https://github.com/AwayFN/ChutPub";

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--ecrire-icone")
            {
                Logo.WriteIco(args[1]);
                return 0;
            }
            if (args.Length == 2 && args[0] == "--diagnostic")
            {
                // Fait tourner le moteur N secondes sans icône ni réglage (pour vérifier la détection).
                Log.Write("--- Diagnostic " + args[1] + " s ---");
                var e = new Engine();
                e.Start();
                Thread.Sleep(int.Parse(args[1]) * 1000);
                e.Stop();
                return 0;
            }
            if (args.Length == 1 && args[0] == "--test-volume")
            {
                return Diagnostics.TestVolume();
            }

            bool created;
            using (var mutex = new Mutex(true, @"Local\ChutPub.UneSeuleFois", out created))
            {
                if (!created)
                {
                    MessageBox.Show("ChutPub est déjà lancé.\n\nCherche son icône près de l'horloge (clique sur ^ si tu ne la vois pas).",
                        "ChutPub", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Settings.Load();
                bool fromStartup = Array.IndexOf(args, "--demarrage") >= 0;
                var ctx = new TrayContext(fromStartup);
                Application.Run(ctx);
                GC.KeepAlive(mutex);
            }
            return 0;
        }
    }

    class TrayContext : ApplicationContext
    {
        readonly NotifyIcon tray = new NotifyIcon();
        readonly Engine engine = new Engine();
        readonly SynchronizationContext ui;
        readonly ToolStripMenuItem statusSpotify = new ToolStripMenuItem("Spotify : en attente...");
        readonly ToolStripMenuItem statusDeezer = new ToolStripMenuItem("Deezer : en attente...");
        readonly ToolStripMenuItem enabledItem = new ToolStripMenuItem("Couper les pubs");
        readonly ToolStripMenuItem autoStartItem = new ToolStripMenuItem("Lancer avec Windows");
        readonly ToolStripMenuItem rampMenu = new ToolStripMenuItem("Remontée du son");
        readonly Icon iconOn = Logo.MakeIcon(false), iconMuted = Logo.MakeIcon(true);
        LogForm logForm;
        bool exiting;

        public TrayContext(bool fromStartup)
        {
            ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

            statusSpotify.Enabled = false;
            statusDeezer.Enabled = false;
            enabledItem.Checked = Settings.Enabled;
            enabledItem.Click += delegate
            {
                Settings.Enabled = !Settings.Enabled;
                enabledItem.Checked = Settings.Enabled;
                Settings.Save();
                Log.Write(Settings.Enabled ? "Coupure des pubs activée" : "Coupure des pubs désactivée");
                UpdateTooltip(null);
            };

            AddRamp("Rapide (1,5 s)", 1500);
            AddRamp("Normale (3 s)", 3000);
            AddRamp("Lente (6 s)", 6000);

            autoStartItem.Click += delegate
            {
                Settings.AutoStart = !Settings.AutoStart;
                autoStartItem.Checked = Settings.AutoStart;
            };

            var menu = new ContextMenuStrip();
            var title = new ToolStripMenuItem("ChutPub");
            title.Enabled = false;
            title.Font = new Font(title.Font, FontStyle.Bold);
            menu.Items.Add(title);
            menu.Items.Add(statusSpotify);
            menu.Items.Add(statusDeezer);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(enabledItem);
            menu.Items.Add(rampMenu);
            menu.Items.Add(autoStartItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Voir le journal", null, delegate { ShowLog(); });
            menu.Items.Add("Page du projet (aide)", null, delegate { OpenUrl(Program.ProjectUrl); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Quitter ChutPub", null, delegate { ExitApp(); });
            menu.Opening += delegate { autoStartItem.Checked = Settings.AutoStart; };

            tray.Icon = iconOn;
            tray.Text = "ChutPub : actif";
            tray.ContextMenuStrip = menu;
            tray.Visible = true;
            tray.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ShowStatusBalloon();
            };

            if (!Settings.FirstRunDone)
            {
                Settings.FirstRunDone = true;
                Settings.Save();
                Settings.AutoStart = true; // pour qu'il marche aussi après un redémarrage du PC
                tray.ShowBalloonTip(8000, "ChutPub est lancé",
                    "Il tourne en arrière-plan (icône près de l'horloge). Pendant une pub Spotify ou Deezer, seul le son de l'appli de musique est coupé : tes autres sons restent normaux.",
                    ToolTipIcon.Info);
            }
            else
            {
                Settings.RefreshAutoStartPath();
                if (!fromStartup)
                    tray.ShowBalloonTip(4000, "ChutPub est actif", "Les pubs Spotify / Deezer seront coupées automatiquement.", ToolTipIcon.Info);
            }

            engine.StatusChanged += OnStatus;
            SystemEvents.SessionEnding += delegate { engine.RestoreAll(); };
            Application.ApplicationExit += delegate { Shutdown(); };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                Log.Write("Erreur grave : " + e.ExceptionObject);
                try { engine.RestoreAll(); } catch { }
            };
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                Log.Write("Erreur dans l'interface : " + e.Exception.Message);
            };
            engine.Start();
        }

        void AddRamp(string label, int ms)
        {
            var item = new ToolStripMenuItem(label);
            item.Checked = Settings.RampMs == ms;
            item.Click += delegate
            {
                Settings.RampMs = ms;
                Settings.Save();
                foreach (ToolStripMenuItem other in rampMenu.DropDownItems) other.Checked = other == item;
            };
            rampMenu.DropDownItems.Add(item);
        }

        List<PlayerStatus> lastStatuses;

        void OnStatus(List<PlayerStatus> statuses)
        {
            ui.Post(delegate { ApplyStatus(statuses); }, null);
        }

        void ApplyStatus(List<PlayerStatus> statuses)
        {
            if (exiting) return;
            lastStatuses = statuses;
            bool anySilenced = false;
            foreach (var s in statuses)
            {
                string text = Describe(s);
                if (s.Player == Player.Spotify) statusSpotify.Text = text; else statusDeezer.Text = text;
                if (s.Silenced) anySilenced = true;
            }
            tray.Icon = anySilenced ? iconMuted : iconOn;
            UpdateTooltip(statuses);
        }

        static string Describe(PlayerStatus s)
        {
            string name = s.Player.ToString();
            if (!s.Running) return name + " : pas lancé";
            if (s.Silenced) return name + " : pub détectée, son coupé";
            if (s.Ramping) return name + " : fin de la pub, le son remonte...";
            string track = s.Title;
            if (!string.IsNullOrEmpty(s.Artist)) track = s.Artist + " - " + s.Title;
            if (track.Length > 60) track = track.Substring(0, 57) + "...";
            if (s.IsAd) return name + " : pub (laissée audible)";
            return name + (s.Playing ? " : ▶ " : " : ⏸ ") + (track.Length > 0 ? track : "en pause");
        }

        void UpdateTooltip(List<PlayerStatus> statuses)
        {
            if (statuses == null) statuses = lastStatuses;
            string t;
            if (!Settings.Enabled) t = "ChutPub : en pause (pubs non coupées)";
            else
            {
                t = "ChutPub : actif";
                if (statuses != null)
                    foreach (var s in statuses) if (s.Silenced) t = "ChutPub : pub " + s.Player + " coupée";
            }
            if (t.Length > 63) t = t.Substring(0, 63);
            tray.Text = t;
        }

        void ShowStatusBalloon()
        {
            string msg = statusSpotify.Text + "\n" + statusDeezer.Text;
            if (!Settings.Enabled) msg = "Coupure des pubs désactivée (clic droit pour la réactiver).\n" + msg;
            tray.ShowBalloonTip(4000, "ChutPub", msg, ToolTipIcon.None);
        }

        void ShowLog()
        {
            if (logForm == null || logForm.IsDisposed) logForm = new LogForm(Logo.MakeIcon(false));
            logForm.RefreshText();
            logForm.Show();
            logForm.WindowState = FormWindowState.Normal;
            logForm.Activate();
        }

        static void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        void ExitApp()
        {
            Shutdown();
            ExitThread();
        }

        void Shutdown()
        {
            if (exiting) return;
            exiting = true;
            engine.Stop(); // remet tout de suite les volumes
            tray.Visible = false;
            tray.Dispose();
        }
    }

    class LogForm : Form
    {
        readonly TextBox box = new TextBox();

        public LogForm(Icon icon)
        {
            Text = "ChutPub - journal";
            Icon = icon;
            Width = 820; Height = 480;
            StartPosition = FormStartPosition.CenterScreen;
            box.Multiline = true; box.ReadOnly = true; box.ScrollBars = ScrollBars.Both; box.WordWrap = false;
            box.Dock = DockStyle.Fill;
            box.Font = new Font("Consolas", 9f);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
            var close = new Button { Text = "Fermer", AutoSize = true };
            close.Click += delegate { Hide(); };
            var refresh = new Button { Text = "Actualiser", AutoSize = true };
            refresh.Click += delegate { RefreshText(); };
            var folder = new Button { Text = "Ouvrir le dossier", AutoSize = true };
            folder.Click += delegate { try { Process.Start("explorer.exe", "\"" + Paths.Folder + "\""); } catch { } };
            bar.Controls.Add(close); bar.Controls.Add(refresh); bar.Controls.Add(folder);
            Controls.Add(box);
            Controls.Add(bar);
            FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            };
        }

        public void RefreshText()
        {
            box.Text = Log.Recent();
            box.SelectionStart = box.TextLength;
            box.ScrollToCaret();
        }
    }

    /// <summary>Le logo est dessiné par le programme (pas de fichier image à fournir).</summary>
    static class Logo
    {
        public static Bitmap Draw(int size, bool muted)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                float s = size;
                Color c1 = muted ? Color.FromArgb(255, 239, 68, 68) : Color.FromArgb(255, 124, 77, 255);
                Color c2 = muted ? Color.FromArgb(255, 185, 28, 28) : Color.FromArgb(255, 79, 70, 229);
                using (var path = Rounded(new RectangleF(s * 0.03f, s * 0.03f, s * 0.94f, s * 0.94f), s * 0.24f))
                using (var bg = new LinearGradientBrush(new PointF(0, 0), new PointF(s, s), c1, c2))
                    g.FillPath(bg, path);

                // haut-parleur
                var spk = new[] {
                    new PointF(s * 0.20f, s * 0.40f), new PointF(s * 0.33f, s * 0.40f), new PointF(s * 0.50f, s * 0.25f),
                    new PointF(s * 0.50f, s * 0.75f), new PointF(s * 0.33f, s * 0.60f), new PointF(s * 0.20f, s * 0.60f) };
                using (var white = new SolidBrush(Color.White)) g.FillPolygon(white, spk);

                using (var pen = new Pen(Color.White, Math.Max(1.5f, s * 0.075f)))
                {
                    pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                    if (muted)
                    {
                        g.DrawLine(pen, s * 0.60f, s * 0.39f, s * 0.80f, s * 0.61f);
                        g.DrawLine(pen, s * 0.80f, s * 0.39f, s * 0.60f, s * 0.61f);
                    }
                    else
                    {
                        g.DrawArc(pen, s * 0.40f, s * 0.36f, s * 0.24f, s * 0.28f, -50, 100);
                        g.DrawArc(pen, s * 0.36f, s * 0.24f, s * 0.42f, s * 0.52f, -50, 100);
                    }
                }
            }
            return bmp;
        }

        static GraphicsPath Rounded(RectangleF r, float radius)
        {
            float d = radius * 2;
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static Icon MakeIcon(bool muted)
        {
            int size = SystemInformation.SmallIconSize.Width;
            if (size < 16) size = 16;
            using (var bmp = Draw(size * 2, muted))
            using (var small = new Bitmap(bmp, new Size(size, size)))
            {
                IntPtr h = small.GetHicon();
                return Icon.FromHandle(h);
            }
        }

        /// <summary>Écrit un vrai fichier .ico (16 à 256 px) : utilisé une fois pour l'icône de l'exe.</summary>
        public static void WriteIco(string path)
        {
            int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
            var pngs = new List<byte[]>();
            foreach (int sz in sizes)
            {
                using (var bmp = Draw(sz, false))
                using (var ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    pngs.Add(ms.ToArray());
                }
            }
            using (var fs = new FileStream(path, FileMode.Create))
            using (var w = new BinaryWriter(fs))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)0); w.Write((byte)0);
                    w.Write((short)1); w.Write((short)32);
                    w.Write(pngs[i].Length); w.Write(offset);
                    offset += pngs[i].Length;
                }
                foreach (var p in pngs) w.Write(p);
            }
        }
    }
}
