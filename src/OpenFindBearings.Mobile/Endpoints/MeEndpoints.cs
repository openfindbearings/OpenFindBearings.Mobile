using OpenFindBearings.Mobile.Services;

namespace OpenFindBearings.Mobile.Endpoints;

/// <summary>
/// "我"的写操作代理端点（/mobile/me/*）：收藏、关注、浏览历史、资料编辑。
/// 统一模式：从入站 Authorization 头取用户 access token，透传给业务 API 的 /api/me/*；
/// 缺 token 一律 401（不静默回空数据）。写操作返回 {success}，查询返回 API 原数据结构。
/// </summary>
public static class MeEndpoints
{
    public static void MapMeEndpoints(this RouteGroupBuilder group)
    {
        // ============ 收藏轴承 ============

        /// <summary>收藏某轴承（已收藏时 API 返回 400，代理如实透出 success:false）</summary>
        group.MapPost("/favorites/{bearingId}", async (
            string bearingId, HttpContext http, ApiClient api, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var ok = await api.PostVoidAsync($"/api/me/favorites/bearings/{bearingId}", token, ct);
            return ok
                ? Results.Ok(new { success = true, message = "收藏成功" })
                : Results.Ok(new { success = false, message = "收藏失败或已收藏过" });
        })
        .WithName("FavoriteBearing")
        .WithSummary("收藏轴承");

        /// <summary>取消收藏</summary>
        group.MapDelete("/favorites/{bearingId}", async (
            string bearingId, HttpContext http, ApiClient api, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var ok = await api.DeleteVoidAsync($"/api/me/favorites/bearings/{bearingId}", token, ct);
            return Results.Ok(new { success = ok, message = ok ? "已取消收藏" : "取消失败" });
        })
        .WithName("UnfavoriteBearing")
        .WithSummary("取消收藏轴承");

        /// <summary>查询是否已收藏（详情页红心状态回显）</summary>
        group.MapGet("/favorites/{bearingId}/check", async (
            string bearingId, HttpContext http, ApiClient api, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var data = await api.GetAsync<CheckFavorited>($"/api/me/favorites/bearings/{bearingId}/check", token, ct);
            return Results.Ok(new { isFavorited = data?.IsFavorited ?? false });
        })
        .WithName("CheckFavorite")
        .WithSummary("查询轴承收藏状态");

        // ============ 关注商家 ============

        /// <summary>关注某商家</summary>
        group.MapPost("/follows/{merchantId}", async (
            string merchantId, HttpContext http, ApiClient api, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            // 改动说明：原 PostVoidAsync 只回 bool，把上游的具体原因（已关注过该商家 / 不能关注自己的商户）
            //   吞成统一文案「关注失败或已关注过」；改走带结果透传的方法，把 API 的 detail 原样转给前端
            var r = await api.PostWithResultAsync<object>($"/api/me/follows/merchants/{merchantId}", new { }, token, ct);
            return r.Success
                ? Results.Ok(new { success = true, message = "关注成功" })
                : Results.Ok(new
                {
                    success = false,
                    message = r.ErrorText ?? "关注失败，请稍后重试",
                    code = r.ErrorCode
                });
        })
        .WithName("FollowMerchant")
        .WithSummary("关注商家");

        /// <summary>取消关注</summary>
        group.MapDelete("/follows/{merchantId}", async (
            string merchantId, HttpContext http, ApiClient api, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            // 改动说明：同关注——取关也改为透传上游失败原因，不再统一回「取消失败」
            var r = await api.DeleteWithResultAsync<object>($"/api/me/follows/merchants/{merchantId}", token, ct);
            return Results.Ok(new
            {
                success = r.Success,
                message = r.Success ? "已取消关注" : (r.ErrorText ?? "取消失败，请稍后重试")
            });
        })
        .WithName("UnfollowMerchant")
        .WithSummary("取消关注商家");

        /// <summary>查询是否已关注</summary>
        group.MapGet("/follows/{merchantId}/check", async (
            string merchantId, HttpContext http, ApiClient api, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var data = await api.GetAsync<CheckFollowed>($"/api/me/follows/merchants/{merchantId}/check", token, ct);
            return Results.Ok(new { isFollowed = data?.IsFollowed ?? false });
        })
        .WithName("CheckFollow")
        .WithSummary("查询商家关注状态");

        // ============ 浏览历史 ============

        /// <summary>轴承浏览历史（分页）</summary>
    group.MapGet("/history/bearings", async (
        HttpContext http, ApiClient api, [AsParameters] ProfileEndpoints.PageQuery query, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var path = $"/api/me/history/bearings?page={query.Page ?? 1}&pageSize={query.PageSize ?? 20}";
            var result = await api.GetPagedAsync<BearingHistoryItem>(path, token, ct);
            return Results.Ok(result ?? new ApiClient.PagedResult<BearingHistoryItem>([], 0, 1, 20));
        })
        .WithName("GetBearingHistory")
        .WithSummary("轴承浏览历史");

        /// <summary>商家浏览历史（分页）</summary>
    group.MapGet("/history/merchants", async (
        HttpContext http, ApiClient api, [AsParameters] ProfileEndpoints.PageQuery query, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var path = $"/api/me/history/merchants?page={query.Page ?? 1}&pageSize={query.PageSize ?? 20}";
            var result = await api.GetPagedAsync<MerchantHistoryItem>(path, token, ct);
            return Results.Ok(result ?? new ApiClient.PagedResult<MerchantHistoryItem>([], 0, 1, 20));
        })
        .WithName("GetMerchantHistory")
        .WithSummary("商家浏览历史");

        /// <summary>上报轴承浏览（详情页进入时前端自动调用）</summary>
        group.MapPost("/history/bearings/{bearingId}", async (
            string bearingId, HttpContext http, ApiClient api, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            await api.PostVoidAsync($"/api/me/history/bearings/{bearingId}", token, ct);
            // 上报属尽力而为，不向前端报错
            return Results.Ok(new { success = true });
        })
        .WithName("RecordBearingView")
        .WithSummary("上报轴承浏览");

        /// <summary>上报商家浏览</summary>
        group.MapPost("/history/merchants/{merchantId}", async (
            string merchantId, HttpContext http, ApiClient api, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            await api.PostVoidAsync($"/api/me/history/merchants/{merchantId}", token, ct);
            return Results.Ok(new { success = true });
        })
        .WithName("RecordMerchantView")
        .WithSummary("上报商家浏览");

        /// <summary>删除单条轴承浏览历史（API 按 userId+bearingId 收敛归属）</summary>
        group.MapDelete("/history/bearings/{bearingId}", async (
            string bearingId, HttpContext http, ApiClient api, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var ok = await api.DeleteVoidAsync($"/api/me/history/bearings/{bearingId}", token, ct);
            return Results.Ok(new { success = ok });
        })
        .WithName("DeleteBearingHistory")
        .WithSummary("删除单条轴承历史");

        /// <summary>删除单条商家浏览历史</summary>
        group.MapDelete("/history/merchants/{merchantId}", async (
            string merchantId, HttpContext http, ApiClient api, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var ok = await api.DeleteVoidAsync($"/api/me/history/merchants/{merchantId}", token, ct);
            return Results.Ok(new { success = ok });
        })
        .WithName("DeleteMerchantHistory")
        .WithSummary("删除单条商家历史");

        /// <summary>清空全部浏览历史</summary>
        group.MapDelete("/history/clear", async (
            HttpContext http, ApiClient api, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var ok = await api.DeleteVoidAsync("/api/me/history/clear", token, ct);
            return Results.Ok(new { success = ok, message = ok ? "历史记录已清空" : "清空失败" });
        })
        .WithName("ClearHistory")
        .WithSummary("清空浏览历史");

        /// <summary>批量取消收藏（v2.12.0 列表多选：长按多选后批量操作）</summary>
        group.MapPost("/favorites/batch-remove", async (
            BatchIdsRequest body, HttpContext http, ApiClient api, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var data = await api.PostAsync<AffectedResult>("/api/me/favorites/bearings/batch-remove", new { ids = body.Ids }, token, ct);
            return Results.Ok(new { success = data != null, affected = data?.Affected ?? 0 });
        })
        .WithName("BatchRemoveFavorites")
        .WithSummary("批量取消收藏");

        /// <summary>批量取消关注（v2.12.0 列表多选）</summary>
        group.MapPost("/follows/batch-remove", async (
            BatchIdsRequest body, HttpContext http, ApiClient api, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var data = await api.PostAsync<AffectedResult>("/api/me/follows/merchants/batch-remove", new { ids = body.Ids }, token, ct);
            return Results.Ok(new { success = data != null, affected = data?.Affected ?? 0 });
        })
        .WithName("BatchRemoveFollows")
        .WithSummary("批量取消关注");

        /// <summary>批量删除浏览历史（v2.12.0 列表多选；轴承/商家两组目标 ID）</summary>
        group.MapPost("/history/batch-delete", async (
            BatchHistoryDeleteRequest body, HttpContext http, ApiClient api, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var data = await api.PostAsync<AffectedResult>("/api/me/history/batch-delete", new { bearingIds = body.BearingIds, merchantIds = body.MerchantIds }, token, ct);
            return Results.Ok(new { success = data != null, affected = data?.Affected ?? 0 });
        })
        .WithName("BatchDeleteHistory")
        .WithSummary("批量删除浏览历史");

        // ============ 资料编辑 ============

        /// <summary>
        /// 更新个人信息：双写 Identity（nickname/pictureUrl）与业务 API
        /// （nickname/avatar/occupation/companyName/industry），保证两侧一致；
        /// 以 API 侧结果为主返回值（业务库是展示事实源）。
        /// </summary>
        group.MapPut("/profile", async (
            UpdateProfileBody body, HttpContext http, ApiClient api, AuthClient authClient, IConfiguration config, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();

            // 改动说明：空串归一为 null——Identity 的 PictureUrl 带 [Url] 校验，
            // 前端未设置头像时传 "" 会被判"URL格式不正确"整请求 400（昵称保存失败根因之一）
            var nickname = string.IsNullOrWhiteSpace(body.Nickname) ? null : body.Nickname.Trim();
            var avatar = string.IsNullOrWhiteSpace(body.Avatar) ? null : body.Avatar.Trim();

            // 改动说明（2026-11-30）：Identity 侧同步结果不再静默丢弃——
            // ① 头像传的是相对媒体键（/uploads/avatars/xxx），Identity 的 [Url] 校验会拒绝，
            //    这里先按配置的媒体基地址拼成绝对 URL 再同步；
            // ② 同步失败时在响应里明确告知"资料已保存，账号头像/昵称同步失败"，便于前端提示。
            var identitySynced = true;
            if (nickname != null || avatar != null)
            {
                var absoluteAvatar = ToAbsoluteMediaUrl(avatar, config);
                identitySynced = await authClient.UpdateProfileAsync(token, nickname, absoluteAvatar, ct);
            }

            var bizBody = new
            {
                nickname,
                avatar,
                occupation = body.Occupation,
                companyName = body.CompanyName,
                industry = body.Industry
            };
            // 改动说明：API 更新成功时 data=null（Ok(message) 重载），原 PutAsync<string>
            // 判 null 误报失败；改 PutVoidAsync 以 HTTP 状态码判定
            var ok = await api.PutVoidAsync("/api/me/profile", bizBody, token, ct);
            if (!ok) return Results.Ok(new { success = false, message = "保存失败" });

            return identitySynced
                ? Results.Ok(new { success = true, message = "保存成功" })
                : Results.Ok(new { success = true, message = "资料已保存，但账号头像/昵称同步失败，请稍后重试" });
        })
        .WithName("UpdateProfile")
        .WithSummary("更新个人信息");

        /// <summary>
        /// 上传头像：透传 multipart 到 API /api/me/avatar 落盘，
        /// 原样返回 API 落库的相对媒体键（/uploads/avatars/{file}）。
        /// 改动说明：媒体 URL 一律相对入库、host 由前端拼独立媒体源（详见 config.ts.getMediaBase），
        /// 不再由 BFF 拼绝对 URL——避免 host 焊死在库里、日后换域名/切对象存储全炸。
        /// </summary>
        group.MapPost("/avatar", async (
            IFormFile file, HttpContext http, ApiClient api, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            if (file == null || file.Length == 0)
                return Results.Ok(new { success = false, message = "请选择图片" });

            using var stream = file.OpenReadStream();
            // 改动说明（v1.6.2）：透传上游真实失败原因（UploadAsync 非 2xx 抛 UpstreamUploadException）
            try
            {
                var data = await api.UploadAsync<UrlResult>(
                    "/api/me/avatar", stream, file.FileName, file.ContentType ?? "image/jpeg", token, ct);
                if (data?.Url == null)
                    return Results.Ok(new { success = false, message = "上传失败" });

                return Results.Ok(new { success = true, url = data.Url });
            }
            catch (ApiClient.UpstreamUploadException ex)
            {
                return Results.Ok(new { success = false, message = ex.Message });
            }
        })
        .WithName("UploadAvatar")
        // 改动说明（v1.6.2）：同商户管理上传端点——IFormFile 绑定自动附加 anti-forgery 元数据，
        //   BFF 未配 UseAntiforgery 中间件会直接 500，纯 Bearer API 显式关闭
        .DisableAntiforgery()
        .WithSummary("上传头像");

        // ============ 信息纠错（v1.7.4） ============

        /// <summary>
        /// 提交轴承纠错：透传 API /api/me/bearings/{id}/corrections。
        /// 去重守卫/校验失败时把上游 400 的 message 原样带给客户端（PostWithResultAsync），
        /// 前端据此提示"该字段的纠错已在审核中"
        /// </summary>
        group.MapPost("/corrections/bearings/{bearingId}", async (
            string bearingId, SubmitCorrectionBody body, HttpContext http, ApiClient api, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();

            var result = await api.PostWithResultAsync<object>(
                $"/api/me/bearings/{bearingId}/corrections",
                new { fieldName = body.FieldName, suggestedValue = body.SuggestedValue, reason = body.Reason },
                token, ct);
            return Results.Ok(new { success = result.Success, message = result.ErrorText ?? "纠错已提交，感谢反馈" });
        })
        .WithName("SubmitBearingCorrectionProxy")
        .WithSummary("提交轴承纠错");

        /// <summary>提交商家纠错（同上，透传上游失败原因）</summary>
        group.MapPost("/corrections/merchants/{merchantId}", async (
            string merchantId, SubmitCorrectionBody body, HttpContext http, ApiClient api, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();

            var result = await api.PostWithResultAsync<object>(
                $"/api/me/merchants/{merchantId}/corrections",
                new { fieldName = body.FieldName, suggestedValue = body.SuggestedValue, reason = body.Reason },
                token, ct);
            return Results.Ok(new { success = result.Success, message = result.ErrorText ?? "纠错已提交，感谢反馈" });
        })
        .WithName("SubmitMerchantCorrectionProxy")
        .WithSummary("提交商家纠错");

        /// <summary>我的纠错列表（分页，含审核中/已采纳/未采纳）</summary>
        group.MapGet("/corrections", async (
            HttpContext http, ApiClient api, [AsParameters] ProfileEndpoints.PageQuery query, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var path = $"/api/me/corrections?page={query.Page ?? 1}&pageSize={query.PageSize ?? 20}";
            var result = await api.GetPagedAsync<CorrectionItem>(path, token, ct);
            return Results.Ok(result ?? new ApiClient.PagedResult<CorrectionItem>([], 0, 1, 20));
        })
        .WithName("GetMyCorrectionsProxy")
        .WithSummary("我的纠错列表");

        /// <summary>
        /// 可纠错字段清单（v1.7.4）：代理 API /api/me/corrections/fields——
        /// 返回轴承/商家各自可纠错的字段（键+中文名+当前值），供前端纠错表单渲染"选字段→显示当前值→填应改为"
        /// </summary>
        group.MapGet("/corrections/fields/{targetType}/{targetId}", async (
            string targetType, string targetId, HttpContext http, ApiClient api, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var data = await api.GetAsync<List<CorrectionFieldOption>>($"/api/me/corrections/fields/{targetType}/{targetId}", token, ct);
            return Results.Ok(data ?? []);
        })
        .WithName("GetCorrectionFieldsProxy")
        .WithSummary("可纠错字段清单");

        // ============ 意见反馈（v1.8.17） ============

        /// <summary>
        /// 上传反馈附件：透传 multipart 到 API /api/me/feedback/images，
        /// 原样返回相对媒体键（/uploads/feedback/...），由前端拼媒体源展示
        /// </summary>
        group.MapPost("/feedback/images", async (
            IFormFile file, HttpContext http, ApiClient api, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            if (file == null || file.Length == 0)
                return Results.Ok(new { success = false, message = "请选择图片" });

            using var stream = file.OpenReadStream();
            // 改动说明（v1.8.17）：上游失败原因（格式/大小/未登录）经 UpstreamUploadException 透传，
            // 不吞成笼统的"上传失败"
            try
            {
                var data = await api.UploadAsync<UrlResult>(
                    "/api/me/feedback/images", stream, file.FileName, file.ContentType ?? "image/jpeg", token, ct);
                if (data?.Url == null)
                    return Results.Ok(new { success = false, message = "上传失败" });

                return Results.Ok(new { success = true, url = data.Url });
            }
            catch (ApiClient.UpstreamUploadException ex)
            {
                return Results.Ok(new { success = false, message = ex.Message });
            }
        })
        .WithName("UploadFeedbackImageProxy")
        .DisableAntiforgery()
        .WithSummary("上传反馈附件图片");

        /// <summary>
        /// 提交意见反馈：透传 API /api/me/feedback。
        /// 每日限额与内容校验失败时把上游 message 原样带给客户端
        /// </summary>
        group.MapPost("/feedback", async (
            SubmitFeedbackBody body, HttpContext http, ApiClient api, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();

            var result = await api.PostWithResultAsync<object>(
                "/api/me/feedback",
                new { category = body.Category, content = body.Content, imageUrls = body.ImageUrls, contact = body.Contact },
                token, ct);
            return Results.Ok(new { success = result.Success, message = result.ErrorText ?? "感谢反馈，我们会尽快查看" });
        })
        .WithName("SubmitFeedbackProxy")
        .WithSummary("提交意见反馈");

        /// <summary>我的意见反馈列表（分页，含处理状态与管理员回复）</summary>
        group.MapGet("/feedback", async (
            HttpContext http, ApiClient api, [AsParameters] ProfileEndpoints.PageQuery query, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();
            var path = $"/api/me/feedback?page={query.Page ?? 1}&pageSize={query.PageSize ?? 20}";
            var result = await api.GetPagedAsync<FeedbackItem>(path, token, ct);
            return Results.Ok(result ?? new ApiClient.PagedResult<FeedbackItem>([], 0, 1, 20));
        })
        .WithName("GetMyFeedbacksProxy")
        .WithSummary("我的意见反馈列表");

        /// <summary>
        /// 注销账户代理（v1.7.3）：透传 API /api/me/deactivate。守卫拒绝（如唯一管理员）时
        /// 必须把上游 message 原样带给客户端引导处理，故用 PostWithResultAsync 而非 Void
        /// </summary>
        group.MapPost("/deactivate", async (
            HttpContext http, ApiClient api, CancellationToken ct) =>
        {
            var token = GetToken(http);
            if (string.IsNullOrEmpty(token)) return Results.Unauthorized();

            var result = await api.PostWithResultAsync<object>(
                "/api/me/deactivate", null, token, ct);

            // 上游 400 的 detail 文案（如"您仍是商户「XX」的唯一管理员…"）经 ErrorText 透传给客户端
            return Results.Ok(new { success = result.Success, message = result.ErrorText ?? "账户已注销" });
        })
        .WithName("DeactivateAccount")
        .WithSummary("注销账户");
    }

    // ============ 工具 ============

    /// <summary>从入站请求提取用户 access token（与 ProfileEndpoints.GetAccessToken 同逻辑）</summary>
        // 改动说明：仅当 JwtBearer 验证通过（主体含 NameIdentifier claim）才返回令牌。
        // 原实现把过期/非法令牌原样透传给上游，401 被吞成"200 空数据"，客户端 401→刷新
        // 自愈链永不触发（收藏列表空、资料空白的根因）。返回 null 后各端点既有的
        // IsNullOrEmpty→Unauthorized 门槛自然生效，客户端刷新后重放即恢复
        private static string? GetToken(HttpContext http)
        {
            if (string.IsNullOrEmpty(http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value))
                return null;
            return http.Request.Headers.Authorization.FirstOrDefault()?.Replace("Bearer ", "");
        }

    /// <summary>
    /// 把 API 相对路径拼成 BFF 公网绝对 URL。
    /// 改动说明：Ingress 终结 TLS 后转发到容器是 http + 集群内 Host，
    /// 必须优先取 traefik 注入的 X-Forwarded-Proto/Host 才能得到 https://<your-bff-domain>。
    /// </summary>
    /// <summary>API 头像上传响应 {url}</summary>
    // 改动说明（v2.13.2 收敛）：头像上传返回体并入统一 UrlResult（见 BffProxy.cs）

    // ============ DTO ============

    /// <summary>API 收藏 check 端点响应 {isFavorited}</summary>
    public record CheckFavorited(bool IsFavorited);

    /// <summary>API 关注 check 端点响应 {isFollowed}</summary>
    public record CheckFollowed(bool IsFollowed);

    /// <summary>轴承历史条目（对齐 API BearingHistoryDto）</summary>
    public record BearingHistoryItem(
        Guid Id, Guid BearingId, string BearingPartNumber, string? BrandName,
        DateTime ViewedAt, int ViewCount);

    /// <summary>商家历史条目（对齐 API MerchantHistoryDto）</summary>
    public record MerchantHistoryItem(
        Guid Id, Guid MerchantId, string MerchantName, string? CompanyName,
        DateTime ViewedAt, int ViewCount);

    /// <summary>资料编辑请求体（全部可选，部分更新）</summary>
    public record UpdateProfileBody(
        string? Nickname,
        string? Avatar,
        int? Occupation,
        string? CompanyName,
        string? Industry);

    /// <summary>纠错提交请求体（v1.7.4，字段键+建议值+理由）</summary>
    public record SubmitCorrectionBody(string FieldName, string SuggestedValue, string? Reason);

    /// <summary>我的纠错条目（v1.7.4，对齐 API CorrectionDto 前端所需字段）</summary>
    public record CorrectionItem(
        Guid Id, string TargetType, string TargetDisplay, string FieldName,
        string FieldDisplayName, string? OriginalValue, string SuggestedValue,
        string? Reason, DateTime SubmittedAt, string Status, string? ReviewComment);

    /// <summary>可纠错字段选项（v1.7.4：键+中文名+当前值，前端表单渲染用）</summary>
    public record CorrectionFieldOption(string Key, string Label, string? CurrentValue);

    /// <summary>批量删除历史请求（两组目标 ID，v2.12.0 列表多选）</summary>
    public record BatchHistoryDeleteRequest(List<Guid>? BearingIds, List<Guid>? MerchantIds);

    /// <summary>意见反馈提交请求体（v1.8.17，分类枚举值 + 内容 + 附件 + 联系方式）</summary>
    public record SubmitFeedbackBody(int Category, string Content, List<string>? ImageUrls, string? Contact);

    /// <summary>我的意见反馈条目（v1.8.17，对齐 API MyFeedbackDto 前端所需字段）</summary>
    public record FeedbackItem(
        Guid Id, string Category, string CategoryText, string Content, List<string> ImageUrls,
        string Status, string StatusText, string? AdminReply, DateTime? RepliedAt, DateTime CreatedAt);

        /// <summary>
        /// 把相对媒体键拼成绝对 URL（Identity 的 PictureUrl 带 [Url] 格式校验，
        /// 直接传 /uploads/avatars/xxx 会被判非法而整请求 400）。
        /// 基地址取 Share:MediaBaseUrl，未配置时原样返回。
        /// </summary>
        private static string? ToAbsoluteMediaUrl(string? path, IConfiguration config)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            if (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return path;

            var baseUrl = (config["Share:MediaBaseUrl"] ?? string.Empty).TrimEnd('/');
            return string.IsNullOrEmpty(baseUrl) ? path : $"{baseUrl}/{path.TrimStart('/')}";
        }}
