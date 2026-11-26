using System.Runtime.InteropServices;

namespace GOHShaderModdingSupportLauncher.WorkshopPublishing;

// The game path is user-selectable. Verify the signed Steam library before loading executable code from it.
internal static unsafe partial class SteamLibrarySignature
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfo { public uint Size; public char* Path; public nint Handle, KnownSubject; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public uint Size;
        public nint Policy, Sip;
        public uint Ui, Revocation, Choice;
        public FileInfo* File;
        public uint Action;
        public nint State, Url;
        public uint Flags, Context;
        public nint SignatureSettings;
    }

    [LibraryImport("wintrust.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int WinVerifyTrust(nint window, Guid* action, TrustData* data);

    [LibraryImport("wintrust.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint WTHelperProvDataFromStateData(nint state);
    [LibraryImport("wintrust.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint WTHelperGetProvSignerFromChain(nint data, uint signer, int counterSigner, uint counter);
    [StructLayout(LayoutKind.Sequential)]
    private struct ProviderCertHeader { public uint Size; public nint Certificate; }
    [LibraryImport("wintrust.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial ProviderCertHeader* WTHelperGetProvCertFromChain(nint signer, uint index);
    [LibraryImport("crypt32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint CertGetNameStringW(nint cert, uint type, uint flags, nint parameter, char* name, uint length);

    internal static void Verify(string path, FileStream file)
    {
        Guid verify = new("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
        fixed (char* name = path)
        {
            var info = new FileInfo { Size = (uint)sizeof(FileInfo), Path = name, Handle = file.SafeFileHandle.DangerousGetHandle() };
            // WTD_UI_NONE, WTD_CHOICE_FILE and WTD_CACHE_ONLY_URL_RETRIEVAL.
            var data = new TrustData { Size = (uint)sizeof(TrustData), Ui = 2, Choice = 1, File = &info, Flags = 0x1000, Action = 1 };
            try
            {
                if (WinVerifyTrust(-1, &verify, &data) != 0) throw WorkshopReview.Error("WP_Interface");
                var provider = WTHelperProvDataFromStateData(data.State);
                var signer = provider == 0 ? 0 : WTHelperGetProvSignerFromChain(provider, 0, 0, 0);
                var cert = signer == 0 ? null : WTHelperGetProvCertFromChain(signer, 0);
                char* publisher = stackalloc char[128];
                uint length = cert == null ? 0 : CertGetNameStringW(cert->Certificate, 4, 0, 0, publisher, 128);
                if (length is < 2 or >= 128 || new string(publisher, 0, (int)length - 1) is not ("Valve" or "Valve Corp." or "Valve Corporation"))
                    throw WorkshopReview.Error("WP_Interface");
            }
            finally { data.Action = 2; WinVerifyTrust(-1, &verify, &data); }
        }
    }
}
