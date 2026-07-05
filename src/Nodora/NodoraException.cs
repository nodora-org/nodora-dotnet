using System;

namespace NodoraEngine
{
    /// <summary>
    /// Thrown when the Nodora engine reports an error (for example a compile or
    /// evaluation failure) or when the binding cannot understand the engine's
    /// response.
    /// </summary>
    public sealed class NodoraException : Exception
    {
        public NodoraException(string message)
            : base(message)
        {
        }

        public NodoraException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
