using System;
using System.Threading.Tasks;

namespace MegaApp.Sdk.Uwp
{
    public interface IOAuthHttpTransport
    {
        Task<string> PostJsonAsync(string url, string json);

        Task<string> GetJsonAsync(string url, string accessToken);
    }
}
