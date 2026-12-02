using System;
using System.Collections.Generic;

namespace FuelPlannerPlugin
{
    /// <summary>
    /// Unités d'affichage du carburant. Le calcul se fait toujours en kg (unité du site) ;
    /// le résultat est seulement converti pour l'affichage, car chaque avion impose son unité.
    /// Porté de skywings-fuel-planner (fuelplanner/units.py), avec les livres en plus.
    /// </summary>
    public static class FuelUnits
    {
        public const double AvgasDensityKgPerL = 0.72;   // Avgas 100LL : moteurs à pistons
        public const double JetA1DensityKgPerL = 0.80;   // Jet A1 : turbines
        public const double DefaultDensityKgPerL = AvgasDensityKgPerL;

        public const double LitersPerGalUs = 3.785411784;
        public const double LitersPerGalImp = 4.54609;
        public const double LbsPerKg = 2.2046226218487757; // 1 lb = 0,45359237 kg exactement

        public const string Kg = "kg";
        public const string Lbs = "lbs";
        public const string Liters = "L";
        public const string GalUs = "gal_us";
        public const string GalImp = "gal_imp";
        public const string DefaultUnit = Kg;

        /// <summary>Catégories FLEET_TYPE.type supposées à turbine (Jet A1). Les autres : Avgas.</summary>
        private static readonly HashSet<string> JetA1Categories =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "liner", "jet", "helico", "hélico", "turboprop" };

        /// <summary>Codes, libellés et suffixes, dans l'ordre d'affichage.</summary>
        public static readonly IReadOnlyList<(string Code, string Label, string Suffix)> All = new[]
        {
            (Kg,     "Kilograms (kg)",   "kg"),
            (Lbs,    "Pounds (lbs)",     "lbs"),
            (Liters, "Liters (L)",       "L"),
            (GalUs,  "US gallons",       "gal US"),
            (GalImp, "Imperial gallons", "gal imp"),
        };

        public static bool IsKnown(string unit)
        {
            foreach (var u in All) if (u.Code == unit) return true;
            return false;
        }

        /// <summary>Vrai si l'unité est un volume (la densité compte).</summary>
        public static bool NeedsDensity(string unit) => unit == Liters || unit == GalUs || unit == GalImp;

        public static double DefaultDensity(string category)
        {
            if (!string.IsNullOrWhiteSpace(category) && JetA1Categories.Contains(category.Trim()))
                return JetA1DensityKgPerL;
            return AvgasDensityKgPerL;
        }

        private static void CheckDensity(double density)
        {
            if (!double.IsFinite(density) || density <= 0)
                throw new ArgumentException("Density (kg/L) must be a positive number.");
        }

        public static double KgToLiters(double valueKg, double density = DefaultDensityKgPerL)
        {
            CheckDensity(density);
            return valueKg / density;
        }

        /// <summary>Convertit une quantité en kg vers l'unité choisie.</summary>
        public static double ConvertFromKg(double valueKg, string unit = DefaultUnit, double density = DefaultDensityKgPerL)
        {
            switch (unit)
            {
                case Kg: return valueKg;
                case Lbs: return valueKg * LbsPerKg;
                case Liters: return KgToLiters(valueKg, density);
                case GalUs: return KgToLiters(valueKg, density) / LitersPerGalUs;
                case GalImp: return KgToLiters(valueKg, density) / LitersPerGalImp;
                default: throw new ArgumentException("Unknown unit: " + (unit ?? "null"));
            }
        }

        public static string Suffix(string unit)
        {
            foreach (var u in All) if (u.Code == unit) return u.Suffix;
            throw new ArgumentException("Unknown unit: " + (unit ?? "null"));
        }
    }
}
