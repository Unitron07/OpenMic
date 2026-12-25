package org.openmic.app;

/**
 * Keeps the mute buttons of the phone and the PC the same. Every change gets the next number, and the higher number
 * wins. If both changed at once, the PC wins.
 */
final class MuteSync {
    int revision;
    boolean muted;

    /** For a new connection. The PC does the same, so if either is muted, both are. */
    void start(boolean now) {
        muted = now;
        revision = now ? 1 : 0;
    }

    /** Takes in the state of the phone's own button. True if it changed. */
    boolean changed(boolean now) {
        if (now == muted) return false;
        muted = now;
        revision++;
        return true;
    }

    /** Takes in the PC's state. True if the PC is behind and has to be told. */
    boolean receive(int theirs, boolean value, boolean now) {
        changed(now);
        if (theirs < revision) return true;
        revision = theirs;
        muted = value;
        return false;
    }
}
