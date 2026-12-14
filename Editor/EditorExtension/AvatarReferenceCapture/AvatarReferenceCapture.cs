using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor;
using UnityEditor.UIElements;
using nadena.dev.ndmf.runtime;
using KusakaFactory.Zatools.Localization;

namespace KusakaFactory.Zatools.EditorExtension.AvatarReferenceCapture
{
    internal sealed class AvatarReferenceCapture : EditorWindow
    {
        [SerializeField]
        private GameObject TargetAvatar;
        [SerializeField]
        private AvatarReferenceCaptureSettings Settings = new AvatarReferenceCaptureSettings();

        private readonly Dictionary<AvatarReferenceView, Button> _viewButtons = new Dictionary<AvatarReferenceView, Button>();
        private SerializedObject _serializedObject;
        private IntegerField _fieldHeight;
        private ColorField _fieldBackgroundColor;
        private TextField _fieldSaveDirectory;
        private Label _labelOutputPath;
        private Button _buttonCapture;
        private Button _buttonReveal;
        private HelpBox _statusBox;
        private string _lastSavedPath;

        [MenuItem("Window/Zatools: kb10uy's Various Tools/Avatar Reference Capture")]
        internal static void OpenWindow()
        {
            GetWindow<AvatarReferenceCapture>("Avatar Reference Capture");
        }

        internal void OnEnable()
        {
            Settings = (ZatoolsConfiguration.Current.AvatarReferenceCapture ?? new AvatarReferenceCaptureSettings()).Clone();
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        internal void OnDisable()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            SaveSettings();
        }

        internal void CreateGUI()
        {
            AssignDefaultAvatar();

            var visualTree = ZatoolsResources.LoadVisualTreeByGuid("c059313a3d314bf68e28062196e54d35");
            visualTree.CloneTree(rootVisualElement);
            _serializedObject = new SerializedObject(this);
            rootVisualElement.Bind(_serializedObject);
            ZatoolsLocalization.UILocalizer.ApplyLocalizationFor(rootVisualElement);

            _viewButtons.Clear();
            foreach (AvatarReferenceView view in Enum.GetValues(typeof(AvatarReferenceView)))
            {
                if (view == AvatarReferenceView.None) continue;
                var button = rootVisualElement.Q<Button>($"ButtonView{view}");
                button.clicked += () => ToggleView(view);
                _viewButtons.Add(view, button);
            }

            _fieldHeight = rootVisualElement.Q<IntegerField>("FieldHeight");
            _fieldHeight.RegisterValueChangedCallback((e) =>
            {
                var clamped = Mathf.Clamp(e.newValue, AvatarReferenceCaptureProcess.MinimumHeight, AvatarReferenceCaptureProcess.MaximumHeight);
                if (clamped != e.newValue) _fieldHeight.value = clamped;
            });

            _fieldBackgroundColor = rootVisualElement.Q<ColorField>("FieldBackgroundColor");
            _fieldBackgroundColor.SetValueWithoutNotify(
                ColorUtility.TryParseHtmlString(Settings.BackgroundColor, out var backgroundColor) ? backgroundColor : Color.white
            );
            _fieldBackgroundColor.RegisterValueChangedCallback((e) => SetBackgroundColor(e.newValue));

            _fieldSaveDirectory = rootVisualElement.Q<TextField>("FieldSaveDirectory");
            rootVisualElement.Q<Button>("ButtonOpenSaveDirectory").clicked += OpenSaveDirectory;
            _labelOutputPath = rootVisualElement.Q<Label>("LabelOutputPath");

            _buttonCapture = rootVisualElement.Q<Button>("ButtonCapture");
            _buttonCapture.clicked += Capture;
            _buttonReveal = rootVisualElement.Q<Button>("ButtonReveal");
            _buttonReveal.clicked += () => EditorUtility.RevealInFinder(_lastSavedPath);
            _statusBox = rootVisualElement.Q<HelpBox>("StatusBox");

            rootVisualElement.TrackSerializedObjectValue(_serializedObject, (so) => UpdateState());
            UpdateState();
        }

        private void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredPlayMode && change != PlayModeStateChange.EnteredEditMode) return;
            AssignDefaultAvatar();
            if (_buttonCapture != null) UpdateState();
        }

        private void AssignDefaultAvatar()
        {
            if (TargetAvatar != null) return;

            var selected = Selection.activeTransform != null ? RuntimeUtil.FindAvatarInParents(Selection.activeTransform) : null;
            TargetAvatar = selected != null ? selected.gameObject : RuntimeUtil.FindAvatarRoots().FirstOrDefault();
            _serializedObject?.Update();
        }

        private void ToggleView(AvatarReferenceView view)
        {
            _serializedObject.Update();
            var property = _serializedObject.FindProperty("Settings.Views");
            property.enumValueFlag = (int)((AvatarReferenceView)property.enumValueFlag ^ view);
            _serializedObject.ApplyModifiedPropertiesWithoutUndo();
            UpdateState();
        }

        private void SetBackgroundColor(Color color)
        {
            _serializedObject.Update();
            _serializedObject.FindProperty("Settings.BackgroundColor").stringValue = $"#{ColorUtility.ToHtmlStringRGB(color)}";
            _serializedObject.ApplyModifiedPropertiesWithoutUndo();
        }

        private void OpenSaveDirectory()
        {
            var currentDirectory = string.IsNullOrWhiteSpace(Settings.SaveDirectory) ? "" : AvatarReferenceCaptureProcess.ResolveDirectory(Settings.SaveDirectory);
            var selectedDirectory = EditorUtility.OpenFolderPanel("Avatar Reference Capture", currentDirectory, "");
            if (!string.IsNullOrEmpty(selectedDirectory)) _fieldSaveDirectory.value = selectedDirectory;
        }

        private void UpdateState()
        {
            var checkedColor = EditorGUIUtility.isProSkin ? new Color32(0x46, 0x60, 0x7C, 0xFF) : new Color32(0x96, 0xC3, 0xFB, 0xFF);
            foreach (var (view, button) in _viewButtons)
            {
                button.style.backgroundColor = (Settings.Views & view) != 0 ? new StyleColor(checkedColor) : new StyleColor(StyleKeyword.Null);
            }
            _fieldBackgroundColor.SetEnabled(!Settings.TransparentBackground);
            _labelOutputPath.text = string.IsNullOrWhiteSpace(Settings.SaveDirectory) ? "" : ResolveOutputPathPreview();
            var validAvatar = AvatarReferenceCaptureProcess.IsSceneAvatar(TargetAvatar);
            rootVisualElement.Q<HelpBox>("AvatarWarning").style.display =
                TargetAvatar != null && !validAvatar ? DisplayStyle.Flex : DisplayStyle.None;
            _buttonCapture.SetEnabled(
                validAvatar &&
                Settings.Views != AvatarReferenceView.None &&
                !string.IsNullOrWhiteSpace(Settings.SaveDirectory)
            );
            _buttonReveal.SetEnabled(!string.IsNullOrEmpty(_lastSavedPath));
        }

        private string ResolveOutputPathPreview()
        {
            var timestamp = DateTime.Now;
            return Path.Combine(
                AvatarReferenceCaptureProcess.ResolveOutputDirectory(Settings, TargetAvatar, timestamp),
                AvatarReferenceCaptureProcess.ResolveFileName(Settings, TargetAvatar, timestamp, null)
            );
        }

        private void SaveSettings()
        {
            ZatoolsConfiguration.Current.AvatarReferenceCapture = Settings.Clone();
            ZatoolsConfiguration.Save();
        }

        private void Capture()
        {
            SaveSettings();
            try
            {
                var result = AvatarReferenceCaptureProcess.Capture(TargetAvatar, Settings);
                var savedMessage = ZatoolsLocalization.FormatLocalized("arc.status.saved", result.SavedPaths.Count.ToString(), result.OutputDirectory);
                if (result.SavedPaths.Count > 0) _lastSavedPath = result.SavedPaths[0];

                if (result.SkippedViews != AvatarReferenceView.None)
                {
                    var skippedMessage = ZatoolsLocalization.FormatLocalized("arc.status.face-skipped");
                    ShowStatus(HelpBoxMessageType.Warning, result.SavedPaths.Count > 0 ? $"{savedMessage}\n{skippedMessage}" : skippedMessage);
                }
                else if (result.SavedPaths.Count == 0)
                {
                    ShowStatus(HelpBoxMessageType.Error, ZatoolsLocalization.FormatLocalized("arc.status.no-renderers"));
                }
                else
                {
                    ShowStatus(HelpBoxMessageType.Info, savedMessage);
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                ShowStatus(HelpBoxMessageType.Error, e.Message);
            }
            UpdateState();
        }

        private void ShowStatus(HelpBoxMessageType type, string message)
        {
            _statusBox.messageType = type;
            _statusBox.text = message;
            _statusBox.style.display = DisplayStyle.Flex;
        }
    }
}
