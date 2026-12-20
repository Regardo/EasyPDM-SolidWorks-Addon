<a href="#встановлення"><img src="docs/images/banner.png" alt="EasyPDM для SolidWorks — номери, ревізії, блокування, специфікації та заповнені штампи креслень. Безкоштовно, з відкритим кодом." width="100%"></a>

# EasyPDM для SolidWorks

[English](README.md) | [Polski](README.pl.md) | [Deutsch](README.de.md) | **Українська**

[<img src="https://cdn.buymeacoffee.com/buttons/v2/default-yellow.png" alt="Buy Me A Coffee" width="136">](https://buymeacoffee.com/easypdm)

[![Release](https://img.shields.io/github/v/release/pawelcel/EasyPDM-SolidWorks-Addon?label=release)](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/releases/latest) [![License: MIT](https://img.shields.io/github/license/pawelcel/EasyPDM-SolidWorks-Addon)](LICENSE) [![Tests](https://img.shields.io/github/actions/workflow/status/pawelcel/EasyPDM-SolidWorks-Addon/check.yml?branch=main&label=tests)](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/actions/workflows/check.yml) [![Wiki](https://img.shields.io/badge/документація-wiki-blue)](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki)

SolidWorks-частина [EasyPDM](https://github.com/pawelcel/EasyPDM) — невеликої PDM на власному
сервері: **вкладка EasyPDM** у CommandManager з панеллю документа і командами **Upload і Download**
(власний код надбудови або макроси EasyPDM, якщо позначено Tools → EasyPDM → **Use macros**), а також
**аркуш креслення EasyPDM**, штамп якого заповнюється сам. Перевірено на SOLIDWORKS 2024 SP5 і 2026.

Мова надбудови — Tools → EasyPDM → **Language**: English, Polski, Deutsch або Українська. Auto (за
замовчуванням) бере мову SOLIDWORKS, а коли SOLIDWORKS англійською, а Windows українською, — українську.
Меню й панель змінюються після перезапуску SOLIDWORKS. Самі макроси (Use macros) української не знають.

![Вкладка EasyPDM у SOLIDWORKS: Upload, Download, Folder, Lock, Report і Log in/out](docs/images/ribbon.png)

![Деталь із панеллю документа EasyPDM в області задач](docs/images/panel-part.png)

**Усе крок за кроком, зі знімками екрана: [вікі](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki)** (англійською).

## Встановлення

1. Завантажте `EasyPDM_SolidWorks_Addin_v….zip` з
   [останнього випуску](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/releases/latest): надбудова
   й обидва скомпільовані макроси в одному zip.
2. Розпакуйте його в папку, яка залишатиметься на місці (наприклад `C:\EasyPDM\SolidWorks`).
3. Запустіть `install.cmd` від імені адміністратора, потім SOLIDWORKS: з'явиться вкладка **EasyPDM**.

Оновлення: закрийте SOLIDWORKS, розпакуйте новий zip поверх старих файлів і знову запустіть
`install.cmd`. Докладніше — в [Installation](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Installation)
у вікі та в [`Addin/README.md`](Addin/README.md).

## Що ви отримуєте

| | |
|---|---|
| **Upload** | Надсилає до EasyPDM активну деталь, збірку (з її компонентами) або креслення; новий елемент створюється чи вибирається в браузері — [Upload and Download](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Upload-and-Download) |
| **Download** | Вибирає елемент у браузері й відкриває його, разом з усіма компонентами збірки |
| **Folder** | Один раз задає, куди йдуть завантажені й надіслані файли — [The folder](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Upload-and-Download#the-folder) |
| **Lock** | Блокує елемент, який ви змінюєте, або знімає ваше блокування |
| **Report** | Відкриває елемент активного документа в браузері з формою EasyPDM *Report a problem* |
| **Log in/out** | Вхід із підтвердженням у браузері — [Signing in](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Signing-in) |
| **Панель документа** | Елемент відкритого документа і які компоненти збірки застаріли — [Document panel](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Document-panel) |
| **Аркуш креслення** | A3, A2 і A1 зі штампом, процесами, ревізіями та специфікацією, заповненими з EasyPDM — [Аркуш креслення](#аркуш-креслення-зі-штампом) |

## Аркуш креслення зі штампом

Формати аркушів і шаблони креслень — у [`templates/`](templates/). Налаштуйте їх один раз, і Upload
заповнюватиме штамп з EasyPDM щоразу, коли надсилається креслення; сервер вписує *розробив* і
*затвердив* у PDF під час перевірки та випуску. Крок за кроком:
[Drawing sheets](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/wiki/Drawing-sheets).

![Креслення збірки: специфікація над штампом, позиції пронумеровані за нею](docs/images/drawing-parts-list.png)

## Без надбудови: макроси на панелі інструментів

`EasyPDMUpload.bas` і `EasyPDMDownload.bas` працюють і самі. Для кожного: **Tools → Macro → New…**,
збережіть порожній проєкт (`EasyPDMUpload.swp` / `EasyPDMDownload.swp`), потім у редакторі VBA
**File → Import File…** імпортуйте `.bas` і видаліть порожній `Module1`. Щоб отримати кнопки,
**Tools → Customize → Commands → Macro** і перетягніть «New Macro Button» на панель інструментів для кожного:

### Панель інструментів EasyPDM

| Кнопка | Макрос | Процедура |
|---|---|---|
| Upload | `EasyPDMUpload.swp` | `main` |
| Download | `EasyPDMDownload.swp` | `main` |
| Log in | `EasyPDMUpload.swp` | `LoginInBrowser` |
| Log out | `EasyPDMUpload.swp` | `Logout` |

## Коли щось не працює

Кожен макрос веде журнал, що доповнюється за кожного запуску: `%TEMP%\EasyPDM_macro.log` (Upload) і
`%TEMP%\EasyPDM_download_macro.log` (Download) — вставте `%TEMP%` в адресний рядок Провідника. Його
перший рядок називає ревізію макросу, і кожне звернення до сервера записане разом із відповіддю.
Повідомляйте про проблеми як [issue](https://github.com/pawelcel/EasyPDM-SolidWorks-Addon/issues), з
цим журналом; про проблеми безпеки — приватно, див. [`SECURITY.md`](SECURITY.md).

## Розробка

Як працюють макроси, чим вони відрізняються від надбудови для FreeCAD, що виправлено і відомі ризики:
[`docs/DEVELOPMENT.md`](docs/DEVELOPMENT.md). Зміни: [`CHANGELOG.md`](CHANGELOG.md).
До 0.9 усе це жило в репозиторії EasyPDM, у `EasyPDM.SolidWorks/`; його історія перейшла сюди.
Ліцензія [MIT](LICENSE).
