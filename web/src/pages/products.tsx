import { Pencil, Plus, Search, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { toast } from 'sonner'
import { ConfirmDialog, ErrorAlert, Field, PageHeader, Pagination, StateRow } from '@/components/common'
import { CategorySelect } from '@/components/lookups'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Dialog, DialogContent, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input, NativeSelect, Textarea } from '@/components/ui/input'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { api } from '@/lib/api'
import { useAuth } from '@/lib/auth'
import { formatMoney, formatNumber } from '@/lib/format'
import { useAction, useCategoryNames, useDebounced, usePaged, useUrlFilters } from '@/lib/hooks'
import type { Product } from '@/lib/types'

function ProductForm({ product, onClose }: { product: Product | 'new'; onClose: () => void }) {
  const editing = product !== 'new'
  const [form, setForm] = useState({
    categoryId: editing ? String(product.categoryId) : '',
    sku: editing ? product.sku : '',
    name: editing ? product.name : '',
    unitPrice: editing ? String(product.unitPrice) : '',
    description: editing ? product.description ?? '' : '',
  })
  const set = (key: keyof typeof form) => (value: string) => setForm((f) => ({ ...f, [key]: value }))
  const body = { categoryId: Number(form.categoryId), name: form.name, unitPrice: Number(form.unitPrice), description: form.description }
  const save = useAction(
    () => (editing
      ? api(`/products/${product.id}`, { method: 'PUT', body })
      : api('/products', { method: 'POST', body: { ...body, sku: form.sku } })),
    ['products', 'inventory'],
  )
  const valid = form.categoryId && form.name.trim() && (editing || form.sku.trim()) && Number(form.unitPrice) >= 1 && Number.isInteger(Number(form.unitPrice))
  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent>
        <DialogHeader><DialogTitle>{editing ? 'Sửa sản phẩm' : 'Thêm sản phẩm'}</DialogTitle></DialogHeader>
        <form id="product-form" className="grid gap-4" onSubmit={(e) => { e.preventDefault(); save.mutate(undefined, { onSuccess: () => { toast.success('Đã lưu sản phẩm'); onClose() } }) }}>
          <div className="grid gap-4 sm:grid-cols-2">
            <Field label="SKU" htmlFor="p-sku" hint={editing ? 'SKU không đổi được sau khi tạo.' : 'Chữ, số, . _ -; tự viết hoa.'}>
              <Input id="p-sku" maxLength={64} disabled={editing} value={form.sku} onChange={(e) => set('sku')(e.target.value.toUpperCase())} />
            </Field>
            <Field label="Danh mục" htmlFor="p-cat"><CategorySelect id="p-cat" required value={form.categoryId} onChange={set('categoryId')} /></Field>
          </div>
          <Field label="Tên sản phẩm" htmlFor="p-name"><Input id="p-name" maxLength={200} value={form.name} onChange={(e) => set('name')(e.target.value)} /></Field>
          <Field label="Đơn giá (VND)" htmlFor="p-price" hint={editing ? 'Giá mới chỉ áp dụng cho đơn tạo sau này.' : 'Số nguyên dương.'}>
            <Input id="p-price" inputMode="numeric" value={form.unitPrice} onChange={(e) => set('unitPrice')(e.target.value.replace(/\D/g, ''))} />
          </Field>
          <Field label="Mô tả" htmlFor="p-desc"><Textarea id="p-desc" maxLength={2000} value={form.description} onChange={(e) => set('description')(e.target.value)} /></Field>
          {!editing && <p className="text-xs text-muted-foreground">Sản phẩm mới có tồn 0. Nhập hàng ở trang Tồn kho.</p>}
          <ErrorAlert error={save.error} />
        </form>
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>Hủy bỏ</Button>
          <Button type="submit" form="product-form" disabled={save.isPending || !valid}>Lưu</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

const sorts = [
  ['name', 'Tên A→Z'], ['-createdAt', 'Mới nhất'], ['unitPrice', 'Giá tăng dần'], ['-unitPrice', 'Giá giảm dần'], ['-onHand', 'Tồn nhiều nhất'], ['onHand', 'Tồn ít nhất'], ['sku', 'SKU'],
]

export function ProductsPage() {
  const { isAdmin } = useAuth()
  const categories = useCategoryNames()
  const { values: f, page, set, setPage } = useUrlFilters({ search: '', categoryId: '', inStock: '', sort: 'name' })
  const term = useDebounced(f.search)
  const [editing, setEditing] = useState<Product | 'new' | null>(null)
  const [deleting, setDeleting] = useState<Product | null>(null)
  const list = usePaged<Product>('products', '/products', { page, pageSize: 20, search: term, categoryId: f.categoryId, inStock: f.inStock, sort: f.sort })
  const remove = useAction((id: number) => api(`/products/${id}`, { method: 'DELETE' }), ['products', 'inventory'])

  return (
    <>
      <PageHeader title="Sản phẩm" description="Giá bán hiện tại và tồn kho. Đơn cũ giữ giá tại thời điểm bán." actions={isAdmin && <Button onClick={() => setEditing('new')}><Plus />Thêm sản phẩm</Button>} />
      <Card>
        <div className="flex flex-wrap gap-3 border-b p-4">
          <div className="relative min-w-56 flex-1">
            <Search className="pointer-events-none absolute top-2.5 left-3 size-4 text-muted-foreground" />
            <Input aria-label="Tìm sản phẩm" placeholder="Tìm theo tên hoặc SKU…" className="pl-9" value={f.search} onChange={(e) => set('search', e.target.value)} />
          </div>
          <div className="w-48"><CategorySelect id="f-cat" allowAll value={f.categoryId} onChange={(v) => set('categoryId', v)} /></div>
          <NativeSelect aria-label="Lọc tồn kho" className="w-40" value={f.inStock} onChange={(e) => set('inStock', e.target.value)}>
            <option value="">Mọi tồn kho</option><option value="true">Còn hàng</option><option value="false">Hết hàng</option>
          </NativeSelect>
          <NativeSelect aria-label="Sắp xếp" className="w-44" value={f.sort} onChange={(e) => set('sort', e.target.value)}>
            {sorts.map(([value, label]) => <option key={value} value={value}>{label}</option>)}
          </NativeSelect>
        </div>
        {list.error && <div className="p-4"><ErrorAlert error={list.error} /></div>}
        <Table>
          <TableHeader><TableRow><TableHead>SKU</TableHead><TableHead>Tên</TableHead><TableHead>Danh mục</TableHead><TableHead className="text-right">Đơn giá</TableHead><TableHead className="text-right">Tồn</TableHead>{isAdmin && <TableHead className="text-right">Thao tác</TableHead>}</TableRow></TableHeader>
          <TableBody>
            {!list.data?.items.length ? <StateRow colSpan={6} loading={list.isLoading} /> : list.data.items.map((p) => (
              <TableRow key={p.id}>
                <TableCell className="font-mono text-xs">{p.sku}</TableCell>
                <TableCell className="font-medium">{p.name}</TableCell>
                <TableCell className="text-muted-foreground">{categories.get(p.categoryId) ?? `#${p.categoryId}`}</TableCell>
                <TableCell className="tabular text-right">{formatMoney(p.unitPrice)}</TableCell>
                <TableCell className="tabular text-right">{p.onHand > 0 ? formatNumber(p.onHand) : <Badge variant="destructive">Hết</Badge>}</TableCell>
                {isAdmin && (
                  <TableCell className="text-right">
                    <Button variant="ghost" size="icon-sm" aria-label={`Sửa ${p.name}`} onClick={() => setEditing(p)}><Pencil /></Button>
                    <Button variant="ghost" size="icon-sm" aria-label={`Xóa ${p.name}`} onClick={() => setDeleting(p)}><Trash2 /></Button>
                  </TableCell>
                )}
              </TableRow>
            ))}
          </TableBody>
        </Table>
        {list.data && <Pagination page={page} pageSize={20} total={list.data.totalCount} onPage={setPage} />}
      </Card>
      {editing && <ProductForm key={editing === 'new' ? 'new' : editing.id} product={editing} onClose={() => setEditing(null)} />}
      <ConfirmDialog
        open={!!deleting}
        onOpenChange={(open) => !open && setDeleting(null)}
        title="Xóa sản phẩm?"
        description={<>Sản phẩm <b>{deleting?.sku}</b> sẽ bị ẩn khỏi danh sách. SKU không dùng lại được; đơn cũ vẫn hiển thị đúng. Chỉ xóa được khi tồn bằng 0.</>}
        confirmLabel="Xóa"
        destructive
        onConfirm={async () => { await remove.mutateAsync(deleting!.id); toast.success('Đã xóa sản phẩm') }}
      />
    </>
  )
}
