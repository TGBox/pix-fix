# PixFix – Spezifikation für den Neuaufbau

Stand: 27.11.2026 · Status: Entwurf zur Abstimmung

Quelle: PixFix 69.74.194 (Ordner `PixFix-69.74.194-Textsuche-Trefferlisten-Test`), insbesondere
`PixFix-Feste-Regeln.md`, `PixFix-Entwicklungsdokumentation.md`, `PixFix.Models.cs` und das SQLite-Schema.
Die Altversion wird im Folgenden **PixFix 69** genannt.

---

1. Zweck

PixFix ist das persönliche Arbeitswerkzeug eines Hotline-Mitarbeiters (After-Sales-Support Data-Cur).
Es bündelt in einem Fenster:

- eine **Wissensdatenbank zu Fehlerbildern** (Screenshot + Beschreibung + Lösung), durchsuchbar per Text und per Bild,
- frei strukturierbare **Schreibbereiche** (Notizen, Anleitungen, aktuelle Fehler, Werkzeuge) mit PDF-Anhängen,
- die **Anrufbearbeitung** (Anrufkarten mit Kundendaten, Grund, Lösung, Status, Rückruf-Erinnerung, Abrechnungszeit),
- Absprünge in **Telefonie, Fernwartung, E-Mail/Fax, Cobra** und einen **TI-Statusmonitor**.

1. Ziele und Nicht-Ziele

## **Ziele**

1. Funktional gleichwertiger Ersatz für PixFix 69 – der Mitarbeiter soll nichts vermissen.
2. Vollständige Übernahme seines Datenbestands (`pixfix.db`, Bilder, RTF, PDFs, Fax-Dokumente, `settings.xml`) und Import alter Sicherungen (Format 2.1 und 3.0).
3. Wartbarer, testbarer Code: lesbare Formatierung, getrennte Schichten, Logging, automatisierte Tests, Git.
4. Verteilung als fertig gebautes Programm – kein Kompilieren auf dem Zielrechner.
5. Später für weitere Hotline-Mitarbeiter nutzbar (Mehrbenutzerfähigkeit pro Windows-Profil, nicht geteilt).

## **Nicht-Ziele (vorerst)**

- Gemeinsame Datenbank für mehrere Mitarbeiter / Serverbetrieb. Ein gemeinsamer **Wissenskatalog** ist seit 29.11.2026
  als spätere Stufe entworfen (F18, F19) – als Abgleich lokaler Datenbanken, nicht als geteilte Datenbankdatei.
- Exakte Nachbildung der Cobra-Bildschirmauslese per OCR (siehe F10).
- OneNote-/DOCX-Import (nur falls der Mitarbeiter ihn noch braucht – offene Frage).
- Pixelgenaue Nachbildung der WinForms-Oberfläche.

---

1. Funktionsumfang

Kennzeichnung der Priorität: **M** = muss für Version 1, **S** = soll, **K** = kann später.
„Übernommene Regel" = fachliche Anforderung aus PixFix 69, die bewusst erhalten bleibt.

### F1 – Wissensdatenbank (PixFix-Bereich) · M

- Einträge (`FixEntry`) mit Titel, Abschnitt/Kategorie, Tags, formatiertem Inhalt mit eingebetteten Bildern, OCR-Text der Bilder.
- Abschnitte frei anlegen, umbenennen, sortieren; Einträge innerhalb eines Abschnitts sortieren (Drag & Drop).
- Zustände **Favorit**, **Geschützt** (nicht versehentlich änderbar/löschbar), **Archiviert** (nicht in normaler Suche).
- **Papierkorb**: Löschen verschiebt in den Papierkorb; Wiederherstellen und endgültig Löschen getrennt.
- Fehlerbild aus der Zwischenablage oder per Drag & Drop einfügen; OCR läuft automatisch im Hintergrund.
- Eintragsvorlagen (`EntryTemplateDefinition`) für neue Einträge.
- **Copy-Actions**: Kopier-Buttons, die an einen Textbereich gebunden sind und dessen aktuellen Inhalt kopieren; per Kontextmenü löschbar.
- Undo/Redo, Autosave, Rechtschreibprüfung (Deutsch).
- Letzte geöffnete Einträge, Scroll-/Cursorposition je Eintrag werden gemerkt.

Übernommene Regeln:

- Bilddateien werden beim endgültigen Löschen nur entfernt, wenn kein anderer aktiver oder gelöschter Eintrag sie referenziert.
- Neue Abschnitte nutzen dieselbe Eintragsstruktur – keine Sonderstruktur.
- Bild, OCR-Text und Inhalt eines Eintrags dürfen nie voneinander entkoppelt werden.

### F2 – Suche · M

## **Textsuche**

- Über Titel, Abschnitt, Tags, OCR-Text und Inhalt; Archiv ausgeschlossen.
- Gewichtung: Titel > Tags > OCR > Inhalt; Bonus, wenn alle Suchwörter treffen.
- Trefferliste bleibt beim Öffnen eines Treffers offen (Vor/Zurück, Enter, Doppelklick navigieren nur; Schließen nur bewusst).
- Fundstellen im Dokument hervorheben, **ohne** den gespeicherten Inhalt zu verändern.
- Dieselbe Suche steht in jedem Schreibbereich zur Verfügung.
- Letzte Suchbegriffe werden gemerkt.

## **Bildsuche (Fehlerbildsuche)**

- Screenshot aus der Zwischenablage → ähnliche gespeicherte Fehlerbilder finden.
- Kombination aus visueller Ähnlichkeit (Average-Hash, Difference-Hash, Pixelmatrix 16×16, Histogramm, Seitenverhältnis – jeweils für Gesamtbild und Bildmitte) und Textähnlichkeit (OCR des Suchbilds gegen OCR der gespeicherten Bilder, Fehlercodes).
- Einfacher Klick = Vorschau, Doppelklick/Enter = Eintrag öffnen und zur Bildstelle springen.
- Der Bildindex ist ein regenerierbarer Cache; ein fehlender Index darf nie Datenverlust bedeuten.

Übernommene Regel: Die Trefferqualität der Bildsuche ist über viele Versionen erarbeitet.
**Der Scoring-Algorithmus wird 1:1 aus `PixFix.Search.cs` portiert** und mit Vergleichstests gegen PixFix 69
abgesichert (gleiche Eingabebilder → gleiche Trefferreihenfolge), bevor er verändert werden darf.

Umsetzung (Phase 3): Signaturen werden mit derselben Bibliothek (GDI+, HighQualityBicubic) und denselben Schritten
berechnet; der Test `SignaturesMatchPixFix69Index` vergleicht sie bitgenau mit `search-index/image-index.xml` aus
PixFix 69 (aufrufen mit Umgebungsvariable `PIXFIX_LEGACY_DATA` = Ordner `PixFix-Daten`). Zwei bewusste Abweichungen:
Bei Gleichstand ist die Reihenfolge stabil (Titel, Bild) statt zufällig, und schlägt die OCR des Suchbilds fehl, wird
kein Fehlertext („[OCR-Fehler …]“) als Suchtext verwendet.

### F3 – Schreibbereiche · M

- Mehrere Bereiche (`WritingWorkspace`) mit Titel, Symbol, Reihenfolge, Schutzstatus.
- Je Bereich Abschnitte und Reiter (`InformationEntry`) mit formatiertem Text, Copy-Actions, PDF-Anhängen.
- Abschnitte ein-/ausklappbar; Reihenfolge per Drag & Drop.
- PDF-Anhänge öffnen, hinzufügen, entfernen (Dateien sind Nutzdaten und Teil der Sicherung).

### F4 – Anrufe · M

- Anrufkarte (`CallEntry`) je Anruf: L-Nummer (VNUM1), ID, Telefon 1–3, privat, direkt, mobil, alternative Nummer, E-Mail 1–2, Ziel-E-Mail, Fax, Notizen.
- „Warum wird angerufen?" und „Was wurde durchgeführt / Lösung" als formatierte Felder (Bilder erlaubt), mit Vorlagen für Gründe und Lösungen.
- Status: `Noch zu bearbeiten`, `In Bearbeitung`, `Später erneut anrufen`, `Morgen erneut anrufen`, `Erledigt`.
- Kostenpflichtig-Kennzeichen mit Start/Ende der Abrechnungszeit und Dauer.
- Rückrufziel aus den vorhandenen Nummern wählbar.
- Karten ein-/ausklappen, löschen (Papierkorb), wiederherstellen.
- Bei `Erledigt` + kostenpflichtig + Rückfrage „Nein" → Rechnungs-Mail über **denselben** Weg wie der Button „Support-Mail für Rechnung".
- Spalten-/Splitterbreiten der Karten werden gemerkt und für neue Karten übernommen.
- *Neuaufbau:* Liste + eine Anrufkarte statt untereinander ausgeklappter Karten; Ein-/Ausklappen entfällt. Fenster- und Splitterbreiten werden gemerkt.

### F5 – Rückruf-Erinnerungen · M

- Erinnerung je Anruf (`ReminderAt`, `ReminderActive`, `ReminderLastShown`); keine zweite Erinnerungsstruktur.
- Statuswechsel auf „Später/Morgen erneut anrufen" öffnet den Erinnerungsdialog.
- Fällige Erinnerung: nur ein Popup gleichzeitig; Taskleiste blinkt.
- **OK** = Erinnerung beenden, Status `In Bearbeitung`, PixFix in den Vordergrund. **Erneut erinnern** = verschieben ohne Statuswechsel. **Erledigt** = Erinnerung deaktivieren.

### F6 – Vorlagen und Kommunikation · M

- E-Mail-Vorlagen, Fax-Vorlagen und Fax-Dokumente, Schnelltextbausteine, Anrufgründe, Lösungstexte, Cobra-Schnelltexte.
- Platzhalter: `{LNUM}`, `{ID}`, `{WARUM}`, `{LOESUNG}`, `{EMAIL}`, `{FAX}` (aus PixFix 69) sowie `{DATUM}`, `{UHRZEIT}`, `{MINUTEN}` (aus Abrechnungs- bzw. Anrufzeitpunkt und Abrechnungsdauer).
- E-Mail über das konfigurierte Mailprogramm (mailto bzw. Outlook) erzeugen; Fax als PDF/Druck.
- Vorlagen gehören zu den gesicherten Nutzdaten.

### F7 – Telefonie · M

- **Anrufen**: Einstellung „Windows-TAPI-Wählhilfe" → `dialer.exe /d "<nummer>"`, sonst `tel:`-URI (öffnet Unify Phone).
- **Auflegen**: TAPI nur beim Klick lokal öffnen; genau ein aktiver lokaler Call → beenden; keiner oder mehrere → nichts tun. Keine dauerhafte TAPI-Sitzung, kein exklusives Leitungs-Ownership. Unify Phone muss unbeeinträchtigt bleiben.

### F8 – Fernwartung · S

- AnyDesk über den Windows-Shortcut (`.lnk`) starten, nie direkt die EXE (UAC/Doppelstart); laufende Instanz in den Vordergrund holen; gefundener Shortcut wird gemerkt.
- TeamViewer starten.
- Beide mit neutralem Arbeitsverzeichnis (z. B. `%TEMP%`), damit der Datenordner nicht gesperrt wird.

### F9 – TI-Monitor · S

- Fragt die gematik-TI-Lage ab (`ti-lage.prod.ccs.gematik.solutions/lageapi/v2/tilage`, `/v1/tistatus/incident`) und zeigt Störungen an; Links zu Fachportal und Lagebild.
- Optional automatische Prüfung, Blinken bei Störung.
- Fehler (Netz, API, Parsing) bleiben im Modul und dürfen die Oberfläche nie blockieren.

### F10 – Cobra-Anbindung · K (Entscheidung vertagt)

PixFix 69 liest Kundendaten per Bildschirm-OCR aus Cobra und trägt Kontakte per Maus-/Tastatursteuerung ein.
Für den Neuaufbau wird zunächst nur eine Schnittstelle vorgesehen:

```csharp
public interface ICustomerDirectory   // Kundendaten zur L-Nummer holen
public interface IContactHistoryWriter // Kontakttext (Grund --> Lösung) zum Kunden schreiben
```

Version 1 liefert eine Implementierung **„Zwischenablage"**: Kundendaten werden manuell eingegeben, der Cobra-Text
(`<Grund> --> <Lösung>`) wird in die Zwischenablage kopiert. Spätere Optionen: direkte Cobra-Datenbank,
Weg über py-connect oder Portierung der UI-Automatisierung.

Übernommene Regeln (gelten für jede spätere Implementierung):

- Vor dem Schreiben wird die L-Nummer des Zielkunden zwingend geprüft; eine leere oder abweichende L-Nummer gilt nie als Übereinstimmung.
- Schnelltexte „Praxis (erneut) nicht erreicht" übertragen den Text, hängen `NE` an die Notizen und setzen optional „Später erneut anrufen" (→ F5).
- Beim Wechsel auf einen anderen Kunden dürfen keine alten Kontaktdaten stehen bleiben.

### F11 – Sicherung und Import · M

- Manuelle Komplettsicherung als ZIP mit Manifest (Dateiliste mit Länge und SHA-256, Anzahl der Datenobjekte).
- Automatische stille Sicherung (Tagesarchive, begrenzte Aufbewahrung) nur bei Inaktivität und mit konsistentem SQLite-Snapshot (`VACUUM INTO` bzw. Backup-API).
- Import: Archiv vollständig prüfen (Hashes, Pfad-Traversal-Schutz, Datenmodell) → aktuellen Stand vorab sichern → in einen Stage-Ordner entpacken und validieren → atomar übernehmen → bei Fehler Rollback.
- **Import alter PixFix-69-Sicherungen**: Format 2.1 (XML-Nutzdaten) und 3.0 (SQLite). Das ist Pflicht.
- Eigenes neues Sicherungsformat (4.0) mit Versionsfeld; alte Formate bleiben dauerhaft lesbar.
- Abgeleitete Daten (Bildindex, Suchindex) werden nicht gesichert, sondern neu aufgebaut.
- *Umsetzung 6a:* Format 4.0 (`manifest.json`), Wiederherstellung 4.0 und 3.0, automatische Sicherung. Sicherungen werden
  nicht verschlüsselt (Entscheidung); der Sicherungsordner ist einstellbar, Standard ist `Datenordner\backups`.
  Aufbewahrung der Tagessicherungen 7 Tage (PixFix 69: heute und gestern).
- *Umsetzung 6b:* Format 2.1 wird über eine Umwandlung XML → PixFix-69-Datenbank (Schema 1, wie 69.74.178) gelesen.

### F12 – Datenübernahme aus PixFix 69 · M

- Einmaliger Assistent: PixFix-69-Ordner auswählen → `pixfix.db` (Schema `schema_info`) + `documents/`, `images/`, PDFs, Fax-Dokumente und `settings.xml` lesen → in das neue Datenmodell überführen.
- RTF-Inhalte inklusive eingebetteter Bilder werden in das neue Inhaltsformat konvertiert (siehe 6.2).
- Abschlussbericht mit Soll/Ist-Anzahlen je Objektart; bei Abweichung wird nichts übernommen.
- Die Altdaten werden nie verändert.

### F13 – Einstellungen und Oberflächenzustand · M

- Fenstergröße/-position, zuletzt geöffneter Bereich, Bereichsreihenfolge, Spaltenbreiten der Trefferlisten, Splitterpositionen.
- Splitterregel: Gespeichert wird die **Wunschposition**; nur echte Benutzerbewegungen speichern; bei zu kleinem Fenster nur temporär begrenzen.
- Rechtschreibprüfung an/aus und Sprache, Mailprogramm, Wählmethode, AnyDesk-Pfad, TI-Monitor-Optionen, Diktat (F17).
- Neue Einstellungen haben immer sinnvolle Standardwerte; alte Einstellungsdateien bleiben lesbar.

### F14 – Sonstiges · K

- Hell-/Dunkel-Design.
- Tooltips für erklärungsbedürftige Bedienelemente (nicht in offensichtlichen Textfeldern, nicht über anderen Dialogen).
- Startbildschirm mit Fortschritt, falls der Start spürbar dauert.

### F15 – Update-Hinweis und Hilfe · S

- PixFix fragt beim Start und alle 6 Stunden `api.github.com/repos/TGBox/pix-fix/releases/latest` ab (abschaltbar,
  Einstellung `update.auto_check`). Ist das Release neuer als die eigene Version (InformationalVersion der EXE, SemVer),
  zeigt das Hauptfenster eine Hinweisleiste mit Download-Link auf das Asset `PixFix.exe`; im Hintergrund zusätzlich eine
  Windows-Benachrichtigung (je Version einmal).
- Lokale Builds tragen die Version `x.y.z-dev` (`Directory.Build.props`) und suchen nicht automatisch; nur Release-Builds
  (Version aus `release.yml`) zeigen den Hinweis.
- Es wird nichts automatisch heruntergeladen oder ersetzt: Der Nutzer lädt die EXE im Browser und tauscht sie selbst aus.
  Geöffnet werden nur HTTPS-Links auf github.com.
- Fehler (Netz, Rate-Limit, JSON) erscheinen nur als Statustext in den Einstellungen und blockieren nie die Oberfläche.
- Bereich „Hilfe“ mit Kapiteln je Funktion und Einführungstour; die Tour startet einmalig beim ersten Start
  (`help.tour_completed`). Texte in `src/PixFix.App/Help/HelpContent.cs` bei Funktionsänderungen mitpflegen.

### F16 – Darstellung · S

Ziel: PixFix erschließt sich auf den ersten Blick; jeder Mitarbeiter stellt die Darstellung selbst ein (Einstellungen →
Allgemein, wirkt sofort, je Nutzer in `settings`).

- **Schaltflächen** (`ui.button_style`): „Symbol und Text“ (`icon_text`, Standard), „Nur Symbol“ (`icon`), „Nur Text“
  (`text`). Gilt für Werkzeugleisten und wiederkehrende Aktionen (Neu, Löschen, Papierkorb, ↑/↓, Bereiche verwalten,
  Bildsuche, Editor-Werkzeuge …). Knöpfe, die einen Dialog abschließen („Schließen“, „Umbenennen“, „Weiter“), bleiben
  beschriftet. Die Knöpfe der Spalten-Leisten (`ActionBar`) nutzen in jeder Stufe die volle Spaltenbreite (gleich breit, wenn
  jeder in ein gleiches Feld passt); reicht der Platz nicht, brechen sie um, und jede Zeile wird für sich gestreckt.
- **Tooltips** zeigen immer Beschriftung, Alt-Kürzel und Beschreibung („Anrufen (Alt+A)“). Alt-Kürzel funktionieren in
  allen drei Stufen (in „Nur Symbol“ bleibt die Beschriftung mit Breite 0 im Baum, damit die Taste registriert bleibt).
- **Farbgebung** (`ui.color_mode`): „Dezent“ (`subtle`, Standard) – einheitlich, nur die Hauptaktion einer Leiste in
  Akzentfarbe; „Farbig“ (`colorful`) – nach Bedeutung: Grün = neu/bestätigen, Rot = löschen und Papierkorb, Orange = Vorsicht
  (archivieren, auflegen, Erinnerung), Blau = Aktion (suchen, kopieren, öffnen, Mail). Aktionen ohne besondere Bedeutung (Ordnen,
  Bearbeiten, Abschnitte …) sind grau; Umschalter und Navigation bleiben neutral, nur „Beenden“ unten in der Navigation wird
  in „Farbig“ rot. Status-Anzeigen (TI-Monitor, Erinnerungen) sind in beiden Modi farbig, ebenso die
  Fernwartungs-Knöpfe in Markenfarben mit Logo (AnyDesk #EF443B, TeamViewer #050A52; `ActionButton.IconGeometry`). Keine Farben je
  Bereich, keine frei wählbaren Farben.
- Beide Modi funktionieren in Hell und Dunkel; Text auf farbigen Flächen mindestens 4,5:1, Fläche oder Rahmen gegen den
  Fensterhintergrund mindestens 3:1 (`ThemePaletteContrastTests`).
- **Symbole:** Fluent UI System Icons (Microsoft, MIT-Lizenz) als eingebettete Teilschrift
  `src/PixFix.App/Assets/Fonts/PixFixIcons.ttf`; Zuordnung `Icon.<Name>` in `Themes/Icons.xaml`. Beides erzeugt
  `scripts/build-icon-font.py` – neue Symbole nur dort eintragen.
- **Umsetzung:** Stile `ActionButton`/`ActionToggleButton` in `Themes/Controls.xaml` mit den angehängten Eigenschaften
  `ActionButton.Icon`, `.Role` (Neutral, Primary, Create, Danger, Warning, Action) und `.Description`.
- **Vorlagen:** Platzhalter erscheinen als anklickbare Pills und werden an der Cursorposition des zuletzt bearbeiteten
  Feldes eingefügt. Die Rechnungs-Mail nutzt einen Standardtext mit Platzhaltern (`{LNUM}`, `{DATUM}`, `{UHRZEIT}`, `{ID}`, `{MINUTEN}`); der alte PixFix-69-Standardtext mit leeren eckigen Klammern wird beim Import und beim Laden automatisch auf diese Platzhalter umgestellt.

### F17 – Diktat mit lokalem Whisper · K

- Im Editor (Wissensdatenbank, Schreibbereiche) startet „Diktieren“ eine Mikrofonaufnahme, ein zweiter Klick beendet
  sie; der erkannte Text wird an der Schreibmarke eingefügt (ersetzt eine Auswahl). Wurde der Eintrag inzwischen
  gewechselt, landet der Text in der Zwischenablage statt im falschen Dokument.
- Aufnahme über die Windows-Medienaufnahme (WAV 16 kHz mono, kein Zusatzpaket) in einen Temp-Ordner, der danach gelöscht
  wird. Wird der Editor ausgeblendet, wird eine laufende Aufnahme verworfen.
- Umwandlung nur durch ein lokal vorhandenes Whisper (Einstellungen → Diktat, Standard „Aus“): Programmaufruf mit
  Platzhaltern `{audio}`, `{model}`, `{language}`, `{output}`, `{outdir}` (Vorlagen für whisper.cpp und
  openai-whisper) oder HTTP-Server (whisper.cpp `/inference`, OpenAI-kompatibel `/v1/audio/transcriptions`).
- Fehler (kein Mikrofon, Zugriff verweigert, Programm/Server nicht erreichbar, Zeitlimit 5 Minuten) erscheinen als
  Statusmeldung im Editor und dürfen die Oberfläche nie blockieren.

### F18 – Wissen eines Kollegen übernehmen · S (umgesetzt 29.11.2026)

Erste Stufe zum gemeinsamen Wissen (Entscheidung Daniel 29.11.2026): Jeder Mitarbeiter behält seinen eigenen, privaten
Bestand. Wer Einträge eines Kollegen haben will, lädt sie aus dessen Sicherung in das eigene Programm. Anders als die
Wiederherstellung (F11) **ersetzt** das nichts, sondern **ergänzt** den eigenen Bestand.

**Quelle**

- Eine PixFix-Sicherung 4.0 des Kollegen (F11). Gelesen wird daraus **nur die Wissensdatenbank**: Abschnitte,
  Einträge, deren Bilder und Kopier-Buttons. Anrufe, Vorlagen, Schreibbereiche, Einstellungen und der Papierkorb des
  Kollegen werden nie gelesen.
- Zusätzlich ein eigenes Austauschformat **„Wissenspaket“** (`.pixfix-wissen`, ZIP mit `manifest.json` wie 4.0, Format
  `PixFix-Wissenspaket`): enthält nur ausgewählte Abschnitte oder Einträge und deren Bilder. Grund: Eine volle
  Sicherung enthält die Anrufkarten mit Kundendaten des Kollegen – sie sollte nicht weitergereicht werden müssen, nur
  um Wissen zu teilen. Erzeugt über „Wissen exportieren …“ in der Wissensdatenbank.
- Prüfung wie bei der Wiederherstellung: Hashes aller Dateien, Schutz vor Pfad-Traversal, Schemaversion. Eine Quelle
  mit neuerer Schemaversion als das eigene Programm wird abgelehnt („Bitte zuerst PixFix aktualisieren“).

**Ablauf**

1. „Wissen übernehmen …“ → Datei wählen → Prüfung → Auswahlfenster.
2. Das Auswahlfenster zeigt die Einträge der Quelle nach Abschnitt, je Eintrag mit Zustand:
   - **neu** – diese ID gibt es bei mir nicht (vorausgewählt),
   - **gleich** – gleiche ID, gleicher Inhalt (nicht wählbar),
   - **anders** – gleiche ID, anderer Inhalt (nicht vorausgewählt; Entscheidung je Eintrag, siehe unten).
   Archivierte Einträge der Quelle sind nicht vorausgewählt.
3. Herkunft angeben (Freitext, z. B. Name oder Kürzel des Kollegen; vorbelegt aus dem Dateinamen). Sie wird am
   Eintrag gespeichert und in der Liste als Hinweis gezeigt.
4. Übernahme in **einer** Transaktion; vorher eine Sicherung des eigenen Stands wie bei F11. Bei einem Fehler bleibt
   der eigene Bestand unverändert.
5. Bericht: übernommen, übersprungen, als Kopie angelegt, ersetzt, neue Abschnitte, neue Bilder; Eintrag in
   `import_log`.

**Regeln**

- **Gleichheit** wird an der ID erkannt (IDs aus PixFix 69 bleiben erhalten, zwei Kollegen mit demselben Altbestand
  haben also dieselben IDs) und am Inhalts-Hash über Titel, Tags, Inhalt und die IDs der Bilder.
- **„anders“** – nie stillschweigend überschreiben. Wahl je Eintrag: *überspringen* (Vorgabe), *als Kopie übernehmen*
  (neue ID, Titel mit Zusatz „(von <Herkunft>)“) oder *meinen ersetzen* (meine Fassung wandert in den Papierkorb).
  Ein bei mir **geschützter** Eintrag wird nie ersetzt.
- **Abschnitte** werden über den Namen zugeordnet (ohne Groß-/Kleinschreibung); fehlende werden am Ende angelegt.
- **Bilder** sind über ihren SHA-256 benannt: Vorhandene werden nicht erneut kopiert, neue beim Kopieren gegen den
  Hash geprüft. Bild, OCR-Text und Inhalt bleiben zusammen (F1).
- **Persönliche Zustände** des Kollegen werden nicht übernommen: Der Eintrag kommt als nicht favorisiert, nicht
  geschützt und nicht archiviert an und wird im Abschnitt hinten einsortiert.
- Einträge im Altformat (RTF) werden unverändert übernommen und wie üblich beim ersten Öffnen umgewandelt (6.2).
- Abgeleitete Daten (Bildsignaturen, Suchindex) werden für neue Bilder lokal berechnet.
- **Datenschutz:** Bildschirmfotos aus der Praxissoftware können Patientendaten zeigen. Beim Export steht ein
  deutlicher Hinweis; verantwortlich ist, wer exportiert. Wissenspakete sind keine Sicherungen und werden von den
  Git-Schutzregeln wie Sicherungen behandelt (nie einchecken).

**Datenmodell:** Migration 5 mit zwei neuen Spalten an `knowledge_entries`: `origin` (Herkunft, Text) und
`origin_utc` (Zeitpunkt der Übernahme).

**Umsetzung:** `KnowledgePackageWriter` (Export), `KnowledgeImporter` (Prüfen und Übernehmen), `KnowledgeFingerprint`
(Gleichheit), in der Oberfläche „Wissen übernehmen …“ und „Wissen exportieren …“ in der Leiste der Wissensdatenbank.
Abweichungen vom Entwurf und Festlegungen beim Bau:

- Exportiert werden ganze Abschnitte (ankreuzbar, archivierte Einträge wahlweise) oder der geöffnete Eintrag; eine
  freie Auswahl einzelner Einträge gibt es noch nicht.
- Der Abschnitt zählt nicht zur Gleichheit: Wer einen übernommenen Eintrag nur in einen anderen Abschnitt verschiebt,
  hat ihn nicht „geändert“.
- Ein Wissenspaket lässt sich nicht als Sicherung wiederherstellen (es würde alles andere löschen); die
  Wiederherstellung lehnt es mit einem Hinweis ab. Sicherungen von PixFix 69 sind als Quelle nicht zugelassen.
- Ist beim Ersetzen der eigene Eintrag geschützt, bietet die Auswahl „ersetzen“ gar nicht erst an.
- Die Herkunft ist auf 60 Zeichen begrenzt und steht im Kopf des Eintrags („übernommen von …“).
- Während Export oder Übernahme läuft keine automatische Sicherung (gemeinsame Sperre mit F11).
- Die Hilfe im Programm beschreibt beide Knöpfe (Wissensdatenbank → „Wissen weitergeben und übernehmen“).

**Tests:** Auswahlzustände (neu/gleich/anders), jede der drei Konfliktwahlen, geschützter Eintrag, Abschnitt über
Namen, Bild schon vorhanden, beschädigtes Archiv, neuere Schemaversion, Abbruch mitten in der Übernahme (Bestand
unverändert), volle Sicherung als Quelle liest keine Anrufe.

### F19 – Gemeinsamer Wissenskatalog über das Netzlaufwerk · K (Entwurf 29.11.2026, nicht umgesetzt)

Zweite Stufe: Drei bis acht Hotline-Mitarbeiter pflegen einen gemeinsamen Katalog. Rahmen (Daniel, 29.11.2026): Es
gibt ein Netzlaufwerk, das alle PCs erreichen; Einträge sind privat, bis sie freigegeben werden.

**Grundsatz:** Jeder PC arbeitet weiter mit seiner lokalen Datenbank – Suche, Bildsuche und Editor bleiben schnell und
funktionieren ohne Netz. Der Ordner auf dem Netzlaufwerk ist eine **Austauschablage**, keine Datenbank. `pixfix.db`
liegt nie auf einem Netzlaufwerk (SQLite verträgt geteilte Zugriffe dort nicht).

**Ablage** (Ordner in den Einstellungen wählbar; leer = Funktion aus)

```text
<Katalogordner>\
  katalog.json              Format "PixFix-Katalog", Version, Katalog-ID
  sections\<id>.json        ein Abschnitt je Datei: Name
  entries\<id>.json         ein Eintrag je Datei: Titel, Abschnitt, Tags, Inhalt (XAML), OCR-Text, Bild-IDs,
                            Kopier-Buttons, Revision, Inhalts-Hash, Verfasser, geändert von/am
  assets\<ab>\<sha256>.<ext> Bilder, nach Hash benannt (nie überschrieben, nie geändert)
  history\<id>\<rev>.json   frühere Fassungen eines Eintrags (die letzten 10)
  deleted\<id>.json         Löschvermerk: wer, wann, letzte Revision
```

Eine Datei je Eintrag statt einer gemeinsamen Liste: Zwei Mitarbeiter, die verschiedene Einträge ändern, berühren nie
dieselbe Datei.

**Privat und freigegeben**

- Neue Spalte `scope` am Eintrag: `private` (Vorgabe) oder `shared`.
- „Für alle freigeben“ am Eintrag, mit Rückfrage und dem Hinweis auf Patientendaten in Bildern. Voraussetzung: Der
  Eintrag liegt im XAML-Format vor (Altformat zuerst öffnen und speichern) und der Mitarbeiter hat unter
  Einstellungen → Allgemein sein Kürzel eingetragen.
- „Freigabe zurücknehmen“ macht aus dem Eintrag wieder einen privaten und setzt im Katalog einen Löschvermerk.
- Freigegebene Einträge sind in der Liste gekennzeichnet (Symbol, Verfasser, „zuletzt geändert von …“); ein Filter
  zeigt „nur meine“, „nur gemeinsame“, „alle“.
- **Persönlich bleibt:** Favorit, Archiviert, Reihenfolge, zuletzt geöffnet, Scroll- und Cursorposition, Reihenfolge
  der Abschnitte. **Gemeinsam ist:** Titel, Abschnitt, Tags, Inhalt, Bilder, OCR-Text, Kopier-Buttons, Name des
  Abschnitts.

**Abgleich**

- Beim Start, alle 5 Minuten (einstellbar), nach dem Speichern eines freigegebenen Eintrags und über „Jetzt
  abgleichen“. Immer im Hintergrund; ein nicht erreichbares Netzlaufwerk darf die Oberfläche nie blockieren.
- **Holen:** Ordner `entries` auflisten, geänderte Dateien (Größe, Änderungszeit gegen den lokalen Merker) lesen,
  prüfen und in die lokale Datenbank übernehmen; fehlende Bilder nachladen und gegen ihren Hash prüfen; Löschvermerke
  verschieben meine Kopie in meinen Papierkorb.
- **Senden:** Jeder freigegebene Eintrag kennt lokal die Revision, auf der er beruht (`base_revision`). Vor dem
  Schreiben wird die Datei im Katalog gelesen:
  - gleiche Revision → neue Fassung mit Revision + 1 schreiben; die alte wandert nach `history`;
  - andere Revision → **Konflikt**, es wird nichts geschrieben.
- **Schreiben ohne halbe Dateien:** erst in eine Temp-Datei im selben Ordner, dann umbenennen. Währenddessen eine
  Sperrdatei `<id>.lock` (exklusiv angelegt; älter als 2 Minuten gilt als verwaist).
- **Offline:** Änderungen bleiben lokal vorgemerkt und gehen beim nächsten Abgleich raus. Eine Statusanzeige nennt
  „abgeglichen um …“, „n Änderungen warten“ oder „Netzlaufwerk nicht erreichbar“.

**Konflikt** (zwei haben denselben Eintrag geändert)

- Nie stillschweigend überschreiben, nie Texte automatisch mischen.
- Hinweis am Eintrag: „<Kürzel> hat diesen Eintrag am … geändert.“ Wahl: *deren Fassung übernehmen* (meine wandert in
  meinen Papierkorb), *meine als eigenen Eintrag behalten* (neue ID, privat) oder *beide ansehen*.
- Bei drei bis acht Leuten und Einträgen, die selten gleichzeitig bearbeitet werden, ist das der seltene Fall – er muss
  aber sauber ausgehen.

**Löschen und Verlauf**

- Löschen eines freigegebenen Eintrags setzt einen Löschvermerk; die letzte Fassung bleibt in `history`. Bei den
  Kollegen landet der Eintrag im eigenen Papierkorb und lässt sich dort wiederherstellen (dann privat).
- „Frühere Fassungen …“ am Eintrag zeigt die Fassungen aus `history` und stellt eine wieder her (als neue Revision).
- Bilder werden im Katalog nie sofort gelöscht (ein Eintrag der Historie kann sie noch brauchen); ein Aufräumlauf
  entfernt nur Bilder, die kein Eintrag und keine Fassung mehr nennt.

**Sicherheit und Robustheit**

- Jede Datei aus dem Katalog ist fremde Eingabe: Format und Version prüfen, Größen begrenzen, keine Pfade aus dem
  Inhalt übernehmen, Bild-Hash prüfen. Eine unlesbare Datei wird übersprungen und geloggt, nie halb übernommen.
- Zugriffsschutz liefert das Netzlaufwerk (Windows-Rechte am Ordner). Im Programm darf jeder mit Schreibrecht jeden
  freigegebenen Eintrag ändern; Verlauf und Löschvermerke fangen Fehler auf.
- Ein Katalog mit neuerer Formatversion wird nur gelesen, nicht beschrieben („Bitte PixFix aktualisieren“).
- Logs nennen IDs, Revisionen und Kürzel, keine Inhalte.

**Architektur**

- `PixFix.Core`: `ICatalogStore` (Einträge, Abschnitte, Bilder, Verlauf lesen und schreiben) und die reine
  Abgleichlogik (Zustände vergleichen, Konflikt erkennen) – ohne Dateizugriff, voll mit Unit-Tests abgedeckt.
- `PixFix.Infrastructure`: `FileShareCatalogStore` für das Netzlaufwerk. Dieselbe Schnittstelle lässt sich später von
  einem Dienst bedienen (z. B. py-connect), falls der Katalog auch außerhalb von PixFix lesbar sein soll.
- Datenmodell: an `knowledge_entries` die Spalten `scope`, `revision`, `base_revision`, `content_hash`, `author`,
  `modified_by`; Tabelle `catalog_state` (je Datei des Katalogs: Größe, Änderungszeit, zuletzt gesehene Revision) und
  `catalog_outbox` (vorgemerkte Änderungen).

**Bewusst nicht enthalten:** gleichzeitiges Schreiben am selben Eintrag in Echtzeit, automatisches Zusammenführen von
Texten, Anrufe, Vorlagen und Schreibbereiche im Katalog, Rollen und Freigabe durch einen Verantwortlichen.

**Vor dem Bau zu klären**

1. Datenschutz: Dürfen Bildschirmfotos mit möglichen Patientendaten auf dem Netzlaufwerk liegen, und wer prüft vor
   dem Freigeben? (Datenschutzbeauftragter)
2. Ist der Ordner in der Sicherung des Netzlaufwerks enthalten, und wer darf ihn lesen und schreiben? (Administrator)
3. Soll ein freigegebener Eintrag „geschützt“ werden können, sodass nur der Verfasser ihn ändert?
4. Wer legt gemeinsame Abschnitte an und benennt sie um – alle oder eine Person?
5. Womit startet der Katalog: mit dem Bestand eines Mitarbeiters oder leer?
6. Verteilung: Für 3–8 PCs muss das Update geregelt sein (heute öffentliches GitHub-Release; ein Umzug auf das interne
   GitLab ändert den Update-Hinweis F15).

---

1. Nicht-funktionale Anforderungen

| Thema | Anforderung |
| --- | --- |
| Plattform | Windows 10 22H2 / Windows 11, x64 |
| Laufzeit | .NET 10 (LTS), als self-contained Single-File oder mit Velopack-Installer verteilt |
| Start | < 3 s bis zur bedienbaren Oberfläche bei ~100 Einträgen / ~1.000 Bildern |
| Suche | Textsuche < 200 ms, Bildsuche < 2 s bei 2.000 Bildern |
| Robustheit | Keine leeren `catch`-Blöcke; jeder Fehler wird geloggt; Fehler in Integrationen (TI, Telefonie, Fernwartung) dürfen die Oberfläche nie blockieren |
| Datenablage | `%LOCALAPPDATA%\PixFix\` (einstellbar), getrennt vom Programmordner; keine Pfade > 260 Zeichen erforderlich |
| Datenschutz | Kundendaten (Telefon, E-Mail, Notizen) nur lokal; Sicherungen optional verschlüsselt (offene Frage); Logs enthalten keine Kundendaten |
| Logging | Datei-Log mit Rotation unter `%LOCALAPPDATA%\PixFix\logs` |
| Tests | Unit-Tests für Kernlogik (Suche, Scoring, Vorlagen, Import, Migration); Vergleichstests Bildsuche gegen PixFix 69 |
| Code | Lesbare Formatierung (`.editorconfig`, `dotnet format`), Nullable aktiv, Warnungen als Fehler |
| Versionierung | Git, SemVer (`1.0.0`), Changelog statt Versionsordner |

---

1. Architektur

```text
src/
  PixFix.Core            Domänenmodelle, Fachlogik, Interfaces (keine UI-, keine Datei-/DB-Abhängigkeit)
  PixFix.Infrastructure  SQLite (Microsoft.Data.Sqlite + FTS5), Dateiablage, OCR (Windows.Media.Ocr),
                         Telefonie (dialer/TAPI), Fernwartung, TI-API, Sicherung, Legacy-Import
  PixFix.App             WPF-Oberfläche (MVVM mit CommunityToolkit.Mvvm), Start, DI, Logging
tests/
  PixFix.Core.Tests
  PixFix.Infrastructure.Tests
```

Abhängigkeitsrichtung: `App → Infrastructure → Core`, `App → Core`. Core kennt keine Infrastruktur.

Wichtige Entscheidungen:

- **WPF statt WinForms**: `RichTextBox`/`FlowDocument` mit eingebauter Rechtschreibprüfung, Datenbindung, sauberes Layout ohne Resize-Sonderlogik.
- **Microsoft.Data.Sqlite** statt eigener P/Invoke-Schicht auf `winsqlite3.dll`.
- **Windows-OCR direkt über WinRT** (`TargetFramework net10.0-windows10.0.19041.0`) statt PowerShell-Prozess je Bild.
- **Textsuche im Speicher** mit der unveränderten Gewichtung aus PixFix 69 (bei einigen hundert Einträgen schnell genug).
  FTS5 kommt erst dazu, wenn die Datenmenge es erfordert.
- **Eine** Datenquelle zur Laufzeit (SQLite). Abgeleitete Daten (Bildsignaturen, Suchindex) liegen in eigenen Tabellen und sind jederzeit neu berechenbar.

---

1. Datenmodell

### 6.1 Tabellen (Entwurf)

| Tabelle | Inhalt | Herkunft PixFix 69 |
| --- | --- | --- |
| `knowledge_sections` | Abschnitte des PixFix-Bereichs (Name, Reihenfolge) | `fix_entries.category`, `category_order` |
| `knowledge_entries` | Einträge: Titel, Abschnitt, Tags, Inhalt, Favorit/Geschützt/Archiviert, Zeitstempel, Reihenfolge | `fix_entries` |
| `assets` | Bilder/PDFs: Id, relativer Pfad, SHA-256, Größe, MIME-Typ | `entry_images`, `information_pdf_attachments` |
| `knowledge_entry_images` | Zuordnung Eintrag ↔ Bild-Asset inkl. Reihenfolge | `entry_images` |
| `workspaces`, `information_entries`, `information_attachments` | Schreibbereiche, Reiter, PDF-Anhänge | `writing_workspaces`, `information_entries`, `information_pdf_attachments` |
| `copy_actions` | Kopier-Buttons je Eintrag/Reiter | Textfeld `copy_actions` |
| `calls` | Anrufe inkl. Erinnerung und Abrechnung | `calls` |
| `templates`, `cobra_quick_texts`, `fax_documents` | Vorlagen (Art in `kind`), Cobra-Schnelltexte, Fax-Dokumente | `settings.xml` |
| `trash` | gelöschte Einträge/Anrufe als JSON-Snapshot | `deleted_fix_entries`, `deleted_calls` |
| `settings` | Einstellungen als Schlüssel/Wert | `settings.xml` |
| `import_log` | Protokoll der Importe | neu |
| `image_signatures` | Bildsuch-Cache (Phase 3) | `search-index/image-index.xml` |
| `search_fts` | FTS5-Index (Phase 2) | neu |

Zeitstempel als UTC-ISO-8601, IDs als GUID-Text (IDs aus PixFix 69 bleiben erhalten). Schemaversion in `PRAGMA user_version`;
Änderungen nur über neue, nummerierte Migrationen in `Schema.cs`.

### 6.2 Inhaltsformat

PixFix 69 führt parallel RTF, HTML, `native_doc`, `legacy_rtf` und `content-v69`. Neu gibt es **genau ein**
gespeichertes Format: **FlowDocument-XAML**, in dem Bilder nur als Referenz (`pixfix-asset:<id>`) stehen;
die Bilddateien liegen im Asset-Ordner. Vorteile: diffbar, durchsuchbar, keine OLE-Objekte, Bilder dedupliziert.
Der Klartext für die Suche wird beim Speichern abgeleitet. RTF dient nur noch als Import-/Exportformat
(Zwischenablage, Legacy-Import).

**Übergang:** Der Import (Phase 1) übernimmt Inhalte unverändert als RTF (`content_format = 'rtf'`, große Dokumente als
Asset-Datei) bzw. HTML. Die Umwandlung nach XAML erfolgt in Phase 2 mit dem WPF-Editor beim ersten Öffnen eines Eintrags;
die `[[PFIMG:…]]`-Marker im RTF ordnen dabei die eingebetteten Bilder den Asset-Dateien zu.

**Anzeige übernommener Dokumente (Phase 2a):** WPF zeigt die von PixFix 69 als `\wmetafile8` eingebetteten Bilder
nicht zuverlässig an. Vor der Anzeige werden sie ersetzt – mit Marker durch die Originaldatei aus der Ablage, ohne Marker
durch das im Metafile enthaltene Bitmap als PNG. Geprüft am echten Bestand: 662 Bilder, davon 542 über Marker und 120
über das Metafile, keins ohne Ergebnis. Das Ergebnis liegt als Cache unter `cache/documents/`; das Original bleibt unverändert.

---

1. Phasenplan

| Phase | Inhalt | Ergebnis |
| --- | --- | --- |
| 0 | Projektgerüst, CI-Build, Logging, Einstellungen, Datenordner | startbare leere App |
| 1 | Datenmodell + Legacy-Import (F12) | Altbestand vollständig gelesen, Testbericht – **umgesetzt** |
| 2a | Wissensdatenbank anzeigen + Textsuche (F1 lesend, F2-Text) | Mitarbeiter kann nachschlagen – **umgesetzt** |
| 2b | Editor: Einträge anlegen/bearbeiten, Bilder einfügen, Papierkorb, Umwandlung nach XAML (F1) | **umgesetzt** |
| 2c | Copy-Actions, Eintragsvorlagen, Abschnitte umbenennen/sortieren, Einträge sortieren (F1) | **umgesetzt** (Sortieren per ↑/↓ statt Drag & Drop) |
| 3 | Bildsuche + OCR (F2-Bild) mit Vergleichstests | Trefferqualität = PixFix 69 – **umgesetzt** |
| 4 | Schreibbereiche (F3) | **umgesetzt** |
| 5 | Anrufe, Erinnerungen, Vorlagen, Telefonie (F4–F7) | Parallelbetrieb im Alltag möglich – **umgesetzt** |
| 6 | Sicherung/Import (F11), Fernwartung, TI-Monitor (F8, F9) | **Version 1.0**, Ablösung PixFix 69 – **umgesetzt** (6a/6b Sicherung und Wiederherstellung 4.0/3.0/2.1, 6c Fernwartung und TI-Monitor) |
| 7 | Cobra-Anbindung (F10) | nach Entscheidung |
| 8 | Wissen eines Kollegen übernehmen, Wissenspaket (F18) | Wissen lässt sich von Hand weitergeben – **umgesetzt** |
| 9 | Gemeinsamer Wissenskatalog über das Netzlaufwerk (F19) | 3–8 Mitarbeiter pflegen einen Katalog – Entwurf, nach Klärung der Fragen in F19 |

Bis Phase 6 läuft PixFix 69 produktiv weiter; die neue Version liest dessen Daten nur.

---

1. Offene Fragen

1. Cobra-Anbindung: Datenbank direkt, über py-connect oder UI-Automatisierung? (vertagt)
1. Wird der OneNote-/DOCX-Import noch gebraucht?
1. ~~Sollen Sicherungen verschlüsselt werden?~~ Entschieden: nein; Sicherungsordner einstellbar, Standard lokal.
1. ~~Soll PixFix später von mehreren Hotline-Mitarbeitern genutzt werden – jeweils eigene Daten oder ein gemeinsamer Wissensbestand?~~ Entschieden 29.11.2026: eigene Daten je Mitarbeiter, Übernahme aus der Sicherung eines Kollegen (F18), danach ein gemeinsamer Katalog freigegebener Einträge über das Netzlaufwerk (F19).
1. Welche Fax-/Mail-Wege werden tatsächlich genutzt (Outlook, Standard-Mailprogramm, Faxdrucker)?
1. Ist die Anrufen-Funktion über `tel:`/Unify in allen Hotline-Rechnern gleich eingerichtet?

1. Bewusst nicht übernommen

- Kompilieren auf dem Zielrechner per `csc.exe` und `PixFix starten.bat`.
- Überschriebenes `BeginInvoke` mit Warteschlange, leere `catch`-Blöcke als Absturzschutz.
- Parallele Inhaltsformate und `content-v69`.
- Eigene SQLite-P/Invoke-Schicht und PowerShell-OCR.
- Versionsordner und `*-Pruefung.json` statt Git.
- Sonderlogik für WinForms-Splitter, Resize-Schleifen und RichEdit-/OLE-Verzögerungen – entfällt mit WPF; die **fachliche** Regel (Wunschposition merken) bleibt.
