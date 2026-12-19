using System;
using System.Collections.Generic;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The band's seats and which card has focus. There are always at least four seats; an empty
    /// seat beyond four is a spare seat (shown as an add tab) and settling moves spares to the end.
    /// Settling also remembers every seated player's seat so a reopened strip restores it. Focus is
    /// empty only when no seat holds a card.
    /// </summary>
    internal sealed class Seating
    {
        public const int MIN_SEATS = 4;

        private readonly List<Card> _seats = new();
        private Card _focused;

        public event Action FocusChanged;

        public Card FocusedCard => _focused;

        public IReadOnlyList<Seat> Seats
        {
            get
            {
                var seats = new List<Seat>(_seats.Count);
                for (int i = 0; i < _seats.Count; i++)
                {
                    seats.Add(new Seat(i, card: _seats[i]));
                }

                return seats;
            }
        }

        public IReadOnlyList<Card> CardsInSeatOrder
        {
            get
            {
                var cards = new List<Card>(_seats.Count);
                foreach (var card in _seats)
                {
                    if (card != null)
                    {
                        cards.Add(card);
                    }
                }

                return cards;
            }
        }

        public int OccupiedCount => CardsInSeatOrder.Count;

        public void SeatAll(IReadOnlyList<Card> cards)
        {
            _seats.Clear();
            Resize(Math.Max(MIN_SEATS, cards.Count + 1));
            var withoutRememberedSeat = new List<Card>();
            foreach (var card in cards)
            {
                bool restored = SeatMemory.TryRememberedSeat(
                    player: card.Player,
                    seatIndex: out int rememberedSeat) && IsEmptySeat(rememberedSeat);
                if (restored)
                {
                    _seats[rememberedSeat] = card;
                }
                else
                {
                    withoutRememberedSeat.Add(card);
                }
            }

            foreach (var card in withoutRememberedSeat)
            {
                _seats[_seats.IndexOf(null)] = card;
            }

            _focused = NearestCard(startIndex: 0, step: 1);
        }

        public void SeatNew(Card card)
        {
            _focused ??= card;
            int emptySeat = _seats.IndexOf(null);
            if (emptySeat >= 0)
            {
                _seats[emptySeat] = card;
            }
            else
            {
                _seats.Add(card);
            }
        }

        public bool SeatAt(int seatIndex, Card card)
        {
            if (!IsEmptySeat(seatIndex))
            {
                return false;
            }

            _focused ??= card;
            _seats[seatIndex] = card;
            return true;
        }

        public bool Remove(Card card)
        {
            int seatIndex = _seats.IndexOf(card);
            if (seatIndex < 0)
            {
                return false;
            }

            _seats[seatIndex] = null;
            if (card == _focused)
            {
                var toTheRight = NearestCard(startIndex: seatIndex + 1, step: 1);
                _focused = toTheRight ?? NearestCard(startIndex: seatIndex - 1, step: -1);
            }

            return true;
        }

        public bool CanMove(Card card, int direction)
        {
            int current = _seats.IndexOf(card);
            if (current < 0)
            {
                return false;
            }

            int destination = current + direction;
            bool insideRow = destination >= 0 && destination < _seats.Count;
            return insideRow && !IsSpareSeat(destination);
        }

        public bool Move(Card card, int direction)
        {
            if (!CanMove(card, direction))
            {
                return false;
            }

            int current = _seats.IndexOf(card);
            int destination = current + direction;
            (_seats[current], _seats[destination]) = (_seats[destination], _seats[current]);
            return true;
        }

        public bool Reorder(IReadOnlyList<Card> cardsInOrder)
        {
            var seatedCards = new List<Card>(cardsInOrder.Count);
            var seatIndices = new List<int>(cardsInOrder.Count);
            foreach (var card in cardsInOrder)
            {
                int seatIndex = _seats.IndexOf(card);
                if (seatIndex < 0)
                {
                    continue;
                }

                seatedCards.Add(card);
                seatIndices.Add(seatIndex);
            }

            if (seatedCards.Count <= 1)
            {
                return false;
            }

            seatIndices.Sort();
            bool changed = false;
            for (int i = 0; i < seatedCards.Count; i++)
            {
                int seatIndex = seatIndices[i];
                var card = seatedCards[i];
                if (_seats[seatIndex] == card)
                {
                    continue;
                }

                _seats[seatIndex] = card;
                changed = true;
            }

            return changed;
        }

        public int? SeatIndexOf(Card card)
        {
            int seatIndex = _seats.IndexOf(card);
            return seatIndex >= 0 ? seatIndex : null;
        }

        public bool IsEmptySeat(int seatIndex) =>
            seatIndex >= 0 && seatIndex < _seats.Count && _seats[seatIndex] == null;

        public bool IsSpareSeat(int seatIndex) =>
            _seats.Count > MIN_SEATS && IsEmptySeat(seatIndex);

        public void Settle(bool anyoneJoining)
        {
            int spareSeatCount = anyoneJoining ? 0 : 1;
            Resize(Math.Max(MIN_SEATS, OccupiedCount + spareSeatCount));
            SeatMemory.ClearSeats();
            for (int i = 0; i < _seats.Count; i++)
            {
                if (_seats[i] != null)
                {
                    SeatMemory.Remember(_seats[i].Player, i);
                }
            }
        }

        public bool Focus(Card card)
        {
            if (card == _focused)
            {
                return false;
            }

            _focused = card;
            FocusChanged?.Invoke();
            return true;
        }

        public Card NearestCard(int startIndex, int step)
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

        public void Clear()
        {
            _seats.Clear();
            _focused = null;
        }

        private void Resize(int seatCount)
        {
            while (_seats.Count > seatCount)
            {
                _seats.RemoveAt(_seats.LastIndexOf(null));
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
