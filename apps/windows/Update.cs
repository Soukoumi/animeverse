// Mises à jour automatiques : à l'ouverture, l'appli prend la dernière interface (index.html) sur le site officiel, sans rien demander.
// Seul ce fichier est remplacé, aucun programme n'est téléchargé ni lancé. Le fichier est vérifié (SHA-256 annoncé dans version.json).
// Hors ligne ou en cas de problème : l'appli s'ouvre avec la version qu'elle a déjà.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Animeverse
{
    static class UiUpdate
    {
        static readonly object Lk = new object();
        static string Site
        {
            get { string t = Program.Test != "" ? Environment.GetEnvironmentVariable("ANIMEVERSE_TEST_SITE") : null; return string.IsNullOrEmpty(t) ? "https://soukoumi.github.io/animeverse/" : t; }
        }
        static string VFile { get { return Path.Combine(Program.BinDir, "ui-version.txt"); } }
        public static string Current { get { try { if (File.Exists(VFile)) return File.ReadAllText(VFile).Trim(); } catch { } return Program.Version; } }

        static bool Newer(string a, string b) { try { return new Version(b) > new Version(a); } catch { return false; } }
        static byte[] Get(string url, int ms)
        {
            HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url);
            r.Timeout = ms; r.ReadWriteTimeout = ms; r.UserAgent = "AnimeverseApp";
            r.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (WebResponse w = r.GetResponse()) using (Stream s = w.GetResponseStream()) using (MemoryStream m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
        }

        /// <summary>Renvoie true si une nouvelle interface vient d'être installée.</summary>
        public static bool Run(Action<string> say)
        {
            lock (Lk)
            {
                try
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    Dictionary<string, object> v = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(Get(Site + "version.json?t=" + DateTime.UtcNow.Ticks, 5000)));
                    if (!v.ContainsKey("ui") || !v.ContainsKey("sha") || !Newer(Current, (string)v["ui"])) return false;
                    say((string)v["ui"]);
                    byte[] b = Get(Site + "index.html?v=" + v["ui"] + "-" + DateTime.UtcNow.Ticks, 20000);
                    string h; using (SHA256 sha = SHA256.Create()) h = BitConverter.ToString(sha.ComputeHash(b)).Replace("-", "").ToLowerInvariant();
                    if (h != (string)v["sha"]) return false; // pas encore complètement en ligne : au prochain lancement
                    string f = Path.Combine(Program.UiDir, "index.html"), n = f + ".new";
                    File.WriteAllBytes(n, b);
                    File.Copy(n, f, true); File.Delete(n);
                    File.WriteAllText(VFile, (string)v["ui"]);
                    return true;
                }
                catch { return false; }
            }
        }
    }

    // petite fenêtre de chargement : la fleur de l'icône tourne pendant la recherche de mise à jour
    class Splash : Form
    {
        readonly Timer t = new Timer();
        readonly DateTime t0 = DateTime.UtcNow;
        string msg;
        public Splash(string m)
        {
            msg = m;
            FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.CenterScreen; Size = new Size(280, 320);
            BackColor = ColorTranslator.FromHtml("#0e0f15"); DoubleBuffered = true; Text = "Animeverse"; Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            if (Program.Test != "") { StartPosition = FormStartPosition.Manual; Location = new Point(-5000, -5000); ShowInTaskbar = false; }
            using (GraphicsPath p = new GraphicsPath())
            {
                int r = 36; p.AddArc(0, 0, r, r, 180, 90); p.AddArc(Width - r, 0, r, r, 270, 90); p.AddArc(Width - r, Height - r, r, r, 0, 90); p.AddArc(0, Height - r, r, r, 90, 90);
                p.CloseFigure(); Region = new Region(p);
            }
            t.Interval = 16; t.Tick += delegate { Invalidate(); }; t.Start();
        }
        public void Say(string s) { msg = s; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            double s = (DateTime.UtcNow - t0).TotalSeconds; const float R = 72;
            GraphicsState st = g.Save();
            g.TranslateTransform(Width / 2f, 134); g.RotateTransform((float)(s * 140 + 28 * Math.Sin(s * 4))); // tourne, avec un petit élan régulier
            using (Brush pk = new SolidBrush(ColorTranslator.FromHtml("#ff5c8a"))) using (Brush pt = new SolidBrush(ColorTranslator.FromHtml("#fff0f4")))
                foreach (Brush b in new Brush[] { pk, pt }) // liseré rose derrière, pétales clairs devant
                    for (int i = 0; i < 5; i++)
                    {
                        double a = (-90 + 72 * i) * Math.PI / 180; float r = R * .62f + (b == pk ? 4 : 0), x = (float)Math.Cos(a) * R * .65f, y = (float)Math.Sin(a) * R * .65f;
                        g.FillEllipse(b, x - r, y - r, r * 2, r * 2);
                    }
            using (Brush c = new SolidBrush(ColorTranslator.FromHtml("#ffc450"))) { float r = R * .34f; g.FillEllipse(c, -r, -r, r * 2, r * 2); }
            g.Restore(st);
            using (Font f = new Font("Segoe UI", 10.5f, FontStyle.Bold))
                TextRenderer.DrawText(g, msg, f, new Rectangle(0, 250, Width, 30), Color.FromArgb(190, 190, 200), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        protected override void Dispose(bool d) { if (d) t.Dispose(); base.Dispose(d); }
    }
}
