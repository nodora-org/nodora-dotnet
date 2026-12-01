using System;
using System.Collections.Generic;
using System.Linq;

namespace NodoraEngine
{
    /// <summary>The type of a parameter or result of a <see cref="FunctionSpec"/>.</summary>
    public sealed class NodoraType : IEquatable<NodoraType>
    {
        private readonly string _name;

        private NodoraType(string name)
        {
            _name = name;
        }

        public static NodoraType String { get; } = new NodoraType("string");

        public static NodoraType Number { get; } = new NodoraType("number");

        public static NodoraType Bool { get; } = new NodoraType("bool");

        public static NodoraType Object { get; } = new NodoraType("object");

        public static NodoraType Any { get; } = new NodoraType("any");

        /// <summary>An array of <paramref name="element"/>.</summary>
        public static NodoraType ArrayOf(NodoraType element)
        {
            if (element == null)
            {
                throw new ArgumentNullException(nameof(element));
            }
            return new NodoraType("array<" + element + ">");
        }

        /// <summary>Any one of <paramref name="types"/>.</summary>
        public static NodoraType AnyOf(params NodoraType[] types)
        {
            if (types == null || types.Contains(null))
            {
                throw new ArgumentNullException(nameof(types));
            }
            if (types.Length == 0)
            {
                throw new ArgumentException("no types given", nameof(types));
            }
            return new NodoraType(string.Join("|", types.Select(t => t._name)));
        }

        /// <summary>
        /// The type of the JSON that <paramref name="type"/> is serialized to, or
        /// <see cref="Any"/> if that is not certain.
        /// </summary>
        internal static NodoraType From(Type type)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;

            if (type == typeof(byte[]))
            {
                return String; // base64
            }
            if (type.IsArray && type.GetArrayRank() == 1)
            {
                return ArrayOf(From(type.GetElementType()));
            }
            if (type.IsGenericType)
            {
                Type definition = type.GetGenericTypeDefinition();
                Type[] args = type.GetGenericArguments();
                if (definition == typeof(List<>) || definition == typeof(IList<>) ||
                    definition == typeof(IReadOnlyList<>) || definition == typeof(ICollection<>) ||
                    definition == typeof(IReadOnlyCollection<>) || definition == typeof(IEnumerable<>))
                {
                    return ArrayOf(From(args[0]));
                }
                if (definition == typeof(Dictionary<,>) || definition == typeof(IDictionary<,>) ||
                    definition == typeof(IReadOnlyDictionary<,>))
                {
                    return Object;
                }
                return Any;
            }
            if (type.IsEnum)
            {
                return Any; // a number or a string, depending on its converter
            }

            switch (Type.GetTypeCode(type))
            {
                case TypeCode.Boolean:
                    return Bool;
                case TypeCode.SByte:
                case TypeCode.Byte:
                case TypeCode.Int16:
                case TypeCode.UInt16:
                case TypeCode.Int32:
                case TypeCode.UInt32:
                case TypeCode.Int64:
                case TypeCode.UInt64:
                case TypeCode.Single:
                case TypeCode.Double:
                case TypeCode.Decimal:
                    return Number;
                case TypeCode.Char:
                case TypeCode.String:
                case TypeCode.DateTime:
                    return String;
            }
            if (type == typeof(Guid) || type == typeof(DateTimeOffset) || type == typeof(Uri))
            {
                return String;
            }
            return Any;
        }

        public bool Equals(NodoraType other)
        {
            return other != null && _name == other._name;
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as NodoraType);
        }

        public override int GetHashCode()
        {
            return _name.GetHashCode();
        }

        /// <summary>For example <c>array&lt;string|number&gt;</c>.</summary>
        public override string ToString()
        {
            return _name;
        }
    }
}
