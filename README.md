# Order & Inventory API

REST API ASP.NET Core cho một cửa hàng: đăng nhập JWT, quản trị tài khoản, CRUD danh mục/sản phẩm/khách hàng, lịch sử thay đổi khách hàng, sổ tồn kho, tạo đơn nguyên tử, tra cứu đơn có phân trang/lọc/sắp xếp, hoàn tất/hủy đơn có hoàn kho và báo cáo doanh thu ngày/tháng/top sản phẩm chỉ Admin. Kết quả kiểm chứng được giữ trong report thực thi riêng.

- [COMET System Design](docs/system-design.md): requirement/UC/BR, quyết định nghiệp vụ đã chốt, executable owners và thiết kế Proposed/TBD còn lại.
- [Business rules](docs/business-rules.md): toàn bộ nghiệp vụ đã chốt, gom theo miền.
- [Web frontend](docs/frontend.md) và [design system](docs/design.md).

![ci](https://github.com/pvanh02/Order-Inventory-Management/actions/workflows/ci.yml/badge.svg)

## V2 — Redis, idempotency, rate limit, quan sát, CI

| Tính năng | Vấn đề giải quyết | Owner |
|---|---|---|
| `Idempotency-Key` cho `POST /api/v1/orders` (tùy chọn) | v1 mất phản hồi khi tạo đơn thì client không biết đơn đã lưu chưa; gửi lại có thể tạo trùng và trừ kho hai lần | Khóa lưu trong SQL cùng transaction tạo đơn ([OrderService](src/OrderInventory.Application/Orders/OrderService.cs)); Redis `SET NX` chặn request song song cùng khóa |
| Cache-aside trên Redis | Danh mục và báo cáo của khoảng ngày đã kết thúc được đọc lặp lại; mỗi request đều đọc SQL để kiểm tài khoản | [CatalogService](src/OrderInventory.Application/Catalog/CatalogService.cs), [RevenueReadService](src/OrderInventory.Application/Reporting/RevenueReadService.cs), [AccountStateCache](src/OrderInventory.Application/Identity/AccountStateCache.cs) |
| Rate limit đăng nhập | Chống dò mật khẩu; không khóa tài khoản | [LoginThrottle](src/OrderInventory.Application/Identity/LoginThrottle.cs) |
| Outbox + Redis Streams | Phát sự kiện `OrderCreated/Completed/Cancelled` không mất, không phát khi rollback | [OutboxPublisher](src/OrderInventory.Api/Hosting/OutboxPublisher.cs), [OrderActivityConsumer](src/OrderInventory.Api/Hosting/OrderActivityConsumer.cs) |
| OpenTelemetry + Grafana | Trace/metric thay vì chỉ log console | [compose.observability.yaml](compose.observability.yaml), [dashboard](observability/dashboards/order-inventory.json) |
| GitHub Actions | Build, drift, unit + SQL/Redis + HTTP, Playwright, build image | [ci.yml](.github/workflows/ci.yml) |

Redis không phải nguồn sự thật: tồn kho và trạng thái đơn vẫn chỉ ở SQL Server. Redis lỗi thì cache bị bỏ qua, rate limit cho qua (fail-open), khóa idempotency dựa vào SQL; không cấu hình `ConnectionStrings:Redis` thì dùng bản in-memory một instance. `Caching__Enabled=false` tắt toàn bộ cache.

**Đo trên cùng máy, cùng image, chỉ bật/tắt cache** (k6, 4 kịch bản đồng thời × 10 VU × 100 lần, dataset 1.000 sản phẩm / 10.000 đơn; trung vị 3 lần chạy, ms):

| Request | p95 tắt cache | p95 bật cache |
|---|---|---|
| Danh sách sản phẩm | 95.8 | 60.1 |
| Danh sách đơn | 123.8 | 76.9 |
| Báo cáo doanh thu 30 ngày đã kết thúc | 81.9 | 36.6 |
| Tạo đơn | 449.2 | 328.9 |

Danh sách sản phẩm/đơn không được cache; chúng nhanh hơn vì SQL Server bớt tải từ kiểm tra tài khoản và báo cáo. Đây là số đo trên một laptop, không phải SLA. Script: [tests/load/orders-and-reports.js](tests/load/orders-and-reports.js).

Test projects nằm trong `tests/`; scripts hỗ trợ, kế hoạch và hướng dẫn làm việc nội bộ được giữ riêng trên máy. Solution chỉ chứa các project chạy ứng dụng và migrator.

## Chuẩn bị

Cần Docker Desktop với engine **Linux/amd64** đang hoạt động và Docker Compose hỗ trợ `--wait` để chạy container. Docker cần đủ RAM cho SQL Server với giới hạn trong [compose.yaml](compose.yaml), API và quá trình build; các port local đã chọn phải còn trống. Build container dùng SDK đã pin, không cần .NET SDK hoặc user-secrets có sẵn trên máy host.

Nếu build/chạy trực tiếp bằng SDK, cài .NET SDK **10.0.403** theo [global.json](global.json). Phiên bản NuGet nằm trong [Directory.Packages.props](Directory.Packages.props); SQL Server và container images được pin trong Compose và [Dockerfile](Dockerfile).

Chạy các lệnh từ repository root với SDK đúng phiên bản có trong PATH:

```powershell
dotnet --version
dotnet tool restore
dotnet restore --locked-mode --disable-parallel -m:1
dotnet build --no-restore -m:1
```

## Cấu hình và chạy local

Tạo `.env` từ [.env.example](.env.example) nếu chưa có:

```powershell
if (-not (Test-Path .env)) { Copy-Item .env.example .env }
```

Chỉnh `.env` riêng trên máy: thay mọi placeholder bằng username Admin/Staff khác nhau và mật khẩu ngẫu nhiên dài 12–128 ký tự. Username phải dài 3–64 ký tự ASCII, bắt đầu bằng chữ/số, phần còn lại chỉ thêm `_`, `.` hoặc `-`. `SQL_SA_PASSWORD` cần ít nhất ba nhóm trong chữ hoa, chữ thường, số và ký hiệu. `JWT_SIGNING_KEY_BASE64` phải là Base64 của ít nhất 32 byte ngẫu nhiên mật mã; có thể tạo riêng bằng PowerShell 7: `[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(64))`. Giữ bí mật các giá trị này; `.env` đã bị ignore. Nhập giá trị theo cú pháp `.env` của Compose, dùng nháy đơn nếu mật khẩu chứa `$` hoặc `#` để tránh nội suy/cắt giá trị. Các giá trị cấu hình khác có mặc định trong file mẫu.

Sau khi hoàn tất cấu hình:

```powershell
docker compose config --quiet
docker compose up --build -d --wait
```

Chạy Compose khi Docker engine đã phản hồi bình thường. Mặc định API ở `http://localhost:8080`, SQL ở `127.0.0.1:14333`, Redis ở `127.0.0.1:16379`; có thể đổi port trong cấu hình local. Compose chờ service `sql` healthy, chạy migrator một lần, chờ `redis` healthy rồi mới khởi động API. Truy cập [Swagger UI](http://localhost:8080/swagger) hoặc [OpenAPI JSON](http://localhost:8080/swagger/v1/swagger.json) trong Development. UI/spec được phép anonymous **chỉ ở Development**; mọi endpoint nghiệp vụ ngoài login cần JWT.

Đọc thông tin đăng nhập Admin/Staff từ `.env` **riêng trên máy** để dùng Swagger/HTTP client. Không đưa mật khẩu, hash hay token vào tài liệu, log, ảnh chụp hoặc báo cáo. `.env.example` chỉ là mẫu cấu hình, không chứa thông tin đăng nhập dùng được.

Trong Swagger, thực hiện `POST /api/v1/auth/login` bằng tài khoản Admin, lấy `accessToken` rồi nhập token vào **Authorize → Bearer**. Gọi API được bảo vệ; sau đó đăng nhập Staff và thay token để kiểm quyền. HTTP client gửi header `Authorization: Bearer <accessToken>`. Token hết hạn cần đăng nhập lại.

Để thử từ dữ liệu trống mà giữ môi trường đang dùng, chọn Compose project mới (`COMPOSE_PROJECT_NAME`) cùng `API_PORT`/`SQL_PORT` còn trống trong cấu hình riêng. Volume gắn với project; dùng lại cùng project để kiểm restart. Không dùng volume phát triển làm fixture nghiệm thu và không xóa volume để sửa lỗi startup.

Nếu chạy API bằng SDK thay vì container, cấp `ConnectionStrings:Database`, `Jwt:*` và `Bootstrap:*` qua biến môi trường hoặc user-secrets ID `order-inventory-local`; SDK không tự đọc file `.env`. Với SQL container mặc định, dùng host `127.0.0.1,14333`. Các field tương ứng được mô tả trong `.env.example` và [cấu hình Infrastructure](src/OrderInventory.Infrastructure/DependencyInjection.cs).

```powershell
docker compose up -d --wait sql
dotnet run --project tools/OrderInventory.DbMigrator
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ASPNETCORE_URLS = 'http://localhost:8080'
dotnet run --project src/OrderInventory.Api
```

API yêu cầu migration đã áp dụng và có Admin active trước khi nhận request. Readiness container dùng CLI riêng trong [HealthProbe](src/OrderInventory.Api/Hosting/HealthProbe.cs); không có anonymous health endpoint. Volume SQL giữ dữ liệu qua restart. Chạy lại cùng lệnh Compose trên cùng project để áp dụng migration/seed mới; seed marker giữ dữ liệu đã sửa và không reset mật khẩu, tồn kho hay đơn hàng.

Nếu startup thất bại, xem `docker compose ps -a` để xác định service dừng/unhealthy. Docker chưa phản hồi cần khôi phục engine Linux; lỗi biến bắt buộc cần sửa `.env` rồi chạy lại `config --quiet`; SQL chưa healthy hoặc migrator thoát khác 0 cần xử lý service đó trước API. Kiểm tra log riêng trên máy và loại secret/PII trước khi chia sẻ. Không in expanded Compose config, không bỏ qua migrator và không reset database/volume. Đổi mật khẩu bootstrap trong `.env` sau khi đã có marker không đổi tài khoản đã seed; cần dùng thông tin đăng nhập hiện hành.

## API hiện có

Contract DTO/validation thuộc [Application Identity](src/OrderInventory.Application/Identity/Contracts.cs) và [IdentityValidation](src/OrderInventory.Application/Identity/IdentityValidation.cs); routing thuộc [AuthController](src/OrderInventory.Api/Controllers/AuthController.cs) và [UsersController](src/OrderInventory.Api/Controllers/UsersController.cs). OpenAPI được tạo từ các owner này qua [Program](src/OrderInventory.Api/Program.cs).

| Method | Route | UC | Quyền / kết quả thành công |
|---|---|---|---|
| POST | `/api/v1/auth/login` | UC-AUTH01 | Username + password; 200 `LoginResult`; 429 khi vượt rate limit |
| GET | `/api/v1/users` | UC-USR02 | Admin; 200 danh sách phân trang |
| GET | `/api/v1/users/{id}` | UC-USR03 | Admin; 200 `UserDto` |
| POST | `/api/v1/users` | UC-USR04 | Admin; 201 `UserDto` và Location |
| PATCH | `/api/v1/users/{id}/role` | UC-USR05 | Admin; 200 `UserDto` |
| PATCH | `/api/v1/users/{id}/active` | UC-USR06 | Admin; 200 `UserDto` |
| GET | `/api/v1/categories` | UC-CAT01 | Admin/Staff; 200 |
| GET | `/api/v1/categories/{id}` | UC-CAT02 | Admin/Staff; 200 |
| POST | `/api/v1/categories` | UC-CAT03 | Admin; 201 + Location |
| PUT | `/api/v1/categories/{id}` | UC-CAT04 | Admin; 200 |
| DELETE | `/api/v1/categories/{id}` | UC-CAT05 | Admin; 204, kể cả xóa lặp |
| GET | `/api/v1/products` | UC-PRD01 | Admin/Staff; 200 |
| GET | `/api/v1/products/{id}` | UC-PRD02 | Admin/Staff; 200 |
| POST | `/api/v1/products` | UC-PRD03 | Admin; 201 + Location, tồn 0 |
| PUT | `/api/v1/products/{id}` | UC-PRD04 | Admin; 200, giữ SKU |
| DELETE | `/api/v1/products/{id}` | UC-PRD05 | Admin; 204, kể cả xóa lặp |
| GET | `/api/v1/inventory` | UC-INV01 | Admin/Staff; 200 |
| POST | `/api/v1/inventory/receipts` | UC-INV02 | Admin/Staff; 200 `MovementDto` |
| POST | `/api/v1/inventory/adjustments` | UC-INV03 | Admin; 200 `MovementDto` |
| GET | `/api/v1/inventory/movements` | UC-INV04 | Admin/Staff; 200, gồm lịch sử product đã xóa |
| GET | `/api/v1/customers` | UC-CUS01 | Admin/Staff; 200, ẩn customer đã xóa |
| GET | `/api/v1/customers/{id}` | UC-CUS02 | Admin/Staff; 200, ẩn customer đã xóa |
| POST | `/api/v1/customers` | UC-CUS03 | Admin/Staff; 201 + Location |
| PUT | `/api/v1/customers/{id}` | UC-CUS04 | Admin/Staff; 200, thay thế toàn bộ profile |
| DELETE | `/api/v1/customers/{id}` | UC-CUS05 | Admin; 204, kể cả xóa lặp |
| GET | `/api/v1/customers/{id}/history` | UC-CUS06 | Admin; 200, đọc được sau xóa mềm |
| POST | `/api/v1/orders` | UC-ORD01 | Admin/Staff; 201 + Location, Pending; bắt buộc Customer chưa xóa; header `Idempotency-Key` tùy chọn |
| GET | `/api/v1/orders/{id}` | UC-ORD03 | Admin/Staff xem mọi đơn; 200 OrderDto với snapshots |
| GET | `/api/v1/orders` | UC-ORD02 | Admin/Staff xem mọi đơn; 200 PagedResult<OrderSummaryDto> |
| POST | `/api/v1/orders/{id}/complete` | UC-ORD05 | Không body; Admin mọi đơn, Staff chỉ đơn mình tạo; 200 OrderDto |
| POST | `/api/v1/orders/{id}/cancel` | UC-ORD04 | JSON body `{}` hoặc `reason` optional; Admin mọi đơn, Staff chỉ đơn mình tạo; 200 OrderDto |

Access JWT có hạn 30 phút, không refresh token. Đăng nhập sai 5 lần trong 15 phút cho cùng username + địa chỉ, hoặc quá 30 lần/phút từ một địa chỉ, trả 429 `too_many_attempts` kèm `Retry-After`; không khóa tài khoản. Sau proxy (nginx của web), đặt `ReverseProxy__TrustedNetworks` để API đọc địa chỉ thật từ `X-Forwarded-For` — chỉ khi client không gọi thẳng được API. Đổi role hoặc active state thực sự làm token cũ hết hiệu lực ở request kế tiếp; không được hạ quyền hay vô hiệu hóa Admin active cuối cùng. Staff gọi user-management trả 403. Hợp đồng lỗi dùng ProblemDetails với `errorCode`, `traceId`, và `errors` cho validation; xem [ProblemResponses](src/OrderInventory.Api/Errors/ProblemResponses.cs) và các kiểm tra HTTP.

Catalog/kho dùng số lượng nguyên và giá VND nguyên dương; phần lẻ bị từ chối. SKU trim/uppercase, không đổi sau tạo và không tái sử dụng sau xóa mềm. Category còn active product/product còn tồn trả 409 khi xóa. Điều chỉnh nhận signed delta khác 0 và lý do; mỗi thay đổi tồn ghi một movement trong cùng transaction, không tự retry khi mất phản hồi. Các bounds/query allowlist thuộc [CatalogRules](src/OrderInventory.Domain/Catalog/CatalogRules.cs), [CatalogValidation](src/OrderInventory.Application/Catalog/CatalogValidation.cs) và [Inventory contracts](src/OrderInventory.Application/Inventory/Contracts.cs); Swagger mô tả input limits qua [CatalogSchemaFilter](src/OrderInventory.Api/OpenApi/CatalogSchemaFilter.cs).

Ví dụ query sản phẩm: `/api/v1/products?categoryId=1&minPrice=10000&inStock=true&sort=-unitPrice&page=1&pageSize=20`. History hỗ trợ `productId`, `actorId`, `type=Receipt|Adjustment|Sale|CancellationReturn`, `from`/`to` theo khoảng `[from,to)` và sort `id`/`occurredAt` có dấu `-` để đảo chiều. Không nhận actor hoặc tồn hiện tại từ payload catalog.

Customer là dữ liệu khách hàng, không có tài khoản đăng nhập. Quyết định về trường/quyền/xóa/lịch sử nằm trong [COMET](docs/system-design.md#17-business-rule-register); DTO/query và validation thuộc [Customer contracts](src/OrderInventory.Application/Customers/Contracts.cs), [CustomerRules](src/OrderInventory.Domain/Customers/CustomerRules.cs), [CustomerValidation](src/OrderInventory.Application/Customers/CustomerValidation.cs); routing thuộc [CustomersController](src/OrderInventory.Api/Controllers/CustomersController.cs). Phone/email không cần duy nhất. PUT thay thế profile; optional bị bỏ qua hoặc rỗng sẽ thành null.

Ví dụ tìm khách: `/api/v1/customers?search=An&sort=name&page=1&pageSize=20`; search tên/phone/email, sort `id`, `name`, `createdAt` và chiều ngược với `-`. List/history mặc định page 1, size 20, tối đa 100. History mới nhất trước, giữ thứ tự bằng ID khi trùng thời điểm. [CustomerService](src/OrderInventory.Application/Customers/CustomerService.cs) ghi lịch sử cùng transaction với thay đổi; sự kiện chỉ chứa actor ID, thời điểm, loại thao tác và tên trường, không lưu bản sao thông tin liên hệ. Update không thay đổi giá trị và xóa lặp không thêm sự kiện. Staff gọi delete/history trả 403.

## Cấu trúc và schema hiện có

Đơn hàng dùng [OrderService](src/OrderInventory.Application/Orders/OrderService.cs), [contracts](src/OrderInventory.Application/Orders/Contracts.cs) và [OrderPricingPolicy](src/OrderInventory.Application/Orders/OrderPricingPolicy.cs); HTTP tại [OrdersController](src/OrderInventory.Api/Controllers/OrdersController.cs). Tối đa 100 dòng đầu vào; gộp productId trùng, quantity sau gộp tối đa int.MaxValue. SKU/tên/giá lấy từ server dưới transaction và giữ snapshot. Giá/tổng là VND nguyên, tối đa 18 chữ số cho từng dòng và cả đơn; vượt giới hạn trả 400. History hỗ trợ `type=Sale|CancellationReturn`; DB giữ tham chiếu đúng dòng đơn/product, tối đa một Sale và một CancellationReturn cho mỗi dòng chuẩn hóa. Thiếu kho trả 409 và không lưu một phần đơn/kho/history.

POST tạo đơn không tự retry. Gửi header `Idempotency-Key` (1–64 ký tự chữ/số/`-`/`_`, ví dụ UUID) thì gửi lại cùng khóa trong 24 giờ trả 201 với **đúng đơn cũ** (kèm header `Idempotent-Replayed: true`), không tạo đơn hay trừ kho lần nữa; cùng khóa nhưng nội dung khác trả 422 `idempotency_key_mismatch`; khóa đang được xử lý trả 409 `idempotency_key_in_progress`. Khóa gắn với người gửi. Không gửi header thì hành vi như v1: lỗi tại commit trả 503 `commit_outcome_unknown`, `orderId` và traceId để đối soát bằng GET trước khi gửi lại; có header thì gửi lại cùng khóa là cách đối soát an toàn. Khi mất toàn bộ phản hồi mạng, không thể suy ra đơn chưa được lưu. GET dùng retained snapshots, không phụ thuộc Product/Customer còn active. Customer contact không được sao chép vào DTO đơn.

Quyết định lifecycle nằm trong [COMET — Business rules](docs/system-design.md#17-business-rule-register). Hoàn tất chuyển Pending → Completed, không đổi tồn/lịch sử kho; `completedAt` và `completedBy` lấy từ server. Gọi hoàn tất lặp trả 200, giữ nguyên audit gốc. Staff hoàn tất đơn người khác trả 403; không tìm thấy đơn trả 404; trạng thái không hợp lệ trả 409 `invalid_order_state`. Commit chưa rõ kết quả dùng cùng contract 503/đối soát, không tự retry. Owners là [OrderLifecyclePolicy](src/OrderInventory.Application/Orders/OrderLifecyclePolicy.cs), [OrderService](src/OrderInventory.Application/Orders/OrderService.cs) và [EfOrderData](src/OrderInventory.Infrastructure/Persistence/EfOrderData.cs). Hủy chỉ áp dụng Pending, hoàn lượng gốc một lần cùng transaction với trạng thái và `CancellationReturn`; vẫn hoàn được Product đã xóa mềm. `cancelledAt`/`cancelledBy` lấy từ server, `cancellationReason` giữ lý do ban đầu. Lý do là lựa chọn kỹ thuật Selected: optional, trim tối đa512 ký tự, blank→null; request cần JSON body, `{}` hợp lệ. Lặp hủy trả200 giữ audit/reason gốc; hủy Completed hoặc complete Cancelled trả409. Chính sách doanh thu được xác nhận riêng tại [COMET — Business rules](docs/system-design.md#17-business-rule-register).

List/query contract thuộc [OrderQueryValidation](src/OrderInventory.Application/Orders/OrderQueryValidation.cs), [DTO](src/OrderInventory.Application/Orders/Contracts.cs), [SQL adapter](src/OrderInventory.Infrastructure/Persistence/EfOrderData.cs) và [OpenAPI metadata](src/OrderInventory.Api/OpenApi/OrderListOperationFilter.cs). Ví dụ `/api/v1/orders?search=DEMO-ORDER-ITEM&sort=-createdAt&page=1&pageSize=20`. List trả summary + lineCount, dùng detail để đọc các dòng snapshot; không trả contact Customer. Search tìm SKU/tên snapshot nên vẫn tìm được đơn sau khi Product đổi tên hoặc bị xóa mềm.

Page mặc định1, size20/max100; sort `id`, `createdAt`, `total` và chiều ngược với `-`, default `-createdAt`, ID tăng dần để phân xử tie. Lọc `customerId`, `createdBy`, `productId`, `status=Pending|Completed|Cancelled`, `from`/`to` theo CreatedAt UTC `[from,to)`, `minTotal`/`maxTotal` VND nguyên. Các mặc định/bounds là lựa chọn kỹ thuật cho API v1. Count/filter/sort/page đều thực hiện trong SQL, không tải toàn bộ đơn/dòng vào memory để phân trang.

[OrderInventory.sln](OrderInventory.sln) gồm API → Application → Domain, Infrastructure triển khai các port của Application; Domain không phụ thuộc tầng khác. [DbMigrator](tools/OrderInventory.DbMigrator/Program.cs) là công cụ migration/seed, không phải tầng nghiệp vụ mới. [BootstrapSeedService](src/OrderInventory.Application/Seeding/BootstrapSeedService.cs) sở hữu transaction cho dữ liệu tài khoản và marker seed.

ERD phản ánh các bảng ứng dụng; bảng `__EFMigrationsHistory` do EF quản lý không vẽ ở đây. Mapping/FK/index/check thuộc [DbContext](src/OrderInventory.Infrastructure/Persistence/OrderInventoryDbContext.cs) và [configurations](src/OrderInventory.Infrastructure/Persistence/Configurations); lịch sử schema tại [migrations](src/OrderInventory.Infrastructure/Persistence/Migrations). Các FK giữ lịch sử bằng Restrict. Một balance/product và ít nhất một line/order được Application tạo cùng transaction; FK riêng không ép parent phải có child. Soft delete giữ record, còn đơn cũ đọc snapshot. InventoryMovement dùng composite FK `(OrderLineId, ProductId)` để giữ đúng nguồn, cùng filtered unique `(OrderLineId, Type)` để mỗi dòng có tối đa một Sale và một CancellationReturn. Index báo cáo được sở hữu bởi [OrderConfiguration](src/OrderInventory.Infrastructure/Persistence/Configurations/OrderConfiguration.cs).

```mermaid
erDiagram
    Categories ||--o{ Products : categorizes
    Products ||--|| InventoryBalances : has
    Products ||--o{ InventoryMovements : records
    UserAccounts ||--o{ InventoryMovements : performs
    Customers ||--o{ CustomerAuditEntries : records
    UserAccounts ||--o{ CustomerAuditEntries : performs
    Customers ||--o{ Orders : places
    UserAccounts ||--o{ Orders : creates
    UserAccounts |o--o{ Orders : completes
    UserAccounts |o--o{ Orders : cancels
    Orders ||--|{ OrderLines : contains
    Orders ||--o{ OrderIdempotencyKeys : createdBy
    UserAccounts ||--o{ OrderIdempotencyKeys : sends
    Products ||--o{ OrderLines : referencedBy
    OrderLines |o--o{ InventoryMovements : saleOrCancellationSource
    Orders {
        int Id PK
        int CustomerId FK
        int CreatedBy FK
        datetimeoffset CreatedAt
        int Status "Pending, Completed or Cancelled"
        decimal Total "whole VND"
        datetimeoffset CompletedAt "nullable"
        int CompletedBy FK "nullable"
        datetimeoffset CancelledAt "nullable"
        int CancelledBy FK "nullable"
        nvarchar CancellationReason "optional, max 512"
        rowversion RowVersion
    }
    OrderLines {
        int Id PK
        int OrderId FK
        int ProductId FK
        int Quantity
        nvarchar SkuSnapshot
        nvarchar NameSnapshot
        decimal UnitPriceSnapshot
        decimal LineTotal
    }
    Customers {
        int Id PK
        nvarchar Name
        nvarchar Phone "optional, not unique"
        nvarchar Email "optional, not unique"
        nvarchar Address
        bit IsDeleted
        datetimeoffset CreatedAt
        rowversion RowVersion
    }
    CustomerAuditEntries {
        bigint Id PK
        int CustomerId FK
        int ActorId FK
        int Action
        nvarchar ChangedFields "field names only"
        datetimeoffset OccurredAt
    }
    Categories {
        int Id PK
        nvarchar Name
        nvarchar Description "optional"
        bit IsDeleted
        datetimeoffset CreatedAt
        rowversion RowVersion
    }
    Products {
        int Id PK
        int CategoryId FK
        nvarchar Sku UK
        nvarchar Name
        nvarchar Description "optional"
        decimal UnitPrice "whole VND"
        bit IsDeleted
        datetimeoffset CreatedAt
        rowversion RowVersion
    }
    InventoryBalances {
        int ProductId PK,FK
        int OnHand "nonnegative"
    }
    InventoryMovements {
        bigint Id PK
        int OrderLineId FK "nullable, unique with Type; matching ProductId"
        int ProductId FK
        int ActorId FK
        int Delta
        int BalanceAfter
        int Type "Receipt, Adjustment, Sale, CancellationReturn"
        nvarchar Reason
        datetimeoffset OccurredAt
    }
    UserAccounts {
        int Id PK
        nvarchar UserName
        nvarchar NormalizedUserName UK
        nvarchar PasswordHash
        int Role
        bit IsActive
        int TokenVersion
        datetimeoffset CreatedAt
        rowversion RowVersion
    }
    OrderIdempotencyKeys {
        int ActorId PK,FK
        varchar Key PK "max 64"
        char RequestHash "SHA-256 hex"
        int OrderId FK
        datetimeoffset CreatedAt "kept 24 hours"
    }
    OutboxMessages {
        bigint Id PK
        varchar Type "OrderCreated, OrderCompleted, OrderCancelled"
        nvarchar Payload "JSON"
        datetimeoffset OccurredAt
        datetimeoffset PublishedAt "null until sent to the Redis stream"
    }
    SeedHistory {
        int Id PK
        nvarchar SeedVersion "unique with SeedUnitKey"
        nvarchar SeedUnitKey
        datetimeoffset CompletedAt
    }
```

[CatalogSeedService](src/OrderInventory.Application/Seeding/CatalogSeedService.cs) tạo demo category, `DEMO-COFFEE` và `DEMO-TEA` với receipt/history ban đầu dưới cùng transaction với seed marker. Migration/seed chạy lại giữ nguyên dữ liệu đã sửa; không ghi đè tồn hoặc thông tin đăng nhập.

[OrderSeedService](src/OrderInventory.Application/Seeding/OrderSeedService.cs) tạo bộ demo riêng `DEMO-ORDER-ITEM` giá10.000 VND: receipt5, một đơn Pending quantity2/tổng20.000, tồn còn3. Customer/category riêng; không trừ/reset tồn coffee/tea hoặc dữ liệu cũ. Seed dùng chung transaction core của OrderService; Customer/audit/catalog/opening receipt/order/Sale và marker `v1/order-demo` cùng commit/rollback. Chạy lại không tạo thêm đơn hoặc reset chỉnh sửa. Nếu SKU đã được dùng nhưng chưa có marker, seed từ chối thay vì nhận nhầm dữ liệu người dùng. Đây là demo tạo đơn, chưa phải fixture doanh thu cho báo cáo.

## Báo cáo doanh thu

| Method | Route | UC | Quyền / kết quả |
|---|---|---|---|
| GET | `/api/v1/reports/revenue/daily` | UC-REP01 | Admin;200 RevenueReport |
| GET | `/api/v1/reports/revenue/monthly` | UC-REP02 | Admin;200 RevenueReport |
| GET | `/api/v1/reports/top-products` | UC-REP03 | Admin;200 TopProductsReport |

Dùng `fromDate` và `toDate` dạng `YYYY-MM-DD`; khoảng gồm ngày đầu, loại ngày cuối, tối đa366 ngày theo Việt Nam UTC+7. Top nhận `topN` mặc định10, tối đa100. Policy ghi nhận Completed/CompletedAt, whole VND, zero buckets và ranking/nhãn lịch sử được xác nhận tại [COMET — BR-13/24/25](docs/system-design.md#17-business-rule-register). Query/response metadata và validation thuộc [Reporting contracts](src/OrderInventory.Application/Reporting/Contracts.cs), [RevenuePolicy](src/OrderInventory.Application/Reporting/RevenuePolicy.cs) và [RevenueReadService](src/OrderInventory.Application/Reporting/RevenueReadService.cs); route/security thuộc [ReportsController](src/OrderInventory.Api/Controllers/ReportsController.cs). Xem schema tại [OpenAPI JSON](http://localhost:8080/swagger/v1/swagger.json). Staff403; input sai400; aggregate quá giới hạn Selected28 chữ số trả409 `report_overflow`, cùng ProblemDetails chuẩn.

[SqlRevenueQuery](src/OrderInventory.Infrastructure/Reporting/SqlRevenueQuery.cs) sở hữu SQL aggregate tham số hóa; [OrderConfiguration](src/OrderInventory.Infrastructure/Persistence/Configurations/OrderConfiguration.cs) và forward [RevenueIndexes](src/OrderInventory.Infrastructure/Persistence/Migrations/20261110185432_RevenueIndexes.cs) sở hữu filtered CompletedAt index kèm Total. Query-plan evidence thuộc report thực thi; không coi index hoặc source tồn tại là số đo hiệu năng.

[RevenueSeedService](src/OrderInventory.Application/Seeding/RevenueSeedService.cs) sở hữu fixture riêng `REPORT-A`/`REPORT-B`, marker `v1/revenue-demo` và transaction chứa toàn bộ data/marker. Khoảng `fromDate=2026-01-31&toDate=2026-02-03` có oracle độc lập: ngày31/01 là70 VND,01/02 là150 VND,02/02 là0; tháng01 là70, tháng02 là150, tổng220 từ2 Completed. Top A quantity7/revenue120 với nhãn `Report A latest`, rồi B quantity4/revenue100; Pending và Cancelled bị loại. Seed có category/customer/receipts riêng, giữ nguyên dữ liệu demo cũ và dữ liệu đã sửa khi chạy lại. Oracle này là kỳ vọng fixture; kết quả chạy kiểm chứng nằm trong report thực thi.

## Kiểm tra

Test projects nằm trong `tests/` (unit, SQL Server + Redis integration, HTTP) và chạy trong [CI](.github/workflows/ci.yml). Chạy local cần `ConnectionStrings__Database` (SQL test, ví dụ SQL của Compose) qua biến môi trường hoặc user-secrets; Redis mặc định `127.0.0.1:16379`:

```powershell
dotnet test tests/OrderInventory.Application.Tests
dotnet test tests/OrderInventory.Infrastructure.Tests
dotnet test tests/OrderInventory.Api.Tests
```

Quan sát hệ thống: `docker compose -f compose.yaml -f compose.observability.yaml up -d --wait`, mở Grafana `http://localhost:3000`, dashboard **Order & Inventory API**. Kiểm tra build bằng các lệnh ở phần chuẩn bị; kiểm tra model/migration bằng:

```powershell
dotnet ef migrations has-pending-model-changes --project src/OrderInventory.Infrastructure --startup-project tools/OrderInventory.DbMigrator
```

Sau khi Compose ready, dùng Swagger kiểm tra đăng nhập Admin/Staff, Admin gọi `GET /api/v1/users` trả 200 và Staff gọi cùng endpoint trả 403. Admin đối chiếu bộ dữ liệu báo cáo bằng khoảng và oracle ở phần báo cáo; tạo đơn rồi complete/cancel để quan sát state/kho/history. Các thao tác smoke thay đổi dữ liệu local, nên dùng project riêng khi cần giữ dữ liệu demo.

`dotnet test` trên `OrderInventory.sln` không gồm test projects; chạy từng project như trên. Unit kiểm service/policy; các bảo đảm rollback, FK/unique, đồng thời và ledger cần SQL Server thật; HTTP tests kiểm JWT/quyền/DTO/ProblemDetails. Không suy ra suite pass từ build hoặc Swagger smoke.

Chỉ chạy local, không gồm thanh toán online hay multi-tenant. Không có automatic write retry, refresh token, restore soft delete hoặc reset password API. SLA và log retention còn TBD; số đo ở phần V2 là benchmark trên một máy, không phải SLA.
