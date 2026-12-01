using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;

namespace NodoraEngine
{
    /// <summary>
    /// The name and signature of a custom function, see
    /// <see cref="Engine.Register(FunctionSpec, Func{FunctionArguments, object})"/>.
    /// </summary>
    public sealed class FunctionSpec
    {
        /// <summary>A function that rulesets call as <c>name(...)</c>.</summary>
        public FunctionSpec(string name)
            : this(string.Empty, name)
        {
        }

        /// <summary>A function that rulesets call as <c>ns::name(...)</c>.</summary>
        public FunctionSpec(string ns, string name)
        {
            Namespace = ns ?? throw new ArgumentNullException(nameof(ns));
            Name = name ?? throw new ArgumentNullException(nameof(name));
        }

        /// <summary>The namespace, empty if there is none.</summary>
        public string Namespace { get; }

        /// <summary>The name, without the namespace.</summary>
        public string Name { get; }

        /// <summary>The parameters, in order.</summary>
        public IList<FunctionParameter> Parameters { get; } = new List<FunctionParameter>();

        /// <summary>The type of the result, <see cref="NodoraType.Any"/> by default.</summary>
        public NodoraType ReturnType { get; set; } = NodoraType.Any;

        internal static FunctionSpec Of(string ns, string name, Delegate function)
        {
            if (function == null)
            {
                throw new ArgumentNullException(nameof(function));
            }

            // The type arguments of the Func, as a delegate may be bound to a method
            // whose own parameters differ.
            Type[] types = function.GetType().GetGenericArguments();
            Type result = types[types.Length - 1];
            if (typeof(Task).IsAssignableFrom(result) ||
                result.FullName.StartsWith("System.Threading.Tasks.ValueTask", StringComparison.Ordinal))
            {
                throw new ArgumentException("asynchronous functions are not supported", nameof(function));
            }

            // Only used to name the parameters. Static methods may be bound to their
            // first argument, so count from the end.
            ParameterInfo[] infos = function.Method.GetParameters();
            int skip = infos.Length - (types.Length - 1);

            var spec = new FunctionSpec(ns, name) { ReturnType = NodoraType.From(result) };
            for (int i = 0; i < types.Length - 1; i++)
            {
                string parameter = i + skip >= 0 ? infos[i + skip].Name : null;
                spec.Parameters.Add(new FunctionParameter(
                    string.IsNullOrEmpty(parameter) ? "arg" + i : parameter,
                    NodoraType.From(types[i]))
                {
                    IsOptional = Nullable.GetUnderlyingType(types[i]) != null,
                });
            }
            return spec;
        }

        internal string ToJson()
        {
            return JsonSerializer.Serialize(new
            {
                @namespace = Namespace,
                name = Name,
                returnType = (ReturnType ?? NodoraType.Any).ToString(),
                args = Parameters.Select(p => new
                {
                    name = p.Name,
                    type = p.Type.ToString(),
                    required = !p.IsOptional,
                }),
            });
        }
    }

    /// <summary>A parameter of a custom function.</summary>
    public sealed class FunctionParameter
    {
        /// <summary>Creates a required parameter.</summary>
        public FunctionParameter(string name, NodoraType type)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Type = type ?? throw new ArgumentNullException(nameof(type));
        }

        /// <summary>The name, used in error messages.</summary>
        public string Name { get; }

        /// <summary>The type the compiler checks arguments against.</summary>
        public NodoraType Type { get; }

        /// <summary>
        /// Whether the argument may be left out. If a required argument is
        /// undefined, the function is not called and its result is undefined.
        /// </summary>
        public bool IsOptional { get; set; }
    }
}
