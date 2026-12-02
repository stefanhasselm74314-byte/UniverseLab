package de.universelab.chatarchiv;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.File;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.StandardCopyOption;
import java.util.HashSet;
import java.util.Map;
import java.util.Set;

/** Publish an entire verified QA archive by one rename on internal storage. */
final class BackupRestore {
    static synchronized ArchiveBundle.Report install(File target, InputStream input,
            ChatStore.Cancelled cancelled, ChatStore.ExportProgress progress) throws IOException {
        if (target.exists()) throw new IOException("Testarchiv bereits vorhanden");
        File stage = new File(target.getParentFile(), ".restore-pending");
        // A killed process may leave a staging tree. Only this fixed private path is disposable.
        removeStage(stage);
        Files.createDirectory(stage.toPath());
        try {
            Files.createDirectory(new File(stage, "conversations").toPath());
            Files.createDirectory(new File(stage, "conversation-versions").toPath());
            ArchiveBundle.Report report = ArchiveBundle.readVerified(input, cancelled, progress, stage);
            if (cancelled.isCancelled() || Thread.currentThread().isInterrupted())
                throw new IOException("Wiederherstellung abgebrochen");
            Files.move(stage.toPath(), target.toPath(), StandardCopyOption.ATOMIC_MOVE);
            return report;
        } finally {
            removeStage(stage);
        }
    }

    private static void removeStage(File file) throws IOException {
        if (file.isDirectory()) {
            File[] children = file.listFiles();
            if (children == null) throw new IOException("Vorbereitung nicht lesbar");
            for (File child : children) removeStage(child);
        }
        Files.deleteIfExists(file.toPath());
    }

    static void validate(File stage, Map<String, String> hashes, JSONObject manifest)
            throws IOException, JSONException {
        File index = new File(stage, "index.json");
        if (index.length() > 32L * 1024 * 1024) throw new IOException("Index über 32 MiB");
        JSONArray rows = new JSONArray(new String(Files.readAllBytes(index.toPath()), StandardCharsets.UTF_8));
        Set<String> stems = new HashSet<>();
        int active = 0, trash = 0, missing = 0, versions = 0;
        for (int i = 0; i < rows.length(); i++) {
            JSONObject row = rows.getJSONObject(i);
            String id = row.getString("id");
            String stem = ResearchRegister.fingerprint(id);
            String name = row.getString("file");
            String digest = hashes.get("conversations/" + name);
            if (id.isEmpty() || !stems.add(stem) || !name.equals(stem + ".json") || digest == null)
                throw new IOException("Widerspruch zwischen Index und Hauptfassung");
            String indexedDigest = row.optString("digest", "");
            if (!indexedDigest.isEmpty() && !digest.equals(indexedDigest))
                throw new IOException("Hauptfassung weicht vom Gesprächsindex ab");
            String category = row.optString("category", ChatStore.OTHER);
            if (ChatStore.TRASH.equals(category) || "loeschung-ausstehend".equals(category)) trash++;
            else if (ChatStore.PROJECT.equals(category) || ChatStore.OTHER.equals(category)) active++;
            else throw new IOException("Unbekannte Chatkategorie");
            if (!hashes.containsKey("conversations/" + stem + ".search")) missing++;
        }
        for (Map.Entry<String, String> entry : hashes.entrySet()) {
            String name = entry.getKey();
            if (name.startsWith("conversations/") && !stems.contains(name.substring(name.indexOf('/') + 1, name.lastIndexOf('.'))))
                throw new IOException("Gesprächsdatei ohne Indexeintrag");
            if (name.startsWith("conversation-versions/")) {
                String filename = name.substring("conversation-versions/".length());
                if (!entry.getValue().equals(filename.substring(filename.indexOf('-') + 1, filename.lastIndexOf('.'))))
                    throw new IOException("Altversion mit abweichender Prüfsumme");
                versions++;
            }
        }
        if (active != manifest.getInt("active") || trash != manifest.getInt("trash")
                || versions != manifest.getInt("historical_versions")
                || missing != manifest.getInt("missing_search_indexes"))
            throw new IOException("Bestandszahlen im Manifest weichen ab");
        new ResearchRegister(new File(stage, ResearchRegister.FILE_NAME));
    }

    private BackupRestore() { }
}
