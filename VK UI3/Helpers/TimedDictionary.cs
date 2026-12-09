using System;
using System.Collections.Generic;
using System.Timers;
using Timer = System.Timers.Timer;

namespace VK_UI3.Helpers
{
    public class TimedDictionary<K, V> : IDisposable
    {
        private class TimedValue<T>
        {
            public DateTime LastAccessed { get; private set; }
            public T Value { get; }

            public TimedValue(T value)
            {
                Value = value;
                LastAccessed = DateTime.Now;
            }

            public T GetValueAndUpdateTime(bool updateTime)
            {
                if (updateTime)
                {
                    LastAccessed = DateTime.Now;
                }
                return Value;
            }
        }
        private readonly Timer cleanupTimer;
        private readonly bool updateTime;
        private readonly object _sync = new object();
        private bool _disposed;

        public TimedDictionary(int timeLive = 15000, int checkTime = 1000, bool updateTime = true)
        {
            this.updateTime = updateTime;
            this.timeLive = timeLive;
            cleanupTimer = new Timer(checkTime);
            cleanupTimer.Elapsed += CleanupTimerElapsed;
            cleanupTimer.AutoReset = true;
            cleanupTimer.Start();
        }
        int timeLive;

        private Dictionary<K, TimedValue<V>> dictionary = new Dictionary<K, TimedValue<V>>();

        public void Add(K key, V value)
        {
            dictionary.Add(key, new TimedValue<V>(value));
        }

        public V this[K key]
        {
            get { return dictionary[key].GetValueAndUpdateTime(updateTime); }
        }

        public DateTime GetLastAccessedTime(K key)
        {
            return dictionary[key].LastAccessed;
        }

        private void CleanupTimerElapsed(object sender, ElapsedEventArgs e)
        {
            RemoveOldItems();
        }

        public void RemoveOldItems()
        {
            DateTime currentTime = DateTime.Now;
            List<K> keysToRemove = new List<K>();

            // Таймер чистит словарь из фонового потока — синхронизируем доступ,
            // иначе параллельные Add/Remove/индексатор могут повредить Dictionary.
            lock (_sync)
            {
                foreach (var pair in dictionary)
                {
                    if ((currentTime - pair.Value.LastAccessed).TotalMinutes > timeLive)
                    {
                        keysToRemove.Add(pair.Key);
                    }
                }

                foreach (K key in keysToRemove)
                {
                    dictionary.Remove(key);
                }
            }
        }

        public bool ContainsKey(K key)
        {
            lock (_sync) { return dictionary.ContainsKey(key); }
        }

        public bool Remove(K key)
        {
            lock (_sync) { return dictionary.Remove(key); }
        }

        public int Count
        {
            get { lock (_sync) { return dictionary.Count; } }
        }

        public ICollection<K> Keys
        {
            get { lock (_sync) { return new List<K>(dictionary.Keys); } }
        }

        public void Clear()
        {
            lock (_sync) { dictionary.Clear(); }
        }

        /// <summary>
        /// Останавливает и освобождает внутренний таймер. Без этого таймер
        /// (через подписку <c>Elapsed</c>) удерживал бы экземпляр и не давал его
        /// собрать сборщику мусора — классическая утечка.
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;

            cleanupTimer.Elapsed -= CleanupTimerElapsed;
            cleanupTimer.Stop();
            cleanupTimer.Dispose();

            lock (_sync)
            {
                dictionary.Clear();
            }
        }
    }
}
