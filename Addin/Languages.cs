// The language the add-in speaks: the one the person chose in Tools > EasyPDM > Language, or by
// default (Auto) the one the macros pick -- SOLIDWORKS' own -- except that a Windows in Ukrainian gets
// Ukrainian wherever that would be English: SOLIDWORKS has no Ukrainian menus to tell. Kept beside the
// macros' own settings. The macros themselves keep choosing theirs: they know no Ukrainian.

using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace EasyPDM.SolidWorksAddin
{
    internal static class Languages
    {
        private const string Key = @"Software\VB and VBA Program Settings\EasyPDM\Addin";

        /// The menu's choices: code ("" for Auto) and the language's own name.
        public static readonly (string Code, string Name)[] Choices =
        {
            ("", "Auto"), ("en", "English"), ("pl", "Polski"), ("de", "Deutsch"), ("uk", "Українська"),
        };

        /// "" for Auto, otherwise "en", "pl", "de" or "uk".
        public static string Chosen
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(Key))
                        return k?.GetValue("Language") as string ?? "";
                }
                catch { return ""; }
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Key))
                    k.SetValue("Language", value, RegistryValueKind.String);
            }
        }

        /// The language to speak, given the one the macros would pick ("en", "pl" or "de").
        public static string Of(string macroLanguage)
        {
            var chosen = Chosen;
            if (chosen != "") return chosen;
            return macroLanguage == "en" && (GetUserDefaultUILanguage() & 0x3FF) == 0x22 ? "uk" : macroLanguage;
        }

        [DllImport("kernel32.dll")] private static extern ushort GetUserDefaultUILanguage();
    }
}
