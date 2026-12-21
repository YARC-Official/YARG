using UnityEngine;

namespace YARG.Gameplay.HUD
{
    [ExecuteInEditMode]
    public class ProgressBarFadedEdge : MonoBehaviour
    {
        [SerializeField]
        private RectTransform progressImg;

        [SerializeField]
        private RectTransform progressMask;

        [Space]
        [Header("Mask's Full Position")]
        [SerializeField]
        private bool useCustomPosition;

        [SerializeField]
        private float customPosition;

        [Space]
        [SerializeField]
        [Range(0, 1)]
        private float value;

        void OnValidate()
        {
            SetProgress(value);
        }

        /// <summary>
        /// Sets position of the progress bar.
        /// </summary>
        /// <param name="progress">A value from 0 to 1 inclusive.</param>
        public void SetProgress(float progress)
        {
            progress = Mathf.Clamp01(progress);
            float mW = useCustomPosition ? customPosition : progressMask.rect.width;
            float iW = progressImg.rect.width;
            var mPos = progressMask.anchoredPosition;
            float targetX = progress * mW - iW;

            // Moving the soft mask redraws its entire buffer. In the overlay HUD,
            // wait for a quarter pixel of motion, but always reach both endpoints.
            if (Application.isPlaying && progress > 0f && progress < 1f &&
                Mathf.Abs((targetX - mPos.x) * progressMask.lossyScale.x) < 0.25f)
            {
                return;
            }

            var iPos = progressImg.anchoredPosition;
            mPos.x = targetX;
            iPos.x = -mPos.x;

            progressMask.anchoredPosition = mPos;
            progressImg.anchoredPosition = iPos;
        }
    }
}