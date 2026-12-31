using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace YARG.Tests.EditMode
{
    public class HighwayPreviewTests
    {
        [Test]
        public void PreviewKeepsItsTextureBeforeFakePlayerStarts()
        {
            var host = new GameObject("Preview camera");
            var preview = new RenderTexture(64, 64, 0);
            try
            {
                var camera = host.AddComponent<Camera>();
                var type = AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a => a.GetType("YARG.Gameplay.Visuals.HighwayCameraRendering"))
                    .First(t => t != null);
                var renderer = host.AddComponent(type);

                // Settings binds its texture when spawning the preview. LateUpdate can run
                // before FakeTrackPlayer.Start registers the track on the following frame.
                camera.targetTexture = preview;
                type.GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(renderer, null);

                Assert.That(camera.targetTexture, Is.SameAs(preview));
                Assert.That(type.GetProperty("HighwaysOutputTexture").GetValue(renderer), Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(preview);
            }
        }
    }
}
