// The C# port of EasyPDMUpload.bas, procedure by procedure; the code both macros share is in Macro.cs.
//
// Ported in parts, in the order of main's own path. Done: what the add-in's Log in/out button runs
// (LoginInBrowser, Logout); part 1, main with a part or an assembly that is not linked yet: the
// browser's new item, the file saved under the PDM name and sent (RenameAndUpload), the progress list;
// part 2, the STEP, the model picture and the 3D view sent with it; part 3, an item that is already
// there (PushToExistingItem: in work, released with a new revision, under review).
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
#pragma warning disable CS0414 // reset by UploadPartOrAssemblyDoc as in the macro; read by part 4, not ported yet
        private bool gTopPresetPdf;
#pragma warning restore CS0414

        private static readonly Random Rnd = new Random();

        /// The browser sign-in the add-in's Log in/out button runs.
        public void LoginInBrowser()
        {
            if (BrowserLogin() == -1) MsgBoxFront(T("BrowserLoginOldServer"), vbExclamation, T("AppTitle"));
        }

        // --- Parts still to come -----------------------------------------------------------------

        private static Exception NotPortedYet(string procedure) =>
            new NotSupportedException(procedure + " is not ported to C# yet: Upload needs the macros (Tools > EasyPDM > Use macros).");

        // Part 4.
        private bool ProcessAssemblyTree(ModelDoc2 topModel, List<(string ChildId, int Qty, bool Created)> edgesForTop, string targetFolder, List<string> lockedComponents) => throw NotPortedYet("ProcessAssemblyTree");
        // Part 5.
        private void UploadDrawingForActiveDoc(ModelDoc2 swModel, string filePath) => throw NotPortedYet("UploadDrawingForActiveDoc");
        private void UploadPdfAttachment(ModelDoc2 swModel, string itemId, int itemNumber, string name, int revision) => throw NotPortedYet("UploadPdfAttachment");

        // --- Helpers for what VBA does by itself -------------------------------------------------

        private static IEnumerable<object> Items(object array) => array as object[] ?? Enumerable.Empty<object>();

        /// Err.Number of an error the macro would have caught.
        private static int ErrNumber(Exception e) => e is MacroError m ? m.Number : e.HResult;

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
