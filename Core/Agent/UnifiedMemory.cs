using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

namespace YzyfBot.Core.Agent
{
    /// <summary>Unified memory store: merges SQLite + memory.json into one store.</summary>
    public class UnifiedMemory : IDisposable
    {
        private readonly MemoryStore _sqlite;
        private readonly string _jsonPath;
        private Dictionary<string, string> _prefs = new();
        private List<string> _notes = new();

        public UnifiedMemory(MemoryStore sqlite)
        {
            _sqlite = sqlite;
            _jsonPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "YzyfBot", "memory.json");
            LoadJson();
        }

        private void LoadJson()
        {
            try
            {
                if (File.Exists(_jsonPath))
                {
                    var json = File.ReadAllText(_jsonPath);
                    var data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
                    if (data != null)
                    {
                        if (data.TryGetValue("preferences", out var prefs))
                            _prefs = JsonSerializer.Deserialize<Dictionary<string, string>>(prefs.GetRawText()) ?? new();
                        if (data.TryGetValue("notes", out var notes))
                            _notes = JsonSerializer.Deserialize<List<string>>(notes.GetRawText()) ?? new();
                    }
                }
            }
            catch { }
        }

        private void SaveJson()
        {
            try
            {
                var dir = Path.GetDirectoryName(_jsonPath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                var data = new Dictionary<string, JsonElement>
                {
                    ["preferences"] = JsonSerializer.SerializeToElement(_prefs),
                    ["notes"] = JsonSerializer.SerializeToElement(_notes)
                };
                File.WriteAllText(_jsonPath, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }

        public string GetPreference(string key, string defaultVal = "")
        {
            if (_prefs.TryGetValue(key, out var v)) return v;
            if (_sqlite != null && _sqlite.IsAvailable)
            {
                var dbVal = _sqlite.GetPreference(key);
                if (!string.IsNullOrEmpty(dbVal)) { _prefs[key] = dbVal; SaveJson(); return dbVal; }
            }
            return defaultVal;
        }

        public void SetPreference(string key, string value)
        {
            _prefs[key] = value;
            if (_sqlite != null && _sqlite.IsAvailable) _sqlite.SetPreference(key, value);
            SaveJson();
        }

        public Dictionary<string, string> GetAllPreferences()
        {
            var merged = new Dictionary<string, string>(_prefs);
            if (_sqlite != null && _sqlite.IsAvailable)
            {
                foreach (var kv in _sqlite.GetAllPreferences())
                    if (!merged.ContainsKey(kv.Key)) merged[kv.Key] = kv.Value;
            }
            return merged;
        }

        public void AddNote(string note) { _notes.Add($"{DateTime.Now:yyyy-MM-dd HH:mm} | {note}"); SaveJson(); }
        public List<string> GetNotes() { return _notes; }

        public void Dispose() { SaveJson(); _sqlite?.Dispose(); }
    }
}
