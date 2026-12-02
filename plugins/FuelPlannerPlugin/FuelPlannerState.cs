using System;

namespace FuelPlannerPlugin
{
    /// <summary>Résultat affiché par l'onglet (tout est déjà converti dans l'unité choisie).</summary>
    public sealed class PlanDisplay
    {
        public bool Ok { get; init; }
        /// <summary>Message pour le pilote quand le calcul est impossible, ou avertissement (moyenne de la flotte).</summary>
        public string Message { get; init; } = "";
        public FuelResult Kg { get; init; }
        public ConsoChoice Choice { get; init; }
        public string Unit { get; init; } = FuelUnits.Kg;
        public double Density { get; init; }
        public double Trip { get; init; }
        public double Reserve { get; init; }
        public double Total { get; init; }
        public int TotalCeil { get; init; }
        public double? Cost { get; init; }
        /// <summary>Carburant à bord, dans l'unité choisie (null si le simulateur ne donne rien).</summary>
        public double? OnBoard { get; init; }
        /// <summary>À bord moins total à embarquer affiché (TotalCeil), dans l'unité choisie (négatif : il manque du carburant).</summary>
        public double? Margin { get; init; }
    }

    /// <summary>
    /// État de l'onglet, sans interface graphique (testable) : ce que le pilote a saisi ou ce que
    /// SimAddon a pré-rempli, et le calcul qui en découle. Le site reste la référence :
    /// conso moyenne en kg, calcul en kg, conversion à la fin seulement.
    /// </summary>
    public sealed class FuelPlannerState
    {
        /// <summary>Recherche des coordonnées d'un aéroport (OACI) ; null si inconnu.</summary>
        public Func<string, (double Lat, double Lon)?> AirportLookup { get; set; }

        public string Aircraft { get; private set; } = "";
        public string Departure { get; private set; } = "";
        public string Arrival { get; private set; } = "";
        public double DistanceNm { get; private set; }
        /// <summary>Vrai si la distance vient des deux aéroports, faux si saisie à la main (ou absente).</summary>
        public bool DistanceIsComputed { get; private set; }
        public double ReserveMin { get; set; } = FuelCalc.DefaultReserveMin;
        public string Unit { get; private set; } = FuelUnits.DefaultUnit;
        public double Density { get; private set; } = FuelUnits.DefaultDensityKgPerL;
        /// <summary>Vrai dès que le pilote a changé la densité : on ne l'écrase plus au changement d'avion.</summary>
        public bool DensityIsManual { get; private set; }

        public void SetAircraft(string label, FuelStats stats)
        {
            Aircraft = FuelStats.Normalize(label);
            if (!DensityIsManual) Density = DensityFor(stats);
        }

        /// <summary>Densité par défaut de l'avion choisi (Avgas si inconnu).</summary>
        public double DensityFor(FuelStats stats)
        {
            var ft = stats?.FindByLabel(Aircraft);
            return ft != null ? ft.DefaultDensity : FuelUnits.DefaultDensityKgPerL;
        }

        /// <summary>Recalcule la densité par défaut (après le chargement des données du site).</summary>
        public void RefreshDefaultDensity(FuelStats stats)
        {
            if (!DensityIsManual) Density = DensityFor(stats);
        }

        public void SetDeparture(string icao)
        {
            Departure = NormalizeIcao(icao);
            RecomputeDistance();
        }

        public void SetArrival(string icao)
        {
            Arrival = NormalizeIcao(icao);
            RecomputeDistance();
        }

        /// <summary>Distance saisie par le pilote (la destination est souvent inconnue de SimAddon).</summary>
        public void SetManualDistance(double nm)
        {
            DistanceNm = double.IsFinite(nm) && nm > 0 ? nm : 0;
            DistanceIsComputed = false;
        }

        public void SetUnit(string unit)
        {
            if (!FuelUnits.IsKnown(unit)) throw new ArgumentException("Unknown unit: " + (unit ?? "null"));
            Unit = unit;
        }

        public void SetManualDensity(double density)
        {
            if (!double.IsFinite(density) || density <= 0) throw new ArgumentException("Density must be positive.");
            Density = density;
            DensityIsManual = true;
        }

        /// <summary>Revient à la densité par défaut de l'avion.</summary>
        public void ResetDensity(FuelStats stats)
        {
            DensityIsManual = false;
            Density = DensityFor(stats);
        }

        private static string NormalizeIcao(string icao) => (icao ?? "").Trim().ToUpperInvariant();

        /// <summary>
        /// Distance calculée quand les deux aéroports sont connus. Sinon, on garde la distance
        /// saisie à la main ; une distance calculée devenue invalide est effacée.
        /// </summary>
        private void RecomputeDistance()
        {
            var a = Lookup(Departure);
            var b = Lookup(Arrival);
            if (a.HasValue && b.HasValue)
            {
                DistanceNm = FuelCalc.HaversineNm(a.Value.Lat, a.Value.Lon, b.Value.Lat, b.Value.Lon);
                DistanceIsComputed = true;
            }
            else if (DistanceIsComputed)
            {
                DistanceNm = 0;
                DistanceIsComputed = false;
            }
        }

        private (double Lat, double Lon)? Lookup(string icao)
        {
            if (string.IsNullOrEmpty(icao) || AirportLookup == null) return null;
            try
            {
                var p = AirportLookup(icao);
                if (p.HasValue && double.IsFinite(p.Value.Lat) && double.IsFinite(p.Value.Lon)) return p;
            }
            catch
            {
                // liste des aéroports pas encore chargée ou modifiée pendant la lecture
            }
            return null;
        }

        /// <summary>Vrai si l'avion choisi n'est pas dans les données du site (nouvel avion ?).</summary>
        public bool AircraftIsUnknown(FuelStats stats)
        {
            if (Aircraft.Length == 0 || Aircraft.Equals("unknown", StringComparison.OrdinalIgnoreCase)) return false;
            return stats != null && stats.FindByLabel(Aircraft) == null;
        }

        /// <param name="fuelOnBoardKg">Carburant à bord en kg (null ou négatif : inconnu).</param>
        public PlanDisplay Compute(FuelStats stats, double? fuelOnBoardKg = null)
        {
            if (stats == null)
                return new PlanDisplay { Ok = false, Message = "No fuel data yet. Open this tab while connected to the Internet, or click Update." };
            if (!(DistanceNm > 0))
                return new PlanDisplay { Ok = false, Message = "Enter the distance (NM), or the departure and arrival airports." };

            var ft = stats.FindByLabel(Aircraft);
            var choice = FuelCalc.SelectConso(stats, ft);
            if (choice == null)
                return new PlanDisplay { Ok = false, Message = "No flight on the site yet: fuel consumption unknown." };

            FuelResult kg;
            try
            {
                kg = FuelCalc.FuelNeeded(DistanceNm, choice.KgPerNm, choice.KgPerH, ReserveMin);
            }
            catch (ArgumentException ex)
            {
                return new PlanDisplay { Ok = false, Message = ex.Message };
            }

            string message = "";
            if (choice.GlobalFallback)
            {
                message = Aircraft.Length == 0 || Aircraft.Equals("unknown", StringComparison.OrdinalIgnoreCase)
                    ? "No aircraft type selected: average of the whole fleet."
                    : (ft == null
                        ? "'" + Aircraft + "' is unknown on the site: average of the whole fleet."
                        : "No flight yet with '" + Aircraft + "': average of the whole fleet.");
            }
            if (kg.ConsoKgPerH == null)
                message = (message.Length > 0 ? message + " " : "") + "Reserve not computed (no hourly consumption).";

            double Conv(double v) => FuelUnits.ConvertFromKg(v, Unit, Density);
            double? onBoard = fuelOnBoardKg.HasValue && double.IsFinite(fuelOnBoardKg.Value) && fuelOnBoardKg.Value >= 0
                ? Conv(fuelOnBoardKg.Value) : null;
            double total = Conv(kg.TotalKg);
            int totalCeil = (int)Math.Ceiling(total);
            return new PlanDisplay
            {
                Ok = true,
                Message = message,
                Kg = kg,
                Choice = choice,
                Unit = Unit,
                Density = Density,
                Trip = FuelCalc.PyRound(Conv(kg.TripKg), 2),
                Reserve = FuelCalc.PyRound(Conv(kg.ReserveKg), 2),
                Total = FuelCalc.PyRound(total, 2),
                TotalCeil = totalCeil,
                Cost = FuelCalc.EstimatedCost(kg, stats.PrixKg),
                OnBoard = onBoard.HasValue ? FuelCalc.PyRound(onBoard.Value, 1) : null,
                // marge par rapport au total affiché (arrondi au supérieur) : l'écran reste cohérent
                Margin = onBoard.HasValue ? FuelCalc.PyRound(onBoard.Value - totalCeil, 1) : null,
            };
        }
    }
}
