namespace ArmaTakMap
{
    public static partial class Symbols
    {
        /// <summary>
        /// The key of TABTAK's own sign for a labelled vehicle, or null. 2525C has no self-propelled mortar or rocket
        /// launcher among its equipment, and no vehicle with both AA guns and AA missiles (the 2S6). tools/symbols
        /// renders them from 2525C parts, with an X for the S of the key.
        /// </summary>
        public static string VehicleSignKey(string cotType, string label)
        {
            string key = string.IsNullOrEmpty(label) ? null : Key(cotType);
            if (key == null || key[4] != 'G') return null;
            string function = key.Substring(6);
            if (function == "EWMA--") return label == "2S6" ? key.Substring(0, 2) + "X-G-2S6---" : null;
            return function.StartsWith("EWO") || function.StartsWith("EWX") ? key.Substring(0, 2) + "X" + key.Substring(3) : null;
        }

        /// <summary>TABTAK's own sign for a labelled vehicle; null where the 2525C symbol is the one to draw.</summary>
        public static Symbol ForVehicle(string cotType, string label) => Lookup(VehicleSignKey(cotType, label));
    }
}
