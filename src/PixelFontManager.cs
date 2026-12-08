using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;
using UnityEngine.TextCore.LowLevel;

namespace InariChinesePatch
{
    public static class PixelFontManager
    {
        public static TMP_FontAsset PixelFont { get; private set; }
        public static TMP_FontAsset OsFallbackFont { get; private set; }

        private static bool _initialized;
        private static bool _insideSwap;
        private static string _fontPath;
        private static int _samplingPointSize = 48;
        private static int _atlasPadding = 4;
        private static float _sharpness = 0.9f;
        private static float _lineHeightMult = 1.28f;

        private sealed class OrigFontState
        {
            public TMP_FontAsset Font;
            public Material Material;
        }

        private static readonly ConditionalWeakTable<TMP_Text, OrigFontState> _origStates = new();
        private static readonly Dictionary<int, Material> _clonedMaterials = new();
        private static readonly HashSet<int> _fallbackInjectedFonts = new();
        private static readonly List<TMP_FontAsset> _collectedGameFallbacks = new();

        public static void Configure(string fontPath, int samplingPointSize, int atlasPadding, float sharpness, float lineHeightMult)
        {
            _fontPath = fontPath;
            _samplingPointSize = Mathf.Clamp(samplingPointSize, 24, 72);
            _atlasPadding = Mathf.Clamp(atlasPadding, 2, 8);
            _sharpness = Mathf.Clamp(sharpness, -1f, 1f);
            _lineHeightMult = Mathf.Clamp(lineHeightMult, 1.0f, 1.6f);
        }

        public static TMP_FontAsset EnsurePixelFont()
        {
            if (PixelFont != null) return PixelFont;
            if (_initialized) return null;
            _initialized = true;

            try
            {
                if (string.IsNullOrEmpty(_fontPath) || !File.Exists(_fontPath))
                {
                    Plugin.Log.LogError($"Pixel font file not found: {_fontPath}");
                    return null;
                }

                // Create Dynamic Multi-Atlas SDFAA_HINTED TMP_FontAsset directly from TTF via FreeType.
                // 48px = exact 4x multiple of Fusion Pixel 12px grid -> sharp square pixels at any UI size,
                // while retaining full compatibility with Unity 6 & INARI's custom TMP_SDF shaders!
                var fontAsset = TMP_FontAsset.CreateFontAsset(
                    _fontPath,
                    0,
                    _samplingPointSize,
                    _atlasPadding,
                    GlyphRenderMode.SDFAA_HINTED,
                    2048,
                    2048
                );

                if (fontAsset == null)
                {
                    Plugin.Log.LogWarning("CreateFontAsset(path) returned null, trying UnityEngine.Font fallback...");
                    var unityFont = new Font(_fontPath);
                    fontAsset = TMP_FontAsset.CreateFontAsset(
                        unityFont,
                        _samplingPointSize,
                        _atlasPadding,
                        GlyphRenderMode.SDFAA_HINTED,
                        2048,
                        2048,
                        AtlasPopulationMode.Dynamic,
                        true
                    );
                }

                if (fontAsset == null)
                {
                    Plugin.Log.LogError("Failed to create TMP_FontAsset from pixel font!");
                    return null;
                }

                fontAsset.name = "InariPixelCN SDF";
                fontAsset.atlasPopulationMode = AtlasPopulationMode.Dynamic;
                fontAsset.isMultiAtlasTexturesEnabled = true;

                // Tune FaceInfo lineHeight for clean multi-line Chinese readability (1.28x pointSize)
                var fi = fontAsset.faceInfo;
                Plugin.Log.LogInfo($"Pixel font FaceInfo (raw): pt={fi.pointSize}, lineH={fi.lineHeight}, ascent={fi.ascentLine}, descent={fi.descentLine}, cap={fi.capLine}, scale={fi.scale}");
                if (fi.lineHeight < fi.pointSize * 1.15f)
                {
                    fi.lineHeight = Mathf.Round(fi.pointSize * _lineHeightMult);
                    fontAsset.faceInfo = fi;
                    Plugin.Log.LogInfo($"Adjusted pixel font lineHeight -> {fi.lineHeight}");
                }

                // Prefer full TextMeshPro/Distance Field shader (INARI's custom TMP_SDF with _Sharpness, outline, underlay, shine, glitch)
                UpgradeMaterialShader(fontAsset);

                UnityEngine.Object.DontDestroyOnLoad(fontAsset);
                if (fontAsset.material != null)
                    UnityEngine.Object.DontDestroyOnLoad(fontAsset.material);
                if (fontAsset.atlasTexture != null)
                    UnityEngine.Object.DontDestroyOnLoad(fontAsset.atlasTexture);

                // Warm up ASCII + punctuation + symbols + map U+2212 (Morse minus sign) to pixel U+2013 (en-dash)!
                WarmupAndPatchSpecialGlyphs(fontAsset);

                // Build OS fallback font as ultimate zero-tofu safety net
                TryCreateOsFallback(fontAsset);

                PixelFont = fontAsset;

                // Register in TMP_Settings global fallback list
                InjectIntoGlobalTMPSettings();

                Plugin.Log.LogInfo($"Pixel TMP_FontAsset ready! Shader={fontAsset.material?.shader?.name}, MultiAtlas={fontAsset.isMultiAtlasTexturesEnabled}, Atlas={fontAsset.atlasWidth}x{fontAsset.atlasHeight}");
                return PixelFont;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Exception creating pixel font: {ex}");
                return null;
            }
        }

        private static void UpgradeMaterialShader(TMP_FontAsset fontAsset)
        {
            if (fontAsset == null || fontAsset.material == null) return;

            Shader sdfShader = Shader.Find("TextMeshPro/Distance Field");
            if (sdfShader == null && TMP_Settings.defaultFontAsset != null && TMP_Settings.defaultFontAsset.material != null)
                sdfShader = TMP_Settings.defaultFontAsset.material.shader;

            var mat = fontAsset.material;
            if (sdfShader != null && mat.shader != sdfShader)
            {
                Texture mainTex = mat.GetTexture(ShaderUtilities.ID_MainTex);
                float texW = mat.HasProperty(ShaderUtilities.ID_TextureWidth) ? mat.GetFloat(ShaderUtilities.ID_TextureWidth) : fontAsset.atlasWidth;
                float texH = mat.HasProperty(ShaderUtilities.ID_TextureHeight) ? mat.GetFloat(ShaderUtilities.ID_TextureHeight) : fontAsset.atlasHeight;
                float grad = mat.HasProperty(ShaderUtilities.ID_GradientScale) ? mat.GetFloat(ShaderUtilities.ID_GradientScale) : (fontAsset.atlasPadding + 1);

                mat.shader = sdfShader;
                if (mainTex != null) mat.SetTexture(ShaderUtilities.ID_MainTex, mainTex);
                if (mat.HasProperty(ShaderUtilities.ID_TextureWidth)) mat.SetFloat(ShaderUtilities.ID_TextureWidth, texW);
                if (mat.HasProperty(ShaderUtilities.ID_TextureHeight)) mat.SetFloat(ShaderUtilities.ID_TextureHeight, texH);
                if (mat.HasProperty(ShaderUtilities.ID_GradientScale)) mat.SetFloat(ShaderUtilities.ID_GradientScale, grad);
            }

            // CRITICAL: Ensure INARI_INK_ON is OFF (otherwise shader looks for pre-baked ink stroke texture!)
            mat.DisableKeyword("INARI_INK_ON");
            // Enable INARI_SHINE_ON so <shine> tags in dialogue render properly
            mat.EnableKeyword("INARI_SHINE_ON");

            if (mat.HasProperty(ShaderUtilities.ID_Sharpness))
                mat.SetFloat(ShaderUtilities.ID_Sharpness, _sharpness);
            if (mat.HasProperty(ShaderUtilities.ID_FaceDilate))
                mat.SetFloat(ShaderUtilities.ID_FaceDilate, 0.0f);
            if (mat.HasProperty(ShaderUtilities.ID_WeightNormal))
                mat.SetFloat(ShaderUtilities.ID_WeightNormal, 0.0f);
            if (mat.HasProperty(ShaderUtilities.ID_WeightBold))
                mat.SetFloat(ShaderUtilities.ID_WeightBold, 0.45f);
        }

        private static void WarmupAndPatchSpecialGlyphs(TMP_FontAsset fontAsset)
        {
            const string warmup =
                " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~" +
                "·–—…※、。「」『』【】《》（），。！？：；“”‘’℃▼●○→←↔　" +
                "简体中文语言设置开始游戏继续读取存档新游戏制作人员退出画面音频手柄键盘困难简单花轮城卡娜埃伊兹娜优希阿基天神";

            fontAsset.TryAddCharacters(warmup, out string missing, false);
            if (!string.IsNullOrEmpty(missing))
                Plugin.Log.LogWarning($"Warmup missing characters ({missing.Length}): {missing}");

            // Map U+2212 (MINUS SIGN '−' used in LoadingReportMorse) directly to pixel U+2013 (EN DASH '–') or U+002D ('-')!
            try
            {
                var lookup = fontAsset.characterLookupTable;
                TMP_Character srcChar = null;
                if (lookup != null)
                {
                    if (!lookup.TryGetValue(0x2013, out srcChar))
                        lookup.TryGetValue(0x002D, out srcChar);
                }

                if (srcChar != null && srcChar.glyph != null && lookup != null && !lookup.ContainsKey(0x2212))
                {
                    var minusChar = new TMP_Character(0x2212, fontAsset, srcChar.glyph);
                    fontAsset.characterTable.Add(minusChar);
                    lookup[0x2212] = minusChar;
                    Plugin.Log.LogInfo($"Mapped U+2212 ('−') to pixel glyph index {srcChar.glyphIndex} (from U+{srcChar.unicode:X4}).");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Failed to alias U+2212: {ex.Message}");
            }
        }

        private static void TryCreateOsFallback(TMP_FontAsset primary)
        {
            try
            {
                // Ultimate fallback chain for any unexpected exotic Unicode symbol (emoji/math/etc.)
                string[] osCandidates = { "Microsoft YaHei", "SimSun", "Segoe UI Symbol" };
                if (primary.fallbackFontAssetTable == null)
                    primary.fallbackFontAssetTable = new List<TMP_FontAsset>();

                foreach (string fam in osCandidates)
                {
                    try
                    {
                        var fb = TMP_FontAsset.CreateFontAsset(fam, "Regular", 48);
                        if (fb != null)
                        {
                            fb.name = $"InariOSFallback_{fam}";
                            fb.isMultiAtlasTexturesEnabled = true;
                            if (fb.material != null) fb.material.DisableKeyword("INARI_INK_ON");
                            UnityEngine.Object.DontDestroyOnLoad(fb);
                            if (fb.material != null) UnityEngine.Object.DontDestroyOnLoad(fb.material);
                            primary.fallbackFontAssetTable.Add(fb);
                            if (OsFallbackFont == null) OsFallbackFont = fb;
                            Plugin.Log.LogInfo($"Registered OS fallback font: {fam}");
                            break;
                        }
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"OS fallback setup skipped: {ex.Message}");
            }
        }

        public static void RegisterGameFontFallback(TMP_FontAsset gameFont)
        {
            if (gameFont == null || PixelFont == null || gameFont == PixelFont || gameFont == OsFallbackFont) return;

            int id = gameFont.GetInstanceID();
            if (!_fallbackInjectedFonts.Add(id)) return;

            // Put our PixelFont at index 0 of every game font's fallback list so even if a text temporarily uses a game font, Chinese NEVER turns into tofu!
            try
            {
                if (gameFont.fallbackFontAssetTable == null)
                    gameFont.fallbackFontAssetTable = new List<TMP_FontAsset>();
                if (!gameFont.fallbackFontAssetTable.Contains(PixelFont))
                    gameFont.fallbackFontAssetTable.Insert(0, PixelFont);
            }
            catch { }

            // Also keep up to 2 clean game fonts as final fallback AFTER our pixel font (in case of game-specific symbols)
            if (_collectedGameFallbacks.Count < 3 && !_collectedGameFallbacks.Contains(gameFont))
            {
                _collectedGameFallbacks.Add(gameFont);
                try
                {
                    if (PixelFont.fallbackFontAssetTable == null)
                        PixelFont.fallbackFontAssetTable = new List<TMP_FontAsset>();
                    if (!PixelFont.fallbackFontAssetTable.Contains(gameFont))
                        PixelFont.fallbackFontAssetTable.Add(gameFont);
                }
                catch { }
            }
        }

        public static void InjectIntoGlobalTMPSettings()
        {
            if (PixelFont == null) return;
            try
            {
                if (TMP_Settings.instance == null) return;
                var list = TMP_Settings.fallbackFontAssets;
                if (list == null)
                {
                    list = new List<TMP_FontAsset>();
                    TMP_Settings.fallbackFontAssets = list;
                }
                if (!list.Contains(PixelFont))
                    list.Insert(0, PixelFont);

                if (TMP_Settings.defaultFontAsset != null)
                    RegisterGameFontFallback(TMP_Settings.defaultFontAsset);

                EnsureChineseLineBreakingRules();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"InjectIntoGlobalTMPSettings warning: {ex.Message}");
            }
        }

        private static bool _lineBreakingReady;

        public static void EnsureChineseLineBreakingRules()
        {
            if (_lineBreakingReady) return;
            try
            {
                if (TMP_Settings.instance == null) return;
                var rules = TMP_Settings.linebreakingRules;
                if (rules == null) return;

                if (rules.leadingCharacters == null)
                    rules.leadingCharacters = new HashSet<uint>();
                if (rules.followingCharacters == null)
                    rules.followingCharacters = new HashSet<uint>();

                const string cnLeading = "（【「『《〈〔｛“‘([{￥$";
                const string cnFollowing = "，。！？、；：）】」』》〉〕｝”’…—·.,!?;:)]}%‰°";

                int addedLead = 0, addedFollow = 0;
                foreach (char c in cnLeading)
                    if (rules.leadingCharacters.Add(c)) addedLead++;
                foreach (char c in cnFollowing)
                    if (rules.followingCharacters.Add(c)) addedFollow++;

                _lineBreakingReady = true;
                Plugin.Log.LogInfo($"TMP linebreaking rules ready (leading={rules.leadingCharacters.Count} (+{addedLead}), following={rules.followingCharacters.Count} (+{addedFollow}), hangulRule={TMP_Settings.useModernHangulLineBreakingRules}).");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"EnsureChineseLineBreakingRules warning: {ex.Message}");
            }
        }

        public static bool IsPixelAtlasMaterial(Material mat)
        {
            if (mat == null || PixelFont == null) return false;
            if (mat == PixelFont.material) return true;
            if (!mat.HasProperty(ShaderUtilities.ID_MainTex)) return false;
            Texture tex = mat.GetTexture(ShaderUtilities.ID_MainTex);
            if (tex == null) return false;
            if (tex == PixelFont.atlasTexture) return true;
            var arr = PixelFont.atlasTextures;
            if (arr != null)
            {
                for (int i = 0; i < arr.Length; i++)
                    if (arr[i] == tex) return true;
            }
            return false;
        }

        public static Material GetAdaptedMaterial(Material origMat)
        {
            if (PixelFont == null) return origMat;
            if (origMat == null || origMat == PixelFont.material) return PixelFont.material;
            if (IsPixelAtlasMaterial(origMat)) return origMat;

            // Check if original material has meaningful outline / underlay / glow / stencil overrides worth preserving
            bool hasOutline = origMat.IsKeywordEnabled("OUTLINE_ON") &&
                              origMat.HasProperty(ShaderUtilities.ID_OutlineWidth) &&
                              origMat.GetFloat(ShaderUtilities.ID_OutlineWidth) > 0.001f;
            bool hasUnderlay = origMat.IsKeywordEnabled("UNDERLAY_ON") || origMat.IsKeywordEnabled("UNDERLAY_INNER");
            bool hasGlow = origMat.IsKeywordEnabled("GLOW_ON");
            bool hasCustomFace = origMat.HasProperty(ShaderUtilities.ID_FaceColor) &&
                                 origMat.GetColor(ShaderUtilities.ID_FaceColor) != Color.white;
            bool hasCustomStencil = origMat.HasProperty(ShaderUtilities.ID_StencilID) &&
                                    origMat.GetFloat(ShaderUtilities.ID_StencilID) != 0f;

            if (!hasOutline && !hasUnderlay && !hasGlow && !hasCustomFace && !hasCustomStencil)
                return PixelFont.material;

            int key = origMat.GetInstanceID();
            if (_clonedMaterials.TryGetValue(key, out var cached) && cached != null)
                return cached;

            var cloned = new Material(PixelFont.material);
            cloned.name = $"InariPixelCN_Mat_{origMat.name}";
            UnityEngine.Object.DontDestroyOnLoad(cloned);

            if (hasCustomFace && cloned.HasProperty(ShaderUtilities.ID_FaceColor))
                cloned.SetColor(ShaderUtilities.ID_FaceColor, origMat.GetColor(ShaderUtilities.ID_FaceColor));

            if (hasOutline)
            {
                cloned.EnableKeyword("OUTLINE_ON");
                CopyColor(origMat, cloned, ShaderUtilities.ID_OutlineColor);
                CopyFloat(origMat, cloned, ShaderUtilities.ID_OutlineWidth);
                CopyFloat(origMat, cloned, ShaderUtilities.ID_OutlineSoftness);
            }

            if (hasUnderlay)
            {
                if (origMat.IsKeywordEnabled("UNDERLAY_ON")) cloned.EnableKeyword("UNDERLAY_ON");
                if (origMat.IsKeywordEnabled("UNDERLAY_INNER")) cloned.EnableKeyword("UNDERLAY_INNER");
                CopyColor(origMat, cloned, ShaderUtilities.ID_UnderlayColor);
                CopyFloat(origMat, cloned, ShaderUtilities.ID_UnderlayOffsetX);
                CopyFloat(origMat, cloned, ShaderUtilities.ID_UnderlayOffsetY);
                CopyFloat(origMat, cloned, ShaderUtilities.ID_UnderlayDilate);
                CopyFloat(origMat, cloned, ShaderUtilities.ID_UnderlaySoftness);
            }

            if (hasGlow)
            {
                cloned.EnableKeyword("GLOW_ON");
                CopyColor(origMat, cloned, ShaderUtilities.ID_GlowColor);
                CopyFloat(origMat, cloned, ShaderUtilities.ID_GlowOffset);
                CopyFloat(origMat, cloned, ShaderUtilities.ID_GlowInner);
                CopyFloat(origMat, cloned, ShaderUtilities.ID_GlowOuter);
                CopyFloat(origMat, cloned, ShaderUtilities.ID_GlowPower);
            }

            if (hasCustomStencil)
            {
                CopyFloat(origMat, cloned, ShaderUtilities.ID_StencilID);
                CopyFloat(origMat, cloned, ShaderUtilities.ID_StencilOp);
                CopyFloat(origMat, cloned, ShaderUtilities.ID_StencilComp);
                CopyFloat(origMat, cloned, ShaderUtilities.ID_StencilReadMask);
                CopyFloat(origMat, cloned, ShaderUtilities.ID_StencilWriteMask);
                CopyFloat(origMat, cloned, Shader.PropertyToID("_ColorMask"));
            }

            // Ensure pixel atlas & sharpness stay intact and ink mask stays off
            cloned.DisableKeyword("INARI_INK_ON");
            if (cloned.HasProperty(ShaderUtilities.ID_Sharpness))
                cloned.SetFloat(ShaderUtilities.ID_Sharpness, _sharpness);

            _clonedMaterials[key] = cloned;
            return cloned;
        }

        private static void CopyColor(Material src, Material dst, int propId)
        {
            if (src.HasProperty(propId) && dst.HasProperty(propId))
                dst.SetColor(propId, src.GetColor(propId));
        }

        private static void CopyFloat(Material src, Material dst, int propId)
        {
            if (src.HasProperty(propId) && dst.HasProperty(propId))
                dst.SetFloat(propId, src.GetFloat(propId));
        }

        public static void ApplyToText(TMP_Text tmp)
        {
            if (tmp == null || _insideSwap) return;
            var pf = EnsurePixelFont();
            if (pf == null) return;

            var curFont = tmp.font;
            if (curFont == pf) return;

            if (curFont != null)
                RegisterGameFontFallback(curFont);

            // Save original font & material for clean restoration if player switches to EN/KO
            if (!_origStates.TryGetValue(tmp, out var st))
            {
                _origStates.Add(tmp, new OrigFontState
                {
                    Font = curFont,
                    Material = tmp.fontSharedMaterial
                });
            }
            else if (curFont != null && curFont != pf)
            {
                st.Font = curFont;
                st.Material = tmp.fontSharedMaterial;
            }

            Material adaptedMat = GetAdaptedMaterial(tmp.fontSharedMaterial);

            _insideSwap = true;
            try
            {
                tmp.font = pf;
                if (adaptedMat != null && tmp.fontSharedMaterial != adaptedMat)
                    tmp.fontSharedMaterial = adaptedMat;
            }
            finally
            {
                _insideSwap = false;
            }
        }

        public static void RestoreText(TMP_Text tmp)
        {
            if (tmp == null || _insideSwap) return;
            if (_origStates.TryGetValue(tmp, out var st) && st.Font != null)
            {
                _insideSwap = true;
                try
                {
                    tmp.font = st.Font;
                    if (st.Material != null)
                        tmp.fontSharedMaterial = st.Material;
                }
                finally
                {
                    _insideSwap = false;
                }
            }
        }

        public static void RefreshAllSceneTexts(bool chineseActive)
        {
            try
            {
                InjectIntoGlobalTMPSettings();
                var allTexts = UnityEngine.Resources.FindObjectsOfTypeAll<TMP_Text>();
                int count = 0;
                foreach (var t in allTexts)
                {
                    if (t == null) continue;
                    // Skip prefab assets not in any scene (optional, safe to check hideFlags)
                    if ((t.hideFlags & HideFlags.NotEditable) != 0) continue;

                    if (chineseActive)
                        ApplyToText(t);
                    else
                        RestoreText(t);
                    count++;
                }
                Plugin.Log.LogInfo($"Refreshed {count} TMP_Text objects (chineseActive={chineseActive}).");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"RefreshAllSceneTexts error: {ex.Message}");
            }
        }

        public static bool IsInsideSwap => _insideSwap;
    }
}
