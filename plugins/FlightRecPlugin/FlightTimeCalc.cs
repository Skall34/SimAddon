using System;

namespace FlightRecPlugin
{
    /// <summary>
    /// Durée du vol envoyée au site (champ flight_time_seconds) : arrivée - départ,
    /// moins le temps passé en pause dans le simulateur.
    /// Le site l'utilise à la place de son propre calcul (heures sans secondes,
    /// pauses comptées) et la plafonne à arrivée - départ + 2 min.
    /// </summary>
    public static class FlightTimeCalc
    {
        /// <summary>
        /// Durée du vol en secondes, sans les pauses. Si l'arrivée est avant ou égale
        /// au départ, elle est prise le lendemain (même règle que le site).
        /// Retourne null si la durée n'est pas calculable (heures absentes, résultat nul ou négatif) :
        /// le champ n'est alors pas envoyé et le site garde son calcul.
        /// </summary>
        public static int? FlightSecondsWithoutPause(DateTime departure, DateTime arrival, TimeSpan pause)
        {
            if (departure == DateTime.UnixEpoch || arrival == DateTime.UnixEpoch)
                return null;
            if (departure == DateTime.MinValue || arrival == DateTime.MinValue)
                return null;

            TimeSpan span = arrival - departure;
            if (span <= TimeSpan.Zero)
                span += TimeSpan.FromDays(1);
            // au-delà d'une journée, les heures ont été modifiées à la main : on laisse faire le site
            if (span > TimeSpan.FromDays(1))
                return null;

            if (pause < TimeSpan.Zero)
                pause = TimeSpan.Zero;

            double seconds = Math.Round((span - pause).TotalSeconds);
            if (seconds <= 0)
                return null;
            return (int)seconds;
        }

        /// <summary>
        /// Pause totale à la fin du vol : pauses terminées + pause encore en cours
        /// (fin de vol détectée ou forcée pendant que le simulateur est en pause).
        /// </summary>
        public static TimeSpan TotalPause(TimeSpan finishedPauses, bool isPaused, DateTime pauseStart, DateTime now)
        {
            TimeSpan total = finishedPauses;
            if (isPaused && now > pauseStart)
                total += now - pauseStart;
            return total < TimeSpan.Zero ? TimeSpan.Zero : total;
        }
    }
}
