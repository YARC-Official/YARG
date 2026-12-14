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
            var profile = player.Profile;
            var deviceInfo = player.DeviceInfo;
            if (profile.IsBot || !deviceInfo.HasControllerAssigned || deviceInfo.HasGameplayBindingsForMode(profile.GameMode) ||
                (profile.GameMode == GameMode.Vocals && deviceInfo.HasMicrophoneAssigned))
            {
                return;
            }

            foreach (var mode in ProfileSettingsCatalog.GAME_MODES)
            {
                if (mode == GameMode.Vocals || !deviceInfo.HasGameplayBindingsForMode(mode))
                {
                    continue;
                }

                Switch(player, mode);
                AnnouncePartChanged(profile);
                return;
            }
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
