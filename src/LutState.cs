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

    internal sealed class LutState
    {
        public GradingPath Path;
        public bool HistogramAvailable = true;
        public bool LocalGridAvailable = true;
        public bool MeterAvailable = true;
        public bool ResetHistory;
        public bool Enabled = true;
        public TonemapperMode Tonemapper = TonemapperMode.ACESFilmic;

        public string SelectedLutName = "None";
        public float LutIntensity = 1.0f;

        public float Exposure = 0.0f;
        public float Temperature = 0.0f;
        public float Tint = 0.0f;
        public float Contrast = 1.0f;
        public float Saturation = 1.0f;
        public float Gamma = 1.0f;

        public bool AutoExposureEnabled = true;
        public float AutoExposureSpeedBright = 3.0f;
        public float AutoExposureSpeedDark = 1.2f;
        public float AutoExposureLowPct = 0.15f;
        public float AutoExposureHighPct = 0.85f;
        public float AutoExposureBias = 0.0f;
        public float AutoExposureMinEv = -1.2f;
        public float AutoExposureMaxEv = 0.65f;

        public bool LocalExposureEnabled = true;
        public float LocalShadowLift = 0.45f;
        public float LocalHighlightCompress = 0.40f;
        public float LocalDetail = 1.0f;

        public bool IndoorDarkeningEnabled = true;
        public float IndoorDarkenEv = 0.75f;
        public float IndoorTorchPreserve = 0.75f;
        public float CurrentIndoorFactor = 0.0f;

        public bool ShadowTintEnabled = true;
        public float AmbientNeutralizeStrength = 0.75f;
        public float ShadowTintStrength = 0.45f;

        public bool BeforeHold = false;
        public string Language = "EN";
        public float WindowX = -1f;
        public float WindowY = -1f;

        public void ResetGrading()
        {
            Enabled = true;
            Tonemapper = TonemapperMode.ACESFilmic;
            SelectedLutName = "None";
            AutoExposureEnabled = true;
            LocalExposureEnabled = true;
            IndoorDarkeningEnabled = true;
            ShadowTintEnabled = true;
            ResetHistory = true;
            Exposure = 0.0f;
            Temperature = 0.0f;
            Tint = 0.0f;
            Contrast = 1.0f;
            Saturation = 1.0f;
            Gamma = 1.0f;
            LutIntensity = 1.0f;
            AutoExposureSpeedBright = 3.0f;
            AutoExposureSpeedDark = 1.2f;
            AutoExposureLowPct = 0.15f;
            AutoExposureHighPct = 0.85f;
            AutoExposureBias = 0.0f;
            AutoExposureMinEv = -1.2f;
            AutoExposureMaxEv = 0.65f;
            LocalShadowLift = 0.45f;
            LocalHighlightCompress = 0.40f;
            LocalDetail = 1.0f;
            IndoorDarkenEv = 0.75f;
            IndoorTorchPreserve = 0.75f;
            AmbientNeutralizeStrength = 0.75f;
            ShadowTintStrength = 0.45f;
        }
    }
}
