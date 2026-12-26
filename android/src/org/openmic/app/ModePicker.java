package org.openmic.app;

import android.animation.ValueAnimator;
import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.Typeface;
import android.graphics.drawable.Drawable;
import android.os.Build;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.HapticFeedbackConstants;
import android.view.animation.OvershootInterpolator;
import android.widget.LinearLayout;
import android.widget.TextView;

/** Chooses between microphone, both and speaker, with a highlight that slides to the chosen one. */
final class ModePicker extends LinearLayout {
    static final int NONE = -1, MIC = 0, BOTH = 1, SPEAKER = 2;

    interface Listener { void chosen(int mode); }

    private static final String[] NAMES = {"Mic", "Mic + Speaker", "Speaker"};
    private static final float[] SHARES = {1, 1.4f, 1};
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final TextView[] parts = new TextView[NAMES.length];
    private final Drawable mic, speaker;
    private final float dp = getResources().getDisplayMetrics().density, gap = 5 * dp;
    private final int back, live, idle, ink;
    private ValueAnimator slide;
    private int mode = NONE;
    private float left, right; // of the highlight

    ModePicker(Context c, Listener listener) {
        super(c);
        back = c.getColor(R.color.surface);
        live = c.getColor(R.color.live);
        idle = c.getColor(R.color.dim);
        ink = c.getColor(R.color.on_live);
        mic = c.getDrawable(R.drawable.mic).mutate();
        speaker = c.getDrawable(R.drawable.speaker).mutate();
        setWillNotDraw(false);
        for (int i = 0; i < parts.length; i++) {
            int chosen = i;
            TextView t = parts[i] = new TextView(c);
            t.setText(NAMES[i]);
            t.setGravity(Gravity.CENTER_HORIZONTAL | Gravity.BOTTOM);
            t.setMaxLines(1);
            t.setTypeface(Typeface.create("sans-serif-medium", Typeface.NORMAL));
            t.setAutoSizeTextTypeUniformWithConfiguration(9, 14, 1, TypedValue.COMPLEX_UNIT_SP); // shrinks with large system fonts
            t.setPadding(Math.round(8 * dp), Math.round(38 * dp), Math.round(8 * dp), Math.round(13 * dp));
            t.setTextColor(idle);
            t.setFocusable(true);
            t.setOnClickListener(v -> {
                v.performHapticFeedback(Build.VERSION.SDK_INT >= 34 ? HapticFeedbackConstants.SEGMENT_TICK : HapticFeedbackConstants.VIRTUAL_KEY);
                listener.chosen(chosen);
            });
            addView(t, new LayoutParams(0, Math.round(74 * dp), SHARES[i]));
        }
    }

    void show(int next) {
        if (next == mode) return;
        boolean jump = mode == NONE || next == NONE || !isShown() || getWidth() == 0;
        mode = next;
        for (int i = 0; i < parts.length; i++) {
            parts[i].setSelected(i == mode);
            parts[i].setTextColor(i == mode ? ink : idle);
        }
        if (slide != null) slide.cancel();
        slide = null;
        if (!jump) {
            float l = left, r = right;
            slide = ValueAnimator.ofFloat(0, 1).setDuration(320);
            slide.setInterpolator(new OvershootInterpolator(0.9f));
            slide.addUpdateListener(a -> {
                float t = (float) a.getAnimatedValue();
                left = Math.max(0, l + (parts[next].getLeft() - l) * t);
                right = Math.min(getWidth(), r + (parts[next].getRight() - r) * t);
                invalidate();
            });
            slide.start();
        }
        invalidate();
    }

    @Override protected void onDraw(Canvas g) {
        float h = getHeight(), round = 26 * dp;
        paint.setColor(back);
        g.drawRoundRect(0, 0, getWidth(), h, round, round, paint);
        if (mode != NONE) {
            if (slide == null || !slide.isRunning()) {
                left = parts[mode].getLeft();
                right = parts[mode].getRight();
            }
            paint.setColor(live);
            paint.setShadowLayer(7 * dp, 0, 2 * dp, 0x55000000 | live & 0xFFFFFF);
            g.drawRoundRect(left + gap, gap, right - gap, h - gap, round - gap, round - gap, paint);
            paint.clearShadowLayer();
        }
        for (int i = 0; i < parts.length; i++) {
            float c = (parts[i].getLeft() + parts[i].getRight()) / 2f, apart = i == BOTH ? 12.5f * dp : 0;
            int color = i == mode ? ink : idle;
            if (i != SPEAKER) icon(g, mic, c - apart, color);
            if (i != MIC) icon(g, speaker, c + apart, color);
        }
    }

    private void icon(Canvas g, Drawable d, float c, int color) {
        int half = Math.round(11 * dp), x = Math.round(c), y = Math.round(26 * dp);
        d.setBounds(x - half, y - half, x + half, y + half);
        d.setTint(color);
        d.draw(g);
    }
}
