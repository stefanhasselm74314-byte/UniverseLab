package de.universelab.chatarchiv;

import java.util.concurrent.CancellationException;
import java.util.function.BooleanSupplier;
import java.util.regex.Pattern;

/** Per-conversation coverage of the finding rules, independent of display pagination. */
final class ResearchScan {
    private static final Pattern BREAK = Pattern.compile("\\R");
    final boolean full;
    private final BooleanSupplier stopped;
    int visited;
    int partial;

    ResearchScan(boolean full, BooleanSupplier stopped) {
        this.full = full;
        this.stopped = stopped;
    }

    int first(int size) { return full ? 0 : Math.max(0, size - 350); }

    String text(String body) {
        return !full && body.length() > 120000 ? body.substring(body.length() - 120000) : body;
    }

    void checkpoint() {
        if (stopped.getAsBoolean() || Thread.currentThread().isInterrupted())
            throw new CancellationException();
    }

    Iterable<String> lines(String text) {
        return () -> BREAK.splitAsStream(text).iterator();
    }
}
