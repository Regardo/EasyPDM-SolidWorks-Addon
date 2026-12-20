// The C# port of EasyPDMUpload.bas, procedure by procedure; the code both macros share is in Macro.cs.
//
// Ported in parts, in the order of main's own path. Done: what the add-in's Log in/out button runs
// (LoginInBrowser, Logout); part 1, main with a part or an assembly that is not linked yet: the
// browser's new item, the file saved under the PDM name and sent (RenameAndUpload), the progress list;
// part 2, the STEP, the model picture and the 3D view sent with it; part 3, an item that is already
// there (PushToExistingItem: in work, released with a new revision, under review); part 4, an
// assembly and its components (ProcessAssemblyTree); part 5, a drawing (UploadDrawingForActiveDoc: the item
// from the views or the file name, or asked in the browser; the PDF); part 6, the EasyPDM title block
// (FillDrawingSheet: the sheet's properties, the balloons, the processes, revisions and parts list tables, the logo).
// The procedures of the parts still to come stop with NotPortedYet; until all of them are done the add-in
// runs Upload as the macro (Engine.UploadPortUnderWay).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using SolidWorks.Interop.sldworks;
using static EasyPDM.SolidWorksAddin.Port.VbaDialogs;

namespace EasyPDM.SolidWorksAddin.Port
{
    internal sealed class EasyPDMUpload : Macro
    {
        public EasyPDMUpload(ISldWorks sw) : base(sw) { }

        protected override string MacroClientName => "SolidWorks Upload";
        protected override string LogFileName => "EasyPDM_upload_cs.log";
        protected override Dictionary<string, string> TextsEn => MacroTexts.UploadEn;
        protected override Dictionary<string, string> TextsPl => MacroTexts.UploadPl;
        protected override Dictionary<string, string> TextsDe => MacroTexts.UploadDe;

        private const string CUSTPROP_ITEM_ID = "EasyPDM_ItemId";
        private const string CUSTPROP_ITEM_NUMBER = "EasyPDM_ItemNumber";
        private const string CUSTPROP_CONTENT_VERSION = "EasyPDM_ContentVersion";
        private const string CUSTPROP_ITEM_NAME = "EasyPDM_Name";
        private const string CUSTPROP_MASS = "EasyPDM-Mass";
        private const string CUSTPROP_MATERIAL = "EasyPDM_Material";

        private const int SW_DOC_PART = 1, SW_DOC_ASSEMBLY = 2, SW_DOC_DRAWING = 3;
        private const int SW_CUSTOM_INFO_TEXT = 30;
        private const int SW_CUSTOM_PROPERTY_REPLACE = 2;
        private const int SW_SAVE_AS_SILENT = 1;
        private const int SW_BALLOON_TEXT_CUSTOM = 0;        // swBalloonTextContent_e.swBalloonTextCustom
        private const int SW_TABLE_ANCHOR_BOTTOM_RIGHT = 4;  // swBOMConfigurationAnchorType_e.swBOMConfigurationAnchor_BottomRight
        private const string MACRO_REVISION = "2026-12-20.1";
        private const string TOP_DOCUMENT_PROGRESS_KEY = "__top__";
        private const bool MESH_TEST_STL = false;
        private const long MESH_SMALL_GLB = 8000;
        // System colours and the background appearance of the view, as the macro read them on a live
        // SOLIDWORKS (see the macro's comments): set for the model picture and put back right after.
        private const int SW_SYSCOLOR_VIEWPORT_BACKGROUND = 99;
        private const int SW_SYSCOLOR_TOP_GRADIENT = 100;
        private const int SW_SYSCOLOR_BOTTOM_GRADIENT = 101;
        private const int SW_SCREENSHOT_BACKGROUND = 3355443; // RGB(51, 51, 51)
        private const int SW_SYSPREF_BACKGROUND_APPEARANCE = 305;
        private const int SW_BACKGROUND_APPEARANCE_PLAIN = 0;

        // The macro's module variables. A run is one instance here; VBA resets those the run needs reset.
        private string gRunId = "";
        private bool gRunTabOpened;
        private string gTopPresetItemId = "";
        private bool gTopPresetStep;
        private bool gLockedShown;
        private bool gMeshRefused;
        private bool gStlRefused;
        private bool gTopPresetPdf;

        private static readonly Random Rnd = new Random();

        /// The browser sign-in the add-in's Log in/out button runs.
        public void LoginInBrowser()
        {
            if (BrowserLogin() == -1) MsgBoxFront(T("BrowserLoginOldServer"), vbExclamation, T("AppTitle"));
        }

        // --- Parts still to come -----------------------------------------------------------------

        private static Exception NotPortedYet(string procedure) =>
            new NotSupportedException(procedure + " is not ported to C# yet: Upload needs the macros (Tools > EasyPDM > Use macros).");

        // --- Helpers for what VBA does by itself -------------------------------------------------

        private static IEnumerable<object> Items(object array) => array as object[] ?? Enumerable.Empty<object>();

        /// Err.Number of an error the macro would have caught.
        private static int ErrNumber(Exception e) => e is MacroError m ? m.Number : e.HResult;

        /// VBA's Err in a procedure under On Error Resume Next: a failed statement is skipped and its error
        /// kept until cleared, for the procedure's own "If Err.Number <> 0" checks.
        private sealed class VbaErr
        {
            public int Number;
            public string Description = "";
            public void Clear() { Number = 0; Description = ""; }
            public void Do(Action statement)
            {
                try { statement(); }
                catch (Exception e) { Number = ErrNumber(e); Description = e.Message; }
            }
        }

        /// obj.Exists(key) And Not IsNull(obj.Item(key)): the value, or null.
        private static object JsonValue(object obj, string key) =>
            obj is Dictionary<string, object> d && d.TryGetValue(key, out var v) ? v : null;

        /// CBool of a parsed JSON value.
        private static bool CBool(object v) => v is bool b ? b : Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture) != 0;

        /// VBA's FileCopy: the source is opened denying writes to others, so a document SOLIDWORKS holds
        /// open cannot be copied ("Permission denied", 70) -- RenameAndUpload then falls back to HTTP, as the
        /// macro does. Errors carry VBA's numbers (FileError).
        private static void FileCopy(string source, string destination)
        {
            using (var src = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var dst = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None))
                src.CopyTo(dst);
        }

        /// Err.Number VBA gives a failed file statement: 53 not found, 70 permission denied (also a file
        /// another program holds), 76 path not found, else 75 path/file access error.
        private static int FileError(Exception e)
        {
            if (e is FileNotFoundException) return 53;
            if (e is DirectoryNotFoundException) return 76;
            if (e is UnauthorizedAccessException) return 70;
            if (e is IOException && ((e.HResult & 0xFFFF) == 32 || (e.HResult & 0xFFFF) == 33)) return 70; // sharing / lock violation
            return 75;
        }

        /// One statement under the macro's On Error Resume Next: a failure is skipped and the next one runs.
        private static void ResumeNext(Action statement)
        {
            try { statement(); } catch { /* On Error Resume Next */ }
        }

        /// Environ$("TEMP"), as the macro writes it into its log (often the short 8.3 form).
        private static string TempFolder() => System.Environment.GetEnvironmentVariable("TEMP") ?? Path.GetTempPath().TrimEnd('\\');

        /// Format(Now, "yyyymmddhhnnss") & CStr(Int(Rnd * 100000)): the macro's temporary file names.
        private static string TempStamp()
        {
            int random;
            lock (Rnd) random = Rnd.Next(100000);
            return DateTime.Now.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture) + random;
        }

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

        // --- HTTP the Upload macro has besides the shared one (ApiPatchJson, ApiUploadFile, ...) -----

        private object ApiPatchJson(string path, string bodyJson)
        {
            HttpAnswer http;
            try
            {
                http = HttpSend("PATCH", GetBaseUrl() + path, bodyJson, "application/json", AuthCookieHeader());
            }
            catch (Exception e)
            {
                LogLine("PATCH " + path + " -> NO CONNECTION: " + e.Message);
                throw new MacroError(ERR_API, T("NoConnectionPrefix") + GetBaseUrl() + ": " + e.Message);
            }
            LogLine("PATCH " + path + " -> " + http.Status);
            RaiseForStatus(http.Status, http.Text);
            return http.Text.Trim() == "" ? null : JsonParse(http.Text);
        }

        private object ApiRegisterAttachment(string itemId, string filePath, string role = "", string contentVersion = "")
        {
            var bodyJson = "{\"filePath\":" + JsonStr(filePath);
            if (role != "") bodyJson += ",\"role\":" + JsonStr(role);
            if (contentVersion != "") bodyJson += ",\"contentVersion\":" + JsonStr(contentVersion);
            bodyJson += "}";
            return ApiPostJson("/items/" + itemId + "/attachments/register", bodyJson);
        }

        /// The file's bytes, read while SOLIDWORKS still holds it open.
        private static byte[] ReadFileBytes(string filePath)
        {
            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var ms = new MemoryStream())
            {
                fs.CopyTo(ms);
                return ms.ToArray();
            }
        }

        /// Plain HTTP upload (multipart/form-data): up to two plain fields before the file.
        private object ApiUploadFile(string path, string filePath, string overrideFilename = "", string extraFieldName = "", string extraFieldValue = "", string extraFieldName2 = "", string extraFieldValue2 = "")
        {
            var boundary = "----EasyPDMBoundary" + TempStamp();
            var fileName = overrideFilename != "" ? overrideFilename : filePath.Substring(filePath.LastIndexOf('\\') + 1);

            var head = "";
            if (extraFieldName != "")
                head += "--" + boundary + "\r\nContent-Disposition: form-data; name=\"" + extraFieldName + "\"\r\n\r\n" + extraFieldValue + "\r\n";
            if (extraFieldName2 != "")
                head += "--" + boundary + "\r\nContent-Disposition: form-data; name=\"" + extraFieldName2 + "\"\r\n\r\n" + extraFieldValue2 + "\r\n";
            head += "--" + boundary + "\r\nContent-Disposition: form-data; name=\"file\"; filename=\"" + fileName + "\"\r\nContent-Type: application/octet-stream\r\n\r\n";
            var tail = "\r\n--" + boundary + "--\r\n";

            var headBytes = Encoding.UTF8.GetBytes(head);
            var tailBytes = Encoding.UTF8.GetBytes(tail);
            var fileBytes = ReadFileBytes(filePath);
            var body = new byte[headBytes.Length + fileBytes.Length + tailBytes.Length];
            Buffer.BlockCopy(headBytes, 0, body, 0, headBytes.Length);
            Buffer.BlockCopy(fileBytes, 0, body, headBytes.Length, fileBytes.Length);
            Buffer.BlockCopy(tailBytes, 0, body, headBytes.Length + fileBytes.Length, tailBytes.Length);

            HttpAnswer http;
            try
            {
                http = HttpSendBytes("POST", GetBaseUrl() + path, body, "multipart/form-data; boundary=" + boundary, AuthCookieHeader());
            }
            catch (Exception e)
            {
                LogLine("POST (upload) " + path + " -> NO CONNECTION: " + e.Message);
                throw new MacroError(ERR_API, T("NoConnectionPrefix") + GetBaseUrl() + ": " + e.Message);
            }
            LogLine("POST (upload, " + body.Length + " B) " + path + " -> " + http.Status);
            RaiseForStatus(http.Status, http.Text);
            return http.Text.Trim() == "" ? null : JsonParse(http.Text);
        }

        private void ApiDeleteRequest(string path)
        {
            HttpAnswer http;
            try
            {
                http = HttpSend("DELETE", GetBaseUrl() + path, cookie: AuthCookieHeader());
            }
            catch (Exception e)
            {
                LogLine("DELETE " + path + " -> NO CONNECTION: " + e.Message);
                throw new MacroError(ERR_API, T("NoConnectionPrefix") + GetBaseUrl() + ": " + e.Message);
            }
            LogLine("DELETE " + path + " -> " + http.Status);
            RaiseForStatus(http.Status, http.Text);
        }

        // --- What the browser is told about the document (MaterialNameOf, ItemTypeOf, ...) ----------

        private static string MaterialNameOf(ModelDoc2 model)
        {
            try
            {
                if (model.GetType() != SW_DOC_PART) return "";
                var matName = ((PartDoc)model).GetMaterialPropertyName2("", out _);
                return (matName ?? "").Trim(' ');
            }
            catch { return ""; }
        }

        private static string ItemTypeOf(ModelDoc2 model)
        {
            try { return model.GetType() == SW_DOC_ASSEMBLY ? "assembly" : "part"; }
            catch { return "part"; }
        }

        private string RunId()
        {
            if (gRunId == "") gRunId = NewGuid();
            return gRunId;
        }

        /// True when the tab of this run already open took the request: no new tab then.
        private bool PublishCadRequest(string ticket, string name, string itemType, string materialName, long documentSizeBytes, bool isComponent = false)
        {
            try
            {
                if (!gRunTabOpened) return false;

                var body = "{\"runId\":\"" + JsonStringEscape(RunId()) + "\",\"ticket\":\"" + JsonStringEscape(ticket) + "\",\"mode\":\"create\"";
                if (name != "") body += ",\"name\":\"" + JsonStringEscape(name) + "\"";
                if (itemType != "") body += ",\"itemType\":\"" + JsonStringEscape(itemType) + "\"";
                if (materialName != "") body += ",\"material\":\"" + JsonStringEscape(materialName) + "\"";
                if (documentSizeBytes > 0) body += ",\"documentSize\":" + documentSizeBytes;
                if (isComponent) body += ",\"component\":true";
                body += "}";

                var cookie = AuthCookieHeader();
                HttpAnswer http;
                try { http = HttpSend("PUT", GetBaseUrl() + "/cad-requests", body, "application/json", cookie); }
                catch { return false; }
                if (http.Status < 200 || http.Status > 299) return false;

                const int TAKE_TIMEOUT_MS = 6000, TAKE_TICK_MS = 400;
                var waited = 0;
                while (waited < TAKE_TIMEOUT_MS)
                {
                    Thread.Sleep(TAKE_TICK_MS);
                    waited += TAKE_TICK_MS;
                    object probe = null;
                    var failed = false;
                    try { probe = ApiGet("/cad-requests/taken?ticket=" + UrlEncode(ticket)); }
                    catch { failed = true; }
                    if (!failed && probe != null && JsonGetLong(probe, "taken", 0) == 1)
                    {
                        try { AppActivate("EasyPDM"); } catch { /* the browser's tab in the background: nothing to do */ }
                        return true;
                    }
                }

                try { HttpSend("DELETE", GetBaseUrl() + "/cad-requests?ticket=" + UrlEncode(ticket), "", null, cookie); }
                catch { /* On Error Resume Next */ }
                return false;
            }
            catch { return false; }
        }

        private string BuildBrowserCreateUrl(string ticket, string name, string materialName = "", long documentSizeBytes = 0, string itemType = "", bool isComponent = false)
        {
            var redirectPath = "/?ticket=" + UrlEncode(ticket);
            if (name != "") redirectPath += "&name=" + UrlEncode(name);
            if (materialName != "") redirectPath += "&material=" + UrlEncode(materialName);
            if (documentSizeBytes > 0) redirectPath += "&documentSize=" + documentSizeBytes;
            if (itemType != "") redirectPath += "&itemType=" + UrlEncode(itemType);
            if (isComponent) redirectPath += "&component=1";
            redirectPath += "&runId=" + UrlEncode(RunId());
            gRunTabOpened = true;

            var loginTicketResponse = ApiPostJson("/auth/browser-bridge-ticket", "{}");
            var loginTicket = JsonGetString(loginTicketResponse, "ticket");
            return GetBaseUrl() + "/auth/browser-login?ticket=" + UrlEncode(loginTicket) + "&redirect=" + UrlEncode(redirectPath);
        }

        private static long DocumentSizeOf(ModelDoc2 swModel)
        {
            try
            {
                var path = swModel.GetPathName() ?? "";
                return path != "" && DirFinds(path) ? new FileInfo(path).Length : 0;
            }
            catch { return 0; }
        }

        private static string ProgressLabelFor(string path) =>
            path == "" ? "(bez nazwy)" : path.Substring(path.LastIndexOf('\\') + 1);

        // --- The file under the PDM name (SanitizeFilename ... RenameAndUpload) ------------------

        private string SanitizeFilename(string name)
        {
            var result = name;
            foreach (var c in "\\/:*?\"<>|") result = result.Replace(c, '_');
            result = result.Trim(' ');
            if (result == "") result = T("UnnamedFallback");
            return result;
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

        private string GetStorageRoot()
        {
            try
            {
                var config = ApiGet("/config");
                return config != null ? JsonGetString(config, "storageRoot", "") : "";
            }
            catch { return ""; }
        }

        private string RecordNameFor(string itemId, int fallbackNumber, string fallbackName)
        {
            var result = fallbackNumber + "(" + SanitizeFilename(fallbackName) + ")";
            if (itemId.Length == 0) return result;
            object it;
            try { it = ApiGet("/items/" + itemId); }
            catch { return result; }
            if (it == null) return result;
            var recordText = JsonGetString(it, "recordName", "");
            if (recordText.Length > 0) result = SanitizeFilename(recordText);
            return result;
        }

        private bool RenameAndUpload(ModelDoc2 swModel, string filePath, string itemId, int itemNumber, string name, int revision, string targetFolder, string role = "cad")
        {
            string ext;
            var dotPos = filePath.LastIndexOf('.');
            if (dotPos >= 0)
                ext = filePath.Substring(dotPos);
            else
                switch (swModel.GetType())
                {
                    case SW_DOC_PART: ext = ".sldprt"; break;
                    case SW_DOC_ASSEMBLY: ext = ".sldasm"; break;
                    default: ext = ""; break;
                }

            var newFilename = RecordNameFor(itemId, itemNumber, name) + "." + RevisionLabel(revision) + ext;

            var newLocalPath = targetFolder + "\\" + newFilename;
            if (newLocalPath.ToLowerInvariant() != filePath.ToLowerInvariant())
            {
                int saveErrors = 0, saveWarnings = 0, saveAsErrNum = 0;
                var saveOk = false;
                try { saveOk = swModel.Extension.SaveAs(newLocalPath, 0, SW_SAVE_AS_SILENT, null, ref saveErrors, ref saveWarnings); }
                catch (Exception e) { saveAsErrNum = ErrNumber(e); }
                if (saveOk && saveAsErrNum == 0)
                {
                    LogLine("Saved local copy under PDM name: " + newLocalPath);
                    filePath = newLocalPath;
                }
                else
                {
                    LogLine("Local Save As to \"" + newLocalPath + "\" failed (errors=" + saveErrors + ", warnings=" + saveWarnings + ", err=" + saveAsErrNum + ") -- uploading from the original path instead.");
                }
            }

            if (filePath == "")
            {
                MsgBoxFront(T("FailedToSaveDocument"), vbExclamation, T("AppTitle"));
                LogLine("RenameAndUpload: never-saved document still has no local path after a failed Save As -- aborting.");
                return false;
            }

            SetLinkedItemOn(swModel, itemId, itemNumber.ToString(), name);

            if (role == "cad") SetMassPropertyOn(swModel);
            if (role == "cad") SetMaterialPropertyOn(swModel);

            var contentVersion = "";
            if (role == "cad")
            {
                try
                {
                    contentVersion = NewGuid();
                    GetCustPropMgrOn(swModel).Add3(CUSTPROP_CONTENT_VERSION, SW_CUSTOM_INFO_TEXT, contentVersion, SW_CUSTOM_PROPERTY_REPLACE);
                }
                catch (Exception e)
                {
                    LogLine("Warning: could not write the version stamp (" + e.Message + ") -- the file is known by its hash only.");
                    contentVersion = "";
                }
            }

            int linkSaveErrors = 0, linkSaveWarnings = 0;
            try { swModel.Save3(0, ref linkSaveErrors, ref linkSaveWarnings); }
            catch (Exception e)
            {
                LogLine("Warning: could not re-save after setting the PDM link Custom Property (" + e.Message + ") -- the uploaded copy may be missing it.");
            }

            if (role == "cad") PushCadPropertiesToPdm(swModel, itemId);

            LogLine("RenameAndUpload: item #" + itemNumber + ", local file \"" + filePath + "\", new name \"" + newFilename + "\"");

            var storageRoot = GetStorageRoot();
            if (storageRoot != "")
                LogLine("PDM storage visible locally: " + storageRoot);
            else
                LogLine("PDM storage not visible from this machine (GET /config failed or empty response) -- will use plain HTTP upload.");

            var targetPath = "";
            if (storageRoot != "")
            {
                var componentsDir = storageRoot + "\\components";
                try { if (!Directory.Exists(componentsDir) && Directory.Exists(storageRoot)) Directory.CreateDirectory(componentsDir); }
                catch { /* On Error Resume Next: MkDir */ }

                if (Directory.Exists(componentsDir))
                {
                    var candidate = componentsDir + "\\" + newFilename;
                    var copyErrNum = 0;
                    try { FileCopy(filePath, candidate); }
                    catch (Exception e) { copyErrNum = FileError(e); }
                    if (copyErrNum == 0)
                    {
                        targetPath = candidate;
                        LogLine("Copied file to: " + candidate);
                    }
                    else
                    {
                        LogLine("Copying to storage failed (error " + copyErrNum + ") -- falling back to plain HTTP upload.");
                    }
                }
            }

            if (targetPath != "")
            {
                var alreadyRegistered = false;
                object existingAttachments = null;
                try { existingAttachments = ApiGet("/items/" + itemId + "/attachments"); }
                catch { /* On Error Resume Next */ }
                foreach (var a in Items(existingAttachments))
                {
                    if (JsonGetString(a, "fileName", "") == newFilename)
                    {
                        alreadyRegistered = true;
                        break;
                    }
                }

                var registerErrNum = 0;
                var registerErrDesc = "";
                try { ApiRegisterAttachment(itemId, targetPath, role, contentVersion); }
                catch (Exception e)
                {
                    registerErrNum = ErrNumber(e);
                    registerErrDesc = e.Message;
                }

                if (alreadyRegistered)
                {
                    if (registerErrNum != 0)
                        LogLine("Attachment \"" + newFilename + "\" already registered; storage copy overwritten with fresh bytes, re-registration refused (" + registerErrDesc + ") -- an EasyPDM server before 0.7.");
                    else
                        LogLine("Attachment \"" + newFilename + "\" overwritten and registered again.");
                }
                else
                {
                    if (registerErrNum != 0)
                    {
                        LogLine("Attachment registration failed: " + registerErrDesc + " -- deleting orphaned copy " + targetPath);
                        try { File.Delete(targetPath); } catch { /* On Error Resume Next: Kill */ }
                        throw new MacroError(ERR_API, T("AttachmentRegistrationFailedPrefix") + registerErrDesc);
                    }
                    LogLine("Registered attachment: " + targetPath);
                }
                return true;
            }

            object existingCadAttachments = null;
            try { existingCadAttachments = ApiGet("/items/" + itemId + "/attachments"); }
            catch { /* On Error Resume Next */ }
            foreach (var existingCad in Items(existingCadAttachments))
            {
                if (JsonGetString(existingCad, "fileName", "") == newFilename)
                {
                    try { ApiDeleteRequest("/attachments/" + JsonGetString(existingCad, "id", "")); }
                    catch { /* On Error Resume Next */ }
                    break;
                }
            }

            LogLine("Plain HTTP upload: /items/" + itemId + "/attachments as \"" + newFilename + "\"");
            if (contentVersion != "")
                ApiUploadFile("/items/" + itemId + "/attachments", filePath, newFilename, "role", role, "contentVersion", contentVersion);
            else
                ApiUploadFile("/items/" + itemId + "/attachments", filePath, newFilename, "role", role);
            return true;
        }

        // --- Part 2: what goes with the CAD file (STEP, the model picture, the 3D view) -----------------
        // Each of these runs under On Error Resume Next as a whole in the macro: by now the CAD file is on the
        // server, and a failed export must not look like a failed upload.

        private void UploadStepAttachment(ModelDoc2 swModel, string itemId, int itemNumber, string name, int revision)
        {
            var tempPath = TempFolder() + "\\EasyPDM_step_" + TempStamp() + ".step";

            int saveErrors = 0, saveWarnings = 0;
            var saveOk = false;
            ResumeNext(() => saveOk = swModel.Extension.SaveAs(tempPath, 0, SW_SAVE_AS_SILENT, null, ref saveErrors, ref saveWarnings));
            if (!saveOk || !DirFinds(tempPath))
            {
                LogLine("STEP export failed for item " + itemId + " (SaveAs errors=" + saveErrors + ", warnings=" + saveWarnings + ").");
                return;
            }

            var stepDisplayName = RecordNameFor(itemId, itemNumber, name) + "." + RevisionLabel(revision) + ".step";

            ResumeNext(() => ApiUploadFile("/items/" + itemId + "/attachments", tempPath, stepDisplayName, "role", "step"));
            LogLine("Uploaded STEP attachment for item " + itemId + " as \"" + stepDisplayName + "\" (from " + tempPath + ").");

            ResumeNext(() => File.Delete(tempPath));

            // The picture and the 3D view go with the STEP only, and the server deletes them with it.
            ResumeNext(() => UploadModelImageAttachment(swModel, itemId, itemNumber, name, revision));
            ResumeNext(() => UploadMeshAttachment(swModel, itemId, itemNumber, name, revision));
        }

        /// The light model for EasyPDM's 3D view: a GLB, or an STL when SOLIDWORKS wrote a GLB without
        /// (all of) the model in it, or could not write one; role "mesh".
        private void UploadMeshAttachment(ModelDoc2 swModel, string itemId, int itemNumber, string name, int revision)
        {
            if (gMeshRefused) return;

            var tempBase = TempFolder() + "\\EasyPDM_mesh_" + TempStamp();

            string glbPath = "", stlPath = "";
            long geometryBytes = 0, triangles = 0;
            if (!MESH_TEST_STL) glbPath = ExportMesh(swModel, itemId, tempBase + ".glb");
            if (glbPath != "")
            {
                geometryBytes = GlbGeometryBytes(glbPath);
                if (geometryBytes == 0) ResumeNext(() => LogLine("3D view: the GLB SolidWorks wrote for item " + itemId + " has no geometry (" + new FileInfo(glbPath).Length + " bytes)."));
            }

            if (geometryBytes < MESH_SMALL_GLB && !gStlRefused)
            {
                stlPath = ExportMesh(swModel, itemId, tempBase + ".stl");
                if (stlPath != "")
                {
                    triangles = StlTriangles(stlPath);
                    if (geometryBytes > 0 && triangles <= geometryBytes)
                    {
                        var drop = stlPath;
                        ResumeNext(() => File.Delete(drop));
                        stlPath = "";
                    }
                    else if (geometryBytes > 0)
                    {
                        LogLine("3D view: the GLB for item " + itemId + " has " + geometryBytes + " bytes of geometry for about " + triangles + " triangles -- incomplete, sending the STL.");
                    }
                }
            }

            string meshPath = "", meshExt = "";
            if (stlPath != "")
            {
                meshPath = stlPath;
                meshExt = "stl";
            }
            else if (geometryBytes > 0)
            {
                meshPath = glbPath;
                meshExt = "glb";
            }
            if (glbPath != "" && glbPath != meshPath) ResumeNext(() => File.Delete(glbPath));
            if (meshPath == "")
            {
                LogLine("3D view: no usable 3D model for item " + itemId + " -- the item keeps its picture only.");
                return;
            }

            var meshDisplayName = RecordNameFor(itemId, itemNumber, name) + "." + RevisionLabel(revision) + "." + meshExt;

            string uploadError = null;
            try { ApiUploadFile("/items/" + itemId + "/attachments", meshPath, meshDisplayName, "role", "mesh"); }
            catch (Exception e) { uploadError = e.Message; }
            if (uploadError != null)
            {
                if (meshExt == "stl") gStlRefused = true; else gMeshRefused = true;
                LogLine("3D view: the server did not take the " + meshExt.ToUpperInvariant() + " (" + uploadError + ") -- it needs EasyPDM 26.12.1 or later for a GLB, 26.12.6 for an STL, and ." + meshExt + " among its allowed file types if it has a list. No more of them in this run.");
            }
            else
            {
                ResumeNext(() => LogLine("Uploaded the 3D view's mesh for item " + itemId + " as \"" + meshDisplayName + "\" (" + meshExt.ToUpperInvariant() + ", " + new FileInfo(meshPath).Length + " bytes)."));
            }

            ResumeNext(() => File.Delete(meshPath));
        }

        /// Saves swModel to filePath, whose extension picks the format; the path, or "" when nothing was
        /// written (the log says why).
        private string ExportMesh(ModelDoc2 swModel, string itemId, string filePath)
        {
            int saveErrors = 0, saveWarnings = 0, errNumber = 0;
            var saveOk = false;
            try { saveOk = swModel.Extension.SaveAs(filePath, 0, SW_SAVE_AS_SILENT, null, ref saveErrors, ref saveWarnings); }
            catch (Exception e) { errNumber = ErrNumber(e); }
            if (saveOk && errNumber == 0 && DirFinds(filePath)) return filePath;
            LogLine("3D view: " + filePath.Substring(filePath.Length - 3).ToUpperInvariant() + " export failed for item " + itemId + " (SaveAs errors=" + saveErrors + ", warnings=" + saveWarnings + ", err=" + errNumber + ").");
            return "";
        }

        /// How many bytes of geometry a GLB carries; 0 when the web app could show nothing from it (not a
        /// glTF 2.0 binary, cut short, no vertex positions, or no binary part).
        private static long GlbGeometryBytes(string filePath)
        {
            try
            {
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var r = new BinaryReader(fs))
                {
                    var length = fs.Length;
                    if (length < 28) return 0;
                    if (r.ReadInt32() != 0x46546C67) return 0;                         // "glTF"
                    fs.Position = 12;
                    var jsonLength = r.ReadInt32();
                    if (jsonLength <= 0 || jsonLength > length - 28) return 0;         // no room for a binary part
                    fs.Position = 20;
                    var json = r.ReadBytes(jsonLength);
                    if (System.Text.Encoding.Default.GetString(json).IndexOf("\"POSITION\"", StringComparison.Ordinal) < 0) return 0;
                    fs.Position = 20 + jsonLength;
                    var binLength = r.ReadInt32();
                    var binType = r.ReadInt32();
                    if (binType != 0x4E4942) return 0;                                  // "BIN"
                    if (binLength <= 0 || binLength > length - 28 - jsonLength) return 0;
                    return binLength;
                }
            }
            catch { return 0; }
        }

        /// Triangles in an STL: exact for a binary one (an 80-byte header, the count, 50 bytes each), about
        /// right for a text one (some 250 bytes each).
        private static long StlTriangles(string filePath)
        {
            try
            {
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var length = fs.Length;
                    var count = 0;
                    if (length >= 84)
                    {
                        fs.Position = 80;
                        count = new BinaryReader(fs).ReadInt32();
                    }
                    return 84.0 + 50.0 * count == length ? count : length / 250;
                }
            }
            catch { return 0; }
        }

        /// The model's picture for EasyPDM (role "image"): isometric, fitted, on a plain dark background, of
        /// this document's own window, which is made active for it and the one before put back.
        private void UploadModelImageAttachment(ModelDoc2 swModel, string itemId, int itemNumber, string name, int revision)
        {
            var prevActiveTitle = "";
            ResumeNext(() => { if ((object)swApp.ActiveDoc is ModelDoc2 a) prevActiveTitle = a.GetTitle(); });
            var thisTitle = "";
            ResumeNext(() => thisTitle = swModel.GetTitle());
            var activateErrors = 0;
            if (thisTitle != "" && thisTitle != prevActiveTitle)
                ResumeNext(() => swApp.ActivateDoc2(thisTitle, true, ref activateErrors));

            ResumeNext(() => swModel.ShowNamedView2("*Isometric", -1));
            ResumeNext(() => swModel.ViewZoomtofit2());

            // The background appearance first: while it shows the document's scene the colours do nothing.
            var bgPref = new[] { SW_SYSPREF_BACKGROUND_APPEARANCE, SW_SYSCOLOR_VIEWPORT_BACKGROUND, SW_SYSCOLOR_TOP_GRADIENT, SW_SYSCOLOR_BOTTOM_GRADIENT };
            var bgWant = new[] { SW_BACKGROUND_APPEARANCE_PLAIN, SW_SCREENSHOT_BACKGROUND, SW_SCREENSHOT_BACKGROUND, SW_SCREENSHOT_BACKGROUND };
            var bgPrev = new int[4];
            var bgChanged = new bool[4];
            for (int bgIndex = 0; bgIndex < 4; bgIndex++)
            {
                try
                {
                    bgPrev[bgIndex] = swApp.GetUserPreferenceIntegerValue(bgPref[bgIndex]);
                    try
                    {
                        swApp.SetUserPreferenceIntegerValue(bgPref[bgIndex], bgWant[bgIndex]);
                        bgChanged[bgIndex] = true;
                    }
                    catch { bgChanged[bgIndex] = false; }
                }
                catch { /* not readable: left alone */ }
            }

            ResumeNext(() => swModel.GraphicsRedraw2());

            var tempPath = TempFolder() + "\\EasyPDM_img_" + TempStamp() + ".png";

            int saveErrors = 0, saveWarnings = 0;
            var saveOk = false;
            ResumeNext(() => saveOk = swModel.Extension.SaveAs(tempPath, 0, SW_SAVE_AS_SILENT, null, ref saveErrors, ref saveWarnings));

            // Put back before anything else, even when the export failed.
            for (int bgIndex = 0; bgIndex < 4; bgIndex++)
            {
                var i = bgIndex;
                if (bgChanged[i]) ResumeNext(() => swApp.SetUserPreferenceIntegerValue(bgPref[i], bgPrev[i]));
            }
            ResumeNext(() => swModel.GraphicsRedraw2());

            if (prevActiveTitle != "" && prevActiveTitle != thisTitle)
                ResumeNext(() => swApp.ActivateDoc2(prevActiveTitle, true, ref activateErrors));

            if (!saveOk || !DirFinds(tempPath))
            {
                LogLine("Model image export failed for item " + itemId + " (SaveAs errors=" + saveErrors + ", warnings=" + saveWarnings + ").");
                return;
            }

            var imageDisplayName = RecordNameFor(itemId, itemNumber, name) + "." + RevisionLabel(revision) + ".png";

            ResumeNext(() => ApiUploadFile("/items/" + itemId + "/attachments", tempPath, imageDisplayName, "role", "image"));
            LogLine("Uploaded model image for item " + itemId + " as \"" + imageDisplayName + "\" (from " + tempPath + ").");

            ResumeNext(() => File.Delete(tempPath));
        }

        // --- Part 3: an item that is already there (PushToExistingItem) ------------------------------

        /// The document as the current file of an existing part or assembly. Released: a new revision, with
        /// consent and an optional comment, as in the web app. Under review: refused. Null when declined or
        /// refused (already said why).
        private Dictionary<string, object> PushToExistingItem(ModelDoc2 swModel, string itemId, string filePath, string targetFolder)
        {
            var item = ApiGet("/items/" + itemId);

            var revision = JsonGetLong(item, "revisionNumber", 1);
            if (revision == 0) revision = 1;
            // Carried through to the result; "" when the revision returned has no label from the server.
            var revisionLabelStr = JsonGetString(item, "revisionLabel", "");
            var currentStatus = JsonGetString(item, "status", "");
            var itemNumber = JsonGetLong(item, "itemNumber", 0);
            var fileName = JsonGetString(item, "fileName", "");
            LogLine("Attaching to existing item #" + itemNumber + " (id " + itemId + "), status \"" + currentStatus + "\", current revision " + revision);

            // The server's own rule when it sends it; an older server: anything but "in work" is locked.
            bool locked;
            var lockedValue = JsonValue(item, "isLocked");
            if (lockedValue != null)
                locked = CBool(lockedValue);
            else
                locked = currentStatus != "" && currentStatus != "w_pracy";

            var statusChanged = false;

            if (currentStatus == "wydany")
            {
                var proceed = MsgBoxFront(T("ItemStatusReleasedPrefix") + itemNumber + T("ItemStatusReleasedSuffix"), vbYesNo + vbQuestion, T("TitleNewRevision"));
                if (proceed != vbYes) return null;

                var comment = InputBox(T("PromptRevisionComment"), T("TitleNewRevision"));

                string statusBody;
                if (comment.Trim(' ') != "")
                    statusBody = "{\"status\":\"w_pracy\",\"comment\":" + JsonStr(comment) + "}";
                else
                    statusBody = "{\"status\":\"w_pracy\",\"comment\":null}";

                var statusResult = ApiPatchJson("/items/" + itemId + "/status", statusBody);
                var newRevision = JsonGetLong(statusResult, "revisionNumber", 0);
                if (newRevision > 0)
                {
                    revision = newRevision;
                    revisionLabelStr = JsonGetString(statusResult, "revisionLabel", "");
                }
                else
                {
                    revision = revision + 1;
                    revisionLabelStr = ""; // no server-sent label matches this guessed value
                }
                statusChanged = true;
            }
            else if (locked)
            {
                // Under review: someone is reviewing it, so nothing is reverted or sent.
                MsgBoxFront(T("UploadBlockedReviewPrefix") + itemNumber + T("UploadBlockedReviewSuffix"), vbExclamation, T("TitleUploadBlocked"));
                return null;
            }

            Exception uploadError = null;
            try { RenameAndUpload(swModel, filePath, itemId, itemNumber, fileName, revision, targetFolder); }
            catch (Exception e) { uploadError = e; }

            if (uploadError != null)
            {
                // The revision was already raised on the server and cannot be taken back: said so plainly.
                if (statusChanged)
                    throw new MacroError(ERR_API,
                        T("ItemAlreadyChangedPart1") + itemNumber + T("ItemAlreadyChangedPart2") +
                        revision + T("ItemAlreadyChangedPart3") +
                        uploadError.Message + "\r\n\r\n" +
                        T("ItemAlreadyChangedPart4"));
                throw new MacroError(ERR_API, uploadError.Message);
            }

            if (revisionLabelStr == "") revisionLabelStr = RevisionLabel(revision);
            return new Dictionary<string, object>
            {
                ["itemId"] = itemId,
                ["itemNumber"] = itemNumber,
                ["name"] = fileName,
                ["revision"] = revision,
                ["revisionLabel"] = revisionLabelStr,
            };
        }

        // --- Part 4: an assembly and its components ---------------------------------------------------

        /// One parent-child relation of the CAD tree: the child appears qty times directly under the parent.
        private sealed class TreeEdge
        {
            public string Parent, Child;
            public int Qty;
        }

        /// The component tree below an assembly, leaves first (DiscoverComponentTree's dictionary).
        private sealed class ComponentTree
        {
            public readonly List<string> Order = new List<string>();
            public readonly Dictionary<string, ModelDoc2> Models = new Dictionary<string, ModelDoc2>(StringComparer.Ordinal);
            public readonly List<TreeEdge> Edges = new List<TreeEdge>();
            public readonly List<string> UnsavedComponentNames = new List<string>();
        }

        private static string LeafOf(string path) => path.Substring(path.LastIndexOf('\\') + 1);

        /// The direct children of parentModel, then recursively theirs; a path is added to the order only
        /// after its own children, which makes the order leaves first. Identical siblings count as one
        /// relation with their quantity; components without a model or a file of their own are skipped.
        private void VisitAssemblyComponents(ModelDoc2 parentModel, string parentPath, ComponentTree tree, HashSet<string> visited)
        {
            if (parentModel == null) return;
            if (parentModel.GetType() != SW_DOC_ASSEMBLY) return;

            var comps = ((AssemblyDoc)parentModel).GetComponents(true) as object[];

            if (comps == null)
                LogLine("VisitAssemblyComponents: GetComponents(True) on \"" + parentPath + "\" returned Empty (no top-level components).");
            else
                LogLine("VisitAssemblyComponents: GetComponents(True) on \"" + parentPath + "\" returned " + comps.Length + " component(s).");

            // Scripting.Dictionary: keys in the order they were added.
            var qtyKeys = new List<string>();
            var qtyByPath = new Dictionary<string, int>(StringComparer.Ordinal);
            var modelByPath = new Dictionary<string, ModelDoc2>(StringComparer.Ordinal);

            if (comps != null)
            {
                for (int i = 0; i < comps.Length; i++)
                {
                    var comp = comps[i] as Component2;
                    if (comp == null)
                    {
                        LogLine("Skipping Nothing entry at index " + i + " in GetComponents(True) result.");
                        continue;
                    }

                    var childModel = comp.GetModelDoc2() as ModelDoc2;
                    if (childModel == null)
                    {
                        try
                        {
                            var suppState = comp.GetSuppression2();
                            LogLine("Skipping component with no resolvable document: " + comp.Name2 + " (GetSuppression2 = " + suppState + ")");
                        }
                        catch (Exception e)
                        {
                            LogLine("Skipping component with no resolvable document: " + comp.Name2 + " (GetSuppression2 failed: " + e.Message + ")");
                        }
                        continue;
                    }

                    var childPath = childModel.GetPathName() ?? "";
                    if (childPath == "")
                    {
                        LogLine("Skipping component with no file on disk (virtual/embedded): " + comp.Name2);
                        tree.UnsavedComponentNames.Add(comp.Name2);
                        continue;
                    }

                    if (qtyByPath.ContainsKey(childPath))
                    {
                        qtyByPath[childPath] = qtyByPath[childPath] + 1;
                    }
                    else
                    {
                        qtyKeys.Add(childPath);
                        qtyByPath.Add(childPath, 1);
                        modelByPath[childPath] = childModel;
                    }
                }
            }

            foreach (var pathKey in qtyKeys)
            {
                var childModel2 = modelByPath[pathKey];

                if (!visited.Contains(pathKey))
                {
                    visited.Add(pathKey);
                    VisitAssemblyComponents(childModel2, pathKey, tree, visited);
                    if (!tree.Models.ContainsKey(pathKey))
                    {
                        tree.Models[pathKey] = childModel2;
                        tree.Order.Add(pathKey);
                    }
                }

                tree.Edges.Add(new TreeEdge { Parent = parentPath, Child = pathKey, Qty = qtyByPath[pathKey] });
            }
        }

        private ComponentTree DiscoverComponentTree(ModelDoc2 topModel)
        {
            var tree = new ComponentTree();
            var topPath = topModel.GetPathName() ?? "";
            var visited = new HashSet<string>(StringComparer.Ordinal) { topPath };
            VisitAssemblyComponents(topModel, topPath, tree, visited);
            return tree;
        }

        private string StatusLabel(string status)
        {
            switch (status)
            {
                case "sprawdzany": return T("StatusLabelSprawdzany");
                case "wydany": return T("StatusLabelWydany");
                default: return status;
            }
        }

        /// The list for "Assembly detected" as an indented tree: the assembly, under it its parts and
        /// sub-assemblies, a level deeper each; a part used in several places stands under each of them.
        /// A component no relation leads to goes last on the first level. lineByPath: path -> its line.
        private static string TreeSummaryText(string topPath, List<string> order, List<TreeEdge> edges, Dictionary<string, string> lineByPath)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal) { topPath };
            var ancestors = new HashSet<string>(StringComparer.Ordinal) { topPath };
            var acc = new StringBuilder("- " + LeafOf(topPath) + "\r\n");
            AppendTreeSummaryChildren(topPath, 1, edges, lineByPath, seen, ancestors, acc);
            foreach (var p in order)
            {
                if (seen.Contains(p)) continue;
                seen.Add(p);
                acc.Append("    - " + lineByPath[p] + "\r\n");
            }
            return acc.ToString();
        }

        private static void AppendTreeSummaryChildren(string parentPath, int depth, List<TreeEdge> edges,
            Dictionary<string, string> lineByPath, HashSet<string> seen, HashSet<string> ancestors, StringBuilder acc)
        {
            foreach (var e in edges)
            {
                if (e.Parent != parentPath) continue;
                var childPath = e.Child;
                if (ancestors.Contains(childPath)) continue; // a file is never its own ancestor: no cycles
                seen.Add(childPath);
                var entryText = lineByPath.TryGetValue(childPath, out var line) ? line : LeafOf(childPath);
                if (e.Qty > 1) entryText += " x" + e.Qty;
                acc.Append(new string(' ', depth * 4) + "- " + entryText + "\r\n");
                ancestors.Add(childPath);
                AppendTreeSummaryChildren(childPath, depth + 1, edges, lineByPath, seen, ancestors, acc);
                ancestors.Remove(childPath);
            }
        }

        /// The assembly's components, leaves first, before the assembly itself: on consent each one not in
        /// EasyPDM yet goes through the browser (one at a time, the run's open tab taking the forms), the
        /// ones in work are updated, and the relations whose parent already has an item are attached.
        /// True when cancelled. edgesForTop gets (child id, quantity, created now) of the relations under the
        /// assembly itself, attached once it has an item; lockedComponents a line for each linked component
        /// under review or released, which is never sent.
        private bool ProcessAssemblyTree(ModelDoc2 topModel, List<(string ChildId, int Qty, bool Created)> edgesForTop, string targetFolder, List<string> lockedComponents)
        {
            if (topModel.GetType() != SW_DOC_ASSEMBLY) return false;

            // Lightweight components have no model to inspect: resolved first, the whole tree.
            try
            {
                var resolvedOk = Convert.ToBoolean(((AssemblyDoc)topModel).ResolveAllLightWeightComponents(true));
                LogLine("ResolveAllLightWeightComponents returned " + resolvedOk);
            }
            catch (Exception e)
            {
                LogLine("ResolveAllLightWeightComponents failed (" + ErrNumber(e) + "): " + e.Message);
            }

            var tree = DiscoverComponentTree(topModel);

            // Components with no file of their own are left out: said once.
            var unsavedComponentNames = tree.UnsavedComponentNames;
            if (unsavedComponentNames.Count > 0)
            {
                var unsavedList = "";
                foreach (var unsavedName in unsavedComponentNames) unsavedList += "- " + unsavedName + "\r\n";
                MsgBoxFront(T("UnsavedComponentsWarningPrefix") + unsavedComponentNames.Count + T("UnsavedComponentsWarningSuffix") + "\r\n\r\n" + unsavedList,
                    vbExclamation, T("AppTitle"));
                LogLine("ProcessAssemblyTree: " + unsavedComponentNames.Count + " component(s) skipped (no file on disk).");
            }

            var order = tree.Order;
            LogLine("ProcessAssemblyTree: discovered " + order.Count + " component(s) in the tree (excluding the top-level document itself).");
            if (order.Count == 0) return false;

            var models = tree.Models;

            // Each linked component with the item it is linked to: the only chance to notice a link copied
            // by a manual Save As before anything is touched.
            var lineByPath = new Dictionary<string, string>(StringComparer.Ordinal);
            var updatablePaths = new HashSet<string>(StringComparer.Ordinal);
            var lockedList = "";
            object summaryLinkedInfo = null; // a VBA Dim in the loop keeps its value from the last round
            foreach (var p in order)
            {
                var summaryLine = LeafOf(p);

                var summaryLinkedId = GetLinkedItemIdOn(models[p]);
                if (summaryLinkedId != "")
                {
                    try { summaryLinkedInfo = ApiGet("/items/" + summaryLinkedId); }
                    catch { /* On Error Resume Next: the last value stays */ }
                    if (summaryLinkedInfo != null)
                    {
                        summaryLine += T("AlreadyInPdmAsPrefix") + JsonGetLong(summaryLinkedInfo, "itemNumber", 0) +
                                       " (" + JsonGetString(summaryLinkedInfo, "fileName", "") + ")";

                        // Linked components are only referenced, never sent again, except those in work
                        // (updated after Yes); one in review or released is listed as not sent.
                        var summaryStatus = JsonGetString(summaryLinkedInfo, "status", "");
                        if (summaryStatus != "sprawdzany" && summaryStatus != "wydany")
                            updatablePaths.Add(p);
                        if (summaryStatus == "sprawdzany" || summaryStatus == "wydany")
                        {
                            summaryLine += " -- " + StatusLabel(summaryStatus) + T("NotSentSuffix");
                            lockedList += "- " + LeafOf(p) + " -- " + StatusLabel(summaryStatus) + "\r\n";
                            lockedComponents.Add(JsonGetLong(summaryLinkedInfo, "itemNumber", 0) + "(" +
                                                 JsonGetString(summaryLinkedInfo, "fileName", "") + ") -- " + StatusLabel(summaryStatus));
                        }
                    }
                }

                lineByPath[p] = summaryLine;
            }
            var summary = TreeSummaryText(topModel.GetPathName() ?? "", order, tree.Edges, lineByPath);

            // The assembly itself, linked and in work, is updated with its components: counted before the
            // window, which says files in work will be updated.
            var topLinkedId = GetLinkedItemIdOn(topModel);
            var topUpdatable = false;
            if (topLinkedId != "")
            {
                object topInfo = null;
                try { topInfo = ApiGet("/items/" + topLinkedId); }
                catch { /* On Error Resume Next */ }
                if (topInfo != null)
                {
                    var topStatus = JsonGetString(topInfo, "status", "");
                    if (topStatus != "sprawdzany" && topStatus != "wydany") topUpdatable = true;
                }
            }
            var anyUpdatable = updatablePaths.Count > 0 || topUpdatable;

            // One window decides the whole assembly.
            var updateNote = "";
            if (anyUpdatable) updateNote = "\r\n\r\n" + T("AssemblyUpdateNote");
            var choice = MsgBoxFront(T("AssemblyLinksPart1") + order.Count + T("AssemblyLinksPart2") + "\r\n\r\n" +
                                     summary + "\r\n" +
                                     T("AssemblyLinksPart3") + "\r\n\r\n" +
                                     T("AssemblyLinksPart4") + updateNote,
                                     vbYesNoCancel + vbQuestion, T("AssemblyDetectedTitle"));
            if (choice == vbCancel) return true;
            // No: nothing new is made and nothing updated; linked components still go into the structure.
            var sendNewComponents = choice == vbYes;

            var updateExisting = sendNewComponents && anyUpdatable;
            var updateStep = false;
            var updatePdf = false;
            if (updateExisting)
            {
                updateStep = MsgBoxFront(T("UpdateExistingStepPrompt"), vbYesNo + vbQuestion + vbDefaultButton1, T("AppTitle")) == vbYes;
                // No PDF question: the PDF slot of a part or assembly holds its drawing.
                updatePdf = false;
                if (topUpdatable)
                {
                    gTopPresetItemId = topLinkedId;
                    gTopPresetStep = updateStep;
                    gTopPresetPdf = updatePdf;
                }
            }

            // Released and in-review files are not sent: said here, so main does not repeat it at the end.
            if (sendNewComponents && lockedList != "")
            {
                MsgBoxFront(T("LockedNotSent") + "\r\n\r\n" + lockedList, vbInformation, T("AppTitle"));
                gLockedShown = true;
            }

            // The progress list, now that the person said yes: components in the order they go, then the
            // assembly itself.
            var progKeys = new List<string>();
            var progLabels = new List<string>();
            foreach (var progPath in order)
            {
                progKeys.Add(progPath);
                progLabels.Add(ProgressLabelFor(progPath));
            }
            progKeys.Add(TOP_DOCUMENT_PROGRESS_KEY);
            progLabels.Add(ProgressLabelFor(topModel.GetPathName() ?? ""));
            ProgressStart("upload", progKeys, progLabels, tree.Edges.Select(e => (e.Parent, e.Child)).ToList(), topModel.GetPathName() ?? "", TOP_DOCUMENT_PROGRESS_KEY);

            var edges = tree.Edges;

            // path -> item id of the components handled so far, linked or made now.
            var pathToItemId = new Dictionary<string, string>(StringComparer.Ordinal);

            // Made in this run, only as a side effect of going leaves first: hidden from the project root
            // once attached under their real parent. A linked component's visibility is left alone.
            var newlyCreatedPaths = new HashSet<string>(StringComparer.Ordinal);

            // The previous entry is ticked at the start of the next, the last one after the loop.
            var progPrevKey = "";

            foreach (var filePath in order)
            {
                if (progPrevKey != "") ProgressMark(progPrevKey, "done");
                // Cancelled in the browser: stops before the next component.
                if (TransferCancelled())
                {
                    LogLine("Assembly tree: cancelled from the browser before " + filePath);
                    return true;
                }
                ProgressMark(filePath, "active");
                progPrevKey = filePath;
                var childModel = models[filePath];

                var existingItemId = GetLinkedItemIdOn(childModel);
                if (existingItemId != "")
                {
                    if (!ItemStillExists(existingItemId))
                    {
                        LogLine("Component's linked PDM item " + existingItemId + " no longer exists (deleted?) -- clearing stale link: " + filePath);
                        SetLinkedItemOn(childModel, "", "", "");
                        existingItemId = "";
                    }
                }

                if (existingItemId != "")
                {
                    pathToItemId.Add(filePath, existingItemId);
                    if (updateExisting && updatablePaths.Contains(filePath))
                    {
                        // As a manual upload to an existing item. One failure does not stop the run.
                        Dictionary<string, object> updRes = null;
                        Exception updError = null;
                        try { updRes = PushToExistingItem(childModel, existingItemId, filePath, targetFolder); }
                        catch (Exception e) { updError = e; }
                        if (updError != null)
                        {
                            ProgressMark(filePath, "failed");
                            progPrevKey = "";
                            LogLine("Updating existing component failed (" + ErrNumber(updError) + " " + updError.Message + "): " + filePath);
                            MsgBoxFront(T("UpdateExistingFailedPrefix") + LeafOf(filePath) + "\r\n" + updError.Message, vbExclamation, T("AppTitle"));
                        }
                        else if (updRes != null)
                        {
                            if (updateStep) UploadStepAttachment(childModel, existingItemId, JsonGetLong(updRes, "itemNumber", 0), JsonGetString(updRes, "name", ""), JsonGetLong(updRes, "revision", 1));
                            if (updatePdf) UploadPdfAttachment(childModel, existingItemId, JsonGetLong(updRes, "itemNumber", 0), JsonGetString(updRes, "name", ""), JsonGetLong(updRes, "revision", 1));
                            LogLine("Updated existing component " + existingItemId + ": " + filePath);
                        }
                    }
                    LogLine("Component already linked to PDM item " + existingItemId + ": " + filePath);
                }
                else if (sendNewComponents)
                {
                    // The browser decides new / duplicate / attach to existing, one component at a time. The
                    // run's open tab takes the form; a new tab (after an OK, which lets the browser take the
                    // focus again) only when none took it.
                    var compSuggestedName = BaseNameFromPath(filePath);

                    var compTicket = NewGuid();
                    if (!PublishCadRequest(compTicket, compSuggestedName, ItemTypeOf(childModel),
                                           MaterialNameOf(childModel), DocumentSizeOf(childModel), true))
                    {
                        if (gRunTabOpened) MsgBoxFront(T("NewComponentBrowserPromptPrefix") + compSuggestedName + T("NewComponentBrowserPromptSuffix"), vbInformation, T("AppTitle"));
                        OpenUrlInBrowser(BuildBrowserCreateUrl(compTicket, compSuggestedName, MaterialNameOf(childModel), DocumentSizeOf(childModel), ItemTypeOf(childModel), true));
                    }

                    var compTicketData = WaitForTicket(compTicket, cancellableFromBrowser: true);
                    if (compTicketData == null) return true;

                    var compExportStep = true;
                    var compStepValue = JsonValue(compTicketData, "exportStep");
                    if (compStepValue != null) compExportStep = CBool(compStepValue);

                    var compExportPdf = false;
                    var compPdfValue = JsonValue(compTicketData, "exportPdf");
                    if (compPdfValue != null) compExportPdf = CBool(compPdfValue);

                    var compIsExisting = JsonValue(compTicketData, "existing") is bool compExisting && compExisting;

                    var compTicketItemId = JsonGetString(compTicketData, "itemId", "");

                    Dictionary<string, object> created;
                    if (compIsExisting)
                    {
                        created = PushToExistingItem(childModel, compTicketItemId, filePath, targetFolder);
                        // Released and a new revision declined: like any other cancel here.
                        if (created == null) return true;
                    }
                    else
                    {
                        // New item: the browser made it with this ticket; only the file is left.
                        var compTicketItemNumber = JsonGetLong(compTicketData, "itemNumber", 0);
                        var compTicketName = JsonGetString(compTicketData, "name", compSuggestedName);

                        RenameAndUpload(childModel, filePath, compTicketItemId, compTicketItemNumber, compTicketName, 1, targetFolder);
                        created = new Dictionary<string, object>
                        {
                            ["itemId"] = compTicketItemId,
                            ["itemNumber"] = compTicketItemNumber,
                            ["name"] = compTicketName,
                            ["revision"] = 1,
                        };
                    }

                    var newItemId = JsonGetString(created, "itemId", "");
                    if (compExportStep) UploadStepAttachment(childModel, newItemId, JsonGetLong(created, "itemNumber", 0), JsonGetString(created, "name", ""), JsonGetLong(created, "revision", 1));
                    if (compExportPdf) UploadPdfAttachment(childModel, newItemId, JsonGetLong(created, "itemNumber", 0), JsonGetString(created, "name", ""), JsonGetLong(created, "revision", 1));
                    SetLinkedItemOn(childModel, newItemId, JsonGetLong(created, "itemNumber", 0).ToString(), JsonGetString(created, "name", ""));
                    pathToItemId.Add(filePath, newItemId);
                    newlyCreatedPaths.Add(filePath);
                }
                else
                {
                    // Not linked and No: left out, so it takes part in no relation either.
                    LogLine("Component not yet linked, skipping (user declined sending new components): " + filePath);
                }

                // Relations where this file is the parent: its children, earlier in the order, have ids now.
                if (pathToItemId.ContainsKey(filePath))
                {
                    var localChildIdsHere = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var edgePre in edges)
                        if (edgePre.Parent == filePath && pathToItemId.ContainsKey(edgePre.Child))
                            localChildIdsHere.Add(pathToItemId[edgePre.Child]);
                    SyncStaleChildren(pathToItemId[filePath], localChildIdsHere);

                    foreach (var edge2 in edges)
                    {
                        if (edge2.Parent != filePath || !pathToItemId.ContainsKey(edge2.Child)) continue;
                        var relErr = "";
                        try { ApiPostJson("/items/" + pathToItemId[filePath] + "/children", "{\"childId\":" + JsonStr(pathToItemId[edge2.Child]) + ",\"quantity\":" + edge2.Qty + "}"); }
                        catch (Exception e) { relErr = e.Message; }
                        if (relErr != "")
                        {
                            MsgBoxFront(T("CreatedButFailedAttachPart1") + LeafOf(edge2.Child) +
                                        T("CreatedButFailedAttachPart2") + LeafOf(filePath) + T("CreatedButFailedAttachPart3") + relErr, vbExclamation, T("AppTitle"));
                        }
                        else if (newlyCreatedPaths.Contains(edge2.Child))
                        {
                            try { ApiPatchJson("/items/" + pathToItemId[edge2.Child] + "/visibility", "{\"showInTree\":false}"); }
                            catch { /* On Error Resume Next */ }
                        }
                    }
                }
            }

            if (progPrevKey != "") ProgressMark(progPrevKey, "done");

            // Relations under the assembly itself: attached by the caller once it has an item.
            var topPath = topModel.GetPathName() ?? "";
            foreach (var edge3 in edges)
                if (edge3.Parent == topPath && pathToItemId.ContainsKey(edge3.Child))
                    edgesForTop.Add((pathToItemId[edge3.Child], edge3.Qty, newlyCreatedPaths.Contains(edge3.Child)));
            return false;
        }

        // --- Structure in PDM (SyncStaleChildren) ----------------------------------------------------

        private void SyncStaleChildren(string parentItemId, HashSet<string> localChildIds)
        {
            object rows;
            try { rows = ApiGet("/items/" + parentItemId + "/children"); }
            catch { return; }
            if (rows == null) return;

            var staleList = new List<object>();
            foreach (var row in Items(rows))
            {
                var childItem = JsonValue(row, "item");
                if (childItem == null) continue;
                var childId = JsonGetString(childItem, "id", "");
                if (childId != "" && !localChildIds.Contains(childId)) staleList.Add(childItem);
            }
            if (staleList.Count == 0) return;

            var lines = "";
            foreach (var c in staleList)
                lines += "- " + JsonGetLong(c, "itemNumber", 0) + "(" + JsonGetString(c, "fileName", "") + ")" + "\r\n";

            var choice = MsgBoxFront(T("StaleChildrenConfirmPrefix") + staleList.Count + T("StaleChildrenConfirmSuffix") + "\r\n\r\n" + lines,
                vbYesNo + vbQuestion, T("AppTitle"));
            if (choice != vbYes) return;

            foreach (var c in staleList)
            {
                var cid = JsonGetString(c, "id", "");
                try
                {
                    ApiDeleteRequest("/items/" + parentItemId + "/children/" + cid);
                    ApiPatchJson("/items/" + cid + "/project", "{\"projectId\":null}");
                }
                catch { /* On Error Resume Next */ }
            }
        }

        // --- SOLIDWORKS: the active document, saving, Custom Properties (the PDM link) --------------

        private static string BaseNameFromPath(string path)
        {
            var baseName = path.Substring(path.LastIndexOf('\\') + 1);
            var dotPos = baseName.LastIndexOf('.');
            if (dotPos >= 0) baseName = baseName.Substring(0, dotPos);
            return baseName;
        }

        private bool GetDocInfo(ModelDoc2 swModel, ref string filePath, ref string itemTypeGuess, ref string defaultName)
        {
            filePath = swModel.GetPathName() ?? "";

            if (filePath == "")
            {
                if (MsgBoxFront(T("UnsavedDocumentPrompt"), vbYesNo + vbQuestion, T("AppTitle")) != vbYes) return false;
            }
            else
            {
                int saveErr = 0, saveWarn = 0;
                var saveOk = swModel.Save3(0, ref saveErr, ref saveWarn);
                if (!saveOk)
                {
                    MsgBoxFront(T("FailedToSaveDocument"), vbExclamation, T("AppTitle"));
                    return false;
                }
                filePath = swModel.GetPathName() ?? "";
                if (filePath == "") return false;
            }

            switch (swModel.GetType())
            {
                case SW_DOC_PART: itemTypeGuess = "part"; break;
                case SW_DOC_ASSEMBLY: itemTypeGuess = "assembly"; break;
                default: itemTypeGuess = "file"; break;
            }

            defaultName = BaseNameFromPath(filePath);
            return true;
        }

        private bool GetActiveDocInfo(ref string filePath, ref string itemTypeGuess, ref string defaultName)
        {
            if (!((object)swApp.ActiveDoc is ModelDoc2 active)) return false;
            return GetDocInfo(active, ref filePath, ref itemTypeGuess, ref defaultName);
        }

        private static CustomPropertyManager GetCustPropMgrOn(ModelDoc2 model) => model.Extension.CustomPropertyManager[""];

        private static string GetLinkedItemIdOn(ModelDoc2 model)
        {
            var mgr = GetCustPropMgrOn(model);
            string valOut = "";
            try { mgr.Get4(CUSTPROP_ITEM_ID, false, out valOut, out _); }
            catch { /* On Error Resume Next */ }
            return valOut ?? "";
        }

        private static void SetLinkedItemOn(ModelDoc2 model, string itemId, string itemNumberText, string itemName)
        {
            var mgr = GetCustPropMgrOn(model);
            mgr.Add3(CUSTPROP_ITEM_ID, SW_CUSTOM_INFO_TEXT, itemId, SW_CUSTOM_PROPERTY_REPLACE);
            mgr.Add3(CUSTPROP_ITEM_NUMBER, SW_CUSTOM_INFO_TEXT, itemNumberText, SW_CUSTOM_PROPERTY_REPLACE);
            mgr.Add3(CUSTPROP_ITEM_NAME, SW_CUSTOM_INFO_TEXT, itemName, SW_CUSTOM_PROPERTY_REPLACE);
        }

        private static string DocumentFileNameOf(ModelDoc2 model)
        {
            var docPath = "";
            try { docPath = model.GetPathName() ?? ""; }
            catch { /* On Error Resume Next */ }
            return docPath.Length == 0 ? "" : docPath.Substring(docPath.LastIndexOf('\\') + 1);
        }

        private void SetMassPropertyOn(ModelDoc2 model)
        {
            var docName = DocumentFileNameOf(model);
            if (docName.Length == 0)
            {
                LogLine("SetMassPropertyOn: document has no path yet -- mass property NOT set.");
                return;
            }

            var mgr = GetCustPropMgrOn(model);
            var massExpr = "\"SW-Mass@@Default@" + docName + "\"";
            try
            {
                mgr.Add3(CUSTPROP_MASS, SW_CUSTOM_INFO_TEXT, massExpr, SW_CUSTOM_PROPERTY_REPLACE);
                LogLine("SetMassPropertyOn: " + CUSTPROP_MASS + "=" + massExpr + ".");
            }
            catch (Exception e)
            {
                LogLine("SetMassPropertyOn: could not set " + CUSTPROP_MASS + " (" + e.Message + ").");
            }
        }

        private void SetMaterialPropertyOn(ModelDoc2 model)
        {
            if (model.GetType() != SW_DOC_PART) return;

            var docName = DocumentFileNameOf(model);
            if (docName.Length == 0)
            {
                LogLine("SetMaterialPropertyOn: document has no path yet -- material property NOT set.");
                return;
            }

            var mgr = GetCustPropMgrOn(model);
            var matExpr = "\"SW-Material@@Default@" + docName + "\"";
            try
            {
                mgr.Add3(CUSTPROP_MATERIAL, SW_CUSTOM_INFO_TEXT, matExpr, SW_CUSTOM_PROPERTY_REPLACE);
                LogLine("SetMaterialPropertyOn: " + CUSTPROP_MATERIAL + "=" + matExpr + ".");
            }
            catch (Exception e)
            {
                LogLine("SetMaterialPropertyOn: could not set " + CUSTPROP_MATERIAL + " (" + e.Message + ").");
            }
        }

        private static bool LooksUnresolved(string s) =>
            s.Contains("@@") || s.Contains("SW-Mass") || s.Contains("SW-Material");

        private void PushCadPropertiesToPdm(ModelDoc2 model, string itemId)
        {
            if (itemId.Length == 0) return;

            var mgr = GetCustPropMgrOn(model);
            var fields = "";

            string resolvedOut;
            try { mgr.Get4(CUSTPROP_MASS, false, out _, out resolvedOut); }
            catch (Exception e)
            {
                LogLine("PushCadPropertiesToPdm: could not read " + CUSTPROP_MASS + " (" + e.Message + ").");
                resolvedOut = "";
            }
            resolvedOut = resolvedOut ?? "";

            var massText = "";
            if (LooksUnresolved(resolvedOut))
            {
                LogLine("PushCadPropertiesToPdm: mass expression did not resolve (got \"" + resolvedOut + "\") -- mass not sent. SolidWorks evaluates it on rebuild/save.");
            }
            else
            {
                massText = NormalizeMassText(resolvedOut);
                if (massText.Length == 0)
                    LogLine("PushCadPropertiesToPdm: resolved mass is empty or not numeric (raw=\"" + resolvedOut + "\") -- mass not sent.");
            }
            if (massText.Length > 0) fields = "\"mass\":" + JsonStr(massText);

            string matResolved;
            try { mgr.Get4(CUSTPROP_MATERIAL, false, out _, out matResolved); }
            catch { matResolved = ""; }

            matResolved = (matResolved ?? "").Trim(' ');
            if (LooksUnresolved(matResolved))
            {
                LogLine("PushCadPropertiesToPdm: material expression did not resolve (got \"" + matResolved + "\") -- material not sent. The part may simply have no material assigned.");
                matResolved = "";
            }
            if (matResolved.Length > 0)
            {
                if (fields.Length > 0) fields += ",";
                fields += "\"material\":" + JsonStr(matResolved);
            }

            if (fields.Length == 0) return;

            try
            {
                ApiPatchJson("/items/" + itemId + "/properties", "{" + fields + "}");
                LogLine("PushCadPropertiesToPdm: saved {" + fields + "} on item " + itemId + ".");
            }
            catch (Exception e)
            {
                LogLine("PushCadPropertiesToPdm: PATCH /properties failed (" + e.Message + ") -- values not saved in PDM.");
            }
        }

        private static string NormalizeMassText(string raw)
        {
            var s = raw.Replace(",", ".").Trim(' ');
            var result = "";
            var dotSeen = false;
            foreach (var ch in s)
            {
                if (ch >= '0' && ch <= '9')
                    result += ch;
                else if (ch == '.' && !dotSeen && result.Length > 0)
                {
                    result += ch;
                    dotSeen = true;
                }
                else
                    break;
            }
            if (result == ".") result = "";
            if (result.Length > 0 && result.EndsWith(".", StringComparison.Ordinal)) result = result.Substring(0, result.Length - 1);
            return result;
        }

        /// Only a genuine 404 counts as gone: any other answer, or none at all, is "still there".
        private bool ItemStillExists(string itemId)
        {
            HttpAnswer http;
            try { http = HttpSend("GET", GetBaseUrl() + "/items/" + itemId, cookie: AuthCookieHeader()); }
            catch { return true; }
            return http.Status != 404;
        }

        // --- Part 5: a drawing ----------------------------------------------------------------------

        private string BuildBrowserDrawingUrl(string ticket, List<string> candidateItemIds)
        {
            var candidatesParam = "";
            foreach (var id in candidateItemIds)
            {
                if (candidatesParam != "") candidatesParam += ",";
                candidatesParam += id;
            }

            var redirectPath = "/?drawingTicket=" + UrlEncode(ticket) + "&candidates=" + UrlEncode(candidatesParam);

            var loginTicketResponse = ApiPostJson("/auth/browser-bridge-ticket", "{}");
            var loginTicket = JsonGetString(loginTicketResponse, "ticket");

            return GetBaseUrl() + "/auth/browser-login?ticket=" + UrlEncode(loginTicket) + "&redirect=" + UrlEncode(redirectPath);
        }

        /// The item a drawing belongs to: from the documents its views show (linked), else from its file name.
        private void UploadDrawingForActiveDoc(ModelDoc2 swModel, string filePath)
        {
            var candidateIds = FindLinkedCandidatesInDrawingViews(swModel);

            var refDocs = FindReferencedDocsInDrawingViews(swModel);

            LogLine("Drawing upload: view walk found " + candidateIds.Count + " linked candidate(s) and " + refDocs.Count + " total distinct referenced document(s) (see per-view lines above).");

            // More documents shown than linked: blocked, except one document shown and none linked (offered below).
            if (refDocs.Count > candidateIds.Count && !(refDocs.Count == 1 && candidateIds.Count == 0))
            {
                var unlinkedNames = new List<string>();
                foreach (var refDocForCheck in refDocs)
                {
                    if (GetLinkedItemIdOn(refDocForCheck) == "")
                    {
                        var refTitle = refDocForCheck.GetPathName() ?? "";
                        if (refTitle == "")
                            refTitle = refDocForCheck.GetTitle();
                        else
                            refTitle = BaseNameFromPath(refTitle);
                        unlinkedNames.Add(refTitle);
                    }
                }

                var unlinkedList = "";
                foreach (var unlinkedName in unlinkedNames)
                    unlinkedList = unlinkedList + "- " + unlinkedName + "\r\n";

                MsgBoxFront(T("Dwg_UnlinkedReferencesBlockedPrefix") + unlinkedNames.Count + T("Dwg_UnlinkedReferencesBlockedSuffix") + "\r\n\r\n" + unlinkedList,
                    vbExclamation, T("AppTitle"));
                LogLine("Drawing upload: blocked -- " + unlinkedNames.Count + " referenced document(s) not linked to any PDM item (alongside " + candidateIds.Count + " that are).");
                return;
            }

            if (candidateIds.Count == 1)
            {
                var singleItem = FetchItemById(candidateIds[0]);
                if (singleItem != null)
                {
                    UploadDrawingToItemNatively(swModel, filePath, singleItem);
                    return;
                }
                // A stale link: on to the file name below.
            }
            else if (candidateIds.Count > 1)
            {
                AskBrowserWhichItemForDrawing(swModel, filePath, candidateIds);
                return;
            }

            // The one document shown is not linked: offered to be sent first, then the drawing.
            if (candidateIds.Count == 0 && refDocs.Count == 1)
            {
                var onlyRefDoc = refDocs[0];
                var refDocType = onlyRefDoc.GetType();
                if (refDocType == SW_DOC_PART || refDocType == SW_DOC_ASSEMBLY)
                {
                    if (MsgBoxFront(T("Dwg_ReferencedPartNotLinkedPrompt"), vbYesNo + vbQuestion, T("AppTitle")) == vbYes)
                    {
                        string refFilePath = "", refItemTypeGuess = "", refDefaultName = "";
                        if (GetDocInfo(onlyRefDoc, ref refFilePath, ref refItemTypeGuess, ref refDefaultName))
                        {
                            var refResult = UploadPartOrAssemblyDoc(onlyRefDoc, refFilePath, refItemTypeGuess, refDefaultName);
                            if (refResult != null)
                            {
                                var linkedItem = FetchItemById(Convert.ToString(refResult["itemId"], System.Globalization.CultureInfo.InvariantCulture));
                                if (linkedItem != null)
                                {
                                    UploadDrawingToItemNatively(swModel, filePath, linkedItem);
                                    return;
                                }
                            }
                        }
                        // Cancelled or failed in the part's own upload, which said why already.
                        LogLine("Drawing upload: referenced part/assembly auto-upload did not complete -- done.");
                        return;
                    }
                }
            }

            var fname = filePath.Substring(filePath.LastIndexOf('\\') + 1);

            // VBScript.RegExp: \d and \s are ASCII only, as with ECMAScript.
            var re = new System.Text.RegularExpressions.Regex(@"^[A-Za-z]*0*(\d+)\s*(?:\(|\.)", System.Text.RegularExpressions.RegexOptions.ECMAScript);
            if (!re.IsMatch(fname))
            {
                MsgBoxFront(T("Dwg_CannotIdentifyItem"), vbExclamation, T("AppTitle"));
                LogLine("Drawing upload: could not parse an item number out of \"" + fname + "\" -- done.");
                return;
            }

            var m = re.Match(fname);
            var itemNumber = int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);

            object item = null;
            var lookupErrNum = 0;
            try { item = ApiGet("/items/by-number/" + itemNumber); }
            catch (Exception e) { lookupErrNum = ErrNumber(e); }
            if (item == null || lookupErrNum != 0)
            {
                if (lookupErrNum == ERR_AUTH)
                {
                    MsgBoxFront(T("SessionExpiredPrompt") + "\r\n\r\n" + T("RunLogPrefix") + LogFilePath(), vbExclamation, T("AppTitle"));
                    SetSessionToken("");
                }
                else
                {
                    MsgBoxFront(T("Dwg_ItemNotFoundPrefix") + itemNumber + T("Dwg_ItemNotFoundSuffix"), vbExclamation, T("AppTitle"));
                }
                LogLine("Drawing upload: item #" + itemNumber + " lookup failed (err=" + lookupErrNum + ").");
                return;
            }

            if (!FileNameMatchesRecord(fname, JsonGetString(item, "recordName")))
            {
                MsgBoxFront(T("Dwg_CannotIdentifyItem"), vbExclamation, T("AppTitle"));
                LogLine("Drawing upload: \"" + fname + "\" is not the PDM record name of item #" + itemNumber + " -- done.");
                return;
            }

            UploadDrawingToItemNatively(swModel, filePath, item);
        }

        /// The file name is exactly the item's record name (revision letter and extension aside), not just
        /// something with the same number in it. An empty recordName (an older server): the number is enough.
        private static bool FileNameMatchesRecord(string fname, string recordName)
        {
            if (recordName == "") return true;
            var @base = fname;
            if (@base.LastIndexOf('.') >= 0) @base = @base.Substring(0, @base.LastIndexOf('.'));
            @base = System.Text.RegularExpressions.Regex.Replace(@base, @"\.[A-Za-z]+$", "");
            return @base.Replace(" ", "").ToLowerInvariant() == recordName.Replace(" ", "").ToLowerInvariant();
        }

        /// The distinct item ids the drawing's views show, linked and still on the server; a stale link is
        /// cleared and not counted.
        private List<string> FindLinkedCandidatesInDrawingViews(ModelDoc2 swDraw)
        {
            var result = new List<string>();
            var seen = new HashSet<string>();

            View view = null;
            ResumeNext(() => view = (View)(object)((DrawingDoc)swDraw).GetFirstView());
            ModelDoc2 refDoc = null; // VBA's Dim in the loop: kept from the view before if reading fails
            while (view != null)
            {
                var v = view;
                ResumeNext(() => refDoc = v.ReferencedDocument);
                if (refDoc != null)
                {
                    var linkedId = GetLinkedItemIdOn(refDoc);
                    if (linkedId != "" && !seen.Contains(linkedId))
                    {
                        seen.Add(linkedId);
                        if (ItemStillExists(linkedId))
                        {
                            result.Add(linkedId);
                        }
                        else
                        {
                            LogLine("Drawing upload: view's referenced document had a stale link to deleted item " + linkedId + " -- clearing it, treating as unlinked.");
                            SetLinkedItemOn(refDoc, "", "", "");
                        }
                    }
                }
                View nextView = null;
                ResumeNext(() => nextView = (View)(object)v.GetNextView());
                view = nextView;
            }

            return result;
        }

        /// Every distinct document the drawing's views show, linked or not, by path (an unsaved one by
        /// identity). One log line per view.
        private List<ModelDoc2> FindReferencedDocsInDrawingViews(ModelDoc2 swDraw)
        {
            var result = new List<ModelDoc2>();
            var seen = new HashSet<string>();

            View view = null;
            ResumeNext(() => view = (View)(object)((DrawingDoc)swDraw).GetFirstView());
            var viewIndex = 0;
            ModelDoc2 refDoc = null; // VBA's Dim in the loop: kept from the view before if reading fails
            while (view != null)
            {
                var v = view;
                viewIndex++;
                var viewName = "";
                ResumeNext(() => viewName = v.Name);

                ResumeNext(() => refDoc = v.ReferencedDocument);
                if (refDoc == null)
                {
                    LogLine("Drawing upload: view #" + viewIndex + " (\"" + viewName + "\") -- ReferencedDocument is Nothing.");
                }
                else
                {
                    var refKey = refDoc.GetPathName() ?? "";
                    var refDisplayName = refKey;
                    if (refKey == "")
                    {
                        // ObjPtr: the same document is the same object here.
                        var same = result.FirstOrDefault(d => ReferenceEquals(d, refDoc));
                        refKey = "objptr:" + (same != null ? result.IndexOf(same) : result.Count);
                        var refTitleDiag = "";
                        var r = refDoc;
                        ResumeNext(() => refTitleDiag = r.GetTitle());
                        refDisplayName = "(unsaved: " + refTitleDiag + ")";
                    }
                    LogLine("Drawing upload: view #" + viewIndex + " (\"" + viewName + "\") -- referenced document \"" + refDisplayName + "\", linked item id = \"" + GetLinkedItemIdOn(refDoc) + "\".");
                    if (!seen.Contains(refKey))
                    {
                        seen.Add(refKey);
                        result.Add(refDoc);
                    }
                }

                View nextView = null;
                ResumeNext(() => nextView = (View)(object)v.GetNextView());
                view = nextView;
            }

            return result;
        }

        /// GET /items/{id}, or null on any failure (the caller falls back to the file name).
        private object FetchItemById(string itemId)
        {
            object result = null;
            ResumeNext(() => result = ApiGet("/items/" + itemId));
            return result;
        }

        /// Several linked items: the browser asks which one (and whether to send a PDF).
        private void AskBrowserWhichItemForDrawing(ModelDoc2 swModel, string filePath, List<string> candidateIds)
        {
            try
            {
                var ticket = NewGuid();

                var url = BuildBrowserDrawingUrl(ticket, candidateIds);
                OpenUrlInBrowser(url);

                var ticketData = WaitForTicket(ticket, "/drawing-tickets/", cancellableFromBrowser: true);
                if (ticketData == null)
                {
                    if (!gCancelledFromBrowser) MsgBoxFront(T("CancelledNothingSent"), vbInformation, T("AppTitle"));
                    LogLine("Drawing upload: browser disambiguation cancelled/timed out -- done.");
                    return;
                }

                var chosenItem = ApiGet("/items/" + JsonGetString(ticketData, "itemId", ""));
                var pdf = JsonValue(ticketData, "exportPdf");
                var exportPdfChoice = ticketData is Dictionary<string, object> td && td.ContainsKey("exportPdf") && CBool(pdf);

                UploadDrawingToItem(swModel, filePath, chosenItem, exportPdfChoice);
            }
            catch (Exception e)
            {
                var number = ErrNumber(e);
                LogLine("=== ERROR (" + number + "): " + e.Message + " ===");
                if (number == ERR_AUTH)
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

        /// One item found: the PDF asked here (No by default), then the upload.
        private void UploadDrawingToItemNatively(ModelDoc2 swModel, string filePath, object item)
        {
            var nativeExportPdf = MsgBoxFront(T("ExportPdfPrompt"), vbYesNo + vbQuestion + vbDefaultButton2, T("AppTitle")) == vbYes;
            UploadDrawingToItem(swModel, filePath, item, nativeExportPdf);
        }

        /// The drawing's title block comes from EasyPDM: only on a drawing that uses the EasyPDM sheet.
        private static bool IsEasyPdmDrawing(ModelDoc2 swModel)
        {
            try
            {
                var mgr = swModel.Extension.CustomPropertyManager[""];
                if (mgr.GetNames() is object[] names)
                {
                    foreach (var n in names)
                        if (Convert.ToString(n, System.Globalization.CultureInfo.InvariantCulture).ToLowerInvariant() == "pdm_sheet_format") return true;
                }
            }
            catch { /* On Error Resume Next */ }
            var easyPdm = false;
            Sheet sheet = null;
            ResumeNext(() => sheet = (Sheet)(object)((DrawingDoc)swModel).GetCurrentSheet());
            if (sheet != null)
                ResumeNext(() => { if ((sheet.GetTemplateName() ?? "").IndexOf("EasyPDM_", StringComparison.OrdinalIgnoreCase) >= 0) easyPdm = true; });
            return easyPdm;
        }

        /// JsonChild: obj(key) when it is an object or an array, else null.
        private static object JsonChild(object obj, string key)
        {
            var v = JsonValue(obj, key);
            return v is Dictionary<string, object> || v is object[] ? v : null;
        }

        private void SetDwgProp(CustomPropertyManager mgr, string name, string value)
        {
            var err = new VbaErr();
            err.Do(() => mgr.Add3(name, SW_CUSTOM_INFO_TEXT, value, SW_CUSTOM_PROPERTY_REPLACE));
            if (err.Number != 0) LogLine("Title block: property " + name + " failed: " + err.Description);
        }

        private static string LabelOf(object labels, string key, string english)
        {
            var v = JsonGetString(labels, key, "");
            if (v == "") v = english;
            return v.ToUpperInvariant();
        }

        // The processes and revisions tables, the parts list and the logo on the drawing's current sheet;
        // each table's feature is named ("EasyPDM processes", ...) so the next upload deletes and rebuilds it.

        private static string WrapForCell(string text, double widthMm, double sizeMm)
        {
            if (text.Trim(' ') == "") return "";
            var maxChars = (int)Math.Floor(widthMm / (sizeMm * 0.55));
            if (maxChars < 8) maxChars = 8;
            var words = text.Split(' ');
            string line = "", result = "";
            foreach (var word in words)
            {
                if (line == "")
                {
                    line = word;
                }
                else if (line.Length + 1 + word.Length > maxChars)
                {
                    if (result != "") result += "\n";
                    result += line;
                    line = word;
                }
                else
                {
                    line = line + " " + word;
                }
            }
            if (result != "") result += "\n";
            return result + line;
        }

        private static string AddLines(string cell, string more)
        {
            if (more == "") return cell;
            if (cell == "") return more;
            return cell + "\n" + more;
        }

        private bool NameFeature(Feature feat, string newName)
        {
            var err = new VbaErr();
            var named = false;
            if (feat == null) return false;
            err.Do(() => feat.Name = newName);
            err.Do(() => named = feat.Name == newName);
            err.Do(() => LogLine("Sheet objects: feature named \"" + feat.Name + "\"" + (named ? "" : " (wanted \"" + newName + "\")")));
            return named;
        }

        private int DeleteFeaturesNamed(ModelDoc2 swModel, string featName)
        {
            var err = new VbaErr();
            int deleted = 0, guard = 0;
            Feature feat = null;
            while (true)
            {
                feat = null;
                err.Do(() => feat = (Feature)(object)((DrawingDoc)swModel).FeatureByName(featName));
                if (feat == null) break;
                err.Do(() => swModel.ClearSelection2(true));
                bool? selected = null; // a failed condition goes on with the next statement, as in VBA
                err.Do(() => selected = feat.Select2(false, 0));
                if (selected == false) break;
                err.Do(() => swModel.EditDelete());
                deleted++;
                guard++;
                if (guard > 20) break;
            }
            err.Do(() => swModel.ClearSelection2(true));
            LogLine("Sheet objects: deleted " + deleted + " feature(s) named \"" + featName + "\"");
            return deleted;
        }

        private void DeleteEasyPdmSheetObjects(ModelDoc2 swModel)
        {
            DeleteFeaturesNamed(swModel, "EasyPDM processes");
            DeleteFeaturesNamed(swModel, "EasyPDM revisions");
            DeleteFeaturesNamed(swModel, "EasyPDM logo");
            // The parts list of an assembly drawing, with its continuation columns.
            DeleteFeaturesNamed(swModel, "EasyPDM parts list");
            for (var col = 2; col <= 6; col++)
                DeleteFeaturesNamed(swModel, "EasyPDM parts list " + col);
        }

        private TableAnnotation NewSheetTable(ModelDoc2 swModel, double x, double y, int anchorType, int rows, int cols, string title)
        {
            var err = new VbaErr();
            TableAnnotation t = null;
            err.Do(() => t = ((DrawingDoc)swModel).InsertTableAnnotation2(false, x, y, anchorType, "", rows, cols));
            if (t == null || err.Number != 0)
            {
                LogLine("Sheet tables: InsertTableAnnotation2 failed for " + title + " (" + err.Description + ")");
                return null;
            }
            err.Do(() => LogLine("Sheet tables: inserted " + title + ", " + t.RowCount + " rows x " + t.ColumnCount + " columns"));
            err.Do(() => t.Title = title);
            err.Do(() => t.TitleVisible = false);
            // The table's own feature gets the same name, which is how a rerun finds it.
            GeneralTableFeature gtf = null;
            err.Do(() => gtf = t.GeneralTableFeature);
            if (gtf == null)
            {
                LogLine("Sheet tables: no GeneralTableFeature for " + title + " (" + err.Description + ")");
                err.Clear();
            }
            else
            {
                err.Do(() => NameFeature(gtf.GetFeature(), title));
            }
            TextFormat tf = null;
            err.Do(() => tf = t.GetTextFormat());
            err.Do(() => tf.CharHeight = 0.0026);
            err.Do(() => t.SetTextFormat(false, tf));
            if (err.Number != 0) LogLine("Sheet tables: formatting " + title + " error " + err.Number + ": " + err.Description);
            err.Clear();
            return t;
        }

        private void SetCell(TableAnnotation t, int r, int c, string text, bool bold = false)
        {
            var err = new VbaErr();
            err.Do(() => t.Text[r, c] = text);
            if (bold)
            {
                TextFormat tf = null;
                err.Do(() => tf = t.GetTextFormat());
                err.Do(() => tf.Bold = true);
                err.Do(() => t.SetCellTextFormat(r, c, false, tf));
            }
            if (err.Number != 0)
            {
                LogLine("Sheet tables: cell " + r + "," + c + " error " + err.Number + ": " + err.Description);
                err.Clear();
            }
        }

        /// The sheet's scale (0.5 for 1:2): a picture's position and size are divided by it.
        private static double SheetScale(Sheet sheet)
        {
            var err = new VbaErr();
            double scale = 1;
            object props = null;
            err.Do(() => props = sheet.GetProperties2());
            if (props is Array p)
                err.Do(() =>
                {
                    double num = Convert.ToDouble(p.GetValue(2)), den = Convert.ToDouble(p.GetValue(3));
                    if (num > 0 && den > 0) scale = num / den;
                });
            return scale;
        }

        private string DownloadLogo()
        {
            try
            {
                var http = HttpSend("GET", GetBaseUrl() + "/settings/company/logo", cookie: AuthCookieHeader());
                LogLine("GET /settings/company/logo -> " + http.Status);
                if (http.Status != 200) return "";
                var ctype = (http.Headers["Content-Type"] ?? "").ToLowerInvariant();
                var ext = ctype.Contains("png") ? ".png" : ".jpg";
                var f = TempFolder() + "\\EasyPDM_logo" + ext;
                File.WriteAllBytes(f, http.Body);
                return f;
            }
            catch (Exception e)
            {
                LogLine("Logo: download failed (" + ErrNumber(e) + "): " + e.Message);
                return "";
            }
        }

        /// Lines in a table cell, at least one.
        private static int CellLines(string cell) => Math.Max(1, cell.Split('\n').Length);

        /// A row's height in metres, estimated from its lines at the tables' 2.6 mm lettering.
        private static double EstRowHeight(int lines) => lines * 0.0026 * 1.5 + 0.0025;

        /// A table's height in metres as SOLIDWORKS laid it out, or `estimate` when its rows cannot be read.
        private double TableHeight(TableAnnotation t, double estimate)
        {
            var err = new VbaErr();
            double total = 0;
            var rowCount = 0;
            err.Do(() => rowCount = t.RowCount);
            for (var r = 0; r <= rowCount - 1; r++)
            {
                double rh = 0;
                var row = r;
                err.Do(() => rh = t.GetRowHeight(row));
                if (err.Number != 0 || rh <= 0)
                {
                    err.Clear();
                    LogLine("Sheet tables: row heights not readable, estimated " + (estimate * 1000).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + " mm");
                    return estimate;
                }
                total += rh;
            }
            return total;
        }

        private static bool IsFirstSheet(ModelDoc2 swModel)
        {
            var err = new VbaErr();
            var first = true;
            object names = null;
            err.Do(() => names = ((DrawingDoc)swModel).GetSheetNames());
            if (names is Array a)
                err.Do(() => first = Convert.ToString(a.GetValue(a.GetLowerBound(0)), System.Globalization.CultureInfo.InvariantCulture)
                    == ((Sheet)(object)((DrawingDoc)swModel).GetCurrentSheet()).GetName());
            return first;
        }

        /// The parts list of an assembly drawing: number, drawing number (and its translations), maker /
        /// standard, order numbers, quantity; on the processes table, continued in columns to the left.
        private void BuildPartsList(ModelDoc2 swModel, object tb, double w, double h, double procTop, double firstTop)
        {
            var err = new VbaErr();
            var bom = JsonChild(tb, "bom") as object[];
            if (bom == null) return;
            var n = bom.Length;
            if (n == 0) return;
            if (!IsFirstSheet(swModel))
            {
                LogLine("Parts list: not the first sheet -- left off.");
                return;
            }

            var labels = JsonChild(tb, "labels");
            var cNo = new string[n + 1];
            var cName = new string[n + 1];
            var cQty = new string[n + 1];
            var cMaker = new string[n + 1];
            var cOrder = new string[n + 1];
            var est = new double[n + 1];
            for (var i = 1; i <= n; i++)
            {
                var ix = i;
                err.Do(() =>
                {
                    var row = bom[ix - 1];
                    cNo[ix] = JsonGetString(row, "position", ix.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    cQty[ix] = JsonGetString(row, "quantity", "");
                    var cell = WrapForCell(JsonGetString(row, "drawingNumber", JsonGetString(row, "name", "")), 63, 2.6);
                    if (JsonChild(row, "nameTranslations") is object[] trs)
                    {
                        foreach (var tr in trs)
                        {
                            if (JsonGetString(tr, "name", "") != "")
                                cell = AddLines(cell, WrapForCell(JsonGetString(tr, "languageCode", "") + ": " + JsonGetString(tr, "name", ""), 63, 2.6));
                        }
                    }
                    cName[ix] = cell;
                    // Manufacturer and standard, order numbers 1 and 2: each on a line of its own.
                    cMaker[ix] = AddLines(WrapForCell(JsonGetString(row, "manufacturer", ""), 33, 2.6), WrapForCell(JsonGetString(row, "standard", ""), 33, 2.6));
                    cOrder[ix] = AddLines(WrapForCell(JsonGetString(row, "orderNumber", ""), 27, 2.6), WrapForCell(JsonGetString(row, "orderNumber2", ""), 27, 2.6));
                    var lines = CellLines(cell);
                    if (CellLines(cMaker[ix]) > lines) lines = CellLines(cMaker[ix]);
                    if (CellLines(cOrder[ix]) > lines) lines = CellLines(cOrder[ix]);
                    est[ix] = EstRowHeight(lines);
                });
            }

            int first = 1, col = 0;
            while (first <= n)
            {
                var room = col == 0 ? firstTop - procTop - EstRowHeight(1) : (h - 0.015) - procTop - EstRowHeight(1);
                double used = 0;
                var last = first;
                while (last <= n)
                {
                    if (last > first && used + est[last] > room) break;
                    used += est[last];
                    last++;
                }
                last--;
                var m = last - first + 1;
                var title = "EasyPDM parts list";
                if (col > 0) title = title + " " + (col + 1);
                var t = NewSheetTable(swModel, w - 0.01 - col * 0.156, procTop, SW_TABLE_ANCHOR_BOTTOM_RIGHT, m + 1, 5, title);
                if (t == null) return;
                err.Do(() => t.SetColumnWidth(0, 0.01, 0));
                err.Do(() => t.SetColumnWidth(1, 0.066, 0));
                err.Do(() => t.SetColumnWidth(2, 0.036, 0));
                err.Do(() => t.SetColumnWidth(3, 0.03, 0));
                err.Do(() => t.SetColumnWidth(4, 0.014, 0));
                // Rows top to bottom: the column's last item down to its first, then the header.
                for (var j = 0; j <= m - 1; j++)
                {
                    var k = last - j;
                    SetCell(t, j, 0, cNo[k]);
                    SetCell(t, j, 1, cName[k]);
                    SetCell(t, j, 2, cMaker[k]);
                    SetCell(t, j, 3, cOrder[k]);
                    SetCell(t, j, 4, cQty[k]);
                }
                SetCell(t, m, 0, LabelOf(labels, "bomNo", "No."), true);
                SetCell(t, m, 1, LabelOf(labels, "bomDrawingNumber", "Drawing number"), true);
                SetCell(t, m, 2, LabelOf(labels, "bomManufacturer", "Manufacturer / Standard"), true);
                SetCell(t, m, 3, LabelOf(labels, "bomOrderNumber", "Order number"), true);
                SetCell(t, m, 4, LabelOf(labels, "bomQuantity", "Qty"), true);
                LogLine("Parts list: column " + (col + 1) + " with items " + first + ".." + last);
                first = last + 1;
                col++;
                if (col > 5)
                {
                    LogLine("Parts list: more than six columns -- the rest left off.");
                    break;
                }
            }
            if (err.Number != 0) LogLine("Parts list: error " + err.Number + ": " + err.Description);
        }

        /// Every balloon on the drawing set to the parts list number of the component it is attached to,
        /// through EditBalloonProperties2 on the selected balloon (SetBomBalloonText changes nothing). The
        /// balloons are edited after the walk over the notes: the edit may replace a note and break GetNext.
        private void NumberBalloons(ModelDoc2 swModel, object tb)
        {
            var err = new VbaErr();
            var bom = JsonChild(tb, "bom") as object[];
            if (bom == null) return;
            if (bom.Length == 0) return;
            var byItem = new Dictionary<string, string>();
            foreach (var row in bom)
                err.Do(() => byItem[JsonGetString(row, "itemId", "").ToLowerInvariant()] = JsonGetString(row, "position", ""));

            // The macro's Dims: one each for the whole procedure, a failed Set keeps the value before.
            object sheets = null;
            Note note = null;
            Annotation ann = null;
            object ents = null;
            Component2 comp = null, parent = null;
            string itemId = "", num = "", why = "";
            int done = 0, skipped = 0;
            var jobs = new List<(Note Note, Annotation Ann, string Num, string View)>();
            err.Do(() => sheets = ((DrawingDoc)swModel).GetViews());
            if (!(sheets is object[] sheetList)) return;
            foreach (var sheetViews in sheetList)
            {
                if (!(sheetViews is object[] views)) continue;
                // Element 0 is the sheet itself; its own notes are not attached to a model.
                for (var v = 1; v < views.Length; v++)
                {
                    var view = (View)views[v];
                    err.Do(() => note = (Note)(object)view.GetFirstNote());
                    while (note != null)
                    {
                        bool? isBalloon = null; // a failed condition goes on into the block, as in VBA
                        err.Do(() => isBalloon = note.IsBomBalloon());
                        if (isBalloon != false)
                        {
                            num = "";
                            why = "";
                            err.Do(() => ann = (Annotation)(object)note.GetAnnotation());
                            ents = null;
                            err.Do(() => ents = ann.GetAttachedEntities3());
                            if (!(ents is object[] entList))
                            {
                                why = "no attached entities";
                            }
                            else
                            {
                                for (var e = 0; e < entList.Length; e++)
                                {
                                    var entity = entList[e];
                                    comp = null;
                                    err.Do(() => comp = (Component2)(object)((Entity)entity).GetComponent());
                                    if (comp == null)
                                    {
                                        why = why + " entity " + e + ": no component (" + Microsoft.VisualBasic.Information.TypeName(entity) + ");";
                                    }
                                    else
                                    {
                                        while (true)
                                        {
                                            parent = null;
                                            err.Do(() => parent = comp.GetParent());
                                            if (parent == null) break;
                                            comp = parent;
                                        }
                                        err.Do(() => itemId = GetLinkedItemIdOn((ModelDoc2)(object)comp.GetModelDoc2()).ToLowerInvariant());
                                        if (byItem.ContainsKey(itemId))
                                            num = byItem[itemId];
                                        else
                                            err.Do(() => why = why + " component \"" + comp.Name2 + "\" item id \"" + itemId + "\" not on the list;");
                                    }
                                    if (num != "") break;
                                }
                            }
                            err.Clear();
                            if (num == "")
                            {
                                err.Do(() => LogLine("Balloon \"" + note.GetText() + "\" in view \"" + view.Name + "\": kept (" + why.Trim(' ') + ")"));
                                skipped++;
                            }
                            else
                            {
                                var jobNote = note;
                                var jobAnn = ann;
                                var jobNum = num;
                                err.Do(() => jobs.Add((jobNote, jobAnn, jobNum, view.Name)));
                            }
                        }
                        var current = note;
                        err.Do(() => note = (Note)(object)current.GetNext());
                    }
                }
            }

            foreach (var job in jobs)
            {
                note = job.Note;
                ann = job.Ann;
                num = job.Num;
                var was = "";
                err.Do(() => was = note.GetText());
                err.Clear();
                err.Do(() => swModel.ClearSelection2(true));
                object edited = null;
                var how = "";
                bool? selected = null; // a failed condition goes on into the Then part, as in VBA
                err.Do(() => selected = ann.Select3(false, null));
                if (selected != false)
                {
                    how = "Select3";
                }
                else
                {
                    // The same balloon by name, the way a recorded macro selects it.
                    err.Clear();
                    var byId = false;
                    err.Do(() => byId = swModel.Extension.SelectByID2(ann.GetName() + "@" + job.View, "NOTE", 0, 0, 0, false, 0, null, 0));
                    if (byId) how = "SelectByID2";
                }
                if (how != "")
                {
                    var text = num;
                    err.Do(() => edited = swModel.Extension.EditBalloonProperties2(note.GetBalloonStyle(), note.GetBalloonSize(),
                        SW_BALLOON_TEXT_CUSTOM, text, SW_BALLOON_TEXT_CUSTOM, "", 0, false, 0, "", 0));
                }
                if (how == "")
                {
                    err.Do(() => LogLine("Balloon \"" + was + "\" (" + ann.GetName() + ") in view \"" + job.View + "\": could not be selected (" + err.Description + ")"));
                    skipped++;
                }
                else if (edited == null)
                {
                    err.Do(() => LogLine("Balloon \"" + was + "\" in view \"" + job.View + "\": selected (" + how + ", " + ((SelectionMgr)(object)swModel.SelectionManager).GetSelectedObjectCount2(-1) + " selected) but EditBalloonProperties2 did not set " + num + " (" + err.Description + ")"));
                    skipped++;
                }
                else
                {
                    LogLine("Balloon \"" + was + "\" in view \"" + job.View + "\": -> " + num);
                    done++;
                }
                err.Clear();
            }
            err.Do(() => swModel.ClearSelection2(true));
            err.Do(() => swModel.GraphicsRedraw2());
            LogLine("Balloons: numbered from the parts list " + done + ", left as they were " + skipped);
        }

        private void BuildSheetTables(ModelDoc2 swModel, object tb)
        {
            var err = new VbaErr();
            var culture = System.Globalization.CultureInfo.CurrentCulture; // Format and CStr follow the locale
            Sheet sheet = null;
            double w = 0, h = 0;
            err.Do(() => sheet = (Sheet)(object)((DrawingDoc)swModel).GetCurrentSheet());
            err.Do(() => sheet.GetSize(ref w, ref h));
            var scl = SheetScale(sheet);
            LogLine("Sheet tables: sheet " + (w * 1000).ToString("0", culture) + " x " + (h * 1000).ToString("0", culture) + " mm, scale " + scl.ToString(culture));
            DeleteEasyPdmSheetObjects(swModel);

            var labels = JsonChild(tb, "labels");

            // --- processes: rows top to bottom are process N .. 1, then the header ---
            var n = 0;
            TableAnnotation t = null;
            double procTop = 0.054, procEst = 0, firstTop = h - 0.015, revEst = 0;
            var procs = JsonChild(tb, "processes") as object[];
            if (procs != null) n = procs.Length;
            if (n > 0)
            {
                // Anchor type 3 = bottom-left (swBOMConfigurationAnchor_BottomLeft).
                t = NewSheetTable(swModel, w - 0.19, 0.054, 3, n + 1, 3, "EasyPDM processes");
                if (t != null)
                {
                    procEst = EstRowHeight(1);
                    var pt = t;
                    err.Do(() => pt.SetColumnWidth(0, 0.01, 0));
                    err.Do(() => pt.SetColumnWidth(1, 0.06, 0));
                    err.Do(() => pt.SetColumnWidth(2, 0.11, 0));
                    for (var r = 0; r <= n - 1; r++)
                    {
                        var k = n - r;
                        var p = procs[k - 1];
                        var names = WrapForCell(JsonGetString(p, "name", ""), 57, 2.6);
                        var descs = WrapForCell(JsonGetString(p, "description", ""), 107, 2.6);
                        var line = "";
                        if (JsonChild(p, "translations") is object[] trs)
                        {
                            foreach (var tr in trs)
                            {
                                if (JsonGetString(tr, "name", "") != "")
                                {
                                    if (line != "") line = line + " \u00B7 ";
                                    line = line + JsonGetString(tr, "languageCode", "") + ": " + JsonGetString(tr, "name", "");
                                }
                                if (JsonGetString(tr, "description", "") != "")
                                    descs = AddLines(descs, WrapForCell(JsonGetString(tr, "languageCode", "") + ": " + JsonGetString(tr, "description", ""), 107, 2.6));
                            }
                        }
                        names = AddLines(names, WrapForCell(line, 57, 2.6));
                        if (CellLines(names) > CellLines(descs)) procEst += EstRowHeight(CellLines(names)); else procEst += EstRowHeight(CellLines(descs));
                        SetCell(t, r, 0, k.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        SetCell(t, r, 1, names);
                        SetCell(t, r, 2, descs);
                    }
                    SetCell(t, n, 0, LabelOf(labels, "processNo", "No."), true);
                    SetCell(t, n, 1, LabelOf(labels, "process", "Process"), true);
                    SetCell(t, n, 2, LabelOf(labels, "processDescription", "Description"), true);
                    procTop = 0.054 + TableHeight(t, procEst);
                }
            }

            // --- revisions: header on top, then B, C, ... ---
            var revs = JsonChild(tb, "revisions") as object[];
            n = 0;
            if (revs != null) n = revs.Length;
            if (n > 0)
            {
                // Anchor type 2 = top-right (swBOMConfigurationAnchor_TopRight).
                t = NewSheetTable(swModel, w - 0.01, h - 0.01, 2, n + 1, 4, "EasyPDM revisions");
                if (t != null)
                {
                    var rt = t;
                    err.Do(() => rt.SetColumnWidth(0, 0.012, 0));
                    err.Do(() => rt.SetColumnWidth(1, 0.022, 0));
                    err.Do(() => rt.SetColumnWidth(2, 0.1, 0));
                    err.Do(() => rt.SetColumnWidth(3, 0.026, 0));
                    SetCell(t, 0, 0, LabelOf(labels, "revisionLetter", "Rev."), true);
                    SetCell(t, 0, 1, LabelOf(labels, "revisionDate", "Date"), true);
                    SetCell(t, 0, 2, LabelOf(labels, "revisionDescription", "Change description"), true);
                    SetCell(t, 0, 3, LabelOf(labels, "revisionBy", "By"), true);
                    for (var r = 1; r <= n; r++)
                    {
                        var rv = revs[r - 1];
                        var at = JsonGetString(rv, "at", "");
                        SetCell(t, r, 0, JsonGetString(rv, "revisionLabel", ""));
                        SetCell(t, r, 1, at.Length > 10 ? at.Substring(0, 10) : at);
                        SetCell(t, r, 2, WrapForCell(JsonGetString(rv, "description", ""), 97, 2.6));
                        SetCell(t, r, 3, WrapForCell(JsonGetString(rv, "by", ""), 23, 2.6));
                        revEst += EstRowHeight(CellLines(WrapForCell(JsonGetString(rv, "description", ""), 97, 2.6)));
                    }
                    firstTop = h - 0.01 - TableHeight(t, revEst + EstRowHeight(1)) - 0.005;
                }
            }

            // --- parts list of an assembly, on the processes table ---
            BuildPartsList(swModel, tb, w, h, procTop, firstTop);

            // --- logo in the 17 mm square at the right end of the NAME row ---
            var company = JsonChild(tb, "company");
            var hasLogo = false;
            var hasLogoValue = JsonValue(company, "hasLogo");
            if (hasLogoValue != null) err.Do(() => hasLogo = CBool(hasLogoValue));
            if (hasLogo)
            {
                var logoFile = DownloadLogo();
                if (logoFile != "")
                {
                    SketchPicture pic = null;
                    err.Do(() => pic = swModel.SketchManager.InsertSketchPicture(logoFile));
                    if (pic == null)
                    {
                        LogLine("Logo: InsertSketchPicture failed (" + err.Description + ")");
                    }
                    else
                    {
                        err.Do(() => pic.SetSize(0.014 / scl, 0.014 / scl, true));
                        err.Do(() => pic.SetOrigin((w - 0.0255) / scl, 0.0275 / scl));
                        err.Do(() => NameFeature(pic.GetFeature(), "EasyPDM logo"));
                        LogLine("Logo: inserted from " + logoFile);
                    }
                    err.Do(() => File.Delete(logoFile));
                }
            }
            if (err.Number != 0) LogLine("Sheet tables: error " + err.Number + ": " + err.Description);
        }

        /// The EasyPDM sheet's title block from GET /items/{id}/title-block, as custom properties its notes
        /// show, then the balloons and the tables. Any other sheet is left alone; a failure is only logged.
        private void FillDrawingSheet(ModelDoc2 swModel, string itemId)
        {
            try
            {
                if (!IsEasyPdmDrawing(swModel))
                {
                    LogLine("Title block: not an EasyPDM sheet -- left as it is.");
                    return;
                }

                var tb = ApiGet("/items/" + itemId + "/title-block");
                if (tb == null) return;

                var mgr = swModel.Extension.CustomPropertyManager[""];
                var labels = JsonChild(tb, "labels");

                SetDwgProp(mgr, "pdm_label_drawn_by", LabelOf(labels, "drawnBy", "Drawn by"));
                SetDwgProp(mgr, "pdm_label_drawn_date", LabelOf(labels, "date", "Date"));
                SetDwgProp(mgr, "pdm_label_approved_by", LabelOf(labels, "approvedBy", "Approved by"));
                SetDwgProp(mgr, "pdm_label_approved_date", LabelOf(labels, "date", "Date"));
                SetDwgProp(mgr, "pdm_label_material", LabelOf(labels, "material", "Material"));
                SetDwgProp(mgr, "pdm_label_scale", LabelOf(labels, "scale", "Scale"));
                SetDwgProp(mgr, "pdm_label_sheet", LabelOf(labels, "sheet", "Sheet"));
                SetDwgProp(mgr, "pdm_label_mass", LabelOf(labels, "mass", "Mass"));
                SetDwgProp(mgr, "pdm_label_company", LabelOf(labels, "company", "Company"));
                SetDwgProp(mgr, "pdm_label_name", LabelOf(labels, "name", "Name"));
                SetDwgProp(mgr, "pdm_label_drawing_number", LabelOf(labels, "drawingNumber", "Drawing number"));
                SetDwgProp(mgr, "pdm_label_revision", LabelOf(labels, "revision", "Revision"));
                SetDwgProp(mgr, "pdm_label_format", LabelOf(labels, "format", "Format"));

                // DRAWN BY stays empty: the server writes it into the PDF when the revision goes for review.
                SetDwgProp(mgr, "pdm_drawn_by", "");
                SetDwgProp(mgr, "pdm_drawn_date", "");
                var who = JsonChild(tb, "approvedBy");
                SetDwgProp(mgr, "pdm_approved_by", JsonGetString(who, "name", ""));
                var at = JsonGetString(who, "at", "");
                SetDwgProp(mgr, "pdm_approved_date", at.Length > 10 ? at.Substring(0, 10) : at);

                SetDwgProp(mgr, "pdm_material", JsonGetString(tb, "material", ""));
                var mass = JsonGetString(tb, "mass", "");
                if (mass != "") mass = mass + " kg";
                SetDwgProp(mgr, "pdm_mass", mass);
                var company = JsonChild(tb, "company");
                SetDwgProp(mgr, "pdm_company", JsonGetString(company, "name", ""));
                SetDwgProp(mgr, "pdm_name", JsonGetString(tb, "name", ""));
                SetDwgProp(mgr, "pdm_drawing_number", JsonGetString(tb, "drawingNumber", ""));
                SetDwgProp(mgr, "pdm_revision", JsonGetString(tb, "revisionLabel", ""));

                // "EN: Cube - DE: Wuerfel" joined with a middle dot.
                var joined = "";
                if (JsonChild(tb, "nameTranslations") is object[] translations)
                {
                    foreach (var tr in translations)
                    {
                        if (joined != "") joined = joined + " \u00B7 ";
                        joined = joined + JsonGetString(tr, "languageCode", "") + ": " + JsonGetString(tr, "name", "");
                    }
                }
                SetDwgProp(mgr, "pdm_name_translations", joined);

                // Balloons before the tables and the logo: after InsertSketchPicture a view's annotations may
                // not be selectable, and the balloons are edited through the selection.
                NumberBalloons(swModel, tb);
                BuildSheetTables(swModel, tb);
                swModel.ForceRebuild3(false);
                LogLine("Title block: filled from EasyPDM for item " + itemId + ".");
            }
            catch (Exception e)
            {
                LogLine("Title block: could not fill it (" + ErrNumber(e) + "): " + e.Message);
            }
        }

        /// The tail of every drawing path: the item must be a part or an assembly; the drawing sent with
        /// role "drawing", then its PDF if asked.
        private void UploadDrawingToItem(ModelDoc2 swModel, string filePath, object item, bool exportPdf)
        {
            var itemNumber = JsonGetLong(item, "itemNumber", 0);

            var itemType = JsonGetString(item, "itemType", "");
            if (itemType != "part" && itemType != "assembly")
            {
                MsgBoxFront(T("Dwg_NotPartOrAssembly"), vbExclamation, T("AppTitle"));
                LogLine("Drawing upload: item #" + itemNumber + " is a '" + itemType + "', not part/assembly -- done.");
                return;
            }

            var itemId = JsonGetString(item, "id", "");
            var name = JsonGetString(item, "fileName", "");
            var revision = JsonGetLong(item, "revisionNumber", 1);

            LogLine("Drawing upload: matched item #" + itemNumber + " (" + name + "), uploading as role=drawing.");

            // The title block first, so the saved .SLDDRW and its PDF carry it.
            FillDrawingSheet(swModel, itemId);

            try
            {
                // The remembered folder, else the drawing's own, else ask.
                var dwgFolder = GetDownloadFolder();
                if (dwgFolder == "" && filePath.LastIndexOf('\\') >= 0) dwgFolder = filePath.Substring(0, filePath.LastIndexOf('\\'));
                if (!IsAbsoluteFolder(dwgFolder + "\\")) dwgFolder = AskTargetFolder(T("PromptTargetFolder"), T("TitleTargetFolder"));
                if (dwgFolder == "")
                {
                    LogLine("Drawing upload: no target folder -- done.");
                    return;
                }
                var uploadOk = RenameAndUpload(swModel, filePath, itemId, itemNumber, name, revision, dwgFolder, "drawing");
                if (uploadOk && exportPdf)
                {
                    UploadPdfAttachment(swModel, itemId, itemNumber, name, revision);
                }
                MsgBoxFront(T("Dwg_UploadedPrefix") + itemNumber + T("Dwg_UploadedSuffix"), vbInformation, T("AppTitle"));
            }
            catch (Exception e)
            {
                var number = ErrNumber(e);
                LogLine("=== ERROR (" + number + "): " + e.Message + " ===");
                if (number == ERR_AUTH)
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

        /// The layout of an EasyPDM sheet (A3/A2/A1), for the server to stamp the PDF on release; "" otherwise.
        private static string EasyPdmSheetLayout(ModelDoc2 swModel)
        {
            var layout = "";
            try
            {
                if (!IsEasyPdmDrawing(swModel)) return "";
                var sheet = (Sheet)(object)((DrawingDoc)swModel).GetCurrentSheet();
                if (sheet == null) return "";
                double w = 0, h = 0;
                sheet.GetSize(ref w, ref h);
                w *= 1000;
                h *= 1000;
                if (Math.Abs(w - 420) <= 3 && Math.Abs(h - 297) <= 3) layout = "easypdm-A3";
                if (Math.Abs(w - 594) <= 3 && Math.Abs(h - 420) <= 3) layout = "easypdm-A2";
                if (Math.Abs(w - 841) <= 3 && Math.Abs(h - 594) <= 3) layout = "easypdm-A1";
            }
            catch { /* On Error Resume Next */ }
            return layout;
        }

        /// The drawing as PDF, role "pdf": only from a drawing (a model's PDF is a picture, not a drawing).
        private void UploadPdfAttachment(ModelDoc2 swModel, string itemId, int itemNumber, string name, int revision)
        {
            if (swModel.GetType() != SW_DOC_DRAWING)
            {
                LogLine("PDF skipped for item " + itemId + ": a PDF is exported only from a drawing.");
                return;
            }

            var tempPath = TempFolder() + "\\EasyPDM_pdf_" + TempStamp() + ".pdf";

            int saveErrors = 0, saveWarnings = 0;
            var saveOk = false;
            ResumeNext(() => saveOk = swModel.Extension.SaveAs(tempPath, 0, SW_SAVE_AS_SILENT, null, ref saveErrors, ref saveWarnings));
            if (!saveOk || !DirFinds(tempPath))
            {
                LogLine("PDF export failed for item " + itemId + " (SaveAs errors=" + saveErrors + ", warnings=" + saveWarnings + ").");
                return;
            }

            var pdfDisplayName = "";
            ResumeNext(() => pdfDisplayName = RecordNameFor(itemId, itemNumber, name) + "." + RevisionLabel(revision) + ".pdf");

            // On an EasyPDM sheet the PDF carries its layout: the server stamps it on release.
            var layout = "";
            ResumeNext(() => layout = EasyPdmSheetLayout(swModel));
            if (layout != "")
                ResumeNext(() => ApiUploadFile("/items/" + itemId + "/attachments", tempPath, pdfDisplayName, "role", "pdf", "sheetLayout", layout));
            else
                ResumeNext(() => ApiUploadFile("/items/" + itemId + "/attachments", tempPath, pdfDisplayName, "role", "pdf"));
            LogLine("Uploaded PDF attachment for item " + itemId + " as \"" + pdfDisplayName + "\" (from " + tempPath + ", sheet layout \"" + layout + "\").");

            ResumeNext(() => File.Delete(tempPath));
        }

        // --- Entry point ---------------------------------------------------------------------------

        public void main()
        {
            LogLine("=== EasyPDM macro started (revision " + MACRO_REVISION + ") ===");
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

            string filePath = "", itemTypeGuess = "", defaultName = "";
            if (!GetActiveDocInfo(ref filePath, ref itemTypeGuess, ref defaultName))
            {
                MsgBoxFront(T("NoActiveSavedDocument"), vbExclamation, T("AppTitle"));
                LogLine("No active/saved document -- done.");
                return;
            }
            LogLine("Active document: \"" + filePath + "\", detected type: " + itemTypeGuess);

            var active = (ModelDoc2)(object)swApp.ActiveDoc;
            if (active.GetType() == SW_DOC_DRAWING)
            {
                UploadDrawingForActiveDoc(active, filePath);
                ProgressFinish();
                return;
            }

            var uploadResult = UploadPartOrAssemblyDoc(active, filePath, itemTypeGuess, defaultName);

            // The top document goes last, after the whole tree, and only when it really went.
            if (uploadResult != null) ProgressMark(TOP_DOCUMENT_PROGRESS_KEY, "done");
            ProgressFinish();
        }

        /// The whole upload of a part or an assembly: target folder, the assembly's components, the linked
        /// item or a new one from the browser, the structure under it. The result (itemId, itemNumber, name,
        /// revision, revisionLabel), or null when cancelled or failed (already said why).
        private Dictionary<string, object> UploadPartOrAssemblyDoc(ModelDoc2 swModel, string filePath, string itemTypeGuess, string defaultName)
        {
            var targetFolder = FolderToUse(T("PromptTargetFolder"), T("TitleTargetFolder"));
            if (targetFolder == "")
            {
                LogLine("Target folder prompt cancelled -- done.");
                return null;
            }
            EnsureDirectory(targetFolder);
            SetDownloadFolder(targetFolder);

            try
            {
                // Step 1: the assembly's components, leaves first, before the document itself.
                var edgesForTop = new List<(string ChildId, int Qty, bool Created)>();
                var lockedComponents = new List<string>();
                gTopPresetItemId = "";
                gTopPresetStep = false;
                gTopPresetPdf = false;
                gLockedShown = false;
                gProgressStarted = false;
                gMeshRefused = false;
                gStlRefused = false;
                if (itemTypeGuess == "assembly")
                {
                    if (ProcessAssemblyTree(swModel, edgesForTop, targetFolder, lockedComponents))
                    {
                        LogLine("Cancelled during assembly tree processing -- done.");
                        return null;
                    }
                }

                // A single part (or an assembly without components) has no progress list yet: one entry.
                if (!gProgressStarted)
                    ProgressStart("upload", new List<string> { TOP_DOCUMENT_PROGRESS_KEY }, new List<string> { ProgressLabelFor(filePath) });
                ProgressMark(TOP_DOCUMENT_PROGRESS_KEY, "active");

                var linkedItemId = GetLinkedItemIdOn(swModel);

                if (linkedItemId != "")
                {
                    if (!ItemStillExists(linkedItemId))
                    {
                        LogLine("Linked PDM item " + linkedItemId + " no longer exists on the server (deleted?) -- clearing the stale local link, treating this document as not yet linked.");
                        SetLinkedItemOn(swModel, "", "", "");
                        MsgBoxFront(T("StaleLinkCleared"), vbInformation, T("AppTitle"));
                        linkedItemId = "";
                    }
                }

                Dictionary<string, object> resultInfo = null;

                if (linkedItemId != "")
                {
                    // Already linked: asked here, natively, with the linked item's own number and name.
                    object linkedItemInfo = null;
                    try { linkedItemInfo = ApiGet("/items/" + linkedItemId); }
                    catch { /* On Error Resume Next */ }

                    string confirmText;
                    if (linkedItemInfo != null)
                        confirmText = T("AlreadyLinkedConfirmPrefix") + JsonGetLong(linkedItemInfo, "itemNumber", 0) +
                                      " (" + JsonGetString(linkedItemInfo, "fileName", "") + ")" + T("AlreadyLinkedConfirmSuffix");
                    else
                        confirmText = T("AlreadyLinkedConfirm");

                    int confirmUpdate;
                    var usePreset = gTopPresetItemId != "" && gTopPresetItemId == linkedItemId;
                    if (usePreset)
                        confirmUpdate = vbYes;
                    else
                        confirmUpdate = MsgBoxFront(confirmText, vbYesNo + vbQuestion, T("AppTitle"));
                    if (confirmUpdate != vbYes) return null;

                    resultInfo = PushToExistingItem(swModel, linkedItemId, filePath, targetFolder);
                    // The export questions only after PushToExistingItem's own status and revision gate.
                    if (resultInfo != null)
                    {
                        bool nativeExportStep;
                        if (usePreset)
                            nativeExportStep = gTopPresetStep;
                        else
                            nativeExportStep = MsgBoxFront(T("ExportStepPrompt"), vbYesNo + vbQuestion + vbDefaultButton1, T("AppTitle")) == vbYes;
                        // No PDF question for a part or assembly: the PDF slot holds the drawing.
                        var nativeExportPdf = false;

                        if (nativeExportStep) UploadStepAttachment(swModel, linkedItemId, JsonGetLong(resultInfo, "itemNumber", 0), JsonGetString(resultInfo, "name", ""), JsonGetLong(resultInfo, "revision", 1));
                        if (nativeExportPdf) UploadPdfAttachment(swModel, linkedItemId, JsonGetLong(resultInfo, "itemNumber", 0), JsonGetString(resultInfo, "name", ""), JsonGetLong(resultInfo, "revision", 1));
                    }
                }
                else
                {
                    // Not linked yet: new item, duplicate or attach to existing is decided in the browser.
                    var ticket = NewGuid();
                    // After an assembly's components the tab of this run is open and takes the form too.
                    if (!PublishCadRequest(ticket, defaultName, ItemTypeOf(swModel), MaterialNameOf(swModel), DocumentSizeOf(swModel)))
                        OpenUrlInBrowser(BuildBrowserCreateUrl(ticket, defaultName, MaterialNameOf(swModel), DocumentSizeOf(swModel), ItemTypeOf(swModel)));

                    var ticketData = WaitForTicket(ticket, cancellableFromBrowser: true);
                    if (ticketData == null)
                    {
                        if (!gCancelledFromBrowser) MsgBoxFront(T("CancelledNothingSent"), vbInformation, T("AppTitle"));
                        LogLine("=== Finished: browser ticket cancelled/timed out ===");
                        return null;
                    }

                    var exportStep = true;
                    var stepValue = JsonValue(ticketData, "exportStep");
                    if (stepValue != null) exportStep = CBool(stepValue);

                    var exportPdf = false;
                    var pdfValue = JsonValue(ticketData, "exportPdf");
                    if (pdfValue != null) exportPdf = CBool(pdfValue);

                    var ticketItemId = JsonGetString(ticketData, "itemId", "");

                    var isExisting = JsonValue(ticketData, "existing") is bool existing && existing;

                    if (isExisting)
                    {
                        resultInfo = PushToExistingItem(swModel, ticketItemId, filePath, targetFolder);
                        if (resultInfo == null)
                        {
                            MsgBoxFront(T("CancelledNothingSent"), vbInformation, T("AppTitle"));
                            LogLine("=== Finished: existing item declined a new revision ===");
                            return null;
                        }
                        linkedItemId = ticketItemId;
                        if (exportStep) UploadStepAttachment(swModel, ticketItemId, JsonGetLong(resultInfo, "itemNumber", 0), JsonGetString(resultInfo, "name", ""), JsonGetLong(resultInfo, "revision", 1));
                        if (exportPdf) UploadPdfAttachment(swModel, ticketItemId, JsonGetLong(resultInfo, "itemNumber", 0), JsonGetString(resultInfo, "name", ""), JsonGetLong(resultInfo, "revision", 1));
                    }
                    else
                    {
                        // New item: the browser has already made it with this ticket; only the file is left.
                        var ticketItemNumber = JsonGetLong(ticketData, "itemNumber", 0);
                        var ticketName = JsonGetString(ticketData, "name", defaultName);

                        RenameAndUpload(swModel, filePath, ticketItemId, ticketItemNumber, ticketName, 1, targetFolder);
                        linkedItemId = ticketItemId;
                        resultInfo = new Dictionary<string, object>
                        {
                            ["itemId"] = ticketItemId,
                            ["itemNumber"] = ticketItemNumber,
                            ["name"] = ticketName,
                            ["revision"] = 1,
                            ["revisionLabel"] = "A",
                        };
                        if (exportStep) UploadStepAttachment(swModel, ticketItemId, ticketItemNumber, ticketName, 1);
                        if (exportPdf) UploadPdfAttachment(swModel, ticketItemId, ticketItemNumber, ticketName, 1);
                    }
                }

                // Step 3: the components from step 1 under this item, now that it has an id.
                if (resultInfo != null)
                {
                    var localTopChildIds = new HashSet<string>(edgesForTop.Select(e => e.ChildId));
                    SyncStaleChildren(linkedItemId, localTopChildIds);

                    foreach (var edge in edgesForTop)
                    {
                        var topRelErr = "";
                        try { ApiPostJson("/items/" + linkedItemId + "/children", "{\"childId\":" + JsonStr(edge.ChildId) + ",\"quantity\":" + edge.Qty + "}"); }
                        catch (Exception e) { topRelErr = e.Message; }
                        if (topRelErr != "")
                        {
                            MsgBoxFront(T("FailedToAttachSubComponent") + topRelErr, vbExclamation, T("AppTitle"));
                        }
                        else if (edge.Created)
                        {
                            // Made only as a side effect of this upload: now under its parent, hidden from the root.
                            try { ApiPatchJson("/items/" + edge.ChildId + "/visibility", "{\"showInTree\":false}"); }
                            catch { /* On Error Resume Next */ }
                        }
                    }
                }

                if (resultInfo != null)
                {
                    SetLinkedItemOn(swModel, linkedItemId, JsonGetLong(resultInfo, "itemNumber", 0).ToString(), JsonGetString(resultInfo, "name", ""));
                    LogLine("=== Finished successfully: item #" + JsonGetLong(resultInfo, "itemNumber", 0) +
                            ", revision " + JsonGetString(resultInfo, "revisionLabel", "A") + " ===");

                    // No "sent item X" window (the server's report is in the browser), except for linked
                    // components in review or released: their local changes were not sent.
                    if (lockedComponents.Count > 0 && !gLockedShown)
                    {
                        var lockedTail = "";
                        foreach (var lockedLine in lockedComponents) lockedTail += "- " + lockedLine + "\r\n";
                        MsgBoxFront(T("LockedComponentsTailPrefix") + lockedComponents.Count +
                                    T("LockedComponentsTailSuffix") + "\r\n" + lockedTail + "\r\n" +
                                    T("RunLogPrefix") + LogFilePath(), vbExclamation, T("AppTitle"));
                    }
                }
                else
                {
                    LogLine("=== Finished without uploading (cancelled or no new revision) ===");
                }
                return resultInfo;
            }
            catch (Exception e)
            {
                var number = ErrNumber(e);
                LogLine("=== ERROR (" + number + "): " + e.Message + " ===");
                if (number == ERR_AUTH)
                {
                    MsgBoxFront(T("SessionExpiredPrompt") + "\r\n\r\n" + T("RunLogPrefix") + LogFilePath(), vbExclamation, T("AppTitle"));
                    SetSessionToken("");
                }
                else
                {
                    MsgBoxFront(T("ErrorPrefix") + e.Message + "\r\n\r\n" + T("RunLogPrefix") + LogFilePath(), vbCritical, T("AppTitle"));
                }
                return null;
            }
        }
    }
}
