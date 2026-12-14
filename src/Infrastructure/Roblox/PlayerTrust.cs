using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace RobloxMultiLab;

// Check the file digest, Windows trust policy and the actual verified signer.
// This uses the Windows certificate cache; it does not disable TLS or install a certificate.
internal static class PlayerTrust
{
    [StructLayout(LayoutKind.Sequential)]
    struct TrustFile { internal uint Size; internal IntPtr Path, Handle, Subject; }
    [StructLayout(LayoutKind.Sequential)]
    struct TrustData
    {
        internal uint Size; internal IntPtr Policy, Sip;
        internal uint Ui, Revocation, Choice; internal IntPtr File;
        internal uint Action; internal IntPtr State, Url;
        internal uint Flags, Context; internal IntPtr SignatureSettings;
    }
    // Prefixes of CRYPT_PROVIDER_SGNR / CRYPT_PROVIDER_CERT / CERT_CONTEXT.
    // Unused trailing native fields are never read or written.
    [StructLayout(LayoutKind.Sequential)]
    struct SignerPrefix { internal uint Size; internal System.Runtime.InteropServices.ComTypes.FILETIME Time; internal uint Count; internal IntPtr Chain; }
    [StructLayout(LayoutKind.Sequential)]
    struct CertificatePrefix { internal uint Size; internal IntPtr Certificate; }
    [StructLayout(LayoutKind.Sequential)]
    struct ContextPrefix { internal uint Encoding; internal IntPtr Bytes; internal uint Length; }
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling = true)]
    static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling = true)]
    static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling = true)]
    static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr provider, uint index, [MarshalAs(UnmanagedType.Bool)] bool counterSigner, uint counterIndex);

    // The caller keeps this read lease until CreateProcess returns, preventing
    // an ordinary write/rename between verification and launch.
    internal static FileStream RequireRoblox(string path)
    {
        var lease = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (!TrustedRoblox(path, lease.SafeFileHandle.DangerousGetHandle()))
                throw new AccountException("Không xác minh được chữ ký số Roblox Corporation của client. Tool chưa mở chương trình. Hãy kiểm tra hoặc cài lại Roblox chính thức.", "NATIVE_LOGIN_UNTRUSTED_PLAYER");
            return lease;
        }
        catch { lease.Dispose(); throw; }
    }
    static bool TrustedRoblox(string path, IntPtr handle)
    {
        IntPtr text = Marshal.StringToCoTaskMemUni(path), filePointer = IntPtr.Zero;
        var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        var data = new TrustData { Size = (uint)Marshal.SizeOf<TrustData>(), Ui = 2, Choice = 1, Action = 1, Flags = 0x1000 };
        try
        {
            var file = new TrustFile { Size = (uint)Marshal.SizeOf<TrustFile>(), Path = text, Handle = handle };
            filePointer = Marshal.AllocHGlobal(Marshal.SizeOf<TrustFile>());
            Marshal.StructureToPtr(file, filePointer, false); data.File = filePointer;
            if (WinVerifyTrust(new IntPtr(-1), ref action, ref data) != 0) return false;
            IntPtr provider = WTHelperProvDataFromStateData(data.State);
            if (provider == IntPtr.Zero) return false;
            IntPtr signerPointer = WTHelperGetProvSignerFromChain(provider, 0, false, 0);
            if (signerPointer == IntPtr.Zero) return false;
            var signer = Marshal.PtrToStructure<SignerPrefix>(signerPointer);
            if (signer.Count == 0 || signer.Chain == IntPtr.Zero) return false;
            var chain = Marshal.PtrToStructure<CertificatePrefix>(signer.Chain);
            if (chain.Certificate == IntPtr.Zero) return false;
            var certificate = Marshal.PtrToStructure<ContextPrefix>(chain.Certificate);
            if (certificate.Bytes == IntPtr.Zero || certificate.Length is 0 or > 1024 * 1024) return false;
            byte[] encoded = new byte[certificate.Length]; Marshal.Copy(certificate.Bytes, encoded, 0, encoded.Length);
            using var publisher = X509CertificateLoader.LoadCertificate(encoded);
            return publisher.GetNameInfo(X509NameType.SimpleName, false).Equals("Roblox Corporation", StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (data.State != IntPtr.Zero) { data.Action = 2; _ = WinVerifyTrust(new IntPtr(-1), ref action, ref data); }
            if (filePointer != IntPtr.Zero) Marshal.FreeHGlobal(filePointer);
            Marshal.FreeCoTaskMem(text);
        }
    }
}
