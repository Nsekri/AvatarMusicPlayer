using System.IO;
using System.Text;
using UnityEditor.AssetImporters;
using UnityEngine;

namespace MusicPlayer.Editor
{
    /// <summary>
    /// Allows Unity to natively import .lrc lyric files as TextAsset without renaming to .txt.
    /// </summary>
    [ScriptedImporter(1, "lrc")]
    public class LrcScriptedImporter : ScriptedImporter
    {
        public override void OnImportAsset(AssetImportContext ctx)
        {
            string text = File.ReadAllText(ctx.assetPath, Encoding.UTF8);
            var asset = new TextAsset(text);
            ctx.AddObjectToAsset("main", asset);
            ctx.SetMainObject(asset);
        }
    }
}
