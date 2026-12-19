namespace YARG.Core.Game
{
    /// <summary>
    /// The saved binding context a live vocal profile came from.
    /// </summary>
    public enum VocalBindingOrigin : byte
    {
        New = 0,
        LegacyVocals15 = 1,
        LegacyParty16 = 2,
    }

    public static class VocalProfileMigration
    {
        public static void SelectVocals(YargProfile profile)
        {
            if (profile.GameMode is GameMode.Vocals or GameMode.PartyVocals)
            {
                NormalizeLive(profile);
                return;
            }

            if (profile.VocalBindingOrigin is null)
            {
                profile.VocalBindingOrigin = VocalBindingOrigin.New;
                profile.PartyVocalsChartPreference = PartyVocalsChartPreference.Harmony;
            }
            SetUnifiedInstrument(profile);
        }

        public static bool NormalizeLive(YargProfile profile)
        {
            if (profile.GameMode is not (GameMode.Vocals or GameMode.PartyVocals) ||
                (profile.HasUnifiedVocalInstrument && profile.PreferredInstrument == Instrument.PartyVocals &&
                    profile.LegacyVocalInstrument == null))
            {
                return false;
            }

            var previous = profile.LegacyVocalInstrument ?? PriorInstrument(profile);
            profile.PartyVocalsChartPreference = previous switch
            {
                Instrument.Vocals => PartyVocalsChartPreference.Solo,
                Instrument.Harmony => PartyVocalsChartPreference.Harmony,
                _ => profile.PartyVocalsChartPreference,
            };
            profile.VocalBindingOrigin ??= profile.GameMode == GameMode.PartyVocals
                ? VocalBindingOrigin.LegacyParty16
                : VocalBindingOrigin.New;
            SetUnifiedInstrument(profile);
            return true;
        }

        // Capture from JSON before any old mode or preference normalization.
        internal static bool CaptureLegacyOrigin(YargProfile profile)
        {
            if (profile.GameMode is not (GameMode.Vocals or GameMode.PartyVocals) ||
                profile.VocalBindingOrigin is VocalBindingOrigin.New or VocalBindingOrigin.LegacyVocals15 or VocalBindingOrigin.LegacyParty16)
            {
                return false;
            }

            profile.VocalBindingOrigin = profile.GameMode == GameMode.PartyVocals
                ? VocalBindingOrigin.LegacyParty16
                : VocalBindingOrigin.LegacyVocals15;
            profile.LegacyVocalInstrument = PriorInstrument(profile);
            return true;
        }

        private static Instrument PriorInstrument(YargProfile profile)
        {
            return profile.PreferredInstrument is Instrument.Vocals or Instrument.Harmony or Instrument.PartyVocals
                ? profile.PreferredInstrument
                : profile.CurrentInstrument;
        }

        private static void SetUnifiedInstrument(YargProfile profile)
        {
            profile.GameMode = GameMode.Vocals;
            profile.CurrentInstrument = Instrument.PartyVocals;
            profile.PreferredInstrument = Instrument.PartyVocals;
            profile.LegacyVocalInstrument = null;
        }
    }
}