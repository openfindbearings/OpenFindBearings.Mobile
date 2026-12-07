using System.Text.Json.Nodes;
using OpenFindBearings.Mobile.Services;

namespace OpenFindBearings.Mobile.Endpoints;

/// <summary>
/// 评价系统代理端点（v1.0.0）：商家评价列表（匿名）、提交评价、待评价、我提交的、举报。
/// 挂在 /mobile 组下，路径与业务 API 对齐；公开读取匿名透传，写操作缺 token 一律 401。
/// </summary>
public static class ReviewEndpoints
{
    /// <summary>注册评价相关端点</summary>
    public static void MapReviewEndpoints(this RouteGroupBuilder mobile)
    {
        /// <summary>商家已发布评价列表（匿名可读）</summary>
        mobile.MapGet("/merchants/{id}/reviews", async (
            string id,
            int? page,
            int? pageSize,
            ApiClient api,
            CancellationToken ct) =>
        {
            var query = $"?page={(page is null or <= 0 ? 1 : page)}&pageSize={(pageSize is null or <= 0 ? 20 : pageSize)}";
            var result = await api.GetWithResultAsync<JsonNode>($"/api/merchants/{id}/reviews{query}", null, ct);
            return BffProxy.Result(result, "评价列表加载失败");
        })
        .WithName("GetMerchantReviews")
        .WithSummary("商家评价列表");

        /// <summary>提交评价（成交回执后）</summary>
        mobile.MapPost("/sourcing/demands/{id}/reviews", async (
            string id,
            SubmitReviewRequest body,
            ApiClient api,
            HttpContext http,
            CancellationToken ct) =>
        {
            var token = BffProxy.Token(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();

            var result = await api.PostWithResultAsync<JsonNode>(
                $"/api/sourcing/demands/{id}/reviews", body, token, ct);
            return BffProxy.Result(result, "评价提交失败");
        })
        .WithName("SubmitReview")
        .WithSummary("提交评价")
        .WithDescription("rating 1~5；tags 取自固定标签集；内容经机审，高危词直接拒绝");

        /// <summary>我的待评价（已成交未评价）</summary>
        mobile.MapGet("/me/pending-reviews", async (
            ApiClient api,
            HttpContext http,
            CancellationToken ct) =>
        {
            var token = BffProxy.Token(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();

            var result = await api.GetWithResultAsync<JsonNode>("/api/sourcing/my/pending-reviews", token, ct);
            return BffProxy.Result(result, "待评价加载失败");
        })
        .WithName("GetMyPendingReviews")
        .WithSummary("我的待评价");

        /// <summary>我提交的评价（含待审与驳回）</summary>
        mobile.MapGet("/me/reviews", async (
            int? page,
            int? pageSize,
            ApiClient api,
            HttpContext http,
            CancellationToken ct) =>
        {
            var token = BffProxy.Token(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();

            var query = $"?page={(page is null or <= 0 ? 1 : page)}&pageSize={(pageSize is null or <= 0 ? 20 : pageSize)}";
            var result = await api.GetWithResultAsync<JsonNode>($"/api/me/reviews{query}", token, ct);
            return BffProxy.Result(result, "我的评价加载失败");
        })
        .WithName("GetMyReviews")
        .WithSummary("我提交的评价");

        /// <summary>举报评价</summary>
        mobile.MapPost("/reviews/{id}/report", async (
            string id,
            ReportReviewRequest body,
            ApiClient api,
            HttpContext http,
            CancellationToken ct) =>
        {
            var token = BffProxy.Token(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();

            var result = await api.PostWithResultAsync<JsonNode>(
                $"/api/reviews/{id}/report", body, token, ct);
            return BffProxy.Result(result, "举报提交失败");
        })
        .WithName("ReportReview")
        .WithSummary("举报评价");

        /// <summary>商家回复评价（v1.0.0 评价回复）：透传 X-Merchant-Id 当前商户上下文</summary>
        mobile.MapPost("/merchant/reviews/{id}/reply", async (
            string id,
            ReplyReviewRequest body,
            ApiClient api,
            HttpContext http,
            CancellationToken ct) =>
        {
            var token = BffProxy.Token(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();

            var result = await api.PostWithResultAsync<JsonNode>(
                $"/api/merchant/reviews/{id}/reply", body, token, ct);
            return BffProxy.Result(result, "回复失败");
        })
        .WithName("ReplyReview")
        .WithSummary("商家回复评价")
        .WithDescription("仅评价所属商户的在职成员可回复；回复公开显示，可覆盖修改");
    }
}

/// <summary>提交评价请求体（BFF 契约）</summary>
public record SubmitReviewRequest(int Rating, List<string>? Tags, string? Content, bool IsAnonymous = true);

/// <summary>举报请求体（BFF 契约）</summary>
public record ReportReviewRequest(int ReasonType, string? Reason);

/// <summary>商家回复评价请求体（BFF 契约）</summary>
public record ReplyReviewRequest(string? Content);