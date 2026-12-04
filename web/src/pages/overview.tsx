import { ArrowRight, Boxes, ClipboardList, TrendingUp, UserRound } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { Link } from 'react-router'
import { ErrorAlert, PageHeader, StatusBadge } from '@/components/common'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Skeleton } from '@/components/ui/skeleton'
import { useAuth } from '@/lib/auth'
import { formatDateTime, formatMoney, formatNumber, isoDate } from '@/lib/format'
import { useCustomerNames, useGet, usePaged } from '@/lib/hooks'
import type { Balance, OrderSummary, RevenueReport } from '@/lib/types'

function Stat({ label, value, icon, to, loading }: { label: string; value: ReactNode; icon: ReactNode; to?: string; loading?: boolean }) {
  const body = (
    <Card className="h-full transition-colors hover:border-primary/40">
      <CardHeader className="flex-row items-start justify-between pb-5">
        <div className="space-y-2">
          <CardDescription>{label}</CardDescription>
          {loading ? <Skeleton className="h-8 w-20" /> : <p className="tabular text-2xl font-semibold">{value}</p>}
        </div>
        <span className="rounded-lg bg-primary/10 p-2 text-primary [&_svg]:size-5" aria-hidden="true">{icon}</span>
      </CardHeader>
    </Card>
  )
  return to ? <Link to={to} className="rounded-xl focus-visible:ring-[3px] focus-visible:ring-ring/50 focus-visible:outline-none">{body}</Link> : body
}

export function OverviewPage() {
  const { user, isAdmin } = useAuth()
  // Fixed for the page's lifetime: "today" in the browser's calendar, toDate exclusive.
  const [range] = useState(() => {
    const today = new Date()
    return { fromDate: isoDate(today), toDate: isoDate(new Date(today.getFullYear(), today.getMonth(), today.getDate() + 1)) }
  })
  const pending = usePaged<OrderSummary>('orders', '/orders', { page: 1, pageSize: 5, status: 'Pending', sort: '-createdAt' })
  const mine = usePaged<OrderSummary>('orders', '/orders', { page: 1, pageSize: 1, status: 'Pending', createdBy: user?.id })
  const outOfStock = usePaged<Balance>('inventory', '/inventory', { page: 1, pageSize: 5, inStock: false, sort: 'sku' })
  const revenue = useGet<RevenueReport>('reports', '/reports/revenue/daily', range, isAdmin)
  const names = useCustomerNames(pending.data?.items.map((o) => o.customerId) ?? [])

  return (
    <>
      <PageHeader title="Tổng quan" description={`Xin chào ${user?.userName}. Việc cần xử lý hôm nay.`} actions={<Button asChild><Link to="/orders?new=1">Tạo đơn</Link></Button>} />
      <ErrorAlert error={pending.error ?? outOfStock.error ?? revenue.error} />
      <div className="mb-6 grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        <Stat label="Đơn chờ xử lý" value={formatNumber(pending.data?.totalCount ?? 0)} icon={<ClipboardList />} to="/orders?status=Pending" loading={pending.isLoading} />
        <Stat label="Đơn tôi tạo đang chờ" value={formatNumber(mine.data?.totalCount ?? 0)} icon={<UserRound />} to="/orders?status=Pending&mine=1" loading={mine.isLoading} />
        <Stat label="Sản phẩm hết hàng" value={formatNumber(outOfStock.data?.totalCount ?? 0)} icon={<Boxes />} to="/inventory?inStock=false" loading={outOfStock.isLoading} />
        {isAdmin && <Stat label="Doanh thu hôm nay" value={formatMoney(revenue.data?.totalRevenue ?? 0)} icon={<TrendingUp />} to="/reports" loading={revenue.isLoading} />}
      </div>
      <div className="grid gap-6 lg:grid-cols-2">
        <Card>
          <CardHeader className="flex-row items-center justify-between">
            <CardTitle>Đơn chờ xử lý mới nhất</CardTitle>
            <Button variant="ghost" size="sm" asChild><Link to="/orders?status=Pending">Xem tất cả<ArrowRight /></Link></Button>
          </CardHeader>
          <CardContent className="px-0 pb-2">
            <ul className="divide-y">
              {pending.isLoading && Array.from({ length: 3 }, (_, i) => <li key={i} className="px-5 py-3"><Skeleton className="h-4 w-48" /></li>)}
              {pending.data?.items.length === 0 && <li className="px-5 py-6 text-center text-sm text-muted-foreground">Không có đơn nào đang chờ.</li>}
              {pending.data?.items.map((o) => (
                <li key={o.id}>
                  <Link to={`/orders/${o.id}`} className="flex items-center gap-3 px-5 py-3 text-sm hover:bg-muted/50 focus-visible:bg-muted/50 focus-visible:outline-none">
                    <span className="font-medium">#{o.id}</span>
                    <span className="min-w-0 flex-1 truncate text-muted-foreground">{names.get(o.customerId) ?? `Khách #${o.customerId}`} · {formatDateTime(o.createdAt)}</span>
                    <span className="tabular font-medium">{formatMoney(o.total)}</span>
                    <StatusBadge status={o.status} />
                  </Link>
                </li>
              ))}
            </ul>
          </CardContent>
        </Card>
        <Card>
          <CardHeader className="flex-row items-center justify-between">
            <CardTitle>Hết hàng</CardTitle>
            <Button variant="ghost" size="sm" asChild><Link to="/inventory?inStock=false">Nhập kho<ArrowRight /></Link></Button>
          </CardHeader>
          <CardContent className="px-0 pb-2">
            <ul className="divide-y">
              {outOfStock.isLoading && Array.from({ length: 3 }, (_, i) => <li key={i} className="px-5 py-3"><Skeleton className="h-4 w-48" /></li>)}
              {outOfStock.data?.items.length === 0 && <li className="px-5 py-6 text-center text-sm text-muted-foreground">Mọi sản phẩm đều còn hàng.</li>}
              {outOfStock.data?.items.map((b) => (
                <li key={b.productId} className="flex items-center gap-3 px-5 py-3 text-sm">
                  <span className="font-mono text-xs">{b.sku}</span>
                  <span className="min-w-0 flex-1 truncate text-muted-foreground">{b.name}</span>
                  <span className="tabular font-medium text-destructive">0</span>
                </li>
              ))}
            </ul>
          </CardContent>
        </Card>
      </div>
    </>
  )
}
