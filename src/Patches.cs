using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;

namespace InariChinesePatch
{
    public static class LocalizationPatcher
    {
        // Snapshot of original Korean table entries so user can switch back to 한국어 cleanly at any time
        private static readonly Dictionary<string, Dictionary<long, string>> _originalKoValues = new(StringComparer.Ordinal);
        private static readonly HashSet<int> _currentlyPatchedTables = new();

        public static void PatchStringTable(StringTable table)
        {
            if (table == null || !Plugin.ChineseEnabled) return;

            string code = table.LocaleIdentifier.Code;
            // Only patch the "ko" backing tables (used when ChineseEnabled is true)
            if (!string.Equals(code, "ko", StringComparison.OrdinalIgnoreCase)) return;

            string tableName = table.TableCollectionName;
            if (string.IsNullOrEmpty(tableName)) return;

            int instanceId = table.GetInstanceID();
            if (_currentlyPatchedTables.Contains(instanceId)) return;

            if (!_originalKoValues.TryGetValue(tableName, out var origMap))
            {
                origMap = new Dictionary<long, string>();
                _originalKoValues[tableName] = origMap;
            }

            int patchedCount = 0;
            foreach (var entry in table.Values)
            {
                if (entry == null) continue;
                long keyId = entry.KeyId;
                string keyName = entry.Key;

                if (!origMap.ContainsKey(keyId))
                    origMap[keyId] = entry.Value;

                if (Plugin.Translations.TryGetTranslation(tableName, keyId, keyName, out string zh))
                {
                    if (entry.Value != zh)
                    {
                        entry.Value = zh;
                        entry.FormatCache = null;
                    }
                    patchedCount++;
                }
            }

            _currentlyPatchedTables.Add(instanceId);
            Plugin.Log.LogInfo($"Patched StringTable '{table.name}' ({tableName}): {patchedCount}/{table.Count} entries.");
        }

        public static void RestoreStringTable(StringTable table)
        {
            if (table == null) return;
            int instanceId = table.GetInstanceID();
            if (!_currentlyPatchedTables.Contains(instanceId)) return;

            string tableName = table.TableCollectionName;
            if (!string.IsNullOrEmpty(tableName) && _originalKoValues.TryGetValue(tableName, out var origMap))
            {
                foreach (var entry in table.Values)
                {
                    if (entry == null) continue;
                    if (origMap.TryGetValue(entry.KeyId, out string orig))
                    {
                        entry.Value = orig;
                        entry.FormatCache = null;
                    }
                }
            }

            _currentlyPatchedTables.Remove(instanceId);
            Plugin.Log.LogInfo($"Restored StringTable '{table.name}' ({tableName}) to original Korean.");
        }

        public static void SyncAllLoadedTables()
        {
            try
            {
                var tables = UnityEngine.Resources.FindObjectsOfTypeAll<StringTable>();
                foreach (var st in tables)
                {
                    if (st == null) continue;
                    if (Plugin.ChineseEnabled)
                        PatchStringTable(st);
                    else
                        RestoreStringTable(st);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"SyncAllLoadedTables error: {ex.Message}");
            }
        }

        public static Locale FindLocale(string code)
        {
            var avail = LocalizationSettings.AvailableLocales;
            if (avail == null || avail.Locales == null) return null;
            foreach (var loc in avail.Locales)
            {
                if (loc != null && string.Equals(loc.Identifier.Code, code, StringComparison.OrdinalIgnoreCase))
                    return loc;
            }
            return null;
        }

        public static void TriggerLocaleRefresh(Locale targetLocale)
        {
            if (targetLocale == null) return;
            try
            {
                if (LocalizationSettings.SelectedLocale != targetLocale)
                {
                    LocalizationSettings.SelectedLocale = targetLocale;
                }
                else
                {
                    // Same underlying Unity locale (switching between zh-CN and ko):
                    // Force LocalizationSettings to fire SelectedLocaleChanged so every LocalizedTextUI / AreaNameText / BossProfileText refreshes immediately!
                    var mi = typeof(LocalizationSettings).GetMethod("SendLocaleChangedEvents", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    if (mi != null && LocalizationSettings.Instance != null)
                    {
                        mi.Invoke(LocalizationSettings.Instance, new object[] { targetLocale });
                    }
                    else
                    {
                        var mi2 = typeof(LocalizationSettings).GetMethod("InvokeSelectedLocaleChanged", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                        if (mi2 != null && LocalizationSettings.Instance != null)
                            mi2.Invoke(LocalizationSettings.Instance, new object[] { targetLocale });
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"TriggerLocaleRefresh error: {ex.Message}");
            }
        }
    }

    // ==================== HARMONY PATCHES ====================

    // 1. Intercept StringTable loading & entry reads so tables are ALWAYS translated before any read
    [HarmonyPatch(typeof(LocalizedStringDatabase), "GenerateLocalizedString")]
    internal static class Patch_GenerateLocalizedString
    {
        static void Prefix(StringTable table)
        {
            if (Plugin.ChineseEnabled && table != null)
                LocalizationPatcher.PatchStringTable(table);
        }
    }

    [HarmonyPatch(typeof(DetailedLocalizationTable<StringTableEntry>), nameof(DetailedLocalizationTable<StringTableEntry>.GetEntry), new[] { typeof(string) })]
    internal static class Patch_GetEntryByName
    {
        static void Prefix(DetailedLocalizationTable<StringTableEntry> __instance)
        {
            if (Plugin.ChineseEnabled && __instance is StringTable st)
                LocalizationPatcher.PatchStringTable(st);
        }
    }

    [HarmonyPatch(typeof(DetailedLocalizationTable<StringTableEntry>), nameof(DetailedLocalizationTable<StringTableEntry>.GetEntry), new[] { typeof(long) })]
    internal static class Patch_GetEntryById
    {
        static void Prefix(DetailedLocalizationTable<StringTableEntry> __instance)
        {
            if (Plugin.ChineseEnabled && __instance is StringTable st)
                LocalizationPatcher.PatchStringTable(st);
        }
    }

    [HarmonyPatch(typeof(LocalizedDatabase<StringTable, StringTableEntry>), nameof(LocalizedDatabase<StringTable, StringTableEntry>.GetTable))]
    internal static class Patch_GetStringTable
    {
        static void Postfix(StringTable __result)
        {
            if (Plugin.ChineseEnabled && __result != null)
                LocalizationPatcher.PatchStringTable(__result);
        }
    }

    // 2. Fallback protection for LoadingReportLookProfile.ResolveLabel
    [HarmonyPatch(typeof(LoadingReportLookProfile), nameof(LoadingReportLookProfile.ResolveLabel))]
    internal static class Patch_LoadingReportResolveLabel
    {
        static void Postfix(string key, ref string __result)
        {
            if (!Plugin.ChineseEnabled) return;
            if (__result == "발신") __result = "发报";
            else if (__result == "잔존 병력") __result = "残余兵力";
            else if (__result == "없음") __result = "无";
            else if (!string.IsNullOrEmpty(key) && Plugin.Translations.TryGetTranslation("ReportTable", 0, key, out string zh))
                __result = zh;
        }
    }

    // 2b. Fix LoadingReportView body wrapping for Simplified Chinese (no spaces between words).
    // Original NewText sets enableWordWrapping=false and WrapKeepAll only replaces ASCII spaces with '\n'
    // to emulate Korean word-break: keep-all while preserving 1:1 char indices with LoadingReportMorse.Encode.
    // Enabling TMP Normal wrapping on Entry.Body wraps CJK cleanly inside maxW with zero extra '\n' characters,
    // keeping Morse decoding, <waitfor> indices, Caret, LiveLines, and BuildParagraphEnds 100% aligned.
    [HarmonyPatch(typeof(LoadingReportView), "WrapKeepAll")]
    internal static class Patch_LoadingReportView_WrapKeepAll
    {
        static bool Prefix(TextMeshProUGUI t, string body, float maxW, ref string __result)
        {
            if (t == null) return true;

            if (!Plugin.ChineseEnabled)
            {
                t.textWrappingMode = TextWrappingModes.NoWrap;
                return true;
            }

            PixelFontManager.EnsureChineseLineBreakingRules();
            t.textWrappingMode = TextWrappingModes.Normal;
            __result = body ?? string.Empty;
            return false;
        }
    }

    // 3. Startup & Language Setting integration (frame-0 Chinese locale selection)
    [HarmonyPatch(typeof(LocalizationSettings), "SelectLocaleUsingStartupSelectors")]
    internal static class Patch_LocalizationSettings_StartupLocale
    {
        static void Postfix(ref Locale __result)
        {
            if (!Plugin.ChineseEnabled) return;
            var ko = LocalizationPatcher.FindLocale("ko");
            if (ko != null)
            {
                __result = ko;
                Plugin.Log.LogInfo("StartupLocaleSelector overridden -> ko (backing 简体中文).");
            }
        }
    }

    [HarmonyPatch(typeof(GameSettingManager), "GetSystemLanguageCode")]
    internal static class Patch_GameSettingManager_GetSystemLanguageCode
    {
        static bool Prefix(ref string __result)
        {
            if (Plugin.ChineseEnabled)
            {
                __result = "ko";
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(GameSettingManager), nameof(GameSettingManager.SetLanguage))]
    internal static class Patch_GameSettingManager_SetLanguage
    {
        static void Prefix(ref string languageCode)
        {
            // When Chinese patch is enabled, keep underlying Unity locale on "ko" for optimal CJK metrics/timing/wrapping!
            if (Plugin.ChineseEnabled)
            {
                languageCode = "ko";
            }
        }

        static void Postfix()
        {
            LocalizationPatcher.SyncAllLoadedTables();
            PixelFontManager.RefreshAllSceneTexts(Plugin.ChineseEnabled);
        }
    }

    // 4. MainMenuUI Language Button: smooth 3-way cycle (简体中文 <-> English <-> 한국어)
    [HarmonyPatch(typeof(MainMenuUI), "ChangeLanguage")]
    internal static class Patch_MainMenuUI_ChangeLanguage
    {
        // Order: 0 = zh-CN, 1 = en, 2 = ko
        private static int GetCurrentModeIndex()
        {
            if (Plugin.ChineseEnabled) return 0;
            string code = LocalizationSettings.SelectedLocale?.Identifier.Code ?? "en";
            return string.Equals(code, "ko", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
        }

        static bool Prefix(int step)
        {
            try
            {
                int cur = GetCurrentModeIndex();
                int next = ((cur + (step >= 0 ? 1 : -1)) % 3 + 3) % 3;

                if (next == 0)
                {
                    // -> 简体中文
                    Plugin.SetChineseEnabled(true);
                    LocalizationPatcher.SyncAllLoadedTables();
                    var ko = LocalizationPatcher.FindLocale("ko");
                    LocalizationPatcher.TriggerLocaleRefresh(ko);
                    SaveLanguageCode("ko");
                    PixelFontManager.RefreshAllSceneTexts(true);
                    Plugin.Log.LogInfo("Language switched to: 简体中文 (zh-CN)");
                }
                else if (next == 1)
                {
                    // -> English
                    Plugin.SetChineseEnabled(false);
                    LocalizationPatcher.SyncAllLoadedTables();
                    var en = LocalizationPatcher.FindLocale("en");
                    LocalizationPatcher.TriggerLocaleRefresh(en);
                    SaveLanguageCode("en");
                    PixelFontManager.RefreshAllSceneTexts(false);
                    Plugin.Log.LogInfo("Language switched to: English (en)");
                }
                else
                {
                    // -> 한국어
                    Plugin.SetChineseEnabled(false);
                    LocalizationPatcher.SyncAllLoadedTables();
                    var ko = LocalizationPatcher.FindLocale("ko");
                    LocalizationPatcher.TriggerLocaleRefresh(ko);
                    SaveLanguageCode("ko");
                    PixelFontManager.RefreshAllSceneTexts(false);
                    Plugin.Log.LogInfo("Language switched to: 한국어 (ko)");
                }

                return false; // handled completely
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"ChangeLanguage hook error: {ex}");
                return true; // fall back to original on unexpected error
            }
        }

        private static void SaveLanguageCode(string code)
        {
            try
            {
                var gm = GameManager.Instance;
                if (gm != null && gm.GameSettingManager != null && gm.GameSettingManager.GameSettingData != null)
                {
                    gm.GameSettingManager.GameSettingData.LanguageCode = code;
                }
            }
            catch { }
        }
    }

    // 5. Font hooks: intercept LocalizedUtil font helpers & TextStylePreset & TMP_Text!
    [HarmonyPatch(typeof(LocalizedUtil), nameof(LocalizedUtil.GetFont))]
    internal static class Patch_LocalizedUtil_GetFont
    {
        static bool Prefix(ref TMP_FontAsset __result)
        {
            if (!Plugin.ChineseEnabled) return true;
            var pf = PixelFontManager.EnsurePixelFont();
            if (pf != null)
            {
                __result = pf;
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(LocalizedUtil), nameof(LocalizedUtil.GetDialogueFont))]
    internal static class Patch_LocalizedUtil_GetDialogueFont
    {
        static bool Prefix(ref TMP_FontAsset __result)
        {
            if (!Plugin.ChineseEnabled) return true;
            var pf = PixelFontManager.EnsurePixelFont();
            if (pf != null)
            {
                __result = pf;
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(TextStylePreset), nameof(TextStylePreset.ResolveFont))]
    internal static class Patch_TextStylePreset_ResolveFont
    {
        static void Postfix(ref TMP_FontAsset __result)
        {
            if (!Plugin.ChineseEnabled) return;
            var pf = PixelFontManager.EnsurePixelFont();
            if (pf != null)
            {
                if (__result != null && __result != pf)
                    PixelFontManager.RegisterGameFontFallback(__result);
                __result = pf;
            }
        }
    }

    [HarmonyPatch(typeof(LocalizedData), nameof(LocalizedData.LocalizedAsset), MethodType.Getter)]
    internal static class Patch_LocalizedData_LocalizedAsset
    {
        static void Postfix(ref UnityEngine.Object __result)
        {
            if (!Plugin.ChineseEnabled) return;
            if (__result is TMP_FontAsset orig)
            {
                var pf = PixelFontManager.EnsurePixelFont();
                if (pf != null)
                {
                    PixelFontManager.RegisterGameFontFallback(orig);
                    __result = pf;
                }
            }
        }
    }

    [HarmonyPatch(typeof(TMP_Text), nameof(TMP_Text.font), MethodType.Setter)]
    internal static class Patch_TMP_Text_SetFont
    {
        static void Prefix(TMP_Text __instance, ref TMP_FontAsset value, out Material __state)
        {
            __state = null;
            if (!Plugin.ChineseEnabled || PixelFontManager.IsInsideSwap || value == null) return;
            var pf = PixelFontManager.EnsurePixelFont();
            if (pf == null || value == pf) return;

            __state = __instance != null ? __instance.fontSharedMaterial : null;
            PixelFontManager.RegisterGameFontFallback(value);
            value = pf;
        }

        static void Postfix(TMP_Text __instance, Material __state)
        {
            if (!Plugin.ChineseEnabled || PixelFontManager.IsInsideSwap || __instance == null || __state == null) return;
            var pf = PixelFontManager.PixelFont;
            if (pf == null || __instance.font != pf) return;

            var adapted = PixelFontManager.GetAdaptedMaterial(__state);
            if (adapted != null && __instance.fontSharedMaterial != adapted)
                __instance.fontSharedMaterial = adapted;
        }
    }

    [HarmonyPatch(typeof(TMP_Text), nameof(TMP_Text.fontSharedMaterial), MethodType.Setter)]
    internal static class Patch_TMP_Text_SetFontSharedMaterial
    {
        static void Prefix(TMP_Text __instance, ref Material value)
        {
            if (!Plugin.ChineseEnabled || PixelFontManager.IsInsideSwap || __instance == null || value == null) return;
            var pf = PixelFontManager.PixelFont;
            if (pf == null || __instance.font != pf) return;

            // Never allow a foreign-atlas material (e.g. cached NotoSerif material on a pooled DialogueTextBubble) to be bound to PixelFont!
            if (!PixelFontManager.IsPixelAtlasMaterial(value))
            {
                value = PixelFontManager.GetAdaptedMaterial(value);
            }
        }
    }

    [HarmonyPatch(typeof(TextMeshProUGUI), "OnEnable")]
    internal static class Patch_TextMeshProUGUI_OnEnable
    {
        static void Postfix(TextMeshProUGUI __instance)
        {
            if (Plugin.ChineseEnabled && __instance != null)
                PixelFontManager.ApplyToText(__instance);
        }
    }

    [HarmonyPatch(typeof(TextMeshPro), "OnEnable")]
    internal static class Patch_TextMeshPro_OnEnable
    {
        static void Postfix(TextMeshPro __instance)
        {
            if (Plugin.ChineseEnabled && __instance != null)
                PixelFontManager.ApplyToText(__instance);
        }
    }
}
