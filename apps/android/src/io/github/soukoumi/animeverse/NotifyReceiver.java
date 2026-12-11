package io.github.soukoumi.animeverse;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;

import java.util.HashSet;
import java.util.Set;

/** Alarme d'un épisode : affiche la notification (une seule fois par épisode). */
public class NotifyReceiver extends BroadcastReceiver {
    @Override
    public void onReceive(Context c, Intent i) {
        int id = i.getIntExtra("id", 0), ep = i.getIntExtra("ep", 0), code = i.getIntExtra("code", 0);
        if (id == 0) return;
        String key = id + ":" + ep;
        SharedPreferences p = Sched.prefs(c);
        Set<String> done = new HashSet<>(p.getStringSet("done", new HashSet<String>()));
        if (!done.add(key)) return;
        if (done.size() > 3000) done.clear(); // évite que la liste grossisse sans fin
        done.add(key);
        p.edit().putStringSet("done", done).apply();
        String t = i.getStringExtra("t");
        Sched.show(c, code, t == null ? "Animeverse" : t, String.format(Sched.L(c, "L'épisode %d vient d'être diffusé au Japon.", "Episode %d just aired in Japan.", "L'episodio %d è appena andato in onda in Giappone."), ep), "#/anime/" + id);
    }
}
