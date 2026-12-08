# UniverseLab ChatArchiv für Windows x64 · 0.18.0

Das ZIP in einen Ordner entpacken und UniverseLab.ChatArchiv.Win11.exe öffnen. Die EXE enthält die .NET-Laufzeit. Der getestete Build ist für Windows x64 bestimmt.

## Android-Vollbackup am PC lesen

Auf dem Smartphone unter **Werkzeuge → Vollbackup mit Papierkorb, Altversionen und Register** eine Sicherung erstellen. Die ZIP-Datei auf den PC kopieren. In der Windows-App **Android-Vollbackup öffnen** wählen und die gepackte Datei auswählen. Die App prüft die SHA-256-Werte und Bestandszahlen. Sie öffnet das Backup in einem eigenen Lesefenster. Das lokale Arbeitsarchiv ist im Hauptfenster erreichbar. Nach erfolgreicher Prüfung erscheint dort **Letztes Vollbackup öffnen**. Windows merkt sich dafür den Dateipfad im lokalen Benutzerprofil. Beim erneuten Öffnen wird die ZIP wieder geprüft. Hast du die ZIP verschoben, kannst du ihren neuen Speicherort wählen.

Die Bestandsübersicht unter der Werkzeugleiste zeigt die aktiven Chats mit Aufteilung in UniverseLab und weitere Chats. Eine zweite Zeile zählt Papierkorb, Altversionen und Registereinträge. Bei einer Suche oder einem Kategorienwechsel bleibt der Gesamtbestand der geöffneten Sicherung sichtbar. Die Statuszeile zählt die aktuell angezeigten Gespräche. **Forschungsregister** zeigt übernommene Notizen und Stufen mit Sprung zur Quelle. **Altversionen** zeigt historische Fassungen des ausgewählten Chats. Den **Forschungsnavigator** auf UniverseLab oder alle aktiven Chats einstellen. Die Vollprüfung berücksichtigt den ganzen sichtbaren aktiven Gesprächspfad und verwendet die lokalen Windows-Erkennungsregeln. Die Schnellprüfung untersucht die letzten 350 Beiträge. Android und Windows können wegen unterschiedlicher Regeln verschiedene Trefferzahlen liefern. Unter Windows steht AICore nicht zur Verfügung.

Für einen **Backupvergleich** zuerst die neuere ZIP öffnen und dann **Mit älterem Backup vergleichen** wählen. Beide Dateien werden beim Öffnen geprüft. Der Vergleich ordnet Chats anhand ihrer ID zu und zeigt fehlende und hinzugekommene Einträge sowie Änderungen an Archivtitel, Kategorie und SHA-256 der vollständigen Gesprächs-JSON. Mehrere Änderungen desselben Chats zählen einmal. Eine abweichende JSON kann auch durch Metadaten oder Formatierung entstehen. Mit **Änderungsliste speichern (CSV)** exportierst du alle betroffenen Chats für Excel in einer Zeile pro Chat. Der Status, die Änderungsgründe, die Chat-ID sowie Titel, Kategorie und SHA-256 beider Fassungen stehen in eigenen Spalten. Leere Felder kennzeichnen eine fehlende Fassung. Bei identischen Beständen enthält die CSV eine Ergebniszeile mit der Zahl der unveränderten Chats. Markiere für den Textvergleich eine Zeile und wähle **Sichtbare Beiträge vergleichen**. Die Ansicht vergleicht Rollen und angezeigte Texte in ihrer Reihenfolge auf dem aktiven Gesprächspfad. Gleiche Anfangs- und Endbeiträge werden ausgeblendet. In den beiden Spalten lassen sich die verbleibenden Beiträge über ihre ursprünglichen Nummern einzeln lesen. Die Abschnittsauswahl springt zwischen getrennten Änderungen und zeigt die ursprünglichen Beitragsnummern beider Fassungen. Die Zuordnung gleicher Beiträge folgt ihrer Reihenfolge. Bei vielen Änderungen kann die App die verbleibende Spanne zusammengefasst als **Grobvergleich** anzeigen. Diese Spanne kann auch gleiche Beiträge enthalten. Mit **Vergleichsbericht speichern (HTML)** sicherst du alle angezeigten Änderungsabschnitte des Chats einschließlich beider Textfassungen, Rollen, Beitragsnummern, Chat-ID und Quelldateinamen. Die Datei lässt sich offline im Browser lesen und mit Strg+P drucken. Zeitstempel, alternative Gesprächszweige und Mediendateien werden dabei nicht verglichen. Altversionen, Registereinträge und Projekttags sind vom Vergleich ausgenommen.

Für reguläre ChatGPT-Exporte **JSON / ZIP importieren** verwenden. Das Windows-Arbeitsarchiv liegt im Benutzerprofil. Sein ZIP-Export enthält aktive Hauptfassungen und Kategorien. Forschungsregister und Altversionen aus einem Android-Vollbackup lassen sich im Lesefenster prüfen. Die Original-ZIP bleibt die vollständige Sicherung.

## Volltext suchen

Im Suchfeld die Eingabe mit Enter bestätigen. Einzelne Wörter gelten als Alternativen. `Hyperzeit Gravitation` oder `Hyperzeit ODER Gravitation` findet Chats mit mindestens einem der beiden Wörter. `"radiale Constraints"` findet die zusammenhängende Wortfolge. Mit `titel:"UniverseLab Tagesmonitor"` wird nur der Titel durchsucht. Groß- und Kleinschreibung spielen keine Rolle. Treffer mit mehr verschiedenen erfüllten Suchbedingungen stehen vorne. Bei Gleichstand bleibt die Reihenfolge der Archivliste erhalten. Ein leeres Suchfeld mit Enter setzt die Suche zurück.

Beim Öffnen eines Suchergebnisses zeigt das Lesefenster den ersten passenden sichtbaren Beitrag und markiert die früheste passende Stelle. **Weiter** und **Zurück** wechseln zwischen passenden Beiträgen dieses Chats. **Ganzer Chat** öffnet die Gesprächsansicht. **Zur Fundstelle** führt zum zuletzt gelesenen Treffer zurück. Bei reinen Titeltreffern erscheint direkt der ganze Chat.

**Kontext zeigen** blendet den jeweils angrenzenden sichtbaren Beitrag vor und nach der Fundstelle ein. **Beleg kopieren** übernimmt den vollständigen ausgewählten Beitrag mit Titel, Chat-ID, sichtbarer Beitragsnummer, Rolle und SHA-256 des Beitragstextes in UTF-8. Die Nachbarbeiträge dienen nur der Anzeige. Diese Aktionen stehen auch bei Quellsprüngen aus Projektübersicht und Forschungsnavigator zur Verfügung.

Mit **Beleg prüfen** liest die App einen vollständigen ChatArchiv-Beleg aus der Zwischenablage. Sie sucht im aktuell geöffneten Archiv anhand von Chat-ID, sichtbarer Beitragsnummer, Rolle und Textprüfsumme. Ist die Position verschoben, wird ein eindeutiger identischer Beitrag im selben Chat geöffnet. Abweichende Belegtexte, mehrdeutige Zuordnungen oder fehlende Quellen werden in der Statuszeile gemeldet. Unterschiede allein bei Zeilenenden werden gesondert angezeigt.

Mit **Beleg speichern** legst du den angezeigten Beitrag mit seiner Quellenangabe als UTF-8-Textdatei ab. **Belegdatei prüfen** öffnet die Dateiauswahl und prüft diesen Beleg im aktuellen Archiv. Auch als UTF-8 gespeicherte vollständige Belege aus Version 0.6 oder 0.7 lassen sich so prüfen.

Für eine Sammelprüfung unter **Belegdatei prüfen** mit Strg oder Umschalt mehrere TXT-Dateien auswählen. Die Liste zeigt zu jeder Datei Status und Beitragsnummer. Eine Zeile auswählen, um den vollständigen Dateipfad und das Prüfergebnis zu lesen. **Originalbeitrag öffnen** oder ein Doppelklick führt bei bestätigter Quelle zum Beitrag. Mit **Prüfbericht speichern (CSV)** exportierst du alle Zeilen in Auswahlreihenfolge. Aktiviere **Nur unbestätigte Belege**, um die Liste einzugrenzen. **Unbestätigte Belege als CSV speichern** schreibt die angezeigten Fälle in derselben Reihenfolge. Sind alle Quellen bestätigt, zeigt das Fenster dies an und deaktiviert den gefilterten Export. Der Bericht enthält Prüfzeitpunkt mit Zeitzone, Archivtyp, lokalen Dateipfad, Ergebnis und Prüfgrund. Chat-ID, Rolle und SHA-256 stammen aus den lesbaren Belegangaben. Die Beitragsnummer erscheint bei bestätigter Quelle. Der Export enthält keine Beitragstexte. In Excel bei Bedarf UTF-8 und Semikolon als Trennzeichen auswählen. Eine einzeln ausgewählte Datei öffnet bei erfolgreicher Prüfung weiterhin direkt die Fundstelle.

## Projektübersicht

Im Hauptfenster oder im geöffneten Android-Vollbackup auf **Projektübersicht** klicken. Die Auswertung durchsucht die sichtbaren Beiträge aktiver Chats und schlägt Themen anhand von Titel und Nachrichtentext vor. Eigene Themen aus Android-Vollbackups ab 0.5.22 haben Vorrang. Ein Thema auswählen, einen Chat anklicken und eine der bis zu fünf Originalpassagen markieren. **Originalbeitrag öffnen** zeigt die zugehörige Nachricht in voller Länge. Die Themenansicht ist lesend.

## Implementiert

- Eigenes Windows-Fenster (WinForms), lokale Ablage unter `%LOCALAPPDATA%\UniverseLab\ChatArchiv-Win11`.
- Streaming-Import von `conversations*.json` aus JSON oder ZIP; keine Extraktion der Medienanhänge.
- Chat-ID-Dublettenprüfung, neuere Fassungen ersetzen ältere und erhalten alte Fassung separat; Kategoriezuordnung bleibt erhalten.
- Liest den Android-Archiv-Export `chatarchiv_manifest.json` (`category_by_id`) und sichert selbst kompatible ZIPs.
- Trennung UniverseLab / Weitere Chats, Volltextsuche, sichtbarer aktiver Gesprächspfad, Original-JSON-Erhalt und Markdown-/TXT-/HTML-/JSON-Export.
- Konservativer Forschungsnavigator mit Schnellprüfung (maximal 5 Hinweise je Chat) und Vollprüfung, bis zu 12 markierbaren Hinweisen für eine manuelle Chat-Übergabe. **[HEURISTISCH]** – keine physikalische Statusbestätigung.
- Kein automatischer ChatGPT-Login, kein automatisches Hochladen, keine GitHub-Schreibzugriffe.

## Grenzen und Sicherheit

- **Früher Windows-Port:** Nicht alle Android-Funktionen sind bereits vorhanden (u. a. detaillierte Status-Zeitachsen, Versionsübersicht, optionale GitHub-Leseoberfläche, Formel-Ansichtsmodi, große Scrollgriff-Gesten).
- Die Windows-Anwendung übernimmt keine Chatdaten automatisch aus der Android-App. Die Übertragung erfolgt ausdrücklich über die von Android erzeugte ZIP-Archivdatei oder über die ChatGPT-Exportdateien.
- Der Forschungsnavigator erkennt Textsignale, aber nicht deren heutige Wahrheit. Fundstellen niemals ohne Original- und Kanonprüfung freigeben.
- Medienanhänge werden nicht importiert. HTML-Export ist vollständig offline und lädt keine externen Ressourcen.
- Für ZIP-Import sind maximal 100 passende JSON-Einträge und zusammen höchstens 3 GiB unkomprimierte Gesprächs-JSON vorgesehen. Viele oder große Anhänge werden ignoriert.
- Die Anwendung ist ein quelloffener Entwicklungsbuild ohne kostenpflichtiges Codesignatur-Zertifikat. Windows SmartScreen kann deshalb einen **Unbekannter Herausgeber**-Hinweis zeigen; Datei nur aus dem von uns geprüften GitHub-Build beziehen, nicht Schutzfunktionen pauschal abschalten.
- Win11 x64 wurde automatisiert gebaut/getestet; ein manueller Installationstest auf Stefans PC bleibt erforderlich.

## Reproduzierbarer Build

```powershell
dotnet publish tools/chatarchiv-win11/UniverseLab.ChatArchiv.Win11.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=false -o out/win11
./out/win11/UniverseLab.ChatArchiv.Win11.exe --self-test
```

Der Windows-Build hat keine Verbindung zum produktiven Android-Signaturschlüssel. Das GitHub-Repository erhält weder private Archivdaten noch private Schlüssel.
