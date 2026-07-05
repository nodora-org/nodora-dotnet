using System;
using System.Collections.Generic;

namespace NodoraEngine
{
    /// <summary>
    /// Routes the signals emitted by an evaluation to handlers subscribed by
    /// signal name, so callers can react to specific signals without hand-rolling
    /// a switch over <see cref="EvaluationResult.EmittedSignals"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A dispatcher is reusable across evaluations: register handlers once, then
    /// call <see cref="Dispatch(EvaluationResult)"/> for each result. Handlers run
    /// synchronously in registration order; name-specific handlers run before
    /// catch-all handlers registered with <see cref="OnAny"/>.
    /// </para>
    /// <para>
    /// Dispatch is intentionally synchronous. A signal decides the <em>decision</em>
    /// path (evaluation outputs are already returned before you dispatch) so
    /// handlers should stay fast. For a slow or best-effort effect (sending an
    /// email, calling a webhook), have the handler hand the work off to a queue or
    /// outbox and return immediately, rather than blocking here.
    /// </para>
    /// </remarks>
    public sealed class SignalDispatcher
    {
        private readonly Dictionary<string, List<Action<EmittedSignal>>> _handlers =
            new Dictionary<string, List<Action<EmittedSignal>>>();
        private readonly List<Action<EmittedSignal>> _anyHandlers =
            new List<Action<EmittedSignal>>();

        /// <summary>
        /// Subscribes <paramref name="handler"/> to signals named
        /// <paramref name="name"/>.
        /// </summary>
        /// <returns>
        /// A token that removes this subscription when disposed, so you can
        /// unsubscribe without keeping a reference to the delegate.
        /// </returns>
        public IDisposable On(string name, Action<EmittedSignal> handler)
        {
            if (name == null)
            {
                throw new ArgumentNullException(nameof(name));
            }
            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            if (!_handlers.TryGetValue(name, out List<Action<EmittedSignal>> list))
            {
                list = new List<Action<EmittedSignal>>();
                _handlers[name] = list;
            }
            list.Add(handler);

            return new Subscription(() => list.Remove(handler));
        }

        /// <summary>
        /// Subscribes <paramref name="handler"/> to every emitted signal,
        /// regardless of name. Useful for logging, tracing, or a default branch.
        /// </summary>
        /// <returns>A token that removes this subscription when disposed.</returns>
        public IDisposable OnAny(Action<EmittedSignal> handler)
        {
            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            _anyHandlers.Add(handler);
            return new Subscription(() => _anyHandlers.Remove(handler));
        }

        /// <summary>
        /// Delivers each signal in <paramref name="result"/> to its subscribed
        /// handlers, in emission order.
        /// </summary>
        /// <returns>The number of handler invocations that ran.</returns>
        public int Dispatch(EvaluationResult result)
        {
            if (result == null)
            {
                throw new ArgumentNullException(nameof(result));
            }

            int handled = 0;
            foreach (EmittedSignal signal in result.EmittedSignals)
            {
                if (signal.Name != null &&
                    _handlers.TryGetValue(signal.Name, out List<Action<EmittedSignal>> list))
                {
                    // Snapshot so a handler may unsubscribe during dispatch.
                    foreach (Action<EmittedSignal> handler in list.ToArray())
                    {
                        handler(signal);
                        handled++;
                    }
                }

                foreach (Action<EmittedSignal> handler in _anyHandlers.ToArray())
                {
                    handler(signal);
                    handled++;
                }
            }

            return handled;
        }

        private sealed class Subscription : IDisposable
        {
            private Action _unsubscribe;

            internal Subscription(Action unsubscribe)
            {
                _unsubscribe = unsubscribe;
            }

            public void Dispose()
            {
                Action unsubscribe = _unsubscribe;
                _unsubscribe = null;
                unsubscribe?.Invoke();
            }
        }
    }
}
