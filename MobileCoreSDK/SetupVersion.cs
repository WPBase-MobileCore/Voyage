using System;

namespace MegaApp.Sdk.Uwp
{
    public enum SetupReason { None, FirstRun, Upgrade, Settings }

    /// <summary>The marker is local to a package installation. Never roam this value.</summary>
    public static class SetupVersion
    {
        public const string LocalKey = "MobileCore.Setup.Version.v1";

        public static SetupReason Reason(string current, string completed, bool manuallyOpened = false)
        {
            var version = Parse(current);
            if (version == null) throw new ArgumentException("A four-part package version is required.", nameof(current));
            if (manuallyOpened) return SetupReason.Settings;
            var previous = Parse(completed);
            if (previous == null) return SetupReason.FirstRun;
            return version > previous ? SetupReason.Upgrade : SetupReason.None;
        }

        public static string Mark(string current, string completed)
        {
            return Reason(current, completed) == SetupReason.None ? completed : current;
        }

        private static Version Parse(string value)
        {
            Version result;
            return Version.TryParse(value, out result) && result.Revision >= 0 &&
                result.Major <= ushort.MaxValue && result.Minor <= ushort.MaxValue &&
                result.Build <= ushort.MaxValue && result.Revision <= ushort.MaxValue ? result : null;
        }
    }
}
