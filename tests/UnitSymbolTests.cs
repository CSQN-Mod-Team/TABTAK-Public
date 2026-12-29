using System;
using System.Linq;
using ArmaTakMap;

/// <summary>Which symbols are a word on an empty frame (UnitSymbol.Word), from ArmaTAK, a data package or a pick.</summary>
static class UnitSymbolTests
{
    static CotEvent Unit(string type, string words = "", string sidc = "") => CotParser.Parse(
        $"<event version=\"2.0\" uid=\"u\" type=\"{type}\" how=\"m-g\" time=\"2026-01-01T00:00:00Z\" start=\"2026-01-01T00:00:00Z\" stale=\"2036-01-01T00:00:00Z\"><point lat=\"1\" lon=\"2\" hae=\"0\"/><detail>"
        + (words == "" ? "" : $"<__tabtak_symbol text=\"{words}\"/>") + (sidc == "" ? "" : $"<__milsym id=\"{sidc}\"/>") + "</detail></event>").Single();

    public static void Run(Action<bool, string> check)
    {
        void Is(CotEvent e, string word, string type, string name) =>
            check(UnitSymbol.Word(e) == word && UnitSymbol.DrawType(e) == type, $"unit symbol: {name} ({UnitSymbol.Word(e)}, {UnitSymbol.DrawType(e)})");
        Is(Unit("a-f-F-G"), "SOF", "a-f-G-U", "SOF is the word on an empty frame");
        Is(Unit("a-f-F-G", "HQ"), "SOF", "a-f-G-U", "SOF HQ too");
        Is(Unit("a-f-F-G", "HQ DOT:White"), "SOF", "a-f-G-U", "a dot colour changes nothing");
        Is(Unit("a-f-F-G", "HQ", "SFFPG-----AD---"), "SOF", "a-f-G-U", "SOF HQ with a size");
        Is(Unit("a-h-F-G"), "SOF", "a-h-G-U", "a hostile one keeps its side");
        Is(Unit("a-f-G-U-S-M", "CSAR"), "CSAR", "a-f-G-U", "CSAR is the word alone");
        Is(Unit("a-h-G-U-S-M", "CSAR", "SHGPU----------"), "CSAR", "a-h-G-U", "hostile CSAR");
        Is(Unit("a-f-G-U-C-R", "SOF"), "", "a-f-G-U-C-R", "SOF reconnaissance keeps its line");
        Is(Unit("a-f-G-U-C-I"), "", "a-f-G-U-C-I", "infantry");
        Is(Unit("a-f-F-G-S"), "", "a-f-F-G-S", "another SOF symbol keeps its own picture");
        Is(Unit("a-f-F-G", "", "SFGPUCI----D---"), "", "a-f-F-G", "a 2525C code wins over the type");
    }
}
