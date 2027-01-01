using System;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;

// Without this line .NET treats the program as one of version 4.0: old TLS, no sharp text
// on a second screen.
[assembly: TargetFramework(".NETFramework,Version=v4.7.2", FrameworkDisplayName = ".NET Framework 4.7.2")]
[assembly: AssemblyProduct("Rayline")]
[assembly: AssemblyCompany("Rayline")]
[assembly: AssemblyVersion("0.9.14.0")]
[assembly: AssemblyFileVersion("0.9.14.4")]

namespace Rayline
{
    /// Names that more than one of the programs has to know.
    static class Names
    {
        public const string App = "Rayline";
        public const string Version = "0.9.14";
        /// Of everything around the core. It grows with every setup that is given away.
        public const string Build = "4";
        public const string Core = "Kvant 0.9.14";
        public const string Service = "RaylineTunnel";
        public const string Pipe = "RaylineTunnel";
        /// The virtual network card, as in bridge/all.json.
        public const string Card = "Rayline";

        public static string Folder
        {
            get { return Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location); }
        }
        public static string CoreFile { get { return Path.Combine(Folder, "kvant.exe"); } }
        public static string BridgeFile { get { return Path.Combine(Folder, "xray.exe"); } }
        public static string AppFile { get { return Path.Combine(Folder, "Rayline.exe"); } }
    }
}
