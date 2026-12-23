using System;
using BepInEx.Bootstrap;
using BepInEx.Configuration;

namespace TSCustomLut
{
    /// <summary>Reads from TSVoxelGI whether it darkens rooms right now. Works without that mod too.</summary>
    internal sealed class GiLink
    {
        private const string PluginGuid = "com.g4ndja.talespire.voxelgi";

        private bool _searched;
        private ConfigEntry<bool> _enabled;
        private ConfigEntry<float> _darkness;

        /// <summary>Call only after all plugins are loaded, so not from Awake.</summary>
        public bool DarkensRooms
        {
            get
            {
                if (!_searched) Search();
                return _enabled != null && _enabled.Value && (_darkness == null || _darkness.Value > 0.05f);
            }
        }

        private void Search()
        {
            _searched = true;
            if (!Chainloader.PluginInfos.TryGetValue(PluginGuid, out var info) || info.Instance == null) return;
            ConfigFile config = info.Instance.Config;
            config.TryGetEntry("GI", "Enabled", out _enabled);
            config.TryGetEntry("GI", "IndoorDarkness", out _darkness);
        }
    }
}
