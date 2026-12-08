using OpenFindBearings.Mobile.Services;

namespace OpenFindBearings.Mobile.Endpoints;

/// <summary>
/// 站点配置与版本检查端点
/// 代理 API 的 /api/mobile/config 与 /api/mobile/version/check，供 Taro 前端匿名访问。
/// 改动说明：此前 BFF 未注册 /mobile/config，Taro getSiteConfig 一直 404；
/// 版本更新功能上线时一并补齐两条匿名代理路由
/// </summary>
public static class ConfigEndpoints
{
    public static void MapConfigEndpoints(this RouteGroupBuilder group)
    {
        /// <summary>
        /// 站点配置（站名/备案/客服 + 版本相关字段）
        /// </summary>
        group.MapGet("/config", async (
            ApiClient api,
            CancellationToken ct) =>
        {
            var config = await api.GetAsync<MobileConfigDto>("/api/mobile/config", ct);
            // 改动说明（v2.13.2 错误封装统一）：原 Results.Problem 走 RFC7807（无 message 字段），
            //   与其余代理的 { success:false, message } 不一致，前端 request 兜底成字面 "HTTP 502"
            return config is null
                ? Results.Json(new { success = false, message = "站点配置获取失败" }, statusCode: 502)
                : Results.Ok(config);
        })
        .WithName("GetSiteConfig")
        .WithSummary("站点配置")
        .AllowAnonymous();

        /// <summary>
        /// 检查版本更新：透传客户端当前版本与平台，返回是否有新版及下载地址
        /// </summary>
        group.MapGet("/version/check", async (
            ApiClient api,
            string currentVersion,
            string platform,
            string? channel,
            CancellationToken ct) =>
        {
            // 改动说明：版本串含 "+"（build 元数据）等 query 保留字符，必须转义后再拼接
            var path = $"/api/mobile/version/check?currentVersion={Uri.EscapeDataString(currentVersion)}"
                + $"&platform={Uri.EscapeDataString(platform)}"
                // 改动说明（2026-12-08 预览体验计划）：透传更新通道（stable/beta），缺省时后端按 stable 处理
                + (string.IsNullOrEmpty(channel) ? string.Empty : $"&channel={Uri.EscapeDataString(channel)}");
            var result = await api.GetAsync<VersionCheckDto>(path, ct);
            // 改动说明（v2.13.2 错误封装统一）：同 /config，改 { success:false, message }
            return result is null
                ? Results.Json(new { success = false, message = "版本检查失败" }, statusCode: 502)
                : Results.Ok(result);
        })
        .WithName("CheckVersion")
        .WithSummary("检查版本更新")
        .AllowAnonymous();
    }

    // ============ DTO 定义（与 API 侧 JSON 字段对齐，反序列化大小写不敏感） ============

    /// <summary>移动端站点配置（与 API MobileConfigDto 对应的展示子集）</summary>
    public record MobileConfigDto(
        string SiteName,
        string SiteDescription,
        string SiteBeiAn,
        // 改动说明（v1.37.0 备案拆分）：App/小程序独立备案透传，前端按平台取用
        string BeiAnApp,
        string BeiAnMini,
        string CustomerService,
        string AppVersion,
        string DownloadUrl,
        bool ForceUpdate,
        // 改动说明：新增媒体源 base，透传 API 的 Mobile.MediaBaseUrl 供前端 getMediaBase 运行时覆盖
        string MediaBaseUrl,
        // 改动说明（v1.0.1 评价系统）：总开关与匿名开关透传，前端据此隐藏入口与匿名选择
        bool ReviewEnabled = true,
        bool ReviewAllowAnonymous = true,
        // 合规：隐私政策版本号，客户端比较本地已同意版本决定是否重新弹窗
        string PrivacyPolicyVersion = "1.0.0");

    /// <summary>版本检查结果（与 API VersionCheckResult 对应）</summary>
    public record VersionCheckDto(
        bool HasUpdate,
        string LatestVersion,
        bool IsForceUpdate,
        string? UpdateMessage,
        string? DownloadUrl);
}
