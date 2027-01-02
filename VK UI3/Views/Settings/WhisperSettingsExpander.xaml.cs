using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using VK_UI3.Services.LyricsRecognition;
using VK_UI3.Views.Tasks;

namespace VK_UI3.Views.Settings
{
    /// <summary>
    /// Раздел настроек «ИИ-распознавание текста песни»: выбор модели Whisper,
    /// её скачивание/удаление и очистка кэша распознанного текста.
    /// <para>
    /// Скачивание идёт через общую панель задач приложения
    /// (<see cref="WhisperModelDownloadTask"/>) — с прогрессом, отменой и уведомлением.
    /// </para>
    /// </summary>
    public sealed partial class WhisperSettingsExpander : Expander
    {
        private bool _isApplyingSelection;
        private WhisperModelDownloadTask _downloadTask;

        public WhisperSettingsExpander()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _isApplyingSelection = true;
            GpuToggle.IsOn = WhisperModelManager.UseGpu;
            _isApplyingSelection = false;

            PopulateModels();
            UpdateUi();
        }

        private void GpuToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isApplyingSelection)
                return;

            WhisperModelManager.UseGpu = GpuToggle.IsOn;
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            DetachDownloadTask();
        }

        private void PopulateModels()
        {
            ModelCombo.Items.Clear();

            foreach (var model in WhisperModelCatalog.Models)
                ModelCombo.Items.Add(model.DisplayName);

            var selectedId = WhisperModelManager.SelectedModelId;
            var selectedIndex = 0;

            for (int i = 0; i < WhisperModelCatalog.Models.Count; i++)
            {
                if (string.Equals(WhisperModelCatalog.Models[i].Id, selectedId, StringComparison.OrdinalIgnoreCase))
                {
                    selectedIndex = i;
                    break;
                }
            }

            _isApplyingSelection = true;
            ModelCombo.SelectedIndex = selectedIndex;
            _isApplyingSelection = false;
        }

        private WhisperModelInfo GetSelectedModel()
        {
            var index = ModelCombo?.SelectedIndex ?? -1;
            if (index < 0 || index >= WhisperModelCatalog.Models.Count)
                return null;

            return WhisperModelCatalog.Models[index];
        }

        private bool IsDownloading => _downloadTask != null;

        private void UpdateUi()
        {
            var model = GetSelectedModel();
            if (model == null)
                return;

            ModelDescription.Text = model.Description;

            var installed = WhisperModelManager.IsInstalled(model.Id);

            if (!IsDownloading)
            {
                if (installed)
                {
                    var sizeMb = WhisperModelManager.GetInstalledSize(model.Id) / 1024.0 / 1024.0;
                    ModelStatus.Text = $"Модель скачана ({sizeMb:0} МБ).";
                }
                else
                {
                    ModelStatus.Text = $"Модель не скачана — потребуется {model.SizeMegabytes:0} МБ.";
                }
            }

            DownloadButton.IsEnabled = !IsDownloading;
            DownloadButton.Content = installed ? "Скачать заново" : "Скачать модель";
            DeleteButton.IsEnabled = installed && !IsDownloading;

            var totalMb = WhisperModelManager.GetTotalInstalledSize() / 1024.0 / 1024.0;
            var cacheMb = LyricsRecognitionCache.GetCacheSizeBytes() / 1024.0 / 1024.0;

            TotalSizeText.Text = $"Занято моделями: {totalMb:0.0} МБ · кэш распознанного текста: {cacheMb:0.0} МБ";
        }

        private void ModelCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isApplyingSelection)
                return;

            var model = GetSelectedModel();
            if (model == null)
                return;

            WhisperModelManager.SelectedModelId = model.Id;
            UpdateUi();
        }

        private async void DownloadButton_Click(object sender, RoutedEventArgs e)
        {
            if (IsDownloading)
                return;

            var model = GetSelectedModel();
            if (model == null)
                return;

            // Скачивание показывается в общей панели задач приложения.
            var task = new WhisperModelDownloadTask(model);
            _downloadTask = task;

            task.ProgressChanged += OnDownloadProgressChanged;
            task.StatusChanged += OnDownloadStatusChanged;

            DownloadProgress.Value = 0;
            DownloadProgress.Visibility = Visibility.Visible;
            ModelStatus.Text = "Скачивание…";
            UpdateUi();

            try
            {
                await task.Completion;
                ModelStatus.Text = "Модель скачана.";
            }
            catch (OperationCanceledException)
            {
                ModelStatus.Text = "Скачивание отменено.";
            }
            catch (Exception ex)
            {
                ModelStatus.Text = "Ошибка скачивания: " + ex.Message;
            }
            finally
            {
                DetachDownloadTask();
                DownloadProgress.Visibility = Visibility.Collapsed;
                UpdateUi();
            }
        }

        private void OnDownloadProgressChanged(object sender, ProgressEventArgs e)
        {
            if (sender is not WhisperModelDownloadTask task)
                return;

            var model = task.Model;
            var receivedMb = model.SizeMegabytes * (e.Processed / 100.0);

            DownloadProgress.Value = e.Processed;
            ModelStatus.Text = $"Скачивание… {receivedMb:0} / {model.SizeMegabytes:0} МБ ({e.Processed}%)";
        }

        private void OnDownloadStatusChanged(object sender, StatusChangedEventArgs e)
        {
            if (e.Status == Statuses.Error)
                ModelStatus.Text = "Ошибка скачивания модели.";
            else if (e.Status == Statuses.Cancelled)
                ModelStatus.Text = "Скачивание отменено.";
        }

        private void DetachDownloadTask()
        {
            if (_downloadTask == null)
                return;

            _downloadTask.ProgressChanged -= OnDownloadProgressChanged;
            _downloadTask.StatusChanged -= OnDownloadStatusChanged;
            _downloadTask = null;
        }

        private void DeleteButton_Click(object sender, RoutedEventArgs e)
        {
            var model = GetSelectedModel();
            if (model == null)
                return;

            WhisperModelManager.Delete(model.Id);
            UpdateUi();
        }

        private void ClearCacheButton_Click(object sender, RoutedEventArgs e)
        {
            LyricsRecognitionCache.Clear();
            ModelStatus.Text = "Кэш распознанного текста очищен.";
            UpdateUi();
        }
    }
}
