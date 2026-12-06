using System.Security.Claims;
using OpenFindBearings.Mobile.Services;

namespace OpenFindBearings.Mobile.Endpoints;

/// <summary>
/// 用户资料端点
/// 聚合 Identity 用户信息 + API 业务数据（收藏/关注等）
/// </summary>
public static class ProfileEndpoints
{
    public static void MapProfileEndpoints(this RouteGroupBuilder group)
    {
        // v3.1.0 我的权益：已购权益卡（置顶卡等）
        MapMyBenefits(group);

        // v3.3.0 收货地址簿：CRUD 与默认地址
        MapAddresses(group);

        /// <summary>
        /// 我的页角标汇总（v3.2.1）：生效中权益数 + 待发货订单数，透传 API /api/me/summary。
        /// </summary>
        group.MapGet("/summary", async (ApiClient api, HttpContext http, CancellationToken ct) =>
        {
            var token = GetAccessToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var result = await api.GetAsync<MySummaryDto>("/api/me/summary", token, ct);
            return Results.Ok(result);
        })
        .WithName("GetMySummaryProxy")
        .WithSummary("我的页角标汇总");

        /// <summary>
        /// 获取用户资料（聚合 Identity 基本信息 + API 业务资料）。
        /// 改动说明：原实现只取 Identity 且因包装未解包恒空；现聚合 API /api/me/profile
        /// 的 nickname/avatar/职业/公司/行业/商家绑定与收藏关注计数，供"我的/个人信息"页消费。
        /// </summary>
        group.MapGet("/profile", async (
            HttpContext http,
            AuthClient authClient,
            ApiClient api,
            CancellationToken ct) =>
        {
            var accessToken = GetAccessToken(http);
            if (string.IsNullOrEmpty(accessToken))
                return Results.Unauthorized();

            // 改动说明：核心身份字段（用户名/手机号/sub）直接读 access token claims——
            // BFF 已启用 JwtBearer 验证，http.User 即有；不再依赖 Identity /me 那一跳，
            // 上游 401/竞态不会再产生"已登录用户"空资料（此前双 null 回 401 的补丁一并撤销）。
            // 扩展字段（昵称/isActive/注册时间/业务资料）best-effort 合并，失败留空由
            // 页面下次进入时懒加载补齐（Taro my 页 didShow 会重拉 profile）
            string Claim(params string[] types) => types
                .Select(t => http.User.FindFirst(t)?.Value)
                .FirstOrDefault(v => !string.IsNullOrEmpty(v)) ?? "";
            var claimUserName = Claim(ClaimTypes.Name, "preferred_username", "name");
            var claimPhone = Claim("phone_number");
            var claimSub = Claim(ClaimTypes.NameIdentifier, "sub");
            // claims 为空 = 令牌缺失/已过期（JwtBearer 未通过验证），回真 401 触发客户端刷新重放，
            // 不能再返回 200 空资料（否则客户端永不刷新，登录态被误判丢失）
            if (string.IsNullOrEmpty(claimSub))
                return Results.Unauthorized();

            // Identity：登录账号信息（用户名/手机号/昵称）
            var userInfo = await authClient.GetUserInfoAsync(accessToken, ct);
            // API 业务库：资料扩展字段与统计（未 JIT 建号时可能为 null）
            var biz = await api.GetAsync<BizProfile>("/api/me/profile", accessToken, ct);

            return Results.Ok(new UserProfile
            {
                Id = claimSub.Length > 0 ? claimSub : (userInfo?.Id ?? biz?.Id.ToString() ?? ""),
                UserName = claimUserName.Length > 0 ? claimUserName : (userInfo?.UserName ?? ""),
                PhoneNumber = claimPhone.Length > 0 ? claimPhone : (userInfo?.PhoneNumber ?? ""),
                Nickname = userInfo?.Nickname ?? biz?.Nickname,
                Avatar = biz?.Avatar,
                Occupation = biz?.Occupation,
                CompanyName = biz?.CompanyName,
                Industry = biz?.Industry,
                // 改动说明：不再透传 MerchantId/MerchantName——API 已废弃并移除 User.MerchantId 单值列，
                //   商户信息改由成员表接口单独获取
                // 改动说明（v1.8.26）：下发默认商户，供移动端商户 Tab 直达与多设备一致
                DefaultMerchantId = biz?.DefaultMerchantId,
                // 改动说明（v1.9.0）：下发我的页快捷卡片；null 表示从未设置，前端用默认组合
                MyGridKeys = biz?.MyGridKeys,
                FavoriteCount = biz?.FavoriteCount ?? 0,
                FollowCount = biz?.FollowCount ?? 0,
                IsActive = userInfo?.IsActive ?? true,
                CreatedAt = userInfo?.CreatedAt ?? "",
                LastLoginAt = userInfo?.LastLoginAt ?? "",
            });
        })
        .WithName("GetProfile")
        .WithSummary("获取用户资料");

        /// <summary>
        /// 设置默认商户（v1.8.26）：透传 API /api/me/default-merchant，仅允许自己为在职成员的商户。
        /// </summary>
        group.MapPut("/default-merchant", async (
            SetDefaultMerchantBody body,
            ApiClient api,
            HttpContext http,
            CancellationToken ct) =>
        {
            var token = GetAccessToken(http);
            if (string.IsNullOrEmpty(token))
                return Results.Unauthorized();

            var call = await api.PutWithResultAsync<object>("/api/me/default-merchant", body, token, ct);
            return call.Success
                ? Results.Ok(new { success = true, defaultMerchantId = body.MerchantId })
                : BffProxy.Result(call, "设置默认商户失败");
        })
        .WithName("SetDefaultMerchant")
        .WithSummary("设置默认商户");

        /// <summary>
        /// 保存我的页快捷卡片（v1.9.0）：透传 API /api/me/my-grid-keys。
        /// 最多 7 个功能键，空列表表示清空（我的页只留「全部功能」）。
        /// </summary>
        group.MapPut("/my-grid-keys", async (
            SetMyGridKeysBody body,
            ApiClient api,
            HttpContext http,
            CancellationToken ct) =>
        {
            var token = GetAccessToken(http);
            if (string.IsNullOrEmpty(token))
                return Results.Unauthorized();

            var call = await api.PutWithResultAsync<MyGridKeysResult>("/api/me/my-grid-keys", body, token, ct);
            return call.Success
                ? Results.Ok(new { success = true, myGridKeys = call.Data?.MyGridKeys ?? body.Keys ?? new List<string>() })
                : BffProxy.Result(call, "保存快捷卡片失败");
        })
        .WithName("SetMyGridKeys")
        .WithSummary("保存我的页快捷卡片");
        /// <summary>
        /// 设置/修改登录密码（代理 Identity /api/account/me/change-password，透传用户令牌）。
        /// 改动说明（验证码改密）：验证方式改为短信验证码 verifyCode（Identity type=reset_password），
        /// currentPassword 已不被 Identity API 端读取（仅旧包仍可能带上，透传无害）
        /// </summary>
        group.MapPost("/profile/change-password", async (
            HttpContext http,
            AuthClient authClient,
            ChangePasswordRequest body,
            CancellationToken ct) =>
        {
            var accessToken = GetAccessToken(http);
            if (string.IsNullOrEmpty(accessToken))
                return Results.Unauthorized();

            var (ok, message) = await authClient.ChangePasswordAsync(
                accessToken, body.VerifyCode ?? "", body.NewPassword, body.ConfirmNewPassword, ct);
            return ok
                ? Results.Ok(new { success = true })
                : Results.Json(new { success = false, code = "CHANGE_PASSWORD_FAILED", message = message ?? "修改密码失败" }, statusCode: 400);
        })
        .WithName("ChangePassword")
        .WithSummary("设置/修改登录密码");

        /// <summary>
        /// 我的收藏轴承。
        /// 改动说明：①补 401 门槛（原缺 token 静默回空页，登录态误判）；
        /// ②DTO 改嵌套形状对齐 API FavoriteBearingDto {id,createdAt,bearing:{...}}
        /// （原平铺定义反序列化必抛被吞→列表恒空）。
        /// </summary>
        group.MapGet("/favorites", async (
            HttpContext http,
            ApiClient api,
            [AsParameters] PageQuery query,
            CancellationToken ct) =>
        {
            var accessToken = GetAccessToken(http);
            if (string.IsNullOrEmpty(accessToken))
                return Results.Unauthorized();

            var path = $"/api/me/favorites/bearings?page={query.Page ?? 1}&pageSize={query.PageSize ?? 20}";
            var result = await api.GetPagedAsync<FavoriteBearing>(path, accessToken, ct);
            return Results.Ok(result ?? new ApiClient.PagedResult<FavoriteBearing>([], 0, 1, 20));
        })
        .WithName("GetFavorites")
        .WithSummary("我的收藏轴承");

        /// <summary>
        /// 我的关注商家（401 门槛与嵌套 DTO 修复同上）
        /// </summary>
        group.MapGet("/followed", async (
            HttpContext http,
            ApiClient api,
            [AsParameters] PageQuery query,
            CancellationToken ct) =>
        {
            var accessToken = GetAccessToken(http);
            if (string.IsNullOrEmpty(accessToken))
                return Results.Unauthorized();

            var path = $"/api/me/follows/merchants?page={query.Page ?? 1}&pageSize={query.PageSize ?? 20}";
            var result = await api.GetPagedAsync<FollowedMerchant>(path, accessToken, ct);
            return Results.Ok(result ?? new ApiClient.PagedResult<FollowedMerchant>([], 0, 1, 20));
        })
        .WithName("GetFollows")
        .WithSummary("我的关注商家");
    }

    // ============ 工具 ============

    /// <summary>我的权益分页（v3.1.0，透传 API /api/me/benefits）</summary>
    /// <summary>
    /// 收货地址簿（v3.3.0）：列表 / 新增 / 编辑 / 删除 / 设默认，透传 API /api/me/addresses。
    /// </summary>
    private static void MapAddresses(RouteGroupBuilder group)
    {
        group.MapGet("/addresses", async (ApiClient api, HttpContext http, CancellationToken ct) =>
        {
            var token = GetAccessToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var list = await api.GetAsync<List<AddressItem>>("/api/me/addresses", token, ct);
            return Results.Ok(list ?? new List<AddressItem>());
        })
        .WithName("GetMyAddressesProxy")
        .WithSummary("我的收货地址");

        group.MapPost("/addresses", async (AddressRequest body, ApiClient api, HttpContext http, CancellationToken ct) =>
        {
            var token = GetAccessToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var call = await api.PostWithResultAsync<AddressSaveResult>("/api/me/addresses", body, token, ct);
            return call.Success && call.Data != null ? Results.Ok(call.Data) : BffProxy.Result(call, "保存失败");
        })
        .WithName("CreateMyAddressProxy")
        .WithSummary("新增收货地址");

        group.MapPut("/addresses/{id:guid}", async (Guid id, AddressRequest body, ApiClient api, HttpContext http, CancellationToken ct) =>
        {
            var token = GetAccessToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var call = await api.PutWithResultAsync<AddressSaveResult>($"/api/me/addresses/{id}", body, token, ct);
            return call.Success && call.Data != null ? Results.Ok(call.Data) : BffProxy.Result(call, "保存失败");
        })
        .WithName("UpdateMyAddressProxy")
        .WithSummary("编辑收货地址");

        group.MapDelete("/addresses/{id:guid}", async (Guid id, ApiClient api, HttpContext http, CancellationToken ct) =>
        {
            var token = GetAccessToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var ok = await api.DeleteVoidAsync($"/api/me/addresses/{id}", token, ct);
            return ok ? Results.Ok(new { success = true }) : Results.Json(new { success = false, message = "删除失败" }, statusCode: 400);
        })
        .WithName("DeleteMyAddressProxy")
        .WithSummary("删除收货地址");

        group.MapPut("/addresses/{id:guid}/default", async (Guid id, ApiClient api, HttpContext http, CancellationToken ct) =>
        {
            var token = GetAccessToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var call = await api.PutWithResultAsync<AddressSaveResult>($"/api/me/addresses/{id}/default", new { }, token, ct);
            return call.Success ? Results.Ok(new { success = true }) : BffProxy.Result(call, "设置失败");
        })
        .WithName("SetDefaultMyAddressProxy")
        .WithSummary("设为默认地址");
    }

    private static void MapMyBenefits(RouteGroupBuilder group)
    {
        group.MapGet("/benefits", async (int? status, int? page, int? pageSize,
            ApiClient api, HttpContext http, CancellationToken ct) =>
        {
            var token = GetAccessToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();

            var p = page is > 0 ? page.Value : 1;
            var ps = pageSize is > 0 ? pageSize.Value : 20;
            var query = $"/api/me/benefits?page={p}&pageSize={ps}";
            if (status.HasValue) query += $"&status={status.Value}";

            var result = await api.GetPagedAsync<MyBenefitItem>(query, token, ct);
            return result == null
                ? Results.Json(new { success = false, message = "权益加载失败" }, statusCode: 502)
                : Results.Ok(result);
        })
        .WithName("GetMyBenefits")
        .WithSummary("我的权益")
        .RequireAuthorization();
    }

    /// <summary>已购权益卡条目（BFF 透传 API /api/me/benefits items）</summary>
    public record MyBenefitItem(
        Guid Id, Guid ProductId, string Name, string BenefitType, Guid? TargetRef,
        DateTime? StartAt, DateTime? EndAt, int Status, int? RemainingCount);

    private static string? GetAccessToken(HttpContext http)
    {
        // 改动说明：与 MeEndpoints.GetToken 同规则——JwtBearer 未通过验证（无 NameIdentifier
        // claim，即令牌缺失/过期/非法）一律视为无令牌返回 null，让端点回 401 触发客户端
        // 刷新重放，杜绝过期令牌透传后上游 401 被吞成 200 空数据
        if (string.IsNullOrEmpty(http.User.FindFirst(ClaimTypes.NameIdentifier)?.Value))
            return null;
        return http.Request.Headers.Authorization
            .FirstOrDefault()?.Replace("Bearer ", "");
    }

    // ============ 参数 ============

    /// <summary>
    /// 修改密码请求（currentPassword 允许为空：无密码账号首次设置，见 ChangePassword 端点说明）。
    /// </summary>
    public record ChangePasswordRequest(string? CurrentPassword, string NewPassword, string ConfirmNewPassword, string? VerifyCode);

    public class PageQuery
    {
        // 改动说明：分页字段改可空——[AsParameters] 把非空值类型当作必填，缺省会返回 400 空体；
        //   可空后由各调用处兜底第 1 页、20 条
        public int? Page { get; set; }
        public int? PageSize { get; set; }
    }

    // ============ DTO ============

    /// <summary>设置默认商户请求体（v1.8.26）</summary>
    public record SetDefaultMerchantBody(Guid MerchantId);

    /// <summary>BFF 聚合后的用户资料（Identity 账号信息 + API 业务资料）</summary>
    public class UserProfile
    {
        public string Id { get; set; } = "";
        public string UserName { get; set; } = "";
        public string PhoneNumber { get; set; } = "";
        public string? Nickname { get; set; }
        public string? Avatar { get; set; }
        public int? Occupation { get; set; }
        public string? CompanyName { get; set; }
        public string? Industry { get; set; }
        public Guid? DefaultMerchantId { get; set; }
        /// <summary>我的页快捷卡片（v1.9.0）：null 表示从未设置，空数组表示用户清空</summary>
        public List<string>? MyGridKeys { get; set; }
        public int FavoriteCount { get; set; }
        public int FollowCount { get; set; }
        public bool IsActive { get; set; }
        public string CreatedAt { get; set; } = "";
        public string LastLoginAt { get; set; } = "";
    }

    /// <summary>API GET /api/me/profile 的 UserDto 中本代理需要的字段子集（大小写不敏感映射）。
    /// Occupation 为枚举且 API 未配置 JsonStringEnumConverter，按数字序列化，故用 int?。</summary>
    public record BizProfile(
        Guid Id,
        string? Nickname,
        string? Avatar,
        int? Occupation,
        string? CompanyName,
        string? Industry,
        Guid? DefaultMerchantId,
        int FavoriteCount,
        int FollowCount,
        List<string>? MyGridKeys);

    /// <summary>保存快捷卡片请求体（v1.9.0）</summary>
    public record SetMyGridKeysBody(List<string>? Keys);

    /// <summary>API PUT /api/me/my-grid-keys 的返回数据（v1.9.0）</summary>
    public record MyGridKeysResult(List<string>? MyGridKeys);

    /// <summary>轴承摘要（收藏列表内嵌）。改动说明（v2.12.0）：补 3D/2D 图 URL——收藏行显示轴承真图（3D 优先）</summary>
    public record BearingBrief(Guid Id, string PartNumber, string? BrandName, string? BearingType, string? Image3DUrl, string? Image2DUrl);

    /// <summary>商家摘要（关注列表内嵌）。改动说明（v2.12.0）：补 LogoUrl——API 早已输出、本 record 漏映射致关注行恒显默认图标</summary>
    public record MerchantBrief(Guid Id, string Name, string? CompanyName, bool IsVerified, string? LogoUrl);

    // 改动说明：收藏/关注项改为与 API FavoriteBearingDto/FollowedMerchantDto 一致的嵌套形状
    // {id, createdAt, bearing|merchant:{...}}，原平铺定义与响应不匹配导致列表恒空。
    public record FavoriteBearing(Guid Id, DateTime CreatedAt, BearingBrief Bearing);
    public record FollowedMerchant(Guid Id, DateTime CreatedAt, MerchantBrief Merchant);

    /// <summary>我的页角标汇总（v3.2.1）：生效中权益数 + 待发货订单数</summary>
    public record MySummaryDto(int BenefitCount, int PendingShipCount);

    /// <summary>收货地址请求体（v3.3.0）</summary>
    public record AddressRequest(string ReceiverName, string Phone, string? Province, string? City, string? District, string Detail, bool IsDefault);

    /// <summary>收货地址条目（v3.3.0）</summary>
    public record AddressItem(Guid Id, string ReceiverName, string Phone, string? Province, string? City, string? District, string Detail, string FullAddress, bool IsDefault);

    /// <summary>地址保存结果（v3.3.0）</summary>
    public record AddressSaveResult(Guid Id);
}
