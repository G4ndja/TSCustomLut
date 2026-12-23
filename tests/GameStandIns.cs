using System;
using UnityEngine;

// The few things of TaleSpire that the renderer and the window use. Tests set them, the game is not needed.
public class AtmosphereApplier { public float _currentExposure = 1f; }

public class AtmosphereManager
{
    public static bool HasInstance = true;
    public static AtmosphereManager Instance = new AtmosphereManager();
    public AtmosphereApplier _applier = new AtmosphereApplier();
}

public static class BoardSessionManager
{
    public struct Id { public Guid Value; }
    public struct Board { public bool IsValid => true; public Id Id; }
    public static Board CurrentBoardInfo;
}

namespace TSCustomLut
{
    internal static class LutPlugin { public const string PluginGuid = "test.lut", PluginName = "TSCustomLut", PluginVersion = "0.0.0"; }

    internal sealed class WindowInputBlocker : IDisposable { public void Sync(bool visible, Rect rect) { } public void Dispose() { } }

    internal sealed class IndoorDetector : IDisposable
    {
        public static float Indoors;
        public static bool Asked;
        public float Update(Camera camera, bool needed) { Asked = needed; return needed ? Indoors : 0f; }
        public void Reset() { }
        public void CancelPendingCycle() { }
        public void Dispose() { }
    }
}
