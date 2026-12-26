using OpenFindBearings.Mobile.Services;

namespace OpenFindBearings.Mobile.Endpoints;

/// <summary>
/// 认证端点：代理 Identity 的注册/登录/刷新/验证码。
/// BFF 层做薄封装、不存储凭证；把 Identity 的失败原因映射为明确的错误码返回移动端，
/// 成功时返回扁平结构 { success, accessToken, refreshToken, expiresIn }。
/// </summary>
public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this RouteGroupBuilder group)
    {
        /// <summary>
        /// 公开登录能力（匿名）：透传 Identity 按租户配置计算出的登录方式可用性，供 Taro 动态显隐入口。
        /// </summary>
        group.MapGet("/login-capabilities", async (AuthClient authClient, CancellationToken ct) =>
        {
            var capabilities = await authClient.GetLoginCapabilitiesAsync(ct);
            return capabilities == null
                ? Results.Json(new { success = false, code = "UPSTREAM_ERROR", message = "登录能力查询失败" }, statusCode: 502)
                : Results.Ok(new
                {
                    success = true,
                    password = capabilities.Password,
                    sms = capabilities.Sms,
                    social = capabilities.Social,
                    scenarios = capabilities.Scenarios ?? new Dictionary<string, bool>()
                });
        })
        .WithName("LoginCapabilities")
        .WithSummary("公开登录能力")
        .AllowAnonymous();

        /// <summary>
        /// 密码登录。
        /// </summary>
        group.MapPost("/login", async (
            LoginRequest body,
            AuthClient authClient,
            CancellationToken ct) =>
        {
            // 改动说明（2026-12-12）：手机号格式校验下移到 Identity（libphonenumber + E.164 归一），
            // BFF 不再重复实现格式规则（原正则只认裸 11 位，与 E.164 口径不一致导致换绑原号发码失败）
            var result = await authClient.LoginAsync(body.Username, body.Password, body.DeviceId, ct);
            return result.Success ? Success(result.Token!) : MapFailure(result, "INVALID_CREDENTIALS");
        })
        .WithName("Login")
        .WithSummary("密码登录")
        .AllowAnonymous();

        /// <summary>
        /// 短信验证码登录/注册（登录即注册：Identity sms grant 对未注册手机号自动建号）。
        /// </summary>
        group.MapPost("/login-sms", async (
            SmsLoginRequest body,
            AuthClient authClient,
            CancellationToken ct) =>
        {
            // 改动说明（2026-12-12）：格式校验交给 Identity，BFF 只做转发（见 Login 注释）
            var result = await authClient.LoginWithSmsAsync(body.Phone, body.Code, body.DeviceId, ct);
            return result.Success ? Success(result.Token!) : MapFailure(result, "SMS_INVALID");
        })
        .WithName("LoginSms")
        .WithSummary("短信验证码登录")
        .AllowAnonymous();

        /// <summary>
        /// 发送短信验证码。
        /// </summary>
        group.MapPost("/send-code", async (
            SendCodeRequest body,
            AuthClient authClient,
            CancellationToken ct) =>
        {
            // 改动说明（2026-12-12）：格式校验交给 Identity，BFF 只做转发（见 Login 注释）
            // 改动说明（验证码改密）：type 透传给 Identity（login 默认；改密发码用 reset_password），
            // 隔离不同用途的验证码，防止登录码被挪用于改密
            var (ok, upstreamMessage, upstreamStatus) = await authClient.SendSmsCodeAsync(body.Phone, body.Type, ct);
            return ok
                ? Results.Ok(new { success = true, message = "验证码已发送" })
                : Results.Json(
                    new { success = false, code = "UPSTREAM_ERROR", message = upstreamMessage ?? "发送失败，请稍后重试" },
                    statusCode: upstreamStatus > 0 ? upstreamStatus : 502);
        })
        .WithName("SendSmsCode")
        .WithSummary("发送短信验证码")
        .AllowAnonymous();

        /// <summary>
        /// 第三方登录（微信/抖音小程序静默登录）。
        /// code 由小程序端 wx.login / tt.login 获取；未绑定本地账号返回 BIND_REQUIRED 409，
        /// 前端据此引导用户先验证码登录、登录成功后调 /bind-social 完成绑定。
        /// </summary>
        group.MapPost("/social-login", async (
            SocialLoginRequest body,
            AuthClient authClient,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(body.Provider) || string.IsNullOrWhiteSpace(body.Code))
                return Results.Json(new { success = false, code = "PARAM_INVALID", message = "缺少登录凭证" }, statusCode: 400);

            var result = await authClient.LoginWithSocialAsync(body.Provider, body.Code, body.DeviceId, ct);
            return result.Success ? Success(result.Token!) : MapSocialFailure(result);
        })
        .WithName("LoginSocial")
        .WithSummary("第三方登录（小程序静默）")
        .AllowAnonymous();

        /// <summary>
        /// 绑定第三方账号：需登录态，短信登录成功后由前端静默调用。
        /// 个人主体小程序不支持手机号快速验证，绑定发生在已知手机号的账号与平台 openid 之间。
        /// </summary>
        group.MapPost("/bind-social", async (
            SocialLoginRequest body,
            HttpContext http,
            AuthClient authClient,
            ApiClient apiClient,
            ILogger<AuthClient> logger,
            CancellationToken ct) =>
        {
            var token = BffProxy.Token(http);
            if (token == null)
                return Results.Json(new { success = false, code = "UNAUTHORIZED", message = "请先登录" }, statusCode: 401);

            var (ok, message, status, mergedAuthUserId) = await authClient.BindSocialAsync(
                token, body.Provider, body.Code, ct);
            if (!ok)
            {
                return Results.Json(
                    new { success = false, code = "BIND_FAILED", message = message ?? "绑定失败" },
                    statusCode: status > 0 ? status : 502);
            }

            // 改动说明（2026-12-12 账号合并）：本次绑定吸收了第三方空号，
            // 立即把空号的收藏/关注/历史/通知/偏好迁到当前账号；
            // 迁移失败不阻断登录（openid 已转移成功），只记日志待后续补偿
            if (!string.IsNullOrWhiteSpace(mergedAuthUserId))
            {
                try
                {
                    // 改动说明（2026-12-14 账号合并）：merge-account 改为仅服务内部调用，
                    // 这里带内部令牌 + 用户令牌；失败不阻断登录（openid 已转移成功），只记日志待补偿
                    await apiClient.PostAsInternalAsync<object>(
                        "/api/me/merge-account", new { fromAuthUserId = mergedAuthUserId }, token, ct);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "绑定第三方账号: 业务数据合并失败 MergedAuthUserId={MergedAuthUserId}", mergedAuthUserId);
                }
            }

            return Results.Ok(new { success = true });
        })
        .WithName("BindSocial")
        .WithSummary("绑定第三方账号")
        .RequireAuthorization();

        /// <summary>
        /// 绑定或更换手机号（2026-12-12）。
        /// 透传 Identity /api/account/me/phone：mode=bind 验证新号即绑定；
        /// mode=change 需旧号 + 新号，旧号丢失可用已绑定的第三方身份替代旧号验证。
        /// </summary>
        group.MapPost("/bind-phone", async (
            BindPhoneRequest body,
            HttpContext http,
            AuthClient authClient,
            CancellationToken ct) =>
        {
            var token = BffProxy.Token(http);
            if (token == null)
                return Results.Json(new { success = false, code = "UNAUTHORIZED", message = "请先登录" }, statusCode: 401);

            // 改动说明（2026-12-14 账号合并）：透传上游字符串 code，
            // 客户端据 PHONE_OCCUPIED_CAN_MERGE 弹确认框走切号合并；无则用通用失败码
            var (ok, message, status, code) = await authClient.BindPhoneAsync(token, body, ct);
            return ok
                ? Results.Ok(new { success = true })
                : Results.Json(
                    new { success = false, code = code ?? "BIND_PHONE_FAILED", message = message ?? "操作失败" },
                    statusCode: status > 0 ? status : 502);
        })
        .WithName("BindPhone")
        .WithSummary("绑定或更换手机号")
        .RequireAuthorization();

        /// <summary>
        /// 已绑定的第三方账号（2026-12-12）：供「账号与安全」展示微信/抖音/支付宝绑定状态。
        /// </summary>
        group.MapGet("/logins", async (
            HttpContext http,
            AuthClient authClient,
            CancellationToken ct) =>
        {
            var token = BffProxy.Token(http);
            if (token == null)
                return Results.Json(new { success = false, code = "UNAUTHORIZED", message = "请先登录" }, statusCode: 401);

            var logins = await authClient.GetLoginsAsync(token, ct);
            return logins == null
                ? Results.Json(new { success = false, code = "UPSTREAM_ERROR", message = "查询失败，请稍后再试" }, statusCode: 502)
                : Results.Ok(new { success = true, items = logins });
        })
        .WithName("GetMyLogins")
        .WithSummary("已绑定的第三方账号")
        .RequireAuthorization();

        /// <summary>
        /// 刷新令牌。
        /// </summary>
        group.MapPost("/refresh", async (
            RefreshRequest body,
            AuthClient authClient,
            CancellationToken ct) =>
        {
            var result = await authClient.RefreshAsync(body.RefreshToken, body.DeviceId, ct);
            return result.Success ? Success(result.Token!) : MapFailure(result, "REFRESH_INVALID");
        })
        .WithName("RefreshToken")
        .WithSummary("刷新令牌")
        .AllowAnonymous();

        /// <summary>
        /// 登出：吊销该会话的刷新令牌（access 短时效自然过期）。尽力而为，即便上游失败也返回成功，
        /// 因移动端本地令牌无论如何都会清除。
        /// </summary>
        group.MapPost("/logout", async (
            LogoutRequest body,
            AuthClient authClient,
            CancellationToken ct) =>
        {
            if (!string.IsNullOrEmpty(body.RefreshToken))
            {
                await authClient.RevokeRefreshTokenAsync(body.RefreshToken, ct);
            }
            return Results.Ok(new { success = true });
        })
        .WithName("Logout")
        .WithSummary("登出（吊销刷新令牌）")
        .AllowAnonymous();
    }

    // 改动说明（2026-12-12）：移除 BFF 层手机号格式校验（原 IsChineseMobile/PhoneInvalid）。
    // 手机号格式与 E.164 归一的唯一权威是 Identity（libphonenumber-csharp 的 PhoneNumberHelper），
    // BFF 原先的 ^1[3-9]\d{9}$ 只认裸 11 位，而 Identity 返回/存储的是 +8613800138000，
    // 两边口径不一致会让「更换手机号 → 验证原手机号 → 发送验证码」必然 400 PHONE_INVALID。
    // 现由 Identity 校验并把「手机号格式不正确」作为 message 透传，BFF 不再复制业务规则。

    /// <summary>构造成功响应（扁平结构，供移动端 request.ts 直接读 accessToken）</summary>
    private static IResult Success(AuthClient.TokenResult token) => Results.Ok(new
    {
        success = true,
        accessToken = token.Access_Token,
        refreshToken = token.Refresh_Token,
        expiresIn = token.Expires_In,
    });

    /// <summary>
    /// 把 Identity 失败映射为移动端错误码 + HTTP 状态。
    /// 改动说明：invalid_grant 可能来自密码错误、账号不可用、验证码错误等，据 error_description 细分，
    /// 避免一律 401 "手机号或密码错误" 掩盖真实原因（如禁用/上游故障）。
    /// </summary>
    private static IResult MapFailure(AuthResult result, string fallbackCode)
    {
        var (code, status) = result.Error switch
        {
            // 新版通用认证服务自定义错误码优先映射。
            "INVALID_CREDENTIALS" => ("INVALID_CREDENTIALS", 401),
            "SMS_INVALID" => ("SMS_INVALID", 401),
            "SMS_RATE_LIMITED" => ("SMS_RATE_LIMITED", 429),
            "ACCOUNT_LOCKED" => ("ACCOUNT_LOCKED", 423),
            "ACCOUNT_DISABLED" => ("ACCOUNT_DISABLED", 403),
            "PASSWORD_CHANGE_REQUIRED" => ("PASSWORD_CHANGE_REQUIRED", 403),
            "BACKEND_ACCOUNT_FORBIDDEN" or "CLIENT_CHANNEL_FORBIDDEN" => ("ACCOUNT_DISABLED", 403),
            "LOGIN_METHOD_NOT_ALLOWED" => ("LOGIN_METHOD_NOT_ALLOWED", 403),
            "invalid_grant" when (result.ErrorDescription ?? "").Contains("does not exist", StringComparison.OrdinalIgnoreCase)
                => ("USER_NOT_FOUND", 404),
            "invalid_grant" when (result.ErrorDescription ?? "").Contains("not available", StringComparison.OrdinalIgnoreCase)
                => ("ACCOUNT_DISABLED", 403),
            "invalid_grant" => (fallbackCode, 401),
            "UPSTREAM_ERROR" => ("UPSTREAM_ERROR", 502),
            _ => (fallbackCode, 401)
        };
        // 改动说明：把 Identity 英文 error_description 换成移动端可读中文——
        var message = code switch
        {
            "USER_NOT_FOUND" => "账户不存在，请先验证码方式登录注册",
            "INVALID_CREDENTIALS" when result.Error is "invalid_grant" or "INVALID_CREDENTIALS" => "手机号或密码错误",
            "SMS_INVALID" => "验证码无效或已过期",
            "ACCOUNT_LOCKED" => "账号已锁定，请稍后重试",
            "ACCOUNT_DISABLED" => result.ErrorDescription ?? "账号不可用",
            "PASSWORD_CHANGE_REQUIRED" => "首次登录需先修改初始密码",
            _ => result.ErrorDescription ?? "请求失败"
        };
        return Results.Json(new { success = false, code, message }, statusCode: status);
    }

    /// <summary>
    /// 第三方登录失败映射：bind_required 交给前端引导验证码登录；
    /// 未配置与平台不支持单独返回，前端提示"暂未开通"而不是笼统登录失败。
    /// </summary>
    private static IResult MapSocialFailure(AuthResult result)
    {
        var errorKey = result.Error ?? string.Empty;
        var desc = result.ErrorDescription ?? string.Empty;
        var (code, status, message) = (errorKey, desc) switch
        {
            ("PROVIDER_NOT_CONFIGURED", _) => ("PROVIDER_NOT_CONFIGURED", 503, "该登录方式暂未开通"),
            ("PROVIDER_CAPABILITY_UNSUPPORTED", _) or ("PROVIDER_NOT_SUPPORTED", _) or ("PROVIDER_NOT_FOUND", _) => ("UNSUPPORTED_PROVIDER", 400, "不支持的登录方式"),
            ("SOCIAL_INVALID_CODE", _) or ("invalid_social_code", _) => ("SOCIAL_CODE_INVALID", 401, "登录凭证无效或已过期"),
            ("PROVIDER_UPSTREAM_ERROR", _) or ("social_upstream_error", _) => ("UPSTREAM_ERROR", 502, "登录服务暂时不可用"),
            (_, "bind_required") => ("BIND_REQUIRED", 409, "请先登录并绑定该账号"),
            _ => ("SOCIAL_LOGIN_FAILED", 401, string.IsNullOrWhiteSpace(desc) ? "登录失败" : desc)
        };
        return Results.Json(new { success = false, code, message }, statusCode: status);
    }

    // ============ 参数 ============

    public record LoginRequest(string Username, string Password, string DeviceId);
    public record SmsLoginRequest(string Phone, string Code, string DeviceId);
    public record SocialLoginRequest(string Provider, string Code, string? DeviceId);
    public record SendCodeRequest(string Phone, string? Type);
    public record RefreshRequest(string RefreshToken, string DeviceId);
    public record LogoutRequest(string? RefreshToken);

    /// <summary>
    /// 绑定/更换手机号请求（2026-12-12），字段原样透传 Identity。
    /// mode=bind 用 Phone + Code；mode=change 用 OldPhone + OldCode + NewPhone + NewCode，
    /// 旧号丢失时改用 VerifyProvider + VerifyCode。
    /// </summary>
    public record BindPhoneRequest(
        string Mode,
        string? Phone,
        string? Code,
        string? OldPhone,
        string? OldCode,
        string? NewPhone,
        string? NewCode,
        string? VerifyProvider,
        string? VerifyCode);
}
