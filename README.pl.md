<a href="#instalacja"><img src="docs/images/banner.png" alt="EasyPDM dla SolidWorks — numery, rewizje, blokady, BOM i wypełnione tabliczki rysunkowe. Darmowy, open source." width="100%"></a>

# EasyPDM dla SolidWorks

[English](README.md) | **Polski** | [Deutsch](README.de.md) | [Українська](README.uk.md)

[![Postaw kawę na buycoffee.to](https://img.shields.io/badge/☕_Postaw_kawę-buycoffee.to-FFDD00?style=for-the-badge)](https://buycoffee.to/easypdm)

[![Release](https://img.shields.io/github/v/release/pawelcel/EasyPDM-SolidWorks-Addon?label=release)](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/releases/latest) [![License: MIT](https://img.shields.io/github/license/pawelcel/EasyPDM-SolidWorks-Addon)](LICENSE) [![Tests](https://img.shields.io/github/actions/workflow/status/pawelcel/EasyPDM-SolidWorks-Addon/check.yml?branch=main&label=tests)](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/actions/workflows/check.yml) [![Wiki](https://img.shields.io/badge/dokumentacja-wiki-blue)](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki)

Strona SolidWorks systemu [EasyPDM](https://github.com/pawelcel/EasyPDM) — małego PDM na własnym
serwerze: **zakładka EasyPDM** w CommandManagerze z panelem dokumentu i poleceniami **Upload
i Download** (własny kod dodatku albo makra EasyPDM, gdy w Tools → EasyPDM zaznaczone jest
**Używaj makr**) oraz **arkusz rysunkowy EasyPDM** z tabelką, która wypełnia się sama.
Sprawdzone na SOLIDWORKS 2024 SP5 i 2026.

![Zakładka EasyPDM w SOLIDWORKS: Upload, Download, Folder, Lock, Report i Log in/out](docs/images/ribbon.png)

![Część z panelem dokumentu EasyPDM w panelu zadań](docs/images/panel-part.png)

**Wszystko krok po kroku, ze zrzutami ekranu: [wiki](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki).** (po angielsku)

## Instalacja

1. Pobierz `EasyPDM_SolidWorks_Addin_v….zip` z
   [najnowszego wydania](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/releases/latest):
   dodatek i oba skompilowane makra w jednym zipie.
2. Rozpakuj go do folderu, który zostanie na miejscu (np. `C:\EasyPDM\SolidWorks`).
3. Uruchom `install.cmd` jako administrator i włącz SOLIDWORKS: pojawi się zakładka **EasyPDM**.

Aktualizacja: zamknij SOLIDWORKS, rozpakuj nowy zip na stare pliki i uruchom `install.cmd`
jeszcze raz. Więcej w [Installation](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Installation) na wiki i w [`Addin/README.md`](Addin/README.md).

## Co dostajesz

| | |
|---|---|
| **Upload** | Wysyła aktywną część, złożenie (z komponentami) lub rysunek do EasyPDM; nową pozycję tworzy się albo wybiera w przeglądarce — [Upload and Download](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Upload-and-Download) |
| **Download** | Wybór pozycji w przeglądarce i otwarcie jej, ze wszystkimi komponentami złożenia |
| **Folder** | Raz wybrany folder na pobierane i wysyłane pliki — [The folder](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Upload-and-Download#the-folder) |
| **Lock** | Blokuje pozycję, którą zmieniasz, albo zwalnia Twoją blokadę |
| **Report** | Otwiera w przeglądarce element aktywnego dokumentu z formularzem *Zgłoś problem* |
| **Log in/out** | Logowanie zatwierdzane w przeglądarce — [Signing in](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Signing-in) |
| **Panel dokumentu** | Pozycja otwartego dokumentu i nieaktualne komponenty złożenia — [Document panel](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Document-panel) |
| **Arkusz rysunkowy** | A3, A2 i A1 z tabelką, obróbkami, rewizjami i listą części wypełnianymi z EasyPDM — [arkusz](#arkusz-rysunkowy-z-tabelką) |

## Arkusz rysunkowy z tabelką

Formaty arkuszy i szablony rysunków są w [`templates/`](templates/). Ustaw je raz, a Upload przy
każdej wysyłce rysunku wypełni tabelkę z EasyPDM; *narysował* i *zatwierdził* serwer wpisuje do
PDF przy przekazaniu do sprawdzenia i przy wydaniu. Krok po kroku: [Drawing sheets](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Drawing-sheets).

![Rysunek złożenia: lista części nad tabelką, odnośniki numerowane według niej](docs/images/drawing-parts-list.png)

## Bez dodatku: makra na pasku narzędzi

`EasyPDMUpload.bas` i `EasyPDMDownload.bas` działają też samodzielnie. Dla każdego: **Tools → Macro →
New…**, zapisz pusty projekt (`EasyPDMUpload.swp` / `EasyPDMDownload.swp`), w edytorze VBA
**File → Import File…** wskaż `.bas` i usuń pusty `Module1`. Przyciski: **Tools → Customize →
Commands → Macro** i przeciągnij „New Macro Button” na pasek dla każdego:

| Przycisk | Makro | Procedura |
|---|---|---|
| Upload | `EasyPDMUpload.swp` | `main` |
| Download | `EasyPDMDownload.swp` | `main` |
| Log in | `EasyPDMUpload.swp` | `LoginInBrowser` |
| Log out | `EasyPDMUpload.swp` | `Logout` |

## Gdy coś nie działa

Każde makro dopisuje log przy każdym uruchomieniu: `%TEMP%\EasyPDM_macro.log` (Upload) i
`%TEMP%\EasyPDM_download_macro.log` (Download) — wklej `%TEMP%` w pasek adresu Eksploratora.
Pierwsza linijka podaje wersję makra, a każde wywołanie serwera jest tam z odpowiedzią.
Problemy zgłaszaj jako [issue](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/issues), z tym
logiem; problemy z bezpieczeństwem prywatnie, zob. [`SECURITY.md`](SECURITY.md).

## Rozwój

Jak działają makra, czym różnią się od dodatku FreeCAD, co naprawiono i znane ryzyka:
[`docs/DEVELOPMENT.md`](docs/DEVELOPMENT.md) (po angielsku). Zmiany: [`CHANGELOG.md`](CHANGELOG.md).
Do wersji 0.9 wszystko to było w repozytorium EasyPDM, w `EasyPDM.SolidWorks/`, razem z
historią. Licencja [MIT](LICENSE).
