// Fenêtre principale de ChutPub : ce qui se passe en direct + les réglages.
// ChutPub travaille tant que cette fenêtre est ouverte ou réduite. La fermer (croix) arrête complètement ChutPub.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace ChutPub
{
    class MainForm : Form
    {
        static readonly int[] RampValues = { 1500, 3000, 6000 };
        static readonly Color Ink = Color.FromArgb(28, 28, 36);
        static readonly Color Soft = Color.FromArgb(96, 96, 110);
        static readonly Color LineColor = Color.FromArgb(228, 228, 234);

        readonly float k;
        readonly int width;
        readonly TableLayoutPanel card = new TableLayoutPanel();
        readonly Label cardTitle = new Label(), cardText = new Label();
        readonly Label spotifyText = new Label(), deezerText = new Label(), counter = new Label();
        readonly CheckBox cutBox = new CheckBox(), autoStartBox = new CheckBox(), alertBox = new CheckBox();
        readonly ComboBox rampBox = new ComboBox();
        Color cardFill = Color.FromArgb(243, 240, 255);
        readonly Icon iconOn, iconMuted;
        bool syncing, allowClose, closing, showingMuted;

        /// <summary>Affiche la fenêtre sans lui donner le clavier (captures de test, lancement avec Windows).</summary>
        public bool QuietShow;

        public event Action<bool> CutAdsToggled;
        public event Action<int> RampChosen;
        public event Action<bool> AutoStartToggled;
        public event Action<bool> AlertsToggled;
        public event Action LogClicked;
        public event Action HelpClicked;
        public event Action QuitClicked;
        /// <summary>La personne a fermé la fenêtre (croix, Alt+F4...) : ChutPub doit s'arrêter complètement.</summary>
        public event Action ClosedByUser;

        public MainForm()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) k = Math.Max(1f, g.DpiX / 96f);
            width = S(400);

            SuspendLayout();
            Text = "ChutPub";
            Font = new Font("Segoe UI", 9.75f);
            ForeColor = Ink;
            BackColor = Color.White;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            // Icône de la fenêtre et de la barre des tâches : elle devient rouge pendant une pub coupée.
            iconOn = Logo.MakeIcon(false, S(32));
            iconMuted = Logo.MakeIcon(true, S(32));
            Icon = iconOn;

            var root = new TableLayoutPanel
            {
                ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(S(22), S(20), S(22), S(14)), Margin = Padding.Empty, BackColor = Color.White
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));

            root.Controls.Add(Header());

            // Carte d'état (couleur selon ce qui se passe)
            card.ColumnCount = 1;
            card.AutoSize = true;
            card.Dock = DockStyle.Fill;
            card.BackColor = Color.White;
            card.Padding = new Padding(S(16), S(12), S(16), S(13));
            card.Margin = new Padding(0, 0, 0, S(14));
            cardTitle.AutoSize = true;
            cardTitle.UseMnemonic = false;
            cardTitle.BackColor = Color.Transparent;
            cardTitle.Font = new Font("Segoe UI Semibold", 12.5f);
            cardTitle.MaximumSize = new Size(width - S(32), 0);
            cardTitle.Margin = new Padding(0, 0, 0, S(3));
            cardText.AutoSize = true;
            cardText.UseMnemonic = false;
            cardText.BackColor = Color.Transparent;
            cardText.ForeColor = Ink;
            cardText.MaximumSize = new Size(width - S(32), 0);
            cardText.Margin = Padding.Empty;
            card.Controls.Add(cardTitle);
            card.Controls.Add(cardText);
            card.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = Logo.RoundedPath(new RectangleF(0, 0, card.Width - 1, card.Height - 1), S(10)))
                using (var b = new SolidBrush(cardFill))
                    e.Graphics.FillPath(b, path);
            };
            root.Controls.Add(card);

            // Spotify / Deezer
            var players = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, S(2)) };
            players.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(70)));
            players.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            AddPlayer(players, 0, "Spotify", spotifyText);
            AddPlayer(players, 1, "Deezer", deezerText);
            root.Controls.Add(players);
            counter.AutoSize = true;
            counter.ForeColor = Soft;
            counter.Margin = Padding.Empty;
            root.Controls.Add(counter);
            root.Controls.Add(Separator());

            // Réglages
            root.Controls.Add(MakeLabel("Réglages", Ink, new Padding(0, 0, 0, S(6)), new Font("Segoe UI Semibold", 10.5f), width));
            cutBox.Text = "Couper le son pendant les pubs";
            cutBox.AutoSize = true;
            cutBox.Margin = new Padding(0, 0, 0, S(6));
            root.Controls.Add(cutBox);

            var rampRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, S(6)), Padding = Padding.Empty };
            rampRow.Controls.Add(MakeLabel("Remontée du son après une pub :", Ink, new Padding(0, S(4), S(6), 0), null, 0));
            rampBox.DropDownStyle = ComboBoxStyle.DropDownList;
            rampBox.Items.AddRange(new object[] { "Rapide (1,5 s)", "Normale (3 s)", "Lente (6 s)" });
            rampBox.Width = S(130);
            rampBox.Margin = new Padding(0, 0, 0, S(2));
            rampRow.Controls.Add(rampBox);
            root.Controls.Add(rampRow);

            alertBox.Text = "Afficher une petite alerte à chaque pub coupée";
            alertBox.AutoSize = true;
            alertBox.Margin = new Padding(0, 0, 0, S(6));
            root.Controls.Add(alertBox);

            autoStartBox.Text = "Lancer ChutPub au démarrage de Windows";
            autoStartBox.AutoSize = true;
            autoStartBox.Margin = Padding.Empty;
            root.Controls.Add(autoStartBox);

            root.Controls.Add(MakeLabel(
                "ChutPub coupe les pubs tant que cette fenêtre est ouverte ou réduite (bouton —). " +
                "Si tu la fermes, ChutPub s'arrête complètement jusqu'à ce que tu le relances. Tes autres sons ne sont jamais coupés.",
                Soft, new Padding(0, S(14), 0, 0), null, width));

            // Boutons
            var buttons = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, S(14), 0, 0) };
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            var logBtn = MakeButton("Voir le journal");
            logBtn.Click += delegate { if (LogClicked != null) LogClicked(); };
            var helpBtn = MakeButton("Aide");
            helpBtn.Click += delegate { if (HelpClicked != null) HelpClicked(); };
            var quitBtn = MakeButton("Quitter ChutPub");
            quitBtn.Anchor = AnchorStyles.Right;
            quitBtn.Margin = Padding.Empty;
            quitBtn.Click += delegate { if (QuitClicked != null) QuitClicked(); };
            buttons.Controls.Add(logBtn, 0, 0);
            buttons.Controls.Add(helpBtn, 1, 0);
            buttons.Controls.Add(quitBtn, 2, 0);
            root.Controls.Add(buttons);

            var version = typeof(MainForm).Assembly.GetName().Version;
            root.Controls.Add(MakeLabel("Version " + version.ToString(3), Color.FromArgb(150, 150, 160),
                new Padding(0, S(10), 0, 0), new Font("Segoe UI", 8.25f), width));

            Controls.Add(root);
            ResumeLayout(true);

            cutBox.CheckedChanged += delegate { if (!syncing && CutAdsToggled != null) CutAdsToggled(cutBox.Checked); };
            autoStartBox.CheckedChanged += delegate { if (!syncing && AutoStartToggled != null) AutoStartToggled(autoStartBox.Checked); };
            alertBox.CheckedChanged += delegate { if (!syncing && AlertsToggled != null) AlertsToggled(alertBox.Checked); };
            rampBox.SelectedIndexChanged += delegate
            {
                if (!syncing && rampBox.SelectedIndex >= 0 && RampChosen != null) RampChosen(RampValues[rampBox.SelectedIndex]);
            };
            ShowStatus(null, 0);
        }

        int S(int px) { return (int)Math.Round(px * k); }

        Control Header()
        {
            var t = new TableLayoutPanel { ColumnCount = 2, RowCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, S(16)) };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var logo = new PictureBox { Image = Logo.Draw(S(52), false), SizeMode = PictureBoxSizeMode.AutoSize, Margin = new Padding(0, 0, S(14), 0) };
            t.Controls.Add(logo, 0, 0);
            t.SetRowSpan(logo, 2);
            t.Controls.Add(MakeLabel("ChutPub", Ink, new Padding(0, 0, 0, 0), new Font("Segoe UI Semibold", 17f), 0), 1, 0);
            t.Controls.Add(MakeLabel("Coupe le son des pubs Spotify et Deezer, puis le remet doucement.", Soft,
                Padding.Empty, null, width - S(70)), 1, 1);
            return t;
        }

        void AddPlayer(TableLayoutPanel t, int row, string name, Label value)
        {
            t.Controls.Add(MakeLabel(name, Ink, new Padding(0, 0, 0, S(4)), new Font("Segoe UI Semibold", 9.75f), 0), 0, row);
            value.AutoSize = true;
            value.UseMnemonic = false; // un titre avec « & » doit s'afficher tel quel
            value.ForeColor = Soft;
            value.MaximumSize = new Size(width - S(76), 0);
            value.Margin = new Padding(0, 0, 0, S(4));
            t.Controls.Add(value, 1, row);
        }

        Control Separator()
        {
            return new Panel { Height = Math.Max(1, S(1)), Dock = DockStyle.Fill, BackColor = LineColor, Margin = new Padding(0, S(12), 0, S(12)) };
        }

        static Label MakeLabel(string text, Color color, Padding margin, Font font, int maxWidth)
        {
            var l = new Label { Text = text, AutoSize = true, ForeColor = color, Margin = margin, UseMnemonic = false };
            if (font != null) l.Font = font;
            if (maxWidth > 0) l.MaximumSize = new Size(maxWidth, 0);
            return l;
        }

        Button MakeButton(string text)
        {
            return new Button
            {
                Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, UseVisualStyleBackColor = true,
                Padding = new Padding(S(8), S(3), S(8), S(3)), Margin = new Padding(0, 0, S(8), 0)
            };
        }

        /// <summary>Recopie les réglages actuels dans les cases (sans redéclencher les événements).</summary>
        public void SyncSettings()
        {
            syncing = true;
            try
            {
                cutBox.Checked = Settings.Enabled;
                autoStartBox.Checked = Settings.AutoStart;
                alertBox.Checked = Settings.AdAlerts;
                int best = 1, bestGap = int.MaxValue;
                for (int i = 0; i < RampValues.Length; i++)
                {
                    int gap = Math.Abs(RampValues[i] - Settings.RampMs);
                    if (gap < bestGap) { bestGap = gap; best = i; }
                }
                rampBox.SelectedIndex = best;
            }
            finally { syncing = false; }
        }

        public void ShowStatus(List<PlayerStatus> statuses, int mutedCount)
        {
            PlayerStatus spotify = First(statuses, s => s.Player == Player.Spotify);
            PlayerStatus deezer = First(statuses, s => s.Player == Player.Deezer);
            spotifyText.Text = spotify == null ? "en attente..." : StatusText.Of(spotify);
            deezerText.Text = deezer == null ? "en attente..." : StatusText.Of(deezer);
            counter.Text = mutedCount == 0 ? "Aucune pub coupée depuis le lancement."
                : mutedCount == 1 ? "1 pub coupée depuis le lancement."
                : mutedCount + " pubs coupées depuis le lancement.";

            string title, text;
            Color fill, ink;
            PlayerStatus x;
            if (!Settings.Enabled)
            {
                title = "En pause";
                text = "Les pubs ne sont pas coupées. Coche « Couper le son pendant les pubs » pour réactiver ChutPub.";
                fill = Color.FromArgb(242, 242, 245); ink = Color.FromArgb(75, 75, 88);
            }
            else if ((x = First(statuses, s => s.Silenced)) != null)
            {
                title = "Pub en cours : son de " + x.Player + " coupé";
                text = "Tes autres sons ne sont pas touchés. Le son reviendra doucement à la fin de la pub.";
                fill = Color.FromArgb(254, 236, 236); ink = Color.FromArgb(185, 28, 28);
            }
            else if ((x = First(statuses, s => s.Ramping)) != null)
            {
                title = "Fin de la pub : le son remonte";
                text = x.Player + " revient doucement à ton volume d'avant.";
                fill = Color.FromArgb(255, 246, 230); ink = Color.FromArgb(161, 84, 10);
            }
            else if ((x = First(statuses, s => s.Running && s.IsAd && s.Playing)) != null)
            {
                title = "Pub en cours, laissée audible";
                text = "Tu as réglé le volume pendant cette pub, ou elle dure anormalement longtemps : ChutPub te laisse la main jusqu'à la fin.";
                fill = Color.FromArgb(255, 246, 230); ink = Color.FromArgb(161, 84, 10);
            }
            else if ((x = First(statuses, s => s.Running && s.Playing)) != null)
            {
                title = "Actif : " + x.Player + " surveillé";
                text = "Dès qu'une pub arrive, seul le son de " + x.Player + " est coupé.";
                fill = Color.FromArgb(243, 240, 255); ink = Color.FromArgb(79, 56, 220);
            }
            else if ((x = First(statuses, s => s.Running)) != null)
            {
                title = "Actif";
                text = x.Player + " est en pause. ChutPub attend que la musique reprenne.";
                fill = Color.FromArgb(243, 240, 255); ink = Color.FromArgb(79, 56, 220);
            }
            else
            {
                title = "Actif : en attente de Spotify ou Deezer";
                text = "Lance l'appli Spotify ou Deezer, ChutPub s'occupe du reste.";
                fill = Color.FromArgb(243, 240, 255); ink = Color.FromArgb(79, 56, 220);
            }
            cardTitle.Text = "●  " + title;
            cardTitle.ForeColor = ink;
            cardText.Text = text;
            if (cardFill != fill) { cardFill = fill; card.Invalidate(); }

            // Visible même fenêtre réduite : icône rouge et titre « pub coupée » dans la barre des tâches.
            bool silenced = Settings.Enabled && First(statuses, s => s.Silenced) != null;
            if (silenced != showingMuted)
            {
                showingMuted = silenced;
                Icon = silenced ? iconMuted : iconOn;
                Text = silenced ? "ChutPub - pub coupée" : "ChutPub";
            }
        }

        static PlayerStatus First(List<PlayerStatus> list, Func<PlayerStatus, bool> match)
        {
            if (list == null) return null;
            foreach (var s in list) if (match(s)) return s;
            return null;
        }

        /// <summary>Montre la fenêtre au premier plan (même si elle était cachée ou réduite).</summary>
        public void Bring()
        {
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            TopMost = true;
            TopMost = false;
        }

        /// <summary>Lancement avec Windows : la fenêtre est réduite dans la barre des tâches, sans prendre le clavier.</summary>
        public void ShowMinimized()
        {
            QuietShow = true;
            WindowState = FormWindowState.Minimized;
            if (!Visible) Show();
            QuietShow = false;
        }

        /// <summary>Ferme la fenêtre quand ChutPub s'arrête (sans redemander l'arrêt).</summary>
        public void CloseForReal()
        {
            allowClose = true;
            if (!closing) Close();
        }

        protected override bool ShowWithoutActivation { get { return QuietShow; } }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            SyncSettings();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (!e.Cancel) closing = true;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            // Fermer la fenêtre = quitter ChutPub (le son est remis comme avant).
            if (!allowClose && ClosedByUser != null) ClosedByUser();
        }
    }

    /// <summary>Texte court décrivant ce que fait un lecteur (fenêtre et menu).</summary>
    static class StatusText
    {
        public static string Of(PlayerStatus s)
        {
            if (!s.Running) return "pas lancé";
            if (s.Silenced) return "pub détectée, son coupé";
            if (s.Ramping) return "fin de la pub, le son remonte...";
            if (s.IsAd && s.Playing) return "pub (laissée audible)";
            string track = AdRules.IsPlaceholder(s.Title) ? "" : s.Title;
            if (!AdRules.IsPlaceholder(s.Artist)) track = track.Length > 0 ? s.Artist + " - " + track : s.Artist;
            if (track.Length > 60) track = track.Substring(0, 57) + "...";
            if (s.Playing) return "▶ " + (track.Length > 0 ? track : "en lecture");
            return "⏸ " + (track.Length > 0 ? track : "en pause");
        }
    }

    /// <summary>Mode de test caché : dessine la fenêtre dans plusieurs états et l'enregistre en images.</summary>
    static class WindowCapture
    {
        public static int Run(string dir)
        {
            Directory.CreateDirectory(dir);
            bool savedEnabled = Settings.Enabled;
            string[] names = { "1-attente", "2-musique", "3-pub", "4-remontee", "5-en-pause" };
            for (int i = 0; i < names.Length; i++)
            {
                var spotify = new PlayerStatus { Player = Player.Spotify, Running = i >= 1, Playing = i >= 1, Title = "What You Know Bout Love", Artist = "Pop Smoke & Co" };
                if (i == 2) { spotify.IsAd = true; spotify.Silenced = true; }
                if (i == 3) spotify.Ramping = true;
                var list = new List<PlayerStatus> { spotify, new PlayerStatus { Player = Player.Deezer } };
                Settings.Enabled = i != 4;
                using (var f = new MainForm())
                {
                    f.QuietShow = true;
                    f.ShowInTaskbar = false;
                    f.StartPosition = FormStartPosition.Manual;
                    f.Location = new Point(-20000, -20000);
                    f.SyncSettings();
                    f.ShowStatus(list, i == 2 ? 2 : (i >= 3 ? 3 : 0));
                    f.Show();
                    Application.DoEvents();
                    using (var bmp = new Bitmap(f.Width, f.Height))
                    {
                        f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.Size));
                        bmp.Save(Path.Combine(dir, names[i] + ".png"), ImageFormat.Png);
                    }
                    f.CloseForReal();
                }
            }
            Settings.Enabled = savedEnabled;

            using (var t = new ToastForm())
            {
                t.SetContent(TrayText.ToastTitle(Player.Spotify), TrayText.ToastText(2), true);
                t.Location = new Point(-20000, -20000);
                t.Show();
                Application.DoEvents();
                using (var bmp = new Bitmap(t.Width, t.Height))
                {
                    t.DrawToBitmap(bmp, new Rectangle(Point.Empty, t.Size));
                    bmp.Save(Path.Combine(dir, "6-alerte.png"), ImageFormat.Png);
                }
            }
            return 0;
        }
    }
}
