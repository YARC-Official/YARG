using System.Collections.Generic;
using UnityEngine;
using YARG.Gameplay.Player;
using YARG.Gameplay.Visuals;

namespace YARG.Gameplay.HUD
{
    public class TrackViewManager : GameplayBehaviour
    {
        [Header("Prefabs")]
        [SerializeField]
        private GameObject _trackViewPrefab;
        [SerializeField]
        private GameObject _vocalHudPrefab;
        [SerializeField]
        private HighwayCameraRendering _highwayCameraRendering;
        [SerializeField]
        private TrackPlayerMenu _playerMenuPrefab;

        [Header("References")]
        [SerializeField]
        private RectTransform _vocalImage;
        [SerializeField]
        private Transform _vocalHudParent;

        private readonly List<TrackView> _trackViews = new();

        public TrackView CreateTrackView()
        {
            // Create a track view
            var trackView = Instantiate(_trackViewPrefab, transform).GetComponent<TrackView>();
            trackView.Initialize(_highwayCameraRendering);
            _trackViews.Add(trackView);
            return trackView;
        }

        protected override void GameplayAwake()
        {
            GameManager.VocalTrack.AllVocalistsDroppedOut += HideVocalTrackView;
        }

        public void CreateVocalTrackView(int highwayIndex)
        {
            _vocalImage.gameObject.SetActive(true);
            GameManager.VocalTrack.InitializeCamera(_vocalImage);
            _highwayCameraRendering.AddVocalTrack(GameManager.VocalTrack, highwayIndex);
        }

        public VocalsPlayerHUD CreateVocalsPlayerHUD()
        {
            var go = Instantiate(_vocalHudPrefab, _vocalHudParent);
            return go.GetComponent<VocalsPlayerHUD>();
        }

        public TrackPlayerMenu CreatePlayerMenu(Transform parent) => Instantiate(_playerMenuPrefab, parent);

        public void AddTrackPlayer(TrackPlayer trackPlayer)
        {
            _highwayCameraRendering.AddTrackPlayer(trackPlayer);
        }

        private void HideVocalTrackView()
        {
            _vocalImage.gameObject.SetActive(false);
        }

        protected override void GameplayDestroy()
        {
            GameManager.VocalTrack.AllVocalistsDroppedOut -= HideVocalTrackView;
        }
    }
}
