import { Plus, Search } from 'lucide-react'
import { useState } from 'react'
import { toast } from 'sonner'
import { ConfirmDialog, ErrorAlert, Field, PageHeader, Pagination, StateRow } from '@/components/common'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Dialog, DialogContent, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input, NativeSelect } from '@/components/ui/input'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { api } from '@/lib/api'
import { useAuth } from '@/lib/auth'
import { formatDateTime } from '@/lib/format'
import { useAction, useDebounced, usePaged, useUrlFilters } from '@/lib/hooks'
import type { Role, User } from '@/lib/types'

const userNamePattern = /^[A-Za-z0-9][A-Za-z0-9_.-]{2,63}$/

function CreateUserDialog({ onClose }: { onClose: () => void }) {
  const [userName, setUserName] = useState('')
  const [password, setPassword] = useState('')
  const [role, setRole] = useState<Role>('Staff')
  const create = useAction(() => api('/users', { method: 'POST', body: { userName, password, role } }), ['users'])
  const valid = userNamePattern.test(userName.trim()) && password.length >= 12 && password.length <= 128
  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent>
        <DialogHeader><DialogTitle>Tạo tài khoản</DialogTitle></DialogHeader>
        <form id="user-form" className="grid gap-4" onSubmit={(e) => { e.preventDefault(); create.mutate(undefined, { onSuccess: () => { toast.success('Đã tạo tài khoản'); onClose() } }) }}>
          <Field label="Tên đăng nhập" htmlFor="u-name" hint="3–64 ký tự ASCII, bắt đầu bằng chữ/số; cho phép _ . -"><Input id="u-name" autoComplete="off" maxLength={64} value={userName} onChange={(e) => setUserName(e.target.value)} /></Field>
          <Field label="Mật khẩu" htmlFor="u-pass" hint="12–128 ký tự."><Input id="u-pass" type="password" autoComplete="new-password" maxLength={128} value={password} onChange={(e) => setPassword(e.target.value)} /></Field>
          <Field label="Vai trò" htmlFor="u-role">
            <NativeSelect id="u-role" value={role} onChange={(e) => setRole(e.target.value as Role)}><option value="Staff">Staff — nhân viên</option><option value="Admin">Admin — quản trị</option></NativeSelect>
          </Field>
          <ErrorAlert error={create.error} />
        </form>
        <DialogFooter>
          <Button variant="outline" onClick={onClose}>Hủy bỏ</Button>
          <Button type="submit" form="user-form" disabled={create.isPending || !valid}>Tạo</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

type Change = { user: User; kind: 'role' | 'active' }

export function UsersPage() {
  const { user: me } = useAuth()
  const { values: f, page, set, setPage } = useUrlFilters({ search: '', role: '', active: '' })
  const term = useDebounced(f.search)
  const [creating, setCreating] = useState(false)
  const [change, setChange] = useState<Change | null>(null)
  const list = usePaged<User>('users', '/users', { page, pageSize: 20, search: term, role: f.role, isActive: f.active, sort: 'userName' })
  const apply = useAction(({ user, kind }: Change) => (kind === 'role'
    ? api(`/users/${user.id}/role`, { method: 'PATCH', body: { role: user.role === 'Admin' ? 'Staff' : 'Admin' } })
    : api(`/users/${user.id}/active`, { method: 'PATCH', body: { isActive: !user.isActive } })), ['users'])

  return (
    <>
      <PageHeader title="Tài khoản" description="Đổi vai trò hoặc khóa tài khoản có hiệu lực ngay ở request kế tiếp. Luôn giữ ít nhất một Admin hoạt động." actions={<Button onClick={() => setCreating(true)}><Plus />Tạo tài khoản</Button>} />
      <Card>
        <div className="flex flex-wrap gap-3 border-b p-4">
          <div className="relative min-w-56 flex-1">
            <Search className="pointer-events-none absolute top-2.5 left-3 size-4 text-muted-foreground" />
            <Input aria-label="Tìm tài khoản" placeholder="Tìm tên đăng nhập…" maxLength={64} className="pl-9" value={f.search} onChange={(e) => set('search', e.target.value)} />
          </div>
          <NativeSelect aria-label="Vai trò" className="w-36" value={f.role} onChange={(e) => set('role', e.target.value)}><option value="">Mọi vai trò</option><option value="Admin">Admin</option><option value="Staff">Staff</option></NativeSelect>
          <NativeSelect aria-label="Trạng thái" className="w-40" value={f.active} onChange={(e) => set('active', e.target.value)}><option value="">Mọi trạng thái</option><option value="true">Đang hoạt động</option><option value="false">Đã khóa</option></NativeSelect>
        </div>
        {list.error && <div className="p-4"><ErrorAlert error={list.error} /></div>}
        <Table>
          <TableHeader><TableRow><TableHead>#</TableHead><TableHead>Tên đăng nhập</TableHead><TableHead>Vai trò</TableHead><TableHead>Trạng thái</TableHead><TableHead>Ngày tạo</TableHead><TableHead className="text-right">Thao tác</TableHead></TableRow></TableHeader>
          <TableBody>
            {!list.data?.items.length ? <StateRow colSpan={6} loading={list.isLoading} /> : list.data.items.map((u) => (
              <TableRow key={u.id}>
                <TableCell className="tabular text-muted-foreground">{u.id}</TableCell>
                <TableCell className="font-medium">{u.userName}{u.id === me?.id && <span className="ml-2 text-xs text-muted-foreground">(bạn)</span>}</TableCell>
                <TableCell><Badge variant={u.role === 'Admin' ? 'default' : 'secondary'}>{u.role}</Badge></TableCell>
                <TableCell>{u.isActive ? <Badge variant="success">Hoạt động</Badge> : <Badge variant="destructive">Đã khóa</Badge>}</TableCell>
                <TableCell className="tabular text-muted-foreground">{formatDateTime(u.createdAt)}</TableCell>
                <TableCell className="space-x-1 text-right">
                  <Button variant="outline" size="sm" onClick={() => setChange({ user: u, kind: 'role' })}>{u.role === 'Admin' ? 'Hạ xuống Staff' : 'Nâng lên Admin'}</Button>
                  <Button variant="outline" size="sm" onClick={() => setChange({ user: u, kind: 'active' })}>{u.isActive ? 'Khóa' : 'Mở khóa'}</Button>
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
        {list.data && <Pagination page={page} pageSize={20} total={list.data.totalCount} onPage={setPage} />}
      </Card>
      {creating && <CreateUserDialog onClose={() => setCreating(false)} />}
      <ConfirmDialog
        open={!!change}
        onOpenChange={(open) => !open && setChange(null)}
        title={change?.kind === 'role' ? 'Đổi vai trò?' : change?.user.isActive ? 'Khóa tài khoản?' : 'Mở khóa tài khoản?'}
        description={change && (<>Tài khoản <b>{change.user.userName}</b>{change.kind === 'role' ? ` sẽ chuyển thành ${change.user.role === 'Admin' ? 'Staff' : 'Admin'}` : change.user.isActive ? ' sẽ không đăng nhập được' : ' sẽ đăng nhập lại được'}. Phiên đang mở của tài khoản này sẽ bị đăng xuất.{change.user.id === me?.id && ' Đây là tài khoản của bạn.'}</>)}
        confirmLabel="Xác nhận"
        destructive={change?.kind === 'active' && change.user.isActive}
        onConfirm={async () => { await apply.mutateAsync(change!); toast.success('Đã cập nhật tài khoản') }}
      />
    </>
  )
}
