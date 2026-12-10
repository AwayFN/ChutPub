// Une seule copie de ChutPub à la fois.
// - Si on relance ChutPub alors qu'il tourne déjà : la copie lancée affiche sa fenêtre.
// - Si la copie lancée est une version plus ancienne : elle est remplacée par la nouvelle.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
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
                Version mine = Assembly.GetExecutingAssembly().GetName().Version;
                bool sameOrNewerRunning;
                List<Process> older = OtherCopies(mine, out sameOrNewerRunning);
                if (older.Count == 0 || sameOrNewerRunning)
                {
                    AskRunningCopyToShow();
                    return false;
                }
                if (!ReplaceOlder(older, mine)) return false;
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
        static List<Process> OtherCopies(Version mine, out bool sameOrNewerRunning)
        {
            var list = new List<Process>();
            sameOrNewerRunning = false;
            int me = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == me || !p.ProcessName.StartsWith("ChutPub", StringComparison.OrdinalIgnoreCase)) continue;
                    FileVersionInfo fv = p.MainModule.FileVersionInfo;
                    if (fv.ProductName != "ChutPub") continue;
                    var v = new Version(fv.FileMajorPart, fv.FileMinorPart, fv.FileBuildPart, fv.FilePrivatePart);
                    if (v < mine) list.Add(p); else sameOrNewerRunning = true;
                }
                catch { } // processus inaccessible : on l'ignore
            }
            return list;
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
