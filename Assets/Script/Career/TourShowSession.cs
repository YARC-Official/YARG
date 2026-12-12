using System.Linq;
using YARG.Core.Game;
using YARG.Core.Logging;
using YARG.Player;

namespace YARG.Career
{
    /// <summary>
    /// Applies a career song's show rules (<see cref="TourShowRules"/>) to the play, and only to the play.
    ///
    /// Modifiers go on as session modifiers (<see cref="YargProfile.ApplySessionModifiers"/>): they change what
    /// gameplay reads (<see cref="YargProfile.CurrentModifiers"/>) but not the selection saved with the profile,
    /// which is all that is ever written to disk. So quitting the song, or closing the game in the middle of it,
    /// cannot leave them on anyone's profile. They are dropped again when the career menu opens, when a show ends,
    /// and by the instrument select itself (which starts every selection from the saved modifiers). The song
    /// speed only changes <c>GlobalVariables.State.SongSpeed</c>, which is reset after every song outside a show.
    /// </summary>
    public static class TourShowSession
    {
        private static bool _applied;

        /// <summary>
        /// Called by the instrument select right before gameplay loads. Does nothing unless a career song
        /// whose show has show rules is being started.
        /// </summary>
        public static void Apply()
        {
            var context = GlobalVariables.State.CurrentCareer;
            if (context is null)
            {
                return;
            }

            var tour = CareerBands.AllTours().FirstOrDefault(c => c.Id == context.TourId);
            var show = tour?.Shows.FirstOrDefault(t => t.Id == context.ShowId);
            if (!TourShowRules.HasRules(show))
            {
                return;
            }

            GlobalVariables.State.SongSpeed = TourShowRules.SongSpeed(show, GlobalVariables.State.SongSpeed);

            var forced = TourShowRules.ForcedModifiers(show);
            if (forced == Modifier.None)
            {
                return;
            }

            foreach (var player in PlayerContainer.Players)
            {
                if (player.SittingOut)
                {
                    continue;
                }

                var profile = player.Profile;
                var (possible, _) = profile.GameMode.PossibleModifiers(profile.CurrentInstrument);
                var modifiers = TourShowRules.PlayerModifiers(profile.CurrentModifiers, forced, possible);
                if (modifiers == profile.CurrentModifiers)
                {
                    continue;
                }

                // ApplySessionModifiers copies from a profile; a scratch one carries the set.
                var session = new YargProfile();
                foreach (var modifier in TourShowRules.Flags(modifiers))
                {
                    session.AddSingleModifier(modifier);
                }

                profile.ApplySessionModifiers(session);
                _applied = true;
            }

            YargLogger.LogFormatInfo<string, float>("Career: show rules of '{0}' applied (song speed {1}).", show.Name,
                GlobalVariables.State.SongSpeed);
        }

        /// <summary>
        /// Puts every player's own modifiers back, if show rules changed them.
        /// </summary>
        public static void Restore()
        {
            if (!_applied)
            {
                return;
            }

            _applied = false;
            foreach (var player in PlayerContainer.Players)
            {
                player.Profile.RestoreSavedModifiers();
            }
        }
    }
}
