using Cysharp.Text;
using YARG.Core;
using YARG.Core.Game;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Menu.Data;
using YARG.Menu.ListMenu;
using YARG.Playlists;
using YARG.Scores;

namespace YARG.Menu.MusicLibrary
{
    public abstract class ViewType : BaseViewType
    {
        public abstract string StableId { get; }

        public struct FavoriteInfo
        {
            public bool ShowFavoriteButton;
            public bool IsFavorited;
        }

        public struct ScoreInfo
        {
            public float      Percent;
            public int        Score;
            public Difficulty Difficulty;
            public Instrument Instrument;
            public bool       IsFc;

            public ScoreInfo(PlayerScoreRecord record)
            {
                Percent = record.GetPercent();
                Score = record.Score;
                Difficulty = record.Difficulty;
                Instrument = record.GetDisplayInstrument();
                IsFc = record.IsFc;
            }
        }

        public virtual bool UseAsMadeFamousBy => false;

        public virtual bool UseWiderPrimaryText => false;

        public override string GetSecondaryText(bool selected) => string.Empty;
        public virtual string GetSideText(bool selected) => string.Empty;
        public virtual ScoreInfo? GetScoreInfo() => null;

        public virtual StarAmount? GetStarAmount() => null;

        public virtual FavoriteInfo GetFavoriteInfo()
        {
            return new FavoriteInfo
            {
                ShowFavoriteButton = false,
                IsFavorited = false
            };
        }

        public virtual void SecondaryTextClick()
        {
        }

        public virtual void PrimaryButtonClick()
        {
        }

        public override void IconClick()
        {
            PrimaryButtonClick();
        }

        public virtual void FavoriteClick()
        {
        }

        public virtual void AddToPlaylist(Playlist playlist)
        {
        }

        public virtual void RemoveFromPlaylist(Playlist playlist)
        {
        }

        protected static string CreateSongCountString(int songCount)
        {
            var count = TextColorer.StyleString(
                ZString.Format("{0:N0}", songCount),
                MenuData.Colors.HeaderSecondary,
                500);

            var songs = TextColorer.StyleString(
                songCount == 1 ? "SONG" : "SONGS",
                MenuData.Colors.HeaderTertiary,
                600);

            return ZString.Concat(count, " ", songs);
        }
    }

}
