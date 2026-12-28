namespace ArmaTakMap
{
    public static partial class Symbols
    {
        /// <summary>
        /// The key of TABTAK's own sign for a labelled vehicle, or null. 2525C has no self-propelled mortar or rocket
        /// launcher among its equipment, no vehicle with both AA guns and AA missiles (the 2S6), and no special
        /// operations helicopter of a stated weight (MH6 light, MH60 medium, MH47 heavy). tools/symbols renders them from 2525C
        /// parts, with an X for the S of the key.
        /// </summary>
        public static string VehicleSignKey(string cotType, string label)
        {
            string key = string.IsNullOrEmpty(label) ? null : Key(cotType);
            if (key == null) return null;
            string function = key.Substring(6);
            if (key[4] == 'A')
            {
                string weight = function != "MHM---" ? null : label == "MH6" ? "L" : label == "MH60" ? "M" : label == "MH47" ? "H" : null;
                return weight == null ? null : key.Substring(0, 2) + "X-A-MHM" + weight + "--";
            }
            if (key[4] != 'G') return null;
            if (function == "EWMA--") return label == "2S6" ? key.Substring(0, 2) + "X-G-2S6---" : null;
            return function.StartsWith("EWO") || function.StartsWith("EWX") ? key.Substring(0, 2) + "X" + key.Substring(3) : null;
        }

        /// <summary>TABTAK's own sign for a labelled vehicle; null where the 2525C symbol is the one to draw.</summary>
        public static Symbol ForVehicle(string cotType, string label) => Lookup(VehicleSignKey(cotType, label));
    }
}
