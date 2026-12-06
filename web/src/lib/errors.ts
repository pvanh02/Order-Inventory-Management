import { ApiError } from './api'

const messages: Record<string, string> = {
  unauthorized: 'Sai tên đăng nhập hoặc mật khẩu, hoặc phiên đã hết hạn.',
  forbidden: 'Bạn không có quyền thực hiện thao tác này.',
  not_found: 'Không tìm thấy dữ liệu (có thể đã bị xóa).',
  duplicate_username: 'Tên đăng nhập đã được dùng.',
  last_active_admin: 'Không thể hạ quyền hoặc khóa Admin đang hoạt động cuối cùng.',
  duplicate_sku: 'SKU đã tồn tại (kể cả sản phẩm đã xóa).',
  sku_immutable: 'Không thể đổi SKU sau khi tạo sản phẩm.',
  category_not_empty: 'Danh mục còn sản phẩm đang hoạt động.',
  stock_remaining: 'Sản phẩm còn tồn kho, cần đưa tồn về 0 trước khi xóa.',
  insufficient_stock: 'Tồn kho không đủ.',
  stock_overflow: 'Tồn kho vượt giới hạn cho phép.',
  invalid_order_state: 'Trạng thái đơn không cho phép thao tác này.',
  write_conflict: 'Dữ liệu vừa bị thay đổi đồng thời. Tải lại và thử lại.',
  report_overflow: 'Tổng báo cáo vượt giới hạn hỗ trợ.',
  commit_outcome_unknown: 'Chưa rõ đơn đã được lưu hay chưa. Bấm "Thử lại" để gửi lại an toàn (không tạo đơn trùng), hoặc mở đơn để kiểm tra.',
  idempotency_key_in_progress: 'Yêu cầu tạo đơn này đang được xử lý. Đợi vài giây rồi thử lại.',
  idempotency_key_mismatch: 'Nội dung đơn đã thay đổi so với lần gửi trước. Đóng hộp thoại và tạo đơn mới.',
  too_many_attempts: 'Đăng nhập sai quá nhiều lần. Vui lòng thử lại sau.',
}

export interface ErrorView { message: string; fields: string[]; code?: string; orderId?: number }

export function describeError(error: unknown): ErrorView {
  if (!(error instanceof ApiError)) return { message: 'Đã có lỗi không mong muốn.', fields: [] }
  const { errorCode, detail, errors, orderId } = error.problem
  const fields = Object.entries(errors ?? {}).flatMap(([key, values]) => values.map((v) => `${key}: ${v}`))
  const message = (errorCode && errorCode !== 'validation' && messages[errorCode]) || (errorCode === 'validation' ? 'Dữ liệu chưa hợp lệ.' : detail) || 'Yêu cầu không thành công.'
  return { message, fields, code: errorCode, orderId }
}
