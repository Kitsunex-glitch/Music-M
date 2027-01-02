using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using MusicX.Core.Models;
using MusicX.Core.Services;
using MvvmHelpers;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VK_UI3.Controllers;
using VK_UI3.Controls.BetterLyric;
using VK_UI3.Services.LyricsRecognition;
using VK_UI3.VKs;
using Windows.ApplicationModel.DataTransfer;

namespace VK_UI3.Views.ModalsPages
{

    /// <summary>
    /// Страница текста песни на основе DevWinUI <see cref="BetterLyric"/>.
    /// Источники текста: VK, Genius, LRCLib. Синхронизированные источники (VK timestamps, LRC)
    /// конвертируются в <see cref="LyricData"/> с посимвольными слогами для эффекта «слово за словом».
    /// </summary>
    public sealed partial class LyricsPage : Page, INotifyPropertyChanged
    {
        /// <summary>Длительность строки по умолчанию, если источник не дал явный End.</summary>
        private const int DefaultLineDurationMs = 5000;

        /// <summary>Минимальная длительность слога, чтобы эффекты (glow/scale) выглядели осмысленно.</summary>
        private const int MinSyllableDurationMs = 120;

        /// <summary>
        /// Общий таймаут на один сетевой запрос текста. Если источник не ответил за это
        /// время — запрос считается неудачным, чтобы индикатор загрузки не «висел» вечно
        /// (источник мог зависнуть, потерять соединение и т.п.).
        /// </summary>
        private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(12);

        public event PropertyChangedEventHandler PropertyChanged;

        private readonly GeniusService _geniusService;

        /// <summary>
        /// Общий HTTP-клиент для всех экземпляров страницы. Раньше клиент создавался
        /// в конструкторе каждой страницы и никогда не освобождался: сокеты и буферы
        /// держались до финализации (утечка). HttpClient рассчитан на переиспользование.
        /// </summary>
        private static readonly HttpClient _httpClient = CreateSharedHttpClient();

        private static HttpClient CreateSharedHttpClient()
        {
            var client = new HttpClient { Timeout = RequestTimeout };
            // Некоторые неофициальные API (NetEase/QQ) отдают 403 без браузерного
            // User-Agent. Referer выставляется индивидуально на каждый запрос.
            try
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd(
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/122.0 Safari/537.36");
            }
            catch
            {
                // ignore
            }
            return client;
        }

        private VkNet.Model.Attachments.Audio _currentTrack;
        private DispatcherTimer _timer;
        private bool _disposed;

        /// <summary>
        /// Отменяет сетевые запросы предыдущей загрузки. При старте новой загрузки
        /// (смена трека/источника) предыдущая отменяется — иначе «зависший» запрос
        /// держал бы индикатор загрузки бесконечно.
        /// </summary>
        private CancellationTokenSource _loadCts;

        /// <summary>
        /// Разрешение на работу синхронизации. Таймер, позиция и загрузка текста
        /// выполняются ТОЛЬКО когда страница явно включена через <see cref="Enable"/>
        /// (панель открыта или страница показана в полноэкранном плеере).
        /// Репарент/навигация сами по себе синхронизацию не запускают.
        /// </summary>
        private bool _isActive;

        private readonly List<string> _plainTexts = new();
        private LyricData _lyricsData;

        /// <summary>
        /// Последний загруженный текст (для переиспользования в создателе эдитов).
        /// </summary>
        public LyricData CurrentLyricsData => _lyricsData;

        /// <summary>
        /// Позволяет загрузить текст для трека, отличного от текущего проигрываемого
        /// (используется создателем эдитов).
        /// </summary>
        public VkNet.Model.Attachments.Audio TrackOverride { get; set; }

        public static event EventHandler timerTickCangeCheck;

        public bool IsLoading
        {
            get => _isLoading;
            set => SetProperty(ref _isLoading, value);
        }
        private bool _isLoading;

        public string Credits
        {
            get => _credits;
            set => SetProperty(ref _credits, value);
        }
        private string _credits;

        /// <summary>
        /// Имя источника, из которого фактически загружен текст
        /// (VK / Genius / LRCLib и признак наличия таймингов). Показывается в тулбаре,
        /// чтобы пользователь видел, откуда взят текст.
        /// </summary>
        public string SourceName
        {
            get => _sourceName;
            set
            {
                if (_sourceName == value)
                    return;

                SetProperty(ref _sourceName, value);
                UpdateSourceIndicator();
            }
        }
        private string _sourceName;

        /// <summary>Показывает/скрывает индикатор источника в тулбаре.</summary>
        private void UpdateSourceIndicator()
        {
            if (SourceIndicator == null)
                return;

            SourceIndicator.Visibility = string.IsNullOrWhiteSpace(_sourceName)
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        /// <summary>
        /// Текущий текст не имеет таймингов (нет синхронизации с плеером).
        /// Управляет видимостью индикатора в тулбаре — чтобы пользователь понимал,
        /// почему строки не подсвечиваются и не прокручиваются автоматически.
        /// </summary>
        public bool IsUntimed
        {
            get => _isUntimed;
            set
            {
                if (_isUntimed == value)
                    return;

                _isUntimed = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsUntimed)));
                UpdateUntimedIndicator();
            }
        }
        private bool _isUntimed;

        /// <summary>Показывает/скрывает индикатор «без синхронизации» в тулбаре.</summary>
        private void UpdateUntimedIndicator()
        {
            if (UntimedIndicator == null)
                return;

            UntimedIndicator.Visibility = _isUntimed ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Текущий набор строк (используется для копирования в буфер обмена).</summary>
        public ObservableRangeCollection<object> Texts { get; } = new();

        public VkNet.Model.Attachments.Audio Track =>
            TrackOverride ?? VK_UI3.Services.MediaPlayerService.PlayingTrack?.audio;

        public LyricsPage()
        {
            InitializeComponent();
            UpdateUntimedIndicator();
            UpdateSourceIndicator();
            _geniusService = App._host.Services.GetRequiredService<GeniusService>();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            MoveBackDownStoryboard.Completed += MoveBackDownStoryboard_Completed;

            RestoreDebugLoggingSetting();

            // Источник текста
            foreach (var name in LyricsSourceNames)
                GeniusToggle.Items.Add(name);
            var savedSource = int.Parse(DB.SettingsTable.GetSetting("lyricsSource", "0").settingValue);
            GeniusToggle.SelectedIndex = savedSource >= 0 && savedSource < GeniusToggle.Items.Count ? savedSource : 0;

            InitSettingsPane();
            InitWhisperModelUi();
        }

        #region Lifecycle

        private void MoveBackDownStoryboard_Completed(object sender, object e)
        {
            if (GridBRing.Opacity != 0)
                return;

            GridBRing.Visibility = Visibility.Collapsed;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            // Настройки отображения применяем всегда — они влияют только на вид.
            // В полноэкранном режиме цвета из настроек не применяются (ими владеет палитра),
            // см. LoadSettingsToControls → paletteOwnsColors.
            ApplySavedSettings(force: true);

            // Синхронизацию НЕ запускаем автоматически: страница может быть загружена
            // при репарент/навигации, хотя панель текста закрыта. Таймер и загрузка
            // текста стартуют исключительно по явному Enable().
            if (!_isActive)
            {
                LyricsView.CurrentIsPlaying = false;
                return;
            }

            EnsureTimerStarted();
            _currentTrack = Track;
            LyricsView.CurrentIsPlaying = IsPlayerPlaying();
            _ = LoadLyricsAsync();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            // Останавливаем таймер, но не «убиваем» страницу: она может быть
            // перенесена в другое окно (полноэкранный плеер) и снова загружена.
            _timer?.Stop();
            _disposed = true;

            // Отменяем и освобождаем текущую загрузку текста: незавершённый CTS
            // (и связанные с ним регистрации/таймеры) держал бы страницу в памяти.
            try
            {
                _loadCts?.Cancel();
                _loadCts?.Dispose();
            }
            catch (ObjectDisposedException)
            {
                // Уже освобождён — не страшно.
            }
            finally
            {
                _loadCts = null;
            }
        }

        private void EnsureTimerStarted()
        {
            if (_timer == null)
                InitializeTimer();
            _disposed = false;
            _timer?.Start();
        }

        private static bool IsPlayerPlaying()
        {
            try
            {
                return VK_UI3.Services.MediaPlayerService.MediaPlayer?.PlaybackSession?.PlaybackState
                    == Windows.Media.Playback.MediaPlaybackState.Playing;
            }
            catch
            {
                return false;
            }
        }

        private void InitializeTimer()
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _timer.Tick += OnTimerTick;
        }

        private void DisposeTimer()
        {
            if (_timer == null)
                return;

            _timer.Stop();
            _timer.Tick -= OnTimerTick;
            _timer = null;
        }

        private async void OnTimerTick(object sender, object e)
        {
            // Никакой работы, пока страница не активна (панель закрыта и не в fullscreen).
            if (_disposed || !_isActive)
                return;

            if (Track == null)
            {
                LyricsView.CurrentIsPlaying = false;
                return;
            }

            if (_currentTrack?.Id != Track.Id || _currentTrack?.OwnerId != Track.OwnerId)
            {
                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"Смена трека: '{Track.Title}' ({Track.OwnerId}_{Track.Id}) — перезагрузка текста");

                _currentTrack = Track;
                await LoadLyricsAsync();
            }

            var mediaPlayer = VK_UI3.Services.MediaPlayerService.MediaPlayer;
            if (mediaPlayer == null)
            {
                LyricsView.CurrentIsPlaying = false;
                return;
            }

            var isPlayerPlaying = mediaPlayer.PlaybackSession?.PlaybackState
                == Windows.Media.Playback.MediaPlaybackState.Playing;

            // Позиция плеера подаётся в контрол ВСЕГДА — и для текста без таймингов тоже.
            // Раньше в untimed-режиме здесь стоял ранний выход (и CurrentIsPlaying = false),
            // и контрол полностью переставал обновлять кадры. Если СЛЕДУЮЩАЯ песня
            // приходила с таймингами, кадровый цикл уже не перезапускался — текст
            // «замирал» и переставал следить за плеером. Контрол сам игнорирует
            // синхронизацию при LyricData.IsUntimed (см. UpdateFrame/DrawCore).
            LyricsView.CurrentPosition = mediaPlayer.Position;
            LyricsView.CurrentIsPlaying = isPlayerPlaying;

            timerTickCangeCheck?.Invoke(this, new ArgsSeconds((int)mediaPlayer.Position.TotalMilliseconds));
        }

        public void Enable()
        {
            _isActive = true;

            // Если страница выгружалась (репарент/навигация), таймер мог быть освобождён.
            EnsureTimerStarted();

            // ВАЖНО: пока страница не подключена к визуальному дереву (или её CanvasControl
            // уже уничтожен после Unloaded), обращаться к LyricsView нельзя — это даёт
            // AccessViolation в нативном Win2D. В таком случае всё сделает OnLoaded.
            if (IsLoaded)
            {
                // Обратное включение после Disable(): снова разрешаем отрисовку кадров.
                LyricsView.IsLyricsVisible = true;
                LyricsView.CurrentIsPlaying = IsPlayerPlaying();

                // Disable() останавливает кадровый цикл BetterLyric (отписка от
                // CompositionTarget.Rendering). При переключении вкладок повторного
                // Loaded/OnApplyTemplate нет — без явного перезапуска текст после
                // возврата на вкладку «Текст и очередь» не рисовался.
                LyricsView.ResumeRenderLoop();

                // Отдаём контролу актуальную позицию плеера, чтобы он сразу отрисовал
                // текущую строку, а не ждал следующего тика таймера.
                var mediaPlayer = VK_UI3.Services.MediaPlayerService.MediaPlayer;
                if (mediaPlayer?.PlaybackSession != null)
                {
                    LyricsView.CurrentPosition = mediaPlayer.Position;
                }
            }

            // ВАЖНО: при репарент в полноэкранный режим OnLoaded уже отработал раньше,
            // когда страница была неактивна, поэтому текст для текущего трека ещё не загружен.
            // Таймер грузит текст только при СМЕНЕ трека — без явной загрузки здесь
            // в полноэкранном режиме был бы пустой экран.
            if (Track != null && (_currentTrack?.Id != Track.Id || _currentTrack?.OwnerId != Track.OwnerId))
            {
                _currentTrack = Track;
                _ = LoadLyricsAsync();
            }
        }

        public void Disable()
        {
            _isActive = false;
            _timer?.Stop();

            // Полное выключение текста: контрол перестаёт обновлять кадры
            // (кадровый цикл, подсветка, скролл). Раньше останавливался только
            // таймер позиции, а Win2D продолжал рисовать на каждом тике — панель
            // закрыта, но текст продолжал «жить».
            LyricsView.CurrentIsPlaying = false;
            LyricsView.IsLyricsVisible = false;
        }

        /// <summary>Синхронизация сейчас активна.</summary>
        public bool IsActive => _isActive;

        /// <summary>
        /// Страница показывается внутри полноэкранного плеера (цвета текста подстраиваются
        /// под обложку трека). Нужно, чтобы палитра не применялась в панели MainView.
        /// </summary>
        public bool IsFullScreenMode { get; private set; }

        /// <summary>
        /// Переключает страницу в режим показа внутри полноэкранного плеера:
        /// скрывает тулбар/настройки, убирает фон и уменьшает внутренние отступы.
        /// </summary>
        public void SetFullScreenMode(bool isFullScreen)
        {
            IsFullScreenMode = isFullScreen;

            if (ToolbarPanel != null)
                ToolbarPanel.Visibility = isFullScreen ? Visibility.Collapsed : Visibility.Visible;

            if (isFullScreen)
            {
                // В MainView страница лежит с Opacity=0 и Visibility=Collapsed (её показывает
                // анимация панели). После переноса в полноэкранный хост эти значения
                // сохраняются — без сброса текст остаётся невидимым. Opacity задаём явно (=1),
                // а не ClearValue: анимация MainView могла снова выставить 0.
                this.Visibility = Visibility.Visible;
                this.Opacity = 1;

                if (IsSettingsPaneOpen)
                    CloseSettings();

                if (LyricsStageGrid != null)
                {
                    LyricsStageGrid.Margin = new Thickness(0);
                    LyricsStageGrid.CornerRadius = new CornerRadius(0);
                }

                // ВАЖНО: именно Transparent, а не null. Акриловая кисть без SystemBackdrop
                // у окна рендерится как сплошная непрозрачная заливка и «съедает» всё под
                // страницей (фон/обложку). null мог унаследовать значение от Page-стиля.
                this.Background = new SolidColorBrush(Colors.Transparent);

                // Канвас теперь на CanvasControl — он поддерживает альфа-канал,
                // поэтому фон рисует не он, а сама страница (панель правой половины окна).
                // Держим канвас прозрачным: текст ложится прямо на фон панели.
                LyricsView.CanvasBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);
            }
            else
            {
                // Возвращаем управление оформлением MainView (его анимации снова зададут
                // Opacity/Visibility при открытии/закрытии панели).
                this.ClearValue(OpacityProperty);
                this.ClearValue(VisibilityProperty);

                // Цвета текста снова берутся из настроек (без палитры обложки).
                RestoreLyricsColorsFromSettings();

                // В обычном режиме фон канваса снова прозрачный (фон даёт MainView).
                LyricsView.CanvasBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);

                if (LyricsStageGrid != null)
                {
                    LyricsStageGrid.Margin = new Thickness(20);
                    LyricsStageGrid.CornerRadius = new CornerRadius(10);
                }

                this.Background = Application.Current.Resources["AcrylicInAppFillColorBaseBrush"]
                    as Microsoft.UI.Xaml.Media.Brush;
            }
        }

        /// <summary>
        /// Красит текст песни под обложку текущего трека (только в полноэкранном режиме).
        /// <para>
        /// Основной текст — цвет с максимальным контрастом к затемнённой обложке,
        /// обводка и свечение — акцентный цвет обложки. Если пользователь отключил
        /// автоподбор (настройка <c>lyrics.autoColorFromCover</c> = 0), ничего не меняется.
        /// </para>
        /// </summary>
        public void ApplyCoverPalette(VK_UI3.Services.Theme.CoverPalette palette)
        {
            if (palette == null || !IsFullScreenMode)
                return;

            try
            {
                if (!IsAutoColorFromCoverEnabled())
                    return;

                LyricsView.LyricsTextColor = palette.PrimaryText;
                LyricsView.LyricsStrokeColor = palette.AccentLight;
                LyricsView.LyricsGlowColor = palette.Accent;

                // Сва́тчи в настройках показывают фактические цвета текста.
                SetSwatch(TextColorSwatch, palette.PrimaryText);
                SetSwatch(StrokeColorSwatch, palette.AccentLight);
                SetSwatch(GlowColorSwatch, palette.Accent);
            }
            catch (Exception ex)
            {
                BetterLyricDebugLog.Write(BetterLyricLogCategory.Anim,
                    $"Палитра обложки для текста не применена: {ex.Message}");
            }
        }

        /// <summary>
        /// То же, что <see cref="ApplyCoverPalette"/>, но цвета меняются плавно —
        /// текст не «переключается» мгновенно при смене трека.
        /// </summary>
        public async void ApplyCoverPaletteAnimated(VK_UI3.Services.Theme.CoverPalette palette, bool animate)
        {
            if (palette == null || !IsFullScreenMode || !IsAutoColorFromCoverEnabled())
                return;

            if (!animate)
            {
                ApplyCoverPalette(palette);
                return;
            }

            // Палитра уже такая же — не перезапускаем анимацию (иначе цвета «дрожат»
            // и пересчёт строк идёт бесконечно).
            if (_animatedPaletteKey == palette.GetHashCode())
                return;

            _animatedPaletteKey = palette.GetHashCode();

            var generation = ++_paletteGeneration;

            try
            {
                var textFrom = LyricsView.LyricsTextColor;
                var strokeFrom = LyricsView.LyricsStrokeColor;
                var glowFrom = LyricsView.LyricsGlowColor;

                // Батч: цвета меняются десятки раз за анимацию, но строки текста
                // пересчитываются один раз — по завершении пачки. Иначе каждый шаг
                // анимации заставлял BetterLyric полностью пересчитывать цвета
                // всех видимых строк в кадровом цикле (подвисания UI).
                LyricsView.BeginPaletteBatch();

                // 10 шагов по 33 мс ≈ 330 мс — визуально та же плавность, что 26×16 мс,
                // но втрое меньше проходов по кадровому циклу.
                const int steps = 10;
                for (var i = 1; i <= steps; i++)
                {
                    // Новая палитра отменила эту анимацию.
                    if (generation != _paletteGeneration || !IsFullScreenMode)
                        return;

                    var progress = (double)i / steps;
                    LyricsView.LyricsTextColor = VK_UI3.Services.Theme.CoverPaletteFactory.Mix(textFrom, palette.PrimaryText, progress);
                    LyricsView.LyricsStrokeColor = VK_UI3.Services.Theme.CoverPaletteFactory.Mix(strokeFrom, palette.AccentLight, progress);
                    LyricsView.LyricsGlowColor = VK_UI3.Services.Theme.CoverPaletteFactory.Mix(glowFrom, palette.Accent, progress);

                    if (i < steps)
                        await Task.Delay(33);
                }

                SetSwatch(TextColorSwatch, palette.PrimaryText);
                SetSwatch(StrokeColorSwatch, palette.AccentLight);
                SetSwatch(GlowColorSwatch, palette.Accent);

                BetterLyricDebugLog.WriteThrottled(BetterLyricLogCategory.Anim,
                    $"Палитра обложки применена к тексту: LyricsView.LyricsTextColor={LyricsView.LyricsTextColor}, " +
                    $"LyricsStrokeColor={LyricsView.LyricsStrokeColor}, LyricsGlowColor={LyricsView.LyricsGlowColor}, " +
                    $"playedFill={LyricsView.PlayedCurrentLineFillColor}, unplayedFill={LyricsView.UnplayedCurrentLineFillColor}");
            }
            catch (Exception ex)
            {
                BetterLyricDebugLog.Write(BetterLyricLogCategory.Anim,
                    $"Плавная палитра текста не применена: {ex.Message}");
            }
            finally
            {
                // Парный выход из батча: даже при отмене анимации (return внутри try)
                // пересчёт строк выполнится один раз с актуальными цветами.
                LyricsView.EndPaletteBatch();
            }
        }

        // Поколение анимации палитры: новая палитра отменяет предыдущую анимацию.
        private uint _paletteGeneration;
        // Хэш последней анимированной палитры — повторный вызов не перезапускает анимацию.
        private int _animatedPaletteKey;

        /// <summary>Возвращает цвета текста из настроек (выход из полноэкранного режима).</summary>
        public void RestoreLyricsColorsFromSettings()
        {
            try
            {
                var textColor = ApplyColor("textColor", LyricSettingsDefaults.TextColor,
                    x => LyricsView.LyricsTextColor = x);
                SetSwatch(TextColorSwatch, textColor);

                var strokeColor = ApplyColor("strokeColor", LyricSettingsDefaults.StrokeColor,
                    x => LyricsView.LyricsStrokeColor = x);
                SetSwatch(StrokeColorSwatch, strokeColor);

                var glowColor = ApplyColor("glowColor", LyricSettingsDefaults.GlowColor,
                    x => LyricsView.LyricsGlowColor = x);
                SetSwatch(GlowColorSwatch, glowColor);
            }
            catch (Exception ex)
            {
                BetterLyricDebugLog.Write(BetterLyricLogCategory.Anim,
                    $"Цвета текста не восстановлены из настроек: {ex.Message}");
            }
        }

        /// <summary>
        /// Автоподбор цветов по обложке включён (по умолчанию — да).
        /// Настройка хранится строкой в таблице настроек.
        /// </summary>
        private static bool IsAutoColorFromCoverEnabled()
        {
            var setting = DB.SettingsTable.GetSetting(SettingsPrefix + "autoColorFromCover", "1");
            return setting?.settingValue != "0";
        }

        /// <summary>Названия источников текста (индекс = <c>GeniusToggle.SelectedIndex</c>).</summary>
        public static readonly string[] LyricsSourceNames = { "Auto", "VK", "Genius", "LRCLib", "NetEase", "QQ Music", "Lyrics.ovh", "ИИ (распознавание)" };

        /// <summary>Индекс источника «ИИ-распознавание» в <see cref="LyricsSourceNames"/>.</summary>
        public const int    AiRecognitionSourceIndex = 7;

        /// <summary>Текущий выбранный индекс источника текста.</summary>
        public int LyricsSourceIndex => GeniusToggle?.SelectedIndex ?? 0;

        /// <summary>
        /// Меняет источник текста и перезагружает его. Используется панелью
        /// полноэкранного плеера (выбор источника прямо на экране).
        /// </summary>
        public void SetLyricsSource(int index)
        {
            if (GeniusToggle == null || index < 0 || index >= GeniusToggle.Items.Count)
                return;

            if (GeniusToggle.SelectedIndex == index)
                return;

            GeniusToggle.SelectedIndex = index;
        }

        /// <summary>Открывает панель настроек текста (если ещё не открыта).</summary>
        public void OpenSettingsPane()
        {
            if (IsSettingsPaneOpen)
                return;

            OpenSettings();
        }

        /// <summary>Снимает локально установленную прозрачность (возвращает управление анимациям MainView).</summary>
        public void ClearOpacityOverride()
        {
            this.ClearValue(OpacityProperty);
        }

        /// <summary>Открыта ли панель настроек отображения текста.</summary>
        public bool IsSettingsPaneOpen => SettingsPane?.Visibility == Visibility.Visible;

        #endregion

        #region Effects

        

        /// <summary>Пресеты визуального оформления <see cref="BetterLyric"/>.</summary>
        private void ApplyEffectPreset(int index)
        {
            switch (index)
            {
                case 0: // Классика — только fade, без glow/scale
                    LyricsView.WordByWordEffectMode = LyricsWordByWordEffectMode.Never;
                    LyricsView.IsLyricsGlowEffectEnabled = false;
                    LyricsView.IsLyricsScaleEffectEnabled = false;
                    LyricsView.IsLyricsFloatAnimationEnabled = false;
                    LyricsView.IsLyricsBlurEffectEnabled = false;
                    LyricsView.IsLyricsFadeOutEffectEnabled = true;
                    LyricsView.IsLyricsOutOfSightEffectEnabled = true;
                    LyricsView.Is3DLyricsEnabled = false;
                    break;

                case 1: // Неон (glow) — рекомендованный
                    LyricsView.WordByWordEffectMode = LyricsWordByWordEffectMode.Auto;
                    LyricsView.IsLyricsGlowEffectEnabled = true;
                    LyricsView.LyricsGlowEffectScope = LyricEffectScope.LongDurationSyllable;
                    LyricsView.IsLyricsGlowEffectAmountAutoAdjust = true;
                    LyricsView.IsLyricsScaleEffectEnabled = true;
                    LyricsView.IsLyricsScaleEffectAmountAutoAdjust = true;
                    LyricsView.IsLyricsFloatAnimationEnabled = true;
                    LyricsView.IsLyricsBlurEffectEnabled = true;
                    LyricsView.IsLyricsFadeOutEffectEnabled = true;
                    LyricsView.IsLyricsOutOfSightEffectEnabled = true;
                    LyricsView.Is3DLyricsEnabled = false;
                    break;

                case 2: // Спокойный — без float и blur
                    LyricsView.WordByWordEffectMode = LyricsWordByWordEffectMode.Auto;
                    LyricsView.IsLyricsGlowEffectEnabled = true;
                    LyricsView.LyricsGlowEffectAmount = 5;
                    LyricsView.IsLyricsScaleEffectEnabled = true;
                    LyricsView.IsLyricsFloatAnimationEnabled = false;
                    LyricsView.IsLyricsBlurEffectEnabled = false;
                    LyricsView.IsLyricsFadeOutEffectEnabled = true;
                    LyricsView.IsLyricsOutOfSightEffectEnabled = true;
                    LyricsView.Is3DLyricsEnabled = false;
                    break;

                case 3: // 3D
                    LyricsView.WordByWordEffectMode = LyricsWordByWordEffectMode.Auto;
                    LyricsView.IsLyricsGlowEffectEnabled = true;
                    LyricsView.IsLyricsScaleEffectEnabled = true;
                    LyricsView.IsLyricsFloatAnimationEnabled = true;
                    LyricsView.IsLyricsBlurEffectEnabled = true;
                    LyricsView.IsLyricsFadeOutEffectEnabled = true;
                    LyricsView.IsLyricsOutOfSightEffectEnabled = true;
                    LyricsView.Is3DLyricsEnabled = true;
                    LyricsView.Lyrics3DXAngle = 18;
                    LyricsView.Lyrics3DYAngle = 0;
                    LyricsView.Lyrics3DZAngle = 0;
                    LyricsView.Lyrics3DAutoFitLayout = false;
                    LyricsView.Lyrics3DDepth = 1000;
                    break;
            }
        }

        #endregion

        #region Loading

        private Guid _currentLoadId;

        public async Task LoadLyricsAsync()
        {
            // Отменяем предыдущую загрузку: её сетевые запросы больше не нужны,
            // а «зависший» запрос не должен держать индикатор бесконечно.
            try
            {
                _loadCts?.Cancel();
                _loadCts?.Dispose();
            }
            catch (ObjectDisposedException)
            {
                // Предыдущий CTS уже освобождён — не страшно.
            }

            // ИИ-распознавание длится минуты (декодирование + Whisper), поэтому
            // для него таймаут сети (12 с) не подходит — даём отдельный, большой.
            var loadTimeout = GeniusToggle?.SelectedIndex == AiRecognitionSourceIndex
                ? TimeSpan.FromMinutes(30)
                : RequestTimeout;

            _loadCts = new CancellationTokenSource(loadTimeout);
            var token = _loadCts.Token;

            ShowLoadRing();
            if (Track == null)
            {
                BetterLyricDebugLog.WriteAlways(BetterLyricLogCategory.Data, "LoadLyricsAsync: трек отсутствует — загрузка пропущена");
                hideLoadRing();
                return;
            }

            var loadId = Guid.NewGuid();
            _currentLoadId = loadId;

            var sourceName = GeniusToggle.SelectedIndex switch
            {
                0 => "Auto",
                1 => "VK",
                2 => "Genius",
                3 => "LRCLib",
                4 => "NetEase",
                5 => "QQ Music",
                6 => "Lyrics.ovh",
                7 => "ИИ (распознавание)",
                _ => $"Unknown({GeniusToggle.SelectedIndex})"
            };

            BetterLyricDebugLog.WriteAlways(
                BetterLyricLogCategory.Data,
                $"LoadLyricsAsync: старт (loadId={loadId.ToString("N")[..8]}), трек='{Track.Title}', источник={sourceName}");

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                IsLoading = true;
                Credits = string.Empty;
                SourceName = $"Поиск: {sourceName}…";
                _plainTexts.Clear();
                _lyricsData = null;

                bool result = false;

                switch (GeniusToggle.SelectedIndex)
                {
                    case 0: // Auto — ищем версию с таймингами у всех источников.
                        // VK может вернуть plain-текст без таймингов; в режиме Auto такой
                        // результат не принимается сразу, а даётся шанс синхронизированным
                        // источникам (LRCLib). Только если нигде нет таймингов — берём plain.
                        result = await TryLoadTimedLyrics(Track, loadId, token);
                        break;
                    case 1: // VK
                        result = await TryLoadVkLyrics(Track, loadId, token);
                        break;
                    case 2: // Genius
                        result = await TryLoadGeniusLyrics(Track, loadId, token);
                        break;
                    case 3: // LRCLib
                        result = await TryLoadLrcLibLyrics(Track, loadId, token);
                        break;
                    case 4: // NetEase
                        result = await TryLoadNetEaseLyrics(Track, loadId, token);
                        break;
                    case 5: // QQ Music
                        result = await TryLoadQqMusicLyrics(Track, loadId, token);
                        break;
                    case 6: // Lyrics.ovh
                        result = await TryLoadLyricsOvh(Track, loadId, token);
                        break;
                    case AiRecognitionSourceIndex: // ИИ-распознавание речи из аудио (Whisper)
                        result = await TryLoadAiRecognitionLyrics(Track, loadId, token);
                        break;
                }

                if (!result && _currentLoadId == loadId)
                {
                    BetterLyricDebugLog.WriteAlways(
                        BetterLyricLogCategory.Data,
                        $"LoadLyricsAsync: текст не найден за {stopwatch.ElapsedMilliseconds} мс — установлена заглушка");

                    SetPlaceholder("Текст песни не найден");
                }
            }
            catch (OperationCanceledException)
            {
                // Загрузка отменена (сменился трек/источник) — новую обработает её вызов.
                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"LoadLyricsAsync: отменена (loadId={loadId.ToString("N")[..8]})");
            }
            catch (Exception ex)
            {
                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"LoadLyricsAsync: исключение — {ex.GetType().Name}: {ex.Message}");

                Debug.WriteLine($"Ошибка загрузки: {ex}");
                if (_currentLoadId == loadId)
                    SetPlaceholder("Ошибка загрузки текста");
            }
            finally
            {
                // Индикатор скрываем ВСЕГДА для актуальной загрузки — даже при отмене
                // и таймауте. Раньше скрытие стояло только в «успешной» ветке finally,
                // и при зависшем запросе Ring оставался на экране навсегда.
                if (_currentLoadId == loadId)
                {
                    IsLoading = false;
                    hideLoadRing();
                }

                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"LoadLyricsAsync: завершено за {stopwatch.ElapsedMilliseconds} мс (актуальна={_currentLoadId == loadId})");
            }
        }

        /// <summary>
        /// Режим Auto: ищем версию текста С ТАЙМИНГАМИ. Порядок — сначала
        /// синхронизированные источники (VK с timestamps, LRCLib, NetEase, QQ Music),
        /// затем plain-источники (Lyrics.ovh, Genius). Если ни один не дал тайминги,
        /// принимаем любой plain-текст как последний шанс.
        /// </summary>
        private async Task<bool> TryLoadTimedLyrics(VkNet.Model.Attachments.Audio track, Guid loadId, CancellationToken token)
        {
            // === Этап 1: синхронизированные источники (тайминги) ===

            // VK — только если реально есть timestamps (иначе plain, откладываем).
            var vkData = await TryGetVkLyricData(track, loadId, token, requireTimestamps: true);
            if (vkData != null)
            {
                ApplyLoadedLyrics(vkData, loadId, "VK (тайминги)");
                return true;
            }

            // LRCLib — приоритет синхронизированной версии.
            var lrcData = await TryGetLrcLibLyricData(track, loadId, token, preferSynced: true);
            if (lrcData != null && !lrcData.IsUntimed)
            {
                ApplyLoadedLyrics(lrcData, loadId, "LRCLib (синхронизированный)");
                return true;
            }

            // NetEase — синхронизированный LRC.
            var netEaseData = await TryGetNetEaseLyricData(track, loadId, token);
            if (netEaseData != null && !netEaseData.IsUntimed)
            {
                ApplyLoadedLyrics(netEaseData, loadId, "NetEase (синхронизированный)");
                return true;
            }

            // QQ Music — синхронизированный LRC.
            var qqData = await TryGetQqMusicLyricData(track, loadId, token);
            if (qqData != null && !qqData.IsUntimed)
            {
                ApplyLoadedLyrics(qqData, loadId, "QQ Music (синхронизированный)");
                return true;
            }

            // === Этап 2: таймингов нигде нет — берём plain-текст ===

            if (lrcData != null)
            {
                ApplyLoadedLyrics(lrcData, loadId, "LRCLib (без таймингов)");
                return true;
            }

            if (netEaseData != null)
            {
                ApplyLoadedLyrics(netEaseData, loadId, "NetEase (без таймингов)");
                return true;
            }

            if (qqData != null)
            {
                ApplyLoadedLyrics(qqData, loadId, "QQ Music (без таймингов)");
                return true;
            }

            var vkPlain = await TryGetVkLyricData(track, loadId, token, requireTimestamps: false);
            if (vkPlain != null)
            {
                ApplyLoadedLyrics(vkPlain, loadId, "VK (без таймингов)");
                return true;
            }

            if (await TryLoadLyricsOvh(track, loadId, token))
                return true;

            return await TryLoadGeniusLyrics(track, loadId, token);
        }

        /// <summary>Устанавливает загруженные данные и подпись источника (в UI-потоке).</summary>
        private void ApplyLoadedLyrics(LyricData data, Guid loadId, string sourceLabel)
        {
            if (data == null || _currentLoadId != loadId)
                return;

            void Apply()
            {
                if (_currentLoadId != loadId)
                    return;

                SourceName = sourceLabel;
                Credits = $"Источник: {sourceLabel}";
                ApplyLyricsData(data);
            }

            if (DispatcherQueue.HasThreadAccess)
                Apply();
            else
                DispatcherQueue.TryEnqueue(Apply);
        }

        private void hideLoadRing()
        {
            // Индикатор управляется анимацией: если страница уже выгружена,
            // Storyboard может не запуститься — тогда скрываем напрямую.
            try
            {
                MoveBackUpStoryboard.Pause();
                MoveBackDownStoryboard.Begin();
            }
            catch (Exception ex)
            {
                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"hideLoadRing: анимация не запущена ({ex.GetType().Name}) — скрытие напрямую");
            }

            // Страховка: если анимация не завершилась (например, страница вне дерева),
            // гарантированно убираем индикатор.
            GridBRing.Opacity = 0;
            GridBRing.Visibility = Visibility.Collapsed;
        }

        private void ShowLoadRing()
        {
            GridBRing.Visibility = Visibility.Visible;
            MoveBackDownStoryboard.Pause();
            MoveBackUpStoryboard.Begin();
        }

        /// <summary>Показать единственную строку-заглушку (например, «не найдено»).</summary>
        private void SetPlaceholder(string text)
        {
            SourceName = "Источник не найден";
            _plainTexts.Clear();
            _plainTexts.Add(text);
            Texts.Clear();
            Texts.Add(text);

            var line = new LyricLine
            {
                StartMs = 0,
                EndMs = (int)TimeSpan.FromMinutes(99).TotalMilliseconds,
                PrimaryText = text,
                PrimarySyllables = new List<BaseLyric>
                {
                    new BaseLyric
                    {
                        Text = text,
                        StartMs = 0,
                        EndMs = (int)TimeSpan.FromMinutes(99).TotalMilliseconds
                    }
                },
                IsPrimaryHasRealSyllableInfo = false
            };

            // Заглушка не синхронизирована с плеером: без таймингов она должна
            // вести себя как статичный текст (без подсветки и автопрокрутки).
            ApplyLyricsData(LyricData.CreateUntimed(new List<LyricLine> { line }));
        }

        /// <summary>Установить данные в контрол (в UI-потоке).</summary>
        private void ApplyLyricsData(LyricData data)
        {
            void Apply()
            {
                _lyricsData = data;

                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"ApplyLyricsData: строк={data.LyricsLines.Count}, wordByWord={data.IsWordByWord}, " +
                    $"untimed={data.IsUntimed}, duration={data.Duration.TotalSeconds:0.##} с, " +
                    $"UI-поток={DispatcherQueue.HasThreadAccess}");

                // Признак «без синхронизации» нужен и самому контролу (он покажет плашку
                // и не будет привязывать полотно к позиции), и странице (индикатор в тулбаре).
                LyricsView.IsLyricsUntimed = data.IsUntimed;
                IsUntimed = data.IsUntimed;
                UpdateUntimedIndicator();

                // Контрол продолжает получать кадры и позицию в любом режиме:
                // это гарантирует, что при переходе на песню с таймингами
                // слежение включится само, без «перезапуска» состояния.
                LyricsView.CurrentIsPlaying = IsPlayerPlaying();

                if (data.IsUntimed)
                {
                    // Текст без таймингов: синхронизацию с плеером отключает сам контрол
                    // (по IsLyricsUntimed) — здесь только статичный профиль эффектов.
                    ApplyUntimedEffectProfile();
                    LyricsView.CurrentLyricsData = data;
                }
                else
                {
                    RestoreTimedEffectProfile();
                    LyricsView.CurrentLyricsData = data;
                }

                // Позиция подаётся всегда — и для синхронизированного текста, и для статичного
                // (контрол сам решает, использовать ли её для привязки строк).
                LyricsView.CurrentPosition = VK_UI3.Services.MediaPlayerService.MediaPlayer?.Position ?? TimeSpan.Zero;
            }

            if (DispatcherQueue.HasThreadAccess)
                Apply();
            else
                DispatcherQueue.TryEnqueue(Apply);
        }

        /// <summary>
        /// Статичный профиль для текста без таймингов: текст просто читается,
        /// без посимвольных эффектов и без подсветки «играющей» строки.
        /// </summary>
        private void ApplyUntimedEffectProfile()
        {
            if (_isUntimedProfileApplied)
                return;

            _isUntimedProfileApplied = true;

            var v = LyricsView;

            // Снимок пользовательских значений «в момент входа» в статичный режим.
            // Сброс настроек во время показа статичного текста обнуляет снимок настроек
            // (_appliedSettingsSnapshot), из-за чего ApplySavedSettings(force: true)
            // при возврате к таймингам мог не донести изменения до контрола.
            _timedProfileSnapshot = CaptureTimedProfile(v);
            v.WordByWordEffectMode = LyricsWordByWordEffectMode.Never;
            v.IsLyricsGlowEffectEnabled = false;
            v.IsLyricsScaleEffectEnabled = false;
            v.IsLyricsFloatAnimationEnabled = false;
            v.IsLyricsBlurEffectEnabled = false;
            v.IsLyricsOutOfSightEffectEnabled = false;
            v.IsLyricsBrethingEffectEnabled = false;
            v.Is3DLyricsEnabled = false;
            v.IsFanLyricsEnabled = false;
            // Плавное появление/исчезание строк оставляем — оно не зависит от таймингов.
            v.IsLyricsFadeOutEffectEnabled = true;

            BetterLyricDebugLog.WriteAlways(
                BetterLyricLogCategory.Data,
                "Untimed: применён статичный профиль эффектов");
        }

        /// <summary>
        /// Возврат к пользовательским настройкам оформления после статичного текста.
        /// Настройки в БД не трогаются — они применяются заново из сохранённых значений.
        /// <para>
        /// Дополнительно значения из снимка раскладываются напрямую: это гарантирует,
        /// что после песни без таймингов эффекты (включая «слово за словом») точно
        /// включатся обратно, даже если сохранённый снимок настроек не изменился.
        /// </para>
        /// </summary>
        private void RestoreTimedEffectProfile()
        {
            if (!_isUntimedProfileApplied)
                return;

            _isUntimedProfileApplied = false;

            ApplySavedSettings(force: true);

            if (_timedProfileSnapshot.HasValue)
            {
                ApplyTimedProfile(LyricsView, _timedProfileSnapshot.Value);
                _timedProfileSnapshot = null;
            }

            BetterLyricDebugLog.WriteAlways(
                BetterLyricLogCategory.Data,
                "Untimed: восстановлен пользовательский профиль эффектов");
        }

        /// <summary>Признак того, что к контролу применён статичный (untimed) профиль.</summary>
        private bool _isUntimedProfileApplied;

        /// <summary>Пользовательские значения эффектов, снятые при входе в статичный режим.</summary>
        private TimedEffectProfile? _timedProfileSnapshot;

        /// <summary>Набор свойств контрола, которые переопределяет статичный профиль.</summary>
        private readonly record struct TimedEffectProfile(
            LyricsWordByWordEffectMode WordByWord,
            bool Glow,
            bool Scale,
            bool Float,
            bool Blur,
            bool OutOfSight,
            bool Breathing,
            bool ThreeD,
            bool Fan,
            bool FadeOut,
            LyricsDistortionMode Distortion,
            bool Mirror,
            bool Trail,
            bool KaraokeWave,
            bool Shadow);

        private static TimedEffectProfile CaptureTimedProfile(BetterLyric v) => new(
            v.WordByWordEffectMode,
            v.IsLyricsGlowEffectEnabled,
            v.IsLyricsScaleEffectEnabled,
            v.IsLyricsFloatAnimationEnabled,
            v.IsLyricsBlurEffectEnabled,
            v.IsLyricsOutOfSightEffectEnabled,
            v.IsLyricsBrethingEffectEnabled,
            v.Is3DLyricsEnabled,
            v.IsFanLyricsEnabled,
            v.IsLyricsFadeOutEffectEnabled,
            v.LyricsDistortionMode,
            v.IsLyricsMirrorEnabled,
            v.IsLyricsTrailEffectEnabled,
            v.IsLyricsKaraokeWaveEnabled,
            v.IsLyricsShadowEffectEnabled);

        private static void ApplyTimedProfile(BetterLyric v, in TimedEffectProfile p)
        {
            v.WordByWordEffectMode = p.WordByWord;
            v.IsLyricsGlowEffectEnabled = p.Glow;
            v.IsLyricsScaleEffectEnabled = p.Scale;
            v.IsLyricsFloatAnimationEnabled = p.Float;
            v.IsLyricsBlurEffectEnabled = p.Blur;
            v.IsLyricsOutOfSightEffectEnabled = p.OutOfSight;
            v.IsLyricsBrethingEffectEnabled = p.Breathing;
            v.Is3DLyricsEnabled = p.ThreeD;
            v.IsFanLyricsEnabled = p.Fan;
            v.IsLyricsFadeOutEffectEnabled = p.FadeOut;
            v.LyricsDistortionMode = p.Distortion;
            v.IsLyricsMirrorEnabled = p.Mirror;
            v.IsLyricsTrailEffectEnabled = p.Trail;
            v.IsLyricsKaraokeWaveEnabled = p.KaraokeWave;
            v.IsLyricsShadowEffectEnabled = p.Shadow;
        }

        /// <summary>Текущий текст отображается без таймингов.</summary>
        private bool IsUntimedMode => _lyricsData?.IsUntimed == true;

        /// <summary>
        /// Обновляет все индикаторы «текст без синхронизации» по актуальным данным.
        /// Вызывается при смене источника текста, сбросе и загрузке страницы.
        /// </summary>
        private void RefreshUntimedIndicators()
        {
            var isUntimed = IsUntimedMode;
            LyricsView.IsLyricsUntimed = isUntimed;
            IsUntimed = isUntimed;
        }

        #endregion

        #region Sources

        /// <summary>
        /// VK-текст, установленный в контрол. Обёртка для явного выбора источника.
        /// </summary>
        private async Task<bool> TryLoadVkLyrics(VkNet.Model.Attachments.Audio track, Guid loadId, CancellationToken token)
        {
            var data = await TryGetVkLyricData(track, loadId, token, requireTimestamps: false);
            if (data == null)
                return false;

            ApplyLoadedLyrics(data, loadId, data.IsUntimed ? "VK (без таймингов)" : "VK (тайминги)");
            return true;
        }

        /// <summary>
        /// Возвращает VK-текст как <see cref="LyricData"/> (без установки в контрол).
        /// <paramref name="requireTimestamps"/> = true — принимаем результат только
        /// если у него есть реальные тайминги (для режима Auto).
        /// </summary>
        private async Task<LyricData> TryGetVkLyricData(
            VkNet.Model.Attachments.Audio track, Guid loadId, CancellationToken token, bool requireTimestamps)
        {
            if (!track.HasLyrics || _currentLoadId != loadId)
            {
                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"VK: пропуск (hasLyrics={track.HasLyrics}, actualLoad={_currentLoadId == loadId})");
                return null;
            }

            try
            {
                var vkLyrics = await VK.vkService.GetLyrics($"{track.OwnerId}_{track.Id}").WaitAsync(token);

                if (vkLyrics?.LyricsInfo == null || _currentLoadId != loadId)
                {
                    BetterLyricDebugLog.WriteAlways(
                        BetterLyricLogCategory.Data,
                        $"VK: нет LyricsInfo или устаревший запрос (actualLoad={_currentLoadId == loadId})");
                    return null;
                }

                var data = BuildLyricDataFromVk(vkLyrics.LyricsInfo);

                if (data == null || data.LyricsLines.Count == 0 || _currentLoadId != loadId)
                {
                    BetterLyricDebugLog.WriteAlways(
                        BetterLyricLogCategory.Data,
                        $"VK: данные пусты (lines={data?.LyricsLines.Count.ToString() ?? "null"}, actualLoad={_currentLoadId == loadId})");
                    return null;
                }

                // В режиме Auto синхронизированные источники в приоритете: plain-текст
                // VK не принимаем, чтобы дать шанс LRCLib найти версию с таймингами.
                if (requireTimestamps && data.IsUntimed)
                {
                    BetterLyricDebugLog.WriteAlways(
                        BetterLyricLogCategory.Data,
                        "VK: есть только plain-текст без таймингов — откладываем (режим Auto)");
                    return null;
                }

                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"VK: успех — {data.LyricsLines.Count} строк, timestamps={(vkLyrics.LyricsInfo.Timestamps?.Count ?? 0)}");

                return data;
            }
            catch (OperationCanceledException)
            {
                BetterLyricDebugLog.WriteAlways(BetterLyricLogCategory.Data, "VK: запрос отменён/таймаут");
                return null;
            }
            catch (Exception ex)
            {
                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"VK: ошибка — {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        private async Task<bool> TryLoadGeniusLyrics(VkNet.Model.Attachments.Audio track, Guid loadId, CancellationToken token)
        {
            if (_currentLoadId != loadId)
                return false;

            try
            {
                var artist = track.MainArtists?.FirstOrDefault()?.Name ?? "";
                var results = await _geniusService.SearchAsync($"{track.Title} {artist}").WaitAsync(token);
                var song = results.FirstOrDefault()?.Result;

                if (song == null || _currentLoadId != loadId)
                {
                    var resultCount = results?.Count() ?? 0;

                    BetterLyricDebugLog.WriteAlways(
                        BetterLyricLogCategory.Data,
                        $"Genius: песня не найдена (results={resultCount}, actualLoad={_currentLoadId == loadId})");
                    return false;
                }

                var lyrics = await _geniusService.GetSongAsync(song.Id).WaitAsync(token);
                var lines = lyrics.Lyrics.Plain.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Select(l => l.Trim())
                    .Where(l => l.Length > 0)
                    .ToList();

                if (lines.Count == 0 || _currentLoadId != loadId)
                {
                    BetterLyricDebugLog.WriteAlways(
                        BetterLyricLogCategory.Data,
                        $"Genius: пустой текст (lines={lines.Count}, actualLoad={_currentLoadId == loadId})");
                    return false;
                }

                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"Genius: успех — {lines.Count} строк без тайминга (songId={song.Id})");

                ApplyLoadedLyrics(BuildUntimedLyricData(lines), loadId, "Genius (без таймингов)");
                return true;
            }
            catch (OperationCanceledException)
            {
                BetterLyricDebugLog.WriteAlways(BetterLyricLogCategory.Data, "Genius: запрос отменён/таймаут");
                return false;
            }
            catch (Exception ex)
            {
                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"Genius: ошибка — {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        private async Task<bool> TryLoadLrcLibLyrics(VkNet.Model.Attachments.Audio track, Guid loadId, CancellationToken token)
        {
            var data = await TryGetLrcLibLyricData(track, loadId, token, preferSynced: false);
            if (data == null)
                return false;

            ApplyLoadedLyrics(data, loadId, data.IsUntimed ? "LRCLib (без таймингов)" : "LRCLib (синхронизированный)");
            return true;
        }

        /// <summary>
        /// Возвращает текст из LRCLib как <see cref="LyricData"/> (без установки в контрол).
        /// <paramref name="preferSynced"/> = true — среди найденных вариантов выбираем
        /// первый с <c>SyncedLyrics</c> (таймингами), а не просто первый в списке.
        /// </summary>
        private async Task<LyricData> TryGetLrcLibLyricData(
            VkNet.Model.Attachments.Audio track, Guid loadId, CancellationToken token, bool preferSynced)
        {
            if (_currentLoadId != loadId)
                return null;

            try
            {
                var artist = track.MainArtists?.FirstOrDefault()?.Name ?? "";
                var title = track.Title;

                // Remove (feat. ...) parts from title if present
                var featIndex = title.IndexOf("(feat.");
                if (featIndex > 0)
                {
                    title = title.Substring(0, featIndex).Trim();
                }

                var url = $"https://lrclib.net/api/search?track_name={WebUtility.UrlEncode(title)}&artist_name={WebUtility.UrlEncode(artist)}";

                using var response = await _httpClient.GetAsync(url, token);
                if (!response.IsSuccessStatusCode)
                {
                    BetterLyricDebugLog.WriteAlways(
                        BetterLyricLogCategory.Data,
                        $"LRCLib: HTTP {(int)response.StatusCode} для '{title}' / '{artist}'");
                    return null;
                }

                var content = await response.Content.ReadAsStringAsync(token);
                var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                var results = JsonSerializer.Deserialize<List<LrcLibResponse>>(content, options);

                if (results == null || results.Count == 0 || _currentLoadId != loadId)
                {
                    BetterLyricDebugLog.WriteAlways(
                        BetterLyricLogCategory.Data,
                        $"LRCLib: нет совпадений (results={results?.Count ?? 0}, actualLoad={_currentLoadId == loadId})");
                    return null;
                }

                // Приоритет синхронизированной версии: перебираем ВСЕ результаты,
                // а не только первый — среди них может быть вариант с SyncedLyrics.
                LrcLibResponse bestMatch = null;
                LyricData data = null;

                if (preferSynced)
                {
                    foreach (var candidate in results)
                    {
                        if (string.IsNullOrWhiteSpace(candidate.SyncedLyrics))
                            continue;

                        var synced = BuildLyricDataFromLrc(candidate.SyncedLyrics);
                        if (synced != null && synced.LyricsLines.Count > 0)
                        {
                            bestMatch = candidate;
                            data = synced;
                            break;
                        }
                    }
                }

                // Синхронизированной версии нет (или режим не Auto) — берём первый результат.
                bestMatch ??= results[0];

                if (data == null)
                {
                    if (!string.IsNullOrWhiteSpace(bestMatch.SyncedLyrics))
                        data = BuildLyricDataFromLrc(bestMatch.SyncedLyrics);

                    if (data == null || data.LyricsLines.Count == 0)
                    {
                        var plain = ParsePlainLyrics(bestMatch.PlainLyrics);
                        if (plain.Count == 0)
                        {
                            BetterLyricDebugLog.WriteAlways(
                                BetterLyricLogCategory.Data,
                                $"LRCLib: нет ни synced, ни plain текста у '{bestMatch.TrackName}' / '{bestMatch.ArtistName}'");
                            return null;
                        }

                        data = BuildUntimedLyricData(plain);
                    }
                }

                if (_currentLoadId != loadId)
                {
                    BetterLyricDebugLog.WriteAlways(
                        BetterLyricLogCategory.Data,
                        "LRCLib: результат устарел (загружен новый трек)");
                    return null;
                }

                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"LRCLib: успех — {data.LyricsLines.Count} строк, synced={!data.IsUntimed}, " +
                    $"трек='{bestMatch.TrackName}' / '{bestMatch.ArtistName}'");

                return data;
            }
            catch (OperationCanceledException)
            {
                BetterLyricDebugLog.WriteAlways(BetterLyricLogCategory.Data, "LRCLib: запрос отменён/таймаут");
                return null;
            }
            catch (Exception ex)
            {
                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"LRCLib: ошибка — {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        // ================= Новые источники (без ключей) =================

        /// <summary>
        /// Lyrics.ovh — простой plain-текст (без таймингов). Хороший «последний шанс»
        /// в каскаде Auto. GET https://api.lyrics.ovh/v1/{artist}/{title}
        /// </summary>
        private async Task<bool> TryLoadLyricsOvh(VkNet.Model.Attachments.Audio track, Guid loadId, CancellationToken token)
        {
            if (_currentLoadId != loadId)
                return false;

            try
            {
                var artist = track.MainArtists?.FirstOrDefault()?.Name ?? "";
                var url = $"https://api.lyrics.ovh/v1/{Uri.EscapeDataString(artist)}/{Uri.EscapeDataString(track.Title)}";

                using var response = await _httpClient.GetAsync(url, token);
                if (!response.IsSuccessStatusCode)
                {
                    BetterLyricDebugLog.WriteAlways(
                        BetterLyricLogCategory.Data,
                        $"Lyrics.ovh: HTTP {(int)response.StatusCode} для '{track.Title}' / '{artist}'");
                    return false;
                }

                var json = await response.Content.ReadAsStringAsync(token);
                using var doc = JsonDocument.Parse(json);

                if (!doc.RootElement.TryGetProperty("lyrics", out var lyricsProp))
                    return false;

                var plain = lyricsProp.GetString();
                if (string.IsNullOrWhiteSpace(plain) || _currentLoadId != loadId)
                    return false;

                var lines = ParsePlainLyrics(plain);
                if (lines.Count == 0)
                    return false;

                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"Lyrics.ovh: успех — {lines.Count} строк (plain)");

                ApplyLoadedLyrics(BuildUntimedLyricData(lines), loadId, "Lyrics.ovh (без таймингов)");
                return true;
            }
            catch (OperationCanceledException)
            {
                BetterLyricDebugLog.WriteAlways(BetterLyricLogCategory.Data, "Lyrics.ovh: запрос отменён/таймаут");
                return false;
            }
            catch (Exception ex)
            {
                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"Lyrics.ovh: ошибка — {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        #region ИИ-распознавание текста (Whisper)

        /// <summary>
        /// Распознаёт текст песни из аудио через Whisper.
        /// <para>
        /// Всё тяжёлое (декодирование, анализ амплитуд, распознавание) выполняется
        /// в фоновом потоке — UI не блокируется. Результат кэшируется по треку,
        /// поэтому повторное открытие текста мгновенно.
        /// </para>
        /// </summary>
        private async Task<bool> TryLoadAiRecognitionLyrics(
            VkNet.Model.Attachments.Audio track, Guid loadId, CancellationToken token)
        {
            if (_currentLoadId != loadId)
                return false;

            // Модель должна быть скачана — иначе подсказываем, что делать.
            if (!WhisperModelManager.HasAnyInstalledModel)
            {
                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    "ИИ-распознавание: модель не скачана");

                SetPlaceholder("Модель распознавания не скачана.\nОткройте «Настройки» → «ИИ-распознавание» и скачайте модель.");
                return true;
            }

            var audioUrl = ResolveTrackAudioUrl(track);
            if (string.IsNullOrWhiteSpace(audioUrl))
            {
                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    "ИИ-распознавание: не удалось получить ссылку на аудио");

                SetPlaceholder("Не удалось получить ссылку на аудио трека");
                return true;
            }

            double durationSeconds = track.Duration > 0 ? track.Duration : 0;
            var trackKey = LyricsRecognitionCache.BuildTrackKey(track.OwnerId, track.Id, durationSeconds);

            var progress = new Progress<RecognitionProgress>(p => UpdateAiRecognitionProgress(p, loadId));

            try
            {
                var data = await LyricsRecognitionService
                    .RecognizeAsync(audioUrl, trackKey, durationSeconds, progress, token)
                    .ConfigureAwait(false);

                if (_currentLoadId != loadId)
                    return false;

                // null — распознавание отменено (сменился трек / закрыли панель).
                if (data == null)
                    return false;

                var modelId = WhisperModelManager.ResolveUsableModelId();
                var modelName = WhisperModelCatalog.Find(modelId)?.DisplayName ?? modelId ?? "Whisper";

                ApplyLoadedLyrics(data, loadId, $"ИИ-распознавание ({modelName})");
                return true;
            }
            catch (OperationCanceledException)
            {
                // Отмена — штатная ситуация (сменился трек / закрыли панель).
                // Не пробрасываем исключение, чтобы отладчик не показывал «ошибку».
                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    "ИИ-распознавание: отменено");
                return false;
            }
            catch (LyricsRecognitionException ex)
            {
                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"ИИ-распознавание: {ex.Message}");

                if (_currentLoadId == loadId)
                    SetPlaceholder(ex.Message);

                return true;
            }
            catch (Exception ex)
            {
                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"ИИ-распознавание: ошибка — {ex.GetType().Name}: {ex.Message}");

                if (_currentLoadId == loadId)
                    SetPlaceholder("Ошибка распознавания текста");

                return true;
            }
        }

        /// <summary>Обновляет подпись прогресса распознавания в тулбаре (в UI-потоке).</summary>
        private void UpdateAiRecognitionProgress(RecognitionProgress progress, Guid loadId)
        {
            if (progress == null || _currentLoadId != loadId)
                return;

            void Apply()
            {
                if (_currentLoadId != loadId)
                    return;

                var percent = progress.Fraction >= 0
                    ? $" {progress.Fraction * 100:0}%"
                    : string.Empty;

                SourceName = string.IsNullOrWhiteSpace(progress.Message)
                    ? "ИИ-распознавание…"
                    : progress.Message + percent;
            }

            if (DispatcherQueue.HasThreadAccess)
                Apply();
            else
                DispatcherQueue.TryEnqueue(Apply);
        }

        /// <summary>Получает актуальную ссылку на аудиопоток трека.</summary>
        private static string ResolveTrackAudioUrl(VkNet.Model.Attachments.Audio track)
        {
            try
            {
                var resolved = VK_UI3.Services.Player.AudioPlaybackResolver.Resolve(
                    track, VK_UI3.Models.PlaybackType.Auto, true);

                var url = resolved?.Url?.ToString();
                if (!string.IsNullOrWhiteSpace(url))
                    return url;
            }
            catch
            {
                // пробуем резервный вариант ниже
            }

            try
            {
                return track.Url?.ToString();
            }
            catch
            {
                return null;
            }
        }

        #endregion

        /// <summary>
        /// NetEase Cloud Music — LRC с таймингами (иногда с переводом).
        /// Поиск: /api/search/get, текст: /api/song/lyric. Возвращает <see cref="LyricData"/>
        /// без установки в контрол (для каскада Auto).
        /// </summary>
        private async Task<LyricData> TryGetNetEaseLyricData(
            VkNet.Model.Attachments.Audio track, Guid loadId, CancellationToken token)
        {
            if (_currentLoadId != loadId)
                return null;

            try
            {
                var artist = track.MainArtists?.FirstOrDefault()?.Name ?? "";
                var query = $"{track.Title} {artist}".Trim();

                // --- 1. Поиск songId ---
                var searchUrl = $"https://music.163.com/api/search/get?s={WebUtility.UrlEncode(query)}&type=1&limit=5";
                var searchJson = await GetStringWithRefererAsync(searchUrl, "https://music.163.com/", token);
                if (string.IsNullOrWhiteSpace(searchJson))
                    return null;

                long songId;
                using (var searchDoc = JsonDocument.Parse(searchJson))
                {
                    if (!searchDoc.RootElement.TryGetProperty("result", out var result) ||
                        !result.TryGetProperty("songs", out var songs) ||
                        songs.ValueKind != JsonValueKind.Array ||
                        songs.GetArrayLength() == 0)
                    {
                        BetterLyricDebugLog.WriteAlways(BetterLyricLogCategory.Data, "NetEase: песня не найдена");
                        return null;
                    }

                    songId = songs[0].GetProperty("id").GetInt64();
                }

                if (_currentLoadId != loadId)
                    return null;

                // --- 2. Текст ---
                var lyricUrl = $"https://music.163.com/api/song/lyric?id={songId}&lv=1&kv=1&tv=-1";
                var lyricJson = await GetStringWithRefererAsync(lyricUrl, "https://music.163.com/", token);
                if (string.IsNullOrWhiteSpace(lyricJson))
                    return null;

                string lrc = null;
                string tlyric = null;
                using (var lyricDoc = JsonDocument.Parse(lyricJson))
                {
                    if (lyricDoc.RootElement.TryGetProperty("lrc", out var lrcNode) &&
                        lrcNode.TryGetProperty("lyric", out var lyricText))
                    {
                        lrc = lyricText.GetString();
                    }

                    // Перевод (если есть) — тоже LRC с таймингами.
                    if (lyricDoc.RootElement.TryGetProperty("tlyric", out var tNode) &&
                        tNode.TryGetProperty("lyric", out var tText))
                    {
                        tlyric = tText.GetString();
                    }
                }

                if (string.IsNullOrWhiteSpace(lrc) || _currentLoadId != loadId)
                    return null;

                var data = BuildLyricDataFromLrc(lrc);
                if (data == null || data.LyricsLines.Count == 0)
                {
                    var plain = ParsePlainLyrics(lrc);
                    if (plain.Count == 0)
                    {
                        BetterLyricDebugLog.WriteAlways(BetterLyricLogCategory.Data, "NetEase: пустой текст");
                        return null;
                    }

                    data = BuildUntimedLyricData(plain);
                }

                // Перевод применяем только к синхронизированному тексту (по совпадению таймингов).
                bool hasTranslation = ApplyLrcTranslation(data, tlyric);

                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"NetEase: успех — {data.LyricsLines.Count} строк, synced={!data.IsUntimed}, перевод={(hasTranslation ? "есть" : "нет")}");

                return data;
            }
            catch (OperationCanceledException)
            {
                BetterLyricDebugLog.WriteAlways(BetterLyricLogCategory.Data, "NetEase: запрос отменён/таймаут");
                return null;
            }
            catch (Exception ex)
            {
                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"NetEase: ошибка — {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>NetEase-текст, установленный в контрол (явный выбор источника).</summary>
        private async Task<bool> TryLoadNetEaseLyrics(VkNet.Model.Attachments.Audio track, Guid loadId, CancellationToken token)
        {
            var data = await TryGetNetEaseLyricData(track, loadId, token);
            if (data == null)
                return false;

            ApplyLoadedLyrics(data, loadId, data.IsUntimed ? "NetEase (без таймингов)" : "NetEase (синхронизированный)");
            return true;
        }

        /// <summary>
        /// QQ Music — LRC с таймингами (JSONP + Referer). Поиск по songmid, затем текст.
        /// </summary>
        private async Task<LyricData> TryGetQqMusicLyricData(
            VkNet.Model.Attachments.Audio track, Guid loadId, CancellationToken token)
        {
            if (_currentLoadId != loadId)
                return null;

            try
            {
                var artist = track.MainArtists?.FirstOrDefault()?.Name ?? "";
                var query = $"{track.Title} {artist}".Trim();

                // --- 1. Поиск songmid ---
                var searchUrl = $"https://c.y.qq.com/soso/fcgi-bin/client_search_cp?w={WebUtility.UrlEncode(query)}&format=json&n=5";
                var searchJson = StripJsonp(await GetStringWithRefererAsync(searchUrl, "https://y.qq.com/", token));
                if (string.IsNullOrWhiteSpace(searchJson))
                    return null;

                string songMid;
                using (var searchDoc = JsonDocument.Parse(searchJson))
                {
                    var list = searchDoc.RootElement
                        .GetProperty("data").GetProperty("song").GetProperty("list");

                    if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
                    {
                        BetterLyricDebugLog.WriteAlways(BetterLyricLogCategory.Data, "QQ Music: песня не найдена");
                        return null;
                    }

                    songMid = list[0].GetProperty("songmid").GetString();
                }

                if (string.IsNullOrWhiteSpace(songMid) || _currentLoadId != loadId)
                    return null;

                // --- 2. Текст ---
                var lyricUrl = $"https://c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg?songmid={songMid}&format=json&nobase64=1";
                var lyricJson = StripJsonp(await GetStringWithRefererAsync(lyricUrl, "https://y.qq.com/", token));
                if (string.IsNullOrWhiteSpace(lyricJson))
                    return null;

                string lrc;
                string trans = null;
                using (var lyricDoc = JsonDocument.Parse(lyricJson))
                {
                    if (!lyricDoc.RootElement.TryGetProperty("lyric", out var lyricProp))
                        return null;
                    lrc = DecodeHtmlEntities(lyricProp.GetString());

                    // Перевод (если есть) — тоже LRC с таймингами.
                    if (lyricDoc.RootElement.TryGetProperty("trans", out var transProp) &&
                        transProp.ValueKind == JsonValueKind.String)
                    {
                        trans = DecodeHtmlEntities(transProp.GetString());
                    }
                }

                if (string.IsNullOrWhiteSpace(lrc) || _currentLoadId != loadId)
                    return null;

                var data = BuildLyricDataFromLrc(lrc);
                if (data == null || data.LyricsLines.Count == 0)
                {
                    var plain = ParsePlainLyrics(lrc);
                    if (plain.Count == 0)
                    {
                        BetterLyricDebugLog.WriteAlways(BetterLyricLogCategory.Data, "QQ Music: пустой текст");
                        return null;
                    }

                    data = BuildUntimedLyricData(plain);
                }

                bool hasTranslation = ApplyLrcTranslation(data, trans);

                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"QQ Music: успех — {data.LyricsLines.Count} строк, synced={!data.IsUntimed}, перевод={(hasTranslation ? "есть" : "нет")}");

                return data;
            }
            catch (OperationCanceledException)
            {
                BetterLyricDebugLog.WriteAlways(BetterLyricLogCategory.Data, "QQ Music: запрос отменён/таймаут");
                return null;
            }
            catch (Exception ex)
            {
                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"QQ Music: ошибка — {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>QQ Music-текст, установленный в контрол (явный выбор источника).</summary>
        private async Task<bool> TryLoadQqMusicLyrics(VkNet.Model.Attachments.Audio track, Guid loadId, CancellationToken token)
        {
            var data = await TryGetQqMusicLyricData(track, loadId, token);
            if (data == null)
                return false;

            ApplyLoadedLyrics(data, loadId, data.IsUntimed ? "QQ Music (без таймингов)" : "QQ Music (синхронизированный)");
            return true;
        }

        /// <summary>
        /// GET с заданным Referer (NetEase/QQ требуют его, иначе отдают 403).
        /// Возвращает тело ответа или null при неуспехе.
        /// </summary>
        private async Task<string> GetStringWithRefererAsync(string url, string referer, CancellationToken token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Referrer = new Uri(referer);

            using var response = await _httpClient.SendAsync(request, token);
            if (!response.IsSuccessStatusCode)
            {
                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"HTTP {(int)response.StatusCode} для {url}");
                return null;
            }

            return await response.Content.ReadAsStringAsync(token);
        }

        /// <summary>Срезает JSONP-обёртку: "callback({...})" → "{...}".</summary>
        private static string StripJsonp(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return text;

            text = text.Trim();
            var open = text.IndexOf('(');
            var close = text.LastIndexOf(')');
            if (open >= 0 && close > open)
                return text.Substring(open + 1, close - open - 1);
            return text;
        }

        /// <summary>Декодирует HTML-сущности (&#58; и т.п.), которые отдаёт QQ Music при nobase64=1.</summary>
        private static string DecodeHtmlEntities(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            return WebUtility.HtmlDecode(text);
        }

        /// <summary>
        /// Применяет перевод-в-LRC к основному тексту: парсит LRC-перевод и раскладывает
        /// его по строкам по совпадению таймингов (<see cref="LyricDataExtensions.SetTranslatedText"/>).
        /// Возвращает true, если перевод реально применён. Работает только для
        /// синхронизированного текста (у untimed-строк тайминги условные).
        /// </summary>
        private bool ApplyLrcTranslation(LyricData data, string translationLrc)
        {
            if (data == null || data.IsUntimed || string.IsNullOrWhiteSpace(translationLrc))
                return false;

            var translationData = BuildLyricDataFromLrc(translationLrc);
            if (translationData == null || translationData.LyricsLines.Count == 0)
                return false;

            // Совпадение по таймингу: допуск чуть больше, т.к. источники округляют по-разному.
            data.SetTranslatedText(translationData, toleranceMs: 200);

            // Если ни одна строка не получила перевод — считаем, что его нет.
            return data.LyricsLines.Any(l => !string.IsNullOrWhiteSpace(l.SecondaryText));
        }

        #endregion

        #region LyricData building

        /// <summary>
        /// VK: timestamps (строка + begin/end) или plain-текст.
        /// Строки без тайминга раскладываются последовательно по длительности трека.
        /// </summary>
        private LyricData BuildLyricDataFromVk(LyricsInfo lyricsInfo)
        {
            var lines = new List<LyricLine>();
            _plainTexts.Clear();

            var timestamps = lyricsInfo.Timestamps?.Where(t => t != null && !string.IsNullOrWhiteSpace(t.Line)).ToList();
            if (timestamps != null && timestamps.Count > 0)
            {
                for (int i = 0; i < timestamps.Count; i++)
                {
                    var ts = timestamps[i];
                    var start = Math.Max(ts.Begin, 0);
                    var end = ts.End > start ? ts.End : GetNextLineEnd(timestamps, i, start);

                    var line = CreateTimedLine(ts.Line, start, end);
                    lines.Add(line);
                    _plainTexts.Add(line.PrimaryText);
                }
            }
            else
            {
                var plain = lyricsInfo.Text?
                    .Select(t => t is string s ? s : (t?.ToString()))
                    .Where(t => !string.IsNullOrWhiteSpace(t))
                    .ToList();

                if (plain == null || plain.Count == 0)
                    return null;

                return BuildUntimedLyricData(plain);
            }

            return new LyricData(lines);
        }

        private static int GetNextLineEnd(List<LyricsTimestamp> timestamps, int index, int start)
        {
            var next = index + 1 < timestamps.Count ? timestamps[index + 1].Begin : 0;
            if (next > start)
                return next;

            var duration = GetTrackDurationMs();
            if (duration > start)
                return duration;

            return start + DefaultLineDurationMs;
        }

        private static int GetTrackDurationMs()
        {
            try
            {
                var naturalDuration = VK_UI3.Services.MediaPlayerService.MediaPlayer?.NaturalDuration;
                if (naturalDuration.HasValue && naturalDuration.Value.TotalMilliseconds > 0)
                    return (int)naturalDuration.Value.TotalMilliseconds;
            }
            catch
            {
                // ignore
            }

            return 0;
        }

        /// <summary>Синхронизированные строки из LRC ([mm:ss.xx]text).</summary>
        private LyricData BuildLyricDataFromLrc(string lrcText)
        {
            var entries = new List<(int Start, string Text)>();
            _plainTexts.Clear();

            foreach (var raw in lrcText.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var line = raw.Trim();
                if (line.Length == 0)
                    continue;

                // Пропускаем метатеги [ar:], [ti:], [offset:] и т.п.
                if (!TryParseLrcLine(line, out var timestamp, out var text))
                    continue;

                entries.Add(((int)timestamp.TotalMilliseconds, text ?? string.Empty));
            }

            if (entries.Count == 0)
                return null;

            entries.Sort((a, b) => a.Start.CompareTo(b.Start));

            var lines = new List<LyricLine>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                var start = Math.Max(entries[i].Start, 0);
                var end = i + 1 < entries.Count && entries[i + 1].Start > start
                    ? entries[i + 1].Start
                    : start + DefaultLineDurationMs;

                var line = CreateTimedLine(entries[i].Text, start, end);
                lines.Add(line);
                _plainTexts.Add(line.PrimaryText);
            }

            return new LyricData(lines);
        }

        /// <summary>Строка с синхронизацией и посимвольными слогами (эффект «слово за словом»).</summary>
        private static LyricLine CreateTimedLine(string text, int startMs, int endMs)
        {
            text ??= string.Empty;

            var safeEnd = Math.Max(endMs, startMs + MinSyllableDurationMs);

            var syllables = BuildWordSyllables(text, startMs, safeEnd);

            return new LyricLine
            {
                StartMs = startMs,
                EndMs = safeEnd,
                PrimaryText = text,
                PrimarySyllables = syllables,
                IsPrimaryHasRealSyllableInfo = syllables.Count > 0
            };
        }

        /// <summary>
        /// Разбивает строку на «слоги» (слова с учётом пробелов) и распределяет время пропорционально длине.
        /// </summary>
        private static List<BaseLyric> BuildWordSyllables(string text, int startMs, int endMs)
        {
            var result = new List<BaseLyric>();

            if (string.IsNullOrEmpty(text))
            {
                result.Add(new BaseLyric { Text = " ", StartMs = startMs, EndMs = endMs, StartIndex = 0 });
                return result;
            }

            var segments = SplitIntoSegments(text);
            if (segments.Count == 0)
                return result;

            var totalChars = segments.Sum(s => s.Length);
            if (totalChars == 0)
                totalChars = 1;

            var duration = Math.Max(endMs - startMs, MinSyllableDurationMs);
            var cursorMs = (double)startMs;
            var charIndex = 0;

            foreach (var segment in segments)
            {
                var segDuration = duration * ((double)segment.Length / totalChars);
                var segStart = (int)Math.Round(cursorMs);
                cursorMs += segDuration;
                var segEnd = (int)Math.Round(cursorMs);

                if (segEnd <= segStart)
                    segEnd = segStart + MinSyllableDurationMs;

                result.Add(new BaseLyric
                {
                    Text = segment,
                    StartMs = segStart,
                    EndMs = segEnd,
                    StartIndex = charIndex
                });

                charIndex += segment.Length;
            }

            return result;
        }

        /// <summary>Делит строку на сегменты «слово + следующий пробел», чтобы сохранить исходную длину текста.</summary>
        private static List<string> SplitIntoSegments(string text)
        {
            var segments = new List<string>();
            var sb = new StringBuilder();

            foreach (var ch in text)
            {
                sb.Append(ch);

                if (char.IsWhiteSpace(ch))
                {
                    segments.Add(sb.ToString());
                    sb.Clear();
                }
            }

            if (sb.Length > 0)
                segments.Add(sb.ToString());

            return segments;
        }

        /// <summary>
        /// Текст без таймингов: строки отображаются статично (без синхронизации с плеером).
        /// <para>
        /// Каждая строка получает ровно один слог на весь текст строки. Без слога
        /// <see cref="RenderLyricsLine"/> не создаёт ни одного символа: строка не попадает
        /// в раскладку и не рисуется вовсе — именно из-за этого раньше «пропадал» текст
        /// из Genius/LRCLib без LRC.
        /// </para>
        /// <para>
        /// Тайминги строк условные (нужны только как границы для раскладки) — режим
        /// <see cref="LyricData.IsUntimed"/> отключает привязку к позиции воспроизведения.
        /// </para>
        /// </summary>
        private static LyricData BuildUntimedLyricData(IReadOnlyList<string> lines)
        {
            var result = new List<LyricLine>(lines.Count);

            var trackDuration = GetTrackDurationMs();
            if (trackDuration <= 0)
                trackDuration = lines.Count * DefaultLineDurationMs;

            var perLine = Math.Max(trackDuration / Math.Max(lines.Count, 1), MinSyllableDurationMs);

            for (int i = 0; i < lines.Count; i++)
            {
                var start = i * perLine;
                var end = start + perLine;
                var text = lines[i] ?? string.Empty;

                result.Add(new LyricLine
                {
                    StartMs = start,
                    EndMs = end,
                    PrimaryText = text,
                    // Один слог на всю строку: контрол раскладывает символы только внутри слога.
                    PrimarySyllables = new List<BaseLyric>
                    {
                        new BaseLyric
                        {
                            Text = text,
                            StartMs = start,
                            EndMs = end,
                            StartIndex = 0
                        }
                    },
                    // Реального посимвольного тайминга нет — эффект «слово за словом» отключается.
                    IsPrimaryHasRealSyllableInfo = false
                });
            }

            return LyricData.CreateUntimed(result);
        }

        private static List<string> ParsePlainLyrics(string plainText)
        {
            if (string.IsNullOrWhiteSpace(plainText))
                return new List<string>();

            return plainText
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToList();
        }

        private static bool TryParseLrcLine(string line, out TimeSpan timestamp, out string text)
        {
            timestamp = TimeSpan.Zero;
            text = null;

            if (!line.StartsWith("[") || line.IndexOf(']') <= 1)
                return false;

            var closeBracketIndex = line.IndexOf(']');
            var timePart = line.Substring(1, closeBracketIndex - 1);

            // Поддержка форматов: mm:ss.ff, mm:ss.fff, m:ss.ff, m:ss.fff
            string[] formats = { @"m\:ss\.ff", @"m\:ss\.fff", @"mm\:ss\.ff", @"mm\:ss\.fff" };

            bool parsed = false;
            foreach (var format in formats)
            {
                if (TimeSpan.TryParseExact(timePart, format, null, out timestamp))
                {
                    parsed = true;
                    break;
                }
            }

            if (!parsed)
                return false;

            text = closeBracketIndex + 1 < line.Length
                ? line.Substring(closeBracketIndex + 1).Trim()
                : string.Empty;

            return true;
        }

        #endregion

        #region Settings pane

        private const string SettingsPrefix = "lyricsView";
        private bool _settingsInitialized;

        /// <summary>
        /// Подавляет обработку изменения контролов при программном применении значений.
        /// Запись в БД при этом НЕ подавляется: снимок уже содержит применённые значения.
        /// </summary>
        private bool _isApplyingSettings;

        /// <summary>Набор настроек, уже разложенный по контролам — повторно не применяем.</summary>
        private string _appliedSettingsSnapshot;

        /// <summary>
        /// Снимок, который нужно разложить по контролам при следующей загрузке страницы.
        /// Нужен для возврата к сохранённым настройкам после «Сброса», когда строк ещё нет.
        /// </summary>
        private string _pendingSettingsSnapshotToApply;

        // Свойства для x:Bind (обновляются при изменении зависимых переключателей)
        public bool IsGlowAmountEnabled => !LyricsView.IsLyricsGlowEffectAmountAutoAdjust;
        public bool IsScaleAmountEnabled => !LyricsView.IsLyricsScaleEffectAmountAutoAdjust;
        public bool IsFloatAmountEnabled => !LyricsView.IsLyricsFloatAnimationAmountAutoAdjust;
        public bool IsFanEnabled => LyricsView.IsFanLyricsEnabled;
        public bool Is3DEnabled => LyricsView.Is3DLyricsEnabled;
        public bool IsBreathingEnabled => LyricsView.IsLyricsBrethingEffectEnabled;
        public bool IsWaveEnabled => LyricsView.LyricsDistortionMode == LyricsDistortionMode.Wave;
        public bool IsCurveEnabled => LyricsView.LyricsDistortionMode == LyricsDistortionMode.Curve;
        public bool IsTrailEnabled => LyricsView.IsLyricsTrailEffectEnabled;
        public bool IsKaraokeWaveEnabled => LyricsView.IsLyricsKaraokeWaveEnabled;
        public bool IsShadowEffectEnabled => LyricsView.IsLyricsShadowEffectEnabled;
        public bool IsMotionBlurEnabled => LyricsView.IsMotionBlurEnabled;
        public bool Is3DSupersamplingEnabled => LyricsView.Is3DSupersamplingEnabled;

        private void RefreshDependentBindings()
        {
            Bindings.Update();
        }

        // ---- Цвета ----

        /// <summary>Цвет в настройках хранится строкой ARGB (#AARRGGBB).</summary>
        private static string ColorToSetting(Windows.UI.Color color)
            => $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";

        private static Windows.UI.Color ReadColor(string key, Windows.UI.Color fallback)
        {
            var setting = DB.SettingsTable.GetSetting(SettingsPrefix + key, null);
            return TryParseColor(setting?.settingValue, out var color) ? color : fallback;
        }

        private static bool TryParseColor(string text, out Windows.UI.Color color)
        {
            color = Microsoft.UI.Colors.White;

            if (string.IsNullOrWhiteSpace(text))
                return false;

            var raw = text.Trim().TrimStart('#');

            // Поддержка форматов #RRGGBB и #AARRGGBB.
            if (raw.Length == 6)
                raw = "FF" + raw;

            if (raw.Length != 8
                || !byte.TryParse(raw.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var a)
                || !byte.TryParse(raw.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r)
                || !byte.TryParse(raw.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g)
                || !byte.TryParse(raw.Substring(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
            {
                return false;
            }

            color = Windows.UI.Color.FromArgb(a, r, g, b);
            return true;
        }

        private static Windows.UI.Color ApplyColor(string key, Windows.UI.Color fallback,
            Action<Windows.UI.Color> apply)
        {
            var value = ReadColor(key, fallback);
            apply(value);
            return value;
        }

        private static void SetSwatch(Microsoft.UI.Xaml.Controls.Border swatch, Windows.UI.Color color)
        {
            if (swatch == null)
                return;

            swatch.Background = new SolidColorBrush(color);
        }

        /// <summary>
        /// Открывает палитру для выбора цвета. Возвращает выбранный цвет
        /// (или null, если пользователь отменил выбор).
        /// </summary>
        private async Task<Windows.UI.Color?> PickColorAsync(Windows.UI.Color current)
        {
            var picker = new ColorPicker
            {
                Color = current,
                IsAlphaEnabled = false,
                IsColorChannelTextInputVisible = true,
                IsHexInputVisible = true,
                IsAlphaSliderVisible = false,
                IsMoreButtonVisible = false
            };

            var dialog = new ContentDialog
            {
                XamlRoot = this.XamlRoot,
                Title = "Цвет текста песни",
                Content = picker,
                PrimaryButtonText = "Применить",
                CloseButtonText = "Отмена",
                DefaultButton = ContentDialogButton.Primary
            };

            var result = await dialog.ShowAsync();
            return result == ContentDialogResult.Primary ? picker.Color : null;
        }

        /// <summary>
        /// Переключатель «Цвета по обложке трека». В полноэкранном режиме сразу
        /// применяет палитру или возвращает цвета из настроек.
        /// </summary>
        private void AutoColorFromCoverToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized || AutoColorFromCoverToggle == null)
                return;

            SaveSetting("autoColorFromCover", AutoColorFromCoverToggle.IsOn ? "1" : "0");

            if (!IsFullScreenMode)
                return;

            if (AutoColorFromCoverToggle.IsOn)
                ApplyCoverPaletteAnimated(VK_UI3.Services.CoverPaletteService.Current, animate: true);
            else
                RestoreLyricsColorsFromSettings();
        }

        private async void TextColorButton_Click(object sender, RoutedEventArgs e)
        {
            var picked = await PickColorAsync(LyricsView.LyricsTextColor);
            if (picked is not { } color)
                return;

            LyricsView.LyricsTextColor = color;
            SetSwatch(TextColorSwatch, color);
            SaveSetting("textColor", ColorToSetting(color));
        }

        private async void StrokeColorButton_Click(object sender, RoutedEventArgs e)
        {
            var picked = await PickColorAsync(LyricsView.LyricsStrokeColor);
            if (picked is not { } color)
                return;

            LyricsView.LyricsStrokeColor = color;
            SetSwatch(StrokeColorSwatch, color);
            SaveSetting("strokeColor", ColorToSetting(color));
        }

        private async void GlowColorButton_Click(object sender, RoutedEventArgs e)
        {
            var picked = await PickColorAsync(LyricsView.LyricsGlowColor);
            if (picked is not { } color)
                return;

            LyricsView.LyricsGlowColor = color;
            SetSwatch(GlowColorSwatch, color);
            SaveSetting("glowColor", ColorToSetting(color));
        }

        // ---- Шрифт ----

        /// <summary>
        /// Все семейства, которые умеет рисовать Win2D (то есть реально доступные системе).
        /// Заполняется один раз лениво: перечисление шрифтов небесплатно.
        /// </summary>
        private static string[] _systemFontFamilies;

        private static string[] GetSystemFontFamilies()
        {
            if (_systemFontFamilies != null)
                return _systemFontFamilies;

            try
            {
                _systemFontFamilies = Microsoft.Graphics.Canvas.Text.CanvasTextFormat
                    .GetSystemFontFamilies()
                    .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
                    .ToArray();
            }
            catch (Exception ex)
            {
                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"GetSystemFontFamilies: не удалось получить список — {ex.GetType().Name}: {ex.Message}");

                // Минимум, который точно отрисуется.
                _systemFontFamilies = new[] { "Segoe UI", "Arial", "Tahoma", "Times New Roman" };
            }

            return _systemFontFamilies;
        }

        /// <summary>Применяет семейство шрифта к тексту песни (и западные, и CJK-символы).</summary>
        private void ApplyFontFamily(string familyName)
        {
            if (string.IsNullOrWhiteSpace(familyName))
                return;

            familyName = familyName.Trim();

            LyricsView.LyricsWesternFontFamily = familyName;
            LyricsView.LyricsCJKFontFamily = familyName;

            if (FontFamilyBox.Text != familyName)
                FontFamilyBox.Text = familyName;
        }

        /// <summary>Подставляет подсказки по мере ввода.</summary>
        private void FontFamilyBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            // Интересует только ввод пользователя, а не программная установка Text.
            if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
                return;

            var query = sender.Text?.Trim() ?? string.Empty;

            var matches = string.IsNullOrEmpty(query)
                ? GetSystemFontFamilies()
                : GetSystemFontFamilies()
                    .Where(name => name.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                    .ToArray();

            sender.ItemsSource = matches;
        }

        private void FontFamilyBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
        {
            if (args.SelectedItem is not string familyName)
                return;

            sender.Text = familyName;
            ApplyFontFamily(familyName);
            SaveSetting("fontFamily", familyName);
        }

        private void FontFamilyBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            // Выбрали подсказку — берём её; иначе применяем введённый текст как имя семейства.
            var familyName = (args.ChosenSuggestion as string) ?? args.QueryText;

            if (string.IsNullOrWhiteSpace(familyName))
                return;

            ApplyFontFamily(familyName);
            SaveSetting("fontFamily", familyName.Trim());
        }

        private static double ApplyNumber(string key, double fallback, Action<double> apply)
        {
            var setting = DB.SettingsTable.GetSetting(SettingsPrefix + key, null);

            var value = fallback;
            if (setting != null
                && double.TryParse(setting.settingValue, NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var parsed)
                && !double.IsNaN(parsed) && !double.IsInfinity(parsed))
            {
                value = parsed;
            }

            apply(value);
            return value;
        }

        private static bool ApplyBool(string key, bool fallback, Action<bool> apply)
        {
            var setting = DB.SettingsTable.GetSetting(SettingsPrefix + key, null);
            var value = setting != null && bool.TryParse(setting.settingValue, out var parsed) ? parsed : fallback;

            apply(value);
            return value;
        }

        private static T ApplyEnum<T>(string key, T fallback, Action<T> apply) where T : struct, Enum
        {
            var setting = DB.SettingsTable.GetSetting(SettingsPrefix + key, null);
            var value = setting != null && Enum.TryParse<T>(setting.settingValue, out var parsed) ? parsed : fallback;

            apply(value);
            return value;
        }

        private void InitSettingsPane()
        {
            AlignmentCombo.ItemsSource = Enum.GetValues<LyricsTextAlignmentType>();
            OrientationCombo.ItemsSource = Enum.GetValues<LyricsContentOrientation>();
            FontWeightCombo.ItemsSource = Enum.GetValues<LyricFontWeight>();
            WordByWordCombo.ItemsSource = Enum.GetValues<LyricsWordByWordEffectMode>();
            GlowScopeCombo.ItemsSource = Enum.GetValues<LyricEffectScope>();
            EasingTypeCombo.ItemsSource = Enum.GetValues<AnimationEasingType>();
            EasingModeCombo.ItemsSource = Enum.GetValues<AnimationEaseMode>();
            DistortionCombo.ItemsSource = Enum.GetValues<LyricsDistortionMode>();

            // Пока страница не загружена, шаблон контрола ещё не применён (нет Canvas),
            // поэтому настройки раскладываются в OnLoaded — иначе изменения теряются.
            if (IsLoaded)
                ApplySavedSettings(force: true);
        }

        /// <summary>
        /// Применяет сохранённые настройки к контролам и тексту песни.
        /// Вызывается при загрузке страницы, при открытии панели настроек и после сброса.
        /// Повторное применение тех же значений пропускается, чтобы не вызывать лишний релейаут.
        /// </summary>
        /// <param name="force">Применить даже если настройки не менялись.</param>
        private void ApplySavedSettings(bool force = false)
        {
            var snapshot = BuildSettingsSnapshot();

            if (!force && snapshot == _appliedSettingsSnapshot)
                return;

            _settingsInitialized = false;
            _isApplyingSettings = true;
            try
            {
                LoadSettingsToControls();
            }
            finally
            {
                _isApplyingSettings = false;
                _settingsInitialized = true;
            }

            _appliedSettingsSnapshot = snapshot;
        }

        /// <summary>
        /// Восстанавливает значения по умолчанию из XAML для всех контролов настроек
        /// и переносит их в текст песни. Используется, когда сохранённых значений нет.
        /// </summary>
        private void ApplyDefaultSettings()
        {
            _settingsInitialized = false;
            _isApplyingSettings = true;
            try
            {
                var v = LyricsView;

                v.LyricsAlignmentType = LyricsTextAlignmentType.Center;
                v.LyricsTextColor = Microsoft.UI.Colors.White;
                v.LyricsStrokeColor = Microsoft.UI.Colors.White;
                v.LyricsGlowColor = Microsoft.UI.Colors.White;
                v.LyricsLineContentOrientation = LyricsContentOrientation.Vertical;
                v.AutoWrap = true;
                v.PlayingLineTopOffset = 45;
                v.LyricsLineOverallSpacingFactor = 0.6;
                v.LyricsLineInnerSpacingFactor = 0.1;

                v.LyricsWesternFontFamily = LyricSettingsDefaults.FontFamily;
                v.LyricsCJKFontFamily = LyricSettingsDefaults.FontFamily;
                FontFamilyBox.Text = LyricSettingsDefaults.FontFamily;

                v.LyricsFontWeight = LyricFontWeight.SemiBold;
                v.OriginalLyricsFontSize = 24;
                v.TranslatedLyricsFontSize = 12;
                v.IsDynamicLyricsFontSize = true;
                v.LyricsFontStrokeWidth = 0;
                v.IsRightToLeftLyric = false;

                v.PlayedOriginalLyricsOpacity = 100;
                v.UnplayedOriginalLyricsOpacity = 35;
                v.TranslatedLyricsOpacity = 70;

                v.WordByWordEffectMode = LyricsWordByWordEffectMode.Auto;
                v.IsLyricsBlurEffectEnabled = true;
                v.IsLyricsFadeOutEffectEnabled = true;
                v.IsLyricsOutOfSightEffectEnabled = true;

                v.IsLyricsGlowEffectEnabled = true;
                v.LyricsGlowEffectScope = LyricEffectScope.LongDurationSyllable;
                v.LyricsGlowEffectLongSyllableDuration = 700;
                v.IsLyricsGlowEffectAmountAutoAdjust = true;
                v.LyricsGlowEffectAmount = 8;

                v.IsLyricsScaleEffectEnabled = true;
                v.LyricsScaleEffectLongSyllableDuration = 700;
                v.IsLyricsScaleEffectAmountAutoAdjust = true;
                v.LyricsScaleEffectAmount = 115;

                v.IsLyricsFloatAnimationEnabled = true;
                v.IsLyricsFloatAnimationAmountAutoAdjust = true;
                v.LyricsFloatAnimationAmount = 8;
                v.LyricsFloatAnimationDuration = 450;

                v.LyricsScrollEasingType = AnimationEasingType.Quad;
                v.LyricsScrollEasingMode = AnimationEaseMode.Out;
                v.LyricsScrollDuration = 500;
                v.TimelineSyncThreshold = 150;

                v.IsFanLyricsEnabled = false;
                v.FanLyricsAngle = 30;

                v.Is3DLyricsEnabled = false;
                v.Lyrics3DXAngle = 30;
                v.Lyrics3DYAngle = 0;
                v.Lyrics3DZAngle = 0;
                v.Lyrics3DDepth = 1000;
                v.Lyrics3DAutoFitLayout = false;

                v.IsLyricsBrethingEffectEnabled = false;
                v.LyricsBreathingIntensity = 80;

                v.IsLyricsShadowEffectEnabled = false;
                v.PositionOffset = 0;
                v.IsScrollViewerEnabled = true;

                // ---- Новые эффекты ----
                v.LyricsDistortionMode = LyricsDistortionMode.None;
                v.LyricsWaveAmplitude = 12;
                v.LyricsWaveLength = 220;
                v.LyricsWaveSpeed = 60;
                v.LyricsCurveAmount = 30;
                v.LyricsCurveRadius = 600;
                v.IsLyricsMirrorEnabled = false;
                v.IsLyricsTrailEffectEnabled = false;
                v.LyricsTrailLength = 3;
                v.LyricsTrailOffset = 6;
                v.LyricsTrailOpacity = 30;
                v.IsLyricsKaraokeWaveEnabled = false;
                v.LyricsKaraokeWaveWidth = 0.35;
                v.LyricsKaraokeWaveBoost = 1.35;
                v.LyricsShadowBlur = 4;
                v.LyricsShadowOffsetX = 0;
                v.LyricsShadowOffsetY = 2;
                v.LyricsShadowColor = Windows.UI.Color.FromArgb(160, 0, 0, 0);

                // ---- Оптимизации ----
                v.IsMotionBlurEnabled = false;
                v.MotionBlurAmount = 6;
                v.Is3DSupersamplingEnabled = false;
                v.Lyrics3DSupersamplingScale = 2;
                v.IsMouseHitCacheEnabled = true;
            }
            finally
            {
                _isApplyingSettings = false;
                _settingsInitialized = true;
            }

            RefreshDependentBindings();
            _appliedSettingsSnapshot = null;

            // Панель настроек могла быть ещё не открыта — при следующем открытии
            // она разложит значения по контролам.
            _pendingSettingsSnapshotToApply = BuildSettingsSnapshot();
        }

        /// <summary>Снимок сохранённых настроек для быстрого сравнения.</summary>
        private static string BuildSettingsSnapshot()
        {
            var builder = new StringBuilder();
            foreach (var key in SettingsKeys)
                builder.Append(key).Append('=').Append(DB.SettingsTable.GetSetting(SettingsPrefix + key, null)?.settingValue).Append(';');

            return builder.ToString();
        }

        /// <summary>Читает сохранённые значения и раскладывает по контролам.</summary>
        /// <summary>
        /// Единственная точка применения настроек: читает сохранённые значения (или дефолты)
        /// и раскладывает их ОДНОВРЕМЕННО в контролы панели и в <see cref="LyricsView"/>.
        /// </summary>
        private void LoadSettingsToControls()
        {
            var v = LyricsView;

            // ---- Разметка ----
            AlignmentCombo.SelectedItem = ApplyEnum("alignment", LyricSettingsDefaults.Alignment,
                x => v.LyricsAlignmentType = x);

            OrientationCombo.SelectedItem = ApplyEnum("orientation", LyricSettingsDefaults.Orientation,
                x => v.LyricsLineContentOrientation = x);

            AutoWrapToggle.IsOn = ApplyBool("autowrap", LyricSettingsDefaults.AutoWrap,
                x => v.AutoWrap = x);

            TopOffsetSlider.Value = ApplyNumber("topOffset", LyricSettingsDefaults.TopOffset,
                x => v.PlayingLineTopOffset = (int)x);

            OverallSpacingSlider.Value = ApplyNumber("overallSpacing", LyricSettingsDefaults.OverallSpacing,
                x => v.LyricsLineOverallSpacingFactor = x);

            InnerSpacingSlider.Value = ApplyNumber("innerSpacing", LyricSettingsDefaults.InnerSpacing,
                x => v.LyricsLineInnerSpacingFactor = x);

            // ---- Цвета ----
            // Автоподбор по обложке: значение только отображается здесь, цвета ниже не трогает.
            if (AutoColorFromCoverToggle != null)
                AutoColorFromCoverToggle.IsOn = IsAutoColorFromCoverEnabled();

            // В полноэкранном плеере при включённом автоподборе цвета принадлежат палитре
            // обложки: настройки их НЕ перезаписывают (иначе палитра и настройки
            // перекрашивают текст по кругу). Сва́тчи показывают фактические цвета.
            var paletteOwnsColors = IsFullScreenMode && IsAutoColorFromCoverEnabled();

            var textColor = ApplyColor("textColor", LyricSettingsDefaults.TextColor,
                x => { if (!paletteOwnsColors) v.LyricsTextColor = x; });
            SetSwatch(TextColorSwatch, paletteOwnsColors ? v.LyricsTextColor : textColor);

            var strokeColor = ApplyColor("strokeColor", LyricSettingsDefaults.StrokeColor,
                x => { if (!paletteOwnsColors) v.LyricsStrokeColor = x; });
            SetSwatch(StrokeColorSwatch, paletteOwnsColors ? v.LyricsStrokeColor : strokeColor);

            var glowColor = ApplyColor("glowColor", LyricSettingsDefaults.GlowColor,
                x => { if (!paletteOwnsColors) v.LyricsGlowColor = x; });
            SetSwatch(GlowColorSwatch, paletteOwnsColors ? v.LyricsGlowColor : glowColor);

            // ---- Шрифт ----
            var savedFontFamily = DB.SettingsTable.GetSetting(SettingsPrefix + "fontFamily", null)?.settingValue;

            if (string.IsNullOrWhiteSpace(savedFontFamily))
                savedFontFamily = LyricSettingsDefaults.FontFamily;

            FontFamilyBox.Text = savedFontFamily;
            v.LyricsWesternFontFamily = savedFontFamily;
            v.LyricsCJKFontFamily = savedFontFamily;

            FontWeightCombo.SelectedItem = ApplyEnum("fontWeight", LyricSettingsDefaults.FontWeight,
                x => v.LyricsFontWeight = x);

            FontSizeSlider.Value = ApplyNumber("fontSize", LyricSettingsDefaults.FontSize,
                x => v.OriginalLyricsFontSize = (int)x);

            TranslatedFontSizeSlider.Value = ApplyNumber("translatedFontSize", LyricSettingsDefaults.TranslatedFontSize,
                x => v.TranslatedLyricsFontSize = (int)x);

            DynamicFontSizeToggle.IsOn = ApplyBool("dynamicFontSize", LyricSettingsDefaults.DynamicFontSize,
                x => v.IsDynamicLyricsFontSize = x);

            StrokeWidthSlider.Value = ApplyNumber("strokeWidth", LyricSettingsDefaults.StrokeWidth,
                x => v.LyricsFontStrokeWidth = (int)x);

            RtlToggle.IsOn = ApplyBool("rtl", LyricSettingsDefaults.Rtl,
                x => v.IsRightToLeftLyric = x);

            // ---- Прозрачность ----
            PlayedOpacitySlider.Value = ApplyNumber("playedOpacity", LyricSettingsDefaults.PlayedOpacity,
                x => v.PlayedOriginalLyricsOpacity = (int)x);

            UnplayedOpacitySlider.Value = ApplyNumber("unplayedOpacity", LyricSettingsDefaults.UnplayedOpacity,
                x => v.UnplayedOriginalLyricsOpacity = (int)x);

            TranslatedOpacitySlider.Value = ApplyNumber("translatedOpacity", LyricSettingsDefaults.TranslatedOpacity,
                x => v.TranslatedLyricsOpacity = (int)x);

            // ---- Прокрутка ----
            EasingTypeCombo.SelectedItem = ApplyEnum("easingType", LyricSettingsDefaults.EasingType,
                x => v.LyricsScrollEasingType = x);

            EasingModeCombo.SelectedItem = ApplyEnum("easingMode", LyricSettingsDefaults.EasingMode,
                x => v.LyricsScrollEasingMode = x);

            ScrollDurationSlider.Value = ApplyNumber("scrollDuration", LyricSettingsDefaults.ScrollDuration,
                x => v.LyricsScrollDuration = (int)x);

            SyncThresholdSlider.Value = ApplyNumber("syncThreshold", LyricSettingsDefaults.SyncThreshold,
                x => v.TimelineSyncThreshold = (int)x);

            // ---- Прочее ----
            ShadowToggle.IsOn = ApplyBool("shadow", LyricSettingsDefaults.Shadow,
                x => v.IsLyricsShadowEffectEnabled = x);

            PositionOffsetSlider.Value = ApplyNumber("positionOffset", LyricSettingsDefaults.PositionOffset,
                x => v.PositionOffset = (int)x);

            ScrollViewerToggle.IsOn = ApplyBool("scrollViewer", LyricSettingsDefaults.ScrollViewer,
                x => v.IsScrollViewerEnabled = x);

            // ---- Эффекты ----
            WordByWordCombo.SelectedItem = ApplyEnum("wordByWord", LyricSettingsDefaults.WordByWord,
                x => v.WordByWordEffectMode = x);

            BlurToggle.IsOn = ApplyBool("blur", LyricSettingsDefaults.Blur,
                x => v.IsLyricsBlurEffectEnabled = x);

            FadeOutToggle.IsOn = ApplyBool("fadeOut", LyricSettingsDefaults.FadeOut,
                x => v.IsLyricsFadeOutEffectEnabled = x);

            OutOfSightToggle.IsOn = ApplyBool("outOfSight", LyricSettingsDefaults.OutOfSight,
                x => v.IsLyricsOutOfSightEffectEnabled = x);

            // ---- Свечение ----
            GlowToggle.IsOn = ApplyBool("glow", LyricSettingsDefaults.Glow,
                x => v.IsLyricsGlowEffectEnabled = x);

            GlowScopeCombo.SelectedItem = ApplyEnum("glowScope", LyricSettingsDefaults.GlowScope,
                x => v.LyricsGlowEffectScope = x);

            GlowLongSyllableSlider.Value = ApplyNumber("glowLongSyllable", LyricSettingsDefaults.GlowLongSyllable,
                x => v.LyricsGlowEffectLongSyllableDuration = (int)x);

            GlowAutoAmountToggle.IsOn = ApplyBool("glowAutoAmount", LyricSettingsDefaults.GlowAutoAmount,
                x => v.IsLyricsGlowEffectAmountAutoAdjust = x);

            GlowAmountSlider.Value = ApplyNumber("glowAmount", LyricSettingsDefaults.GlowAmount,
                x => v.LyricsGlowEffectAmount = (int)x);

            // ---- Масштаб ----
            ScaleToggle.IsOn = ApplyBool("scale", LyricSettingsDefaults.Scale,
                x => v.IsLyricsScaleEffectEnabled = x);

            ScaleLongSyllableSlider.Value = ApplyNumber("scaleLongSyllable", LyricSettingsDefaults.ScaleLongSyllable,
                x => v.LyricsScaleEffectLongSyllableDuration = (int)x);

            ScaleAutoAmountToggle.IsOn = ApplyBool("scaleAutoAmount", LyricSettingsDefaults.ScaleAutoAmount,
                x => v.IsLyricsScaleEffectAmountAutoAdjust = x);

            ScaleAmountSlider.Value = ApplyNumber("scaleAmount", LyricSettingsDefaults.ScaleAmount,
                x => v.LyricsScaleEffectAmount = (int)x);

            // ---- Плавающая анимация ----
            FloatToggle.IsOn = ApplyBool("float", LyricSettingsDefaults.Float,
                x => v.IsLyricsFloatAnimationEnabled = x);

            FloatAutoAmountToggle.IsOn = ApplyBool("floatAutoAmount", LyricSettingsDefaults.FloatAutoAmount,
                x => v.IsLyricsFloatAnimationAmountAutoAdjust = x);

            FloatAmountSlider.Value = ApplyNumber("floatAmount", LyricSettingsDefaults.FloatAmount,
                x => v.LyricsFloatAnimationAmount = (int)x);

            FloatDurationSlider.Value = ApplyNumber("floatDuration", LyricSettingsDefaults.FloatDuration,
                x => v.LyricsFloatAnimationDuration = (int)x);

            // ---- Веер ----
            FanToggle.IsOn = ApplyBool("fan", LyricSettingsDefaults.Fan,
                x => v.IsFanLyricsEnabled = x);

            FanAngleSlider.Value = ApplyNumber("fanAngle", LyricSettingsDefaults.FanAngle,
                x => v.FanLyricsAngle = (int)x);

            // ---- 3D ----
            ThreeDToggle.IsOn = ApplyBool("threeD", LyricSettingsDefaults.ThreeD,
                x => v.Is3DLyricsEnabled = x);

            ThreeDXSlider.Value = ApplyNumber("threeDX", LyricSettingsDefaults.ThreeDX,
                x => v.Lyrics3DXAngle = (int)x);

            ThreeDYSlider.Value = ApplyNumber("threeDY", LyricSettingsDefaults.ThreeDY,
                x => v.Lyrics3DYAngle = (int)x);

            ThreeDZSlider.Value = ApplyNumber("threeDZ", LyricSettingsDefaults.ThreeDZ,
                x => v.Lyrics3DZAngle = (int)x);

            ThreeDDepthSlider.Value = ApplyNumber("threeDDepth", LyricSettingsDefaults.ThreeDDepth,
                x => v.Lyrics3DDepth = (int)x);

            ThreeDAutoFitToggle.IsOn = ApplyBool("threeDAutoFit", LyricSettingsDefaults.ThreeDAutoFit,
                x => v.Lyrics3DAutoFitLayout = x);

            // ---- Дыхание ----
            BreathingToggle.IsOn = ApplyBool("breathing", LyricSettingsDefaults.Breathing,
                x => v.IsLyricsBrethingEffectEnabled = x);

            BreathingIntensitySlider.Value = ApplyNumber("breathingIntensity", LyricSettingsDefaults.BreathingIntensity,
                x => v.LyricsBreathingIntensity = (int)x);

            // ---- Искажение раскладки ----
            DistortionCombo.SelectedItem = ApplyEnum("distortionMode", LyricSettingsDefaults.DistortionMode,
                x => v.LyricsDistortionMode = x);

            WaveAmplitudeSlider.Value = ApplyNumber("waveAmplitude", LyricSettingsDefaults.WaveAmplitude,
                x => v.LyricsWaveAmplitude = x);

            WaveLengthSlider.Value = ApplyNumber("waveLength", LyricSettingsDefaults.WaveLength,
                x => v.LyricsWaveLength = x);

            WaveSpeedSlider.Value = ApplyNumber("waveSpeed", LyricSettingsDefaults.WaveSpeed,
                x => v.LyricsWaveSpeed = x);

            CurveAmountSlider.Value = ApplyNumber("curveAmount", LyricSettingsDefaults.CurveAmount,
                x => v.LyricsCurveAmount = x);

            CurveRadiusSlider.Value = ApplyNumber("curveRadius", LyricSettingsDefaults.CurveRadius,
                x => v.LyricsCurveRadius = x);

            MirrorToggle.IsOn = ApplyBool("mirror", LyricSettingsDefaults.Mirror,
                x => v.IsLyricsMirrorEnabled = x);

            // ---- Шлейф ----
            TrailToggle.IsOn = ApplyBool("trail", LyricSettingsDefaults.Trail,
                x => v.IsLyricsTrailEffectEnabled = x);

            TrailLengthSlider.Value = ApplyNumber("trailLength", LyricSettingsDefaults.TrailLength,
                x => v.LyricsTrailLength = (int)x);

            TrailOffsetSlider.Value = ApplyNumber("trailOffset", LyricSettingsDefaults.TrailOffset,
                x => v.LyricsTrailOffset = x);

            TrailOpacitySlider.Value = ApplyNumber("trailOpacity", LyricSettingsDefaults.TrailOpacity,
                x => v.LyricsTrailOpacity = x);

            // ---- Караоке-волна ----
            KaraokeWaveToggle.IsOn = ApplyBool("karaokeWave", LyricSettingsDefaults.KaraokeWave,
                x => v.IsLyricsKaraokeWaveEnabled = x);

            KaraokeWaveWidthSlider.Value = ApplyNumber("karaokeWaveWidth", LyricSettingsDefaults.KaraokeWaveWidth,
                x => v.LyricsKaraokeWaveWidth = x);

            KaraokeWaveBoostSlider.Value = ApplyNumber("karaokeWaveBoost", LyricSettingsDefaults.KaraokeWaveBoost,
                x => v.LyricsKaraokeWaveBoost = x);

            // ---- Тень текста (расширенная) ----
            ShadowEffectToggle.IsOn = ApplyBool("shadowEffect", LyricSettingsDefaults.ShadowEffect,
                x => v.IsLyricsShadowEffectEnabled = x);

            ShadowBlurSlider.Value = ApplyNumber("shadowBlur", LyricSettingsDefaults.ShadowBlur,
                x => v.LyricsShadowBlur = x);

            ShadowOffsetXSlider.Value = ApplyNumber("shadowOffsetX", LyricSettingsDefaults.ShadowOffsetX,
                x => v.LyricsShadowOffsetX = x);

            ShadowOffsetYSlider.Value = ApplyNumber("shadowOffsetY", LyricSettingsDefaults.ShadowOffsetY,
                x => v.LyricsShadowOffsetY = x);

            var shadowColor = ApplyColor("shadowColor", LyricSettingsDefaults.ShadowColor,
                x => v.LyricsShadowColor = x);
            SetSwatch(ShadowColorSwatch, shadowColor);

            // ---- Оптимизация ----
            MotionBlurToggle.IsOn = ApplyBool("motionBlur", LyricSettingsDefaults.MotionBlur,
                x => v.IsMotionBlurEnabled = x);

            MotionBlurAmountSlider.Value = ApplyNumber("motionBlurAmount", LyricSettingsDefaults.MotionBlurAmount,
                x => v.MotionBlurAmount = x);

            ThreeDSupersamplingToggle.IsOn = ApplyBool("threeDSupersampling", LyricSettingsDefaults.ThreeDSupersampling,
                x => v.Is3DSupersamplingEnabled = x);

            ThreeDSupersamplingScaleSlider.Value = ApplyNumber("threeDSupersamplingScale", LyricSettingsDefaults.ThreeDSupersamplingScale,
                x => v.Lyrics3DSupersamplingScale = (int)x);

            MouseHitCacheToggle.IsOn = ApplyBool("mouseHitCache", LyricSettingsDefaults.MouseHitCache,
                x => v.IsMouseHitCacheEnabled = x);

            RefreshDependentBindings();
        }

        // ---- Хелперы чтения/записи настроек ----

        private static double ReadNumber(string key, double fallback)
        {
            var setting = DB.SettingsTable.GetSetting(SettingsPrefix + key, null);

            if (setting != null
                && double.TryParse(setting.settingValue, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var parsed)
                && !double.IsNaN(parsed)
                && !double.IsInfinity(parsed))
            {
                return parsed;
            }

            return fallback;
        }

        private static bool ReadBool(string key, bool fallback)
        {
            var setting = DB.SettingsTable.GetSetting(SettingsPrefix + key, null);
            return setting != null && bool.TryParse(setting.settingValue, out var parsed) ? parsed : fallback;
        }

        private static T ReadEnum<T>(string key, T fallback) where T : struct, Enum
        {
            var setting = DB.SettingsTable.GetSetting(SettingsPrefix + key, null);
            return setting != null && Enum.TryParse<T>(setting.settingValue, out var parsed) ? parsed : fallback;
        }

        private void SaveSetting(string key, object value)
        {
            // Запись не подавляется при программном применении: значения пришли
            // из настроек/дефолтов и должны сохраниться, иначе панель и текст
            // начинают жить разными настройками. Дедупликация — забота SettingsTable.

            var text = value switch
            {
                double d => d.ToString(System.Globalization.CultureInfo.InvariantCulture),
                bool b => b.ToString(),
                _ => value?.ToString()
            };

            if (text != null)
                DB.SettingsTable.SetSetting(SettingsPrefix + key, text);
        }

        // ---- Открытие/закрытие панели ----

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            if (SettingsPane.Visibility == Visibility.Visible)
                CloseSettings();
            else
                OpenSettings();
        }

        private void CloseSettingsButton_Click(object sender, RoutedEventArgs e) => CloseSettings();

        private void OpenSettings()
        {
            CloseSettingsStoryboard.Pause();
            SettingsPane.Visibility = Visibility.Visible;
            SettingsPane.Width = 0;
            OpenSettingsStoryboard.Begin();

            // Контролы и LyricsView уже синхронизированы в OnLoaded/сбросе,
            // повторное применение не требуется. Оставляем force-вызов на случай,
            // если настройки изменились вне этой страницы.
            ApplySavedSettings();
        }

        private void CloseSettings()
        {
            OpenSettingsStoryboard.Pause();
            CloseSettingsStoryboard.Completed -= CloseSettingsStoryboard_Completed;
            CloseSettingsStoryboard.Completed += CloseSettingsStoryboard_Completed;
            CloseSettingsStoryboard.Begin();
        }

        private void CloseSettingsStoryboard_Completed(object sender, object e)
        {
            CloseSettingsStoryboard.Completed -= CloseSettingsStoryboard_Completed;
            SettingsPane.Visibility = Visibility.Collapsed;
            SettingsPane.Width = 380;
        }

        /// <summary>Переключение между меню «Стиль» и «Эффекты».</summary>
        private void SettingsSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
        {
            var isEffects = SettingsSelector.SelectedItem == SettingsSelector.Items[1];

            StyleScroll.Visibility = isEffects ? Visibility.Collapsed : Visibility.Visible;
            EffectsScroll.Visibility = isEffects ? Visibility.Visible : Visibility.Collapsed;

            RefreshDependentBindings();
        }

        // ---- Обработчики: Стиль ----

        private void AlignmentCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_settingsInitialized || AlignmentCombo.SelectedItem is not LyricsTextAlignmentType value)
                return;

            LyricsView.LyricsAlignmentType = value;
            SaveSetting("alignment", value);
        }

        private void OrientationCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_settingsInitialized || OrientationCombo.SelectedItem is not LyricsContentOrientation value)
                return;

            LyricsView.LyricsLineContentOrientation = value;
            SaveSetting("orientation", value);
        }

        private void AutoWrapToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.AutoWrap = AutoWrapToggle.IsOn;
            SaveSetting("autowrap", AutoWrapToggle.IsOn);
        }

        private void TopOffsetSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.PlayingLineTopOffset = (int)e.NewValue;
            SaveSetting("topOffset", e.NewValue);
        }

        private void OverallSpacingSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsLineOverallSpacingFactor = e.NewValue;
            SaveSetting("overallSpacing", e.NewValue);
        }

        private void InnerSpacingSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsLineInnerSpacingFactor = e.NewValue;
            SaveSetting("innerSpacing", e.NewValue);
        }

        private void FontWeightCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_settingsInitialized || FontWeightCombo.SelectedItem is not LyricFontWeight value)
                return;

            LyricsView.LyricsFontWeight = value;
            SaveSetting("fontWeight", value);
        }

        private void FontSizeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.OriginalLyricsFontSize = (int)e.NewValue;
            SaveSetting("fontSize", e.NewValue);
        }

        private void TranslatedFontSizeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.TranslatedLyricsFontSize = (int)e.NewValue;
            SaveSetting("translatedFontSize", e.NewValue);
        }

        private void DynamicFontSizeToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.IsDynamicLyricsFontSize = DynamicFontSizeToggle.IsOn;
            SaveSetting("dynamicFontSize", DynamicFontSizeToggle.IsOn);
        }

        private void StrokeWidthSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsFontStrokeWidth = (int)e.NewValue;
            SaveSetting("strokeWidth", e.NewValue);
        }

        private void RtlToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.IsRightToLeftLyric = RtlToggle.IsOn;
            SaveSetting("rtl", RtlToggle.IsOn);
        }

        private void PlayedOpacitySlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.PlayedOriginalLyricsOpacity = (int)e.NewValue;
            SaveSetting("playedOpacity", e.NewValue);
        }

        private void UnplayedOpacitySlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.UnplayedOriginalLyricsOpacity = (int)e.NewValue;
            SaveSetting("unplayedOpacity", e.NewValue);
        }

        private void TranslatedOpacitySlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.TranslatedLyricsOpacity = (int)e.NewValue;
            SaveSetting("translatedOpacity", e.NewValue);
        }

        private void EasingTypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_settingsInitialized || EasingTypeCombo.SelectedItem is not AnimationEasingType value)
                return;

            LyricsView.LyricsScrollEasingType = value;
            SaveSetting("easingType", value);
        }

        private void EasingModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_settingsInitialized || EasingModeCombo.SelectedItem is not AnimationEaseMode value)
                return;

            LyricsView.LyricsScrollEasingMode = value;
            SaveSetting("easingMode", value);
        }

        private void ScrollDurationSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsScrollDuration = (int)e.NewValue;
            SaveSetting("scrollDuration", e.NewValue);
        }

        private void SyncThresholdSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.TimelineSyncThreshold = (int)e.NewValue;
            SaveSetting("syncThreshold", e.NewValue);
        }

        private void ShadowToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.IsLyricsShadowEffectEnabled = ShadowToggle.IsOn;
            SaveSetting("shadow", ShadowToggle.IsOn);
        }

        private void PositionOffsetSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.PositionOffset = (int)e.NewValue;
            SaveSetting("positionOffset", e.NewValue);
        }

        private void ScrollViewerToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.IsScrollViewerEnabled = ScrollViewerToggle.IsOn;
            SaveSetting("scrollViewer", ScrollViewerToggle.IsOn);
        }

        // ---- Обработчики: Эффекты ----

        private void WordByWordCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_settingsInitialized || WordByWordCombo.SelectedItem is not LyricsWordByWordEffectMode value)
                return;

            LyricsView.WordByWordEffectMode = value;
            SaveSetting("wordByWord", value);
        }

        private void BlurToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.IsLyricsBlurEffectEnabled = BlurToggle.IsOn;
            SaveSetting("blur", BlurToggle.IsOn);
        }

        private void FadeOutToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.IsLyricsFadeOutEffectEnabled = FadeOutToggle.IsOn;
            SaveSetting("fadeOut", FadeOutToggle.IsOn);
        }

        private void OutOfSightToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.IsLyricsOutOfSightEffectEnabled = OutOfSightToggle.IsOn;
            SaveSetting("outOfSight", OutOfSightToggle.IsOn);
        }

        private void GlowToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.IsLyricsGlowEffectEnabled = GlowToggle.IsOn;
            SaveSetting("glow", GlowToggle.IsOn);
        }

        private void GlowScopeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_settingsInitialized || GlowScopeCombo.SelectedItem is not LyricEffectScope value)
                return;

            LyricsView.LyricsGlowEffectScope = value;
            SaveSetting("glowScope", value);
        }

        private void GlowLongSyllableSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsGlowEffectLongSyllableDuration = (int)e.NewValue;
            SaveSetting("glowLongSyllable", e.NewValue);
        }

        private void GlowAutoAmountToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.IsLyricsGlowEffectAmountAutoAdjust = GlowAutoAmountToggle.IsOn;
            SaveSetting("glowAutoAmount", GlowAutoAmountToggle.IsOn);
            RefreshDependentBindings();
        }

        private void GlowAmountSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsGlowEffectAmount = (int)e.NewValue;
            SaveSetting("glowAmount", e.NewValue);
        }

        private void ScaleToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.IsLyricsScaleEffectEnabled = ScaleToggle.IsOn;
            SaveSetting("scale", ScaleToggle.IsOn);
        }

        private void ScaleLongSyllableSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsScaleEffectLongSyllableDuration = (int)e.NewValue;
            SaveSetting("scaleLongSyllable", e.NewValue);
        }

        private void ScaleAutoAmountToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.IsLyricsScaleEffectAmountAutoAdjust = ScaleAutoAmountToggle.IsOn;
            SaveSetting("scaleAutoAmount", ScaleAutoAmountToggle.IsOn);
            RefreshDependentBindings();
        }

        private void ScaleAmountSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsScaleEffectAmount = (int)e.NewValue;
            SaveSetting("scaleAmount", e.NewValue);
        }

        private void FloatToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.IsLyricsFloatAnimationEnabled = FloatToggle.IsOn;
            SaveSetting("float", FloatToggle.IsOn);
        }

        private void FloatAutoAmountToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.IsLyricsFloatAnimationAmountAutoAdjust = FloatAutoAmountToggle.IsOn;
            SaveSetting("floatAutoAmount", FloatAutoAmountToggle.IsOn);
            RefreshDependentBindings();
        }

        private void FloatAmountSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsFloatAnimationAmount = (int)e.NewValue;
            SaveSetting("floatAmount", e.NewValue);
        }

        private void FloatDurationSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsFloatAnimationDuration = (int)e.NewValue;
            SaveSetting("floatDuration", e.NewValue);
        }

        private void FanToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.IsFanLyricsEnabled = FanToggle.IsOn;
            SaveSetting("fan", FanToggle.IsOn);
            RefreshDependentBindings();
        }

        private void FanAngleSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.FanLyricsAngle = (int)e.NewValue;
            SaveSetting("fanAngle", e.NewValue);
        }

        private void ThreeDToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.Is3DLyricsEnabled = ThreeDToggle.IsOn;
            SaveSetting("threeD", ThreeDToggle.IsOn);
            RefreshDependentBindings();
        }

        private void ThreeDXSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.Lyrics3DXAngle = (int)e.NewValue;
            SaveSetting("threeDX", e.NewValue);
        }

        private void ThreeDYSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.Lyrics3DYAngle = (int)e.NewValue;
            SaveSetting("threeDY", e.NewValue);
        }

        private void ThreeDZSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.Lyrics3DZAngle = (int)e.NewValue;
            SaveSetting("threeDZ", e.NewValue);
        }

        private void ThreeDDepthSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.Lyrics3DDepth = (int)e.NewValue;
            SaveSetting("threeDDepth", e.NewValue);
        }

        private void ThreeDAutoFitToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.Lyrics3DAutoFitLayout = ThreeDAutoFitToggle.IsOn;
            SaveSetting("threeDAutoFit", ThreeDAutoFitToggle.IsOn);
        }

        private void BreathingToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.IsLyricsBrethingEffectEnabled = BreathingToggle.IsOn;
            SaveSetting("breathing", BreathingToggle.IsOn);
            RefreshDependentBindings();
        }

        private void BreathingIntensitySlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsBreathingIntensity = (int)e.NewValue;
            SaveSetting("breathingIntensity", e.NewValue);
        }

        // ---- Обработчики: Искажение раскладки ----

        private void DistortionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_settingsInitialized || DistortionCombo.SelectedItem is not LyricsDistortionMode value)
                return;

            LyricsView.LyricsDistortionMode = value;
            SaveSetting("distortionMode", value);
            RefreshDependentBindings();
        }

        private void WaveAmplitudeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsWaveAmplitude = e.NewValue;
            SaveSetting("waveAmplitude", e.NewValue);
        }

        private void WaveLengthSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsWaveLength = e.NewValue;
            SaveSetting("waveLength", e.NewValue);
        }

        private void WaveSpeedSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsWaveSpeed = e.NewValue;
            SaveSetting("waveSpeed", e.NewValue);
        }

        private void CurveAmountSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsCurveAmount = e.NewValue;
            SaveSetting("curveAmount", e.NewValue);
        }

        private void CurveRadiusSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsCurveRadius = e.NewValue;
            SaveSetting("curveRadius", e.NewValue);
        }

        private void MirrorToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.IsLyricsMirrorEnabled = MirrorToggle.IsOn;
            SaveSetting("mirror", MirrorToggle.IsOn);
        }

        // ---- Обработчики: Шлейф ----

        private void TrailToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.IsLyricsTrailEffectEnabled = TrailToggle.IsOn;
            SaveSetting("trail", TrailToggle.IsOn);
            RefreshDependentBindings();
        }

        private void TrailLengthSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsTrailLength = (int)e.NewValue;
            SaveSetting("trailLength", e.NewValue);
        }

        private void TrailOffsetSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsTrailOffset = e.NewValue;
            SaveSetting("trailOffset", e.NewValue);
        }

        private void TrailOpacitySlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsTrailOpacity = e.NewValue;
            SaveSetting("trailOpacity", e.NewValue);
        }

        // ---- Обработчики: Караоке-волна ----

        private void KaraokeWaveToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.IsLyricsKaraokeWaveEnabled = KaraokeWaveToggle.IsOn;
            SaveSetting("karaokeWave", KaraokeWaveToggle.IsOn);
            RefreshDependentBindings();
        }

        private void KaraokeWaveWidthSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsKaraokeWaveWidth = e.NewValue;
            SaveSetting("karaokeWaveWidth", e.NewValue);
        }

        private void KaraokeWaveBoostSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsKaraokeWaveBoost = e.NewValue;
            SaveSetting("karaokeWaveBoost", e.NewValue);
        }

        // ---- Обработчики: Тень текста (расширенная) ----

        private void ShadowEffectToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.IsLyricsShadowEffectEnabled = ShadowEffectToggle.IsOn;
            SaveSetting("shadowEffect", ShadowEffectToggle.IsOn);
            RefreshDependentBindings();
        }

        private void ShadowBlurSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsShadowBlur = e.NewValue;
            SaveSetting("shadowBlur", e.NewValue);
        }

        private void ShadowOffsetXSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsShadowOffsetX = e.NewValue;
            SaveSetting("shadowOffsetX", e.NewValue);
        }

        private void ShadowOffsetYSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.LyricsShadowOffsetY = e.NewValue;
            SaveSetting("shadowOffsetY", e.NewValue);
        }

        private async void ShadowColorButton_Click(object sender, RoutedEventArgs e)
        {
            var picked = await PickColorAsync(LyricsView.LyricsShadowColor);
            if (picked is not { } color)
                return;

            LyricsView.LyricsShadowColor = color;
            SetSwatch(ShadowColorSwatch, color);
            SaveSetting("shadowColor", ColorToSetting(color));
        }

        // ---- Обработчики: Оптимизация ----

        private void MotionBlurToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.IsMotionBlurEnabled = MotionBlurToggle.IsOn;
            SaveSetting("motionBlur", MotionBlurToggle.IsOn);
            RefreshDependentBindings();
        }

        private void MotionBlurAmountSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.MotionBlurAmount = e.NewValue;
            SaveSetting("motionBlurAmount", e.NewValue);
        }

        private void ThreeDSupersamplingToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.Is3DSupersamplingEnabled = ThreeDSupersamplingToggle.IsOn;
            SaveSetting("threeDSupersampling", ThreeDSupersamplingToggle.IsOn);
            RefreshDependentBindings();
        }

        private void ThreeDSupersamplingScaleSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.Lyrics3DSupersamplingScale = (int)e.NewValue;
            SaveSetting("threeDSupersamplingScale", e.NewValue);
        }

        private void MouseHitCacheToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_settingsInitialized)
                return;

            LyricsView.IsMouseHitCacheEnabled = MouseHitCacheToggle.IsOn;
            SaveSetting("mouseHitCache", MouseHitCacheToggle.IsOn);
        }

        private void ResetSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            foreach (var key in SettingsKeys)
                DB.SettingsTable.RemoveSetting(SettingsPrefix + key);

            _appliedSettingsSnapshot = null;   // чтобы сравнение не пропустило применение
            ApplySavedSettings(force: true);   // теперь применит дефолты через LoadSettingsToControls
        }

        // ---- Диагностика ----

        private const string DebugLoggingSettingKey = "lyricsDebugLogging";

        /// <summary>
        /// Включает/выключает отладочные логи контрола и сохраняет выбор между запусками.
        /// </summary>
        private void DebugLoggingToggle_Toggled(object sender, RoutedEventArgs e)
        {
            var isOn = DebugLoggingToggle.IsOn;

            LyricsView.IsDebugLoggingEnabled = isOn;

            if (!_isApplyingSettings)
                DB.SettingsTable.SetSetting(DebugLoggingSettingKey, isOn.ToString());

            Debug.WriteLine($"[LyricsPage] Отладочные логи {(isOn ? "включены" : "выключены")}");
        }

        /// <summary>
        /// Снимает снимок состояния <see cref="BetterLyric"/> и копирует его в буфер обмена.
        /// </summary>
        private void DumpStateButton_Click(object sender, RoutedEventArgs e)
        {
            string dump;

            try
            {
                dump = LyricsView.DumpState();
            }
            catch (Exception ex)
            {
                dump = $"Ошибка получения состояния: {ex.GetType().Name}: {ex.Message}";
            }

            var package = new DataPackage();
            package.SetText(dump);
            Clipboard.SetContent(package);

            Debug.WriteLine($"[LyricsPage] DumpState скопирован в буфер обмена ({dump.Length} символов)");
        }

        /// <summary>
        /// Восстанавливает сохранённое значение переключателя отладочных логов.
        /// </summary>
        private void RestoreDebugLoggingSetting()
        {
            var saved = DB.SettingsTable.GetSetting(DebugLoggingSettingKey, null);
            var isOn = saved != null && bool.TryParse(saved.settingValue, out var parsed) && parsed;

            DebugLoggingToggle.IsOn = isOn;
            LyricsView.IsDebugLoggingEnabled = isOn;
        }

        private static readonly string[] SettingsKeys =
        {
            "alignment", "orientation", "autowrap", "topOffset", "overallSpacing", "innerSpacing",
            "textColor", "strokeColor", "glowColor", "autoColorFromCover", "fontFamily",
            "fontWeight", "fontSize", "translatedFontSize", "dynamicFontSize", "strokeWidth", "rtl",
            "playedOpacity", "unplayedOpacity", "translatedOpacity",
            "wordByWord", "blur", "fadeOut", "outOfSight",
            "float", "floatAutoAmount", "floatAmount", "floatDuration",
            "glow", "glowScope", "glowLongSyllable", "glowAutoAmount", "glowAmount",
            "scale", "scaleLongSyllable", "scaleAutoAmount", "scaleAmount",
            "easingType", "easingMode", "scrollDuration", "syncThreshold",
            "fan", "fanAngle", "threeD", "threeDX", "threeDY", "threeDZ", "threeDDepth", "threeDAutoFit",
            "breathing", "breathingIntensity", "shadow", "positionOffset", "scrollViewer",
            "distortionMode", "waveAmplitude", "waveLength", "waveSpeed", "curveAmount", "curveRadius", "mirror",
            "trail", "trailLength", "trailOffset", "trailOpacity",
            "karaokeWave", "karaokeWaveWidth", "karaokeWaveBoost",
            "shadowEffect", "shadowBlur", "shadowOffsetX", "shadowOffsetY", "shadowColor",
            "motionBlur", "motionBlurAmount", "threeDSupersampling", "threeDSupersamplingScale", "mouseHitCache"
        };

        #endregion

        #region UI events

        private void SetProperty<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value))
                return;

            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private void GeniusToggle_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (GeniusToggle.SelectedIndex < 0)
                return;

            DB.SettingsTable.SetSetting("lyricsSource", GeniusToggle.SelectedIndex.ToString());
            _ = LoadLyricsAsync();
        }

        #region ИИ-распознавание: настройки моделей

        /// <summary>Идёт ли сейчас скачивание модели.</summary>
        private bool _isWhisperDownloading;

        /// <summary>Заполняет список моделей и обновляет статус (вызывается из конструктора).</summary>
        private void InitWhisperModelUi()
        {
            if (WhisperModelCombo == null)
                return;

            WhisperModelCombo.Items.Clear();

            foreach (var model in WhisperModelCatalog.Models)
                WhisperModelCombo.Items.Add(model.DisplayName);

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

            _isApplyingWhisperModel = true;
            WhisperModelCombo.SelectedIndex = selectedIndex;
            _isApplyingWhisperModel = false;

            UpdateWhisperModelUi();
        }

        private bool _isApplyingWhisperModel;

        /// <summary>Выбранная в комбобоксе модель.</summary>
        private WhisperModelInfo GetSelectedWhisperModel()
        {
            var index = WhisperModelCombo?.SelectedIndex ?? -1;
            if (index < 0 || index >= WhisperModelCatalog.Models.Count)
                return null;

            return WhisperModelCatalog.Models[index];
        }

        /// <summary>Обновляет описание, статус и доступность кнопок.</summary>
        private void UpdateWhisperModelUi()
        {
            var model = GetSelectedWhisperModel();
            if (model == null)
                return;

            if (WhisperModelDescription != null)
                WhisperModelDescription.Text = model.Description;

            var installed = WhisperModelManager.IsInstalled(model.Id);

            if (WhisperModelStatus != null && !_isWhisperDownloading)
            {
                if (installed)
                {
                    var sizeMb = WhisperModelManager.GetInstalledSize(model.Id) / 1024.0 / 1024.0;
                    WhisperModelStatus.Text = $"Модель скачана ({sizeMb:0} МБ).";
                }
                else
                {
                    WhisperModelStatus.Text = $"Модель не скачана — потребуется {model.SizeMegabytes:0} МБ.";
                }
            }

            if (WhisperDownloadButton != null)
            {
                WhisperDownloadButton.IsEnabled = !_isWhisperDownloading;
                WhisperDownloadButton.Content = installed ? "Скачать заново" : "Скачать модель";
            }

            if (WhisperDeleteButton != null)
                WhisperDeleteButton.IsEnabled = installed && !_isWhisperDownloading;
        }

        private void WhisperModelCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isApplyingWhisperModel)
                return;

            var model = GetSelectedWhisperModel();
            if (model == null)
                return;

            WhisperModelManager.SelectedModelId = model.Id;
            UpdateWhisperModelUi();
        }

        private async void WhisperDownloadButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isWhisperDownloading)
                return;

            var model = GetSelectedWhisperModel();
            if (model == null)
                return;

            _isWhisperDownloading = true;

            // Скачивание показывается в общей панели задач приложения
            // (прогресс, отмена, уведомление о завершении).
            var task = new VK_UI3.Views.Tasks.WhisperModelDownloadTask(model);
            _whisperDownloadTask = task;

            task.ProgressChanged += OnWhisperDownloadProgressChanged;
            task.StatusChanged += OnWhisperDownloadStatusChanged;

            if (WhisperDownloadProgress != null)
            {
                WhisperDownloadProgress.Value = 0;
                WhisperDownloadProgress.Visibility = Visibility.Visible;
            }

            if (WhisperModelStatus != null)
                WhisperModelStatus.Text = "Скачивание…";

            UpdateWhisperModelUi();

            try
            {
                await task.Completion;

                if (WhisperModelStatus != null)
                    WhisperModelStatus.Text = "Модель скачана.";

                // Если выбран источник «ИИ» — сразу перезагружаем текст.
                if (GeniusToggle?.SelectedIndex == AiRecognitionSourceIndex)
                    _ = LoadLyricsAsync();
            }
            catch (OperationCanceledException)
            {
                if (WhisperModelStatus != null)
                    WhisperModelStatus.Text = "Скачивание отменено.";
            }
            catch (Exception ex)
            {
                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Data,
                    $"Скачивание модели Whisper: ошибка — {ex.GetType().Name}: {ex.Message}");

                if (WhisperModelStatus != null)
                    WhisperModelStatus.Text = "Ошибка скачивания: " + ex.Message;
            }
            finally
            {
                _isWhisperDownloading = false;

                if (_whisperDownloadTask != null)
                {
                    _whisperDownloadTask.ProgressChanged -= OnWhisperDownloadProgressChanged;
                    _whisperDownloadTask.StatusChanged -= OnWhisperDownloadStatusChanged;
                    _whisperDownloadTask = null;
                }

                if (WhisperDownloadProgress != null)
                    WhisperDownloadProgress.Visibility = Visibility.Collapsed;

                UpdateWhisperModelUi();
            }
        }

        /// <summary>Текущая задача скачивания модели (для отписки от событий).</summary>
        private VK_UI3.Views.Tasks.WhisperModelDownloadTask _whisperDownloadTask;

        private void OnWhisperDownloadProgressChanged(object sender, VK_UI3.Views.Tasks.ProgressEventArgs e)
        {
            if (sender is not VK_UI3.Views.Tasks.WhisperModelDownloadTask task)
                return;

            var model = task.Model;
            var receivedMb = model.SizeMegabytes * (e.Processed / 100.0);

            if (WhisperDownloadProgress != null)
                WhisperDownloadProgress.Value = e.Processed;

            if (WhisperModelStatus != null)
                WhisperModelStatus.Text = $"Скачивание… {receivedMb:0} / {model.SizeMegabytes:0} МБ ({e.Processed}%)";
        }

        private void OnWhisperDownloadStatusChanged(object sender, VK_UI3.Views.Tasks.StatusChangedEventArgs e)
        {
            if (WhisperModelStatus == null)
                return;

            if (e.Status == VK_UI3.Views.Tasks.Statuses.Error)
                WhisperModelStatus.Text = "Ошибка скачивания модели.";
            else if (e.Status == VK_UI3.Views.Tasks.Statuses.Cancelled)
                WhisperModelStatus.Text = "Скачивание отменено.";
        }

        private void WhisperDeleteButton_Click(object sender, RoutedEventArgs e)
        {
            var model = GetSelectedWhisperModel();
            if (model == null)
                return;

            WhisperModelManager.Delete(model.Id);
            UpdateWhisperModelUi();
        }

        private void WhisperClearCacheButton_Click(object sender, RoutedEventArgs e)
        {
            LyricsRecognitionCache.Clear();

            if (WhisperModelStatus != null)
                WhisperModelStatus.Text = "Кэш распознанного текста очищен.";
        }

        #endregion

        /// <summary>
        /// Клик по строке — перемотка на начало строки.
        /// Примагничивание текста к выбранной строке выполняет сам контрол.
        /// <para>
        /// Перемотка выполняется ДО снапа: контрол синхронизирует свою локальную позицию
        /// с началом строки, и плеер должен двигаться к той же точке. Иначе следующий тик
        /// таймера вернёт старую позицию плеера и текст прыгнет к прежней строке.
        /// </para>
        /// </summary>
        private void LyricsView_LineClicked(object sender, int lineIndex)
        {
            if (_lyricsData == null || lineIndex < 0 || lineIndex >= _lyricsData.LyricsLines.Count)
                return;

            // Текст без таймингов: строки не привязаны к времени — перематывать некуда.
            if (_lyricsData.IsUntimed)
                return;

            var line = _lyricsData.LyricsLines[lineIndex];
            var mediaPlayer = VK_UI3.Services.MediaPlayerService.MediaPlayer;
            if (mediaPlayer == null)
                return;

            var target = TimeSpan.FromMilliseconds(line.StartMs);

            BetterLyricDebugLog.WriteAlways(
                BetterLyricLogCategory.Scroll,
                $"LineClicked: строка {lineIndex} ('{line.PrimaryText}'), перемотка на {target.TotalMilliseconds:0} мс");

            try
            {
                mediaPlayer.Position = target;
            }
            catch (Exception ex)
            {
                BetterLyricDebugLog.WriteAlways(
                    BetterLyricLogCategory.Scroll,
                    $"LineClicked: перемотка не удалась — {ex.GetType().Name}: {ex.Message}");
            }

            // Контрол не должен ждать подтверждения от плеера: синхронизация
            // позиции уже выполнена внутри SnapToLine.
            LyricsView.CurrentPosition = target;
        }

        private void Button_Click(object sender, RoutedEventArgs e)
        {
            MainView.mainView.ToggleLyricsPanel();
        }

        private void CopyClipboard_Click(object sender, RoutedEventArgs e)
        {
            var textToClip = new StringBuilder();

            if (_plainTexts.Count > 0)
            {
                foreach (var textLine in _plainTexts)
                    textToClip.AppendLine(textLine);
            }
            else
            {
                foreach (var item in Texts)
                {
                    if (item is string textString)
                        textToClip.AppendLine(textString);
                    else if (item is LyricsTimestamp timeText)
                        textToClip.AppendLine(timeText.Line);
                }
            }

            var package = new DataPackage();
            package.SetText(textToClip.ToString());
            Clipboard.SetContent(package);
        }

        #endregion

    }
}
