#nullable enable
// Sonde de gel de l'interface (JF, 12/12/2026) : logique pure, sans thread ni Windows,
// testée dans tests/SimDataManager.Tests/SondeGelTests.cs. Le mécanisme est dans SondeGel.cs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace SimDataManager.Diagnostic
{
    /// <summary>
    /// Décide, à partir du temps d'attente d'un battement posté au thread de l'interface,
    /// quand faire une capture, quand un gel commence et finit, et compte les petits hoquets.
    /// </summary>
    public sealed class DetecteurGel
    {
        public TimeSpan SeuilGel { get; init; } = TimeSpan.FromSeconds(1);
        public TimeSpan SeuilHoquet { get; init; } = TimeSpan.FromMilliseconds(250);
        public TimeSpan IntervalleResume { get; init; } = TimeSpan.FromMinutes(10);
        /// <summary>Capture qui déclenche le dump (3 = 10 s de gel par défaut).</summary>
        public int CaptureDuDump { get; init; } = 3;

        private bool _enGel;
        private int _prochaineCapture;
        private int _nbHoquets;
        private TimeSpan _pireHoquet;
        private DateTime _dernierResume = DateTime.MinValue;

        public bool EnGel => _enGel;
        public int NbHoquets => _nbHoquets;

        /// <summary>Seuil de la capture n : 1 s, 3 s, 5 s, 10 s, puis toutes les 15 s.</summary>
        public static TimeSpan SeuilCapture(int n) => n switch
        {
            0 => TimeSpan.FromSeconds(1),
            1 => TimeSpan.FromSeconds(3),
            2 => TimeSpan.FromSeconds(5),
            3 => TimeSpan.FromSeconds(10),
            _ => TimeSpan.FromSeconds(10 + 15 * (n - 3)),
        };

        /// <summary>Battement toujours pas traité après <paramref name="attente"/> : captures à faire.</summary>
        public List<int> EnAttente(TimeSpan attente)
        {
            var captures = new List<int>();
            while (attente >= SeuilCapture(_prochaineCapture))
            {
                _enGel = true;
                captures.Add(_prochaineCapture++);
            }
            return captures;
        }

        /// <summary>
        /// Battement traité après <paramref name="latence"/>. Renvoie la durée du gel s'il y en a eu un
        /// (y compris un gel court que la surveillance n'a pas vu passer le seuil), sinon null.
        /// </summary>
        public TimeSpan? Traite(TimeSpan latence)
        {
            bool gel = _enGel || latence >= SeuilGel;
            _enGel = false;
            _prochaineCapture = 0;
            if (gel) return latence;
            if (latence >= SeuilHoquet)
            {
                _nbHoquets++;
                if (latence > _pireHoquet) _pireHoquet = latence;
            }
            return null;
        }

        /// <summary>Résumé des hoquets toutes les <see cref="IntervalleResume"/> (null s'il n'y a rien à dire).</summary>
        public string? ResumeHoquets(DateTime maintenant)
        {
            if (_dernierResume == DateTime.MinValue) { _dernierResume = maintenant; return null; }
            if (maintenant - _dernierResume < IntervalleResume) return null;
            _dernierResume = maintenant;
            if (_nbHoquets == 0) return null;
            string r = $"hoquets des {IntervalleResume.TotalMinutes:0} dernières minutes : {_nbHoquets} "
                     + $"entre {SeuilHoquet.TotalMilliseconds:0} ms et {SeuilGel.TotalSeconds:0} s, "
                     + $"le pire {_pireHoquet.TotalMilliseconds:0} ms";
            _nbHoquets = 0;
            _pireHoquet = TimeSpan.Zero;
            return r;
        }

        /// <summary>Lecture du temps processeur pris par l'interface pendant une durée.</summary>
        public static string Interpreter(double cpuPourcent) =>
            cpuPourcent >= 70 ? "l'interface CALCULAIT"
            : cpuPourcent <= 20 ? "l'interface ATTENDAIT (simulateur, disque, réseau ou verrou)"
            : "l'interface calculait et attendait";
    }

    /// <summary>
    /// Étape en cours sur le thread de l'interface, lue par la sonde pendant un gel.
    /// Écrite par le thread de l'interface, lue par le thread de la sonde.
    /// </summary>
    public static class EtapesInterface
    {
        private static volatile string? _etape;
        private static long _debut;

        public static void Debut(string nom)
        {
            Volatile.Write(ref _debut, Stopwatch.GetTimestamp());
            _etape = nom;
        }

        public static void Fin() => _etape = null;

        /// <summary>« nom (depuis 1,2 s) », ou null si le thread n'est dans aucune étape mesurée.</summary>
        public static string? Courante()
        {
            string? e = _etape;
            if (e == null) return null;
            double s = Stopwatch.GetElapsedTime(Volatile.Read(ref _debut)).TotalSeconds;
            return $"{e} (depuis {s.ToString("0.0", CultureInfo.GetCultureInfo("fr-FR"))} s)";
        }
    }

    /// <summary>
    /// Chronomètre des étapes de TimerMain_Tick. Une ligne n'est produite que si le passage est lent.
    /// </summary>
    public sealed class ChronoTick
    {
        private readonly Func<long> _horloge;
        private readonly double _ticksParMs;
        private readonly List<(string nom, double ms)> _etapes = new();
        private string? _nomCourant;
        private long _debutEtape, _debutTick;
        private int _profondeur;   // TimerMain_Tick imbriqué (dialogue ouvert pendant un passage)

        public ChronoTick() : this(Stopwatch.GetTimestamp, Stopwatch.Frequency) { }

        public ChronoTick(Func<long> horloge, long frequence)
        {
            _horloge = horloge;
            _ticksParMs = frequence / 1000.0;
        }

        public void Commencer()
        {
            // Un passage imbriqué dans un autre n'est pas mesuré : il fausserait celui qui l'entoure.
            if (++_profondeur > 1) return;
            _etapes.Clear();
            _nomCourant = null;
            _debutTick = _horloge();
        }

        public void Etape(string nom)
        {
            if (_profondeur > 1) return;
            long t = _horloge();
            if (_nomCourant != null) _etapes.Add((_nomCourant, (t - _debutEtape) / _ticksParMs));
            _nomCourant = nom;
            _debutEtape = t;
            EtapesInterface.Debut(nom);
        }

        /// <summary>Ligne à écrire si le passage a duré au moins <paramref name="seuilMs"/>, sinon null.</summary>
        public string? Terminer(double seuilMs = 500)
        {
            if (_profondeur > 1) { _profondeur--; return null; }
            _profondeur = 0;
            long t = _horloge();
            if (_nomCourant != null) _etapes.Add((_nomCourant, (t - _debutEtape) / _ticksParMs));
            _nomCourant = null;
            EtapesInterface.Fin();
            double total = (t - _debutTick) / _ticksParMs;
            if (total < seuilMs) return null;
            var detail = _etapes.Where(e => e.ms >= 20).OrderByDescending(e => e.ms)
                                .Select(e => $"{e.nom} {e.ms:0} ms");
            return $"Tick lent ({total:0} ms) : {string.Join(", ", detail)}";
        }
    }
}
