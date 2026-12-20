// The C# port of EasyPDMDownload.bas: picks an item in the browser, downloads its current CAD file (and
// drawing) with every component of an assembly into the download folder, and opens it. Procedure by
// procedure as in the macro; the code both macros share is in Macro.cs.
//
// Where VBA's own behaviour matters it is kept: Dir() sees no hidden or system files and lists a folder in
// the file system's order, string comparisons are case-sensitive, VBScript.RegExp is ECMAScript-like.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SolidWorks.Interop.sldworks;
using static EasyPDM.SolidWorksAddin.Port.VbaDialogs;

namespace EasyPDM.SolidWorksAddin.Port
{
    internal sealed class EasyPDMDownload : Macro
    {
        public EasyPDMDownload(ISldWorks sw) : base(sw) { }

        protected override string MacroClientName => "SolidWorks Download";
        protected override string LogFileName => "EasyPDM_download_cs.log";
        protected override Dictionary<string, string> TextsEn => MacroTexts.DownloadEn;
        protected override Dictionary<string, string> TextsPl => MacroTexts.DownloadPl;
        protected override Dictionary<string, string> TextsDe => MacroTexts.DownloadDe;
        protected override Dictionary<string, string> TextsUk => MacroTextsUk.DownloadUk;

        private const int SW_DOC_PART = 1, SW_DOC_ASSEMBLY = 2, SW_DOC_DRAWING = 3;

        private string gLogText = "";
        private string gProgressPrevKey = "";

        // --- Download-only helpers ---------------------------------------------------------------

        /// The last part of a file name the server sends, without folders, drive or control characters;
        /// "" when nothing usable is left. Download joins it to the download folder.
        private static string SafeLeafName(string s)
        {
            var p = Math.Max(s.LastIndexOf('\\'), s.LastIndexOf('/'));
            s = s.Substring(p + 1);
            var r = new string(s.Where(c => c >= 32 && c != 127 && c != ':').ToArray()).Trim(' ');
            return r == "." || r == ".." ? "" : r;
        }

        private static object JsonGetObject(object obj, string key) =>
            obj is Dictionary<string, object> d && d.TryGetValue(key, out var v) && (v is Dictionary<string, object> || v is object[]) ? v : null;

        private static IEnumerable<object> Items(object array) => array as object[] ?? Enumerable.Empty<object>();

        /// VBA's Dir(path) <> "": the file exists and is not hidden or a system file.
        private static bool DirFinds(string path)
        {
            try
            {
                if (!File.Exists(path)) return false;
                return (File.GetAttributes(path) & (FileAttributes.Hidden | FileAttributes.System)) == 0;
            }
            catch { return false; }
        }

        private static string RevisionLabel(int n)
        {
            var label = "";
            while (n > 0)
            {
                var remainder = (n - 1) % 26;
                label = (char)(65 + remainder) + label;
                n = (n - 1) / 26;
            }
            return label == "" ? "A" : label;
        }

        private static string RegexEscape(string s)
        {
            foreach (var c in @"\^$.|?*+()[]{}") s = s.Replace(c.ToString(), "\\" + c);
            return s;
        }

        /// `number (name).REVISION.` at the start of a file name, as Upload names the files it stores.
        private static Regex NewRevisionRegex(int itemNumber, string name) =>
            new Regex(@"^[A-Za-z]*0*" + itemNumber + @"\s*(?:\(" + RegexEscape(name) + @"\))?\.([A-Za-z]+)\.",
                RegexOptions.ECMAScript | RegexOptions.IgnoreCase);

        /// The item's current attachment of `roleFilter` ("cad": also attachments without a role): the one
        /// of the item's revision, else the one named after it, else the last named the PDM way, else the last.
        private static object FindCurrentAttachment(object item, object attachments, string roleFilter = "cad")
        {
            var cadAttachments = Items(attachments).Where(a =>
            {
                var attRole = JsonGetString(a, "role", "");
                return (attRole == "" && roleFilter == "cad") || attRole == roleFilter;
            }).ToList();
            if (cadAttachments.Count == 0) return null;

            var wantedRevision = JsonGetLong(item, "revisionNumber", 0);
            if (wantedRevision > 0)
                foreach (var byRevision in cadAttachments)
                    if (JsonGetLong(byRevision, "revisionNumber", 0) == wantedRevision) return byRevision;

            var number = JsonGetLong(item, "itemNumber", 0);
            var name = JsonGetString(item, "fileName", "");
            var wantedLabel = "";
            if (wantedRevision > 0)
            {
                wantedLabel = JsonGetString(item, "revisionLabel", "").ToUpperInvariant();
                if (wantedLabel == "") wantedLabel = RevisionLabel(wantedRevision).ToUpperInvariant();
            }
            var re = NewRevisionRegex(number, name);
            object lastMatch = null;
            foreach (var a in cadAttachments)
            {
                var m = re.Match(JsonGetString(a, "fileName", ""));
                if (!m.Success) continue;
                var label = m.Groups[1].Value.ToUpperInvariant();
                if (wantedLabel != "" && label == wantedLabel) return a;
                lastMatch = a;
            }
            return lastMatch ?? cadAttachments[cadAttachments.Count - 1];
        }

        /// The files in the folder named after the item, each as (revision label, path), in Dir() order.
        private static List<(string Label, string Path)> LocalRevisionFiles(string targetDir, int itemNumber, string name)
        {
            var result = new List<(string, string)>();
            var re = NewRevisionRegex(itemNumber, name);
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(targetDir, "*.*").Where(DirFinds).ToList(); }
            catch { files = Enumerable.Empty<string>(); }
            foreach (var path in files)
            {
                var fname = Path.GetFileName(path);
                var m = re.Match(fname);
                if (m.Success) result.Add((m.Groups[1].Value.ToUpperInvariant(), targetDir + "\\" + fname));
            }
            return result;
        }

        private byte[] ApiGetBinary(string path)
        {
            HttpAnswer http;
            try
            {
                http = HttpSend("GET", GetBaseUrl() + path + CacheBuster(path), cookie: AuthCookieHeader(), noCache: true);
            }
            catch (Exception e)
            {
                LogLine("GET (binary) " + path + " -> NO CONNECTION: " + e.Message);
                throw new MacroError(ERR_API, T("NoConnectionPrefix") + GetBaseUrl() + ": " + e.Message);
            }
            LogLine("GET (binary) " + path + " -> " + http.Status);
            if (http.Status == 401) throw new MacroError(ERR_AUTH, T("SessionExpiredError"));
            if (http.Status < 200 || http.Status >= 300) throw new MacroError(ERR_API, T("ServerErrorPrefix") + http.Status + ").");
            return http.Body;
        }

        private static void WriteBytesToFile(byte[] bytes, string targetPath) => File.WriteAllBytes(targetPath, bytes);

        private void AppendLog(string message)
        {
            gLogText += message + "\r\n";
            LogLine(message);
        }

        private void ProgressAdvance(string key)
        {
            try
            {
                if (gProgressPrevKey != "") ProgressMark(gProgressPrevKey, "done");
                ProgressMark(key, "active");
                gProgressPrevKey = key;
            }
            catch { /* On Error Resume Next */ }
        }

        /// The address that signs the browser in and opens the item search for this ticket; "" (after
        /// saying why) when the sign-in ticket cannot be had.
        private string BuildBrowserDownloadUrl(string ticket)
        {
            var redirectPath = "/?ticket=" + UrlEncode(ticket) + "&mode=download";
            object loginTicketResponse;
            try
            {
                loginTicketResponse = ApiPostJson("/auth/browser-bridge-ticket", "{}");
            }
            catch (Exception e)
            {
                LogLine("POST /auth/browser-bridge-ticket -> ERROR (" + ErrNumber(e) + "): " + e.Message);
                MsgBoxFront(T("ErrorPrefix") + e.Message, vbCritical, T("AppTitle"));
                return "";
            }
            var loginTicket = JsonGetString(loginTicketResponse, "ticket");
            return GetBaseUrl() + "/auth/browser-login?ticket=" + UrlEncode(loginTicket) + "&redirect=" + UrlEncode(redirectPath);
        }

        // --- Downloading -----------------------------------------------------------------------------

        /// Downloads the item's current CAD file (and drawing) into `targetDir`; returns its path there,
        /// or "" when there is none.
        private string DownloadItem(object item, string targetDir)
        {
            ProgressAdvance(JsonGetString(item, "id", ""));
            var number = JsonGetLong(item, "itemNumber", 0);
            var name = JsonGetString(item, "fileName", "");
            var label = number + "(" + name + ")";

            object attachments = null;
            try { attachments = ApiGet("/items/" + JsonGetString(item, "id", "") + "/attachments"); }
            catch { /* On Error Resume Next */ }
            if (attachments == null)
            {
                AppendLog("  " + label + T("Dl_FetchAttachmentsFailed"));
                return "";
            }

            var current = FindCurrentAttachment(item, attachments);
            if (current == null)
            {
                AppendLog("  " + label + T("Dl_NoAttachments"));
                return "";
            }
            var currentName = SafeLeafName(JsonGetString(current, "fileName", ""));
            if (currentName == "")
            {
                AppendLog("  " + label + T("Dl_UnsafeName") + JsonGetString(current, "fileName", "") + ")");
                return "";
            }
            var dot = currentName.LastIndexOf('.');
            var currentExt = dot >= 0 ? currentName.Substring(dot).ToLowerInvariant() : "";
            if (currentExt != ".sldprt" && currentExt != ".sldasm")
            {
                AppendLog("  " + label + T("Dl_WrongFormatPrefix") + currentExt + T("Dl_WrongFormatSuffix") + currentName + ")");
                return "";
            }

            var targetPath = targetDir + "\\" + currentName;
            if (DirFinds(targetPath))
            {
                bool sameSize;
                try { sameSize = new FileInfo(targetPath).Length == JsonGetLong(current, "fileSize", -1); }
                catch { sameSize = false; }
                if (sameSize)
                {
                    AppendLog("  " + label + T("Dl_AlreadyInFolder"));
                    return targetPath;
                }
            }

            var olderOtherRevision = LocalRevisionFiles(targetDir, number, name).Where(e => e.Path != targetPath).ToList();
            if (olderOtherRevision.Count > 0)
            {
                var revLabels = "";
                foreach (var entry in olderOtherRevision)
                {
                    if (revLabels.Contains(entry.Label)) continue; // InStr: already listed
                    if (revLabels != "") revLabels += ", ";
                    revLabels += entry.Label;
                }
                var wanted = "?";
                if (JsonGetLong(item, "revisionNumber", 0) > 0)
                {
                    wanted = JsonGetString(item, "revisionLabel", "");
                    if (wanted == "") wanted = RevisionLabel(JsonGetLong(item, "revisionNumber", 1));
                }
                var answer = MsgBoxFront(
                    T("NewerRevisionPart1") + label + T("NewerRevisionPart2") + revLabels +
                    T("NewerRevisionPart3") + wanted + "." + "\r\n\r\n" +
                    T("DownloadNewestQuestion"), vbYesNo, T("TitleNewerRevision"));
                if (answer != vbYes)
                {
                    AppendLog("  " + label + T("Dl_KeepingExistingRevisionPrefix") + revLabels + ").");
                    return olderOtherRevision.Count == 1 ? olderOtherRevision[0].Path : "";
                }
            }

            AppendLog(T("Dl_DownloadingPrefix") + currentName + "...");
            byte[] bytes;
            try
            {
                bytes = ApiGetBinary("/attachments/" + JsonGetString(current, "id", "") + "/file");
            }
            catch (Exception e)
            {
                AppendLog("  " + label + T("Dl_ErrorDownloadingMid") + currentName + " (" + e.Message + ").");
                return "";
            }
            EnsureDirectory(targetDir);
            WriteBytesToFile(bytes, targetPath);
            AppendLog(T("Dl_Saved") + currentName);

            var currentDrawing = FindCurrentAttachment(item, attachments, "drawing");
            var drawingName = "";
            if (currentDrawing != null)
            {
                drawingName = SafeLeafName(JsonGetString(currentDrawing, "fileName", ""));
                if (drawingName == "")
                {
                    AppendLog("  " + label + T("Dl_UnsafeName") + JsonGetString(currentDrawing, "fileName", "") + ")");
                    currentDrawing = null;
                }
            }
            if (currentDrawing != null)
            {
                var drawingPath = targetDir + "\\" + drawingName;
                var drawingAlreadyThere = false;
                if (DirFinds(drawingPath))
                {
                    try { drawingAlreadyThere = new FileInfo(drawingPath).Length == JsonGetLong(currentDrawing, "fileSize", -1); }
                    catch { /* On Error Resume Next */ }
                }
                if (!drawingAlreadyThere)
                {
                    byte[] drawingBytes = null;
                    string drawingErrDesc = null;
                    try { drawingBytes = ApiGetBinary("/attachments/" + JsonGetString(currentDrawing, "id", "") + "/file"); }
                    catch (Exception e) { drawingErrDesc = e.Message; }
                    if (drawingErrDesc == null)
                    {
                        WriteBytesToFile(drawingBytes, drawingPath);
                        AppendLog(T("Dl_Saved") + drawingName);
                    }
                    else
                    {
                        AppendLog("  " + label + T("Dl_ErrorDownloadingMid") + drawingName + " (" + drawingErrDesc + ").");
                    }
                }
            }
            return targetPath;
        }

        private void DownloadChildrenRecursive(object item, string targetDir, HashSet<string> seen)
        {
            object rows = null;
            try { rows = ApiGet("/items/" + JsonGetString(item, "id", "") + "/children"); }
            catch { /* On Error Resume Next */ }
            if (rows == null)
            {
                AppendLog("  " + JsonGetLong(item, "itemNumber", 0) + "(" + JsonGetString(item, "fileName", "") + T("Dl_FetchChildrenFailed"));
                return;
            }
            foreach (var row in Items(rows))
            {
                var child = JsonGetObject(row, "item");
                if (child == null) continue;
                var childId = JsonGetString(child, "id", "");
                if (TransferCancelled()) return;
                if (childId != "" && seen.Add(childId))
                {
                    DownloadItem(child, targetDir);
                    if (JsonGetString(child, "itemType", "") == "assembly")
                        DownloadChildrenRecursive(child, targetDir, seen);
                }
            }
        }

        /// The Download command (the macro's main).
        public void main()
        {
            LogLine("=== EasyPDM download macro started ===");
            gCancelledFromBrowser = false;

            if (swApp == null)
            {
                MsgBoxFront(T("MustRunInsideSolidWorks"), vbCritical, T("AppTitle"));
                return;
            }
            if (!EnsureLoggedIn())
            {
                LogLine("Login cancelled -- done.");
                return;
            }

            var ticket = NewGuid();
            var browserUrl = BuildBrowserDownloadUrl(ticket);
            if (browserUrl == "")
            {
                LogLine("=== Finished: could not start the browser login bridge ===");
                return;
            }
            OpenUrlInBrowser(browserUrl);

            var ticketData = WaitForTicket(ticket);
            if (ticketData == null)
            {
                MsgBoxFront(T("CancelledNothingDownloaded"), vbInformation, T("AppTitle"));
                LogLine("=== Finished: browser ticket cancelled/timed out ===");
                return;
            }

            var topItem = ApiGet("/items/" + JsonGetString(ticketData, "itemId", ""));
            if (topItem == null)
            {
                MsgBoxFront(T("SelectedItemLoadFailed"), vbExclamation, T("AppTitle"));
                return;
            }

            var targetDir = FolderToUse(T("PromptTargetFolder"), T("TitleDownloadFromPdm"));
            if (targetDir == "") return;

            try
            {
                EnsureDirectory(targetDir);
                SetDownloadFolder(targetDir);

                gLogText = "";
                AppendLog(T("Dl_DownloadingToPrefix") + JsonGetLong(topItem, "itemNumber", 0) + "(" + JsonGetString(topItem, "fileName", "") + T("Dl_DownloadingToMiddle") + targetDir + "...");

                var seen = new HashSet<string>(StringComparer.Ordinal) { JsonGetString(topItem, "id", "") };

                try
                {
                    var progRows = ApiGet("/items/" + JsonGetString(topItem, "id", "") + "/descendants");
                    if (progRows != null)
                    {
                        var progKeys = new List<string>();
                        var progLabels = new List<string>();
                        foreach (var progRow in Items(progRows))
                        {
                            progKeys.Add(JsonGetString(progRow, "id", ""));
                            progLabels.Add(JsonGetString(progRow, "recordName", JsonGetString(progRow, "fileName", "")));
                        }
                        ProgressStart("download", progKeys, progLabels);
                    }
                }
                catch { /* On Error Resume Next */ }
                gProgressPrevKey = "";

                var topPath = DownloadItem(topItem, targetDir);
                if (JsonGetString(topItem, "itemType", "") == "assembly")
                    DownloadChildrenRecursive(topItem, targetDir, seen);

                if (gProgressPrevKey != "") ProgressMark(gProgressPrevKey, "done");
                ProgressFinish();

                if (gCancelledFromBrowser)
                {
                    LogLine("=== Finished: cancelled from the browser, top document not opened ===");
                    return;
                }

                if (topPath != "" && DirFinds(topPath))
                {
                    int docType;
                    switch (topPath.Substring(topPath.LastIndexOf('.') + 1).ToUpperInvariant())
                    {
                        case "SLDASM": docType = SW_DOC_ASSEMBLY; break;
                        case "SLDDRW": docType = SW_DOC_DRAWING; break;
                        default: docType = SW_DOC_PART; break;
                    }
                    int openErrors = 0, openWarnings = 0;
                    var opened = swApp.OpenDoc6(topPath, docType, 0, "", ref openErrors, ref openWarnings);
                    if (opened == null)
                        AppendLog(T("Dl_FailedToOpenPrefix") + topPath + T("Dl_FailedToOpenSuffix") + openErrors + ").");
                    else
                        AppendLog(T("Dl_Opened") + topPath);
                }
                else
                {
                    AppendLog(T("Dl_CouldNotDetermineMainFile"));
                }

                MsgBoxFront(gLogText, vbInformation, T("AppTitle"));
                LogLine("=== Finished ===");
            }
            catch (Exception e)
            {
                LogLine("=== ERROR (" + ErrNumber(e) + "): " + e.Message + " ===");
                if (ErrNumber(e) == ERR_AUTH)
                {
                    MsgBoxFront(T("SessionExpiredPrompt") + "\r\n\r\n" + T("RunLogPrefix") + LogFilePath(), vbExclamation, T("AppTitle"));
                    SetSessionToken("");
                }
                else
                {
                    MsgBoxFront(T("ErrorPrefix") + e.Message + "\r\n\r\n" + T("RunLogPrefix") + LogFilePath(), vbCritical, T("AppTitle"));
                }
            }
        }

        /// Err.Number: the macro's own for its errors, VBA has others for the rest (shown as 0 here).
        private static int ErrNumber(Exception e) => e is MacroError m ? m.Number : 0;
    }
}
