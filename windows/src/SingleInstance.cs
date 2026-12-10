// Une seule copie de ChutPub à la fois.
// - Si on relance ChutPub alors qu'il tourne déjà : la copie lancée affiche sa fenêtre.
// - Si la copie lancée est une version plus ancienne : elle est remplacée par la nouvelle.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace ChutPub
{
    static class SingleInstance
    {
        const string MutexName = @"Local\ChutPub.UneSeuleFois";
        const string ShowName = @"Local\ChutPub.Afficher";
        const string QuitName = @"Local\ChutPub.Quitter";

        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processId);
        const int AnyProcess = -1;
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int processId);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        const int QueryLimitedInformation = 0x1000;

        static Mutex mutex;
        static bool owned;
        static EventWaitHandle showEvent, quitEvent;

        /// <summary>true : cette copie devient ChutPub et continue. false : elle doit s'arrêter tout de suite.</summary>
        public static bool Acquire()
        {
            bool created;
            mutex = new Mutex(true, MutexName, out created);
            if (!created)
            {
                // La copie déjà lancée comprend-elle les signaux (version 1.1 ou plus) ? Petite attente :
                // elle vient peut-être de démarrer, ou elle est en train de se fermer (le verrou se libère).
                bool signals = false, free = false;
                for (int i = 0; i < 15 && !signals && !free; i++)
                {
                    EventWaitHandle ev;
                    if (EventWaitHandle.TryOpenExisting(QuitName, out ev)) { ev.Dispose(); signals = true; }
                    else free = WaitMutex(100);
                }
                if (!free)
                {
                    Version mine = Assembly.GetExecutingAssembly().GetName().Version;
                    bool sameOrNewerRunning;
                    List<Process> older = OtherCopies(mine, signals, out sameOrNewerRunning);
                    if (older.Count == 0 || sameOrNewerRunning)
                    {
                        AskRunningCopyToShow();
                        return false;
                    }
                    if (!ReplaceOlder(older, mine)) return false;
                }
            }
            owned = true;
            // Créés tout de suite : un double-clic pendant le démarrage ne sera pas perdu.
            showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName);
            quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, QuitName);
            return true;
        }

        static void AskRunningCopyToShow()
        {
            EventWaitHandle ev;
            if (EventWaitHandle.TryOpenExisting(ShowName, out ev))
            {
                AllowSetForegroundWindow(AnyProcess); // pour que sa fenêtre puisse passer devant
                ev.Set();
                ev.Dispose();
            }
            else
            {
                MessageBox.Show("ChutPub est déjà lancé.\n\nCherche son icône près de l'horloge (clique sur ^ si tu ne la vois pas).",
                    "ChutPub", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        static bool ReplaceOlder(List<Process> older, Version mine)
        {
            Log.Write("Une ancienne version de ChutPub tourne : remplacement par la version " + mine.ToString(3));
            EventWaitHandle quit;
            bool asked = EventWaitHandle.TryOpenExisting(QuitName, out quit);
            if (asked) { quit.Set(); quit.Dispose(); }   // elle sait se fermer proprement (volumes remis)
            if (asked && WaitMutex(8000)) return true;

            // Version 1.0 (ne sait pas se fermer sur demande) : on l'arrête. Si une pub était coupée,
            // le fichier de sécurité permet de remettre le son au démarrage de la nouvelle version.
            foreach (var p in older)
            {
                try { if (!p.HasExited) { p.Kill(); p.WaitForExit(5000); } }
                catch (Exception e) { Log.Write("Arrêt de l'ancienne version impossible : " + e.Message); }
            }
            if (WaitMutex(5000)) return true;
            MessageBox.Show("Une ancienne version de ChutPub tourne encore.\n\nQuitte-la (clic droit sur son icône près de l'horloge, puis Quitter), puis relance ChutPub.",
                "ChutPub", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        static bool WaitMutex(int ms)
        {
            try { return mutex.WaitOne(ms); }
            catch (AbandonedMutexException) { return true; } // l'ancienne copie a été arrêtée : le verrou est à nous
        }

        /// <summary>Autres copies de ChutPub lancées dans une version plus ancienne que celle-ci
        /// (et s'il en tourne aussi une de même version ou plus récente).</summary>
        /// <param name="signals">la copie lancée comprend les signaux ; sinon c'est forcément une version 1.0</param>
        static List<Process> OtherCopies(Version mine, bool signals, out bool sameOrNewerRunning)
        {
            var list = new List<Process>();
            sameOrNewerRunning = false;
            int me = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == me || !p.ProcessName.StartsWith("ChutPub", StringComparison.OrdinalIgnoreCase)) continue;
                    FileVersionInfo fv = VersionOf(p);
                    if (fv.ProductName != "ChutPub") continue;
                    var v = new Version(fv.FileMajorPart, fv.FileMinorPart, fv.FileBuildPart, fv.FilePrivatePart);
                    if (!signals || v < mine) list.Add(p); else sameOrNewerRunning = true;
                }
                catch { } // processus inaccessible : on l'ignore
            }
            return list;
        }

        static FileVersionInfo VersionOf(Process p)
        {
            try { return FileVersionInfo.GetVersionInfo(ImagePath(p)); }
            catch { return p.MainModule.FileVersionInfo; } // fichier déplacé puis supprimé : infos du lancement
        }

        /// <summary>Mode de test, en lecture seule : décrit les copies lancées et ce que ferait cette version.</summary>
        public static string Describe()
        {
            var sb = new StringBuilder();
            Version mine = Assembly.GetExecutingAssembly().GetName().Version;
            EventWaitHandle ev;
            bool signals = EventWaitHandle.TryOpenExisting(QuitName, out ev);
            if (signals) ev.Dispose();
            sb.AppendLine("Cette version : " + mine);
            sb.AppendLine("Signaux d'une copie lancée : " + (signals ? "oui (version 1.1 ou plus)" : "non (aucune copie, ou version 1.0)"));
            int me = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == me || !p.ProcessName.StartsWith("ChutPub", StringComparison.OrdinalIgnoreCase)) continue;
                    FileVersionInfo fv = VersionOf(p);
                    sb.AppendLine("Copie " + p.Id + " : " + ImagePath(p) + " | version " + fv.FileVersion + " | produit " + fv.ProductName);
                }
                catch (Exception e) { sb.AppendLine("Copie " + p.Id + " : illisible (" + e.Message + ")"); }
            }
            bool sameOrNewer;
            List<Process> older = OtherCopies(mine, signals, out sameOrNewer);
            sb.AppendLine("Décision : " + (older.Count == 0 || sameOrNewer
                ? "afficher la fenêtre de la copie lancée"
                : "remplacer " + older.Count + " ancienne(s) copie(s) par celle-ci"));
            return sb.ToString();
        }

        /// <summary>Fichier ACTUEL du programme (suit un renommage du fichier, contrairement à MainModule).</summary>
        static string ImagePath(Process p)
        {
            IntPtr h = OpenProcess(QueryLimitedInformation, false, p.Id);
            if (h != IntPtr.Zero)
            {
                try
                {
                    var sb = new StringBuilder(1024);
                    int size = sb.Capacity;
                    if (QueryFullProcessImageName(h, 0, sb, ref size)) return sb.ToString();
                }
                finally { CloseHandle(h); }
            }
            return p.MainModule.FileName;
        }

        /// <summary>Écoute les demandes d'une autre copie : afficher la fenêtre, ou se fermer pour une mise à jour.</summary>
        public static void Listen(Action onShow, Action onQuit)
        {
            var t = new Thread(delegate()
            {
                var handles = new WaitHandle[] { showEvent, quitEvent };
                while (true)
                {
                    int i = WaitHandle.WaitAny(handles);
                    if (i == 0) onShow();
                    else { onQuit(); return; }
                }
            });
            t.IsBackground = true;
            t.Name = "ChutPub-signaux";
            t.Start();
        }

        public static void Release()
        {
            if (!owned) return;
            owned = false;
            try { mutex.ReleaseMutex(); } catch { }
        }
    }
}
