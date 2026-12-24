using System;
using System.Collections.Generic;
using YARG.Core.Input;
using YARG.Gameplay.HUD;
using YARG.Menu.Persistent;

namespace YARG.Gameplay.Player
{
    /// <summary>
    /// Routes a player's menu input during gameplay. While the player's <see cref="TrackPlayerMenu"/>
    /// is open it receives everything; otherwise a tap of Start toggles pause and a hold opens the
    /// menu, or pauses when the menu has nothing usable to offer.
    /// The owning player must call <see cref="Tick"/> every frame.
    /// </summary>
    public sealed class PlayerMenuController
    {
        private const float START_HOLD_SECONDS = 0.5f;

        private readonly HoldTracker _startHold = new(
            holdTime: START_HOLD_SECONDS,
            cancelThreshold: START_HOLD_SECONDS);

        private readonly TrackPlayerMenu                     _menu;
        private readonly GameManager                         _gameManager;
        private readonly Func<IReadOnlyList<PlayerMenuItem>> _getItems;

        public bool IsOpen => _menu.IsOpen;

        private bool CanOpen => _getItems().HasUsable();

        public PlayerMenuController(
            TrackPlayerMenu menu,
            GameManager gameManager,
            Func<IReadOnlyList<PlayerMenuItem>> getItems)
        {
            _menu = menu;
            _gameManager = gameManager;
            _getItems = getItems;

            _startHold.OnClick += _gameManager.TogglePause;
            _startHold.OnHoldComplete += OnStartHeld;
        }

        public void Tick(bool isActive)
        {
            if (IsStartBlocked(isActive))
            {
                _startHold.Cancel();
                return;
            }

            _startHold.Tick();
        }

        public void HandleInput(ref GameInput input, bool isActive)
        {
            if (IsOpen)
            {
                _startHold.Cancel();
                _menu.HandleInput(ref input);
                return;
            }

            if (input.Action == (int) MenuAction.Start)
            {
                HandleStart(ref input, isActive);
            }
        }

        private void HandleStart(ref GameInput input, bool isActive)
        {
            if (IsStartBlocked(isActive))
            {
                _startHold.Cancel();
                return;
            }

            if (!CanOpen)
            {
                if (input.Button)
                {
                    _gameManager.TogglePause();
                }

                return;
            }

            if (input.Button)
            {
                _startHold.StartHolding();
            }
            else
            {
                _startHold.Tick();
                _startHold.StopHolding();
            }
        }

        public void Close()
        {
            _startHold.Cancel();
            _menu.Close();
        }

        public void Refresh()
        {
            if (!CanOpen)
            {
                Close();
                return;
            }

            _menu.Refresh();
        }

        public void ShowItems(IReadOnlyList<PlayerMenuItem> items) => _menu.SetItems(items);

        private void OnStartHeld()
        {
            if (CanOpen)
            {
                _menu.Open(_getItems());
                return;
            }

            _gameManager.TogglePause();
        }

        private bool IsStartBlocked(bool isActive) => !isActive || IsOpen || !_gameManager.CanPause;
    }
}
