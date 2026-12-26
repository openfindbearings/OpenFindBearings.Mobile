using System.Net.Http.Json;
using System.Text.Json;

namespace OpenFindBearings.Mobile.Services;

/// <summary>
/// 调用 Identity 认证服务的 HTTP 客户端封装。
/// 处理密码/短信登录、刷新令牌、发送验证码、修改密码；
/// 统一附加 OAuth 公共参数（client_id/realm/scope），并把 Identity 的失败响应解析为结构化结果，
/// 不再简单吞成 null，便于端点层映射明确错误码给移动端。
/// 改动说明（短信登录上线）：/register 端点下线，SignUpAsync 随之删除，全面走"验证码登录即注册"。
/// </summary>
public class AuthClient
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<AuthClient> _logger;
    private readonly IConfiguration _configuration;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    /// <summary>mobile-client 为公开客户端（无 secret），仅需 client_id 自报</summary>
    private string ClientId => _configuration["Identity:ClientId"] ?? "mobile-client";
    /// <summary>租户标识，Identity 的 TenantContextMiddleware 从 token 请求表单体读取 realm</summary>
    private string Realm => _configuration["Identity:Realm"] ?? "openfindbearings";
    /// <summary>
    /// 请求的 scope，api:mobile 映射到资源 openfindbearings-api，使签发令牌带正确 aud。
    /// 改动说明：追加 offline_access——OpenIddict 仅在请求含该 scope 且客户端有 scp:offline_access
    /// 权限时才签发 refresh_token，缺失导致移动端登录响应无 refresh、冷启动登录态丢失。
    /// </summary>
    private string Scope => _configuration["Identity:Scope"] ?? "api:mobile offline_access";

    public AuthClient(
        IHttpClientFactory httpClientFactory,
        ILogger<AuthClient> logger,
        IConfiguration configuration)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _configuration = configuration;
    }

    /// <summary>
    /// 密码登录（grant_type=password）。携带 device_id 供 Identity 做设备绑定。
    /// </summary>
    public Task<AuthResult> LoginAsync(string username, string password, string deviceId, CancellationToken ct = default)
    {
        return RequestTokenAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["username"] = username,
            ["password"] = password,
            ["device_id"] = deviceId,
        }, "登录", ct);
    }

    /// <summary>
    /// 短信验证码登录/注册（grant_type=sms）。
    /// 改动说明：参数名由 username/sms_code 修正为 phone/code，与 Identity HandleSmsAsync 的
    /// GetParameter("phone")/GetParameter("code") 对齐，否则取不到值恒判失败。
    /// </summary>
    public Task<AuthResult> LoginWithSmsAsync(string phone, string code, string deviceId, CancellationToken ct = default)
    {
        return RequestTokenAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "sms",
            ["phone"] = phone,
            ["code"] = code,
            ["device_id"] = deviceId,
        }, "短信登录", ct);
    }

    /// <summary>
    /// 第三方登录（grant_type=social）：provider 指定平台（wechat-mini / douyin-mini），
    /// code 由小程序端 wx.login / tt.login 返回。未绑定本地账号时 Identity 返回 bind_required，
    /// 由端点层映射为 BIND_REQUIRED，前端据此引导用户先走验证码登录再绑定。
    /// </summary>
    public Task<AuthResult> LoginWithSocialAsync(string provider, string code, string deviceId, CancellationToken ct = default)
    {
        return RequestTokenAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "social",
            ["scenario"] = MapScenario(provider),
            ["code"] = code,
            ["device_id"] = deviceId,
        }, "第三方登录", ct);
    }

    /// <summary>
    /// 刷新令牌（grant_type=refresh_token）。携带 device_id 与原始签发值比对。
    /// </summary>
    public Task<AuthResult> RefreshAsync(string refreshToken, string deviceId, CancellationToken ct = default)
    {
        return RequestTokenAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["device_id"] = deviceId,
        }, "刷新令牌", ct);
    }

    /// <summary>
    /// 统一构造 /connect/token 请求：附加 client_id/realm/scope 公共参数并解析成功/失败响应。
    /// 改动说明：原实现漏发 client_id/realm/scope，mobile-client 为公开客户端必须自报 client_id，
    /// 且 password/sms handler 会做租户校验（缺 realm 直接拒绝）、令牌需 scope 才有正确 aud。
    /// </summary>
    private async Task<AuthResult> RequestTokenAsync(Dictionary<string, string> form, string scene, CancellationToken ct)
    {
        try
        {
            form["client_id"] = ClientId;
            form["scope"] = Scope;

            var client = _httpClientFactory.CreateClient("Identity");
            var response = await client.PostAsync("connect/token", new FormUrlEncodedContent(form), ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            if (response.IsSuccessStatusCode)
            {
                var token = await JsonSerializer.DeserializeAsync<TokenResult>(
                    new MemoryStream(System.Text.Encoding.UTF8.GetBytes(body)), JsonOptions, ct);
                return token is not null ? AuthResult.Ok(token) : AuthResult.Failure("UPSTREAM_ERROR", null, 502);
            }

            // OpenIddict 失败响应形如 {error, error_description}
            var (error, errorDescription) = ParseOAuthError(body);
            _logger.LogWarning("{Scene}失败: {Error} {Desc}", scene, error, errorDescription);
            return AuthResult.Failure(error, errorDescription, (int)response.StatusCode);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "{Scene}请求异常", scene);
            return AuthResult.Failure("UPSTREAM_ERROR", null, 0);
        }
    }

    /// <summary>
    /// 吊销刷新令牌（登出用）：调用 OpenIddict 的 /connect/revocation 作废 refresh_token，
    /// 使该设备后续无法再静默续期。公开客户端需自报 client_id；mobile-client 已具 Revocation 端点权限。
    /// </summary>
    public async Task<bool> RevokeRefreshTokenAsync(string refreshToken, CancellationToken ct = default)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("Identity");
            var response = await client.PostAsync("connect/revocation", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["token"] = refreshToken,
                ["token_type_hint"] = "refresh_token",
                ["client_id"] = ClientId,
            }), ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            // 吊销失败不阻断登出（本地令牌仍会清除）；仅记日志
            _logger.LogWarning(ex, "吊销刷新令牌失败");
            return false;
        }
    }

    /// <summary>
    /// 绑定第三方账号：转发 Identity 的 /api/account/me/bind-social（需用户 access token）。
    /// 返回上游状态码与消息，端点层原样映射，避免把"已被其他账号占用"误报成普通失败。
    /// </summary>
    public async Task<(bool Success, string? Message, int StatusCode, string? MergedAuthUserId)> BindSocialAsync(
        string accessToken, string provider, string code, CancellationToken ct = default)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("Identity");
            client.DefaultRequestHeaders.Authorization = new("Bearer", accessToken);
            var response = await client.PostAsJsonAsync("api/auth/social/" + MapScenario(provider) + "/bind", new { code }, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode)
            {
                // 改动说明（2026-12-12 账号合并）：Identity 吸收第三方空号后返回其 sub，
                // 端点层据此调用业务 API 迁移收藏/关注/历史/通知/偏好
                return (true, null, (int)response.StatusCode, TryExtractMergedAuthUserId(body));
            }

            _logger.LogWarning("绑定第三方账号失败: status={Status} body={Body}", (int)response.StatusCode, body);
            return (false, ExtractMessage(body) ?? "绑定失败", (int)response.StatusCode, null);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "绑定第三方账号请求异常");
            return (false, "上游服务异常，请稍后再试", 502, null);
        }
    }

    /// <summary>从 Identity 响应体中提取被吸收空号的 sub（兼容根级或 data.mergedAuthUserId），无则返回 null</summary>
    private static string? TryExtractMergedAuthUserId(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (TryReadMerged(doc.RootElement, out var value))
                return value;
            if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
                return TryReadMerged(data, out value) ? value : null;
        }
        catch (JsonException)
        {
            // 响应非 JSON 时按无合并处理
        }
        return null;
    }

    /// <summary>从 JSON 对象读取 mergedAuthUserId 字符串。</summary>
    private static bool TryReadMerged(JsonElement element, out string? value)
    {
        value = null;
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty("mergedAuthUserId", out var merged) || merged.ValueKind != JsonValueKind.String)
            return false;
        var text = merged.GetString();
        if (string.IsNullOrWhiteSpace(text))
            return false;
        value = text;
        return true;
    }

    /// <summary>
    /// 绑定或更换手机号：透传 Identity 的 /api/account/me/phone。
    /// 请求体原样转发（mode/phone/code/oldPhone/oldCode/newPhone/newCode/verifyProvider/verifyCode），
    /// 失败原因按上游 message 透出，供移动端展示"号码已被占用"等提示。
    /// 改动说明（2026-12-14 账号合并）：失败体里的字符串 code 一并回传（如 PHONE_OCCUPIED_CAN_MERGE），
    /// 客户端据此区分"可确认合并"与普通冲突。
    /// </summary>
    public async Task<(bool Success, string? Message, int StatusCode, string? Code)> BindPhoneAsync(
        string accessToken, object payload, CancellationToken ct = default)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("Identity");
            client.DefaultRequestHeaders.Authorization = new("Bearer", accessToken);
            // 改动说明（切换新版通用认证服务）：新版 /api/account/me/phone 使用 mode/phone/code/oldCode/newCode/verifyProvider/verifyCode。
            var newPayload = BuildNewPhonePayload(payload);
            var response = await client.PostAsJsonAsync("api/account/me/phone", newPayload, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode) return (true, null, (int)response.StatusCode, null);

            _logger.LogWarning("绑定手机号失败: status={Status} body={Body}", (int)response.StatusCode, body);
            return (false, ExtractMessage(body) ?? "操作失败", (int)response.StatusCode, ExtractCode(body));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "绑定手机号请求异常");
            return (false, "上游服务异常，请稍后再试", 502, null);
        }
    }

    /// <summary>
    /// 查询当前账号已绑定的第三方身份（账号与安全页展示绑定状态）。
    /// Identity 返回 { data: [{ provider, displayName }] }，这里转成扁平列表。
    /// </summary>
    public async Task<List<BoundLogin>?> GetLoginsAsync(string accessToken, CancellationToken ct = default)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("Identity");
            client.DefaultRequestHeaders.Authorization = new("Bearer", accessToken);
            var response = await client.GetAsync("api/account/me/logins", ct);
            if (!response.IsSuccessStatusCode) return null;

            var body = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(body);
            // 新版返回 { phoneNumber, phoneBound, logins: [...] }。
            if (!doc.RootElement.TryGetProperty("logins", out var data) || data.ValueKind != JsonValueKind.Array)
            {
                return new List<BoundLogin>();
            }

            var result = new List<BoundLogin>();
            foreach (var item in data.EnumerateArray())
            {
                var provider = item.TryGetProperty("provider", out var p) ? p.GetString() ?? string.Empty : string.Empty;
                var displayName = item.TryGetProperty("displayName", out var d) ? d.GetString() ?? provider : provider;
                if (!string.IsNullOrEmpty(provider))
                {
                    result.Add(new BoundLogin(MapProviderForClient(provider), displayName));
                }
            }
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "查询已绑定第三方账号失败");
            return null;
        }
    }

    /// <summary>已绑定的第三方身份（provider 为 UserLogins 键，displayName 为展示名）</summary>
    public record BoundLogin(string Provider, string DisplayName);

    /// <summary>
    /// 查询 Identity 下发的公开登录能力（匿名只读）：失败返回 null，由端点层返回 502 交前端兜底隐藏可选项。
    /// </summary>
    public async Task<LoginCapabilitiesDto?> GetLoginCapabilitiesAsync(CancellationToken ct = default)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("Identity");
            var response = await client.GetAsync($"api/auth/login-capabilities?clientId={Uri.EscapeDataString(ClientId)}", ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("查询登录能力失败: status={Status}", (int)response.StatusCode);
                return null;
            }
            return await response.Content.ReadFromJsonAsync<LoginCapabilitiesDto>(JsonOptions, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "查询登录能力异常");
            return null;
        }
    }

    /// <summary>公开登录能力结构：仅布尔开关与场景可用性字典，不含任何密钥。</summary>
    public record LoginCapabilitiesDto(bool Password, bool Sms, bool Social, Dictionary<string, bool>? Scenarios);

    /// <summary>
    /// 发送短信验证码。
    /// 改动说明（验证码改密）：加 type 参数（login/reset_password 等），
    /// 空则回落 login——Identity 端 Type 是 [Required]，显式带上默认值避免 400。
    /// </summary>
    public async Task<(bool Success, string? Message, int StatusCode)> SendSmsCodeAsync(string phone, string? type = null, CancellationToken ct = default)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("Identity");
            var response = await client.PostAsJsonAsync("api/auth/sms/send-code", new { clientId = ClientId, phone, purpose = MapSmsPurpose(type) }, ct);
            var status = (int)response.StatusCode;
            if (response.IsSuccessStatusCode) return (true, null, status);

            // 改动说明（2026-11-30）：透出上游失败原因（每日配额超限、发送过频、网关不可用），
            // 不再统一吞成"发送失败"，前端可据此提示"发送太频繁，请稍后再试"
            string? message = null;
            try
            {
                var body = await response.Content.ReadAsStringAsync(ct);
                if (!string.IsNullOrWhiteSpace(body))
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(body);
                    if (doc.RootElement.TryGetProperty("message", out var m) && m.ValueKind == System.Text.Json.JsonValueKind.String)
                        message = m.GetString();
                }
            }
            catch
            {
                // 错误体解析失败不影响主流程，回退通用文案
            }

            return (false, message, status);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "发送验证码异常");
            return (false, null, 502);
        }
    }

    /// <summary>
    /// 修改密码（个人信息页"设置/修改密码"代理）。
    /// 改动说明（验证码改密）：验证凭据由 currentPassword 换成 verifyCode（Identity
    /// type=reset_password 一次性消费校验）；Identity 返回 {success,code,message} 包装，
    /// 失败时把 message 透传给移动端。
    /// </summary>
    public async Task<(bool Success, string? Message)> ChangePasswordAsync(
        string accessToken,
        string verifyCode,
        string newPassword,
        string confirmNewPassword,
        CancellationToken ct = default)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("Identity");
            client.DefaultRequestHeaders.Authorization = new("Bearer", accessToken);
            var response = await client.PostAsJsonAsync("api/account/me/change-password", new
            {
                verifyCode,
                newPassword,
                confirmNewPassword
            }, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode)
            {
                // Identity 2xx 也可能是业务失败（success=false），以包装体为准
                var ok = TryGetSuccess(body);
                return (ok, ok ? null : ExtractMessage(body) ?? "修改密码失败");
            }
            _logger.LogWarning("修改密码失败: status={Status} body={Body}", (int)response.StatusCode, body);
            return (false, ExtractMessage(body) ?? "修改密码失败");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "修改密码请求异常");
            return (false, "上游服务异常，请稍后再试");
        }
    }

    /// <summary>
    /// 获取用户信息（供 profile 代理使用）。
    /// 改动说明：Identity 统一返回 {success,code,data} 包装，原实现直接反序列化包装体
    /// 导致所有字段恒 null（profile 空白 bug）；现先解包装再取 data，并补齐 nickname/email/pictureUrl
    /// （Identity UserResponse 本就有，此前记录未定义被丢弃，前端昵称只能拿 userName 兜底）。
    /// </summary>
    public async Task<UserInfo?> GetUserInfoAsync(string accessToken, CancellationToken ct = default)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("Identity");
            client.DefaultRequestHeaders.Authorization = new("Bearer", accessToken);
            var response = await client.GetAsync("api/account/me", ct);
            if (!response.IsSuccessStatusCode) return null;
            // 新版 /api/account/me 直接返回用户资料对象（不再包 {success,code,data}）。
            return await response.Content.ReadFromJsonAsync<UserInfo>(JsonOptions, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "获取用户信息失败");
            return null;
        }
    }

    /// <summary>
    /// 更新 Identity 侧自助资料（昵称/头像）。个人信息编辑保存时与 API 业务资料双写，
    /// 保证 Identity（登录账号信息）与业务库（展示信息）两侧一致。
    /// </summary>
    public async Task<bool> UpdateProfileAsync(string accessToken, string? nickname, string? pictureUrl, CancellationToken ct = default)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("Identity");
            client.DefaultRequestHeaders.Authorization = new("Bearer", accessToken);
            // Identity UpdateProfileRequest 为部分更新语义：null 字段不动
            var payload = new { nickname, pictureUrl };
            var response = await client.PutAsJsonAsync("api/account/me/profile", payload, ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "更新 Identity 资料失败");
            return false;
        }
    }

    /// <summary>解析 OpenIddict 的 {error, error_description} 失败响应</summary>
    private static (string error, string? description) ParseOAuthError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var error = root.TryGetProperty("error", out var e) ? e.GetString() ?? "unknown" : "unknown";
            var desc = root.TryGetProperty("error_description", out var d) ? d.GetString() : null;
            return (error, desc);
        }
        catch
        {
            return ("unknown", null);
        }
    }

    /// <summary>从 Identity ApiResponse 成败体里读取 success 布尔（缺失视为 false）</summary>
    private static bool TryGetSuccess(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("success", out var s)
                && s.ValueKind == JsonValueKind.True;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>从 Identity ApiResponse 失败体里尽力提取 message</summary>
    private static string? ExtractMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
                return m.GetString();
        }
        catch { /* 非 JSON 忽略 */ }
        return null;
    }

    /// <summary>
    /// 从 Identity 失败体里提取字符串错误码（2026-12-14 账号合并）。
    /// 注意 Identity 常规 ApiResponse 的 code 是 int 类型状态码，此方法只取字符串形态，
    /// 用于识别 PHONE_OCCUPIED_CAN_MERGE 这类业务信号，取不到返回 null。
    /// </summary>
    private static string? ExtractCode(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String)
            {
                var value = c.GetString();
                return string.IsNullOrWhiteSpace(value) ? null : value;
            }
        }
        catch { /* 非 JSON 忽略 */ }
        return null;
    }

    /// <summary>
    /// 令牌响应结构（OpenIddict 返回 snake_case，靠大小写不敏感反序列化映射）。
    /// </summary>
    public record TokenResult(
        string Access_Token,
        string? Refresh_Token,
        int Expires_In,
        string? Token_Type);

    /// <summary>前端/旧接口使用的渠道标识到新版通用认证服务场景键映射。</summary>
    private static string MapScenario(string? provider)
    {
        return (provider ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "wechat-mini" or "wechatminiprogram" or "wechat-miniprogram" => "wechat-miniprogram",
            "douyin-mini" or "douyinminiprogram" or "douyin-miniprogram" => "douyin-miniprogram",
            "alipay-mini" or "alipayminiprogram" or "alipay-miniprogram" => "alipay-miniprogram",
            var other => other
        };
    }

    /// <summary>新版场景键还原为前端旧渠道标识（Taro 账号安全页按 wechatminiprogram 匹配）。</summary>
    private static string MapProviderForClient(string provider)
    {
        return provider.Trim().ToLowerInvariant() switch
        {
            "wechat-miniprogram" => "wechatminiprogram",
            "douyin-miniprogram" => "douyinminiprogram",
            "alipay-miniprogram" => "alipayminiprogram",
            var other => other
        };
    }

    /// <summary>前端短信类型到新版验证码用途映射。</summary>
    private static string MapSmsPurpose(string? type)
    {
        return (type ?? "login").Trim().ToLowerInvariant() switch
        {
            "login" or "" => "login",
            "reset_password" or "resetpassword" => "reset_password",
            "bind" or "bind_phone" => "bind",
            "change_old" or "changeold" => "change_old",
            "change_new" or "changenew" => "change_new",
            var other => other
        };
    }

    /// <summary>把旧 BFF bind-phone 请求体转换为新版通用认证服务 /api/account/me/phone 负载。</summary>
    private static object BuildNewPhonePayload(object payload)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(payload));
        var root = doc.RootElement;
        string? Get(string name)
        {
            if (root.ValueKind != JsonValueKind.Object)
                return null;
            foreach (var prop in root.EnumerateObject())
            {
                if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase) && prop.Value.ValueKind == JsonValueKind.String)
                    return prop.Value.GetString();
            }
            return null;
        }
        var mode = (Get("mode") ?? "bind").Trim().ToLowerInvariant();
        if (mode == "change")
        {
            return new
            {
                mode = "change",
                phone = Get("newPhone"),
                oldCode = Get("oldCode"),
                newCode = Get("newCode"),
                verifyProvider = MapScenario(Get("verifyProvider")),
                verifyCode = Get("verifyCode")
            };
        }
        return new { mode = "bind", phone = Get("phone"), code = Get("code") };
    }

    /// <summary>
    /// 用户信息结构。
    /// 改动说明：补 Nickname/Email/PictureUrl——Identity UserResponse 已有这些字段，
    /// 此前记录未定义导致反序列化丢弃、前端昵称显示成用户名。
    /// </summary>
    public record UserInfo(
        string? Id,
        string? UserName,
        string? PhoneNumber,
        string? Nickname,
        string? Email,
        string? PictureUrl,
        bool IsActive,
        string? CreatedAt,
        string? LastLoginAt);
}

/// <summary>
/// 认证调用统一结果：成功携带令牌，失败携带错误码/描述/上游状态码，
/// 供端点层映射为明确的移动端错误码，避免把不同失败原因一律吞成 null。
/// </summary>
public sealed record AuthResult
{
    public bool Success { get; }
    public AuthClient.TokenResult? Token { get; }
    public string? Error { get; }
    public string? ErrorDescription { get; }
    public int StatusCode { get; }

    private AuthResult(bool success, AuthClient.TokenResult? token, string? error, string? description, int statusCode)
    {
        Success = success;
        Token = token;
        Error = error;
        ErrorDescription = description;
        StatusCode = statusCode;
    }

    /// <summary>令牌换取成功</summary>
    public static AuthResult Ok(AuthClient.TokenResult token) => new(true, token, null, null, 200);

    /// <summary>失败</summary>
    public static AuthResult Failure(string error, string? description, int statusCode)
        => new(false, null, error, description, statusCode);
}
