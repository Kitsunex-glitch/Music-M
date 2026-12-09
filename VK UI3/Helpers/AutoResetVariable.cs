using System;
using System.Threading;

namespace VK_UI3.Helpers
{
    public class AutoResetVariable<T> : IDisposable
    {
        private T _value;
        private readonly Timer _timer;
        private bool _disposed;

        public T Value
        {
            get { return _value; }
            set
            {
                _value = value;
                if (!_disposed)
                    _timer.Change(15000, Timeout.Infinite);
            }
        }

        public AutoResetVariable()
        {
            _timer = new Timer(_ => _value = default(T), null, Timeout.Infinite, Timeout.Infinite);
        }

        /// <summary>
        /// Останавливает и освобождает внутренний <see cref="Timer"/>. Без этого
        /// таймер удерживал бы экземпляр (через callback) и не давал его собрать.
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
            _timer.Dispose();
        }
    }

}
