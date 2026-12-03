import { History, PackagePlus, Search, SlidersHorizontal, X } from 'lucide-react'
import { useState } from 'react'
import { useSearchParams } from 'react-router'
import { Skeleton } from '@/components/ui/skeleton'
import { toast } from 'sonner'
import { ErrorAlert, Field, PageHeader, Pagination, StateRow } from '@/components/common'
import { CategorySelect } from '@/components/lookups'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input, NativeSelect, Textarea } from '@/components/ui/input'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { api } from '@/lib/api'
import { useAuth } from '@/lib/auth'
import { formatDateTime, formatNumber } from '@/lib/format'
import { useAction, useDebounced, usePaged, useUrlFilters } from '@/lib/hooks'
import type { Balance, Movement, MovementType } from '@/lib/types'
import { cn } from '@/lib/utils'

const movementLabels: Record<MovementType, string> = { Receipt: 'Nhập kho', Adjustment: 'Điều chỉnh', Sale: 'Bán hàng', CancellationReturn: 'Hoàn do hủy đơn' }

function StockDialog({ item, mode, onClose }: { item: Balance; mode: 'receipt' | 'adjustment'; onClose: () => void }) {
  const [amount, setAmount] = useState('')
  const [reason, setReason] = useState('')
  const value = Number(amount)
  const receipt = mode === 'receipt'
  const save = useAction(
    () => api('/inventory/' + (receipt ? 'receipts' : 'adjustments'), {
      method: 'POST',
      body: receipt ? { productId: item.productId, quantity: value, reason: reason || null } : { productId: item.productId, delta: value, reason },
    }),
    ['inventory', 'products', 'movements'],
  )
  const valid = Number.isInteger(value) && (receipt ? value > 0 : value !== 0) && (receipt || reason.trim().length > 0)
  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{receipt ? 'Nhập kho' : 'Điều chỉnh tồn'}</DialogTitle>
          <DialogDescription><span className="font-mono">{item.sku}</span> · {item.name} · tồn hiện tại <b className="tabular">{formatNumber(item.onHand)}</b></DialogDescription>
        </DialogHeader>
        <form id="stock-form" className="grid gap-4" onSubmit={(e) => { e.preventDefault(); save.mutate(undefined, { onSuccess: () => { toast.success(receipt ? 'Đã nhập kho' : 'Đã điều chỉnh tồn'); onClose() } }) }}>
          <Field label={receipt ? 'Số lượng nhập' : 'Chênh lệch (+ tăng, − giảm)'} htmlFor="s-amount" hint={receipt ? 'Số nguyên dương.' : `Số nguyên khác 0. Tồn sau điều chỉnh không được âm${Number.isInteger(value) && value ? ` — dự kiến ${formatNumber(item.onHand + value)}` : ''}.`}>
            <Input id="s-amount" inputMode="numeric" autoFocus value={amount} onChange={(e) => setAmount(e.target.value.replace(receipt ? /\D/g : /[^\d-]/g, ''))} />
          </Field>
          <Field label={receipt ? 'Ghi chú (tùy chọn)' : 'Lý do (bắt buộc)'} htmlFor="s-reason"><Textarea id="s-reason" maxLength={512} value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
          <ErrorAlert error={save.error} />
        </form>
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>Hủy bỏ</Button>
          <Button type="submit" form="stock-form" disabled={save.isPending || !valid}>Xác nhận</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function Balances({ onHistory }: { onHistory: (item: Balance) => void }) {
  const { isAdmin } = useAuth()
  const { values: f, page, set, setPage } = useUrlFilters({ search: '', categoryId: '', inStock: '' })
  const term = useDebounced(f.search)
  const [action, setAction] = useState<{ item: Balance; mode: 'receipt' | 'adjustment' } | null>(null)
  const list = usePaged<Balance>('inventory', '/inventory', { page, pageSize: 20, search: term, categoryId: f.categoryId, inStock: f.inStock, sort: 'sku' })
  const actions = (b: Balance) => (
    <>
      <Button variant="outline" size="sm" onClick={() => setAction({ item: b, mode: 'receipt' })}><PackagePlus />Nhập</Button>
      {isAdmin && <Button variant="outline" size="sm" onClick={() => setAction({ item: b, mode: 'adjustment' })}><SlidersHorizontal />Điều chỉnh</Button>}
      <Button variant="ghost" size="icon-sm" aria-label={`Lịch sử ${b.sku}`} onClick={() => onHistory(b)}><History /></Button>
    </>
  )
  return (
    <Card>
      <div className="flex flex-wrap gap-3 border-b p-4">
        <div className="relative min-w-56 flex-1">
          <Search className="pointer-events-none absolute top-2.5 left-3 size-4 text-muted-foreground" />
          <Input aria-label="Tìm sản phẩm" placeholder="Tìm theo tên hoặc SKU…" className="pl-9" value={f.search} onChange={(e) => set('search', e.target.value)} />
        </div>
        <div className="w-48"><CategorySelect id="i-cat" allowAll value={f.categoryId} onChange={(v) => set('categoryId', v)} /></div>
        <NativeSelect aria-label="Lọc tồn kho" className="w-40" value={f.inStock} onChange={(e) => set('inStock', e.target.value)}>
          <option value="">Mọi tồn kho</option><option value="true">Còn hàng</option><option value="false">Hết hàng</option>
        </NativeSelect>
      </div>
      {list.error && <div className="p-4"><ErrorAlert error={list.error} /></div>}
      <ul className="divide-y sm:hidden" aria-label="Tồn kho theo sản phẩm">
        {!list.data?.items.length
          ? (list.isLoading
            ? Array.from({ length: 4 }, (_, i) => <li key={i} className="space-y-2 p-4"><Skeleton className="h-4 w-24" /><Skeleton className="h-4 w-40" /></li>)
            : <li className="p-8 text-center text-sm text-muted-foreground">Không có dữ liệu.</li>)
          : list.data.items.map((b) => (
            <li key={b.productId} className="space-y-3 p-4">
              <div className="flex items-start justify-between gap-3">
                <div className="min-w-0"><p className="truncate font-medium">{b.name}</p><p className="font-mono text-xs text-muted-foreground">{b.sku}</p></div>
                <p className={cn('tabular text-lg font-semibold', b.onHand === 0 && 'text-destructive')}>{formatNumber(b.onHand)}</p>
              </div>
              <div className="flex flex-wrap gap-2">{actions(b)}</div>
            </li>
          ))}
      </ul>
      <div className="hidden sm:block">
      <Table>
        <TableHeader><TableRow><TableHead>SKU</TableHead><TableHead>Sản phẩm</TableHead><TableHead className="text-right">Tồn</TableHead><TableHead className="text-right">Thao tác</TableHead></TableRow></TableHeader>
        <TableBody>
          {!list.data?.items.length ? <StateRow colSpan={4} loading={list.isLoading} /> : list.data.items.map((b) => (
            <TableRow key={b.productId}>
              <TableCell className="font-mono text-xs">{b.sku}</TableCell>
              <TableCell className="font-medium">{b.name}</TableCell>
              <TableCell className={cn('tabular text-right font-medium', b.onHand === 0 && 'text-destructive')}>{formatNumber(b.onHand)}</TableCell>
              <TableCell className="space-x-1 text-right">{actions(b)}</TableCell>
            </TableRow>
          ))}
        </TableBody>
      </Table>
      </div>
      {list.data && <Pagination page={page} pageSize={20} total={list.data.totalCount} onPage={setPage} />}
      {action && <StockDialog key={`${action.mode}-${action.item.productId}`} {...action} onClose={() => setAction(null)} />}
    </Card>
  )
}

function Movements({ product, onClearProduct }: { product: Balance | null; onClearProduct: () => void }) {
  const [page, setPage] = useState(1)
  const [type, setType] = useState('')
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const query = {
    page, pageSize: 20, sort: '-id', type, productId: product?.productId,
    from: from ? new Date(`${from}T00:00:00`).toISOString() : undefined,
    to: to ? new Date(`${to}T00:00:00`).toISOString() : undefined,
  }
  const list = usePaged<Movement>('movements', '/inventory/movements', query)
  return (
    <Card>
      <div className="flex flex-wrap items-end gap-3 border-b p-4">
        {product && (
          <Badge variant="outline" className="h-9 gap-2 px-3 text-sm">
            <span className="font-mono">{product.sku}</span>
            <button aria-label="Bỏ lọc sản phẩm" onClick={() => { onClearProduct(); setPage(1) }}><X className="size-3.5" /></button>
          </Badge>
        )}
        <NativeSelect aria-label="Loại biến động" className="w-48" value={type} onChange={(e) => { setType(e.target.value); setPage(1) }}>
          <option value="">Mọi loại</option>
          {Object.entries(movementLabels).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
        </NativeSelect>
        <Field label="Từ ngày" htmlFor="m-from"><Input id="m-from" type="date" className="w-40" value={from} onChange={(e) => { setFrom(e.target.value); setPage(1) }} /></Field>
        <Field label="Đến trước ngày" htmlFor="m-to"><Input id="m-to" type="date" className="w-40" value={to} onChange={(e) => { setTo(e.target.value); setPage(1) }} /></Field>
      </div>
      {list.error && <div className="p-4"><ErrorAlert error={list.error} /></div>}
      <Table>
        <TableHeader><TableRow><TableHead>Thời điểm</TableHead><TableHead>Sản phẩm</TableHead><TableHead>Loại</TableHead><TableHead className="text-right">Thay đổi</TableHead><TableHead className="text-right">Tồn sau</TableHead><TableHead>Người làm</TableHead><TableHead>Ghi chú</TableHead></TableRow></TableHeader>
        <TableBody>
          {!list.data?.items.length ? <StateRow colSpan={7} loading={list.isLoading} /> : list.data.items.map((m) => (
            <TableRow key={m.id}>
              <TableCell className="tabular text-muted-foreground">{formatDateTime(m.occurredAt)}</TableCell>
              <TableCell>
                <span className="font-mono text-xs">{m.sku}</span> <span className="text-muted-foreground">{m.productName}</span>
                {m.productIsDeleted && <Badge variant="secondary" className="ml-2">Đã xóa</Badge>}
              </TableCell>
              <TableCell>{movementLabels[m.type]}</TableCell>
              <TableCell className={cn('tabular text-right font-medium', m.delta > 0 ? 'text-success' : 'text-destructive')}>{m.delta > 0 ? '+' : ''}{formatNumber(m.delta)}</TableCell>
              <TableCell className="tabular text-right">{formatNumber(m.balanceAfter)}</TableCell>
              <TableCell className="tabular text-muted-foreground">#{m.actorId}</TableCell>
              <TableCell className="max-w-64 truncate text-muted-foreground" title={m.reason ?? undefined}>{m.reason ?? '—'}</TableCell>
            </TableRow>
          ))}
        </TableBody>
      </Table>
      {list.data && <Pagination page={page} pageSize={20} total={list.data.totalCount} onPage={setPage} />}
    </Card>
  )
}

export function InventoryPage() {
  // The tab lives in the URL; switching tabs drops the other tab's filters.
  const [params, setParams] = useSearchParams()
  const tab = params.get('tab') === 'movements' ? 'movements' : 'balances'
  const setTab = (value: string) => setParams(value === 'movements' ? { tab: value } : {}, { replace: true })
  const [product, setProduct] = useState<Balance | null>(null)
  return (
    <>
      <PageHeader title="Tồn kho" description="Mỗi lần nhập, điều chỉnh, bán hoặc hoàn kho đều ghi đúng một dòng lịch sử." />
      <Tabs value={tab} onValueChange={setTab} className="space-y-4">
        <TabsList><TabsTrigger value="balances">Tồn hiện tại</TabsTrigger><TabsTrigger value="movements">Lịch sử biến động</TabsTrigger></TabsList>
        <TabsContent value="balances"><Balances onHistory={(item) => { setProduct(item); setTab('movements') }} /></TabsContent>
        <TabsContent value="movements"><Movements product={product} onClearProduct={() => setProduct(null)} /></TabsContent>
      </Tabs>
    </>
  )
}
