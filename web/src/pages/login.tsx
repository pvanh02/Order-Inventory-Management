import { Loader2, LogIn } from 'lucide-react'
import { useState, type FormEvent } from 'react'
import { ErrorAlert, Field } from '@/components/common'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { useAuth } from '@/lib/auth'

export function LoginPage() {
  const { login } = useAuth()
  const [userName, setUserName] = useState('')
  const [password, setPassword] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<unknown>(null)

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    setBusy(true)
    setError(null)
    try {
      await login(userName.trim(), password)
    } catch (err) {
      setError(err)
      setPassword('')
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="grid min-h-svh lg:grid-cols-2">
      <div className="hidden flex-col justify-between bg-sidebar p-10 text-sidebar-foreground lg:flex">
        <div className="flex items-center gap-2.5">
          <img src="/favicon.svg" alt="" className="size-8" />
          <span className="font-semibold text-white">Kho &amp; Đơn hàng</span>
        </div>
        <div className="max-w-md space-y-3">
          <p className="text-3xl font-semibold leading-tight text-white">Bán hàng, nhập kho và theo dõi doanh thu trong một nơi.</p>
          <p className="text-sm text-sidebar-muted">Mọi thay đổi tồn kho đều có lịch sử. Đơn hàng giữ đúng giá và tên sản phẩm tại thời điểm bán.</p>
        </div>
        <p className="text-xs text-sidebar-muted">Order &amp; Inventory API · v1</p>
      </div>
      <div className="flex items-center justify-center p-6">
        <form onSubmit={submit} className="w-full max-w-sm space-y-5" noValidate>
          <div className="space-y-1">
            <h1 className="text-2xl font-semibold tracking-tight">Đăng nhập</h1>
            <p className="text-sm text-muted-foreground">Dùng tài khoản Admin hoặc Staff được cấp.</p>
          </div>
          <Field label="Tên đăng nhập" htmlFor="userName">
            <Input id="userName" autoComplete="username" autoFocus required value={userName} onChange={(e) => setUserName(e.target.value)} />
          </Field>
          <Field label="Mật khẩu" htmlFor="password">
            <Input id="password" type="password" autoComplete="current-password" required value={password} onChange={(e) => setPassword(e.target.value)} />
          </Field>
          <ErrorAlert error={error} />
          <Button type="submit" className="w-full" disabled={busy || !userName || !password}>
            {busy ? <Loader2 className="animate-spin" /> : <LogIn />}
            Đăng nhập
          </Button>
          <p className="text-center text-xs text-muted-foreground">Phiên đăng nhập hết hạn sau 30 phút.</p>
        </form>
      </div>
    </div>
  )
}
