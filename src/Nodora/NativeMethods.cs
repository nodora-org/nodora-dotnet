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
    /// <c>nodora_native.dll</c> (Windows), <c>libnodora_native.so</c> (Linux) and
    /// <c>libnodora_native.dylib</c> (macOS). On .NET Core / .NET 5+ the loader
    /// maps the bare name to those file names automatically and resolves them from
    /// the package's <c>runtimes/&lt;rid&gt;/native</c> folder.
    /// </remarks>
    internal static class NativeMethods
    {
        private const string Lib = "nodora_native";

        // All input strings are passed as null-terminated UTF-8 byte buffers so
        // the binding behaves identically on .NET Framework, Mono and modern
        // .NET without relying on UnmanagedType.LPUTF8Str (unavailable on
        // netstandard2.0).

        // Handles are `long long` in C: 64 bits on every platform, so not IntPtr.

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern long NodoraNewEngine();

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void NodoraDestroyEngine(long engine);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr NodoraEngineRegisterFunction(
            long engine, byte[] specJson, long functionId, HostFunction callback);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr NodoraEngineCompile(long engine, byte[] src);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr NodoraEngineCompileWithSchemas(long engine, byte[] src, byte[] schemasJson);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr NodoraEngineNewEvaluator(long engine, byte[] rulesetJson);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr NodoraEvaluate(long id, byte[] ruleName, byte[] inputJson);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void NodoraDestroyEvaluator(long id);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void NodoraFree(IntPtr p);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr NodoraAlloc(long size);

        /// <summary>
        /// Invokes the function registered under <paramref name="functionId"/>.
        /// <paramref name="args"/> is a JSON array owned by the engine; the result
        /// is an envelope allocated with <see cref="NodoraAlloc"/>, which the
        /// engine frees.
        /// </summary>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate IntPtr HostFunction(long functionId, IntPtr args);

        /// <summary>Encodes a managed string as a null-terminated UTF-8 buffer.</summary>
        internal static byte[] ToCString(string value)
        {
            if (value.IndexOf('\0') >= 0)
            {
                // The engine would silently see a truncated string.
                throw new NodoraException("invalid argument: contains a NUL character");
            }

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
