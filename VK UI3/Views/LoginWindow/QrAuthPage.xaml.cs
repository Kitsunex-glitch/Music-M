using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using QRCoder;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using VK_UI3.DB;
using VK_UI3.VKs;
using VkNet.AudioBypassService.Models.Auth;
using Page = Microsoft.UI.Xaml.Controls.Page;

namespace VK_UI3.Views.LoginWindow
{
    /// <summary>
    /// Страница входа по QR-коду.
    /// <para>
    /// Поток (по декомпилированному официальному приложению VK):
    /// <c>auth.getAuthCode</c> → ссылка <c>auth_url</c> → QR → поллинг
    /// <c>auth.checkAuthCode</c> → при статусе Ok вход завершается
    /// (<see cref="VKAuth.WaitQrConfirmAsync"/> вызывает <c>LoggedInAsync</c>,
    /// который получает exchange-токен для доступа к музыке).
    /// </para>
    /// </summary>
    public sealed partial class QrAuthPage : Page
    {
        private VKAuth? vk;

        private CancellationTokenSource? _pollCts;

        // Последний выданный auth_hash (для поллинга статуса через auth.checkAuthCode).
        private string? _authHash;

        // auth_id (uuid) из getAuthCode — нужен для финального connect_code_auth.
        private string? _authId;

        public QrAuthPage()
        {
            this.InitializeComponent();
            this.Loaded += QrAuthPage_Loaded;
            this.Unloaded += QrAuthPage_Unloaded;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);

            if (e.Parameter is VKAuth auth)
                vk = auth;
        }

        private async void QrAuthPage_Loaded(object sender, RoutedEventArgs e)
        {
            await LoadQrAsync(forceRegenerate: false);
        }

        private void QrAuthPage_Unloaded(object sender, RoutedEventArgs e)
        {
            // НЕ отменяем поллинг здесь: при status=5 поллинг сам навигирует на
            // OtpCode (ввод кода), и страница QR выгружается. Отмена сломала бы
            // ожидание подтверждения. Поллинг завершится сам по таймауту/успеху,
            // либо будет отменён явно кнопкой «Отмена».
        }

        /// <summary>
        /// Запрашивает новый auth-код, рисует QR и запускает поллинг подтверждения.
        /// </summary>
        private async Task LoadQrAsync(bool forceRegenerate)
        {
            if (vk is null)
            {
                ShowError("Не удалось инициализировать вход. Попробуйте снова.");
                return;
            }

            try
            {
                _pollCts?.Cancel();
                _pollCts = new CancellationTokenSource();

                QrProgress.IsActive = true;
                RefreshBTN.IsEnabled = false;
                HideError();
                StatusText.Text = "Получение QR-кода…";

                var authCode = await vk.StartQrLoginAsync(forceRegenerate);

                if (authCode is null || string.IsNullOrEmpty(authCode.AuthUrl))
                {
                    ShowError("VK не вернул ссылку для QR-кода. Попробуйте ещё раз.");
                    QrProgress.IsActive = false;
                    RefreshBTN.IsEnabled = true;
                    return;
                }

                // Для поллинга нужен именно auth_hash (веб-поток auth.checkAuthCode),
                // а не auth_code (он используется авторизованным методом getAuthCodeStatus).
                _authHash = authCode.AuthHash;
                // auth_id (uuid) нужен для финального обмена connect_code_auth.
                _authId = authCode.AuthId;

                // QR строится из auth_url (как в оригинале; при отсутствии — из qr_code_url).
                var qrContent = !string.IsNullOrEmpty(authCode.AuthUrl) ? authCode.AuthUrl : authCode.QrCodeUrl;

                if (string.IsNullOrEmpty(qrContent))
                {
                    ShowError("VK не вернул ссылку для QR-кода. Попробуйте ещё раз.");
                    QrProgress.IsActive = false;
                    RefreshBTN.IsEnabled = true;
                    return;
                }

                QrImage.Source = BuildQrBitmap(qrContent);

                StatusText.Text = "Отсканируйте QR телефоном и введите код с телефона ниже.";
                RefreshBTN.IsEnabled = true;

                if (string.IsNullOrEmpty(_authHash))
                {
                    ShowError("VK не вернул auth_hash для QR-входа. Попробуйте ещё раз.");
                    QrProgress.IsActive = false;
                    RefreshBTN.IsEnabled = true;
                    return;
                }

                // Ввод кода теперь выполняется на отдельной странице OtpCode,
                // куда поллинг перейдёт сам при статусе Scanned (5).

                // Поллинг подтверждения в фоне. Таймаут — 5 минут.
                var confirmed = await vk.WaitQrConfirmAsync(
                    _authHash,
                    _authId,
                    TimeSpan.FromMinutes(5),
                    _pollCts.Token);

                if (confirmed)
                {
                    // Вход выполнен: VKAuth.WaitQrConfirmAsync уже вызвал LoggedInAsync
                    // (навигация в MainView выполнена там же).
                    return;
                }

                // Не подтверждено (таймаут/отмена/истёк) — показываем статус.
                QrProgress.IsActive = false;
                StatusText.Text = "QR-код не подтверждён. Нажмите «Обновить QR-код», чтобы попробовать снова.";
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[QrAuthPage] Ошибка QR-входа: {ex.GetType().Name}: {ex.Message}");
                QrProgress.IsActive = false;
                RefreshBTN.IsEnabled = true;
                ShowError($"Не удалось выполнить вход по QR: {ex.Message}");
            }
        }

        /// <summary>
        /// Строит PNG QR-код из строки и возвращает <see cref="BitmapImage"/>.
        /// <para>
        /// Для максимальной распознаваемости телефоном:
        /// — уровень коррекции ошибок <see cref="QRCodeGenerator.ECCLevel.H"/> (выдерживает
        ///   до 30% повреждений/бликов);
        /// — крупный размер модуля (пиксель);
        /// — «тихая зона» (quiet zone) по краям, обязательная для считывания.
        /// </para>
        /// </summary>
        private static BitmapImage BuildQrBitmap(string content)
        {
            using var generator = new QRCodeGenerator();
            using var qrData = generator.CreateQrCode(content, QRCodeGenerator.ECCLevel.H);

            var pngQr = new PngByteQRCode(qrData);

            // GetGraphic(pixelsPerModule, darkColorRGB, lightColorRGB, drawQuietZones).
            // Тёмный модуль — чистый чёрный, светлый — чисто белый: максимальный контраст.
            var bytes = pngQr.GetGraphic(
                pixelsPerModule: 16,
                drawQuietZones: true);

            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.SetSource(stream.AsRandomAccessStream());
            return image;
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            _ = LoadQrAsync(forceRegenerate: true);
        }

        private void BackButton(object sender, RoutedEventArgs e)
        {
            _pollCts?.Cancel();
            this.Frame.Navigate(typeof(Login));
        }

        private void ShowError(string message)
        {
            errorTextBlock.Text = message;
            errorTextBlock.Visibility = Visibility.Visible;
        }

        private void HideError()
        {
            errorTextBlock.Visibility = Visibility.Collapsed;
        }
    }
}
