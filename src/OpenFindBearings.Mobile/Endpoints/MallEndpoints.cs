using System.Text.Json.Serialization;
using OpenFindBearings.Mobile.Services;

namespace OpenFindBearings.Mobile.Endpoints;

/// <summary>商城目录条目（BFF 透传 API /api/mall/items.items）</summary>
public record MallItemResponse(
    Guid Id, string Key, string Name, string Description, string Icon, int Category,
    int Price, int? OriginalPrice, bool Flashing, DateTime? FlashEnd,
    int? DurationHours, int Stock, int SoldCount, bool SoldOut, string? OwnerMerchantName,
    // 改动说明（v2.10.0 寻货置顶）：置顶对象类型透传（1=商品/2=需求），前端分节与定价单位据此区分
    int TargetKind = 1);

/// <summary>商城目录（含余额，供前端三态按钮）</summary>
public record MallCatalogResponse(
    List<MallItemResponse> Items,
    [property: JsonPropertyName("balance")] int Balance);

/// <summary>兑换结果（BFF 透传 API /api/mall/redeem）</summary>
public record MallRedeemResponse(Guid? OrderId, int PointsSpent, DateTime? PinnedUntil);

/// <summary>兑换订单条目（BFF 透传 API /api/mall/orders items）</summary>
public record MallOrderResponse(
    Guid Id, string ItemKey, string ItemName, int PointsSpent, int Status,
    string? Remark, DateTime CreatedAt, DateTime? FulfilledAt,
    // v2.4.0 实物礼品物流态（虚拟权益恒 0）
    int ShipStatus = 0, string? ShipTracking = null, DateTime? ShippedAt = null, DateTime? ReceivedAt = null);

/// <summary>权益目录（v3.1.0，BFF 透传 API /api/mall/benefits，匿名）</summary>
public record MallBenefitItem(
    Guid Id, string Key, string Name, string Description, string Icon, int Category, int Price,
    int? DurationHours, int? TargetKind, int Stock, int SoldCount, bool SoldOut);

/// <summary>权益详情（v3.0.0，BFF 透传 API /api/mall/benefits/{id}）</summary>
public record MallBenefitResponse(
    Guid Id, string Key, string Name, string Description, string Icon, int Kind, int IssuerType,
    int PointsPrice, int? DurationHours, int? TargetKind, int Stock, int SoldCount, bool Sellable);

/// <summary>兑换请求体（BFF → API）</summary>
public record MallRedeemRequest(Guid ItemId, Guid? TargetRef, string? RequestId, bool UseTreasury = false);

/// <summary>统一货架条目（v3.0.0，BFF 透传 API /api/mall/offers）</summary>
public record MallOfferResponse(
    Guid OfferId, int SourceType, Guid SourceId, int SellerType, int Kind, string Title, string? CoverImage,
    int PriceMode, decimal? CashPrice, int? PointsPrice, int? PointsDeductCap, int? Stock);

/// <summary>礼品兑换请求体（收货三件套必填，v2.4.0 托管扣款）</summary>
public record MallRedeemGiftRequest(Guid ItemId, string ReceiverName, string ReceiverPhone, string ReceiverAddress, string? RequestId, Guid? AddressId = null);

/// <summary>确认收货响应（结算入商家金库的分值）</summary>
public record MallConfirmResponse(int Settled);

/// <summary>商城货源流条目（v2.14.0 商城导购：BFF 透传 API /api/mall/feed items，供商品卡渲染）</summary>
/// <remarks>
/// 改动说明（v1.8.16 商家商品图）：追加 CoverImageUrl / MerchantImageUrls。
///   原记录没有这两个字段，反序列化时把 API 返回的商家实拍图直接丢弃，
///   商城卡片只能回退型号主图，商家上传的图在商城形同虚设。
/// </remarks>
/// <summary>商城商品详情里的商家摘要（v1.8.25）：商品页底部「店铺」入口所需</summary>
public record MallItemMerchant(
    Guid Id, string Name, string? LogoUrl, string? Grade, bool IsVerified, string? Phone);

/// <summary>
/// 商城商品详情（v1.8.25）：商家 x 商品维度单品；
/// Item 复用货源流卡片结构，另带商家摘要与型号/品牌描述。
/// </summary>
public record MallItemDetail(
    MallFeedItem Item, MallItemMerchant Merchant,
    string? BearingDescription, string? BrandDescription);

public record MallFeedItem(
    Guid Id, Guid MerchantId, string? MerchantName, string? MerchantGrade, bool MerchantIsVerified,
    Guid BearingId, string BearingPartNumber, string? BearingOldNumber, string? BearingTypeName,
    string? BrandName, string? Dimensions, string? Image3DUrl, string? Image2DUrl,
    string? PriceDescription, bool IsPriceVisible, decimal? NumericPrice,
    int SaleState, string? RestockEta,
    string? CoverImageUrl = null, List<string>? MerchantImageUrls = null,
    // 改动说明（2026-11-29 修复）：商品详情端点的 Item 是 API MerchantBearingDto，带库存描述/起订描述/商家备注；
    //   此前的透传记录没有这三个字段，反序列化时直接丢弃，商品详情页「库存 / 起订 / 商品说明」全部空白。货源流不返回，恒为 null
    string? StockDescription = null, string? MinOrderDescription = null, string? Remarks = null);

/// <summary>商城货源流查询参数（BFF 绑定查询串后透传 API）</summary>
public class MallFeedQuery
{
    public string? Keyword { get; set; }
    public Guid? BrandId { get; set; }
    public Guid? BearingTypeId { get; set; }
    public int? Category { get; set; }
    public decimal? MinInnerDiameter { get; set; }
    public decimal? MaxInnerDiameter { get; set; }
    public decimal? MinOuterDiameter { get; set; }
    public decimal? MaxOuterDiameter { get; set; }
    public decimal? MinWidth { get; set; }
    public decimal? MaxWidth { get; set; }
    public string? SortBy { get; set; }
    public string? SortOrder { get; set; }
    // 改动说明：分页字段改可空——[AsParameters] 把非空值类型当作必填，缺省即 400 空体
    public int? Page { get; set; }
    public int? PageSize { get; set; }
}

/// <summary>
/// 商城代理端点（/mobile/mall/*，v2.3.0 商城虚拟权益）
/// 代理 API /api/mall/*（目录/兑换/我的订单），供 Taro 商城 Tab 与商品管理置顶入口消费。
/// 兑换走 PostWithResultAsync 以透传 API 的业务失败原因（积分不足/越权/非在售）
/// </summary>
public static class MallEndpoints
{
    /// <summary>
    /// 注册商城代理路由（挂在 /mobile/mall 组下）
    /// </summary>
    public static void MapMallEndpoints(this RouteGroupBuilder group)
    {
        /// <summary>统一货架（v3.0.0）：跨轴承货源与商品目录，匿名可访问，无需登录</summary>
        group.MapGet("/offers", async (int? kind, int? sellerType, string? keyword, int? page, int? pageSize,
            ApiClient api, CancellationToken ct) =>
        {
            var p = page is > 0 ? page.Value : 1;
            var ps = pageSize is > 0 ? pageSize.Value : 20;
            var query = $"/api/mall/offers?page={p}&pageSize={ps}";
            if (kind.HasValue) query += $"&kind={kind.Value}";
            if (sellerType.HasValue) query += $"&sellerType={sellerType.Value}";
            if (!string.IsNullOrWhiteSpace(keyword)) query += $"&keyword={Uri.EscapeDataString(keyword.Trim())}";
            var result = await api.GetPagedAsync<MallOfferResponse>(query, ct);
            return result == null
                ? Results.Json(new { success = false, message = "货架加载失败" }, statusCode: 502)
                : Results.Ok(result);
        })
        .WithName("GetMallOffers")
        .WithSummary("统一货架")
        .AllowAnonymous();

        /// <summary>权益目录（v3.1.0）：可售权益与礼品，匿名可读，供商城权益 tab</summary>
        group.MapGet("/benefits", async (ApiClient api, CancellationToken ct) =>
        {
            var result = await api.GetAsync<List<MallBenefitItem>>("/api/mall/benefits", null, ct);
            return result == null
                ? Results.Json(new { success = false, message = "权益目录加载失败" }, statusCode: 502)
                : Results.Ok(result);
        })
        .WithName("GetMallBenefits")
        .WithSummary("权益目录")
        .AllowAnonymous();

        /// <summary>权益详情（v3.0.0）：服务类商品详情，匿名可读</summary>
        group.MapGet("/benefits/{id:guid}", async (Guid id, ApiClient api, CancellationToken ct) =>
        {
            var result = await api.GetAsync<MallBenefitResponse>($"/api/mall/benefits/{id}", null, ct);
            return result == null
                ? Results.Json(new { success = false, message = "权益加载失败" }, statusCode: 502)
                : Results.Ok(result);
        })
        .WithName("GetMallBenefit")
        .WithSummary("权益详情")
        .AllowAnonymous();

        /// <summary>商城目录（生效价/闪购态/库存态 + 当前余额）</summary>
        group.MapGet("/items", async (ApiClient api, HttpContext http, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();

            var result = await api.GetAsync<MallCatalogResponse>("/api/mall/items", token, ct);
            return result == null
                ? Results.Json(new { success = false, message = "商城目录加载失败" }, statusCode: 502)
                : Results.Ok(result);
        })
        .WithName("GetMallItems")
        .WithSummary("商城目录")
        .RequireAuthorization();

        /// <summary>积分兑换（失败原因原样透传，前端直接 toast）</summary>
        group.MapPost("/redeem", async (MallRedeemRequest req, ApiClient api, HttpContext http, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();

            var call = await api.PostWithResultAsync<MallRedeemResponse>(
                "/api/mall/redeem", new { itemId = req.ItemId, targetRef = req.TargetRef, requestId = req.RequestId, useTreasury = req.UseTreasury }, token, ct);
// 改动说明（v2.13.2 状态码一致性）：原无论上游何状态一律回 400（含 401/500），
            //   改 BffProxy.Result 保留上游状态码（建连失败→502），与其余代理一致
            if (!call.Success)
                return BffProxy.Result(call, "兑换失败，请稍后重试");
            return call.Data == null
                ? Results.Json(new { success = false, message = "兑换失败，请稍后重试" }, statusCode: 502)
                : Results.Ok(call.Data);
        })
        .WithName("RedeemMallItem")
        .WithSummary("积分兑换")
        .RequireAuthorization();

        /// <summary>我的兑换订单（分页透传）</summary>
        group.MapGet("/orders", async (int? page, int? pageSize, ApiClient api, HttpContext http, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();

            var p = page is > 0 ? page.Value : 1;
            var ps = pageSize is > 0 ? pageSize.Value : 20;
            var result = await api.GetPagedAsync<MallOrderResponse>($"/api/mall/orders?page={p}&pageSize={ps}", token, ct);
            return result == null
                ? Results.Json(new { success = false, message = "订单加载失败" }, statusCode: 502)
                : Results.Ok(result);
        })
        .WithName("GetMallOrders")
        .WithSummary("我的兑换订单")
        .RequireAuthorization();

        /// <summary>实物礼品兑换（v2.4.0 托管扣款；失败原因透传）</summary>
        group.MapPost("/redeem-gift", async (MallRedeemGiftRequest req, ApiClient api, HttpContext http, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var call = await api.PostWithResultAsync<MallRedeemResponse>("/api/mall/redeem-gift",
                new { itemId = req.ItemId, receiverName = req.ReceiverName, receiverPhone = req.ReceiverPhone, receiverAddress = req.ReceiverAddress, requestId = req.RequestId, addressId = req.AddressId }, token, ct);
            // 改动说明（v2.13.2 状态码一致性）：同 /redeem，保留上游状态码
            if (!call.Success)
                return BffProxy.Result(call, "兑换失败");
            return call.Data == null
                ? Results.Json(new { success = false, message = "兑换失败" }, statusCode: 502)
                : Results.Ok(call.Data);
        })
        .WithName("RedeemMallGiftProxy")
        .WithSummary("礼品兑换")
        .RequireAuthorization();

        /// <summary>确认收货（买家；触发商家金库结算）</summary>
        group.MapPost("/orders/{id}/confirm-receipt", async (Guid id, ApiClient api, HttpContext http, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var call = await api.PostWithResultAsync<MallConfirmResponse>($"/api/mall/orders/{id}/confirm-receipt", new { }, token, ct);
            // 改动说明（v2.13.2 状态码一致性）：失败保留上游状态码（原强制 400）
            return call.Success
                ? Results.Ok(new { success = true, settled = call.Data?.Settled ?? 0 })
                : BffProxy.Result(call, "操作失败");
        })
.WithName("ConfirmMallReceiptProxy")
        .WithSummary("确认收货")
        .RequireAuthorization();

        /// <summary>商城货源流（v2.14.0 商城导购）：全站在售货源分页，匿名可访问（带 token 时透传登录态）</summary>
        group.MapGet("/feed", async (
            [AsParameters] MallFeedQuery q, ApiClient api, HttpContext http, CancellationToken ct) =>
        {
            var token = GetToken(http);
            var path = BuildFeedQueryString(q);
            // 改动说明：原实现把上游失败（404/500/反序列化异常）兜底成 200 空列表，前端只看到「暂无货源」，
            // 真实故障被掩盖（测试服商城全空即由此而来）。改为走带结果的调用，失败时透传上游状态码与原因。
            var call = await api.GetWithResultAsync<ApiClient.PagedResult<MallFeedItem>>(path, token, ct);
            if (!call.Success)
                return BffProxy.Result(call, "商城货源加载失败，请稍后重试");
            return call.Data == null
                ? Results.Json(new { success = false, message = "商城货源响应解析失败" }, statusCode: 502)
                : Results.Ok(call.Data);
        })
        .WithName("GetMallFeed")
        .WithSummary("商城货源流")
        .AllowAnonymous();

        /// <summary>商城商品详情（v1.8.25）：匿名可访问，透传 API /api/mall/items/{id}</summary>
        group.MapGet("/items/{id:guid}", async (
            Guid id, ApiClient api, HttpContext http, CancellationToken ct) =>
        {
            var call = await api.GetWithResultAsync<MallItemDetail>($"/api/mall/items/{id}", GetToken(http), ct);
            if (!call.Success)
                return BffProxy.Result(call, "商品详情加载失败，请稍后重试");
            return call.Data == null
                ? Results.Json(new { success = false, message = "商品详情响应解析失败" }, statusCode: 502)
                : Results.Ok(call.Data);
        })
        .WithName("GetMallItemDetail")
        .WithSummary("商城商品详情")
        .AllowAnonymous();
    }

    /// <summary>组装货源流查询串（透传 API /api/mall/feed 的过滤/排序/分页参数）</summary>
    private static string BuildFeedQueryString(MallFeedQuery q)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(q.Keyword)) parts.Add($"keyword={Uri.EscapeDataString(q.Keyword)}");
        if (q.BrandId.HasValue) parts.Add($"brandId={q.BrandId.Value}");
        if (q.BearingTypeId.HasValue) parts.Add($"bearingTypeId={q.BearingTypeId.Value}");
        if (q.Category.HasValue) parts.Add($"category={q.Category.Value}");
        if (q.MinInnerDiameter.HasValue) parts.Add($"minInnerDiameter={q.MinInnerDiameter.Value}");
        if (q.MaxInnerDiameter.HasValue) parts.Add($"maxInnerDiameter={q.MaxInnerDiameter.Value}");
        if (q.MinOuterDiameter.HasValue) parts.Add($"minOuterDiameter={q.MinOuterDiameter.Value}");
        if (q.MaxOuterDiameter.HasValue) parts.Add($"maxOuterDiameter={q.MaxOuterDiameter.Value}");
        if (q.MinWidth.HasValue) parts.Add($"minWidth={q.MinWidth.Value}");
        if (q.MaxWidth.HasValue) parts.Add($"maxWidth={q.MaxWidth.Value}");
        if (!string.IsNullOrWhiteSpace(q.SortBy)) parts.Add($"sortBy={Uri.EscapeDataString(q.SortBy)}");
        if (!string.IsNullOrWhiteSpace(q.SortOrder)) parts.Add($"sortOrder={Uri.EscapeDataString(q.SortOrder)}");
        parts.Add($"page={q.Page ?? 1}");
        parts.Add($"pageSize={q.PageSize ?? 20}");
        return "/api/mall/feed?" + string.Join("&", parts);
    }

/// <summary>取用户 access token（委托 BffProxy.Token；改动说明 v2.13.2 统一含 claim 校验）</summary>
    private static string? GetToken(HttpContext http) => BffProxy.Token(http);
}