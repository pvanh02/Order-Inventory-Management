# Design system — Kho & Đơn hàng (web)

Nguồn sự thật cho giao diện web trong `web/`. Mọi màn hình mới phải dùng token, component và pattern ở đây; nếu thiếu, bổ sung vào tài liệu này trước rồi mới code. Hướng dẫn chạy và quyền theo trang nằm ở [frontend.md](frontend.md); nghiệp vụ nằm ở [business-rules.md](business-rules.md).

Trạng thái: **Implemented** = đã có trong source (`web/src`). **Proposed** = hướng cải tiến, chưa làm, chưa được duyệt.

## 1. Nguyên tắc

1. **Công cụ vận hành, không phải trang marketing.** Ưu tiên mật độ thông tin, đọc nhanh số liệu, thao tác ít bước. Trang trí chỉ ở màn đăng nhập.
2. **Server là thẩm quyền.** UI ẩn thao tác mà role không được làm, nhưng không tự tính giá, tồn hay quyền. Con số tạm tính phải ghi rõ là tạm tính.
3. **Hậu quả rõ trước khi xác nhận.** Mọi thao tác không đảo ngược (xóa, hoàn tất, hủy, khóa tài khoản) đi qua hộp xác nhận nói rõ chuyện gì xảy ra.
4. **Không im lặng khi lỗi.** Lỗi luôn hiện bằng tiếng Việt dễ hiểu, kèm chi tiết theo field khi có; không bao giờ tự gửi lại thao tác ghi.
5. **Một ngôn ngữ, một giọng.** Toàn bộ chữ trên UI bằng tiếng Việt, câu ngắn, động từ ở đầu nút.

## 2. Token

Định nghĩa duy nhất ở `web/src/index.css`, theo contract biến CSS của shadcn/ui và ánh xạ sang Tailwind qua `@theme inline`. Không dùng màu Tailwind cố định (`bg-teal-600`, `text-gray-500`…) trong component; chỉ dùng tên token (`bg-primary`, `text-muted-foreground`…).

### 2.1 Màu — Implemented

Không gian màu OKLCH. Primary teal (hue ~186) cho cảm giác "kho vận" trung tính, đủ tương phản trên nền sáng và tối.

| Token | Sáng | Tối | Dùng cho |
|---|---|---|---|
| `background` / `foreground` | `0.985 0.002 197` / `0.21 0.015 220` | `0.17 0.012 220` / `0.94 0.006 210` | Nền trang, chữ chính |
| `card` | `1 0 0` | `0.21 0.014 220` | Card, bảng, ô nhập |
| `primary` / `primary-foreground` | `0.51 0.09 186` / `0.985 0.01 186` | `0.72 0.11 182` / `0.2 0.03 190` | Nút chính, link, cột biểu đồ, trạng thái active |
| `secondary`, `muted` | `0.955 0.006 200` | `0.27` / `0.26 0.014 220` | Nền phụ, TabsList, badge trung tính |
| `muted-foreground` | `0.5 0.02 220` | `0.7 0.015 210` | Chữ phụ, header bảng, gợi ý |
| `accent` / `accent-foreground` | `0.94 0.02 186` / `0.3 0.06 186` | `0.3 0.04 190` / `0.92 0.03 182` | Hover của nút ghost/outline, mục chọn trong danh sách |
| `destructive` | `0.56 0.2 27` | `0.65 0.19 25` | Xóa, hủy, khóa, lỗi, tồn = 0, delta âm |
| `success` | `0.55 0.13 152` | `0.7 0.14 152` | Hoàn tất, đang hoạt động, delta dương |
| `warning` | `0.68 0.14 70` | `0.78 0.13 75` | Chờ xử lý, số lượng vượt tồn |
| `border`, `input`, `ring` | `0.91` / `0.88 0.01 210`, `0.6 0.09 186` | `0.3` / `0.34 0.014 220`, `0.65 0.1 182` | Viền, viền ô nhập, focus ring |
| `sidebar`, `sidebar-foreground`, `sidebar-muted`, `sidebar-accent` | nền tối `0.205 0.02 215` | `0.14 0.012 220` | Sidebar luôn tối ở cả hai theme; panel trái màn đăng nhập |

Quy tắc dùng màu ngữ nghĩa:

- Màu trạng thái luôn đi cùng chữ (badge "Hoàn tất", dấu `+`/`−`), không truyền nghĩa chỉ bằng màu.
- Nền nhạt của trạng thái dùng độ trong suốt của chính token (`bg-success/15`, `bg-destructive/12`), không tạo token mới.
- Thêm token mới chỉ khi có ý nghĩa mới; phải khai báo cả sáng, tối và dòng `--color-*` trong `@theme inline`.

### 2.2 Typography — Implemented

| Vai trò | Class | Dùng ở |
|---|---|---|
| Tiêu đề trang | `text-2xl font-semibold tracking-tight` | `PageHeader`, chi tiết đơn |
| Số liệu KPI | `text-2xl` + `tabular` | Thẻ tổng báo cáo |
| Tiêu đề dialog | `text-lg font-semibold` | `DialogTitle` |
| Tiêu đề card | `text-sm font-semibold` | `CardTitle` |
| Thân, ô nhập, bảng | `text-sm` | Mặc định |
| Header bảng | `text-xs font-medium uppercase tracking-wide text-muted-foreground` | `TableHead` |
| Chú thích, gợi ý | `text-xs text-muted-foreground` | `Field hint`, metadata |
| Mã (SKU) | `font-mono text-xs` | Mọi nơi hiển thị SKU |

- Font: `Inter Variable` tự host qua `@fontsource-variable/inter` (có subset tiếng Việt, chỉ tải subset cần theo `unicode-range`), dự phòng `Segoe UI, system-ui`.
- Mọi con số so sánh theo cột (tiền, số lượng, ngày, ID) dùng class `tabular` và căn phải trong bảng.
- Thang chữ chỉ gồm `xs, sm, lg, 2xl, 3xl`; `3xl` chỉ dành cho câu khẩu hiệu ở màn đăng nhập.

### 2.3 Khoảng cách, bo góc, đổ bóng — Implemented

- Thang khoảng cách mặc định của Tailwind (bội số 4px). Nhịp chuẩn: `gap-1.5` trong field, `gap-4` giữa các field, `gap-6` giữa các khối, `p-4` thanh lọc, `p-5` nội dung card, `p-6` dialog.
- Bo góc từ `--radius: 0.5rem`: `rounded-md` cho nút/ô nhập/badge, `rounded-lg` cho khối nhỏ, `rounded-xl` cho card và dialog.
- Đổ bóng tối thiểu: `shadow-xs` cho card/nút/ô nhập, `shadow-lg` chỉ cho dialog, `shadow-md` cho tooltip biểu đồ. Phân cấp chủ yếu bằng viền và nền, không bằng bóng.

## 3. Bố cục — Implemented

```
┌──────────┬──────────────────────────────────────────┐
│ Sidebar  │ Header 56px: [menu mobile] … [theme] [đăng xuất] │
│ 240px    ├──────────────────────────────────────────┤
│ tối      │ Main: max-w-7xl, px-4 sm:px-6, py-6 lg:py-8 │
│ sticky   │   PageHeader (tiêu đề + mô tả + nút chính)  │
│          │   Card: thanh lọc / bảng / phân trang      │
└──────────┴──────────────────────────────────────────┘
```

- Owner: `web/src/components/app-shell.tsx`.
- `≥ lg` (1024px): sidebar cố định bên trái. `< lg`: sidebar là drawer trượt từ trái, mở bằng nút menu, có lớp phủ đóng được.
- Sidebar hiển thị tên người dùng, vai trò, ID; menu lọc theo role (Báo cáo, Tài khoản chỉ Admin).
- Thứ tự menu theo tần suất dùng: Tổng quan → Đơn hàng → Sản phẩm → Danh mục → Tồn kho → Khách hàng → Báo cáo → Tài khoản. Trang mặc định sau đăng nhập là Tổng quan (`/`).
- Mỗi trang được tải theo nhu cầu (`React.lazy`); trong lúc tải, vùng nội dung hiện skeleton tiêu đề.
- Trang chi tiết dùng lưới hai cột `lg:grid-cols-[1fr_20rem]`: nội dung chính trái, thông tin phụ phải. Báo cáo dùng `xl:grid-cols-[1fr_26rem]`.

## 4. Component

### 4.1 Primitive (`web/src/components/ui`) — Implemented

Viết theo mô hình copy-paste của shadcn/ui, dựa trên Radix UI và `class-variance-authority`. Mỗi phần tử có `data-slot` để style/test.

| Component | Variant / ghi chú |
|---|---|
| `Button` | variant `default` (một hành động chính mỗi vùng), `outline` (hành động phụ, thao tác trên dòng), `ghost` (nút icon trong bảng, header), `destructive` (chỉ trong dialog xác nhận), `secondary`, `link`. size `default` 36px, `sm` 32px, `lg` 40px, `icon` 36px, `icon-sm` 32px. Hỗ trợ `asChild` để bọc `Link` |
| `Input`, `Textarea`, `NativeSelect` | Chung `fieldClass`. Dùng select gốc của trình duyệt cho danh sách ngắn để giữ hành vi bàn phím/đọc màn hình. `aria-invalid` tô viền đỏ |
| `Label` | Radix Label |
| `Card` + `CardHeader/Title/Description/Content` | Vỏ của mọi bảng và khối thông tin |
| `Badge` | `default`, `secondary`, `success`, `warning`, `destructive`, `outline` |
| `Table` + phần con | Tự cuộn ngang trong container; dòng hover `bg-muted/50` |
| `Dialog` + phần con | Radix Dialog; nút đóng có nhãn "Đóng"; tối đa `90vh`, cuộn bên trong. Escape khi đang gõ trong combobox chỉ xóa ô tìm, không đóng dialog |
| `Tabs` | Radix Tabs; nội dung tab không active bị unmount (state lọc reset khi đổi tab) |
| `Skeleton` | Khối `bg-muted` nhấp nháy, tắt hiệu ứng khi `prefers-reduced-motion`; `aria-hidden` |

### 4.2 Component dùng chung (`web/src/components`) — Implemented

| Component | Hợp đồng |
|---|---|
| `PageHeader` | Tiêu đề + một câu mô tả quy tắc nghiệp vụ quan trọng nhất của trang + nút chính ở phải |
| `Field` | Label + control + gợi ý; `htmlFor` bắt buộc trùng `id` của control |
| `ErrorAlert` | Hiện lỗi API: câu tiếng Việt theo `errorCode`, danh sách lỗi theo field, mã đơn cần đối soát nếu có. `role="alert"` |
| `StateRow` | Khi đang tải: 5 dòng skeleton theo số cột + thông báo "Đang tải…" cho trình đọc màn hình. Khi rỗng: một dòng thông báo |
| `Pagination` | "N bản ghi" bên trái, "Trang x/y" + nút trước/sau bên phải |
| `StatusBadge` | Pending → `warning` "Chờ xử lý"; Completed → `success` "Hoàn tất"; Cancelled → `secondary` "Đã hủy" |
| `ConfirmDialog` | Tiêu đề dạng câu hỏi, mô tả hậu quả, slot nội dung tùy chọn (ví dụ ô lý do), lỗi hiển thị ngay trong dialog, khóa đóng khi đang gửi |
| `CategorySelect` | Select danh mục dùng chung cho form và bộ lọc |
| `Combobox` (`components/combobox.tsx`) | Mẫu WAI-ARIA combobox + listbox trên một API danh sách có tìm kiếm: `role=combobox`, `aria-expanded`, `aria-controls`, `aria-activedescendant`; ↑/↓ chọn, Enter lấy, Escape xóa; số kết quả đọc qua `role=status`. Dùng cho chọn khách và sản phẩm khi tạo đơn |

## 5. Pattern

### 5.1 Trang danh sách — Implemented

`PageHeader` → `Card` gồm: thanh lọc (`border-b p-4`, ô tìm có icon kính lúp chiếm phần rộng nhất, sau đó các select lọc/sắp xếp) → `ErrorAlert` nếu lỗi → `Table` → `Pagination`.

- Bộ lọc, sắp xếp và số trang nằm trong query string (`useUrlFilters`): chia sẻ link được, Back/tải lại giữ nguyên. Giá trị mặc định không ghi lên URL. Tab Tồn kho cũng nằm trong URL (`?tab=movements`); mở dialog tạo đơn bằng `/orders?new=1`.
- Tìm kiếm debounce 300ms; đổi bất kỳ bộ lọc nào đều về trang 1.
- Trong lúc tải trang mới vẫn giữ dữ liệu trang cũ (không nhấp nháy rỗng).
- Cột thao tác căn phải; nút icon `ghost` luôn có `aria-label` gồm tên bản ghi ("Sửa Demo coffee").
- Thứ tự cột: định danh (mã/SKU) → tên → thuộc tính → số liệu (căn phải) → trạng thái → thao tác.
- Danh sách đơn hiện **tên khách** bằng cách tra `/customers/{id}` cho các ID trên trang (cache 60 giây); khách đã xóa mềm hiện "Khách #ID". Người tạo vẫn hiện `#ID` vì Staff không được đọc danh sách tài khoản.

### 5.2 Form trong dialog — Implemented

- Dialog chứa `<form id>`; nút Lưu ở `DialogFooter` dùng `form="…"` để Enter vẫn gửi được.
- Nút chính bị vô hiệu khi dữ liệu chắc chắn sai (thiếu trường bắt buộc, sai định dạng đã biết); kiểm tra còn lại để server quyết định và hiện qua `ErrorAlert`.
- Gợi ý giới hạn đặt dưới ô (`hint`), lặp đúng giới hạn của API ("12–128 ký tự", "Số nguyên dương").
- Trường không được sửa (SKU khi sửa sản phẩm) hiện ở trạng thái disabled kèm lý do.
- Thành công: đóng dialog + toast `success` ngắn ("Đã lưu sản phẩm").

### 5.3 Xác nhận thao tác nguy hiểm — Implemented

Dùng `ConfirmDialog`. Mô tả phải trả lời: cái gì bị ảnh hưởng (in đậm tên/mã), có đảo ngược được không, dữ liệu nào vẫn được giữ. Nút xác nhận `destructive` cho xóa/hủy/khóa, `default` cho hoàn tất/đổi vai trò.

### 5.4 Trạng thái và phản hồi — Implemented

| Tình huống | Cách hiển thị |
|---|---|
| Đang tải danh sách | `StateRow` skeleton (bảng) hoặc skeleton dạng thẻ (mobile) |
| Rỗng | `StateRow` "Không có dữ liệu." hoặc câu riêng theo ngữ cảnh |
| Lỗi đọc | `ErrorAlert` trên bảng, giữ bộ lọc |
| Lỗi ghi | `ErrorAlert` trong dialog, dialog giữ nguyên dữ liệu đã nhập |
| Thành công ghi | Toast góc trên phải (sonner, `richColors`) |
| Mất phiên (401) | Tự đăng xuất về màn đăng nhập |
| Kết quả ghi chưa rõ (503) | `ErrorAlert` + link mở đơn để đối soát; nút chính đổi thành "Thử lại" (gửi lại cùng `Idempotency-Key`, không tạo trùng) |

### 5.5 Số liệu và dữ liệu lịch sử — Implemented

- Tiền: `Intl.NumberFormat('vi-VN', currency VND)`, không phần lẻ. Số lượng: phân cách hàng nghìn kiểu Việt Nam. Thời gian: `dd/mm/yyyy hh:mm` theo giờ máy.
- Delta kho: `+` màu `success`, `−` màu `destructive`. Tồn bằng 0: badge "Hết" hoặc chữ đỏ.
- Dữ liệu đã bị xóa mềm vẫn hiện trong lịch sử kèm badge `secondary` "Đã xóa"; người thực hiện hiện dạng `#ID`.
- Đơn hàng hiển thị snapshot ("Tên lúc bán"), không tra giá sản phẩm hiện tại.

### 5.6 Biểu đồ — Implemented

Một chuỗi, cột dọc màu `primary`, không trục Y; giá trị chính xác nằm trong tooltip khi hover và trong bảng số liệu đi kèm bên dưới (biểu đồ có `role="img"` + `aria-label` trỏ tới bảng). Nhãn trục X thưa dần khi nhiều kỳ (tối đa ~16 nhãn).

## 6. Trợ năng — Implemented

- Focus nhìn thấy được trên mọi control: `focus-visible:ring-[3px] ring-ring/50`.
- Dialog/Tabs dùng Radix nên có focus trap, Esc để đóng, điều hướng phím mũi tên.
- Mọi ô nhập có `Label` gắn `htmlFor`; ô không có label hiển thị (tìm kiếm, select lọc) có `aria-label`.
- Nút chỉ có icon luôn có `aria-label`; điều hướng chính là `<nav aria-label>`.
- Ngôn ngữ trang `lang="vi"`.
- Màu không phải kênh duy nhất truyền trạng thái (xem 2.1).

## 7. Responsive và theme — Implemented

- Mobile-first; breakpoint dùng: `sm` (form hai cột, padding), `lg` (sidebar, lưới chi tiết), `xl` (lưới báo cáo).
- Ở `< sm` (640px), Đơn hàng và Tồn kho hiển thị dạng thẻ (`ul` có `aria-label`), bảng ẩn; vùng chạm của thẻ đơn tối thiểu 64px. Các trang khác cuộn ngang bảng trong card; thanh lọc `flex-wrap`. Trang không được cuộn ngang ở 390px (có E2E kiểm).
- Sáng/tối theo lớp `.dark` trên `<html>`. Lần đầu theo `prefers-color-scheme`; lựa chọn người dùng lưu `localStorage['theme']`. Script trong `index.html` áp theme trước khi render để không nháy màu.

## 8. Giọng văn

- Nút: động từ + đối tượng ngắn ("Thêm sản phẩm", "Hủy đơn", "Tạo tài khoản"). Nút đóng dialog: "Hủy bỏ" (khác "Hủy đơn").
- Tiêu đề xác nhận dạng câu hỏi ("Xóa khách hàng?").
- Thuật ngữ thống nhất: Đơn hàng, Chờ xử lý / Hoàn tất / Đã hủy, Nhập kho, Điều chỉnh, Bán hàng, Hoàn do hủy đơn, Tồn, Khách hàng, Tài khoản, Admin / Staff.
- Thông báo lỗi nói điều người dùng làm được tiếp theo khi có thể ("Tải lại và thử lại", "Hãy mở lại đơn để đối soát").

## 9. Trang Tổng quan — Implemented

`/` là trang đầu sau đăng nhập (`pages/overview.tsx`): bốn thẻ số liệu bấm được, dẫn tới danh sách đã lọc sẵn — đơn chờ xử lý (`/orders?status=Pending`), đơn tôi tạo đang chờ (`&mine=1`), sản phẩm hết hàng (`/inventory?inStock=false`), và chỉ với Admin là doanh thu hôm nay (ngày theo lịch trình duyệt, đọc từ báo cáo ngày). Bên dưới là 5 đơn chờ mới nhất và 5 sản phẩm hết hàng. Nút chính "Tạo đơn" mở thẳng dialog tạo đơn.

## 10. Kiểm thử giao diện — Implemented

- **E2E** (`web/e2e`, `npm --prefix web run test:e2e`): Playwright chạy trên dev server với API giả lập trong trình duyệt (`e2e/mock-api.ts`, cùng DTO và quy tắc quyền/tồn/vòng đời mà UI dựa vào). Phủ: lỗi đăng nhập, menu theo role và chặn route Admin, đăng xuất, tạo đơn bằng bàn phím qua combobox rồi hủy và hoàn kho, Escape trong combobox, 503 `commit_outcome_unknown`, Staff không thao tác đơn người khác, bộ lọc trong URL, thẻ trên mobile không cuộn ngang, font Inter và ghi nhớ theme.
- **Smoke** (`web/smoke`, `npm --prefix web run test:smoke`): chạy trên API Docker thật. Kiểm mọi trang tải được, báo cáo khớp oracle `revenue-demo` (220 VND, top REPORT-A rồi REPORT-B), Staff tạo một đơn `DEMO-ORDER-ITEM` rồi hủy và tồn kho trở về như cũ. Thông tin đăng nhập lấy từ `.env` riêng (hoặc `SMOKE_*`), không ghi log; trace/screenshot tắt cho bộ này. Nếu một kiểm tra fail giữa chừng, bước `finally` vẫn hủy đơn đã tạo.

## 11. Khoảng trống còn lại — Proposed

| # | Vấn đề | Hướng xử lý |
|---|---|---|
| R1 | Người tạo/hoàn tất/hủy đơn và người thực hiện biến động kho chỉ hiện `#ID` | Cần API trả tên người dùng (Staff không đọc được `/users`); thuộc thay đổi backend, chưa làm |
| R2 | Tra tên khách cho danh sách đơn tốn tối đa 20 request mỗi trang (có cache) | Nếu API bổ sung `customerName` vào `OrderSummaryDto` thì bỏ tra cứu phía client |
| R3 | Chưa kiểm tra tương phản màu tự động | Thêm axe-core vào bộ E2E |
| R4 | Một lần chạy E2E song song với smoke có test fail không tái hiện được | Giới hạn `workers: 4`; theo dõi thêm, nếu lặp lại thì tách hai bộ chạy tuần tự |
