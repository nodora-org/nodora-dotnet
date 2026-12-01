using System;
using System.Text.Json;

namespace NodoraEngine
{
    /// <summary>
    /// Bridges the raw P/Invoke surface and the public API: it invokes a native
    /// function that returns a <c>{"data": ...}</c> / <c>{"error": ...}</c> JSON
    /// envelope as an owned C string, frees that string, and unwraps the
    /// envelope into the inner <c>data</c> value.
    /// </summary>
    internal static class Bridge
    {
        internal static JsonElement Call(Func<IntPtr> invoke)
        {
            IntPtr ptr = invoke();
            if (ptr == IntPtr.Zero)
            {
                throw new NodoraException("engine returned a null response");
            }

            string json;
            try
            {
                json = NativeMethods.PtrToStringUtf8(ptr);
            }
            finally
            {
                NativeMethods.NodoraFree(ptr);
            }

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(json);
            }
            catch (JsonException e)
            {
                throw new NodoraException("malformed response from engine: " + e.Message, e);
            }

            using (document)
            {
                JsonElement root = document.RootElement;

                if (root.TryGetProperty("error", out JsonElement error) &&
                    error.ValueKind == JsonValueKind.String)
                {
                    throw new NodoraException(error.GetString());
                }

                if (root.TryGetProperty("data", out JsonElement data))
                {
                    // Clone so the value outlives the JsonDocument we dispose here.
                    return data.Clone();
                }

                throw new NodoraException("malformed response from engine: missing `data` field");
            }
        }

        /// <summary>Like <see cref="Call"/>, for functions that return a handle.</summary>
        internal static long CallForHandle(Func<IntPtr> invoke)
        {
            JsonElement data = Call(invoke);
            if (data.ValueKind != JsonValueKind.Number || !data.TryGetInt64(out long id))
            {
                throw new NodoraException("malformed response from engine: expected a handle");
            }
            return id;
        }
    }
}
