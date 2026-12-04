import { BarChart3, Boxes, ClipboardList, LayoutDashboard, LogOut, Menu, Moon, Package, Sun, Tags, UserCog, Users } from 'lucide-react'
import { Suspense, useState } from 'react'
import { NavLink, Outlet } from 'react-router'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { useAuth } from '@/lib/auth'
import { cn } from '@/lib/utils'

const nav = [
  { to: '/', label: 'Tổng quan', icon: LayoutDashboard, end: true },
  { to: '/orders', label: 'Đơn hàng', icon: ClipboardList },
  { to: '/products', label: 'Sản phẩm', icon: Package },
  { to: '/categories', label: 'Danh mục', icon: Tags },
  { to: '/inventory', label: 'Tồn kho', icon: Boxes },
  { to: '/customers', label: 'Khách hàng', icon: Users },
  { to: '/reports', label: 'Báo cáo', icon: BarChart3, admin: true },
  { to: '/users', label: 'Tài khoản', icon: UserCog, admin: true },
]

function ThemeToggle() {
  const [dark, setDark] = useState(() => document.documentElement.classList.contains('dark'))
  const toggle = () => {
    const next = !dark
    document.documentElement.classList.toggle('dark', next)
    try { localStorage.setItem('theme', next ? 'dark' : 'light') } catch { /* storage unavailable */ }
    setDark(next)
  }
  return (
    <Button variant="ghost" size="icon-sm" onClick={toggle} aria-label={dark ? 'Chuyển giao diện sáng' : 'Chuyển giao diện tối'}>
      {dark ? <Sun /> : <Moon />}
    </Button>
  )
}

export function AppShell() {
  const { user, isAdmin, logout } = useAuth()
  const [open, setOpen] = useState(false)
  const items = nav.filter((item) => !item.admin || isAdmin)

  return (
    <div className="min-h-svh lg:grid lg:grid-cols-[15rem_1fr]">
      <aside
        className={cn(
          'fixed inset-y-0 left-0 z-40 flex w-60 flex-col bg-sidebar text-sidebar-foreground transition-transform lg:sticky lg:top-0 lg:h-svh lg:translate-x-0',
          open ? 'translate-x-0' : '-translate-x-full',
        )}
      >
        <div className="flex h-14 items-center gap-2.5 px-5">
          <img src="/favicon.svg" alt="" className="size-7" />
          <div className="leading-tight">
            <p className="text-sm font-semibold text-white">Kho &amp; Đơn hàng</p>
            <p className="text-[11px] text-sidebar-muted">Order &amp; Inventory API</p>
          </div>
        </div>
        <nav aria-label="Điều hướng chính" className="flex-1 space-y-0.5 px-3 py-3">
          {items.map(({ to, label, icon: Icon, end }) => (
            <NavLink
              key={to}
              to={to}
              end={end}
              onClick={() => setOpen(false)}
              className={({ isActive }) =>
                cn(
                  'flex items-center gap-3 rounded-md px-3 py-2 text-sm text-sidebar-muted transition-colors hover:bg-sidebar-accent hover:text-white focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none',
                  isActive && 'bg-sidebar-accent font-medium text-white',
                )
              }
            >
              <Icon className="size-4" />
              {label}
            </NavLink>
          ))}
        </nav>
        <div className="border-t border-white/10 p-4">
          <p className="truncate text-sm font-medium text-white">{user?.userName}</p>
          <p className="text-xs text-sidebar-muted">{user?.role === 'Admin' ? 'Quản trị viên' : 'Nhân viên'} · #{user?.id}</p>
        </div>
      </aside>
      {open && <button aria-label="Đóng menu" className="fixed inset-0 z-30 bg-black/40 lg:hidden" onClick={() => setOpen(false)} />}

      <div className="flex min-w-0 flex-col">
        <header className="sticky top-0 z-20 flex h-14 items-center gap-2 border-b bg-background/85 px-4 backdrop-blur sm:px-6">
          <Button variant="ghost" size="icon-sm" className="lg:hidden" onClick={() => setOpen(true)} aria-label="Mở menu">
            <Menu />
          </Button>
          <div className="flex-1" />
          <ThemeToggle />
          <Button variant="ghost" size="sm" onClick={logout}>
            <LogOut />
            Đăng xuất
          </Button>
        </header>
        <main className="mx-auto w-full max-w-7xl flex-1 px-4 py-6 sm:px-6 lg:py-8">
          <Suspense fallback={<Skeleton className="h-8 w-48" />}>
            <Outlet />
          </Suspense>
        </main>
      </div>
    </div>
  )
}
