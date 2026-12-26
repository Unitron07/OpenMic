package org.openmic.app;

/**
 * Keeps one switch, such as mute, the same on the phone and the PC. Every change gets the next number, and the higher
 * number wins. If both changed at once, the PC wins.
 */
final class SwitchSync {
    int revision;
    boolean on;

    /** For a new connection. The first number decides which side wins if they differ. */
    void start(boolean now, int first) {
        on = now;
        revision = first;
    }

    /** Takes in the state of the phone's own switch. True if it changed. */
    boolean changed(boolean now) {
        if (now == on) return false;
        on = now;
        revision++;
        return true;
    }

    /** Takes in the PC's state. True if the PC is behind and has to be told. */
    boolean receive(int theirs, boolean value, boolean now) {
        changed(now);
        if (theirs < revision) return true;
        revision = theirs;
        on = value;
        return false;
    }
}
