using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Bakes any skybox material (e.g. the procedural Main-Skybox shader graph) into a
/// static equirectangular image imported as a cubemap, plus a Skybox/Cubemap material.
/// Replaces per-pixel noise evaluation with a single cubemap sample (much cheaper on WebGL).
/// Time-based effects (star twinkle) are frozen at the moment of baking.
/// </summary>
public class SkyboxBaker : EditorWindow
{
    enum FaceSize { _512 = 512, _1024 = 1024, _2048 = 2048 }

    Material source;
    FaceSize faceSize = FaceSize._1024;
    bool hdr;
    bool assignToScene;
    string outputFolder = "Assets/Graphics/Texture/Skybox";

    [MenuItem("Tools/Rendering/Bake Skybox To Cubemap")]
    static void Open()
    {
        var window = GetWindow<SkyboxBaker>("Skybox Baker");
        window.source = RenderSettings.skybox;
        window.minSize = new Vector2(360, 200);
    }

    void OnGUI()
    {
        source = (Material)EditorGUILayout.ObjectField("Source Skybox", source, typeof(Material), false);
        faceSize = (FaceSize)EditorGUILayout.EnumPopup("Face Size", faceSize);
        hdr = EditorGUILayout.Toggle(new GUIContent("HDR (EXR)",
            "Keeps values > 1 (e.g. bright stars for bloom). Larger and poorly compressed on WebGL; prefer LDR PNG."), hdr);
        outputFolder = EditorGUILayout.TextField("Output Folder", outputFolder);
        assignToScene = EditorGUILayout.Toggle(new GUIContent("Assign To Scene",
            "Sets RenderSettings.skybox in the open scene (marks it dirty)."), assignToScene);

        using (new EditorGUI.DisabledScope(source == null))
        {
            if (GUILayout.Button("Bake", GUILayout.Height(28)))
                Bake();
        }
    }

    void Bake()
    {
        int size = (int)faceSize;
        string baseName = source.name + "_Baked";
        Directory.CreateDirectory(outputFolder);

        var readWrite = hdr ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB;
        var rtFormat = hdr ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32;

        var cubeRT = new RenderTexture(size, size, 24, rtFormat, readWrite)
        {
            dimension = UnityEngine.Rendering.TextureDimension.Cube,
            useMipMap = false,
        };
        var equirectRT = new RenderTexture(size * 4, size * 2, 0, rtFormat, readWrite);

        var prevActive = RenderTexture.active;
        var go = new GameObject("SkyboxBakerCamera") { hideFlags = HideFlags.HideAndDontSave };
        try
        {
            var cam = go.AddComponent<Camera>();
            cam.enabled = false;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.cullingMask = 0; // skybox only
            cam.allowHDR = hdr;
            cam.allowMSAA = false;
            go.AddComponent<Skybox>().material = source;

            if (!cam.RenderToCubemap(cubeRT, 63))
            {
                Debug.LogError("[SkyboxBaker] RenderToCubemap failed.");
                return;
            }

            cubeRT.ConvertToEquirect(equirectRT, Camera.MonoOrStereoscopicEye.Mono);

            var tex = new Texture2D(equirectRT.width, equirectRT.height,
                hdr ? TextureFormat.RGBAHalf : TextureFormat.RGB24, false, hdr);
            RenderTexture.active = equirectRT;
            tex.ReadPixels(new Rect(0, 0, equirectRT.width, equirectRT.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prevActive;

            string texPath = $"{outputFolder}/{baseName}.{(hdr ? "exr" : "png")}";
            File.WriteAllBytes(texPath,
                hdr ? tex.EncodeToEXR(Texture2D.EXRFlags.CompressZIP) : tex.EncodeToPNG());
            DestroyImmediate(tex);

            AssetDatabase.ImportAsset(texPath);
            var importer = (TextureImporter)AssetImporter.GetAtPath(texPath);
            importer.textureShape = TextureImporterShape.TextureCube;
            importer.generateCubemap = TextureImporterGenerateCubemap.Cylindrical;
            importer.sRGBTexture = !hdr;
            importer.mipmapEnabled = false; // skybox is always sampled at ~1:1, mips only cost memory
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.maxTextureSize = size;
            importer.textureCompression = TextureImporterCompression.Compressed;
            importer.SaveAndReimport();

            var cubemap = AssetDatabase.LoadAssetAtPath<Cubemap>(texPath);

            string matPath = $"{outputFolder}/{baseName}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Skybox/Cubemap"));
                AssetDatabase.CreateAsset(mat, matPath);
            }
            mat.SetTexture("_Tex", cubemap);
            mat.SetFloat("_Exposure", 1f);
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();

            if (assignToScene)
            {
                RenderSettings.skybox = mat;
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(
                    UnityEngine.SceneManagement.SceneManager.GetActiveScene());
            }

            EditorGUIUtility.PingObject(mat);
            Debug.Log($"[SkyboxBaker] Baked '{source.name}' -> {texPath} and {matPath}");
        }
        finally
        {
            // RenderToCubemap / ConvertToEquirect can leave one of our RTs bound: unbind before releasing.
            DestroyImmediate(go);
            RenderTexture.active = null;
            cubeRT.Release();
            equirectRT.Release();
            DestroyImmediate(cubeRT);
            DestroyImmediate(equirectRT);
            RenderTexture.active = prevActive;
        }
    }
}
