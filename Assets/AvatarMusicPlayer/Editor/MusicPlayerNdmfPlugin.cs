using nadena.dev.ndmf;
using UnityEngine;

[assembly: ExportsPlugin(typeof(MusicPlayer.Editor.MusicPlayerNdmfPlugin))]

namespace MusicPlayer.Editor
{
    /// <summary>
    /// NDMF Generating-phase plugin that runs BEFORE Modular Avatar.
    /// Ensures any dirty AvatarMusicPlayer configuration is rebuilt seamlessly during
    /// Avatar Build or Gesture Manager Play Mode, and cleans up editor-only state.
    /// </summary>
    public class MusicPlayerNdmfPlugin : Plugin<MusicPlayerNdmfPlugin>
    {
        public override string QualifiedName => "avatar.music-player.ndmf";
        public override string DisplayName => "Avatar Music Player";

        protected override void Configure()
        {
            InPhase(BuildPhase.Generating)
                .BeforePlugin("nadena.dev.modular-avatar")
                .Run("Sync Avatar Music Player", ctx =>
                {
                    var players = ctx.AvatarRootObject.GetComponentsInChildren<AvatarMusicPlayer>(true);
                    foreach (var player in players)
                    {
                        if (player == null) continue;
                        if (player.IsDirty)
                        {
                            Debug.Log($"[AvatarMusicPlayer] Auto-rebuilding dirty music player '{player.name}' before Modular Avatar...");
                            MusicPlayerBuilder.BuildPlayer(player, saveAssets: false);
                        }
                        else
                        {
                            // Always ensure initial runtime state starts cleanly on Track 0 (first song),
                            // even if the user clicked a later track for Scene View preview before entering Play Mode.
                            MusicPlayerBuilder.ResetMaterialsToFirstTrack(player);
                        }
                    }
                });

            InPhase(BuildPhase.Optimizing)
                .Run("Strip AvatarMusicPlayer Config", ctx =>
                {
                    var players = ctx.AvatarRootObject.GetComponentsInChildren<AvatarMusicPlayer>(true);
                    foreach (var player in players)
                    {
                        if (player != null)
                        {
                            Object.DestroyImmediate(player);
                        }
                    }
                });
        }
    }
}
