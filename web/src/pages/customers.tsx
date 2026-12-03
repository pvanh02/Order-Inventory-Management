import { History, Pencil, Plus, Search, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { toast } from 'sonner'
import { ConfirmDialog, ErrorAlert, Field, PageHeader, Pagination, StateRow } from '@/components/common'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input, Textarea } from '@/components/ui/input'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { api } from '@/lib/api'
import { useAuth } from '@/lib/auth'
import { formatDateTime } from '@/lib/format'
import { useAction, useDebounced, usePaged, useUrlFilters } from '@/lib/hooks'
import type { Customer, CustomerAudit } from '@/lib/types'

const actionLabels: Record<string, { label: string; variant: 'success' | 'default' | 'destructive' }> = {
  Created: { label: 'Tạo', variant: 'success' },
  Updated: { label: 'Sửa', variant: 'default' },
  Deleted: { label: 'Xóa', variant: 'destructive' },
}

function CustomerForm({ customer, onClose }: { customer: Customer | 'new'; onClose: () => void }) {
  const editing = customer !== 'new'
  const [form, setForm] = useState({
    name: editing ? customer.name : '',
    phone: editing ? customer.phone ?? '' : '',
    email: editing ? customer.email ?? '' : '',
    address: editing ? customer.address ?? '' : '',
  })
  const set = (key: keyof typeof form) => (e: { target: { value: string } }) => setForm((f) => ({ ...f, [key]: e.target.value }))
  const save = useAction(
    () => (editing ? api(`/customers/${customer.id}`, { method: 'PUT', body: form }) : api('/customers', { method: 'POST', body: form })),
    ['customers'],
  )
  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{editing ? 'Sửa khách hàng' : 'Thêm khách hàng'}</DialogTitle>
          {editing && <DialogDescription>Lưu sẽ thay toàn bộ hồ sơ; trường để trống sẽ bị xóa.</DialogDescription>}
        </DialogHeader>
        <form id="customer-form" className="grid gap-4" onSubmit={(e) => { e.preventDefault(); save.mutate(undefined, { onSuccess: () => { toast.success('Đã lưu khách hàng'); onClose() } }) }}>
          <Field label="Tên" htmlFor="cu-name"><Input id="cu-name" maxLength={200} value={form.name} onChange={set('name')} /></Field>
          <div className="grid gap-4 sm:grid-cols-2">
            <Field label="Điện thoại" htmlFor="cu-phone"><Input id="cu-phone" type="tel" maxLength={32} value={form.phone} onChange={set('phone')} /></Field>
            <Field label="Email" htmlFor="cu-email"><Input id="cu-email" type="email" maxLength={254} value={form.email} onChange={set('email')} /></Field>
          </div>
          <Field label="Địa chỉ" htmlFor="cu-address"><Textarea id="cu-address" maxLength={1000} value={form.address} onChange={set('address')} /></Field>
          <ErrorAlert error={save.error} />
        </form>
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>Hủy bỏ</Button>
          <Button type="submit" form="customer-form" disabled={save.isPending || !form.name.trim()}>Lưu</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function HistoryDialog({ customer, onClose }: { customer: Customer; onClose: () => void }) {
  const [page, setPage] = useState(1)
  const list = usePaged<CustomerAudit>('customers', `/customers/${customer.id}/history`, { page, pageSize: 10 })
  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent className="max-w-2xl">
        <DialogHeader>
          <DialogTitle>Lịch sử thay đổi</DialogTitle>
          <DialogDescription>{customer.name} · chỉ ghi tên trường, không lưu giá trị liên hệ.</DialogDescription>
        </DialogHeader>
        <ErrorAlert error={list.error} />
        <div className="rounded-lg border">
          <Table>
            <TableHeader><TableRow><TableHead>Thời điểm</TableHead><TableHead>Thao tác</TableHead><TableHead>Người làm</TableHead><TableHead>Trường thay đổi</TableHead></TableRow></TableHeader>
            <TableBody>
              {!list.data?.items.length ? <StateRow colSpan={4} loading={list.isLoading} /> : list.data.items.map((a) => {
                const view = actionLabels[a.action] ?? { label: a.action, variant: 'default' as const }
                return (
                  <TableRow key={a.id}>
                    <TableCell className="tabular text-muted-foreground">{formatDateTime(a.occurredAt)}</TableCell>
                    <TableCell><Badge variant={view.variant}>{view.label}</Badge></TableCell>
                    <TableCell className="tabular">#{a.actorId}</TableCell>
                    <TableCell className="whitespace-normal text-muted-foreground">{a.changedFields.join(', ')}</TableCell>
                  </TableRow>
                )
              })}
            </TableBody>
          </Table>
          {list.data && <Pagination page={page} pageSize={10} total={list.data.totalCount} onPage={setPage} />}
        </div>
      </DialogContent>
    </Dialog>
  )
}

export function CustomersPage() {
  const { isAdmin } = useAuth()
  const { values: f, page, set, setPage } = useUrlFilters({ search: '' })
  const term = useDebounced(f.search)
  const [editing, setEditing] = useState<Customer | 'new' | null>(null)
  const [history, setHistory] = useState<Customer | null>(null)
  const [deleting, setDeleting] = useState<Customer | null>(null)
  const list = usePaged<Customer>('customers', '/customers', { page, pageSize: 20, search: term, sort: 'name' })
  const remove = useAction((id: number) => api(`/customers/${id}`, { method: 'DELETE' }), ['customers'])

  return (
    <>
      <PageHeader title="Khách hàng" description="Khách hàng là dữ liệu, không có tài khoản đăng nhập. Mỗi đơn bắt buộc có khách." actions={<Button onClick={() => setEditing('new')}><Plus />Thêm khách hàng</Button>} />
      <Card>
        <div className="border-b p-4">
          <div className="relative max-w-sm">
            <Search className="pointer-events-none absolute top-2.5 left-3 size-4 text-muted-foreground" />
            <Input aria-label="Tìm khách hàng" placeholder="Tìm tên, điện thoại, email…" className="pl-9" value={f.search} onChange={(e) => set('search', e.target.value)} />
          </div>
        </div>
        {list.error && <div className="p-4"><ErrorAlert error={list.error} /></div>}
        <Table>
          <TableHeader><TableRow><TableHead>#</TableHead><TableHead>Tên</TableHead><TableHead>Điện thoại</TableHead><TableHead>Email</TableHead><TableHead>Địa chỉ</TableHead><TableHead className="text-right">Thao tác</TableHead></TableRow></TableHeader>
          <TableBody>
            {!list.data?.items.length ? <StateRow colSpan={6} loading={list.isLoading} /> : list.data.items.map((c) => (
              <TableRow key={c.id}>
                <TableCell className="tabular text-muted-foreground">{c.id}</TableCell>
                <TableCell className="font-medium">{c.name}</TableCell>
                <TableCell className="tabular">{c.phone ?? '—'}</TableCell>
                <TableCell>{c.email ?? '—'}</TableCell>
                <TableCell className="max-w-64 truncate text-muted-foreground" title={c.address ?? undefined}>{c.address ?? '—'}</TableCell>
                <TableCell className="text-right">
                  <Button variant="ghost" size="icon-sm" aria-label={`Sửa ${c.name}`} onClick={() => setEditing(c)}><Pencil /></Button>
                  {isAdmin && <Button variant="ghost" size="icon-sm" aria-label={`Lịch sử ${c.name}`} onClick={() => setHistory(c)}><History /></Button>}
                  {isAdmin && <Button variant="ghost" size="icon-sm" aria-label={`Xóa ${c.name}`} onClick={() => setDeleting(c)}><Trash2 /></Button>}
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
        {list.data && <Pagination page={page} pageSize={20} total={list.data.totalCount} onPage={setPage} />}
      </Card>
      {editing && <CustomerForm key={editing === 'new' ? 'new' : editing.id} customer={editing} onClose={() => setEditing(null)} />}
      {history && <HistoryDialog customer={history} onClose={() => setHistory(null)} />}
      <ConfirmDialog
        open={!!deleting}
        onOpenChange={(open) => !open && setDeleting(null)}
        title="Xóa khách hàng?"
        description={<>Khách <b>{deleting?.name}</b> sẽ bị ẩn và không dùng được cho đơn mới. Đơn cũ và lịch sử vẫn được giữ.</>}
        confirmLabel="Xóa"
        destructive
        onConfirm={async () => { await remove.mutateAsync(deleting!.id); toast.success('Đã xóa khách hàng') }}
      />
    </>
  )
}
