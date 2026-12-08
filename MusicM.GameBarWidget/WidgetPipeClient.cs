using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MusicM.GameBarWidget
{
    /// <summary>
    /// Клиент именованного канала (Named Pipe) со стороны виджета Game Bar.
    ///
    /// ПОЧЕМУ NAMED PIPE, А НЕ APPSERVICE:
    ///  - AppService-сервер обязан быть UWP-фоновым IBackgroundTask, а его фоновая
    ///    активация идёт в ОТДЕЛЬНОМ процессе от UI-процесса Game Bar. Статическое
    ///    соединение между процессами не разделяется, поэтому кнопки виджета не
    ///    отправляли команды.
    ///  - Named Pipe работает между любыми процессами и позволяет виджету держать
    ///    ОДНО постоянное соединение прямо в своём UI-процессе.
    ///
    /// Виджет — КЛИЕНТ: при активации окна он подключается к серверу, который
    /// поднимает основное приложение WinUI 3 (всегда запущено). Протокол —
    /// построчный JSON (UTF-8), одно сообщение = одна строка, завершённая '\n'.
    /// </summary>
    public sealed class WidgetPipeClient : IDisposable
    {
        /// <summary>Имя канала. Должно совпадать с GameBarIntegrationService.PipeName.</summary>
        public const string PipeName = "MusicM_GameBarWidget";

        private NamedPipeClientStream _pipe;
        private StreamWriter _writer;
        private readonly object _connLock = new object();
        private CancellationTokenSource _cts;

        /// <summary>Есть ли активное соединение с основным приложением.</summary>
        public bool IsConnected
        {
            get
            {
                lock (_connLock)
                {
                    return _writer != null;
                }
            }
        }

        /// <summary>
        /// Вызывается при получении статуса (строки JSON) от основного приложения.
        /// Маршалинг в UI-поток выполняет подписчик (см. WidgetApp).
        /// </summary>
        public event Action<string> StatusReceived;

        /// <summary>
        /// Запускает фоновый цикл подключения/переподключения к серверу основного
        /// приложения. Безопасно вызывать из UI-потока при активации виджета.
        /// </summary>
        public void Start()
        {
            if (_cts != null)
                return;
            _cts = new CancellationTokenSource();
            _ = Task.Run(() => ConnectLoopAsync(_cts.Token));
        }

        /// <summary>
        /// Бесконечный цикл: подключаемся к каналу, читаем статусы до разрыва,
        /// затем переподключаемся. Это делает связь устойчивой к перезапуску
        /// основного приложения или Game Bar.
        /// </summary>
        private async Task ConnectLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                NamedPipeClientStream pipe = null;
                try
                {
                    pipe = new NamedPipeClientStream(
                        ".",
                        PipeName,
                        PipeDirection.InOut,
                        PipeOptions.Asynchronous);

                    // Небольшой таймаут: если сервер ещё не поднялся — повторим позже.
                    await pipe.ConnectAsync(2000, token).ConfigureAwait(false);

                    WidgetLog.Info("PipeClient: подключился к основному приложению");

                    SetConnection(pipe);

                    using (var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, leaveOpen: true))
                    {
                        while (!token.IsCancellationRequested)
                        {
                            string line;
                            try
                            {
                                line = await reader.ReadLineAsync().ConfigureAwait(false);
                            }
                            catch (Exception)
                            {
                                break;
                            }

                            if (line == null)
                                break; // Сервер закрыл соединение.

                            if (string.IsNullOrWhiteSpace(line))
                                continue;

                            try { StatusReceived?.Invoke(line); }
                            catch { /* обработчик не должен ронять цикл */ }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    // Сервер недоступен (приложение не запущено) — повторим подключение.
                    WidgetLog.Info("PipeClient: connect failed: " + ex.GetType().Name + ": " + ex.Message);
                }
                finally
                {
                    ClearConnection();
                    try { pipe?.Dispose(); } catch { /* ignore */ }
                }

                // Пауза перед повторным подключением.
                try { await Task.Delay(1000, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }

        private void SetConnection(NamedPipeClientStream pipe)
        {
            lock (_connLock)
            {
                try { _writer?.Dispose(); } catch { /* ignore */ }
                _pipe = pipe;
                _writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
            }
        }

        private void ClearConnection()
        {
            lock (_connLock)
            {
                try { _writer?.Dispose(); } catch { /* ignore */ }
                _writer = null;
                _pipe = null;
            }
        }

        /// <summary>
        /// Отправляет команду управления плееру одной JSON-строкой.
        /// Формат: {"command":"TogglePlayPause"} и т.п.
        /// </summary>
        public void SendCommand(string command)
        {
            // Экранирование строки команды (значения фиксированные, но безопасность).
            string json = "{\"command\":\"" + command.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}";
            WriteLine(json);
        }

        /// <summary>
        /// Отправляет команду с числовым значением (например, Seek/SetVolume).
        /// Значение сериализуется инвариантно (точка как разделитель), чтобы
        /// сервер мог разобрать его независимо от локали.
        /// </summary>
        public void SendCommand(string command, double value)
        {
            string escaped = command.Replace("\\", "\\\\").Replace("\"", "\\\"");
            string json = "{\"command\":\"" + escaped + "\",\"value\":" +
                          value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}";
            WriteLine(json);
        }

        /// <summary>Пишет готовую JSON-строку в канал (с блокировкой соединения).</summary>
        private void WriteLine(string json)
        {
            lock (_connLock)
            {
                if (_writer == null)
                    return; // Нет соединения — команда не отправляется.
                try
                {
                    _writer.WriteLine(json);
                }
                catch (Exception)
                {
                    // Соединение оборвалось — сбрасываем, цикл переподключится.
                    try { _writer?.Dispose(); } catch { /* ignore */ }
                    _writer = null;
                }
            }
        }

        public void Dispose()
        {
            try { _cts?.Cancel(); } catch { /* ignore */ }
            ClearConnection();
            try { _cts?.Dispose(); } catch { /* ignore */ }
            _cts = null;
        }
    }
}
