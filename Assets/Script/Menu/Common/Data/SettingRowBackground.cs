using UnityEngine;
using UnityEngine.UI;

namespace YARG.Menu.Data
{
    [RequireComponent(typeof(Image))]
    public sealed class SettingRowBackground : MonoBehaviour
    {
        public void AssignIndex(int index) => AssignIndex(index: index, colors: MenuData.Colors);

        public void AssignIndex(int index, MenuColors colors)
        {
            GetComponent<Image>().color = index % 2 == 0 ? colors.SettingRowEven : colors.SettingRowOdd;
            gameObject.SetActive(true);
        }
    }
}
