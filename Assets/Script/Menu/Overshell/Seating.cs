using System;
using System.Collections.Generic;
using System.Linq;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The band's seats and which card has focus. There are always at least four seats; an empty
    /// seat beyond four is a spare seat (shown as an add tab) and settling moves spares to the end.
    /// Settling also remembers every seated player's seat so a reopened strip restores it, and gives
    /// each player and controller without a home seat one. Only moving cards changes a home. Rows of
    /// more than four close their gaps, so once a session has had one, a home is a place in the
    /// left-to-right order rather than a fixed seat. Focus is empty only when no seat holds a card.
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
            int emptySeat = FirstEmptySeat();
            if (emptySeat >= 0)
            {
                _seats[emptySeat] = card;
            }
            else
            {
                _seats.Add(card);
            }
        }

        public void SeatByHome(Card card, int homeSeat)
        {
            bool seatByOrder = SeatMemory.HasOutgrownFixedSeats || OccupiedCount >= MIN_SEATS;
            if (!seatByOrder)
            {
                if (!SeatAt(homeSeat, card))
                {
                    SeatNew(card);
                }

                return;
            }

            int nextInOrder = _seats.FindIndex(seated => HomeOf(seated) >= homeSeat);
            bool homeIsInOrder = nextInOrder < 0 || homeSeat < nextInOrder;
            if (homeIsInOrder && SeatAt(homeSeat, card))
            {
                return;
            }

            int afterLastCard = _seats.FindLastIndex(seated => seated != null) + 1;
            Insert(card, seatIndex: nextInOrder >= 0 ? nextInOrder : afterLastCard);
        }

        public static int? HomeOf(Card card)
        {
            if (card == null)
            {
                return null;
            }

            var controllerHomes = card.Player.DeviceInfo.Controllers.Select(SeatMemory.HomeOf);
            return controllerHomes.FirstOrDefault(home => home.HasValue) ?? SeatMemory.HomeOf(card.Player);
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
            var neighbor = _seats[destination];
            _seats[destination] = card;
            _seats[current] = neighbor;
            if (neighbor == null)
            {
                SetHome(card, destination);
            }
            else
            {
                UpdateHomes(card, neighbor);
            }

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

            if (changed)
            {
                UpdateHomes(seatedCards.ToArray());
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
            seatIndex >= MIN_SEATS && IsEmptySeat(seatIndex);

        public void Settle(bool anyoneJoining)
        {
            int spareSeatCount = anyoneJoining ? 0 : 1;
            Resize(Math.Max(MIN_SEATS, OccupiedCount + spareSeatCount));
            SeatMemory.ClearSeats();
            if (OccupiedCount > MIN_SEATS)
            {
                SeatMemory.OutgrowFixedSeats();
            }

            for (int i = 0; i < _seats.Count; i++)
            {
                if (_seats[i] != null)
                {
                    SeatMemory.Remember(_seats[i].Player, i);
                    GiveHome(_seats[i], i);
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

        private int FirstEmptySeat()
        {
            for (int i = 0; i < _seats.Count; i++)
            {
                if (_seats[i] == null && !SeatMemory.ControllerHomes.Contains(i))
                {
                    return i;
                }
            }

            return _seats.IndexOf(null);
        }

        private void Insert(Card card, int seatIndex)
        {
            _focused ??= card;
            _seats.Insert(seatIndex, card);
            int gapToTheRight = _seats.IndexOf(null, seatIndex);
            int gap = gapToTheRight >= 0 ? gapToTheRight : _seats.LastIndexOf(null);
            if (gap >= 0)
            {
                _seats.RemoveAt(gap);
            }
        }

        private static void GiveHome(Card card, int seatIndex)
        {
            int cardHome = HomeOf(card) ?? NewHomeAt(seatIndex);
            SeatMemory.SetHome(card.Player, cardHome);
            foreach (var controller in card.Player.DeviceInfo.Controllers)
            {
                SeatMemory.SetHome(controller, SeatMemory.HomeOf(controller) ?? cardHome);
            }
        }

        private static int NewHomeAt(int seatIndex)
        {
            bool belongsToAnother = SeatMemory.HasOutgrownFixedSeats && SeatMemory.AllHomes.Contains(seatIndex);
            return belongsToAnother ? SeatMemory.AllHomes.Max() + 1 : seatIndex;
        }

        private static void SetHome(Card card, int seatIndex)
        {
            SeatMemory.SetHome(card.Player, seatIndex);
            foreach (var controller in card.Player.DeviceInfo.Controllers)
            {
                SeatMemory.SetHome(controller, seatIndex);
            }
        }

        private void UpdateHomes(params Card[] movedCards)
        {
            if (!SeatMemory.HasOutgrownFixedSeats)
            {
                foreach (var card in movedCards)
                {
                    SetHome(card, _seats.IndexOf(card));
                }

                return;
            }

            var cardsInSeatOrder = movedCards.OrderBy(card => _seats.IndexOf(card)).ToList();
            var homesInOrder = movedCards.Select(card => HomeOf(card) ?? _seats.IndexOf(card))
                .OrderBy(home => home)
                .ToList();
            for (int i = 0; i < cardsInSeatOrder.Count; i++)
            {
                SetHome(cardsInSeatOrder[i], homesInOrder[i]);
            }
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
