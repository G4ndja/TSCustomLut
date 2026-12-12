using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

namespace TSCustomLut
{
    // TaleSpire presents through ARGB64 (UNorm). In the built-in pipeline the camera's
    // internal HDR buffer is still available when PPv2 records its first copy.
    internal sealed class HdrPipeline : IDisposable
    {
        private readonly Harmony _patches = new Harmony(LutPlugin.PluginGuid + ".hdr");
        private readonly ManualLogSource _log;
        private static bool _formatMatched;
        internal bool Installed { get; private set; }

        internal HdrPipeline(ManualLogSource log)
        {
            _log = log;
            try
            {
                var build = AccessTools.DeclaredMethod(typeof(PostProcessLayer), "BuildCommandBuffers", Type.EmptyTypes);
                var builtins = AccessTools.DeclaredMethod(typeof(PostProcessLayer), "RenderBuiltins",
                    new[] { typeof(PostProcessRenderContext), typeof(bool), typeof(int), typeof(int) });
                if (build == null || builtins == null || builtins.ReturnType != typeof(int))
                    throw new MissingMethodException("Unexpected PPv2 render methods.");

                _formatMatched = false;
                _patches.Patch(build, transpiler: new HarmonyMethod(typeof(HdrPipeline), nameof(UseHdrIntermediates)));
                if (!_formatMatched) throw new InvalidOperationException("Expected one camera target format read.");
                _patches.Patch(builtins,
                    prefix: new HarmonyMethod(typeof(HdrPipeline), nameof(BeforeBuiltins)),
                    finalizer: new HarmonyMethod(typeof(HdrPipeline), nameof(RestoreBuiltins)));
                Installed = true;
                _log?.LogInfo("Installed camera-scoped PPv2 HDR and grading hooks.");
            }
            catch (Exception ex)
            {
                Dispose();
                _log?.LogWarning($"PPv2 HDR hooks unavailable. Keeping native grading. {ex}");
            }
        }

        private static IEnumerable<CodeInstruction> UseHdrIntermediates(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            var getTarget = AccessTools.PropertyGetter(typeof(Camera), nameof(Camera.targetTexture));
            var getFormat = AccessTools.PropertyGetter(typeof(RenderTexture), nameof(RenderTexture.format));
            int index = -1;
            _formatMatched = false;
            for (int i = 1; i < code.Count; i++)
            {
                if (!code[i - 1].Calls(getTarget) || !code[i].Calls(getFormat)) continue;
                if (index >= 0) return code;
                index = i;
            }
            if (index < 0) return code;

            // Insert before the shared store. The no-target branch jumps straight to that
            // store, retaining Unity's own selection. The local also feeds the initial blit.
            code.Insert(index + 1, new CodeInstruction(OpCodes.Ldarg_0));
            code.Insert(index + 2, new CodeInstruction(OpCodes.Call,
                AccessTools.DeclaredMethod(typeof(HdrPipeline), nameof(ChooseFormat))));
            _formatMatched = true;
            return code;
        }

        private static RenderTextureFormat ChooseFormat(RenderTextureFormat original, PostProcessLayer layer)
        {
            var r = LutRenderer.ActiveInstance;
            return original == RenderTextureFormat.ARGB64 && r != null && r.WantsHdr(layer)
                ? RenderTextureFormat.ARGBHalf : original;
        }

        private struct SavedEffects
        {
            internal BoolParameter Grading;
            internal BoolParameter Exposure;
        }

        // Only touch the blended settings of this camera, after the volume blend. Never
        // edit the game's shared profiles. The finalizer also runs if a renderer throws.
        private static void BeforeBuiltins(PostProcessLayer __instance, PostProcessRenderContext __0,
            bool __1, out SavedEffects __state)
        {
            __state = default;
            var r = LutRenderer.ActiveInstance;
            if (__1 || r == null || !r.CanGrade(__instance, __0)) return;
            bool hdr = r.WantsHdr(__instance) && IsHdr(__0.sourceFormat);
            var grading = __instance.GetSettings<ColorGrading>().enabled;
            var exposure = __instance.GetSettings<AutoExposure>().enabled;
            r.BeginGrade(__0, hdr, grading.value, exposure.value);
            if (hdr && grading.value)
            {
                __state.Grading = grading;
                grading.value = false;
            }
            if (r.OwnsExposure && exposure.value)
            {
                __state.Exposure = exposure;
                exposure.value = false;
            }
        }

        private static void RestoreBuiltins(SavedEffects __state)
        {
            if (__state.Grading != null) __state.Grading.value = true;
            if (__state.Exposure != null) __state.Exposure.value = true;
        }

        internal static bool IsHdr(RenderTextureFormat format) =>
            format == RenderTextureFormat.ARGBHalf || format == RenderTextureFormat.ARGBFloat ||
            format == RenderTextureFormat.DefaultHDR || format == RenderTextureFormat.RGB111110Float;

        public void Dispose()
        {
            Installed = false;
            try { _patches.UnpatchSelf(); }
            catch (Exception ex) { _log?.LogWarning($"Could not remove HDR hooks: {ex.Message}"); }
        }
    }
}
