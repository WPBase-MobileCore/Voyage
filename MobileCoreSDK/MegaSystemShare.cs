using System;
using Windows.ApplicationModel.DataTransfer;

namespace MegaApp.Sdk.Uwp
{
    /// <summary>
    /// Wraps a server-issued share reference in a Windows DataPackage. The
    /// receiving Social app must treat source_app_id/fallback fields as display
    /// metadata and resolve authority from share_ref on the server.
    /// </summary>
    public static class MegaSystemShare
    {
        public const string CustomFormat = "MegaApp.ShareEnvelope";

        public static DataPackage CreatePackage(ShareEnvelope envelope)
        {
            if (envelope == null)
            {
                throw new ArgumentNullException(nameof(envelope));
            }

            var package = new DataPackage
            {
                RequestedOperation = DataPackageOperation.Copy
            };
            package.Properties.Title = envelope.FallbackTitle;
            package.SetText(envelope.ShareRef);
            package.SetData(CustomFormat, envelope.ToJson());
            return package;
        }

        public static void Share(ShareEnvelope envelope, DataTransferManager manager)
        {
            if (manager == null)
            {
                throw new ArgumentNullException(nameof(manager));
            }

            manager.DataRequested += (sender, args) =>
            {
                args.Request.Data = CreatePackage(envelope);
            };
        }
    }
}
