# Third-party notices

PC Vitals is MIT-licensed. The release builds include these libraries, unmodified, from NuGet:

| Package | License | Source |
|---|---|---|
| LibreHardwareMonitorLib 0.9.6 | MPL-2.0 | https://github.com/LibreHardwareMonitor/LibreHardwareMonitor |
| DiskInfoToolkit 1.1.2 | MPL-2.0 | https://github.com/Blacktempel/DiskInfoToolkit |
| HidSharp 2.6.4 | Apache-2.0 | https://software.seekye.com/hidsharp |
| RAMSPDToolkit-NDD 1.4.2 | MPL-2.0 | https://github.com/Blacktempel/RAMSPDToolkit |
| BlackSharp.Core 1.0.7 | MPL-2.0 | https://github.com/Blacktempel/BlackSharp |
| Mono.Posix.NETStandard 1.0.0 (managed assembly only, x64; its native MonoPosixHelper is not shipped) | MIT | https://github.com/mono/mono |
| System.Management, System.CodeDom, System.IO.Ports, System.IO.FileSystem.AccessControl, System.Diagnostics.PerformanceCounter, System.Diagnostics.EventLog, System.Configuration.ConfigurationManager, System.Security.Cryptography.ProtectedData and the .NET runtime (self-contained builds) | MIT | https://github.com/dotnet/runtime |

HidSharp is licensed under the Apache License 2.0 (the LICENSE.txt in its NuGet package).

The MPL-2.0 source of LibreHardwareMonitorLib, DiskInfoToolkit, RAMSPDToolkit and BlackSharp.Core is available at the links above; PC Vitals does not modify them.

PawnIO, the optional driver for CPU and board temperatures, is not included. Users install it themselves from https://pawnio.eu or with `winget install namazso.PawnIO`.
