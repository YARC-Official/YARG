using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using YARG.Core.Audio;
using YARG.Core.Game;
using YARG.Localization;
using YARG.Player;

namespace YARG.Menu.ProfileList
{
    public class MicrophoneEntryView : MonoBehaviour
    {
        [SerializeField]
        private TextMeshProUGUI _name;

        private YargProfile _profile;
        private ProfileView _profileView;
        private ProfileCenterPane _profileSidebar;
        public MicDevice Microphone { get; private set; }
        private SerializedMic _unresolvedMicrophone;
        public string DisplayName => Microphone?.DisplayName ?? _unresolvedMicrophone?.Name;

        public void Initialize(YargProfile profile, ProfileView profileView, ProfileCenterPane profileSidebar, MicDevice microphone)
        {
            _name.text = microphone.DisplayName;
            _profile = profile;
            _profileView = profileView;
            _profileSidebar = profileSidebar;
            Microphone = microphone;
            _unresolvedMicrophone = null;
        }

        public void Remove()
        {
            var player = PlayerContainer.GetPlayerFromProfile(_profile);
            if (Microphone != null) player.DeviceInfo.RemoveMicrophone(Microphone);
            else player.DeviceInfo.RemoveMicrophone(_unresolvedMicrophone);
            _profileSidebar.UpdateCenterPane(_profile, _profileView);
        }

        public void Initialize(YargProfile profile, ProfileView profileView, ProfileCenterPane profileSidebar, SerializedMic microphone)
        {
            _name.text = Localize.KeyFormat("Menu.ProfileList.MissingMicrophone", microphone.Name);
            _profile = profile;
            _profileView = profileView;
            _profileSidebar = profileSidebar;
            _unresolvedMicrophone = microphone;
            Microphone = null;
        }
    }
}
