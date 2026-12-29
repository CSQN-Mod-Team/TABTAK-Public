using System;
using System.Linq;

namespace ArmaTakMap
{
    /// <summary>
    /// The symbol a person on foot can be given instead of infantry: picked here (Settings > Name and symbols) or by
    /// ArmaTAK from the callsign. A value is a CoT type, with "|WORDS" after it for what 2525C has no code for. The
    /// words travel as &lt;__tabtak_symbol text="..."/&gt; and only TABTAK draws them. ArmaTAK has the same list in
    /// fnc_onTakIcon.sqf.
    /// </summary>
    public static class UnitSymbol
    {
        public const string Infantry = "a-f-G-U-C-I";

        public static readonly (string Name, string Value)[] Choices =
        {
            ("Infantry", Infantry),
            ("TACP", "a-f-G-U-C-V-U-T-P"),
            ("SOF", "a-f-F-G"),
            ("SOF HQ", "a-f-F-G|HQ"),
            ("SOF recce", "a-f-G-U-C-R|SOF"),
            ("SOF recce HQ", "a-f-G-U-C-R|SOF HQ"),
            ("SOF CSAR", "a-f-G-U-S-M|CSAR"),
            ("Recon", "a-f-G-U-C-R"),
            ("Medical", "a-f-G-U-S-M"),
            ("Engineer", "a-f-G-U-C-E"),
            ("Mortar", "a-f-G-U-C-F-M"),
            ("Artillery", "a-f-G-U-C-F"),
            ("Armour", "a-f-G-U-C-A"),
            ("Signals", "a-f-G-U-U-S"),
        };

        /// <summary>The value when it is one of the choices, else "".</summary>
        public static string Valid(string value) => Choices.Any(c => c.Value == value) ? value : "";

        public static string Name(string value) => Choices.FirstOrDefault(c => c.Value == value).Name ?? "";

        public static string Type(string value) => (value ?? "").Split('|')[0];

        public static string Words(string value) => (value ?? "").IndexOf('|') is int i && i >= 0 ? value.Substring(i + 1) : "";

        public static bool Has(string words, string word) => (words ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Contains(word);

        /// <summary>The word that is the whole symbol, on an empty frame: "SOF" for an SOF unit on the ground (2525C has
        /// it on an infantry cross) and "CSAR", which is sent as Medical so that a TAK client which knows no words
        /// still shows something right. "" for every other symbol. A 2525C code is more exact than the type.</summary>
        public static string Word(CotEvent e)
        {
            if (e.ManualFix) return "";
            if (Has(e.SymbolWords, "CSAR")) return "CSAR";
            string code = e.Sidc ?? "";
            bool sof = code.Length >= 10 ? code[0] == 'S' && code[2] == 'F' && code.Substring(4, 6) == "G-----"
                : e.Type.Length == 7 && e.Type.StartsWith("a-", StringComparison.Ordinal) && e.Type.EndsWith("-F-G", StringComparison.Ordinal);
            return sof ? "SOF" : "";
        }

        /// <summary>The type to draw: an empty frame of its side for a symbol that is a word.</summary>
        public static string DrawType(CotEvent e) => Word(e) != "" ? $"a-{e.Affiliation}-G-U" : e.Type;

        /// <summary>A person with a symbol of their own goes without a team colour: TAK would draw a dot instead.</summary>
        public static bool IsOwnSymbol(CotEvent e) =>
            e.SymbolWords != "" || (e.Type != Infantry && Choices.Any(c => c.Value == e.Type));
    }
}
