using System;
using System.Text.Json;

namespace NodoraEngine
{
    /// <summary>
    /// A reusable evaluator bound to a compiled <see cref="Ruleset"/>. A single
    /// evaluator can be used to run rules against many different inputs.
    /// </summary>
    /// <remarks>
    /// The evaluator holds a handle into the native engine. Always dispose it
    /// (or wrap it in a <c>using</c> statement) so the native resources are
    /// released. Evaluators are thread-safe, and keep working after their engine
    /// is disposed.
    /// </remarks>
    public sealed class Evaluator : IDisposable
    {
        private readonly NativeHandle _handle;

        // Keeps the functions alive, even if the engine is gone.
        private readonly FunctionTable _functions;

        internal Evaluator(FunctionTable functions, long id)
        {
            _functions = functions;
            _handle = new NativeHandle(id, NativeMethods.NodoraDestroyEvaluator);
        }

        /// <summary>
        /// Evaluates <paramref name="rule"/> against <paramref name="input"/>,
        /// which is serialized to JSON with <see cref="JsonSerializer"/>.
        /// </summary>
        /// <param name="rule">The name of the rule to evaluate.</param>
        /// <param name="input">
        /// Any serializable object describing the rule input. Becomes the
        /// <c>input</c> object visible to the rule. May be <c>null</c>.
        /// </param>
        public EvaluationResult Evaluate(string rule, object input)
        {
            string inputJson = input == null ? "{}" : JsonSerializer.Serialize(input);
            return EvaluateJson(rule, inputJson);
        }

        /// <summary>
        /// Evaluates <paramref name="rule"/> against an input supplied as a
        /// <see cref="JsonElement"/>.
        /// </summary>
        public EvaluationResult Evaluate(string rule, JsonElement input)
        {
            return EvaluateJson(rule, input.GetRawText());
        }

        /// <summary>
        /// Evaluates <paramref name="rule"/> against an input supplied as a raw
        /// JSON string.
        /// </summary>
        /// <exception cref="NodoraException">
        /// The evaluation fails. If a custom function threw an exception, it is the
        /// <see cref="Exception.InnerException"/>.
        /// </exception>
        public EvaluationResult EvaluateJson(string rule, string inputJson)
        {
            if (rule == null)
            {
                throw new ArgumentNullException(nameof(rule));
            }

            byte[] ruleC = NativeMethods.ToCString(rule);
            byte[] inputC = NativeMethods.ToCString(inputJson ?? "{}");

            JsonElement data;
            using (_handle.Use(nameof(Evaluator), out long id))
            {
                data = FunctionTable.WithFailures(
                    () => Bridge.Call(() => NativeMethods.NodoraEvaluate(id, ruleC, inputC)));
            }
            GC.KeepAlive(_functions);

            try
            {
                EvaluationResult result = JsonSerializer.Deserialize<EvaluationResult>(data.GetRawText());
                return result ?? new EvaluationResult();
            }
            catch (JsonException e)
            {
                throw new NodoraException("malformed response from engine: " + e.Message, e);
            }
        }

        /// <summary>
        /// Releases the native handle, once evaluations in progress have finished.
        /// </summary>
        public void Dispose()
        {
            _handle.Dispose();
        }
    }
}
