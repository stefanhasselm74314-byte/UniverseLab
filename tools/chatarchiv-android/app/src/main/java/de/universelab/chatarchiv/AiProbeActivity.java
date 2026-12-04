package de.universelab.chatarchiv;

import android.app.Activity;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import com.google.common.util.concurrent.ListenableFuture;
import com.google.mlkit.genai.common.FeatureStatus;
import com.google.mlkit.genai.prompt.GenerateContentResponse;
import com.google.mlkit.genai.prompt.Generation;
import com.google.mlkit.genai.prompt.java.GenerativeModelFutures;
import java.util.concurrent.ExecutionException;
import java.util.function.Consumer;

/** Foreground device diagnostic using only a constant, non-archive prompt. */
public final class AiProbeActivity extends Activity {
    private static final String PROMPT = "Welcher Wochentag folgt auf Montag? Antworte mit genau einem deutschen Wort.";
    private final Handler main = new Handler(Looper.getMainLooper());
    private GenerativeModelFutures model;
    private ListenableFuture<?> active;
    private TextView result;
    private Button start;
    private String phase;
    private final Runnable timeout = () -> cancel("Zeitlimit erreicht");

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        LinearLayout root = Ui.column(this, 16);
        setContentView(root);
        Ui.applySystemBarInsets(root);
        ScrollView scroll = new ScrollView(this);
        LinearLayout panel = Ui.column(this, 2);
        root.addView(scroll, Ui.fillRemaining());
        scroll.addView(panel);
        panel.addView(Ui.text(this, "KI-Gerätetest", 24, true));
        panel.addView(Ui.text(this, "Der Test fragt den Modellstatus ab. Bei Verfügbarkeit sendet er folgenden Beispielsatz an das Modell auf diesem Gerät.", 16, false));
        panel.addView(Ui.text(this, PROMPT, 17, true));
        start = Ui.button(this, "Gerät prüfen");
        start.setOnClickListener(view -> {
            if (active == null) runProbe(); else cancel("Manuell abgebrochen");
        });
        panel.addView(start);
        result = Ui.text(this, "", 16, false);
        result.setTextIsSelectable(true);
        panel.addView(result);
        result.setText(state == null ? header() + "Bereit." : state.getString("report", header()+"Bereit."));
        Button copy = Ui.button(this, "Diagnose kopieren");
        panel.addView(copy);
        copy.setOnClickListener(v -> {
            ClipboardManager manager = getSystemService(ClipboardManager.class);
            if (manager != null) manager.setPrimaryClip(ClipData.newPlainText("KI-Gerätetest", result.getText()));
        });
    }

    private String header() {
        return "ChatArchiv 0.5.23 · ML Kit Prompt beta5\n" + Build.MANUFACTURER + " " + Build.MODEL
                + " · Android " + Build.VERSION.RELEASE + " (API " + Build.VERSION.SDK_INT + ")\n\n";
    }

    private void runProbe() {
        phase = "Modellstatus";
        result.setText(header() + "Modellstatus wird abgefragt …");
        start.setText("Abbrechen");
        try {
            if (model == null) model = GenerativeModelFutures.from(Generation.INSTANCE.getClient());
            await(model.checkStatus(), 30000, this::onStatus);
        } catch (RuntimeException | LinkageError error) { failed(error); }
    }

    private void onStatus(int status) {
        String explanation = statusBarrier(status);
        if (explanation != null) {
            finishReport(explanation + "\nTestanfrage nicht ausgeführt.");
            return;
        }
        phase = "Testanfrage (Modell verfügbar)";
        result.setText(header() + "Modell verfügbar. Testanfrage läuft …");
        await(model.generateContent(PROMPT), 90000, this::onResponse);
    }

    static String statusBarrier(int status) {
        switch (status) {
            case FeatureStatus.AVAILABLE: return null;
            case FeatureStatus.UNAVAILABLE: return "Der direkte Modellzugriff ist derzeit auf diesem Gerät nicht verfügbar.";
            case FeatureStatus.DOWNLOADABLE: return "Das Modell ist zum Download verfügbar. Der Test hat keinen Download angefordert.";
            case FeatureStatus.DOWNLOADING: return "Der Modelldownload läuft. Nach Abschluss erneut prüfen.";
            default: return "Unbekannter Modellstatus (" + status + ").";
        }
    }

    private void onResponse(GenerateContentResponse response) {
        String text = response.getCandidates().isEmpty() ? null : response.getCandidates().get(0).getText();
        if (text == null || text.trim().isEmpty()) {
            finishReport("Modell verfügbar. Die Anfrage lieferte keinen Antworttext.");
            return;
        }
        finishReport("Modell verfügbar. Lokale Textantwort erhalten.\n\nAntwort: " + text
                + "\n\nErwartetes Wort: Dienstag");
    }

    private <T> void await(ListenableFuture<T> request, long limit, Consumer<T> next) {
        active = request;
        main.postDelayed(timeout, limit);
        request.addListener(() -> {
            if (request != active) return;
            main.removeCallbacks(timeout);
            active = null;
            try { next.accept(request.get()); }
            catch (ExecutionException error) { failed(error.getCause() == null ? error : error.getCause()); }
            catch (InterruptedException error) { Thread.currentThread().interrupt(); failed(error); }
            catch (RuntimeException | LinkageError error) { failed(error); }
        }, command -> main.post(command));
    }

    private void failed(Throwable error) {
        finishReport(phase + " fehlgeschlagen.\n" + error.getClass().getSimpleName() + " · "
                + (error.getMessage() == null ? "Ohne weitere Angaben" : error.getMessage()));
    }

    private void finishReport(String message) {
        main.removeCallbacks(timeout);
        start.setText("Erneut prüfen");
        result.setText(header() + message);
    }

    private void cancel(String reason) {
        if (active == null) return;
        ListenableFuture<?> pending = active;
        active = null;
        pending.cancel(true);
        finishReport(phase + " · " + reason + ".");
    }

    @Override protected void onStop() {
        cancel("Beim Verlassen angehalten");
        super.onStop();
    }

    @Override protected void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);
        state.putString("report", active == null ? result.getText().toString() : header() + "Prüfung unterbrochen. Bitte erneut starten.");
    }
}
