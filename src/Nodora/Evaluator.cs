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
    /// released.
    /// </remarks>
    public sealed class Evaluator : IDisposable
    {
        private long _id;
        private bool _disposed;

        internal Evaluator(long id)
        {
            _id = id;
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
        public EvaluationResult EvaluateJson(string rule, string inputJson)
        {
            if (rule == null)
            {
                throw new ArgumentNullException(nameof(rule));
            }
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(Evaluator));
            }

            byte[] ruleC = NativeMethods.ToCString(rule);
            byte[] inputC = NativeMethods.ToCString(inputJson ?? "{}");

            JsonElement data = Engine.Call(() => NativeMethods.NodoraEvaluate(_id, ruleC, inputC));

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

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            NativeMethods.NodoraDestroyEvaluator(_id);
            GC.SuppressFinalize(this);
        }

        ~Evaluator()
        {
            // Release the native handle even if Dispose was not called.
            if (!_disposed)
            {
                NativeMethods.NodoraDestroyEvaluator(_id);
            }
        }
    }
}
