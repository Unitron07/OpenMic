package org.openmic.app;

import android.animation.ValueAnimator;
import android.content.Context;
import android.content.res.ColorStateList;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.drawable.ColorDrawable;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.RippleDrawable;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.animation.OvershootInterpolator;
import android.widget.CompoundButton;
import android.widget.Switch;

/** One row of settings: an icon, what it does, and a switch whose knob grows as it slides on. */
final class Toggle extends CompoundButton {
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final float dp = getResources().getDisplayMetrics().density;
    private final Drawable icon;
    private final int off, live, line, dim, text, ink, badge;
    private ValueAnimator slide, squeeze;
    private float at; // 0 is off, 1 is on; swings a little past both
    private float held; // 1 while pressed

    Toggle(Context c, String label, int symbol) {
        super(c);
        off = c.getColor(R.color.back);
        live = c.getColor(R.color.live);
        line = c.getColor(R.color.quiet);
        dim = c.getColor(R.color.dim);
        text = c.getColor(R.color.text);
        ink = c.getColor(R.color.on_live);
        badge = c.getColor(R.color.raised);
        icon = c.getDrawable(symbol).mutate();
        setText(label);
        setTextColor(text);
        setTextSize(TypedValue.COMPLEX_UNIT_SP, 16);
        setClickable(true);
        setFocusable(true);
        setGravity(Gravity.CENTER_VERTICAL);
        setMinHeight(Math.round(68 * dp));
        setPadding(Math.round(66 * dp), 0, Math.round(76 * dp), 0);
        setBackground(new RippleDrawable(ColorStateList.valueOf(0x18FFFFFF), null, new ColorDrawable(-1)));
    }

    @Override public void setChecked(boolean on) {
        boolean moved = on != isChecked();
        super.setChecked(on);
        if (!moved) return;
        if (slide != null) slide.cancel();
        if (!isShown()) {
            at = on ? 1 : 0;
            return;
        }
        slide = ValueAnimator.ofFloat(at, on ? 1 : 0).setDuration(280);
        slide.setInterpolator(new OvershootInterpolator(1.6f));
        slide.addUpdateListener(a -> { at = (float) a.getAnimatedValue(); invalidate(); });
        slide.start();
    }

    @Override public boolean performClick() {
        boolean done = super.performClick();
        Feel.toggle(this, isChecked());
        return done;
    }

    @Override public void setPressed(boolean pressed) {
        boolean changed = pressed != isPressed();
        super.setPressed(pressed);
        if (!changed) return;
        if (squeeze != null) squeeze.cancel();
        squeeze = ValueAnimator.ofFloat(held, pressed ? 1 : 0).setDuration(120);
        squeeze.addUpdateListener(a -> { held = (float) a.getAnimatedValue(); invalidate(); });
        squeeze.start();
    }

    @Override protected void onDraw(Canvas g) {
        super.onDraw(g);
        float middle = getHeight() / 2f, lit = Math.max(0, Math.min(1, at));

        float r = 19 * dp, cx = 16 * dp + r;
        paint.setStyle(Paint.Style.FILL);
        paint.setColor(Feel.mix(badge, 0x33000000 | live & 0xFFFFFF, lit));
        g.drawCircle(cx, middle, r, paint);
        int half = Math.round(10.5f * dp);
        icon.setBounds(Math.round(cx) - half, Math.round(middle) - half, Math.round(cx) + half, Math.round(middle) + half);
        icon.setTint(Feel.mix(dim, live, lit));
        icon.draw(g);

        float w = 52 * dp, h = 31 * dp, x = getWidth() - 16 * dp - w, y = middle - h / 2, edge = 2 * dp;
        paint.setColor(off);
        g.drawRoundRect(x, y, x + w, y + h, h / 2, h / 2, paint);
        paint.setStyle(Paint.Style.STROKE);
        paint.setStrokeWidth(edge);
        paint.setColor(line);
        g.drawRoundRect(x + edge / 2, y + edge / 2, x + w - edge / 2, y + h - edge / 2, h / 2, h / 2, paint);
        paint.setStyle(Paint.Style.FILL);
        paint.setColor(live);
        paint.setAlpha(Math.round(255 * lit));
        g.drawRoundRect(x, y, x + w, y + h, h / 2, h / 2, paint);

        float knob = (8 + 4 * lit + 1.5f * held) * dp, from = x + h / 2, kx = from + (w - h) * at;
        paint.setColor(Feel.mix(dim, text, lit));
        paint.setShadowLayer(3 * dp * lit, 0, dp, 0x50000000);
        g.drawCircle(kx, middle, knob, paint);
        paint.clearShadowLayer();
        if (lit > 0.3f) { // a tick
            paint.setStyle(Paint.Style.STROKE);
            paint.setStrokeCap(Paint.Cap.ROUND);
            paint.setStrokeJoin(Paint.Join.ROUND);
            paint.setStrokeWidth(2 * dp);
            paint.setColor(ink);
            paint.setAlpha(Math.round(255 * (lit - 0.3f) / 0.7f));
            float s = dp * lit;
            g.drawLine(kx - 4.5f * s, middle + 0.2f * s, kx - 1.4f * s, middle + 3.3f * s, paint);
            g.drawLine(kx - 1.4f * s, middle + 3.3f * s, kx + 4.6f * s, middle - 3.2f * s, paint);
        }
    }

    @Override public CharSequence getAccessibilityClassName() { return Switch.class.getName(); }
}
