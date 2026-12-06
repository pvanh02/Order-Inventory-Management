# Nghiệp vụ đã chốt — Order & Inventory API v1

Tài liệu gom toàn bộ business rule **đã quyết định** của API v1 vào một chỗ, nhóm theo miền nghiệp vụ. Đây là bản tổng hợp để tra cứu nhanh; thẩm quyền vẫn thuộc [COMET System Design](system-design.md) (requirement/UC/BR, register quyết định), [README](../README.md) (API, ERD, cách chạy) và source được dẫn. Khi một rule thay đổi, cập nhật owner gốc trước rồi đồng bộ file này.

Các rule có link tới source đã được đối chiếu với code ngày 2026-11-17. Mục [Chưa chốt](#15-chưa-chốt) liệt kê riêng những gì còn Proposed/TBD; không mục nào trong đó là quyết định.

## Mục lục

1. [Quy ước trạng thái và nguồn](#1-quy-ước-trạng-thái-và-nguồn)
2. [Phạm vi v1](#2-phạm-vi-v1)
3. [Actor và phân quyền](#3-actor-và-phân-quyền)
4. [Tài khoản và JWT](#4-tài-khoản-và-jwt)
5. [Danh mục và sản phẩm](#5-danh-mục-và-sản-phẩm)
6. [Tồn kho](#6-tồn-kho)
7. [Khách hàng](#7-khách-hàng)
8. [Tạo và tra cứu đơn hàng](#8-tạo-và-tra-cứu-đơn-hàng)
9. [Vòng đời đơn hàng](#9-vòng-đời-đơn-hàng)
10. [Báo cáo doanh thu](#10-báo-cáo-doanh-thu)
11. [Dữ liệu mẫu và khởi động](#11-dữ-liệu-mẫu-và-khởi-động)
12. [Lỗi, ProblemDetails và retry](#12-lỗi-problemdetails-và-retry)
13. [Giới hạn và validation dùng chung](#13-giới-hạn-và-validation-dùng-chung)
14. [Mở rộng v2: Redis, idempotency, rate limit, sự kiện](#14-mở-rộng-v2-redis-idempotency-rate-limit-sự-kiện)
15. [Chưa chốt](#15-chưa-chốt)

## 1. Quy ước trạng thái và nguồn

Cột **TT** dùng đúng nhãn của [COMET](system-design.md#1-introduction):

| Nhãn | Ý nghĩa |
|---|---|
| **R** — Required | Có căn cứ trực tiếp trong brief hoặc AGENTS |
| **C** — Confirmed | User đã xác nhận, trong phạm vi ghi ở nguồn |
| **S** — Selected | Người triển khai chọn trong phạm vi được giao và đã có source; không phải user approval. Đổi được mà không cần user chốt lại nghiệp vụ, nhưng phải cập nhật owner/test tương ứng |

Proposed/TBD không xuất hiện ở các mục 2–13. Cột **Nguồn** dùng ký hiệu sau; các file local-only được ghi bằng đường dẫn, không link, vì chúng không nằm trong repository phân phối.

| Ký hiệu | Nguồn |
|---|---|
| SD | [docs/system-design.md](system-design.md) — kèm số mục, ví dụ SD §1.7 |
| RM | [README.md](../README.md) |
| BRF | `docs/brief.md` (local-only) |
| AG | `AGENTS.md` (local-only) |
| IC | `plans/261102-1836-order-inventory-v1-implementation/implementation-contract.md` (local-only) |
| P03R | `plans/261102-1836-order-inventory-v1-implementation/reports/phase-03-execution.md` (local-only), mục Confirmed/Implementer-selected |
| P12R | `plans/261102-1836-order-inventory-v1-implementation/reports/phase-01-02-implementation.md` (local-only), mục Quyết định |
| P04 | `plans/261102-1836-order-inventory-v1-implementation/phase-04-customers-and-atomic-orders.md` (local-only), Hợp đồng thực thi 4.1/4.2/4.3 |
| P05 | `plans/261102-1836-order-inventory-v1-implementation/phase-05-order-lifecycle.md` (local-only), Goal và Hợp đồng thực thi 5.1 |
| P06 | `plans/261102-1836-order-inventory-v1-implementation/phase-06-revenue-reports.md` (local-only), Hợp đồng thực thi |
| V2 | `plans/261203-0057-v2-redis-and-cv-upgrades/plan.md` (local-only), quyết định D1–D5 (user chốt 2026-12-03) |

ID gốc dùng hệ ID của COMET: R-F/R-T (requirement), UC, BR, AC (tiêu chí nghiệm thu brief), TBD (register quyết định), QA (quality scenario).

## 2. Phạm vi v1

| Quy tắc | ID gốc | TT | Nguồn |
|---|---|---|---|
| REST API cho một cửa hàng nhỏ: danh mục, sản phẩm, tồn kho, khách hàng, đơn hàng, báo cáo doanh thu. Chỉ có **một kho** | R-F03…R-F07 | R | BRF §1, §4; SD [§1.2](system-design.md#12-scope-and-non-goals) |
| Ngoài v1: frontend, thanh toán online, nhiều kho, multi-tenant, email/SMS, import/export CSV, message queue, caching, microservices | R-S01 | R | BRF §5; AG; SD §1.2 |
| Không suy diễn thêm nhà cung cấp, đơn mua hàng, vận chuyển, khuyến mãi, thuế, trả hàng/hoàn tiền hay tự đăng ký tài khoản | R-S01 | R | SD §1.2, [§6.8](system-design.md#68-order-state-model--confirmed--implemented) |
| Không có refresh token hay tự động retry thao tác ghi. Idempotency-Key (tùy chọn) chỉ có cho tạo đơn từ v2, xem [mục 14](#14-mở-rộng-v2-redis-idempotency-rate-limit-sự-kiện) | TBD-05, TBD-12, D1 | C | P12R; P04 4.2; P05; V2 |
| Không có (brief không yêu cầu): khôi phục bản ghi xóa mềm, đặt lại mật khẩu, sửa username, xóa tài khoản, xóa đơn, thao tác hàng loạt, tự hủy đơn Pending theo timeout | R-S01 | R | SD [§4.13](system-design.md#413-uc-usr01--quản-lý-người-dùng-uc-usr0206), [§6.8](system-design.md#68-order-state-model--confirmed--implemented), [§7.6](system-design.md#76-api-surface--current-executable-owners); RM [Kiểm tra](../README.md#kiểm-tra) |
| V1 chỉ chạy local bằng Docker Compose, không triển khai môi trường thật; backup/restore dữ liệu chưa thuộc v1 | R-S01, R-T11 | R | BRF §8, §9; SD [§7.5](system-design.md#75-local-deployment--selected-verification-tracked-separately) |

## 3. Actor và phân quyền

| Quy tắc | ID gốc | TT | Nguồn |
|---|---|---|---|
| Hai role: **Admin** và **Staff**. Không có người dùng ẩn danh; mọi endpoint nghiệp vụ trừ đăng nhập đều cần JWT | BR-01, R-F01 | R | BRF §2; SD [§1.7](system-design.md#17-business-rule-register); [AuthController](../src/OrderInventory.Api/Controllers/AuthController.cs) là controller duy nhất có `AllowAnonymous` |
| Customer là dữ liệu, không phải actor, không có tài khoản hay luồng tự đặt hàng | BR-18 | R | SD [§2.1](system-design.md#21-actor-definitions) |
| Swagger UI/OpenAPI spec chỉ bật và cho phép anonymous ở Development; ngoại lệ này không mở quyền vào dữ liệu nghiệp vụ | TBD-13 | C | SD §7.5; P12R; [Program](../src/OrderInventory.Api/Program.cs) |
| Staff không xem báo cáo doanh thu, không quản lý người dùng | BR-02, R-F02 | R | BRF §2, §6 |
| Quyền được kiểm ở cả HTTP boundary (role) và Application (role + quyền theo tài nguyên) | BR-02 | S | SD [§3.4](system-design.md#34-detail-selection-and-shared-contract); [Controllers](../src/OrderInventory.Api/Controllers) |

**Ma trận quyền** — route đầy đủ ở [README — API hiện có](../README.md#api-hiện-có):

| Thao tác | UC | Admin | Staff | TT | Nguồn |
|---|---|---|---|---|---|
| Đăng nhập | UC-AUTH01 | Có | Có | R | BRF §6 |
| Xem danh sách/chi tiết, tạo, đổi role, bật/tắt tài khoản | UC-USR02…06 | Có | Không (403) | C | P12R; SD [§2.3](system-design.md#23-permission-matrix); [UsersController](../src/OrderInventory.Api/Controllers/UsersController.cs) |
| Xem danh mục, sản phẩm | UC-CAT01/02, UC-PRD01/02 | Có | Có | R | BRF §6 |
| Tạo/sửa/xóa mềm danh mục, sản phẩm | UC-CAT03…05, UC-PRD03…05 | Có | Không (403) | C | P03R; [CategoriesController](../src/OrderInventory.Api/Controllers/CategoriesController.cs), [ProductsController](../src/OrderInventory.Api/Controllers/ProductsController.cs) |
| Xem tồn, nhập kho, xem lịch sử kho | UC-INV01/02/04 | Có | Có | C | P03R; [InventoryController](../src/OrderInventory.Api/Controllers/InventoryController.cs) |
| Điều chỉnh tồn | UC-INV03 | Có | Không (403) | C | P03R; InventoryController |
| Xem/tạo/sửa khách hàng | UC-CUS01…04 | Có | Có | C | BR-22; P04 4.1 |
| Xóa mềm khách hàng, xem lịch sử thay đổi khách hàng | UC-CUS05/06 | Có | Không (403) | C | BR-22/23; [CustomersController](../src/OrderInventory.Api/Controllers/CustomersController.cs) |
| Tạo đơn, xem chi tiết và tra cứu **mọi** đơn | UC-ORD01/02/03 | Có | Có | C | TBD-10; P04 4.2 |
| Hoàn tất / hủy đơn | UC-ORD05/04 | Mọi đơn | Chỉ đơn do mình tạo | C | TBD-02; P05; [OrderLifecyclePolicy](../src/OrderInventory.Application/Orders/OrderLifecyclePolicy.cs) |
| Báo cáo doanh thu ngày/tháng, top sản phẩm | UC-REP01…03 | Có | Không (403) | R | BR-02/13; [ReportsController](../src/OrderInventory.Api/Controllers/ReportsController.cs), [RevenuePolicy](../src/OrderInventory.Application/Reporting/RevenuePolicy.cs) |

UC-INV05 (ghi movement), UC-ORD06 (kiểm tra/định giá) và UC-ORD07 (trừ kho) là hành vi nội bộ, không có endpoint và dùng danh tính của UC khởi tạo (SD §2.3).

## 4. Tài khoản và JWT

| Quy tắc | ID gốc | TT | Nguồn |
|---|---|---|---|
| Đăng nhập bằng username/password; nhận access JWT. Role lấy từ dữ liệu tài khoản, client không tự khai role | UC-AUTH01, TBD-05 | C | P12R; SD [§4.1](system-design.md#41-uc-auth01--đăng-nhập-và-nhận-jwt) |
| Sai thông tin đăng nhập hoặc tài khoản inactive → 401 với thông báo chung, không tiết lộ tài khoản có tồn tại | UC-AUTH01 E1 | S | SD §4.1; [AuthenticationService](../src/OrderInventory.Application/Identity/AuthenticationService.cs) |
| Access token hạn **30 phút**, không có refresh token; hết hạn thì đăng nhập lại | TBD-05 | C | P12R; [JwtOptions](../src/OrderInventory.Infrastructure/Configuration/JwtOptions.cs) bắt buộc đúng 30 |
| Đổi role hoặc active state **thực sự** làm token đã cấp bị từ chối ở request kế tiếp; thao tác không đổi giá trị (no-op) không thu hồi token | BR-20 | C | P12R; SD §1.7 |
| Cơ chế: TokenVersion tăng khi đổi thực sự; mỗi request kiểm account/role/active/version từ DB | BR-20 | S | [CurrentAccountTokenValidator](../src/OrderInventory.Api/Security/CurrentAccountTokenValidator.cs) |
| Admin quản lý tài khoản: list/detail, tạo (active ngay), đổi role Admin/Staff, bật/tắt active | R-F08, UC-USR02…06 | C | P12R; [UserAdministrationService](../src/OrderInventory.Application/Identity/UserAdministrationService.cs) |
| Không được hạ quyền hoặc vô hiệu hóa **Admin active cuối cùng**, kể cả khi nhiều request cạnh tranh → 409 `last_active_admin` | BR-19 | C | P12R; UserAdministrationService; Serializable + rowversion là S |
| Username duy nhất sau chuẩn hóa (trim + uppercase invariant); trùng → 409 `duplicate_username` | UC-USR04 | S | SD §4.13 |
| Username 3–64 ký tự ASCII, bắt đầu bằng chữ/số, sau đó chữ/số/`_`/`.`/`-`; password 12–128 ký tự; role nhận `Admin`/`Staff` không phân biệt hoa thường | TBD-14 | S | SD §4.13; [IdentityValidation](../src/OrderInventory.Application/Identity/IdentityValidation.cs) |
| Token ký HS256, khóa Base64 tối thiểu 32 byte, clock skew bằng 0 | TBD-14 | S | SD [§1.6](system-design.md#16-decision-and-tbd-register); JwtOptions, Program |
| Không trả password, hash hay token trong DTO; không đưa chúng vào code, log, tài liệu | BR-14, R-T13 | R | BRF §8; AG |

## 5. Danh mục và sản phẩm

| Quy tắc | ID gốc | TT | Nguồn |
|---|---|---|---|
| CRUD danh mục và sản phẩm; mỗi sản phẩm thuộc một danh mục chưa xóa (danh mục thiếu/đã xóa → 404) | R-F03, UC-PRD03 | R | BRF §4; SD [§4.2](system-design.md#42-uc-prd03--tạo-sản-phẩm) |
| SKU được trim + uppercase, **bất biến** sau khi tạo, **duy nhất kể cả sản phẩm đã xóa mềm**, không tái sử dụng | BR-03 | C | P03R; [CatalogRules](../src/OrderInventory.Domain/Catalog/CatalogRules.cs), [CatalogService](../src/OrderInventory.Application/Catalog/CatalogService.cs) |
| SKU trùng → 409 `duplicate_sku`; gửi SKU khác khi sửa → 409 `sku_immutable` | BR-03 | S | CatalogService |
| SKU 1–64 ký tự ASCII, bắt đầu chữ/số, sau đó chữ/số/`.`/`_`/`-` | BR-03 | S | P03R; CatalogRules |
| Giá là **VND nguyên dương** (1 … 999 999 999 999 999 999, tối đa 18 chữ số); phần lẻ bị từ chối, không làm tròn | TBD-08 | C (nguyên dương) / S (bound) | P03R; CatalogRules |
| Sửa sản phẩm đổi được danh mục, tên, mô tả, giá; giá mới chỉ áp dụng cho đơn tạo sau đó | UC-PRD04, BR-15 | C | SD §4.2 |
| Sản phẩm mới có tồn 0, tạo cùng transaction, không sinh movement 0; tồn dương ban đầu phải đi qua nhập kho. Payload catalog không nhận tồn | UC-PRD03 | S | P03R; SD §4.2 |
| Tên danh mục không bắt buộc duy nhất. Độ dài: tên danh mục ≤120, mô tả danh mục ≤1000, tên sản phẩm ≤200, mô tả sản phẩm ≤2000 | UC-CAT03, UC-PRD03 | S | P03R; [Category](../src/OrderInventory.Domain/Catalog/Category.cs), [Product](../src/OrderInventory.Domain/Catalog/Product.cs) |
| Xóa là **xóa mềm**: giữ record, SKU, lịch sử kho và tham chiếu đơn; ẩn khỏi list/detail thông thường | BR-10, AC-07 | C | P03R; SD §1.7 |
| Không xóa danh mục còn sản phẩm active → 409 `category_not_empty`; không xóa sản phẩm còn tồn khác 0 → 409 `stock_remaining` | TBD-04 | C | P03R; CatalogService |
| Xóa lặp bản ghi đã xóa → 204, không thay đổi gì; bản ghi không tồn tại → 404 | UC-CAT05, UC-PRD05 | C | P03R; SD [§4.3](system-design.md#43-uc-prd05--xóa-mềm-sản-phẩm) |
| Không có khôi phục (restore) danh mục/sản phẩm đã xóa | UC-PRD05 | R | SD [§6.9](system-design.md#69-product-state-model--confirmed--implemented) |
| Gán sản phẩm vào danh mục và xóa danh mục cùng khóa danh mục; ghi kho và xóa sản phẩm cùng khóa sản phẩm, để không có khoảng hở giữa kiểm tra và ghi | UC-CAT05, UC-PRD05 | S | P03R; SD §4.3 |
| Danh sách sản phẩm lọc `categoryId`, `minPrice`/`maxPrice` (VND nguyên), `inStock`, `search`; sort `id`, `name`, `sku`, `unitPrice`, `onHand`, `createdAt` (± bằng dấu `-`). Danh mục sort `id`, `name`, `createdAt` | BR-16, AC-06 | R (có paging/lọc/sort) / S (field) | BRF §3; [CatalogValidation](../src/OrderInventory.Application/Catalog/CatalogValidation.cs) |

## 6. Tồn kho

| Quy tắc | ID gốc | TT | Nguồn |
|---|---|---|---|
| Một kho; mỗi sản phẩm có đúng một số dư (on-hand) | R-F04 | R | BRF §4; SD [§5.4](system-design.md#54-persistence-constraints--current-owners) |
| Số lượng là số nguyên; tồn **không bao giờ âm** sau bất kỳ thao tác nào; tối đa 2 147 483 647 | BR-05, R-T06 | R / S (giới hạn trên) | AG; P03R; [EfInventoryWriter](../src/OrderInventory.Infrastructure/Persistence/EfInventoryWriter.cs) |
| Mỗi thay đổi tồn có **đúng một** InventoryMovement ghi delta và `balanceAfter` của chính lần cập nhật đó, cùng transaction với thay đổi tồn | BR-06, AC-05 | R | BRF §4, §7; [InventoryMovement](../src/OrderInventory.Domain/Inventory/InventoryMovement.cs) |
| Bốn loại movement: `Receipt` (delta dương), `Adjustment` (delta khác 0, có lý do), `Sale` (delta âm, gắn dòng đơn), `CancellationReturn` (delta dương, gắn dòng đơn). Mỗi dòng đơn có tối đa một Sale và một CancellationReturn | BR-06, BR-12 | S | InventoryMovement; RM [Cấu trúc và schema](../README.md#cấu-trúc-và-schema-hiện-có) |
| Nhập kho: Admin/Staff; quantity nguyên dương (1 … 2 147 483 647); lý do tùy chọn ≤512 ký tự | UC-INV02 | C (dương) / S (bound) | P03R; [InventoryService](../src/OrderInventory.Application/Inventory/InventoryService.cs) |
| Điều chỉnh: chỉ Admin; signed delta khác 0 (trong ±2 147 483 647); lý do bắt buộc 1–512 ký tự sau trim. Không có ghi đè tồn tuyệt đối | UC-INV03 | C / S (bound) | P03R; InventoryService |
| Thay đổi làm tồn âm → 409 `insufficient_stock`; vượt giới hạn trên → 409 `stock_overflow`; sản phẩm thiếu hoặc đã xóa mềm → 404 (trừ hoàn kho khi hủy đơn, xem mục 9) | BR-05 | S | EfInventoryWriter |
| Người thực hiện lấy từ JWT, không nhận actor hay tồn hiện tại từ payload | UC-INV02/03 | S | SD [§4.4](system-design.md#44-uc-inv02--nhập-kho); RM |
| Admin/Staff xem lịch sử kho, **gồm cả sản phẩm đã xóa mềm**; lọc `productId`, `actorId`, `type`, `from`/`to` theo `[from,to)`; sort `id`, `occurredAt` | UC-INV04 | C (quyền, gồm hàng đã xóa) / S (query) | P03R; SD [§4.5](system-design.md#45-uc-inv03--điều-chỉnh-tồn-kho); CatalogValidation |
| Các yêu cầu đồng thời không được phá BR-05: cập nhật có điều kiện trong transaction của owner, lấy `balanceAfter` từ chính câu UPDATE; không kiểm-rồi-ghi thiếu bảo vệ | BR-08, TBD-01 | R / S (cơ chế) | AG; IC §3.4; EfInventoryWriter |
| Không tự động retry nhập/điều chỉnh khi mất phản hồi; không có bảo đảm idempotency HTTP | TBD-12 | C | P03R |
| Đối soát: `balanceAfter` của movement cũ không nhất thiết bằng tồn hiện tại; dùng tồn mở đầu + Σ delta = on-hand | BR-06 | R | SD [§5.3](system-design.md#53-entity-responsibilities-and-invariants) |

## 7. Khách hàng

| Quy tắc | ID gốc | TT | Nguồn |
|---|---|---|---|
| Tên bắt buộc 1–200 ký tự; phone ≤32, email ≤254 (đúng định dạng), address ≤1000 đều tùy chọn. Trim; giá trị tùy chọn rỗng → null | BR-21, TBD-09 | C | P04 4.1; [CustomerRules](../src/OrderInventory.Domain/Customers/CustomerRules.cs) |
| Phone/email **không** bắt buộc duy nhất | BR-21 | C | P04 4.1 |
| Admin/Staff xem, tạo, sửa. Sửa (PUT) thay toàn bộ profile; field bị bỏ qua hoặc rỗng thành null | BR-22, UC-CUS04 | C / S (PUT) | P04 4.1; RM |
| Chỉ Admin xóa mềm. Khách đã xóa bị ẩn khỏi list/detail (404), không dùng cho đơn mới, vẫn giữ record, lịch sử và tham chiếu từ đơn cũ. Xóa lặp → 204 | BR-22, TBD-04 | C | P04 4.1; [CustomerService](../src/OrderInventory.Application/Customers/CustomerService.cs) |
| Admin đọc lịch sử tạo/sửa/xóa của khách, **kể cả sau khi xóa mềm**; mỗi sự kiện gồm actor, thời điểm, loại thao tác và **tên** trường thay đổi | BR-23, UC-CUS06 | C | P04 4.1 |
| Lịch sử không lưu bản sao phone/email/address | BR-23 | C | P04 4.1; [CustomerAuditEntry](../src/OrderInventory.Domain/Customers/CustomerAuditEntry.cs) |
| Lịch sử ghi cùng transaction với thay đổi, chỉ thêm (append-only), không có endpoint sửa/xóa. Sửa không đổi giá trị sau chuẩn hóa và xóa lặp không tạo sự kiện | BR-23 | S | P04 4.1; CustomerService |
| List tìm theo tên/phone/email; sort `id`, `name`, `createdAt`. Lịch sử mới nhất trước, trùng thời điểm thì theo ID | UC-CUS01/06 | S | P04 4.1; [CustomerValidation](../src/OrderInventory.Application/Customers/CustomerValidation.cs) |

## 8. Tạo và tra cứu đơn hàng

| Quy tắc | ID gốc | TT | Nguồn |
|---|---|---|---|
| Đơn có nhiều dòng sản phẩm; Admin/Staff tạo được | R-F06, UC-ORD01 | R | BRF §4 |
| **Customer bắt buộc** và phải tồn tại, chưa xóa: thiếu `customerId` → 400; không tồn tại/đã xóa → 404 | BR-18, TBD-09 | C | P04 4.2; [OrderService](../src/OrderInventory.Application/Orders/OrderService.cs) |
| 1–100 dòng đầu vào; `productId` và `quantity` nguyên dương; dòng trùng `productId` được gộp; quantity sau gộp ≤ 2 147 483 647 | TBD-08 | C | P04 4.2; [OrderPricingPolicy](../src/OrderInventory.Application/Orders/OrderPricingPolicy.cs) |
| Sản phẩm phải tồn tại và chưa xóa mềm → nếu không, 404 | UC-ORD06 | C | SD [§4.6](system-design.md#46-uc-ord01--uc-ord03--tạo-đơn-nguyên-tử-và-đọc-chi-tiết); OrderService |
| **Giá do server quyết định**: SKU, tên, đơn giá được chụp (snapshot) từ sản phẩm trong cùng transaction. Không nhận giá, tổng, actor hay trạng thái từ client | BR-15 | C | P04 4.2; [Order/OrderLine](../src/OrderInventory.Domain/Orders/Order.cs) |
| `lineTotal = quantity × unitPrice`; `total = Σ lineTotal`. VND nguyên, mỗi dòng và tổng đơn tối đa 18 chữ số, không làm tròn; vượt → 400 | BR-15, TBD-08 | C | P04 4.2; Order/OrderLine; RM |
| Đơn mới ở trạng thái **Pending** và **trừ kho ngay**; không có cơ chế giữ chỗ (reservation) riêng | TBD-03 | C | P04 4.2; SD §6.8 |
| Order, các dòng, mọi lần trừ kho và mọi Sale movement cùng **một transaction**: cùng commit hoặc cùng rollback | BR-07, R-T05 | R | AG; BRF §3 |
| Thiếu kho ở bất kỳ dòng nào → 409 `insufficient_stock` và **không lưu gì** (không Order, dòng, movement hay thay đổi tồn) | AC-03 | R | BRF §7 |
| Hai đơn đồng thời tranh đơn vị cuối cùng: đúng một đơn thành công, tồn không âm | AC-04, BR-08 | R | BRF §7 |
| `createdBy`/`createdAt` lấy từ server (UTC) | UC-ORD01 | C | P04 4.2 |
| Khóa Customer rồi Products theo `productId` tăng dần; đổi giá/xóa sản phẩm cạnh tranh được phân xử bằng cùng khóa, không hứa giá theo thời điểm request đến | UC-ORD06/07 | S | P04 4.2; SD §4.6 |
| Snapshot bất biến: đổi tên/giá, xóa mềm sản phẩm hoặc xóa mềm khách sau đó không làm đổi hay mất thông tin đơn cũ | BR-09, AC-07 | R / C (snapshot) | BRF §7; P04 4.2 |
| Admin/Staff xem **mọi** đơn. Chi tiết đọc từ snapshot đã lưu, không phụ thuộc Product/Customer còn active; DTO đơn không chứa thông tin liên hệ của khách | TBD-10, BR-09 | C / S (không contact) | P04 4.2 |
| Tra cứu: lọc `customerId`, `createdBy`, `productId`, `status` (Pending/Completed/Cancelled, không phân biệt hoa thường), `search` ≤200 trên SKU/tên snapshot, `from`/`to` theo CreatedAt UTC `[from,to)`, `minTotal`/`maxTotal` VND nguyên; sort `id`, `createdAt`, `total`, mặc định `-createdAt`. List trả summary + `lineCount` | BR-16, AC-06 | R (có paging/lọc/sort) / S (field) | P04 4.3; [OrderQueryValidation](../src/OrderInventory.Application/Orders/OrderQueryValidation.cs) |
| Không có xóa đơn | UC-ORD | R | SD §7.6 |

## 9. Vòng đời đơn hàng

```mermaid
stateDiagram-v2
    [*] --> Pending: Tạo đơn, trừ kho
    Pending --> Completed: Hoàn tất, không đổi kho
    Pending --> Cancelled: Hủy, hoàn kho một lần
    Completed --> [*]
    Cancelled --> [*]
```

| Quy tắc | ID gốc | TT | Nguồn |
|---|---|---|---|
| Trạng thái: Pending → Completed **hoặc** Cancelled; cả hai là trạng thái cuối. Không hủy đơn Completed, không mở lại đơn Cancelled | BR-11, TBD-03 | C | P05 (user xác nhận 2026-11-10); SD [§6.8](system-design.md#68-order-state-model--confirmed--implemented) |
| Admin chuyển trạng thái mọi đơn; Staff chỉ đơn **do mình tạo**. Quyền đọc mọi đơn không cấp quyền hoàn tất/hủy đơn người khác | BR-02, TBD-02 | C | P05; OrderLifecyclePolicy |
| Staff không phải chủ đơn → 403, kể cả khi gọi lặp; quyền được kiểm trước khi xét thao tác lặp. Đơn không tồn tại → 404 | UC-ORD04/05 | S | P05 5.1; OrderLifecyclePolicy |
| Hoàn tất (POST không body): **không** đổi tồn hay lịch sử kho; `completedAt`/`completedBy` lấy từ server; không yêu cầu Customer/Product còn active | BR-11, UC-ORD05 | C / S (không body, không cần active) | P05; [OrderService](../src/OrderInventory.Application/Orders/OrderService.cs) |
| Hủy đơn Pending: hoàn **đúng lượng đã trừ, đúng một lần**, kể cả sản phẩm đã xóa mềm; mỗi dòng một CancellationReturn. Trạng thái, tồn và movement cùng một transaction | BR-12 | C | P05; OrderService, EfInventoryWriter |
| Hoàn kho cho sản phẩm đã xóa mềm không mở lại quyền bán, nhập hay điều chỉnh sản phẩm đó | BR-12 | S | IC Baseline 5.2/5.3; EfInventoryWriter |
| Request hủy cần JSON body (`{}` hợp lệ); `reason` tùy chọn, trim, ≤512 ký tự, rỗng → null. `cancelledAt`/`cancelledBy` lấy từ server; snapshot và tổng tiền không đổi | UC-ORD04 | S | P05 (bảng bước 5.2); IC Baseline 5.2/5.3; OrderService |
| Gọi **lặp cùng thao tác** → 200, giữ nguyên actor/thời điểm/lý do gốc, không thêm hiệu ứng (không hoàn kho lần hai) | BR-17, TBD-12 | C | P05 |
| Chuyển sang trạng thái cuối khác → 409 `invalid_order_state` | BR-17 | C | P05; OrderLifecyclePolicy |
| Hoàn tất và hủy đồng thời cùng một đơn Pending: chỉ một bên thắng, bên thua 409, không đổi tồn | QA-11 | C (một transition) / S (cơ chế khóa) | P05; SD [§4.7](system-design.md#47-uc-ord04--hủy-đơn-hàng-confirmed-policy--source-hiện-có) |
| Hoàn kho vượt giới hạn tồn → 409 và rollback toàn bộ thao tác hủy | UC-ORD04 | S | P05 (Dependencies, TBD-08/11/12) |
| Không tự động retry; lỗi tại commit → 503 `commit_outcome_unknown` để đối soát (xem mục 12) | TBD-12 | C | P05 |
| Completed là mốc ghi nhận doanh thu, không có nghĩa là đã thanh toán (v1 không có thanh toán online) | BR-13 | C | SD [§4.9](system-design.md#49-uc-rep01--uc-rep02--doanh-thu-theo-ngày--tháng) |

## 10. Báo cáo doanh thu

Route: `GET /api/v1/reports/revenue/daily`, `/revenue/monthly`, `/top-products` — xem [README — Báo cáo doanh thu](../README.md#báo-cáo-doanh-thu).

| Quy tắc | ID gốc | TT | Nguồn |
|---|---|---|---|
| Chỉ Admin; Staff → 403, quyền kiểm trước khi chạy query | BR-02, BR-13 | R | BRF §2, §6; ReportsController, RevenuePolicy |
| Chỉ đơn **Completed**, ghi nhận theo **CompletedAt**; Pending/Cancelled không có doanh thu | BR-13, TBD-06 | C | P06; [SqlRevenueQuery](../src/OrderInventory.Infrastructure/Reporting/SqlRevenueQuery.cs) |
| Cộng giá trị đã lưu: `Order.Total` cho ngày/tháng, `OrderLine.LineTotal` cho top; VND nguyên. Không dùng giá Product hiện tại; không thêm thuế, phí, chiết khấu, hoàn tiền | BR-13 | C | P06; SqlRevenueQuery |
| Ngày theo giờ Việt Nam **UTC+7**. `fromDate`/`toDate` dạng `YYYY-MM-DD`: `fromDate` **gồm**, `toDate` **loại trừ**, `fromDate < toDate`, tối đa **366 ngày** | BR-24 | C | P06; RevenuePolicy |
| Năm hợp lệ 2…9998; sai khoảng → 400 | BR-24 | S | P06; RevenuePolicy |
| Trả đủ bucket ngày/tháng trong khoảng, bucket không có đơn = 0; tháng đầu/cuối chỉ tính phần nằm trong khoảng | BR-24 | C | P06; [RevenueReadService](../src/OrderInventory.Application/Reporting/RevenueReadService.cs) |
| Response kèm metadata múi giờ, tiền tệ `VND`, cách ghi nhận (`Completed / CompletedAt`), tổng doanh thu và số đơn | UC-REP01/02 | S | [Reporting contracts](../src/OrderInventory.Application/Reporting/Contracts.cs), RevenueReadService |
| Top sản phẩm xếp theo **quantity DESC → revenue DESC → productId ASC**; `topN` mặc định 10, 1…100; không có metric khác. Không có giao dịch đủ điều kiện → danh sách rỗng | BR-25 | C | P06; RevenueReadService, SqlRevenueQuery |
| SKU/tên hiển thị lấy từ snapshot của dòng đủ điều kiện **mới nhất** theo CompletedAt DESC → orderId DESC → lineId DESC; sản phẩm đã xóa mềm vẫn được xếp hạng | BR-25 | C | P06; SqlRevenueQuery |
| Tổng vượt 28 chữ số hoặc tràn số → 409 `report_overflow`, không trả tổng một phần; quantity tổng hợp kiểu long | UC-REP01…03 | S | P06; RevenuePolicy, RevenueReadService |
| Báo cáo chỉ đọc; tổng hợp bằng SQL tham số hóa tại SQL Server, không tải toàn bộ đơn vào memory | R-T08 | R (query tối ưu hoặc stored procedure) / S (SQL aggregate) | BRF §3; P06 |

## 11. Dữ liệu mẫu và khởi động

| Quy tắc | ID gốc | TT | Nguồn |
|---|---|---|---|
| `docker compose up` chạy API + SQL Server, tự áp dụng migration và dữ liệu mẫu | AC-01, R-T11 | R | BRF §3, §7 |
| Migrator chạy một lần (migrate → seed) trước khi API khởi động; API không khởi động khi còn migration chưa áp dụng hoặc chưa có Admin active. Không có health endpoint anonymous | TBD-13 | S | SD §7.5; [DbMigrator](../tools/OrderInventory.DbMigrator/Program.cs), [Program](../src/OrderInventory.Api/Program.cs) |
| Mỗi đơn vị seed ghi dữ liệu và marker `SeedHistory` (version `v1`) trong **cùng transaction**; chạy lại không nhân đôi và không reset dữ liệu đã sửa (mật khẩu, role, tồn, đơn). Nếu SKU demo đã tồn tại mà chưa có marker thì seed từ chối thay vì nhận nhầm dữ liệu người dùng | TBD-13 | S | IC §3.3; RM |
| Tồn dương của seed đi qua Receipt và lịch sử kho, không đặt thẳng on-hand | BR-06 | S | IC §3.3; [CatalogSeedService](../src/OrderInventory.Application/Seeding/CatalogSeedService.cs) |
| `identity`: một Admin và một Staff từ cấu hình môi trường; không có mật khẩu/hash trong code hay migration. Đổi mật khẩu bootstrap sau khi đã có marker không đổi tài khoản | R-T13 | S | P12R; [BootstrapSeedService](../src/OrderInventory.Application/Seeding/BootstrapSeedService.cs); RM |
| `catalog-inventory`: danh mục demo, `DEMO-COFFEE` (25 000 VND, nhập 10) và `DEMO-TEA` (18 000 VND, nhập 20) | — | S | CatalogSeedService; RM |
| `order-demo`: `DEMO-ORDER-ITEM` 10 000 VND, nhập 5, một đơn Pending quantity 2/tổng 20 000, tồn còn 3; danh mục/khách riêng. Không phải oracle doanh thu | — | S | P04 4.3; [OrderSeedService](../src/OrderInventory.Application/Seeding/OrderSeedService.cs) |
| `revenue-demo`: `REPORT-A`/`REPORT-B` nhập 20 mỗi mã. Oracle độc lập cho `fromDate=2026-01-31&toDate=2026-02-03`: ngày 70 / 150 / 0, tháng 1 = 70, tháng 2 = 150, tổng 220 từ 2 đơn Completed; top A (qty 7, 120, nhãn `Report A latest`) rồi B (qty 4, 100); đơn Pending A1 và Cancelled B1 bị loại | AC-08 | R (đúng dữ liệu mẫu) / S (fixture) | P06; [RevenueSeedService](../src/OrderInventory.Application/Seeding/RevenueSeedService.cs); RM |

## 12. Lỗi, ProblemDetails và retry

| Quy tắc | ID gốc | TT | Nguồn |
|---|---|---|---|
| Mọi lỗi trả ProblemDetails qua global exception handler; không lộ stack trace hay secret | BR-04, R-T02, AC-09 | R | AG; BRF §3, §7 |
| Không trả entity ra ngoài; dùng DTO và validation phía server | BR-04 | R | AG |
| ProblemDetails gồm `type` (`urn:order-inventory:problem:<errorCode>`), `title`, `status`, `detail`, `instance` và extension `errorCode`, `traceId`; lỗi validation thêm `errors` theo field | R-T02 | S | SD §3.4; [ProblemResponses](../src/OrderInventory.Api/Errors/ProblemResponses.cs) |
| Mã HTTP: 400 validation, 401 thiếu/sai xác thực (kèm `WWW-Authenticate: Bearer`), 403 thiếu quyền, 404 không tìm thấy, 409 xung đột nghiệp vụ, 503 commit chưa rõ kết quả (kèm `orderId`), 500 lỗi không dự kiến | R-T02 | S | SD §3.4; [GlobalExceptionHandler](../src/OrderInventory.Api/Errors/GlobalExceptionHandler.cs), Program |
| Không tự động retry thao tác ghi. Lỗi tại commit của tạo/hoàn tất/hủy đơn → 503 `commit_outcome_unknown` + `orderId` + `traceId`; client phải GET đối soát trước khi gửi lại. Mất phản hồi mạng không chứng minh đã rollback | BR-17, TBD-12 | C / S (mã 503) | P04 4.2; P05; OrderService |
| Deadlock hoặc xung đột đồng thời được phân loại → 409 `write_conflict` | UC-ORD01 | S | SD §4.6; [PersistenceErrors](../src/OrderInventory.Infrastructure/Persistence/PersistenceErrors.cs) |
| Ngoài tạo đơn có `Idempotency-Key` (v2), POST không có bảo đảm idempotency; "mỗi thay đổi một movement" không ngăn request trùng ở tầng HTTP | TBD-12, D1 | C | P04 4.2; V2; SD [§7.7](system-design.md#77-cross-cutting-design-and-architecture-risks) |
| Không đưa mật khẩu, token, khóa ký hay connection string vào code, log, tài liệu; cấu hình qua biến môi trường/user-secrets, `.env.example` chỉ có placeholder | BR-14, R-T13 | R | BRF §8; AG |

**Danh mục `errorCode`** (S, đối chiếu source): `validation`, `idempotency_key_in_progress` (409), `idempotency_key_mismatch` (422), `too_many_attempts` (429), `unauthorized`, `forbidden`, `not_found`, `duplicate_username`, `last_active_admin`, `duplicate_sku`, `sku_immutable`, `category_not_empty`, `stock_remaining`, `insufficient_stock`, `stock_overflow`, `invalid_order_state`, `write_conflict`, `report_overflow`, `commit_outcome_unknown`, `internal_error`; lỗi status-code khác dùng `request_failed`. Owner: [AppException](../src/OrderInventory.Application/Common/AppException.cs) và các service đã dẫn.

## 13. Giới hạn và validation dùng chung

Giới hạn riêng của từng miền nằm ở mục tương ứng. Các quy ước dưới đây áp dụng cho mọi danh sách và input.

| Quy tắc | ID gốc | TT | Nguồn |
|---|---|---|---|
| Danh sách có phân trang, lọc, sắp xếp; bắt buộc nghiệm thu với sản phẩm và đơn hàng | BR-16, R-T03, AC-06 | R | BRF §3, §7 |
| `page` ≥ 1, mặc định 1; `pageSize` 1–100, mặc định 20. Trang vượt dữ liệu trả danh sách rỗng, giữ `totalCount` | BR-16 | S | P03R; P04 4.1/4.3; SD [§4.11](system-design.md#411-uc-prd01--uc-ord02--liệt-kê-lọc-và-sắp-xếp) |
| `sort` chỉ nhận allowlist; tiền tố `-` để đảo chiều; khi sort không theo ID thì dùng ID tăng dần làm khóa phụ để thứ tự ổn định. Không nhận biểu thức SQL hay tên field tùy ý | BR-16 | S | SD §4.11, §7.6 |
| Lọc khoảng thời gian theo nửa mở `[from,to)` UTC; `from` phải nhỏ hơn `to` | BR-16 | S | P03R; P04 4.3 |
| `search` được trim, rỗng → bỏ qua; tối đa 200 ký tự (64 với danh sách tài khoản). Tài khoản lọc thêm role/active | BR-16 | S | CatalogValidation, OrderQueryValidation, IdentityValidation |
| Tiền là VND nguyên (`decimal(18,0)`), số lượng là số nguyên `int`; phần lẻ bị từ chối, không làm tròn | TBD-08 | C (nguyên) / S (kiểu) | P03R; P04 4.2 |
| Chuỗi được trim; trường tùy chọn rỗng → null; giá trị enum (`status`, `type`, role) không phân biệt hoa thường | — | S | CustomerRules, CatalogValidation, OrderQueryValidation |
| ID trong input/filter phải là số nguyên dương | — | S | CatalogValidation, OrderPricingPolicy |
| Count/filter/sort/page thực hiện trong SQL, không tải toàn bảng vào memory. Offset paging ổn định với dữ liệu không đổi; không cam kết snapshot xuyên request | BR-16 | S | SD §4.11 |

## 14. Mở rộng v2: Redis, idempotency, rate limit, sự kiện

User mở scope v2 cho caching và Redis và chốt D1–D5 ngày 2026-12-03.

| Quy tắc | ID gốc | TT | Nguồn |
|---|---|---|---|
| Redis không phải nguồn sự thật: tồn kho, trạng thái đơn, khóa idempotency và sự kiện nằm ở SQL Server. Redis lỗi thì hệ thống vẫn đúng | V2 | C | V2 Nguyên tắc |
| `POST /orders` nhận header `Idempotency-Key` **tùy chọn** (1–64 ký tự chữ/số/`-`/`_`); không gửi thì như v1 | D1 | C / S (định dạng) | V2; [OrderIdempotency](../src/OrderInventory.Application/Orders/OrderIdempotency.cs) |
| Cùng người gửi + cùng khóa + cùng nội dung trong **24 giờ** → 201 với đúng đơn cũ (header `Idempotent-Replayed: true`), không tạo đơn hay trừ kho lần nữa. Nội dung khác → 422 `idempotency_key_mismatch`. Đang xử lý → 409 `idempotency_key_in_progress` | D1 | C | V2; [OrderService](../src/OrderInventory.Application/Orders/OrderService.cs) |
| "Cùng nội dung" so trên yêu cầu đã chuẩn hóa (khách + dòng đã gộp theo productId); khóa gắn với người gửi, người khác dùng cùng khóa là yêu cầu khác | D1 | S | OrderIdempotency |
| Bản ghi khóa ghi **cùng transaction** tạo đơn; quá 24 giờ bị dọn mỗi giờ và khóa dùng lại được | D1 | S | [IdempotencyKeyCleanup](../src/OrderInventory.Api/Hosting/IdempotencyKeyCleanup.cs) |
| Đăng nhập sai 5 lần / 15 phút theo username + địa chỉ, hoặc quá 30 lần / phút theo địa chỉ → 429 `too_many_attempts` + `Retry-After`, thông báo chung. Không khóa tài khoản; đăng nhập đúng xóa bộ đếm | D2 | C | V2; [LoginThrottle](../src/OrderInventory.Application/Identity/LoginThrottle.cs) |
| Bộ đếm rate limit lỗi (Redis không phản hồi) → cho đăng nhập (fail-open) | D2 | C | V2; LoginThrottle |
| Cache trạng thái tài khoản tối đa 30 giây; đổi role/active xóa cache trước và sau commit. Rủi ro đã chấp nhận: nếu lệnh xóa sau commit thất bại, token cũ còn dùng được tối đa 30 giây (nới BR-20 trong trường hợp hẹp này) | D4, BR-20 | C | V2; [AccountStateCache](../src/OrderInventory.Application/Identity/AccountStateCache.cs) |
| Chỉ cache dữ liệu bất biến hoặc ít đổi: danh sách danh mục (5 phút, xóa khi Admin sửa) và báo cáo của khoảng ngày **đã kết thúc** theo UTC+7 (24 giờ). Không cache sản phẩm (có tồn kho), tồn kho, đơn hàng, báo cáo chứa hôm nay | V2 | S | CatalogService, RevenueReadService |
| Quyền Admin của báo cáo được kiểm **trước** khi đọc cache | BR-13 | C | RevenueReadService |
| Sự kiện `OrderCreated`, `OrderCompleted`, `OrderCancelled` ghi vào bảng outbox cùng transaction với thay đổi; rollback thì không có sự kiện. Phát sang Redis Streams ít nhất một lần; consumer khử trùng theo id outbox | D3 | C (Redis Streams) / S (cơ chế) | V2; [OutboxPublisher](../src/OrderInventory.Api/Hosting/OutboxPublisher.cs) |

## 15. Chưa chốt

Các câu hỏi mở trong brief §10 đã được trả lời trong [register quyết định](system-design.md#16-decision-and-tbd-register). Những mục dưới đây **chưa** là quyết định; không triển khai hay báo đã đạt dựa trên chúng.

| Mục | Trạng thái | Nội dung hiện có | Nguồn |
|---|---|---|---|
| QA-12 — mục tiêu hiệu năng | Proposed | Ứng viên: 10 client đồng thời × 100 request; 1 000 sản phẩm, 10 000 đơn × 2 dòng; p95 list ≤ 500 ms, report ≤ 2 s. Đã **đo** ở v2 (xem README), nhưng mục tiêu vẫn chưa được duyệt làm SLA | SD [§8.2](system-design.md#82-measurable-quality-scenarios), TBD-14 |
| Tải, tần suất sử dụng, SLA (gồm SLA khởi động) | TBD | Chưa có số liệu hay cam kết | SD §3.4, §8.2 (QA-09), TBD-14 |
| Thời gian lưu log (retention) | TBD | Serilog chỉ ghi console | SD §1.3, §7.5, TBD-14 |
| Retention dữ liệu audit Customer, phân quyền database | Chưa là tính năng v1 | Không có policy | SD §7.7 |
| Idempotency cho các POST khác (nhập kho, hoàn tất/hủy đã idempotent theo trạng thái) | Chưa chọn | V2 chỉ áp dụng cho tạo đơn | V2 |
