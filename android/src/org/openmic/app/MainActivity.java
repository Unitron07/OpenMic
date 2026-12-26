package org.openmic.app;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.ActivityNotFoundException;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.res.ColorStateList;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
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
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup.LayoutParams;
import android.view.WindowInsets;
import android.view.WindowManager;
import android.widget.EditText;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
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
    private ModePicker mode;
    private View stop;
    private Card options;
    private TextView searching, liveTitle, liveDetail;
    private LevelRing ring;
    private Toggle noise, echo, auto, awake;

    private String wantedName, wantedAddress;
    private int wantedMode;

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
        pickView.addView(row("Add A PC By Address", null, R.drawable.add, false, v -> askForAddress()), spaced(12));
        root.addView(pickView);

        liveView = column();
        liveView.setGravity(Gravity.CENTER_HORIZONTAL);
        ring = new LevelRing(this);
        ring.setOnClickListener(v -> {
            if (MicService.useMic) MicService.muted = !MicService.muted;
            else MicService.speakerMuted = !MicService.speakerMuted;
            Feel.toggle(v, !(MicService.useMic ? MicService.muted : MicService.speakerMuted));
            refresh();
        });
        LinearLayout.LayoutParams middle = new LinearLayout.LayoutParams(LayoutParams.WRAP_CONTENT, LayoutParams.WRAP_CONTENT);
        middle.topMargin = dp(8);
        liveView.addView(ring, middle);
        liveTitle = text("", 24);
        liveTitle.setTypeface(Typeface.create("sans-serif-medium", Typeface.NORMAL));
        liveTitle.setGravity(Gravity.CENTER);
        liveView.addView(liveTitle, spaced(8));
        liveDetail = text("", 16);
        liveDetail.setTextColor(getColor(R.color.dim));
        liveDetail.setGravity(Gravity.CENTER);
        liveView.addView(liveDetail, spaced(4));
        root.addView(liveView);

        mode = new ModePicker(this, this::choose);
        root.addView(mode, spaced(20));
        stop = stopButton();
        root.addView(stop, spaced(12));
        options = new Card(this);
        root.addView(options, spaced(12));

        noise = option("Reduce Background Noise", R.drawable.noise, "noise", true);
        noise.setOnCheckedChangeListener((v, on) -> {
            MicService.preferences(this).edit().putBoolean("noise", on).apply();
            MicService.reduceNoise = on;
        });
        options.addView(noise);
        echo = option("Cancel Echo", R.drawable.echo, "echo", true);
        echo.setOnCheckedChangeListener((v, on) -> {
            MicService.preferences(this).edit().putBoolean("echo", on).apply();
            MicService.cancelEcho = on;
        });
        options.addView(echo);
        auto = option("Connect Automatically", R.drawable.auto, "auto", false);
        options.addView(auto);
        awake = option("Keep Screen On", R.drawable.awake, "awake", false);
        awake.setOnCheckedChangeListener((v, on) -> {
            MicService.preferences(this).edit().putBoolean("awake", on).apply();
            if (on) askForBattery();
        });
        options.addView(awake);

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
        boolean hold = live && awake.isChecked();
        if (hold != screenHeld) {
            screenHeld = hold;
            if (hold) getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
            else getWindow().clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        }
        pickView.setVisibility(live ? View.GONE : View.VISIBLE);
        liveView.setVisibility(live ? View.VISIBLE : View.GONE);
        stop.setVisibility(live ? View.VISIBLE : View.GONE);
        if (!live) options.show(auto, awake);
        else if (!MicService.useMic) options.show();
        else if (MicService.useSpeaker && MicService.echoPossible) options.show(noise, echo);
        else options.show(noise);
        boolean mic = live ? MicService.useMic : MicService.preferences(this).getBoolean("mic", true);
        boolean speaker = live ? MicService.useSpeaker : !mic || MicService.preferences(this).getBoolean("speaker", false);
        mode.show(mic && speaker ? ModePicker.BOTH : mic ? ModePicker.MIC : speaker ? ModePicker.SPEAKER : ModePicker.NONE);
        boolean muted = mic ? MicService.muted : MicService.speakerMuted;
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
                title = !mic && !speaker ? "Speaker off" : muted ? "Muted" : mic ? "Live" : MicService.playing ? "Playing" : "Connected";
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
        ring.speaker = !mic;
        float peak = MicService.peak;
        MicService.peak = 0;
        ring.push(peak, s == MicService.State.STREAMING && (mic || speaker), muted);
    }

    private void showPcs() {
        pcList.removeAllViews();
        Map<String, String> known = KnownPcs.all(this);
        for (Map.Entry<String, String> e : found.entrySet()) {
            boolean cable = e.getKey().equals(Link.USB);
            addPc(e.getValue(), e.getKey(), cable ? "USB" : null, true, known.containsValue(e.getValue()));
        }
        boolean waiting = false;
        for (Map.Entry<String, String> e : known.entrySet()) {
            // Also skips a PC that was found by name at a new address.
            if (found.containsKey(e.getKey()) || foundOnNetwork(e.getValue())) continue;
            addPc(e.getValue(), e.getKey(), "Offline", false, true);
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

    private void addPc(String name, String address, String note, boolean online, boolean known) {
        String second = address.equals(Link.USB) ? note : note == null ? address : address + "  \u00b7  " + note;
        View b = row(name, second, R.drawable.pc, online, v -> connect(name, address));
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
                .setTitle("PC Address")
                .setView(input)
                .setPositiveButton("Connect", (d, w) -> {
                    String address = input.getText().toString().trim();
                    if (address.isEmpty()) return;
                    connect(address, address);
                })
                .setNegativeButton("Cancel", null)
                .show();
    }

    private void choose(int chosen) {
        boolean mic = chosen != ModePicker.SPEAKER, speaker = chosen != ModePicker.MIC;
        if (mic && MicService.state != MicService.State.IDLE
                && checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
            wantedMode = chosen;
            requestPermissions(new String[] {Manifest.permission.RECORD_AUDIO}, 2);
            return;
        }
        MicService.setMode(this, mic, speaker);
        refresh();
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
            if (code == 2) choose(wantedMode);
            else if (wantedAddress != null) connect(wantedName, wantedAddress);
            return;
        }
        new AlertDialog.Builder(this)
                .setMessage("OpenMic needs the microphone permission to send your voice to the PC.")
                .setPositiveButton("Open Settings", (d, w) -> startActivity(new Intent(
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

    /** A box to tap, with an icon and one or two lines. The bright ones are ready to be used. */
    private View row(String first, String second, int symbol, boolean bright, View.OnClickListener action) {
        int ink = getColor(bright ? R.color.on_live : R.color.text), faint = bright ? ink : getColor(R.color.dim);
        LinearLayout box = box(bright, action);
        box.setPadding(dp(16), dp(second == null ? 13 : 18), dp(16), dp(second == null ? 13 : 18));
        ImageView icon = icon(symbol, faint);
        GradientDrawable badge = new GradientDrawable();
        badge.setShape(GradientDrawable.OVAL);
        badge.setColor(bright ? 0x22000000 : getColor(R.color.raised));
        icon.setBackground(badge);
        int size = dp(second == null ? 38 : 44), inside = dp(second == null ? 9 : 10);
        icon.setPadding(inside, inside, inside, inside);
        box.addView(icon, new LinearLayout.LayoutParams(size, size));
        LinearLayout lines = column();
        lines.setPadding(dp(16), 0, dp(8), 0);
        TextView top = text(first, second == null ? 16 : 19);
        top.setTextColor(ink);
        if (second != null) top.setTypeface(Typeface.create("sans-serif-medium", Typeface.NORMAL));
        lines.addView(top);
        if (second != null) {
            TextView bottom = text(second, 14);
            bottom.setTextColor(faint);
            lines.addView(bottom, spaced(1));
        }
        box.addView(lines, new LinearLayout.LayoutParams(0, LayoutParams.WRAP_CONTENT, 1));
        if (second != null) box.addView(icon(R.drawable.next, faint), new LinearLayout.LayoutParams(dp(22), dp(22)));
        return box;
    }

    private View stopButton() {
        LinearLayout box = box(false, v -> stopService(new Intent(this, MicService.class)));
        box.setGravity(Gravity.CENTER);
        box.setMinimumHeight(dp(60));
        box.addView(icon(R.drawable.stop, getColor(R.color.live)), new LinearLayout.LayoutParams(dp(24), dp(24)));
        TextView label = text("Stop", 17);
        label.setTypeface(Typeface.create("sans-serif-medium", Typeface.NORMAL));
        label.setPadding(dp(6), 0, dp(8), 0);
        box.addView(label);
        return box;
    }

    private LinearLayout box(boolean bright, View.OnClickListener action) {
        LinearLayout box = new LinearLayout(this);
        box.setGravity(Gravity.CENTER_VERTICAL);
        GradientDrawable shape = new GradientDrawable();
        shape.setColor(getColor(bright ? R.color.live : R.color.surface));
        shape.setCornerRadius(dp(26));
        box.setBackground(new RippleDrawable(ColorStateList.valueOf(0x28FFFFFF), shape, null));
        box.setFocusable(true);
        box.setOnClickListener(v -> {
            Feel.press(v);
            action.onClick(v);
        });
        Feel.shrinks(box, 0.97f);
        return box;
    }

    private ImageView icon(int symbol, int color) {
        ImageView v = new ImageView(this);
        v.setImageResource(symbol);
        v.setColorFilter(color);
        return v;
    }

    private Toggle option(String label, int symbol, String key, boolean initially) {
        Toggle s = new Toggle(this, label, symbol);
        s.setChecked(MicService.preferences(this).getBoolean(key, initially));
        s.setOnCheckedChangeListener((v, on) -> MicService.preferences(this).edit().putBoolean(key, on).apply());
        return s;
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
