package org.openmic.app;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.ActivityNotFoundException;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.res.ColorStateList;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.InsetDrawable;
import android.graphics.drawable.RippleDrawable;
import android.graphics.drawable.StateListDrawable;
import android.graphics.Insets;
import android.graphics.Typeface;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.PowerManager;
import android.os.SystemClock;
import android.provider.Settings;
import android.text.InputType;
import android.text.SpannableString;
import android.text.style.RelativeSizeSpan;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup.LayoutParams;
import android.view.WindowInsets;
import android.view.WindowManager;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.Switch;
import android.widget.TextView;

import java.util.Collections;
import java.util.HashMap;
import java.util.Map;
import java.util.TreeMap;

public final class MainActivity extends Activity {
    private final Handler handler = new Handler(Looper.getMainLooper());
    private final Map<String, String> found = new TreeMap<>(Collections.reverseOrder()); // address to name; puts "usb" first
    private final Map<String, Long> seen = new HashMap<>();
    private Discovery discovery;
    private boolean wasLive, screenHeld;
    /** Connects by itself once each time the app is opened, so that Stop means stop. */
    private boolean mayConnect;

    private LinearLayout pickView, liveView, pcList;
    private TextView searching, liveTitle, liveDetail;
    private LevelRing ring;
    private Switch echo;

    private String wantedName, wantedAddress;

    @Override protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        LinearLayout root = column();
        int pad = dp(24);
        root.setPadding(pad, pad, pad, pad);
        TextView title = text("OpenMic", 28);
        title.setTypeface(Typeface.create("sans-serif-medium", Typeface.NORMAL));
        root.addView(title);

        pickView = column();
        searching = text("", 16);
        searching.setTextColor(getColor(R.color.dim));
        pickView.addView(searching, spaced(8));
        pcList = column();
        pickView.addView(pcList, spaced(8));
        Button manual = pill("Add a PC by address", R.color.surface, R.color.text);
        manual.setOnClickListener(v -> askForAddress());
        pickView.addView(manual, spaced(16));
        Switch noise = option("Reduce background noise", "noise", true);
        Switch mic = option("Use microphone", "mic", true);
        noise.setEnabled(mic.isChecked());
        noise.setAlpha(mic.isChecked() ? 1 : 0.4f);
        mic.setOnCheckedChangeListener((v, on) -> {
            MicService.preferences(this).edit().putBoolean("mic", on).apply();
            noise.setEnabled(on);
            noise.setAlpha(on ? 1 : 0.4f);
        });
        pickView.addView(mic, spaced(16));
        pickView.addView(noise, spaced(0));
        pickView.addView(option("Connect automatically", "auto", false), spaced(0));
        root.addView(pickView);

        liveView = column();
        liveView.setGravity(Gravity.CENTER_HORIZONTAL);
        ring = new LevelRing(this);
        ring.setOnClickListener(v -> { MicService.muted = !MicService.muted; refresh(); });
        LinearLayout.LayoutParams middle = new LinearLayout.LayoutParams(LayoutParams.WRAP_CONTENT, LayoutParams.WRAP_CONTENT);
        middle.topMargin = dp(24);
        liveView.addView(ring, middle);
        liveTitle = text("", 24);
        liveTitle.setTypeface(Typeface.create("sans-serif-medium", Typeface.NORMAL));
        liveTitle.setGravity(Gravity.CENTER);
        liveView.addView(liveTitle, spaced(16));
        liveDetail = text("", 16);
        liveDetail.setTextColor(getColor(R.color.dim));
        liveDetail.setGravity(Gravity.CENTER);
        liveView.addView(liveDetail, spaced(8));
        Button stop = pill("Stop", R.color.surface, R.color.text);
        stop.setOnClickListener(v -> stopService(new Intent(this, MicService.class)));
        liveView.addView(stop, spaced(32));
        root.addView(liveView);

        echo = option("Cancel echo", "echo", true);
        echo.setOnCheckedChangeListener((v, on) -> {
            MicService.preferences(this).edit().putBoolean("echo", on).apply();
            MicService.cancelEcho = on;
        });
        root.addView(echo, spaced(8));
        Switch awake = option("Keep screen on", "awake", false);
        awake.setOnCheckedChangeListener((v, on) -> {
            MicService.preferences(this).edit().putBoolean("awake", on).apply();
            if (on) askForBattery();
        });
        root.addView(awake, spaced(0));

        ScrollView scroll = new ScrollView(this);
        scroll.setFillViewport(true);
        scroll.addView(root);
        scroll.setOnApplyWindowInsetsListener((v, insets) -> {
            if (Build.VERSION.SDK_INT >= 30) {
                Insets i = insets.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
                v.setPadding(i.left, i.top, i.right, i.bottom);
            } else {
                v.setPadding(insets.getSystemWindowInsetLeft(), insets.getSystemWindowInsetTop(),
                        insets.getSystemWindowInsetRight(), insets.getSystemWindowInsetBottom());
            }
            return insets;
        });
        setContentView(scroll);
        showPcs();
        mayConnect = saved == null;
    }

    /** The app's icon was tapped while it was already open in the background. */
    @Override protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        mayConnect = true;
    }

    private void connectAutomatically() {
        if (!mayConnect || !MicService.preferences(this).getBoolean("auto", false)) return;
        String last = MicService.preferences(this).getString("last", null);
        for (Map.Entry<String, String> e : found.entrySet()) { // the cable comes first
            if (!e.getValue().equals(last)) continue;
            connect(e.getValue(), e.getKey());
            return;
        }
    }

    @Override protected void onStart() {
        super.onStart();
        discovery = new Discovery(this, (name, address) -> handler.post(() -> {
            seen.put(address, SystemClock.elapsedRealtime());
            if (!name.equals(found.put(address, name))) showPcs();
        }));
        showPcs();
        handler.post(tick);
    }

    @Override protected void onStop() {
        discovery.stop();
        handler.removeCallbacksAndMessages(null);
        super.onStop();
    }

    private final Runnable tick = new Runnable() {
        @Override public void run() {
            refresh();
            handler.postDelayed(this, 33);
        }
    };

    private void refresh() {
        MicService.State s = MicService.state;
        boolean live = s != MicService.State.IDLE;
        boolean awake = live && MicService.preferences(this).getBoolean("awake", false);
        if (awake != screenHeld) {
            screenHeld = awake;
            if (awake) getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
            else getWindow().clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        }
        pickView.setVisibility(live ? View.GONE : View.VISIBLE);
        liveView.setVisibility(live ? View.VISIBLE : View.GONE);
        echo.setVisibility(live && MicService.echoPossible ? View.VISIBLE : View.GONE);
        if (live != wasLive) {
            wasLive = live;
            if (!live) showPcs(); // a new PC may have been remembered
        }
        if (!live) {
            long now = SystemClock.elapsedRealtime();
            if (found.keySet().removeIf(address -> now - seen.get(address) > 7000)) showPcs();
            connectAutomatically();
            return;
        }
        mayConnect = false;

        String pc = MicService.pcName, title, detail;
        switch (s) {
            case STREAMING:
                title = MicService.muted ? "Muted" : MicService.useMic ? "Live" : MicService.playing ? "Playing" : "Connected";
                detail = pc + (MicService.overUsb ? "  \u00b7  USB" : "")
                        + (MicService.ping < 0 ? "" : "  \u00b7  " + Math.max(1, Math.round(MicService.ping)) + " ms");
                break;
            case WAITING_FOR_APPROVAL: title = "Waiting for approval"; detail = "Click Allow on " + pc; break;
            case BLOCKED: title = "Blocked"; detail = pc + " refused this phone"; break;
            case PC_CHANGED: title = "PC not recognized"; detail = "Remove " + pc + " from the list to pair again"; break;
            case BUSY: title = "PC is busy"; detail = "Another phone is connected to " + pc; break;
            case MIC_ERROR: title = "Microphone unavailable"; detail = "Another app may be using it"; break;
            default: title = "Connecting"; detail = pc;
        }
        set(liveTitle, title);
        set(liveDetail, detail);
        ring.speaker = !MicService.useMic;
        float peak = MicService.peak;
        MicService.peak = 0;
        ring.push(peak, s == MicService.State.STREAMING, MicService.muted);
    }

    private void showPcs() {
        pcList.removeAllViews();
        Map<String, String> known = KnownPcs.all(this);
        for (Map.Entry<String, String> e : found.entrySet()) {
            boolean cable = e.getKey().equals(Link.USB);
            addPc(e.getValue(), e.getKey(), cable ? "USB" : null, R.color.live, R.color.on_live, known.containsValue(e.getValue()));
        }
        boolean waiting = false;
        for (Map.Entry<String, String> e : known.entrySet()) {
            // Also skips a PC that was found by name at a new address.
            if (found.containsKey(e.getKey()) || foundOnNetwork(e.getValue())) continue;
            addPc(e.getValue(), e.getKey(), "Offline", R.color.raised, R.color.text, true);
            waiting = true;
        }
        searching.setText("Searching\u2026");
        searching.setVisibility(found.isEmpty() && !waiting ? View.VISIBLE : View.GONE);
    }

    private boolean foundOnNetwork(String name) {
        for (Map.Entry<String, String> e : found.entrySet())
            if (!e.getKey().equals(Link.USB) && e.getValue().equals(name)) return true;
        return false;
    }

    private void addPc(String name, String address, String note, int fill, int ink, boolean known) {
        String second = address.equals(Link.USB) ? note : note == null ? address : address + "  \u00b7  " + note;
        SpannableString label = new SpannableString(name + "\n" + second);
        label.setSpan(new RelativeSizeSpan(1.15f), 0, name.length(), 0);
        label.setSpan(new RelativeSizeSpan(0.82f), name.length(), label.length(), 0);
        Button b = pill(label, fill, ink);
        b.setGravity(Gravity.START | Gravity.CENTER_VERTICAL);
        b.setPadding(dp(24), dp(16), dp(24), dp(16));
        b.setOnClickListener(v -> connect(name, address));
        if (known) b.setOnLongClickListener(v -> {
            new AlertDialog.Builder(this)
                    .setMessage("Remove " + name + " from this list?")
                    .setPositiveButton("Remove", (d, w) -> { KnownPcs.forget(this, name); showPcs(); })
                    .setNegativeButton("Cancel", null)
                    .show();
            return true;
        });
        pcList.addView(b, spaced(10));
    }

    private void askForAddress() {
        EditText input = new EditText(this);
        input.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_URI);
        input.setHint("192.168.1.20");
        new AlertDialog.Builder(this)
                .setTitle("PC address")
                .setView(input)
                .setPositiveButton("Connect", (d, w) -> {
                    String address = input.getText().toString().trim();
                    if (address.isEmpty()) return;
                    connect(address, address);
                })
                .setNegativeButton("Cancel", null)
                .show();
    }

    private void connect(String name, String address) {
        mayConnect = false;
        wantedName = name;
        wantedAddress = address;
        if (MicService.preferences(this).getBoolean("mic", true)
                && checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
            requestPermissions(Build.VERSION.SDK_INT >= 33
                    ? new String[] {Manifest.permission.RECORD_AUDIO, Manifest.permission.POST_NOTIFICATIONS}
                    : new String[] {Manifest.permission.RECORD_AUDIO}, 1);
            return;
        }
        startForegroundService(new Intent(this, MicService.class)
                .putExtra(MicService.EXTRA_NAME, name)
                .putExtra(MicService.EXTRA_ADDRESS, address));
    }

    @Override public void onRequestPermissionsResult(int code, String[] permissions, int[] results) {
        if (checkSelfPermission(Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED) {
            if (wantedAddress != null) connect(wantedName, wantedAddress);
            return;
        }
        new AlertDialog.Builder(this)
                .setMessage("OpenMic needs the microphone permission to send your voice to the PC.")
                .setPositiveButton("Open settings", (d, w) -> startActivity(new Intent(
                        Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.fromParts("package", getPackageName(), null))))
                .setNegativeButton("Cancel", null)
                .show();
    }

    /** Once only: asks Android not to stop OpenMic to save battery. */
    private void askForBattery() {
        if (MicService.preferences(this).getBoolean("batteryAsked", false)) return;
        MicService.preferences(this).edit().putBoolean("batteryAsked", true).apply();
        if (getSystemService(PowerManager.class).isIgnoringBatteryOptimizations(getPackageName())) return;
        try {
            startActivity(new Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS,
                    Uri.fromParts("package", getPackageName(), null)));
        } catch (ActivityNotFoundException e) {
            try { startActivity(new Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS)); }
            catch (ActivityNotFoundException ignored) { } // this device has no such setting
        }
    }

    // ---- Small view helpers ----------------------------------------------

    private LinearLayout column() {
        LinearLayout l = new LinearLayout(this);
        l.setOrientation(LinearLayout.VERTICAL);
        return l;
    }

    private TextView text(String s, int sp) {
        TextView t = new TextView(this);
        t.setText(s);
        t.setTextColor(getColor(R.color.text));
        t.setTextSize(TypedValue.COMPLEX_UNIT_SP, sp);
        return t;
    }

    private Button pill(CharSequence label, int fill, int ink) {
        Button b = new Button(this);
        b.setText(label);
        b.setAllCaps(false);
        b.setTextSize(TypedValue.COMPLEX_UNIT_SP, 17);
        b.setTextColor(getColor(ink));
        GradientDrawable shape = new GradientDrawable();
        shape.setColor(getColor(fill));
        shape.setCornerRadius(dp(28));
        b.setBackground(new RippleDrawable(ColorStateList.valueOf(0x40FFFFFF), shape, null));
        b.setStateListAnimator(null);
        b.setGravity(Gravity.CENTER);
        b.setMinHeight(dp(56));
        b.setPadding(dp(16), dp(10), dp(16), dp(10));
        return b;
    }

    private Switch option(String label, String key, boolean initially) {
        Switch s = new Switch(this);
        s.setText(label);
        s.setTextSize(TypedValue.COMPLEX_UNIT_SP, 16);
        s.setTextColor(getColor(R.color.text));
        styleSwitch(s);
        s.setMinHeight(dp(56));
        s.setChecked(MicService.preferences(this).getBoolean(key, initially));
        s.setOnCheckedChangeListener((v, on) -> MicService.preferences(this).edit().putBoolean(key, on).apply());
        return s;
    }

    /** The system's own switch is almost invisible on a dark background on some phones. */
    private void styleSwitch(Switch s) {
        StateListDrawable track = new StateListDrawable();
        track.addState(new int[] {android.R.attr.state_checked}, pillShape(R.color.live, 0));
        track.addState(new int[0], pillShape(R.color.quiet, 0));
        s.setTrackDrawable(track);
        s.setTrackTintList(null);
        s.setThumbDrawable(new InsetDrawable(pillShape(R.color.text, dp(24)), dp(4)));
        s.setThumbTintList(null);
        s.setShowText(false);
        s.setSwitchMinWidth(dp(56));
    }

    private GradientDrawable pillShape(int color, int size) {
        GradientDrawable d = new GradientDrawable();
        d.setColor(getColor(color));
        d.setCornerRadius(dp(16));
        if (size > 0) d.setSize(size, size);
        return d;
    }

    private LinearLayout.LayoutParams spaced(int top) {
        LinearLayout.LayoutParams p = new LinearLayout.LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.WRAP_CONTENT);
        p.topMargin = dp(top);
        return p;
    }

    private static void set(TextView t, String s) {
        if (!s.contentEquals(t.getText())) t.setText(s);
    }

    private int dp(int v) {
        return Math.round(v * getResources().getDisplayMetrics().density);
    }
}
