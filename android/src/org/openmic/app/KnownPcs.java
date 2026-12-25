package org.openmic.app;

import android.content.Context;
import android.content.SharedPreferences;

import org.json.JSONException;
import org.json.JSONObject;

import java.util.Iterator;
import java.util.Map;
import java.util.TreeMap;

/** PCs this phone has been connected to, as address and name. */
final class KnownPcs {
    private static final String KEY = "pcs";

    private KnownPcs() {}

    static synchronized Map<String, String> all(Context c) {
        Map<String, String> out = new TreeMap<>();
        try {
            JSONObject o = new JSONObject(MicService.preferences(c).getString(KEY, "{}"));
            for (Iterator<String> i = o.keys(); i.hasNext();) {
                String address = i.next();
                out.put(address, o.getString(address));
            }
        } catch (JSONException e) {
            // Damaged: start again with an empty list.
        }
        return out;
    }

    static synchronized void remember(Context c, String address, String name) {
        if (address.equals(Link.USB)) return; // the cable is found by itself
        Map<String, String> pcs = all(c);
        if (name.equals(pcs.get(address))) return;
        pcs.values().removeIf(name::equals); // the router gave the same PC a new address
        pcs.put(address, name);
        save(c, pcs);
    }

    /** The next connection to this PC is like the first one. */
    static synchronized void forget(Context c, String name) {
        Map<String, String> pcs = all(c);
        pcs.values().removeIf(name::equals);
        SecureLink.forget(c, name);
        save(c, pcs);
    }

    private static void save(Context c, Map<String, String> pcs) {
        SharedPreferences.Editor e = MicService.preferences(c).edit();
        e.putString(KEY, new JSONObject(pcs).toString()).apply();
    }
}
