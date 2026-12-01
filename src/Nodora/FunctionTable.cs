using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace NodoraEngine
{
    /// <summary>
    /// The custom functions of an <see cref="Engine"/>, shared with its evaluators.
    /// </summary>
    /// <remarks>
    /// The native side identifies functions by id. Ids are resolved through weak
    /// references, so functions live as long as their engine or any of its
    /// evaluators, and a function that refers to its own engine does not keep it
    /// alive.
    /// </remarks>
    internal sealed class FunctionTable
    {
        /// <summary>The one native callback, for all functions. Must never be collected.</summary>
        internal static readonly NativeMethods.HostFunction Callback = Invoke;

        private static readonly ConcurrentDictionary<long, WeakReference<Entry>> ById =
            new ConcurrentDictionary<long, WeakReference<Entry>>();

        private static long _lastId;

        // What the function called last on this thread threw, until the evaluation
        // that called it has failed because of it.
        [ThreadStatic]
        private static Exception _failure;

        private readonly ConcurrentDictionary<long, Entry> _entries = new ConcurrentDictionary<long, Entry>();

        internal long Add(Func<FunctionArguments, object> function)
        {
            long id = Interlocked.Increment(ref _lastId);
            var entry = new Entry(id, function);
            _entries[id] = entry;
            ById[id] = new WeakReference<Entry>(entry);
            return id;
        }

        internal void Remove(long id)
        {
            _entries.TryRemove(id, out _);
            ById.TryRemove(id, out _);
        }

        /// <summary>Runs an evaluation, adding to its exception what a function threw.</summary>
        internal static T WithFailures<T>(Func<T> evaluation)
        {
            try
            {
                return evaluation();
            }
            catch (NodoraException e) when (_failure != null && e.InnerException == null)
            {
                throw new NodoraException(e.Message, _failure);
            }
            finally
            {
                _failure = null;
            }
        }

        // Nothing may be thrown from here: the caller is native code.
        private static IntPtr Invoke(long id, IntPtr args)
        {
            try
            {
                try
                {
                    return Allocate(Call(id, args));
                }
                catch (Exception e)
                {
                    _failure = e;
                    return Allocate(JsonSerializer.Serialize(new { error = e.Message }));
                }
            }
            catch
            {
                return IntPtr.Zero; // reported by the engine
            }
        }

        private static string Call(long id, IntPtr args)
        {
            if (!ById.TryGetValue(id, out WeakReference<Entry> reference) ||
                !reference.TryGetTarget(out Entry entry))
            {
                throw new NodoraException("function is no longer available");
            }

            object result;
            using (JsonDocument document = JsonDocument.Parse(NativeMethods.PtrToStringUtf8(args)))
            {
                // Cloned, as functions may hold on to their arguments.
                result = entry.Function(new FunctionArguments(document.RootElement.Clone()));
            }

            switch (result)
            {
                case Undefined _:
                    return "{}";
                case Task _:
                    throw new NodoraException("asynchronous functions are not supported");
                default:
                    return "{\"data\":" + JsonSerializer.Serialize(result) + "}";
            }
        }

        private static IntPtr Allocate(string json)
        {
            byte[] bytes = NativeMethods.ToCString(json);
            IntPtr p = NativeMethods.NodoraAlloc(bytes.Length);
            if (p != IntPtr.Zero)
            {
                Marshal.Copy(bytes, 0, p, bytes.Length);
            }
            return p;
        }

        private sealed class Entry
        {
            private readonly long _id;

            internal Entry(long id, Func<FunctionArguments, object> function)
            {
                _id = id;
                Function = function;
            }

            ~Entry()
            {
                ById.TryRemove(_id, out _);
            }

            internal Func<FunctionArguments, object> Function { get; }
        }
    }
}
