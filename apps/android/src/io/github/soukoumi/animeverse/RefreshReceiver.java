package io.github.soukoumi.animeverse;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;

/** Revérifie les dates : toutes les 4 h, au redémarrage du téléphone et après une mise à jour de l'appli. */
public class RefreshReceiver extends BroadcastReceiver {
    @Override
    public void onReceive(Context c, Intent i) {
        String a = i.getAction();
        if (a == null) return;
        final PendingResult r;
        if (a.equals("io.github.soukoumi.animeverse.SOCIAL")) {
            r = goAsync();
            final Context c2 = c.getApplicationContext();
            new Thread(new Runnable() { public void run() { try { Sched.social(c2); } catch (Throwable ignored) { } r.finish(); } }).start();
            return;
        }
        if (!a.equals(Intent.ACTION_BOOT_COMPLETED) && !a.equals(Intent.ACTION_MY_PACKAGE_REPLACED)
                && !a.equals("io.github.soukoumi.animeverse.REFRESH")) return;
        r = goAsync();
        Sched.refreshAsync(c, new Runnable() { public void run() { r.finish(); } });
    }
}
