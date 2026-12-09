using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using StatDefaultGateLib.Models;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using VK_UI3.DB;
using VK_UI3.Helpers;
using VK_UI3.Views;
using VK_UI3.Views.LoginWindow;
using VkNet.Abstractions;
using VkNet.AudioBypassService.Abstractions.Categories;
using VkNet.AudioBypassService.Models.Auth;
using VkNet.AudioBypassService.Models.Ecosystem;
using VkNet.Enums.Filters;
using Windows.ApplicationModel;
using Windows.Storage.Streams;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Networking.WindowsWebServices;
using IAuthCategory = VkNet.AudioBypassService.Abstractions.Categories.IAuthCategory;

namespace VK_UI3.VKs
{
    internal class VKAuth :VK
    {
        Login login;
        public readonly IAuthCategory _authCategory = App._host.Services.GetRequiredService<IAuthCategory>();
        protected readonly IEcosystemCategory _ecosystemCategory = App._host.Services.GetRequiredService<IEcosystemCategory>();
        protected TaskCompletionSource<string>? _codeTask;
        protected readonly IVkApiAuthAsync _vkApiAuth = App._host.Services.GetRequiredService<IVkApiAuthAsync>();
        protected readonly VkNet.Extensions.DependencyInjection.IVkTokenStore _tokenStore =
            App._host.Services.GetRequiredService<VkNet.Extensions.DependencyInjection.IVkTokenStore>();

        /// <summary>
        /// Ожидание кода, который пользователь вводит на странице <c>OtpCode</c>
        /// в режиме QR-входа. <see cref="WaitQrConfirmAsync"/> ждёт этот код, а
        /// <see cref="SubmitQrCode"/> его устанавливает.
        /// </summary>
        private TaskCompletionSource<string>? _qrCodeTask;

        /// <summary>
        /// user_id, полученный из <c>auth.checkAuthCode</c> при QR-входе.
        /// Нужен, чтобы запросить профиль через <c>users.get(user_ids=...)</c>:
        /// для токена VK ID (<c>vk1.a...</c>) запрос <c>users.get</c> без id
        /// возвращает пустой список, из-за чего профиль не заполняется.
        /// </summary>
        private long? _pendingUserId;

        public VKAuth(Login login) : base ()
        {
            this.login = login;

        }


        private LoginWay UnwrapTwoFactorWay(LoginWay way)
        {
            if (way == LoginWay.TwoFactorCallReset)
                return LoginWay.CallReset;
            if (way == LoginWay.TwoFactorSms)
                return LoginWay.Sms;
            if (way == LoginWay.TwoFactorPush)
                return LoginWay.Push;
            if (way == LoginWay.TwoFactorEmail)
                return LoginWay.Email;
            return way;
        }

        /*
        public async Task<AuthCodeResponse> LoadQrCode(DispatcherQueue dispatcherQueue, bool forceRegenerate = false)
        {
            var result = await _authCategory.GetAuthCodeAsync("Music M Player", forceRegenerate);
            QRCodeGenerator generator = new QRCodeGenerator();
            QRCodeData qrCodeData = generator.CreateQrCode(new PayloadGenerator.Url(result.AuthUrl), QRCodeGenerator.ECCLevel.Q);
            QRCode qrCode = new QRCode(qrCodeData);

            using (Bitmap qrCodeImage = qrCode.GetGraphic(20))
            {
                using (MemoryStream memory = new MemoryStream())
                {
                    qrCodeImage.Save(memory, ImageFormat.Png);
                    memory.Position = 0;

                    // Преобразование MemoryStream в IRandomAccessStream
                    InMemoryRandomAccessStream randomAccessStream = new InMemoryRandomAccessStream();
                    using (DataWriter writer = new DataWriter(randomAccessStream.GetOutputStreamAt(0)))
                    {
                        writer.WriteBytes(memory.ToArray());
                        _ = await writer.StoreAsync();
                    }

                    var tcs = new TaskCompletionSource<object>();

                    _ = dispatcherQueue.TryEnqueue(async () =>
                    {
                        BitmapImage bitmapImage = new BitmapImage();
                        await bitmapImage.SetSourceAsync(randomAccessStream);

                        result.image = bitmapImage;
                        tcs.SetResult(null);
                    });

                    _ = await tcs.Task;
                    return result;
                }
            }
        }
        */

        private EcosystemProfile Profile;
        string Sid;
        string llogin;

        bool Vk2FaCanUsePassword;
        bool HasAnotherVerificationMethods;

        bool hasOnePass = true;

        private AndroidGrantType _grantType = AndroidGrantType.Password;

        /// <summary>
        /// Возвращает пользователя на страницу входа с текстом ошибки.
        /// <para>
        /// Раньше ошибка обрабатывалась двумя путями одновременно (GoBack + throw),
        /// из-за чего в UI ничего не приходило, а пользователь оставался на странице
        /// ожидания. Теперь исход всегда один — сообщение об ошибке.
        /// </para>
        /// </summary>
        private void FailToLogin(string? message)
        {
            try
            {
                if (login?.Frame is ExtendFrame frame)
                {
                    frame.GoBack(new ArgSender { ErrorText = message ?? "Не удалось выполнить вход" });
                    return;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[VKAuth] Не удалось вернуться на страницу входа: {ex.Message}");
            }

            try
            {
                login?.Frame?.Navigate(typeof(Login));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[VKAuth] Не удалось открыть страницу входа: {ex.Message}");
            }
        }

        public async Task LoginAsync(string? arg)
        {
            try
            {
                if (string.IsNullOrEmpty(arg))
                {
                    FailToLogin("Введите логин");
                    return;
                }


                if (AccountsDB.activeAccount.Token == null)
                {
                    await _vkApi.AuthorizeAsync(new AndroidApiAuthParams());
                }



                var (_, isPhone, authFlow, flowNames, sid, nextStep) = await _authCategory.ValidateAccountAsync(arg, passkeySupported: true, loginWays:
                new[]
                {
                    LoginWay.Push, LoginWay.Sms, LoginWay.CallReset, LoginWay.ReserveCode,
                    LoginWay.Codegen, LoginWay.Email, LoginWay.Passkey
                });

                HasAnotherVerificationMethods = nextStep?.HasAnotherVerificationMethods ?? false;

                _ = PInvoke.WebAuthNIsUserVerifyingPlatformAuthenticatorAvailable(out var authenticatorAvailable);
                uint? authenticatorVersion = authenticatorAvailable ? PInvoke.WebAuthNGetApiVersionNumber() : null;


                if (authenticatorVersion <= 4)
                    hasOnePass = false;

                if (authenticatorVersion >= 4 && flowNames.All(b => b != AuthType.Password && b != AuthType.Otp))
                {
                    _ = login.DialogMessageShow(""
                                                    + @"Вероятно на Вашем аккаунте установлен вход в аккаунт через OnePass, как единственно возможный вариант авторизации. 
                                                    К сожалению, ваша система вне поддерживает вход в аккаунт через OnePass. 
                                                    Отключите OnePass, как единственный вариант входа или обновите систему.
                                                ");
                    return;
                }

                Sid = sid;
                llogin = arg;
                Vk2FaCanUsePassword = flowNames.Any(b => b == AuthType.Password);



                if (nextStep is null || nextStep.VerificationMethod == LoginWay.Password)
                {
                    // Явно выставляем password-флоу: _grantType — поле класса, и если
                    // ранее в сессии был установлен PhoneConfirmationSid/WithoutPassword,
                    // то без сброса запрос пароля ушёл бы не тем флоу.
                    _grantType = AndroidGrantType.Password;

                    Profile = new EcosystemProfile("Незнакомец", string.Empty, llogin, false, false, "https://vk.ru/images/camera_200.png");

                    Password passview = new Password();



                    passview.vk = this;
                    passview.FirstName = Profile.FirstName ?? "Незнакомец";
                    passview.Photo200 = Profile?.Photo200 ?? null;
                    passview.Phone = llogin ?? null;


                    _ = login.Frame.Navigate(typeof(Password), passview, new DrillInNavigationTransitionInfo());
                    return;
                }


                ObservableRangeCollection<EcosystemVerificationMethod> VerificationMethods = new();
                var response = await _ecosystemCategory.GetVerificationMethodsAsync(Sid);
                VerificationMethods.ReplaceRange(response.Methods.Where(b => !string.IsNullOrEmpty(b.Name?.ToString())).OrderBy(b => b.Priority));



                if (flowNames.Any(b => b == AuthType.Passkey))
                {
                    if (flowNames.Count > 1 && nextStep?.HasAnotherVerificationMethods is null or true)
                    {



                        VerificationMethods.ReplaceRange(response.Methods.Where(b => !string.IsNullOrEmpty(b.Name?.ToString())).OrderBy(b => b.Priority));
                        if (!hasOnePass)
                        {
                            _ = VerificationMethods.Remove(VerificationMethods.FirstOrDefault(x => x.Name == LoginWay.Passkey));
                        }
                        ChooseVerMethods chooseVerMethods = new ChooseVerMethods();

                        chooseVerMethods.VerificationMethods = VerificationMethods;

                        chooseVerMethods.vk = this;

                        _ = login.Frame.Navigate(typeof(ChooseVerMethods), chooseVerMethods, new DrillInNavigationTransitionInfo());

                        return;
                    }
                    await NextStepAsync(LoginWay.Passkey);
                    return;
                }

                var verificationMethod = VerificationMethods.FirstOrDefault(ver => ver.Name.Equals(nextStep.VerificationMethod));
                if (verificationMethod != null)
                {
                    await NextStepAsync(nextStep.VerificationMethod, verificationMethod.Info);
                }
                else
                {
                    await ShowAnotherVerificationMethodsAsync(); // показать другие способы
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[VKAuth] Ошибка входа: {ex.GetType().Name}: {ex.Message}");
                FailToLogin(ex.Message);
            }
        }

        #region Вход по QR

        /// <summary>
        /// Запускает вход по QR-коду. Возвращает ответ с <c>auth_url</c> (ссылка для QR),
        /// <c>auth_hash</c> (для поллинга) и anonymous-токеном. QR-изображение и поллинг
        /// состояния выполняет вызывающая страница (<c>QrAuthPage</c>).
        /// <para>
        /// Значения app_id/client_id/version/secret внутри запроса берутся из
        /// <c>VkAuthConfig</c> (декомпилированное официальное приложение VK).
        /// </para>
        /// </summary>
        public async Task<AuthCodeResponse> StartQrLoginAsync(bool forceRegenerate = false)
        {
            return await _authCategory.GetAuthCodeAsync("Music M Player", forceRegenerate);
        }

        /// <summary>
        /// Ожидает подтверждения QR-входа на телефоне: периодически опрашивает
        /// <c>auth.checkAuthCode</c> (веб-поток, доступный неавторизованному клиенту).
        /// При статусе <see cref="Statuses.Ok"/> завершает вход (<see cref="LoggedInAsync"/>),
        /// что даёт доступ к музыке через exchange-токен.
        /// <para>
        /// <c>auth.getAuthCodeStatus</c> здесь не подходит: он требует уже авторизованного
        /// клиента (в оригинале вызывается через API супер-приложения) и возвращает
        /// "Access denied" для гостя.
        /// </para>
        /// </summary>
        /// <param name="authHash"><c>auth_hash</c> из ответа <c>auth.getAuthCode</c>.</param>
        /// <param name="authId"><c>auth_id</c> (uuid) из ответа <c>auth.getAuthCode</c> —
        /// нужен для финального обмена <c>connect_code_auth</c>.</param>
        /// <returns>true — вход выполнен; false — истёк срок/отмена.</returns>
        public async Task<bool> WaitQrConfirmAsync(string authHash, string? authId,
            TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            var startedAt = DateTime.UtcNow;

            while (DateTime.UtcNow - startedAt < timeout)
            {
                if (cancellationToken.IsCancellationRequested)
                    return false;

                try
                {
                    System.Diagnostics.Debug.WriteLine($"[VKAuth] QR poll: auth.checkAuthCode (auth_hash={authHash})…");

                    // Веб-поток: auth.checkAuthCode(auth_hash) + anonymous_token + web_auth=1.
                    var response = await _authCategory.CheckAuthCodeAsync(authHash, null);

                    // VK отдаёт user_id в ответе checkAuthCode — сохраняем его,
                    // чтобы затем получить профиль через users.get(user_ids=...).
                    if (response?.userID is { } uid && uid > 0)
                        _pendingUserId = uid;

                    if (response is not null && response.Status == Statuses.Ok)
                    {
                        // QR подтверждён на телефоне (status=2). VK вернул super_app_token —
                        // его нужно обменять на настоящий access_token через
                        // login.vk.ru/?act=connect_code_auth (как это делает веб-клиент).
                        if (string.IsNullOrEmpty(response.super_app_token))
                            return false;

                        var accessToken = await _authCategory.connect_code_auth(
                            response.super_app_token, authId ?? string.Empty);

                        if (string.IsNullOrEmpty(accessToken))
                        {
                            System.Diagnostics.Debug.WriteLine(
                                "[VKAuth] connect_code_auth не вернул access_token");
                            return false;
                        }

                        await _tokenStore.SetAsync(accessToken);

                        // Завершаем вход (профиль + exchange-токен → доступ к музыке).
                        await LoggedInAsync();
                        return true;
                    }

                    // status == 5 (Scanned): QR отсканирован, но нужно ввести код на отдельной
                    // странице OtpCode. Показываем её один раз и ждём ввод кода.
                    if (response is not null && response.Status == Statuses.Scanned && _qrCodeTask is null)
                    {
                        var code = await RequestQrCodeFromUserAsync(authHash, cancellationToken);

                        // Сбрасываем ожидание, чтобы при неверном коде можно было ввести снова.
                        _qrCodeTask = null;

                        if (string.IsNullOrEmpty(code))
                            return false;

                        // Отправляем код на проверку; при ошибке продолжаем поллинг
                        // (пользователь вернётся на OtpCode и введёт код снова).
                        var accepted = await ValidateQrCodeAsync(authHash, code);

                        if (!accepted)
                        {
                            // Код не принят. Пользователь сейчас на waitPage (мы перешли туда
                            // после отправки кода) — возвращаем его назад на OtpCode и
                            // передаём ошибку, чтобы он мог ввести код заново.
                            login?.DispatcherQueue.TryEnqueue(() =>
                            {
                                try
                                {
                                    if (login?.Frame is ExtendFrame frame && frame.CanGoBack)
                                        frame.GoBack(new ArgSender
                                        {
                                            ErrorText = "Неверный код. Введите код с телефона ещё раз."
                                        });
                                    else if (login?.Frame?.Content is OtpCode otp)
                                        otp.ShowError("Неверный код. Введите код с телефона ещё раз.");
                                }
                                catch (Exception ex)
                                {
                                    System.Diagnostics.Debug.WriteLine(
                                        $"[VKAuth] Не удалось вернуться на OtpCode: {ex.Message}");
                                }
                            });
                        }
                    }

                    if (response is not null && response.Status == Statuses.Expired)
                        return false;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"[VKAuth] Ошибка поллинга QR: {ex.GetType().Name}: {ex.Message}");
                }

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return false;
                }
            }

            return false;
        }

        /// <summary>
        /// Отправляет введённый пользователем код (с телефона) на проверку
        /// (<c>auth.validateAuthCode</c>). После успеха вызывающая страница
        /// продолжает поллинг <see cref="WaitQrConfirmAsync"/>, который при
        /// <see cref="Statuses.Ok"/> обменяет super_app_token на access_token.
        /// </summary>
        /// <returns>true — код принят; false — неверный код/ошибка.</returns>
        public async Task<bool> ValidateQrCodeAsync(string authHash, string code)
        {
            if (string.IsNullOrWhiteSpace(authHash) || string.IsNullOrWhiteSpace(code))
                return false;

            try
            {
                var response = await _authCategory.ValidateAuthCodeAsync(authHash, code.Trim());

                // status == 0 (Continue) — код принят; 1 (ConfirmOnPhone) — неверный код.
                return response is not null && response.Status == Statuses.Continue;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[VKAuth] Ошибка validateAuthCode: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Показывает страницу <see cref="OtpCode"/> (в режиме QR) и ждёт, пока
        /// пользователь введёт код, показанный на телефоне. Код возвращается
        /// через <see cref="SubmitQrCode"/>.
        /// </summary>
        private async Task<string?> RequestQrCodeFromUserAsync(string authHash, CancellationToken cancellationToken)
        {
            _qrCodeTask = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

            // Навигация на страницу ввода кода (в UI-потоке).
            login?.DispatcherQueue.TryEnqueue(() =>
            {
                // Если пользователь уже на OtpCode (например, вернулся после неверного
                // кода) — не навигируем повторно, чтобы не плодить копии страницы.
                if (login?.Frame?.Content is OtpCode existing)
                {
                    existing.vk = this;
                    existing.IsQrMode = true;
                    existing.HideError();
                    return;
                }

                var page = new OtpCode
                {
                    vk = this,
                    IsQrMode = true,
                    CodeLength = 6,
                    Info = "Введите код, показанный на телефоне после сканирования QR."
                };

                _ = login.Frame.Navigate(typeof(OtpCode), page, new DrillInNavigationTransitionInfo());
            });

            // Ждём ввод кода (или отмену).
            using var registration = cancellationToken.Register(() => _qrCodeTask.TrySetCanceled());

            try
            {
                return await _qrCodeTask.Task;
            }
            catch (TaskCanceledException)
            {
                return null;
            }
        }

        /// <summary>
        /// Вызывается со страницы <see cref="OtpCode"/> (режим QR), когда пользователь
        /// ввёл код. Пробуждает ожидающий поллинг <see cref="WaitQrConfirmAsync"/>.
        /// </summary>
        public void SubmitQrCode(string code)
        {
            _qrCodeTask?.TrySetResult(code);
        }

        #endregion

        public async Task ShowAnotherVerificationMethodsAsync()
        {
            if (Sid is null)
            {
                // Раньше здесь был просто return: страница ожидания уже показана,
                // и пользователь оставался на ней навсегда.
                System.Diagnostics.Debug.WriteLine("[VKAuth] ShowAnotherVerificationMethodsAsync: Sid отсутствует");
                FailToLogin("Не удалось получить способы подтверждения входа. Попробуйте войти снова.");
                return;
            }

            // Запоминаем, откуда пришёл запрос: если это страница ввода кода —
            // при ошибке остаёмся на ней и показываем сообщение там же.
            var otpPage = login?.Frame?.Content as OtpCode;

            _ = login.Frame.Navigate(typeof(waitPage), null, new DrillInNavigationTransitionInfo());

            try
            {
                //   var modal = StaticService.Container.GetRequiredService<LoginVerificationMethodsModalViewModel>();
                ObservableRangeCollection<EcosystemVerificationMethod> VerificationMethods = new();

                var response = await _ecosystemCategory.GetVerificationMethodsAsync(Sid);

                VerificationMethods.ReplaceRange(response.Methods.Where(b => !string.IsNullOrEmpty(b.Name?.ToString())).OrderBy(b => b.Priority));

                if (!hasOnePass)
                {
                    _ = VerificationMethods.Remove(VerificationMethods.FirstOrDefault(x => x.Name == LoginWay.Passkey));
                }

                ChooseVerMethods chooseVerMethods = new ChooseVerMethods();

                chooseVerMethods.VerificationMethods = VerificationMethods;



                chooseVerMethods.vk = this;

                _ = login.Frame.Navigate(typeof(ChooseVerMethods), chooseVerMethods, new DrillInNavigationTransitionInfo());
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[VKAuth] Ошибка получения способов подтверждения: {ex.GetType().Name}: {ex.Message}");

                // Если запрос пришёл со страницы ввода кода — возвращаемся на неё
                // и показываем ошибку прямо там («попробуйте позже»), не выкидывая
                // пользователя на логин. Иначе — прежнее поведение.
                if (otpPage is not null)
                {
                    login?.DispatcherQueue.TryEnqueue(() =>
                    {
                        if (login?.Frame?.Content is not OtpCode)
                        {
                            _ = login.Frame.Navigate(typeof(OtpCode), otpPage,
                                new DrillInNavigationTransitionInfo());
                        }

                        if (login?.Frame?.Content is OtpCode currentOtp)
                            currentOtp.ShowError(ex.Message);
                    });
                    return;
                }

                FailToLogin(ex.Message);
            }
        }

        private async Task AuthPasskeyAsync()
        {
            var hResult = PInvoke.WebAuthNGetCancellationId(out var cancellationId);

            if (hResult.Succeeded)
            {
                hResult = PInvoke.WebAuthNCancelCurrentOperation(cancellationId);
                if (!hResult.Succeeded)
                {
                    _ = login.DialogMessageShow("Не удалось отменить текущий процесс входа, Music M не смог отменить текущий процесс входа! Закройте все диалоги входа с ключем и повторите попытку.");
                    //   _snackbarService.Show();
                    return;
                }
            }

            try
            {
                var (_, passkeyData) = await _authCategory.BeginPasskeyAsync(Sid);
                if (!TryBeginPasskey(passkeyData, out var authenticatorData, out var signature, out var userHandle,
                        out var clientDataJson, out var usedCredential))
                {
                    _ = ShowAnotherVerificationMethodsAsync();
                    return;
                }
                var json = new JsonObject
                {
                    ["response"] = new JsonObject
                    {
                        ["authenticatorData"] = authenticatorData.Base64UrlEncode(),
                        ["signature"] = signature.Base64UrlEncode(),
                        ["userHandle"] = userHandle.Base64UrlEncode(),
                        ["clientDataJson"] = clientDataJson.Base64UrlEncode()
                    },
                    ["id"] = usedCredential.Base64UrlEncode(),
                    ["rawId"] = usedCredential.Base64UrlEncode(),
                    ["type"] = PInvoke.WebauthnCredentialTypePublicKey,
                    ["clientExtensionResults"] = new JsonArray()
                };

                await _vkApiAuth.AuthorizeAsync(new AndroidApiAuthParams(null, Sid, ActionRequestedAsync,
                  new[] { LoginWay.Passkey }, PasskeyData: json.ToJsonString())
                {
                    AndroidGrantType = _grantType
                });

                await LoggedInAsync();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[VKAuth] Ошибка Passkey: {ex.GetType().Name}: {ex.Message}");
                FailToLogin(ex.Message);
            }
        }

        private AuthValidatePhoneResponse? Vk2FaResponse { get; set; }
        public async Task NextStepAsync(LoginWay loginWay, string? phone = null)
        {
            _ = login.Frame.Navigate(typeof(waitPage), null, new DrillInNavigationTransitionInfo());
            Vk2FaCanUsePassword = false;

            if (loginWay == LoginWay.Passkey)
            {
                _grantType = AndroidGrantType.Passkey;
                //  OpenPage(AccountsWindowPage.Passkey);
                await AuthPasskeyAsync();
                return;
            }
            _grantType = AndroidGrantType.PhoneConfirmationSid;
            var codeLength = 6;

            try
            {
                if (loginWay == LoginWay.Sms)
                {
                    var (_, otpSid, smsInfo, requestedCodeLength) = await _ecosystemCategory.SendOtpSmsAsync(Sid);

                    Sid = otpSid;
                    codeLength = requestedCodeLength;
                    phone ??= smsInfo;
                }
                else if (loginWay == LoginWay.CallReset)
                {
                    var (_, otpSid, smsInfo, requestedCodeLength) = await _ecosystemCategory.SendOtpCallResetAsync(Sid);

                    Sid = otpSid;
                    codeLength = requestedCodeLength;
                    phone ??= smsInfo;
                }
                else if (loginWay == LoginWay.Push)
                {
                    var (_, otpSid, smsInfo, requestedCodeLength) = await _ecosystemCategory.SendOtpPushAsync(Sid);

                    Sid = otpSid;
                    codeLength = requestedCodeLength;
                    phone ??= smsInfo;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[VKAuth] Ошибка отправки кода ({loginWay}): {ex.GetType().Name}: {ex.Message}");
                FailToLogin(ex.Message);
                return;
            }

            if (loginWay.ToString() == "password")
            {

                Password passview = new Password();



                passview.vk = this;
                passview.FirstName = "Незнакомец";
                passview.Photo200 = "null";
                passview.Phone = llogin ?? null;


                _ = login.Frame.Navigate(typeof(Password), passview, new DrillInNavigationTransitionInfo());

                return;
            }

            phone ??= llogin;

            Vk2FaResponse = new(loginWay, LoginWay.None, Sid, 0, codeLength, false, phone);


            OtpCode otpCodee = new OtpCode();

            otpCodee.Info = phone;

            otpCodee.loginWay = loginWay;

            otpCodee.HasAnotherVerificationMethods = HasAnotherVerificationMethods;

            otpCodee.CodeLength = codeLength;

            otpCodee.vk = this;

            _ = login.Frame.Navigate(typeof(OtpCode), otpCodee, new DrillInNavigationTransitionInfo());
            // OpenPage(AccountsWindowPage.Vk2Fa);
        }

        private ValueTask<string> ActionRequestedAsync(LoginWay requestedLoginWay, AuthState state)
        {
            // SID, полученный на этапе ValidateAccountAsync, нужно сохранить: иначе
            // GetVerificationMethodsAsync в OpenOtpPage не сможет получить список
            // доступных способов подтверждения и кнопка «Другой способ» будет скрыта.
            var currentSid = Vk2FaResponse?.Sid ?? Sid;

            if (state is TwoFactorAuthState twoFactorAuthState)
            {
                Vk2FaResponse = new(twoFactorAuthState.IsSms ? LoginWay.Sms : LoginWay.CallReset, LoginWay.None, currentSid, 0,
                    twoFactorAuthState.CodeLength, true, twoFactorAuthState.PhoneMask);
            }
            else
            {
                // Разворачиваем «сырые» двухфакторные типы (2fa_sms/2fa_push/...) в обычные,
                // чтобы страница OTP корректно понимала способ подтверждения.
                requestedLoginWay = UnwrapTwoFactorWay(requestedLoginWay);

                Vk2FaResponse = new(requestedLoginWay, LoginWay.None, currentSid, 0, 8, false, llogin);
            }

            _codeTask = new();

            Vk2FaCanUsePassword = false;

            // Раньше здесь только создавался _codeTask, но UI не переключался на страницу
            // ввода кода. Пользователь оставался на waitPage, не мог ввести код,
            // _codeTask.Task никогда не завершался — и AuthorizeAsync висел вечно.
            // Теперь всегда открываем страницу ввода кода (если ещё не на ней).
            OpenOtpPage();

            return new(_codeTask.Task);
        }

        /// <summary>
        /// Открывает страницу ввода кода 2FA на UI-потоке, если она ещё не открыта.
        /// <para>
        /// Вызывается из фонового потока VkNet, поэтому навигация выполняется
        /// через <see cref="DispatcherQueue"/>. Без этого метода <c>_codeTask.Task</c>
        /// не завершится и авторизация зависнет навсегда.
        /// </para>
        /// <para>
        /// Флаг <c>HasAnotherVerificationMethods</c> в этой ветке не приходит из
        /// <c>ValidateAccountAsync</c>: в сценарии «сначала пароль, потом OTP»
        /// на этапе валидации была ветка Password и <c>nextStep</c> флаг не несёт.
        /// Поэтому список доступных способов запрашивается напрямую у VK через
        /// <see cref="IEcosystemCategory.GetVerificationMethodsAsync"/> по актуальному
        /// <c>Sid</c>. Кнопка «Другой способ» показывается, если доступно больше
        /// одного метода или текущего метода нет в списке.
        /// </para>
        /// </summary>
        private async void OpenOtpPage()
        {
            try
            {
                if (Vk2FaResponse is null)
                    return;

                var response = Vk2FaResponse;

                // Определяем, есть ли альтернативные способы подтверждения.
                // В сценарии «сначала пароль, потом OTP» флаг из ValidateAccountAsync
                // (nextStep) не заполняется вообще — на этапе валидации была ветка Password.
                // Поэтому единственный надёжный источник — список методов из ecosystem,
                // запрашиваемый по актуальному Sid сессии валидации.
                bool hasAnotherMethods = false;
                try
                {
                    if (!string.IsNullOrEmpty(Sid))
                    {
                        var methodsResponse = await _ecosystemCategory.GetVerificationMethodsAsync(Sid);
                        var methods = methodsResponse?.Methods?
                            .Where(b => !string.IsNullOrEmpty(b.Name?.ToString()))
                            .ToList();

                        if (methods is { Count: > 0 })
                        {
                            // Текущий метод приводим к «развёрнутому» виду, т.к. в списке
                            // методы приходят уже обычными (sms/push/callreset/...).
                            var currentWay = UnwrapTwoFactorWay(response.ValidationType);

                            // Доступно больше одного способа — есть куда переключаться.
                            hasAnotherMethods = methods.Count > 1;

                            // Если текущего метода нет в списке — точно есть альтернатива.
                            if (methods.All(m => m.Name != currentWay))
                                hasAnotherMethods = true;
                        }
                    }
                }
                catch (Exception ex)
                {
                    // Если VK не отдал список способов подтверждения — НЕ прерываем вход:
                    // код двухфакторки мог прийти и без этого списка (например, по SMS).
                    // Страницу ввода кода открываем в любом случае, а кнопку «Другие
                    // варианты входа» оставляем видимой — по нажатию запрос повторится,
                    // и там же покажется ошибка, если VK снова откажет.
                    System.Diagnostics.Debug.WriteLine(
                        $"[VKAuth] OpenOtpPage: не удалось получить способы подтверждения: {ex.GetType().Name}: {ex.Message}");
                    hasAnotherMethods = true;
                }

                login?.DispatcherQueue.TryEnqueue(() =>
                {
                    try
                    {
                        // Если пользователь уже на странице ввода кода — повторно не навигируем.
                        if (login?.Frame?.Content is OtpCode)
                            return;

                        var otpCodee = new OtpCode
                        {
                            Info = response.Phone,
                            loginWay = UnwrapTwoFactorWay(response.ValidationType),
                            HasAnotherVerificationMethods = hasAnotherMethods,
                            CodeLength = response.CodeLength,
                            vk = this
                        };

                        _ = login.Frame.Navigate(typeof(OtpCode), otpCodee,
                            new DrillInNavigationTransitionInfo());
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine(
                            $"[VKAuth] Не удалось открыть страницу ввода кода: {ex.Message}");
                        FailToLogin("Не удалось открыть страницу ввода кода. Попробуйте войти снова.");
                    }
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[VKAuth] Ошибка OpenOtpPage: {ex.Message}");
                FailToLogin("Не удалось открыть страницу ввода кода. Попробуйте войти снова.");
            }
        }

        public async Task AuthAsync(string? password)
        {
            _ = login.Frame.Navigate(typeof(waitPage), null, new DrillInNavigationTransitionInfo());
            try
            {


                await _vkApiAuth.AuthorizeAsync(new AndroidApiAuthParams(llogin, Sid, ActionRequestedAsync,
                     new[] { LoginWay.Push, LoginWay.Email }, password)
                {
                    AndroidGrantType = _grantType
                });



                await LoggedInAsync();
            }
            catch (Exception e)
            {
                System.Diagnostics.Debug.WriteLine($"[VKAuth] Ошибка авторизации: {e.GetType().Name}: {e.Message}");
                FailToLogin(e.Message);
            }
        }

        /// <summary>
        /// Вход по готовому access_token: без логина, пароля и 2FA.
        /// <para>
        /// Токен сначала проверяется запросом <c>users.get</c> — только после успешной
        /// проверки он попадает в БД. При ошибке пользователь возвращается на форму
        /// входа, а всплывающая панель токена открывается с текстом ошибки.
        /// </para>
        /// </summary>
        public async Task LoginWithTokenAsync(string? accessToken)
        {
            var token = accessToken?.Trim();

            if (string.IsNullOrEmpty(token))
            {
                FailToTokenLogin("Введите токен");
                return;
            }

            var account = AccountsDB.activeAccount;
            var previousToken = account.Token;
            var previousExchange = account.ExchangeToken;

            try
            {
                // 1. Подставляем токен и проверяем его запросом к API.
                account.Token = token;
                account.Update();

                var profile = (await api.Users.GetAsync(new List<long> { }, ProfileFields.PhotoMax))
                    .FirstOrDefault();

                if (profile == null)
                {
                    throw new InvalidOperationException("Токен недействителен или не имеет прав на профиль");
                }

                // 2. Профиль: id, имя и фото — как в обычном входе (LoggedInAsync).
                account.id = profile.Id;
                account.Name = $"{profile.FirstName} {profile.LastName}".Trim();
                account.UserPhoto = (profile.PhotoMax ?? profile.Photo400Orig ?? profile.Photo200Orig
                                     ?? profile.Photo200 ?? profile.Photo100
                                     ?? new Uri("https://vk.ru/images/camera_200.png")).ToString();
                account.Active = true;
                account.Update();
                AccountsDB.ActivateAccount(account.id);

                // 3. Exchange token нужен для Boom; для «ручного» токена может быть недоступен,
                //    поэтому вход из-за него не прерываем.
                try
                {
                    var exchangeResponse = await _authCategory.GetExchangeToken();
                    if (!string.IsNullOrEmpty(exchangeResponse?.ExchangeToken))
                    {
                        account.ExchangeToken = exchangeResponse.ExchangeToken;
                        account.Update();
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"[VKAuth] Exchange token недоступен: {ex.GetType().Name}: {ex.Message}");
                }

                // 4. Токен Boom — тоже необязательный шаг.
                try
                {
                    await BoomUpdateToken();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"[VKAuth] Токен Boom не получен: {ex.GetType().Name}: {ex.Message}");
                }

                // 5. Статистика входа (как в LoggedInAsync).
                try
                {
                    var packageVersion = Assembly.GetExecutingAssembly().GetName().Version;
                    var version = $"{packageVersion.Major}.{packageVersion.Minor}.{packageVersion.Build}.{packageVersion.Revision}";
                    var listParams = new List<EventParams>
                    {
                        new EventParams("Accounts Count", AccountsDB.GetAllAccounts().Count),
                        new EventParams("versionAPP", version),
                        new EventParams("LoginWay", "token"),
                    };

                    Event @event = new Event("LoginVK", DateTime.Now, eventParams: listParams);
                    _ = new MusicMStatDefaultGate().SendEvent(@event);
                }
                catch
                {
                    // Статистика не должна влиять на вход.
                }

                _ = login.Frame.Navigate(typeof(MainView), null, new DrillInNavigationTransitionInfo());
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[VKAuth] Ошибка входа по токену: {ex.GetType().Name}: {ex.Message}");

                // Токен не подошёл — возвращаем прежнее состояние аккаунта,
                // чтобы не остался недействительный токен или мусорная запись.
                try
                {
                    account.Token = previousToken;
                    account.ExchangeToken = previousExchange;
                    account.Update();
                }
                catch (Exception restoreEx)
                {
                    System.Diagnostics.Debug.WriteLine($"[VKAuth] Не удалось откатить токен: {restoreEx.Message}");
                }

                FailToTokenLogin(ex is VkNet.Exception.VkAuthorizationException or VkNet.Exception.VkApiException
                    ? "Токен недействителен или истёк"
                    : $"Не удалось войти по токену: {ex.Message}");
            }
        }

        /// <summary>
        /// Возвращает пользователя на форму входа и открывает панель ввода токена с ошибкой.
        /// </summary>
        private void FailToTokenLogin(string? message)
        {
            var errorText = message ?? "Не удалось выполнить вход по токену";

            try
            {
                if (login?.Frame is ExtendFrame frame && frame.CanGoBack)
                {
                    frame.GoBack(new ArgSender { ErrorText = errorText });
                    login.DispatcherQueue.TryEnqueue(() => login.ShowTokenLoginError(errorText));
                    return;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[VKAuth] Не удалось вернуться на страницу входа: {ex.Message}");
            }

            try
            {
                login?.Frame?.Navigate(typeof(Login));
                login?.DispatcherQueue.TryEnqueue(() => login.ShowTokenLoginError(errorText));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[VKAuth] Не удалось открыть страницу входа: {ex.Message}");
            }
        }

        private async Task LoggedInAsync()
        {
            try
            {
                // Exchange-токен нужен для Boom. Для токена VK ID (vk1.a..., полученного
                // через QR-веб-поток) execute.getUserInfo недоступен, поэтому шаг
                // не должен прерывать вход — как и в LoginWithTokenAsync.
                //
                // ВАЖНО: получаем токен здесь, но сохраняем его в аккаунт ПОСЛЕ
                // заполнения профиля (ниже). Иначе он пишется в «черновую» запись
                // activeAccount с id=0 и в БД остаётся пустая запись «Добавить».
                string exchangeToken = null;
                try
                {
                    var (token, _) = await _authCategory.GetExchangeToken();
                    if (!string.IsNullOrEmpty(token))
                        exchangeToken = token;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"[VKAuth] Exchange token недоступен: {ex.GetType().Name}: {ex.Message}");
                }

                // Профиль получаем максимально надёжно:
                //  1) users.get(user_ids = user_id из checkAuthCode) — для токена VK ID это
                //     единственный способ, т.к. users.get без id возвращает пустой список;
                //  2) users.get() без id — на случай, если user_id не пришёл;
                //  3) account.getProfileInfo — резерв, если users.get недоступен.
                long userId = 0;
                string firstName = null;
                string lastName = null;
                Uri photo = null;

                try
                {
                    var users = _pendingUserId is { } pid && pid > 0
                        ? await api.Users.GetAsync(new List<long> { pid }, ProfileFields.PhotoMax)
                        : await api.Users.GetAsync(new List<long> { }, ProfileFields.PhotoMax);

                    var profile = users?.FirstOrDefault();

                    if (profile is not null)
                    {
                        userId = profile.Id;
                        firstName = profile.FirstName;
                        lastName = profile.LastName;
                        photo = profile.PhotoMax ?? profile.Photo400Orig ?? profile.Photo200Orig
                                ?? profile.Photo200 ?? profile.Photo100;
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"[VKAuth] users.get недоступен: {ex.GetType().Name}: {ex.Message}");
                }

                // Если профиль так и не получен — не создаём мусорную запись
                // (иначе в списке аккаунтов появляется пустая запись «Добавить»).
                if (userId == 0)
                    throw new InvalidOperationException(
                        "Не удалось получить профиль пользователя (id не определён)");

                AccountsDB.activeAccount.id = userId;
                AccountsDB.activeAccount.Name = $"{firstName} {lastName}".Trim();
                AccountsDB.activeAccount.UserPhoto =
                    (photo ?? new Uri("https://vk.ru/images/camera_200.png")).ToString();
                AccountsDB.activeAccount.Active = true;

                // Теперь, когда id аккаунта известен, запись сохраняется корректно
                // (id > 0). Пишем сюда и exchange-токен (нужен для Boom).
                if (!string.IsNullOrEmpty(exchangeToken))
                    AccountsDB.activeAccount.ExchangeToken = exchangeToken;

                AccountsDB.activeAccount.Update();

                // Делаем запись активной, чтобы она не висела как пустая «Добавить».
                AccountsDB.ActivateAccount(userId);

                try
                {
                    var packageVersion = Assembly.GetExecutingAssembly().GetName().Version;
                    var version = $"{packageVersion.Major}.{packageVersion.Minor}.{packageVersion.Build}.{packageVersion.Revision}";
                    var listParams = new List<EventParams>
                    {
                        new EventParams("Accounts Count", AccountsDB.GetAllAccounts().Count),
                        new EventParams("versionAPP", version),
                    };

                    if (AccountsDB.GetAllAccounts().Count > 0)
                    {
                        var account = AccountsDB.GetActiveAccount();
                        listParams.Add(new EventParams("ActiveAccount", account.GetHash()));
                    }

                    Event @event = new Event("LoginVK", DateTime.Now, eventParams: listParams);
                    _ = new MusicMStatDefaultGate().SendEvent(@event);
                }
                catch (Exception)
                {

                }

                _ = login.Frame.Navigate(typeof(MainView), null, new DrillInNavigationTransitionInfo());

            }
            catch (Exception e)
            {
                System.Diagnostics.Debug.WriteLine($"[VKAuth] Ошибка после входа: {e.GetType().Name}: {e.Message}");
                FailToLogin(e.Message);
            }
        }

        public async Task Vk2FaCompleteAsync(string? arg)
        {
            if (string.IsNullOrEmpty(arg) || !int.TryParse(arg, out _))
                    return;

            // Если код запрошен самим VkNet (через ActionRequestedAsync), то ожидающий
            // _codeTask нужно завершить в первую очередь. Иначе, когда _grantType совпадёт
            // с PhoneConfirmationSid, код уйдёт в ecosystem-ветку, _codeTask останется
            // незавершённым и AuthorizeAsync зависнет навсегда.
            if (_codeTask is not null)
            {
                var pending = _codeTask;
                _codeTask = null;
                pending.TrySetResult(arg);
                return;
            }

            _ = login.Frame.Navigate(typeof(waitPage), null, new DrillInNavigationTransitionInfo());
            if (_grantType == AndroidGrantType.PhoneConfirmationSid)
            {
                EcosystemCheckOtpResponse response;
                try
                {
                    response = await _ecosystemCategory.CheckOtpAsync(Sid, Vk2FaResponse!.ValidationType, arg);

                }
                catch (Exception e)
                {
                    System.Diagnostics.Debug.WriteLine($"[VKAuth] Ошибка проверки кода: {e.GetType().Name}: {e.Message}");
                    FailToLogin(e.Message);
                    return;
                }

                Profile = response.Profile;

                Sid = response.Sid;

                if (response is { ProfileExist: true })
                {
                    if (response.CanSkipPassword)
                    {
                        _grantType = AndroidGrantType.WithoutPassword;
                        await AuthAsync(null);
                    }
                    else
                    {

                        Password passview = new Password();



                        passview.vk = this;
                        passview.FirstName = Profile.FirstName ?? "Незнакомец";
                        passview.Photo200 = Profile?.Photo200 ?? null;
                        passview.Phone = llogin ?? null;


                        _ = login.Frame.Navigate(typeof(Password), passview, new DrillInNavigationTransitionInfo());
                    }

                    return;
                }
                else
                {

                }
            }

            //      _snackbarService.Show("Ошибка", $"Отправка кода с типом {_grantType} не реализована!");
        }

        private unsafe bool TryBeginPasskey(string passkeyData, out byte[] authenticatorData, out byte[] signature,
            out byte[] userHandle, out string clientDataJson, out byte[] usedCredential)
        {
            var data = JsonSerializer.Deserialize<PasskeyDataResponse>(passkeyData,
                new JsonSerializerOptions(JsonSerializerDefaults.Web));

            var hWnd = MainWindow.hvn;

            var dwVersion = PInvoke.WebAuthNGetApiVersionNumber();

            var publicKeyPtr = Marshal.StringToHGlobalUni(PInvoke.WebauthnCredentialTypePublicKey);

            var credList = data!.AllowCredentials
                .Where(b => b.Type == PInvoke.WebauthnCredentialTypePublicKey)
                .Select(b =>
                {
                    var id = b.Id.Base64UrlDecode();
                    var ptr = Marshal.AllocHGlobal(id.Length);
                    Marshal.Copy(id, 0, ptr, id.Length);

                    return new Windows.Win32.Networking.WindowsWebServices.WEBAUTHN_CREDENTIAL
                    {
                        dwVersion = dwVersion,
                        pwszCredentialType = (char*)publicKeyPtr,
                        pbId = (byte*)ptr,
                        cbId = (uint)id.Length
                    };
                }).ToArray();


            clientDataJson =
                JsonSerializer.Serialize(new PInvoke.SecurityKeyClientData(PInvoke.SecurityKeyClientData.GetAssertion,
                    data.Challenge, "https://id.vk.ru"));


            byte[] bytes = Encoding.UTF8.GetBytes(clientDataJson);
            IntPtr clientDataJsonPtr = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, clientDataJsonPtr, bytes.Length);


            var sha256Ptr = Marshal.StringToHGlobalUni("SHA-256");

            HRESULT hResult;
            WEBAUTHN_ASSERTION* assertion;
            try
            {
                fixed (WEBAUTHN_CREDENTIAL* credListPtr = &credList[0])
                    hResult = PInvoke.WebAuthNAuthenticatorGetAssertion(new(hWnd), data.RpId, new()
                    {
                        pbClientDataJSON = (byte*)clientDataJsonPtr,
                        cbClientDataJSON = (uint)Encoding.UTF8.GetByteCount(clientDataJson),
                        dwVersion = 2,
                        pwszHashAlgId = (char*)sha256Ptr,
                    }, new WEBAUTHN_AUTHENTICATOR_GET_ASSERTION_OPTIONS
                    {
                        dwVersion = 4,
                        dwTimeoutMilliseconds = (uint)data.Timeout,
                        CredentialList = new()
                        {
                            cCredentials = (uint)credList.Length,
                            pCredentials = credListPtr
                        },
                        dwUserVerificationRequirement = data.UserVerification == "required" ? 1u : 0,
                        dwAuthenticatorAttachment = PInvoke.WebauthnAuthenticatorAttachmentCrossPlatformU2FV2
                    }, out assertion);
            }
            finally
            {
                Marshal.FreeHGlobal(clientDataJsonPtr);

                foreach (var credential in credList)
                {
                    Marshal.FreeHGlobal((IntPtr)credential.pbId);
                }

                Marshal.FreeHGlobal(sha256Ptr);
                Marshal.FreeHGlobal(publicKeyPtr);
            }

            if (hResult.Failed)
            {
                var ptr = PInvoke.WebAuthNGetErrorName(hResult);
                throw new COMException(new(ptr.AsSpan()), hResult.Value);
            }

            authenticatorData = new ReadOnlySpan<byte>(assertion->pbAuthenticatorData, (int)assertion->cbAuthenticatorData)
                .ToArray();
            signature = new ReadOnlySpan<byte>(assertion->pbSignature, (int)assertion->cbSignature)
                .ToArray();
            userHandle = new ReadOnlySpan<byte>(assertion->pbUserId, (int)assertion->cbUserId)
                .ToArray();
            usedCredential = new ReadOnlySpan<byte>(assertion->Credential.pbId, (int)assertion->Credential.cbId)
                .ToArray();

            PInvoke.WebAuthNFreeAssertion(assertion);

            return hResult.Succeeded;
        }
    }
}
