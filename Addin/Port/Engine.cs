// Which code runs a command: the EasyPDM macros (.swp next to the add-in) or the add-in's own C# port of
// them. The person chooses with the "Use macros" menu item and can go back either way at any time; a
// command not ported yet always runs as the macro. Kept beside the macros' own settings.

using Microsoft.Win32;

namespace EasyPDM.SolidWorksAddin.Port
{
    internal static class Engine
    {
        private const string Key = @"Software\VB and VBA Program Settings\EasyPDM\Addin";

        /// True (the default, while the port is under way): the macros run.
        public static bool UseMacros
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(Key))
                        return !(k?.GetValue("UseMacros") is string s) || s != "0";
                }
                catch { return true; }
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Key))
                    k.SetValue("UseMacros", value ? "1" : "0", RegistryValueKind.String);
            }
        }

        /// Upload is ported in parts and runs as the macro until all of them are done, whatever "Use
        /// macros" says. "PortUpload" = "1" lets the parts done so far run, for checking them against the
        /// macro; the parts still to come stop with an error. Goes away with the last part.
        public static bool UploadPortUnderWay
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(Key))
                        return k?.GetValue("PortUpload") is string s && s == "1";
                }
                catch { return false; }
            }
        }
    }
}
