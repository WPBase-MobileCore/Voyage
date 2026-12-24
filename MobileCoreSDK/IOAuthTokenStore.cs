using System.Threading.Tasks;

namespace MegaApp.Sdk.Uwp
{
    /// <summary>Optional lease shared by foreground and out-of-process background tasks.</summary>
    public interface IOAuthTokenStoreLock
    {
        Task<System.IDisposable> AcquireAsync();
    }

    public interface IOAuthTokenStore
    {
        Task<OAuthTokenSet> LoadAsync();

        Task SaveAsync(OAuthTokenSet tokens);

        Task ClearAsync();
    }
}
