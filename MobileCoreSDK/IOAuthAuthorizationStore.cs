using System;
using System.Threading.Tasks;

namespace MegaApp.Sdk.Uwp
{
    public interface IOAuthAuthorizationStore
    {
        Task SaveAsync(PendingAuthorization authorization);

        Task<PendingAuthorization> LoadAsync();

        Task ClearAsync();
    }

    public sealed class PendingAuthorization
    {
        public PendingAuthorization(
            string state,
            string codeVerifier,
            string redirectUri,
            DateTimeOffset createdAtUtc)
        {
            State = state;
            CodeVerifier = codeVerifier;
            RedirectUri = redirectUri;
            CreatedAtUtc = createdAtUtc;
        }

        public string State { get; private set; }

        public string CodeVerifier { get; private set; }

        public string RedirectUri { get; private set; }

        public DateTimeOffset CreatedAtUtc { get; private set; }
    }
}
