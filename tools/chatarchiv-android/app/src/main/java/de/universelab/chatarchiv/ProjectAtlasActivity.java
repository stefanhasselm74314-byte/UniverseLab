package de.universelab.chatarchiv;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.Intent;
import android.os.Bundle;
import android.text.TextUtils;
import android.view.View;
import android.view.ViewGroup;
import android.widget.*;
import java.io.File;
import java.io.IOException;
import java.util.*;
import java.util.concurrent.*;
import java.util.concurrent.atomic.AtomicBoolean;

public final class ProjectAtlasActivity extends Activity {
    private static final class Row {
        final ChatStore.Entry chat;
        final ProjectAtlas.Summary summary;
        Row(ChatStore.Entry chat, ProjectAtlas.Summary summary) {
            this.chat = chat;
            this.summary = summary;
        }
    }

    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private final AtomicBoolean stopped = new AtomicBoolean();
    private final List<Row> rows = new ArrayList<>(), visible = new ArrayList<>();
    private Map<String,List<String>> overrides = new HashMap<>();
    private String selected = null;
    private Button topics, action;
    private TextView status;
    private BaseAdapter adapter;
    private boolean running;
    private File registerFile;

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        registerFile = new File(ChatStore.archiveRoot(this), ResearchRegister.FILE_NAME);
        LinearLayout root = Ui.column(this, 12);
        Ui.applySystemBarInsets(root);
        root.addView(Ui.text(this, "Projektübersicht", 24, true));
        topics = Ui.button(this, "Alle Themen");
        topics.setOnClickListener(v -> chooseTopic());
        root.addView(topics);
        action = Ui.button(this, "Aktualisieren");
        action.setOnClickListener(v -> {
            if (running) { stopped.set(true); action.setEnabled(false); }
            else scan();
        });
        root.addView(action);
        status = Ui.text(this, "", 14, false);
        root.addView(status);
        ListView list = new ListView(this);
        Ui.configurePersistentFastScroll(list);
        adapter = new BaseAdapter() {
            public int getCount() { return visible.size(); }
            public Object getItem(int i) { return visible.get(i); }
            public long getItemId(int i) { return i; }
            public View getView(int i, View cached, ViewGroup parent) {
                View item = cached != null ? cached : getLayoutInflater().inflate(
                        android.R.layout.simple_list_item_2, parent, false);
                TextView title = item.findViewById(android.R.id.text1);
                TextView subtitle = item.findViewById(android.R.id.text2);
                Row row = visible.get(i);
                title.setText(row.chat.title);
                title.setTextColor(Ui.TEXT);
                subtitle.setText(TextUtils.join(" · ", names(row)));
                subtitle.setTextColor(Ui.MUTED);
                return item;
            }
        };
        list.setAdapter(adapter);
        list.setOnItemClickListener((parent, view, index, id) -> detail(visible.get(index)));
        root.addView(list, Ui.fillRemaining());
        setContentView(root);
        scan();
    }

    private void scan() {
        running = true;
        stopped.set(false);
        rows.clear();
        refresh();
        topics.setEnabled(false);
        action.setEnabled(true);
        action.setText("Auswertung anhalten");
        status.setText("Archiv wird gelesen …");
        worker.execute(() -> {
            List<Row> result = new ArrayList<>();
            int skipped = 0, total = 0;
            Map<String,List<String>> saved = new HashMap<>();
            String outcome;
            try {
                saved = ProjectTags.load(registerFile);
                ChatStore store = new ChatStore(this);
                List<ChatStore.Entry> chats = store.snapshot();
                total = chats.size();
                ResearchScan scan = new ResearchScan(true, stopped::get);
                for (ChatStore.Entry chat : chats) {
                    scan.checkpoint();
                    try {
                        List<ConversationLogic.Message> messages = ConversationLogic.visibleMessages(
                                store.loadConversation(chat.id), scan);
                        result.add(new Row(chat, ProjectAtlas.summarize(chat.title, messages, stopped::get)));
                    } catch (IOException | IllegalArgumentException error) { skipped++; }
                    int done = result.size() + skipped;
                    if (done == 1 || done % 10 == 0) {
                        String progress = done + " von " + total + " Chats gelesen";
                        runOnUiThread(() -> status.setText(progress));
                    }
                }
                outcome = "Auswertung abgeschlossen";
            } catch (CancellationException cancelled) { outcome = "Auswertung angehalten"; }
            catch (Exception error) { outcome = "Auswertung unterbrochen · " + error.getMessage(); }
            String report = outcome + " · " + result.size() + " von " + total + " Chats ausgewertet"
                    + (skipped > 0 ? " · " + skipped + " nicht lesbar" : "");
            Map<String,List<String>> loaded = saved;
            runOnUiThread(() -> {
                if (isDestroyed() || isFinishing()) return;
                overrides = loaded;
                rows.addAll(result);
                running = false;
                refresh();
                status.setText(report);
                topics.setEnabled(!rows.isEmpty());
                action.setEnabled(true);
                action.setText("Aktualisieren");
            });
        });
    }

    private List<String> names(Row row) {
        return overrides.getOrDefault(row.chat.id, row.summary.topics);
    }

    private void refresh() {
        visible.clear();
        for (Row row : rows) if (selected == null || names(row).contains(selected)) visible.add(row);
        adapter.notifyDataSetChanged();
        topics.setText((selected == null ? "Alle Themen" : selected) + " (" + visible.size() + ") ▾");
    }

    private void chooseTopic() {
        Map<String,Integer> counts = new TreeMap<>();
        for (Row row : rows) for (String name : names(row)) counts.merge(name, 1, Integer::sum);
        List<String> keys = new ArrayList<>(counts.keySet());
        List<String> labels = new ArrayList<>();
        labels.add("Alle Themen (" + rows.size() + ")");
        for (String key : keys) labels.add(key + " (" + counts.get(key) + ")");
        Ui.showFramedMenu(this, "Nach Thema filtern", labels.toArray(new String[0]), "Schließen",
                (dialog, index) -> { selected = index == 0 ? null : keys.get(index-1); refresh(); });
    }

    private void detail(Row row) {
        ScrollView scroll = new ScrollView(this);
        LinearLayout panel = Ui.column(this, 12);
        scroll.addView(panel);
        panel.addView(Ui.text(this, TextUtils.join(" · ", names(row)), 16, true));
        panel.addView(Ui.text(this, row.summary.messages + " sichtbare Beiträge · "
                + (overrides.containsKey(row.chat.id) ? "eigene Themen" : "automatische Themen"), 14, false));
        Button edit = Ui.button(this, "Themen bearbeiten");
        panel.addView(edit);
        panel.addView(Ui.text(this, "Kurzfassung aus Originalpassagen", 18, true));
        if (row.summary.quotes.isEmpty()) panel.addView(Ui.text(this, "Keine sichtbare Textpassage.", 14, false));
        for (ProjectAtlas.Quote quote : row.summary.quotes) {
            String role = "user".equals(quote.role) ? "Nutzer" : "Assistent";
            panel.addView(Ui.text(this, quote.label + " · " + role + " · Beitrag " + quote.number, 14, true));
            panel.addView(Ui.text(this, quote.text, 16, false));
            Button source = Ui.button(this, "Originalbeitrag " + quote.number + " öffnen");
            source.setOnClickListener(v -> openSource(row, quote));
            panel.addView(source);
        }
        AlertDialog dialog = new AlertDialog.Builder(this).setTitle(row.chat.title).setView(scroll)
                .setNegativeButton("Schließen", null).show();
        edit.setOnClickListener(v -> { dialog.dismiss(); editTopics(row); });
    }

    private void openSource(Row row, ProjectAtlas.Quote quote) {
        worker.execute(() -> {
            try {
                ChatStore store = new ChatStore(this);
                ChatStore.Entry current = null;
                for (ChatStore.Entry entry : store.snapshot()) if (entry.id.equals(row.chat.id)) { current=entry; break; }
                if (current == null || !row.chat.digest.equals(current.digest)
                        || !ProjectAtlas.matches(quote, ConversationLogic.visibleMessages(store.loadConversation(row.chat.id))))
                    throw new IOException("Die Chatfassung hat sich geändert. Bitte die Projektübersicht aktualisieren.");
                runOnUiThread(() -> {
                    if (!isDestroyed() && !isFinishing()) startActivity(new Intent(this, ConversationActivity.class)
                            .putExtra("chatId", row.chat.id).putExtra("focusMessageIndex", quote.number - 1));
                });
            } catch (Exception error) { report(error); }
        });
    }

    private void editTopics(Row row) {
        EditText input = new EditText(this);
        input.setSingleLine(false);
        input.setText(TextUtils.join("\n", names(row)));
        AlertDialog dialog = new AlertDialog.Builder(this).setTitle("Ein Thema je Zeile")
                .setView(input).setPositiveButton("Speichern", null).setNegativeButton("Abbrechen", null)
                .setNeutralButton("Automatik", null).show();
        dialog.getButton(-3).setOnClickListener(v -> save(row, Collections.emptyList(), dialog));
        dialog.getButton(-1).setOnClickListener(v -> {
            List<String> values = new ArrayList<>();
            for (String line : input.getText().toString().split("\n")) {
                String name = line.trim();
                if (!name.isEmpty() && !values.contains(name)) values.add(name);
            }
            save(row, values, dialog);
        });
    }

    private void save(Row row, List<String> values, AlertDialog dialog) {
        dialog.getButton(-1).setEnabled(false);
        dialog.getButton(-3).setEnabled(false);
        worker.execute(() -> {
            try {
                ProjectTags.set(registerFile, row.chat.id, values);
                runOnUiThread(() -> {
                    if (isDestroyed() || isFinishing()) return;
                    if (values.isEmpty()) overrides.remove(row.chat.id); else overrides.put(row.chat.id, values);
                    refresh();
                    dialog.dismiss();
                    detail(row);
                });
            } catch (IOException error) {
                report(error);
                runOnUiThread(() -> { dialog.getButton(-1).setEnabled(true); dialog.getButton(-3).setEnabled(true); });
            }
        });
    }

    private void report(Exception error) {
        runOnUiThread(() -> {
            if (!isDestroyed() && !isFinishing()) new AlertDialog.Builder(this).setMessage(error.getMessage())
                    .setPositiveButton("Schließen", null).show();
        });
    }

    @Override protected void onDestroy() {
        stopped.set(true);
        worker.shutdownNow();
        super.onDestroy();
    }
}
