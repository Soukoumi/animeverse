// Animeverse pour Windows : vraie appli avec sa fenêtre (moteur Edge WebView2 intégré à Windows),
// une icône à côté de l'horloge et des notifications Windows, même fenêtre fermée.
// Un seul fichier Animeverse.exe : au premier lancement il s'installe dans %LOCALAPPDATA%\Programs\Animeverse
// (raccourcis menu Démarrer et Bureau, lancement avec Windows). L'interface est embarquée dans l'exe.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Animeverse")]
[assembly: AssemblyProduct("Animeverse")]
[assembly: AssemblyCompany("Saucissonuwu")]
[assembly: AssemblyCopyright("Saucissonuwu - https://soukoumi.github.io/animeverse/")]
[assembly: AssemblyDescription("Anime et manga : sorties, planning, favoris et notifications")]
[assembly: AssemblyVersion("1.13.0.0")]
[assembly: AssemblyFileVersion("1.13.0.0")]

namespace Animeverse
{
    static class Program
    {
        public const string Version = "1.13.0";
        public static string Test = Environment.GetEnvironmentVariable("ANIMEVERSE_TEST") ?? "";
        public static string InstallDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Animeverse");
        public static string DataDir, BinDir, UiDir;
        public static string Sfx { get { return Test != "" ? "-test" : ""; } }

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            DataDir = Test != "" ? Path.Combine(Test, "data") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Animeverse");
            string exe = Application.ExecutablePath;
            bool installed = Test != "" || string.Equals(Path.GetDirectoryName(exe).TrimEnd('\\'), InstallDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            if (Array.IndexOf(args, "--uninstall") >= 0) { QuitRunning(); Uninstall(); return; }
            if (!installed) { Install(exe); return; }

            bool created;
            using (Mutex mx = new Mutex(true, "Animeverse-app-1" + Program.Sfx, out created))
            {
                if (!created) { Signal(); return; }
                BinDir = Path.Combine(Test != "" ? Test : InstallDir, "bin");
                UiDir = Path.Combine(BinDir, "ui");
                Extract();
                AppDomain.CurrentDomain.AssemblyResolve += delegate(object s, ResolveEventArgs e)
                {
                    string f = Path.Combine(BinDir, new AssemblyName(e.Name).Name + ".dll");
                    return File.Exists(f) ? Assembly.LoadFrom(f) : null;
                };
                Run(Array.IndexOf(args, "--hidden") >= 0);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Run(bool hidden) { Application.Run(new AppCtx(hidden)); }

        // ferme l'appli déjà lancée (mise à jour, désinstallation)
        public static void QuitRunning()
        {
            try { using (EventWaitHandle ev = EventWaitHandle.OpenExisting("Animeverse-quit-1" + Program.Sfx)) { ev.Set(); Thread.Sleep(2000); } } catch { }
        }

        // une 2e ouverture (raccourci) : réveille la fenêtre de l'appli déjà lancée
        static void Signal()
        {
            try { using (EventWaitHandle ev = EventWaitHandle.OpenExisting("Animeverse-show-1" + Program.Sfx)) ev.Set(); } catch { }
        }

        // fichiers embarqués (moteur WebView2 + interface) copiés dans bin\ à chaque nouvelle version
        static void Extract()
        {
            string vf = Path.Combine(BinDir, "version.txt");
            if (File.Exists(vf) && File.ReadAllText(vf) == Version && File.Exists(Path.Combine(UiDir, "index.html"))) return;
            Directory.CreateDirectory(UiDir);
            Assembly a = Assembly.GetExecutingAssembly();
            foreach (string r in a.GetManifestResourceNames())
            {
                if (!r.StartsWith("av/")) continue;
                string rel = r.Substring(3).Replace('/', '\\');
                string dst = Path.Combine(BinDir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                using (Stream s = a.GetManifestResourceStream(r)) using (FileStream f = File.Create(dst)) s.CopyTo(f);
            }
            File.WriteAllText(Path.Combine(BinDir, "ui-version.txt"), Version); // interface embarquée
            File.WriteAllText(vf, Version);
        }

        // installation : copie l'exe, crée les raccourcis, lancement avec Windows, puis ouvre l'appli
        static void Install(string exe)
        {
            try
            {
                Directory.CreateDirectory(InstallDir);
                // l'ancien petit programme « Animeverse-Windows » est remplacé par cette appli : on le ferme
                foreach (Process old in Process.GetProcessesByName("Animeverse-Windows")) { try { old.Kill(); old.WaitForExit(3000); } catch { } }
                string dst = Path.Combine(InstallDir, "Animeverse.exe");
                for (int i = 0; ; i++)
                {
                    try { File.Copy(exe, dst, true); break; }
                    catch (IOException)
                    {
                        if (i == 0) { QuitRunning(); continue; }
                        if (MessageBox.Show("Animeverse est déjà ouvert. Ferme-le (clic droit sur l'icône fleur à côté de l'horloge → Quitter), puis clique sur Réessayer.",
                            "Mise à jour d'Animeverse", MessageBoxButtons.RetryCancel, MessageBoxIcon.Information) != DialogResult.Retry) return;
                    }
                }
                try { Directory.Delete(Path.Combine(InstallDir, "bin"), true); } catch { }
                Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Animeverse.lnk"), dst);
                Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Animeverse.lnk"), dst);
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                    k.SetValue("Animeverse", "\"" + dst + "\" --hidden");
                // désinstallation propre depuis « Applications installées » de Windows
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Animeverse"))
                {
                    k.SetValue("DisplayName", "Animeverse");
                    k.SetValue("DisplayVersion", Version);
                    k.SetValue("Publisher", "Animeverse");
                    k.SetValue("DisplayIcon", dst);
                    k.SetValue("InstallLocation", InstallDir);
                    k.SetValue("UninstallString", "\"" + dst + "\" --uninstall");
                    k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1);
                }
                Process.Start(dst);
            }
            catch (Exception e)
            {
                MessageBox.Show("Installation impossible : " + e.Message, "Animeverse", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        public static void Uninstall()
        {
            if (MessageBox.Show("Désinstaller Animeverse ? Tes favoris de l'appli seront supprimés (pense à les exporter avant).", "Animeverse",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)) if (k != null) k.DeleteValue("Animeverse", false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Animeverse", false); } catch { }
            try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Animeverse.lnk")); } catch { }
            try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Animeverse.lnk")); } catch { }
            try { Directory.Delete(DataDir, true); } catch { }
            // l'exe ne peut pas s'effacer lui-même pendant qu'il tourne : effacé juste après
            Process.Start(new ProcessStartInfo("cmd.exe", "/c timeout /t 2 >nul & rmdir /s /q \"" + InstallDir + "\"") { WindowStyle = ProcessWindowStyle.Hidden, CreateNoWindow = true });
            MessageBox.Show("Animeverse est désinstallé.", "Animeverse");
        }

        static void Shortcut(string lnk, string target)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object sh = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
                Type st = sc.GetType();
                st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
                st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(target) });
                st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { "Animeverse : anime et manga" });
                st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
            }
            catch { }
        }
    }

    class Ev { public int id; public int ep; public long at; public string t; }

    class AppCtx : ApplicationContext
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        readonly NotifyIcon tray;
        readonly SynchronizationContext ui;
        readonly JavaScriptSerializer js = new JavaScriptSerializer();
        readonly object lk = new object();
        MainForm form;
        string syncJson = "{}";
        List<Ev> events = new List<Ev>();
        Dictionary<string, long> done = new Dictionary<string, long>();
        Dictionary<string, object> settings = new Dictionary<string, object>();
        string clickHash = "";
        DateTime lastRefresh = DateTime.MinValue;
        bool refreshing;
        ToolStripMenuItem nextItem, autoItem;
        public static AppCtx Me;

        public AppCtx(bool hidden)
        {
            Me = this;
            ui = new WindowsFormsSynchronizationContext();
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            js.MaxJsonLength = 20 * 1024 * 1024;
            Directory.CreateDirectory(Program.DataDir);
            Load();

            tray = new NotifyIcon();
            tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            tray.Text = "Animeverse";
            tray.Visible = true;
            tray.BalloonTipClicked += delegate { ShowWin(clickHash); };
            tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowWin(""); };
            ContextMenuStrip m = new ContextMenuStrip();
            ToolStripItem open = m.Items.Add("Ouvrir Animeverse", null, delegate { ShowWin(""); });
            open.Font = new Font(m.Font, FontStyle.Bold);
            nextItem = new ToolStripMenuItem("Aucun épisode prévu");
            nextItem.Click += delegate { Ev n = Next(); if (n != null) ShowWin("#/anime/" + n.id); };
            m.Items.Add(nextItem);
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Vérifier maintenant", null, delegate { Refresh(true); });
            m.Items.Add("Tester une notification", null, delegate { TestNotif(); });
            autoItem = new ToolStripMenuItem("Lancer au démarrage de Windows", null, delegate { SetAuto(!IsAuto()); });
            m.Items.Add(autoItem);
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Quitter", null, delegate { Quit(); });
            ToolStripItem chk = m.Items[3], tst = m.Items[4], quit = m.Items[m.Items.Count - 1];
            m.Opening += delegate
            {
                open.Text = L("Ouvrir Animeverse", "Open Animeverse", "Apri Animeverse");
                chk.Text = L("Vérifier maintenant", "Check now", "Controlla ora");
                tst.Text = L("Tester une notification", "Test a notification", "Prova una notifica");
                autoItem.Text = L("Lancer au démarrage de Windows", "Start with Windows", "Avvia con Windows");
                quit.Text = L("Quitter", "Quit", "Esci");
                autoItem.Checked = IsAuto(); UpdateNext();
            };
            tray.ContextMenuStrip = m;

            // une 2e ouverture de l'appli réveille cette fenêtre
            EventWaitHandle showEv = new EventWaitHandle(false, EventResetMode.AutoReset, "Animeverse-show-1" + Program.Sfx);
            Thread w = new Thread(delegate() { while (true) { showEv.WaitOne(); ui.Post(delegate { ShowWin(""); }, null); } });
            w.IsBackground = true; w.Start();
            EventWaitHandle quitEv = new EventWaitHandle(false, EventResetMode.AutoReset, "Animeverse-quit-1" + Program.Sfx);
            Thread q = new Thread(delegate() { quitEv.WaitOne(); ui.Post(delegate { Quit(); }, null); });
            q.IsBackground = true; q.Start();

            System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer();
            tick.Interval = 30000;
            tick.Tick += delegate { Check(); if ((DateTime.Now - lastRefresh).TotalMinutes > 60) Refresh(false); };
            tick.Start();
            Check();
            Refresh(false);
            // pendant que l'appli reste à côté de l'horloge : mises à jour cherchées toutes les 30 min, seulement fenêtre fermée
            System.Windows.Forms.Timer up = new System.Windows.Forms.Timer();
            up.Interval = 30 * 60 * 1000;
            up.Tick += async delegate
            {
                if (!ready || (form != null && !form.IsDisposed && form.Visible)) return;
                bool did = await System.Threading.Tasks.Task.Run(() => UiUpdate.Run(delegate { }));
                if (did && form != null && !form.IsDisposed && !form.Visible) form.ReloadUi();
            };
            up.Start();

            if (hidden) OpenHidden(); else OpenSplash();
        }
        bool ready; string want;
        // à l'ouverture : petite fenêtre de chargement, mise à jour automatique, puis l'appli
        async void OpenSplash()
        {
            Splash sp = new Splash(L("Recherche de mises à jour…", "Checking for updates…", "Ricerca aggiornamenti…")); sp.Show();
            DateTime t0 = DateTime.UtcNow;
            await System.Threading.Tasks.Task.Run(() => UiUpdate.Run(delegate(string v) { ui.Post(delegate { if (!sp.IsDisposed) sp.Say(L("Mise à jour ", "Updating to ", "Aggiornamento ") + v + "…"); }, null); }));
            sp.Say(L("Ouverture…", "Opening…", "Apertura…"));
            int left = 1300 - (int)(DateTime.UtcNow - t0).TotalMilliseconds;
            if (left > 0) await System.Threading.Tasks.Task.Delay(left);
            ready = true; ShowWin(want ?? "");
            sp.Close();
        }
        // au démarrage de Windows : pareil, mais sans rien afficher
        async void OpenHidden()
        {
            await System.Threading.Tasks.Task.Delay(10000);
            await System.Threading.Tasks.Task.Run(() => UiUpdate.Run(delegate { }));
            ready = true;
            if (want != null) { ShowWin(want); return; }
            if (settings.ContainsKey("social"))
            {
                // démarré avec Windows et connecté : on charge la page en cachette pour être prévenu des demandes d'amis
                System.Windows.Forms.Timer bg = new System.Windows.Forms.Timer();
                bg.Interval = 8000;
                bg.Tick += delegate { bg.Stop(); bg.Dispose(); StartBackground(); };
                bg.Start();
            }
        }
        void StartBackground()
        {
            if (form != null && !form.IsDisposed) return;
            form = new MainForm(this, "");
            form.Background = true;
            form.WindowState = FormWindowState.Normal;
            form.Opacity = 0;
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-32000, -32000);
            form.Show(); form.Hide();
        }
        public bool GetFlag(string k) { lock (lk) { return settings.ContainsKey(k) && settings[k] is bool && (bool)settings[k]; } }
        public void SetFlag(string k, bool on) { lock (lk) { settings[k] = on; } SaveAll(); }
        public void SetSocial(bool on)
        {
            lock (lk) { if (on) settings["social"] = true; else settings.Remove("social"); }
            SaveAll();
        }

        // ---------- fenêtre (créée seulement quand on l'ouvre : au démarrage de Windows, seule l'icône tourne)
        public void ShowWin(string hash)
        {
            if (!ready) { want = hash; return; } // mise à jour en cours : s'ouvre juste après
            if (form == null || form.IsDisposed) { form = new MainForm(this, hash); form.Show(); }
            else
            {
                form.ShowForReal();
                if (hash != "") form.Go(hash);
                form.Show();
                if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
                form.Activate();
            }
        }
        public void FormClosedToTray()
        {
            if (!settings.ContainsKey("toldTray"))
            {
                settings["toldTray"] = true; SaveAll();
                Notify("Animeverse reste ouvert", "Je suis à côté de l'horloge pour te prévenir des sorties. Clic droit sur l'icône pour quitter.", "#/appli");
            }
        }
        public void Quit() { tray.Visible = false; if (form != null) form.ReallyClose(); ExitThread(); Environment.Exit(0); }

        // ---------- données
        string P(string f) { return Path.Combine(Program.DataDir, f); }
        void Load()
        {
            try { if (File.Exists(P("sync.json"))) syncJson = File.ReadAllText(P("sync.json"), Encoding.UTF8); } catch { }
            try { if (File.Exists(P("events.json"))) events = js.Deserialize<List<Ev>>(File.ReadAllText(P("events.json"), Encoding.UTF8)) ?? new List<Ev>(); } catch { }
            try { if (File.Exists(P("done.json"))) done = js.Deserialize<Dictionary<string, long>>(File.ReadAllText(P("done.json"), Encoding.UTF8)) ?? new Dictionary<string, long>(); } catch { }
            try { if (File.Exists(P("settings.json"))) settings = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(P("settings.json"), Encoding.UTF8)) ?? new Dictionary<string, object>(); } catch { }
        }
        void SaveAll()
        {
            lock (lk)
            {
                try
                {
                    File.WriteAllText(P("sync.json"), syncJson, Encoding.UTF8);
                    File.WriteAllText(P("events.json"), js.Serialize(events), Encoding.UTF8);
                    File.WriteAllText(P("done.json"), js.Serialize(done), Encoding.UTF8);
                    File.WriteAllText(P("settings.json"), js.Serialize(settings), Encoding.UTF8);
                }
                catch { }
            }
        }
        // langue choisie dans l'appli (fr, en, it) pour les notifications et le menu
        public string L(string fr, string en, string it)
        {
            string lg = "fr";
            try { lock (lk) { Dictionary<string, object> d = js.Deserialize<Dictionary<string, object>>(syncJson); if (d != null && d.ContainsKey("lang") && d["lang"] != null) lg = d["lang"].ToString(); } } catch { }
            return lg == "en" ? en : lg == "it" ? it : fr;
        }
        static long Now() { return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds; }

        public bool IsAuto()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) { return k != null && k.GetValue("Animeverse") != null; }
        }
        public void SetAuto(bool on)
        {
            if (Program.Test != "") return;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) k.SetValue("Animeverse", "\"" + Application.ExecutablePath + "\" --hidden");
                    else k.DeleteValue("Animeverse", false);
                }
            }
            catch { }
        }

        // ---------- notifications Windows
        public void Notify(string title, string text, string hash)
        {
            ui.Post(delegate
            {
                clickHash = hash;
                tray.BalloonTipTitle = title;
                tray.BalloonTipText = text;
                tray.BalloonTipIcon = ToolTipIcon.None;
                tray.ShowBalloonTip(10000);
            }, null);
        }
        public void TestNotif() { Notify("Animeverse", L("Les notifications marchent ! Tu seras prévenu à chaque sortie d'épisode.", "Notifications work! You'll be notified whenever an episode comes out.", "Le notifiche funzionano! Sarai avvisato a ogni uscita di un episodio."), "#/appli"); }

        public void Check()
        {
            long now = Now();
            List<Ev> hit = new List<Ev>();
            lock (lk)
            {
                foreach (Ev e in events)
                {
                    string key = e.id + ":" + e.ep;
                    if (e.at <= now && !done.ContainsKey(key)) { done[key] = e.at; if (now - e.at < 12 * 3600) hit.Add(e); }
                }
                events.RemoveAll(e => e.at < now - 2 * 86400);
                List<string> old = new List<string>();
                foreach (KeyValuePair<string, long> kv in done) if (kv.Value < now - 30 * 86400) old.Add(kv.Key);
                foreach (string k in old) done.Remove(k);
            }
            if (hit.Count == 0) return;
            SaveAll();
            if (hit.Count == 1) Notify(hit[0].t, string.Format(L("L'épisode {0} vient d'être diffusé au Japon.", "Episode {0} just aired in Japan.", "L'episodio {0} è appena andato in onda in Giappone."), hit[0].ep), "#/anime/" + hit[0].id);
            else
            {
                StringBuilder sb = new StringBuilder();
                foreach (Ev e in hit) sb.Append("• " + e.t + " — " + L("ép.", "ep.", "ep.") + " " + e.ep + "\n");
                Notify(string.Format(L("{0} nouveaux épisodes diffusés au Japon", "{0} new episodes aired in Japan", "{0} nuovi episodi trasmessi in Giappone"), hit.Count), sb.ToString().Trim(), "#/planning?f=1");
            }
            UpdateNext();
        }
        // pour l'essai automatique : un épisode « tout juste sorti »
        public bool SimulateAired()
        {
            lock (lk) { events.Add(new Ev { id = 113415, ep = 99, at = Now() - 30, t = "JUJUTSU KAISEN (test)" }); }
            Check();
            lock (lk) { return done.ContainsKey("113415:99"); }
        }

        Ev Next()
        {
            Ev n = null; long now = Now();
            lock (lk) { foreach (Ev e in events) if (e.at > now && (n == null || e.at < n.at)) n = e; }
            return n;
        }
        public int Upcoming() { long now = Now(); lock (lk) { return events.FindAll(e => e.at > now).Count; } }
        void UpdateNext()
        {
            Ev n = Next();
            string when = n == null ? "" : DateTimeOffset.FromUnixTimeSeconds(n.at).LocalDateTime.ToString("ddd d MMM HH:mm", new System.Globalization.CultureInfo(L("fr-FR", "en-GB", "it-IT")));
            ui.Post(delegate
            {
                nextItem.Text = n == null ? L("Aucun épisode prévu pour tes favoris", "No upcoming episode for your favorites", "Nessun episodio previsto per i preferiti") : L("Prochain : ", "Next: ", "Prossimo: ") + Cut(n.t, 28) + " " + L("ép.", "ep.", "ep.") + " " + n.ep + " — " + when;
                nextItem.Enabled = n != null;
                tray.Text = Cut(n == null ? "Animeverse" : "Animeverse — prochain : " + n.t + " ép. " + n.ep, 63);
            }, null);
        }
        static string Cut(string s, int n) { return s.Length > n ? s.Substring(0, n - 1) + "…" : s; }

        public void SetSync(string json)
        {
            js.Deserialize<Dictionary<string, object>>(json);
            lock (lk) { syncJson = json; }
            SaveAll();
            Refresh(false);
        }

        // ---------- AniList : dates des prochains épisodes des favoris et rappels
        public void Refresh(bool manual)
        {
            if (refreshing) return;
            refreshing = true;
            lastRefresh = DateTime.Now;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Dictionary<string, object> s;
                    lock (lk) { s = js.Deserialize<Dictionary<string, object>>(syncJson) ?? new Dictionary<string, object>(); }
                    bool nf = !s.ContainsKey("nf") || !(s["nf"] is bool) || (bool)s["nf"];
                    Dictionary<int, string> follow = new Dictionary<int, string>();
                    List<Dictionary<string, object>> single = new List<Dictionary<string, object>>();
                    if (nf && s.ContainsKey("favs") && s["favs"] is System.Collections.ArrayList)
                        foreach (object o in (System.Collections.ArrayList)s["favs"]) { Dictionary<string, object> f = o as Dictionary<string, object>; if (f != null && f.ContainsKey("id")) follow[Convert.ToInt32(f["id"])] = Str(f, "t"); }
                    if (s.ContainsKey("raps") && s["raps"] is System.Collections.ArrayList)
                        foreach (object o in (System.Collections.ArrayList)s["raps"])
                        {
                            Dictionary<string, object> r = o as Dictionary<string, object>;
                            if (r == null || !r.ContainsKey("id")) continue;
                            if (r.ContainsKey("all") && r["all"] is bool && (bool)r["all"]) follow[Convert.ToInt32(r["id"])] = Str(r, "t");
                            else single.Add(r);
                        }
                    List<int> ids = new List<int>(follow.Keys);
                    foreach (Dictionary<string, object> r in single) { int id = Convert.ToInt32(r["id"]); if (!ids.Contains(id)) ids.Add(id); }
                    List<Ev> fresh = new List<Ev>();
                    for (int i = 0; i < ids.Count; i += 50)
                    {
                        List<int> part = ids.GetRange(i, Math.Min(50, ids.Count - i));
                        string q = "query($ids:[Int]){Page(perPage:50){media(id_in:$ids){id title{romaji english} airingSchedule(notYetAired:true,perPage:50){nodes{episode airingAt}}}}}";
                        string body = js.Serialize(new Dictionary<string, object> { { "query", q }, { "variables", new Dictionary<string, object> { { "ids", part } } } });
                        Dictionary<string, object> res = js.Deserialize<Dictionary<string, object>>(Post("https://graphql.anilist.co", body));
                        System.Collections.ArrayList media = (System.Collections.ArrayList)((Dictionary<string, object>)((Dictionary<string, object>)res["data"])["Page"])["media"];
                        foreach (Dictionary<string, object> m in media)
                        {
                            int id = Convert.ToInt32(m["id"]);
                            Dictionary<string, object> ti = (Dictionary<string, object>)m["title"];
                            string t = Str(ti, "english"); if (t == "") t = Str(ti, "romaji");
                            foreach (Dictionary<string, object> nd in (System.Collections.ArrayList)((Dictionary<string, object>)m["airingSchedule"])["nodes"])
                            {
                                int ep = Convert.ToInt32(nd["episode"]); long at = Convert.ToInt64(nd["airingAt"]);
                                bool want = follow.ContainsKey(id);
                                foreach (Dictionary<string, object> r in single) if (Convert.ToInt32(r["id"]) == id && r.ContainsKey("ep") && r["ep"] != null && Convert.ToInt32(r["ep"]) == ep) want = true;
                                if (want && !fresh.Exists(x => x.id == id && x.ep == ep)) fresh.Add(new Ev { id = id, ep = ep, at = at, t = t });
                            }
                        }
                        Thread.Sleep(800);
                    }
                    long now = Now();
                    lock (lk)
                    {
                        foreach (Ev e in events)
                            if (e.at <= now && !done.ContainsKey(e.id + ":" + e.ep) && !fresh.Exists(x => x.id == e.id && x.ep == e.ep)
                                && (follow.ContainsKey(e.id) || single.Exists(r => Convert.ToInt32(r["id"]) == e.id))) fresh.Add(e);
                        events = fresh;
                    }
                    SaveAll();
                    UpdateNext();
                    if (manual) Notify("Animeverse", fresh.Count == 0 ? "Aucun épisode à venir pour tes favoris et rappels." : Upcoming() + " épisodes à venir surveillés.", "#/appli");
                }
                catch (Exception ex)
                {
                    if (manual) Notify("Animeverse", "Impossible de joindre AniList pour l'instant (" + ex.Message + "). Je réessaie plus tard.", "");
                }
                finally { refreshing = false; }
            });
        }
        static string Str(Dictionary<string, object> d, string k) { return d != null && d.ContainsKey(k) && d[k] != null ? d[k].ToString() : ""; }
        static string Post(string url, string body)
        {
            HttpWebRequest rq = (HttpWebRequest)WebRequest.Create(url);
            rq.Method = "POST"; rq.ContentType = "application/json"; rq.Accept = "application/json"; rq.UserAgent = "Animeverse-Windows/" + Program.Version; rq.Timeout = 30000;
            byte[] b = Encoding.UTF8.GetBytes(body);
            using (Stream st = rq.GetRequestStream()) st.Write(b, 0, b.Length);
            using (WebResponse rs = rq.GetResponse())
            using (StreamReader rd = new StreamReader(rs.GetResponseStream(), Encoding.UTF8)) return rd.ReadToEnd();
        }
    }
}
