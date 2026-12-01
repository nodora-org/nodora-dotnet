using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.Json;

namespace NodoraEngine
{
    /// <summary>The positional arguments of a call to a custom function.</summary>
    public sealed class FunctionArguments : IReadOnlyList<JsonElement>
    {
        private readonly JsonElement _values;

        internal FunctionArguments(JsonElement values)
        {
            _values = values;
        }

        /// <summary>
        /// The number of arguments. Optional ones that were left out at the end do
        /// not count.
        /// </summary>
        public int Count => _values.GetArrayLength();

        /// <summary>The argument at <paramref name="index"/> as a JSON value.</summary>
        /// <exception cref="ArgumentOutOfRangeException">There is no such argument.</exception>
        public JsonElement this[int index]
        {
            get
            {
                if (index < 0 || index >= Count)
                {
                    throw new ArgumentOutOfRangeException(nameof(index), "got " + Count + " argument(s)");
                }
                return _values[index];
            }
        }

        /// <summary>Reads the argument at <paramref name="index"/>.</summary>
        /// <exception cref="ArgumentOutOfRangeException">There is no such argument.</exception>
        /// <exception cref="NodoraException">
        /// The argument cannot be read as <typeparamref name="T"/>.
        /// </exception>
        public T Get<T>(int index)
        {
            JsonElement value = this[index];
            try
            {
                return value.Deserialize<T>();
            }
            catch (JsonException e)
            {
                throw new NodoraException("argument " + index + ": " + e.Message, e);
            }
        }

        /// <summary>
        /// Like <see cref="Get{T}"/>, but returns the default value of
        /// <typeparamref name="T"/> if the argument was left out.
        /// </summary>
        /// <exception cref="NodoraException">
        /// The argument cannot be read as <typeparamref name="T"/>.
        /// </exception>
        public T GetOrDefault<T>(int index)
        {
            return index >= Count ? default : Get<T>(index);
        }

        public IEnumerator<JsonElement> GetEnumerator()
        {
            return _values.EnumerateArray().GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }

    /// <summary>
    /// Returned by a custom function to produce <c>undefined</c> rather than
    /// <c>null</c>.
    /// </summary>
    public sealed class Undefined
    {
        private Undefined()
        {
        }

        /// <summary>The only instance.</summary>
        public static Undefined Value { get; } = new Undefined();
    }
}
