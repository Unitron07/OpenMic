package org.openmic.app;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RadialGradient;
import android.graphics.RectF;
import android.graphics.Shader;
import android.util.DisplayMetrics;
import android.view.View;

/**
 * Mute button surrounded by a ring of bars. New sound enters at the top and travels down both sides,
 * so the ring shows the last second or so of speech. The PC app draws the same ring.
 */
final class LevelRing extends View {
    private static final int HALF = 36;
    private final float[] history = new float[HALF + 1];
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final RectF box = new RectF();
    private boolean live, muted;
    private float glow;
    boolean speaker; // shows a loudspeaker instead of a microphone

    LevelRing(Context c) {
        super(c);
        paint.setStrokeCap(Paint.Cap.ROUND);
        setClickable(true);
        setFocusable(true);
        Feel.shrinks(this, 0.96f);
    }

    void push(float peak, boolean isLive, boolean isMuted) {
        float level = peak <= 0.002f ? 0 : Math.min(1, 1 + (float) (20 * Math.log10(peak)) / 54);
        live = isLive;
        muted = isMuted;
        System.arraycopy(history, 0, history, 1, HALF);
        history[0] = Math.max(level, history[0] * 0.7f);
        setContentDescription(muted ? "Unmute" : "Mute");
        invalidate();
    }

    @Override protected void onMeasure(int widthSpec, int heightSpec) {
        DisplayMetrics screen = getResources().getDisplayMetrics();
        int size = Math.min(MeasureSpec.getSize(widthSpec), Math.round(Math.min(340 * screen.density, screen.heightPixels * 0.34f))); // leaves room for the rest
        setMeasuredDimension(size, size);
    }

    @Override protected void onDraw(Canvas g) {
        float size = getWidth(), c = size / 2;
        float inner = size * 0.30f, start = size * 0.355f, room = size * 0.125f, dot = size * 0.0125f;
        boolean on = live && !muted;

        paint.setStyle(Paint.Style.STROKE);
        paint.setStrokeWidth(dot * 1.7f);
        for (int i = 0; i < HALF * 2; i++) {
            int age = Math.min(i, HALF * 2 - i);
            float fade = 1 - age / (float) HALF;
            float v = on ? history[age] * (0.35f + 0.65f * fade) : 0;
            double angle = Math.PI * i / HALF - Math.PI / 2;
            float dx = (float) Math.cos(angle), dy = (float) Math.sin(angle), to = start + dot * 0.2f + room * v;
            paint.setColor(on ? Feel.mix(color(R.color.quiet), color(R.color.live), Math.min(1, 0.15f + v * 1.6f)) : color(R.color.raised));
            g.drawLine(c + dx * start, c + dy * start, c + dx * to, c + dy * to, paint);
        }

        int fill = color(on ? R.color.live : R.color.surface);
        paint.setStyle(Paint.Style.FILL);
        if (on) {
            glow += (history[0] - glow) * 0.25f;
            float reach = inner * (1.12f + 0.4f * glow);
            paint.setColor(-1); // the colour comes from the gradient
            paint.setShader(new RadialGradient(c, c, reach, new int[] {fill, 0x50000000 | fill & 0xFFFFFF, fill & 0xFFFFFF},
                    new float[] {0, inner / reach * 0.98f, 1}, Shader.TileMode.CLAMP));
            g.drawCircle(c, c, reach, paint);
            paint.setShader(null);
        } else glow = 0;
        paint.setColor(fill);
        g.drawCircle(c, c, inner, paint);
        if (isFocused() && !isInTouchMode()) {
            paint.setStyle(Paint.Style.STROKE);
            paint.setStrokeWidth(size * 0.008f);
            paint.setColor(color(R.color.text));
            g.drawCircle(c, c, inner * 0.93f, paint);
        }
        drawMic(g, c, size * 0.0125f, color(on ? R.color.on_live : R.color.dim), fill);
    }

    private void drawMic(Canvas g, float c, float unit, int ink, int behind) {
        g.save();
        g.translate(c, c);
        g.scale(unit, unit);
        paint.setColor(ink);
        paint.setStyle(Paint.Style.FILL);
        if (speaker) {
            Path p = new Path();
            p.moveTo(-9, -3);
            p.lineTo(-5, -3);
            p.lineTo(0, -8);
            p.lineTo(0, 8);
            p.lineTo(-5, 3);
            p.lineTo(-9, 3);
            p.close();
            g.drawPath(p, paint);
            paint.setStyle(Paint.Style.STROKE);
            paint.setStrokeWidth(2);
            box.set(-4, -4, 4, 4);
            g.drawArc(box, -45, 90, false, paint);
            box.set(-8, -8, 8, 8);
            g.drawArc(box, -45, 90, false, paint);
        } else {
            box.set(-3, -10, 3, 2);
            g.drawRoundRect(box, 3, 3, paint);
            paint.setStyle(Paint.Style.STROKE);
            paint.setStrokeWidth(2);
            box.set(-6, -7, 6, 5);
            g.drawArc(box, 0, 180, false, paint);
            g.drawLine(0, 5, 0, 8.5f, paint);
        }
        if (muted) {
            paint.setColor(behind);
            paint.setStrokeWidth(5);
            g.drawLine(-8, -8, 8, 8, paint);
            paint.setColor(ink);
            paint.setStrokeWidth(2);
            g.drawLine(-8, -8, 8, 8, paint);
        }
        g.restore();
    }

    private int color(int id) { return getContext().getColor(id); }
}
