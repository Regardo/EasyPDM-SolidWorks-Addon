<a href="#installing"><img src="docs/images/banner.png" alt="EasyPDM for SolidWorks — numbers, revisions, locks, BOMs and filled-in title blocks. Free, open source." width="100%"></a>

# EasyPDM for SolidWorks

**English** | [Polski](README.pl.md) | [Deutsch](README.de.md) | [Українська](README.uk.md)

[<img src="https://cdn.buymeacoffee.com/buttons/v2/default-yellow.png" alt="Buy Me A Coffee" width="136">](https://buymeacoffee.com/easypdm)

[![Release](https://img.shields.io/github/v/release/pawelcel/EasyPDM-SolidWorks-Addon?label=release)](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/releases/latest) [![License: MIT](https://img.shields.io/github/license/pawelcel/EasyPDM-SolidWorks-Addon)](LICENSE) [![Tests](https://img.shields.io/github/actions/workflow/status/pawelcel/EasyPDM-SolidWorks-Addon/check.yml?branch=main&label=tests)](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/actions/workflows/check.yml) [![Wiki](https://img.shields.io/badge/docs-wiki-blue)](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki)

The SolidWorks side of [EasyPDM](https://github.com/pawelcel/EasyPDM), a small, self-hosted PDM:
an **EasyPDM tab** in the CommandManager with a document panel and the **Upload and Download**
commands (the add-in's own code, or the EasyPDM macros with Tools → EasyPDM → **Use macros**
checked), and the **EasyPDM drawing sheet** whose title block fills itself in. Tested on
SOLIDWORKS 2024 SP5 and 2026.

![The EasyPDM tab in SOLIDWORKS: Upload, Download, Folder, Lock, Report and Log in/out](docs/images/ribbon.png)

![A part with the EasyPDM document panel in the Task Pane](docs/images/panel-part.png)

**Everything step by step, with screenshots: [the wiki](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki).**

## Installing

1. Download `EasyPDM_SolidWorks_Addin_v….zip` from the
   [latest release](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/releases/latest): the
   add-in and both compiled macros in one zip.
2. Unpack it into a folder that stays (for example `C:\EasyPDM\SolidWorks`).
3. Run `install.cmd` as administrator, then start SOLIDWORKS: the **EasyPDM** tab appears.

Updating: close SOLIDWORKS, unpack the new zip over the old files and run `install.cmd` again.
More in [Installation](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Installation)
on the wiki, and in [`Addin/README.md`](Addin/README.md).

## What you get

| | |
|---|---|
| **Upload** | Sends the active part, assembly (with its components) or drawing to EasyPDM; a new item is created or picked in the browser — [Upload and Download](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Upload-and-Download) |
| **Download** | Picks an item in the browser and opens it, with all of an assembly's components |
| **Folder** | Chooses once where downloaded and uploaded files go — [The folder](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Upload-and-Download#the-folder) |
| **Lock** | Locks the item you are changing, or releases your lock |
| **Report** | Opens the active document's item in the browser with EasyPDM's *Report a problem* form on it |
| **Log in/out** | Signs in by approving it in the browser — [Signing in](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Signing-in) |
| **Document panel** | The open document's item, and which components of an assembly are outdated — [Document panel](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Document-panel) |
| **Drawing sheet** | A3, A2 and A1 with a title block, processes, revisions and a parts list filled in from EasyPDM — [Drawing sheets](#drawing-sheet-with-the-title-block) |

## Drawing sheet with the title block

The sheet formats and drawing templates are in [`templates/`](templates/). Set them up once and
Upload fills the title block in from EasyPDM every time a drawing is sent; the server writes
*drawn by* and *approved by* into its PDF on review and release. Step by step:
[Drawing sheets](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Drawing-sheets).

![An assembly drawing: the parts list above the title block, balloons numbered from it](docs/images/drawing-parts-list.png)

## Without the add-in: the macros on a toolbar

`EasyPDMUpload.bas` and `EasyPDMDownload.bas` also work on their own. For each: **Tools → Macro →
New…**, save the empty project (`EasyPDMUpload.swp` / `EasyPDMDownload.swp`), then in the VBA
editor **File → Import File…** the `.bas` and remove the empty `Module1`. To get buttons,
**Tools → Customize → Commands → Macro** and drag a "New Macro Button" onto a toolbar for each:

### An EasyPDM toolbar

| Button | Macro | Procedure |
|---|---|---|
| Upload | `EasyPDMUpload.swp` | `main` |
| Download | `EasyPDMDownload.swp` | `main` |
| Log in | `EasyPDMUpload.swp` | `LoginInBrowser` |
| Log out | `EasyPDMUpload.swp` | `Logout` |

## When something does not work

Each macro writes a log, appended on every run: `%TEMP%\EasyPDM_macro.log` (Upload) and
`%TEMP%\EasyPDM_download_macro.log` (Download) — paste `%TEMP%` into Explorer's address bar. Its
first line names the macro's revision, and every call to the server is in it with its answer.
Report problems as an [issue](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/issues), with
that log; security problems privately, see [`SECURITY.md`](SECURITY.md).

## Developing

How the macros work, how they differ from the FreeCAD add-on, what was fixed and the known
risks: [`docs/DEVELOPMENT.md`](docs/DEVELOPMENT.md). Changes: [`CHANGELOG.md`](CHANGELOG.md).
Until 0.9 all of this lived in the EasyPDM repository, in `EasyPDM.SolidWorks/`; its history
came along. Licensed under [MIT](LICENSE).
