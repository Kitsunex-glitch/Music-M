using System;
using System.Threading;
using System.Threading.Tasks;
using VK_UI3.Services.LyricsRecognition;

namespace VK_UI3.Views.Tasks
{
    /// <summary>
    /// Задача скачивания модели распознавания речи (Whisper) для панели задач.
    /// Прогресс отображается в общей панели задач приложения: <c>Progress</c> — процент (0..100),
    /// <c>total</c> — 100.
    /// </summary>
    public sealed class WhisperModelDownloadTask : TaskAction
    {
        private readonly WhisperModelInfo _model;
        private readonly CancellationTokenSource _cts = new();
        private readonly TaskCompletionSource<bool> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public WhisperModelDownloadTask(WhisperModelInfo model)
            : base(100, $"Модель {model.DisplayName}", $"whisper-model-{model.Id}", $"{model.SizeMegabytes:0} МБ")
        {
            _model = model;

            // Пауза для скачивания модели не поддерживается — задача всегда активна.
            canPause = false;

            // База могла поставить задачу на паузу (если не включено авто-скачивание) —
            // возвращаем её в работу.
            Status = Statuses.Resume;

            _ = RunAsync();
        }

        /// <summary>Модель, которую скачивает задача.</summary>
        public WhisperModelInfo Model => _model;

        /// <summary>Завершение задачи (успех/ошибка/отмена).</summary>
        public Task<bool> Completion => _completion.Task;

        private async Task RunAsync()
        {
            try
            {
                var progress = new Progress<WhisperModelDownloadProgress>(p =>
                {
                    if (p.Fraction >= 0)
                        Progress = (int)Math.Round(p.Fraction * 100);
                });

                await WhisperModelManager.DownloadAsync(_model.Id, progress, _cts.Token).ConfigureAwait(false);

                Progress = 100;
                Status = Statuses.Completed;
                _completion.TrySetResult(true);
            }
            catch (OperationCanceledException)
            {
                Status = Statuses.Cancelled;
                _completion.TrySetCanceled();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[WhisperModelDownloadTask] Ошибка скачивания '{_model.Id}': {ex.Message}");

                Status = Statuses.Error;
                _completion.TrySetException(ex);
            }
        }

        public override void onClick()
        {
            // Клик по задаче ничего не делает.
        }

        public override void Cancel()
        {
            try
            {
                _cts.Cancel();
            }
            catch
            {
                // ignore
            }

            Status = Statuses.Cancelled;
        }

        public override void Pause()
        {
            // Пауза не поддерживается — оставляем задачу активной.
        }

        public override void Resume()
        {
            Status = Statuses.Resume;
        }
    }
}
