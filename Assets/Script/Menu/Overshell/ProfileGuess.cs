using System.Collections.Generic;
using System.Linq;
using UnityEngine.InputSystem;
using YARG.Core.Game;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Guesses which free profile a joining player wants, so the profile picker can open on it.
    /// It never assigns the profile; the player still has to pick it.
    /// </summary>
    internal sealed class ProfileGuess
    {
        private readonly Game _game;

        public ProfileGuess(Game game)
        {
            _game = game;
        }

        public YargProfile For(InputDevice joinDevice)
        {
            var freeDropOuts = SeatMemory.DropOutsNewestFirst
                .Where(dropOut => _game.IsFreeProfile(dropOut.Profile))
                .ToList();
            var controllerProfile = joinDevice == null ? null : ForController(joinDevice, freeDropOuts);
            return controllerProfile ?? freeDropOuts.FirstOrDefault()?.Profile ?? MostRecentFreePerson();
        }

        private YargProfile ForController(InputDevice controller, List<DroppedProfile> freeDropOuts)
        {
            var lastToUseIt = freeDropOuts.FirstOrDefault(dropOut => dropOut.UsedController(controller));
            if (lastToUseIt != null)
            {
                return lastToUseIt.Profile;
            }

            var saved = _game.ProfileForDevice(controller);
            bool savedPlayerDroppedOut = freeDropOuts.Any(dropOut => dropOut.Profile == saved);
            bool onlyOthersDroppedOut = freeDropOuts.Count > 0 && !savedPlayerDroppedOut;
            return onlyOthersDroppedOut ? null : saved;
        }

        private YargProfile MostRecentFreePerson() =>
            _game.Profiles
                .Where(profile => !profile.IsBot && _game.IsFreeProfile(profile))
                .OrderByDescending(profile => profile.LastUsed)
                .FirstOrDefault();
    }
}
