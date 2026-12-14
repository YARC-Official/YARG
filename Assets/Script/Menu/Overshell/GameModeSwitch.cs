using YARG.Core;
using YARG.Core.Game;
using YARG.Menu.Filters;
using YARG.Menu.ProfileList;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Changes a player's game mode together with the mode's profile defaults, keeps it consistent with their
    /// controller, and announces a finished change of the player's part.
    /// </summary>
    internal static class GameModeSwitch
    {
        internal static void SyncToController(YargPlayer player)
        {
            if (!NeedsControllerMode(player))
            {
                return;
            }

            var profile = player.Profile;
            foreach (var mode in ProfileSettingsCatalog.GAME_MODES)
            {
                if (mode == GameMode.Vocals)
                {
                    continue;
                }

                if (!player.DeviceInfo.HasGameplayBindingsForMode(mode))
                {
                    continue;
                }

                Switch(player, mode);
                AnnouncePartChanged(profile);
                return;
            }
        }

        private static bool NeedsControllerMode(YargPlayer player)
        {
            var profile = player.Profile;
            var deviceInfo = player.DeviceInfo;

            if (profile.IsBot || !deviceInfo.HasControllerAssigned)
            {
                return false;
            }

            if (deviceInfo.HasGameplayBindingsForMode(profile.GameMode))
            {
                return false;
            }

            bool vocalWithMic = profile.GameMode == GameMode.Vocals && deviceInfo.HasMicrophoneAssigned;
            return !vocalWithMic;
        }

        internal static bool Switch(YargPlayer player, GameMode mode)
        {
            var profile = player.Profile;
            if (profile.GameMode == mode)
            {
                return false;
            }

            ProfileSettingsCatalog.ApplyGameModeDefaults(profile, mode);
            player.DeviceInfo.RefreshGameMode();
            return true;
        }

        internal static void AnnouncePartChanged(YargProfile profile)
        {
            FiltersMenu.ResetIntensityFiltersForProfile(profile);
            PlayerContainer.NotifyProfileChanged(profile);
        }
    }
}
