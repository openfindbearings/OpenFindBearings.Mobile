using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace OpenFindBearings.Mobile.Services;

/// <summary>
/// 调用后端 API 的 HTTP 客户端封装
/// 所有请求走 K8s 内部 Service，不经公网
/// </summary>
public class ApiClient
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<ApiClient> _logger;
    private readonly IConfiguration _configuration;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public ApiClient(IHttpClientFactory httpClientFactory, ILogger<ApiClient> logger, IConfiguration configuration)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _configuration = configuration;
    }

    /// <summary>
    /// 当前请求的商户上下文ID（修复 B5：一人多商户时透传 X-Merchant-Id 到 API）。
    /// ApiClient 为 Scoped 每请求一实例，端点入口赋值后各方法共享，无并发串扰
    /// </summary>
    public string? MerchantId { get; set; }

    /// <summary>
    /// 创建带认证头与商户上下文头的 API 客户端
    /// </summary>
    private HttpClient CreateApiClient(string? accessToken = null)
    {
        var client = _httpClientFactory.CreateClient("Api");
        if (!string.IsNullOrEmpty(accessToken))
            client.DefaultRequestHeaders.Authorization = new("Bearer", accessToken);
        // API 侧 UserContextMiddleware 依据该头判定当前操作商户
        if (!string.IsNullOrEmpty(MerchantId))
            client.DefaultRequestHeaders.TryAddWithoutValidation("X-Merchant-Id", MerchantId);
        return client;
    }

    /// <summary>
    /// GET 请求返回原始字节（图片等二进制资源），失败返回 null。
    /// 分享二维码/海报由 API 生成，BFF 只做透明转发，不解析内容。
    /// </summary>
    public async Task<byte[]?> GetBytesAsync(string path, CancellationToken ct = default)
    {
        try
        {
            var client = CreateApiClient();
            using var response = await client.GetAsync(path, ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("API 二进制请求失败 {Path}: {Status}", path, (int)response.StatusCode);
                return null;
            }
            return await response.Content.ReadAsByteArrayAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "API 二进制请求异常 {Path}", path);
            return null;
        }
    }

    /// <summary>
    /// GET 请求（公开接口，不带 JWT）
    /// </summary>
    public async Task<T?> GetAsync<T>(string path, CancellationToken ct = default) where T : class
    {
        try
        {
            var client = _httpClientFactory.CreateClient("Api");
            var response = await client.GetAsync(path, ct);
            response.EnsureSuccessStatusCode();
            var wrapper = await response.Content.ReadFromJsonAsync<ApiResponseWrapper<T>>(JsonOptions, ct);
            return wrapper?.Data;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            // 改动说明（2026-12-14 账号合并）：401 不吞成 null，交给管道中间件透传给客户端，
            // 否则被合并/注销账号的失效令牌会被包成 200 空数据，前端永远不触发重新登录
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "API GET {Path} 失败", path);
            return null;
        }
    }

    /// <summary>
    /// GET 请求（需认证接口，带 JWT）
    /// </summary>
    public async Task<T?> GetAsync<T>(string path, string? accessToken, CancellationToken ct = default) where T : class
    {
        try
        {
            var client = CreateApiClient(accessToken);
            var response = await client.GetAsync(path, ct);
            response.EnsureSuccessStatusCode();
            var wrapper = await response.Content.ReadFromJsonAsync<ApiResponseWrapper<T>>(JsonOptions, ct);
            return wrapper?.Data;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            // 改动说明（2026-12-14 账号合并）：401 不吞成 null，交给管道中间件透传给客户端，
            // 否则被合并/注销账号的失效令牌会被包成 200 空数据，前端永远不触发重新登录
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "API GET {Path} 失败", path);
            return null;
        }
    }

    /// <summary>
    /// GET 请求带完整结果（改动说明：镜像 PostWithResultAsync 语义——判权前置类调用需要
    /// 保留上游状态码与错误文案再决定后续编排，如需按上游 403/404 分支判定的编排；
    /// GetAsync 吞状态码只回 null 不满足该场景）
    /// </summary>
    public async Task<ApiCallResult<T>> GetWithResultAsync<T>(string path, string? accessToken, CancellationToken ct = default) where T : class
    {
        HttpResponseMessage response;
        try
        {
            var client = CreateApiClient(accessToken);
            response = await client.GetAsync(path, ct);
        }
        catch (Exception ex)
        {
            // 上游不可达（断网/服务未起）：统一转 502 给前端
            _logger.LogWarning(ex, "API GET {Path} 连接失败", path);
            return new ApiCallResult<T>(false, 502, null, "UPSTREAM_UNREACHABLE", "上游服务连接失败，请稍后再试", default);
        }
        using (response)
        {
            var status = (int)response.StatusCode;
            var text = await response.Content.ReadAsStringAsync(ct);
            JsonElement bodyJson = default;
            if (!string.IsNullOrWhiteSpace(text))
            {
                try { bodyJson = JsonDocument.Parse(text).RootElement.Clone(); }
                catch (JsonException) { /* 非 JSON 体（如网关 HTML），保持默认 ErrorText 兜底 */ }
            }
            var errCode = GetExtFromBody(bodyJson, "code");
            var errText = GetExtFromBody(bodyJson, "detail")
                       ?? GetExtFromBody(bodyJson, "message")
                       ?? GetExtFromBody(bodyJson, "title");
            if (response.IsSuccessStatusCode)
            {
                T? data = null;
                if (bodyJson.ValueKind == JsonValueKind.Object)
                {
                    try
                    {
                        var wrapper = JsonSerializer.Deserialize<ApiResponseWrapper<T>>(bodyJson.GetRawText(), JsonOptions);
                        data = wrapper?.Data;
                    }
                    catch (JsonException ex)
                    {
                        _logger.LogWarning(ex, "API GET {Path} 响应解析失败", path);
                    }
                }
                return new ApiCallResult<T>(true, status, data, null, null, bodyJson);
            }
            return new ApiCallResult<T>(false, status, null, errCode, errText ?? "上游返回错误", bodyJson);
        }
    }

    /// <summary>
    /// POST 请求
    /// </summary>
    public async Task<T?> PostAsync<T>(string path, object body, string? accessToken = null, CancellationToken ct = default) where T : class
    {
        try
        {
            var client = CreateApiClient(accessToken);
            var response = await client.PostAsJsonAsync(path, body, ct);
            response.EnsureSuccessStatusCode();
            var wrapper = await response.Content.ReadFromJsonAsync<ApiResponseWrapper<T>>(JsonOptions, ct);
            return wrapper?.Data;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            // 401 不吞：透传客户端以触发重新登录（见 GET 同款注释）
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "API POST {Path} 失败", path);
            return null;
        }
    }

    /// <summary>
    /// 以「用户身份 + 服务内部身份」POST（2026-12-14 账号合并）。
    /// API 的 merge-account 只允许服务内部调用（校验 X-Internal-Token）且仍需当前登录用户身份，
    /// 因此这里同时透传用户令牌与内部令牌；内部令牌取 Internal:ApiToken，与 API 侧配置保持一致。
    /// </summary>
    public async Task<ApiCallResult<T>> PostAsInternalAsync<T>(
        string path, object body, string? accessToken, CancellationToken ct = default) where T : class
    {
        var internalToken = _configuration["Internal:ApiToken"];
        IReadOnlyDictionary<string, string>? headers = string.IsNullOrWhiteSpace(internalToken)
            ? null
            : new Dictionary<string, string> { ["X-Internal-Token"] = internalToken };

        return await PostWithResultAsync<T>(path, body, accessToken, ct, headers);
    }

    /// <summary>
    /// 带错误体透传的 POST（改动说明：/apply 等需要感知 4xx 状态码/结构化错误码的端点用；
    ///   旧 PostAsync 吞错返 null，无法把 API 的 InvalidOperationException 或 409 冲突转给前端）。
    /// 改动说明（v1.8.4 发布幂等）：新增 headers 可选参数（追加在 ct 之后以免破坏既有位置参数调用），
    ///   供寻货发布透传客户端 Idempotency-Key——上游据此去重，重放返回原单不重复扣分
    /// </summary>
    public async Task<ApiCallResult<T>> PostWithResultAsync<T>(
        string path, object body, string? accessToken = null, CancellationToken ct = default,
        IReadOnlyDictionary<string, string>? headers = null) where T : class
    {
        HttpResponseMessage response;
        try
        {
            var client = CreateApiClient(accessToken);
            if (headers is { Count: > 0 })
            {
                // 有自定义头时走显式请求消息（JsonContent.Create 与 PostAsJsonAsync 同用默认 JSON 选项）
                using var request = new HttpRequestMessage(HttpMethod.Post, path)
                {
                    Content = JsonContent.Create(body)
                };
                foreach (var kv in headers)
                    request.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
                response = await client.SendAsync(request, ct);
            }
            else
            {
                response = await client.PostAsJsonAsync(path, body, ct);
            }
        }
        catch (Exception ex)
        {
            // 上游不可达（网络/服务未起）：统一走 502 转发前端
            _logger.LogWarning(ex, "API POST {Path} 建连失败", path);
            return new ApiCallResult<T>(false, 502, null, "UPSTREAM_UNREACHABLE", "上游服务连接失败，请稍后重试", default);
        }
        using (response)
        {
            var status = (int)response.StatusCode;
            var text = await response.Content.ReadAsStringAsync(ct);
            JsonElement bodyJson = default;
            if (!string.IsNullOrWhiteSpace(text))
            {
                try { bodyJson = JsonDocument.Parse(text).RootElement.Clone(); }
                catch (JsonException) { /* 非 JSON 体（如网关 HTML），保留默认由 ErrorText 兜底 */ }
            }
            var errCode = GetExtFromBody(bodyJson, "code");
            var errText = GetExtFromBody(bodyJson, "detail")
                       ?? GetExtFromBody(bodyJson, "message")
                       ?? GetExtFromBody(bodyJson, "title");
            if (response.IsSuccessStatusCode)
            {
                T? data = null;
                if (bodyJson.ValueKind == JsonValueKind.Object)
                {
                    try
                    {
                        var wrapper = JsonSerializer.Deserialize<ApiResponseWrapper<T>>(bodyJson.GetRawText(), JsonOptions);
                        data = wrapper?.Data;
                    }
                    catch (JsonException ex)
                    {
                        _logger.LogWarning(ex, "API POST {Path} 响应解析失败", path);
                        return new ApiCallResult<T>(false, status, null, "RESPONSE_PARSE_ERROR", "响应解析失败", bodyJson);
                    }
                }
                return new ApiCallResult<T>(true, status, data, null, null, bodyJson);
            }
            return new ApiCallResult<T>(false, status, null, errCode, errText, bodyJson);
        }
    }

    /// <summary>
    /// 从错误 body 提取指定字段：优先顶层，其次嵌套 "extensions" 子对象（ProblemDetails.Extensions 序列化名取决于 .NET 版本，两边兼容）
    /// </summary>
    private static string? GetExtFromBody(JsonElement el, string key)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        if (el.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String) return v.GetString();
        if (el.TryGetProperty("extensions", out var ext) && ext.ValueKind == JsonValueKind.Object
            && ext.TryGetProperty(key, out var ev) && ev.ValueKind == JsonValueKind.String) return ev.GetString();
        return null;
    }
    /// <summary>
    /// 获取分页数据（公开接口）
    /// </summary>
    public async Task<PagedResult<T>?> GetPagedAsync<T>(string path, CancellationToken ct = default) where T : class
    {
        try
        {
            var client = _httpClientFactory.CreateClient("Api");
            var response = await client.GetAsync(path, ct);
            response.EnsureSuccessStatusCode();
            var wrapper = await response.Content.ReadFromJsonAsync<ApiResponseWrapper<PagedResult<T>>>(JsonOptions, ct);
            return wrapper?.Data;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            // 401 不吞：透传客户端以触发重新登录（见 GET 同款注释）
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "API GET {Path} 分页失败", path);
            return null;
        }
    }

    /// <summary>
    /// 获取分页数据（需认证接口，带 JWT）
    /// </summary>
    public async Task<PagedResult<T>?> GetPagedAsync<T>(string path, string? accessToken, CancellationToken ct = default) where T : class
    {
        try
        {
            var client = CreateApiClient(accessToken);
            var response = await client.GetAsync(path, ct);
            response.EnsureSuccessStatusCode();
            var wrapper = await response.Content.ReadFromJsonAsync<ApiResponseWrapper<PagedResult<T>>>(JsonOptions, ct);
            return wrapper?.Data;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            // 401 不吞：透传客户端以触发重新登录（见 GET 同款注释）
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "API GET {Path} 分页失败", path);
            return null;
        }
    }

    /// <summary>
    /// PUT 请求（需认证，带 JWT），返回响应 data。
    /// 改动说明：个人信息编辑代理需要（API PUT /api/me/profile），照抄 Post 模式。
    /// </summary>
    public async Task<T?> PutAsync<T>(string path, object body, string? accessToken = null, CancellationToken ct = default) where T : class
    {
        try
        {
            var client = CreateApiClient(accessToken);
            var response = await client.PutAsJsonAsync(path, body, ct);
            response.EnsureSuccessStatusCode();
            var wrapper = await response.Content.ReadFromJsonAsync<ApiResponseWrapper<T>>(JsonOptions, ct);
            return wrapper?.Data;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            // 401 不吞：透传客户端以触发重新登录（见 GET 同款注释）
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "API PUT {Path} 失败", path);
            return null;
        }
    }

    /// <summary>
    /// PUT 请求并透传错误（v1.8.16）：与 DeleteWithResultAsync 同构，保留上游状态码/错误码/detail 文案。
    /// 改动说明：商品图片排序原用 PutAsync，失败一律吞成 null，前端只能提示"调整失败"，
    ///   看不到"图片列表已变化，请刷新后重试"这类可操作原因。
    /// </summary>
    public async Task<ApiCallResult<T>> PutWithResultAsync<T>(
        string path, object body, string? accessToken = null, CancellationToken ct = default) where T : class
    {
        HttpResponseMessage response;
        try
        {
            var client = CreateApiClient(accessToken);
            response = await client.PutAsJsonAsync(path, body, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "API PUT {Path} 连接失败", path);
            return new ApiCallResult<T>(false, 502, null, "UPSTREAM_UNREACHABLE", "上游服务连接失败，请稍后重试", default);
        }
        using (response)
        {
            var status = (int)response.StatusCode;
            var text = await response.Content.ReadAsStringAsync(ct);
            JsonElement bodyJson = default;
            if (!string.IsNullOrWhiteSpace(text))
            {
                try { bodyJson = JsonDocument.Parse(text).RootElement.Clone(); }
                catch (JsonException) { /* 非 JSON 体（网关 HTML 等）走默认错误文案 */ }
            }
            var errCode = GetExtFromBody(bodyJson, "code");
            var errText = GetExtFromBody(bodyJson, "detail")
                       ?? GetExtFromBody(bodyJson, "message")
                       ?? GetExtFromBody(bodyJson, "title");
            if (response.IsSuccessStatusCode)
            {
                T? data = null;
                if (bodyJson.ValueKind == JsonValueKind.Object)
                {
                    try
                    {
                        var wrapper = JsonSerializer.Deserialize<ApiResponseWrapper<T>>(bodyJson.GetRawText(), JsonOptions);
                        data = wrapper?.Data;
                    }
                    catch (JsonException ex)
                    {
                        _logger.LogWarning(ex, "API PUT {Path} 响应解析失败", path);
                        return new ApiCallResult<T>(false, status, null, "RESPONSE_PARSE_ERROR", "响应解析失败", bodyJson);
                    }
                }
                return new ApiCallResult<T>(true, status, data, null, null, bodyJson);
            }
            return new ApiCallResult<T>(false, status, null, errCode, errText, bodyJson);
        }
    }

    /// <summary>
    /// 上传文件（multipart/form-data 转发到 API，带用户 JWT）。
    /// 改动说明：头像上传需要透传 IFormFile，普通 JSON 方法不适用；
    /// 返回 API 的 data（{url} 相对路径），由调用方拼公网主机名。
    /// </summary>
    public async Task<T?> UploadAsync<T>(string path, Stream fileStream, string fileName, string contentType, string accessToken, CancellationToken ct = default, IReadOnlyDictionary<string, string>? extraFields = null) where T : class
    {
        // 改动说明（v1.6.2）：原实现把上游 4xx 的 Problem detail（如"只支持 JPG、PNG、PDF 格式"）
        // 吞成 null，端点只能回"上传失败"三个字，真机排障无从下手。非 2xx 现改抛
        // UpstreamUploadException 携带上游 detail 文案，端点 catch 后透传给客户端。
        var client = CreateApiClient(accessToken);
        using var content = new MultipartFormDataContent();
        var streamContent = new StreamContent(fileStream);
        streamContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        content.Add(streamContent, "file", fileName);
        // 改动说明（v1.6.0）：支持随 multipart 附带普通字段（证照材料上传的 type 参数），置于 ct 之后保持旧调用点兼容
        if (extraFields != null)
        {
            foreach (var (key, value) in extraFields)
            {
                content.Add(new StringContent(value), key);
            }
        }
        HttpResponseMessage response;
        try
        {
            response = await client.PostAsync(path, content, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "API UPLOAD {Path} 连接失败", path);
            throw new UpstreamUploadException("无法连接上游服务");
        }
        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(ct);
                var detail = ExtractProblemDetail(body);
                _logger.LogWarning("API UPLOAD {Path} 失败 {Status}: {Body}", path, (int)response.StatusCode, body);
                throw new UpstreamUploadException(detail ?? $"上游服务返回 {(int)response.StatusCode}");
            }
            var wrapper = await response.Content.ReadFromJsonAsync<ApiResponseWrapper<T>>(JsonOptions, ct);
            return wrapper?.Data;
        }
    }

    /// <summary>上传类上游错误：Message 为可直接展示给用户的真实失败原因（API Problem detail 透传）</summary>
    public sealed class UpstreamUploadException(string message) : Exception(message);

    /// <summary>从错误响应 JSON 里提取可展示文案：兼容 ProblemDetails（detail/title）与 API 统一响应（message），解析失败返回 null</summary>
    private static string? ExtractProblemDetail(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            // 改动说明（v1.6.2）：API 的 BadRequest 走 ApiResponse 统一格式（message 字段），
            // 不是 ProblemDetails（detail/title），三种字段都尝试提取，否则真实原因又被吞成状态码
            foreach (var prop in new[] { "detail", "message", "title" })
            {
                if (root.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String)
                {
                    var s = v.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) return s;
                }
            }
        }
        catch (JsonException) { /* 非 JSON 响应按 null 处理 */ }
        return null;
    }

    /// <summary>
    /// PUT 请求（响应 data 恒为 null 的更新操作，以 HTTP 状态码判定成败）。
    /// 改动说明：API 的 ApiResponseHelper.Ok(message) 重载 data=null，
    /// 用 PutAsync&lt;string&gt; 会把"成功但无数据"误判为失败，故补 void 版。
    /// </summary>
    public async Task<bool> PutVoidAsync(string path, object body, string? accessToken, CancellationToken ct = default)
    {
        try
        {
            var client = CreateApiClient(accessToken);
            var response = await client.PutAsJsonAsync(path, body, ct);
            // 改动说明（2026-12-14 账号合并）：401 显式抛出交给管道透传，
            // 该方法用状态码判成败、不做 EnsureSuccessStatusCode，401 否则会被吞成 false
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                response.EnsureSuccessStatusCode();
            }
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            // 401 不吞：透传客户端以触发重新登录（见 GET 同款注释）
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "API PUT {Path} 失败", path);
            return false;
        }
    }

    /// <summary>
    /// POST 请求（无返回体，仅判成功与否，如收藏/关注/浏览上报）
    /// </summary>
    public async Task<bool> PostVoidAsync(string path, string? accessToken, CancellationToken ct = default)
    {
        try
        {
            var client = CreateApiClient(accessToken);
            var response = await client.PostAsync(path, null, ct);
            // 改动说明（2026-12-14 账号合并）：401 显式抛出，否则会被下面 catch 吞成 false
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                response.EnsureSuccessStatusCode();
            }
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            // 401 不吞：透传客户端以触发重新登录（见 GET 同款注释）
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "API POST {Path} 失败", path);
            return false;
        }
    }

    /// <summary>
    /// DELETE 写操作（取消收藏/取关/删历史），返回是否成功。
    /// </summary>
    public async Task<bool> DeleteVoidAsync(string path, string? accessToken, CancellationToken ct = default)
    {
        try
        {
            var client = CreateApiClient(accessToken);
            var response = await client.DeleteAsync(path, ct);
            // 改动说明（2026-12-14 账号合并）：401 显式抛出，否则会被下面 catch 吞成 false
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                response.EnsureSuccessStatusCode();
            }
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            // 401 不吞：透传客户端以触发重新登录（见 GET 同款注释）
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "API DELETE {Path} 失败", path);
            return false;
        }
    }

    /// <summary>
    /// DELETE 带结果透传（v1.13.0 撤销应答用）：镜像 PostWithResultAsync 语义，把上游状态码/错误码/detail 前传给前端。
    /// </summary>
    public async Task<ApiCallResult<T>> DeleteWithResultAsync<T>(
        string path, string? accessToken = null, CancellationToken ct = default) where T : class
    {
        HttpResponseMessage response;
        try
        {
            var client = CreateApiClient(accessToken);
            response = await client.DeleteAsync(path, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "API DELETE {Path} 建连失败", path);
            return new ApiCallResult<T>(false, 502, null, "UPSTREAM_UNREACHABLE", "上游服务连接失败，请稍后重试", default);
        }
        using (response)
        {
            var status = (int)response.StatusCode;
            var text = await response.Content.ReadAsStringAsync(ct);
            JsonElement bodyJson = default;
            if (!string.IsNullOrWhiteSpace(text))
            {
                try { bodyJson = JsonDocument.Parse(text).RootElement.Clone(); }
                catch (JsonException) { /* 非 JSON 体（如网关 HTML），保留默认由 ErrorText 兜底 */ }
            }
            var errCode = GetExtFromBody(bodyJson, "code");
            var errText = GetExtFromBody(bodyJson, "detail")
                       ?? GetExtFromBody(bodyJson, "message")
                       ?? GetExtFromBody(bodyJson, "title");
            if (response.IsSuccessStatusCode)
            {
                T? data = null;
                if (bodyJson.ValueKind == JsonValueKind.Object)
                {
                    try
                    {
                        var wrapper = JsonSerializer.Deserialize<ApiResponseWrapper<T>>(bodyJson.GetRawText(), JsonOptions);
                        data = wrapper?.Data;
                    }
                    catch (JsonException ex)
                    {
                        _logger.LogWarning(ex, "API DELETE {Path} 响应解析失败", path);
                        return new ApiCallResult<T>(false, status, null, "RESPONSE_PARSE_ERROR", "响应解析失败", bodyJson);
                    }
                }
                return new ApiCallResult<T>(true, status, data, null, null, bodyJson);
            }
            return new ApiCallResult<T>(false, status, null, errCode, errText, bodyJson);
        }
    }

    /// <summary>
    /// 标准 API 响应包装结构
    /// </summary>
    private record ApiResponseWrapper<T>(bool Success, int Code, T? Data, string? Message) where T : class;

    /// <summary>
    /// 带错误透传的调用结果：成功含 Data，失败含 StatusCode/ErrorCode/ErrorText 及原始 ErrorBody
    /// </summary>
    public sealed record ApiCallResult<T>(
        bool Success,
        int StatusCode,
        T? Data,
        string? ErrorCode,
        string? ErrorText,
        JsonElement ErrorBody) where T : class
    {
        /// <summary>读取错误 body 的扩展字段（顶层或嵌套 extensions）</summary>
        public string? GetExtension(string key) => GetExtFromBody(ErrorBody, key);
    }

    /// <summary>
    /// 分页数据结构
    /// </summary>
    public record PagedResult<T>(List<T> Items, int TotalCount, int Page, int PageSize) where T : class;
}
