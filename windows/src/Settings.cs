// ChutPub - réglages, journal et fichier de sécurité (volumes à remettre).
// Tout est rangé dans %APPDATA%\ChutPub.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace ChutPub
{
    public static class Paths
    {
        public static string Folder
        {
            get
            {
                string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChutPub");
                try { Directory.CreateDirectory(f); } catch { }
                return f;
            }
        }
        public static string SettingsFile { get { return Path.Combine(Folder, "reglages.ini"); } }
        public static string LogFile { get { return Path.Combine(Folder, "journal.txt"); } }
        public static string PendingFile(Player p) { return Path.Combine(Folder, "a-restaurer-" + p.ToString().ToLowerInvariant() + ".txt"); }
    }

    public static class Settings
    {
        public static volatile bool Enabled = true;
        public static volatile int RampMs = 3000;
        public static bool FirstRunDone;
        public static bool AdAlerts = true;     // petite alerte en bas à droite à chaque pub coupée
        // Depuis la 1.2, ChutPub ne se lance plus tout seul avec Windows sauf si on coche la case.
        // Les versions 1.0 / 1.1 l'activaient d'office : on le désactive une seule fois à la mise à jour.
        public static bool AutoStartReviewed;

        public static void Load()
        {
            try
            {
                if (!File.Exists(Paths.SettingsFile)) return;
                foreach (string line in File.ReadAllLines(Paths.SettingsFile, Encoding.UTF8))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    string k = line.Substring(0, i).Trim(), v = line.Substring(i + 1).Trim();
                    if (k == "actif") Enabled = v != "0";
                    else if (k == "remontee_ms") { int ms; if (int.TryParse(v, out ms) && ms >= 0 && ms <= 20000) RampMs = ms; }
                    else if (k == "premier_lancement_fait") FirstRunDone = v == "1";
                    else if (k == "alerte_pub") AdAlerts = v != "0";
                    else if (k == "demarrage_revu") AutoStartReviewed = v == "1";
                }
            }
            catch (Exception e) { Log.Write("Réglages illisibles : " + e.Message); }
        }

        public static void Save()
        {
            try
            {
                File.WriteAllText(Paths.SettingsFile,
                    "actif=" + (Enabled ? "1" : "0") + "\r\n" +
                    "remontee_ms=" + RampMs + "\r\n" +
                    "premier_lancement_fait=" + (FirstRunDone ? "1" : "0") + "\r\n" +
                    "alerte_pub=" + (AdAlerts ? "1" : "0") + "\r\n" +
                    "demarrage_revu=" + (AutoStartReviewed ? "1" : "0") + "\r\n", Encoding.UTF8);
            }
            catch (Exception e) { Log.Write("Impossible d'enregistrer les réglages : " + e.Message); }
        }

        // --- Lancement automatique avec Windows (clé "Run" de l'utilisateur, pas besoin d'être admin) ---
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "ChutPub";

        public static bool AutoStart
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(RunKey, false))
                        return k != null && k.GetValue(RunName) != null;
                }
                catch { return false; }
            }
            set
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey))
                    {
                        if (value) k.SetValue(RunName, "\"" + System.Windows.Forms.Application.ExecutablePath + "\" --demarrage");
                        else if (k.GetValue(RunName) != null) k.DeleteValue(RunName, false);
                    }
                }
                catch (Exception e) { Log.Write("Lancement automatique impossible à régler : " + e.Message); }
            }
        }

        /// <summary>Si l'exe a été déplacé, on met à jour le chemin du lancement automatique.</summary>
        public static void RefreshAutoStartPath()
        {
            if (AutoStart) AutoStart = true;
        }

        // --- Fichier de sécurité : volumes à remettre si ChutPub s'arrête pendant une pub ---
        public static Dictionary<string, float> LoadPending(Player p)
        {
            var d = new Dictionary<string, float>();
            try
            {
                string f = Paths.PendingFile(p);
                if (!File.Exists(f)) return d;
                foreach (string line in File.ReadAllLines(f, Encoding.UTF8))
                {
                    int i = line.LastIndexOf('\t');
                    if (i <= 0) continue;
                    float v;
                    if (float.TryParse(line.Substring(i + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 0f && v <= 1f)
                        d[line.Substring(0, i)] = v;
                }
            }
            catch (Exception e) { Log.Write("Fichier de sécurité illisible : " + e.Message); }
            return d;
        }

        public static void SavePending(Player p, Dictionary<string, float> d)
        {
            try
            {
                string f = Paths.PendingFile(p);
                if (d.Count == 0) { if (File.Exists(f)) File.Delete(f); return; }
                var sb = new StringBuilder();
                foreach (var kv in d) sb.Append(kv.Key.Replace("\t", " ")).Append('\t').Append(kv.Value.ToString("R", CultureInfo.InvariantCulture)).Append("\r\n");
                string tmp = f + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), Encoding.UTF8);
                if (File.Exists(f)) File.Delete(f);
                File.Move(tmp, f);
            }
            catch (Exception e) { Log.Write("Fichier de sécurité non enregistré : " + e.Message); }
        }
    }

    public static class Log
    {
        static readonly object gate = new object();
        static readonly LinkedList<string> recent = new LinkedList<string>();

        public static void Write(string msg)
        {
            string line = DateTime.Now.ToString("dd/MM HH:mm:ss", CultureInfo.InvariantCulture) + "  " + msg;
            lock (gate)
            {
                recent.AddLast(line);
                while (recent.Count > 300) recent.RemoveFirst();
                try
                {
                    var fi = new FileInfo(Paths.LogFile);
                    if (fi.Exists && fi.Length > 512 * 1024)
                    {
                        string old = Paths.LogFile + ".ancien";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(Paths.LogFile, old);
                    }
                    File.AppendAllText(Paths.LogFile, line + "\r\n", Encoding.UTF8);
                }
                catch { }
            }
        }

        public static string Recent()
        {
            lock (gate)
            {
                var sb = new StringBuilder();
                foreach (string l in recent) sb.Append(l).Append("\r\n");
                return sb.ToString();
            }
        }
    }
}
