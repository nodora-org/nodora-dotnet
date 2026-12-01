using System;
using System.Runtime.InteropServices;

namespace NodoraEngine
{
    /// <summary>
    /// Owns the native side of an <see cref="Engine"/> or <see cref="Evaluator"/>.
    /// It is released once disposed (or finalized) and no longer in use.
    /// </summary>
    internal sealed class NativeHandle : SafeHandle
    {
        // Not kept in SafeHandle.handle, which is too small on 32-bit platforms.
        private readonly long _id;
        private readonly Action<long> _destroy;

        internal NativeHandle(long id, Action<long> destroy)
            : base(IntPtr.Zero, ownsHandle: true)
        {
            _id = id;
            _destroy = destroy;
            SetHandle(new IntPtr(1));
        }

        public override bool IsInvalid => handle == IntPtr.Zero;

        /// <summary>Keeps the handle from being released until the result is disposed.</summary>
        /// <exception cref="ObjectDisposedException">The handle was disposed.</exception>
        internal Lease Use(string owner, out long id)
        {
            bool added = false;
            try
            {
                DangerousAddRef(ref added);
            }
            catch (ObjectDisposedException)
            {
                throw new ObjectDisposedException(owner);
            }

            id = _id;
            return new Lease(this);
        }

        protected override bool ReleaseHandle()
        {
            _destroy(_id);
            return true;
        }

        internal readonly struct Lease : IDisposable
        {
            private readonly NativeHandle _handle;

            internal Lease(NativeHandle handle)
            {
                _handle = handle;
            }

            public void Dispose()
            {
                _handle.DangerousRelease();
            }
        }
    }
}
