using UnityEngine;

namespace YARG.Gameplay.HUD
{
    public enum PlayerMenuOpening
    {
        RiseFromBelow,
        DropDown,
    }

    /// <summary>
    /// Where a player's <see cref="TrackPlayerMenu"/> attaches on screen and which way it opens:
    /// rising from the bottom of the screen, or dropping down with its top edge on the anchor point.
    /// </summary>
    public readonly struct PlayerMenuAnchor
    {
        public Vector2           ScreenPoint { get; }
        public float             Width       { get; }
        public PlayerMenuOpening Opening     { get; }

        private PlayerMenuAnchor(Vector2 screenPoint, float width, PlayerMenuOpening opening)
        {
            ScreenPoint = screenPoint;
            Width = width;
            Opening = opening;
        }

        public static PlayerMenuAnchor RiseFromScreenBottom(float screenX, float width) =>
            new(screenPoint: new Vector2(screenX, 0f), width: width, opening: PlayerMenuOpening.RiseFromBelow);

        public static PlayerMenuAnchor DropDownFrom(Vector2 screenPoint, float width) =>
            new(screenPoint: screenPoint, width: width, opening: PlayerMenuOpening.DropDown);

        public bool Approximately(PlayerMenuAnchor other) =>
            Opening == other.Opening &&
            Mathf.Approximately(ScreenPoint.x, other.ScreenPoint.x) &&
            Mathf.Approximately(ScreenPoint.y, other.ScreenPoint.y) &&
            Mathf.Approximately(Width, other.Width);
    }
}
