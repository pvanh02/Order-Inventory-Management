import { ChevronRight, Minus, Plus, Search, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { toast } from 'sonner'
import { Combobox } from '@/components/combobox'
import { ErrorAlert, PageHeader, Pagination, StateRow, StatusBadge } from '@/components/common'
import { Skeleton } from '@/components/ui/skeleton'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input, NativeSelect } from '@/components/ui/input'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { api } from '@/lib/api'
import { useAuth } from '@/lib/auth'
import { describeError } from '@/lib/errors'
import { formatDateTime, formatMoney, formatNumber } from '@/lib/format'
import { useAction, useCustomerNames, useDebounced, usePaged, useUrlFilters } from '@/lib/hooks'
import type { Customer, Order, OrderSummary, Product } from '@/lib/types'
import { cn } from '@/lib/utils'

interface Line { product: Product; quantity: number }

function CreateOrderDialog({ onClose }: { onClose: () => void }) {
  const navigate = useNavigate()
  const [customer, setCustomer] = useState<Customer | null>(null)
  const [lines, setLines] = useState<Line[]>([])
  // One key per dialog: resending after a lost response returns the same order instead of a duplicate.
  const [idempotencyKey] = useState(() => crypto.randomUUID())
  const create = useAction(
    () => api<Order>('/orders', { method: 'POST', headers: { 'Idempotency-Key': idempotencyKey }, body: { customerId: customer!.id, lines: lines.map((l) => ({ productId: l.product.id, quantity: l.quantity })) } }),
    ['orders', 'products', 'inventory', 'movements'],
  )
  const setQuantity = (productId: number, quantity: number) => setLines((all) => all.map((l) => (l.product.id === productId ? { ...l, quantity: Math.max(1, quantity) } : l)))
  const estimate = lines.reduce((sum, l) => sum + l.product.unitPrice * l.quantity, 0)
  const unknownOrder = describeError(create.error).code === 'commit_outcome_unknown' ? describeError(create.error).orderId : undefined

  return (
    <Dialog open onOpenChange={(open) => !open && !create.isPending && onClose()}>
      <DialogContent className="max-w-2xl">
        <DialogHeader>
          <DialogTitle>Tạo đơn hàng</DialogTitle>
          <DialogDescription>Giá được lấy từ hệ thống khi lưu đơn; tồn kho bị trừ ngay khi tạo.</DialogDescription>
        </DialogHeader>
        {customer ? (
          <div className="flex items-center justify-between rounded-lg border bg-muted/40 px-3 py-2 text-sm">
            <div><p className="font-medium">{customer.name}</p><p className="text-muted-foreground">{[customer.phone, customer.email].filter(Boolean).join(' · ') || `Khách #${customer.id}`}</p></div>
            <Button variant="ghost" size="sm" onClick={() => setCustomer(null)}>Đổi</Button>
          </div>
        ) : (
          <Combobox<Customer> id="o-customer" label="Khách hàng" placeholder="Tìm tên, điện thoại, email…" resource="customers" path="/customers" onPick={setCustomer}
            render={(c) => <><span className="font-medium">{c.name}</span><span className="text-muted-foreground">{c.phone ?? c.email ?? ''}</span></>} />
        )}
        <Combobox<Product> id="o-product" label="Thêm sản phẩm" placeholder="Tìm tên hoặc SKU…" resource="products" path="/products" exclude={lines.map((l) => l.product.id)}
          onPick={(p) => setLines((all) => [...all, { product: p, quantity: 1 }])}
          render={(p) => <><span><span className="font-mono text-xs">{p.sku}</span> {p.name}</span><span className={cn('tabular', p.onHand === 0 ? 'text-destructive' : 'text-muted-foreground')}>{formatMoney(p.unitPrice)} · tồn {formatNumber(p.onHand)}</span></>} />
        {lines.length > 0 && (
          <div className="rounded-lg border">
            <Table>
              <TableHeader><TableRow><TableHead>Sản phẩm</TableHead><TableHead className="text-center">Số lượng</TableHead><TableHead className="text-right">Tạm tính</TableHead><TableHead /></TableRow></TableHeader>
              <TableBody>
                {lines.map((l) => (
                  <TableRow key={l.product.id}>
                    <TableCell><p className="font-medium">{l.product.name}</p><p className="font-mono text-xs text-muted-foreground">{l.product.sku} · tồn {formatNumber(l.product.onHand)}</p></TableCell>
                    <TableCell>
                      <div className="flex items-center justify-center gap-1">
                        <Button variant="outline" size="icon-sm" aria-label="Giảm" onClick={() => setQuantity(l.product.id, l.quantity - 1)}><Minus /></Button>
                        <Input aria-label={`Số lượng ${l.product.sku}`} inputMode="numeric" className={cn('h-8 w-16 text-center', l.quantity > l.product.onHand && 'border-warning')} value={l.quantity} onChange={(e) => setQuantity(l.product.id, Number(e.target.value.replace(/\D/g, '')) || 1)} />
                        <Button variant="outline" size="icon-sm" aria-label="Tăng" onClick={() => setQuantity(l.product.id, l.quantity + 1)}><Plus /></Button>
                      </div>
                    </TableCell>
                    <TableCell className="tabular text-right">{formatMoney(l.product.unitPrice * l.quantity)}</TableCell>
                    <TableCell className="text-right"><Button variant="ghost" size="icon-sm" aria-label={`Bỏ ${l.product.sku}`} onClick={() => setLines((all) => all.filter((x) => x.product.id !== l.product.id))}><Trash2 /></Button></TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
            <div className="flex justify-between border-t px-3 py-2.5 text-sm"><span className="text-muted-foreground">Tạm tính (giá hiện tại)</span><span className="tabular font-semibold">{formatMoney(estimate)}</span></div>
          </div>
        )}
        <ErrorAlert error={create.error} />
        {unknownOrder && <Button variant="link" className="justify-start px-0" asChild><Link to={`/orders/${unknownOrder}`}>Mở đơn #{unknownOrder} để đối soát</Link></Button>}
        <DialogFooter>
          <Button variant="outline" onClick={onClose} disabled={create.isPending}>Hủy bỏ</Button>
          <Button disabled={!customer || lines.length === 0 || lines.length > 100 || create.isPending}
            onClick={() => create.mutate(undefined, { onSuccess: (order) => { toast.success(`Đã tạo đơn #${order.id}`); navigate(`/orders/${order.id}`) } })}>
            {unknownOrder ? 'Thử lại' : 'Tạo đơn'}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

export function OrdersPage() {
  const { user } = useAuth()
  const { values: f, page, set, setPage } = useUrlFilters({ search: '', status: '', sort: '-createdAt', mine: '', new: '' })
  const creating = f.new === '1'
  const setCreating = (open: boolean) => set('new', open ? '1' : '')
  const term = useDebounced(f.search)
  const list = usePaged<OrderSummary>('orders', '/orders', { page, pageSize: 20, search: term, status: f.status, sort: f.sort, createdBy: f.mine ? user?.id : undefined })
  const names = useCustomerNames(list.data?.items.map((o) => o.customerId) ?? [])
  const customerName = (id: number) => names.get(id) ?? `Khách #${id}`

  return (
    <>
      <PageHeader title="Đơn hàng" description="Đơn mới ở trạng thái Chờ xử lý và đã trừ kho. Hoàn tất hoặc hủy trong trang chi tiết." actions={<Button onClick={() => setCreating(true)}><Plus />Tạo đơn</Button>} />
      <Card>
        <div className="flex flex-wrap items-center gap-3 border-b p-4">
          <div className="relative min-w-56 flex-1">
            <Search className="pointer-events-none absolute top-2.5 left-3 size-4 text-muted-foreground" />
            <Input aria-label="Tìm đơn" placeholder="Tìm theo SKU hoặc tên sản phẩm trong đơn…" className="pl-9" value={f.search} onChange={(e) => set('search', e.target.value)} />
          </div>
          <NativeSelect aria-label="Trạng thái" className="w-40" value={f.status} onChange={(e) => set('status', e.target.value)}>
            <option value="">Mọi trạng thái</option><option value="Pending">Chờ xử lý</option><option value="Completed">Hoàn tất</option><option value="Cancelled">Đã hủy</option>
          </NativeSelect>
          <NativeSelect aria-label="Sắp xếp" className="w-44" value={f.sort} onChange={(e) => set('sort', e.target.value)}>
            <option value="-createdAt">Mới nhất</option><option value="createdAt">Cũ nhất</option><option value="-total">Tổng giảm dần</option><option value="total">Tổng tăng dần</option>
          </NativeSelect>
          <label className="flex items-center gap-2 text-sm">
            <input type="checkbox" className="size-4 accent-[var(--primary)]" checked={!!f.mine} onChange={(e) => set('mine', e.target.checked ? '1' : '')} />
            Đơn tôi tạo
          </label>
        </div>
        {list.error && <div className="p-4"><ErrorAlert error={list.error} /></div>}
        <ul className="divide-y sm:hidden" aria-label="Danh sách đơn">
          {!list.data?.items.length
            ? (list.isLoading
              ? Array.from({ length: 4 }, (_, i) => <li key={i} className="space-y-2 p-4"><Skeleton className="h-4 w-24" /><Skeleton className="h-4 w-40" /></li>)
              : <li className="p-8 text-center text-sm text-muted-foreground">Không có dữ liệu.</li>)
            : list.data.items.map((o) => (
              <li key={o.id}>
                <Link to={`/orders/${o.id}`} className="flex min-h-16 items-center gap-3 p-4 hover:bg-muted/50 focus-visible:bg-muted/50 focus-visible:outline-none">
                  <div className="min-w-0 flex-1 space-y-1">
                    <div className="flex items-center gap-2"><span className="font-medium">#{o.id}</span><StatusBadge status={o.status} /></div>
                    <p className="truncate text-sm text-muted-foreground">{customerName(o.customerId)} · {o.lineCount} dòng</p>
                    <p className="tabular text-xs text-muted-foreground">{formatDateTime(o.createdAt)}</p>
                  </div>
                  <span className="tabular font-semibold">{formatMoney(o.total)}</span>
                  <ChevronRight className="size-4 text-muted-foreground" />
                </Link>
              </li>
            ))}
        </ul>
        <div className="hidden sm:block">
        <Table>
          <TableHeader><TableRow><TableHead>Mã đơn</TableHead><TableHead>Ngày tạo</TableHead><TableHead>Khách</TableHead><TableHead>Người tạo</TableHead><TableHead className="text-right">Số dòng</TableHead><TableHead className="text-right">Tổng</TableHead><TableHead>Trạng thái</TableHead></TableRow></TableHeader>
          <TableBody>
            {!list.data?.items.length ? <StateRow colSpan={7} loading={list.isLoading} /> : list.data.items.map((o) => (
              <TableRow key={o.id}>
                <TableCell><Link to={`/orders/${o.id}`} className="font-medium text-primary hover:underline">#{o.id}</Link></TableCell>
                <TableCell className="tabular text-muted-foreground">{formatDateTime(o.createdAt)}</TableCell>
                <TableCell className="max-w-48 truncate">{customerName(o.customerId)}</TableCell>
                <TableCell className="tabular text-muted-foreground">#{o.createdBy}{o.createdBy === user?.id && ' (bạn)'}</TableCell>
                <TableCell className="tabular text-right">{o.lineCount}</TableCell>
                <TableCell className="tabular text-right font-medium">{formatMoney(o.total)}</TableCell>
                <TableCell><StatusBadge status={o.status} /></TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
        </div>
        {list.data && <Pagination page={page} pageSize={20} total={list.data.totalCount} onPage={setPage} />}
      </Card>
      {creating && <CreateOrderDialog onClose={() => setCreating(false)} />}
    </>
  )
}
