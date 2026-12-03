// Mirrors the Application DTO contracts (camelCase JSON from ASP.NET Core).
export type Role = 'Admin' | 'Staff'
export type OrderStatus = 'Pending' | 'Completed' | 'Cancelled'
export type MovementType = 'Receipt' | 'Adjustment' | 'Sale' | 'CancellationReturn'

export interface Paged<T> { items: T[]; page: number; pageSize: number; totalCount: number }
export interface User { id: number; userName: string; role: Role; isActive: boolean; createdAt: string }
export interface LoginResult { accessToken: string; expiresAt: string; user: User; tokenType: string }
export interface Category { id: number; name: string; description: string | null; createdAt: string }
export interface Product { id: number; categoryId: number; sku: string; name: string; description: string | null; unitPrice: number; onHand: number; createdAt: string }
export interface Balance { productId: number; categoryId: number; sku: string; name: string; onHand: number }
export interface Movement { id: number; productId: number; sku: string; productName: string; productIsDeleted: boolean; delta: number; balanceAfter: number; type: MovementType; actorId: number; reason: string | null; occurredAt: string }
export interface Customer { id: number; name: string; phone: string | null; email: string | null; address: string | null; createdAt: string }
export interface CustomerAudit { id: number; customerId: number; actorId: number; action: string; changedFields: string[]; occurredAt: string }
export interface OrderLine { id: number; productId: number; quantity: number; skuSnapshot: string; nameSnapshot: string; unitPriceSnapshot: number; lineTotal: number }
export interface Order {
  id: number; customerId: number; createdBy: number; createdAt: string; status: OrderStatus; total: number
  completedAt: string | null; cancelledAt: string | null; lines: OrderLine[]
  completedBy: number | null; cancelledBy: number | null; cancellationReason: string | null
}
export interface OrderSummary { id: number; customerId: number; createdBy: number; createdAt: string; status: OrderStatus; total: number; lineCount: number }
export interface RevenueBucket { period: string; orderCount: number; revenue: number }
export interface RevenueReport { fromDate: string; toDate: string; granularity: string; timeZone: string; currency: string; recognition: string; totalRevenue: number; orderCount: number; items: RevenueBucket[] }
export interface TopProduct { productId: number; sku: string; name: string; quantity: number; revenue: number }
export interface TopProductsReport { fromDate: string; toDate: string; topN: number; timeZone: string; currency: string; metric: string; items: TopProduct[] }
