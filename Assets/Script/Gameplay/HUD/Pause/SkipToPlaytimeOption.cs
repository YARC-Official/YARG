using YARG.Menu.Navigation;

namespace YARG.Gameplay.HUD
{
    /// <summary>
    /// The pause-menu option that skips an intro nobody plays, jumping to a couple of measures
    /// before the first active player's first note. It hides itself, and leaves its menu's
    /// navigation, whenever the menu opens with nothing left to skip. That only happens once
    /// the song has moved past the point, so it stays hidden for the rest of the song.
    /// </summary>
    public class SkipToPlaytimeOption : GameplayBehaviour
    {
        protected override bool DisableUntilSongStarts => false;

        private void OnEnable()
        {
            if (GameManager.CanSkipToPlaytime)
            {
                return;
            }

            var navigatable = GetComponent<NavigatableBehaviour>();
            if (navigatable != null && navigatable.NavigationGroup != null)
            {
                navigatable.NavigationGroup.RemoveNavigatable(navigatable);
            }

            gameObject.SetActive(false);
        }

        public void Skip()
        {
            GameManager.SkipToPlaytime();
        }
    }
}
