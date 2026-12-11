using System;
using System.Text.Json;

namespace NodoraEngine
{
    /// <summary>
    /// A compiled Nodora ruleset. Holds the optimized intermediate
    /// representation (NIR) produced by <see cref="O:NodoraEngine.Engine.Compile"/>, and is
    /// evaluated with <see cref="Engine.CreateEvaluator"/>.
    /// </summary>
    /// <remarks>
    /// A ruleset refers to functions by name. Their implementations are those of
    /// the engine it is evaluated with. Rulesets are immutable and thread-safe.
    /// </remarks>
    public sealed class Ruleset
    {
        private readonly JsonElement _value;

        internal Ruleset(JsonElement value)
        {
            _value = value;
        }

        /// <summary>
        /// Loads a precompiled ruleset (for example the output of
        /// <c>nodora compile</c>) without recompiling the source.
        /// </summary>
        /// <exception cref="NodoraException"><paramref name="json"/> is not valid JSON.</exception>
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
    }
}
