using System.IO;
using System.Reflection;
using BepInEx.Logging;
using UnityEngine;

namespace TSCustomLut
{
    internal static class ShaderBundle
    {
        private const string Resource = "TSCustomLut.Shader";

        /// <summary>The shaders inside the DLL. Null, with an error in the log, when they cannot be loaded.</summary>
        public static AssetBundle Load(ManualLogSource log)
        {
            using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(Resource);
            using var bytes = new MemoryStream();
            stream?.CopyTo(bytes);
            var bundle = bytes.Length > 0 ? AssetBundle.LoadFromMemory(bytes.ToArray()) : null;
            if (bundle == null) log.LogError("The shaders inside the DLL could not be loaded.");
            return bundle;
        }
    }
}
