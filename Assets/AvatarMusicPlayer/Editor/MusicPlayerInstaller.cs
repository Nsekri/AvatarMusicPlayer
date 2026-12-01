using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace MusicPlayer.Editor
{
    public static class MusicPlayerInstaller
    {
        public const string PrefabPath = "Assets/AvatarMusicPlayer/Prefabs/AvatarMusicPlayer.prefab";

        public static GameObject CreateOrUpdateMasterPrefab(bool installToActiveAvatar = false)
        {
            MusicPlayerBuilder.EnsureDirectory("Assets/AvatarMusicPlayer/Prefabs");

            var tempGo = new GameObject("AvatarMusicPlayer");
            var player = tempGo.AddComponent<AvatarMusicPlayer>();
            player.settings.themePreset = PlayerThemePreset.DarkGlass;
            player.settings.autoThemeFromCover = true;
            player.settings.allowOthersByDefault = true;
            player.settings.defaultOpenInPlayMode = false;
            player.previewTrackIndex = 0;
            player.previewProgress = 0.32f;
            player.previewLyricIndex = 0.0f;
            player.previewPlaylistView = false;
            player.previewScrollOffset = 0f;

            MusicPlayerBuilder.BuildPlayer(player, saveAssets: true);

            var prefab = PrefabUtility.SaveAsPrefabAsset(tempGo, PrefabPath);
            Object.DestroyImmediate(tempGo);
            AssetDatabase.SaveAssets();

            if (installToActiveAvatar)
            {
                InstallPrefabToActiveAvatar(prefab);
            }

            return prefab;
        }

        public static GameObject InstallPrefabToActiveAvatar(GameObject prefab = null)
        {
            if (prefab == null)
            {
                prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
                if (prefab == null)
                {
                    prefab = CreateOrUpdateMasterPrefab(false);
                }
            }

            // Prefer currently selected avatar, else first active VRCAvatarDescriptor in scene
            VRCAvatarDescriptor targetAvatar = null;
            if (Selection.activeGameObject != null)
            {
                targetAvatar = Selection.activeGameObject.GetComponentInParent<VRCAvatarDescriptor>();
            }
            if (targetAvatar == null)
            {
                var all = Object.FindObjectsByType<VRCAvatarDescriptor>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                if (all != null && all.Length > 0)
                {
                    targetAvatar = all[0];
                }
            }

            if (targetAvatar == null)
            {
                Debug.LogWarning("[AvatarMusicPlayer] No active VRCAvatarDescriptor found in scene.");
                return null;
            }

            // Replace existing instance cleanly if already installed
            var existing = targetAvatar.transform.Find("AvatarMusicPlayer");
            if (existing != null)
            {
                Undo.DestroyObjectImmediate(existing.gameObject);
            }

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, targetAvatar.transform);
            instance.name = "AvatarMusicPlayer";
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one;
            Undo.RegisterCreatedObjectUndo(instance, "Install Avatar Music Player (Modular Avatar)");

            Selection.activeGameObject = instance;
            Debug.Log($"[AvatarMusicPlayer] Non-destructively installed onto avatar '{targetAvatar.name}' via Modular Avatar.");
            return instance;
        }
    }
}
