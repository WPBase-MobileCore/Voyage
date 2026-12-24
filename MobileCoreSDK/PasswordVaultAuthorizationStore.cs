using System;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Windows.Security.Credentials;

namespace MegaApp.Sdk.Uwp
{
    public sealed class PasswordVaultAuthorizationStore : IOAuthAuthorizationStore
    {
        private const string UserName = "pending-authorization";
        private readonly string _resource;

        public PasswordVaultAuthorizationStore(string clientId)
        {
            if (string.IsNullOrWhiteSpace(clientId))
            {
                throw new ArgumentException("A client id is required.", nameof(clientId));
            }

            _resource = "MegaApp.Sdk.Authorization." + clientId;
        }

        public Task SaveAsync(PendingAuthorization authorization)
        {
            if (authorization == null)
            {
                throw new ArgumentNullException(nameof(authorization));
            }

            RemoveExisting();
            new PasswordVault().Add(new PasswordCredential(
                _resource,
                UserName,
                JsonConvert.SerializeObject(authorization)));
            return Task.CompletedTask;
        }

        public Task<PendingAuthorization> LoadAsync()
        {
            try
            {
                var credential = new PasswordVault().Retrieve(_resource, UserName);
                credential.RetrievePassword();
                var pending = JsonConvert.DeserializeObject<PendingAuthorization>(credential.Password);
                return Task.FromResult(pending);
            }
            catch (Exception exception) when (unchecked((uint)exception.HResult) == 0x80070490)
            {
                return Task.FromResult<PendingAuthorization>(null);
            }
        }

        public Task ClearAsync()
        {
            RemoveExisting();
            return Task.CompletedTask;
        }

        private void RemoveExisting()
        {
            try
            {
                var vault = new PasswordVault();
                var credential = vault.Retrieve(_resource, UserName);
                vault.Remove(credential);
            }
            catch (Exception exception) when (unchecked((uint)exception.HResult) == 0x80070490)
            {
                // Missing credentials are already clear.
            }
        }
    }
}
