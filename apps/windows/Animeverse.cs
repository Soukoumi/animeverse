// Animeverse pour Windows : vit à côté de l'horloge et prévient des sorties d'épisodes, même site fermé.
// Les favoris et rappels arrivent du site (bouton « Connecter l'appli Windows ») via http://127.0.0.1:47615.
// Compilé avec le compilateur C# fourni avec Windows (voir build.cmd), sans aucune dépendance.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("Animeverse")]
[assembly: System.Reflection.AssemblyProduct("Animeverse")]
[assembly: System.Reflection.AssemblyDescription("Notifications des sorties d'épisodes de tes anime favoris")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.0.0")]

namespace Animeverse
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool created;
            using (Mutex mx = new Mutex(true, "Animeverse-notifications-1", out created))
            {
                if (!created) { App.OpenUrl(App.Site + "#/appli"); return; }
                Application.EnableVisualStyles();
                Application.Run(new App(args));
            }
        }
    }

    class Ev { public int id; public int ep; public long at; public string t; }

    class App : ApplicationContext
    {
        public const string Site = "https://soukoumi.github.io/animeverse/";
        public const int Port = 47615;
        static readonly string[] Origins = { "https://soukoumi.github.io", "http://localhost:8010", "http://127.0.0.1:8010" };
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        readonly NotifyIcon tray;
        readonly System.Windows.Forms.Timer tick;
        readonly SynchronizationContext ui;
        readonly JavaScriptSerializer js = new JavaScriptSerializer();
        readonly string dir;
        readonly object lk = new object();
        string syncJson = "{}";
        List<Ev> events = new List<Ev>();
        Dictionary<string, long> done = new Dictionary<string, long>();
        string clickUrl = Site;
        DateTime lastRefresh = DateTime.MinValue;
        bool refreshing;
        ToolStripMenuItem nextItem, autoItem;

        public App(string[] args)
        {
            ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
            js.MaxJsonLength = 20 * 1024 * 1024;
            dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Animeverse");
            bool first = !Directory.Exists(dir);
            Directory.CreateDirectory(dir);
            Load();

            tray = new NotifyIcon();
            tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            tray.Text = "Animeverse";
            tray.Visible = true;
            tray.BalloonTipClicked += delegate { OpenUrl(clickUrl); };
            tray.DoubleClick += delegate { OpenUrl(Site); };
            ContextMenuStrip m = new ContextMenuStrip();
            m.Items.Add("Ouvrir Animeverse", null, delegate { OpenUrl(Site); }).Font = new Font(m.Font, FontStyle.Bold);
            m.Items.Add("Mes rappels et réglages", null, delegate { OpenUrl(Site + "#/appli"); });
            m.Items.Add(new ToolStripSeparator());
            nextItem = new ToolStripMenuItem("Aucun épisode prévu") { Enabled = false };
            m.Items.Add(nextItem);
            m.Items.Add("Vérifier maintenant", null, delegate { Refresh(true); });
            m.Items.Add("Tester une notification", null, delegate { Show("Animeverse", "Les notifications marchent ! Tu seras prévenu à chaque sortie d'épisode.", Site + "#/appli"); });
            autoItem = new ToolStripMenuItem("Lancer au démarrage de Windows", null, delegate { SetAuto(!IsAuto()); autoItem.Checked = IsAuto(); });
            m.Items.Add(autoItem);
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Quitter", null, delegate { tray.Visible = false; ExitThread(); });
            m.Opening += delegate { autoItem.Checked = IsAuto(); UpdateNext(); };
            tray.ContextMenuStrip = m;

            bool test = Array.IndexOf(args, "--test") >= 0; // essai : pas de démarrage auto, pas de navigateur
            if (first && !test) SetAuto(true);
            Thread th = new Thread(Serve);
            th.IsBackground = true;
            th.Start();

            tick = new System.Windows.Forms.Timer();
            tick.Interval = 30000;
            tick.Tick += delegate { Check(); if ((DateTime.Now - lastRefresh).TotalMinutes > 60) Refresh(false); };
            tick.Start();
            Check();
            Refresh(false);

            bool quiet = Array.IndexOf(args, "--tray") >= 0;
            if (test) { }
            else if (first) OpenUrl(Site + "#/appli?pc=1");
            else if (!quiet) Show("Animeverse est lancé", "Je surveille les sorties de tes favoris, ici à côté de l'horloge.", Site + "#/appli");
        }

        // ---------- état sauvegardé dans %APPDATA%\Animeverse
        string P(string f) { return Path.Combine(dir, f); }
        void Load()
        {
            try { if (File.Exists(P("sync.json"))) syncJson = File.ReadAllText(P("sync.json"), Encoding.UTF8); } catch { }
            try { if (File.Exists(P("events.json"))) events = js.Deserialize<List<Ev>>(File.ReadAllText(P("events.json"), Encoding.UTF8)) ?? new List<Ev>(); } catch { }
            try { if (File.Exists(P("done.json"))) done = js.Deserialize<Dictionary<string, long>>(File.ReadAllText(P("done.json"), Encoding.UTF8)) ?? new Dictionary<string, long>(); } catch { }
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
                }
                catch { }
            }
        }
        static long Now() { return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds; }

        // ---------- démarrage avec Windows (clé « Run » de l'utilisateur, désactivable dans le menu)
        bool IsAuto()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) { return k != null && k.GetValue("Animeverse") != null; }
        }
        void SetAuto(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (on) k.SetValue("Animeverse", "\"" + Application.ExecutablePath + "\" --tray");
                    else k.DeleteValue("Animeverse", false);
                }
            }
            catch { }
        }

        public static void OpenUrl(string u)
        {
            try { Process.Start(new ProcessStartInfo(u) { UseShellExecute = true }); } catch { }
        }

        void Show(string title, string text, string url)
        {
            ui.Post(delegate
            {
                clickUrl = url;
                tray.BalloonTipTitle = title;
                tray.BalloonTipText = text;
                tray.BalloonTipIcon = ToolTipIcon.None;
                tray.ShowBalloonTip(10000);
            }, null);
        }

        // ---------- épisodes sortis : une notification (regroupée s'il y en a plusieurs)
        void Check()
        {
            long now = Now();
            List<Ev> hit = new List<Ev>();
            lock (lk)
            {
                foreach (Ev e in events)
                {
                    string key = e.id + ":" + e.ep;
                    if (e.at <= now && !done.ContainsKey(key))
                    {
                        done[key] = e.at;
                        if (now - e.at < 12 * 3600) hit.Add(e); // PC éteint plus de 12 h : on ne ressort pas les vieux épisodes
                    }
                }
                events.RemoveAll(e => e.at < now - 2 * 86400);
                List<string> old = new List<string>();
                foreach (KeyValuePair<string, long> kv in done) if (kv.Value < now - 30 * 86400) old.Add(kv.Key);
                foreach (string k in old) done.Remove(k);
            }
            if (hit.Count == 0) return;
            SaveAll();
            if (hit.Count == 1)
                Show(hit[0].t, "L'épisode " + hit[0].ep + " vient d'être diffusé au Japon.", Site + "#/anime/" + hit[0].id);
            else
            {
                StringBuilder sb = new StringBuilder();
                foreach (Ev e in hit) sb.Append("• " + e.t + " — ép. " + e.ep + "\n");
                Show(hit.Count + " nouveaux épisodes diffusés au Japon", sb.ToString().Trim(), Site + "#/planning?f=1");
            }
            UpdateNext();
        }

        void UpdateNext()
        {
            Ev n = null;
            long now = Now();
            lock (lk) { foreach (Ev e in events) if (e.at > now && (n == null || e.at < n.at)) n = e; }
            string txt = n == null ? "Aucun épisode prévu pour tes favoris" : "Prochain : " + Cut(n.t, 28) + " ép. " + n.ep + " — " + DateTimeOffset.FromUnixTimeSeconds(n.at).LocalDateTime.ToString("ddd d MMM HH:mm", new System.Globalization.CultureInfo("fr-FR"));
            ui.Post(delegate { nextItem.Text = txt; tray.Text = Cut(n == null ? "Animeverse" : "Animeverse — prochain : " + n.t + " ép. " + n.ep, 63); }, null);
        }
        static string Cut(string s, int n) { return s.Length > n ? s.Substring(0, n - 1) + "…" : s; }

        // ---------- AniList : dates des prochains épisodes des favoris et rappels
        void Refresh(bool manual)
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
                    Dictionary<int, string> follow = new Dictionary<int, string>();   // tous les épisodes
                    List<Dictionary<string, object>> single = new List<Dictionary<string, object>>(); // un épisode précis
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
                                if (want) fresh.Add(new Ev { id = id, ep = ep, at = at, t = t });
                            }
                        }
                        Thread.Sleep(800);
                    }
                    long now = Now();
                    lock (lk)
                    {
                        // on garde les épisodes tout juste sortis pas encore notifiés (AniList ne les liste plus)
                        foreach (Ev e in events)
                            if (e.at <= now && !done.ContainsKey(e.id + ":" + e.ep) && !fresh.Exists(x => x.id == e.id && x.ep == e.ep)
                                && (follow.ContainsKey(e.id) || single.Exists(r => Convert.ToInt32(r["id"]) == e.id))) fresh.Add(e);
                        events = fresh;
                    }
                    SaveAll();
                    UpdateNext();
                    if (manual) Show("Animeverse", fresh.Count == 0 ? "Aucun épisode à venir pour tes favoris et rappels." : fresh.FindAll(e => e.at > now).Count + " épisodes à venir surveillés.", Site + "#/appli");
                }
                catch (Exception ex)
                {
                    if (manual) Show("Animeverse", "Impossible de joindre AniList pour l'instant (" + ex.Message + "). Je réessaie plus tard.", Site);
                }
                finally { refreshing = false; }
            });
        }
        static string Str(Dictionary<string, object> d, string k) { return d != null && d.ContainsKey(k) && d[k] != null ? d[k].ToString() : ""; }
        static string Post(string url, string body)
        {
            HttpWebRequest rq = (HttpWebRequest)WebRequest.Create(url);
            rq.Method = "POST"; rq.ContentType = "application/json"; rq.Accept = "application/json"; rq.UserAgent = "Animeverse-Windows/1.0"; rq.Timeout = 30000;
            byte[] b = Encoding.UTF8.GetBytes(body);
            using (Stream st = rq.GetRequestStream()) st.Write(b, 0, b.Length);
            using (WebResponse rs = rq.GetResponse())
            using (StreamReader rd = new StreamReader(rs.GetResponseStream(), Encoding.UTF8)) return rd.ReadToEnd();
        }

        // ---------- mini serveur local : le site envoie ici les favoris et rappels (seulement depuis Animeverse)
        void Serve()
        {
            TcpListener l;
            try { l = new TcpListener(IPAddress.Loopback, Port); l.Start(); }
            catch { Show("Animeverse", "Une autre copie d'Animeverse tourne déjà.", Site); return; }
            while (true)
            {
                try
                {
                    TcpClient c = l.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(delegate { try { Handle(c); } catch { } finally { c.Close(); } });
                }
                catch { Thread.Sleep(1000); }
            }
        }
        void Handle(TcpClient c)
        {
            c.ReceiveTimeout = 5000;
            NetworkStream ns = c.GetStream();
            MemoryStream buf = new MemoryStream();
            byte[] tmp = new byte[8192];
            int hdrEnd = -1, len = 0;
            while (hdrEnd < 0)
            {
                int n = ns.Read(tmp, 0, tmp.Length); if (n <= 0) return;
                buf.Write(tmp, 0, n);
                if (buf.Length > 64 * 1024) return;
                hdrEnd = IndexOf(buf.ToArray(), "\r\n\r\n");
            }
            byte[] all = buf.ToArray();
            string head = Encoding.ASCII.GetString(all, 0, hdrEnd);
            string[] lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
            string[] rl = lines[0].Split(' ');
            if (rl.Length < 2) return;
            string method = rl[0], path = rl[1], origin = "";
            foreach (string h in lines)
            {
                int i = h.IndexOf(':'); if (i < 0) continue;
                string k = h.Substring(0, i).Trim().ToLowerInvariant(), v = h.Substring(i + 1).Trim();
                if (k == "content-length") int.TryParse(v, out len);
                if (k == "origin") origin = v;
            }
            if (len > 2 * 1024 * 1024) return;
            MemoryStream body = new MemoryStream();
            body.Write(all, hdrEnd + 4, all.Length - hdrEnd - 4);
            while (body.Length < len) { int n = ns.Read(tmp, 0, tmp.Length); if (n <= 0) break; body.Write(tmp, 0, n); }
            bool okOrigin = Array.IndexOf(Origins, origin) >= 0;
            string status = "200 OK", resp = "{\"ok\":true}";
            if (!okOrigin) { status = "403 Forbidden"; resp = "{\"ok\":false}"; }
            else if (method == "OPTIONS") { status = "204 No Content"; resp = ""; }
            else if (method == "GET" && path.StartsWith("/ping"))
            {
                long now = Now(); int up;
                lock (lk) { up = events.FindAll(e => e.at > now).Count; }
                resp = "{\"ok\":true,\"app\":\"windows\",\"v\":1,\"upcoming\":" + up + "}";
            }
            else if (method == "POST" && path.StartsWith("/sync"))
            {
                string j = Encoding.UTF8.GetString(body.ToArray());
                try { js.Deserialize<Dictionary<string, object>>(j); lock (lk) { syncJson = j; } SaveAll(); lastRefresh = DateTime.MinValue; Refresh(false); }
                catch { status = "400 Bad Request"; resp = "{\"ok\":false}"; }
            }
            else if (method == "POST" && path.StartsWith("/test"))
                Show("Animeverse", "Les notifications marchent ! Tu seras prévenu à chaque sortie d'épisode.", Site + "#/appli");
            else { status = "404 Not Found"; resp = "{\"ok\":false}"; }
            StringBuilder sb = new StringBuilder();
            sb.Append("HTTP/1.1 " + status + "\r\n");
            if (okOrigin)
            {
                sb.Append("Access-Control-Allow-Origin: " + origin + "\r\nVary: Origin\r\n");
                sb.Append("Access-Control-Allow-Methods: GET, POST, OPTIONS\r\nAccess-Control-Allow-Headers: Content-Type\r\n");
                sb.Append("Access-Control-Allow-Private-Network: true\r\nAccess-Control-Max-Age: 600\r\n");
            }
            byte[] rb = Encoding.UTF8.GetBytes(resp);
            sb.Append("Content-Type: application/json; charset=utf-8\r\nContent-Length: " + rb.Length + "\r\nConnection: close\r\n\r\n");
            byte[] hb = Encoding.ASCII.GetBytes(sb.ToString());
            ns.Write(hb, 0, hb.Length);
            ns.Write(rb, 0, rb.Length);
        }
        static int IndexOf(byte[] a, string pat)
        {
            byte[] p = Encoding.ASCII.GetBytes(pat);
            for (int i = 0; i + p.Length <= a.Length; i++)
            {
                int j = 0; while (j < p.Length && a[i + j] == p[j]) j++;
                if (j == p.Length) return i;
            }
            return -1;
        }
    }
}
