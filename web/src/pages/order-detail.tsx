import { ArrowLeft, CheckCircle2, XCircle } from 'lucide-react'
import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { toast } from 'sonner'
import { ConfirmDialog, ErrorAlert, Field, StatusBadge } from '@/components/common'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card'
import { Textarea } from '@/components/ui/input'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { api } from '@/lib/api'
import { useAuth } from '@/lib/auth'
import { formatDateTime, formatMoney, formatNumber } from '@/lib/format'
import { useAction, useGet } from '@/lib/hooks'
import type { Customer, Order } from '@/lib/types'

function Info({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div className="flex justify-between gap-4 py-2 text-sm">
      <dt className="text-muted-foreground">{label}</dt>
      <dd className="tabular text-right">{children}</dd>
    </div>
  )
}

export function OrderDetailPage() {
  const id = Number(useParams().id)
  const { user, isAdmin } = useAuth()
  const order = useGet<Order>('orders', `/orders/${id}`)
  // Deleted customers return 404; the order keeps only the reference, so show the id instead.
  const customer = useGet<Customer>('customers', `/customers/${order.data?.customerId}`, undefined, !!order.data)
  const [dialog, setDialog] = useState<'complete' | 'cancel' | null>(null)
  const [reason, setReason] = useState('')
  const lifecycle = ['orders', 'products', 'inventory', 'movements']
  const complete = useAction(() => api<Order>(`/orders/${id}/complete`, { method: 'POST' }), lifecycle)
  const cancel = useAction(() => api<Order>(`/orders/${id}/cancel`, { method: 'POST', body: { reason: reason || null } }), lifecycle)

  if (order.isLoading) return <p className="text-muted-foreground">Đang tải…</p>
  if (order.error || !order.data) return <div className="space-y-4"><BackLink /><ErrorAlert error={order.error} /></div>

  const o = order.data
  const canAct = o.status === 'Pending' && (isAdmin || o.createdBy === user?.id)

  return (
    <>
      <BackLink />
      <div className="mb-6 flex flex-wrap items-center justify-between gap-4">
        <div className="flex items-center gap-3">
          <h1 className="text-2xl font-semibold tracking-tight">Đơn #{o.id}</h1>
          <StatusBadge status={o.status} />
        </div>
        {canAct && (
          <div className="flex gap-2">
            <Button variant="outline" onClick={() => setDialog('cancel')}><XCircle />Hủy đơn</Button>
            <Button onClick={() => setDialog('complete')}><CheckCircle2 />Hoàn tất</Button>
          </div>
        )}
        {o.status === 'Pending' && !canAct && <p className="text-sm text-muted-foreground">Chỉ người tạo đơn hoặc Admin được hoàn tất/hủy.</p>}
      </div>

      <div className="grid gap-6 lg:grid-cols-[1fr_20rem]">
        <Card>
          <CardHeader><CardTitle>Sản phẩm ({o.lines.length})</CardTitle></CardHeader>
          <CardContent className="px-0 pb-0">
            <Table>
              <TableHeader><TableRow><TableHead>SKU</TableHead><TableHead>Tên lúc bán</TableHead><TableHead className="text-right">Đơn giá</TableHead><TableHead className="text-right">SL</TableHead><TableHead className="text-right">Thành tiền</TableHead></TableRow></TableHeader>
              <TableBody>
                {o.lines.map((l) => (
                  <TableRow key={l.id}>
                    <TableCell className="font-mono text-xs">{l.skuSnapshot}</TableCell>
                    <TableCell>{l.nameSnapshot}</TableCell>
                    <TableCell className="tabular text-right">{formatMoney(l.unitPriceSnapshot)}</TableCell>
                    <TableCell className="tabular text-right">{formatNumber(l.quantity)}</TableCell>
                    <TableCell className="tabular text-right font-medium">{formatMoney(l.lineTotal)}</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
            <div className="flex justify-between border-t px-5 py-4"><span className="font-medium">Tổng cộng</span><span className="tabular text-lg font-semibold">{formatMoney(o.total)}</span></div>
          </CardContent>
        </Card>

        <div className="space-y-6">
          <Card>
            <CardHeader><CardTitle>Khách hàng</CardTitle></CardHeader>
            <CardContent className="pt-2 text-sm">
              {customer.data ? (
                <div className="space-y-1"><p className="font-medium">{customer.data.name}</p><p className="text-muted-foreground">{[customer.data.phone, customer.data.email].filter(Boolean).join(' · ') || '—'}</p></div>
              ) : <p className="text-muted-foreground">Khách #{o.customerId}{customer.error ? ' (đã xóa)' : ''}</p>}
            </CardContent>
          </Card>
          <Card>
            <CardHeader><CardTitle>Lịch sử</CardTitle></CardHeader>
            <CardContent className="pt-1">
              <dl className="divide-y">
                <Info label="Tạo lúc">{formatDateTime(o.createdAt)}</Info>
                <Info label="Người tạo">#{o.createdBy}</Info>
                {o.completedAt && <><Info label="Hoàn tất lúc">{formatDateTime(o.completedAt)}</Info><Info label="Người hoàn tất">#{o.completedBy}</Info></>}
                {o.cancelledAt && <><Info label="Hủy lúc">{formatDateTime(o.cancelledAt)}</Info><Info label="Người hủy">#{o.cancelledBy}</Info><Info label="Lý do">{o.cancellationReason ?? '—'}</Info></>}
              </dl>
            </CardContent>
          </Card>
        </div>
      </div>

      <ConfirmDialog
        open={dialog === 'complete'}
        onOpenChange={(open) => !open && setDialog(null)}
        title="Hoàn tất đơn?"
        description="Đơn chuyển sang Hoàn tất và được tính vào doanh thu. Tồn kho không thay đổi. Không thể hủy sau khi hoàn tất."
        confirmLabel="Hoàn tất"
        onConfirm={async () => { await complete.mutateAsync(undefined); toast.success('Đã hoàn tất đơn') }}
      />
      <ConfirmDialog
        open={dialog === 'cancel'}
        onOpenChange={(open) => { if (!open) { setDialog(null); setReason('') } }}
        title="Hủy đơn?"
        description="Số lượng trong đơn sẽ được hoàn lại kho đúng một lần. Không thể mở lại đơn đã hủy."
        confirmLabel="Hủy đơn"
        destructive
        onConfirm={async () => { await cancel.mutateAsync(undefined); toast.success('Đã hủy đơn và hoàn kho') }}
      >
        <Field label="Lý do (tùy chọn)" htmlFor="cancel-reason"><Textarea id="cancel-reason" maxLength={512} value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
      </ConfirmDialog>
    </>
  )
}

function BackLink() {
  return (
    <Button variant="ghost" size="sm" className="-ml-2 mb-3" asChild>
      <Link to="/orders"><ArrowLeft />Danh sách đơn</Link>
    </Button>
  )
}
