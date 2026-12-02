package de.universelab.chatarchiv;

import org.junit.Rule;
import org.junit.Test;
import org.junit.rules.TemporaryFolder;
import org.json.JSONArray;
import org.json.JSONObject;

import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.atomic.AtomicBoolean;

import static org.junit.Assert.*;

public class BackupRestoreTest {
    @Rule public TemporaryFolder temp = new TemporaryFolder();
    private final String activeId = "test-aktiv";
    private final String activeStem = ResearchRegister.fingerprint(activeId);
    private final String older = "{\"id\":\"test-aktiv\",\"title\":\"Ältere Fassung\"}";
    private final String revision = "conversation-versions/" + activeStem + "-"
            + ResearchRegister.fingerprint(older) + ".json";
    private final List<ArchiveBundle.Item> items = new ArrayList<>();

    private void file(String name, String content) throws Exception {
        File f = temp.newFile();
        Files.write(f.toPath(), content.getBytes(StandardCharsets.UTF_8));
        items.add(new ArchiveBundle.Item(name, f));
    }

    private byte[] fixture(boolean badIndex, boolean badRegister) throws Exception {
        JSONArray rows = new JSONArray();
        for (String id : new String[]{activeId, "papierkorb-id"}) {
            boolean active = activeId.equals(id);
            String stem = ResearchRegister.fingerprint(id);
            String body = new JSONObject().put("id", id).put("mapping", new JSONObject()).toString();
            rows.put(new JSONObject().put("id", id).put("file", stem + ".json")
                    .put("category", active ? ChatStore.PROJECT : ChatStore.TRASH)
                    .put("title", "Lokal").put("custom_title", true).put("original_title", "Original")
                    .put("digest", badIndex ? "falsch" : ResearchRegister.fingerprint(body)));
            file("conversations/" + stem + ".json", body);
        }
        file("index.json", rows.toString());
        file("conversations/" + activeStem + ".search", "α Physik");
        file(revision, older);
        String entry = new JSONObject().put("id", activeStem).put("chat_id", activeId)
                .put("message_number", 1).put("stage", ResearchRegister.STAGES[0])
                .put("state", ResearchRegister.STATES[0]).put("note", "Prüfen").toString();
        file(ResearchRegister.FILE_NAME, badRegister ? "{}" :
                "{\"format\":\"universelab-research-register\",\"version\":1,\"entries\":[" + entry + "]}");
        ByteArrayOutputStream output = new ByteArrayOutputStream();
        ArchiveBundle.create(output, items, 1, 1, 1, 1, () -> false, (n,t) -> {});
        return output.toByteArray();
    }

    private File target() { return new File(temp.getRoot(), "qa-archive"); }

    private ArchiveBundle.Report install(byte[] zip) throws Exception {
        return BackupRestore.install(target(), new ByteArrayInputStream(zip), () -> false, (n,t) -> {});
    }

    @Test public void roundTripPreservesAllPayloadsAndRegister() throws Exception {
        byte[] zip = fixture(false, false);
        ArchiveBundle.Report result = install(zip);
        assertEquals(1, result.active);
        assertEquals(1, result.trash);
        assertEquals(1, result.versions);
        assertEquals(1, result.missingSearch);
        for (ArchiveBundle.Item item : items) assertArrayEquals(Files.readAllBytes(item.source.toPath()),
                Files.readAllBytes(new File(target(), item.name).toPath()));
        ResearchRegister register = new ResearchRegister(new File(target(), ResearchRegister.FILE_NAME));
        assertEquals("Prüfen", register.snapshot().get(0).note);
        assertThrows(java.io.IOException.class, () -> install(zip));
        assertTrue(new File(target(), revision).isFile());
    }

    @Test public void rejectsConsistentlyHashedButInvalidChatIndex() throws Exception {
        byte[] zip = fixture(true, false);
        assertThrows(java.io.IOException.class, () -> install(zip));
        assertFalse(target().exists());
    }

    @Test public void rejectsUnreadableResearchRegister() throws Exception {
        byte[] zip = fixture(false, true);
        assertThrows(java.io.IOException.class, () -> install(zip));
        assertFalse(target().exists());
    }

    @Test public void cancellationAndProcessLeftoversAllowRetry() throws Exception {
        byte[] zip = fixture(false, false);
        AtomicBoolean stop = new AtomicBoolean();
        assertThrows(java.io.IOException.class, () -> BackupRestore.install(target(),
                new ByteArrayInputStream(zip), stop::get, (n,t) -> stop.set(true)));
        assertFalse(target().exists());
        File pending = new File(temp.getRoot(), ".restore-pending");
        assertFalse(pending.exists());
        assertTrue(pending.mkdir());
        Files.write(new File(pending, "stale").toPath(), new byte[]{1});
        install(zip);
        assertFalse(new File(target(), "stale").exists());
    }
}
