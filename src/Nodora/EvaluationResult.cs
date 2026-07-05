using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NodoraEngine
{
    /// <summary>
    /// The outcome of evaluating a single rule: its named outputs and any
    /// signals it emitted.
    /// </summary>
    public sealed class EvaluationResult
    {
        /// <summary>Named outputs declared by the rule (its <c>out</c> bindings).</summary>
        [JsonPropertyName("outputs")]
        public Dictionary<string, JsonElement> Outputs { get; set; } = new Dictionary<string, JsonElement>();

        /// <summary>Signals emitted during evaluation, in emission order.</summary>
        [JsonPropertyName("emitted_signals")]
        public List<EmittedSignal> EmittedSignals { get; set; } = new List<EmittedSignal>();
    }

    /// <summary>A signal emitted by a rule, with its positional arguments.</summary>
    public sealed class EmittedSignal
    {
        /// <summary>The signal's declared name.</summary>
        [JsonPropertyName("name")]
        public string Name { get; set; }

        /// <summary>The positional arguments passed to <c>emit</c>.</summary>
        [JsonPropertyName("args")]
        public List<JsonElement> Args { get; set; } = new List<JsonElement>();

        /// <summary>
        /// Deserializes the positional argument at <paramref name="index"/> to
        /// <typeparamref name="T"/>, so handlers can read signal arguments without
        /// touching <see cref="JsonElement"/> directly.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">
        /// If <paramref name="index"/> is not a valid argument position.
        /// </exception>
        public T Arg<T>(int index)
        {
            if (index < 0 || index >= Args.Count)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(index),
                    "signal '" + Name + "' has " + Args.Count + " argument(s)");
            }

            return Args[index].Deserialize<T>();
        }
    }
}
