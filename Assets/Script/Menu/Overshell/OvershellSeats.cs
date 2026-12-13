using System.Collections.Generic;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The band's seat row: which card sits in which seat, the spare empty seats at the end,
    /// and each player's last seat so reopening the Overshell puts them back where they were.
    /// </summary>
    internal sealed class OvershellSeats
    {
        public const int MIN_SEATS = 4;

        // Static so a player keeps their seat when the Overshell is rebuilt for a new scene.
        private static readonly Dictionary<YargPlayer, int> _savedSeats = new();

        private readonly List<CardModel> _seats = new();

        public IReadOnlyList<CardModel> All => _seats;

        public int Count => _seats.Count;

        public CardModel this[int seatIndex] => _seats[seatIndex];

        public int OccupiedCount
        {
            get
            {
                int count = 0;
                foreach (var seat in _seats)
                {
                    if (seat != null)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        // Lets callers foreach the seats without boxing an enumerator.
        public List<CardModel>.Enumerator GetEnumerator() => _seats.GetEnumerator();

        public CardModel Find(System.Predicate<CardModel> match) => _seats.Find(match);

        public int IndexOf(CardModel card) => _seats.IndexOf(card);

        public bool Contains(CardModel card) => _seats.Contains(card);

        public void Clear() => _seats.Clear();

        public bool IsEmptySeat(int seatIndex) => seatIndex >= 0 && seatIndex < _seats.Count && _seats[seatIndex] == null;

        public bool IsSpareSeat(int seatIndex) => _seats.Count > MIN_SEATS && IsEmptySeat(seatIndex);

        public CardModel NearestCard(int startIndex, int step)
        {
            for (int i = startIndex; i >= 0 && i < _seats.Count; i += step)
            {
                if (_seats[i] != null)
                {
                    return _seats[i];
                }
            }

            return null;
        }

        /// <summary>Seats the new cards, putting each player back in their saved seat when it is free.</summary>
        public void SeatAll(List<CardModel> cards)
        {
            _seats.Clear();
            Resize(System.Math.Max(MIN_SEATS, cards.Count + 1));

            foreach (var card in cards)
            {
                if (_savedSeats.TryGetValue(card.Player, out int savedIndex) && IsEmptySeat(savedIndex))
                {
                    _seats[savedIndex] = card;
                }
            }

            foreach (var card in cards)
            {
                if (!_seats.Contains(card))
                {
                    _seats[_seats.IndexOf(null)] = card;
                }
            }
        }

        public void Sit(int seatIndex, CardModel card) => _seats[seatIndex] = card;

        /// <summary>Seats a card in the first empty seat, adding a seat when none is empty.</summary>
        public void Add(CardModel card)
        {
            int empty = _seats.IndexOf(null);
            if (empty >= 0)
            {
                _seats[empty] = card;
            }
            else
            {
                _seats.Add(card);
            }
        }

        /// <summary>Empties the card's seat and returns its index, or -1 when it is not seated.</summary>
        public int Remove(CardModel card)
        {
            int index = _seats.IndexOf(card);
            if (index >= 0)
            {
                _seats[index] = null;
            }

            return index;
        }

        public static void Forget(YargPlayer player) => _savedSeats.Remove(player);

        public bool CanMove(CardModel card, int direction)
        {
            int index = _seats.IndexOf(card);
            if (index < 0)
            {
                return false;
            }

            int to = index + direction;
            bool isInside = to >= 0 && to < _seats.Count;
            return isInside && !IsSpareSeat(to);
        }

        public void Move(CardModel card, int direction)
        {
            int from = _seats.IndexOf(card);
            int to = from + direction;
            (_seats[from], _seats[to]) = (_seats[to], _seats[from]);
        }

        /// <summary>
        /// Keeps one spare seat (none while someone is joining, at least MIN_SEATS in total)
        /// and remembers every player's seat.
        /// </summary>
        public void Settle(bool anyJoining)
        {
            Resize(System.Math.Max(MIN_SEATS, OccupiedCount + (anyJoining ? 0 : 1)));

            _savedSeats.Clear();
            for (int i = 0; i < _seats.Count; i++)
            {
                if (_seats[i] != null)
                {
                    _savedSeats[_seats[i].Player] = i;
                }
            }
        }

        private void Resize(int seatCount)
        {
            while (_seats.Count > seatCount)
            {
                int lastEmpty = _seats.LastIndexOf(null);
                if (lastEmpty < 0)
                {
                    break;
                }

                _seats.RemoveAt(lastEmpty);
            }

            while (_seats.Count < seatCount)
            {
                _seats.Add(null);
            }

            MoveSparesToEnd();
        }

        private void MoveSparesToEnd()
        {
            if (_seats.Count <= MIN_SEATS)
            {
                return;
            }

            int spareCount = _seats.RemoveAll(card => card == null);
            for (int i = 0; i < spareCount; i++)
            {
                _seats.Add(null);
            }
        }
    }
}
