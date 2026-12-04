package de.universelab.chatarchiv;

import org.junit.Test;
import org.junit.Rule;
import org.junit.rules.TemporaryFolder;
import org.json.*;
import java.util.*;
import java.util.concurrent.CancellationException;
import java.nio.file.Files;
import java.io.File;
import java.io.IOException;
import static org.junit.Assert.*;

public class ProjectAtlasTest {
    @Rule public TemporaryFolder tmp = new TemporaryFolder();

    @Test public void prioritizesTitleAndKeepsPassagesVerbatim() {
        List<ConversationLogic.Message> messages = Arrays.asList(
            new ConversationLogic.Message("user","Unsere Küche braucht einen Speiseplan."),
            new ConversationLogic.Message("assistant","Die Kamera wurde nicht getestet."),
            new ConversationLogic.Message("user","Korrektur: Bitte Variante B verwenden."),
            new ConversationLogic.Message("assistant","Noch offen ist die Warenanforderung."));
        ProjectAtlas.Summary s = ProjectAtlas.summarize("Speiseplan KW 53",messages,()->false);
        assertEquals("Küche",s.topics.get(0));
        assertEquals(4,s.messages);
        assertTrue(s.quotes.stream().anyMatch(q->q.number==3 && q.label.equals("Korrekturhinweis")));
        assertTrue(s.quotes.stream().anyMatch(q->q.number==4 && q.label.equals("Aussage zum Prüfstand")));
        for(ProjectAtlas.Quote q:s.quotes) {
            assertTrue(ProjectAtlas.matches(q,messages));
            assertFalse(q.label.equals("Berichtetes Ergebnis"));
        }
        assertFalse(ProjectAtlas.matches(s.quotes.get(0),Collections.emptyList()));
        assertFalse(ProjectAtlas.matches(s.quotes.get(0),Collections.singletonList(
                new ConversationLogic.Message("user","Geänderte Textfassung"))));
    }

    @Test public void coversLongBodyAndOldMessages() {
        List<ConversationLogic.Message> m = new ArrayList<>();
        char[] pad = new char[125000]; Arrays.fill(pad,'x');
        m.add(new ConversationLogic.Message("user",new String(pad)+" Korrektur: Hyperzeit statt Normalzeit."));
        for(int i=1;i<=360;i++) m.add(new ConversationLogic.Message("assistant","Eine weitere Zeile."));
        ProjectAtlas.Summary s = ProjectAtlas.summarize("Modell",m,()->false);
        assertTrue(s.topics.contains("UniverseLab"));
        ProjectAtlas.Quote q = s.quotes.stream().filter(x->x.label.equals("Korrekturhinweis")).findFirst().get();
        assertEquals(1,q.number);
        assertTrue(q.text.contains("Korrektur: Hyperzeit"));
        assertTrue(ProjectAtlas.matches(q,m));
        assertTrue(s.quotes.stream().anyMatch(x->x.number==361));
    }

    @Test(expected=CancellationException.class) public void scanCanStop() {
        ProjectAtlas.summarize("Test",Collections.singletonList(
            new ConversationLogic.Message("user","Test")),()->true);
    }

    @Test public void defaultTagsAndEmptyArchive() {
        ProjectAtlas.Summary s = ProjectAtlas.summarize("Archiv",Collections.emptyList(),()->false);
        assertEquals(Collections.singletonList("Ohne Themenzuordnung"),s.topics);
        assertTrue(s.quotes.isEmpty());
    }

    @Test public void registerAndTopicsSurviveEachOthersWritesAndBackupCopy() throws Exception {
        File f = new File(tmp.getRoot(),ResearchRegister.FILE_NAME);
        ProjectTags.set(f,"chat1",Arrays.asList("Physik","Quellen"));
        ProjectTags.storeRecords(f,new JSONArray());
        File copy = new File(tmp.getRoot(),"restored.json");
        Files.copy(f.toPath(),copy.toPath());
        assertTrue(new ResearchRegister(copy).snapshot().isEmpty());
        assertEquals(Arrays.asList("Physik","Quellen"),ProjectTags.load(copy).get("chat1"));
        JSONArray rows = new JSONArray().put(new JSONObject().put("marker",42));
        ProjectTags.storeRecords(f,rows);
        ProjectTags.set(f,"chat1",Collections.emptyList());
        assertTrue(ProjectTags.load(f).isEmpty());
        assertEquals(42,new JSONObject(new String(Files.readAllBytes(f.toPath()),"UTF-8"))
                .getJSONArray("entries").getJSONObject(0).getInt("marker"));
    }

    @Test public void invalidTagDoesNotOverwriteGoodState() throws Exception {
        File f = new File(tmp.getRoot(),ResearchRegister.FILE_NAME);
        ProjectTags.set(f,"a",Collections.singletonList("Alt"));
        try { ProjectTags.set(f,"a",Collections.singletonList("X\nY")); fail(); }
        catch(IOException expected) { assertEquals(Collections.singletonList("Alt"),ProjectTags.load(f).get("a")); }
    }
}
