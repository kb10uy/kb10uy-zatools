using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using CaptureProcess = KusakaFactory.Zatools.EditorExtension.AvatarReferenceCapture.AvatarReferenceCaptureProcess;

namespace KusakaFactory.Zatools.Tests
{
    public class AvatarReferenceCaptureTests
    {
        [Test]
        public void CaptureLayerSkipsOccupiedLayersAndRejectsExhaustion()
        {
            var objects = new List<GameObject>();
            try
            {
                for (var layer = 31; layer >= 8; --layer)
                {
                    Assert.AreEqual(layer, CaptureProcess.FindCaptureLayer(objects));
                    objects.Add(new GameObject { layer = layer });
                }
                Assert.Throws<InvalidOperationException>(() => CaptureProcess.FindCaptureLayer(objects));
            }
            finally
            {
                foreach (var obj in objects) UnityEngine.Object.DestroyImmediate(obj);
            }
        }

        [TestCase(1f, 1f, 4096f)]
        [TestCase(2.5f, 1f, 3276.8f)]
        [TestCase(1f, 2.5f, 3276.8f)]
        public void OrthographicDensityFitsAllAxes(float x, float z, float expected)
        {
            var density = CaptureProcess.FitPixelDensity(8192, new Vector3(x, 1, z), 16384);
            Assert.AreEqual(expected, density, 0.001f);
        }

        [Test]
        public void RejectsPrefabAssetButAcceptsSceneInstance()
        {
            var path = AssetDatabase.GenerateUniqueAssetPath("Assets/AvatarReferenceCaptureTest.prefab");
            var source = new GameObject("Avatar");
            GameObject instance = null;
            try
            {
                var asset = PrefabUtility.SaveAsPrefabAsset(source, path);
                Assert.IsNotNull(asset);
                Assert.IsFalse(CaptureProcess.IsSceneAvatar(asset));
                instance = (GameObject)PrefabUtility.InstantiatePrefab(asset);
                Assert.IsTrue(CaptureProcess.IsSceneAvatar(instance));
            }
            finally
            {
                if (instance != null) UnityEngine.Object.DestroyImmediate(instance);
                UnityEngine.Object.DestroyImmediate(source);
                AssetDatabase.DeleteAsset(path);
            }
        }
    }
}
