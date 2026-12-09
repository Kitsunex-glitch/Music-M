using System.Text.Json.Serialization;
using System;
using System.Collections.Generic;

namespace VkNet.AudioBypassService.Models.Auth;


[Serializable]
public class AuthCheckResponse
{
    [JsonPropertyName("status")]
    public Statuses Status { get; set; }

    /// <summary>
    /// Access token, выдаваемый при подтверждении QR-входа
    /// (<c>auth.getAuthCodeStatus</c>, status == 2 / <see cref="Statuses.Ok"/>).
    /// </summary>
    [JsonPropertyName("access_token")]
    public string? access_token { get; set; }

    [JsonPropertyName("expires_in")]
    public int? expires_in { get; set; }

    [JsonPropertyName("user_id")]
    public long? userID { get; set; }

    /// <summary>
    /// Пользовательские сессии (<c>user_session[]</c>) из ответа getAuthCodeStatus.
    /// </summary>
    [JsonPropertyName("user_session")]
    public List<AuthUserSession> user_session { get; set; }

    [JsonPropertyName("super_app_token")]
    public string? super_app_token { get; set; }


    [JsonPropertyName("need_password")]
    public bool? need_password { get; set; }

    [JsonPropertyName("is_partial")]
    public bool? is_partial { get; set; }


    [JsonPropertyName("provider_app_id")]
    public int? provider_app_id { get; set; }


    [JsonExtensionData]
    public Dictionary<string, object> AdditionalData { get; set; }
}
/// <summary>
/// Одна пользовательская сессия из <c>user_session[]</c> ответа getAuthCodeStatus.
/// </summary>
[Serializable]
public class AuthUserSession
{
    [JsonPropertyName("target_key")]
    public string? target_key { get; set; }

    [JsonPropertyName("token")]
    public string? token { get; set; }
}

public enum Statuses
{
    /// <summary>Ожидание (QR не отсканирован).</summary>
    Continue,

    /// <summary>Ошибка ввода кода (неверный validation_code).</summary>
    ConfirmOnPhone,

    /// <summary>Подтверждено — приходит super_app_token (его надо обменять на access_token).</summary>
    Ok,

    /// <summary>Истёк срок действия QR-кода.</summary>
    Expired = 4,

    /// <summary>QR отсканирован, но код на телефоне ещё не введён/не подтверждён.</summary>
    Scanned = 5,

    Loading = 200
}

