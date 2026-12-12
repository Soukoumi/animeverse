package io.github.soukoumi.animeverse;

import android.content.Context;
import android.content.SharedPreferences;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.security.MessageDigest;

/**
 * Mises à jour automatiques : à l'ouverture, l'appli prend la dernière interface (index.html) sur le site officiel, sans rien demander.
 * Le fichier est vérifié (SHA-256 annoncé dans version.json). Hors ligne : l'appli s'ouvre avec la version qu'elle a déjà.
 */
class UiUpdate {
    static final String SITE = "https://soukoumi.github.io/animeverse/";

    static String embedded(Context c) {
        try { return c.getPackageManager().getPackageInfo(c.getPackageName(), 0).versionName; } catch (Exception e) { return "0"; }
    }
    static File file(Context c) { return new File(c.getFilesDir(), "ui-index.html"); }
    private static SharedPreferences prefs(Context c) { return c.getSharedPreferences("ui", Context.MODE_PRIVATE); }

    /** true si l'interface téléchargée est plus récente que celle de l'appli installée. */
    static boolean useDownloaded(Context c) { return file(c).exists() && newer(embedded(c), prefs(c).getString("v", "0")); }
    static String current(Context c) { return useDownloaded(c) ? prefs(c).getString("v", "0") : embedded(c); }

    static boolean newer(String a, String b) {
        String[] x = a.split("\\."), y = b.split("\\.");
        for (int i = 0; i < Math.max(x.length, y.length); i++) {
            int p = 0, q = 0;
            try { if (i < x.length) p = Integer.parseInt(x[i]); if (i < y.length) q = Integer.parseInt(y[i]); } catch (NumberFormatException e) { return false; }
            if (p != q) return q > p;
        }
        return false;
    }

    private static byte[] get(String url, int ms) throws Exception {
        HttpURLConnection c = (HttpURLConnection) new URL(url).openConnection();
        c.setConnectTimeout(ms); c.setReadTimeout(ms); c.setUseCaches(false);
        try (InputStream in = c.getInputStream()) {
            ByteArrayOutputStream o = new ByteArrayOutputStream(); byte[] b = new byte[16384]; int n;
            while ((n = in.read(b)) > 0) o.write(b, 0, n);
            return o.toByteArray();
        } finally { c.disconnect(); }
    }

    /** À appeler hors du fil principal. */
    static void run(Context c, Runnable downloading) {
        try {
            org.json.JSONObject v = new org.json.JSONObject(new String(get(SITE + "version.json?t=" + System.currentTimeMillis(), 4000), "UTF-8"));
            String ui = v.optString("ui"), sha = v.optString("sha");
            if (ui.isEmpty() || sha.isEmpty() || !newer(current(c), ui)) return;
            downloading.run();
            byte[] b = get(SITE + "index.html?v=" + ui + "-" + System.currentTimeMillis(), 15000);
            StringBuilder h = new StringBuilder();
            for (byte x : MessageDigest.getInstance("SHA-256").digest(b)) h.append(String.format("%02x", x));
            if (!h.toString().equals(sha)) return; // pas encore complètement en ligne : au prochain lancement
            File n = new File(c.getFilesDir(), "ui-new.html");
            try (FileOutputStream o = new FileOutputStream(n)) { o.write(b); }
            if (n.renameTo(file(c))) prefs(c).edit().putString("v", ui).commit();
            android.util.Log.i("Animeverse", "interface " + ui + " installée");
        } catch (Exception e) { android.util.Log.i("Animeverse", "mise à jour : " + e); }
    }
}
