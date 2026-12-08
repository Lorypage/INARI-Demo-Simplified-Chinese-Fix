using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace InariChinesePatch
{
    public sealed class TranslationStore
    {
        public Dictionary<string, Dictionary<string, string>> ByKey { get; private set; } = new(StringComparer.Ordinal);
        public Dictionary<string, Dictionary<long, string>> ById { get; private set; } = new(StringComparer.Ordinal);
        public int TotalEntries { get; private set; }

        private sealed class RawFile
        {
            [JsonProperty("byKey")]
            public Dictionary<string, Dictionary<string, string>> ByKey { get; set; }

            [JsonProperty("byId")]
            public Dictionary<string, Dictionary<string, string>> ById { get; set; }
        }

        public bool Load(string path, Action<string> logInfo, Action<string> logError)
        {
            if (!File.Exists(path))
            {
                logError($"translations.json not found at: {path}");
                return false;
            }

            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                var raw = JsonConvert.DeserializeObject<RawFile>(json);
                if (raw == null || raw.ByKey == null)
                {
                    logError("translations.json parsed as empty or invalid structure.");
                    return false;
                }

                ByKey = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
                ById = new Dictionary<string, Dictionary<long, string>>(StringComparer.Ordinal);
                int count = 0;

                foreach (var kv in raw.ByKey)
                {
                    ByKey[kv.Key] = new Dictionary<string, string>(kv.Value, StringComparer.Ordinal);
                    count += kv.Value.Count;
                }

                if (raw.ById != null)
                {
                    foreach (var kv in raw.ById)
                    {
                        var idMap = new Dictionary<long, string>();
                        foreach (var ekv in kv.Value)
                        {
                            if (long.TryParse(ekv.Key, out long id))
                                idMap[id] = ekv.Value;
                        }
                        ById[kv.Key] = idMap;
                    }
                }

                TotalEntries = count;
                logInfo($"Loaded {TotalEntries} translations across {ByKey.Count} tables from {Path.GetFileName(path)}.");
                return true;
            }
            catch (Exception ex)
            {
                logError($"Failed to load translations.json: {ex}");
                return false;
            }
        }

        public bool TryGetTranslation(string tableCollectionName, long keyId, string keyName, out string value)
        {
            value = null;
            if (string.IsNullOrEmpty(tableCollectionName)) return false;

            if (ById.TryGetValue(tableCollectionName, out var idMap) && idMap.TryGetValue(keyId, out value))
                return true;

            if (!string.IsNullOrEmpty(keyName) && ByKey.TryGetValue(tableCollectionName, out var keyMap) && keyMap.TryGetValue(keyName, out value))
                return true;

            return false;
        }
    }
}
