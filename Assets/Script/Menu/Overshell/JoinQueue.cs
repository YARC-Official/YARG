using System;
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
        private readonly BandOutside _outside;
        private readonly Band _band;
        private readonly List<InputDevice> _pendingJoins = new();

        public JoinQueue(BandOutside outside, Band band)
        {
            _outside = outside;
            _band = band;
        }

        public int Count => _pendingJoins.Count;

        public void EnqueueDevice(InputDevice device)
        {
            if (_pendingJoins.Contains(device) || _outside.IsIgnored(device))
            {
                return;
            }

            _pendingJoins.Add(device);
        }

        public void Drain(Func<bool> canJoinNow)
        {
            foreach (var device in _pendingJoins)
            {
                if (!canJoinNow() || _outside.IsControllerTaken(device))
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
