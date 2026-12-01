using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDK3.Dynamics.Constraint.Components;
using VRC.SDK3.Dynamics.Contact.Components;
using VRC.SDKBase;
using Object = UnityEngine.Object;

namespace MusicPlayer.Editor
{
    public static class MusicPlayerBuilder
    {
        public static readonly string[] CoreButtonNames =
        {
            "PlayPause", "Prev", "Next", "VolDown", "VolUp", "LoopMode", "WorldPin", "PlaylistToggle"
        };

        public static readonly string[] PlaylistTouchNames =
        {
            "Row0", "Row1", "Row2", "Row3", "ScrollRail"
        };

        private static readonly string[] FingerCollisionTags = { "FingerIndex", "Finger", "Hand" };

        public static void BuildPlayer(AvatarMusicPlayer player, bool saveAssets = true)
        {
            if (player == null) throw new ArgumentNullException(nameof(player));

            string outFolder = string.IsNullOrWhiteSpace(player.generatedAssetFolder)
                ? "Assets/AvatarMusicPlayer/Generated"
                : player.generatedAssetFolder.TrimEnd('/');
            EnsureDirectory(outFolder);

            string prefix = string.IsNullOrWhiteSpace(player.settings.parameterPrefix)
                ? "MP_"
                : player.settings.parameterPrefix;

            // 1. Meshes
            var meshes = PanelMeshGenerator.EnsureMeshes(outFolder);

            // 2. Bake Cover / Title / Lyrics Texture2DArrays + Cover-Sampled Theme Accents
            var atlases = AtlasTextureBaker.BakeAll(player.tracks, player.settings, outFolder);
            player.coverArray = atlases.coverArray;
            player.titleArray = atlases.titleArray;
            player.lyricsArray = atlases.lyricsArray;

            // 3. Create / update Materials
            string matDir = outFolder + "/Materials";
            EnsureDirectory(matDir);

            int trackCount = Mathf.Max(1, player.tracks.Count);

            player.panelMaterial = CreateOrUpdateMaterial(
                "AvatarMusicPlayer/Panel", matDir + "/MusicPlayer_Panel.mat", m =>
                {
                    m.SetTexture("_CoverArray", atlases.coverArray);
                    m.SetTexture("_TitleArray", atlases.titleArray);
                    m.SetFloat("_TrackCount", trackCount);
                    m.SetFloat("_ThemePreset", (int)player.settings.themePreset);
                    m.SetFloat("_ThemeTintStrength", player.settings.themeTintStrength);
                    m.SetFloat("_GlassOpacity", player.settings.glassOpacity);
                    m.SetFloat("_BlurStrength", player.settings.coverBlurStrength);
                    m.SetFloat("_Volume", player.settings.defaultVolume);
                    m.SetFloat("_LoopMode", player.settings.defaultLoopSingle ? 1f : 0f);
                    m.SetFloat("_LockOthers", player.settings.allowOthersByDefault ? 0f : 1f);
                    m.SetFloat("_PlaylistOpen", player.settings.defaultShowPlaylist ? 1f : 0f);
                    m.SetFloat("_PanelAlpha", 1f);
                    m.SetColor("_AccentColor", atlases.resolvedAccentColors[0]);
                });

            player.lyricsMaterial = CreateOrUpdateMaterial(
                "AvatarMusicPlayer/Lyrics", matDir + "/MusicPlayer_Lyrics.mat", m =>
                {
                    m.SetTexture("_LyricsArray", atlases.lyricsArray);
                    m.SetFloat("_TrackCount", trackCount);
                    m.SetFloat("_ThemePreset", (int)player.settings.themePreset);
                    m.SetFloat("_PanelAlpha", 1f);
                    m.SetColor("_AccentColor", atlases.resolvedAccentColors[0]);
                });

            player.playlistMaterial = CreateOrUpdateMaterial(
                "AvatarMusicPlayer/Playlist", matDir + "/MusicPlayer_Playlist.mat", m =>
                {
                    m.SetTexture("_CoverArray", atlases.coverArray);
                    m.SetTexture("_TitleArray", atlases.titleArray);
                    m.SetFloat("_TrackCount", trackCount);
                    m.SetFloat("_ScrollOffset", 0f);
                    m.SetFloat("_ThemePreset", (int)player.settings.themePreset);
                    m.SetFloat("_PanelAlpha", 1f);
                    m.SetColor("_AccentColor", atlases.resolvedAccentColors[0]);
                });

            player.frameMaterial = CreateOrUpdateMaterial(
                "AvatarMusicPlayer/Frame", matDir + "/MusicPlayer_Frame.mat", m =>
                {
                    m.SetFloat("_ThemePreset", (int)player.settings.themePreset);
                    m.SetFloat("_ThemeTintStrength", player.settings.themeTintStrength);
                    m.SetFloat("_PanelAlpha", 1f);
                    m.SetColor("_AccentColor", atlases.resolvedAccentColors[0]);
                });

            // 4. Rebuild GameObject Hierarchy under player.transform
            RebuildHierarchy(player, meshes, prefix);

            // 5. Generate FX AnimatorController + AnimationClips
            var fxController = BuildAnimatorController(player, atlases, outFolder, prefix);

            // 6. Generate VRChat Expressions Menus
            var mainMenu = BuildExpressionsMenus(player, outFolder, prefix);

            // 7. Wire Modular Avatar Components (100% Non-Destructive!)
            ConfigureModularAvatarComponents(player, fxController, mainMenu, prefix);

            // 8. Reset preview & baked materials cleanly to Track 0 (first song in playlist)
            player.previewTrackIndex = 0;
            player.previewScrollOffset = 0f;
            ApplyPreviewState(player);

            player.lastBuiltHash = player.ComputeConfigHash();
            EditorUtility.SetDirty(player);

            if (saveAssets)
            {
                AssetDatabase.SaveAssets();
            }
        }

        /// <summary>
        /// Forces the player's materials and default visuals back to Track 0 (first song in list).
        /// Called automatically by NDMF before Avatar build/Play Mode so Edit Mode preview clicks
        /// never leak a later track's cover/theme into the initial runtime state.
        /// </summary>
        public static void ResetMaterialsToFirstTrack(AvatarMusicPlayer player)
        {
            if (player == null) return;
            player.previewTrackIndex = 0;
            player.previewProgress = 0f;
            player.previewLyricIndex = 0f;
            player.previewScrollOffset = 0f;
            player.previewPlaylistView = player.settings.defaultShowPlaylist;
            ApplyPreviewState(player);
        }

        public static void ApplyPreviewState(AvatarMusicPlayer player)
        {
            if (player == null) return;

            int count = Mathf.Max(1, player.tracks.Count);
            int idx = Mathf.Clamp(player.previewTrackIndex, 0, count - 1);
            float maxScroll = Mathf.Max(0, count - MusicPlayerConstants.PlaylistVisibleRows);
            float scrollOffset = Mathf.Clamp(player.previewScrollOffset, 0f, maxScroll);
            MusicTrackEntry track = idx < player.tracks.Count ? player.tracks[idx] : null;

            float duration = track != null ? track.Duration : 180f;
            Color accent;
            if (track != null)
            {
                if (player.settings.autoThemeFromCover && track.autoAccentColor)
                {
                    accent = track.accentColor;
                }
                else
                {
                    accent = track.autoAccentColor ? player.settings.customThemeColor : track.accentColor;
                }
            }
            else
            {
                accent = player.settings.customThemeColor;
            }

            var parsed = LrcParser.Parse(track != null ? track.GetEffectiveLrcText() : string.Empty, track != null ? track.lyricOffset : 0f);
            bool hasLyrics = parsed.lines != null && parsed.lines.Count > 0;

            if (player.panelMaterial != null)
            {
                player.panelMaterial.SetFloat("_TrackIndex", idx);
                player.panelMaterial.SetFloat("_TrackCount", count);
                player.panelMaterial.SetFloat("_Progress", player.previewProgress);
                player.panelMaterial.SetFloat("_SongDuration", duration);
                player.panelMaterial.SetFloat("_IsPlaying", 1f);
                player.panelMaterial.SetFloat("_Volume", player.settings.defaultVolume);
                player.panelMaterial.SetFloat("_LoopMode", player.settings.defaultLoopSingle ? 1f : 0f);
                player.panelMaterial.SetFloat("_LockOthers", player.settings.allowOthersByDefault ? 0f : 1f);
                player.panelMaterial.SetFloat("_PlaylistOpen", player.previewPlaylistView ? 1f : 0f);
                player.panelMaterial.SetFloat("_ThemePreset", (int)player.settings.themePreset);
                player.panelMaterial.SetFloat("_ThemeTintStrength", player.settings.themeTintStrength);
                player.panelMaterial.SetFloat("_GlassOpacity", player.settings.glassOpacity);
                player.panelMaterial.SetFloat("_BlurStrength", player.settings.coverBlurStrength);
                player.panelMaterial.SetColor("_AccentColor", accent);
            }

            if (player.lyricsMaterial != null)
            {
                player.lyricsMaterial.SetFloat("_TrackIndex", idx);
                player.lyricsMaterial.SetFloat("_TrackCount", count);
                player.lyricsMaterial.SetFloat("_LyricIndex", player.previewLyricIndex);
                player.lyricsMaterial.SetFloat("_LyricCount", hasLyrics ? parsed.lines.Count : 0);
                player.lyricsMaterial.SetFloat("_HasLyrics", hasLyrics ? 1f : 0f);
                player.lyricsMaterial.SetFloat("_IsPlaying", 1f);
                player.lyricsMaterial.SetFloat("_ThemePreset", (int)player.settings.themePreset);
                player.lyricsMaterial.SetColor("_AccentColor", accent);
            }

            if (player.playlistMaterial != null)
            {
                player.playlistMaterial.SetFloat("_TrackIndex", idx);
                player.playlistMaterial.SetFloat("_TrackCount", count);
                player.playlistMaterial.SetFloat("_ScrollOffset", scrollOffset);
                player.playlistMaterial.SetFloat("_IsPlaying", 1f);
                player.playlistMaterial.SetFloat("_ThemePreset", (int)player.settings.themePreset);
                player.playlistMaterial.SetColor("_AccentColor", accent);
            }

            if (player.frameMaterial != null)
            {
                player.frameMaterial.SetFloat("_ThemePreset", (int)player.settings.themePreset);
                player.frameMaterial.SetFloat("_ThemeTintStrength", player.settings.themeTintStrength);
                player.frameMaterial.SetColor("_AccentColor", accent);
            }

            var lyricsGo = player.transform.Find("PanelPivot/PanelScale/PanelVisuals/LyricsQuad");
            var playlistGo = player.transform.Find("PanelPivot/PanelScale/PanelVisuals/PlaylistQuad");
            if (lyricsGo != null) lyricsGo.gameObject.SetActive(!player.previewPlaylistView);
            if (playlistGo != null) playlistGo.gameObject.SetActive(player.previewPlaylistView);
        }

        private static void RebuildHierarchy(
            AvatarMusicPlayer player,
            PanelMeshGenerator.GeneratedMeshes meshes,
            string prefix)
        {
            Transform root = player.transform;

            string[] managedChildren = { "FollowAnchor", "PanelPivot", "AudioSources" };
            foreach (string childName in managedChildren)
            {
                Transform existing = root.Find(childName);
                if (existing != null)
                {
                    Object.DestroyImmediate(existing.gameObject);
                }
            }

            // 1. FollowAnchor
            var followAnchor = CreateChild(root, "FollowAnchor");
            followAnchor.transform.localPosition = player.settings.followOffset;
            followAnchor.transform.localEulerAngles = player.settings.followEulerAngles;

            if (player.settings.useChestBoneProxy)
            {
                var boneProxy = followAnchor.AddComponent<ModularAvatarBoneProxy>();
                boneProxy.attachmentMode = BoneProxyAttachmentMode.AsChildKeepWorldPose;
            }

            // 2. PanelPivot with native VRCParentConstraint (FreezeToWorld drives World Pinning!)
            var panelPivot = CreateChild(root, "PanelPivot");
            panelPivot.transform.localPosition = followAnchor.transform.localPosition;
            panelPivot.transform.localRotation = followAnchor.transform.localRotation;

            var parentConstraint = panelPivot.AddComponent<VRCParentConstraint>();
            parentConstraint.Sources.Clear();
            parentConstraint.Sources.Add(new VRCConstraintSource(followAnchor.transform, 1f, Vector3.zero, Vector3.zero));
            parentConstraint.GlobalWeight = 1f;
            parentConstraint.FreezeToWorld = false;
            parentConstraint.Locked = true;
            parentConstraint.IsActive = true;

            // 3. PanelScale
            var panelScale = CreateChild(panelPivot.transform, "PanelScale");
            panelScale.transform.localScale = Vector3.one * player.settings.panelScale;

            // 4. PanelVisuals
            var visuals = CreateChild(panelScale.transform, "PanelVisuals");
            CreateMeshObject(visuals.transform, "FrameMesh", meshes.frameMesh, player.frameMaterial, Vector3.zero);
            CreateMeshObject(visuals.transform, "PanelQuad", meshes.panelQuad, player.panelMaterial, Vector3.zero);
            CreateMeshObject(visuals.transform, "LyricsQuad", meshes.rightPaneQuad, player.lyricsMaterial, new Vector3(0f, 0f, -0.0018f));
            var playlistGo = CreateMeshObject(visuals.transform, "PlaylistQuad", meshes.rightPaneQuad, player.playlistMaterial, new Vector3(0f, 0f, -0.0018f));
            playlistGo.SetActive(player.settings.defaultShowPlaylist);

            // 5. Dual-layer VRCContactReceivers (SelfContacts + OthersContacts)
            BuildContactLayer(panelScale.transform, "SelfContacts", true, false, player.settings.buttonContactRadius, prefix, player.settings.defaultShowPlaylist);
            var othersRoot = BuildContactLayer(panelScale.transform, "OthersContacts", false, true, player.settings.buttonContactRadius, prefix, player.settings.defaultShowPlaylist);
            othersRoot.SetActive(player.settings.allowOthersByDefault);

            // 6. AudioSources (one dedicated child per track)
            var audioRoot = CreateChild(panelPivot.transform, "AudioSources");
            int trackCount = Mathf.Max(1, player.tracks.Count);
            for (int i = 0; i < trackCount; i++)
            {
                var track = i < player.tracks.Count ? player.tracks[i] : null;
                var trackGo = CreateChild(audioRoot.transform, $"Track_{i:00}");
                var src = trackGo.AddComponent<AudioSource>();
                src.clip = track?.clip;
                src.playOnAwake = true;
                src.loop = false;
                src.volume = player.settings.defaultVolume;
                src.pitch = 1f;
                src.spatialBlend = player.settings.enableSpatialAudio ? 1f : 0f;
                src.rolloffMode = AudioRolloffMode.Logarithmic;
                src.minDistance = Mathf.Max(0.2f, player.settings.audioMinDistance);
                src.maxDistance = Mathf.Max(src.minDistance + 1f, player.settings.audioMaxDistance);
                src.dopplerLevel = 0f;

                var vrcAudio = trackGo.AddComponent<VRCSpatialAudioSource>();
                vrcAudio.EnableSpatialization = player.settings.enableSpatialAudio;
                vrcAudio.UseAudioSourceVolumeCurve = true;
                vrcAudio.Near = src.minDistance;
                vrcAudio.Far = src.maxDistance;
                vrcAudio.Gain = 0f;

                trackGo.SetActive(false);
            }
        }

        private static GameObject BuildContactLayer(
            Transform parent,
            string layerName,
            bool allowSelf,
            bool allowOthers,
            float radius,
            string prefix,
            bool playlistDefaultActive)
        {
            var layerGo = CreateChild(parent, layerName);

            // Core 8 buttons (local -Z is front face of panel)
            for (int i = 0; i < CoreButtonNames.Length; i++)
            {
                string btnName = CoreButtonNames[i];
                var btnGo = CreateChild(layerGo.transform, $"Contact_{btnName}");
                btnGo.transform.localPosition = MusicPlayerConstants.PanelUVToLocalPos(MusicPlayerConstants.CoreButtonUVs[i], -0.012f);

                float btnRadius = i == 0 ? radius * 1.25f : radius;
                ConfigureSphereContact(btnGo, $"{prefix}Touch_{btnName}", allowSelf, allowOthers, btnRadius, ContactReceiver.ReceiverType.Constant);
            }

            // Scrollable Playlist Contacts (only active when MP_PlaylistOpen == true)
            var listGroup = CreateChild(layerGo.transform, "PlaylistContacts");

            // 4 sharp horizontal Box zones for finger swipe UP/DOWN and tap-to-play
            for (int r = 0; r < MusicPlayerConstants.PlaylistRowUVs.Length; r++)
            {
                var rowGo = CreateChild(listGroup.transform, $"Contact_Row{r}");
                rowGo.transform.localPosition = MusicPlayerConstants.PanelUVToLocalPos(MusicPlayerConstants.PlaylistRowUVs[r], -0.012f);
                ConfigureBoxContact(rowGo, $"{prefix}Touch_Row{r}", allowSelf, allowOthers, new Vector3(0.200f, 0.032f, 0.028f));
            }

            // Vertical Scrollbar Rail (Box touch gate) + Proximity Sphere (0.0 at top -> 1.0 at bottom)
            var railGo = CreateChild(listGroup.transform, "Contact_ScrollRail");
            railGo.transform.localPosition = MusicPlayerConstants.PanelUVToLocalPos(MusicPlayerConstants.PlaylistScrollRailCenterUV, -0.012f);
            ConfigureBoxContact(railGo, $"{prefix}Touch_ScrollRail", allowSelf, allowOthers, new Vector3(0.030f, MusicPlayerConstants.PlaylistScrollRailHeightMeters + 0.006f, 0.028f));

            var proxGo = CreateChild(listGroup.transform, "Contact_ScrollProx");
            proxGo.transform.localPosition = MusicPlayerConstants.PanelUVToLocalPos(MusicPlayerConstants.PlaylistScrollRailBottomUV, -0.012f);
            ConfigureSphereContact(proxGo, $"{prefix}ScrollProx", allowSelf, allowOthers, MusicPlayerConstants.PlaylistScrollRailHeightMeters, ContactReceiver.ReceiverType.Proximity);

            listGroup.SetActive(playlistDefaultActive);
            return layerGo;
        }

        private static void ConfigureSphereContact(
            GameObject go,
            string parameterName,
            bool allowSelf,
            bool allowOthers,
            float radius,
            ContactReceiver.ReceiverType receiverType)
        {
            var rx = go.AddComponent<VRCContactReceiver>();
            rx.allowSelf = allowSelf;
            rx.allowOthers = allowOthers;
            rx.receiverType = receiverType;
            rx.parameter = parameterName;
            rx.collisionTags = new List<string>(FingerCollisionTags);
            rx.localOnly = true;
            rx.shapeType = ContactBase.ShapeType.Sphere;
            rx.radius = radius;
        }

        private static void ConfigureBoxContact(
            GameObject go,
            string parameterName,
            bool allowSelf,
            bool allowOthers,
            Vector3 boxSize)
        {
            var rx = go.AddComponent<VRCContactReceiver>();
            rx.allowSelf = allowSelf;
            rx.allowOthers = allowOthers;
            rx.receiverType = ContactReceiver.ReceiverType.Constant;
            rx.parameter = parameterName;
            rx.collisionTags = new List<string>(FingerCollisionTags);
            rx.localOnly = true;
            rx.shapeType = ContactBase.ShapeType.Box;
            rx.size = boxSize;
        }

        private static AnimatorController BuildAnimatorController(
            AvatarMusicPlayer player,
            BakedTrackAtlases atlases,
            string outFolder,
            string prefix)
        {
            string animDir = outFolder + "/Animations";
            EnsureDirectory(animDir);

            string ctrlPath = animDir + "/MusicPlayer_FX.controller";
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ctrlPath) != null)
            {
                AssetDatabase.DeleteAsset(ctrlPath);
            }
            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);

            while (ctrl.layers.Length > 0)
            {
                ctrl.RemoveLayer(0);
            }

            int trackCount = Mathf.Max(1, player.tracks.Count);
            int maxScroll = Mathf.Max(0, trackCount - MusicPlayerConstants.PlaylistVisibleRows);

            // --- Register Animator Parameters ---
            AddParam(ctrl, prefix + "PanelOpen", AnimatorControllerParameterType.Bool, player.settings.defaultOpenInPlayMode);
            AddParam(ctrl, prefix + "WorldPin", AnimatorControllerParameterType.Bool, false);
            AddParam(ctrl, prefix + "IsPlaying", AnimatorControllerParameterType.Bool, false);
            AddParam(ctrl, prefix + "TrackIndex", AnimatorControllerParameterType.Int, 0);
            AddParam(ctrl, prefix + "Volume", AnimatorControllerParameterType.Float, player.settings.defaultVolume);
            AddParam(ctrl, prefix + "LoopMode", AnimatorControllerParameterType.Bool, player.settings.defaultLoopSingle);
            AddParam(ctrl, prefix + "LockOthers", AnimatorControllerParameterType.Bool, !player.settings.allowOthersByDefault);
            AddParam(ctrl, prefix + "PlaylistOpen", AnimatorControllerParameterType.Bool, player.settings.defaultShowPlaylist);
            AddParam(ctrl, prefix + "ScrollPos", AnimatorControllerParameterType.Float, 0f);
            AddParam(ctrl, prefix + "PlaySpeed", AnimatorControllerParameterType.Float, 0f);
            AddParam(ctrl, prefix + "ScrollProx", AnimatorControllerParameterType.Float, 0f);

            foreach (string btn in CoreButtonNames)
                AddParam(ctrl, $"{prefix}Touch_{btn}", AnimatorControllerParameterType.Float, 0f);
            foreach (string btn in PlaylistTouchNames)
                AddParam(ctrl, $"{prefix}Touch_{btn}", AnimatorControllerParameterType.Float, 0f);

            const string pivotPath = "PanelPivot";
            const string scalePath = "PanelPivot/PanelScale";
            const string panelQuadPath = "PanelPivot/PanelScale/PanelVisuals/PanelQuad";
            const string lyricsQuadPath = "PanelPivot/PanelScale/PanelVisuals/LyricsQuad";
            const string playlistQuadPath = "PanelPivot/PanelScale/PanelVisuals/PlaylistQuad";
            const string framePath = "PanelPivot/PanelScale/PanelVisuals/FrameMesh";
            const string selfContactsPath = "PanelPivot/PanelScale/SelfContacts";
            const string othersContactsPath = "PanelPivot/PanelScale/OthersContacts";
            const string selfListContactsPath = "PanelPivot/PanelScale/SelfContacts/PlaylistContacts";
            const string othersListContactsPath = "PanelPivot/PanelScale/OthersContacts/PlaylistContacts";

            // =========================================================================
            // LAYER 1: Panel Open / Close
            // =========================================================================
            var layerOpen = AddLayer(ctrl, "MP_PanelOpen");
            var clipClosed = CreateClip(animDir + "/Panel_Closed.anim");
            SetActiveCurve(clipClosed, scalePath, false);
            SetScaleCurve(clipClosed, scalePath, Vector3.zero);
            SetActiveCurve(clipClosed, selfContactsPath, false);

            var clipOpen = CreateClip(animDir + "/Panel_Open.anim");
            SetActiveCurve(clipOpen, scalePath, true);
            SetScaleCurve(clipOpen, scalePath, Vector3.one * player.settings.panelScale);
            SetActiveCurve(clipOpen, selfContactsPath, true);

            var stClosed = AddState(layerOpen, "Closed", clipClosed, new Vector3(240, 60));
            var stOpen = AddState(layerOpen, "Open", clipOpen, new Vector3(520, 60));
            layerOpen.stateMachine.defaultState = player.settings.defaultOpenInPlayMode ? stOpen : stClosed;

            AddTransition(stClosed, stOpen, 0.12f, (prefix + "PanelOpen", AnimatorConditionMode.If, 0f));
            AddTransition(stOpen, stClosed, 0.10f, (prefix + "PanelOpen", AnimatorConditionMode.IfNot, 0f));

            // =========================================================================
            // LAYER 2: World Pin
            // =========================================================================
            var layerPin = AddLayer(ctrl, "MP_WorldPin");
            var clipFollow = CreateClip(animDir + "/Pin_Follow.anim");
            SetBoolCurve(clipFollow, pivotPath, typeof(VRCParentConstraint), "FreezeToWorld", false);
            SetMatFloatCurve(clipFollow, panelQuadPath, "_WorldPin", 0f);

            var clipPinned = CreateClip(animDir + "/Pin_World.anim");
            SetBoolCurve(clipPinned, pivotPath, typeof(VRCParentConstraint), "FreezeToWorld", true);
            SetMatFloatCurve(clipPinned, panelQuadPath, "_WorldPin", 1f);

            var stFollow = AddState(layerPin, "FollowAvatar", clipFollow, new Vector3(240, 60));
            var stPinned = AddState(layerPin, "PinnedInWorld", clipPinned, new Vector3(520, 60));
            layerPin.stateMachine.defaultState = stFollow;
            AddTransition(stFollow, stPinned, 0f, (prefix + "WorldPin", AnimatorConditionMode.If, 0f));
            AddTransition(stPinned, stFollow, 0f, (prefix + "WorldPin", AnimatorConditionMode.IfNot, 0f));

            // =========================================================================
            // LAYER 3: Lock Others
            // =========================================================================
            var layerLock = AddLayer(ctrl, "MP_LockOthers");
            var clipUnlocked = CreateClip(animDir + "/Others_Unlocked.anim");
            SetActiveCurve(clipUnlocked, othersContactsPath, true);
            SetMatFloatCurve(clipUnlocked, panelQuadPath, "_LockOthers", 0f);

            var clipLocked = CreateClip(animDir + "/Others_Locked.anim");
            SetActiveCurve(clipLocked, othersContactsPath, false);
            SetMatFloatCurve(clipLocked, panelQuadPath, "_LockOthers", 1f);

            var stUnlocked = AddState(layerLock, "AllowOthers", clipUnlocked, new Vector3(240, 60));
            var stLocked = AddState(layerLock, "LockOthers", clipLocked, new Vector3(520, 60));
            layerLock.stateMachine.defaultState = player.settings.allowOthersByDefault ? stUnlocked : stLocked;
            AddTransition(stUnlocked, stLocked, 0f, (prefix + "LockOthers", AnimatorConditionMode.If, 0f));
            AddTransition(stLocked, stUnlocked, 0f, (prefix + "LockOthers", AnimatorConditionMode.IfNot, 0f));

            // =========================================================================
            // LAYER 4: Playlist View Toggle + Continuous Vertical Scroll BlendTree + Loop
            // =========================================================================
            var layerView = AddLayer(ctrl, "MP_PlaylistView");
            var clipLyricsMode = CreateClip(animDir + "/View_Lyrics.anim");
            SetActiveCurve(clipLyricsMode, lyricsQuadPath, true);
            SetActiveCurve(clipLyricsMode, playlistQuadPath, false);
            SetActiveCurve(clipLyricsMode, selfListContactsPath, false);
            SetActiveCurve(clipLyricsMode, othersListContactsPath, false);
            SetMatFloatCurve(clipLyricsMode, panelQuadPath, "_PlaylistOpen", 0f);

            var clipPlaylistMode = CreateClip(animDir + "/View_Playlist.anim");
            SetActiveCurve(clipPlaylistMode, lyricsQuadPath, false);
            SetActiveCurve(clipPlaylistMode, playlistQuadPath, true);
            SetActiveCurve(clipPlaylistMode, selfListContactsPath, true);
            SetActiveCurve(clipPlaylistMode, othersListContactsPath, true);
            SetMatFloatCurve(clipPlaylistMode, panelQuadPath, "_PlaylistOpen", 1f);

            var stLyricsView = AddState(layerView, "LyricsView", clipLyricsMode, new Vector3(240, 60));
            var stPlaylistView = AddState(layerView, "PlaylistView", clipPlaylistMode, new Vector3(520, 60));
            layerView.stateMachine.defaultState = player.settings.defaultShowPlaylist ? stPlaylistView : stLyricsView;
            AddTransition(stLyricsView, stPlaylistView, 0f, (prefix + "PlaylistOpen", AnimatorConditionMode.If, 0f));
            AddTransition(stPlaylistView, stLyricsView, 0f, (prefix + "PlaylistOpen", AnimatorConditionMode.IfNot, 0f));

            // Layer 4b: Continuous Scroll Visual 1D BlendTree (MP_ScrollPos 0..1 -> _ScrollOffset 0..maxScroll)
            var layerScrollVis = AddLayer(ctrl, "MP_ScrollVisual");
            var clipScrollTop = CreateClip(animDir + "/Scroll_Top.anim");
            var clipScrollBot = CreateClip(animDir + "/Scroll_Bottom.anim");
            SetMatFloatCurve(clipScrollTop, playlistQuadPath, "_ScrollOffset", 0f);
            SetMatFloatCurve(clipScrollBot, playlistQuadPath, "_ScrollOffset", maxScroll);

            var scrollTree = new BlendTree
            {
                name = "ScrollBlend",
                blendType = BlendTreeType.Simple1D,
                blendParameter = prefix + "ScrollPos",
                useAutomaticThresholds = false
            };
            AssetDatabase.AddObjectToAsset(scrollTree, ctrl);
            scrollTree.AddChild(clipScrollTop, 0f);
            scrollTree.AddChild(clipScrollBot, 1f);
            var stScrollVis = AddState(layerScrollVis, "ScrollBlend", scrollTree, new Vector3(260, 80));
            layerScrollVis.stateMachine.defaultState = stScrollVis;

            // Layer 4c: Loop Mode Visual Indicator
            var layerLoop = AddLayer(ctrl, "MP_LoopVisual");
            var clipLoopOff = CreateClip(animDir + "/Loop_Off.anim");
            SetMatFloatCurve(clipLoopOff, panelQuadPath, "_LoopMode", 0f);
            var clipLoopOn = CreateClip(animDir + "/Loop_On.anim");
            SetMatFloatCurve(clipLoopOn, panelQuadPath, "_LoopMode", 1f);
            var stLoopOff = AddState(layerLoop, "Sequential", clipLoopOff, new Vector3(240, 60));
            var stLoopOn = AddState(layerLoop, "LoopSingle", clipLoopOn, new Vector3(520, 60));
            layerLoop.stateMachine.defaultState = player.settings.defaultLoopSingle ? stLoopOn : stLoopOff;
            AddTransition(stLoopOff, stLoopOn, 0f, (prefix + "LoopMode", AnimatorConditionMode.If, 0f));
            AddTransition(stLoopOn, stLoopOff, 0f, (prefix + "LoopMode", AnimatorConditionMode.IfNot, 0f));

            // =========================================================================
            // LAYER 4d: Instant Track Visual Metadata Layer (Cover, Title, Duration, Lyrics)
            // Always snaps immediately on MP_TrackIndex == i (works in Standby BEFORE pressing Play!)
            // =========================================================================
            var layerTrackVis = AddLayer(ctrl, "MP_TrackIndexVisual");
            for (int i = 0; i < trackCount; i++)
            {
                var track = i < player.tracks.Count ? player.tracks[i] : null;
                float duration = track != null ? track.Duration : 15f;
                var lines = (atlases.parsedLyricsPerTrack != null && i < atlases.parsedLyricsPerTrack.Count)
                    ? atlases.parsedLyricsPerTrack[i]
                    : new List<LrcLine>();

                var visClip = CreateClip($"{animDir}/TrackVis_{i:00}.anim");
                SetMatFloatCurve(visClip, panelQuadPath, "_TrackIndex", i);
                SetMatFloatCurve(visClip, panelQuadPath, "_SongDuration", duration);
                SetMatFloatCurve(visClip, lyricsQuadPath, "_TrackIndex", i);
                SetMatFloatCurve(visClip, lyricsQuadPath, "_LyricCount", lines.Count);
                SetMatFloatCurve(visClip, lyricsQuadPath, "_HasLyrics", lines.Count > 0 ? 1f : 0f);
                SetMatFloatCurve(visClip, playlistQuadPath, "_TrackIndex", i);

                var stVis = AddState(layerTrackVis, $"TrackVis_{i:00}", visClip, new Vector3(260, i * 62));
                if (i == 0) layerTrackVis.stateMachine.defaultState = stVis;

                var anyT = layerTrackVis.stateMachine.AddAnyStateTransition(stVis);
                anyT.hasExitTime = false;
                anyT.duration = 0f;
                anyT.hasFixedDuration = true;
                anyT.canTransitionToSelf = false;
                anyT.AddCondition(AnimatorConditionMode.Equals, i, prefix + "TrackIndex");
            }

            // =========================================================================
            // LAYER 4e: Smooth Cover-Sampled Theme Color Morph Layer (0.25s crossfade!)
            // =========================================================================
            var layerTheme = AddLayer(ctrl, "MP_ThemeColor");
            for (int i = 0; i < trackCount; i++)
            {
                Color accent = (atlases.resolvedAccentColors != null && i < atlases.resolvedAccentColors.Count)
                    ? atlases.resolvedAccentColors[i]
                    : player.settings.customThemeColor;

                var themeClip = CreateClip($"{animDir}/Theme_{i:00}.anim");
                SetMatColorCurve(themeClip, panelQuadPath, "_AccentColor", accent);
                SetMatColorCurve(themeClip, lyricsQuadPath, "_AccentColor", accent);
                SetMatColorCurve(themeClip, playlistQuadPath, "_AccentColor", accent);
                SetMatColorCurve(themeClip, framePath, "_AccentColor", accent);

                var stTheme = AddState(layerTheme, $"Theme_{i:00}", themeClip, new Vector3(260, i * 62));
                if (i == 0) layerTheme.stateMachine.defaultState = stTheme;

                var anyT = layerTheme.stateMachine.AddAnyStateTransition(stTheme);
                anyT.hasExitTime = false;
                anyT.duration = 0.25f;
                anyT.hasFixedDuration = true;
                anyT.canTransitionToSelf = false;
                anyT.AddCondition(AnimatorConditionMode.Equals, i, prefix + "TrackIndex");
            }

            // Shared 1-frame empty clip so driver/idle states have valid duration for hasExitTime & WD-Off safety
            var emptyClip = CreateClip(animDir + "/Empty_1Frame.anim");
            AnimationUtility.SetEditorCurve(emptyClip, EditorCurveBinding.FloatCurve("__DummyEmpty__", typeof(GameObject), "m_IsActive"), AnimationCurve.Constant(0f, 1f / 60f, 0f));
            EditorUtility.SetDirty(emptyClip);

            // =========================================================================
            // LAYER 5: Core Contact Button Controller
            // =========================================================================
            BuildCoreContactLayer(ctrl, emptyClip, prefix, trackCount);

            // =========================================================================
            // LAYER 6a: Playlist Finger Swipe UP/DOWN & Tap-to-Play Controller
            // =========================================================================
            BuildPlaylistSwipeAndTapLayer(ctrl, emptyClip, prefix, trackCount, maxScroll);

            // =========================================================================
            // LAYER 6b: Vertical Scrollbar Rail Continuous Finger Drag Controller
            // =========================================================================
            BuildScrollRailDragLayer(ctrl, emptyClip, prefix, maxScroll);

            // =========================================================================
            // LAYER 7: Track Playback & Synchronized Lyrics Timeline
            // =========================================================================
            BuildTrackPlaybackLayer(ctrl, player, atlases, animDir, prefix);

            // =========================================================================
            // LAYER 8: Audio Play/Pause Pitch, PlaySpeed, Volume & Touch Highlights
            // =========================================================================
            BuildAudioAndFeedbackLayers(ctrl, player, animDir, prefix, trackCount);

            EditorUtility.SetDirty(ctrl);
            return ctrl;
        }

        private static void BuildCoreContactLayer(AnimatorController ctrl, AnimationClip emptyClip, string prefix, int trackCount)
        {
            var layer = AddLayer(ctrl, "MP_CoreContacts");
            var sm = layer.stateMachine;

            var stIdle = AddState(layer, "Idle", emptyClip, new Vector3(200, 260));
            var stWait = AddState(layer, "WaitRelease", emptyClip, new Vector3(820, 260));
            sm.defaultState = stIdle;

            var releaseT = stWait.AddTransition(stIdle);
            releaseT.hasExitTime = false;
            releaseT.duration = 0f;
            foreach (string btn in CoreButtonNames)
            {
                releaseT.AddCondition(AnimatorConditionMode.Less, 0.5f, $"{prefix}Touch_{btn}");
            }

            int rowY = 0;
            void AddActionState(string name, Action<VRCAvatarParameterDriver> setupDriver, params (string param, AnimatorConditionMode mode, float threshold)[] conds)
            {
                var st = AddState(layer, name, emptyClip, new Vector3(500, rowY));
                rowY += 62;
                var drv = st.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
                drv.localOnly = false;
                setupDriver(drv);
                AddTransition(stIdle, st, 0f, conds);
                var toWait = st.AddTransition(stWait);
                toWait.hasExitTime = true;
                toWait.exitTime = 1f;
                toWait.duration = 0f;
            }

            // 1. Play / Pause
            AddActionState("Do_Play",
                d => d.parameters.Add(SetParam(prefix + "IsPlaying", 1f)),
                ($"{prefix}Touch_PlayPause", AnimatorConditionMode.Greater, 0.5f),
                (prefix + "IsPlaying", AnimatorConditionMode.IfNot, 0f));
            AddActionState("Do_Pause",
                d => d.parameters.Add(SetParam(prefix + "IsPlaying", 0f)),
                ($"{prefix}Touch_PlayPause", AnimatorConditionMode.Greater, 0.5f),
                (prefix + "IsPlaying", AnimatorConditionMode.If, 0f));

            // 2. Next / Prev track
            if (trackCount > 1)
            {
                AddActionState("Do_Next",
                    d => { d.parameters.Add(AddParamDriver(prefix + "TrackIndex", 1f)); d.parameters.Add(SetParam(prefix + "IsPlaying", 1f)); },
                    ($"{prefix}Touch_Next", AnimatorConditionMode.Greater, 0.5f),
                    (prefix + "TrackIndex", AnimatorConditionMode.Less, trackCount - 1));
                AddActionState("Do_Next_Wrap",
                    d => { d.parameters.Add(SetParam(prefix + "TrackIndex", 0f)); d.parameters.Add(SetParam(prefix + "IsPlaying", 1f)); },
                    ($"{prefix}Touch_Next", AnimatorConditionMode.Greater, 0.5f),
                    (prefix + "TrackIndex", AnimatorConditionMode.Equals, trackCount - 1));

                AddActionState("Do_Prev",
                    d => { d.parameters.Add(AddParamDriver(prefix + "TrackIndex", -1f)); d.parameters.Add(SetParam(prefix + "IsPlaying", 1f)); },
                    ($"{prefix}Touch_Prev", AnimatorConditionMode.Greater, 0.5f),
                    (prefix + "TrackIndex", AnimatorConditionMode.Greater, 0));
                AddActionState("Do_Prev_Wrap",
                    d => { d.parameters.Add(SetParam(prefix + "TrackIndex", trackCount - 1)); d.parameters.Add(SetParam(prefix + "IsPlaying", 1f)); },
                    ($"{prefix}Touch_Prev", AnimatorConditionMode.Greater, 0.5f),
                    (prefix + "TrackIndex", AnimatorConditionMode.Equals, 0));
            }

            // 3. Volume Down / Up
            AddActionState("Do_VolDown",
                d => d.parameters.Add(AddParamDriver(prefix + "Volume", -0.15f)),
                ($"{prefix}Touch_VolDown", AnimatorConditionMode.Greater, 0.5f),
                (prefix + "Volume", AnimatorConditionMode.Greater, 0.15f));
            AddActionState("Do_VolDown_Min",
                d => d.parameters.Add(SetParam(prefix + "Volume", 0f)),
                ($"{prefix}Touch_VolDown", AnimatorConditionMode.Greater, 0.5f),
                (prefix + "Volume", AnimatorConditionMode.Less, 0.151f));

            AddActionState("Do_VolUp",
                d => d.parameters.Add(AddParamDriver(prefix + "Volume", 0.15f)),
                ($"{prefix}Touch_VolUp", AnimatorConditionMode.Greater, 0.5f),
                (prefix + "Volume", AnimatorConditionMode.Less, 0.85f));
            AddActionState("Do_VolUp_Max",
                d => d.parameters.Add(SetParam(prefix + "Volume", 1f)),
                ($"{prefix}Touch_VolUp", AnimatorConditionMode.Greater, 0.5f),
                (prefix + "Volume", AnimatorConditionMode.Greater, 0.849f));

            // 4. LoopMode toggle
            AddActionState("Do_LoopOn",
                d => d.parameters.Add(SetParam(prefix + "LoopMode", 1f)),
                ($"{prefix}Touch_LoopMode", AnimatorConditionMode.Greater, 0.5f),
                (prefix + "LoopMode", AnimatorConditionMode.IfNot, 0f));
            AddActionState("Do_LoopOff",
                d => d.parameters.Add(SetParam(prefix + "LoopMode", 0f)),
                ($"{prefix}Touch_LoopMode", AnimatorConditionMode.Greater, 0.5f),
                (prefix + "LoopMode", AnimatorConditionMode.If, 0f));

            // 5. WorldPin toggle
            AddActionState("Do_PinOn",
                d => d.parameters.Add(SetParam(prefix + "WorldPin", 1f)),
                ($"{prefix}Touch_WorldPin", AnimatorConditionMode.Greater, 0.5f),
                (prefix + "WorldPin", AnimatorConditionMode.IfNot, 0f));
            AddActionState("Do_PinOff",
                d => d.parameters.Add(SetParam(prefix + "WorldPin", 0f)),
                ($"{prefix}Touch_WorldPin", AnimatorConditionMode.Greater, 0.5f),
                (prefix + "WorldPin", AnimatorConditionMode.If, 0f));

            // 6. Playlist Toggle
            AddActionState("Do_PlaylistOn",
                d => d.parameters.Add(SetParam(prefix + "PlaylistOpen", 1f)),
                ($"{prefix}Touch_PlaylistToggle", AnimatorConditionMode.Greater, 0.5f),
                (prefix + "PlaylistOpen", AnimatorConditionMode.IfNot, 0f));
            AddActionState("Do_PlaylistOff",
                d => d.parameters.Add(SetParam(prefix + "PlaylistOpen", 0f)),
                ($"{prefix}Touch_PlaylistToggle", AnimatorConditionMode.Greater, 0.5f),
                (prefix + "PlaylistOpen", AnimatorConditionMode.If, 0f));
        }

        /// <summary>
        /// Direct finger swipe UP/DOWN on the song list rows + clean tap-to-play on release!
        /// Moving finger UP (Row3 -> Row2 -> Row1 -> Row0) scrolls list down (+step).
        /// Moving finger DOWN (Row0 -> Row1 -> Row2 -> Row3) scrolls list up (-step).
        /// Touching a single row and lifting without swiping plays that exact track.
        /// </summary>
        private static void BuildPlaylistSwipeAndTapLayer(AnimatorController ctrl, AnimationClip emptyClip, string prefix, int trackCount, int maxScroll)
        {
            var layer = AddLayer(ctrl, "MP_PlaylistSwipeAndTap");
            var sm = layer.stateMachine;

            var stIdle = AddState(layer, "Idle", emptyClip, new Vector3(120, 240));
            sm.defaultState = stIdle;

            var holdStates = new AnimatorState[4];
            var swipeStates = new AnimatorState[4];

            for (int r = 0; r < 4; r++)
            {
                holdStates[r] = AddState(layer, $"Hold_Row{r}", emptyClip, new Vector3(360, r * 140));
                swipeStates[r] = AddState(layer, $"Swiping_Row{r}", emptyClip, new Vector3(880, r * 140));

                // Idle -> Hold_Row{r} when finger touches Row r
                AddTransition(stIdle, holdStates[r], 0f, ($"{prefix}Touch_Row{r}", AnimatorConditionMode.Greater, 0.5f));

                // Swiping_Row{r} -> Idle when ALL 4 rows released (NO accidental track play after swiping!)
                var endSwipe = swipeStates[r].AddTransition(stIdle);
                endSwipe.hasExitTime = false;
                endSwipe.duration = 0f;
                for (int k = 0; k < 4; k++)
                {
                    endSwipe.AddCondition(AnimatorConditionMode.Less, 0.5f, $"{prefix}Touch_Row{k}");
                }
            }

            // Swipe transitions between adjacent rows when playlist is scrollable (maxScroll >= 1)
            if (maxScroll >= 1)
            {
                float step = 1f / maxScroll;

                // Helper to create a clamped scroll step state (Add +step or clamp to 1 / -step or clamp to 0)
                void WireSwipePair(int fromRow, int toRow, bool scrollDownList)
                {
                    string dirName = scrollDownList ? "SwipeUp" : "SwipeDown";
                    var stStep = AddState(layer, $"{dirName}_R{fromRow}_to_R{toRow}", emptyClip, new Vector3(620, (fromRow * 4 + toRow) * 42));
                    var drv = stStep.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
                    drv.localOnly = false;
                    drv.parameters.Add(AddParamDriver(prefix + "ScrollPos", scrollDownList ? step : -step));

                    var stClamp = AddState(layer, $"{dirName}_Clamp_R{fromRow}_to_R{toRow}", emptyClip, new Vector3(620, (fromRow * 4 + toRow) * 42 + 24));
                    var drvClamp = stClamp.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
                    drvClamp.localOnly = false;
                    drvClamp.parameters.Add(SetParam(prefix + "ScrollPos", scrollDownList ? 1f : 0f));

                    // Wire from BOTH Hold_Row{fromRow} and Swiping_Row{fromRow} for seamless multi-row finger swipe!
                    AnimatorState[] sources = { holdStates[fromRow], swipeStates[fromRow] };
                    foreach (var src in sources)
                    {
                        if (scrollDownList)
                        {
                            AddTransition(src, stStep, 0f,
                                ($"{prefix}Touch_Row{toRow}", AnimatorConditionMode.Greater, 0.5f),
                                (prefix + "ScrollPos", AnimatorConditionMode.Less, 1f - step * 0.5f));
                            AddTransition(src, stClamp, 0f,
                                ($"{prefix}Touch_Row{toRow}", AnimatorConditionMode.Greater, 0.5f),
                                (prefix + "ScrollPos", AnimatorConditionMode.Greater, 1f - step * 0.501f));
                        }
                        else
                        {
                            AddTransition(src, stStep, 0f,
                                ($"{prefix}Touch_Row{toRow}", AnimatorConditionMode.Greater, 0.5f),
                                (prefix + "ScrollPos", AnimatorConditionMode.Greater, step * 0.5f));
                            AddTransition(src, stClamp, 0f,
                                ($"{prefix}Touch_Row{toRow}", AnimatorConditionMode.Greater, 0.5f),
                                (prefix + "ScrollPos", AnimatorConditionMode.Less, step * 0.501f));
                        }
                    }

                    // Immediately continue into Swiping_Row{toRow}
                    var t1 = stStep.AddTransition(swipeStates[toRow]);
                    t1.hasExitTime = true;
                    t1.exitTime = 1f;
                    t1.duration = 0f;
                    var t2 = stClamp.AddTransition(swipeStates[toRow]);
                    t2.hasExitTime = true;
                    t2.exitTime = 1f;
                    t2.duration = 0f;
                }

                // Finger sliding UP (Row3->Row2, Row2->Row1, Row1->Row0) => scroll list DOWN (+step)
                WireSwipePair(3, 2, scrollDownList: true);
                WireSwipePair(2, 1, scrollDownList: true);
                WireSwipePair(1, 0, scrollDownList: true);

                // Finger sliding DOWN (Row0->Row1, Row1->Row2, Row2->Row3) => scroll list UP (-step)
                WireSwipePair(0, 1, scrollDownList: false);
                WireSwipePair(1, 2, scrollDownList: false);
                WireSwipePair(2, 3, scrollDownList: false);
            }

            // Shared Play_T{i} states for clean tap-to-play on release!
            if (maxScroll <= 28)
            {
                var playStates = new AnimatorState[trackCount];
                for (int t = 0; t < trackCount; t++)
                {
                    playStates[t] = AddState(layer, $"Play_T{t:00}", emptyClip, new Vector3(1140, t * 52));
                    var drv = playStates[t].AddStateMachineBehaviour<VRCAvatarParameterDriver>();
                    drv.localOnly = false;
                    drv.parameters.Add(SetParam(prefix + "TrackIndex", t));
                    drv.parameters.Add(SetParam(prefix + "IsPlaying", 1f));

                    var back = playStates[t].AddTransition(stIdle);
                    back.hasExitTime = true;
                    back.exitTime = 1f;
                    back.duration = 0f;
                }

                for (int r = 0; r < 4; r++)
                {
                    if (maxScroll == 0)
                    {
                        if (r < trackCount)
                        {
                            var tapT = holdStates[r].AddTransition(playStates[r]);
                            tapT.hasExitTime = false;
                            tapT.duration = 0f;
                            for (int k = 0; k < 4; k++)
                                tapT.AddCondition(AnimatorConditionMode.Less, 0.5f, $"{prefix}Touch_Row{k}");
                        }
                        else
                        {
                            var cancelT = holdStates[r].AddTransition(stIdle);
                            cancelT.hasExitTime = false;
                            cancelT.duration = 0f;
                            for (int k = 0; k < 4; k++)
                                cancelT.AddCondition(AnimatorConditionMode.Less, 0.5f, $"{prefix}Touch_Row{k}");
                        }
                    }
                    else
                    {
                        for (int s = 0; s <= maxScroll; s++)
                        {
                            int targetTrack = s + r;
                            if (targetTrack >= trackCount) continue;

                            var tapT = holdStates[r].AddTransition(playStates[targetTrack]);
                            tapT.hasExitTime = false;
                            tapT.duration = 0f;
                            for (int k = 0; k < 4; k++)
                                tapT.AddCondition(AnimatorConditionMode.Less, 0.5f, $"{prefix}Touch_Row{k}");

                            if (s > 0)
                            {
                                float minBound = (s - 0.5f) / maxScroll;
                                tapT.AddCondition(AnimatorConditionMode.Greater, minBound, prefix + "ScrollPos");
                            }
                            if (s < maxScroll)
                            {
                                float maxBound = (s + 0.5f) / maxScroll;
                                tapT.AddCondition(AnimatorConditionMode.Less, maxBound, prefix + "ScrollPos");
                            }
                        }
                    }
                }
            }
            else
            {
                // Scalable fallback for very large playlists (>32 songs): Copy(ScrollPos -> TrackIndex) + Add(r)
                for (int r = 0; r < 4; r++)
                {
                    var stTap = AddState(layer, $"Tap_Row{r}", emptyClip, new Vector3(1140, r * 90));
                    var drv = stTap.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
                    drv.localOnly = false;
                    drv.parameters.Add(new VRC_AvatarParameterDriver.Parameter
                    {
                        type = VRC_AvatarParameterDriver.ChangeType.Copy,
                        source = prefix + "ScrollPos",
                        name = prefix + "TrackIndex",
                        convertRange = true,
                        sourceMin = 0f,
                        sourceMax = 1f,
                        destMin = 0f,
                        destMax = maxScroll
                    });
                    if (r > 0) drv.parameters.Add(AddParamDriver(prefix + "TrackIndex", r));
                    drv.parameters.Add(SetParam(prefix + "IsPlaying", 1f));

                    var tapT = holdStates[r].AddTransition(stTap);
                    tapT.hasExitTime = false;
                    tapT.duration = 0f;
                    for (int k = 0; k < 4; k++)
                        tapT.AddCondition(AnimatorConditionMode.Less, 0.5f, $"{prefix}Touch_Row{k}");

                    var back = stTap.AddTransition(stIdle);
                    back.hasExitTime = true;
                    back.exitTime = 1f;
                    back.duration = 0f;
                }
            }
        }

        /// <summary>
        /// Continuous 1:1 finger drag along the vertical scrollbar rail using Proximity + Box gate!
        /// While touching the scrollbar rail, copies ScrollProx (0=top .. 1=bottom) into ScrollPos.
        /// Pulling the finger away latches ScrollPos cleanly at the dragged position.
        /// </summary>
        private static void BuildScrollRailDragLayer(AnimatorController ctrl, AnimationClip emptyClip, string prefix, int maxScroll)
        {
            var layer = AddLayer(ctrl, "MP_ScrollRailDrag");
            var sm = layer.stateMachine;

            var stIdle = AddState(layer, "Idle", emptyClip, new Vector3(200, 120));
            sm.defaultState = stIdle;

            if (maxScroll < 1) return;

            var stDragA = AddState(layer, "Dragging_A", emptyClip, new Vector3(480, 60));
            var stDragB = AddState(layer, "Dragging_B", emptyClip, new Vector3(480, 180));

            void AttachCopyDriver(AnimatorState st)
            {
                var drv = st.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
                drv.localOnly = false;
                drv.parameters.Add(new VRC_AvatarParameterDriver.Parameter
                {
                    type = VRC_AvatarParameterDriver.ChangeType.Copy,
                    source = prefix + "ScrollProx",
                    name = prefix + "ScrollPos",
                    convertRange = true,
                    sourceMin = 0f,
                    sourceMax = 1f,
                    destMin = 0f,
                    destMax = 1f
                });
            }

            AttachCopyDriver(stDragA);
            AttachCopyDriver(stDragB);

            AddTransition(stIdle, stDragA, 0f, ($"{prefix}Touch_ScrollRail", AnimatorConditionMode.Greater, 0.5f));
            AddTransition(stDragA, stIdle, 0f, ($"{prefix}Touch_ScrollRail", AnimatorConditionMode.Less, 0.5f));
            AddTransition(stDragB, stIdle, 0f, ($"{prefix}Touch_ScrollRail", AnimatorConditionMode.Less, 0.5f));

            // Fast polling loop (~50Hz) while finger remains on scrollbar rail
            var ab = stDragA.AddTransition(stDragB);
            ab.hasExitTime = true;
            ab.exitTime = 0.02f;
            ab.duration = 0f;
            ab.hasFixedDuration = true;
            ab.AddCondition(AnimatorConditionMode.Greater, 0.5f, $"{prefix}Touch_ScrollRail");

            var ba = stDragB.AddTransition(stDragA);
            ba.hasExitTime = true;
            ba.exitTime = 0.02f;
            ba.duration = 0f;
            ba.hasFixedDuration = true;
            ba.AddCondition(AnimatorConditionMode.Greater, 0.5f, $"{prefix}Touch_ScrollRail");
        }

        private static void BuildTrackPlaybackLayer(
            AnimatorController ctrl,
            AvatarMusicPlayer player,
            BakedTrackAtlases atlases,
            string animDir,
            string prefix)
        {
            var layer = AddLayer(ctrl, "MP_TrackPlayback");
            var sm = layer.stateMachine;

            int trackCount = Mathf.Max(1, player.tracks.Count);
            const string panelQuadPath = "PanelPivot/PanelScale/PanelVisuals/PanelQuad";
            const string lyricsQuadPath = "PanelPivot/PanelScale/PanelVisuals/LyricsQuad";
            const string playlistQuadPath = "PanelPivot/PanelScale/PanelVisuals/PlaylistQuad";

            var clipIdle = CreateClip(animDir + "/Playback_Standby.anim");
            for (int t = 0; t < trackCount; t++)
            {
                SetActiveCurve(clipIdle, $"PanelPivot/AudioSources/Track_{t:00}", false);
            }
            SetMatFloatCurve(clipIdle, panelQuadPath, "_Progress", 0f);
            SetMatFloatCurve(clipIdle, lyricsQuadPath, "_LyricIndex", 0f);

            var stStandby = AddState(layer, "Standby", clipIdle, new Vector3(140, 120));
            sm.defaultState = stStandby;

            var trackStates = new AnimatorState[trackCount];
            var autoNextStates = new AnimatorState[trackCount];

            for (int i = 0; i < trackCount; i++)
            {
                var track = i < player.tracks.Count ? player.tracks[i] : null;
                float duration = track != null ? track.Duration : 15f;
                var lines = (atlases.parsedLyricsPerTrack != null && i < atlases.parsedLyricsPerTrack.Count)
                    ? atlases.parsedLyricsPerTrack[i]
                    : new List<LrcLine>();

                var clip = CreateClip($"{animDir}/Track_{i:00}_Play.anim");

                for (int t = 0; t < trackCount; t++)
                {
                    SetActiveCurve(clip, $"PanelPivot/AudioSources/Track_{t:00}", t == i, duration);
                }

                var progCurve = AnimationCurve.Linear(0f, 0f, duration, 1f);
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(panelQuadPath, typeof(MeshRenderer), "material._Progress"), progCurve);

                var lyricCurve = BuildSmoothLyricCurve(lines, duration);
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(lyricsQuadPath, typeof(MeshRenderer), "material._LyricIndex"), lyricCurve);
                EditorUtility.SetDirty(clip);

                var stTrack = AddState(layer, $"Track_{i:00}", clip, new Vector3(460, i * 110));
                stTrack.speed = 1f;
                stTrack.speedParameterActive = true;
                stTrack.speedParameter = prefix + "PlaySpeed";
                trackStates[i] = stTrack;

                AddTransition(stStandby, stTrack, 0f,
                    (prefix + "IsPlaying", AnimatorConditionMode.If, 0f),
                    (prefix + "TrackIndex", AnimatorConditionMode.Equals, i));

                var stEnd = AddState(layer, $"Track_{i:00}_End", clipIdle, new Vector3(780, i * 110));
                autoNextStates[i] = stEnd;

                int nextIdx = (i + 1) % trackCount;
                var drvNext = stEnd.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
                drvNext.localOnly = false;
                drvNext.parameters.Add(SetParam(prefix + "TrackIndex", nextIdx));

                var finSeq = stTrack.AddTransition(stEnd);
                finSeq.hasExitTime = true;
                finSeq.exitTime = 1.0f;
                finSeq.duration = 0f;
                finSeq.AddCondition(AnimatorConditionMode.IfNot, 0f, prefix + "LoopMode");

                var stLoopRestart = AddState(layer, $"Track_{i:00}_Loop", clipIdle, new Vector3(780, i * 110 + 48));
                var finLoop = stTrack.AddTransition(stLoopRestart);
                finLoop.hasExitTime = true;
                finLoop.exitTime = 1.0f;
                finLoop.duration = 0f;
                finLoop.AddCondition(AnimatorConditionMode.If, 0f, prefix + "LoopMode");
                var backToSame = stLoopRestart.AddTransition(stTrack);
                backToSame.hasExitTime = true;
                backToSame.exitTime = 0.05f;
                backToSame.duration = 0f;
            }

            for (int i = 0; i < trackCount; i++)
            {
                for (int j = 0; j < trackCount; j++)
                {
                    if (i == j) continue;
                    AddTransition(trackStates[i], trackStates[j], 0f,
                        (prefix + "TrackIndex", AnimatorConditionMode.Equals, j));
                }

                int nextIdx = (i + 1) % trackCount;
                var endToNext = autoNextStates[i].AddTransition(trackStates[nextIdx]);
                endToNext.hasExitTime = true;
                endToNext.exitTime = 0.05f;
                endToNext.duration = 0f;
            }
        }

        private static AnimationCurve BuildSmoothLyricCurve(List<LrcLine> lines, float duration)
        {
            var curve = new AnimationCurve();
            if (lines == null || lines.Count == 0)
            {
                curve.AddKey(new Keyframe(0f, 0f, 0f, 0f));
                curve.AddKey(new Keyframe(duration, 0f, 0f, 0f));
                return curve;
            }

            int maxCount = Mathf.Min(lines.Count, MusicPlayerConstants.MaxLyricsPerTrack);
            // Zero tangents on every keyframe guarantee:
            //  - 100% motionless flat hold between lyric changes (zero cubic spline overshoot/bounce!)
            //  - strictly monotonic smoothstep (3u^2 - 2u^3) glide during each 0.28s scroll transition!
            curve.AddKey(new Keyframe(0f, 0f, 0f, 0f));
            float prevTime = 0f;

            for (int k = 1; k < maxCount; k++)
            {
                float targetTime = Mathf.Clamp(lines[k].time, prevTime + 0.02f, Mathf.Max(prevTime + 0.02f, duration - 0.02f));
                float glideStart = targetTime - 0.28f;
                if (glideStart > prevTime + 0.02f)
                {
                    curve.AddKey(new Keyframe(glideStart, k - 1, 0f, 0f));
                }
                curve.AddKey(new Keyframe(targetTime, k, 0f, 0f));
                prevTime = targetTime;
            }

            if (duration > prevTime + 0.01f)
            {
                curve.AddKey(new Keyframe(duration, maxCount - 1, 0f, 0f));
            }

            for (int i = 0; i < curve.length; i++)
            {
                AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Free);
                AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Free);
                var kf = curve[i];
                kf.inTangent = 0f;
                kf.outTangent = 0f;
                kf.inWeight = 0f;
                kf.outWeight = 0f;
                kf.weightedMode = WeightedMode.None;
                curve.MoveKey(i, kf);
            }
            return curve;
        }

        private static void BuildAudioAndFeedbackLayers(
            AnimatorController ctrl,
            AvatarMusicPlayer player,
            string animDir,
            string prefix,
            int trackCount)
        {
            const string panelQuadPath = "PanelPivot/PanelScale/PanelVisuals/PanelQuad";
            const string lyricsQuadPath = "PanelPivot/PanelScale/PanelVisuals/LyricsQuad";
            const string playlistQuadPath = "PanelPivot/PanelScale/PanelVisuals/PlaylistQuad";

            // Layer 8a: Play/Pause Speed & AudioSource Pitch
            var layerPlay = AddLayer(ctrl, "MP_PlayPauseState");
            var clipPaused = CreateClip(animDir + "/Audio_Paused.anim");
            SetMatFloatCurve(clipPaused, panelQuadPath, "_IsPlaying", 0f);
            SetMatFloatCurve(clipPaused, lyricsQuadPath, "_IsPlaying", 0f);
            SetMatFloatCurve(clipPaused, playlistQuadPath, "_IsPlaying", 0f);
            for (int t = 0; t < trackCount; t++)
            {
                AnimationUtility.SetEditorCurve(clipPaused, EditorCurveBinding.FloatCurve($"PanelPivot/AudioSources/Track_{t:00}", typeof(AudioSource), "m_Pitch"), AnimationCurve.Constant(0f, 0.1f, 0f));
            }
            EditorUtility.SetDirty(clipPaused);

            var clipPlaying = CreateClip(animDir + "/Audio_Playing.anim");
            SetMatFloatCurve(clipPlaying, panelQuadPath, "_IsPlaying", 1f);
            SetMatFloatCurve(clipPlaying, lyricsQuadPath, "_IsPlaying", 1f);
            SetMatFloatCurve(clipPlaying, playlistQuadPath, "_IsPlaying", 1f);
            for (int t = 0; t < trackCount; t++)
            {
                AnimationUtility.SetEditorCurve(clipPlaying, EditorCurveBinding.FloatCurve($"PanelPivot/AudioSources/Track_{t:00}", typeof(AudioSource), "m_Pitch"), AnimationCurve.Constant(0f, 0.1f, 1f));
            }
            EditorUtility.SetDirty(clipPlaying);

            var stPaused = AddState(layerPlay, "Paused", clipPaused, new Vector3(240, 60));
            var drvPause = stPaused.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
            drvPause.localOnly = true;
            drvPause.parameters.Add(SetParam(prefix + "PlaySpeed", 0f));

            var stPlaying = AddState(layerPlay, "Playing", clipPlaying, new Vector3(520, 60));
            var drvPlay = stPlaying.AddStateMachineBehaviour<VRCAvatarParameterDriver>();
            drvPlay.localOnly = true;
            drvPlay.parameters.Add(SetParam(prefix + "PlaySpeed", 1f));

            layerPlay.stateMachine.defaultState = stPaused;
            AddTransition(stPaused, stPlaying, 0.05f, (prefix + "IsPlaying", AnimatorConditionMode.If, 0f));
            AddTransition(stPlaying, stPaused, 0.05f, (prefix + "IsPlaying", AnimatorConditionMode.IfNot, 0f));

            // Layer 8b: Volume 1D BlendTree
            var layerVol = AddLayer(ctrl, "MP_VolumeControl");
            var clipVol0 = CreateClip(animDir + "/Volume_0.anim");
            var clipVol1 = CreateClip(animDir + "/Volume_1.anim");
            SetMatFloatCurve(clipVol0, panelQuadPath, "_Volume", 0f);
            SetMatFloatCurve(clipVol1, panelQuadPath, "_Volume", 1f);
            for (int t = 0; t < trackCount; t++)
            {
                AnimationUtility.SetEditorCurve(clipVol0, EditorCurveBinding.FloatCurve($"PanelPivot/AudioSources/Track_{t:00}", typeof(AudioSource), "m_Volume"), AnimationCurve.Constant(0f, 0.1f, 0f));
                AnimationUtility.SetEditorCurve(clipVol1, EditorCurveBinding.FloatCurve($"PanelPivot/AudioSources/Track_{t:00}", typeof(AudioSource), "m_Volume"), AnimationCurve.Constant(0f, 0.1f, 1f));
            }
            EditorUtility.SetDirty(clipVol0);
            EditorUtility.SetDirty(clipVol1);
            var volTree = new BlendTree { name = "VolumeBlend", blendType = BlendTreeType.Simple1D, blendParameter = prefix + "Volume", useAutomaticThresholds = false };
            AssetDatabase.AddObjectToAsset(volTree, ctrl);
            volTree.AddChild(clipVol0, 0f);
            volTree.AddChild(clipVol1, 1f);
            var stVol = AddState(layerVol, "Volume", volTree, new Vector3(260, 80));
            layerVol.stateMachine.defaultState = stVol;

            // Layer 8c: Direct BlendTree for Touch Highlights (8 Core + 4 Rows + Scrollbar)
            var layerFx = AddLayer(ctrl, "MP_TouchHighlights");
            var directTree = new BlendTree { name = "TouchHighlights", blendType = BlendTreeType.Direct };
            AssetDatabase.AddObjectToAsset(directTree, ctrl);

            var children = new List<ChildMotion>();
            for (int i = 0; i < CoreButtonNames.Length; i++)
            {
                var hiClip = CreateClip($"{animDir}/Hi_Btn{i}.anim");
                SetMatFloatCurve(hiClip, panelQuadPath, $"_Btn{i}", 1f);
                children.Add(new ChildMotion
                {
                    motion = hiClip,
                    directBlendParameter = $"{prefix}Touch_{CoreButtonNames[i]}",
                    timeScale = 1f
                });
            }
            string[] listMatProps = { "_Row0", "_Row1", "_Row2", "_Row3", "_ScrollTouch" };
            for (int i = 0; i < PlaylistTouchNames.Length; i++)
            {
                var hiClip = CreateClip($"{animDir}/Hi_List_{PlaylistTouchNames[i]}.anim");
                SetMatFloatCurve(hiClip, playlistQuadPath, listMatProps[i], 1f);
                children.Add(new ChildMotion
                {
                    motion = hiClip,
                    directBlendParameter = $"{prefix}Touch_{PlaylistTouchNames[i]}",
                    timeScale = 1f
                });
            }
            directTree.children = children.ToArray();
            var stFx = AddState(layerFx, "Highlights", directTree, new Vector3(260, 80));
            layerFx.stateMachine.defaultState = stFx;
        }

        private static VRCExpressionsMenu BuildExpressionsMenus(AvatarMusicPlayer player, string outFolder, string prefix)
        {
            string menuDir = outFolder + "/Menus";
            EnsureDirectory(menuDir);

            var songListRoot = BuildPaginatedSongMenu(player.tracks, menuDir, prefix, 0);

            var mainSub = CreateOrReplaceAsset<VRCExpressionsMenu>(menuDir + "/MusicPlayer_SubMenu.asset");
            mainSub.controls.Clear();

            mainSub.controls.Add(new VRCExpressionsMenu.Control
            {
                name = "打开面板",
                type = VRCExpressionsMenu.Control.ControlType.Toggle,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = prefix + "PanelOpen" },
                value = 1f
            });
            mainSub.controls.Add(new VRCExpressionsMenu.Control
            {
                name = "播放 / 暂停",
                type = VRCExpressionsMenu.Control.ControlType.Toggle,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = prefix + "IsPlaying" },
                value = 1f
            });
            mainSub.controls.Add(new VRCExpressionsMenu.Control
            {
                name = "音乐列表视图",
                type = VRCExpressionsMenu.Control.ControlType.Toggle,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = prefix + "PlaylistOpen" },
                value = 1f
            });
            mainSub.controls.Add(new VRCExpressionsMenu.Control
            {
                name = "选歌列表",
                type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                subMenu = songListRoot
            });
            mainSub.controls.Add(new VRCExpressionsMenu.Control
            {
                name = "音量调节",
                type = VRCExpressionsMenu.Control.ControlType.RadialPuppet,
                subParameters = new[] { new VRCExpressionsMenu.Control.Parameter { name = prefix + "Volume" } }
            });
            mainSub.controls.Add(new VRCExpressionsMenu.Control
            {
                name = "固定在世界",
                type = VRCExpressionsMenu.Control.ControlType.Toggle,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = prefix + "WorldPin" },
                value = 1f
            });
            mainSub.controls.Add(new VRCExpressionsMenu.Control
            {
                name = "锁定他人操作",
                type = VRCExpressionsMenu.Control.ControlType.Toggle,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = prefix + "LockOthers" },
                value = 1f
            });
            mainSub.controls.Add(new VRCExpressionsMenu.Control
            {
                name = "单曲循环",
                type = VRCExpressionsMenu.Control.ControlType.Toggle,
                parameter = new VRCExpressionsMenu.Control.Parameter { name = prefix + "LoopMode" },
                value = 1f
            });
            EditorUtility.SetDirty(mainSub);

            var installerMenu = CreateOrReplaceAsset<VRCExpressionsMenu>(menuDir + "/MusicPlayer_RootMenu.asset");
            installerMenu.controls.Clear();
            installerMenu.controls.Add(new VRCExpressionsMenu.Control
            {
                name = string.IsNullOrWhiteSpace(player.settings.menuName) ? "音乐播放器" : player.settings.menuName,
                type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                subMenu = mainSub
            });
            EditorUtility.SetDirty(installerMenu);

            return installerMenu;
        }

        private static VRCExpressionsMenu BuildPaginatedSongMenu(List<MusicTrackEntry> tracks, string menuDir, string prefix, int startIndex)
        {
            int pageIdx = startIndex / 7;
            var menu = CreateOrReplaceAsset<VRCExpressionsMenu>($"{menuDir}/SongList_Page{pageIdx:00}.asset");
            menu.controls.Clear();

            int total = tracks != null ? tracks.Count : 0;
            if (total == 0)
            {
                menu.controls.Add(new VRCExpressionsMenu.Control
                {
                    name = "(无歌曲)",
                    type = VRCExpressionsMenu.Control.ControlType.Button
                });
                EditorUtility.SetDirty(menu);
                return menu;
            }

            bool hasMore = (total - startIndex) > 8;
            int take = hasMore ? 7 : Mathf.Min(8, total - startIndex);

            for (int i = 0; i < take; i++)
            {
                int idx = startIndex + i;
                var tr = tracks[idx];
                string label = string.IsNullOrWhiteSpace(tr.title) ? $"Track {idx + 1:00}" : tr.title;
                if (label.Length > 18) label = label.Substring(0, 17) + "…";

                menu.controls.Add(new VRCExpressionsMenu.Control
                {
                    name = $"{idx + 1:00}. {label}",
                    type = VRCExpressionsMenu.Control.ControlType.Toggle,
                    parameter = new VRCExpressionsMenu.Control.Parameter { name = prefix + "TrackIndex" },
                    value = idx
                });
            }

            if (hasMore)
            {
                var nextMenu = BuildPaginatedSongMenu(tracks, menuDir, prefix, startIndex + 7);
                menu.controls.Add(new VRCExpressionsMenu.Control
                {
                    name = "下一页 ▶",
                    type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                    subMenu = nextMenu
                });
            }

            EditorUtility.SetDirty(menu);
            return menu;
        }

        private static void ConfigureModularAvatarComponents(
            AvatarMusicPlayer player,
            AnimatorController fxController,
            VRCExpressionsMenu rootMenu,
            string prefix)
        {
            var go = player.gameObject;

            var mergeAnim = GetOrAddComponent<ModularAvatarMergeAnimator>(go);
            mergeAnim.animator = fxController;
            mergeAnim.layerType = VRCAvatarDescriptor.AnimLayerType.FX;
            mergeAnim.pathMode = MergeAnimatorPathMode.Relative;
            mergeAnim.matchAvatarWriteDefaults = true;
            mergeAnim.deleteAttachedAnimator = true;
            mergeAnim.mergeAnimatorMode = MergeAnimatorMode.Append;

            var menuInstaller = GetOrAddComponent<ModularAvatarMenuInstaller>(go);
            menuInstaller.menuToAppend = rootMenu;

            var maParams = GetOrAddComponent<ModularAvatarParameters>(go);
            maParams.parameters.Clear();

            void AddSynced(string name, ParameterSyncType type, float defVal, bool saved, int bitWidth = 8)
            {
                maParams.parameters.Add(new ParameterConfig
                {
                    nameOrPrefix = prefix + name,
                    syncType = type,
                    localOnly = false,
                    defaultValue = defVal,
                    hasExplicitDefaultValue = true,
                    saved = saved,
                    bitWidth = bitWidth
                });
            }

            void AddLocal(string name, ParameterSyncType type, float defVal = 0f)
            {
                maParams.parameters.Add(new ParameterConfig
                {
                    nameOrPrefix = prefix + name,
                    syncType = type,
                    localOnly = true,
                    defaultValue = defVal,
                    hasExplicitDefaultValue = true,
                    saved = false
                });
            }

            AddSynced("PanelOpen", ParameterSyncType.Bool, player.settings.defaultOpenInPlayMode ? 1f : 0f, false);
            AddSynced("WorldPin", ParameterSyncType.Bool, 0f, false);
            AddSynced("IsPlaying", ParameterSyncType.Bool, 0f, false);
            AddSynced("TrackIndex", ParameterSyncType.Int, 0f, false, 8);
            AddSynced("Volume", ParameterSyncType.Float, player.settings.defaultVolume, true, 8);
            AddSynced("LoopMode", ParameterSyncType.Bool, player.settings.defaultLoopSingle ? 1f : 0f, true);
            AddSynced("LockOthers", ParameterSyncType.Bool, player.settings.allowOthersByDefault ? 0f : 1f, true);
            AddSynced("PlaylistOpen", ParameterSyncType.Bool, player.settings.defaultShowPlaylist ? 1f : 0f, false);
            AddSynced("ScrollPos", ParameterSyncType.Float, 0f, false, 8);

            AddLocal("PlaySpeed", ParameterSyncType.Float, 0f);
            AddLocal("ScrollProx", ParameterSyncType.Float, 0f);
            foreach (string btn in CoreButtonNames)
                AddLocal($"Touch_{btn}", ParameterSyncType.Float, 0f);
            foreach (string btn in PlaylistTouchNames)
                AddLocal($"Touch_{btn}", ParameterSyncType.Float, 0f);

            EditorUtility.SetDirty(mergeAnim);
            EditorUtility.SetDirty(menuInstaller);
            EditorUtility.SetDirty(maParams);
        }

        // --- Helper Utilities ---

        private static GameObject CreateChild(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go;
        }

        private static GameObject CreateMeshObject(Transform parent, string name, Mesh mesh, Material mat, Vector3 localPos)
        {
            var go = CreateChild(parent, name);
            go.transform.localPosition = localPos;
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go;
        }

        private static T GetOrAddComponent<T>(GameObject go) where T : Component
        {
            var c = go.GetComponent<T>();
            return c != null ? c : go.AddComponent<T>();
        }

        private static Material CreateOrUpdateMaterial(string shaderName, string assetPath, Action<Material> configure)
        {
            var shader = Shader.Find(shaderName);
            if (shader == null)
            {
                throw new InvalidOperationException($"Shader not found: {shaderName}. Ensure shaders compiled without errors.");
            }

            var mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, assetPath);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }

            configure(mat);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static AnimationClip CreateClip(string path)
        {
            var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (existing != null)
            {
                existing.ClearCurves();
                EditorUtility.SetDirty(existing);
                return existing;
            }
            var clip = new AnimationClip { name = Path.GetFileNameWithoutExtension(path) };
            AssetDatabase.CreateAsset(clip, path);
            EditorUtility.SetDirty(clip);
            return clip;
        }

        private static T CreateOrReplaceAsset<T>(string path) where T : ScriptableObject
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing != null)
            {
                return existing;
            }
            var inst = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(inst, path);
            return inst;
        }

        private static void AddParam(AnimatorController ctrl, string name, AnimatorControllerParameterType type, object defVal)
        {
            var p = new AnimatorControllerParameter { name = name, type = type };
            if (type == AnimatorControllerParameterType.Bool) p.defaultBool = Convert.ToBoolean(defVal);
            else if (type == AnimatorControllerParameterType.Int) p.defaultInt = Convert.ToInt32(defVal);
            else if (type == AnimatorControllerParameterType.Float) p.defaultFloat = Convert.ToSingle(defVal);
            ctrl.AddParameter(p);
        }

        private static AnimatorControllerLayer AddLayer(AnimatorController ctrl, string name)
        {
            var layer = new AnimatorControllerLayer
            {
                name = name,
                defaultWeight = 1f,
                stateMachine = new AnimatorStateMachine
                {
                    name = name,
                    hideFlags = HideFlags.HideInHierarchy
                }
            };
            AssetDatabase.AddObjectToAsset(layer.stateMachine, ctrl);
            ctrl.AddLayer(layer);
            return layer;
        }

        private static AnimatorState AddState(AnimatorControllerLayer layer, string name, Motion motion, Vector3 pos)
        {
            var st = layer.stateMachine.AddState(name, pos);
            st.motion = motion;
            st.writeDefaultValues = true;
            return st;
        }

        private static AnimatorStateTransition AddTransition(
            AnimatorState from,
            AnimatorState to,
            float duration,
            params (string param, AnimatorConditionMode mode, float threshold)[] conditions)
        {
            var t = from.AddTransition(to);
            t.hasExitTime = false;
            t.duration = duration;
            t.hasFixedDuration = true;
            foreach (var c in conditions)
            {
                t.AddCondition(c.mode, c.threshold, c.param);
            }
            return t;
        }

        private static VRC_AvatarParameterDriver.Parameter SetParam(string name, float val)
        {
            return new VRC_AvatarParameterDriver.Parameter
            {
                type = VRC_AvatarParameterDriver.ChangeType.Set,
                name = name,
                value = val
            };
        }

        private static VRC_AvatarParameterDriver.Parameter AddParamDriver(string name, float delta)
        {
            return new VRC_AvatarParameterDriver.Parameter
            {
                type = VRC_AvatarParameterDriver.ChangeType.Add,
                name = name,
                value = delta
            };
        }

        private static void SetActiveCurve(AnimationClip clip, string path, bool active, float dur = 0.1f)
        {
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(GameObject), "m_IsActive"), AnimationCurve.Constant(0f, dur, active ? 1f : 0f));
            EditorUtility.SetDirty(clip);
        }

        private static void SetBoolCurve(AnimationClip clip, string path, Type compType, string prop, bool val, float dur = 0.1f)
        {
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, compType, prop), AnimationCurve.Constant(0f, dur, val ? 1f : 0f));
            EditorUtility.SetDirty(clip);
        }

        private static void SetScaleCurve(AnimationClip clip, string path, Vector3 scale, float dur = 0.1f)
        {
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalScale.x"), AnimationCurve.Constant(0f, dur, scale.x));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalScale.y"), AnimationCurve.Constant(0f, dur, scale.y));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalScale.z"), AnimationCurve.Constant(0f, dur, scale.z));
            EditorUtility.SetDirty(clip);
        }

        private static void SetMatFloatCurve(AnimationClip clip, string path, string prop, float val, float dur = 0.1f)
        {
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(MeshRenderer), "material." + prop), AnimationCurve.Constant(0f, dur, val));
            EditorUtility.SetDirty(clip);
        }

        private static void SetMatColorCurve(AnimationClip clip, string path, string prop, Color c, float dur = 0.1f)
        {
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(MeshRenderer), $"material.{prop}.r"), AnimationCurve.Constant(0f, dur, c.r));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(MeshRenderer), $"material.{prop}.g"), AnimationCurve.Constant(0f, dur, c.g));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(MeshRenderer), $"material.{prop}.b"), AnimationCurve.Constant(0f, dur, c.b));
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(MeshRenderer), $"material.{prop}.a"), AnimationCurve.Constant(0f, dur, c.a));
            EditorUtility.SetDirty(clip);
        }

        public static void EnsureDirectory(string unityPath)
        {
            if (AssetDatabase.IsValidFolder(unityPath)) return;
            string[] parts = unityPath.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(cur, parts[i]);
                }
                cur = next;
            }
        }
    }
}
