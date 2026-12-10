// Petite alerte en bas à droite de l'écran ("Pub coupée") : ne prend pas le clavier,
// ne s'affiche pas pendant un jeu ou une vidéo en plein écran, et disparaît toute seule.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ChutPub
{
    class ToastForm : Form
    {
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        const int VisibleTicks = 80;      // 80 x 50 ms = 4 s affichée
        readonly Timer timer = new Timer();
        readonly float k;
        string title = "", text = "";
        bool muted = true;
        int ticks;

        public event Action Clicked;

        /// <summary>Jeu, film ou présentation en plein écran : on ne dérange pas.</summary>
        public static bool UserIsBusy()
        {
            try
            {
                int state;
                if (SHQueryUserNotificationState(out state) == 0)
                    return state == 2 || state == 3 || state == 4; // occupé / Direct3D plein écran / présentation
            }
            catch { }
            return false;
        }

        public ToastForm()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) k = Math.Max(1f, g.DpiX / 96f);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(34, 34, 40);
            Size = new Size(S(340), S(70));
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            Text = "ChutPub";
            timer.Interval = 50;
            timer.Tick += delegate { Step(); };
            Click += delegate
            {
                HideNow();
                if (Clicked != null) Clicked();
            };
            MouseEnter += delegate { ticks = 0; Opacity = 0.97; };
        }

        int S(int px) { return (int)Math.Round(px * k); }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80 /* fenêtre outil : pas dans Alt+Tab */ | 0x08000000 /* ne prend pas le clavier */ | 0x8 /* au-dessus */;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4); } catch { } // coins arrondis (Windows 11)
        }

        public void SetContent(string newTitle, string newText, bool mutedIcon)
        {
            title = newTitle;
            text = newText;
            muted = mutedIcon;
            Invalidate();
        }

        public void Popup(string newTitle, string newText, bool mutedIcon)
        {
            SetContent(newTitle, newText, mutedIcon);
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(area.Right - Width - S(16), area.Bottom - Height - S(16));
            ticks = 0;
            Opacity = 0.97;
            if (!Visible) Show();
            timer.Start();
        }

        void Step()
        {
            ticks++;
            if (ticks <= VisibleTicks) return;
            double o = Opacity - 0.08;
            if (o <= 0.05) HideNow();
            else Opacity = o;
        }

        void HideNow()
        {
            timer.Stop();
            Hide();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int iconSize = S(38);
            using (var icon = Logo.Draw(iconSize, muted)) g.DrawImage(icon, S(16), (Height - iconSize) / 2);
            using (var f1 = new Font("Segoe UI Semibold", 10.5f))
            using (var f2 = new Font("Segoe UI", 9f))
            {
                int x = S(16) + iconSize + S(12);
                TextRenderer.DrawText(g, title, f1, new Rectangle(x, S(14), Width - x - S(12), S(22)), Color.White,
                    TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(g, text, f2, new Rectangle(x, S(37), Width - x - S(12), S(20)), Color.FromArgb(205, 205, 215),
                    TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
            using (var border = new Pen(Color.FromArgb(72, 72, 84))) g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
