using System;
using System.Text.Json;

namespace NodoraEngine
{
    /// <summary>
    /// Entry point for the Nodora engine. Use <see cref="Compile"/> to compile
    /// Nodora source into a reusable <see cref="Ruleset"/>.
    /// </summary>
    public static class Nodora
    {
        /// <summary>
        /// Compiles Nodora source into a <see cref="Ruleset"/> ready to
        /// build evaluators from.
        /// </summary>
        /// <param name="source">The Nodora source to compile.</param>
        /// <exception cref="NodoraException">If the source fails to compile.</exception>
        public static Ruleset Compile(string source)
        {
            byte[] src = NativeMethods.ToCString(source);
            return new Ruleset(Engine.Call(() => NativeMethods.NodoraCompile(src)));
        }

        /// <summary>
        /// Loads a precompiled ruleset (for example the output of
        /// <c>nodora compile</c>) without recompiling the source.
        /// </summary>
        public static Ruleset FromJson(string json)
        {
            if (json == null)
            {
                throw new ArgumentNullException(nameof(json));
            }

            try
            {
                using (var document = JsonDocument.Parse(json))
                {
                    return new Ruleset(document.RootElement.Clone());
                }
            }
            catch (JsonException e)
            {
                throw new NodoraException("malformed ruleset JSON: " + e.Message, e);
            }
        }
    }

    /// <summary>
    /// A compiled Nodora ruleset. Holds the optimized intermediate
    /// representation (NIR) produced by the compiler and can build reusable
    /// <see cref="Evaluator"/> instances from it.
    /// </summary>
    public sealed class Ruleset
    {
        private readonly JsonElement _value;

        internal Ruleset(JsonElement value)
        {
            _value = value;
        }

        /// <summary>The ruleset's compiled representation as a JSON value.</summary>
        public JsonElement AsValue()
        {
            return _value;
        }

        /// <summary>Serializes the compiled ruleset back to JSON.</summary>
        public string ToJson()
        {
            return _value.GetRawText();
        }

        /// <summary>
        /// Builds a reusable evaluator for this ruleset. The returned evaluator
        /// owns a native handle and must be disposed when no longer needed.
        /// </summary>
        public Evaluator CreateEvaluator()
        {
            byte[] rulesetJson = NativeMethods.ToCString(_value.GetRawText());
            JsonElement data = Engine.Call(() => NativeMethods.NodoraNewEvaluator(rulesetJson));

            if (data.ValueKind != JsonValueKind.Number || !data.TryGetInt64(out long id))
            {
                throw new NodoraException("malformed response from engine: expected evaluator handle");
            }

            return new Evaluator(id);
        }
    }
}
