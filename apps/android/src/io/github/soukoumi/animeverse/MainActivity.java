package io.github.soukoumi.animeverse;

import android.Manifest;
import android.app.Activity;
import android.app.NotificationManager;
import android.content.ActivityNotFoundException;
import android.content.ContentValues;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.provider.MediaStore;
import android.provider.Settings;
import android.view.View;
import android.view.ViewGroup;
import android.webkit.JavascriptInterface;
import android.webkit.ValueCallback;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.FrameLayout;
import android.widget.Toast;

import java.io.InputStream;
import java.io.OutputStream;

/** L'interface d'Animeverse est embarquée dans l'appli (assets/www), servie sur https://appassets.androidplatform.net/. */
public class MainActivity extends Activity {
    static final String HOST = "appassets.androidplatform.net";
    static final String HOME = "https://" + HOST + "/index.html";
    private WebView wv;
    private FrameLayout root;
    private View fullView;
    private WebChromeClient.CustomViewCallback fullCb;
    private ValueCallback<Uri[]> fileCb;
    private volatile String pageUrl = "";

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        getWindow().setStatusBarColor(Color.parseColor("#0e0f15"));
        getWindow().setNavigationBarColor(Color.parseColor("#0e0f15"));
        root = new FrameLayout(this);
        root.setBackgroundColor(Color.parseColor("#0e0f15"));
        wv = new WebView(this);
        root.addView(wv, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
        setContentView(root);

        WebSettings s = wv.getSettings();
        s.setJavaScriptEnabled(true);
        s.setDomStorageEnabled(true);
        s.setMediaPlaybackRequiresUserGesture(true);
        s.setUserAgentString(s.getUserAgentString() + " AnimeverseApp/1.0");
        wv.setBackgroundColor(Color.parseColor("#0e0f15"));
        wv.addJavascriptInterface(new Bridge(), "AnimeverseApp");
        wv.setWebViewClient(new WebViewClient() {
            @Override
            public boolean shouldOverrideUrlLoading(WebView v, WebResourceRequest r) {
                Uri u = r.getUrl();
                if (ours(u.toString())) return false;
                if (!r.isForMainFrame()) return false;
                try { startActivity(new Intent(Intent.ACTION_VIEW, u)); } catch (ActivityNotFoundException ignored) { }
                return true; // liens externes (Crunchyroll, YouTube…) : dans le navigateur ou l'appli concernée
            }
            @Override
            public WebResourceResponse shouldInterceptRequest(WebView v, WebResourceRequest r) { // fichiers de l'interface, depuis l'appli
                Uri u = r.getUrl();
                if (!HOST.equals(u.getHost())) return null;
                String path = u.getPath() == null || u.getPath().equals("/") ? "/index.html" : u.getPath();
                try {
                    InputStream in = path.equals("/index.html") && UiUpdate.useDownloaded(MainActivity.this)
                        ? new java.io.FileInputStream(UiUpdate.file(MainActivity.this)) : getAssets().open("www" + path);
                    String mime = path.endsWith(".html") ? "text/html" : path.endsWith(".png") ? "image/png" : path.endsWith(".json") ? "application/json" : path.endsWith(".js") ? "text/javascript" : "application/octet-stream";
                    return new WebResourceResponse(mime, "UTF-8", in);
                } catch (Exception e) {
                    return new WebResourceResponse("text/plain", "UTF-8", 404, "Not Found", null, null);
                }
            }
            @Override
            public void onPageStarted(WebView v, String url, android.graphics.Bitmap f) { pageUrl = url; }
            @Override
            public void onPageCommitVisible(WebView v, String url) { hideSplash(300); }
            @Override
            public void doUpdateVisitedHistory(WebView v, String url, boolean reload) { pageUrl = url; }
        });
        wv.setWebChromeClient(new WebChromeClient() {
            @Override
            public void onShowCustomView(View view, CustomViewCallback cb) { // vidéo YouTube en plein écran
                if (fullView != null) { cb.onCustomViewHidden(); return; }
                fullView = view; fullCb = cb;
                root.addView(view, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
                wv.setVisibility(View.GONE);
            }
            @Override
            public void onHideCustomView() {
                if (fullView == null) return;
                root.removeView(fullView); fullView = null;
                wv.setVisibility(View.VISIBLE);
                if (fullCb != null) fullCb.onCustomViewHidden();
            }
            @Override
            public boolean onShowFileChooser(WebView v, ValueCallback<Uri[]> cb, FileChooserParams p) { // « Importer » des favoris
                if (fileCb != null) fileCb.onReceiveValue(null);
                fileCb = cb;
                try { startActivityForResult(p.createIntent(), 7); }
                catch (ActivityNotFoundException e) { fileCb = null; return false; }
                return true;
            }
        });

        startHash = getIntent().getStringExtra("hash");
        if (b != null) { opened = true; wv.restoreState(b); }
        else openWithUpdate();

        Sched.channel(this);
        if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED)
            requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS}, 1);
        Sched.refreshAsync(this, null);
    }

    private String startHash;
    private boolean opened;
    private Splash splash;

    /** L'écran de chargement reste jusqu'à ce que la page soit prête, puis s'efface en fondu. */
    private void hideSplash(long delay) {
        final Splash sp = splash;
        if (sp == null || !opened) return;
        root.postDelayed(new Runnable() { public void run() {
            if (splash != sp) return;
            splash = null;
            sp.animate().alpha(0).setDuration(250).withEndAction(new Runnable() { public void run() { root.removeView(sp); } });
        } }, delay);
    }

    /** Écran de chargement (la fleur tourne) pendant la mise à jour automatique, puis l'interface. */
    private void openWithUpdate() {
        final Splash sp = splash = new Splash(this, t("Recherche de mises à jour…", "Checking for updates…", "Ricerca aggiornamenti…"));
        root.addView(sp, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
        final android.content.Context app = getApplicationContext();
        new Thread(new Runnable() { public void run() {
            UiUpdate.run(app, new Runnable() { public void run() { sp.say(t("Mise à jour…", "Updating…", "Aggiornamento…")); } });
            final long left = sp.drawn == 0 ? 1100 : Math.max(0, 1100 - (System.currentTimeMillis() - sp.drawn));
            root.postDelayed(new Runnable() { public void run() {
                if (isFinishing() || isDestroyed()) return;
                opened = true;
                wv.loadUrl(HOME + (startHash != null ? startHash : ""));
                hideSplash(9000); // au pire, si la page ne finit pas de charger
            } }, left);
        } }).start();
    }

    /** Langue choisie dans l'appli (sinon français). */
    private String t(String fr, String en, String it) {
        String lg = "fr";
        try { lg = new org.json.JSONObject(Sched.prefs(this).getString("sync", "{}")).optString("lang", "fr"); } catch (Exception ignored) { }
        return lg.equals("en") ? en : lg.equals("it") ? it : fr;
    }

    /** La fleur de l'icône, qui tourne. */
    static class Splash extends View {
        private final android.graphics.Paint p = new android.graphics.Paint(1);
        private final long t0 = System.currentTimeMillis();
        volatile long drawn; // premier affichage réel
        private volatile String msg;
        Splash(android.content.Context c, String m) { super(c); msg = m; setBackgroundColor(Color.parseColor("#0e0f15")); setClickable(true); }
        void say(String s) { msg = s; postInvalidate(); }
        @Override
        protected void onDraw(android.graphics.Canvas g) {
            if (drawn == 0) drawn = System.currentTimeMillis();
            float d = getResources().getDisplayMetrics().density, R = 72 * d, cx = getWidth() / 2f, cy = getHeight() / 2f - 20 * d;
            double s = (System.currentTimeMillis() - t0) / 1000.0;
            g.save(); g.translate(cx, cy); g.rotate((float) (s * 140 + 28 * Math.sin(s * 4)));
            for (int pass = 0; pass < 2; pass++) { // liseré rose derrière, pétales clairs devant
                p.setColor(pass == 0 ? 0xffff5c8a : 0xfffff0f4);
                for (int i = 0; i < 5; i++) {
                    double a = Math.toRadians(-90 + 72 * i);
                    g.drawCircle((float) Math.cos(a) * R * .65f, (float) Math.sin(a) * R * .65f, R * .62f + (pass == 0 ? 4 * d : 0), p);
                }
            }
            p.setColor(0xffffc450); g.drawCircle(0, 0, R * .34f, p);
            g.restore();
            p.setColor(0xffbebec8); p.setTextSize(15 * d); p.setTextAlign(android.graphics.Paint.Align.CENTER); p.setFakeBoldText(true);
            g.drawText(msg, cx, cy + 140 * d, p);
            postInvalidateOnAnimation();
        }
    }

    static boolean ours(String u) { return u != null && u.startsWith("https://" + HOST + "/"); }

    @Override
    protected void onNewIntent(Intent i) {
        super.onNewIntent(i);
        String hash = i.getStringExtra("hash");
        if (hash != null && !opened) startHash = hash;
        else if (hash != null) wv.evaluateJavascript("location.hash=" + org.json.JSONObject.quote(hash), null);
    }

    @Override
    protected void onSaveInstanceState(Bundle b) { super.onSaveInstanceState(b); wv.saveState(b); }

    @Override
    protected void onActivityResult(int req, int res, Intent data) {
        if (req == 7 && fileCb != null) { fileCb.onReceiveValue(WebChromeClient.FileChooserParams.parseResult(res, data)); fileCb = null; return; }
        super.onActivityResult(req, res, data);
    }

    @Override
    public void onBackPressed() {
        if (fullView != null) { wv.getWebChromeClient().onHideCustomView(); return; }
        if (wv.canGoBack()) wv.goBack(); else super.onBackPressed();
    }

    private boolean notifOk() {
        NotificationManager nm = (NotificationManager) getSystemService(NOTIFICATION_SERVICE);
        return nm.areNotificationsEnabled();
    }

    /** Fonctions appelées par le site (seulement quand c'est bien le site Animeverse qui est affiché). */
    class Bridge {
        @JavascriptInterface
        public void sync(String json) {
            if (!ours(pageUrl)) return;
            try { new org.json.JSONObject(json); } catch (Exception e) { return; }
            Sched.prefs(MainActivity.this).edit().putString("sync", json).apply();
            Sched.refreshAsync(MainActivity.this, null);
        }

        @JavascriptInterface
        public String status() {
            if (!ours(pageUrl)) return "{}";
            int v = 1;
            try { v = getPackageManager().getPackageInfo(getPackageName(), 0).versionCode; } catch (Exception ignored) { }
            return "{\"app\":\"android\",\"v\":" + v + ",\"notif\":" + notifOk() + "}";
        }

        /** Nouvelle version : le navigateur télécharge l'.apk depuis le site officiel, puis on l'ouvre pour mettre à jour. */
        @JavascriptInterface
        public void update() {
            if (!ours(pageUrl)) return;
            try { startActivity(new Intent(Intent.ACTION_VIEW, Uri.parse("https://soukoumi.github.io/animeverse/download/Animeverse.apk"))); } catch (Exception ignored) { }
        }

        @JavascriptInterface
        public void requestPermission() {
            if (!ours(pageUrl)) return;
            runOnUiThread(new Runnable() {
                public void run() {
                    if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
                            && shouldShowRequestPermissionRationale(Manifest.permission.POST_NOTIFICATIONS))
                        requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS}, 1);
                    else startActivity(new Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).putExtra(Settings.EXTRA_APP_PACKAGE, getPackageName()));
                }
            });
        }

        @JavascriptInterface
        public void test() {
            if (!ours(pageUrl)) return;
            Sched.show(MainActivity.this, 2, "Animeverse", "Les notifications marchent ! Tu seras prévenu à chaque sortie d'épisode.", "#/appli");
            if (!notifOk()) toast("Les notifications sont bloquées : autorise-les dans les réglages.");
        }

        /** Connexion (jeton gardé dans l'appli seulement) et amis : pour vérifier les demandes d'amis en arrière-plan. Vide = déconnecté. */
        @JavascriptInterface
        public void social(String json) {
            if (!ours(pageUrl)) return;
            android.content.SharedPreferences p = Sched.prefs(MainActivity.this);
            if (json == null || json.isEmpty()) p.edit().remove("social").apply();
            else {
                try {
                    org.json.JSONObject n = new org.json.JSONObject(json), old = new org.json.JSONObject(p.getString("social", "{}"));
                    org.json.JSONArray vu = n.optJSONArray("vu"), ov = old.optJSONArray("vu");
                    if (vu == null) vu = new org.json.JSONArray();
                    java.util.HashSet<String> have = new java.util.HashSet<>();
                    for (int i = 0; i < vu.length(); i++) have.add(vu.optString(i));
                    if (ov != null) for (int i = 0; i < ov.length(); i++) if (have.add(ov.optString(i))) vu.put(ov.optString(i));
                    n.put("vu", vu);
                    p.edit().putString("social", n.toString()).apply();
                } catch (Exception e) { return; }
            }
            Sched.scheduleSocial(MainActivity.this);
        }

        /** Demandes déjà notifiées par l'appli fermée (pour ne pas notifier deux fois). */
        @JavascriptInterface
        public String socialSeen() {
            if (!ours(pageUrl)) return "[]";
            try { org.json.JSONArray a = new org.json.JSONObject(Sched.prefs(MainActivity.this).getString("social", "{}")).optJSONArray("vu"); return a == null ? "[]" : a.toString(); }
            catch (Exception e) { return "[]"; }
        }

        @JavascriptInterface
        public void showNotif(String title, String text, String hash) {
            if (!ours(pageUrl)) return;
            Sched.show(MainActivity.this, 3000 + Math.abs((title + text).hashCode() % 1000), title, text, hash);
        }

        /** Fichiers créés par le site (agenda .ics, export des favoris) : enregistrés dans Téléchargements. */
        @JavascriptInterface
        public void saveFile(String name, String mime, String text) {
            if (!ours(pageUrl)) return;
            if (Build.VERSION.SDK_INT < 29) { toast("Enregistrement de fichiers non disponible sur cette version d'Android."); return; }
            try {
                String safe = name.replaceAll("[^\\w\\-. ]+", "").trim();
                if (safe.isEmpty()) safe = "animeverse.txt";
                ContentValues v = new ContentValues();
                v.put(MediaStore.Downloads.DISPLAY_NAME, safe);
                v.put(MediaStore.Downloads.MIME_TYPE, mime);
                Uri u = getContentResolver().insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, v);
                if (u == null) throw new Exception("stockage");
                OutputStream o = getContentResolver().openOutputStream(u);
                o.write(mime.startsWith("image/") ? android.util.Base64.decode(text, android.util.Base64.DEFAULT) : text.getBytes("UTF-8"));
                o.close();
                if (mime.startsWith("text/calendar")) {
                    try { startActivity(new Intent(Intent.ACTION_VIEW).setDataAndType(u, "text/calendar").addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)); }
                    catch (ActivityNotFoundException e) { toast("Enregistré dans Téléchargements : " + safe); }
                } else toast("Enregistré dans Téléchargements : " + safe);
            } catch (Exception e) { toast("Impossible d'enregistrer le fichier."); }
        }
    }

    private void toast(final String t) {
        runOnUiThread(new Runnable() { public void run() { Toast.makeText(MainActivity.this, t, Toast.LENGTH_LONG).show(); } });
    }
}
