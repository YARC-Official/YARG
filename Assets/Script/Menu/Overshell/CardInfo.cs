using System.Collections.Generic;
using System.Linq;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Game;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The bound read view of one card for a single decision or build: the card's live state plus the
    /// session's data version and seat-move availability at that moment. Rules read through this instead
    /// of holding live cards; a stale version means the outside data changed underneath the reader.
    /// </summary>
    internal sealed class CardInfo
    {
        public CardInfo(CardState card, int dataVersion, bool canMoveLeft, bool canMoveRight,
            SongChoice song, IReadOnlyList<Instrument> songInstruments, MicrophoneInfo microphones)
        {
            Card = card;
            DataVersion = dataVersion;
            CanMoveLeft = canMoveLeft;
            CanMoveRight = canMoveRight;
            Song = song;
            SongInstruments = songInstruments;
            Microphones = microphones;
        }

        public CardState Card { get; }

        public int DataVersion { get; }

        public bool CanMoveLeft { get; }

        public bool CanMoveRight { get; }

        public SongChoice Song { get; }

        public IReadOnlyList<Instrument> SongInstruments { get; }

        public MicrophoneInfo Microphones { get; }

        public YargPlayer Player => Card.Player;

        public YargProfile Profile => Card.Player.Profile;

        public Phase Phase => Card.Phase;

        public Screen Screen => Card.Screen;

        public bool IsAtHome => Card.IsAtHome;

        public bool IsJoining => Card.IsJoining;

        public bool HasChosenInstrument => Card.HasChosenInstrument;

        public bool IsReady => Card.IsReady;

        public bool IsCollapsed => Card.IsCollapsed;

        public bool IsExpanded => Card.IsExpanded;

        public bool IsOnMicrophonesScreen => Card.IsOnMicrophonesScreen;

        public bool UsesMicrophones => Card.UsesMicrophones;

        public static CardInfo For(CardState card) => new(
            card: card,
            dataVersion: 0,
            canMoveLeft: false,
            canMoveRight: false,
            song: SongChoice.NONE,
            songInstruments: new List<Instrument>(),
            microphones: MicrophoneInfo.Empty);
    }

    /// <summary>
    /// The microphones bound to one player and their saved bindings that are not currently connected.
    /// </summary>
    internal sealed class MicrophoneInfo
    {
        public static readonly MicrophoneInfo Empty = new(new MicDevice[0], new SerializedMic[0]);

        public MicrophoneInfo(MicDevice[] bound, SerializedMic[] unresolved)
        {
            Bound = bound;
            Unresolved = unresolved;
        }

        public MicDevice[] Bound { get; }

        public SerializedMic[] Unresolved { get; }

        public static MicrophoneInfo Of(YargPlayer player)
        {
            var deviceInfo = player.DeviceInfo;
            return deviceInfo == null
                ? Empty
                : new MicrophoneInfo(deviceInfo.Microphones.ToArray(), deviceInfo.UnresolvedMicrophones.ToArray());
        }
    }
}
