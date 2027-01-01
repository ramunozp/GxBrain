using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using GxBrain.Logging;
using Newtonsoft.Json;

namespace GxBrain.Nexus.Tools.Login
{
    /// <summary>
    /// Guarda la sesión de GitHub en el Administrador de credenciales de Windows (credencial genérica,
    /// persistencia LOCAL_MACHINE, protegida por el perfil del usuario de Windows). Nunca se loguea el token.
    /// </summary>
    public sealed class WindowsCredentialLoginStore : ILoginStore
    {
        public const string DefaultTarget = "GxBrain:GitHub";

        private static readonly GxLogger Log = GxLogger.For<WindowsCredentialLoginStore>();
        private readonly string _target;

        public WindowsCredentialLoginStore(string target = DefaultTarget)
        {
            _target = string.IsNullOrWhiteSpace(target) ? DefaultTarget : target;
        }

        public StoredLogin Load()
        {
            IntPtr ptr = IntPtr.Zero;
            try
            {
                if (!CredApi.CredRead(_target, CredApi.CRED_TYPE_GENERIC, 0, out ptr))
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err != CredApi.ERROR_NOT_FOUND)
                        Log.Warn($"[Login] CredRead falló (código Win32 {err}).");
                    return null;
                }
                var cred = (CredApi.CREDENTIAL)Marshal.PtrToStructure(ptr, typeof(CredApi.CREDENTIAL));
                if (cred.CredentialBlob == IntPtr.Zero || cred.CredentialBlobSize == 0) return null;
                var bytes = new byte[cred.CredentialBlobSize];
                Marshal.Copy(cred.CredentialBlob, bytes, 0, bytes.Length);
                var login = JsonConvert.DeserializeObject<StoredLogin>(Encoding.UTF8.GetString(bytes));
                return login != null && !string.IsNullOrEmpty(login.Token) ? login : null;
            }
            catch (Exception ex)
            {
                Log.Warn("[Login] No se pudo leer la sesión guardada: " + ex.Message);
                return null;
            }
            finally
            {
                if (ptr != IntPtr.Zero) CredApi.CredFree(ptr);
            }
        }

        public void Save(StoredLogin login)
        {
            if (login == null || string.IsNullOrEmpty(login.Token))
                throw new ArgumentException("La sesión a guardar no tiene token.", nameof(login));

            var bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(login));
            if (bytes.Length > CredApi.MaxBlobSize)
            {
                // Límite de Credential Manager (2560 bytes): se descartan primero los datos de perfil prescindibles.
                // Los datos de renovación y la fecha de login NO se descartan: sin ellos la sesión se perdería a las 8 h.
                var slim = new StoredLogin
                {
                    Token = login.Token, Login = login.Login, UserId = login.UserId,
                    RefreshToken = login.RefreshToken, AccessExpiresAtUtc = login.AccessExpiresAtUtc, LoggedInAtUtc = login.LoggedInAtUtc
                };
                bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(slim));
            }

            IntPtr targetPtr = IntPtr.Zero, commentPtr = IntPtr.Zero, blobPtr = IntPtr.Zero;
            try
            {
                targetPtr = Marshal.StringToCoTaskMemUni(_target);
                commentPtr = Marshal.StringToCoTaskMemUni("GxBrain - sesion de GitHub");
                blobPtr = Marshal.AllocHGlobal(bytes.Length);
                Marshal.Copy(bytes, 0, blobPtr, bytes.Length);

                var cred = new CredApi.CREDENTIAL
                {
                    Type = CredApi.CRED_TYPE_GENERIC,
                    TargetName = targetPtr,
                    Comment = commentPtr,
                    CredentialBlobSize = (uint)bytes.Length,
                    CredentialBlob = blobPtr,
                    Persist = CredApi.CRED_PERSIST_LOCAL_MACHINE
                };
                if (!CredApi.CredWrite(ref cred, 0))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                Log.Info("[Login] Sesión guardada en el Administrador de credenciales de Windows.");
            }
            finally
            {
                if (targetPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(targetPtr);
                if (commentPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(commentPtr);
                if (blobPtr != IntPtr.Zero)
                {
                    // Se borra el secreto de la memoria no administrada antes de liberarla.
                    Marshal.Copy(new byte[bytes.Length], 0, blobPtr, bytes.Length);
                    Marshal.FreeHGlobal(blobPtr);
                }
                Array.Clear(bytes, 0, bytes.Length);
            }
        }

        public void Delete()
        {
            if (!CredApi.CredDelete(_target, CredApi.CRED_TYPE_GENERIC, 0))
            {
                int err = Marshal.GetLastWin32Error();
                if (err == CredApi.ERROR_NOT_FOUND) return;
                throw new Win32Exception(err);
            }
            Log.Info("[Login] Sesión borrada del Administrador de credenciales de Windows.");
        }
    }
}
