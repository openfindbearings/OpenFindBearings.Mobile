# Mobile BFF API 端点说明 v1.8.33

## 概述

OpenFindBearings.Mobile 作为移动端 BFF，所有端点统一挂载在 `/mobile` 前缀下。BFF 代理后端 API（`http://openfindbearings-api:80`）和 Identity（`http://openfindbearings-identity:80`）的调用，前端无需直接访问这两个服务。

路由按资源子组注册（Program.cs）：`/mobile/bearings/*`、`/mobile/merchants/*`、`/mobile/me/*`、`/mobile/auth/*`；`/mobile/home` 与 `/mobile/profile` 挂在 `/mobile` 根下。

> 媒体图片**不再经 BFF 代理**：v1.4.0 删除 `/mobile/media/**` 转发端点（应用逐字节代理图片是反模式）。改由独立 nginx 媒体服务在 `<your-bff-domain>/media/**` 直出（见 `OpenFindBearings.Api/deploy/k3s/media-server.yml`），前端 `getMediaBase()` 拼 base，媒体源 base 经 `GET /mobile/config` 的 `mediaBaseUrl` 下发。

## 变更日志

| 版本 | 日期 | 变更 |
|------|------|------|
| v1.8.33 | 2026-12-26 | **公开登录能力（+1 匿名端点）**：新增 `GET /mobile/auth/login-capabilities`，透传 Identity `GET /api/auth/login-capabilities?clientId={ClientId}`；返回 `{ success, password, sms, social, scenarios }`（仅布尔值与场景字典，无密钥/配置原文）；上游失败返回 502 `UPSTREAM_ERROR`，前端兜底只显示必需项（短信/密码/微信小程序）；认证端点数 6 → 7 |
| v1.8.32 | 2026-12-13 | **手机号格式校验收口 Identity（无新增端点）**：删除 Login/SendCode/LoginSms 三处 BFF 本地校验及 `IsChineseMobile`/`PhoneInvalid` 私有方法（原 `^1[3-9]\d{9}$` 只认裸 11 位，与 Identity 存储/返回的 +86 E.164 不一致，换绑手机号「验证原号 → 发送验证码」必 400 PHONE_INVALID）；格式校验唯一权威收敛到 Identity（libphonenumber-csharp + E.164 归一），BFF 只转发并透传错误文案；同时补 `SMS_INVALID` 中文映射（不再直出 Identity 英文原文） |
| v1.8.31 | 2026-12-07 | **信息撮合入口划界（无新增端点）**：`GET /mobile/summary` 响应 `MySummaryDto` 移除 `PendingShipCount`（服务权益无物流，恒 0），只保留 `benefitCount`；`MallOrderResponse` 删除物流字段 `ShipStatus` / `ShipTracking` / `ShippedAt` / `ReceivedAt`，兑换记录只表达即时生效状态 |
| v1.8.30 | 2026-12-03 | **我的页快捷卡片自定义（+1 端点）**：新增 `PUT /mobile/my-grid-keys` 透传 API `/api/me/my-grid-keys`（最多 7 个功能键，空数组表示清空）；`GET /mobile/profile` 响应新增 `myGridKeys`（null=从未设置，前端用默认组合） |
| v1.8.29 | 2026-11-30 | **错误语义与资料双写修复（无新增端点）**：① `PUT /mobile/profile` 头像先拼绝对 URL 再同步 Identity，同步失败不再静默（返回"资料已保存，但账号头像/昵称同步失败"）；② `POST /mobile/games/{key}/result` 改透传上游状态码与错误文案，不再把失败当成功；③ `POST /mobile/auth/send-code` 透出上游失败原因（配额超限/发送过频）而非统一"发送失败" |
| v1.8.26 | 2026-11-20 | **分享素材转发（+2 端点）**：新增匿名 `GET /mobile/share/qr`、`GET /mobile/share/poster`，透明转发 API 生成的二维码/海报 PNG；二维码与海报统一由 API 生成（API 侧落对象存储缓存），BFF 不再参与图片合成 || v1.8.23 | 2026-11-12 | **关注/取关失败原因透传（无新增端点）**：`POST`/`DELETE /mobile/me/follows/{merchantId}` 由 `PostVoidAsync`/`DeleteVoidAsync` 改走 `PostWithResultAsync`/`DeleteWithResultAsync`，把 API 的具体原因原样下发——「已关注过该商家」「不能关注自己的商户」「商家不存在」等，不再统一吞成「关注失败或已关注过」。响应仍为 `{ success, message, code? }`（200），成功文案不变 |
| v1.8.22 | 2026-11-11 | **品牌与类型档案透传（无新增端点）**：`/mobile/bearings/{id}` 与 `/mobile/bearings/by-code/{code}` 响应新增 `brandProfile` / `typeProfile`（品牌：国家/成立年份/母公司/官网/简介/优势产品/后缀说明/主要应用；类型：英文名/简介/结构特征/承载特性/常用前置/主要应用/是否可分离/结构图），字段全部可空，前端按有值渲染折叠卡 |
| v1.8.21 | 2026-11-06 | **商品批量维护代理（+1 端点）**：新增 `POST /mobile/merchant/bearings/batch`，透传 API `/api/merchant/bearings/batch` 的 `{ action, ids, percent?, restockEta? }` 与逐件结果 `{ succeeded, skipped, results[] }`（含 `oldPriceDescription`/`newPriceDescription`），上游失败原因原样透传 |
| v1.8.20 | 2026-11-02 | **寻货管理权代办（无新增端点）**：`SourcingMerchantDemandItem` 新增 `CanManage` 透传（API `canManage` = 经办人本人或本店在职管理员），前端据此出/藏删除、转公开、多选入口；`IsMine` 语义收窄为"当前用户是经办人"（展示"由我发布"）。批量删除/取消/转公开/选定由 API 侧支持管理员代办，BFF 端点与请求体不变 |
| v1.8.19 | 2026-11-01 | **商家等级徽章统一（无新增端点）**：`MerchantItem` 新增 `Grade`/`GradeDisplay` 透传（API `MerchantDto` 本就有这两个字段，此前 BFF 记录未声明，导致 Taro 搜索商家 Tab 只能显示"· 已认证"文本）。前端据此在搜索列表、型号详情在售商家行、商家详情头部统一渲染"身份徽章 + 等级徽章"，并把互联网来源商家显示为「互联网」（库里同为 Ordinary，但无账号、未入驻） |
| v1.8.18 | 2026-10-30 | **互联网数据展示 + 搜索结果分流（无新增端点）**：`MerchantItem`/`MerchantDetail` 新增 `IsInternetSource`，`MerchantDetail` 新增 `Contact`（`MerchantContactItem`：联系人/固话/脱敏手机/邮箱/地址，仅互联网来源商家下发）；`BearingMerchantItem` 新增 `IsInternetSource`/`ContactPhone`；`BearingItem` 新增 `VerifiedMerchantCount`（认证商家有货家数，前端据此给「寻货」入口或仅标互联网数据） |
| v1.8.17 | 2026-10-29 | **意见反馈三端点**（`/mobile/me/feedback`）：`POST /images`（multipart `file`，透传 API `/api/me/feedback/images`，上传失败经 `UpstreamUploadException` 透传原因）、`POST /feedback`（透传分类/内容/图片/联系方式，限额与校验失败原因走 `PostWithResultAsync` 透传）、`GET /feedback`（本人反馈分页，含 `status`/`statusText`/`adminReply`/`repliedAt`）。新增 DTO `SubmitFeedbackBody`、`FeedbackItem` |
| v1.8.16 | 2026-10-27 | 商家商品图链路修复：`MyMerchantBearingItem.ImageUrls` 加 `JsonPropertyName("merchantImageUrls")`（原字段名与 API 不符，图片列表恒空、缩略图与删除/设首图入口全部消失）；`MallFeedItem` 追加 `CoverImageUrl`/`MerchantImageUrls`（原记录丢弃商家实拍图，商城卡片只能回退型号主图）；图片上传端点捕获 `UpstreamUploadException` 并透传真实失败原因（原为未捕获异常 → 空体 500）；图片排序改用新增的 `ApiClient.PutWithResultAsync` 透传上游文案 |
| v1.8.15 | 2026-10-27 | 新增商家商品实拍图三端点：`POST /mobile/merchant/bearings/{id}/images`（multipart `file`，最多 3 张、单张 5MB）、`DELETE .../images?url=`、`PUT .../images/order`（body `{urls}`），均透传 API `/api/merchant/bearings/{id}/images*`；`POST /mobile/merchant/bearings` 创建成功新增返回 `id`（前端新建后立即上传图片）；`MyMerchantBearingItem` 增 `imageUrls`/`coverImageUrl`；型号在售商家 `BearingMerchantItem` 与店铺页 `MerchantBearingItem` 增 `coverImageUrl`（商家首图，无图为空） |
| v1.8.14 | 2026-10-25 | `GET /mobile/bearings/{id}/merchants` 的 `BearingMerchantItem` 新增 `invitable`（认证 + 生效 + 未软删），供前端过滤邀请候选与邀请入口；缺省 `true` 以兼容旧版 API（服务端仍逐家校验）。`/mobile/mall/feed` 不再透传 `verifiedOnly`（API 已固定认证过滤）。`SourcingPublishRequest.InvitedMerchantIds` 注释订正：空值不再等于"全部匹配" |
| v1.8.13 | 2026-10-25 | `GET /mobile/merchants/search` 新增 `excludeInternet` 查询参数并透传上游：互联网来源商家没有账号、收不到站内信，寻货邀请候选必须排除，否则会出现"已通知 N 家"实际无人收到。其余路由与响应结构不变 |
| v1.8.12 | 2026-10-23 | 同类必填陷阱一次扫净：把仍是裸必填参数的端点全部改为可空并兜底默认值。`/mobile/sourcing/demands`（`onlyOpen`、`page`、`pageSize`，`onlyOpen` 缺省按 true）、`/mobile/sourcing/conversations`、`/mobile/sourcing/conversations/{demandId}/{merchantId}/messages`（`limit` 缺省 30、上限 50）、`/mobile/notifications`、`/mobile/points/transactions`、`/mobile/merchants/claimable`、`/mobile/merchant/bearings`、`/mobile/merchant/treasury/transactions`、`/mobile/merchant/gift-orders`，以及 `MallEndpoints.MallFeedQuery` 的 `Page`/`PageSize`。至此 BFF 全部列表端点不带分页参数也能取到第 1 页 20 条（详见文末"本版增量"） |
| v1.8.11 | 2026-10-23 | 分页参数不再被当作必填（**契约不变，仅缺省值生效**）：`[AsParameters]` 会把非空值类型属性判为必填查询参数，此前调用方不带 `page`/`pageSize` 时端点直接返回 400 空体。`BearingEndpoints.SearchParams`/`MerchantQuery`、`MerchantEndpoints.SearchParams`/`BearingQuery`、`ProfileEndpoints.PageQuery` 的分页字段统一改为可空，并在拼上游路径时兜底第 1 页、20 条。涉及 `/mobile/bearings/search`、`/mobile/bearings/{id}/merchants`、`/mobile/merchants/search`、`/mobile/merchants/{id}/bearings`、`/mobile/me/favorites/bearings`、`/mobile/me/follows/merchants`、`/mobile/me/history/*`、`/mobile/me/corrections` 与 `/mobile/mall/feed`（详见文末"本版增量"） |
| v1.8.10 | 2026-10-22 | `GET /mobile/mall/feed` 失败不再兜底成 200 空列表：上游 4xx/5xx 经 `BffProxy.Result` 透传状态码与 `message`，上游成功但响应体解析不出分页数据时返回 502「商城货源响应解析失败」。此前该端点把任何上游故障吞成空列表，前端只能显示「暂无货源」，掩盖真实错误（测试服商城全空即由此暴露为数据问题）。**响应成功结构不变** |
| v1.8.9 | 2026-10-20 | 随 API 02 v1.58.1（有效期制审计修复，**BFF 无新增路由**）：`GET /mobile/points/merchant-grade` 的 `MerchantGradeResponse` 补下发 `GraceDays`（在售不足保级天数，供等级页文案不硬编码）；其余（回执 `CountedAt`、退款口径、扣分幂等键、普通档无加成、牌级到期提醒）均为 API 内部行为，BFF 原样透传。 |
| v1.8.8 | 2026-10-20 | 随 API 02 v1.58.0（商家牌级 180 天有效期制，**无破坏性变更**）：① `GET /mobile/points/merchant-grade` 的 `windowDays` 改 `periodDays`，新增 `requiredDeals`/`periodStartAt`/`periodEndAt`/`downgradeTo`（BFF DTO 同步新形状）；② 新增匿名代理 `GET /mobile/points/merchant-grade/rules`（一期天数、保级天数、在售与成交阈值、四档说明）；③ 商家列表/详情继续只下发 `grade`/`gradeDisplay`，有效期字段由 Admin 直连 API 使用、不经 BFF。详见文末"本版增量" |
| v1.8.7 | 2026-10-20 | 随 API 02 v1.57.2（**术语统一，BFF 无路由/字段变更**）：文档与代码注释中「公开招标 / 邀标」改为「公开 / 邀请」，`/mobile/sourcing/*` 代理路径、请求体 `visibility`/`invitedMerchantIds` 与响应字段均不变 |
| v1.8.6 | 2026-10-20 | 随 API 02 v1.57.1（寻货收口修复，**BFF 无新增路由**）：① `GET /mobile/bearings/{id}/merchants` 透传商家卡级 `grade`/`gradeDisplay`（与「已认证」徽章并列，认证是类型、卡级是等级）；② `GET /mobile/sourcing/demands/{id}` 的 `myFeedback` 增 `note`（未计分原因）；③ 应答摘要透传 `merchantGrade`/`merchantGradeDisplay`；④ 会话只读口径与未读聚合计数随上游调整，BFF 原样透传。详见文末"本版增量" |
| v1.8.5 | 2026-10-19 | 随 API 02 v1.57.0（商家卡级 + 成交回执 + T1 会话 + 电话单向）：寻货组新增 5 个代理——`POST /mobile/sourcing/responses/{id}/feedback`（成交回执）、`GET /mobile/sourcing/conversations`（会话列表，含双侧视角与未读）、`GET /mobile/sourcing/conversations/unread-count`、`GET|POST /mobile/sourcing/conversations/{demandId}/{merchantId}/messages`（分页拉取 / 发送）、`POST /mobile/sourcing/conversations/{demandId}/{merchantId}/read`（标记已读）。契约变化：`GET /mobile/sourcing/demands/{id}` 不再下发 `publisherContact`（电话单向，商家侧永不返回需求方号码），改下发 `contactUnlockedAt`/`selectedResponseId`/`canFeedback`/`myFeedback`；`GET /mobile/sourcing/opportunities` 商家可见商机不含需求方号码；`GET /mobile/points/merchant-grade` 透传 `dealCount`/`windowDays`/`onSaleMin`/`silverDealMin`/`goldDealMin`/`nextTier`。详见文末"本版增量" |
| v1.8.4 | 2026-10-19 | 随 API 02 v1.56.0 的寻货边界收口（**BFF 无新增路由**）：① `POST /mobile/sourcing/demands` 透传客户端 `Idempotency-Key` 请求头（`SourcingEndpoints` 读头 → `ApiClient.PostWithResultAsync` 新增可选 `headers` 参数转发；缺省不带头）——上游据此去重，网络重试/连续点击重放返回原单、不重复扣分；② `DELETE /mobile/sourcing/demands/{id}/respond` 撤销语义由"删行"改"置 Cancelled"，BFF 无感知（原样透传结果）；③ 治理输出透传 `isDeleted`（Admin 侧使用）。详见文末"本版增量" |
| v1.8.3 | 2026-10-19 | 随 API 02 v1.55.0 的邀请边界补全（**BFF 无路由/字段改动**）：寻货发布响应字段由 `notifiedMerchantCount` 更名 `recipientMerchantCount`——BFF 以 `PostWithResultAsync<object>` 原样透传，前端读取端已同步更名；`GET /mobile/sourcing/matched` 的邀请聚合口径、`POST /mobile/sourcing/demands` 的 `visibility`/`invitedMerchantIds` 透传与 `publish-public` 代理行为均不变；分享落地页描述文案「查看在售商家并询价」改「查看在售商家并邀请报价」（单据类型只有公开/邀请，`/s/bearing/{id}` 与 `/s/merchant/{id}` 不变） |
| v1.8.2 | 2026-10-19 | 寻货公开/邀请（对齐 API《02 v1.54.0》《搜索寻货与数据可信联动设计 v1.2.0》）：新增 `POST /mobile/sourcing/demands/{id}/publish-public` 代理（转为公开）；`POST /mobile/sourcing/demands` 请求体 `targetMerchantId` → `visibility`+`invitedMerchantIds` 透传、响应 `matchedMerchantCount` → `notifiedMerchantCount` 透传；寻货详情/我的寻货/商户寻货/`matched`/`opportunities` 透传 `isPrivate`。详见文末"本版增量" |
| v1.8.1 | 2026-10-18 | 替代品字典化（对齐 API《02 v1.52.0》《16-替代品治理设计 v2.0.0》）：删除 `POST/GET /mobile/merchant/interchanges` 两个代理（商家替代候选流取消，上游端点已删）；`GET /mobile/bearings/{id}/interchanges` 语义改为"该轴承全部生效替代关系"（审核态过滤随状态机删除，行为等价）。详见文末"本版增量" |
| v1.8.0 | 2026-10-16 | 分享落地页：新增匿名端点 `GET /s/bearing/{id}`、`GET /s/merchant/{id}`——服务端渲染 HTML（注入 Open Graph og 元信息供微信/社交抓取成图文卡片）并自动跳转 H5 对应页；由 H5 镜像 nginx 将 `/s/` 反代到 BFF，故分享链接落在 H5 域名下。BFF 新增 `Share` 配置节（`H5BaseUrl`/`MediaBaseUrl`）。详见文末"本版增量" |
| v1.7.0 | 2026-10-15 | 搜索—寻货—认证商家与数据可信联动（对齐 API《02 v1.49.0》《搜索寻货与数据可信联动设计 v1.0.0》）：新增 `GET/PUT /mobile/notifications/preferences`（通知偏好回显/保存）、`GET /mobile/sourcing/matched`（为你匹配的寻货，商家侧聚合 tab）；变更 `POST /mobile/sourcing/demands`（请求体加 `targetMerchantId` 定向询价透传）、`GET /mobile/sourcing/demands/{id}`（输出加 `isTargeted`）、`GET /mobile/bearings/{id}`（加 `dataSource`）、`GET /mobile/bearings/{id}/merchants`（加 `isVerified`）、`GET /mobile/merchants/{id}`（公共面移除 phone/mobile/email，contact 仅本商户成员自看下发）。明细见文末"本版增量" |
| v1.6.0 | 2026-10-13 | 商家商品审核/删除 + 替代品三级治理：新增 `DELETE /mobile/merchant/bearings/{id}`（删除代理，失败原因透传）、`POST/GET /mobile/merchant/interchanges`（商家提交替代候选 / 我的提交）；变更 `GET /mobile/bearings/{id}/interchanges`（只返回已生效、富 DTO 含 typeLabel/方向）、`GET /mobile/merchant/bearings`（契约改 `saleState`+`reviewStatus`）、`GET /mobile/mall/feed`（卡片含 saleState）。明细见文末"本版增量" |
| v1.5.0 | 2026-09-30 | 新增 `GET /mobile/brands`（品牌字典，匿名，发现页寻货筛选面板数据源，代理 API `/api/brands` 不复用 `/home` 聚合）；寻货 feed 代理契约变更：`GET /mobile/sourcing/demands` 删 `mineOnly`、增 `brand`/`region`/`sort`（对齐 API《02 v1.44.0》《BFF 设计 v1.12.0》；feed 端点此前未入本表明细，此行仅记契约变更） |
| v1.5.0（同版追加） | 2026-10-01 | 新增 `DELETE /mobile/sourcing/demands/{id}/respond` 撤销应答代理（对齐 API《02 v1.45.0》同版追加 +《BFF 设计 v1.13.0》同版追加）：登录+当前商户，透传 API 云端错误（PROXY_FAIL/上游错误码），`ApiClient` 新增 `DeleteWithResultAsync<T>`；寻货组端点数 +1 |
| v1.4.0 | 2026-09-16 | 媒体代理退役：删除 `MediaEndpoints.cs` 及 `/mobile/media/**` 注册、`ApiClient.GetRawAsync`、`MeEndpoints.PublicUrl`。图片改由独立 nginx 媒体服务 `/media/**` 直出；头像/商户 Logo 上传端点原样返回 API 落库的**相对媒体键**（不再拼绝对 URL，host 由前端拼媒体源）。`GET /mobile/config` 响应新增 `mediaBaseUrl` 字段供前端覆盖媒体源 |
| v1.3.0 | 2026-09-14 | 配置与版本端点：① 新增 `GET /mobile/config`（代理 API `/api/mobile/config`，匿名）——修复 Taro `getSiteConfig()` 因 BFF 缺该路由恒 404 的问题；② 新增 `GET /mobile/version/check`（代理 API `/api/mobile/version/check`，匿名，透传 currentVersion/platform）配合移动端版本更新功能 |
| v1.2.0 | 2026-09-11 | 代码审查对齐：① 补充 `/me` 端点组（收藏/关注/历史/资料编辑/头像上传，18 个端点）；② 补充 `/media` 媒体代理；③ 补充认证端点 register/logout；④ 补充手机号格式校验；⑤ 轴承搜索补充 8 个缺失参数（BrandId/BearingTypeId/SortBy/SortOrder/6 维度范围）；⑥ 商家搜索补充 SortBy/SortOrder；⑦ 修正 favorites/followed DTO 为嵌套结构（含 CreatedAt）；⑧ 修正端点计数；⑨ 修正 PagedResult 无 totalPages 字段 |
| v1.1.0 | 2026-09-08 | 路由按资源子组注册；BFF→API 附带 X-Internal-Token；用户资料路径修正；商家 DTO 字段对齐 |
| v1.0.0 | 2026-09-01 | 初始版本 |

## 端点总览

| 分组 | 端点数 | 认证要求 |
|------|--------|----------|
| 首页聚合与字典 | 2 | 无需登录 |
| 轴承 | 5 | 无需登录 |
| 商家 | 5 | 公开端点无需登录，入驻申请需登录 |
| 商家管理 | 23 | 需登录（Bearer JWT）+ X-Merchant-Id 成员/管理员校验 |
| 用户资料（读） | 3 | 需登录（Bearer JWT） |
| 个人中心（写） | 18 | 需登录（Bearer JWT） |
| 配置与版本 | 2 | 无需登录 |
| 认证 | 7 | 无需登录（受 IP 限流） |

## 公开端点（无需登录）

### GET /mobile/home

首页聚合数据，一次请求返回热门轴承、推荐商家、品牌列表、类型列表。

**响应示例**：

```json
{
  "hotBearings": [
    {
      "id": "uuid",
      "partNumber": "6205-2RS",
      "oldNumber": "180205",
      "bearingType": "深沟球轴承",
      "innerDiameter": 25,
      "outerDiameter": 52,
      "width": 15,
      "brandName": "SKF",
      "image3DUrl": "/images/bearings/3d/....gif",
      "image2DUrl": "/images/bearings/2d/....jpg"
    }
  ],
  "merchants": [
    {
      "id": "uuid",
      "name": "洛阳轴承",
      "companyName": "洛阳某某有限公司",
      "isVerified": true,
      "productCount": 123,
      "logoUrl": "/images/merchants/....jpg"
    }
  ],
  "brands": [
    { "id": "uuid", "name": "SKF" }
  ],
  "bearingTypes": [
    { "id": "uuid", "name": "深沟球轴承" }
  ]
}
```

### GET /mobile/brands

品牌字典（v1.5.0 新增，匿名）：发现页寻货筛选面板数据源，代理 API `/api/brands`。独立轻量端点、不复用 `/home` 聚合，避免为品牌列表拉整页数据。

**响应示例**：

```json
[
  { "id": "uuid", "name": "SKF", "country": "瑞典" }
]
```

### GET /mobile/bearings/search

搜索轴承，支持关键字、品牌、类型、ID 精确匹配、排序、尺寸范围筛选。

**查询参数**：

| 参数 | 类型 | 必填 | 默认 | 说明 |
|------|------|------|------|------|
| keyword | string | 否 | - | 型号/品牌/旧代号关键词 |
| brandName | string | 否 | - | 品牌名精确筛选 |
| brandId | Guid | 否 | - | 品牌 ID 精确筛选 |
| bearingType | string | 否 | - | 类型名精确筛选 |
| bearingTypeId | Guid | 否 | - | 类型 ID 精确筛选 |
| sortBy | string | 否 | - | 排序字段（partNumber/brandName 等） |
| sortOrder | string | 否 | asc | 排序方向（asc/desc） |
| minInnerDiameter | decimal | 否 | - | 最小内径（mm） |
| maxInnerDiameter | decimal | 否 | - | 最大内径（mm） |
| minOuterDiameter | decimal | 否 | - | 最小外径（mm） |
| maxOuterDiameter | decimal | 否 | - | 最大外径（mm） |
| minWidth | decimal | 否 | - | 最小宽度（mm） |
| maxWidth | decimal | 否 | - | 最大宽度（mm） |
| page | int | 否 | 1 | 页码 |
| pageSize | int | 否 | 20 | 每页条数 |

**响应**：分页结构 `PagedResult<BearingItem>`

```json
{
  "items": [
    {
      "id": "uuid",
      "partNumber": "6205-2RS",
      "oldNumber": "180205",
      "bearingType": "深沟球轴承",
      "innerDiameter": 25,
      "outerDiameter": 52,
      "width": 15,
      "brandName": "SKF",
      "image3DUrl": null,
      "image2DUrl": "/images/bearings/2d/....jpg"
    }
  ],
  "totalCount": 1234,
  "page": 1,
  "pageSize": 20
}
```

### GET /mobile/bearings/{id}

获取轴承详情，包含完整参数（尺寸、重量、英文名）和浏览/收藏计数。

**路径参数**：`id` — 轴承 GUID

**响应**：

```json
{
  "id": "uuid",
  "partNumber": "6205-2RS",
  "oldNumber": "180205",
  "englishName": "Deep Groove Ball Bearing",
  "bearingType": "深沟球轴承",
  "innerDiameter": 25,
  "outerDiameter": 52,
  "width": 15,
  "weight": 0.13,
  "brandName": "SKF",
  "brandCountry": "瑞典",
  "image3DUrl": "/images/...",
  "image2DUrl": "/images/...",
  "viewCount": 1234,
  "favoriteCount": 56
}
```

### GET /mobile/bearings/{id}/merchants

获取某轴承的在售商家列表。

**路径参数**：`id` — 轴承 GUID

**查询参数**：`page`（默认 1）、`pageSize`（默认 20）

**响应**：分页结构，每项包含 `merchantId`、`merchantName`、`price`（价格描述文本）、`isOnSale`。

### GET /mobile/bearings/{id}/interchanges

获取轴承替代品列表。

**路径参数**：`id` — 轴承 GUID

**响应**：数组，每项包含 `id`、`partNumber`、`brandName`、`bearingType`、`interchangeType`、`typeLabel`（标准等效替代 / 条件替代（需评估）/ 仅供参考）、`confidence`、`isBidirectional`、`remarks` 及方向标注。仅返回**已生效**（审核通过）的替代关系；双向关系按"源 ∪ 目标"合并展开。

---

## 商家端点

### GET /mobile/merchants/search

搜索商家，支持关键字、认证状态筛选、排序。

**查询参数**：

| 参数 | 类型 | 必填 | 默认 | 说明 |
|------|------|------|------|------|
| keyword | string | 否 | - | 商家名关键词 |
| verifiedOnly | bool | 否 | - | 仅已认证商家 |
| excludeInternet | bool | 否 | - | 排除互联网来源商家（v1.8.13；这类商家无账号、收不到站内信，寻货邀请候选须排除） |
| sortBy | string | 否 | - | 排序字段 |
| sortOrder | string | 否 | asc | 排序方向 |
| page | int | 否 | 1 | 页码 |
| pageSize | int | 否 | 20 | 每页条数 |

**响应**：分页结构 `PagedResult<MerchantItem>`

```json
{
  "items": [
    {
      "id": "uuid",
      "name": "洛阳轴承",
      "companyName": "洛阳某某有限公司",
      "type": "Distributor",
      "typeDisplay": "分销商",
      "isVerified": true,
      "status": "Active",
      "productCount": 123,
      "logoUrl": "/images/merchants/....jpg",
      "isInternetSource": false,
      "grade": "Bronze",
      "gradeDisplay": "铜牌"
    }
  ],
  "totalCount": 690,
  "page": 1,
  "pageSize": 20
}
```

> 等级徽章口径（v1.8.19）：`grade` 为枚举名（`Ordinary`/`Bronze`/`Silver`/`Gold`），`gradeDisplay` 为中文展示名（普通/铜牌/银牌/金牌）。`isInternetSource=true` 的商家在库里同样是 `Ordinary`，但它没有账号、尚未入驻，前端统一显示为「互联网」而不是「普通」，避免"来源"与"等级"两套标签并列。

### GET /mobile/merchants/{id}

获取商家详情。

**路径参数**：`id` — 商家 GUID

**响应**：

```json
{
  "id": "uuid",
  "name": "洛阳轴承",
  "companyName": "洛阳某某有限公司",
  "type": "经销商",
  "contactPerson": "张经理",
  "phone": "0379-...",
  "mobile": "13800138000",
  "email": "...",
  "address": "...",
  "isVerified": true,
  "status": "Active",
  "grade": "...",
  "followerCount": 0,
  "productCount": 123,
  "logoUrl": "/images/merchants/....jpg"
}
```

### GET /mobile/merchants/{id}/bearings

获取商家在售商品列表。

**路径参数**：`id` — 商家 GUID

**查询参数**：`page`（默认 1）、`pageSize`（默认 20）

**响应**：分页结构，每项包含 `bearingId`、`bearingPartNumber`、`oldNumber`、`bearingTypeName`、`brandName`、尺寸三字段、`price`、`isOnSale`。

### POST /mobile/merchants/apply

商家入驻申请。**需要登录**。

**请求体**：

```json
{
  "contactName": "张经理",
  "phone": "13800138000",
  "description": "主营轴承销售",
  "licenseUrl": "https://..."
}
```

**响应**：

```json
{
  "message": "申请已提交，等待审核"
}
```

---

## 用户资料端点（需登录，读）

所有端点需要 `Authorization: Bearer {token}` 头。

### GET /mobile/profile

获取当前用户资料（聚合 Identity 用户信息 + 业务扩展字段）。

**响应**：

```json
{
  "id": "uuid",
  "userName": "13800138000",
  "phoneNumber": "13800138000",
  "isActive": true,
  "createdAt": "2026-08-31T12:00:00Z",
  "lastLoginAt": "2026-09-01T10:00:00Z",
  "myGridKeys": ["favorites", "followed"]
}
```

### GET /mobile/favorites

获取当前用户的收藏轴承列表。

**查询参数**：`page`（默认 1）、`pageSize`（默认 20）

**响应**：分页结构，每项为嵌套对象：

```json
{
  "items": [
    {
      "id": "favorite-uuid",
      "createdAt": "2026-09-01T10:00:00Z",
      "bearing": {
        "id": "bearing-uuid",
        "partNumber": "6205-2RS",
        "brandName": "SKF",
        "image3DUrl": "/images/..."
      }
    }
  ],
  "totalCount": 5,
  "page": 1,
  "pageSize": 20
}
```

### GET /mobile/followed

获取当前用户的关注商家列表。

**查询参数**：`page`（默认 1）、`pageSize`（默认 20）

**响应**：分页结构，每项为嵌套对象：

```json
{
  "items": [
    {
      "id": "follow-uuid",
      "createdAt": "2026-09-01T10:00:00Z",
      "merchant": {
        "id": "merchant-uuid",
        "name": "洛阳轴承",
        "isVerified": true
      }
    }
  ],
  "totalCount": 3,
  "page": 1,
  "pageSize": 20
}
```

---

## 个人中心端点（需登录，写）

所有端点需要 `Authorization: Bearer {token}` 头，路径挂在 `/mobile/me/*`。

### 收藏轴承

| 方法 | 路径 | 说明 |
|------|------|------|
| POST | `/mobile/me/favorites/{bearingId}` | 收藏轴承 |
| DELETE | `/mobile/me/favorites/{bearingId}` | 取消收藏 |
| GET | `/mobile/me/favorites/{bearingId}/check` | 检查是否已收藏 |

### 关注商家

| 方法 | 路径 | 说明 |
|------|------|------|
| POST | `/mobile/me/follows/{merchantId}` | 关注商家（失败原因透传：已关注过 / 不能关注自己的商户） |
| DELETE | `/mobile/me/follows/{merchantId}` | 取消关注（失败原因透传） |
| GET | `/mobile/me/follows/{merchantId}/check` | 检查是否已关注 |

### 浏览历史

| 方法 | 路径 | 说明 |
|------|------|------|
| GET | `/mobile/me/history/bearings` | 轴承浏览历史（分页） |
| GET | `/mobile/me/history/merchants` | 商家浏览历史（分页） |
| POST | `/mobile/me/history/bearings/{bearingId}` | 上报浏览记录 |
| POST | `/mobile/me/history/merchants/{merchantId}` | 上报浏览记录 |
| DELETE | `/mobile/me/history/bearings/{bearingId}` | 删除单条历史 |
| DELETE | `/mobile/me/history/merchants/{merchantId}` | 删除单条历史 |
| DELETE | `/mobile/me/history/clear` | 清空全部历史 |

### 个人资料编辑

| 方法 | 路径 | 说明 |
|------|------|------|
| PUT | `/mobile/me/profile` | 编辑资料（双写 Identity + API） |
| POST | `/mobile/me/avatar` | 上传头像（jpg/png/webp，≤2MB） |
| PUT | `/mobile/my-grid-keys` | 保存我的页快捷卡片（最多 7 个功能键，空数组=清空；未知 key 由前端过滤） |

### 意见反馈（v1.8.17）

| 方法 | 路径 | 说明 |
|------|------|------|
| POST | `/mobile/me/feedback/images` | 上传反馈附件（multipart `file`，jpg/png/webp、≤5MB），返回 `{ success, url }` |
| POST | `/mobile/me/feedback` | 提交反馈（`category` 0-3、`content` 5–1000 字、`imageUrls` ≤3、`contact` 选填） |
| GET | `/mobile/me/feedback` | 我的反馈分页（`?page=&pageSize=`） |

```typescript
interface SubmitFeedbackBody { category: number; content: string; imageUrls?: string[]; contact?: string }
interface FeedbackItem {
  id: string; category: string; categoryText: string; content: string; imageUrls: string[];
  status: string; statusText: string; adminReply: string | null; repliedAt: string | null; createdAt: string;
}
```

- 提交端点统一返回 `{ success, message }`：每日限额（API `Business.FeedbackDailyLimit`）与内容校验失败的原因原样透传。
- 上传端点失败返回 `{ success:false, message }`（上游真实原因），不会吞成 500。

**PUT /mobile/me/profile 请求体**：

```json
{
  "nickname": "张三",
  "occupation": "工程师",
  "companyName": "某某公司",
  "industry": "机械制造"
}
```

> BFF 双写：Identity（nickname/pictureUrl）+ API（nickname/avatar/occupation/companyName/industry）。

---

## 配置与版本端点（匿名）

改动说明：版本更新功能上线，新增两条匿名只读代理，注册于 `mobile.MapConfigEndpoints()`（ConfigEndpoints.cs）。

### GET /mobile/config

代理 API `GET /api/mobile/config`，返回站点配置与版本相关字段（siteName/siteDescription/siteBeiAn/customerService/appVersion/downloadUrl/forceUpdate）。修复原 Taro `getSiteConfig()` 因 BFF 缺该路由恒 404。

### GET /mobile/version/check?currentVersion=&platform=

代理 API `GET /api/mobile/version/check`，透传 `currentVersion`/`platform`（`Uri.EscapeDataString` 转义，版本串含 `+` 等 query 保留字符）。返回 `{hasUpdate, latestVersion, isForceUpdate, updateMessage, downloadUrl}`，版本比较（SemVer 2.0）在 API 侧完成，BFF 不判定。

---

## 认证端点（代理 Identity，限流保护）

所有认证端点受 IP 限流保护（10 次/分钟/固定窗口）。手机号格式校验自 2026-12-13 起统一由 Identity 承担（libphonenumber-csharp 解析并归一为 E.164，如 `+8613800138000`），BFF 不再做本地正则校验，格式不合法时原样透传 Identity 的「手机号格式不正确」（400）。该端点组不再返回 BFF 自定义的 PHONE_INVALID。

### POST /mobile/auth/register

注册新用户并自动登录。

**请求体**：

```json
{
  "username": "13800138000",
  "password": "your-password",
  "deviceId": "随机GUID"
}
```

**成功响应（200）**：

```json
{
  "success": true,
  "accessToken": "eyJhbGciOi...",
  "refreshToken": "...",
  "expiresIn": 600
}
```

**失败响应**：
- 400：手机号格式不正确（由 Identity 返回，message 原样透传）
- 409：用户已存在

### GET /mobile/auth/login-capabilities

匿名公开登录能力查询。BFF 调 Identity `GET /api/auth/login-capabilities?clientId={ClientId}`，结果原样透传；只包含公开布尔值与场景字典，不返回密钥或配置原文。

**成功响应（200）**：

```json
{
  "success": true,
  "password": true,
  "sms": true,
  "social": true,
  "scenarios": {
    "wechat-miniprogram": true,
    "oneclick-login": false,
    "douyin-miniprogram": false,
    "alipay-miniprogram": false
  }
}
```

- 必需能力：`password`、`sms` 受租户 `auth.allowedLoginMethods` 控制；`scenarios["wechat-miniprogram"]` 随 `social` 开关。
- 可选场景：`oneclick-login`、`douyin-miniprogram`、`alipay-miniprogram` 仅当租户已配置且启用、必填字段完整时为 `true`。
- 上游失败返回 502 `{ success: false, code: "UPSTREAM_ERROR", message: "登录能力查询失败" }`；前端应降级为仅显示必需项。

### POST /mobile/auth/login

密码登录。BFF 代理 Identity 的 OAuth password grant。

**请求体**：

```json
{
  "username": "13800138000",
  "password": "your-password",
  "deviceId": "随机GUID"
}
```

**成功响应（200）**：同 `/register`。

**失败响应（401）**：

```json
{ "success": false, "message": "手机号或密码错误" }
```

### POST /mobile/auth/login-sms

短信验证码登录/注册。BFF 代理 Identity 的 SMS grant。

**请求体**：

```json
{ "phone": "13800138000", "code": "123456", "deviceId": "随机GUID" }
```

**响应**：同 `/login`。

### POST /mobile/auth/send-code

发送短信验证码。

**请求体**：

```json
{ "phone": "13800138000" }
```

**成功响应（200）**：

```json
{ "success": true, "message": "验证码已发送" }
```

### POST /mobile/auth/refresh

刷新令牌。需要 `refreshToken` 和 `deviceId`（两者必须与签发时一致）。

**请求体**：

```json
{ "refreshToken": "旧refresh_token", "deviceId": "登录时的同一个GUID" }
```

**响应**：同 `/login`，返回新的 access_token 和 refresh_token。

### POST /mobile/auth/logout

登出（吊销 refresh_token）。

**请求体**：

```json
{ "refreshToken": "当前refresh_token" }
```

**响应**：

```json
{ "success": true, "message": "已退出登录" }
```

---

## 通用响应结构

### 分页响应

```json
{ "items": [...], "totalCount": 1234, "page": 1, "pageSize": 20 }
```

> `PagedResult<T>` 定义：`record PagedResult<T>(List<T> Items, int TotalCount, int Page, int PageSize)`。不含 `totalPages` 字段。

### 错误响应

BFF 返回 HTTP 状态码 + JSON body：

```json
{ "success": false, "message": "错误描述" }
```

## 认证要求汇总

| 端点 | 方法 | 认证 | 限流 | 说明 |
|------|------|------|------|------|
| `/mobile/home` | GET | 无 | 无 | 首页聚合 |
| `/mobile/brands` | GET | 无 | 无 | 品牌字典（筛选面板） |
| `/mobile/bearings/search` | GET | 无 | 无 | 轴承搜索 |
| `/mobile/bearings/{id}` | GET | 无 | 无 | 轴承详情 |
| `/mobile/bearings/{id}/merchants` | GET | 无 | 无 | 在售商家 |
| `/mobile/bearings/{id}/interchanges` | GET | 无 | 无 | 替代品 |
| `/mobile/merchants/search` | GET | 无 | 无 | 商家搜索 |
| `/mobile/merchants/{id}` | GET | 无 | 无 | 商家详情 |
| `/mobile/merchants/{id}/bearings` | GET | 无 | 无 | 在售商品 |
| `/mobile/merchants/apply` | POST | Bearer | 无 | 入驻申请 |
| `/mobile/profile` | GET | Bearer | 无 | 用户资料 |
| `/mobile/favorites` | GET | Bearer | 无 | 收藏列表 |
| `/mobile/followed` | GET | Bearer | 无 | 关注列表 |
| `/mobile/me/favorites/{id}` | POST/DELETE | Bearer | 无 | 收藏/取消 |
| `/mobile/me/favorites/{id}/check` | GET | Bearer | 无 | 检查收藏 |
| `/mobile/me/follows/{id}` | POST/DELETE | Bearer | 无 | 关注/取关 |
| `/mobile/me/follows/{id}/check` | GET | Bearer | 无 | 检查关注 |
| `/mobile/me/history/*` | GET/POST/DELETE | Bearer | 无 | 浏览历史 CRUD |
| `/mobile/me/profile` | PUT | Bearer | 无 | 编辑资料 |
| `/mobile/me/avatar` | POST | Bearer | 无 | 上传头像 |
| `/mobile/auth/register` | POST | 无 | 10/min/IP | 注册 |
| `/mobile/auth/login` | POST | 无 | 10/min/IP | 密码登录 |
| `/mobile/auth/login-sms` | POST | 无 | 10/min/IP | 短信登录 |
| `/mobile/auth/send-code` | POST | 无 | 10/min/IP | 发送验证码 |
| `/mobile/auth/refresh` | POST | 无 | 10/min/IP | 刷新令牌 |
| `/mobile/auth/logout` | POST | 无 | 10/min/IP | 登出 |

## BFF→API 内部令牌

BFF 调用 API 时统一附带请求头 `X-Internal-Token`（值取自配置 `Internal:ApiToken`），API 限流中间件识别匹配后豁免按 IP 的用户级限流。原因：API 无公网 ingress，全部 App 流量经单一 BFF Pod IP 转发，若按 IP 限流会误伤聚合流量（guest 30/min 触发 429 → 前端空结果）。令牌经 K3s ConfigMap 注入 API 与 BFF 两侧，必须同值。详见《缓存与限流策略 v1.1.0》。

---

## 本版增量（v1.6.0）：商家商品审核/删除 + 替代品三级治理

### 新增端点（商家管理组 /mobile/merchant）
| 方法 | 路径 | 说明 |
|---|---|---|
| DELETE | /mobile/merchant/bearings/{id} | 商家删除商品（代理 API DELETE；出售中/补货中禁删，失败原因透传，其余物理删除） |
| POST | /mobile/merchant/bearings/batch | v1.8.21 批量维护（上架/下架/补货/按百分比改价/删除，单次 ≤100 件，逐件返回成功或跳过原因） |
| ~~POST / GET~~ `/mobile/merchant/interchanges` | **已于 v1.8.1 移除**（替代品字典化）：商家不再报替代候选，改走轴承「纠错」的 `interchange` 字段（由平台核实后在替代品管理页落地） |

### 变更端点 / 字段
| 端点 | 变更 |
|---|---|
| GET /mobile/mall/feed | 货源导购卡片契约，含 `saleState`；v1.8.10 起上游失败不再返回空列表，改为透传状态码与 `message`（解析不出分页数据时 502「商城货源响应解析失败」） |
| GET /mobile/merchant/bearings | `MyMerchantBearingItem` 由 `isOnSale`/`isRestocking`/`isPendingApproval` 收敛为 `saleState` + `reviewStatus`；上架语义改为未通过→提交审核、已通过→出售中 |
| GET /mobile/bearings/{id}/interchanges | 只返回已生效替代；DTO 增 `interchangeType`/`typeLabel`/`isBidirectional`/`remarks` 等 |

> **文档欠账**：商家管理组（/mobile/merchant/* 商品/成员/材料/金库/挂礼）与积分/寻货/成就/商城/站内信/游戏等组此前未逐端点入本表，待专批补录。

---

## 本版增量（v1.7.0）：搜索—寻货—认证商家与数据可信联动

### 新增端点
| 方法 | 路径 | 说明 |
|---|---|---|
| GET | /mobile/notifications/preferences | 读取通知偏好（渠道开关 + `smsGatewayReady`，登录透传） |
| PUT | /mobile/notifications/preferences | 保存通知偏好（sms/weChat/email 三项，null=不改） |
| GET | /mobile/sourcing/matched | 为你匹配的寻货（透传 X-Merchant-Id，定向给我的 + 匹配我在售型号的进行中广播） |

### 变更端点 / 字段
| 端点 | 变更 |
|---|---|
| POST /mobile/sourcing/demands | 请求体加 `targetMerchantId`（定向询价透传；null=广播） |
| GET /mobile/sourcing/demands/{id} | 输出加 `isTargeted`（定向单标记） |
| GET /mobile/bearings/{id} | `BearingDetail` 加 `dataSource`（参数来源标"仅供参考"依据） |
| GET /mobile/bearings/{id}/merchants | `BearingMerchantItem` 加 `isVerified`（询价行动门"仅认证商家可询价"依据） |
| GET /mobile/merchants/{id} | `MerchantDetail` 移除 `phone/mobile/email`（电话单轨：号码只在寻货撮合达成后互给）；`contactPerson/address` 保留 |

> 配套文档：《搜索寻货与数据可信联动设计 v1.0.0》（开源 Api 仓 doc/17）。

---

## 本版增量（v1.8.0）：分享落地页 /s/{id}

**动机**：App 分享出去的链接原为内部路由 `/pages/...`（对接收方无意义、且暴露一串地址）；改为服务端落地页后，微信/社交可抓取 og 成"图文卡片"，点开跳 H5 对应页。

### 新增端点（公开组 /s，匿名）

| 方法 | 路径 | 说明 |
|---|---|---|
| GET | /s/bearing/{id} | 轴承货源分享落地页：og=型号/品牌/在售认证商家数，跳 H5 `/pages/home/bearingDetail?id={id}[&view=supply]` |
| GET | /s/merchant/{id} | 商家主页分享落地页：og=商家名 +（认证商家/轴承商家），跳 H5 `/pages/merchant/merchantDetail?id={id}` |

- 返回 `text/html; charset=utf-8`：含 `og:*`、`twitter:card` 元信息 + 自动跳转脚本与兜底链接；数据经 `ApiClient` 取 API（`/api/bearings/{id}`、`/api/merchants/{id}`、`/api/bearings/{id}/merchants`）。
- 未取到数据时 302 回 `/`（H5 首页）。
- **部署**：由 H5 镜像 `nginx.conf` 的 `location /s/` 反代到 BFF，故对外分享链接形如 `https://<h5域名>/s/bearing/{id}`。

### 新增配置（appsettings.json）

| 键 | 说明（开源占位） |
|---|---|
| `Share:H5BaseUrl` | H5 站点公网地址（跳转目标与链接域名），如 `https://<your-h5-domain>` |
| `Share:MediaBaseUrl` | 媒体源 base（og:image 绝对化），如 `https://<your-media-domain>/media` |

> 配套文档：《移动端登录与商户入驻设计 v1.7.35》。

---

## 本版增量（v1.8.1）：替代品字典化（-2 端点）

| 变更 | 说明 |
|---|---|
| 移除 `POST /mobile/merchant/interchanges` | 商家替代候选提交代理（上游 API 端点已删） |
| 移除 `GET /mobile/merchant/interchanges` | 我的替代提交代理（同上） |
| `GET /mobile/bearings/{id}/interchanges` | 审核态过滤随状态机删除，语义为"该轴承全部生效替代关系"（行为等价）；仍返回 `interchangeType`/`typeLabel`/`isBidirectional`/`remarks` 与方向标注 |

> 口径：替代关系回归平台维护的主数据（字典）——数据来自权威网站抓取（Sync staging 审核后入库）或平台人工维护；
> 商家/用户参与通道为**纠错**（对轴承提交 `interchange` 字段，Taro 轴承详情「替代品」区块提供"点此报告"入口），审批不自动应用、由平台在替代品管理页落地。
> 配套文档：《16-替代品治理设计 v2.0.0》《API 端点说明 v1.52.0》。

---

## 本版增量（v1.8.2）：寻货公开 / 邀请（+1 端点）

| 端点 | 变更 |
|---|---|
| `POST /mobile/sourcing/demands/{id}/publish-public` | **新增代理**：转为公开（邀请单进行中时由发布人放开为公开）；`PostWithResultAsync<object>` 原样透传上游结果与失败原因 |
| `POST /mobile/sourcing/demands` | 请求体透传字段由 `targetMerchantId` 改为 `visibility`（0公开/1邀请）+ `invitedMerchantIds`；响应 `matchedMerchantCount` 更名 `notifiedMerchantCount` 原样随行（`PostWithResultAsync<object>` 无需改代码） |
| `GET /mobile/sourcing/demands/{id}`、`/my/demands`、`/merchant/demands`、`/matched` | 透传 `isPrivate`（邀请单标记；`isTargeted` 已弃用）；`/matched` 增列"点名邀请我的进行中单" |

> 口径：BFF 只做透传，不承载"谁能看邀请单"的判定——可见性由 API 侧统一裁决（邀请单非收件商家取详情返回 404）。
> 配套文档：《搜索寻货与数据可信联动设计 v1.2.0》《API 端点说明 v1.54.0》《移动端登录与商户入驻设计 v1.7.38》。

---

## 本版增量（v1.8.4）：寻货边界收口（无新增路由）

| 端点 | 变更 |
|---|---|
| `POST /mobile/sourcing/demands` | **透传 `Idempotency-Key`**：`SourcingEndpoints` 读入站请求头，非空时以自定义头转发上游（`ApiClient.PostWithResultAsync` 新增可选 `headers` 参数——带头时走显式 `HttpRequestMessage` + `JsonContent.Create`，与 `PostAsJsonAsync` 同用默认 JSON 选项）；缺省不带头，行为与旧版一致 |
| `DELETE /mobile/sourcing/demands/{id}/respond` | 上游撤销由"物理删行"改"置 `Cancelled` 留行"（当日额度不回退、可重新应答），BFF 无需改动（原样透传成功/失败消息） |
| 治理侧 | `isDeleted` 由 API 直接下发（Admin 服务→API），不经 BFF |

> 说明：幂等键由前端生成（Taro `genPublishIdempotencyKey`，页面会话内稳定复用、发布成功后轮换），BFF 只透传不生成；同一 key 的重放由上游返回原单（不重复建单/扣分）。
> 配套文档：《API 端点说明 v1.56.0》《寻货功能设计 v1.8.2》《移动端登录与商户入驻设计 v1.7.40》。

---

## 本版增量（v1.8.12）：裸必填参数全量收敛（契约不变）

| 端点 | 改动 |
|---|---|
| `/mobile/sourcing/demands` | `onlyOpen` 改 `bool?` 缺省 true；`page`/`pageSize` 改 `int?`，缺省 1/20、上限 50 |
| `/mobile/sourcing/conversations` | `page`/`pageSize` 改 `int?`，缺省 1/20、上限 50 |
| `/mobile/sourcing/conversations/{demandId}/{merchantId}/messages` | `limit` 改 `int?`，缺省 30、上限 50 |
| `/mobile/notifications` | `page`/`pageSize` 改 `int?`，缺省 1/20 |
| `/mobile/points/transactions` | 同上 |
| `/mobile/merchants/claimable` | 同上 |
| `/mobile/merchant/bearings` | 同上 |
| `/mobile/merchant/treasury/transactions` | 同上 |
| `/mobile/merchant/gift-orders` | 同上 |
| `/mobile/mall/feed` | `MallFeedQuery.Page`/`PageSize` 改 `int?`，拼上游路径时兜底 1/20 |

> 同一陷阱的 API 侧同批修复：`/api/bearings/search`、`/api/merchants/search`、`/api/mall/feed` 的 `Page`/`PageSize` 一并改可空（见 API《商城导购设计 v1.0.2》）。
> 行为不变：Taro 均显式带参，线上响应不受影响；变的是缺省参数不再返回 400 空体。

## 本版增量（v1.8.11）：分页参数缺省不再 400（契约不变）

| 位置 | 变更 |
|---|---|
| `BearingEndpoints.SearchParams` / `MerchantQuery` | `Page`/`PageSize` 由 `int` 改 `int?`，拼上游路径时 `?? 1` / `?? 20` 兜底 |
| `MerchantEndpoints.SearchParams` / `BearingQuery` | 同上 |
| `ProfileEndpoints.PageQuery` | 同上；调用处为 `/mobile/me/favorites/bearings`、`/mobile/me/follows/merchants`、`/mobile/me/history/*`、`/mobile/me/corrections` |
| `MallEndpoints.MallFeedQuery` | 同上；`/mobile/mall/feed` |

> 根因：最小 API 的 `[AsParameters]` 绑定把**非空值类型属性视为必填查询参数**，缺省即返回 400 且响应体为空（前端与调试者都读不到原因）。属性初始值不参与该判定，只能改可空类型。
> 影响面：Taro 各请求一直显式带分页，线上表现不变；本次修的是第三方直调与手工调试时"少传分页就 400"的坑。
> 配套 API 修复见《商城导购设计 v1.0.1》：API 侧 `GetMallFeedQuery.IsAuthenticated` 同因恒 400，那次才是商城货源流全站为空的真凶。

## 本版增量（v1.8.8）：商家牌级有效期制（+1 端点）

| 端点 | 变更 |
|---|---|
| `GET /mobile/points/merchant-grade?merchantId=` | DTO 改新形状：删除 `windowDays`，改 `periodDays`（一期天数）；新增 `requiredDeals`（保住当前牌级所需本期成交）、`periodStartAt`/`periodEndAt`（本期起止）、`downgradeTo`（到期将降到的档位）。`dealCount` 语义改为本期成功撮合，`onSaleCount` 仍实时 |
| `GET /mobile/points/merchant-grade/rules` | **新增匿名代理**：透传 API 同名端点，返回 `periodDays`/`graceDays`/`onSaleMin`/`silverDealMin`/`goldDealMin` 与四档 `tiers[]`，供 Taro 等级规则页实时渲染 |
| 商家列表 / 详情 | 无变化：BFF 只下发 `grade`/`gradeDisplay`；有效期与保级字段由 Admin 直连 API 获取，不经 BFF |

> 有效期口径：一期 180 天，升级/续期重发一期；到期按本期成交续期或降档，零成交降至铜牌；在售连续不足超过 15 天直接降普通。

## 本版增量（v1.8.13）：商家搜索排除互联网来源（无新增路由）

| 端点 | 变更 |
|---|---|
| `GET /mobile/merchants/search` | 新增可选查询参数 `excludeInternet`（bool），原样透传上游 `/api/merchants/search` 的同名参数 |

> 用途：寻货邀请候选的"其他认证商家"分组需要排除互联网来源商家——这类商家是爬取数据、没有账号，收不到站内信，若出现在候选里会造成"已通知 N 家"实际无人收到。
> 兼容性：参数可选，不传行为与 v1.8.12 完全一致。
> 配套文档：《等级玩法设计 v1.3.0》《API 端点说明 v1.58.0》《Admin 功能需求与后端服务映射 v1.48.0》《移动端登录与商户入驻设计 v1.7.45》。

## 本版增量（v1.8.16）：商家商品图链路修复（无新增路由）

| 位置 | 变更 |
|---|---|
| `MerchantManageEndpoints.MyMerchantBearingItem` | `ImageUrls` 标注 `[JsonPropertyName("merchantImageUrls")]`，对上 API 的 `MerchantBearingDto.merchantImageUrls`；对外 JSON 仍是 `imageUrls`，Taro 与文档无需改 |
| `MallEndpoints.MallFeedItem` | 末尾追加 `CoverImageUrl`、`MerchantImageUrls`（可选参数，不影响既有构造点），商城卡片据此优先展示商家实拍图 |
| `POST /mobile/merchant/bearings/{id}/images` | 捕获 `ApiClient.UpstreamUploadException`，失败返回 `{ success:false, message }` 并带上游原因（超 3 张 / 超 5MB / 格式不符 / 非本店成员） |
| `PUT /mobile/merchant/bearings/{id}/images/order` | 改用新增的 `ApiClient.PutWithResultAsync`，失败时透传「图片列表已变化，请刷新后重试」等上游文案，不再统一吞成「图片顺序调整失败」 |

> 根因：BFF 用严格位置记录接收 API 响应，字段名必须与上游 JSON 完全一致（`JsonOptions` 仅开大小写不敏感）。
>   图片字段在 API 叫 `merchantImageUrls`，BFF 写成 `ImageUrls` 时绑定不到；`MallFeedItem` 则根本没声明商家图字段，反序列化直接丢弃。
> 影响面：修复前商家管理页永远显示「商品实拍图（0/3）」且无法删除/设首图；商城卡片永远显示型号主图。
> 配套文档：《API 端点说明 v1.59.4》《商城导购设计 v1.0.5》《移动端登录与商户入驻设计 v1.7.49》。

---

## 本版增量（v1.8.26）：分享素材转发（+2 端点）

**动机**：二维码与海报属平台素材，统一由 API 生成并缓存到对象存储；BFF 只做匿名转发，保持移动端只依赖一个域名，也避免在 BFF 引入字体与图片合成依赖。

### 新增端点（匿名）

| 方法 | 路径 | 说明 |
|---|---|---|
| GET | /mobile/share/qr | 参数 `type=bearing\|merchant`、`id`、`src`；转发 `/api/share/qr` |
| GET | /mobile/share/poster | 同参数；转发 `/api/share/poster` |

- 转发采用新方法 `ApiClient.GetBytesAsync`（新增）：只读二进制、失败返回 null，由端点统一转 404
- `/s/bearing/{id}` 与 `/s/merchant/{id}` 分享落地页保持不变，继续由 BFF 渲染 og 卡片

## v1.8.27

- /mobile/brands 与 /mobile/home 的品牌 DTO 补齐 level/description/searchPinyin/searchInitials/searchPinyinFuzzy：原投影只有 id/name/country，把 API 下发字段丢弃，品牌 Tab 因此拿不到拼音键与档次简介。
## v1.8.28

- /mobile/brands 与 /mobile/home 的 BrandDto.Level 由 int 改为 string：API 下发的是 BrandLevel 枚举名，类型不符会让整批反序列化失败、品牌列表恒为空。
