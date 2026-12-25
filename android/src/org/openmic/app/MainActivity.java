package org.openmic.app;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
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
import android.provider.Settings;
import android.text.InputType;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup.LayoutParams;
import android.view.WindowInsets;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.Switch;
import android.widget.TextView;

import java.util.Map;
import java.util.TreeMap;

public final class MainActivity extends Activity {
    private final Handler handler = new Handler(Looper.getMainLooper());
    private final Map<String, String> found = new TreeMap<>(); // address to name
    private Discovery discovery;

    private LinearLayout pickView, liveView, pcList;
    private TextView searching, liveTitle, liveDetail;
    private LevelRing ring;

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
        Button manual = pill("Enter the PC's address", R.color.surface, R.color.text);
        manual.setOnClickListener(v -> askForAddress());
        pickView.addView(manual, spaced(16));
        Switch noise = new Switch(this);
        noise.setText("Reduce background noise");
        noise.setTextSize(TypedValue.COMPLEX_UNIT_SP, 16);
        noise.setMinHeight(dp(56));
        noise.setChecked(MicService.preferences(this).getBoolean("noise", true));
        noise.setOnCheckedChangeListener((v, on) -> MicService.preferences(this).edit().putBoolean("noise", on).apply());
        pickView.addView(noise, spaced(16));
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
    }

    @Override protected void onStart() {
        super.onStart();
        discovery = new Discovery((name, address) -> handler.post(() -> {
            if (!name.equals(found.put(address, name))) showPcs();
        }));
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
        pickView.setVisibility(live ? View.GONE : View.VISIBLE);
        liveView.setVisibility(live ? View.VISIBLE : View.GONE);
        if (!live) return;

        String pc = MicService.pcName, title, detail;
        switch (s) {
            case STREAMING:
                title = MicService.muted ? "Muted" : "Microphone is live";
                detail = "Connected to " + pc + ". Tap the ring to " + (MicService.muted ? "unmute" : "mute") + ". You can turn the screen off.";
                break;
            case WAITING_FOR_APPROVAL:
                title = "Allow this phone on your PC";
                detail = "Click Allow in the OpenMic window on " + pc + ".";
                break;
            case BLOCKED:
                title = "Blocked by the PC";
                detail = pc + " refused this phone. Press Stop, then try again if that was a mistake.";
                break;
            case BUSY:
                title = "PC is busy";
                detail = "Another phone is using " + pc + ". This phone will connect when it is free.";
                break;
            case MIC_ERROR:
                title = "Microphone unavailable";
                detail = "Another app may be using it. Press Stop, then try again.";
                break;
            default:
                title = "Connecting to " + pc;
                detail = "Check that OpenMic is open on the PC, that both are on the same network, and that Windows Firewall allows it.";
        }
        set(liveTitle, title);
        set(liveDetail, detail);
        float peak = MicService.peak;
        MicService.peak = 0;
        ring.push(peak, s == MicService.State.STREAMING, MicService.muted);
    }

    private void showPcs() {
        pcList.removeAllViews();
        searching.setText(found.isEmpty()
                ? "Looking for your PC. Open OpenMic on it and use the same Wi-Fi network."
                : "Tap your PC to use this phone as its microphone.");
        for (Map.Entry<String, String> e : found.entrySet()) {
            Button b = pill(e.getValue() + "\n" + e.getKey(), R.color.live, R.color.on_live);
            b.setOnClickListener(v -> connect(e.getValue(), e.getKey()));
            pcList.addView(b, spaced(8));
        }
    }

    private void askForAddress() {
        EditText input = new EditText(this);
        input.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_URI);
        input.setHint("192.168.1.20");
        input.setText(MicService.preferences(this).getString("address", ""));
        new AlertDialog.Builder(this)
                .setTitle("PC address")
                .setMessage("The address is shown in the OpenMic window on your PC.")
                .setView(input)
                .setPositiveButton("Connect", (d, w) -> {
                    String address = input.getText().toString().trim();
                    if (address.isEmpty()) return;
                    MicService.preferences(this).edit().putString("address", address).apply();
                    connect(address, address);
                })
                .setNegativeButton("Cancel", null)
                .show();
    }

    private void connect(String name, String address) {
        wantedName = name;
        wantedAddress = address;
        if (checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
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

    private Button pill(String label, int fill, int ink) {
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
