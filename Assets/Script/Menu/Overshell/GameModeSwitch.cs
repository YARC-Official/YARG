using YARG.Core;
using YARG.Core.Game;
using YARG.Menu.Filters;
using YARG.Menu.ProfileList;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Changes a joining player's game mode and keeps it consistent with their controller.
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

                Set(player, mode);
                ProfileSettingsCatalog.ApplyGameModeDefaults(profile, mode);
                FiltersMenu.ResetIntensityFiltersForProfile(profile);
                return;
            }
        }

        internal static bool IsControllerlessClickJoin(CardModel card)
        {
            var player = card.Player;
            return card.Join.Device == null && !player.Profile.IsBot && !player.DeviceInfo.HasControllerAssigned;
        }

        internal static void Set(YargPlayer player, GameMode mode)
        {
            var profile = player.Profile;
            if (profile.GameMode == mode)
            {
                return;
            }

            if (mode == GameMode.Vocals)
                VocalProfileMigration.SelectVocals(profile);
            else
                profile.GameMode = mode;
            player.DeviceInfo.RefreshGameMode();
            PlayerContainer.NotifyProfileChanged(profile);
        }
    }
}
