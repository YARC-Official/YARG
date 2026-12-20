using UnityEngine;

namespace YARG.Menu.Data
{
    public class MenuData : MonoSingleton<MenuData>
    {
        public static NavigationIcons NavigationIcons => Instance._navigationIcons;
        public static MenuColors Colors => Instance._colors;

        [SerializeField]
        private NavigationIcons _navigationIcons;
        [SerializeField]    
        private MenuColors _colors;

        // The music library's selected song row, for other lists that should look the same.
        [field: SerializeField]
        public Sprite SelectedRowBackgroundSprite { get; private set; }
        [field: SerializeField]
        public Sprite SelectedRowGradientSprite { get; private set; }
    }
}