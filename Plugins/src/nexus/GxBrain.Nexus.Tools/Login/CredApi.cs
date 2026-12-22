using System;
using System.Runtime.InteropServices;

namespace GxBrain.Nexus.Tools.Login
{
    /// <summary>
    /// P/Invoke de Windows Credential Manager (advapi32). Firmas verificadas contra Microsoft Learn:
    /// wincred.h CREDENTIALW, CredWriteW, CredReadW, CredDeleteW, CredFree.
    /// </summary>
    internal static class CredApi
    {
        public const uint CRED_TYPE_GENERIC = 1;
        public const uint CRED_PERSIST_LOCAL_MACHINE = 2;
        /// <summary>CRED_MAX_CREDENTIAL_BLOB_SIZE = 5*512 bytes.</summary>
        public const int MaxBlobSize = 5 * 512;
        public const int ERROR_NOT_FOUND = 1168;

        [StructLayout(LayoutKind.Sequential)]
        public struct CREDENTIAL
        {
            public uint Flags;
            public uint Type;
            public IntPtr TargetName;          // LPWSTR
            public IntPtr Comment;             // LPWSTR
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public uint CredentialBlobSize;
            public IntPtr CredentialBlob;      // LPBYTE
            public uint Persist;
            public uint AttributeCount;
            public IntPtr Attributes;          // PCREDENTIAL_ATTRIBUTEW
            public IntPtr TargetAlias;         // LPWSTR
            public IntPtr UserName;            // LPWSTR
        }

        // BOOL CredWriteW(PCREDENTIALW Credential, DWORD Flags);
        [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool CredWrite(ref CREDENTIAL credential, uint flags);

        // BOOL CredReadW(LPCWSTR TargetName, DWORD Type, DWORD Flags, PCREDENTIALW *Credential);
        [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool CredRead(string targetName, uint type, uint flags, out IntPtr credential);

        // BOOL CredDeleteW(LPCWSTR TargetName, DWORD Type, DWORD Flags);
        [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool CredDelete(string targetName, uint type, uint flags);

        // VOID CredFree(PVOID Buffer);
        [DllImport("advapi32.dll", EntryPoint = "CredFree")]
        public static extern void CredFree(IntPtr buffer);
    }
}
