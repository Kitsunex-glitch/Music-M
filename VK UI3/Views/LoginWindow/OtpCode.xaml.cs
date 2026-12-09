using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Threading.Tasks;
using VK_UI3.DB;
using VK_UI3.VKs;
using VkNet.AudioBypassService.Models.Auth;
using Page = Microsoft.UI.Xaml.Controls.Page;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace VK_UI3.Views.LoginWindow
{
    /// <summary>
    /// An empty page that can be used on its own or navigated to within a Frame.
    /// </summary>
    public partial class OtpCode : Page, NavigateArgsSender
    {
        internal VKAuth vk;

        public int CodeLength { get; set; }
        public string? Info { get; set; }
        public LoginWay loginWay { get; set; } = LoginWay.None;
        public bool HasAnotherVerificationMethods { get; set; }

        /// <summary>
        /// true — страница используется для ввода кода QR-входа (веб-поток VK ID).
        /// В этом режиме код передаётся в <see cref="VKAuth.SubmitQrCode"/>,
        /// а не в обычный 2FA-флоу.
        /// </summary>
        public bool IsQrMode { get; set; }







        public OtpCode()
        {
            this.InitializeComponent();
            this.Loaded += OtpCode_Loaded;
        }

        private void OtpCode_Loaded(object sender, RoutedEventArgs e)
        {
            passpey.Focus(FocusState.Pointer);
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);

            // Параметр передается как объект, поэтому его нужно привести к нужному типу
            var viewModel = e.Parameter as OtpCode;

            if (viewModel != null)
            {


                CodeLength = (int)viewModel.CodeLength;
                Info = viewModel.Info;
                loginWay = viewModel.loginWay;
                IsQrMode = viewModel.IsQrMode;

                // vk нужно установить ДО возможного раннего return в QR-режиме,
                // иначе sumbit() упадёт с NullReferenceException.
                this.vk = viewModel.vk;

                // В режиме QR-входа показываем свою инструкцию и скрываем обычные
                // варианты (список способов подтверждения относится к 2FA-флоу).
                if (IsQrMode)
                {
                    passpey.Text = string.IsNullOrEmpty(Info)
                        ? "Введите код, показанный на телефоне после сканирования QR."
                        : Info;
                    goAnotherBTN.Visibility = Visibility.Collapsed;
                    return;
                }

                var txt = "Вам был отправлен код авторизации.";

                if (loginWay == LoginWay.Codegen)
                    txt = "Ваш код был сгенерирован приложением для генерации";

                if (loginWay == LoginWay.CallReset)
                    txt = "Вам сейчас позвонят, введите последние 6 цифр номера, с которого Вам позвонили";

                if (loginWay == LoginWay.Email)
                    txt = "Ваш код авторизации был отправлен на ваш Mail";
                if (this.Info != "" && this.Info != null) txt += $" ({Info})";

                if (loginWay == LoginWay.Sms)
                {
                    txt = "Ваш код авторизации был отправлен в смс сообщении";
                    if (this.Info != "" && this.Info != null) txt += " на номер " + Info;
                }
                if (loginWay == LoginWay.Push)
                    txt = "Ваш код авторизации был отправлен в приложение ВК на Вашем мобильном устройстве.";

                if (loginWay == LoginWay.ReserveCode)
                    txt = "Используйте резервный код из сохранённого Вами списка.";



                passpey.Text = txt;

                HasAnotherVerificationMethods = viewModel.HasAnotherVerificationMethods;

                if (!HasAnotherVerificationMethods) goAnotherBTN.Visibility = Visibility.Collapsed;
            }


        }

        private async void BackButton(object sender, RoutedEventArgs e)
        {
            // _ = await InputTextDialogAsync("hello!", this.XamlRoot);
            AccountsDB.activeAccount = new AccountsDB.Accounts();
            this.Frame.Navigate(typeof(Login));
        }
        private void SubmitButton_Click(object sender, RoutedEventArgs e)
        {
            sumbit();
        }

        private void sumbit()
        {
            // Режим QR-входа: передаём код в ожидающий поллинг VKAuth,
            // который сам вызовет auth.validateAuthCode и завершит вход.
            if (IsQrMode)
            {
                var code = CodeBox.Text ?? string.Empty;

                if (string.IsNullOrWhiteSpace(code))
                    return;

                // Как и в обычной авторизации: после отправки кода показываем
                // страницу ожидания (waitPage) со спиннером, пока VK проверяет код.
                // VKAuth сам вернёт пользователя на OtpCode с ошибкой, если код неверный.
                Frame.Navigate(typeof(waitPage), null, new DrillInNavigationTransitionInfo());

                vk.SubmitQrCode(code);
                return;
            }

            // Код проверяется в фоне: ошибка вернётся сюда через SendArgs,
            // а не потеряется в необработанном исключении.
            _ = vk.Vk2FaCompleteAsync(CodeBox.Text);

        }

        private void ShowAnotherVerificationMethodsButton_Click(object sender, RoutedEventArgs e)
        {
            // Перед повторным запросом прячем прошлую ошибку.
            HideError();
            vk.ShowAnotherVerificationMethodsAsync();
        }

        private void passpey_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {

                sumbit();
            }

        }

        public void SendArgs(ArgSender argSender)
        {
            // Раньше метод был пустым: ошибка входа на этой странице никак не показывалась.
            if (argSender == null || string.IsNullOrEmpty(argSender.ErrorText))
                return;

            System.Diagnostics.Debug.WriteLine($"[OtpCode] Ошибка: {argSender.ErrorText}");

            ShowError(argSender.ErrorText);
        }

        /// <summary>
        /// Публичный показ ошибки на странице ввода кода. Используется, когда
        /// запрос списка способов подтверждения (кнопка «Другие варианты входа»)
        /// вернул ошибку — сообщение остаётся здесь же, без ухода на логин.
        /// <para>
        /// Показываем текст прямо в элементе страницы, а не через ContentDialog:
        /// при навигации XamlRoot у страницы может быть ещё не установлен, и
        /// диалог падает с "This element does not have a XamlRoot".
        /// </para>
        /// </summary>
        public void ShowError(string message)
        {
            if (string.IsNullOrEmpty(message))
                return;

            try
            {
                if (errorTextBlock != null)
                {
                    errorTextBlock.Text = message;
                    errorTextBlock.Visibility = Visibility.Visible;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[OtpCode] Не удалось показать ошибку: {ex.Message}");
            }
        }

        /// <summary>
        /// Скрывает сообщение об ошибке. Публичный, чтобы VKAuth мог очистить
        /// прошлую ошибку при повторном показе страницы ввода кода (QR-режим).
        /// </summary>
        public void HideError()
        {
            try
            {
                if (errorTextBlock != null)
                {
                    errorTextBlock.Text = string.Empty;
                    errorTextBlock.Visibility = Visibility.Collapsed;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[OtpCode] Не удалось скрыть ошибку: {ex.Message}");
            }
        }
    }
}
