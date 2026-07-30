using System.Collections.Generic;
using GxBrain.Core.Models;

namespace GxBrain.Core.Interfaces
{
    public interface ISettingsService
    {
        GxBrainSettings Load(string kbPath);
        GxBrainSettings LoadWithEnv(string kbPath, string envPath);
        void Save(string kbPath, GxBrainSettings settings);
        void SaveWithEnv(string kbPath, string envPath, GxBrainSettings settings);
        void SaveApiKey(string provider, string key);
        string GetApiKey(string provider);
        void SaveGlobalStat(string key, string value);
        string ReadGlobalStat(string key);
        void SaveStat(string kbPath, string key, string value);
        void SaveStatWithEnv(string kbPath, string envPath, string key, string value);
        string ReadStat(string kbPath, string key);
        string ReadStatWithEnv(string kbPath, string envPath, string key);
        void DeleteStatWithEnv(string kbPath, string envPath, string key);
        IReadOnlyList<string> ReadStatKeysWithPrefixWithEnv(string kbPath, string envPath, string keyPrefix);
    }
}
