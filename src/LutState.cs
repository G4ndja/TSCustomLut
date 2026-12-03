namespace TSCustomLut
{
    internal enum TonemapperMode
    {
        Vanilla = 0,
        AgXBase = 1,
        AgXPunchy = 2,
        ACESFilmic = 3
    }

    internal sealed class LutState
    {
        public bool Enabled = true;
        public bool OverrideVanillaGrading = true;
        public TonemapperMode Tonemapper = TonemapperMode.AgXBase;

        public string SelectedLutName = "None";
        public float LutIntensity = 1.0f;

        public float Exposure = 0.0f;
        public float Temperature = 0.0f;
        public float Tint = 0.0f;
        public float Contrast = 1.0f;
        public float Saturation = 1.0f;
        public float Gamma = 1.0f;

        public bool AutoExposureEnabled = false;
        public float AutoExposureSpeed = 2.0f;
        public float AutoExposureMinEv = -1.2f;
        public float AutoExposureMaxEv = 1.5f;

        public bool LocalExposureEnabled = false;
        public float LocalShadowLift = 0.45f;
        public float LocalHighlightCompress = 0.35f;

        public bool SplitScreen = false;
        public float SplitPosition = 0.5f;
        public bool BeforeHold = false;

        public string Language = "EN";

        public void ResetGrading()
        {
            Exposure = 0.0f;
            Temperature = 0.0f;
            Tint = 0.0f;
            Contrast = 1.0f;
            Saturation = 1.0f;
            Gamma = 1.0f;
            LutIntensity = 1.0f;
            AutoExposureSpeed = 2.0f;
            AutoExposureMinEv = -1.2f;
            AutoExposureMaxEv = 1.5f;
            LocalShadowLift = 0.45f;
            LocalHighlightCompress = 0.35f;
        }
    }
}
