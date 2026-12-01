using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace MusicPlayer.Editor
{
    public class MusicPlayerEditorWindow : EditorWindow
    {
        private const string ImportedFolder = "Assets/AvatarMusicPlayer/ImportedMusic";
        private const string ImportedCoversFolder = "Assets/AvatarMusicPlayer/ImportedMusic/Covers";
        private const string StylesheetPath = "Assets/AvatarMusicPlayer/Editor/UI/MusicPlayerEditorWindow.uss";

        private static readonly string[] SupportedImageExts = { ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".tga" };
        private static readonly string[] SupportedAudioExts = { ".mp3", ".wav", ".ogg", ".flac", ".aiff" };
        private static readonly string[] SupportedLrcExts = { ".lrc", ".txt" };

        private AvatarMusicPlayer _target;
        private int _selectedTrackIndex = 0;
        private int _activeTab = 0; // 0 = Track & Lyrics, 1 = Appearance & Preview
        private AudioClip _previewingClip;

        private ObjectField _targetField;
        private ScrollView _trackListScroll;
        private VisualElement _detailContainer;
        private Label _trackCountBadge;
        private Label _statusLabel;
        private VisualElement _dropZone;
        private Button _tabTrackBtn;
        private Button _tabSettingsBtn;

        [MenuItem("Tools/音乐导入工具", priority = 10)]
        public static void OpenWindow()
        {
            var win = GetWindow<MusicPlayerEditorWindow>();
            win.titleContent = new GUIContent("音乐导入工具");
            win.minSize = new Vector2(820, 580);
            win.Show();
        }

        public static void OpenWithTarget(AvatarMusicPlayer player)
        {
            var win = GetWindow<MusicPlayerEditorWindow>();
            win.titleContent = new GUIContent("音乐导入工具");
            win.minSize = new Vector2(820, 580);
            win._target = player;
            win.Show();
            win.RefreshUI();
        }

        [MenuItem("GameObject/音乐播放器/非破坏式安装到选中模型 (Modular Avatar)", false, 20)]
        public static void MenuInstallToSelectedAvatar()
        {
            var inst = MusicPlayerInstaller.InstallPrefabToActiveAvatar();
            if (inst != null)
            {
                OpenWithTarget(inst.GetComponent<AvatarMusicPlayer>());
            }
        }

        private void OnDisable()
        {
            StopPreviewAudio();
        }

        public void CreateGUI()
        {
            var root = rootVisualElement;
            root.Clear();
            root.AddToClassList("mp-root");

            var uss = AssetDatabase.LoadAssetAtPath<StyleSheet>(StylesheetPath);
            if (uss != null) root.styleSheets.Add(uss);

            if (_target == null)
            {
                _target = FindFirstObjectByType<AvatarMusicPlayer>();
            }

            // 1. Header Bar
            var header = new VisualElement();
            header.AddToClassList("mp-header");

            var titleGroup = new VisualElement();
            titleGroup.AddToClassList("mp-title-group");
            var titleLbl = new Label("音乐导入工具");
            titleLbl.AddToClassList("mp-title");
            var subLbl = new Label("Modular Avatar 非破坏式安装 · 封面自动取色主题 · 同步歌词 · 手指滑动歌单 · 多人触控");
            subLbl.AddToClassList("mp-subtitle");
            titleGroup.Add(titleLbl);
            titleGroup.Add(subLbl);
            header.Add(titleGroup);

            var toolbar = new VisualElement();
            toolbar.AddToClassList("mp-toolbar");

            _targetField = new ObjectField { objectType = typeof(AvatarMusicPlayer), allowSceneObjects = true };
            _targetField.style.width = 185;
            _targetField.value = _target;
            _targetField.RegisterValueChangedCallback(evt =>
            {
                _target = evt.newValue as AvatarMusicPlayer;
                _selectedTrackIndex = 0;
                RefreshUI();
            });
            toolbar.Add(_targetField);

            var installBtn = new Button(OnInstallToAvatar) { text = "安装到模型 (MA)" };
            installBtn.AddToClassList("mp-btn");
            installBtn.AddToClassList("mp-btn-success");
            toolbar.Add(installBtn);

            var buildBtn = new Button(OnBuildClicked) { text = "一键构建/更新" };
            buildBtn.AddToClassList("mp-btn");
            buildBtn.AddToClassList("mp-btn-primary");
            toolbar.Add(buildBtn);

            header.Add(toolbar);
            root.Add(header);

            // 2. Quick Drag & Drop Import Zone
            _dropZone = new VisualElement();
            _dropZone.AddToClassList("mp-dropzone");

            var dzTitle = new Label("🎵 拖拽音频 (.mp3 / .wav / .ogg / .flac)、.lrc 歌词、封面图片或整个音乐文件夹到此处快捷导入");
            dzTitle.AddToClassList("mp-dropzone-title");
            var dzHint = new Label("自动解析 MP3 (ID3v2/v1) / FLAC / OGG / WAV 内嵌歌名、歌手、封面、同步歌词 (USLT/SYLT/LYRICS)，并自动取样封面主题色");
            dzHint.AddToClassList("mp-dropzone-hint");

            var dzRow = new VisualElement { style = { flexDirection = FlexDirection.Row, marginTop = 6 } };
            var folderBtn = new Button(OnImportFolderClicked) { text = "📂 从文件夹批量导入" };
            folderBtn.AddToClassList("mp-btn");
            var addEmptyBtn = new Button(OnAddEmptyTrack) { text = "+ 手动添加空白曲目" };
            addEmptyBtn.AddToClassList("mp-btn");
            var compressAllBtn = new Button(OnCompressAllClicked) { text = "🗜 一键压缩全部歌曲" };
            compressAllBtn.AddToClassList("mp-btn");
            dzRow.Add(folderBtn);
            dzRow.Add(addEmptyBtn);
            dzRow.Add(compressAllBtn);

            _dropZone.Add(dzTitle);
            _dropZone.Add(dzHint);
            _dropZone.Add(dzRow);
            SetupDragAndDrop(_dropZone);
            root.Add(_dropZone);

            // 3. Main Split Body
            var body = new VisualElement();
            body.AddToClassList("mp-body");

            // Left Pane: Playlist
            var leftPane = new VisualElement();
            leftPane.AddToClassList("mp-left-pane");

            var listHeader = new VisualElement();
            listHeader.AddToClassList("mp-section-header");
            var listTitle = new Label("音乐列表 (支持手指上下滑动)");
            listTitle.AddToClassList("mp-section-title");
            _trackCountBadge = new Label("0 首");
            _trackCountBadge.AddToClassList("mp-badge");
            listHeader.Add(listTitle);
            listHeader.Add(_trackCountBadge);
            leftPane.Add(listHeader);

            _trackListScroll = new ScrollView();
            _trackListScroll.style.flexGrow = 1;
            leftPane.Add(_trackListScroll);
            body.Add(leftPane);

            // Right Pane: Tabs + Details
            var rightPane = new VisualElement();
            rightPane.AddToClassList("mp-right-pane");

            var tabs = new VisualElement();
            tabs.AddToClassList("mp-tabs");
            _tabTrackBtn = new Button(() => { _activeTab = 0; RefreshRightPane(); }) { text = "曲目详情 & 歌词编辑" };
            _tabTrackBtn.AddToClassList("mp-tab");
            _tabSettingsBtn = new Button(() => { _activeTab = 1; RefreshRightPane(); }) { text = "主题 · 体积优化 & 预览" };
            _tabSettingsBtn.AddToClassList("mp-tab");
            tabs.Add(_tabTrackBtn);
            tabs.Add(_tabSettingsBtn);
            rightPane.Add(tabs);

            _detailContainer = new ScrollView();
            _detailContainer.style.flexGrow = 1;
            rightPane.Add(_detailContainer);
            body.Add(rightPane);

            root.Add(body);

            // 4. Bottom Status Bar
            var statusBar = new VisualElement();
            statusBar.AddToClassList("mp-status-bar");
            _statusLabel = new Label("就绪");
            statusBar.Add(_statusLabel);
            root.Add(statusBar);

            RefreshUI();
        }

        private void SetupDragAndDrop(VisualElement zone)
        {
            zone.RegisterCallback<DragUpdatedEvent>(evt =>
            {
                if ((DragAndDrop.paths != null && DragAndDrop.paths.Length > 0) ||
                    (DragAndDrop.objectReferences != null && DragAndDrop.objectReferences.Length > 0))
                {
                    DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                    zone.AddToClassList("mp-dropzone-active");
                }
            });

            zone.RegisterCallback<DragLeaveEvent>(_ => zone.RemoveFromClassList("mp-dropzone-active"));

            zone.RegisterCallback<DragPerformEvent>(evt =>
            {
                zone.RemoveFromClassList("mp-dropzone-active");
                DragAndDrop.AcceptDrag();
                HandleDroppedItems(DragAndDrop.paths, DragAndDrop.objectReferences);
            });
        }

        private void SetupCoverDropTarget(VisualElement element, int trackIndex)
        {
            element.RegisterCallback<DragUpdatedEvent>(evt =>
            {
                if (HasDroppableCover(DragAndDrop.paths, DragAndDrop.objectReferences))
                {
                    DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                    element.AddToClassList("mp-cover-drop-active");
                    evt.StopPropagation();
                }
            });

            element.RegisterCallback<DragLeaveEvent>(_ => element.RemoveFromClassList("mp-cover-drop-active"));

            element.RegisterCallback<DragPerformEvent>(evt =>
            {
                element.RemoveFromClassList("mp-cover-drop-active");
                if (!HasDroppableCover(DragAndDrop.paths, DragAndDrop.objectReferences)) return;

                DragAndDrop.AcceptDrag();
                evt.StopPropagation();

                Texture2D imported = ResolveDroppedCoverTexture(DragAndDrop.paths, DragAndDrop.objectReferences);
                if (imported != null && _target != null && trackIndex >= 0 && trackIndex < _target.tracks.Count)
                {
                    AssignCoverToTrack(trackIndex, imported);
                }
            });
        }

        private static bool HasDroppableCover(string[] paths, UnityEngine.Object[] objs)
        {
            if (objs != null)
            {
                foreach (var o in objs)
                {
                    if (o is Texture2D || o is Sprite) return true;
                }
            }
            if (paths != null)
            {
                foreach (string p in paths)
                {
                    if (File.Exists(p) && SupportedImageExts.Contains(Path.GetExtension(p).ToLowerInvariant()))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static Texture2D ResolveDroppedCoverTexture(string[] paths, UnityEngine.Object[] objs)
        {
            if (objs != null)
            {
                foreach (var o in objs)
                {
                    if (o is Texture2D tex) return tex;
                    if (o is Sprite sp && sp.texture != null) return sp.texture;
                }
            }

            if (paths != null)
            {
                foreach (string p in paths)
                {
                    if (File.Exists(p) && SupportedImageExts.Contains(Path.GetExtension(p).ToLowerInvariant()))
                    {
                        return ImportCoverImageFile(p);
                    }
                }
            }

            return null;
        }

        private static Texture2D ImportCoverImageFile(string fullOrUnityPath)
        {
            string unityPath = EnsureAssetInProject(fullOrUnityPath, ImportedCoversFolder);
            if (string.IsNullOrEmpty(unityPath)) return null;

            var importer = AssetImporter.GetAtPath(unityPath) as TextureImporter;
            if (importer != null)
            {
                bool changed = false;
                if (importer.textureType != TextureImporterType.Default) { importer.textureType = TextureImporterType.Default; changed = true; }
                if (!importer.sRGBTexture) { importer.sRGBTexture = true; changed = true; }
                if (importer.npotScale != TextureImporterNPOTScale.None) { importer.npotScale = TextureImporterNPOTScale.None; changed = true; }
                if (changed)
                {
                    importer.SaveAndReimport();
                }
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(unityPath);
        }

        private void AssignCoverToTrack(int trackIndex, Texture2D coverTex)
        {
            if (_target == null || trackIndex < 0 || trackIndex >= _target.tracks.Count) return;

            var tr = _target.tracks[trackIndex];
            Undo.RecordObject(_target, "Assign Track Cover");
            tr.cover = coverTex;

            if (_target.settings.autoThemeFromCover && tr.autoAccentColor && coverTex != null)
            {
                tr.accentColor = AtlasTextureBaker.SampleThemeColorFromCover(coverTex);
            }

            _selectedTrackIndex = trackIndex;
            _target.previewTrackIndex = trackIndex;
            EditorUtility.SetDirty(_target);
            MusicPlayerBuilder.ApplyPreviewState(_target);
            SceneView.RepaintAll();
            SetStatus($"已为「{tr.title}」导入封面并自动取样主题色（点击“一键构建/更新”刷新面板贴图）");
            RefreshUI();
        }

        private void HandleDroppedItems(string[] paths, UnityEngine.Object[] objs)
        {
            if (!EnsureTargetExists()) return;

            // Check if ONLY a Texture2D / Sprite Unity object was dropped from Project window
            if ((paths == null || paths.Length == 0) && objs != null && objs.Length > 0)
            {
                Texture2D droppedCover = ResolveDroppedCoverTexture(null, objs);
                if (droppedCover != null && _target.tracks.Count > 0)
                {
                    int idx = Mathf.Clamp(_selectedTrackIndex, 0, _target.tracks.Count - 1);
                    AssignCoverToTrack(idx, droppedCover);
                    return;
                }
            }

            var fileList = new List<string>();
            if (paths != null)
            {
                foreach (string p in paths)
                {
                    if (Directory.Exists(p))
                    {
                        fileList.AddRange(Directory.GetFiles(p, "*.*", SearchOption.AllDirectories));
                    }
                    else if (File.Exists(p))
                    {
                        fileList.Add(p);
                    }
                }
            }

            if (objs != null)
            {
                foreach (var obj in objs)
                {
                    string assetPath = AssetDatabase.GetAssetPath(obj);
                    if (!string.IsNullOrEmpty(assetPath) && File.Exists(assetPath))
                    {
                        fileList.Add(Path.GetFullPath(assetPath));
                    }
                }
            }

            int added = QuickImportFiles(fileList);
            SetStatus($"快捷导入完成：新增/更新 {added} 个曲目资源（点击“一键构建/更新”即可生效）");
            RefreshUI();
        }

        private void OnImportFolderClicked()
        {
            if (!EnsureTargetExists()) return;
            string folder = EditorUtility.OpenFolderPanel("选择包含音乐/歌词/封面的文件夹", "", "");
            if (string.IsNullOrEmpty(folder)) return;

            var files = Directory.GetFiles(folder, "*.*", SearchOption.AllDirectories).ToList();
            int added = QuickImportFiles(files);
            SetStatus($"文件夹导入完成：共导入 {added} 首歌曲");
            RefreshUI();
        }

        private int QuickImportFiles(List<string> rawFiles)
        {
            if (rawFiles == null || rawFiles.Count == 0) return 0;

            var audioFiles = new List<string>();
            var lrcByStem = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var imgByStem = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (string f in rawFiles.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                string stem = Path.GetFileNameWithoutExtension(f);
                if (SupportedAudioExts.Contains(ext)) audioFiles.Add(f);
                else if (SupportedLrcExts.Contains(ext)) lrcByStem[stem] = f;
                else if (SupportedImageExts.Contains(ext)) imgByStem[stem] = f;
            }

            // If user dropped ONLY a cover or .lrc onto the global drop zone, attach it to the selected track!
            if (audioFiles.Count == 0 && _target.tracks.Count > 0 && _selectedTrackIndex >= 0 && _selectedTrackIndex < _target.tracks.Count)
            {
                var curTrack = _target.tracks[_selectedTrackIndex];
                Undo.RecordObject(_target, "Attach Track Asset");
                int updated = 0;

                if (lrcByStem.Count > 0)
                {
                    string lrcFile = lrcByStem.Values.First();
                    string assetPath = EnsureAssetInProject(lrcFile, ImportedFolder);
                    curTrack.lrcAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(assetPath);
                    curTrack.inlineLrc = File.ReadAllText(lrcFile, Encoding.UTF8);
                    updated++;
                }
                if (imgByStem.Count > 0)
                {
                    string imgFile = imgByStem.Values.First();
                    curTrack.cover = ImportCoverImageFile(imgFile);
                    if (_target.settings.autoThemeFromCover && curTrack.autoAccentColor && curTrack.cover != null)
                    {
                        curTrack.accentColor = AtlasTextureBaker.SampleThemeColorFromCover(curTrack.cover);
                    }
                    updated++;
                }
                EditorUtility.SetDirty(_target);
                MusicPlayerBuilder.ApplyPreviewState(_target);
                return updated;
            }

            MusicPlayerBuilder.EnsureDirectory(ImportedFolder);
            Undo.RecordObject(_target, "Quick Import Tracks");

            int count = 0;
            foreach (string audioPath in audioFiles)
            {
                string stem = Path.GetFileNameWithoutExtension(audioPath);
                string dir = Path.GetDirectoryName(audioPath) ?? string.Empty;

                // 1. Copy audio into Assets if outside project + optional automatic VRChat size compression
                string unityAudioPath = EnsureAssetInProject(audioPath, ImportedFolder);
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(unityAudioPath);
                if (clip != null && _target.settings.autoCompressOnImport &&
                    _target.settings.audioCompressionPreset != AudioCompressionPreset.Original)
                {
                    AudioCompressor.CompressClip(clip, _target.settings, out _, out _);
                    clip = AssetDatabase.LoadAssetAtPath<AudioClip>(unityAudioPath);
                }

                // 2. Extract MP3 ID3v2 / FLAC metadata & embedded cover
                var meta = AudioMetadataExtractor.Extract(audioPath);

                // 3. Resolve companion cover image
                Texture2D coverTex = null;
                string matchedImg = null;
                if (imgByStem.TryGetValue(stem, out string droppedImg)) matchedImg = droppedImg;
                else
                {
                    foreach (string ie in SupportedImageExts)
                    {
                        string sibling = Path.Combine(dir, stem + ie);
                        if (File.Exists(sibling)) { matchedImg = sibling; break; }
                        string siblingCover = Path.Combine(dir, stem + "_cover" + ie);
                        if (File.Exists(siblingCover)) { matchedImg = siblingCover; break; }
                    }
                }

                if (!string.IsNullOrEmpty(matchedImg))
                {
                    coverTex = ImportCoverImageFile(matchedImg);
                }
                else if (meta.coverImageBytes != null && meta.coverImageBytes.Length > 16)
                {
                    MusicPlayerBuilder.EnsureDirectory(ImportedCoversFolder);
                    string safeName = SanitizeFileName(stem) + "_embedded" + meta.coverExtension;
                    string dstPath = ImportedCoversFolder + "/" + safeName;
                    File.WriteAllBytes(dstPath, meta.coverImageBytes);
                    AssetDatabase.ImportAsset(dstPath);
                    coverTex = ImportCoverImageFile(dstPath);
                }

                // 4. Resolve companion .lrc
                TextAsset lrcAsset = null;
                string lrcText = string.Empty;
                string matchedLrc = null;
                if (lrcByStem.TryGetValue(stem, out string droppedLrc)) matchedLrc = droppedLrc;
                else
                {
                    string siblingLrc = Path.Combine(dir, stem + ".lrc");
                    if (File.Exists(siblingLrc)) matchedLrc = siblingLrc;
                }

                if (!string.IsNullOrEmpty(matchedLrc))
                {
                    string unityLrcPath = EnsureAssetInProject(matchedLrc, ImportedFolder);
                    lrcAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(unityLrcPath);
                    lrcText = File.ReadAllText(matchedLrc, Encoding.UTF8);
                }
                else if (!string.IsNullOrWhiteSpace(meta.embeddedLyrics))
                {
                    lrcText = meta.embeddedLyrics;
                }

                var parsedLrc = LrcParser.Parse(lrcText);
                string finalTitle = !string.IsNullOrWhiteSpace(meta.title) ? meta.title : parsedLrc.title;
                string finalArtist = !string.IsNullOrWhiteSpace(meta.artist) && meta.artist != "Unknown Artist"
                    ? meta.artist
                    : (!string.IsNullOrWhiteSpace(parsedLrc.artist) ? parsedLrc.artist : meta.artist);

                Color sampledAccent = coverTex != null
                    ? AtlasTextureBaker.SampleThemeColorFromCover(coverTex)
                    : _target.settings.customThemeColor;

                _target.tracks.Add(new MusicTrackEntry
                {
                    title = string.IsNullOrWhiteSpace(finalTitle) ? stem : finalTitle,
                    artist = string.IsNullOrWhiteSpace(finalArtist) ? "Unknown Artist" : finalArtist,
                    clip = clip,
                    cover = coverTex,
                    lrcAsset = lrcAsset,
                    inlineLrc = lrcText,
                    autoAccentColor = true,
                    accentColor = sampledAccent
                });
                count++;
            }

            if (count > 0)
            {
                _selectedTrackIndex = _target.tracks.Count - 1;
                EditorUtility.SetDirty(_target);
            }
            return count;
        }

        private static string EnsureAssetInProject(string fullOrUnityPath, string targetFolder)
        {
            string projRoot = Path.GetFullPath(Application.dataPath + "/..").Replace('\\', '/');
            string norm = Path.GetFullPath(fullOrUnityPath).Replace('\\', '/');

            if (norm.StartsWith(projRoot + "/Assets/", StringComparison.OrdinalIgnoreCase))
            {
                return norm.Substring(projRoot.Length + 1);
            }

            MusicPlayerBuilder.EnsureDirectory(targetFolder);
            string fileName = Path.GetFileName(fullOrUnityPath);
            string dstUnityPath = targetFolder.TrimEnd('/') + "/" + fileName;
            string dstFullPath = Path.Combine(projRoot, dstUnityPath);

            if (!File.Exists(dstFullPath))
            {
                File.Copy(fullOrUnityPath, dstFullPath, overwrite: false);
            }
            AssetDatabase.ImportAsset(dstUnityPath, ImportAssetOptions.ForceUpdate);
            return dstUnityPath;
        }

        private static string SanitizeFileName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name;
        }

        private bool EnsureTargetExists()
        {
            if (_target != null) return true;
            var inst = MusicPlayerInstaller.InstallPrefabToActiveAvatar();
            if (inst != null)
            {
                _target = inst.GetComponent<AvatarMusicPlayer>();
                _targetField.SetValueWithoutNotify(_target);
                return _target != null;
            }
            EditorUtility.DisplayDialog("未找到音乐播放器", "请先在场景中选中一个模型并点击“安装到模型 (MA)”，或在顶部选择已有的 AvatarMusicPlayer 组件。", "好的");
            return false;
        }

        private void OnInstallToAvatar()
        {
            var inst = MusicPlayerInstaller.InstallPrefabToActiveAvatar();
            if (inst != null)
            {
                _target = inst.GetComponent<AvatarMusicPlayer>();
                _targetField.SetValueWithoutNotify(_target);
                SetStatus($"已通过 Modular Avatar 非破坏式安装到模型：{inst.transform.parent?.name}");
                RefreshUI();
            }
        }

        private void OnBuildClicked()
        {
            if (!EnsureTargetExists()) return;
            try
            {
                MusicPlayerBuilder.BuildPlayer(_target, saveAssets: true);
                SetStatus($"构建成功！共 {_target.tracks.Count} 首歌曲，已同步 Modular Avatar 组件、封面取色主题与手指滑动歌单。");
                RefreshUI();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                SetStatus("构建失败：" + ex.Message);
            }
        }

        private void OnAddEmptyTrack()
        {
            if (!EnsureTargetExists()) return;
            Undo.RecordObject(_target, "Add Empty Track");
            _target.tracks.Add(new MusicTrackEntry
            {
                title = $"新曲目 {_target.tracks.Count + 1:00}",
                artist = "Unknown Artist",
                autoAccentColor = true,
                accentColor = _target.settings.customThemeColor
            });
            _selectedTrackIndex = _target.tracks.Count - 1;
            EditorUtility.SetDirty(_target);
            RefreshUI();
        }

        private void OnCompressAllClicked()
        {
            if (!EnsureTargetExists()) return;
            if (_target.tracks.Count == 0)
            {
                SetStatus("当前播放列表为空，请先导入歌曲。");
                return;
            }
            if (_target.settings.audioCompressionPreset == AudioCompressionPreset.Original)
            {
                AudioCompressor.ApplyPresetToSettings(_target.settings, AudioCompressionPreset.BalancedVRChat);
            }

            var report = AudioCompressor.CompressTracks(_target.tracks, _target.settings);
            if (report.processedCount == 0)
            {
                SetStatus("未找到可压缩的 AudioClip 资产。");
            }
            else
            {
                SetStatus($"音频压缩完成！共处理 {report.processedCount} 首：{AudioCompressor.FormatBytes(report.totalBeforeBytes)} → {AudioCompressor.FormatBytes(report.totalAfterBytes)}（节省 {report.SavedPercent:F1}%）");
            }
            EditorUtility.SetDirty(_target);
            RefreshUI();
        }

        private void RefreshUI()
        {
            if (_targetField != null) _targetField.SetValueWithoutNotify(_target);
            RefreshTrackList();
            RefreshRightPane();
        }

        private void RefreshTrackList()
        {
            if (_trackListScroll == null) return;
            _trackListScroll.Clear();

            if (_target == null)
            {
                _trackCountBadge.text = "未绑定";
                _trackListScroll.Add(new Label("请先点击顶部“安装到模型 (MA)”或拖入场景中的 AvatarMusicPlayer。") { style = { color = new Color(0.6f, 0.65f, 0.75f), whiteSpace = WhiteSpace.Normal, marginTop = 12 } });
                return;
            }

            long totalAudioBytes = AudioCompressor.GetTotalBuildBytes(_target.tracks);
            _trackCountBadge.text = totalAudioBytes > 0
                ? $"{_target.tracks.Count} 首 · {AudioCompressor.FormatBytes(totalAudioBytes)}"
                : $"{_target.tracks.Count} 首";

            if (_target.tracks.Count == 0)
            {
                _trackListScroll.Add(new Label("暂无歌曲。\n请直接拖入音频/文件夹，或点击上方「从文件夹批量导入」。")
                {
                    style = { color = new Color(0.62f, 0.68f, 0.80f), whiteSpace = WhiteSpace.Normal, marginTop = 12 }
                });
                return;
            }

            for (int i = 0; i < _target.tracks.Count; i++)
            {
                int idx = i;
                var tr = _target.tracks[i];

                var card = new VisualElement();
                card.AddToClassList("mp-track-card");
                if (idx == _selectedTrackIndex) card.AddToClassList("mp-track-card-selected");

                card.RegisterCallback<MouseDownEvent>(_ =>
                {
                    _selectedTrackIndex = idx;
                    if (_target != null)
                    {
                        _target.previewTrackIndex = idx;
                        MusicPlayerBuilder.ApplyPreviewState(_target);
                        SceneView.RepaintAll();
                    }
                    RefreshUI();
                });

                var covImg = new Image { image = tr.cover, tooltip = "直接拖拽封面图片 (.png/.jpg/.webp) 或 Texture2D 到此处替换封面" };
                covImg.AddToClassList("mp-track-cover");
                SetupCoverDropTarget(covImg, idx);
                card.Add(covImg);

                var info = new VisualElement();
                info.AddToClassList("mp-track-info");
                var nameLbl = new Label($"{idx + 1:00}. {tr.title}");
                nameLbl.AddToClassList("mp-track-name");
                var parsed = LrcParser.Parse(tr.GetEffectiveLrcText());
                string durStr = tr.clip != null ? $"{(int)(tr.clip.length / 60):00}:{(int)(tr.clip.length % 60):00}" : "--:--";
                string sizeTag = tr.clip != null ? $" · {AudioCompressor.FormatBytes(AudioCompressor.GetClipStats(tr.clip).buildBytes)}" : "";
                string lrcTag = parsed.lines.Count > 0 ? $" · LRC({parsed.lines.Count})" : " · 纯音乐";
                var artLbl = new Label($"{tr.artist} · {durStr}{sizeTag}{lrcTag}");
                artLbl.AddToClassList("mp-track-artist");
                info.Add(nameLbl);
                info.Add(artLbl);
                card.Add(info);

                var acts = new VisualElement();
                acts.AddToClassList("mp-track-actions");

                bool isPlayingThis = _previewingClip != null && _previewingClip == tr.clip;
                var playBtn = new Button(() => TogglePreviewAudio(tr.clip)) { text = isPlayingThis ? "■" : "▶", tooltip = "试听/停止" };
                playBtn.AddToClassList("mp-mini-btn");
                acts.Add(playBtn);

                var upBtn = new Button(() => MoveTrack(idx, -1)) { text = "↑", tooltip = "上移" };
                upBtn.AddToClassList("mp-mini-btn");
                acts.Add(upBtn);

                var downBtn = new Button(() => MoveTrack(idx, 1)) { text = "↓", tooltip = "下移" };
                downBtn.AddToClassList("mp-mini-btn");
                acts.Add(downBtn);

                var delBtn = new Button(() => DeleteTrack(idx)) { text = "×", tooltip = "删除" };
                delBtn.AddToClassList("mp-mini-btn");
                delBtn.AddToClassList("mp-btn-danger");
                acts.Add(delBtn);

                card.Add(acts);
                _trackListScroll.Add(card);
            }
        }

        private void RefreshRightPane()
        {
            if (_detailContainer == null) return;
            _detailContainer.Clear();

            _tabTrackBtn.EnableInClassList("mp-tab-active", _activeTab == 0);
            _tabSettingsBtn.EnableInClassList("mp-tab-active", _activeTab == 1);

            if (_target == null)
            {
                _detailContainer.Add(new Label("尚未绑定音乐播放器组件。") { style = { color = new Color(0.6f, 0.65f, 0.75f) } });
                return;
            }

            if (_activeTab == 0)
            {
                DrawTrackDetailTab();
            }
            else
            {
                DrawSettingsTab();
            }
        }

        private void DrawTrackDetailTab()
        {
            if (_target.tracks.Count == 0)
            {
                _detailContainer.Add(new Label("当前播放列表为空。请直接拖入音频文件/文件夹，或点击上方「手动添加空白曲目」。") { style = { color = new Color(0.7f, 0.75f, 0.85f), whiteSpace = WhiteSpace.Normal } });
                return;
            }

            _selectedTrackIndex = Mathf.Clamp(_selectedTrackIndex, 0, _target.tracks.Count - 1);
            var tr = _target.tracks[_selectedTrackIndex];

            // Top Cover Drag & Drop Card + Basic Meta
            var coverRow = new VisualElement();
            coverRow.AddToClassList("mp-cover-drop-row");

            var coverDropBox = new VisualElement { tooltip = "直接从桌面/文件夹拖拽图片 (.png/.jpg/.webp) 或从 Project 拖拽 Texture2D 到此处" };
            coverDropBox.AddToClassList("mp-cover-dropzone");
            if (tr.cover != null)
            {
                var previewImg = new Image { image = tr.cover, scaleMode = ScaleMode.ScaleAndCrop };
                previewImg.AddToClassList("mp-cover-preview-img");
                coverDropBox.Add(previewImg);
            }
            else
            {
                var ph = new Label("拖拽封面图到此处\n(.png / .jpg / .webp)");
                ph.AddToClassList("mp-cover-placeholder");
                coverDropBox.Add(ph);
            }
            SetupCoverDropTarget(coverDropBox, _selectedTrackIndex);
            coverRow.Add(coverDropBox);

            var coverControls = new VisualElement { style = { flexGrow = 1 } };
            var coverTitleLbl = new Label("专辑封面（支持直接拖拽本地图片或项目贴图）") { style = { fontSize = 11, color = new Color(0.72f, 0.78f, 0.90f), marginBottom = 4 } };
            coverControls.Add(coverTitleLbl);

            var coverField = new ObjectField("封面贴图") { objectType = typeof(Texture2D), value = tr.cover };
            coverField.RegisterValueChangedCallback(e =>
            {
                AssignCoverToTrack(_selectedTrackIndex, e.newValue as Texture2D);
            });
            coverControls.Add(coverField);

            var coverBtnRow = new VisualElement { style = { flexDirection = FlexDirection.Row, marginTop = 6 } };
            var browseCoverBtn = new Button(() =>
            {
                string file = EditorUtility.OpenFilePanel("选择封面图片", "", "png,jpg,jpeg,webp,bmp,tga");
                if (!string.IsNullOrEmpty(file))
                {
                    var tex = ImportCoverImageFile(file);
                    if (tex != null) AssignCoverToTrack(_selectedTrackIndex, tex);
                }
            }) { text = "📁 选择本地图片..." };
            browseCoverBtn.AddToClassList("mp-btn");
            browseCoverBtn.style.marginLeft = 0;

            var resampleBtn = new Button(() =>
            {
                if (tr.cover == null)
                {
                    SetStatus("当前曲目还没有封面图，请先拖拽导入一张封面图。");
                    return;
                }
                Undo.RecordObject(_target, "Resample Cover Accent");
                tr.autoAccentColor = true;
                tr.accentColor = AtlasTextureBaker.SampleThemeColorFromCover(tr.cover);
                EditorUtility.SetDirty(_target);
                MusicPlayerBuilder.ApplyPreviewState(_target);
                SceneView.RepaintAll();
                SetStatus($"已从封面图重新取样主题色：#{ColorUtility.ToHtmlStringRGB(tr.accentColor)}");
                RefreshRightPane();
            }) { text = "🎨 从封面取样主题色" };
            resampleBtn.AddToClassList("mp-btn");

            coverBtnRow.Add(browseCoverBtn);
            coverBtnRow.Add(resampleBtn);
            coverControls.Add(coverBtnRow);

            coverRow.Add(coverControls);
            _detailContainer.Add(coverRow);

            var titleField = new TextField("歌名 (Title)") { value = tr.title };
            titleField.RegisterValueChangedCallback(e => { Undo.RecordObject(_target, "Edit Title"); tr.title = e.newValue; EditorUtility.SetDirty(_target); RefreshTrackList(); });
            _detailContainer.Add(titleField);

            var artistField = new TextField("歌手 (Artist)") { value = tr.artist };
            artistField.RegisterValueChangedCallback(e => { Undo.RecordObject(_target, "Edit Artist"); tr.artist = e.newValue; EditorUtility.SetDirty(_target); RefreshTrackList(); });
            _detailContainer.Add(artistField);

            var clipField = new ObjectField("音频文件 (AudioClip)") { objectType = typeof(AudioClip), value = tr.clip };
            clipField.RegisterValueChangedCallback(e =>
            {
                Undo.RecordObject(_target, "Edit Clip");
                tr.clip = e.newValue as AudioClip;
                if (tr.clip != null)
                {
                    ApplyEmbeddedMetadataToTrack(tr, overwriteExisting: false);
                }
                EditorUtility.SetDirty(_target);
                MusicPlayerBuilder.ApplyPreviewState(_target);
                SceneView.RepaintAll();
                RefreshUI();
            });
            _detailContainer.Add(clipField);

            if (tr.clip != null)
            {
                var st = AudioCompressor.GetClipStats(tr.clip);
                var audioInfoRow = new VisualElement
                {
                    style =
                    {
                        flexDirection = FlexDirection.Row,
                        alignItems = Align.Center,
                        justifyContent = Justify.SpaceBetween,
                        backgroundColor = new Color(0.13f, 0.15f, 0.21f, 1f),
                        borderTopLeftRadius = 6, borderTopRightRadius = 6, borderBottomLeftRadius = 6, borderBottomRightRadius = 6,
                        paddingLeft = 8, paddingRight = 8, paddingTop = 5, paddingBottom = 5,
                        marginTop = 3, marginBottom = 6
                    }
                };
                string monoStr = st.channels == 1 ? "单声道" : $"{st.channels}声道";
                var statsLbl = new Label($"打包体积：{AudioCompressor.FormatBytes(st.buildBytes)}（原文件 {AudioCompressor.FormatBytes(st.sourceFileBytes)}） · {monoStr} / {st.frequency}Hz / {st.compressionFormat} {(int)(st.quality * 100)}%")
                {
                    style = { fontSize = 11, color = new Color(0.68f, 0.80f, 0.96f), whiteSpace = WhiteSpace.Normal, flexShrink = 1 }
                };

                var btnGroup = new VisualElement { style = { flexDirection = FlexDirection.Row, flexShrink = 0 } };

                var metaBtn = new Button(() =>
                {
                    Undo.RecordObject(_target, "Extract Embedded Audio Metadata");
                    string summary = ApplyEmbeddedMetadataToTrack(tr, overwriteExisting: true);
                    EditorUtility.SetDirty(_target);
                    MusicPlayerBuilder.ApplyPreviewState(_target);
                    SceneView.RepaintAll();
                    SetStatus(summary);
                    RefreshUI();
                }) { text = "🔍 读取元数据", tooltip = "从该音频文件自动解析内嵌歌名、歌手、封面与歌词元数据" };
                metaBtn.AddToClassList("mp-btn");
                metaBtn.style.height = 24;

                var compOneBtn = new Button(() =>
                {
                    if (_target.settings.audioCompressionPreset == AudioCompressionPreset.Original)
                    {
                        AudioCompressor.ApplyPresetToSettings(_target.settings, AudioCompressionPreset.BalancedVRChat);
                    }
                    if (AudioCompressor.CompressClip(tr.clip, _target.settings, out long before, out long after))
                    {
                        float saved = before > 0 ? (1f - after / (float)before) * 100f : 0f;
                        SetStatus($"「{tr.title}」压缩完成：{AudioCompressor.FormatBytes(before)} → {AudioCompressor.FormatBytes(after)}（节省 {saved:F1}%）");
                        RefreshUI();
                    }
                }) { text = "🗜 压缩此曲" };
                compOneBtn.AddToClassList("mp-btn");
                compOneBtn.style.height = 24;

                btnGroup.Add(metaBtn);
                btnGroup.Add(compOneBtn);
                audioInfoRow.Add(statsLbl);
                audioInfoRow.Add(btnGroup);
                _detailContainer.Add(audioInfoRow);
            }

            var autoAccentToggle = new Toggle("本曲主题色跟随封面自动取样") { value = tr.autoAccentColor };
            autoAccentToggle.RegisterValueChangedCallback(e =>
            {
                Undo.RecordObject(_target, "Edit Auto Accent");
                tr.autoAccentColor = e.newValue;
                if (tr.autoAccentColor && tr.cover != null)
                {
                    tr.accentColor = AtlasTextureBaker.SampleThemeColorFromCover(tr.cover);
                }
                EditorUtility.SetDirty(_target);
                MusicPlayerBuilder.ApplyPreviewState(_target);
                SceneView.RepaintAll();
                RefreshRightPane();
            });
            _detailContainer.Add(autoAccentToggle);

            var accentField = new ColorField("曲目主题色 (Accent)") { value = tr.accentColor };
            accentField.RegisterValueChangedCallback(e =>
            {
                Undo.RecordObject(_target, "Edit Accent");
                tr.accentColor = e.newValue;
                tr.autoAccentColor = false;
                EditorUtility.SetDirty(_target);
                MusicPlayerBuilder.ApplyPreviewState(_target);
                SceneView.RepaintAll();
            });
            _detailContainer.Add(accentField);

            var lrcAssetField = new ObjectField("LRC 歌词文件 (.lrc/.txt)") { objectType = typeof(TextAsset), value = tr.lrcAsset };
            lrcAssetField.RegisterValueChangedCallback(e =>
            {
                Undo.RecordObject(_target, "Edit LRC Asset");
                tr.lrcAsset = e.newValue as TextAsset;
                if (tr.lrcAsset != null) tr.inlineLrc = tr.lrcAsset.text;
                EditorUtility.SetDirty(_target);
                RefreshUI();
            });
            _detailContainer.Add(lrcAssetField);

            var offsetSlider = new Slider("歌词时间偏移 (秒)", -5f, 5f) { value = tr.lyricOffset, showInputField = true };
            offsetSlider.RegisterValueChangedCallback(e => { Undo.RecordObject(_target, "Edit Lyric Offset"); tr.lyricOffset = e.newValue; EditorUtility.SetDirty(_target); });
            _detailContainer.Add(offsetSlider);

            var parsed = LrcParser.Parse(tr.GetEffectiveLrcText(), tr.lyricOffset);
            var lrcHeader = new Label($"LRC 歌词文本（已解析 {parsed.lines.Count} 行 · 支持 [mm:ss.xx] 与双语同行）") { style = { marginTop = 8, marginBottom = 4, unityFontStyleAndWeight = FontStyle.Bold } };
            _detailContainer.Add(lrcHeader);

            var lrcInput = new TextField { multiline = true, value = tr.GetEffectiveLrcText() };
            lrcInput.AddToClassList("mp-lrc-box");
            lrcInput.RegisterValueChangedCallback(e => { Undo.RecordObject(_target, "Edit Inline LRC"); tr.inlineLrc = e.newValue; EditorUtility.SetDirty(_target); });
            _detailContainer.Add(lrcInput);
        }

        private void DrawSettingsTab()
        {
            var s = _target.settings;

            var themeField = new EnumField("面板视觉风格", s.themePreset);
            themeField.RegisterValueChangedCallback(e =>
            {
                Undo.RecordObject(_target, "Edit Theme");
                s.themePreset = (PlayerThemePreset)e.newValue;
                EditorUtility.SetDirty(_target);
                MusicPlayerBuilder.ApplyPreviewState(_target);
                SceneView.RepaintAll();
            });
            _detailContainer.Add(themeField);

            var autoThemeToggle = new Toggle("主题色根据封面图自动取样") { value = s.autoThemeFromCover };
            autoThemeToggle.RegisterValueChangedCallback(e =>
            {
                Undo.RecordObject(_target, "Edit Auto Theme From Cover");
                s.autoThemeFromCover = e.newValue;
                if (s.autoThemeFromCover)
                {
                    foreach (var tr in _target.tracks)
                    {
                        if (tr != null && tr.autoAccentColor && tr.cover != null)
                        {
                            tr.accentColor = AtlasTextureBaker.SampleThemeColorFromCover(tr.cover);
                        }
                    }
                }
                EditorUtility.SetDirty(_target);
                MusicPlayerBuilder.ApplyPreviewState(_target);
                SceneView.RepaintAll();
            });
            _detailContainer.Add(autoThemeToggle);

            var tintSlider = new Slider("封面主题染色强度", 0f, 1f) { value = s.themeTintStrength, showInputField = true };
            tintSlider.RegisterValueChangedCallback(e =>
            {
                s.themeTintStrength = e.newValue;
                MusicPlayerBuilder.ApplyPreviewState(_target);
                SceneView.RepaintAll();
                EditorUtility.SetDirty(_target);
            });
            _detailContainer.Add(tintSlider);

            var customThemeColorField = new ColorField("默认自定义主题色 (未启用自动取样时)") { value = s.customThemeColor };
            customThemeColorField.RegisterValueChangedCallback(e =>
            {
                s.customThemeColor = e.newValue;
                MusicPlayerBuilder.ApplyPreviewState(_target);
                SceneView.RepaintAll();
                EditorUtility.SetDirty(_target);
            });
            _detailContainer.Add(customThemeColorField);

            var scaleSlider = new Slider("面板尺寸缩放", 0.5f, 1.8f) { value = s.panelScale, showInputField = true };
            scaleSlider.RegisterValueChangedCallback(e => { s.panelScale = e.newValue; EditorUtility.SetDirty(_target); });
            _detailContainer.Add(scaleSlider);

            var opacitySlider = new Slider("毛玻璃不透明度", 0.3f, 1f) { value = s.glassOpacity, showInputField = true };
            opacitySlider.RegisterValueChangedCallback(e => { s.glassOpacity = e.newValue; MusicPlayerBuilder.ApplyPreviewState(_target); SceneView.RepaintAll(); EditorUtility.SetDirty(_target); });
            _detailContainer.Add(opacitySlider);

            var blurSlider = new Slider("封面背景模糊强度", 0f, 1f) { value = s.coverBlurStrength, showInputField = true };
            blurSlider.RegisterValueChangedCallback(e => { s.coverBlurStrength = e.newValue; MusicPlayerBuilder.ApplyPreviewState(_target); SceneView.RepaintAll(); EditorUtility.SetDirty(_target); });
            _detailContainer.Add(blurSlider);

            var offsetField = new Vector3Field("默认悬浮位置偏移 (相对模型)") { value = s.followOffset };
            offsetField.RegisterValueChangedCallback(e => { s.followOffset = e.newValue; EditorUtility.SetDirty(_target); });
            _detailContainer.Add(offsetField);

            var allowOthersToggle = new Toggle("默认允许其他玩家操作面板") { value = s.allowOthersByDefault };
            allowOthersToggle.RegisterValueChangedCallback(e => { s.allowOthersByDefault = e.newValue; MusicPlayerBuilder.ApplyPreviewState(_target); EditorUtility.SetDirty(_target); });
            _detailContainer.Add(allowOthersToggle);

            var defaultOpenToggle = new Toggle("进入世界默认打开面板") { value = s.defaultOpenInPlayMode };
            defaultOpenToggle.RegisterValueChangedCallback(e => { s.defaultOpenInPlayMode = e.newValue; EditorUtility.SetDirty(_target); });
            _detailContainer.Add(defaultOpenToggle);

            var volSlider = new Slider("默认音量", 0f, 1f) { value = s.defaultVolume, showInputField = true };
            volSlider.RegisterValueChangedCallback(e => { s.defaultVolume = e.newValue; MusicPlayerBuilder.ApplyPreviewState(_target); SceneView.RepaintAll(); EditorUtility.SetDirty(_target); });
            _detailContainer.Add(volSlider);

            var menuNameField = new TextField("VRChat 圆盘菜单名称") { value = s.menuName };
            menuNameField.RegisterValueChangedCallback(e => { s.menuName = e.newValue; EditorUtility.SetDirty(_target); });
            _detailContainer.Add(menuNameField);

            // Audio File Compression Section (VRChat Avatar Size Optimization)
            long totalAudioBytes = AudioCompressor.GetTotalBuildBytes(_target.tracks);
            var compHeader = new Label($"歌曲文件压缩与体积优化（当前歌单打包总体积：{AudioCompressor.FormatBytes(totalAudioBytes)}）")
            {
                style = { marginTop = 12, marginBottom = 4, unityFontStyleAndWeight = FontStyle.Bold, color = new Color(0.45f, 0.90f, 0.68f) }
            };
            _detailContainer.Add(compHeader);

            var autoCompToggle = new Toggle("导入歌曲时自动按下方预设压缩（不破坏本地原文件）") { value = s.autoCompressOnImport };
            autoCompToggle.RegisterValueChangedCallback(e => { s.autoCompressOnImport = e.newValue; EditorUtility.SetDirty(_target); });
            _detailContainer.Add(autoCompToggle);

            var presetField = new EnumField("压缩预设 (Preset)", s.audioCompressionPreset);
            presetField.RegisterValueChangedCallback(e =>
            {
                Undo.RecordObject(_target, "Edit Audio Compression Preset");
                AudioCompressor.ApplyPresetToSettings(s, (AudioCompressionPreset)e.newValue);
                EditorUtility.SetDirty(_target);
                RefreshRightPane();
            });
            _detailContainer.Add(presetField);

            var qualSlider = new Slider("Vorbis 音质 (越低体积越小，推荐 0.25~0.40)", 0.01f, 1f) { value = s.audioVorbisQuality, showInputField = true };
            qualSlider.SetEnabled(s.audioCompressionPreset != AudioCompressionPreset.Original);
            qualSlider.RegisterValueChangedCallback(e =>
            {
                s.audioVorbisQuality = e.newValue;
                s.audioCompressionPreset = AudioCompressionPreset.Custom;
                EditorUtility.SetDirty(_target);
            });
            _detailContainer.Add(qualSlider);

            var rateChoices = new List<string> { "保持原采样率", "44100 Hz (CD)", "32000 Hz (均衡)", "22050 Hz (VRChat 推荐)", "11025 Hz (极限省体积)" };
            int[] rateValues = { 0, 44100, 32000, 22050, 11025 };
            int curRateIdx = Array.IndexOf(rateValues, s.audioMaxSampleRate);
            if (curRateIdx < 0) curRateIdx = 3;
            var rateDropdown = new PopupField<string>("最大采样率上限", rateChoices, curRateIdx);
            rateDropdown.SetEnabled(s.audioCompressionPreset != AudioCompressionPreset.Original);
            rateDropdown.RegisterValueChangedCallback(e =>
            {
                int idx = rateChoices.IndexOf(e.newValue);
                if (idx >= 0)
                {
                    s.audioMaxSampleRate = rateValues[idx];
                    s.audioCompressionPreset = AudioCompressionPreset.Custom;
                    EditorUtility.SetDirty(_target);
                }
            });
            _detailContainer.Add(rateDropdown);

            var monoToggle = new Toggle("强制单声道 (Force To Mono，3D 空间音频推荐，体积减半)") { value = s.audioForceToMono };
            monoToggle.SetEnabled(s.audioCompressionPreset != AudioCompressionPreset.Original);
            monoToggle.RegisterValueChangedCallback(e =>
            {
                s.audioForceToMono = e.newValue;
                s.audioCompressionPreset = AudioCompressionPreset.Custom;
                EditorUtility.SetDirty(_target);
            });
            _detailContainer.Add(monoToggle);

            var loadTypeField = new EnumField("加载模式 (Load Type)", s.audioLoadType);
            loadTypeField.SetEnabled(s.audioCompressionPreset != AudioCompressionPreset.Original);
            loadTypeField.RegisterValueChangedCallback(e =>
            {
                s.audioLoadType = (AudioClipLoadType)e.newValue;
                s.audioCompressionPreset = AudioCompressionPreset.Custom;
                EditorUtility.SetDirty(_target);
            });
            _detailContainer.Add(loadTypeField);

            var compNowBtn = new Button(OnCompressAllClicked) { text = "🗜 立即批量压缩歌单内全部歌曲" };
            compNowBtn.AddToClassList("mp-btn");
            compNowBtn.AddToClassList("mp-btn-success");
            compNowBtn.style.marginLeft = 0;
            compNowBtn.style.marginTop = 6;
            _detailContainer.Add(compNowBtn);

            // Texture Atlas Quality & VRAM Optimization Section (BC4 + BC7 GPU Block Compression)
            var texStats = AtlasTextureBaker.GetGeneratedTextureStats(_target);
            string texSummaryStr = texStats.totalVramBytes > 0
                ? $"显存 {AudioCompressor.FormatBytes(texStats.totalVramBytes)} · 磁盘 {AudioCompressor.FormatBytes(texStats.totalDiskBytes)} · {texStats.formatSummary}"
                : "尚未构建贴图";
            var atlasHeader = new Label($"贴图分辨率与显存优化（BC4/BC7 硬件压缩 · {texSummaryStr}）")
            {
                style = { marginTop = 12, marginBottom = 4, unityFontStyleAndWeight = FontStyle.Bold, color = new Color(0.68f, 0.80f, 1.0f), whiteSpace = WhiteSpace.Normal }
            };
            _detailContainer.Add(atlasHeader);

            var lyricsResChoices = new List<string>
            {
                "1024 × 1024（轻量推荐 · BC4 约 0.67 MB/曲）",
                "2048 × 2048（超清细腻 · BC4 约 2.67 MB/曲）"
            };
            int[] lyricsResValues = { 1024, 2048 };
            int curLyricsResIdx = s.lyricsAtlasSize >= 1536 ? 1 : 0;
            var lyricsResDropdown = new PopupField<string>("歌词贴图分辨率", lyricsResChoices, curLyricsResIdx);
            lyricsResDropdown.RegisterValueChangedCallback(e =>
            {
                int idx = lyricsResChoices.IndexOf(e.newValue);
                if (idx >= 0)
                {
                    Undo.RecordObject(_target, "Edit Lyrics Atlas Resolution");
                    s.lyricsAtlasSize = lyricsResValues[idx];
                    EditorUtility.SetDirty(_target);
                    SetStatus($"已切换歌词分辨率为 {s.lyricsAtlasSize}×{s.lyricsAtlasSize}（BC4），点击「重新烘焙压缩贴图」或「一键构建/更新」立即生效。");
                }
            });
            _detailContainer.Add(lyricsResDropdown);

            var coverResChoices = new List<string>
            {
                "256 × 256（省显存 · BC7 约 0.09 MB/曲）",
                "512 × 512（高清推荐 · BC7 约 0.33 MB/曲）"
            };
            int[] coverResValues = { 256, 512 };
            int curCoverResIdx = s.coverResolution >= 384 ? 1 : 0;
            var coverResDropdown = new PopupField<string>("专辑封面分辨率", coverResChoices, curCoverResIdx);
            coverResDropdown.RegisterValueChangedCallback(e =>
            {
                int idx = coverResChoices.IndexOf(e.newValue);
                if (idx >= 0)
                {
                    Undo.RecordObject(_target, "Edit Cover Atlas Resolution");
                    s.coverResolution = coverResValues[idx];
                    EditorUtility.SetDirty(_target);
                    SetStatus($"已切换封面分辨率为 {s.coverResolution}×{s.coverResolution}（BC7），点击「重新烘焙压缩贴图」或「一键构建/更新」立即生效。");
                }
            });
            _detailContainer.Add(coverResDropdown);

            var rebakeAtlasBtn = new Button(OnBuildClicked) { text = "🖼 立即重新烘焙压缩贴图并同步" };
            rebakeAtlasBtn.AddToClassList("mp-btn");
            rebakeAtlasBtn.AddToClassList("mp-btn-primary");
            rebakeAtlasBtn.style.marginLeft = 0;
            rebakeAtlasBtn.style.marginTop = 6;
            _detailContainer.Add(rebakeAtlasBtn);

            // Live Scene View Preview Controls
            var prevHeader = new Label("Scene 视图实时预览控制（无需进入 Play Mode）") { style = { marginTop = 12, marginBottom = 4, unityFontStyleAndWeight = FontStyle.Bold, color = new Color(0.56f, 0.78f, 1f) } };
            _detailContainer.Add(prevHeader);

            var prevListToggle = new Toggle("预览音乐列表视图 (手指滑动歌单)") { value = _target.previewPlaylistView };
            prevListToggle.RegisterValueChangedCallback(e =>
            {
                _target.previewPlaylistView = e.newValue;
                MusicPlayerBuilder.ApplyPreviewState(_target);
                SceneView.RepaintAll();
            });
            _detailContainer.Add(prevListToggle);

            var prevScrollSlider = new Slider("预览歌单滑动位置", 0f, Mathf.Max(0.001f, _target.MaxScrollOffset)) { value = _target.previewScrollOffset, showInputField = true };
            prevScrollSlider.SetEnabled(_target.MaxScrollOffset > 0);
            prevScrollSlider.RegisterValueChangedCallback(e =>
            {
                _target.previewScrollOffset = e.newValue;
                MusicPlayerBuilder.ApplyPreviewState(_target);
                SceneView.RepaintAll();
            });
            _detailContainer.Add(prevScrollSlider);

            var prevProgSlider = new Slider("预览播放进度", 0f, 1f) { value = _target.previewProgress, showInputField = true };
            prevProgSlider.RegisterValueChangedCallback(e =>
            {
                _target.previewProgress = e.newValue;
                MusicPlayerBuilder.ApplyPreviewState(_target);
                SceneView.RepaintAll();
            });
            _detailContainer.Add(prevProgSlider);

            var prevLyricSlider = new Slider("预览歌词滚动行号", 0f, 12f) { value = _target.previewLyricIndex, showInputField = true };
            prevLyricSlider.RegisterValueChangedCallback(e =>
            {
                _target.previewLyricIndex = e.newValue;
                MusicPlayerBuilder.ApplyPreviewState(_target);
                SceneView.RepaintAll();
            });
            _detailContainer.Add(prevLyricSlider);
        }

        private void MoveTrack(int index, int delta)
        {
            if (_target == null) return;
            int targetIdx = index + delta;
            if (targetIdx < 0 || targetIdx >= _target.tracks.Count) return;
            Undo.RecordObject(_target, "Reorder Track");
            var item = _target.tracks[index];
            _target.tracks.RemoveAt(index);
            _target.tracks.Insert(targetIdx, item);
            _selectedTrackIndex = targetIdx;
            EditorUtility.SetDirty(_target);
            RefreshUI();
        }

        private void DeleteTrack(int index)
        {
            if (_target == null || index < 0 || index >= _target.tracks.Count) return;
            Undo.RecordObject(_target, "Delete Track");
            _target.tracks.RemoveAt(index);
            _selectedTrackIndex = Mathf.Clamp(_selectedTrackIndex, 0, Mathf.Max(0, _target.tracks.Count - 1));
            EditorUtility.SetDirty(_target);
            RefreshUI();
        }

        private void TogglePreviewAudio(AudioClip clip)
        {
            if (clip == null) return;
            if (_previewingClip == clip)
            {
                StopPreviewAudio();
                RefreshTrackList();
                return;
            }
            StopPreviewAudio();
            PlayPreviewAudio(clip);
            _previewingClip = clip;
            RefreshTrackList();
        }

        private static void PlayPreviewAudio(AudioClip clip)
        {
            var audioUtil = typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil");
            var playMethod = audioUtil?.GetMethod("PlayPreviewClip", BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(AudioClip), typeof(int), typeof(bool) }, null);
            playMethod?.Invoke(null, new object[] { clip, 0, false });
        }

        private void StopPreviewAudio()
        {
            var audioUtil = typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil");
            var stopMethod = audioUtil?.GetMethod("StopAllPreviewClips", BindingFlags.Static | BindingFlags.Public);
            stopMethod?.Invoke(null, null);
            _previewingClip = null;
        }

        private string ApplyEmbeddedMetadataToTrack(MusicTrackEntry tr, bool overwriteExisting)
        {
            if (tr?.clip == null) return "未选择音频文件。";
            string assetPath = AssetDatabase.GetAssetPath(tr.clip);
            if (string.IsNullOrEmpty(assetPath)) return "无法定位音频源文件路径。";
            string fullPath = Path.GetFullPath(assetPath);
            if (!File.Exists(fullPath)) return "音频源文件不存在。";

            var meta = AudioMetadataExtractor.Extract(fullPath);
            var parsed = new List<string>();

            bool titleIsDefault = string.IsNullOrWhiteSpace(tr.title) || tr.title == "Untitled Track" || tr.title.StartsWith("新曲目 ");
            if (meta.HasTitle && (overwriteExisting || titleIsDefault))
            {
                tr.title = meta.title;
                parsed.Add("歌名");
            }

            bool artistIsDefault = string.IsNullOrWhiteSpace(tr.artist) || tr.artist == "Unknown Artist";
            if (meta.HasArtist && (overwriteExisting || artistIsDefault))
            {
                tr.artist = meta.artist;
                parsed.Add("歌手");
            }

            if (meta.HasCover && (overwriteExisting || tr.cover == null))
            {
                MusicPlayerBuilder.EnsureDirectory(ImportedCoversFolder);
                string stem = Path.GetFileNameWithoutExtension(fullPath);
                string safeName = SanitizeFileName(stem) + "_embedded" + meta.coverExtension;
                string dstPath = ImportedCoversFolder + "/" + safeName;
                File.WriteAllBytes(dstPath, meta.coverImageBytes);
                AssetDatabase.ImportAsset(dstPath, ImportAssetOptions.ForceUpdate);
                tr.cover = ImportCoverImageFile(dstPath);
                if (tr.cover != null && _target != null && _target.settings.autoThemeFromCover && tr.autoAccentColor)
                {
                    tr.accentColor = AtlasTextureBaker.SampleThemeColorFromCover(tr.cover);
                }
                parsed.Add("内嵌封面");
            }

            if (meta.HasLyrics && (overwriteExisting || string.IsNullOrWhiteSpace(tr.GetEffectiveLrcText())))
            {
                tr.inlineLrc = meta.embeddedLyrics;
                parsed.Add("内嵌歌词");
            }

            return parsed.Count > 0
                ? $"已从音频解析元数据：{string.Join("、", parsed)}。"
                : "该音频文件内未检测到内嵌元数据标签（仅按文件名保留）。";
        }

        private void SetStatus(string msg)
        {
            if (_statusLabel != null) _statusLabel.text = msg;
        }
    }
}
