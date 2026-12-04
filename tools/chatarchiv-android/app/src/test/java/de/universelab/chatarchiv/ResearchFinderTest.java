package de.universelab.chatarchiv;

import org.junit.Test;

import java.util.Arrays;
import java.util.Collections;
import java.util.List;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertTrue;

public final class ResearchFinderTest {
    private static ResearchScan full() { return new ResearchScan(true, () -> false); }

    @Test public void fullScanIncludesFirstOf351MessagesAndKeepsSourceIndex() {
        List<ConversationLogic.Message> messages = new java.util.ArrayList<>();
        messages.add(new ConversationLogic.Message("user", "[OFFEN] Frühe Frage zur Nullmode."));
        messages.addAll(Collections.nCopies(350, new ConversationLogic.Message("assistant", "Gelesen.")));
        ResearchScan quick = new ResearchScan(false, () -> false);
        assertTrue(ResearchFinder.extract("chat", "HZT", messages, 5, quick).isEmpty());
        assertEquals(350, quick.visited);
        ResearchScan scan = full();
        List<ResearchFinder.Finding> all = ResearchFinder.extract("chat", "HZT", messages, 5, scan);
        assertEquals(351, scan.visited);
        assertEquals(0, scan.partial);
        assertEquals(1, all.size());
        assertEquals(1, all.get(0).messageNumber);
    }

    @Test public void fullScanIncludesLongPrefixAndAllMatchingLines() {
        StringBuilder text = new StringBuilder("[OFFEN] Erste Frage zur Geometrie.\n");
        for (int i = 0; i < 25000; i++) text.append("Text.\n");
        for (int i = 0; i < 125; i++) text.append("[OFFEN] Berechnung prüfen ").append(i).append("\n");
        List<ConversationLogic.Message> messages = Collections.singletonList(
                new ConversationLogic.Message("user", text.toString()));
        List<ResearchFinder.Finding> all = ResearchFinder.extract("chat", "Test", messages, 5, full());
        assertEquals(126, all.size());
        assertTrue(all.get(0).excerpt.contains("Erste Frage"));
    }

    @Test public void fullScanKeepsIndependentSourcesForRepeatedStatements() {
        ConversationLogic.Message m = new ConversationLogic.Message("user", "[OFFEN] Normierung prüfen.");
        List<ConversationLogic.Message> messages = Arrays.asList(m, m);
        assertEquals(2, ResearchFinder.extract("chat", "Test", messages, 5, full()).size());
    }

    @Test public void fullTimelineReadsOldStatusAndBeyond150Events() {
        List<ConversationLogic.Message> messages = new java.util.ArrayList<>();
        for (int i = 0; i < 351; i++)
            messages.add(new ConversationLogic.Message("user", "K-2T.27 abgeschlossen."));
        List<ResearchTimeline.StatusEvidence> events = ResearchTimeline.collect("a", "Test", messages, full());
        assertEquals(351, events.size());
        assertEquals(1, events.get(0).messageNumber);
        assertEquals(351, events.get(350).messageNumber);
    }

    @Test public void stopInterruptsCurrentConversation() {
        java.util.concurrent.atomic.AtomicInteger checks = new java.util.concurrent.atomic.AtomicInteger();
        ResearchScan scan = new ResearchScan(true, () -> checks.incrementAndGet() > 5);
        org.junit.Assert.assertThrows(java.util.concurrent.CancellationException.class,
                () -> ResearchFinder.extract("a", "Test", Collections.nCopies(351,
                        new ConversationLogic.Message("user", "Text.")), 5, scan));
        assertTrue(scan.visited < 351);
    }

    @Test public void fullPathRejectsBrokenParentAndAcceptsNullRoot() throws Exception {
        org.json.JSONObject leaf = new org.json.JSONObject().put("parent", "missing");
        org.json.JSONObject chat = new org.json.JSONObject().put("current_node", "leaf")
                .put("mapping", new org.json.JSONObject().put("leaf", leaf));
        org.junit.Assert.assertThrows(IllegalArgumentException.class,
                () -> ConversationLogic.visibleMessages(chat, full()));
        leaf.put("parent", org.json.JSONObject.NULL);
        assertTrue(ConversationLogic.visibleMessages(chat, full()).isEmpty());
    }

    @Test public void reportsBlockerWithTraceableMessageNumber() {
        List<ConversationLogic.Message> chat = Arrays.asList(
                new ConversationLogic.Message("user", "Go"),
                new ConversationLogic.Message("assistant",
                        "K-2T.27: Die Isolation ist ein BLOCKER, noch nicht qualifiziert."));
        List<ResearchFinder.Finding> results = ResearchFinder.extract("id", "Schiff", chat, 5);
        assertEquals(1, results.size());
        assertEquals("Blocker", results.get(0).kind);
        assertEquals(2, results.get(0).messageNumber);
        assertEquals("id", results.get(0).chatId);
    }

    @Test public void doesNotInventAProblemFromOrdinaryConversation() {
        List<ResearchFinder.Finding> results = ResearchFinder.extract("id", "Titel",
                Arrays.asList(new ConversationLogic.Message("user", "Go"),
                        new ConversationLogic.Message("assistant", "Die Berechnung ist fertig.")), 5);
        assertTrue(results.isEmpty());
    }

    @Test public void distinguishesOpenPointAndNextStep() {
        List<ConversationLogic.Message> chat = Collections.singletonList(
                new ConversationLogic.Message("assistant",
                        "[OFFEN] Nullmoden-Norm nicht nachgewiesen.\n"
                                + "Nächster Schritt: Eine unabhängige analytische Kontrolle aufstellen."));
        List<ResearchFinder.Finding> results = ResearchFinder.extract("id", "HZT", chat, 4);
        assertEquals(2, results.size());
        assertEquals("Offener Punkt", results.get(0).kind);
        assertEquals("Mathematik", results.get(0).field);
        assertEquals("Nächster Schritt", results.get(1).kind);
    }

    @Test public void honorsLimitAndKeepsUnverifiedStatus() {
        List<ResearchFinder.Finding> results = ResearchFinder.extract("id", "HZT",
                Collections.singletonList(new ConversationLogic.Message("assistant",
                        "[OFFEN] Erste prüfbare Frage.\n[OFFEN] Zweite prüfbare Frage.")), 1);
        assertEquals(1, results.size());
        assertFalse(results.get(0).question.isEmpty());
    }

    @Test public void olderBlockerOutranksNewerTodos() {
        List<ConversationLogic.Message> chat = Arrays.asList(
                new ConversationLogic.Message("assistant", "BLOCKER: Die Ghostfreiheit ist noch nicht belegt."),
                new ConversationLogic.Message("assistant", "TODO: Zuerst Tests ergänzen."),
                new ConversationLogic.Message("assistant", "TODO: Danach Dokumentation ergänzen."));
        List<ResearchFinder.Finding> results = ResearchFinder.extract("id", "HZT", chat, 1);
        assertEquals(1, results.size());
        assertEquals("Blocker", results.get(0).kind);
        assertEquals(1, results.get(0).messageNumber);
    }

    @Test public void ignoresTemplateFieldListFromRealDeviceScreenshot() {
        List<ResearchFinder.Finding> results = ResearchFinder.extract("id", "Medien Designer",
                Collections.singletonList(new ConversationLogic.Message("assistant",
                        "vollständiger Aufgabenblock mit Task-ID, Quelle, Lieferobjekt, "
                                + "Blocker, nächstem Schritt und Rückgaberoute;")), 5);
        assertTrue(results.isEmpty());
    }

    @Test public void ignoresExplicitNoBlockerEvenIfOpenIsMentionedAsALabel() {
        List<ResearchFinder.Finding> results = ResearchFinder.extract("id", "Medien Designer",
                Collections.singletonList(new ConversationLogic.Message("assistant",
                        "BLOCKER / ABHÄNGIGKEIT = keine für die technische Kommunikationsgrafik; "
                                + "offene Engineeringgeometrie bleibt sichtbar als OPEN, APPROX oder ENVELOPE gekennzeichnet")), 5);
        assertTrue(results.isEmpty());
    }

    @Test public void keepsActualBlockedBranchFromRealDeviceScreenshot() {
        List<ResearchFinder.Finding> results = ResearchFinder.extract("id", "Relativitätstheorien",
                Collections.singletonList(new ConversationLogic.Message("assistant",
                        "Radion | Möglicher zusätzlicher Freiheitsgrad | Leichter, "
                                + "ungescreenter Minimalzweig blockiert |")), 5);
        assertEquals(1, results.size());
        assertEquals("Blocker", results.get(0).kind);
        assertEquals("Physikalisches Modell", results.get(0).field);
    }

    @Test public void keepsExplicitNonReleaseGateAndItsGovernanceScope() {
        List<ResearchFinder.Finding> results = ResearchFinder.extract("id", "Website Absicherung",
                Collections.singletonList(new ConversationLogic.Message("assistant",
                        "Die Freigabesperren bleiben korrekt dokumentiert: "
                                + "K1-D NOT RELEASED und K1-E NOT ADMISSIBLE.")), 5);
        assertEquals(1, results.size());
        assertEquals("Blocker", results.get(0).kind);
        assertEquals("Governance", results.get(0).field);
    }

    @Test public void metadataPrefaceMustNotHideARealTaskBlocker() {
        List<ResearchFinder.Finding> results = ResearchFinder.extract("id", "HZT",
                Collections.singletonList(new ConversationLogic.Message("assistant",
                        "TASK-ID = Z8B-01; BLOCKER: Nullmoden-Norm ist nicht nachgewiesen.")), 5);
        assertEquals(1, results.size());
        assertEquals("Blocker", results.get(0).kind);
    }

    @Test public void ignoresNegatedConflictAndIncidentalKeyword() {
        List<ResearchFinder.Finding> results = ResearchFinder.extract("id", "Titel",
                Collections.singletonList(new ConversationLogic.Message("assistant",
                        "Es gibt keinen Widerspruch zwischen diesen beiden Definitionen.\n"
                                + "Die Tabelle hat eine Spalte Blocker für jeden Aufgabenblock.")), 5);
        assertTrue(results.isEmpty());
    }

    @Test public void politeConditionalDisagreementIsNotAResearchConflict() {
        List<ConversationLogic.Message> chat = Arrays.asList(
                new ConversationLogic.Message("user",
                        "Ich möchte dir da nicht reinreden, falls es deiner professionellen "
                                + "Meinung widerspricht, wähle eine andere."),
                new ConversationLogic.Message("assistant",
                        "Wenn das deiner fachlichen Einschätzung widerspricht, "
                                + "können wir die Darstellung ändern."));
        assertTrue(ResearchFinder.extract("id", "Hyperzeit Kapitel 4 Fortsetzung",
                chat, 20).isEmpty());
    }

    @Test public void ignoresSectionPlaceholdersAndNegatedContradiction() {
        List<ConversationLogic.Message> chat = Arrays.asList(
                new ConversationLogic.Message("assistant", "2.3 Noch offen / späterer Ausbau"),
                new ConversationLogic.Message("assistant",
                        "Die Vorhersage widerspricht den DESI-Daten nicht."));
        assertTrue(ResearchFinder.extract("id", "Hyperzeit Kapitel 4 Fortsetzung",
                chat, 20).isEmpty());
    }

    @Test public void stillReportsExplicitAndTechnicalContradictions() {
        List<ConversationLogic.Message> chat = Arrays.asList(
                new ConversationLogic.Message("assistant",
                        "Die D_M(z)-Vorhersage widerspricht den DESI-Messungen signifikant."),
                new ConversationLogic.Message("assistant",
                        "Wenn die Nullmode unnormiert bleibt, widerspricht die "
                                + "Randbedingung der Eichinvarianz."),
                new ConversationLogic.Message("assistant",
                        "[KONFLIKT] Z8B-01: Verschiedene Randbedingungen liefern "
                                + "unvereinbare Nullmoden."),
                new ConversationLogic.Message("assistant",
                        "Die Vorhersage widerspricht nicht nur DESI, sondern auch KiDS."));
        List<ResearchFinder.Finding> findings =
                ResearchFinder.extract("id", "6D-Hyperzeit", chat, 20);
        assertEquals(4, findings.size());
        for (ResearchFinder.Finding f : findings) assertEquals("Konflikt", f.kind);
    }


    private static ResearchFinder.Finding find(String title, String line) {
        List<ResearchFinder.Finding> findings = ResearchFinder.extract("id", title,
                Collections.singletonList(new ConversationLogic.Message("assistant", line)), 5);
        assertEquals(1, findings.size());
        return findings.get(0);
    }

    @Test public void organizationalActionInPhysicsChatIsNotAPhysicsBlocker() {
        ResearchFinder.Finding found = find("6D Hyperzeit Theorie",
                "1. Einreichung anlegen → blockiert");
        assertEquals("Blocker", found.kind);
        assertEquals(ResearchScope.ORGANIZATION, found.scope);
    }

    @Test public void unreleasedGateRemainsGovernance() {
        ResearchFinder.Finding found = find("HZT Konsistenzprüfung",
                "K1-D = NOT RELEASED.");
        assertEquals(ResearchScope.GOVERNANCE, found.scope);
    }

    @Test public void unresolvedNullmodeRemainsPhysics() {
        ResearchFinder.Finding found = find("HZT Konsistenzprüfung",
                "[OFFEN] Die Nullmoden-Norm ist nicht nachgewiesen.");
        assertEquals(ResearchScope.PHYSICS, found.scope);
    }

    @Test public void softwareProblemRemainsVisible() {
        ResearchFinder.Finding found = find("Hilfe Chat",
                "Blocker: Der Android APK-Export ist blockiert.");
        assertEquals(ResearchScope.SOFTWARE, found.scope);
    }

    @Test public void uncategorizedFindingStaysVisibleWithUnclearLabel() {
        ResearchFinder.Finding found = find("Allgemeine Prüfung",
                "[OFFEN] Eine konkrete Bedingung ist noch ungeklärt.");
        assertEquals(ResearchScope.UNCLEAR, found.scope);
    }

    @Test public void engineeringProblemRemainsEngineering() {
        ResearchFinder.Finding found = find("Raumschiff",
                "[OFFEN] Die Reaktor-Thermik ist noch nicht validiert.");
        assertEquals(ResearchScope.ENGINEERING, found.scope);
    }

    @Test public void ignoresEmptyOpenHeadingsWithoutDroppingRealWork() {
        List<ConversationLogic.Message> chat = Arrays.asList(
                new ConversationLogic.Message("assistant", "Noch offen für die nächste Stufe:"),
                new ConversationLogic.Message("assistant", "Was noch offen ist:"),
                new ConversationLogic.Message("assistant",
                        "[OFFEN] Die Nullmoden-Norm ist nicht nachgewiesen."));
        List<ResearchFinder.Finding> found =
                ResearchFinder.extract("id", "6D Hyperzeit", chat, 8);
        assertEquals(1, found.size());
        assertTrue(found.get(0).excerpt.contains("Nullmoden"));
    }

    @Test public void explicitOpenStatementAfterHeadingIsNotSuppressed() {
        ResearchFinder.Finding found = find("6D Hyperzeit",
                "Noch offen für die nächste Stufe: Die Norm der Nullmode ist nicht nachgewiesen.");
        assertEquals("Offener Punkt", found.kind);
    }

    @Test public void displayShowsActualLateSignalNotJustBeginningOfLongLine() {
        String line = "Status [SCREENING PASS]: " + "Abschnitt bereits bearbeitet. ".repeat(17)
                + "Das technische Teilmodul bleibt blockiert, weil die Randbedingung fehlt.";
        ResearchFinder.Finding found = find("6D Hyperzeit", line);
        assertEquals("Blocker", found.kind);
        assertTrue(found.signal.toLowerCase(java.util.Locale.ROOT).contains("blockiert"));
        assertTrue(found.displayExcerpt.contains("blockiert"));
        assertFalse(found.excerpt.contains("blockiert"));
    }

    @Test public void documentTaskInPhysicsChatHasItsOwnScope() {
        ResearchFinder.Finding found = find("6D Hyperzeit",
                "Nächster Schritt: Tafel 29 – Lokalisierung.");
        assertEquals(ResearchScope.DOCUMENTATION, found.scope);
    }

    @Test public void physicalProofOnATafelRemainsPhysics() {
        ResearchFinder.Finding found = find("6D Hyperzeit",
                "Nächster Schritt: Tafel 29 – Nullmoden-Norm formal beweisen.");
        assertEquals(ResearchScope.PHYSICS, found.scope);
    }

    @Test public void wordEditingInPhysicsChatIsDocumentation() {
        ResearchFinder.Finding found = find("6D Hyperzeit",
                "Nächster Schritt: Kapitel 4 in Word als Druckfassung setzen.");
        assertEquals(ResearchScope.DOCUMENTATION, found.scope);
    }

}
