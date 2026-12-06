# Web frontend (v2)

Giao diện web cho Order & Inventory API, nằm trong `web/`. Đây là phần mở rộng sau v1: brief v1 (local-only) để frontend ngoài phạm vi, user mở thêm scope này ngày 2026-12-03. Backend không thay đổi; mọi quyền và nghiệp vụ vẫn do API quyết định theo [business-rules](business-rules.md). UI chỉ ẩn thao tác mà role hiện tại không được làm.

## Stack

Vite + React + TypeScript, Tailwind CSS v4, component theo mô hình shadcn/ui (Radix UI + class-variance-authority, nằm trong `web/src/components/ui`), React Router, TanStack Query, sonner, lucide-react. Phiên bản pin trong `web/package-lock.json`. Token, component và pattern giao diện: [design.md](design.md).

shadcn CLI không được dùng vì registry npm hiện tại thiếu một phụ thuộc của nó; các component được viết tay theo đúng token contract của shadcn (`web/src/index.css`).

## Chạy

Cần API đang chạy (xem [README — Cấu hình và chạy local](../README.md#cấu-hình-và-chạy-local)).

Dev server, proxy `/api` sang `http://localhost:8080` (đổi bằng biến `API_URL`):

```powershell
npm --prefix web install
npm --prefix web run dev
```

Mở `http://localhost:5173`. Kiểm tra trước khi commit:

```powershell
npm --prefix web run lint
npm --prefix web run build
```

Kiểm thử giao diện (cần Chromium của Playwright: `npx --prefix web playwright install chromium`):

```powershell
npm --prefix web run test:e2e
npm --prefix web run test:smoke
```

`test:e2e` dùng API giả lập, không cần Docker. `test:smoke` cần API Docker đang chạy và tài khoản Admin/Staff từ `.env` (hoặc biến `SMOKE_ADMIN_USER`, `SMOKE_ADMIN_PASSWORD`, `SMOKE_STAFF_USER`, `SMOKE_STAFF_PASSWORD`); nó tạo rồi hủy một đơn `DEMO-ORDER-ITEM`, để lại một đơn Cancelled và hai dòng lịch sử kho. Chi tiết phạm vi xem [design.md](design.md#10-kiểm-thử-giao-diện--implemented).

Container nginx, cùng origin với API qua proxy `/api/` → service `api`:

```powershell
docker compose -f compose.yaml -f compose.web.yaml up --build -d --wait
```

Mở `http://localhost:5080` (đổi bằng `WEB_PORT`). `compose.web.yaml` là overlay, không sửa `compose.yaml`.

## Màn hình và quyền

| Trang | Admin | Staff |
|---|---|---|
| Tổng quan: đơn chờ, hết hàng | Có | Có |
| Tổng quan: doanh thu hôm nay | Có | Ẩn |
| Đơn hàng: danh sách/lọc, tạo đơn, chi tiết | Có | Có |
| Hoàn tất / hủy đơn (Pending) | Mọi đơn | Chỉ đơn mình tạo |
| Sản phẩm, danh mục: xem | Có | Có |
| Sản phẩm, danh mục: thêm/sửa/xóa | Có | Ẩn |
| Tồn kho: xem, nhập kho, lịch sử | Có | Có |
| Tồn kho: điều chỉnh | Có | Ẩn |
| Khách hàng: xem/thêm/sửa | Có | Có |
| Khách hàng: xóa, lịch sử thay đổi | Có | Ẩn |
| Báo cáo doanh thu, tài khoản | Có | Ẩn khỏi menu, route chuyển về Đơn hàng |

## Quy ước

- Không bật CORS cho API; luôn gọi `/api/v1/...` cùng origin.
- Access token giữ trong bộ nhớ và `sessionStorage` của tab; tự đăng xuất khi hết hạn 30 phút hoặc khi API trả 401. Không có refresh token.
- Lỗi hiển thị từ ProblemDetails: thông báo theo `errorCode` (`web/src/lib/errors.ts`) và `errors` theo field.
- Thao tác ghi không bao giờ tự retry. Dialog tạo đơn sinh một `Idempotency-Key` (UUID) và dùng lại khi gửi lại: nếu tạo đơn trả 503 `commit_outcome_unknown`, UI chỉ ra mã đơn và nút đổi thành "Thử lại" — gửi lại an toàn, không tạo đơn trùng. Đăng nhập bị 429 hiện thông báo thử lại sau.
- Tiền hiển thị VND nguyên; báo cáo nhập `fromDate` (gồm) / `toDate` (không gồm) theo ngày Việt Nam.
- Giao diện tiếng Việt, có chế độ sáng/tối (lưu ở `localStorage`).
