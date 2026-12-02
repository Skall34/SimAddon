using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace FuelPlannerPlugin
{
    /// <summary>Levée quand la réponse du site est absente, illisible ou dans un format inattendu.</summary>
    public class FuelStatsException : Exception
    {
        public FuelStatsException(string message, Exception inner = null) : base(message, inner) { }
    }

    /// <summary>Statistiques de consommation d'un type d'avion (ou de toute la flotte).</summary>
    public sealed class FleetTypeStats
    {
        public int Id { get; init; }
        public string Label { get; init; } = "";
        /// <summary>FLEET_TYPE.type : Monomoteur, Bimoteur, Liner, Helico...</summary>
        public string Category { get; init; } = "";
        public int NbVols { get; init; }
        public double? ConsoKgPerNm { get; init; }
        public double? ConsoKgPerH { get; init; }
        public double DefaultDensity => FuelUnits.DefaultDensity(Category);
    }

    /// <summary>
    /// Réponse de GET /api/api_fuel_stats.php (une seule requête pour tous les types d'avion).
    /// </summary>
    public sealed class FuelStats
    {
        public string GeneratedAt { get; init; }
        /// <summary>Prix du kg de carburant sur le site ("prix_kg", ou "prix_litre" : ancien nom du même champ).</summary>
        public double? PrixKg { get; init; }
        public IReadOnlyList<FleetTypeStats> FleetTypes { get; init; } = Array.Empty<FleetTypeStats>();
        public FleetTypeStats Global { get; init; }

        /// <summary>
        /// Type d'avion dont le libellé correspond (sans tenir compte de la casse ni des espaces autour).
        /// Le libellé vient de FLEET_TYPE.fleet_type, comme Avion.Designation dans SimAddon.
        /// </summary>
        public FleetTypeStats FindByLabel(string label)
        {
            string key = Normalize(label);
            if (key.Length == 0) return null;
            foreach (var ft in FleetTypes)
            {
                if (string.Equals(Normalize(ft.Label), key, StringComparison.OrdinalIgnoreCase)) return ft;
            }
            return null;
        }

        public static string Normalize(string label) => (label ?? "").Trim();

        /// <summary>Longueur maximale d'un message d'erreur du site recopié à l'écran.</summary>
        public const int MaxErrorLength = 200;
        /// <summary>Bornes de plausibilité (un A380 consomme environ 25 kg/NM et 12 000 kg/h) : au-delà, valeur ignorée.</summary>
        public const double MaxConsoKgPerNm = 1000;
        public const double MaxConsoKgPerH = 100000;

        /// <summary>
        /// Lit et valide le JSON du site. Lève FuelStatsException si :
        /// JSON illisible, champ "error", "fleet_types" absent, unité de carburant autre que kg.
        /// </summary>
        public static FuelStats Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new FuelStatsException("Empty response.");
            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(json);
            }
            catch (JsonException ex)
            {
                throw new FuelStatsException("Unreadable response (invalid JSON).", ex);
            }
            using (doc)
            {
                return FromElement(doc.RootElement);
            }
        }

        public static FuelStats FromElement(JsonElement root)
        {
            if (root.ValueKind != JsonValueKind.Object) throw new FuelStatsException("Unexpected response (not a JSON object).");
            if (root.TryGetProperty("error", out var err))
            {
                string msg = err.ValueKind == JsonValueKind.String ? err.GetString() : err.ToString();
                if (msg != null && msg.Length > MaxErrorLength) msg = msg.Substring(0, MaxErrorLength) + "...";
                throw new FuelStatsException("The site returned an error: " + msg);
            }
            if (!root.TryGetProperty("fleet_types", out var fts) || fts.ValueKind != JsonValueKind.Array)
                throw new FuelStatsException("Unexpected response: 'fleet_types' is missing.");

            string fuelUnit = null;
            if (root.TryGetProperty("units", out var units) && units.ValueKind == JsonValueKind.Object
                && units.TryGetProperty("fuel", out var fu) && fu.ValueKind == JsonValueKind.String)
                fuelUnit = fu.GetString();
            if (fuelUnit != "kg")
                throw new FuelStatsException("Fuel unit '" + (fuelUnit ?? "none") + "' received, 'kg' expected.");

            var list = new List<FleetTypeStats>();
            foreach (var ft in fts.EnumerateArray())
            {
                if (ft.ValueKind != JsonValueKind.Object) continue;
                int? id = GetInt(ft, "id");
                if (id == null) continue;
                string label = GetString(ft, "label");
                list.Add(new FleetTypeStats
                {
                    Id = id.Value,
                    Label = string.IsNullOrWhiteSpace(label) ? "Fleet #" + id.Value : label,
                    Category = GetString(ft, "type") ?? "",
                    NbVols = GetInt(ft, "nb_vols") ?? 0,
                    ConsoKgPerNm = Plausible(GetDouble(ft, "conso_kg_per_nm"), MaxConsoKgPerNm),
                    ConsoKgPerH = Plausible(GetDouble(ft, "conso_kg_per_h"), MaxConsoKgPerH),
                });
            }

            FleetTypeStats global = null;
            if (root.TryGetProperty("global", out var g) && g.ValueKind == JsonValueKind.Object)
            {
                global = new FleetTypeStats
                {
                    Id = 0,
                    Label = "",
                    NbVols = GetInt(g, "nb_vols") ?? 0,
                    ConsoKgPerNm = Plausible(GetDouble(g, "conso_kg_per_nm"), MaxConsoKgPerNm),
                    ConsoKgPerH = Plausible(GetDouble(g, "conso_kg_per_h"), MaxConsoKgPerH),
                };
            }

            return new FuelStats
            {
                GeneratedAt = GetString(root, "generated_at"),
                PrixKg = GetDouble(root, "prix_kg") ?? GetDouble(root, "prix_litre"),
                FleetTypes = list,
                Global = global,
            };
        }

        private static double? Plausible(double? v, double max) => v.HasValue && v.Value > 0 && v.Value <= max ? v : null;

        private static string GetString(JsonElement e, string name)
        {
            if (!e.TryGetProperty(name, out var v)) return null;
            return v.ValueKind switch
            {
                JsonValueKind.String => v.GetString(),
                JsonValueKind.Number => v.GetRawText(),
                _ => null,
            };
        }

        /// <summary>Nombre (ou texte numérique) fini ; null sinon (null JSON, NaN, texte, objet...).</summary>
        private static double? GetDouble(JsonElement e, string name)
        {
            if (!e.TryGetProperty(name, out var v)) return null;
            double d;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out d)) return double.IsFinite(d) ? d : null;
            if (v.ValueKind == JsonValueKind.String
                && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                return double.IsFinite(d) ? d : null;
            return null;
        }

        private static int? GetInt(JsonElement e, string name)
        {
            double? d = GetDouble(e, name);
            if (d == null || d.Value < int.MinValue || d.Value > int.MaxValue) return null;
            return (int)Math.Round(d.Value);
        }
    }
}
