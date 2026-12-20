// The C# port of the code both EasyPDM macros share (EasyPDMUpload.bas and EasyPDMDownload.bas each keep
// their own copy of it). Every method carries the name of the VBA function it ports and does what that
// function does, in the same order, with the same texts, log lines and server requests: a change upstream
// makes to a macro then has an obvious place here. Where the two copies differ, the parameters a module
// passes reproduce its own copy (WaitForTicket, ProgressStart).
//
// Errors: the macros' Err.Raise ERR_AUTH / ERR_API is a MacroError with the same number and description.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using SolidWorks.Interop.sldworks;
using static EasyPDM.SolidWorksAddin.Port.VbaDialogs;

namespace EasyPDM.SolidWorksAddin.Port
{
    /// Err.Raise in the macros: Number is ERR_AUTH or ERR_API, Message the description shown.
    internal sealed class MacroError : Exception
    {
        public readonly int Number;
        public MacroError(int number, string description) : base(description) { Number = number; }
    }

    internal abstract class Macro
    {
        protected const string APP_SETTINGS_NAME = "EasyPDM";
        protected const string SETTINGS_SECTION = "Connection";
        protected const string DEFAULT_BASE_URL = "http://localhost:5000/api";
        protected const string SESSION_COOKIE_NAME = "pdm_session";
        private const int vbObjectError = unchecked((int)0x80040000);
        public const int ERR_AUTH = vbObjectError + 1001;
        public const int ERR_API = vbObjectError + 1002;
        protected const int VK_ESCAPE = 0x1B;

        protected readonly ISldWorks swApp;
        protected Macro(ISldWorks sw) { swApp = sw; }

        /// MACRO_CLIENT_NAME: how the module names itself to the server ("SolidWorks Upload").
        protected abstract string MacroClientName { get; }

        /// The C# log beside the macro's own (%TEMP%), in the same format.
        protected abstract string LogFileName { get; }

        protected abstract Dictionary<string, string> TextsEn { get; }
        protected abstract Dictionary<string, string> TextsPl { get; }
        protected abstract Dictionary<string, string> TextsDe { get; }
        protected abstract Dictionary<string, string> TextsUk { get; }

        // --- Language and texts (DetectLanguage, GetLang, T) --------------------------------------

        private string g_Lang = "";

        private string DetectLanguage()
        {
            var swLanguage = "";
            try
            {
                if (swApp != null)
                {
                    if (swApp.GetUserPreferenceToggle(83)) return "en"; // swUseEnglishLanguage
                    swLanguage = (swApp.GetCurrentLanguage() ?? "").ToLowerInvariant();
                }
            }
            catch { /* On Error Resume Next */ }
            switch (swLanguage)
            {
                case "polish": return "pl";
                case "german": return "de";
                case "": break;
                default: return "en";
            }
            try
            {
                switch (GetUserDefaultUILanguage() & 0x3FF)
                {
                    case 0x15: return "pl";
                    case 0x07: return "de";
                    default: return "en";
                }
            }
            catch { return "en"; }
        }

        protected string GetLang()
        {
            if (g_Lang == "") g_Lang = Languages.Of(DetectLanguage()); // the add-in's choice: the macro has no Ukrainian
            return g_Lang;
        }

        /// T(key): the module's text in the macro's language; "" when the table has no such key.
        protected string T(string key)
        {
            Dictionary<string, string> table;
            switch (GetLang())
            {
                case "pl": table = TextsPl; break;
                case "de": table = TextsDe; break;
                case "uk": return TextsUk.TryGetValue(key, out var uk) ? uk : TextsEn.TryGetValue(key, out var en) ? en : "";
                default: table = TextsEn; break;
            }
            return table.TryGetValue(key, out var text) ? text : "";
        }

        /// InputBox with its Cancel button in Ukrainian too; in the macros' languages it stays VBA's "Cancel".
        protected string InputBox(string prompt, string title, string defaultText = "") =>
            VbaDialogs.InputBox(prompt, title, defaultText, GetLang() == "uk" ? "Скасувати" : "Cancel");

        // --- Log (LogFilePath, LogLine) ------------------------------------------------------------

        protected string LogFilePath() => Path.Combine(Path.GetTempPath(), LogFileName);

        protected void LogLine(string message)
        {
            try
            {
                File.AppendAllText(LogFilePath(), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  " + message + "\r\n", new UTF8Encoding(false));
            }
            catch { /* On Error Resume Next: a log never stops the command */ }
        }

        // --- Settings (GetSetting / SaveSetting under HKCU\Software\VB and VBA Program Settings) -----

        protected static string GetSetting(string app, string section, string key, string defaultValue)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\VB and VBA Program Settings\" + app + "\\" + section))
                    return k?.GetValue(key) is string s ? s : defaultValue;
            }
            catch { return defaultValue; }
        }

        protected static void SaveSetting(string app, string section, string key, string value)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\VB and VBA Program Settings\" + app + "\\" + section))
                k.SetValue(key, value ?? "", RegistryValueKind.String);
        }

        protected string GetBaseUrl()
        {
            var url = GetSetting(APP_SETTINGS_NAME, SETTINGS_SECTION, "ApiBaseUrl", DEFAULT_BASE_URL);
            if (url.EndsWith("/", StringComparison.Ordinal)) url = url.Substring(0, url.Length - 1);
            return url;
        }

        protected void SetBaseUrl(string url)
        {
            if (url.EndsWith("/", StringComparison.Ordinal)) url = url.Substring(0, url.Length - 1);
            SaveSetting(APP_SETTINGS_NAME, SETTINGS_SECTION, "ApiBaseUrl", url);
        }

        protected string GetSessionToken() => GetSetting(APP_SETTINGS_NAME, SETTINGS_SECTION, "SessionToken", "");
        protected void SetSessionToken(string token) => SaveSetting(APP_SETTINGS_NAME, SETTINGS_SECTION, "SessionToken", token);
        protected string GetSavedDisplayName() => GetSetting(APP_SETTINGS_NAME, SETTINGS_SECTION, "DisplayName", "");
        protected void SetSavedDisplayName(string displayName) => SaveSetting(APP_SETTINGS_NAME, SETTINGS_SECTION, "DisplayName", displayName);

        // --- Folders (GetDownloadFolder, FolderToUse, IsAbsoluteFolder, AskTargetFolder, ...) --------

        protected string GetDownloadFolder()
        {
            var folder = GetSetting(APP_SETTINGS_NAME, SETTINGS_SECTION, "DownloadFolder", "");
            return IsAbsoluteFolder(folder + "\\") ? folder : "";
        }

        protected string FolderToUse(string prompt, string title)
        {
            var folder = GetDownloadFolder();
            if (folder == "") folder = AskTargetFolder(prompt, title);
            return folder;
        }

        protected static bool IsAbsoluteFolder(string path)
        {
            if (path.Length >= 3 && path.Substring(1, 2) == ":\\" && char.ToUpperInvariant(path[0]) >= 'A' && char.ToUpperInvariant(path[0]) <= 'Z')
                return true;
            return path.StartsWith("\\\\", StringComparison.Ordinal) && path.Length > 2;
        }

        protected string AskTargetFolder(string prompt, string title)
        {
            var answer = GetDownloadFolder();
            while (true)
            {
                answer = InputBox(prompt, title, answer).Trim(' ');
                if (answer == "") return "";
                if (IsAbsoluteFolder(answer)) break;
                MsgBoxFront(T("FolderNotAbsolute"), vbExclamation, T("AppTitle"));
            }
            if (answer.EndsWith("\\", StringComparison.Ordinal)) answer = answer.Substring(0, answer.Length - 1);
            return answer;
        }

        protected void SetDownloadFolder(string folder) => SaveSetting(APP_SETTINGS_NAME, SETTINGS_SECTION, "DownloadFolder", folder);

        protected static void EnsureDirectory(string path)
        {
            if (path == "" || Directory.Exists(path)) return;
            var trimmed = path.EndsWith("\\", StringComparison.Ordinal) ? path.Substring(0, path.Length - 1) : path;
            var sep = trimmed.LastIndexOf('\\');
            if (sep > 0)
            {
                var parent = trimmed.Substring(0, sep);
                if (parent.Length > 2 && !parent.EndsWith(":", StringComparison.Ordinal)) EnsureDirectory(parent);
            }
            try { Directory.CreateDirectory(trimmed); } catch { /* On Error Resume Next: MkDir */ }
        }

        // --- JSON (JsonParse, JsonGetString, JsonGetLong, JsonStringEscape, JsonStr) ---------------
        // Parsed objects are Dictionary<string, object> and arrays object[]. The getters convert as the
        // macros' own parser and VBA do: true is "True" as a string and -1 as a Long, numbers are Doubles.

        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        protected static object JsonParse(string jsonText) => Json.DeserializeObject(jsonText);

        protected static string JsonGetString(object obj, string key, string defaultValue = "")
        {
            if (!(obj is Dictionary<string, object> d) || !d.TryGetValue(key, out var v) || v == null) return defaultValue;
            switch (v)
            {
                case string s: return s;
                case bool b: return b ? "True" : "False";                                         // CStr(True)
                case Dictionary<string, object> _:
                case object[] _: throw new InvalidCastException("Type mismatch: " + key);       // CStr(object)
                default: return Convert.ToDouble(v, CultureInfo.InvariantCulture).ToString(CultureInfo.CurrentCulture); // CStr(Double)
            }
        }

        protected static int JsonGetLong(object obj, string key, int defaultValue = 0)
        {
            if (!(obj is Dictionary<string, object> d) || !d.TryGetValue(key, out var v) || v == null) return defaultValue;
            switch (v)
            {
                case bool b: return b ? -1 : 0;                                                    // CLng(True)
                case string s: return checked((int)Math.Round(double.Parse(s, CultureInfo.CurrentCulture), MidpointRounding.ToEven));
                case Dictionary<string, object> _:
                case object[] _: throw new InvalidCastException("Type mismatch: " + key);
                default: return checked((int)Math.Round(Convert.ToDouble(v, CultureInfo.InvariantCulture), MidpointRounding.ToEven)); // CLng(Double)
            }
        }

        protected static string JsonStringEscape(string s) =>
            s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r\n", "\\n").Replace("\r", "\\n").Replace("\n", "\\n").Replace("\t", "\\t");

        protected static string JsonStr(string s) => "\"" + JsonStringEscape(s) + "\"";

        // --- HTTP (NewHttpRequest, AuthCookieHeader, RaiseForStatus, ApiGet, ApiPostJson, ...) -------
        // MSXML2.ServerXMLHTTP.6.0 in the macros: WinHTTP, no system proxy, redirects followed, timeouts of
        // 60 s to connect and 10 minutes to send and receive; a status is an answer, not an error.

        protected sealed class HttpAnswer
        {
            public int Status;
            public string Text = "";
            public byte[] Body = new byte[0];
            public WebHeaderCollection Headers = new WebHeaderCollection();
        }

        static Macro()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        /// One request as the macros' http.Open / setRequestHeader / send make it. Throws when the server
        /// cannot be reached (the macros' NetErr), never for a status.
        protected static HttpAnswer HttpSend(string method, string url, string body = null, string contentType = null, string cookie = null, bool noCache = false) =>
            HttpSendBytes(method, url, Encoding.UTF8.GetBytes(body ?? ""), contentType, cookie, noCache);

        /// HttpSend with a body of bytes: Upload's WinHttpRequest sending a multipart Byte() array.
        protected static HttpAnswer HttpSendBytes(string method, string url, byte[] bytes, string contentType = null, string cookie = null, bool noCache = false)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = method;
            req.Proxy = null;
            req.Timeout = 600000;
            req.ReadWriteTimeout = 600000;
            req.ServicePoint.Expect100Continue = false;
            if (noCache)
            {
                req.Headers[HttpRequestHeader.CacheControl] = "no-cache, no-store";
                req.Headers[HttpRequestHeader.Pragma] = "no-cache";
            }
            if (contentType != null) req.ContentType = contentType;
            if (!string.IsNullOrEmpty(cookie)) req.Headers[HttpRequestHeader.Cookie] = cookie;
            if (method != "GET")
            {
                req.ContentLength = bytes.Length;
                if (bytes.Length > 0)
                    using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
            }
            HttpWebResponse resp;
            try { resp = (HttpWebResponse)req.GetResponse(); }
            catch (WebException e) when (e.Response is HttpWebResponse r) { resp = r; }
            using (resp)
            using (var ms = new MemoryStream())
            {
                resp.GetResponseStream()?.CopyTo(ms);
                var answer = new HttpAnswer { Status = (int)resp.StatusCode, Body = ms.ToArray(), Headers = resp.Headers };
                answer.Text = Encoding.UTF8.GetString(answer.Body);
                return answer;
            }
        }

        protected string AuthCookieHeader()
        {
            var token = GetSessionToken();
            return token != "" ? SESSION_COOKIE_NAME + "=" + token : "";
        }

        protected void RaiseForStatus(int status, string responseText)
        {
            if (status == 401) throw new MacroError(ERR_AUTH, responseText);
            if (status < 200 || status >= 300) throw new MacroError(ERR_API, T("ServerErrorPrefix") + status + "): " + responseText);
        }

        // The macros' cache-buster: Format(Now, "yyyymmddhhnnss") & CStr(Timer).
        protected static string CacheBuster(string path) =>
            (path.Contains("?") ? "&" : "?") + "_ts=" + DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)
            + DateTime.Now.TimeOfDay.TotalSeconds.ToString("0.##", CultureInfo.CurrentCulture);

        protected object ApiGet(string path)
        {
            HttpAnswer http;
            try
            {
                http = HttpSend("GET", GetBaseUrl() + path + CacheBuster(path), cookie: AuthCookieHeader(), noCache: true);
            }
            catch (Exception e)
            {
                LogLine("GET " + path + " -> NO CONNECTION: " + e.Message);
                throw new MacroError(ERR_API, T("NoConnectionPrefix") + GetBaseUrl() + ": " + e.Message);
            }
            LogLine("GET " + path + " -> " + http.Status);
            RaiseForStatus(http.Status, http.Text);
            return http.Text.Trim() == "" ? null : JsonParse(http.Text);
        }

        protected object ApiPostJson(string path, string bodyJson)
        {
            HttpAnswer http;
            try
            {
                http = HttpSend("POST", GetBaseUrl() + path, bodyJson, "application/json", AuthCookieHeader());
            }
            catch (Exception e)
            {
                LogLine("POST " + path + " -> NO CONNECTION: " + e.Message);
                throw new MacroError(ERR_API, T("NoConnectionPrefix") + GetBaseUrl() + ": " + e.Message);
            }
            LogLine("POST " + path + " -> " + http.Status);
            RaiseForStatus(http.Status, http.Text);
            return http.Text.Trim() == "" ? null : JsonParse(http.Text);
        }

        protected static string NewGuid() => Guid.NewGuid().ToString("D");

        /// Percent-encodes the UTF-8 bytes of `s`, all but A-Z a-z 0-9 - _ . ~
        protected static string UrlEncode(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder();
            foreach (var b in Encoding.UTF8.GetBytes(s))
            {
                if ((b >= 65 && b <= 90) || (b >= 97 && b <= 122) || (b >= 48 && b <= 57) || b == 45 || b == 95 || b == 46 || b == 126)
                    sb.Append((char)b);
                else
                    sb.Append('%').Append(b.ToString("X2"));
            }
            return sb.ToString();
        }

        // --- Progress in the web app (ProgressSend, ProgressStart, ProgressMark, ...) ----------------
        // Reporting progress never stops the command: every error here is swallowed.

        protected bool gCancelledFromBrowser;
        protected bool gProgressStarted;

        private void ProgressSend(string method, string path, string bodyJson)
        {
            try { HttpSend(method, GetBaseUrl() + path, bodyJson, "application/json", AuthCookieHeader()); }
            catch { /* On Error Resume Next */ }
        }

        /// Upload passes the structure's edges (parent and child keys; the top document's own path
        /// becomes `topKey`); Download passes none.
        protected void ProgressStart(string kind, IList<string> keys, IList<string> labels,
            IList<(string Parent, string Child)> edges = null, string topPath = "", string topKey = "")
        {
            try
            {
                if (keys == null || keys.Count == 0) return;
                var body = new StringBuilder("{\"kind\":\"" + kind + "\",\"entries\":[");
                for (int i = 0; i < keys.Count; i++)
                {
                    if (i > 0) body.Append(',');
                    body.Append("{\"key\":\"" + JsonStringEscape(keys[i]) + "\",\"label\":\"" + JsonStringEscape(labels[i]) + "\"}");
                }
                body.Append(']');
                if (edges != null && edges.Count > 0)
                {
                    body.Append(",\"edges\":[");
                    var first = true;
                    foreach (var edge in edges)
                    {
                        var parentKey = edge.Parent == topPath ? topKey : edge.Parent;
                        if (!first) body.Append(',');
                        body.Append("{\"parent\":\"" + JsonStringEscape(parentKey) + "\",\"child\":\"" + JsonStringEscape(edge.Child) + "\"}");
                        first = false;
                    }
                    body.Append(']');
                }
                body.Append('}');
                ProgressSend("PUT", "/progress", body.ToString());
                LogLine("Progress: started " + kind + " with " + keys.Count + " entry(ies).");
                gProgressStarted = true;
            }
            catch { /* On Error Resume Next */ }
        }

        protected void ProgressMark(string key, string status)
        {
            if (key == "") return;
            ProgressSend("PATCH", "/progress", "{\"key\":\"" + JsonStringEscape(key) + "\",\"status\":\"" + status + "\"}");
        }

        protected void ProgressFinish() => ProgressSend("POST", "/progress/finish", "{}");

        /// Whether "Cancel" was clicked in the web app's progress panel. Every error means "not cancelled".
        protected bool TransferCancelled()
        {
            if (!gCancelledFromBrowser)
            {
                try
                {
                    var data = ApiGet("/progress/cancelled");
                    if (data != null && JsonGetLong(data, "cancelled", 0) == 1) gCancelledFromBrowser = true;
                }
                catch { /* On Error Resume Next */ }
            }
            return gCancelledFromBrowser;
        }

        // --- Windows and the browser (MsgBoxFront, OpenUrlInBrowser, WaitForTicket) ----------------

        protected static int MsgBoxFront(string prompt, int buttons, string title)
        {
            try { ActivateSolidWorks(); } catch { /* On Error Resume Next: AppActivate */ }
            return MsgBox(prompt, buttons + vbSystemModal, title);
        }

        /// WScript.Shell.Run of the address: the default browser.
        protected static void OpenUrlInBrowser(string url) =>
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

        private void SetStatusBarText(string text)
        {
            try { ((Frame)(object)swApp.Frame()).SetStatusBarText(text); } catch { /* On Error Resume Next */ }
        }

        /// Polls GET {endpointPath}{ticket} until the browser answers it, 10 minutes pass or Escape is
        /// pressed; null when nothing was picked. Upload also stops when the web app's progress panel
        /// was cancelled (`cancellableFromBrowser`), Download does not.
        protected object WaitForTicket(string ticket, string endpointPath = "/create-tickets/", bool cancellableFromBrowser = false)
        {
            const int TICK_MS = 400, POLL_EVERY_MS = 2000, TIMEOUT_MS = 600000;
            int elapsedMs = 0, sincePollMs = POLL_EVERY_MS;
            SetStatusBarText(T("StatusWaitingForBrowser"));
            try
            {
                while (elapsedMs < TIMEOUT_MS)
                {
                    Thread.Sleep(TICK_MS);
                    System.Windows.Forms.Application.DoEvents();
                    elapsedMs += TICK_MS;
                    sincePollMs += TICK_MS;

                    if ((GetAsyncKeyState(VK_ESCAPE) & 0x8000) != 0)
                    {
                        LogLine("WaitForTicket: cancelled by Escape.");
                        return null;
                    }

                    if (sincePollMs >= POLL_EVERY_MS)
                    {
                        sincePollMs = 0;
                        if (cancellableFromBrowser && TransferCancelled())
                        {
                            LogLine("WaitForTicket: cancelled from the browser.");
                            return null;
                        }
                        object data = null;
                        try { data = ApiGet(endpointPath + ticket); } catch { /* On Error Resume Next */ }
                        if (data != null && JsonGetString(data, "itemId", "") != "") return data;
                    }
                }
                LogLine("WaitForTicket: timed out after " + (TIMEOUT_MS / 1000) + "s.");
                return null;
            }
            finally
            {
                SetStatusBarText("");
            }
        }

        // --- Signing in and out (ApiLogin, ExtractSessionCookie, ApiLogout, EnsureLoggedIn, ...) -----

        protected object ApiLogin(string username, string password)
        {
            var bodyJson = "{\"username\":" + JsonStr(username) + ",\"password\":" + JsonStr(password) + ",\"client\":" + JsonStr(MacroClientName) + "}";
            HttpAnswer http;
            try
            {
                http = HttpSend("POST", GetBaseUrl() + "/auth/macro-login", bodyJson, "application/json");
                if (http.Status == 404)
                    http = HttpSend("POST", GetBaseUrl() + "/auth/login", bodyJson, "application/json");
            }
            catch (Exception e)
            {
                LogLine("POST /auth/macro-login -> NO CONNECTION: " + e.Message);
                throw new MacroError(ERR_API, T("NoConnectionPrefix") + GetBaseUrl() + ": " + e.Message);
            }
            LogLine("POST /auth/macro-login -> " + http.Status + " (user: " + username + ")");
            if (http.Status == 401 || http.Status < 200 || http.Status >= 300)
            {
                LogLine("Login failed: " + http.Text);
                throw new MacroError(ERR_API, T("LoginFailedPrefix") + http.Text);
            }
            var user = JsonParse(http.Text);
            var token = JsonGetString(user, "sessionToken", "");
            if (token == "") token = ExtractSessionCookie(http);
            if (token == "")
            {
                LogLine("Login: server responded 2xx, but no session token was found either in the response body or in the headers.");
                throw new MacroError(ERR_API, T("LoginFailedNoSession"));
            }
            SetSessionToken(token);
            var displayName = JsonGetString(user, "displayName", "");
            if (displayName == "") displayName = JsonGetString(user, "username", username);
            SetSavedDisplayName(displayName);
            LogLine("Logged in as " + displayName + ".");
            return user;
        }

        private static string ExtractSessionCookie(HttpAnswer http)
        {
            var result = FindCookieInText(http.Headers["Set-Cookie"] ?? "");
            if (result != "") return result;
            return FindCookieInText(http.Headers.ToString());
        }

        private static string FindCookieInText(string text)
        {
            var normalized = text.Replace("\r\n", "\n").Replace("\r", "\n");
            var marker = SESSION_COOKIE_NAME + "=";
            var start = normalized.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (start < 0) return "";
            var rest = normalized.Substring(start + marker.Length);
            int semi = rest.IndexOf(';'), line = rest.IndexOf('\n');
            var end = line >= 0 && (semi < 0 || line < semi) ? line : semi;
            return (end < 0 ? rest : rest.Substring(0, end)).Trim(' ');
        }

        protected void ApiLogout()
        {
            var token = GetSessionToken();
            if (token != "")
            {
                try { HttpSend("POST", GetBaseUrl() + "/auth/logout", cookie: SESSION_COOKIE_NAME + "=" + token); }
                catch { /* On Error Resume Next */ }
            }
            SetSessionToken("");
            SetSavedDisplayName("");
        }

        protected bool EnsureLoggedIn()
        {
            if (GetSessionToken() != "")
            {
                try
                {
                    ApiGet("/auth/me");
                    return true;
                }
                catch (MacroError e) when (e.Number == ERR_AUTH)
                {
                    SetSessionToken("");
                }
                catch
                {
                    return true; // e.g. no connection: the first real call reports it
                }
            }
            var browserResult = BrowserLogin();
            return browserResult == -1 ? PromptLogin() : browserResult == 1;
        }

        /// The login and password, for a server before 0.9 without the browser sign-in.
        private bool PromptLogin()
        {
            var serverUrl = InputBox(T("PromptApiAddress"), T("TitleLoginToPdm"), GetBaseUrl());
            if (serverUrl.Trim(' ') == "") return false;
            SetBaseUrl(serverUrl);
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                var username = InputBox(T("PromptUsername"), T("TitleLoginToPdm"));
                if (username.Trim(' ') == "") return false;
                var password = InputBox(T("PromptPassword"), T("TitleLoginToPdm"));
                if (password == "") return false;
                object user = null;
                string loginErrDesc = null;
                try { user = ApiLogin(username, password); }
                catch (Exception e) { loginErrDesc = e.Message; }
                if (loginErrDesc == null)
                {
                    MsgBoxFront(T("LoggedInAsPrefix") + JsonGetString(user, "displayName", username) + ".", vbInformation, T("AppTitle"));
                    return true;
                }
                MsgBoxFront(T("LoginFailedPrefix") + loginErrDesc, vbExclamation, T("AppTitle"));
            }
            return false;
        }

        /// Signs in by approving it in the browser: 1 signed in, 0 not (cancelled or refused), -1 the
        /// server has no browser sign-in (before 0.9).
        protected int BrowserLogin()
        {
            var server = InputBox(T("BrowserLoginServer"), T("AppTitle"), GetBaseUrl());
            if (server.Trim(' ') == "") return 0;
            server = server.Trim(' ');
            if (server.EndsWith("/", StringComparison.Ordinal)) server = server.Substring(0, server.Length - 1);
            if (!server.Contains("://")) server = "http://" + server;
            if (!server.EndsWith("/api", StringComparison.OrdinalIgnoreCase)) server += "/api";
            try
            {
                var http = HttpSend("POST", server + "/auth/device/start", "{\"client\":" + JsonStr("EasyPDM for SolidWorks") + "}", "application/json");
                LogLine("POST /auth/device/start -> " + http.Status);
                if (http.Status == 404 || http.Status == 401) return -1;
                if (http.Status != 200)
                {
                    MsgBoxFront(T("LoginFailedPrefix") + http.Text, vbExclamation, T("AppTitle"));
                    return 0;
                }
                var start = JsonParse(http.Text);
                var deviceCode = JsonGetString(start, "deviceCode", "");
                var userCode = JsonGetString(start, "userCode", "");
                OpenUrlInBrowser(server.Substring(0, server.Length - 4) + JsonGetString(start, "verificationPath", ""));
                int httpStatus;
                do
                {
                    if (MsgBoxFront(T("BrowserLoginWait").Replace("{code}", userCode), vbOKCancel + vbInformation, T("AppTitle")) != vbOK) return 0;
                    httpStatus = 0;
                    for (int i = 1; i <= 10; i++)
                    {
                        http = HttpSend("POST", server + "/auth/device/token", "{\"deviceCode\":" + JsonStr(deviceCode) + "}", "application/json");
                        httpStatus = http.Status;
                        if (httpStatus != 202) break;
                        Thread.Sleep(1000);
                    }
                } while (httpStatus == 202);
                LogLine("POST /auth/device/token -> " + httpStatus);
                if (httpStatus != 200)
                {
                    MsgBoxFront(T("LoginFailedPrefix") + http.Text, vbExclamation, T("AppTitle"));
                    return 0;
                }
                var user = JsonParse(http.Text);
                var displayName = JsonGetString(user, "displayName", JsonGetString(user, "username", ""));
                SetBaseUrl(server);
                SetSessionToken(JsonGetString(user, "sessionToken", ""));
                SetSavedDisplayName(displayName);
                MsgBoxFront(T("BrowserLoginDone").Replace("{name}", displayName), vbInformation, T("AppTitle"));
                return 1;
            }
            catch (Exception e) when (e is WebException || e is UriFormatException || e is NotSupportedException) // NetErr: the server cannot be reached
            {
                MsgBoxFront(T("NoConnectionPrefix") + server + ": " + e.Message, vbExclamation, T("AppTitle"));
                return 0;
            }
        }

        /// The Logout procedure the add-in's Log in/out button runs.
        public void Logout()
        {
            ApiLogout();
            MsgBoxFront(T("LoggedOutMessage"), vbInformation, T("AppTitle"));
        }

        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
        [DllImport("kernel32.dll")] private static extern ushort GetUserDefaultUILanguage();
    }
}
