using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

namespace SimDataManager
{
    public class  MissionsPhpList
    {
        public bool success;
        public List<Dictionary<string, string>> missions;
    }

    public class Mission
    {
        public int Index { get; set; }
        public string Libelle { get; set; }
        public int Active { get; set; }
        public int EstControle { get; set; }
        /// <summary>Types d'appareils autorisés (CSV, '*' = tous). "*" si le serveur ne renvoie pas le champ.</summary>
        public string TypesAutorises { get; set; } = "*";

        /// <summary>
        /// Mission au lancement de l'ACARS (dernière immat restaurée) : la mission de contrôle si
        /// l'avion doit la faire (ControleAFaire=1), sinon aucune : le pilote choisit
        /// (« Choisir votre mission »). Plus de mission par défaut (JF, 04/12/2026 : c'était
        /// « Convoyage », première par ordre alphabétique). La ligne régulière est posée à part,
        /// quand une réservation est acceptée.
        /// </summary>
        public static Mission Initiale(Avion avion, IEnumerable<Mission> missions)
        {
            if (avion == null || missions == null || avion.ControleAFaire != 1) return null;
            return missions.FirstOrDefault(m => m.EstControle == 1);
        }

        /// <summary>
        /// Mission à conserver après un changement d'immatriculation : la mission de contrôle
        /// n'est posée automatiquement que pour un avion en attente de contrôle (ControleAFaire=1).
        /// Si l'utilisateur change d'avion pour un appareil qui n'est PAS en attente de contrôle,
        /// la mission est vidée (le pilote la choisit) ; dans tous les autres cas elle est inchangée.
        /// </summary>
        public static Mission ApresChangementAvion(Mission courante, Avion nouvelAvion, IEnumerable<Mission> toutes)
        {
            if (courante != null && courante.EstControle == 1
                && (nouvelAvion == null || nouvelAvion.ControleAFaire != 1))
            {
                return null;
            }
            return courante;
        }

        // comparaison par libellé (et non par référence) : indispensable pour que
        // ComboBox.Items.Contains() retrouve la mission après un rechargement de la liste
        public override bool Equals(object obj)
        {
            if (obj == null) return false;
            Mission objAsMission = obj as Mission;
            if (objAsMission == null) return false;
            return this.Libelle == objAsMission.Libelle;
        }

        public override int GetHashCode()
        {
            return Libelle != null ? Libelle.GetHashCode() : 0;
        }

        public static async Task<List<Mission>> FetchMissionsFromSheet(HttpClient client, string BASEURL, string token, string planeType = null)
        {
            bool success = false;
            int nbRetry = 0;
            int result = 0;
            string url = BASEURL + "/api/api_getMissions.php?session_token="+Uri.EscapeDataString(token);
            // si un type d'appareil est précisé, ne récupérer que les missions compatibles
            if (!string.IsNullOrEmpty(planeType))
            {
                url += "&type=" + Uri.EscapeDataString(planeType);
            }
            List<Mission> missions = null;
            UrlDeserializer dataReader = new UrlDeserializer(client, url);
            while ((!success)&&(nbRetry<3))
            {
                try
                {
                    missions = await dataReader.FetchMissionsDataAsync();
                    if ((missions == null)||(missions.Count==0))
                    {
                        throw new System.Exception("Missions data is null");
                    }
                    success = true;
                }
                catch{
                    success = false;
                    //wait and retry
                    System.Threading.Thread.Sleep(1000);
                    nbRetry++;
                }
            }
            return missions;
        }

        public bool IsSelectable(bool IsReserved)
        {
            //a mission is selectable if active = 1 or reserved
            if ((Active == 2)&&(!IsReserved)) return false;
            return true;
        }

    }
}
