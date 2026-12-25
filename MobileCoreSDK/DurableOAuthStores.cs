using System;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.DataProtection;
using Windows.Storage;

namespace MegaApp.Sdk.Uwp
{
    // Device/user-protected local state is authoritative after migration. A stale vault
    // entry must never override a newly rotated refresh token. No cleartext tokens are stored.
    internal sealed class DurableOAuthState<T> where T : class
    {
        private readonly string key;
        private readonly Func<Task<T>> readVault;
        private readonly Func<T, Task> saveVault;
        private readonly Func<Task> clearVault;
        private Windows.Foundation.Collections.IPropertySet Values => ApplicationData.Current.LocalSettings.Values;

        public DurableOAuthState(string key, Func<Task<T>> readVault, Func<T,Task> saveVault, Func<Task> clearVault)
        {
            this.key = key; this.readVault = readVault; this.saveVault = saveVault; this.clearVault = clearVault;
        }

        public async Task<T> LoadAsync()
        {
            var state = Values.ContainsKey(key + ".mode") ? Values[key + ".mode"] as string : null;
            if (state == "cleared") return null;
            if (state == "local")
            {
                var encrypted = Values.ContainsKey(key) ? Values[key] as string : null;
                if (string.IsNullOrEmpty(encrypted)) return null;
                var buffer = await new DataProtectionProvider("LOCAL=user").UnprotectAsync(CryptographicBuffer.DecodeFromBase64String(encrypted));
                return JsonConvert.DeserializeObject<T>(CryptographicBuffer.ConvertBinaryToString(BinaryStringEncoding.Utf8, buffer));
            }
            // Keep reads side-effect free: a concurrent refresh may have rotated the token.
            // The next successful login or refresh migrates it under the SDK lease.
            return await readVault();
        }

        public async Task SaveAsync(T value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            try
            {
                var raw = CryptographicBuffer.ConvertStringToBinary(JsonConvert.SerializeObject(value), BinaryStringEncoding.Utf8);
                var encrypted = await new DataProtectionProvider("LOCAL=user").ProtectAsync(raw);
                Values[key] = CryptographicBuffer.EncodeToBase64String(encrypted);
                Values[key + ".mode"] = "local";
            }
            catch (Exception local)
            {
                // Some older WP installations cannot use local DPAPI. Preserve the current
                // credential in PasswordVault, and explicitly select it over old local data.
                try
                {
                    await saveVault(value);
                    Values[key + ".mode"] = "vault";
                    Values.Remove(key);
                    return;
                }
                catch (Exception vault) { throw new AggregateException(local, vault); }
            }
            try { await clearVault(); } catch (Exception) { /* local mode never reads stale vault data */ }
        }

        public async Task ClearAsync()
        {
            Values[key + ".mode"] = "cleared";
            Values.Remove(key);
            await clearVault();
        }
    }

    public sealed class DurableTokenStore : IOAuthTokenStore, IOAuthTokenStoreLock
    {
        private readonly PasswordVaultTokenStore vault;
        private readonly DurableOAuthState<TokenRecord> state;
        public DurableTokenStore(string clientId)
        {
            vault = new PasswordVaultTokenStore(clientId);
            state = new DurableOAuthState<TokenRecord>("MobileCore.OAuth.Token." + clientId,
                async () => TokenRecord.From(await vault.LoadAsync()),
                value => vault.SaveAsync(value.ToTokens()), vault.ClearAsync);
        }
        public Task<IDisposable> AcquireAsync() => vault.AcquireAsync();
        public async Task<OAuthTokenSet> LoadAsync() => (await state.LoadAsync())?.ToTokens();
        public Task SaveAsync(OAuthTokenSet value) => state.SaveAsync(TokenRecord.From(value));
        public Task ClearAsync() => state.ClearAsync();

        public sealed class TokenRecord
        {
            public string AccessToken { get; set; }
            public string TokenType { get; set; }
            public int ExpiresIn { get; set; }
            public string RefreshToken { get; set; }
            public string Scope { get; set; }
            public string ConsentId { get; set; }
            public DateTimeOffset ExpiresAtUtc { get; set; }
            internal static TokenRecord From(OAuthTokenSet t) => t == null ? null : new TokenRecord
            {
                AccessToken=t.AccessToken, TokenType=t.TokenType, ExpiresIn=t.ExpiresIn,
                RefreshToken=t.RefreshToken, Scope=t.Scope, ConsentId=t.ConsentId, ExpiresAtUtc=t.ExpiresAtUtc
            };
            internal OAuthTokenSet ToTokens() => new OAuthTokenSet(AccessToken, TokenType, ExpiresIn, RefreshToken, Scope, ConsentId, ExpiresAtUtc);
        }
    }

    public sealed class DurableAuthorizationStore : IOAuthAuthorizationStore
    {
        private readonly DurableOAuthState<PendingAuthorization> state;
        public DurableAuthorizationStore(string clientId)
        {
            var vault = new PasswordVaultAuthorizationStore(clientId);
            state = new DurableOAuthState<PendingAuthorization>("MobileCore.OAuth.Pending." + clientId,
                vault.LoadAsync, vault.SaveAsync, vault.ClearAsync);
        }
        public Task<PendingAuthorization> LoadAsync() => state.LoadAsync();
        public Task SaveAsync(PendingAuthorization value) => state.SaveAsync(value);
        public Task ClearAsync() => state.ClearAsync();
    }
}
