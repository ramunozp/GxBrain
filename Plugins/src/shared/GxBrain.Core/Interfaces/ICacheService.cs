namespace GxBrain.Core.Interfaces
{
    public interface ICacheService
    {
        bool TryGet(string promptHash, out string cachedResponse);
        void Set(string promptHash, string response);
        void Invalidate(string promptHash);
    }
}
