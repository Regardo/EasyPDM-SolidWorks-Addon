<a href="#installation"><img src="docs/images/banner.png" alt="EasyPDM für SolidWorks — Nummern, Revisionen, Sperren, Stücklisten und ausgefüllte Schriftfelder. Kostenlos, Open Source." width="100%"></a>

# EasyPDM für SolidWorks

[English](README.md) | [Polski](README.pl.md) | **Deutsch** | [Українська](README.uk.md)

[<img src="https://cdn.buymeacoffee.com/buttons/v2/default-yellow.png" alt="Buy Me A Coffee" width="136">](https://buymeacoffee.com/easypdm)

[![Release](https://img.shields.io/github/v/release/pawelcel/EasyPDM-SolidWorks-Addon?label=release)](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/releases/latest) [![License: MIT](https://img.shields.io/github/license/pawelcel/EasyPDM-SolidWorks-Addon)](LICENSE) [![Tests](https://img.shields.io/github/actions/workflow/status/pawelcel/EasyPDM-SolidWorks-Addon/check.yml?branch=main&label=tests)](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/actions/workflows/check.yml) [![Wiki](https://img.shields.io/badge/Doku-Wiki-blue)](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki)

Die SolidWorks-Seite von [EasyPDM](https://github.com/pawelcel/EasyPDM), einem kleinen PDM auf dem
eigenen Server: eine **EasyPDM-Registerkarte** im CommandManager mit Dokumentbereich und den
Befehlen **Upload und Download** (eigener Code des Add-ins oder die EasyPDM-Makros, wenn unter
Tools → EasyPDM **Makros verwenden** aktiviert ist), und das **EasyPDM-Zeichnungsblatt**, dessen
Schriftfeld sich selbst ausfüllt. Getestet mit SOLIDWORKS 2024 SP5 und 2026.

![Die EasyPDM-Registerkarte in SOLIDWORKS: Upload, Download, Folder, Lock, Report und Log in/out](docs/images/ribbon.png)

![Ein Teil mit dem EasyPDM-Dokumentbereich im Aufgabenbereich](docs/images/panel-part.png)

**Alles Schritt für Schritt, mit Bildschirmfotos: [das Wiki](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki).** (auf Englisch)

## Installation

1. `EasyPDM_SolidWorks_Addin_v….zip` aus dem
   [neuesten Release](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/releases/latest)
   herunterladen: das Add-in und beide kompilierten Makros in einem Zip.
2. In einen Ordner entpacken, der bleibt (z. B. `C:\EasyPDM\SolidWorks`).
3. `install.cmd` als Administrator ausführen und SOLIDWORKS starten: die Registerkarte
   **EasyPDM** erscheint.

Aktualisieren: SOLIDWORKS schließen, das neue Zip über die alten Dateien entpacken und
`install.cmd` erneut ausführen. Mehr unter [Installation](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Installation) im Wiki und in
[`Addin/README.md`](Addin/README.md).

## Was Sie bekommen

| | |
|---|---|
| **Upload** | Sendet das aktive Teil, die Baugruppe (mit ihren Komponenten) oder die Zeichnung an EasyPDM; ein neues Element wird im Browser angelegt oder gewählt — [Upload and Download](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Upload-and-Download) |
| **Download** | Ein Element im Browser wählen und öffnen, mit allen Komponenten einer Baugruppe |
| **Folder** | Wählt einmal den Ordner für heruntergeladene und hochgeladene Dateien — [The folder](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Upload-and-Download#the-folder) |
| **Lock** | Sperrt das Element, das Sie ändern, oder gibt Ihre Sperre frei |
| **Report** | Öffnet das Element des aktiven Dokuments im Browser mit dem Formular *Problem melden* |
| **Log in/out** | Anmeldung, im Browser bestätigt — [Signing in](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Signing-in) |
| **Dokumentbereich** | Das Element des offenen Dokuments und veraltete Komponenten einer Baugruppe — [Document panel](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Document-panel) |
| **Zeichnungsblatt** | A3, A2 und A1 mit Schriftfeld, Bearbeitungen, Revisionen und Stückliste aus EasyPDM — [Zeichnungsblatt](#zeichnungsblatt-mit-schriftfeld) |

## Zeichnungsblatt mit Schriftfeld

Blattformate und Zeichnungsvorlagen liegen in [`templates/`](templates/). Einmal einrichten, dann
füllt Upload das Schriftfeld bei jeder gesendeten Zeichnung aus EasyPDM aus; *gezeichnet* und
*freigegeben* schreibt der Server bei Prüfung und Freigabe in die PDF. Schritt für Schritt:
[Drawing sheets](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Drawing-sheets).

![Eine Baugruppenzeichnung: die Stückliste über dem Schriftfeld, Positionsnummern danach](docs/images/drawing-parts-list.png)

## Ohne Add-in: die Makros in einer Symbolleiste

`EasyPDMUpload.bas` und `EasyPDMDownload.bas` funktionieren auch allein. Für jedes: **Tools → Macro →
New…**, das leere Projekt speichern (`EasyPDMUpload.swp` / `EasyPDMDownload.swp`), im VBA-Editor
**File → Import File…** die `.bas` wählen und das leere `Module1` entfernen. Schaltflächen:
**Tools → Customize → Commands → Macro** und je einen „New Macro Button“ in eine Symbolleiste ziehen:

| Schaltfläche | Makro | Prozedur |
|---|---|---|
| Upload | `EasyPDMUpload.swp` | `main` |
| Download | `EasyPDMDownload.swp` | `main` |
| Log in | `EasyPDMUpload.swp` | `LoginInBrowser` |
| Log out | `EasyPDMUpload.swp` | `Logout` |

## Wenn etwas nicht funktioniert

Jedes Makro schreibt bei jedem Lauf ein Protokoll: `%TEMP%\EasyPDM_macro.log` (Upload) und
`%TEMP%\EasyPDM_download_macro.log` (Download) — `%TEMP%` in die Adresszeile des Explorers
einfügen. Die erste Zeile nennt die Version des Makros, jeder Aufruf des Servers steht mit
seiner Antwort darin. Probleme als [Issue](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/issues)
melden, mit diesem Protokoll; Sicherheitsprobleme bitte vertraulich, siehe [`SECURITY.md`](SECURITY.md).

## Entwicklung

Wie die Makros arbeiten, wie sie sich vom FreeCAD-Add-on unterscheiden, was behoben wurde und
bekannte Risiken: [`docs/DEVELOPMENT.md`](docs/DEVELOPMENT.md) (auf Englisch). Änderungen:
[`CHANGELOG.md`](CHANGELOG.md). Bis 0.9 lag all das im EasyPDM-Repository, in
`EasyPDM.SolidWorks/`, samt Historie. Lizenz [MIT](LICENSE).
