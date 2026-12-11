using System.IO;
using System.Text;
using UnityEngine;

namespace MaterialEditorAPI
{
    /// <summary>
    /// Contains methods for exporting the renderer data in various formats
    /// </summary>
    public static partial class Export
    {
        /// <summary>
        /// Exports the mesh of the SkinnedMeshRenderer or MeshRenderer
        /// </summary>
        public static void ExportObj(Renderer rend)
        {
            string filename = Path.Combine(MaterialEditorPluginBase.ExportPath, $"{rend.NameFormatted()}.obj");
            using (StreamWriter sw = new StreamWriter(filename))
            {
                string mesh = MeshToObjString(rend);
                if (!mesh.IsNullOrEmpty())
                {
                    sw.Write(mesh);
                    MaterialEditorPluginBase.Logger.LogInfo($"Exported {filename}");
                    Utilities.OpenFileInExplorer(filename);
                }
            }
        }

        private static string MeshToObjString(Renderer rend)
        {
            Mesh mesh;
            if (rend is MeshRenderer meshRenderer)
                mesh = meshRenderer.GetComponent<MeshFilter>().mesh;
            else if (rend is SkinnedMeshRenderer skinnedMeshRenderer)
            {
                if (MaterialEditorPluginBase.ExportBakedMesh.Value)
                {
                    mesh = new Mesh();
                    skinnedMeshRenderer.BakeMesh(mesh);
                }
                else
                {
                    mesh = skinnedMeshRenderer.sharedMesh;
                }
            }
            else return "";

#if HS1 // upstream #347/#395: only a baked skinned mesh carries the object's scale; meshes are not scaled twice and normals follow the world transform
            bool baked = MaterialEditorPluginBase.ExportBakedMesh.Value && MaterialEditorPluginBase.ExportBakedWorldPosition.Value;
            bool bakedSkinned = MaterialEditorPluginBase.ExportBakedMesh.Value && rend is SkinnedMeshRenderer;
            Matrix4x4 invScale = bakedSkinned ? Matrix4x4.Scale(rend.transform.lossyScale).inverse : Matrix4x4.identity;
            Matrix4x4 invScaleTranspose = invScale.transpose;
#else
            var scale = rend.transform.lossyScale;
            var inverseScale = Matrix4x4.Scale(scale).inverse;
#endif

            StringBuilder sb = new StringBuilder();

            for (int x = 0; x < mesh.subMeshCount; x++)
            {
                Mesh subMesh = mesh.Submesh(x);

                sb.AppendLine($"g {rend.NameFormatted()}_{x}");

#if HS1
                Vector3[] vertices = subMesh.vertices;
                for (var i = 0; i < vertices.Length; i++)
                {
                    Vector3 v = bakedSkinned ? invScale.MultiplyPoint3x4(vertices[i]) : vertices[i];
                    if (baked)
                        v = rend.transform.TransformPoint(v);
                    sb.AppendLine($"v {-v.x} {v.y} {v.z}");
                }
#else
                for (var i = 0; i < subMesh.vertices.Length; i++)
                {
                    Vector3 v = subMesh.vertices[i];
                    if (MaterialEditorPluginBase.ExportBakedMesh.Value && MaterialEditorPluginBase.ExportBakedWorldPosition.Value)
                        v = rend.transform.TransformPoint(inverseScale.MultiplyPoint(v));
                    sb.AppendLine($"v {-v.x} {v.y} {v.z}");
                }
#endif

                for (var i = 0; i < subMesh.uv.Length; i++)
                {
                    Vector3 v = subMesh.uv[i];
                    sb.AppendLine($"vt {v.x} {v.y}");
                }

#if HS1
                Vector3[] normals = subMesh.normals;
                for (var i = 0; i < normals.Length; i++)
                {
                    Vector3 v = bakedSkinned ? invScaleTranspose.MultiplyVector(normals[i]).normalized : normals[i];
                    if (baked)
                        v = rend.transform.TransformDirection(v);
                    sb.AppendLine($"vn {-v.x} {v.y} {v.z}");
                }
#else
                for (var i = 0; i < subMesh.normals.Length; i++)
                {
                    Vector3 v = subMesh.normals[i];
                    sb.AppendLine($"vn {-v.x} {v.y} {v.z}");
                }
#endif

                int[] triangles = subMesh.GetTriangles(x);
                for (int i = 0; i < triangles.Length; i += 3)
                    sb.AppendFormat("f {0}/{0}/{0} {1}/{1}/{1} {2}/{2}/{2}\n", triangles[i] + 1, triangles[i + 2] + 1, triangles[i + 1] + 1);
            }
            return sb.ToString();
        }
    }
}