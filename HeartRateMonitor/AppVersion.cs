using System.Reflection;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("HeartRateMonitor.Tests")]

[assembly: AssemblyTitle(HeartRateMonitor.AppVersion.Name)]
[assembly: AssemblyProduct(HeartRateMonitor.AppVersion.Name)]
[assembly: AssemblyVersion(HeartRateMonitor.AppVersion.Assembly)]
[assembly: AssemblyFileVersion(HeartRateMonitor.AppVersion.Assembly)]
[assembly: AssemblyInformationalVersion(HeartRateMonitor.AppVersion.Product)]

namespace HeartRateMonitor
{
    internal static class AppVersion
    {
        internal const string Name = "Heart Rate Monitor";
        internal const string Product = "0.24.0";
        internal const string Assembly = "0.24.0.0";
    }
}
