using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class BuildLutShader
{
    public static void Build()
    {
        const string shaderPath = "Assets/TSCustomLut.shader";
        const string histComputePath = "Assets/TSCustomLutHistogram.compute";
        const string bilateralComputePath = "Assets/TSCustomLutBilateral.compute";

        var shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
        if (shader == null || ShaderUtil.ShaderHasError(shader))
            throw new InvalidOperationException("TSCustomLut shader could not be compiled.");

        var histCompute = AssetDatabase.LoadAssetAtPath<ComputeShader>(histComputePath);
        if (histCompute == null || !histCompute.HasKernel("CSClearHistogram") ||
            !histCompute.HasKernel("CSBuildHistogram") || !histCompute.HasKernel("CSAdaptHistogram"))
            throw new InvalidOperationException("TSCustomLutHistogram compute shader could not be compiled.");

        var bilateralCompute = AssetDatabase.LoadAssetAtPath<ComputeShader>(bilateralComputePath);
        if (bilateralCompute == null || !bilateralCompute.HasKernel("CSClearGrid") ||
            !bilateralCompute.HasKernel("CSSplatGrid") || !bilateralCompute.HasKernel("CSBlurX") ||
            !bilateralCompute.HasKernel("CSBlurY") || !bilateralCompute.HasKernel("CSBlurZAndWrite"))
            throw new InvalidOperationException("TSCustomLutBilateral compute shader could not be compiled.");

        var asset = new AssetBundleBuild
        {
            assetBundleName = "tslut.bundle",
            assetNames = new[] { shaderPath, histComputePath, bilateralComputePath }
        };
        string output = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Build");
        Directory.CreateDirectory(output);
        if (BuildPipeline.BuildAssetBundles(output, new[] { asset }, BuildAssetBundleOptions.ChunkBasedCompression,
                BuildTarget.StandaloneWindows64) == null)
            throw new InvalidOperationException("TSCustomLut shader bundle was not built.");
    }
}
