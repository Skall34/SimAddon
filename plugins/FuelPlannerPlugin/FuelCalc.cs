using System;
using System.Globalization;
using System.Numerics;

namespace FuelPlannerPlugin
{
    /// <summary>
    /// Carburant à embarquer, en kg (unité du site et de SimAddon).
    /// </summary>
    public sealed class FuelResult
    {
        public double DistanceNm { get; init; }
        public double ConsoKgPerNm { get; init; }
        public double? ConsoKgPerH { get; init; }
        public double ReserveMin { get; init; }
        public double TripKg { get; init; }
        public double ReserveKg { get; init; }
        public double TotalKg { get; init; }
        public int TotalKgCeil { get; init; }
        /// <summary>Distance arrivée -> dégagement (0 sans dégagement).</summary>
        public double AlternateNm { get; init; }
        /// <summary>Carburant du trajet arrivée -> dégagement, même conso par NM que le vol.</summary>
        public double AlternateKg { get; init; }
        // valeurs non arrondies : l'écran arrondit chaque ligne au supérieur (jamais sous le besoin réel)
        public double TripKgExact { get; init; }
        public double AlternateKgExact { get; init; }
        public double ReserveKgExact { get; init; }
    }

    /// <summary>
    /// Consommation de référence retenue pour un type d'avion.
    /// </summary>
    public sealed class ConsoChoice
    {
        public double KgPerNm { get; init; }
        public double? KgPerH { get; init; }
        /// <summary>Vrai si le type d'avion n'a pas de vols : moyenne de toute la flotte.</summary>
        public bool GlobalFallback { get; init; }
        public int NbVols { get; init; }
    }

    /// <summary>
    /// Calculs purs, portés de skywings-fuel-planner (fuelplanner/calc.py).
    /// Mêmes formules et mêmes arrondis, pour que l'onglet et l'outil autonome donnent le même chiffre.
    /// </summary>
    public static class FuelCalc
    {
        /// <summary>Même rayon que ComputeFlightDistance() du site et que le fuel-planner.</summary>
        public const double EarthRadiusNm = 3440.065;
        public const double DefaultReserveMin = 30.0;
        /// <summary>Nombre minimal de vols pour se fier à la conso propre d'un type d'avion.</summary>
        public const int MinVolsReference = 1;

        public static double HaversineNm(double lat1, double lon1, double lat2, double lon2)
        {
            double rlat1 = ToRad(lat1), rlat2 = ToRad(lat2);
            double dlat = ToRad(lat2 - lat1);
            double dlon = ToRad(lon2 - lon1);
            double a = Math.Pow(Math.Sin(dlat / 2), 2)
                     + Math.Cos(rlat1) * Math.Cos(rlat2) * Math.Pow(Math.Sin(dlon / 2), 2);
            a = Math.Min(1.0, Math.Max(0.0, a));
            return 2 * EarthRadiusNm * Math.Asin(Math.Sqrt(a));
        }

        private static double ToRad(double deg) => deg * Math.PI / 180.0;

        /// <summary>
        /// Arrondi identique à round(x, n) de Python : demi au pair, calculé sur la valeur exacte
        /// du double. Math.Round de .NET diffère sur les valeurs en ,x5 ; sans cet arrondi,
        /// l'onglet et skywings-fuel-planner ne donnent pas le même total (testeur, 02/12/2026).
        /// </summary>
        public static double PyRound(double x, int digits)
        {
            if (!double.IsFinite(x) || x == 0) return x;
            if (digits < 0 || digits > 15) throw new ArgumentOutOfRangeException(nameof(digits));
            long bits = BitConverter.DoubleToInt64Bits(x);
            bool negative = bits < 0;
            int exp = (int)((bits >> 52) & 0x7FF);
            long mantissa = bits & 0xFFFFFFFFFFFFFL;
            if (exp == 0) exp = 1; else mantissa |= 1L << 52;
            exp -= 1075; // valeur exacte = mantissa x 2^exp

            BigInteger num = new BigInteger(mantissa) * BigInteger.Pow(10, digits);
            BigInteger den = BigInteger.One;
            if (exp >= 0) num <<= exp; else den <<= -exp;
            BigInteger q = BigInteger.DivRem(num, den, out BigInteger r);
            int cmp = (r * 2).CompareTo(den);
            if (cmp > 0 || (cmp == 0 && !q.IsEven)) q += 1;

            string s = q.ToString(CultureInfo.InvariantCulture).PadLeft(digits + 1, '0');
            if (digits > 0) s = s.Substring(0, s.Length - digits) + "." + s.Substring(s.Length - digits);
            double v = double.Parse(s, CultureInfo.InvariantCulture);
            return negative ? -v : v;
        }

        private static bool IsNumber(double? x) => x.HasValue && double.IsFinite(x.Value);

        /// <summary>
        /// Trajet (distance x conso/NM) + dégagement (distance arrivée -> dégagement x conso/NM)
        /// + réserve (minutes x conso/h), en kg. La réserve s'ajoute toujours, dégagement ou non.
        /// Lève ArgumentException si la distance, la réserve ou la conso est invalide.
        /// </summary>
        public static FuelResult FuelNeeded(double distanceNm, double? consoKgPerNm, double? consoKgPerH = null,
                                            double reserveMin = DefaultReserveMin, double alternateNm = 0)
        {
            if (!double.IsFinite(distanceNm) || distanceNm <= 0)
                throw new ArgumentException("Distance must be a positive number of NM.");
            if (!double.IsFinite(reserveMin) || reserveMin < 0)
                throw new ArgumentException("Reserve must be a positive number of minutes (or zero).");
            if (!IsNumber(consoKgPerNm) || consoKgPerNm.Value <= 0)
                throw new ArgumentException("Unknown fuel consumption for this aircraft type.");
            if (!double.IsFinite(alternateNm) || alternateNm < 0)
                throw new ArgumentException("Alternate distance must be a positive number of NM (or zero).");

            double trip = distanceNm * consoKgPerNm.Value;
            double alternate = alternateNm * consoKgPerNm.Value;
            bool hourly = IsNumber(consoKgPerH) && consoKgPerH.Value > 0;
            double reserve = hourly ? (reserveMin / 60.0) * consoKgPerH.Value : 0.0;
            double total = trip + alternate + reserve;
            return new FuelResult
            {
                DistanceNm = PyRound(distanceNm, 1),
                ConsoKgPerNm = consoKgPerNm.Value,
                ConsoKgPerH = hourly ? consoKgPerH : null,
                ReserveMin = reserveMin,
                TripKg = PyRound(trip, 1),
                ReserveKg = PyRound(reserve, 1),
                TotalKg = PyRound(total, 1),
                TotalKgCeil = (int)Math.Ceiling(total),
                AlternateNm = PyRound(alternateNm, 1),
                AlternateKg = PyRound(alternate, 1),
                TripKgExact = trip,
                AlternateKgExact = alternate,
                ReserveKgExact = reserve,
            };
        }

        /// <summary>
        /// Conso de référence : celle du type d'avion s'il a des vols, sinon la moyenne globale.
        /// ft peut être null (type inconnu du site). Renvoie null si rien n'est disponible.
        /// </summary>
        public static ConsoChoice SelectConso(FuelStats stats, FleetTypeStats ft)
        {
            if (ft != null && IsNumber(ft.ConsoKgPerNm) && ft.ConsoKgPerNm.Value > 0 && ft.NbVols >= MinVolsReference)
            {
                return new ConsoChoice { KgPerNm = ft.ConsoKgPerNm.Value, KgPerH = ft.ConsoKgPerH, GlobalFallback = false, NbVols = ft.NbVols };
            }
            var g = stats?.Global;
            if (g == null || !IsNumber(g.ConsoKgPerNm) || g.ConsoKgPerNm.Value <= 0) return null;
            return new ConsoChoice { KgPerNm = g.ConsoKgPerNm.Value, KgPerH = g.ConsoKgPerH, GlobalFallback = true, NbVols = g.NbVols };
        }

        /// <summary>Coût estimé : kg embarqués x prix du kg du site (null sans prix).</summary>
        public static double? EstimatedCost(FuelResult res, double? prixKg)
        {
            if (res == null || !IsNumber(prixKg) || prixKg.Value <= 0) return null;
            return PyRound(res.TotalKg * prixKg.Value, 2);
        }
    }
}
