using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEditor;
using KusakaFactory.Zatools.Localization;
using Object = UnityEngine.Object;

namespace KusakaFactory.Zatools.EditorExtension.AvatarReferenceCapture
{
    [Flags]
    internal enum AvatarReferenceView
    {
        None = 0,
        Front = 1 << 0,
        Back = 1 << 1,
        Left = 1 << 2,
        Right = 1 << 3,
        DiagonalFront = 1 << 4,
        DiagonalBack = 1 << 5,
        FaceFront = 1 << 6,
        FaceSide = 1 << 7,
        FaceDiagonal = 1 << 8,
        Top = 1 << 9,
        Bottom = 1 << 10,
    }

    [Serializable]
    internal sealed class AvatarReferenceCaptureSettings
    {
        public AvatarReferenceView Views =
            AvatarReferenceView.Front |
            AvatarReferenceView.Back |
            AvatarReferenceView.Left |
            AvatarReferenceView.Right |
            AvatarReferenceView.FaceFront;
        public int Height = 2048;
        public bool FitToBounds = false;
        public bool TransparentBackground = true;
        public string BackgroundColor = "#FFFFFF";
        public bool UseHeadlight = true;
        public string SaveDirectory = "ReferenceCaptures";
        public string Subfolder = "{avatar}";
        public string FileName = AvatarReferenceCaptureProcess.DefaultFileName;

        internal AvatarReferenceCaptureSettings Clone()
        {
            return (AvatarReferenceCaptureSettings)MemberwiseClone();
        }
    }

    internal sealed class AvatarReferenceCaptureResult
    {
        public string OutputDirectory;
        public List<string> SavedPaths = new List<string>();
        public AvatarReferenceView SkippedViews = AvatarReferenceView.None;
    }

    internal static class AvatarReferenceCaptureProcess
    {
        internal const int MinimumHeight = 64;
        internal const int MaximumHeight = 8192;
        internal const string DefaultFileName = "{avatar}_{date}-{time}_{view}.png";

        private const string FileExtension = ".png";
        private const string UntitledSceneName = "Untitled";

        private const float MarginRatio = 0.04f;
        private const float PerspectiveFieldOfView = 30.0f;
        private const float FacePerspectiveFieldOfView = 45.0f;
        private const float FaceDiagonalYaw = 20.0f;
        private const float FaceDiagonalPitch = -8.0f;
        private const float HeadWeightThreshold = 0.5f;
        private const long FullQualityPixelCount = 4096L * 4096L;

        private static readonly ViewDefinition[] ViewDefinitions = new[]
        {
            new ViewDefinition(AvatarReferenceView.Front, "front", new Vector3(0.0f, 0.0f, -1.0f), false, false),
            new ViewDefinition(AvatarReferenceView.Back, "back", new Vector3(0.0f, 0.0f, 1.0f), false, false),
            new ViewDefinition(AvatarReferenceView.Left, "left", new Vector3(1.0f, 0.0f, 0.0f), false, false),
            new ViewDefinition(AvatarReferenceView.Right, "right", new Vector3(-1.0f, 0.0f, 0.0f), false, false),
            new ViewDefinition(AvatarReferenceView.Top, "top", new Vector3(0.0f, -1.0f, 0.0f), new Vector3(0.0f, 0.0f, -1.0f), false, false),
            new ViewDefinition(AvatarReferenceView.Bottom, "bottom", new Vector3(0.0f, 1.0f, 0.0f), new Vector3(0.0f, 0.0f, 1.0f), false, false),
            new ViewDefinition(AvatarReferenceView.DiagonalFront, "diagonal-front", new Vector3(1.0f, 0.0f, -1.0f), false, true),
            new ViewDefinition(AvatarReferenceView.DiagonalBack, "diagonal-back", new Vector3(-1.0f, 0.0f, 1.0f), false, true),
            new ViewDefinition(AvatarReferenceView.FaceFront, "face-front", new Vector3(0.0f, 0.0f, -1.0f), true, false),
            new ViewDefinition(AvatarReferenceView.FaceSide, "face-side", new Vector3(1.0f, 0.0f, 0.0f), true, false),
            new ViewDefinition(
                AvatarReferenceView.FaceDiagonal,
                "face-diagonal",
                Quaternion.Euler(FaceDiagonalPitch, 180.0f - FaceDiagonalYaw, 0.0f) * Vector3.forward,
                true,
                true
            ),
        };

        internal static string ResolveDirectory(string directory)
        {
            return Path.GetFullPath(directory, Path.GetDirectoryName(Application.dataPath));
        }

        internal static string ResolveOutputDirectory(AvatarReferenceCaptureSettings settings, GameObject avatar, DateTime timestamp)
        {
            var segments = (settings.Subfolder ?? "")
                .Split('/', '\\')
                .Select((s) => ExpandPathSegment(s, avatar, timestamp, null))
                .Where((s) => s.Length > 0);
            return Path.Combine(new[] { ResolveDirectory(settings.SaveDirectory) }.Concat(segments).ToArray());
        }

        internal static string ResolveFileName(AvatarReferenceCaptureSettings settings, GameObject avatar, DateTime timestamp, string viewName)
        {
            var template = RemoveFileExtension(settings.FileName ?? "");
            if (string.IsNullOrWhiteSpace(template)) template = RemoveFileExtension(DefaultFileName);
            if (!template.Contains("{view}")) template += "_{view}";
            return ExpandPathSegment(template, avatar, timestamp, viewName) + FileExtension;
        }

        private static string RemoveFileExtension(string fileName)
        {
            var trimmed = fileName.Trim();
            return trimmed.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase)
                ? trimmed.Substring(0, trimmed.Length - FileExtension.Length)
                : trimmed;
        }

        private static string ExpandPathSegment(string segment, GameObject avatar, DateTime timestamp, string viewName)
        {
            var expanded = segment
                .Replace("{date}", timestamp.ToString("yyyyMMdd"))
                .Replace("{time}", timestamp.ToString("HHmmss"));
            if (viewName != null) expanded = expanded.Replace("{view}", viewName);
            expanded = expanded.Replace("{scene}", ResolveSceneName(avatar));
            if (avatar != null) expanded = expanded.Replace("{avatar}", avatar.name);
            return SanitizeFileName(expanded).TrimStart().TrimEnd('.', ' ');
        }

        private static string ResolveSceneName(GameObject avatar)
        {
            var scene = avatar != null && avatar.scene.IsValid() ? avatar.scene : SceneManager.GetActiveScene();
            return string.IsNullOrEmpty(scene.name) ? UntitledSceneName : scene.name;
        }

        internal static bool IsSceneAvatar(GameObject avatar)
        {
            return avatar != null && !EditorUtility.IsPersistent(avatar) && avatar.scene.IsValid() && avatar.scene.isLoaded;
        }

        internal static AvatarReferenceCaptureResult Capture(GameObject avatar, AvatarReferenceCaptureSettings settings)
        {
            if (!IsSceneAvatar(avatar)) throw new ArgumentException(ZatoolsLocalization.FormatLocalized("arc.status.scene-avatar"));
            var renderers = avatar.GetComponentsInChildren<Renderer>(false)
                .Where((r) => r.enabled && !r.forceRenderingOff)
                .ToList();
            var geometry = CollectGeometry(avatar, renderers);
            var timestamp = DateTime.Now;
            var result = new AvatarReferenceCaptureResult { OutputDirectory = ResolveOutputDirectory(settings, avatar, timestamp) };
            if (geometry.Body.Count == 0) return result;

            var height = Mathf.Clamp(settings.Height, MinimumHeight, Mathf.Min(MaximumHeight, SystemInfo.maxTextureSize));
            var background = ColorUtility.TryParseHtmlString(settings.BackgroundColor, out var parsedColor) ? parsedColor : Color.white;

            Directory.CreateDirectory(result.OutputDirectory);
            using var stage = new CaptureStage(avatar.transform, renderers, settings.TransparentBackground, background, settings.UseHeadlight);
            foreach (var definition in ViewDefinitions)
            {
                if ((settings.Views & definition.View) == 0) continue;

                var points = definition.Face ? geometry.Head : geometry.Body;
                if (points.Count == 0)
                {
                    result.SkippedViews |= definition.View;
                    continue;
                }

                var path = Path.Combine(result.OutputDirectory, ResolveFileName(settings, avatar, timestamp, definition.Suffix));
                File.WriteAllBytes(path, stage.Render(FitFrame(points, geometry.Body, definition, height, settings.FitToBounds)));
                result.SavedPaths.Add(path);
            }

            return result;
        }

        private static string SanitizeFileName(string name)
        {
            var invalidCharacters = Path.GetInvalidFileNameChars();
            return new string(name.Select((c) => invalidCharacters.Contains(c) ? '_' : c).ToArray());
        }

        private static Geometry CollectGeometry(GameObject avatar, List<Renderer> renderers)
        {
            var root = avatar.transform;
            var worldToAvatar = Matrix4x4.TRS(root.position, root.rotation, Vector3.one).inverse;
            var animator = avatar.GetComponent<Animator>();
            var isHumanoid = animator != null && animator.isHuman;
            var head = isHumanoid ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
            var chest = isHumanoid ? animator.GetBoneTransform(HumanBodyBones.Chest) : null;
            var headLowerHeight = chest != null ? worldToAvatar.MultiplyPoint3x4(chest.position).y : float.NegativeInfinity;

            var geometry = new Geometry();
            var vertices = new List<Vector3>();
            var bakedMesh = new Mesh();
            try
            {
                foreach (var renderer in renderers)
                {
                    bool[] headMask = null;
                    if (renderer is SkinnedMeshRenderer skinned && skinned.sharedMesh != null)
                    {
                        skinned.BakeMesh(bakedMesh, true);
                        bakedMesh.GetVertices(vertices);
                        if (head != null) headMask = ComputeHeadMask(skinned, head);
                    }
                    else if (renderer is MeshRenderer && renderer.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh != null)
                    {
                        filter.sharedMesh.GetVertices(vertices);
                    }
                    else
                    {
                        continue;
                    }

                    var belongsToHead = head != null && renderer.transform.IsChildOf(head);
                    var toAvatar = worldToAvatar * renderer.transform.localToWorldMatrix;
                    for (var i = 0; i < vertices.Count; ++i)
                    {
                        var point = toAvatar.MultiplyPoint3x4(vertices[i]);
                        geometry.Body.Add(point);
                        if ((headMask != null ? headMask[i] : belongsToHead) && point.y >= headLowerHeight) geometry.Head.Add(point);
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(bakedMesh);
            }

            return geometry;
        }

        private static bool[] ComputeHeadMask(SkinnedMeshRenderer renderer, Transform head)
        {
            var mesh = renderer.sharedMesh;
            var bonesPerVertex = mesh.GetBonesPerVertex();
            if (bonesPerVertex.Length == 0) return null;

            var weights = mesh.GetAllBoneWeights();
            var headBones = renderer.bones.Select((b) => b != null && b.IsChildOf(head)).ToArray();
            var mask = new bool[bonesPerVertex.Length];
            var weightIndex = 0;
            for (var vertexIndex = 0; vertexIndex < mask.Length; ++vertexIndex)
            {
                var headWeight = 0.0f;
                for (var i = 0; i < bonesPerVertex[vertexIndex]; ++i)
                {
                    var weight = weights[weightIndex++];
                    if (weight.boneIndex < headBones.Length && headBones[weight.boneIndex]) headWeight += weight.weight;
                }
                mask[vertexIndex] = headWeight >= HeadWeightThreshold;
            }

            return mask;
        }

        private static Frame FitFrame(List<Vector3> points, List<Vector3> depthPoints, ViewDefinition definition, int height, bool fitToBounds)
        {
            var rotation = Quaternion.LookRotation(definition.Direction, definition.Up);
            return definition.Perspective
                ? FitPerspectiveFrame(points, depthPoints, rotation, definition.Face ? FacePerspectiveFieldOfView : PerspectiveFieldOfView, height)
                : FitOrthographicFrame(points, depthPoints, rotation, height, !fitToBounds);
        }

        private static (float Near, float Far) MeasureDepth(List<Vector3> points, Quaternion rotation)
        {
            var forward = rotation * Vector3.forward;
            var near = float.PositiveInfinity;
            var far = float.NegativeInfinity;
            foreach (var point in points)
            {
                var depth = Vector3.Dot(forward, point);
                near = Mathf.Min(near, depth);
                far = Mathf.Max(far, depth);
            }
            return (near, far);
        }

        private static Frame FitOrthographicFrame(List<Vector3> points, List<Vector3> depthPoints, Quaternion rotation, int height, bool centerOnOrigin)
        {
            var min = Vector3.positiveInfinity;
            var max = Vector3.negativeInfinity;
            foreach (var point in points)
            {
                min = Vector3.Min(min, point);
                max = Vector3.Max(max, point);
            }

            var halfX = centerOnOrigin ? Mathf.Max(-min.x, max.x) : (max.x - min.x) * 0.5f;
            var halfZ = centerOnOrigin ? Mathf.Max(-min.z, max.z) : (max.z - min.z) * 0.5f;
            var sizeY = max.y - min.y;
            var margin = Mathf.Max(sizeY, Mathf.Max(halfX, halfZ) * 2.0f) * MarginRatio;
            var boxCenter = centerOnOrigin ? new Vector3(0.0f, (min.y + max.y) * 0.5f, 0.0f) : (min + max) * 0.5f;
            var boxExtents = new Vector3(halfX + margin, sizeY * 0.5f + margin, halfZ + margin);

            var toView = Matrix4x4.Rotate(Quaternion.Inverse(rotation));
            var viewCenter = toView.MultiplyVector(boxCenter);
            var viewExtents = new Vector2(
                Mathf.Abs(toView.m00) * boxExtents.x + Mathf.Abs(toView.m01) * boxExtents.y + Mathf.Abs(toView.m02) * boxExtents.z,
                Mathf.Abs(toView.m10) * boxExtents.x + Mathf.Abs(toView.m11) * boxExtents.y + Mathf.Abs(toView.m12) * boxExtents.z
            );

            var pixelsPerUnit = FitPixelDensity(height, boxExtents, SystemInfo.maxTextureSize);
            var width = EvenPixels(viewExtents.x * pixelsPerUnit);
            var frameHeight = Mathf.Abs((rotation * Vector3.up).y) > 0.99f
                ? Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(boxExtents.y * 2, 0.0001f) * pixelsPerUnit), 1, height)
                : EvenPixels(viewExtents.y * pixelsPerUnit);
            var (nearDepth, farDepth) = MeasureDepth(depthPoints, rotation);
            var depthPadding = Mathf.Max((farDepth - nearDepth) * 0.05f, 0.01f);

            return new Frame
            {
                Position = rotation * new Vector3(viewCenter.x, viewCenter.y, nearDepth - depthPadding),
                Rotation = rotation,
                Orthographic = true,
                OrthographicSize = frameHeight / pixelsPerUnit * 0.5f,
                FieldOfView = PerspectiveFieldOfView,
                Near = depthPadding * 0.5f,
                Far = farDepth - nearDepth + depthPadding * 2.0f,
                Width = width,
                Height = frameHeight,
            };
        }

        // Keep the same scale across the six axis-aligned views, including top and bottom.
        internal static float FitPixelDensity(int height, Vector3 extents, int textureLimit)
        {
            var requested = height / Mathf.Max(extents.y * 2, 0.0001f);
            var largestSide = 2 * Mathf.Max(extents.x, Mathf.Max(extents.y, extents.z));
            return Mathf.Min(requested, textureLimit / Mathf.Max(largestSide, 0.0001f));
        }

        private static int EvenPixels(float halfPixels)
        {
            return Mathf.Clamp(Mathf.CeilToInt(halfPixels - 0.001f), 1, SystemInfo.maxTextureSize / 2) * 2;
        }

        private static Frame FitPerspectiveFrame(List<Vector3> points, List<Vector3> depthPoints, Quaternion rotation, float fieldOfView, int height)
        {
            var toView = Quaternion.Inverse(rotation);
            var viewPoints = points.Select((p) => toView * p).ToArray();

            var min = Vector3.positiveInfinity;
            var max = Vector3.negativeInfinity;
            foreach (var point in viewPoints)
            {
                min = Vector3.Min(min, point);
                max = Vector3.Max(max, point);
            }
            var center = (min + max) * 0.5f;
            var size = max - min;

            var margin = size.y * MarginRatio;
            var frameHeight = Mathf.Max(size.y + margin * 2.0f, 0.0001f);
            var frameWidth = Mathf.Max(size.x + margin * 2.0f, 0.0001f);
            var width = Mathf.Clamp(Mathf.CeilToInt(height * frameWidth / frameHeight), 1, SystemInfo.maxTextureSize);
            var (nearDepth, farDepth) = MeasureDepth(depthPoints, rotation);
            var depthPadding = Mathf.Max((farDepth - nearDepth) * 0.05f, 0.01f);

            var tangent = Mathf.Tan(fieldOfView * 0.5f * Mathf.Deg2Rad);
            var usableTangentY = Mathf.Max(tangent * size.y / frameHeight, 0.0001f);
            var usableTangentX = Mathf.Max(tangent * width / height * size.x / frameWidth, 0.0001f);
            var cameraDepth = float.PositiveInfinity;
            foreach (var point in viewPoints)
            {
                var requiredDistance = Mathf.Max(
                    Mathf.Abs(point.x - center.x) / usableTangentX,
                    Mathf.Abs(point.y - center.y) / usableTangentY
                );
                cameraDepth = Mathf.Min(cameraDepth, point.z - requiredDistance);
            }

            return new Frame
            {
                Position = rotation * new Vector3(center.x, center.y, cameraDepth),
                Rotation = rotation,
                Orthographic = false,
                OrthographicSize = frameHeight * 0.5f,
                FieldOfView = fieldOfView,
                Near = Mathf.Max((nearDepth - cameraDepth) * 0.5f, 0.01f),
                Far = farDepth - cameraDepth + depthPadding,
                Width = width,
                Height = height,
            };
        }

        private readonly struct ViewDefinition
        {
            public readonly AvatarReferenceView View;
            public readonly string Suffix;
            public readonly Vector3 Direction;
            public readonly Vector3 Up;
            public readonly bool Face;
            public readonly bool Perspective;

            public ViewDefinition(AvatarReferenceView view, string suffix, Vector3 direction, bool face, bool perspective)
                : this(view, suffix, direction, Vector3.up, face, perspective)
            {
            }

            public ViewDefinition(AvatarReferenceView view, string suffix, Vector3 direction, Vector3 up, bool face, bool perspective)
            {
                View = view;
                Suffix = suffix;
                Direction = direction;
                Up = up;
                Face = face;
                Perspective = perspective;
            }
        }

        private sealed class Geometry
        {
            public readonly List<Vector3> Body = new List<Vector3>();
            public readonly List<Vector3> Head = new List<Vector3>();
        }

        private struct Frame
        {
            public Vector3 Position;
            public Quaternion Rotation;
            public bool Orthographic;
            public float OrthographicSize;
            public float FieldOfView;
            public float Near;
            public float Far;
            public int Width;
            public int Height;
        }

        internal static int FindCaptureLayer(IEnumerable<GameObject> objects)
        {
            var used = 0;
            foreach (var obj in objects)
            {
                if (obj.scene.IsValid()) used |= 1 << obj.layer;
            }
            for (var layer = 31; layer >= 8; --layer)
            {
                if ((used & (1 << layer)) == 0) return layer;
            }
            throw new InvalidOperationException(ZatoolsLocalization.FormatLocalized("arc.status.no-layer"));
        }

        private sealed class CaptureStage : IDisposable
        {
            private readonly Transform _avatarRoot;
            private readonly bool _transparent;
            private readonly List<(GameObject Target, int Layer)> _originalLayers = new List<(GameObject, int)>();
            private readonly List<Light> _disabledLights = new List<Light>();
            private readonly GameObject _rig;
            private readonly Camera _camera;

            internal CaptureStage(Transform avatarRoot, List<Renderer> renderers, bool transparent, Color background, bool useHeadlight)
            {
                _avatarRoot = avatarRoot;
                _transparent = transparent;

                var layer = FindCaptureLayer(Resources.FindObjectsOfTypeAll<GameObject>());
                foreach (var target in renderers.Select((r) => r.gameObject).Distinct())
                {
                    _originalLayers.Add((target, target.layer));
                    target.layer = layer;
                }

                _rig = new GameObject("ZatoolsAvatarReferenceCapture") { hideFlags = HideFlags.HideAndDontSave };
                var cameraObject = new GameObject("Camera") { hideFlags = HideFlags.HideAndDontSave };
                cameraObject.transform.SetParent(_rig.transform, false);

                _camera = cameraObject.AddComponent<Camera>();
                _camera.enabled = false;
                _camera.clearFlags = CameraClearFlags.SolidColor;
                _camera.backgroundColor = transparent ? Color.clear : new Color(background.r, background.g, background.b, 1.0f);
                _camera.cullingMask = 1 << layer;
                _camera.allowHDR = false;
                _camera.allowMSAA = true;
                _camera.useOcclusionCulling = false;

                if (!useHeadlight) return;

                foreach (var light in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                {
                    if (!light.enabled) continue;
                    light.enabled = false;
                    _disabledLights.Add(light);
                }
                var headlight = cameraObject.AddComponent<Light>();
                headlight.type = LightType.Directional;
                headlight.color = Color.white;
                headlight.intensity = 1.0f;
                headlight.shadows = LightShadows.None;
                headlight.cullingMask = 1 << layer;
            }

            internal byte[] Render(Frame frame)
            {
                _camera.transform.SetPositionAndRotation(
                    _avatarRoot.position + _avatarRoot.rotation * frame.Position,
                    _avatarRoot.rotation * frame.Rotation
                );
                _camera.orthographic = frame.Orthographic;
                _camera.orthographicSize = frame.OrthographicSize;
                _camera.fieldOfView = frame.FieldOfView;
                _camera.nearClipPlane = frame.Near;
                _camera.farClipPlane = frame.Far;

                var descriptor = new RenderTextureDescriptor(frame.Width, frame.Height, RenderTextureFormat.ARGB32, 24)
                {
                    sRGB = true,
                    msaaSamples = (long)frame.Width * frame.Height > FullQualityPixelCount ? 2 : 8,
                };
                var renderTexture = RenderTexture.GetTemporary(descriptor);
                var previousActive = RenderTexture.active;
                Texture2D texture = null;
                try
                {
                    _camera.targetTexture = renderTexture;
                    _camera.Render();

                    RenderTexture.active = renderTexture;
                    texture = new Texture2D(frame.Width, frame.Height, _transparent ? TextureFormat.RGBA32 : TextureFormat.RGB24, false);
                    texture.ReadPixels(new Rect(0, 0, frame.Width, frame.Height), 0, 0, false);
                    if (_transparent) Unpremultiply(texture);
                    return texture.EncodeToPNG();
                }
                finally
                {
                    _camera.targetTexture = null;
                    RenderTexture.active = previousActive;
                    RenderTexture.ReleaseTemporary(renderTexture);
                    if (texture != null) Object.DestroyImmediate(texture);
                }
            }

            public void Dispose()
            {
                foreach (var (target, layer) in _originalLayers)
                {
                    if (target != null) target.layer = layer;
                }
                foreach (var light in _disabledLights)
                {
                    if (light != null) light.enabled = true;
                }
                Object.DestroyImmediate(_rig);
            }

            private static void Unpremultiply(Texture2D texture)
            {
                var linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
                var pixels = texture.GetPixels32();
                for (var i = 0; i < pixels.Length; ++i)
                {
                    var pixel = pixels[i];
                    if (pixel.a == 0 || pixel.a == 255) continue;

                    var alpha = pixel.a / 255.0f;
                    pixel.r = Unpremultiply(pixel.r, alpha, linear);
                    pixel.g = Unpremultiply(pixel.g, alpha, linear);
                    pixel.b = Unpremultiply(pixel.b, alpha, linear);
                    pixels[i] = pixel;
                }
                texture.SetPixels32(pixels);
            }

            private static byte Unpremultiply(byte value, float alpha, bool linear)
            {
                var normalized = value / 255.0f;
                var straight = linear
                    ? Mathf.LinearToGammaSpace(Mathf.Min(Mathf.GammaToLinearSpace(normalized) / alpha, 1.0f))
                    : Mathf.Min(normalized / alpha, 1.0f);
                return (byte)Mathf.RoundToInt(straight * 255.0f);
            }
        }
    }
}
