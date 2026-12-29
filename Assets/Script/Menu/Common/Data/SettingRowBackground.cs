using UnityEngine;
using UnityEngine.UI;

namespace YARG.Menu.Data
{
    [RequireComponent(typeof(Image))]
    public sealed class SettingRowBackground : MonoBehaviour
    {
        public static void Refresh(Transform content) => Refresh(content, MenuData.Colors);

        public static void Refresh(Transform content, MenuColors colors)
        {
            int index = 0;
            foreach (var row in content.GetComponentsInChildren<SettingRowBackground>())
            {
                row.AssignIndex(index++, colors);
            }
        }

        public void AssignIndex(int index) => AssignIndex(index: index, colors: MenuData.Colors);

        private void AssignIndex(int index, MenuColors colors)
        {
            GetComponent<Image>().color = index % 2 == 0 ? colors.SettingRowEven : colors.SettingRowOdd;
            gameObject.SetActive(true);
        }
    }
}
