namespace TSCustomLut
{
    internal enum GradingPath { Inactive, Hdr, Vanilla, Display }

    internal enum TonemapperMode
    {
        Vanilla = 0,
        AgXBase = 1,
        AgXPunchy = 2,
        ACESFilmic = 3
    }

    /// <summary>All settings and what the renderer reports back. The default values are only here.</summary>
    internal sealed class LutState
    {
        public const string NoLut = "None";

        public static readonly LutState Defaults = new LutState();

        // Settings
        public bool Enabled = true;
        public TonemapperMode Tonemapper = TonemapperMode.ACESFilmic;
        public string SelectedLutName = NoLut;
        public float LutIntensity = 1f;

        public float Exposure = 0f;
        public float Contrast = 1f;
        public float Saturation = 1f;
        public float Temperature = 0f;
        public float Tint = 0f;
        public float Gamma = 1f;
        public float Glow = 1f;

        public bool AutoExposureEnabled = true;
        public float AutoExposureBias = 0f;
        public float AutoExposureMinEv = -1.2f;
        public float AutoExposureMaxEv = 0.65f;
        public float AutoExposureSpeedBright = 3f;
        public float AutoExposureSpeedDark = 1.2f;
        public float AutoExposureLowPct = 0.15f;
        public float AutoExposureHighPct = 0.85f;

        public bool LocalExposureEnabled = true;
        public float LocalShadowLift = 0.45f;
        public float LocalHighlightCompress = 0.4f;
        public float LocalDetail = 1f;

        public bool IndoorDarkeningEnabled = true;
        public float IndoorDarkenEv = 0.75f;
        public float IndoorTorchPreserve = 0.75f;

        public bool ShadowTintEnabled = true;
        public float AmbientNeutralizeStrength = 0.75f;
        public float ShadowTintStrength = 0.45f;

        // The window
        public bool Russian;
        public float WindowX = -1f, WindowY = -1f;
        public bool HoldBefore;

        // Reported by the renderer
        public GradingPath Path;
        public bool HistogramAvailable = true;
        public bool LocalGridAvailable = true;
        public bool MeterAvailable = true;
        public float CurrentIndoorFactor;
        public bool ResetHistory;

        /// <summary>TSVoxelGI already keeps daylight out of rooms. Darkening them here as well would do it twice.</summary>
        public bool RoomsDarkenedByGi;

        /// <summary>Resets everything that changes the picture. The window keeps its place and language.</summary>
        public void ResetGrading()
        {
            LutState d = Defaults;
            Enabled = d.Enabled;
            Tonemapper = d.Tonemapper;
            SelectedLutName = d.SelectedLutName;
            LutIntensity = d.LutIntensity;
            Exposure = d.Exposure;
            Contrast = d.Contrast;
            Saturation = d.Saturation;
            Temperature = d.Temperature;
            Tint = d.Tint;
            Gamma = d.Gamma;
            Glow = d.Glow;
            AutoExposureEnabled = d.AutoExposureEnabled;
            AutoExposureBias = d.AutoExposureBias;
            AutoExposureMinEv = d.AutoExposureMinEv;
            AutoExposureMaxEv = d.AutoExposureMaxEv;
            AutoExposureSpeedBright = d.AutoExposureSpeedBright;
            AutoExposureSpeedDark = d.AutoExposureSpeedDark;
            AutoExposureLowPct = d.AutoExposureLowPct;
            AutoExposureHighPct = d.AutoExposureHighPct;
            LocalExposureEnabled = d.LocalExposureEnabled;
            LocalShadowLift = d.LocalShadowLift;
            LocalHighlightCompress = d.LocalHighlightCompress;
            LocalDetail = d.LocalDetail;
            IndoorDarkeningEnabled = d.IndoorDarkeningEnabled;
            IndoorDarkenEv = d.IndoorDarkenEv;
            IndoorTorchPreserve = d.IndoorTorchPreserve;
            ShadowTintEnabled = d.ShadowTintEnabled;
            AmbientNeutralizeStrength = d.AmbientNeutralizeStrength;
            ShadowTintStrength = d.ShadowTintStrength;
            ResetHistory = true;
        }
    }
}
