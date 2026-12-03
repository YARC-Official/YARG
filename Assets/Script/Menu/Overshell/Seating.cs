using System;
using System.Collections.Generic;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Owns where each band card sits: the ordered seats (a null seat is empty and shows a join slot), which card has
    /// focus, and the seats players return to the next time the band opens. The focused card is null only while
    /// no card is seated.
    /// </summary>
    internal sealed class Seating
    {
        private const int MIN_SEATS = 4;

        private static readonly Dictionary<YargPlayer, int> _savedSeats = new();

        private readonly List<CardModel> _seats = new();

        public IReadOnlyList<CardModel> Seats => _seats;
        public CardModel FocusedCard { get; private set; }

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

        public void SeatCards(IReadOnlyList<CardModel> cards)
        {
            _seats.Clear();
            int seatCount = Math.Max(MIN_SEATS, cards.Count + 1);
            ResizeSeats(seatCount);

            foreach (var card in cards)
            {
                bool hasSavedSeat = _savedSeats.TryGetValue(card.Player, out int savedSeatIndex);
                bool hasFreeSavedSeat = hasSavedSeat && IsEmptySeat(savedSeatIndex);
                if (hasFreeSavedSeat)
                {
                    _seats[savedSeatIndex] = card;
                }
            }

            foreach (var card in cards)
            {
                if (!_seats.Contains(card))
                {
                    _seats[_seats.IndexOf(null)] = card;
                }
            }

            FocusedCard = NearestCard(0, 1);
        }

        public void Clear()
        {
            _seats.Clear();
            FocusedCard = null;
        }

        public void RefreshSeats()
        {
            bool anyJoining = false;
            foreach (var card in _seats)
            {
                if (card != null && card.IsJoining)
                {
                    anyJoining = true;
                }
            }

            int spareSeatCount = anyJoining ? 0 : 1;
            int seatCount = Math.Max(MIN_SEATS, OccupiedCount + spareSeatCount);
            ResizeSeats(seatCount);

            _savedSeats.Clear();
            for (int seatIndex = 0; seatIndex < _seats.Count; seatIndex++)
            {
                var card = _seats[seatIndex];
                if (card != null)
                {
                    _savedSeats[card.Player] = seatIndex;
                }
            }
        }

        public void ForgetSeat(YargPlayer player)
        {
            _savedSeats.Remove(player);
        }

        public bool IsEmptySeat(int seatIndex)
        {
            return IsSeatInRange(seatIndex) && _seats[seatIndex] == null;
        }

        public CardModel Find(YargPlayer player)
        {
            foreach (var card in _seats)
            {
                if (card?.Player == player)
                {
                    return card;
                }
            }

            return null;
        }

        public bool Focus(CardModel card)
        {
            bool isFocused = card == FocusedCard;
            bool isSeated = _seats.Contains(card);
            if (isFocused || !isSeated)
            {
                return false;
            }

            FocusedCard = card;
            return true;
        }

        public bool MoveFocus(int direction)
        {
            int focusedSeatIndex = _seats.IndexOf(FocusedCard);
            var next = NearestCard(focusedSeatIndex + direction, direction);
            if (next == null)
            {
                return false;
            }

            FocusedCard = next;
            return true;
        }

        public bool CanMove(CardModel card, int direction)
        {
            int seatIndex = _seats.IndexOf(card);
            if (seatIndex < 0)
            {
                return false;
            }

            return IsSeatInRange(seatIndex + direction);
        }

        public void Move(CardModel card, int direction)
        {
            int fromSeatIndex = _seats.IndexOf(card);
            int toSeatIndex = fromSeatIndex + direction;
            (_seats[fromSeatIndex], _seats[toSeatIndex]) = (_seats[toSeatIndex], _seats[fromSeatIndex]);
        }

        public void Insert(CardModel card, int seatIndex)
        {
            if (!IsEmptySeat(seatIndex))
            {
                Add(card);
                return;
            }

            FocusedCard ??= card;
            _seats[seatIndex] = card;
        }

        public void Add(CardModel card)
        {
            FocusedCard ??= card;

            int firstEmptySeatIndex = _seats.IndexOf(null);
            if (firstEmptySeatIndex >= 0)
            {
                _seats[firstEmptySeatIndex] = card;
                return;
            }

            _seats.Add(card);
        }

        public void Remove(CardModel card)
        {
            int seatIndex = _seats.IndexOf(card);
            if (seatIndex < 0)
            {
                return;
            }

            if (card == FocusedCard)
            {
                FocusedCard = NearestCard(seatIndex + 1, 1) ?? NearestCard(seatIndex - 1, -1);
            }

            int remainingCardCount = OccupiedCount - 1;
            if (remainingCardCount < MIN_SEATS)
            {
                _seats[seatIndex] = null;
            }
            else
            {
                _seats.RemoveAt(seatIndex);
            }
        }

        private bool IsSeatInRange(int seatIndex)
        {
            return seatIndex >= 0 && seatIndex < _seats.Count;
        }

        private CardModel NearestCard(int startSeatIndex, int step)
        {
            for (int seatIndex = startSeatIndex; IsSeatInRange(seatIndex); seatIndex += step)
            {
                if (_seats[seatIndex] != null)
                {
                    return _seats[seatIndex];
                }
            }

            return null;
        }

        private void ResizeSeats(int seatCount)
        {
            while (_seats.Count > seatCount)
            {
                int lastEmptySeatIndex = _seats.LastIndexOf(null);
                if (lastEmptySeatIndex < 0)
                {
                    break;
                }

                _seats.RemoveAt(lastEmptySeatIndex);
            }

            while (_seats.Count < seatCount)
            {
                _seats.Add(null);
            }
        }
    }
}
