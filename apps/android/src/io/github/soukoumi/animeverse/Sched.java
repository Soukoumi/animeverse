package io.github.soukoumi.animeverse;

import android.app.AlarmManager;
import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.os.Build;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;

/** Programme les notifications des prochains épisodes (favoris + rappels) dans le téléphone. */
final class Sched {
    static final String SITE = "https://soukoumi.github.io/animeverse/";
    static final String CHANNEL = "episodes";
    static final long REFRESH_MS = 4L * 3600 * 1000; // revérifie les dates toutes les 4 h
    private static final Object LOCK = new Object();

    static SharedPreferences prefs(Context c) { return c.getSharedPreferences("animeverse", Context.MODE_PRIVATE); }
    /** Texte dans la langue choisie dans l'appli (fr, en, it). */
    static String L(Context c, String fr, String en, String it) {
        String lg = "fr";
        try { lg = new JSONObject(prefs(c).getString("sync", "{}")).optString("lang", "fr"); } catch (Exception ignored) { }
        return "en".equals(lg) ? en : "it".equals(lg) ? it : fr;
    }
    static long now() { return System.currentTimeMillis() / 1000; }

    static void refreshAsync(final Context ctx, final Runnable done) {
        final Context c = ctx.getApplicationContext();
        new Thread(new Runnable() {
            public void run() {
                try { refresh(c); } catch (Throwable ignored) { }
                if (done != null) done.run();
            }
        }).start();
    }

    /** Lit favoris et rappels envoyés par le site, demande les dates à AniList, reprogramme les alarmes. */
    static void refresh(Context c) throws Exception {
        synchronized (LOCK) {
            SharedPreferences p = prefs(c);
            scheduleRefresh(c);
            scheduleSocial(c);
            JSONObject s = new JSONObject(p.getString("sync", "{}"));
            boolean nf = s.optBoolean("nf", true);
            Map<Integer, String> follow = new HashMap<>();
            List<JSONObject> single = new ArrayList<>();
            JSONArray favs = s.optJSONArray("favs");
            if (nf && favs != null) for (int i = 0; i < favs.length(); i++) { JSONObject f = favs.optJSONObject(i); if (f != null && f.has("id")) follow.put(f.getInt("id"), f.optString("t")); }
            JSONArray raps = s.optJSONArray("raps");
            if (raps != null) for (int i = 0; i < raps.length(); i++) {
                JSONObject r = raps.optJSONObject(i);
                if (r == null || !r.has("id")) continue;
                if (r.optBoolean("all")) follow.put(r.getInt("id"), r.optString("t")); else single.add(r);
            }
            List<Integer> ids = new ArrayList<>(follow.keySet());
            for (JSONObject r : single) if (!ids.contains(r.getInt("id"))) ids.add(r.getInt("id"));

            JSONArray fresh = new JSONArray();
            Set<String> keys = new HashSet<>();
            for (int i = 0; i < ids.size(); i += 50) {
                List<Integer> part = ids.subList(i, Math.min(ids.size(), i + 50));
                JSONObject body = new JSONObject();
                body.put("query", "query($ids:[Int]){Page(perPage:50){media(id_in:$ids){id title{romaji english} airingSchedule(notYetAired:true,perPage:50){nodes{episode airingAt}}}}}");
                body.put("variables", new JSONObject().put("ids", new JSONArray(part)));
                JSONArray media = new JSONObject(post("https://graphql.anilist.co", body.toString()))
                        .getJSONObject("data").getJSONObject("Page").getJSONArray("media");
                for (int m = 0; m < media.length(); m++) {
                    JSONObject md = media.getJSONObject(m);
                    int id = md.getInt("id");
                    JSONObject ti = md.getJSONObject("title");
                    String t = ti.isNull("english") ? ti.optString("romaji") : ti.optString("english");
                    JSONArray nodes = md.getJSONObject("airingSchedule").getJSONArray("nodes");
                    for (int k = 0; k < nodes.length(); k++) {
                        JSONObject nd = nodes.getJSONObject(k);
                        int ep = nd.getInt("episode");
                        long at = nd.getLong("airingAt");
                        boolean want = follow.containsKey(id);
                        for (JSONObject r : single) if (r.getInt("id") == id && !r.isNull("ep") && r.optInt("ep") == ep) want = true;
                        if (want && keys.add(id + ":" + ep)) fresh.put(new JSONObject().put("id", id).put("ep", ep).put("at", at).put("t", t));
                    }
                }
                if (i + 50 < ids.size()) Thread.sleep(800);
            }
            // épisodes tout juste sortis (AniList ne les liste plus) encore à notifier
            JSONArray old = new JSONArray(p.getString("events", "[]"));
            Set<String> done = p.getStringSet("done", new HashSet<String>());
            long now = now();
            for (int i = 0; i < old.length(); i++) {
                JSONObject e = old.getJSONObject(i);
                String key = e.getInt("id") + ":" + e.getInt("ep");
                if (e.getLong("at") <= now && now - e.getLong("at") < 12 * 3600 && !done.contains(key) && !keys.contains(key)
                        && (follow.containsKey(e.getInt("id")) || hasSingle(single, e.getInt("id")))) { fresh.put(e); keys.add(key); }
            }
            // annule les anciennes alarmes, programme les nouvelles
            AlarmManager am = (AlarmManager) c.getSystemService(Context.ALARM_SERVICE);
            for (String k : p.getStringSet("codes", new HashSet<String>())) {
                PendingIntent pi = PendingIntent.getBroadcast(c, Integer.parseInt(k), new Intent(c, NotifyReceiver.class), PendingIntent.FLAG_NO_CREATE | PendingIntent.FLAG_IMMUTABLE);
                if (pi != null) { am.cancel(pi); pi.cancel(); }
            }
            Set<String> codes = new HashSet<>();
            for (int i = 0; i < fresh.length() && codes.size() < 400; i++) {
                JSONObject e = fresh.getJSONObject(i);
                String key = e.getInt("id") + ":" + e.getInt("ep");
                if (done.contains(key)) continue;
                int code = key.hashCode() & 0x7fffffff;
                Intent it = new Intent(c, NotifyReceiver.class)
                        .putExtra("id", e.getInt("id")).putExtra("ep", e.getInt("ep")).putExtra("t", e.getString("t")).putExtra("code", code);
                PendingIntent pi = PendingIntent.getBroadcast(c, code, it, PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
                long when = Math.max(e.getLong("at") * 1000, System.currentTimeMillis() + 2000);
                if (Build.VERSION.SDK_INT >= 31 && !am.canScheduleExactAlarms()) am.setAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, when, pi);
                else am.setExactAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, when, pi);
                codes.add(String.valueOf(code));
            }
            p.edit().putString("events", fresh.toString()).putStringSet("codes", codes).putLong("lastRefresh", System.currentTimeMillis()).apply();
        }
    }

    private static boolean hasSingle(List<JSONObject> single, int id) {
        for (JSONObject r : single) if (r.optInt("id") == id) return true;
        return false;
    }

    /** Une vérification des dates toutes les 4 h, même appli fermée (et au redémarrage du téléphone). */
    static void scheduleRefresh(Context c) {
        AlarmManager am = (AlarmManager) c.getSystemService(Context.ALARM_SERVICE);
        PendingIntent pi = PendingIntent.getBroadcast(c, 1, new Intent(c, RefreshReceiver.class).setAction("io.github.soukoumi.animeverse.REFRESH"),
                PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
        am.setAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, System.currentTimeMillis() + REFRESH_MS, pi);
    }

    // ---------- demandes d'amis (toutes les 15 min, seulement si connecté)
    static final long SOCIAL_MS = 15L * 60 * 1000;
    static void scheduleSocial(Context c) {
        AlarmManager am = (AlarmManager) c.getSystemService(Context.ALARM_SERVICE);
        PendingIntent pi = PendingIntent.getBroadcast(c, 7, new Intent(c, RefreshReceiver.class).setAction("io.github.soukoumi.animeverse.SOCIAL"),
                PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
        if (!prefs(c).contains("social")) { am.cancel(pi); return; }
        am.setAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, System.currentTimeMillis() + SOCIAL_MS, pi);
    }
    static void social(Context c) throws Exception {
        scheduleSocial(c);
        SharedPreferences p = prefs(c);
        String raw = p.getString("social", "");
        if (raw.isEmpty()) return;
        JSONObject s = new JSONObject(raw);
        // jeton de connexion Firebase -> jeton d'accès d'une heure (seulement auprès de Google)
        JSONObject t = new JSONObject(http("https://securetoken.googleapis.com/v1/token?key=" + s.getString("k"), "application/x-www-form-urlencoded",
                "grant_type=refresh_token&refresh_token=" + java.net.URLEncoder.encode(s.getString("rt"), "UTF-8"), null));
        if (t.has("refresh_token")) s.put("rt", t.getString("refresh_token"));
        String uid = s.getString("uid");
        String q = "{\"structuredQuery\":{\"from\":[{\"collectionId\":\"pub\"}],\"where\":{\"fieldFilter\":{\"field\":{\"fieldPath\":\"amis\"},\"op\":\"ARRAY_CONTAINS\",\"value\":{\"stringValue\":" + JSONObject.quote(uid) + "}}}}}";
        JSONArray res = new JSONArray(http("https://firestore.googleapis.com/v1/projects/" + s.getString("p") + "/databases/(default)/documents:runQuery", "application/json", q, t.getString("id_token")));
        Set<String> skip = new HashSet<>();
        for (String k : new String[]{"amis", "ign", "vu"}) { JSONArray a = s.optJSONArray(k); if (a != null) for (int i = 0; i < a.length(); i++) skip.add(a.optString(i)); }
        JSONArray vu = s.optJSONArray("vu"); if (vu == null) vu = new JSONArray();
        for (int i = 0; i < res.length(); i++) {
            JSONObject doc = res.getJSONObject(i).optJSONObject("document");
            if (doc == null) continue;
            String name = doc.getString("name"), fid = name.substring(name.lastIndexOf('/') + 1);
            if (fid.equals(uid) || skip.contains(fid)) continue;
            String who = "";
            try { who = new JSONObject(doc.getJSONObject("fields").getJSONObject("data").getString("stringValue")).optString("name", ""); } catch (Exception ignored) { }
            if (who.isEmpty()) who = L(c, "Quelqu'un", "Someone", "Qualcuno");
            show(c, 4000 + (fid.hashCode() & 0xfff), L(c, "Nouvelle demande d'ami", "New friend request", "Nuova richiesta di amicizia"),
                    L(c, who + " veut être ton ami. Ouvre la page Amis pour accepter.", who + " wants to be your friend. Open the Friends page to accept.", who + " vuole essere tuo amico. Apri la pagina Amici per accettare."), "#/amis");
            vu.put(fid); skip.add(fid);
        }
        s.put("vu", vu);
        if (p.contains("social")) p.edit().putString("social", s.toString()).apply();
    }
    static String http(String url, String type, String body, String bearer) throws Exception {
        HttpURLConnection h = (HttpURLConnection) new URL(url).openConnection();
        h.setRequestMethod("POST");
        h.setConnectTimeout(20000);
        h.setReadTimeout(30000);
        h.setDoOutput(true);
        h.setRequestProperty("Content-Type", type);
        if (bearer != null) h.setRequestProperty("Authorization", "Bearer " + bearer);
        OutputStream o = h.getOutputStream();
        o.write(body.getBytes("UTF-8"));
        o.close();
        if (h.getResponseCode() != 200) throw new Exception("HTTP " + h.getResponseCode());
        InputStream in = h.getInputStream();
        ByteArrayOutputStream b = new ByteArrayOutputStream();
        byte[] buf = new byte[8192];
        int n;
        while ((n = in.read(buf)) > 0) b.write(buf, 0, n);
        in.close();
        return b.toString("UTF-8");
    }

    static String post(String url, String body) throws Exception {
        HttpURLConnection h = (HttpURLConnection) new URL(url).openConnection();
        h.setRequestMethod("POST");
        h.setConnectTimeout(20000);
        h.setReadTimeout(30000);
        h.setDoOutput(true);
        h.setRequestProperty("Content-Type", "application/json");
        h.setRequestProperty("Accept", "application/json");
        h.setRequestProperty("User-Agent", "Animeverse-Android/1.0");
        OutputStream o = h.getOutputStream();
        o.write(body.getBytes("UTF-8"));
        o.close();
        if (h.getResponseCode() != 200) throw new Exception("AniList " + h.getResponseCode());
        InputStream in = h.getInputStream();
        ByteArrayOutputStream b = new ByteArrayOutputStream();
        byte[] buf = new byte[8192];
        int n;
        while ((n = in.read(buf)) > 0) b.write(buf, 0, n);
        in.close();
        return b.toString("UTF-8");
    }

    static void channel(Context c) {
        NotificationManager nm = (NotificationManager) c.getSystemService(Context.NOTIFICATION_SERVICE);
        if (nm.getNotificationChannel(CHANNEL) == null) {
            NotificationChannel ch = new NotificationChannel(CHANNEL, "Sorties d'épisodes", NotificationManager.IMPORTANCE_HIGH);
            ch.setDescription("Prévient quand un épisode de tes favoris ou rappels sort");
            nm.createNotificationChannel(ch);
        }
    }

    static void show(Context c, int code, String title, String text, String hash) {
        channel(c);
        Intent open = new Intent(c, MainActivity.class).putExtra("hash", hash).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_CLEAR_TOP);
        PendingIntent pi = PendingIntent.getActivity(c, code, open, PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
        Notification n = new Notification.Builder(c, CHANNEL)
                .setSmallIcon(R.drawable.ic_notif)
                .setColor(0xFFFF5C8A)
                .setContentTitle(title)
                .setContentText(text)
                .setStyle(new Notification.BigTextStyle().bigText(text))
                .setContentIntent(pi)
                .setAutoCancel(true)
                .build();
        ((NotificationManager) c.getSystemService(Context.NOTIFICATION_SERVICE)).notify(code, n);
    }
}
