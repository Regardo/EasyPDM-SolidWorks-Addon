// The C# port of EasyPDMUpload.bas, procedure by procedure. Ported so far: what the add-in's Log in/out
// button runs (LoginInBrowser and Logout, the latter shared with Download in Macro.cs). The Upload itself
// (main) still runs as the macro.

using System.Collections.Generic;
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

        /// The browser sign-in the add-in's Log in/out button runs.
        public void LoginInBrowser()
        {
            if (BrowserLogin() == -1) MsgBoxFront(T("BrowserLoginOldServer"), vbExclamation, T("AppTitle"));
        }
    }
}
