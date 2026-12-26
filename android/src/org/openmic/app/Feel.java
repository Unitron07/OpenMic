package org.openmic.app;

import android.annotation.SuppressLint;
import android.os.Build;
import android.view.HapticFeedbackConstants;
import android.view.MotionEvent;
import android.view.View;
import android.view.animation.OvershootInterpolator;

/** How things respond to a finger: a short vibration, and shrinking a little while pressed. */
final class Feel {
    private Feel() {}

    /** Follows the phone's own setting for vibrating on touch. */
    static void press(View v) { v.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY); }

    static void toggle(View v, boolean on) {
        v.performHapticFeedback(Build.VERSION.SDK_INT >= 34 ? on ? HapticFeedbackConstants.TOGGLE_ON : HapticFeedbackConstants.TOGGLE_OFF
                : HapticFeedbackConstants.VIRTUAL_KEY);
    }

    @SuppressLint("ClickableViewAccessibility") // only watches; the view still handles the click itself
    static void shrinks(View v, float to) {
        v.setOnTouchListener((view, e) -> {
            int a = e.getActionMasked();
            if (a == MotionEvent.ACTION_DOWN) view.animate().scaleX(to).scaleY(to).setDuration(90).setInterpolator(null);
            else if (a == MotionEvent.ACTION_UP || a == MotionEvent.ACTION_CANCEL)
                view.animate().scaleX(1).scaleY(1).setDuration(260).setInterpolator(new OvershootInterpolator(2.5f));
            return false;
        });
    }

    static int mix(int a, int b, float t) {
        t = Math.max(0, Math.min(1, t));
        int out = 0;
        for (int shift = 0; shift <= 24; shift += 8) {
            int x = a >>> shift & 255, y = b >>> shift & 255;
            out |= Math.round(x + (y - x) * t) << shift;
        }
        return out;
    }
}
