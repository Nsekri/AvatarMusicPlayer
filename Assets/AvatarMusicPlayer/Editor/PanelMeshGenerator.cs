using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace MusicPlayer.Editor
{
    public static class PanelMeshGenerator
    {
        public struct GeneratedMeshes
        {
            public Mesh panelQuad;
            public Mesh rightPaneQuad;
            public Mesh frameMesh;
        }

        public static GeneratedMeshes EnsureMeshes(string folder)
        {
            string meshDir = folder.TrimEnd('/') + "/Meshes";
            EnsureDirectory(meshDir);

            var result = new GeneratedMeshes
            {
                panelQuad = CreateOrUpdateAsset(BuildQuadMesh(
                    "MusicPlayer_PanelQuad",
                    MusicPlayerConstants.PanelWidth,
                    MusicPlayerConstants.PanelHeight,
                    Vector3.zero), meshDir + "/MusicPlayer_PanelQuad.asset"),

                rightPaneQuad = CreateOrUpdateAsset(BuildRightPaneQuad(
                    "MusicPlayer_RightPaneQuad"), meshDir + "/MusicPlayer_RightPaneQuad.asset"),

                frameMesh = CreateOrUpdateAsset(BuildRoundedFrameMesh(
                    "MusicPlayer_FrameMesh",
                    MusicPlayerConstants.PanelWidth - 0.0020f,
                    MusicPlayerConstants.PanelHeight - 0.0020f,
                    0.0060f,
                    0.0165f,
                    8), meshDir + "/MusicPlayer_FrameMesh.asset")
            };

            return result;
        }

        private static Mesh BuildQuadMesh(string name, float width, float height, Vector3 offset)
        {
            var mesh = new Mesh { name = name };
            float hw = width * 0.5f;
            float hh = height * 0.5f;

            // Front faces -Z (towards viewer looking at avatar's front, or +Z depending on panel rotation).
            // Convention: Panel local +Z faces toward the viewer (front of panel), so UV.x goes left(-X) to right(+X).
            mesh.vertices = new[]
            {
                new Vector3(-hw, -hh, 0f) + offset,
                new Vector3( hw, -hh, 0f) + offset,
                new Vector3( hw,  hh, 0f) + offset,
                new Vector3(-hw,  hh, 0f) + offset
            };
            mesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f)
            };
            // Standard Unity Quad convention: front faces -Z (looking from -Z toward +Z, -X is left, +X is right)
            // Clockwise from -Z viewer: BL(0) -> TL(3) -> TR(2) and BL(0) -> TR(2) -> BR(1)
            mesh.normals = new[]
            {
                Vector3.back,
                Vector3.back,
                Vector3.back,
                Vector3.back
            };
            mesh.triangles = new[] { 0, 3, 2, 0, 2, 1 };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildRightPaneQuad(string name)
        {
            Vector4 rect = MusicPlayerConstants.RightPaneUVRect;
            float xMin = (rect.x - 0.5f) * MusicPlayerConstants.PanelWidth;
            float xMax = (rect.z - 0.5f) * MusicPlayerConstants.PanelWidth;
            float yMin = (rect.y - 0.5f) * MusicPlayerConstants.PanelHeight;
            float yMax = (rect.w - 0.5f) * MusicPlayerConstants.PanelHeight;

            var mesh = new Mesh { name = name };
            mesh.vertices = new[]
            {
                new Vector3(xMin, yMin, 0f),
                new Vector3(xMax, yMin, 0f),
                new Vector3(xMax, yMax, 0f),
                new Vector3(xMin, yMax, 0f)
            };
            mesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f)
            };
            mesh.normals = new[]
            {
                Vector3.back,
                Vector3.back,
                Vector3.back,
                Vector3.back
            };
            mesh.triangles = new[] { 0, 3, 2, 0, 2, 1 };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildRoundedFrameMesh(string name, float width, float height, float depth, float radius, int cornerSegments)
        {
            var perimeter = new List<Vector2>();
            float hw = width * 0.5f - radius;
            float hh = height * 0.5f - radius;

            Vector2[] centers =
            {
                new Vector2( hw,  hh),
                new Vector2(-hw,  hh),
                new Vector2(-hw, -hh),
                new Vector2( hw, -hh)
            };
            float[] startAngles = { 0f, Mathf.PI * 0.5f, Mathf.PI, Mathf.PI * 1.5f };

            for (int c = 0; c < 4; c++)
            {
                for (int s = 0; s <= cornerSegments; s++)
                {
                    float angle = startAngles[c] + (Mathf.PI * 0.5f) * (s / (float)cornerSegments);
                    perimeter.Add(centers[c] + new Vector2(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius));
                }
            }

            int n = perimeter.Count;
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            float zFront = 0.0006f;
            float zBack = zFront + depth;

            // 1. Back plate fan (visible from behind: +Z normal)
            // Perimeter is CCW when viewed from +Z, so looking from +Z (back) toward -Z,
            // Unity left-handed front-face winding is clockwise from viewer -> (center, i, next) points +Z!
            int backCenterIdx = verts.Count;
            verts.Add(new Vector3(0f, 0f, zBack));
            uvs.Add(new Vector2(0.5f, 0.5f));

            int backRingStart = verts.Count;
            for (int i = 0; i < n; i++)
            {
                Vector2 pt = perimeter[i];
                verts.Add(new Vector3(pt.x, pt.y, zBack));
                uvs.Add(new Vector2(pt.x / width + 0.5f, pt.y / height + 0.5f));
            }
            for (int i = 0; i < n; i++)
            {
                int next = (i + 1) % n;
                tris.Add(backCenterIdx);
                tris.Add(backRingStart + i);
                tris.Add(backRingStart + next);
            }

            // 2. Side rim extruded from zFront to zBack with OUTWARD-facing normals!
            // Edge (c - a) is CCW in XY; (b - a) is +Z. In Unity left-handed coords,
            // cross(edge, +Z) points OUTWARD, so triangle (a, c, b) and (b, c, d) face OUTWARD!
            int sideStart = verts.Count;
            for (int i = 0; i < n; i++)
            {
                Vector2 pt = perimeter[i];
                float u = i / (float)n;
                verts.Add(new Vector3(pt.x, pt.y, zFront));
                uvs.Add(new Vector2(u, 1f));
                verts.Add(new Vector3(pt.x, pt.y, zBack));
                uvs.Add(new Vector2(u, 0f));
            }
            for (int i = 0; i < n; i++)
            {
                int next = (i + 1) % n;
                int a = sideStart + i * 2;
                int b = sideStart + i * 2 + 1;
                int c = sideStart + next * 2;
                int d = sideStart + next * 2 + 1;
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(b); tris.Add(c); tris.Add(d);
            }

            var mesh = new Mesh { name = name };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh CreateOrUpdateAsset(Mesh newMesh, string assetPath)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            if (existing != null)
            {
                // Copy mesh data directly through Mesh API so GPU vertex/index buffers update immediately!
                existing.Clear();
                existing.vertices = newMesh.vertices;
                existing.normals = newMesh.normals;
                existing.uv = newMesh.uv;
                existing.triangles = newMesh.triangles;
                existing.RecalculateBounds();
                existing.UploadMeshData(false);
                Object.DestroyImmediate(newMesh);
                EditorUtility.SetDirty(existing);
                return existing;
            }
            AssetDatabase.CreateAsset(newMesh, assetPath);
            return newMesh;
        }

        private static void EnsureDirectory(string unityPath)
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
