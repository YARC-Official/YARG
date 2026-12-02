using UnityEngine;
using UnityEngine.AddressableAssets;
using YARG.Core.Engine.Vocals;
using YARG.Helpers.Extensions;

namespace YARG.Menu.ScoreScreen
{
    public class VocalsScoreCard : ScoreCard<VocalsStats>
    {
        public override Sprite GetInstrumentSprite() => Addressables
                .LoadAssetAsync<Sprite>($"InstrumentIcons[{Player.Profile.CurrentInstrument.ToResourceName()}]")
                .WaitForCompletion();

        // Vocals has no advanced stats
        public override void SetStatsView(ScoreCardStatsView view)
        {
            if (view == ScoreCardStatsView.Advanced)
            {
                return;
            }

            base.SetStatsView(view);
        }
    }
}