// Fenêtre d'Animeverse : affiche l'interface embarquée (https://app.animeverse/, servie depuis bin\ui) avec WebView2.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Animeverse
{
    class MainForm : Form
    {
        const string Host = "app.animeverse";
        const string Home = "https://" + Host + "/index.html";
        readonly AppCtx ctx;
        WebView2 wv;
        readonly JavaScriptSerializer js = new JavaScriptSerializer();
        bool reallyClose;
        string startHash;

        // fonctions de l'appli données à l'interface (window.animeverseDesktop), par messages WebView2
        const string BridgeJs = @"(()=>{let n=0;const p={};
 window.chrome.webview.addEventListener('message',e=>{const d=e.data;if(d&&d.rid&&p[d.rid]){p[d.rid](d.res);delete p[d.rid]}});
 const call=(cmd,...a)=>new Promise(r=>{const rid='r'+(++n);p[rid]=r;window.chrome.webview.postMessage(JSON.stringify({rid,cmd,a}))});
 window.animeverseDesktop={sync:j=>call('sync',String(j)),status:()=>call('status'),test:()=>call('test'),autostart:o=>call('autostart',!!o),saveFile:(a,b,c)=>call('saveFile',String(a),String(b),String(c)),update:()=>call('update'),notify:(t,x,h)=>call('notify',String(t),String(x),String(h)),fullscreen:o=>o===undefined?call('fullscreen'):call('fullscreen',!!o),social:o=>call('social',!!o)};})();";

        public MainForm(AppCtx c, string hash)
        {
            ctx = c; startHash = hash ?? "";
            js.MaxJsonLength = 20 * 1024 * 1024;
            Text = "Animeverse";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            BackColor = ColorTranslator.FromHtml("#0e0f15");
            StartPosition = FormStartPosition.CenterScreen;
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Size = new Size(Math.Min(1280, wa.Width - 60), Math.Min(860, wa.Height - 60));
            MinimumSize = new Size(960, 600);
            if (Program.Test == "") WindowState = FormWindowState.Maximized; // toujours en grand
            if (Program.Test != "") { StartPosition = FormStartPosition.Manual; Location = new Point(-5000, -5000); ShowInTaskbar = false; } // essai : fenêtre hors de l'écran
            NewView();
            Load += async delegate { if (!Background && ctx.GetFlag("full")) SetFull(true); if (inited) return; inited = true; await Init(); };
            FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                if (reallyClose || e.CloseReason == CloseReason.WindowsShutDown) return;
                e.Cancel = true; Hide(); ctx.FormClosedToTray(); // fermer = l'appli reste à côté de l'horloge
            };
        }
        bool inited, full, loader;
        int crashes; DateTime crashAt;
        // zone d'affichage neuve : au départ, et chaque fois que le moteur WebView2 a raté son démarrage ou s'est arrêté
        void NewView()
        {
            WebView2 old = wv;
            wv = new WebView2();
            wv.Dock = DockStyle.Fill;
            wv.DefaultBackgroundColor = ColorTranslator.FromHtml("#0e0f15");
            Controls.Add(wv);
            if (old != null) { Controls.Remove(old); try { old.Dispose(); } catch { } }
        }
        CoreWebView2 Core { get { try { return wv.CoreWebView2; } catch { return null; } } } // null si le moteur est arrêté
        // F11 : plein écran sans bordure (par-dessus la barre des tâches), F11 ou Échap pour sortir
        public void SetFull(bool on)
        {
            if (on == full) return;
            full = on;
            SuspendLayout();
            WindowState = FormWindowState.Normal;
            FormBorderStyle = on ? FormBorderStyle.None : FormBorderStyle.Sizable;
            WindowState = FormWindowState.Maximized;
            ResumeLayout();
            ctx.SetFlag("full", on);
        }
        public bool Background; // fenêtre chargée en cachette pour surveiller les demandes d'amis
        public void ShowForReal()
        {
            if (!Background) return;
            Background = false; Opacity = 1;
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + (wa.Height - Height) / 2);
            WindowState = FormWindowState.Maximized;
            if (ctx.GetFlag("full")) SetFull(true);
        }
        public void ReallyClose() { reallyClose = true; Close(); }

        async Task Init()
        {
            for (int n = 0; ; n++)
            {
                Exception err;
                try
                {
                    if (!loader) { CoreWebView2Environment.SetLoaderDllFolderPath(Program.BinDir); loader = true; } // une seule fois par lancement
                    CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Program.DataDir, "WebView2"), null);
                    await wv.EnsureCoreWebView2Async(env);
                    break;
                }
                catch (Exception e) { err = e; }
                if (IsDisposed || reallyClose) return;
                bool missing = err is WebView2RuntimeNotFoundException;
                if (missing || n >= 7) // le moteur peut rater son démarrage de temps en temps : on réessaie avant de déranger
                {
                    if (Program.Test != "") Environment.Exit(3);
                    string t = missing ? "Il manque Microsoft Edge WebView2, le moteur d'affichage d'Animeverse. Installe « WebView2 Runtime » depuis le site de Microsoft, puis réessaie."
                        : "L'affichage d'Animeverse n'arrive pas à démarrer. Réessaie ; si ça continue, redémarre le PC.";
                    if (MessageBox.Show(this, t + "\n\n" + err.Message, "Animeverse", MessageBoxButtons.RetryCancel, MessageBoxIcon.Error) != DialogResult.Retry) { ctx.Quit(); return; }
                    n = -1;
                }
                await Task.Delay(500 + 400 * Math.Max(0, n));
                if (IsDisposed || reallyClose) return;
                NewView();
            }
            CoreWebView2 cw = wv.CoreWebView2;
            cw.SetVirtualHostNameToFolderMapping(Host, Program.UiDir, CoreWebView2HostResourceAccessKind.Allow);
            cw.Settings.AreDevToolsEnabled = Program.Test != "";
            cw.Settings.IsStatusBarEnabled = false;
            cw.Settings.AreDefaultContextMenusEnabled = Program.Test != "";
            await cw.AddScriptToExecuteOnDocumentCreatedAsync(BridgeJs);
            // liens externes (Crunchyroll, AniList, YouTube…) : dans le navigateur
            cw.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs e) { e.Handled = true; OpenExternal(e.Uri); };
            cw.NavigationStarting += delegate(object s, CoreWebView2NavigationStartingEventArgs e)
            {
                if (!e.Uri.StartsWith("https://" + Host + "/")) { e.Cancel = true; OpenExternal(e.Uri); }
            };
            cw.WebMessageReceived += OnMessage;
            cw.ProcessFailed += delegate(object s, CoreWebView2ProcessFailedEventArgs e)
            {
                CoreWebView2ProcessFailedKind k = e.ProcessFailedKind;
                if (k != CoreWebView2ProcessFailedKind.BrowserProcessExited && k != CoreWebView2ProcessFailedKind.RenderProcessExited) return; // les autres repartent tout seuls
                if ((DateTime.UtcNow - crashAt).TotalMinutes > 2) crashes = 0;
                crashAt = DateTime.UtcNow;
                if (reallyClose || ++crashes > 6) return;
                BeginInvoke(new Action(async delegate
                {
                    if (IsDisposed || reallyClose) return;
                    if (k == CoreWebView2ProcessFailedKind.RenderProcessExited) { ReloadUi(); return; }
                    NewView();
                    await Task.Delay(400);
                    if (!IsDisposed && !reallyClose) await Init();
                }));
            };
            cw.DocumentTitleChanged += delegate { Text = "Animeverse"; };
            if (Program.Test != "") cw.NavigationCompleted += async delegate { if (!testing) { testing = true; await SelfTest(); } };
            cw.Navigate(Home + "?v=" + UiUpdate.Current + startHash);
        }
        public void ReloadUi() { if (Core != null) Core.Navigate(Home + "?v=" + UiUpdate.Current); }

        public void Go(string hash)
        {
            if (Core != null) Core.ExecuteScriptAsync("location.hash=" + js.Serialize(hash));
            else startHash = hash;
        }

        static void OpenExternal(string u)
        {
            if (u != null && (u.StartsWith("https://") || u.StartsWith("http://")))
                try { Process.Start(new ProcessStartInfo(u) { UseShellExecute = true }); } catch { }
        }

        async void OnMessage(object s, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (!e.Source.StartsWith("https://" + Host + "/")) return; // seulement l'interface d'Animeverse
            Dictionary<string, object> m;
            try { m = js.Deserialize<Dictionary<string, object>>(e.TryGetWebMessageAsString()); } catch { return; }
            object res = null;
            string cmd = m.ContainsKey("cmd") ? m["cmd"] as string : "";
            object[] a = m.ContainsKey("a") && m["a"] is System.Collections.ArrayList ? ((System.Collections.ArrayList)m["a"]).ToArray() : new object[0];
            try
            {
                if (cmd == "sync") { ctx.SetSync(a[0].ToString()); res = true; }
                else if (cmd == "status") res = new Dictionary<string, object> { { "app", "windows" }, { "v", Program.Version }, { "notif", true }, { "upcoming", ctx.Upcoming() }, { "autostart", ctx.IsAuto() } };
                else if (cmd == "test") { ctx.TestNotif(); res = true; }
                else if (cmd == "notify") { ctx.Notify(a[0].ToString(), a[1].ToString(), a[2].ToString()); res = true; }
                else if (cmd == "fullscreen") { SetFull(a.Length > 0 && a[0] is bool ? (bool)a[0] : !full); res = full; }
                else if (cmd == "social") { ctx.SetSocial((bool)a[0]); res = true; }
                else if (cmd == "autostart") { ctx.SetAuto((bool)a[0]); res = ctx.IsAuto(); }
                else if (cmd == "saveFile") res = SaveFile(a[0].ToString(), a[1].ToString(), a[2].ToString());
                else if (cmd == "update") res = await Task.Run(() => DownloadUpdate());
            }
            catch { res = false; }
            await Task.Yield();
            if (Core != null) Core.PostWebMessageAsJson(js.Serialize(new Dictionary<string, object> { { "rid", m.ContainsKey("rid") ? m["rid"] : "" }, { "res", res } }));
        }

        // mise à jour : le navigateur télécharge la nouvelle version depuis le site officiel, la personne l'ouvre elle-même
        // (une appli qui télécharge puis lance un .exe toute seule ressemble trop à un virus pour les antivirus)
        static bool DownloadUpdate()
        {
            try { Process.Start(new ProcessStartInfo("https://soukoumi.github.io/animeverse/download/Animeverse.exe") { UseShellExecute = true }); return true; }
            catch { return false; }
        }

        bool SaveFile(string name, string mime, string text)
        {
            string ext = Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.FileName = name;
                d.InitialDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                d.Filter = ext.ToUpperInvariant() + "|*." + ext;
                if (d.ShowDialog(this) != DialogResult.OK) return false;
                if (mime.StartsWith("image/")) File.WriteAllBytes(d.FileName, Convert.FromBase64String(text)); else File.WriteAllText(d.FileName, text, new UTF8Encoding(false));
                if (ext == "ics") try { Process.Start(new ProcessStartInfo(d.FileName) { UseShellExecute = true }); } catch { } // ouvre l'agenda
                return true;
            }
        }

        // ---------- essai automatique (variable ANIMEVERSE_TEST) : vérifie les écrans, capture, puis ferme
        bool testing;
        async Task<string> Js(string code) { return await wv.CoreWebView2.ExecuteScriptAsync(code); }
        async Task Shot(string name)
        {
            using (FileStream f = File.Create(Path.Combine(Program.Test, name + ".png")))
                await wv.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, f);
        }
        async Task SelfTest()
        {
            StringBuilder o = new StringBuilder("{");
            await Task.Delay(7000);
            o.Append("\"home\":" + await Js("JSON.stringify({mode:APPMODE,h1:document.querySelector('h1')&&document.querySelector('h1').textContent,cards:document.querySelectorAll('.card,.si').length})") + ",");
            await Shot("1-accueil");
            await Js("LS.set('av_fav',[{id:21,t:'ONE PIECE',img:'',type:'ANIME'},{id:113415,t:'JUJUTSU KAISEN',img:'',type:'ANIME'}]);badges();location.hash='#/appli'");
            await Task.Delay(7000);
            o.Append("\"dbg\":" + await Js("JSON.stringify({href:location.href,load:!!document.querySelector('.load'),txt:document.querySelector('main').innerText.slice(0,80)})") + ",");
            o.Append("\"appli\":" + await Js("document.querySelector('.notice')&&document.querySelector('.notice').innerText") + ",");
            await Shot("2-appli");
            await Js("location.hash='#/anime/113415?o=trailer'"); await Task.Delay(6000);
            o.Append("\"trailer\":" + await Js("(document.querySelector('#tab iframe')||{}).src||''") + ",");
            await Shot("3-trailer");
            o.Append("\"upcoming\":" + ctx.Upcoming() + ",\"notified\":" + (ctx.SimulateAired() ? "true" : "false") + "}");
            File.WriteAllText(Path.Combine(Program.Test, "result.json"), o.ToString());
            await Task.Delay(3000);
            ctx.Quit();
        }
    }
}
