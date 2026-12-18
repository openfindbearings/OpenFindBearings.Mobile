using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using OpenFindBearings.Mobile.Endpoints;
using OpenFindBearings.Mobile.Services;

var builder = WebApplication.CreateBuilder(args);

// 改动说明（新认证服务迁移）：BFF 部署在 ingress 之后，启用转发头解析以取得真实客户端地址与协议
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

// ============ 服务注册 ============

// HttpClient：调用后端 API
builder.Services.AddHttpClient("Api", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Api:BaseUrl"]!);
    client.DefaultRequestHeaders.Accept.Add(new("application/json"));
    // 改动说明：BFF→API 为内网服务间调用，附带内部令牌头，供 API 限流中间件识别并豁免按 IP 的用户级限流，
    // 避免所有 App 流量经此单一 Pod IP 转发时触发 guest 限流（429）。此处取 BFF 专属令牌，
    // 须出现在 API 的 Internal:ApiTokens 集合中（各调用方独立令牌，便于单独轮换）。
    var internalToken = builder.Configuration["Internal:ApiToken"];
    if (!string.IsNullOrEmpty(internalToken))
        client.DefaultRequestHeaders.Add("X-Internal-Token", internalToken);
    // 改动说明（新认证服务迁移）：与闭源 BFF 对齐，上游挂起时 15 秒超时按失败返回
    client.Timeout = TimeSpan.FromSeconds(15);
});

// HttpClient：调用 Identity（新版认证服务接口位于租户路径下，AuthClient 使用相对路径，基地址必须带尾斜杠）
builder.Services.AddHttpClient("Identity", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Identity:Authority"]!.TrimEnd('/') + "/");
    client.DefaultRequestHeaders.Accept.Add(new("application/json"));
    client.Timeout = TimeSpan.FromSeconds(15);
});

// 业务服务
builder.Services.AddScoped<ApiClient>();
builder.Services.AddScoped<AuthClient>();

// JWT 认证（可选，仅需登录的端点使用）
var identityAuthority = builder.Configuration["Identity:Authority"];
// 改动说明：校验受众应为资源名 openfindbearings-api（api:mobile scope 签发令牌的 aud），
// 此前误用 api:mobile 导致带用户令牌访问 profile 端点恒 401；加代码默认值防部署配置缺项。
var apiAudience = builder.Configuration["Identity:Audience"] ?? "openfindbearings-api";

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Authority = identityAuthority;
        options.RequireHttpsMetadata = false; // K8s 内部 HTTP
        options.TokenValidationParameters = new()
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidAudience = apiAudience,
            ValidateLifetime = true,
        };
    });
builder.Services.AddAuthorization();

// 认证端点限流（单副本 → 内存版分区限流即可，无需 Redis）
// 改动说明：BFF 是手机号+密码/验证码的唯一直面者且公网可达，此前无任何限流，
// 可被暴力破解。按来源 IP 对 /mobile/auth/* 固定窗口限流；被拒返回 429。
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (ctx, ct) =>
    {
        ctx.HttpContext.Response.ContentType = "application/json";
        await ctx.HttpContext.Response.WriteAsJsonAsync(
            new { success = false, code = "RATE_LIMITED", message = "操作过于频繁，请稍后再试" }, ct);
    };
    options.AddPolicy("auth", http =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

// 健康检查
builder.Services.AddHealthChecks();

// CORS（允许 Taro H5 跨域）
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowTaro", policy =>
    {
        policy.WithOrigins(
                // 本地联调：Taro H5 dev 默认 10086，历史 Wi-Fi 调试端口 10087 一并保留
                "http://localhost:10086",
                "http://127.0.0.1:10086",
                "http://localhost:10087",
                "http://172.26.32.1:10087",
                "https://<your-mobile-domain>"
              )
              .AllowAnyHeader()
              .AllowAnyMethod();
    });
});

var app = builder.Build();

// ============ 中间件管道 ============

app.UseForwardedHeaders();
app.UseCors("AllowTaro");

app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

// 改动说明（2026-12-14 账号合并）：上游 API 返回 401 时必须透传给客户端。
// ApiClient 的便捷方法（GetAsync/PostAsync）为容忍抖动会把异常吞成 null，
// 端点再包成 200 空数据，导致前端"令牌已失效"永远感知不到：
// 被合并/注销账号的 access token 过期后，客户端会一直显示空白数据而不触发重新登录。
app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
    {
        if (!context.Response.HasStarted)
        {
            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new
            {
                success = false,
                code = "UNAUTHORIZED",
                message = "登录状态已失效，请重新登录"
            });
        }
    }
    catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Forbidden)
    {
        if (!context.Response.HasStarted)
        {
            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new
            {
                success = false,
                code = "FORBIDDEN",
                message = "没有访问权限"
            });
        }
    }
});

// 修复 B5：把入站 X-Merchant-Id 商户上下文头复制到 Scoped ApiClient，
// 所有代理到 API 的请求自动透传（归属校验在 API UserContextMiddleware 完成）
app.Use(async (context, next) =>
{
    var mid = context.Request.Headers["X-Merchant-Id"].FirstOrDefault();
    if (!string.IsNullOrEmpty(mid))
        context.RequestServices.GetRequiredService<OpenFindBearings.Mobile.Services.ApiClient>().MerchantId = mid;
    await next();
});

// 健康检查
app.MapHealthChecks("/health");
app.MapHealthChecks("/health/live");
app.MapHealthChecks("/health/ready");

// ============ API 端点（统一前缀 /mobile） ============
// 改动说明：原实现把 bearings/merchants 都直接挂在 /mobile 组下，
// 导致两者都注册 /mobile/search、/mobile/{id}（路由冲突），且与前端约定的
// /mobile/bearings/*、/mobile/merchants/* 命名空间不符（前端请求 404）。
// 现按资源加子组：/mobile/bearings、/mobile/merchants、/mobile/auth，
// 既消除歧义又对齐 Taro config.ts 的路径契约。home/profile 保持在 /mobile 根。
var mobile = app.MapGroup("/mobile");
mobile.MapHomeEndpoints();
// 改动说明：站点配置与版本检查匿名代理（Taro 启动检查/设置页消费，修复 /mobile/config 404）
mobile.MapConfigEndpoints();
mobile.MapGroup("/bearings").MapBearingEndpoints();
mobile.MapGroup("/merchants").MapMerchantEndpoints();
mobile.MapGroup("/merchant").MapMerchantManageEndpoints();
// 改动说明：站内信代理组（消息中心与 TabBar 角标）
mobile.MapGroup("/notifications").MapNotificationEndpoints();
// v1.7.6 积分底座：账户/签到/流水代理（我的页积分卡与明细页）
mobile.MapGroup("/points").MapPointsEndpoints();
mobile.MapGroup("/achievements").MapAchievementEndpoints();
    mobile.MapGroup("/mall").MapMallEndpoints();
    // v1.9.0 游戏中心通用代理：/mobile/games/{key}/board|result 透传主 API 插件端点，加游戏零 BFF 改动
    mobile.MapGroup("/games").MapGameEndpoints();
// v1.7.8 寻货：feed/详情/发布/应答/选定/我的列表代理（发现 tab 与商家应答页）
mobile.MapGroup("/sourcing").MapSourcingEndpoints();
// v1.0.0 评价系统：商家评价列表（匿名）+ 提交/待评价/我的/举报（需登录）
mobile.MapReviewEndpoints();
mobile.MapProfileEndpoints();
// /mobile/me/*：收藏/关注/历史/资料编辑写操作代理（用户 token 透传）
mobile.MapGroup("/me").MapMeEndpoints();
// 改动说明：媒体（图片/上传文件）改由独立 nginx 媒体服务在 /media 直出（见 OpenFindBearings.Api
// deploy/k3s/media-server.yml），BFF 不再逐字节代理图片，故删除 /mobile/media 转发端点
// 认证组附加 IP 限流策略（防暴力破解登录/注册/刷新）
var authGroup = mobile.MapGroup("/auth");
authGroup.MapAuthEndpoints();
authGroup.RequireRateLimiting("auth");

// 分享落地页（搜索寻货联动）：服务端渲染 og 卡片，匿名；链接 /s/bearing/{id}、/s/merchant/{id}
// 由 H5 镜像 nginx 将 /s/ 反代到本 BFF，故分享链接落在 H5 域名下（不暴露技术域名）
app.MapShareEndpoints();
app.MapShareAssetEndpoints();

app.Run();
