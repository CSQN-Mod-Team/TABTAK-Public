using System.Drawing;
using System.Linq;
using ArmaTakMap;

/// <summary>Azimuths in NATO mils (6400): chosen on the Bearings page, saved, and used by what reads out a bearing.</summary>
static partial class Program
{
    static void MilsChecks()
    {
        const string area = "mils";
        ButtonItem Pick(string part) => Map.Side.Items.OfType<ButtonItem>().FirstOrDefault(i => i.Text.Contains(part));
        SettingRow Row() => Map.Side.Items.OfType<SettingRow>().FirstOrDefault(r => r.Name == "Bearings");
        void Open() { OpenSettings("set-map"); Row().OnClick(); Pump(200); }

        Open();
        Check(area, "the Bearings page offers Degrees (chosen by default) and Mils", () => !Bearings.UseMils && Pick("Degrees (360)") != null && Pick("Mils (6400") != null);
        Pick("Mils (6400").OnClick(); Pump(200);
        Check(area, "Mils is saved (AzimuthUnit=mils)", () => Bearings.UseMils && Settings.LoadFrom(Cfg.Path).AzimuthUnit == "mils");
        CheckPageRender("bearings");
        Shot("bearings-mils");
        string text = MapView.RbText(1000, 90, 32.4, 36.7);
        Check(area, "a range and bearing reads in mils: " + text, () => text.StartsWith("1600 mils T"));
        Pick("Degrees (360)").OnClick(); Pump(200);
        Check(area, "back to degrees", () => !Bearings.UseMils && Settings.LoadFrom(Cfg.Path).AzimuthUnit == "degrees" && MapView.RbText(1000, 90, 32.4, 36.7).StartsWith("090°T"));
        Call(Form, "ClosePanel"); Pump(200);
    }
}
