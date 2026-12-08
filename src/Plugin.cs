using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.SceneManagement;

namespace InariChinesePatch
{
    [BepInPlugin("com.inari.chinesepatch", "INARI Chinese Pixel Font Patch", "1.0.1")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public static ManualLogSource Log { get; private set; }
        public static TranslationStore Translations { get; private set; }

        private static ConfigEntry<bool> _cfgEnabled;
        private static ConfigEntry<int> _cfgSamplingSize;
        private static ConfigEntry<int> _cfgAtlasPadding;
        private static ConfigEntry<float> _cfgSharpness;
        private static ConfigEntry<float> _cfgLineHeightMult;

        public static bool ChineseEnabled => _cfgEnabled != null && _cfgEnabled.Value;

        public static void SetChineseEnabled(bool enabled)
        {
            if (_cfgEnabled != null)
            {
                _cfgEnabled.Value = enabled;
                _cfgEnabled.ConfigFile.Save();
            }
        }

        private void Awake()
        {
            Log = Logger;

            _cfgEnabled = Config.Bind("General", "ChineseEnabled", true, "Enable Simplified Chinese localization and pixel font (can also toggle in Main Menu Language button).");
            _cfgSamplingSize = Config.Bind("Font", "SamplingPointSize", 48, "Dynamic SDF sampling point size (48 = 4x native 12px pixel grid for crisp edges).");
            _cfgAtlasPadding = Config.Bind("Font", "AtlasPadding", 4, "SDF atlas padding in pixels.");
            _cfgSharpness = Config.Bind("Font", "Sharpness", 0.9f, "TMP SDF material _Sharpness (0.85~1.0 gives crisp pixel edges).");
            _cfgLineHeightMult = Config.Bind("Font", "LineHeightMultiplier", 1.28f, "Line height multiplier relative to font point size.");

            string pluginDir = Path.GetDirectoryName(Info.Location);
            string transPath = Path.Combine(pluginDir, "translations.json");
            string fontPath = Path.Combine(pluginDir, "fusion-pixel-12px-proportional-zh_hans.ttf");

            Translations = new TranslationStore();
            if (!Translations.Load(transPath, s => Log.LogInfo(s), s => Log.LogError(s)))
            {
                Log.LogError("Plugin aborted because translations.json could not be loaded.");
                return;
            }

            PixelFontManager.Configure(
                fontPath,
                _cfgSamplingSize.Value,
                _cfgAtlasPadding.Value,
                _cfgSharpness.Value,
                _cfgLineHeightMult.Value
            );

            try
            {
                var harmony = new Harmony("com.inari.chinesepatch");
                harmony.PatchAll();
                Log.LogInfo("Harmony patches installed successfully.");
            }
            catch (Exception ex)
            {
                Log.LogError($"Harmony PatchAll failed: {ex}");
                return;
            }

            SceneManager.sceneLoaded += OnSceneLoaded;
            LocalizationSettings.SelectedLocaleChanged += OnSelectedLocaleChanged;

            Log.LogInfo($"INARI Chinese Pixel Font Patch v1.0.1 initialized! ChineseEnabled={ChineseEnabled}");
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (ChineseEnabled)
            {
                PixelFontManager.EnsurePixelFont();
                PixelFontManager.EnsureChineseLineBreakingRules();
                LocalizationPatcher.SyncAllLoadedTables();
                PixelFontManager.RefreshAllSceneTexts(true);
            }
        }

        private void OnSelectedLocaleChanged(Locale locale)
        {
            if (ChineseEnabled)
            {
                LocalizationPatcher.SyncAllLoadedTables();
                PixelFontManager.RefreshAllSceneTexts(true);
            }
        }
    }
}
