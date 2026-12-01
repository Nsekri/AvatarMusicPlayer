using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace MusicPlayer.Editor
{
    [CustomEditor(typeof(AvatarMusicPlayer))]
    public class AvatarMusicPlayerEditor : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            var player = (AvatarMusicPlayer)target;
            var root = new VisualElement();
            root.style.paddingTop = 4;

            var banner = new VisualElement();
            banner.style.backgroundColor = new Color(0.12f, 0.14f, 0.20f, 1f);
            banner.style.borderTopLeftRadius = banner.style.borderTopRightRadius =
                banner.style.borderBottomLeftRadius = banner.style.borderBottomRightRadius = 8;
            banner.style.paddingLeft = banner.style.paddingRight = 10;
            banner.style.paddingTop = banner.style.paddingBottom = 8;
            banner.style.marginBottom = 8;

            var title = new Label("Avatar Music Player (Modular Avatar)");
            title.style.fontSize = 14;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.color = Color.white;
            banner.Add(title);

            string dirtyStr = player.IsDirty ? "⚠ 有未构建更改（NDMF 构建时会自动同步）" : "✓ 已同步最新构建";
            string scrollInfo = player.MaxScrollOffset > 0 ? $"支持手指上下滑动（可滚 {player.MaxScrollOffset} 格）" : "单屏显示";
            long audioBytes = AudioCompressor.GetTotalBuildBytes(player.tracks);
            var texStats = AtlasTextureBaker.GetGeneratedTextureStats(player);
            string audioSizeStr = audioBytes > 0 ? $" | 音频：{AudioCompressor.FormatBytes(audioBytes)}" : "";
            string texSizeStr = texStats.totalVramBytes > 0 ? $" | 贴图显存：{AudioCompressor.FormatBytes(texStats.totalVramBytes)} ({texStats.lyricsWidth}px)" : "";
            var summary = new Label($"曲目数：{player.tracks.Count} 首（{scrollInfo}）{audioSizeStr}{texSizeStr} | 同步参数：~30 bits\n状态：{dirtyStr}");
            summary.style.fontSize = 11;
            summary.style.color = player.IsDirty ? new Color(1f, 0.80f, 0.35f) : new Color(0.45f, 0.90f, 0.68f);
            summary.style.marginTop = 4;
            summary.style.whiteSpace = WhiteSpace.Normal;
            banner.Add(summary);

            var btnRow = new VisualElement { style = { flexDirection = FlexDirection.Row, marginTop = 8 } };
            var openStudioBtn = new Button(() => MusicPlayerEditorWindow.OpenWithTarget(player)) { text = "打开音乐导入工具" };
            openStudioBtn.style.flexGrow = 1;
            openStudioBtn.style.height = 28;
            openStudioBtn.style.backgroundColor = new Color(0.18f, 0.50f, 0.98f);
            openStudioBtn.style.color = Color.white;

            var rebuildBtn = new Button(() =>
            {
                MusicPlayerBuilder.BuildPlayer(player, saveAssets: true);
                Repaint();
            }) { text = "一键重建" };
            rebuildBtn.style.width = 88;
            rebuildBtn.style.height = 28;
            rebuildBtn.style.marginLeft = 6;
            rebuildBtn.style.backgroundColor = new Color(0.12f, 0.54f, 0.39f);
            rebuildBtn.style.color = Color.white;

            btnRow.Add(openStudioBtn);
            btnRow.Add(rebuildBtn);
            banner.Add(btnRow);

            var prevRow = new VisualElement { style = { flexDirection = FlexDirection.Row, marginTop = 6 } };
            var toggleListBtn = new Button(() =>
            {
                player.previewPlaylistView = !player.previewPlaylistView;
                MusicPlayerBuilder.ApplyPreviewState(player);
                SceneView.RepaintAll();
            }) { text = "切换预览：歌词 ↔ 音乐列表" };
            toggleListBtn.style.flexGrow = 1;
            prevRow.Add(toggleListBtn);
            banner.Add(prevRow);

            root.Add(banner);

            var foldout = new Foldout { text = "高级配置与原始数据", value = false };
            InspectorElement.FillDefaultInspector(foldout, serializedObject, this);
            root.Add(foldout);

            return root;
        }
    }
}
