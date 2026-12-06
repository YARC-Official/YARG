using UnityEngine;
using UnityEngine.AddressableAssets;
using YARG.Core.Engine.Vocals;
using YARG.Helpers.Extensions;

namespace YARG.Menu.ScoreScreen
{
    public class VocalsScoreCard : ScoreCard<VocalsStats>
    {
        public override Sprite GetInstrumentSprite()
        {
            var instrument = Player.VocalSession?.SourceInstrument ?? Player.Profile.CurrentInstrument;
            return Addressables
                .LoadAssetAsync<Sprite>($"InstrumentIcons[{instrument.ToResourceName()}]")
                .WaitForCompletion();
        }

        // Vocals has no advanced stats
        public override void SetAdvancedStatsShown(bool showAdvanced)
        {
        }
    }
}