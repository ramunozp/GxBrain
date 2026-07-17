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
    }
}
