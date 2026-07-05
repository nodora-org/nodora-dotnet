using System;
using System.Runtime.InteropServices;
using System.Text;

namespace NodoraEngine
{
    /// <summary>
    /// P/Invoke declarations for the Nodora native engine (the cgo bridge).
    /// </summary>
    /// <remarks>
    /// The native library is built from the core module's
    /// <c>nodora.org/nodora/bridge</c> package with
    /// <c>go build -buildmode=c-shared</c> and shipped per platform as
    /// <c>nodora.dll</c> (Windows), <c>libnodora.so</c> (Linux) and
    /// <c>libnodora.dylib</c> (macOS). On .NET Core / .NET 5+ the loader maps
    /// the bare name <c>"nodora"</c> to those file names automatically and
    /// resolves them from the package's <c>runtimes/&lt;rid&gt;/native</c> folder.
    /// </remarks>
    internal static class NativeMethods
    {
        private const string Lib = "nodora";

        // All input strings are passed as null-terminated UTF-8 byte buffers so
        // the binding behaves identically on .NET Framework, Mono and modern
        // .NET without relying on UnmanagedType.LPUTF8Str (unavailable on
        // netstandard2.0).

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr NodoraCompile(byte[] src);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr NodoraNewEvaluator(byte[] rulesetJson);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr NodoraEvaluate(long id, byte[] ruleName, byte[] inputJson);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void NodoraDestroyEvaluator(long id);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void NodoraFree(IntPtr p);

        /// <summary>Encodes a managed string as a null-terminated UTF-8 buffer.</summary>
        internal static byte[] ToCString(string value)
        {
            value = value ?? string.Empty;
            int byteCount = Encoding.UTF8.GetByteCount(value);
            var buffer = new byte[byteCount + 1];
            Encoding.UTF8.GetBytes(value, 0, value.Length, buffer, 0);
            buffer[byteCount] = 0; // explicit NUL terminator
            return buffer;
        }

        /// <summary>
        /// Reads a null-terminated UTF-8 C string owned by the native side into a
        /// managed string. Does not free the pointer.
        /// </summary>
        internal static string PtrToStringUtf8(IntPtr ptr)
        {
            if (ptr == IntPtr.Zero)
            {
                return null;
            }

            int len = 0;
            while (Marshal.ReadByte(ptr, len) != 0)
            {
                len++;
            }

            if (len == 0)
            {
                return string.Empty;
            }

            var bytes = new byte[len];
            Marshal.Copy(ptr, bytes, 0, len);
            return Encoding.UTF8.GetString(bytes);
        }
    }
}
