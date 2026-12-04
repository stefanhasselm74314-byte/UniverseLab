package de.universelab.chatarchiv;

import android.app.Activity;
import android.app.AlertDialog;
import android.app.Dialog;
import android.content.ClipData;
import android.content.Intent;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.text.Editable;
import android.text.TextWatcher;
import android.util.DisplayMetrics;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.view.Window;
import android.view.inputmethod.InputMethodManager;
import android.content.Context;
import android.database.Cursor;
import android.provider.DocumentsContract;
import android.provider.OpenableColumns;
import android.widget.Button;
import android.widget.BaseAdapter;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ListView;
import android.widget.ScrollView;
import android.widget.TextView;

import java.io.IOException;
import java.io.OutputStream;
import java.time.LocalDate;
import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.Deque;
import java.util.HashSet;
import java.util.Set;
import java.util.TreeSet;
import java.util.List;
import java.util.Locale;
import java.util.TreeMap;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.concurrent.atomic.AtomicBoolean;

public final class MainActivity extends Activity {
    private static final int RESTORE_BACKUP = 810;
    private static final int PICK_JSON = 801;
    private static final int PICK_FOLDER = 802;
    private static final int PICK_ZIP = 803;
    private static final int PICK_JSON_FOLDER = 804;
    private static final int SAVE_ARCHIVE = 806;
    private static final int PICK_SCAN_TREE = 807;
    private static final int SAVE_COMPLETE_BACKUP = 808;
    private static final int VERIFY_COMPLETE_BACKUP = 809;
    private static final int MAX_JSON_CHOICES = 2000;
    // Read-only preview only: never hash entire exports or read huge media payloads.
    private static final int MAX_COPY_CHECK_GROUPS = 8;
    private static final long MAX_COPY_CHECK_FILE_BYTES = 32L * 1024 * 1024;
    private static final long MAX_COPY_CHECK_TOTAL_BYTES = 128L * 1024 * 1024;
    private static final String PREFS = "chatarchiv-import";
    private static final String FOLDER_PREF = "read-only-tree-uri";
    private static final String SCAN_FOLDERS_PREF = "authorized-scan-tree-uris";

    private ChatStore store;
    private final ExecutorService importWorker = Executors.newSingleThreadExecutor();
    private final ExecutorService searchWorker = Executors.newSingleThreadExecutor();
    private final Handler handler = new Handler(Looper.getMainLooper());
    private final AtomicInteger searchVersion = new AtomicInteger();
    private final AtomicBoolean cancelStorageScan = new AtomicBoolean();
    private final List<ChatStore.Entry> displayed = new ArrayList<>();
    private ChatAdapter adapter;
    private TextView status;
    private TextView counts;
    private TextView firstRunHint;
    private EditText search;
    private Button cancelScanButton;
    private String category = ChatStore.PROJECT;
    private String importSummary = "";
    private boolean importing;

    private static final class ScanFolder {
        final Uri tree;
        final String documentId;
        final String relativePath;
        final int depth;
        final ScanRootStats root;

        ScanFolder(Uri tree, String documentId, String relativePath, int depth, ScanRootStats root) {
            this.tree = tree;
            this.documentId = documentId;
            this.relativePath = relativePath;
            this.depth = depth;
            this.root = root;
        }
    }

    private static final class ScanRootStats {
        final String label;
        int folders;
        int files;
        int json;
        int zips;
        int unreadable;

        ScanRootStats(String label) { this.label = label; }
    }

    private static final class JsonChoice {
        final String name;
        final Uri uri;

        JsonChoice(String name, Uri uri) {
            this.name = name;
            this.uri = uri;
        }
    }

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        if (getPackageName().endsWith(".aicoreqa23") && !ChatStore.archiveRoot(this).exists()) {
            showRestoreStart("Für den KI-Gerätetest kannst du sofort starten. Zum Öffnen des Archivs wähle dein ChatArchiv-Vollbackup.");
            return;
        }
        openArchive();
    }

    private void openArchive() {
        try {
            store = new ChatStore(this);
        } catch (IOException exception) {
            new AlertDialog.Builder(this).setTitle("Archiv nicht lesbar")
                    .setMessage(exception.getMessage()).setPositiveButton("Schließen", (dialog, which) -> finish())
                    .setCancelable(false).show();
            return;
        }
        buildScreen();
        refresh();
    }

    private void showRestoreStart(String message) {
        LinearLayout root = Ui.column(this, 16);
        setContentView(root);
        Ui.applySystemBarInsets(root);
        root.addView(Ui.text(this, "Vollbackup wiederherstellen", 22, true));
        root.addView(Ui.text(this, message, 16, false));
        Button probe = Ui.button(this, "KI-Gerätetest");
        root.addView(probe);
        probe.setOnClickListener(v -> startActivity(new Intent(this, AiProbeActivity.class)));
        Button choose = Ui.button(this, "Vollbackup-ZIP wählen");
        root.addView(choose);
        choose.setOnClickListener(v -> {
            Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT);
            intent.addCategory(Intent.CATEGORY_OPENABLE);
            intent.setType("application/zip");
            startActivityForResult(intent, RESTORE_BACKUP);
        });
    }

    private void restoreBackup(Uri source) {
        if (importing) return;
        importing = true;
        cancelStorageScan.set(false);
        LinearLayout root = Ui.column(this, 16);
        setContentView(root);
        Ui.applySystemBarInsets(root);
        TextView progress = Ui.text(this, "Backup wird geprüft und vorbereitet …", 16, false);
        root.addView(progress);
        Button cancel = Ui.button(this, "Abbrechen");
        root.addView(cancel);
        cancel.setOnClickListener(v -> cancelStorageScan.set(true));
        importWorker.execute(() -> {
            try (java.io.InputStream input = getContentResolver().openInputStream(source)) {
                if (input == null) throw new IOException("Datei nicht lesbar");
                ArchiveBundle.Report result = BackupRestore.install(ChatStore.archiveRoot(this), input,
                        cancelStorageScan::get, (done, total) -> {
                            if (done == 1 || done % 25 == 0) runOnUiThread(() ->
                                    progress.setText(done + " Dateien gelesen …"));
                        });
                runOnUiThread(() -> {
                    if (isDestroyed() || isFinishing()) return;
                    importing = false;
                    importSummary = "Wiederhergestellt: " + result.active + " aktiv, "
                            + result.trash + " im Papierkorb, " + result.versions + " Altversionen.";
                    openArchive();
                });
            } catch (Exception error) {
                runOnUiThread(() -> {
                    if (isDestroyed() || isFinishing()) return;
                    importing = false;
                    if (ChatStore.archiveRoot(this).isDirectory()) openArchive();
                    else showRestoreStart("Wiederherstellung beendet: " + error.getMessage());
                });
            }
        });
    }

    private void buildScreen() {
        LinearLayout root = Ui.column(this, 12);
        setContentView(root);
        Ui.applySystemBarInsets(root);

        root.addView(Ui.text(this, "UniverseLab ChatArchiv", 23, true));
        TextView subtitle = Ui.text(this, "Lokal · private Chats · GitHub nur lesen", 12, false);
        subtitle.setTextColor(Ui.MUTED);
        root.addView(subtitle);
        Ui.addGap(this, root, 8);

        // Three compact menus replace the growing stack of full-width actions.
        // Search, scope selectors and the chat list remain directly accessible.
        LinearLayout menus = Ui.row(this);
        Button archiveMenu = Ui.button(this, "Archiv ▾");
        Button researchMenu = Ui.button(this, "Forschung ▾");
        Button toolsMenu = Ui.button(this, "Werkzeuge ▾");
        menus.addView(archiveMenu, Ui.weight(1));
        menus.addView(researchMenu, Ui.weight(1));
        menus.addView(toolsMenu, Ui.weight(1));
        root.addView(menus);
        archiveMenu.setOnClickListener(view -> showArchiveMenu());
        researchMenu.setOnClickListener(view -> showResearchMenu());
        toolsMenu.setOnClickListener(view -> showArchiveTools());

        Ui.addGap(this, root, 10);
        LinearLayout tabs = Ui.row(this);
        android.widget.Button all = Ui.button(this, "Alle");
        android.widget.Button project = Ui.button(this, "UniverseLab");
        android.widget.Button other = Ui.button(this, "Weitere Chats");
        tabs.addView(all, Ui.weight(0.7f));
        tabs.addView(project, Ui.weight(1.3f));
        tabs.addView(other, Ui.weight(1.4f));
        root.addView(tabs);
        all.setOnClickListener(view -> chooseCategory("alle"));
        project.setOnClickListener(view -> chooseCategory(ChatStore.PROJECT));
        other.setOnClickListener(view -> chooseCategory(ChatStore.OTHER));

        search = new EditText(this);
        search.setSingleLine(true);
        search.setHint("Wörter ODER · \"Wortfolge\" · Titel + Inhalt");
        search.setHintTextColor(Ui.MUTED);
        search.setTextColor(Ui.TEXT);
        search.setTextSize(15);
        search.setBackgroundTintList(android.content.res.ColorStateList.valueOf(Ui.ACCENT));
        root.addView(search);
        search.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) { }
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) { scheduleSearch(); }
            @Override public void afterTextChanged(Editable e) { }
        });

        counts = Ui.text(this, "", 12, false);
        counts.setTextColor(Ui.MUTED);
        root.addView(counts);
        status = Ui.text(this, "", 12, false);
        status.setTextColor(Ui.ACCENT);
        root.addView(status);

        cancelScanButton = Ui.button(this, "Speichersuche / Import abbrechen");
        cancelScanButton.setVisibility(View.GONE);
        cancelScanButton.setOnClickListener(view -> {
            cancelStorageScan.set(true);
            status.setText("Abbruch angefordert; bereits importierte Chats bleiben erhalten …");
        });
        root.addView(cancelScanButton);

        firstRunHint = Ui.text(this,
                "NOCH KEINE CHATS IMPORTIERT\n\n" +
                "Deine geretteten Gespräche sind auf dem Handy, nicht in dieser APK.\n\n" +
                "1. Oben auf „Chats importieren“ tippen.\n" +
                "2. „Rettungsordner auswählen“ wählen.\n" +
                "3. Den Ordner „ChatGPT_Rettung_2026-11-08“ in Downloads auswählen.\n\n" +
                "Die sechs conversations-*.json werden dann gemeinsam eingelesen. " +
                "Ältere Export-ZIPs kannst du ebenfalls über „Chats importieren“ auswählen. " +
                "Die Dateien verlassen dein Smartphone nicht.", 15, false);
        firstRunHint.setTextColor(Ui.TEXT);
        Ui.outlineSurface(this, firstRunHint);
        firstRunHint.setPadding(Ui.dp(this, 13), Ui.dp(this, 14), Ui.dp(this, 13), Ui.dp(this, 14));
        root.addView(firstRunHint);

        ListView list = new WideGripListView(this);
        Ui.configurePersistentFastScroll(list);
        list.setDividerHeight(Ui.dp(this, 6));
        list.setDivider(null);
        adapter = new ChatAdapter();
        list.setAdapter(adapter);
        list.setOnItemClickListener((parent, view, position, id) -> {
            if (position < 0 || position >= displayed.size()) return;
            Intent intent = new Intent(this, ConversationActivity.class);
            intent.putExtra("chatId", displayed.get(position).id);
            startActivity(intent);
        });
        list.setOnItemLongClickListener((parent, view, position, id) -> {
            if (position >= 0 && position < displayed.size()) showChatActions(displayed.get(position));
            return true;
        });
        root.addView(list, Ui.fillRemaining());

        TextView footer = Ui.text(this, "Lange auf ein Gespräch tippen: Zuordnen oder Löschen · Papierkorb mit Wiederherstellung", 11, false);
        footer.setTextColor(Ui.MUTED);
        root.addView(footer);
    }

    private void chooseCategory(String value) {
        category = value;
        refresh();
    }

    private void showArchiveMenu() {
        if (importing) return;
        int trashCount = store.trashSnapshot().size();
        Ui.showFramedMenu(this, "Archiv", new String[]{
                "Chats importieren",
                "Alle aktiven Chats als ZIP sichern",
                "Papierkorb (" + trashCount + ")",
                "Mehrfachauswahl: aktuelle Treffer"
        }, "Schließen", (dialog, which) -> {
            if (which == 0) showImportOptions();
            else if (which == 1) offerArchiveExport();
            else if (which == 2) showTrash();
            else if (which == 3) showBatchSelection();
        });
    }

    private void showResearchMenu() {
        if (importing) return;
        Ui.showFramedMenu(this, "Forschung", new String[]{
                "Forschungsnavigator · Fundstellen prüfen",
                "Forschungsregister · geprüfte Einträge",
                "Chat-Übergabe · neuen Chat vorbereiten",
                "Projektübersicht · Themen und Kurzfassungen"
        }, "Schließen", (dialog, which) -> {
            if (which == 0) startActivity(new Intent(this, ResearchActivity.class));
            else if (which == 1)
                startActivity(new Intent(this, ResearchActivity.ResearchRegisterActivity.class));
            else if (which == 2) startActivity(new Intent(this, HandoffActivity.class));
            else startActivity(new Intent(this, ProjectAtlasActivity.class));
        });
    }

    private void showArchiveTools() {
        if (importing) return;
        Ui.showFramedMenu(this, "Werkzeuge · lokal", new String[]{
                "Archiv-Gesundheitsprüfung (nur lesen)",
                "Vollbackup mit Papierkorb, Altversionen und Register",
                "Vollbackup mit SHA-256 prüfen",
                "GitHub · öffentliches Projekt ansehen",
                "KI-Gerätetest"
        }, "Schließen", (dialog, which) -> {
            if (which == 0) startArchiveAudit();
            else if (which == 1) offerCompleteBackup();
            else if (which == 2) chooseBackupToVerify();
            else if (which == 3)
                startActivity(new Intent(this, GitHubActivity.class));
            else if (which == 4) startActivity(new Intent(this, AiProbeActivity.class));
        });
    }

    private void startArchiveAudit() {
        if (importing) return;
        importing = true;
        cancelStorageScan.set(false);
        cancelScanButton.setVisibility(View.VISIBLE);
        status.setText("Archivprüfung: Chatdateien und Suchindizes werden lokal geprüft …");
        importWorker.execute(() -> {
            ChatStore.AuditReport report = store.auditArchive(cancelStorageScan::get,
                    (done, total) -> runOnUiThread(() -> status.setText(
                            "Archivprüfung: " + done + " / " + total + " Einträge …")));
            runOnUiThread(() -> {
                importing = false;
                cancelScanButton.setVisibility(View.GONE);
                importSummary = report.cancelled ? "Archivprüfung abgebrochen." :
                        "Archivprüfung abgeschlossen – Bericht verfügbar.";
                refresh();
                showScanReportDialog("Archiv-Gesundheitsprüfung", report.summary(), null);
            });
        });
    }

    /** Select only currently displayed search hits; no automatic permanent deletion. */
    private void showBatchSelection() {
        if (importing) return;
        List<ChatStore.Entry> candidates = new ArrayList<>(displayed);
        if (candidates.isEmpty()) {
            new AlertDialog.Builder(this).setTitle("Mehrfachauswahl")
                    .setMessage("Keine aktiven Gespräche in der aktuellen Trefferliste.")
                    .setPositiveButton("Schließen", null).show();
            return;
        }
        if (candidates.size() > 2000) {
            status.setText("Bitte die Suche auf höchstens 2000 Chats begrenzen.");
            return;
        }
        String[] labels = new String[candidates.size()];
        boolean[] selected = new boolean[candidates.size()];
        for (int i = 0; i < candidates.size(); i++) {
            ChatStore.Entry entry = candidates.get(i);
            String title = entry.title.length() > 52 ? entry.title.substring(0, 52) + "…" : entry.title;
            labels[i] = title + "\n" + entry.prettyDate() + " · ID "
                    + entry.id.substring(0, Math.min(entry.id.length(), 8));
        }
        // Android 17 stacks three native dialog buttons vertically. Put the
        // select-all control ABOVE the scrolling list, keeping only the two
        // native actions "Abbrechen" and "Weiter" beside one another below.
        LinearLayout heading = new LinearLayout(this);
        heading.setOrientation(LinearLayout.VERTICAL);
        heading.setPadding(Ui.dp(this, 22), Ui.dp(this, 12),
                Ui.dp(this, 22), Ui.dp(this, 8));
        TextView counter = Ui.text(this, "Chats auswählen · 0 / " + candidates.size(), 19, true);
        heading.addView(counter);
        Button selectAll = Ui.button(this, "Alle auswählen");
        heading.addView(selectAll);

        AlertDialog dialog = new AlertDialog.Builder(this)
                .setCustomTitle(heading)
                .setMultiChoiceItems(labels, selected, (popup, index, checked) -> {
                    selected[index] = checked;
                    updateBatchDialogCounter((AlertDialog) popup, selected, counter, selectAll);
                })
                .setNegativeButton("Abbrechen", null)
                .setPositiveButton("Weiter", null).create();
        dialog.setOnShowListener(ignore -> {
            dialog.getButton(AlertDialog.BUTTON_POSITIVE).setEnabled(false);
            dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(view -> {
                List<ChatStore.Entry> chosen = new ArrayList<>();
                for (int i = 0; i < selected.length; i++)
                    if (selected[i]) chosen.add(candidates.get(i));
                if (chosen.isEmpty()) return;
                dialog.dismiss();
                showBatchOperations(chosen);
            });
            selectAll.setOnClickListener(view -> {
                boolean all = true;
                for (boolean item : selected) if (!item) { all = false; break; }
                boolean next = !all;
                for (int i = 0; i < selected.length; i++) {
                    selected[i] = next;
                    dialog.getListView().setItemChecked(i, next);
                }
                updateBatchDialogCounter(dialog, selected, counter, selectAll);
            });
            // Keep title, scrolling list, and both action buttons within the
            // available screen; do not let a 591-chat list obscure "Abbrechen".
            if (candidates.size() > 6 && dialog.getWindow() != null) {
                DisplayMetrics metrics = getResources().getDisplayMetrics();
                int width = Math.min((int) (metrics.widthPixels * 0.92f), Ui.dp(this, 560));
                int height = (int) (metrics.heightPixels * 0.78f);
                dialog.getWindow().setLayout(width, height);
            }
        });
        dialog.show();
    }

    private void updateBatchDialogCounter(AlertDialog dialog, boolean[] selected,
                                          TextView counter, Button selectAll) {
        int count = 0;
        for (boolean item : selected) if (item) count++;
        counter.setText("Chats auswählen · " + count + " / " + selected.length);
        if (dialog.getButton(AlertDialog.BUTTON_POSITIVE) != null)
            dialog.getButton(AlertDialog.BUTTON_POSITIVE).setEnabled(count > 0);
        selectAll.setText(count == selected.length ? "Auswahl aufheben" : "Alle auswählen");
    }

    private void showBatchOperations(List<ChatStore.Entry> selected) {
        if (importing || selected.isEmpty()) return;
        Ui.showFramedMenu(this, "Sammelaktion · " + selected.size() + " Chats",
                new String[]{"Nach UniverseLab verschieben", "Nach Weitere Chats verschieben",
                        "Ausgewählte Chats in Papierkorb legen"},
                "Abbrechen", (dialog, which) -> {
                    String target = which == 0 ? ChatStore.PROJECT
                            : which == 1 ? ChatStore.OTHER : ChatStore.TRASH;
                    confirmBatchUpdate(selected, target);
                });
    }

    private void confirmBatchUpdate(List<ChatStore.Entry> selected, String target) {
        if (importing || selected.isEmpty()) return;
        boolean deleting = ChatStore.TRASH.equals(target);
        String label = deleting ? "in den Papierkorb verschieben"
                : ChatStore.PROJECT.equals(target) ? "UniverseLab zuordnen"
                : "Weitere Chats zuordnen";
        StringBuilder preview = new StringBuilder();
        for (int i = 0; i < selected.size() && i < 5; i++) {
            ChatStore.Entry item = selected.get(i);
            preview.append("\n• ").append(item.title).append(" · ID ")
                    .append(item.id.substring(0, Math.min(8, item.id.length())));
        }
        if (selected.size() > 5) preview.append("\n… und ")
                .append(selected.size() - 5).append(" weitere");
        new AlertDialog.Builder(this)
                .setTitle("Sammelaktion bestätigen")
                .setMessage("Wollen Sie wirklich " + selected.size()
                        + (selected.size() == 1 ? " Chat " : " Chats ") + label + "?"
                        + preview + (deleting
                        ? "\n\nDie Chats bleiben im Papierkorb wiederherstellbar. Es erfolgt "
                          + "KEINE endgültige Löschung. Originalexporte bleiben unverändert."
                        : "\n\nChatdateien bleiben unverändert."))
                .setNegativeButton("Abbrechen", null)
                .setPositiveButton(deleting ? "In Papierkorb" : "Zuordnen", (dialog, which) -> {
                    if (importing) return;
                    importing = true;
                    status.setText("Sammelaktion wird lokal gespeichert …");
                    List<String> ids = new ArrayList<>();
                    for (ChatStore.Entry entry : selected) ids.add(entry.id);
                    importWorker.execute(() -> {
                        int changes = 0;
                        String error = null;
                        try { changes = store.batchUpdate(ids, target); }
                        catch (IOException problem) { error = problem.getMessage(); }
                        final int updated = changes;
                        final String failed = error;
                        runOnUiThread(() -> {
                            importing = false;
                            importSummary = failed != null ? "Sammelaktion fehlgeschlagen: " + failed
                                    : updated + (updated == 1 ? " Gespräch aktualisiert" : " Gespräche aktualisiert")
                                    + " (ein gemeinsamer Speichervorgang).";
                            refresh();
                        });
                    });
                }).show();
    }

    private void offerCompleteBackup() {
        if (importing) return;
        new AlertDialog.Builder(this)
                .setTitle("Vollständigeres lokales Archiv-ZIP")
                .setMessage("Diese Sicherung umfasst aktive Hauptfassungen, Papierkorb, "
                        + "Altversionen, Kategorien, Suchindizes und Integritätsprüfsummen. "
                        + "Medien, die nicht im lokalen Archiv vorliegen, sind NICHT enthalten. "
                        + "Für den Rückspieltest gibt es ChatArchiv Restore QA. "
                        + "Prüfe die fertige ZIP über „Vollbackup prüfen“. "
                        + "Bei einem Fehler kann die Zieldatei unvollständig sein. "
                        + "Wähle einen lokalen Speicherort; Cloud-Anbieter könnten hochladen.")
                .setNegativeButton("Abbrechen", null)
                .setPositiveButton("Speicherort wählen", (dialog, which) -> {
                    Intent intent = new Intent(Intent.ACTION_CREATE_DOCUMENT);
                    intent.addCategory(Intent.CATEGORY_OPENABLE);
                    intent.setType("application/zip");
                    intent.putExtra(Intent.EXTRA_TITLE, "UniverseLab_ChatArchiv_Full_"
                            + LocalDate.now() + ".zip");
                    intent.addFlags(Intent.FLAG_GRANT_WRITE_URI_PERMISSION);
                    startActivityForResult(intent, SAVE_COMPLETE_BACKUP);
                }).show();
    }

    private void chooseBackupToVerify() {
        if (importing) return;
        Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT);
        intent.addCategory(Intent.CATEGORY_OPENABLE);
        intent.setType("application/zip");
        intent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        startActivityForResult(intent, VERIFY_COMPLETE_BACKUP);
    }

    private void runCompleteBackup(Uri target) {
        if (importing) return;
        importing = true;
        cancelStorageScan.set(false);
        cancelScanButton.setVisibility(View.VISIBLE);
        status.setText("Vollbackup wird geschrieben …");
        importWorker.execute(() -> {
            try (OutputStream stream = getContentResolver().openOutputStream(target, "w")) {
                if (stream == null) throw new IOException("Ziel kann nicht geöffnet werden");
                ArchiveBundle.Report report = store.exportCompleteBackup(stream,
                        cancelStorageScan::get, (done, total) ->
                                runOnUiThread(() -> status.setText(
                                        "Vollbackup: " + done + " / " + total + " Dateien …")));
                runOnUiThread(() -> {
                    importing = false;
                    cancelScanButton.setVisibility(View.GONE);
                    importSummary = "Vollbackup exportiert – bitte separat prüfen.";
                    refresh();
                    showScanReportDialog("Vollbackup geschrieben", report.summary(), null);
                });
            } catch (Exception problem) {
                runOnUiThread(() -> {
                    importing = false;
                    cancelScanButton.setVisibility(View.GONE);
                    importSummary = "Vollbackup FEHLGESCHLAGEN: " + problem.getMessage()
                            + " · Zieldatei gegebenenfalls unvollständig – NICHT verwenden.";
                    refresh();
                });
            }
        });
    }

    private void runCompleteBackupVerification(Uri source) {
        if (importing) return;
        importing = true;
        cancelStorageScan.set(false);
        cancelScanButton.setVisibility(View.VISIBLE);
        status.setText("Vollbackup-Prüfung: lese alle Einträge ohne Extraktion …");
        importWorker.execute(() -> {
            try (java.io.InputStream input = getContentResolver().openInputStream(source)) {
                if (input == null) throw new IOException("Zieldatei nicht lesbar");
                ArchiveBundle.Report report = ArchiveBundle.verify(input,
                        cancelStorageScan::get, (done, total) ->
                                runOnUiThread(() -> status.setText(
                                        "Backup-Prüfung: " + done + " Dateien geprüft …")));
                runOnUiThread(() -> {
                    importing = false;
                    cancelScanButton.setVisibility(View.GONE);
                    importSummary = "Vollbackup: alle Prüfsummen OK – keine Daten importiert.";
                    refresh();
                    showScanReportDialog("Vollbackup: Integrität bestätigt", report.summary(), null);
                });
            } catch (Exception problem) {
                runOnUiThread(() -> {
                    importing = false;
                    cancelScanButton.setVisibility(View.GONE);
                    importSummary = "Backup-Prüfung FEHLGESCHLAGEN: " + problem.getMessage();
                    refresh();
                });
            }
        });
    }

    private void showChatActions(ChatStore.Entry entry) {
        if (importing) return;
        String shortTitle = entry.title.length() > 48
                ? entry.title.substring(0, 48) + "…" : entry.title;
        String shortId = entry.id.length() > 8 ? entry.id.substring(0, 8) : entry.id;
        String[] actions = entry.customTitle
                ? new String[] {"Umbenennen", "Originaltitel wiederherstellen", "Bereich ändern", "Chat löschen"}
                : new String[] {"Umbenennen", "Bereich ändern", "Chat löschen"};
        Ui.showFramedMenu(this,
                "Gespräch verwalten: „" + shortTitle + "“ · ID " + shortId,
                actions, "Abbrechen", (dialog, choice) -> {
                    if (choice == 0) showRenameDialog(entry);
                    else if (entry.customTitle && choice == 1) confirmRestoreOriginalTitle(entry);
                    else if (choice == (entry.customTitle ? 2 : 1)) moveChat(entry);
                    else confirmDeleteChat(entry);
                });
    }

    private void showRenameDialog(ChatStore.Entry entry) {
        if (importing) return;
        EditText titleField = new EditText(this);
        titleField.setSingleLine(true);
        titleField.setText(entry.title);
        titleField.setSelectAllOnFocus(true);
        titleField.setTextColor(Ui.TEXT);
        titleField.setHint("Neuer Gesprächstitel");
        titleField.setTextSize(16);
        titleField.setFilters(new android.text.InputFilter[]{
                new android.text.InputFilter.LengthFilter(180)
        });
        LinearLayout panel = Ui.column(this, 12);
        TextView note = Ui.text(this,
                "Nur der Titel im lokalen ChatArchiv wird geändert. "
                + "Die originalen ChatGPT-Exportdateien bleiben unverändert.",
                12, false);
        panel.addView(note);
        if (entry.customTitle) {
            TextView source = Ui.text(this, "Originaltitel: " + entry.originalTitle, 12, false);
            panel.addView(source);
        }
        panel.addView(titleField);
        AlertDialog dialog = new AlertDialog.Builder(this)
                .setTitle("Gespräch umbenennen")
                .setView(panel)
                .setNegativeButton("Abbrechen", null)
                .setPositiveButton("Speichern", null)
                .create();
        dialog.setOnShowListener(ignored -> {
            titleField.requestFocus();
            titleField.setSelection(titleField.length());
            dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(view -> {
                try {
                    String value = ChatStore.validateLocalTitle(titleField.getText().toString());
                    store.renameChat(entry.id, value);
                    importSummary = "Gesprächstitel geändert: „" + value + "“.";
                    dialog.dismiss();
                    refresh();
                } catch (IOException problem) {
                    titleField.setError(problem.getMessage());
                    status.setText("Umbenennen fehlgeschlagen: " + problem.getMessage());
                }
            });
        });
        dialog.show();
    }

    private void confirmRestoreOriginalTitle(ChatStore.Entry entry) {
        if (importing) return;
        new AlertDialog.Builder(this)
                .setTitle("Originaltitel wiederherstellen?")
                .setMessage("Das Gespräch erhält wieder seinen ursprünglichen ChatGPT-Titel:\n\n„"
                        + entry.originalTitle + "“\n\nDer Inhalt und die Kategorie bleiben unverändert.")
                .setNegativeButton("Abbrechen", null)
                .setPositiveButton("Wiederherstellen", (dialog, choice) -> {
                    try {
                        store.restoreOriginalTitle(entry.id);
                        importSummary = "Originaltitel wiederhergestellt.";
                        refresh();
                    } catch (IOException problem) {
                        status.setText("Titel konnte nicht wiederhergestellt werden: " + problem.getMessage());
                    }
                }).show();
    }

    private void confirmDeleteChat(ChatStore.Entry entry) {
        if (importing) return;
        new AlertDialog.Builder(this)
                .setTitle("Chat löschen")
                .setMessage("Wollen Sie wirklich diesen Chat löschen?\n\n„" + entry.title
                        + "“ · " + entry.prettyDate() + "\nChat-ID: " + entry.id + "\n\n"
                        + "Er wird zunächst in den lokalen Papierkorb verschoben und kann "
                        + "dort wiederhergestellt werden. Originale ChatGPT-Exportdateien "
                        + "bleiben unverändert. Es wird kein anderer Chat gelöscht.")
                .setNegativeButton("Abbrechen", null)
                .setPositiveButton("Löschen", (dialog, which) -> {
                    try {
                        store.moveToTrash(entry.id);
                        importSummary = "„" + entry.title + "“ wurde in den Papierkorb verschoben.";
                        refresh();
                    } catch (IOException error) {
                        status.setText("Löschen fehlgeschlagen: " + error.getMessage());
                    }
                }).show();
    }

    private void showTrash() {
        if (importing) return;
        List<ChatStore.Entry> trashed = store.trashSnapshot();
        if (trashed.isEmpty()) {
            new AlertDialog.Builder(this).setTitle("Papierkorb")
                    .setMessage("Der Papierkorb ist leer. Chats werden nur nach ausdrücklicher Bestätigung entfernt.")
                    .setPositiveButton("Schließen", null).show();
            return;
        }
        String[] names = new String[trashed.size()];
        for (int i = 0; i < names.length; i++) {
            ChatStore.Entry entry = trashed.get(i);
            String title = entry.title.length() > 70 ? entry.title.substring(0, 70) + "…" : entry.title;
            String identity = entry.id.length() > 8 ? entry.id.substring(0, 8) : entry.id;
            names[i] = title + " · " + entry.prettyDate() + " · ID " + identity
                    + (entry.category.equals("loeschung-ausstehend") ? " · Löschung wiederholen" : "");
        }
        Ui.showFramedMenu(this, "Papierkorb · " + trashed.size() + " Chats",
                names, "Schließen",
                (dialog, which) -> showTrashItemActions(trashed.get(which)));
    }

    private void showTrashItemActions(ChatStore.Entry entry) {
        boolean deletionPending = entry.category.equals("loeschung-ausstehend");
        String[] choices = deletionPending
                ? new String[]{"Endgültige Löschung erneut versuchen"}
                : new String[]{"Wiederherstellen", "Umbenennen", "Endgültig löschen"};
        Ui.showFramedMenu(this, "Papierkorb: " + entry.title,
                choices, "Abbrechen", (dialog, choice) -> {
                    if (!deletionPending && choice == 0) {
                        try {
                            store.restoreTrash(entry.id);
                            importSummary = "„" + entry.title + "“ wurde wiederhergestellt.";
                            refresh();
                        } catch (IOException error) {
                            status.setText("Wiederherstellung fehlgeschlagen: " + error.getMessage());
                        }
                    } else if (!deletionPending && choice == 1) {
                        showRenameDialog(entry);
                    } else {
                        confirmPermanentDelete(entry);
                    }
                });
    }

    private void confirmPermanentDelete(ChatStore.Entry entry) {
        new AlertDialog.Builder(this)
                .setTitle("Endgültig löschen?")
                .setMessage("Wollen Sie diesen Chat endgültig löschen?\n\n„" + entry.title + "“\n\n"
                        + "Die lokale Hauptfassung, der Suchindex und gespeicherte Altversionen "
                        + "werden entfernt. Dies kann in der App nicht rückgängig gemacht werden. "
                        + "Originale Exportdateien außerhalb der App bleiben erhalten.")
                .setNegativeButton("Abbrechen", null)
                .setPositiveButton("Endgültig löschen", (dialog, which) -> {
                    if (importing) return;
                    importing = true;
                    status.setText("Entferne lokale Chatdateien …");
                    importWorker.execute(() -> {
                        String error = null;
                        try { store.permanentlyDeleteFromTrash(entry.id); }
                        catch (IOException failed) { error = failed.getMessage(); }
                        final String outcome = error;
                        runOnUiThread(() -> {
                            if (isFinishing() || isDestroyed()) return;
                            importing = false;
                            if (outcome == null) {
                                importSummary = "„" + entry.title + "“ endgültig lokal gelöscht.";
                                refresh();
                            } else {
                                importSummary = "Löschung unvollständig, im Papierkorb erneut versuchen: " + outcome;
                                refresh();
                            }
                        });
                    });
                }).show();
    }

    private void moveChat(ChatStore.Entry entry) {
        String destination = ChatStore.PROJECT.equals(entry.category) ? ChatStore.OTHER : ChatStore.PROJECT;
        String label = ChatStore.PROJECT.equals(destination) ? "UniverseLab" : "Weitere Chats";
        new AlertDialog.Builder(this)
                .setTitle("Gespräch zuordnen")
                .setMessage("„" + entry.title + "“ nach „" + label + "“ verschieben?")
                .setNegativeButton("Abbrechen", null)
                .setPositiveButton("Verschieben", (dialog, choice) -> {
                    try {
                        store.setCategory(entry.id, destination);
                        refresh();
                    } catch (IOException exception) {
                        status.setText("Speicherfehler: " + exception.getMessage());
                    }
                }).show();
    }

    private void showImportOptions() {
        if (importing) return;
        String saved = getPreferences(MODE_PRIVATE).getString(FOLDER_PREF, null);
        String[] options = saved == null
                ? new String[] {"Rettungsordner auswählen (empfohlen)", "Nur JSON-Dateien im Ordner anzeigen", "Einzelne JSON-Dateien (Android-Dialog)", "Ältere Export-ZIPs auswählen", "Gewählten Ordner inkl. Unterordner nach Chat-JSON durchsuchen"}
                : new String[] {"Gespeicherten Ordner aktualisieren", "Anderen Rettungsordner auswählen", "Nur JSON-Dateien im Ordner anzeigen", "Einzelne JSON-Dateien (Android-Dialog)", "Ältere Export-ZIPs auswählen", "Gewählten Ordner inkl. Unterordner nach Chat-JSON durchsuchen"};
        Ui.showFramedMenu(this, "Chats lokal importieren · kein Upload",
                options, "Abbrechen", (dialog, which) -> {
                    if (which == options.length - 1) chooseScanFolder();
                    else if (saved != null && which == 0) importFolder(Uri.parse(saved));
                    else if ((saved == null && which == 0) || (saved != null && which == 1)) chooseFolder();
                    else if (which == options.length - 2) chooseZip();
                    else if (which == options.length - 4) chooseJsonFolder();
                    else chooseJson();
                });
    }

    private void offerArchiveExport() {
        if (importing) return;
        int count = store.snapshot().size();
        if (count == 0) {
            status.setText("Noch keine Chats vorhanden, die gesichert werden können.");
            return;
        }
        new AlertDialog.Builder(this).setTitle("Gesprächsarchiv als ZIP sichern")
                .setMessage("Die Sicherung enthält " + count + " gespeicherte Hauptfassungen "
                        + "als importierbare Chat-JSONs sowie ein Manifest mit den Kategoriezuordnungen. "
                        + "Gesondert gesicherte Altversionen und Medienanhänge sind nicht enthalten. "
                        + "Du wählst das Ziel selbst; ein Cloud-Speicheranbieter würde die Datei gegebenenfalls hochladen.")
                .setNegativeButton("Abbrechen", null)
                .setPositiveButton("Speicherort wählen", (dialog, which) -> {
                    Intent save = new Intent(Intent.ACTION_CREATE_DOCUMENT);
                    save.addCategory(Intent.CATEGORY_OPENABLE);
                    save.setType("application/zip");
                    save.putExtra(Intent.EXTRA_TITLE, "UniverseLab_ChatArchiv_"
                            + LocalDate.now() + ".zip");
                    save.addFlags(Intent.FLAG_GRANT_WRITE_URI_PERMISSION);
                    startActivityForResult(save, SAVE_ARCHIVE);
                }).show();
    }

    private void startArchiveExport(Uri target) {
        if (importing) return;
        importing = true;
        cancelStorageScan.set(false);
        cancelScanButton.setVisibility(View.VISIBLE);
        status.setText("Sicherung aller Chats wird geschrieben …");
        importWorker.execute(() -> {
            try (OutputStream output = getContentResolver().openOutputStream(target, "w")) {
                if (output == null) throw new IOException("Ziel-Datei nicht beschreibbar");
                store.exportAllToZip(output, (done, total) -> runOnUiThread(() ->
                        status.setText("ZIP-Export: " + done + " / " + total + " Gespräche …")),
                        cancelStorageScan::get);
                runOnUiThread(() -> {
                    importing = false;
                    cancelScanButton.setVisibility(View.GONE);
                    importSummary = "Archiv-ZIP erfolgreich erstellt. "
                            + "Alle Hauptfassungen sind für einen späteren Reimport enthalten.";
                    refresh();
                });
            } catch (Exception exception) {
                runOnUiThread(() -> {
                    importing = false;
                    cancelScanButton.setVisibility(View.GONE);
                    status.setText("ZIP-Export nicht abgeschlossen: " + exception.getMessage()
                            + " · Die angelegte Zieldatei kann unvollständig sein.");
                });
            }
        });
    }

    /**
     * Recursively inspect only an Android document tree selected by the user.
     * No global storage permission, raw file path or automatic ZIP extraction.
     */
    private Set<String> savedScanFolders() {
        Set<String> result = new TreeSet<>(getPreferences(MODE_PRIVATE).getStringSet(
                SCAN_FOLDERS_PREF, java.util.Collections.emptySet()));
        // Reuse the existing persisted rescue-folder grant from earlier versions.
        String earlier = getPreferences(MODE_PRIVATE).getString(FOLDER_PREF, null);
        if (earlier != null) result.add(earlier);
        return result;
    }

    private String scanRootLabel(Uri tree) {
        try {
            String documentId = DocumentsContract.getTreeDocumentId(tree);
            String name = null;
            if (!ScanPathLabel.hasLocalPath(documentId)) {
                Uri document = DocumentsContract.buildDocumentUriUsingTree(tree, documentId);
                name = documentName(document);
            }
            return ScanPathLabel.describe(documentId, name, tree.getAuthority());
        } catch (RuntimeException providerError) {
            // An old or revoked grant must not prevent the other roots from being displayed.
            return ScanPathLabel.describe(null, null, tree.getAuthority());
        }
    }

    private void chooseScanFolder() {
        if (importing) return;
        Set<String> saved = savedScanFolders();
        if (saved.isEmpty()) {
            explainScanAndPick();
            return;
        }
        String scanAllLabel = "Alle " + saved.size() + " gespeicherten Ordner erneut durchsuchen";
        if (saved.size() == 1) {
            scanAllLabel += "\n" + scanRootLabel(Uri.parse(saved.iterator().next()));
        }
        Ui.showFramedMenu(this, "Automatische Suche in freigegebenen Ordnern",
                new String[] {
                        scanAllLabel,
                        "Einen weiteren Ordner hinzufügen",
                        "Gespeicherte Ordner einzeln verwalten"
                }, "Abbrechen", (dialog, which) -> {
                    if (which == 0) {
                        List<Uri> roots = new ArrayList<>();
                        for (String value : saved) roots.add(Uri.parse(value));
                        scanSelectedTrees(roots);
                    } else if (which == 1) {
                        explainScanAndPick();
                    } else {
                        manageScanFolders();
                    }
                });
    }

    private void manageScanFolders() {
        if (importing) return;
        List<String> saved = new ArrayList<>(savedScanFolders());
        if (saved.isEmpty()) {
            status.setText("Keine gespeicherten Ordnerfreigaben vorhanden.");
            return;
        }
        String[] labels = new String[saved.size()];
        for (int i = 0; i < saved.size(); i++) {
            labels[i] = (i + 1) + ". " + scanRootLabel(Uri.parse(saved.get(i)));
        }
        Ui.showFramedMenu(this, "Gespeicherte Ordner verwalten",
                labels, "Schließen",
                (dialog, index) -> manageScanFolder(Uri.parse(saved.get(index))));
    }

    private void manageScanFolder(Uri tree) {
        String label = scanRootLabel(tree);
        Ui.showFramedMenu(this, label,
                new String[] {"Nur diesen Ordner durchsuchen", "Diese Ordnerfreigabe entfernen"},
                "Zurück", (dialog, which) -> {
                    if (which == 0) scanSelectedTree(tree);
                    else confirmRemoveScanFolder(tree, label);
                }, (dialog, ignored) -> manageScanFolders());
    }

    private void confirmRemoveScanFolder(Uri tree, String label) {
        new AlertDialog.Builder(this)
                .setTitle("Diese Ordnerfreigabe entfernen?")
                .setMessage(label + "\n\nNur diese gespeicherte Freigabe wird entfernt. "
                        + "Falls dies der bisherige Rettungsordner ist, wird auch dessen "
                        + "gespeicherte Importfreigabe aufgehoben. Bereits importierte Chats "
                        + "und die Dateien im Ordner bleiben unverändert.")
                .setNegativeButton("Abbrechen", null)
                .setPositiveButton("Freigabe entfernen", (dialog, ignored) -> {
                    String value = tree.toString();
                    android.content.SharedPreferences prefs = getPreferences(MODE_PRIVATE);
                    Set<String> remaining = new TreeSet<>(prefs.getStringSet(
                            SCAN_FOLDERS_PREF, java.util.Collections.emptySet()));
                    remaining.remove(value);
                    android.content.SharedPreferences.Editor edit = prefs.edit();
                    if (remaining.isEmpty()) edit.remove(SCAN_FOLDERS_PREF);
                    else edit.putStringSet(SCAN_FOLDERS_PREF, remaining);
                    if (value.equals(prefs.getString(FOLDER_PREF, null))) edit.remove(FOLDER_PREF);
                    edit.apply();
                    try {
                        getContentResolver().releasePersistableUriPermission(
                                tree, Intent.FLAG_GRANT_READ_URI_PERMISSION);
                    } catch (SecurityException | IllegalArgumentException alreadyRevoked) {
                        // Keep the local list consistent even if Android already revoked it.
                    }
                    status.setText("Freigabe für „" + label + "“ entfernt; private Chats erhalten.");
                }).show();
    }

    private void explainScanAndPick() {
        new AlertDialog.Builder(this)
                .setTitle("Ordnersuche ohne Vollzugriff")
                .setMessage("Du wählst einen Ordner einmal aus. Die App kann ihn und "
                        + "alle Unterordner auch später automatisch durchsuchen. "
                        + "Weitere Ordner kannst du ergänzen. ZIP-Dateien werden bei der "
                        + "Suche gezählt, aber nicht ungefragt geöffnet; ZIP-Import "
                        + "bleibt separat verfügbar. Android erlaubt die Freigabe "
                        + "des Speicher- oder Download-Hauptordners nicht; "
                        + "wähle einen Unterordner.")
                .setNegativeButton("Abbrechen", null)
                .setPositiveButton("Ordner auswählen", (dialog, which) -> {
                    Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT_TREE);
                    intent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION
                            | Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION);
                    startActivityForResult(intent, PICK_SCAN_TREE);
                }).show();
    }

    private void scanSelectedTree(Uri tree) {
        scanSelectedTrees(java.util.Collections.singletonList(tree));
    }

    private void scanSelectedTrees(List<Uri> roots) {
        if (importing || roots.isEmpty()) return;
        importing = true;
        cancelStorageScan.set(false);
        cancelScanButton.setVisibility(View.VISIBLE);
        status.setText("Durchsuche freigegebenen Ordner und Unterordner nach Chat-JSON …");
        importWorker.execute(() -> {
            try {
                Deque<ScanFolder> queue = new ArrayDeque<>();
                Set<String> visited = new HashSet<>();
                TreeMap<String, Uri> matches = new TreeMap<>();
                ScanSourceIndex sources = new ScanSourceIndex();
                List<ScanRootStats> rootStats = new ArrayList<>();
                int rootNumber = 0;
                for (Uri tree : roots) {
                    ScanRootStats root = new ScanRootStats(scanRootLabel(tree));
                    rootStats.add(root);
                    queue.add(new ScanFolder(tree, DocumentsContract.getTreeDocumentId(tree),
                            "Ordner " + (++rootNumber) + "/", 0, root));
                }
                int scannedFolders = 0;
                int scannedFiles = 0;
                int zipCandidates = 0;
                int unreadableFolders = 0;
                boolean cancelled = false;
                String[] projection = {
                        DocumentsContract.Document.COLUMN_DOCUMENT_ID,
                        DocumentsContract.Document.COLUMN_DISPLAY_NAME,
                        DocumentsContract.Document.COLUMN_MIME_TYPE,
                        DocumentsContract.Document.COLUMN_SIZE
                };
                while (!queue.isEmpty()) {
                    if (cancelStorageScan.get() || Thread.currentThread().isInterrupted()) {
                        cancelled = true;
                        break;
                    }
                    ScanFolder folder = queue.removeFirst();
                    if (folder.depth > 64 || !visited.add(folder.tree.toString() + "|" + folder.documentId)) continue;
                    folder.root.folders++;
                    if (++scannedFolders > 100_000) {
                        throw new IOException("Mehr als 100.000 Ordner; bitte den Suchbereich verkleinern.");
                    }
                    Uri children = DocumentsContract.buildChildDocumentsUriUsingTree(
                            folder.tree, folder.documentId);
                    try (Cursor cursor = getContentResolver().query(
                            children, projection, null, null, null)) {
                        if (cursor == null) {
                            unreadableFolders++;
                            folder.root.unreadable++;
                            continue;
                        }
                        while (cursor.moveToNext()) {
                            if (cancelStorageScan.get() || Thread.currentThread().isInterrupted()) {
                                cancelled = true;
                                break;
                            }
                            String id = cursor.getString(0);
                            String name = cursor.getString(1);
                            String mime = cursor.getString(2);
                            if (id == null || name == null) continue;
                            if (DocumentsContract.Document.MIME_TYPE_DIR.equals(mime)) {
                                if (folder.depth < 64) {
                                    queue.addLast(new ScanFolder(folder.tree, id, folder.relativePath
                                            + name + "/", folder.depth + 1, folder.root));
                                }
                                continue;
                            }
                            if (++scannedFiles > 500_000) {
                                throw new IOException("Mehr als 500.000 Dateien; bitte kleineren Ordner wählen.");
                            }
                            folder.root.files++;
                            if (StorageScanner.isConversationJson(name)) {
                                String path = folder.relativePath + name;
                                long size = cursor.getColumnCount() > 3 && !cursor.isNull(3)
                                        ? cursor.getLong(3) : -1L;
                                if (sources.register(folder.tree.getAuthority(), id, name, size, path)) {
                                    matches.put(path,
                                            DocumentsContract.buildDocumentUriUsingTree(folder.tree, id));
                                    folder.root.json++;
                                    if (matches.size() > 15_000) {
                                        throw new IOException("Mehr als 15.000 Chat-Dateien; Suche begrenzt.");
                                    }
                                }
                            } else if (name.toLowerCase(Locale.ROOT).endsWith(".zip")) {
                                zipCandidates++;
                                folder.root.zips++;
                            }
                            if (scannedFiles % 250 == 0) {
                                final int countFolders = scannedFolders;
                                final int countFiles = scannedFiles;
                                final int countMatches = matches.size();
                                runOnUiThread(() -> status.setText("Ordnersuche: "
                                        + countFolders + " Ordner, " + countFiles
                                        + " Dateien, " + countMatches + " Chat-JSON …"));
                            }
                        }
                    } catch (SecurityException exception) {
                        unreadableFolders++;
                        folder.root.unreadable++;
                    }
                    if (cancelled) break;
                }
                String contentCheck = "";
                if (!cancelled && sources.possibleCopyGroups() > 0) {
                    runOnUiThread(() -> status.setText("Prüfe mögliche Dateikopien lokal per SHA-256 …"));
                    contentCheck = checkCandidateFileContents(matches, sources);
                }
                if (cancelStorageScan.get() || Thread.currentThread().isInterrupted()) cancelled = true;
                final String contentCheckResult = contentCheck;
                final int foundFolders = scannedFolders;
                final int foundFiles = scannedFiles;
                final int foundZips = zipCandidates;
                final int unreadable = unreadableFolders;
                final boolean stopped = cancelled;
                runOnUiThread(() -> {
                    importing = false;
                    cancelScanButton.setVisibility(View.GONE);
                    if (stopped) {
                        status.setText("Ordnersuche abgebrochen; keine Datei importiert.");
                    } else {
                        showSelectedTreeResults(matches, foundFolders, foundFiles,
                                foundZips, unreadable, rootStats, sources, contentCheckResult);
                    }
                });
            } catch (Exception exception) {
                runOnUiThread(() -> {
                    importing = false;
                    cancelScanButton.setVisibility(View.GONE);
                    status.setText("Ordnersuche fehlgeschlagen: " + exception.getMessage());
                });
            }
        });
    }

    /**
     * A conservative, bounded, read-only file-level comparison.
     * Only same-name/known-size candidates are opened, never ZIPs or unrelated files.
     * Neither matching metadata nor matching hashes cause automatic import omissions.
     */
    private String checkCandidateFileContents(TreeMap<String, Uri> matches, ScanSourceIndex sources) {
        int equal = 0, different = 0, unavailable = 0;
        List<ScanSourceIndex.CopyCandidate> candidates = sources.contentCheckCandidates(MAX_COPY_CHECK_GROUPS);
        int notChecked = Math.max(0, sources.possibleCopyGroups() - candidates.size());
        long budget = MAX_COPY_CHECK_TOTAL_BYTES;
        for (ScanSourceIndex.CopyCandidate group : candidates) {
            if (cancelStorageScan.get() || Thread.currentThread().isInterrupted()) return "";
            if (group.size < 0 || group.size > MAX_COPY_CHECK_FILE_BYTES
                    || group.size > budget / group.paths.size()) {
                notChecked++;
                continue;
            }
            // Reserve the full declared bytes up front, even when a provider is slow.
            budget -= group.size * group.paths.size();
            String first = null;
            boolean mismatch = false;
            boolean error = false;
            for (String path : group.paths) {
                Uri file = matches.get(path);
                if (file == null) { error = true; break; }
                try (java.io.InputStream input = getContentResolver().openInputStream(file)) {
                    if (input == null) { error = true; break; }
                    String digest = StorageScanner.sha256(input, group.size,
                            () -> cancelStorageScan.get());
                    if (first == null) first = digest;
                    else if (!first.equals(digest)) mismatch = true;
                } catch (IOException | SecurityException problem) {
                    if (cancelStorageScan.get() || Thread.currentThread().isInterrupted()) return "";
                    error = true;
                    break;
                }
            }
            if (error) unavailable++;
            else if (mismatch) different++;
            else equal++;
        }
        return "SHA-256-Inhaltsprüfung (nur mögliche Kopien, begrenzt): "
                + equal + " identische Gruppen, " + different + " unterschiedliche, "
                + (notChecked + unavailable) + " ungeprüft"
                + (unavailable > 0 ? " (davon " + unavailable + " nicht lesbar)" : "")
                + ". Keine Dateien automatisch ausgelassen.\n";
    }

    private void showSelectedTreeResults(TreeMap<String, Uri> matches, int folders,
                                         int files, int zips, int unreadable,
                                         List<ScanRootStats> roots, ScanSourceIndex sources,
                                         String contentCheck) {
        StringBuilder details = new StringBuilder("Durchsucht: " + folders
                + " Ordner und " + files + " Dateien.\n"
                + "Chat-JSON gefunden: " + matches.size()
                + "\nZIP-Dateien gesehen: " + zips
                + " (Inhalt nicht geprüft; ZIPs bitte separat auswählen).\n"
                + "Nicht lesbare Ordner: " + unreadable + ".\n\n");
        details.append("Suchbereiche:\n");
        for (int i = 0; i < roots.size() && i < 8; i++) {
            ScanRootStats root = roots.get(i);
            details.append("• ").append(i + 1).append(": ").append(root.label)
                    .append("\n  ").append(root.folders).append(" Ordner, ")
                    .append(root.files).append(" Dateien, ").append(root.json)
                    .append(" Chat-JSON, ").append(root.unreadable)
                    .append(" nicht lesbar\n");
        }
        if (roots.size() > 8) details.append("… und ").append(roots.size() - 8)
                .append(" weitere Suchbereiche\n");
        if (sources.repeatedReferences() > 0) details.append("Mehrfachreferenzen auf dieselbe Datei: ")
                .append(sources.repeatedReferences()).append(" (nur einmal zum Import vorgemerkt).\n");
        if (sources.possibleCopyGroups() > 0) {
            details.append("Mögliche Dateikopien mit gleichem Namen und gleicher Größe: ")
                    .append(sources.possibleCopyGroups())
                    .append(" Gruppen (nur Kandidaten; keine automatische Auslassung).\n");
            for (String example : sources.possibleCopyExamples(2))
                details.append("  • ").append(example).append('\n');
        }
        if (!contentCheck.isEmpty()) details.append(contentCheck);
        details.append("\nGefundene Pfade (bis zu 12):\n");
        int shown = 0;
        for (String path : matches.keySet()) {
            if (shown++ >= 12) break;
            details.append("• ").append(path).append('\n');
        }
        if (matches.size() > 12) details.append("… und ")
                .append(matches.size() - 12).append(" weitere.\n");
        details.append("\nDie ausgewählten JSON-Dateien werden nur lokal eingelesen. "
                + "Vorhandene Chats werden abgeglichen; die Originaldateien bleiben unverändert.");
        if (matches.isEmpty()) {
            status.setText("Keine Chat-JSON-Dateien im freigegebenen Ordner gefunden.");
            showScanReportDialog("Ordnersuche abgeschlossen", details, null);
            return;
        }
        status.setText(matches.size() + " Chat-JSON-Dateien gefunden; bitte Import bestätigen.");
        showScanReportDialog("Gefundene Chat-JSON prüfen", details,
                () -> startImport(new ArrayList<>(matches.values())));
    }

    private void showScanReportDialog(String title, CharSequence details, Runnable onImport) {
        // The Android 17 platform AlertDialog stacks its action buttons on this
        // device even after bounding the window. The lower button then clips.
        // Use a fixed horizontal action row; only the report itself may scroll.
        Dialog dialog = new Dialog(this);
        dialog.requestWindowFeature(Window.FEATURE_NO_TITLE);

        LinearLayout panel = new LinearLayout(this);
        panel.setOrientation(LinearLayout.VERTICAL);
        panel.setPadding(Ui.dp(this, 16), Ui.dp(this, 12),
                Ui.dp(this, 16), Ui.dp(this, 8));
        GradientDrawable background = new GradientDrawable();
        background.setColor(Ui.SURFACE);
        background.setCornerRadius(Ui.dp(this, 5));
        panel.setBackground(background);

        TextView heading = new TextView(this);
        heading.setText(title);
        heading.setTextSize(TypedValue.COMPLEX_UNIT_SP, 20);
        heading.setTextColor(Ui.TEXT);
        heading.setPadding(Ui.dp(this, 6), Ui.dp(this, 8),
                Ui.dp(this, 6), Ui.dp(this, 12));
        panel.addView(heading, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));

        ScrollView report = new ScrollView(this);
        report.setFillViewport(false);
        report.setVerticalScrollBarEnabled(true);
        TextView body = new TextView(this);
        body.setText(details);
        body.setTextSize(TypedValue.COMPLEX_UNIT_SP, 16);
        body.setTextColor(Ui.TEXT);
        body.setPadding(Ui.dp(this, 6), Ui.dp(this, 8),
                Ui.dp(this, 6), Ui.dp(this, 12));
        report.addView(body, new ScrollView.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        panel.addView(report, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f));

        View separator = new View(this);
        separator.setBackgroundColor(Ui.BORDER);
        panel.addView(separator, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, Ui.dp(this, 1)));

        LinearLayout actions = new LinearLayout(this);
        actions.setOrientation(LinearLayout.HORIZONTAL);
        actions.setGravity(Gravity.CENTER_VERTICAL);
        if (onImport == null) {
            actions.addView(scanDialogButton("Schließen", dialog, null),
                    new LinearLayout.LayoutParams(0, Ui.dp(this, 52), 1f));
        } else {
            actions.addView(scanDialogButton("Nicht importieren", dialog, null),
                    new LinearLayout.LayoutParams(0, Ui.dp(this, 52), 1f));
            actions.addView(scanDialogButton("Alle importieren", dialog, onImport),
                    new LinearLayout.LayoutParams(0, Ui.dp(this, 52), 1f));
        }
        panel.addView(actions, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));

        dialog.setContentView(panel, new ViewGroup.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
        dialog.show();
        Window window = dialog.getWindow();
        if (window != null) {
            DisplayMetrics display = getResources().getDisplayMetrics();
            int maxHeight = Math.min((int) (display.heightPixels * 0.76f),
                    Ui.dp(this, 680));
            int width = Math.min(display.widthPixels - Ui.dp(this, 28),
                    Ui.dp(this, 470));
            window.setBackgroundDrawableResource(android.R.color.transparent);
            window.setLayout(width, maxHeight);
            window.setGravity(Gravity.CENTER);
        }
    }

    private Button scanDialogButton(String label, Dialog dialog, Runnable action) {
        Button button = new Button(this);
        button.setText(label);
        button.setAllCaps(false);
        button.setSingleLine(true);
        button.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13);
        button.setAutoSizeTextTypeUniformWithConfiguration(10, 12, 1,
                TypedValue.COMPLEX_UNIT_SP);
        button.setTextColor(Ui.ACCENT);
        button.setPadding(Ui.dp(this, 2), 0, Ui.dp(this, 2), 0);
        button.setMinimumWidth(0);
        button.setBackgroundColor(Color.TRANSPARENT);
        button.setOnClickListener(view -> {
            dialog.dismiss();
            if (action != null) action.run();
        });
        return button;
    }

    private void chooseFolder() {
        Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT_TREE);
        intent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION | Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION);
        startActivityForResult(intent, PICK_FOLDER);
    }

    private void chooseJsonFolder() {
        if (importing) return;
        Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT_TREE);
        intent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        startActivityForResult(intent, PICK_JSON_FOLDER);
    }

    private void chooseJson() {
        if (importing) return;
        Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT);
        intent.addCategory(Intent.CATEGORY_OPENABLE);
        // Android's system picker filters by MIME type, not by filename.
        // Never request */* here: it exposes every video/image in Downloads.
        intent.setType("application/json");
        intent.putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true);
        intent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        startActivityForResult(intent, PICK_JSON);
    }

    private void chooseZip() {
        if (importing) return;
        Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT);
        intent.addCategory(Intent.CATEGORY_OPENABLE);
        intent.setType("application/zip");
        intent.putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true);
        intent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        startActivityForResult(intent, PICK_ZIP);
    }

    @Override protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (resultCode != RESULT_OK || data == null) return;
        if (requestCode == RESTORE_BACKUP) {
            if (getPackageName().endsWith(".aicoreqa23") && data.getData() != null)
                restoreBackup(data.getData());
            return;
        }
        if (requestCode == SAVE_ARCHIVE) {
            if (data.getData() != null) startArchiveExport(data.getData());
            return;
        }
        if (requestCode == SAVE_COMPLETE_BACKUP) {
            if (data.getData() != null) runCompleteBackup(data.getData());
            return;
        }
        if (requestCode == VERIFY_COMPLETE_BACKUP) {
            if (data.getData() != null) runCompleteBackupVerification(data.getData());
            return;
        }
        if (requestCode == PICK_SCAN_TREE) {
            Uri tree = data.getData();
            if (tree == null) return;
            try {
                getContentResolver().takePersistableUriPermission(
                        tree, Intent.FLAG_GRANT_READ_URI_PERMISSION);
                Set<String> saved = savedScanFolders();
                saved.add(tree.toString());
                getPreferences(MODE_PRIVATE).edit()
                        .putStringSet(SCAN_FOLDERS_PREF, saved).apply();
                List<Uri> roots = new ArrayList<>();
                for (String value : saved) roots.add(Uri.parse(value));
                scanSelectedTrees(roots);
            } catch (SecurityException notPersisted) {
                status.setText("Ordnerfreigabe nur für diese Sitzung verfügbar.");
                scanSelectedTree(tree);
            }
            return;
        }
        if (requestCode == PICK_FOLDER) {
            Uri tree = data.getData();
            if (tree == null) return;
            try {
                getContentResolver().takePersistableUriPermission(tree, Intent.FLAG_GRANT_READ_URI_PERMISSION);
                getPreferences(MODE_PRIVATE).edit().putString(FOLDER_PREF, tree.toString()).apply();
            } catch (SecurityException exception) {
                status.setText("Ordnerfreigabe nicht dauerhaft möglich: " + exception.getMessage());
            }
            importFolder(tree);
            return;
        }
        if (requestCode == PICK_JSON_FOLDER) {
            Uri tree = data.getData();
            if (tree != null) showJsonChoices(tree);
            return;
        }
        if (requestCode != PICK_JSON && requestCode != PICK_ZIP) return;
        ArrayList<Uri> files = new ArrayList<>();
        ClipData clip = data.getClipData();
        if (clip != null) {
            for (int i = 0; i < clip.getItemCount(); i++) files.add(clip.getItemAt(i).getUri());
        } else if (data.getData() != null) {
            files.add(data.getData());
        }
        // The picker is provided by Android/other document providers. Some
        // providers incorrectly report file MIME types, so verify the names
        // again before any file is opened or imported.
        String extension = requestCode == PICK_JSON ? ".json" : ".zip";
        for (Uri file : files) {
            String name = documentName(file);
            if (name == null || !name.toLowerCase(Locale.ROOT).endsWith(extension)) {
                new AlertDialog.Builder(this)
                        .setTitle("Falscher Dateityp")
                        .setMessage("Für diesen Import sind nur " + extension + "-Dateien erlaubt. "
                                + "Nicht akzeptiert: " + (name == null ? "unbekannter Dateiname" : name))
                        .setPositiveButton("OK", null).show();
                return;
            }
        }
        startImport(files);
    }

    private String documentName(Uri file) {
        try (Cursor cursor = getContentResolver().query(file,
                new String[] {OpenableColumns.DISPLAY_NAME}, null, null, null)) {
            if (cursor != null && cursor.moveToFirst()) return cursor.getString(0);
        } catch (Exception ignored) {
            // Reject the file if the provider cannot supply a filename.
        }
        return null;
    }

    private void showJsonChoices(Uri tree) {
        if (importing) return;
        status.setText("Suche ausschließlich .json-Dateien im gewählten Ordner …");
        importWorker.execute(() -> {
            try {
                List<JsonChoice> matches = new ArrayList<>();
                String treeId = DocumentsContract.getTreeDocumentId(tree);
                Uri children = DocumentsContract.buildChildDocumentsUriUsingTree(tree, treeId);
                String[] projection = {
                        DocumentsContract.Document.COLUMN_DOCUMENT_ID,
                        DocumentsContract.Document.COLUMN_DISPLAY_NAME,
                        DocumentsContract.Document.COLUMN_MIME_TYPE
                };
                try (Cursor cursor = getContentResolver().query(children, projection, null, null, null)) {
                    if (cursor == null) throw new IOException("Ordner kann nicht aufgelistet werden");
                    while (cursor.moveToNext()) {
                        String name = cursor.getString(1);
                        if (name == null || !name.toLowerCase(Locale.ROOT).endsWith(".json")
                                || DocumentsContract.Document.MIME_TYPE_DIR.equals(cursor.getString(2))) continue;
                        if (matches.size() >= MAX_JSON_CHOICES) {
                            throw new IOException("Mehr als " + MAX_JSON_CHOICES + " JSON-Dateien. Bitte einen kleineren Ordner wählen.");
                        }
                        Uri file = DocumentsContract.buildDocumentUriUsingTree(tree, cursor.getString(0));
                        matches.add(new JsonChoice(name, file));
                    }
                }
                matches.sort((a, b) -> a.name.compareToIgnoreCase(b.name));
                runOnUiThread(() -> presentJsonChoices(matches));
            } catch (Exception exception) {
                runOnUiThread(() -> new AlertDialog.Builder(this)
                        .setTitle("Ordner nicht lesbar")
                        .setMessage(exception.getMessage())
                        .setPositiveButton("Anderen Ordner auswählen", (dialog, which) -> chooseJsonFolder())
                        .setNegativeButton("Schließen", null).show());
            }
        });
    }

    private void presentJsonChoices(List<JsonChoice> choices) {
        if (choices.isEmpty()) {
            status.setText("In diesem Ordner wurden keine .json-Dateien gefunden.");
            new AlertDialog.Builder(this)
                    .setTitle("Keine JSON-Dateien")
                    .setMessage("Bitte den Ordner wählen, der die Gesprächsdateien direkt enthält. "
                            + "Android lässt den Download-Hauptordner möglicherweise nicht auswählen; "
                            + "verwende bei Bedarf einen Unterordner in Downloads.")
                    .setPositiveButton("Ordner erneut wählen", (dialog, which) -> chooseJsonFolder())
                    .setNegativeButton("Schließen", null).show();
            return;
        }

        String[] names = new String[choices.size()];
        boolean[] selected = new boolean[choices.size()];
        for (int i = 0; i < choices.size(); i++) names[i] = choices.get(i).name;
        AlertDialog dialog = new AlertDialog.Builder(this)
                .setTitle("Nur JSON · " + choices.size() + " Datei(en)")
                .setMultiChoiceItems(names, selected, (whichDialog, index, checked) -> {
                    selected[index] = checked;
                    boolean any = false;
                    for (boolean value : selected) if (value) { any = true; break; }
                    ((AlertDialog) whichDialog).getButton(AlertDialog.BUTTON_POSITIVE).setEnabled(any);
                })
                .setNegativeButton("Abbrechen", null)
                .setPositiveButton("Ausgewählte importieren", (whichDialog, which) -> {
                    List<Uri> files = new ArrayList<>();
                    for (int i = 0; i < selected.length; i++) {
                        if (selected[i]) files.add(choices.get(i).uri);
                    }
                    startImport(files);
                }).create();
        dialog.setOnShowListener(ignored -> dialog.getButton(AlertDialog.BUTTON_POSITIVE).setEnabled(false));
        status.setText("Nur JSON-Dateien · bitte Dateien auswählen");
        dialog.show();
    }

    private void importFolder(Uri tree) {
        if (importing) return;
        status.setText("Suche conversations-*.json im ausgewählten Ordner …");
        importWorker.execute(() -> {
            try {
                TreeMap<String, Uri> selected = new TreeMap<>();
                String treeId = DocumentsContract.getTreeDocumentId(tree);
                Uri children = DocumentsContract.buildChildDocumentsUriUsingTree(tree, treeId);
                String[] projection = {
                        DocumentsContract.Document.COLUMN_DOCUMENT_ID,
                        DocumentsContract.Document.COLUMN_DISPLAY_NAME,
                        DocumentsContract.Document.COLUMN_MIME_TYPE
                };
                try (Cursor cursor = getContentResolver().query(children, projection, null, null, null)) {
                    if (cursor == null) throw new IOException("Ordnerinhalt nicht lesbar");
                    while (cursor.moveToNext()) {
                        String id = cursor.getString(0);
                        String name = cursor.getString(1);
                        String mime = cursor.getString(2);
                        if (name == null || DocumentsContract.Document.MIME_TYPE_DIR.equals(mime)) continue;
                        if (!name.matches("conversations(-[0-9]+)?\\.json")) continue;
                        selected.put(name, DocumentsContract.buildDocumentUriUsingTree(tree, id));
                    }
                }
                if (selected.isEmpty()) throw new IOException("Keine conversations-*.json gefunden. Bitte den Unterordner ChatGPT_Rettung_2026-11-08 auswählen.");
                runOnUiThread(() -> startImport(new ArrayList<>(selected.values())));
            } catch (Exception exception) {
                runOnUiThread(() -> new AlertDialog.Builder(this)
                        .setTitle("Importordner nicht lesbar")
                        .setMessage(exception.getMessage())
                        .setPositiveButton("Ordner neu auswählen", (dialog, which) -> chooseFolder())
                        .setNegativeButton("Schließen", null).show());
            }
        });
    }

    private void startImport(List<Uri> files) {
        if (files.isEmpty() || importing) return;
        importing = true;
        status.setText("Import läuft … (" + files.size() + " Datei(en))");
        importWorker.execute(() -> {
            ChatStore.ImportResult result = store.importFiles(files, (added, updated, unchanged) ->
                    runOnUiThread(() -> status.setText("Import: " + added + " neu, " + updated
                            + " geändert, " + unchanged + " bereits identisch …")));
            runOnUiThread(() -> {
                importing = false;
                importSummary = result.summary();
                refresh();
            });
        });
    }

    private void refresh() {
        if (store == null) return;
        List<ChatStore.Entry> all = store.snapshot();
        int project = 0;
        for (ChatStore.Entry entry : all) if (ChatStore.PROJECT.equals(entry.category)) project++;
        counts.setText(all.size() + " Gespräche · " + project + " UniverseLab · "
                + (all.size() - project) + " weitere");
        // Papierkorbzahl wird im Archiv-Menü bei jedem Öffnen frisch gelesen.
        if (firstRunHint != null) firstRunHint.setVisibility(all.isEmpty() ? View.VISIBLE : View.GONE);
        scheduleSearch();
    }

    private void scheduleSearch() {
        if (search == null || store == null) return;
        int serial = searchVersion.incrementAndGet();
        String phrase = search.getText().toString();
        String selected = category;
        List<ChatStore.Entry> copy = store.snapshot();
        handler.postDelayed(() -> {
            if (searchVersion.get() != serial) return;
            status.setText(phrase.trim().isEmpty() ? importSummary : "Suche im Archiv …");
            searchWorker.execute(() -> {
                List<ChatStore.Entry> matches = ChatStore.search(copy, selected, phrase,
                        () -> searchVersion.get() != serial || Thread.currentThread().isInterrupted(),
                        store.privateConversationDirectory());
                runOnUiThread(() -> {
                    if (searchVersion.get() != serial) return;
                    displayed.clear();
                    displayed.addAll(matches);
                    adapter.notifyDataSetChanged();
                    if (!phrase.trim().isEmpty()) status.setText(matches.size() + " Treffer · nach passenden Suchwörtern sortiert");
                    else status.setText(importSummary);
                });
            });
        }, 220);
    }

    @Override protected void onDestroy() {
        cancelStorageScan.set(true);
        searchVersion.incrementAndGet();
        handler.removeCallbacksAndMessages(null);
        searchWorker.shutdownNow();
        importWorker.shutdownNow();
        super.onDestroy();
    }

    private final class ChatAdapter extends BaseAdapter {
        @Override public int getCount() { return displayed.size(); }
        @Override public Object getItem(int position) { return displayed.get(position); }
        @Override public long getItemId(int position) { return position; }

        @Override public View getView(int position, View convertView, ViewGroup parent) {
            LinearLayout box = Ui.column(MainActivity.this, 10);
            Ui.outlineSurface(MainActivity.this, box);
            ChatStore.Entry entry = displayed.get(position);
            TextView title = Ui.text(MainActivity.this, entry.title, 16, true);
            title.setMaxLines(3);
            box.addView(title);
            String description = entry.prettyDate() + " · " +
                    (ChatStore.PROJECT.equals(entry.category) ? "UniverseLab" : "Weitere Chats");
            TextView sub = Ui.text(MainActivity.this, description, 12, false);
            sub.setTextColor(Ui.MUTED);
            box.addView(sub);
            return box;
        }
    }
}
