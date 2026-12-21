using UnityEngine;
using UnityEngine.UI;

namespace YARG.Menu.Data
{
    [RequireComponent(typeof(Image))]
    public sealed class SettingRowBackground : MonoBehaviour
    {
        public void AssignIndex(int index)
        {
            var colors = MenuData.Colors;
            GetComponent<Image>().color = index % 2 == 0 ? colors.SettingRowEven : colors.SettingRowOdd;
            gameObject.SetActive(true);
        }
    }
}
