import { AlertTriangle, ChevronLeft, ChevronRight, Loader2 } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Label } from '@/components/ui/label'
import { Skeleton } from '@/components/ui/skeleton'
import { TableCell, TableRow } from '@/components/ui/table'
import { describeError } from '@/lib/errors'
import { formatNumber } from '@/lib/format'
import type { OrderStatus } from '@/lib/types'

export function PageHeader({ title, description, actions }: { title: string; description?: string; actions?: ReactNode }) {
  return (
    <div className="mb-6 flex flex-wrap items-end justify-between gap-4">
      <div>
        <h1 className="text-2xl font-semibold tracking-tight">{title}</h1>
        {description && <p className="mt-1 text-sm text-muted-foreground">{description}</p>}
      </div>
      {actions && <div className="flex flex-wrap gap-2">{actions}</div>}
    </div>
  )
}

export function ErrorAlert({ error }: { error: unknown }) {
  if (!error) return null
  const view = describeError(error)
  return (
    <div role="alert" className="flex gap-3 rounded-lg border border-destructive/30 bg-destructive/8 p-3 text-sm">
      <AlertTriangle className="mt-0.5 size-4 shrink-0 text-destructive" />
      <div className="space-y-1">
        <p className="font-medium text-destructive">{view.message}</p>
        {view.fields.length > 0 && (
          <ul className="list-disc pl-4 text-muted-foreground">
            {view.fields.map((field) => <li key={field}>{field}</li>)}
          </ul>
        )}
        {view.orderId && <p className="text-muted-foreground">Mã đơn cần đối soát: #{view.orderId}</p>}
      </div>
    </div>
  )
}

export function Field({ label, htmlFor, hint, children }: { label: string; htmlFor: string; hint?: string; children: ReactNode }) {
  return (
    <div className="grid gap-1.5">
      <Label htmlFor={htmlFor}>{label}</Label>
      {children}
      {hint && <p className="text-xs text-muted-foreground">{hint}</p>}
    </div>
  )
}

export function StateRow({ colSpan, loading, empty = 'Không có dữ liệu.' }: { colSpan: number; loading?: boolean; empty?: string }) {
  if (loading) {
    return (
      <>
        {Array.from({ length: 5 }, (_, row) => (
          <TableRow key={row} className="hover:bg-transparent" aria-hidden="true">
            {Array.from({ length: colSpan }, (_, cell) => (
              <TableCell key={cell}><Skeleton className={cell === 1 ? 'h-4 w-40' : 'h-4 w-16'} /></TableCell>
            ))}
          </TableRow>
        ))}
        <tr className="sr-only"><td role="status">Đang tải…</td></tr>
      </>
    )
  }
  return (
    <TableRow className="hover:bg-transparent">
      <TableCell colSpan={colSpan} className="h-28 text-center text-muted-foreground">{empty}</TableCell>
    </TableRow>
  )
}

export function Pagination({ page, pageSize, total, onPage }: { page: number; pageSize: number; total: number; onPage: (page: number) => void }) {
  const pages = Math.max(1, Math.ceil(total / pageSize))
  return (
    <div className="flex items-center justify-between gap-2 border-t px-4 py-3 text-sm text-muted-foreground">
      <span>{formatNumber(total)} bản ghi</span>
      <div className="flex items-center gap-2">
        <span className="tabular">Trang {page}/{pages}</span>
        <Button variant="outline" size="icon-sm" disabled={page <= 1} onClick={() => onPage(page - 1)} aria-label="Trang trước"><ChevronLeft /></Button>
        <Button variant="outline" size="icon-sm" disabled={page >= pages} onClick={() => onPage(page + 1)} aria-label="Trang sau"><ChevronRight /></Button>
      </div>
    </div>
  )
}

const statusView: Record<OrderStatus, { label: string; variant: 'warning' | 'success' | 'secondary' }> = {
  Pending: { label: 'Chờ xử lý', variant: 'warning' },
  Completed: { label: 'Hoàn tất', variant: 'success' },
  Cancelled: { label: 'Đã hủy', variant: 'secondary' },
}
export function StatusBadge({ status }: { status: OrderStatus }) {
  const view = statusView[status]
  return <Badge variant={view.variant}>{view.label}</Badge>
}

export function ConfirmDialog({ open, onOpenChange, title, description, confirmLabel, destructive, onConfirm, children }: {
  open: boolean
  onOpenChange: (open: boolean) => void
  title: string
  description: ReactNode
  confirmLabel: string
  destructive?: boolean
  onConfirm: () => Promise<unknown>
  children?: ReactNode
}) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<unknown>(null)
  const run = async () => {
    setBusy(true)
    setError(null)
    try {
      await onConfirm()
      onOpenChange(false)
    } catch (err) {
      setError(err)
    } finally {
      setBusy(false)
    }
  }
  return (
    <Dialog open={open} onOpenChange={(next) => { if (!busy) { setError(null); onOpenChange(next) } }}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{title}</DialogTitle>
          <DialogDescription>{description}</DialogDescription>
        </DialogHeader>
        {children}
        <ErrorAlert error={error} />
        <DialogFooter>
          <Button variant="outline" onClick={() => onOpenChange(false)} disabled={busy}>Hủy bỏ</Button>
          <Button variant={destructive ? 'destructive' : 'default'} onClick={run} disabled={busy}>
            {busy && <Loader2 className="animate-spin" />}
            {confirmLabel}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
