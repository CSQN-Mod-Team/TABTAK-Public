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

        /// <summary>The type to draw: combat search and rescue is an empty friendly frame with "SOF" over "CSAR". It
        /// is sent as Medical, so that a TAK client which knows no words still shows something right.</summary>
        public static string DrawType(CotEvent e) => Has(e.SymbolWords, "CSAR") ? "a-f-G-U" : e.Type;

        /// <summary>A person with a symbol of their own goes without a team colour: TAK would draw a dot instead.</summary>
        public static bool IsOwnSymbol(CotEvent e) =>
            e.SymbolWords != "" || (e.Type != Infantry && Choices.Any(c => c.Value == e.Type));
    }
}
