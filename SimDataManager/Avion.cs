using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

namespace SimDataManager
{
    public class AvionsPhpList
    {
        public bool success;
        public List<Dictionary<string, string>> immats;
    }

    public class Avion : IEquatable<Avion>, IComparable<Avion>
    {
        public int Index { get; set; }
        public string ICAO { get; set; }
        public string Type { get; set; }
        public string Designation { get; set; }
        public string Immat { get; set; }
        public string Localisation { get; set; }
        public string Hub { get; set; }
        public int CoutHoraire { get; set; }
        public int Etat { get; set; }
        public int MaintenanceStatus { get; set; }
        public PlaneStatus Status { get; set; }
        public string Horametre { get; set; }
        public string DernierUtilisateur { get; set; }
        public string ReservedBy { get; set; }
        public int EnVol {  get; set; }
        public int Reserved { get; set; }
        public int ControleAFaire { get; set; }

        public string visibleName {             
            get
            {
                return Immat + " (" + Designation + ")";
            }
        }
        //public const int StatusDisponible = 0;
        //public const int StatusMaintenance = 1;
        //public const int StatusMaintenance2 = 2;
        //public const int StatusReserve = 3; // pour réservé

        public enum PlaneStatus
        {
            Disponible = 0, //soit dispo
            Maintenance = 1, //soit en maintenance
            Maintenance2 = 2, //soit en maintenance longue
            Reserved = 3 //soit déja en vol, soit réservé par qqun
        }

        public override bool Equals(object obj)
        {
            if (obj == null) return false;
            Avion objAsAvion = obj as Avion;
            if (objAsAvion == null) return false;
            // comparaison par immatriculation (et non par référence) :
            // indispensable pour que ComboBox.Items.Contains() retrouve l'avion
            // après un rechargement de la liste (nouvelles instances)
            return this.Equals(objAsAvion);
        }

        public bool Equals(Avion obj)
        {
            if (obj == null) return false;
            return (this.Immat.Equals(obj.Immat));
        }

        public override int GetHashCode()
        {
            return Immat != null ? Immat.GetHashCode() : 0;
        }

        public int CompareTo(Avion other)
        {
            // A null value means that this object is greater.
            if (other == null)
                return 1;
            else
                if (this.Immat == null)
            {
                return -1;
            }
            else
            {
                return this.Immat.CompareTo(other.Immat);
            }
        }

        public int SortByNameAscending(string name1, string name2)
        {

            return name1.CompareTo(name2);
        }

        public static async Task<List<Avion>> FetchAvionsFromSheet(HttpClient client, string BASEURL,string token, string mission = null)
        {
            bool success = false;
            int nbRetry = 0;
            string url = BASEURL + "/api/api_getFlotte.php?session_token=" + Uri.EscapeDataString(token);
            // si une mission est précisée, ne récupérer que les avions habilités pour cette mission
            if (!string.IsNullOrEmpty(mission))
            {
                url += "&mission=" + Uri.EscapeDataString(mission);
            }
            List<Avion> avions = null;
            // Retry logic to handle transient errors
            UrlDeserializer dataReader = new UrlDeserializer(client, url);
            while ((!success)&&(nbRetry<3)) { 
                try
                {
                    avions = await dataReader.FetchAvionsDataAsync();
                    // avec un filtre mission, une liste vide est valide (aucun avion habilité pour cette mission)
                    if ((avions == null)||((avions.Count==0)&&(string.IsNullOrEmpty(mission))))
                    {
                        throw new Exception("Planes list is empty");
                    }
                    success = true;
                }
                catch (Exception ex)
                {
                    Console.WriteLine("Erreur lors de la récupération des avions : " + ex.Message);
                    await Task.Delay(1000); // Attendre 2 secondes avant de réessayer
                    nbRetry++;
                }
            }

            foreach(Avion avion in avions)
            {
                avion.Status = PlaneStatus.Disponible; // Par défaut, l'avion est disponible

                if ((avion.EnVol != 0)||(avion.Reserved!=0))
                {
                    avion.Status = PlaneStatus.Reserved; // Indiquer que l'avion est en vol ou réservé
                }
                if (avion.MaintenanceStatus == 1)
                {
                    avion.Status = PlaneStatus.Maintenance; // Indiquer que l'avion est en maintenance
                }
                if (avion.MaintenanceStatus == 2)
                {
                    avion.Status = PlaneStatus.Maintenance2; // Indiquer que l'avion est en maintenance longue (crash)
                }
            }
            return avions;
        }

        //update the list of avions with their status (reserved, in flight, maintenance, available)
        public static async Task UpdateAvionsStatus(HttpClient client, List<Avion> avions, string BASEURL, string token)
        {
            //fecth the list of planes from the database
            string url = BASEURL + "/api/api_getFlotte.php?session_token=" + Uri.EscapeDataString(token);
            UrlDeserializer dataReader = new UrlDeserializer(client, url);
            List<Avion> planesInDB = await dataReader.FetchAvionsDataAsync();

            foreach (Avion avion in avions)
            {
                //find the corresponding plane in the database
                Avion planeInDB = planesInDB.Find(p => p.Immat == avion.Immat);
                if (planeInDB != null)
                {
                    //copy the plane in DB properties to the current plane
                    avion.Etat = planeInDB.Etat;
                    avion.MaintenanceStatus = planeInDB.MaintenanceStatus;
                    avion.EnVol = planeInDB.EnVol;
                    avion.Reserved = planeInDB.Reserved;
                    avion.ReservedBy = planeInDB.ReservedBy;
                    // vol de contrôle post-maintenance : le site lève ou pose le flag pendant que
                    // SimAddon tourne (avant le 16/12/2026, jamais relu : mission de contrôle restée
                    // imposée après un vol de contrôle accepté, vol suivant refusé)
                    avion.ControleAFaire = planeInDB.ControleAFaire;
                    //update the status
                    if ((avion.EnVol != 0) || (avion.Reserved != 0))
                    {
                        avion.Status = PlaneStatus.Reserved; // Indiquer que l'avion est en vol ou réservé
                    }
                    else if (avion.MaintenanceStatus == 1)
                    {
                        avion.Status = PlaneStatus.Maintenance; // Indiquer que l'avion est en maintenance
                    }
                    else if (avion.MaintenanceStatus == 2)
                    {
                        avion.Status = PlaneStatus.Maintenance2; // Indiquer que l'avion est en maintenance longue (crash)
                    }
                    else
                    {
                        avion.Status = PlaneStatus.Disponible; // Par défaut, l'avion est disponible
                    }
                }
            }
        }

        /// <summary>Reprend l'état lu sur le site (<paramref name="lu"/>, statut déjà calculé).</summary>
        public void ReprendreEtat(Avion lu)
        {
            Etat = lu.Etat;
            MaintenanceStatus = lu.MaintenanceStatus;
            EnVol = lu.EnVol;
            Reserved = lu.Reserved;
            ReservedBy = lu.ReservedBy;
            DernierUtilisateur = lu.DernierUtilisateur;
            ControleAFaire = lu.ControleAFaire;
            Status = lu.Status;
        }

        /// <summary>
        /// Vol accepté par le site : s'il portait la mission de contrôle, le site a remis l'avion en
        /// service (controle_a_faire = 0, marquerControleEffectue côté site). On fait de même dans la
        /// flotte de SimAddon sans attendre la relecture, sinon la mission de contrôle reste imposée
        /// au vol suivant et le site le refuse (SKY2802, 16/12/2026).
        /// Retourne l'avion mis à jour, ou null si rien ne change.
        /// </summary>
        public static Avion ControleEffectue(IEnumerable<Avion> avions, string immat, string missionLibelle, IEnumerable<Mission> missions)
        {
            if (avions == null || missions == null || string.IsNullOrEmpty(immat) || string.IsNullOrEmpty(missionLibelle)) return null;
            if (!missions.Any(m => m.Libelle == missionLibelle && m.EstControle == 1)) return null;
            Avion avion = avions.FirstOrDefault(a => a.Immat == immat);
            if (avion == null || avion.ControleAFaire != 1) return null;
            avion.ControleAFaire = 0;
            return avion;
        }

        public bool IsSelectable(string currentCallsign, ReservationMgr.ReservationStatus resaStatus)
        {
            // Un avion est sélectionnable s'il est disponible ou s'il est réservé par le currentCallsign avec une réservation acceptée
            if (Status == Avion.PlaneStatus.Disponible) return true;

            if ((Status == Avion.PlaneStatus.Reserved) && (ReservedBy == currentCallsign) &&
                (resaStatus== ReservationMgr.ReservationStatus.Accepted)) return true;
            return false;
        }
    }
}
