using UnityEngine;

namespace YARG.Venue.Instruments
{
    public class DrumstickAnchors : InstrumentAnchors
    {
        [Header("Sticks (posed in canonical hand space: wrist at the origin, +Z along fingers, -Y palm)")]
        public Transform LeftStick;
        public Transform RightStick;
    }
}
