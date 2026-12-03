import { Pencil, Plus, Search, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { toast } from 'sonner'
import { ConfirmDialog, ErrorAlert, Field, PageHeader, Pagination, StateRow } from '@/components/common'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Dialog, DialogContent, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input, Textarea } from '@/components/ui/input'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { api } from '@/lib/api'
import { useAuth } from '@/lib/auth'
import { formatDateTime } from '@/lib/format'
import { useAction, useDebounced, usePaged, useUrlFilters } from '@/lib/hooks'
import type { Category } from '@/lib/types'

function CategoryForm({ category, onClose }: { category: Category | 'new'; onClose: () => void }) {
  const editing = category !== 'new'
  const [name, setName] = useState(editing ? category.name : '')
  const [description, setDescription] = useState(editing ? category.description ?? '' : '')
  const save = useAction(
    () => (editing
      ? api(`/categories/${category.id}`, { method: 'PUT', body: { name, description } })
      : api('/categories', { method: 'POST', body: { name, description } })),
    ['categories'],
  )
  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent>
        <DialogHeader><DialogTitle>{editing ? 'Sửa danh mục' : 'Thêm danh mục'}</DialogTitle></DialogHeader>
        <form id="category-form" className="grid gap-4" onSubmit={(e) => { e.preventDefault(); save.mutate(undefined, { onSuccess: () => { toast.success('Đã lưu danh mục'); onClose() } }) }}>
          <Field label="Tên" htmlFor="c-name" hint="Tối đa 120 ký tự."><Input id="c-name" maxLength={120} required value={name} onChange={(e) => setName(e.target.value)} /></Field>
          <Field label="Mô tả" htmlFor="c-desc"><Textarea id="c-desc" maxLength={1000} value={description} onChange={(e) => setDescription(e.target.value)} /></Field>
          <ErrorAlert error={save.error} />
        </form>
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>Hủy bỏ</Button>
          <Button type="submit" form="category-form" disabled={save.isPending || !name.trim()}>Lưu</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

export function CategoriesPage() {
  const { isAdmin } = useAuth()
  const { values: f, page, set, setPage } = useUrlFilters({ search: '' })
  const term = useDebounced(f.search)
  const [editing, setEditing] = useState<Category | 'new' | null>(null)
  const [deleting, setDeleting] = useState<Category | null>(null)
  const list = usePaged<Category>('categories', '/categories', { page, pageSize: 20, search: term, sort: 'name' })
  const remove = useAction((id: number) => api(`/categories/${id}`, { method: 'DELETE' }), ['categories'])

  return (
    <>
      <PageHeader title="Danh mục" description="Nhóm sản phẩm. Không xóa được danh mục còn sản phẩm đang bán." actions={isAdmin && <Button onClick={() => setEditing('new')}><Plus />Thêm danh mục</Button>} />
      <Card>
        <div className="border-b p-4">
          <div className="relative max-w-sm">
            <Search className="pointer-events-none absolute top-2.5 left-3 size-4 text-muted-foreground" />
            <Input aria-label="Tìm danh mục" placeholder="Tìm theo tên…" className="pl-9" value={f.search} onChange={(e) => set('search', e.target.value)} />
          </div>
        </div>
        {list.error && <div className="p-4"><ErrorAlert error={list.error} /></div>}
        <Table>
          <TableHeader><TableRow><TableHead>#</TableHead><TableHead>Tên</TableHead><TableHead>Mô tả</TableHead><TableHead>Ngày tạo</TableHead>{isAdmin && <TableHead className="text-right">Thao tác</TableHead>}</TableRow></TableHeader>
          <TableBody>
            {!list.data?.items.length ? <StateRow colSpan={5} loading={list.isLoading} /> : list.data.items.map((c) => (
              <TableRow key={c.id}>
                <TableCell className="tabular text-muted-foreground">{c.id}</TableCell>
                <TableCell className="font-medium">{c.name}</TableCell>
                <TableCell className="max-w-md truncate text-muted-foreground">{c.description ?? '—'}</TableCell>
                <TableCell className="tabular text-muted-foreground">{formatDateTime(c.createdAt)}</TableCell>
                {isAdmin && (
                  <TableCell className="text-right">
                    <Button variant="ghost" size="icon-sm" aria-label={`Sửa ${c.name}`} onClick={() => setEditing(c)}><Pencil /></Button>
                    <Button variant="ghost" size="icon-sm" aria-label={`Xóa ${c.name}`} onClick={() => setDeleting(c)}><Trash2 /></Button>
                  </TableCell>
                )}
              </TableRow>
            ))}
          </TableBody>
        </Table>
        {list.data && <Pagination page={page} pageSize={20} total={list.data.totalCount} onPage={setPage} />}
      </Card>
      {editing && <CategoryForm key={editing === 'new' ? 'new' : editing.id} category={editing} onClose={() => setEditing(null)} />}
      <ConfirmDialog
        open={!!deleting}
        onOpenChange={(open) => !open && setDeleting(null)}
        title="Xóa danh mục?"
        description={<>Danh mục <b>{deleting?.name}</b> sẽ bị ẩn (xóa mềm). Lịch sử vẫn được giữ.</>}
        confirmLabel="Xóa"
        destructive
        onConfirm={async () => { await remove.mutateAsync(deleting!.id); toast.success('Đã xóa danh mục') }}
      />
    </>
  )
}
