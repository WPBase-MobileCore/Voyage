using System;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.DataProtection;
using Windows.Storage;

namespace MegaApp.Sdk.Uwp
{
    /// <summary>Local-only, encrypted snapshots for the current Windows user.</summary>
    public sealed class WindowsSyncStateStore : ISyncStateStore
    {
        private static string FileName(string key)
        {
            if (key == null || !Regex.IsMatch(key, @"\A[a-f0-9]{64}\z"))
                throw new ArgumentException("A sync partition is required.", nameof(key));
            return "mobilecore-sync-" + key + ".bin";
        }

        public async Task<string> LoadAsync(string key, CancellationToken ct)
        {
            var file = await ApplicationData.Current.LocalFolder.TryGetItemAsync(FileName(key)).AsTask(ct) as StorageFile;
            if (file == null) return null;
            var bytes = await FileIO.ReadBufferAsync(file).AsTask(ct);
            var clear = await new DataProtectionProvider().UnprotectAsync(bytes).AsTask(ct);
            return CryptographicBuffer.ConvertBinaryToString(BinaryStringEncoding.Utf8, clear);
        }

        public async Task SaveAsync(string key, string json, CancellationToken ct)
        {
            var name = FileName(key);
            var folder = ApplicationData.Current.LocalFolder;
            var bytes = CryptographicBuffer.ConvertStringToBinary(json, BinaryStringEncoding.Utf8);
            var encrypted = await new DataProtectionProvider("LOCAL=user").ProtectAsync(bytes).AsTask(ct);
            var temp = await folder.CreateFileAsync(name + ".tmp", CreationCollisionOption.ReplaceExisting).AsTask(ct);
            try
            {
                await FileIO.WriteBufferAsync(temp, encrypted).AsTask(ct);
                ct.ThrowIfCancellationRequested();
                // Once committed, a cancellation cannot roll back the new file.
                await temp.RenameAsync(name, NameCollisionOption.ReplaceExisting);
            }
            catch
            {
                try { await temp.DeleteAsync(StorageDeleteOption.PermanentDelete); }
                catch (Exception) { /* The next save reuses this encrypted temporary file. */ }
                throw;
            }
        }
    }
}
