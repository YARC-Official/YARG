using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using YARG.Input.Bindings;
using YARG.Localization;
using YARG.Menu.ProfileList;
using YARG.Menu.Tooltips;

namespace YARG.Menu.ProfileList
{
    public class ButtonBindGroupHeaderToolipTrigger : TooltipTrigger
    {
        [SerializeField]
        private ReusableButtonBindGroup _bindGroup;

        protected override (IReadOnlyList<string> titleParams, IReadOnlyList<string> textParams) GetParameters()
        {
            return (
                new List<string>() { _bindGroup.CenterPane.ShowLeftyNames ? _bindGroup.Binding.NameLefty : _bindGroup.Binding.Name },
                new List<string>() { Localize.Key("Menu.ProfileList.Tooltip.Bindings.Group.Button.Header", GetBindingTypeKey()) }
            );
        }

        private string GetBindingTypeKey()
        {
            return _bindGroup.Binding.Info.Type switch
            {
                BindingType.Impulse   => "Impulse",
                BindingType.Retrigger => "Retrigger",
                _                     => "Regular"
            };
        }
    }
}
