// ChutPub pour Windows - point d'entrée.
// Un double-clic ouvre la fenêtre de ChutPub : il coupe les pubs tant qu'elle est ouverte ou réduite, et s'arrête complètement quand on la ferme.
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
[assembly: System.Reflection.AssemblyVersion("1.2.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.2.0.0")]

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
            if (args.Length == 2 && args[0] == "--diagnostic-copies")
            {
                // Lecture seule : quelles copies de ChutPub tournent, et que ferait cette version ?
                File.WriteAllText(args[1], SingleInstance.Describe());
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (args.Length == 2 && args[0] == "--capture-fenetre")
            {
                // Mode de test : dessine la fenêtre dans plusieurs états, sans rien lancer.
                Settings.Load();
                return WindowCapture.Run(args[1]);
            }

            if (!SingleInstance.Acquire()) return 0;
            try
            {
                Settings.Load();
                bool fromStartup = Array.IndexOf(args, "--demarrage") >= 0;
                if (!Settings.AutoStartReviewed)
                {
                    // Depuis la 1.2, ChutPub ne s'ouvre plus tout seul avec Windows : seulement si on coche la case.
                    // Les versions 1.0 et 1.1 l'activaient d'office : on l'enlève une seule fois.
                    Settings.AutoStartReviewed = true;
                    Settings.Save();
                    if (Settings.AutoStart)
                    {
                        Settings.AutoStart = false;
                        Log.Write("Lancement automatique avec Windows désactivé (coche la case dans la fenêtre pour le remettre)");
                    }
                    if (fromStartup) return 0; // lancé par Windows et pas par toi : ChutPub reste fermé
                }
                if (fromStartup && !Settings.AutoStart) return 0;
                Application.Run(new TrayContext(fromStartup));
            }
            finally
            {
                SingleInstance.Release();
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
        readonly ToolStripMenuItem alertsItem = new ToolStripMenuItem("Alerte à chaque pub coupée");
        readonly ToolStripMenuItem autoStartItem = new ToolStripMenuItem("Lancer avec Windows");
        readonly ToolStripMenuItem rampMenu = new ToolStripMenuItem("Remontée du son");
        readonly Icon iconOn = Logo.MakeIcon(false), iconMuted = Logo.MakeIcon(true);
        readonly Dictionary<Player, bool> wasSilenced = new Dictionary<Player, bool>();
        MainForm main;
        ToastForm toast;
        LogForm logForm;
        List<PlayerStatus> lastStatuses;
        int mutedCount;
        bool exiting;

        public TrayContext(bool fromStartup)
        {
            ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

            statusSpotify.Enabled = false;
            statusDeezer.Enabled = false;
            enabledItem.Click += delegate { SetEnabled(!Settings.Enabled); };
            alertsItem.Click += delegate { SetAlerts(!Settings.AdAlerts); };
            AddRamp("Rapide (1,5 s)", 1500);
            AddRamp("Normale (3 s)", 3000);
            AddRamp("Lente (6 s)", 6000);
            autoStartItem.Click += delegate { SetAutoStart(!Settings.AutoStart); };

            var menu = new ContextMenuStrip();
            var open = new ToolStripMenuItem("Ouvrir ChutPub");
            open.Font = new Font(open.Font, FontStyle.Bold);
            open.Click += delegate { ShowMain(); };
            menu.Items.Add(open);
            menu.Items.Add(statusSpotify);
            menu.Items.Add(statusDeezer);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(enabledItem);
            menu.Items.Add(rampMenu);
            menu.Items.Add(alertsItem);
            menu.Items.Add(autoStartItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Voir le journal", null, delegate { ShowLog(); });
            menu.Items.Add("Page du projet (aide)", null, delegate { OpenUrl(Program.ProjectUrl); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Quitter ChutPub", null, delegate { ExitApp(); });
            menu.Opening += delegate { SyncMenu(); };

            tray.Icon = iconOn;
            tray.Text = "ChutPub : actif";
            tray.ContextMenuStrip = menu;
            tray.Visible = true;
            tray.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ShowMain();
            };
            tray.BalloonTipClicked += delegate { ShowMain(); };

            if (!Settings.FirstRunDone)
            {
                Settings.FirstRunDone = true;
                Settings.Save();
            }
            Settings.RefreshAutoStartPath(); // si la case « Lancer avec Windows » est cochée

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

            // Une autre copie de ChutPub demande d'afficher la fenêtre, ou de se fermer (mise à jour).
            SingleInstance.Listen(
                delegate { ui.Post(delegate { ShowMain(); }, null); },
                delegate { ui.Post(delegate { Log.Write("Fermeture pour laisser la place à une nouvelle version"); ExitApp(); }, null); });

            // ChutPub travaille tant que sa fenêtre est ouverte ou réduite ; la fermer l'arrête complètement.
            if (fromStartup) EnsureMain().ShowMinimized(); // lancé avec Windows : réduit dans la barre des tâches
            else ShowMain();
        }

        void AddRamp(string label, int ms)
        {
            var item = new ToolStripMenuItem(label);
            item.Tag = ms;
            item.Click += delegate { SetRamp(ms); };
            rampMenu.DropDownItems.Add(item);
        }

        // ------------------------------------------------------------------ réglages (menu et fenêtre)

        void SetEnabled(bool on)
        {
            if (Settings.Enabled != on)
            {
                Settings.Enabled = on;
                Settings.Save();
                Log.Write(on ? "Coupure des pubs activée" : "Coupure des pubs désactivée");
            }
            SyncAll();
        }

        void SetRamp(int ms)
        {
            Settings.RampMs = ms;
            Settings.Save();
            SyncAll();
        }

        void SetAlerts(bool on)
        {
            Settings.AdAlerts = on;
            Settings.Save();
            SyncAll();
        }

        void SetAutoStart(bool on)
        {
            Settings.AutoStart = on;
            SyncAll();
        }

        void SyncMenu()
        {
            enabledItem.Checked = Settings.Enabled;
            alertsItem.Checked = Settings.AdAlerts;
            autoStartItem.Checked = Settings.AutoStart;
            foreach (ToolStripMenuItem it in rampMenu.DropDownItems) it.Checked = (int)it.Tag == Settings.RampMs;
        }

        void SyncAll()
        {
            SyncMenu();
            if (main != null && !main.IsDisposed)
            {
                main.SyncSettings();
                main.ShowStatus(lastStatuses, mutedCount);
            }
            UpdateTooltip(null);
        }

        // ------------------------------------------------------------------ fenêtres

        MainForm EnsureMain()
        {
            if (main == null || main.IsDisposed)
            {
                main = new MainForm();
                main.CutAdsToggled += SetEnabled;
                main.RampChosen += SetRamp;
                main.AutoStartToggled += SetAutoStart;
                main.AlertsToggled += SetAlerts;
                main.LogClicked += ShowLog;
                main.HelpClicked += delegate { OpenUrl(Program.ProjectUrl); };
                main.QuitClicked += ExitApp;
                main.ClosedByUser += ExitApp; // fermer la fenêtre = quitter ChutPub
                main.SyncSettings();
                main.ShowStatus(lastStatuses, mutedCount);
            }
            return main;
        }

        void ShowMain()
        {
            if (exiting) return;
            EnsureMain().Bring();
        }

        void ShowLog()
        {
            if (logForm == null || logForm.IsDisposed) logForm = new LogForm(Logo.MakeIcon(false));
            logForm.RefreshText();
            logForm.Show();
            logForm.WindowState = FormWindowState.Normal;
            logForm.Activate();
        }

        void ShowToast(string title, string text)
        {
            if (ToastForm.UserIsBusy()) return;
            if (toast == null || toast.IsDisposed)
            {
                toast = new ToastForm();
                toast.Clicked += ShowMain;
            }
            toast.Popup(title, text, true);
        }

        // ------------------------------------------------------------------ état en direct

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
                string text = s.Player + " : " + StatusText.Of(s);
                if (s.Player == Player.Spotify) statusSpotify.Text = text.Replace("&", "&&");
                else statusDeezer.Text = text.Replace("&", "&&");
                if (s.Silenced) anySilenced = true;

                bool before;
                wasSilenced.TryGetValue(s.Player, out before);
                if (s.Silenced && !before)
                {
                    mutedCount++;
                    if (Settings.AdAlerts) ShowToast(TrayText.ToastTitle(s.Player), TrayText.ToastText(mutedCount));
                }
                wasSilenced[s.Player] = s.Silenced;
            }
            tray.Icon = anySilenced ? iconMuted : iconOn;
            UpdateTooltip(statuses);
            if (main != null && !main.IsDisposed) main.ShowStatus(statuses, mutedCount);
        }

        void UpdateTooltip(List<PlayerStatus> statuses)
        {
            if (statuses == null) statuses = lastStatuses;
            string t;
            if (!Settings.Enabled) t = "ChutPub : en pause (pubs non coupées)";
            else
            {
                t = "ChutPub : actif, " + mutedCount + " pub(s) coupée(s)";
                if (statuses != null)
                    foreach (var s in statuses) if (s.Silenced) t = "ChutPub : pub " + s.Player + " coupée";
            }
            if (t.Length > 63) t = t.Substring(0, 63);
            tray.Text = t;
        }

        static void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        void ExitApp()
        {
            if (exiting) return;
            Shutdown(); // remet le son comme avant et enlève l'icône
            if (main != null && !main.IsDisposed) main.CloseForReal();
            if (toast != null && !toast.IsDisposed) toast.Dispose();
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

    static class TrayText
    {
        public static string ToastTitle(Player p)
        {
            return "Pub coupée sur " + p;
        }

        public static string ToastText(int count)
        {
            return "Le son revient tout seul à la fin · " + (count == 1 ? "1re pub coupée" : count + "e pub coupée");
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
            var copy = new Button { Text = "Copier", AutoSize = true };
            copy.Click += delegate { try { Clipboard.SetText(box.Text); } catch { } };
            var folder = new Button { Text = "Ouvrir le dossier", AutoSize = true };
            folder.Click += delegate { try { Process.Start("explorer.exe", "\"" + Paths.Folder + "\""); } catch { } };
            bar.Controls.Add(close); bar.Controls.Add(refresh); bar.Controls.Add(copy); bar.Controls.Add(folder);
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
                using (var path = RoundedPath(new RectangleF(s * 0.03f, s * 0.03f, s * 0.94f, s * 0.94f), s * 0.24f))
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

        public static GraphicsPath RoundedPath(RectangleF r, float radius)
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
            return MakeIcon(muted, Math.Max(16, SystemInformation.SmallIconSize.Width));
        }

        public static Icon MakeIcon(bool muted, int size)
        {
            using (var bmp = Draw(size * 2, muted))
            using (var scaled = new Bitmap(bmp, new Size(size, size)))
            {
                IntPtr h = scaled.GetHicon();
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
