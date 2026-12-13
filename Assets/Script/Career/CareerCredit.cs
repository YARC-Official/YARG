using System;
using System.Collections.Generic;
using System.Linq;

namespace YARG.Career
{
    public enum CareerCreditBlock
    {
        None,

        NoPlayers,

        BotPlaying,

        BandMissing,

        NoMemberPlaying,
    }

    /// <summary>
    /// Who a career result is credited to: the active band's save or, without a band, the save of the exact
    /// set of human players.
    /// </summary>
    public class CareerCredit
    {
        public CareerCreditBlock Block { get; private set; }
        public bool Counts => Block == CareerCreditBlock.None;

        /// <summary>Null for a profile-set save.</summary>
        public Guid? BandId { get; private set; }

        /// <summary>The save's owners when there is no band.</summary>
        public IReadOnlyList<Guid> ProfileIds { get; private set; } = Array.Empty<Guid>();

        public IReadOnlyList<Guid> MembersPlaying { get; private set; } = Array.Empty<Guid>();

        /// <summary>
        /// With a band, the result counts when at least one member is among the human players; others may sit
        /// in. Without one, it goes to the save of exactly these players. Any bot taking part blocks credit.
        /// </summary>
        /// <param name="bandMembers">Null if the band does not exist.</param>
        public static CareerCredit Decide(Guid? bandId, IReadOnlyCollection<Guid> bandMembers,
            IEnumerable<Guid> humanPlayers, bool hasBots)
        {
            var humans = humanPlayers.Distinct().ToList();

            if (hasBots)
            {
                return Blocked(CareerCreditBlock.BotPlaying, bandId);
            }

            if (humans.Count == 0)
            {
                return Blocked(CareerCreditBlock.NoPlayers, bandId);
            }

            if (bandId is null)
            {
                return new CareerCredit { ProfileIds = humans };
            }

            if (bandMembers is null)
            {
                return Blocked(CareerCreditBlock.BandMissing, bandId);
            }

            var membersPlaying = humans.Where(bandMembers.Contains).ToList();
            if (membersPlaying.Count == 0)
            {
                return Blocked(CareerCreditBlock.NoMemberPlaying, bandId);
            }

            return new CareerCredit { BandId = bandId, MembersPlaying = membersPlaying };
        }

        private static CareerCredit Blocked(CareerCreditBlock block, Guid? bandId)
        {
            return new CareerCredit { Block = block, BandId = bandId };
        }
    }
}
