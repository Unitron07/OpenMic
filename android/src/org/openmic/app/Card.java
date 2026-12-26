package org.openmic.app;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.drawable.GradientDrawable;
import android.view.View;
import android.widget.LinearLayout;

/** Rounded box around rows, with a thin line between those that are visible. */
final class Card extends LinearLayout {
    private final Paint paint = new Paint();
    private final float dp = getResources().getDisplayMetrics().density;

    Card(Context c) {
        super(c);
        setOrientation(VERTICAL);
        GradientDrawable shape = new GradientDrawable();
        shape.setColor(c.getColor(R.color.surface));
        shape.setCornerRadius(26 * dp);
        setBackground(shape);
        setClipToOutline(true);
        paint.setColor(c.getColor(R.color.raised));
        paint.setStrokeWidth(dp);
    }

    /** Shows only these rows, and nothing at all if there are none. */
    void show(View... rows) {
        for (int i = 0; i < getChildCount(); i++) {
            boolean wanted = false;
            for (View r : rows) wanted |= r == getChildAt(i);
            getChildAt(i).setVisibility(wanted ? VISIBLE : GONE);
        }
        setVisibility(rows.length > 0 ? VISIBLE : GONE);
    }

    @Override protected void dispatchDraw(Canvas g) {
        super.dispatchDraw(g);
        boolean first = true;
        for (int i = 0; i < getChildCount(); i++) {
            View v = getChildAt(i);
            if (v.getVisibility() != VISIBLE) continue;
            if (!first) g.drawLine(66 * dp, v.getTop(), getWidth() - 16 * dp, v.getTop(), paint);
            first = false;
        }
    }
}
