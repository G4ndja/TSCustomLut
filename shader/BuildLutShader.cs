using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class BuildLutShader
{
    public static void Build()
    {
        const string shaderPath = "Assets/TSCustomLut.shader";
        const string computePath = "Assets/TSCustomLutHistogram.compute";

        var shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
        if (shader == null || ShaderUtil.ShaderHasError(shader))
            throw new InvalidOperationException("TSCustomLut shader could not be compiled.");

        var compute = AssetDatabase.LoadAssetAtPath<ComputeShader>(computePath);
        if (compute == null || !compute.HasKernel("CSClearHistogram") ||
            !compute.HasKernel("CSBuildHistogram") || !compute.HasKernel("CSAdaptHistogram"))
            throw new InvalidOperationException("TSCustomLutHistogram compute shader could not be compiled.");

        var asset = new AssetBundleBuild
        {
            assetBundleName = "tslut.bundle",
            assetNames = new[] { shaderPath, computePath }
        };
        string output = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Build");
        Directory.CreateDirectory(output);
        if (BuildPipeline.BuildAssetBundles(output, new[] { asset }, BuildAssetBundleOptions.ChunkBasedCompression,
                BuildTarget.StandaloneWindows64) == null)
            throw new InvalidOperationException("TSCustomLut shader bundle was not built.");
    }
}
