using System.Collections.Generic;
using UnityEngine.InputSystem;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Device join presses waiting to become cards. Drained once per frame by the strip in press
    /// order; ignored and duplicate devices never enter, taken controllers are skipped at drain,
    /// and the queue empties on every drain whether or not anyone joined.
    /// </summary>
    internal sealed class JoinQueue
    {
        private readonly Game _game;
        private readonly Band _band;
        private readonly List<InputDevice> _pendingJoins = new();

        public JoinQueue(Game game, Band band)
        {
            _game = game;
            _band = band;
        }

        public void EnqueueDevice(InputDevice device)
        {
            if (_pendingJoins.Contains(device) || _game.IsIgnored(device))
            {
                return;
            }

            _pendingJoins.Add(device);
        }

        public void Drain()
        {
            foreach (var device in _pendingJoins)
            {
                if (!_band.CanAcceptJoins || _game.IsIgnored(device) || _game.IsControllerTaken(device))
                {
                    continue;
                }

                _band.JoinDevice(device);
            }

            _pendingJoins.Clear();
        }

        public void Clear() => _pendingJoins.Clear();
    }
}
