using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using UnityEngine;
using YARG.Helpers.Extensions;
using YARG.Settings;
using CharacterInfo = YARG.ContentBrowser.CharacterSelect.CharacterDisplayManager.CharacterInfo;

namespace YARG.ContentBrowser.CharacterSelect
{
    public class Podium : MonoBehaviour
    {
        private GameObject _characterPrefab;
        private GameObject _characterInstance;

        private GameObject _podiumPrefab;

        private bool     _isAddressable;
        private bool     _hasAttract;
        private bool     _hasIdle;
        private Animator _animator;

        [NonSerialized]
        public string Name;
        [NonSerialized]
        public string Credits;

        [SerializeField]
        public Transform CharacterLocation;
        [Space]
        [SerializeField]
        public Light Light;

        [NonSerialized]
        public CharacterInfo CharacterInfo;


        private void OnEnable()
        {
            if (_characterInstance != null)
            {
                _characterInstance.SetActive(true);
            }
        }

        public void SetCharacter(CharacterInfo characterInfo, Camera previewCamera)
        {
            if (_characterInstance != null)
            {
                ClearCharacter();
            }

            if (characterInfo == null)
            {
                return;
            }

            CharacterInfo = characterInfo;

            _isAddressable = characterInfo.IsAddressable;

            _characterInstance = Instantiate(characterInfo.Prefab, CharacterLocation);
            _characterInstance.transform.SetParent(CharacterLocation, false);
            _characterInstance.transform.localPosition = Vector3.zero;

            if (isActiveAndEnabled)
            {
                _characterInstance.SetActive(true);
            }

            Name = characterInfo.Name;
            Credits = characterInfo.Author;

            if (CharacterDisplayManager.IsSelected(characterInfo))
            {
                SetLightColor(Color.gold, 0f);
            }
            else if (CharacterDisplayManager.IsHidden(characterInfo))
            {
                SetLightColor(Color.darkRed, 0f);
            }
            else
            {
                SetLightColor(Color.white, 0f);
            }

            CenterPreviewAsync(_characterInstance, previewCamera).Forget();
            _animator = _characterInstance.GetComponent<Animator>();

            if (_animator == null)
            {
                return;
            }

            _hasAttract = _animator.HasParameter("Attract");
            _hasIdle = _animator.HasParameter("Idle");

            if (_hasAttract)
            {
                _animator.SetTrigger("Attract");
                return;
            }

            if (_hasIdle)
            {
                _animator.SetTrigger("Idle");
                return;
            }
        }

        private async UniTask CenterPreviewAsync(GameObject character, Camera camera)
        {
            await UniTask.Yield(PlayerLoopTiming.LastPreLateUpdate);
            if (character == null || character != _characterInstance || !character.activeInHierarchy)
            {
                return;
            }

            var bounds = GetCharacterBounds(character);
            if (!bounds.HasValue)
            {
                return;
            }

            var center = bounds.Value.center;
            float depth = camera.WorldToViewportPoint(center).z;
            var frameCenter = camera.ViewportToWorldPoint(new Vector3(0.5f, 0.5f, depth));
            var up = camera.transform.up;
            camera.transform.position += up * Vector3.Dot(center - frameCenter, up);
        }

        private static Bounds? GetCharacterBounds(GameObject character)
        {
            var mesh = new Mesh();
            var vertices = new List<Vector3>();
            var min = Vector3.positiveInfinity;
            var max = Vector3.negativeInfinity;
            try
            {
                foreach (var renderer in character.GetComponentsInChildren<Renderer>())
                {
                    if (!renderer.enabled)
                    {
                        continue;
                    }

                    if (renderer is SkinnedMeshRenderer skin && skin.sharedMesh != null)
                    {
                        skin.BakeMesh(mesh);
                        mesh.GetVertices(vertices);
                        var toWorld = skin.transform.localToWorldMatrix;
                        foreach (var vertex in vertices)
                        {
                            var point = toWorld.MultiplyPoint3x4(vertex);
                            min = Vector3.Min(min, point);
                            max = Vector3.Max(max, point);
                        }
                    }
                    else if (renderer is MeshRenderer)
                    {
                        min = Vector3.Min(min, renderer.bounds.min);
                        max = Vector3.Max(max, renderer.bounds.max);
                    }
                }
            }
            finally
            {
                Destroy(mesh);
            }

            if (min.y >= max.y)
            {
                return null;
            }

            var bounds = new Bounds();
            bounds.SetMinMax(min, max);
            return bounds;
        }

        public void SetLightColor(Color color, float duration)
        {
            if (duration > 0f)
            {
                Light.DOColor(color, duration);
            }
            else
            {
                Light.color = color;
            }
        }

        public void ClearCharacter()
        {
            CharacterInfo = null;
            Name = string.Empty;
            Credits = string.Empty;
            DestroyCharacter();
        }

        private void DestroyCharacter()
        {
            if (_characterInstance == null)
            {
                return;
            }

            _characterInstance.SetActive(false);
            Destroy(_characterInstance);

            _characterInstance = null;
            _animator = null;
        }

        private void OnDisable()
        {
            if (_characterInstance != null)
            {
                _characterInstance.SetActive(false);
            }
        }

        private void OnDestroy()
        {
            DestroyCharacter();
        }
    }
}
