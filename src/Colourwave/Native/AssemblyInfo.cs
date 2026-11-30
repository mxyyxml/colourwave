using System.Runtime.InteropServices;

// Load native DLLs (nvapi64, Magnification, gdi32…) only from System32, never from the app or current folder (DLL planting).
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
