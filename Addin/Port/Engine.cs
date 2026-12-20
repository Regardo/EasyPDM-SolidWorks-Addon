// Which code runs a command: the EasyPDM macros (.swp next to the add-in) or the add-in's own C# port of
// them. The person chooses with the "Use macros" menu item and can go back either way at any time; a
// command not ported yet always runs as the macro. Kept beside the macros' own settings.

using Microsoft.Win32;

namespace EasyPDM.SolidWorksAddin.Port
{
    internal static class Engine
    {
        private const string Key = @"Software\VB and VBA Program Settings\EasyPDM\Addin";

        /// True only once the person checked the item: the macros run. By default the C# runs, and the
        /// macros stay the way back.
        public static bool UseMacros
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(Key))
                        return k?.GetValue("UseMacros") is string s && s == "1";
                }
                catch { return false; }
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Key))
                    k.SetValue("UseMacros", value ? "1" : "0", RegistryValueKind.String);
            }
        }
    }
}
