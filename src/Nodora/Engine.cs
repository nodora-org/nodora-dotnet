using System;
using System.Collections.Generic;
using System.Text.Json;

namespace NodoraEngine
{
    /// <summary>
    /// Compiles and evaluates rulesets, with the built-in functions and the custom
    /// functions registered in it, which other engines do not see. Most
    /// applications need a single engine.
    /// </summary>
    /// <remarks>
    /// The engine holds a native handle, which is released when it is disposed.
    /// Engines are thread-safe.
    /// </remarks>
    public sealed class Engine : IDisposable
    {
        private readonly FunctionTable _functions = new FunctionTable();
        private readonly NativeHandle _handle;

        /// <summary>Creates an engine that has the built-in functions.</summary>
        public Engine()
        {
            _handle = new NativeHandle(NativeMethods.NodoraNewEngine(), NativeMethods.NodoraDestroyEngine);
        }

        /// <summary>Compiles Nodora source.</summary>
        /// <exception cref="NodoraException">The source fails to compile.</exception>
        public Ruleset Compile(string source)
        {
            return Compile(source, null);
        }

        /// <summary>
        /// Compiles Nodora source with the schemas its rules declare their input with
        /// (<c>rule R for Applicant { ... }</c>).
        /// </summary>
        /// <example>
        /// <code>
        /// var schemas = new Dictionary&lt;string, string&gt; { ["app.schema"] = "Applicant { age: number }" };
        /// var ruleset = engine.Compile("rule R for Applicant { out ok = input.age >= 18 }", schemas);
        /// </code>
        /// </example>
        /// <param name="source">The Nodora source.</param>
        /// <param name="schemas">
        /// Schema sources by name, which appears in error messages. May be
        /// <c>null</c> or empty.
        /// </param>
        /// <exception cref="ArgumentException">A schema source is <c>null</c>.</exception>
        /// <exception cref="NodoraException">The source or a schema fails to compile.</exception>
        public Ruleset Compile(string source, IReadOnlyDictionary<string, string> schemas)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            byte[] src = NativeMethods.ToCString(source);
            byte[] schemasJson = schemas == null || schemas.Count == 0
                ? null
                : NativeMethods.ToCString(SchemasJson(schemas));
            using (_handle.Use(nameof(Engine), out long id))
            {
                return new Ruleset(Bridge.Call(
                    () => NativeMethods.NodoraEngineCompileWithSchemas(id, src, schemasJson)));
            }
        }

        private static string SchemasJson(IReadOnlyDictionary<string, string> schemas)
        {
            foreach (KeyValuePair<string, string> schema in schemas)
            {
                if (schema.Value == null)
                {
                    throw new ArgumentException($"schema \"{schema.Key}\" is null", nameof(schemas));
                }
            }
            return JsonSerializer.Serialize(schemas);
        }

        /// <summary>
        /// Builds a reusable evaluator for <paramref name="ruleset"/>, which must be
        /// disposed when no longer needed. It calls the functions of this engine,
        /// whichever engine compiled the ruleset.
        /// </summary>
        /// <exception cref="NodoraException">The ruleset is malformed.</exception>
        public Evaluator CreateEvaluator(Ruleset ruleset)
        {
            if (ruleset == null)
            {
                throw new ArgumentNullException(nameof(ruleset));
            }

            byte[] json = NativeMethods.ToCString(ruleset.ToJson());
            using (_handle.Use(nameof(Engine), out long id))
            {
                return new Evaluator(
                    _functions,
                    Bridge.CallForHandle(() => NativeMethods.NodoraEngineNewEvaluator(id, json)));
            }
        }

        /// <summary>
        /// Registers a custom function that rulesets can call. Register functions
        /// before compiling the rulesets that use them.
        /// </summary>
        /// <param name="spec">The function's name and signature.</param>
        /// <param name="function">
        /// The implementation. It is called on the thread that evaluates the rule,
        /// possibly on several threads at once. The result is serialized to JSON and
        /// is not checked against the declared type; return <see cref="Undefined"/>
        /// for <c>undefined</c>.
        /// </param>
        /// <returns>This engine.</returns>
        /// <exception cref="NodoraException">
        /// The engine already has a function of that name, including a built-in one.
        /// </exception>
        public Engine Register(FunctionSpec spec, Func<FunctionArguments, object> function)
        {
            if (spec == null)
            {
                throw new ArgumentNullException(nameof(spec));
            }
            if (function == null)
            {
                throw new ArgumentNullException(nameof(function));
            }

            byte[] json = NativeMethods.ToCString(spec.ToJson());
            using (_handle.Use(nameof(Engine), out long id))
            {
                long functionId = _functions.Add(function);
                try
                {
                    Bridge.Call(() => NativeMethods.NodoraEngineRegisterFunction(
                        id, json, functionId, FunctionTable.Callback));
                }
                catch
                {
                    _functions.Remove(functionId);
                    throw;
                }
            }
            return this;
        }

        /// <summary>
        /// Registers a custom function whose signature is that of
        /// <paramref name="function"/>. Parameters of a nullable value type, such as
        /// <c>int?</c>, are optional.
        /// </summary>
        /// <param name="ns">The namespace, or an empty string for none.</param>
        /// <param name="name">The name.</param>
        /// <param name="function">The implementation.</param>
        /// <returns>This engine.</returns>
        /// <exception cref="ArgumentException"><paramref name="function"/> is asynchronous.</exception>
        /// <exception cref="NodoraException">
        /// The engine already has a function of that name, including a built-in one.
        /// </exception>
        public Engine Register<TResult>(string ns, string name, Func<TResult> function)
        {
            return Register(FunctionSpec.Of(ns, name, function), args => function());
        }

        /// <inheritdoc cref="Register{TResult}(string, string, Func{TResult})"/>
        public Engine Register<T1, TResult>(string ns, string name, Func<T1, TResult> function)
        {
            return Register(FunctionSpec.Of(ns, name, function), args => function(args.GetOrDefault<T1>(0)));
        }

        /// <inheritdoc cref="Register{TResult}(string, string, Func{TResult})"/>
        public Engine Register<T1, T2, TResult>(string ns, string name, Func<T1, T2, TResult> function)
        {
            return Register(
                FunctionSpec.Of(ns, name, function),
                args => function(args.GetOrDefault<T1>(0), args.GetOrDefault<T2>(1)));
        }

        /// <inheritdoc cref="Register{TResult}(string, string, Func{TResult})"/>
        public Engine Register<T1, T2, T3, TResult>(string ns, string name, Func<T1, T2, T3, TResult> function)
        {
            return Register(
                FunctionSpec.Of(ns, name, function),
                args => function(
                    args.GetOrDefault<T1>(0), args.GetOrDefault<T2>(1), args.GetOrDefault<T3>(2)));
        }

        /// <inheritdoc cref="Register{TResult}(string, string, Func{TResult})"/>
        public Engine Register<T1, T2, T3, T4, TResult>(
            string ns, string name, Func<T1, T2, T3, T4, TResult> function)
        {
            return Register(
                FunctionSpec.Of(ns, name, function),
                args => function(
                    args.GetOrDefault<T1>(0), args.GetOrDefault<T2>(1),
                    args.GetOrDefault<T3>(2), args.GetOrDefault<T4>(3)));
        }

        /// <summary>
        /// Releases the native handle. Evaluators created by this engine keep working.
        /// </summary>
        public void Dispose()
        {
            _handle.Dispose();
        }
    }
}
