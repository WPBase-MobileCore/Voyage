using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage.Streams;
using Windows.Web.Http;
using Windows.Web.Http.Headers;

namespace MegaApp.Sdk.Uwp
{
    /// <summary>Windows.Web.Http transport with explicit bearer tokens and a JSON body.</summary>
    public sealed class WindowsMegaApiTransport : IMegaApiTransport, IDisposable
    {
        private readonly HttpClient _client = new HttpClient(new Windows.Web.Http.Filters.HttpBaseProtocolFilter { AllowAutoRedirect = false });

        public async Task<MegaApiResponse> SendAsync(
            string method,
            string url,
            string accessToken,
            string json,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(method) || string.IsNullOrWhiteSpace(url))
            {
                throw new ArgumentException("Method and URL are required.");
            }

            using (var request = new HttpRequestMessage(new HttpMethod(method.ToUpperInvariant()), new Uri(url)))
            {
                if (!string.IsNullOrEmpty(accessToken))
                {
                    request.Headers.Authorization = new HttpCredentialsHeaderValue("Bearer", accessToken);
                }

                if (json != null)
                {
                    request.Content = new HttpStringContent(json, UnicodeEncoding.Utf8, "application/json");
                }

                using (var response = await _client.SendRequestAsync(request).AsTask(cancellationToken))
                {
                    var body = response.Content == null
                        ? string.Empty
                        : await response.Content.ReadAsStringAsync().AsTask(cancellationToken);
                    return new MegaApiResponse((int)response.StatusCode, body);
                }
            }
        }

        public void Dispose()
        {
            _client.Dispose();
        }
    }
}
