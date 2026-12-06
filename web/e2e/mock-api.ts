import type { Page, Route } from '@playwright/test'

// In-memory stand-in for the Order & Inventory API used by the UI tests. It follows the real DTO
// shapes and the business rules the UI depends on (role checks, stock deduction, lifecycle).
type Role = 'Admin' | 'Staff'
const now = '2026-12-03T02:00:00Z'

export const credentials = { admin: { userName: 'e2e-admin', password: 'e2e-password-admin' }, staff: { userName: 'e2e-staff', password: 'e2e-password-staff' } }

export function createState() {
  return {
    users: [
      { id: 1, userName: credentials.admin.userName, role: 'Admin' as Role, isActive: true, createdAt: now },
      { id: 2, userName: credentials.staff.userName, role: 'Staff' as Role, isActive: true, createdAt: now },
    ],
    categories: [{ id: 1, name: 'Đồ uống', description: 'Cà phê và trà', createdAt: now }],
    products: [
      { id: 10, categoryId: 1, sku: 'E2E-COFFEE', name: 'Cà phê sữa', description: null, unitPrice: 25000, onHand: 10, createdAt: now },
      { id: 11, categoryId: 1, sku: 'E2E-TEA', name: 'Trà đào', description: null, unitPrice: 18000, onHand: 0, createdAt: now },
    ],
    customers: [{ id: 5, name: 'Nguyễn Văn An', phone: '0900000001', email: 'an@example.test', address: null, createdAt: now }],
    orders: [] as Array<Record<string, unknown> & { id: number; status: string; createdBy: number; lines: Array<{ productId: number; quantity: number }> }>,
    failNextCreateWith: null as null | { status: number; body: Record<string, unknown> },
    idempotency: new Map<string, number>(),
    createRequests: 0,
  }
}
export type MockState = ReturnType<typeof createState>

const json = (route: Route, status: number, body?: unknown) =>
  route.fulfill({ status, contentType: status >= 400 ? 'application/problem+json' : 'application/json', body: body === undefined ? '' : JSON.stringify(body) })
const problem = (route: Route, status: number, errorCode: string, detail = errorCode) => json(route, status, { status, errorCode, detail, traceId: 'e2e' })
const paged = <T,>(items: T[], url: URL) => {
  const page = Number(url.searchParams.get('page') ?? 1)
  const pageSize = Number(url.searchParams.get('pageSize') ?? 20)
  return { items: items.slice((page - 1) * pageSize, page * pageSize), page, pageSize, totalCount: items.length }
}
const matches = (search: string | null, ...fields: Array<string | null>) => !search || fields.some((f) => f?.toLowerCase().includes(search.toLowerCase()))

export async function mockApi(page: Page, state: MockState = createState()) {
  await page.route('**/api/v1/**', async (route) => {
    const request = route.request()
    const url = new URL(request.url())
    const path = url.pathname.replace('/api/v1', '')
    const method = request.method()
    const q = url.searchParams
    const body = request.postData() ? JSON.parse(request.postData()!) : undefined

    if (path === '/auth/login') {
      const user = state.users.find((u) => u.userName === body.userName)
      const valid = user && body.password === (user.role === 'Admin' ? credentials.admin.password : credentials.staff.password)
      if (!valid) return problem(route, 401, 'unauthorized')
      return json(route, 200, { accessToken: `token-${user.id}`, expiresAt: new Date(Date.now() + 30 * 60_000).toISOString(), user, tokenType: 'Bearer' })
    }
    const actor = state.users.find((u) => request.headers().authorization === `Bearer token-${u.id}`)
    if (!actor) return problem(route, 401, 'unauthorized')
    const admin = actor.role === 'Admin'

    if (path === '/categories' && method === 'GET') return json(route, 200, paged(state.categories.filter((c) => matches(q.get('search'), c.name)), url))
    if (path === '/products' && method === 'GET') {
      const items = state.products.filter((p) => matches(q.get('search'), p.name, p.sku) && (!q.get('inStock') || (q.get('inStock') === 'true') === p.onHand > 0))
      return json(route, 200, paged(items, url))
    }
    if (path === '/products' && method === 'POST') {
      if (!admin) return problem(route, 403, 'forbidden')
      const product = { id: 100 + state.products.length, onHand: 0, createdAt: now, description: null, ...body, sku: String(body.sku).toUpperCase() }
      state.products.push(product)
      return json(route, 201, product)
    }
    if (path === '/inventory' && method === 'GET') {
      const items = state.products.filter((p) => matches(q.get('search'), p.name, p.sku) && (!q.get('inStock') || (q.get('inStock') === 'true') === p.onHand > 0))
      return json(route, 200, paged(items.map((p) => ({ productId: p.id, categoryId: p.categoryId, sku: p.sku, name: p.name, onHand: p.onHand })), url))
    }
    if (path === '/inventory/movements') return json(route, 200, paged([], url))
    if (path === '/customers' && method === 'GET') return json(route, 200, paged(state.customers.filter((c) => matches(q.get('search'), c.name, c.phone, c.email)), url))
    const customer = path.match(/^\/customers\/(\d+)$/)
    if (customer && method === 'GET') {
      const found = state.customers.find((c) => c.id === Number(customer[1]))
      return found ? json(route, 200, found) : problem(route, 404, 'not_found')
    }
    if (path === '/orders' && method === 'GET') {
      const items = state.orders.filter((o) => (!q.get('status') || o.status === q.get('status')) && (!q.get('createdBy') || o.createdBy === Number(q.get('createdBy'))))
      return json(route, 200, paged(items.map(({ lines, ...o }) => ({ ...o, lineCount: lines.length })), url))
    }
    if (path === '/orders' && method === 'POST') {
      state.createRequests++
      const key = request.headers()['idempotency-key']
      const replay = key ? state.orders.find((o) => o.id === state.idempotency.get(`${actor.id}:${key}`)) : undefined
      if (replay) return route.fulfill({ status: 201, contentType: 'application/json', headers: { 'Idempotent-Replayed': 'true' }, body: JSON.stringify(replay) })
      const failure = state.failNextCreateWith
      state.failNextCreateWith = null
      const lines = (body.lines as Array<{ productId: number; quantity: number }>).map((line, i) => {
        const p = state.products.find((x) => x.id === line.productId)!
        return { id: i + 1, productId: p.id, quantity: line.quantity, skuSnapshot: p.sku, nameSnapshot: p.name, unitPriceSnapshot: p.unitPrice, lineTotal: p.unitPrice * line.quantity }
      })
      for (const line of lines) if (state.products.find((p) => p.id === line.productId)!.onHand < line.quantity) return problem(route, 409, 'insufficient_stock')
      for (const line of lines) state.products.find((p) => p.id === line.productId)!.onHand -= line.quantity
      const order = { id: 1000 + state.orders.length + 1, customerId: body.customerId, createdBy: actor.id, createdAt: new Date().toISOString(), status: 'Pending', total: lines.reduce((s, l) => s + l.lineTotal, 0), completedAt: null, completedBy: null, cancelledAt: null, cancelledBy: null, cancellationReason: null, lines }
      state.orders.unshift(order)
      if (key) state.idempotency.set(`${actor.id}:${key}`, order.id)
      // A configured failure models a lost acknowledgement: the order is committed but the client sees the error.
      if (failure) return json(route, failure.status, { status: failure.status, ...failure.body, orderId: order.id })
      return json(route, 201, order)
    }
    const order = path.match(/^\/orders\/(\d+)(?:\/(complete|cancel))?$/)
    if (order) {
      const found = state.orders.find((o) => o.id === Number(order[1]))
      if (!found) return problem(route, 404, 'not_found')
      if (!order[2]) return json(route, 200, found)
      if (!admin && found.createdBy !== actor.id) return problem(route, 403, 'forbidden')
      if (found.status !== 'Pending') return problem(route, 409, 'invalid_order_state')
      if (order[2] === 'complete') Object.assign(found, { status: 'Completed', completedAt: new Date().toISOString(), completedBy: actor.id })
      else {
        Object.assign(found, { status: 'Cancelled', cancelledAt: new Date().toISOString(), cancelledBy: actor.id, cancellationReason: body?.reason ?? null })
        for (const line of found.lines) state.products.find((p) => p.id === line.productId)!.onHand += line.quantity
      }
      return json(route, 200, found)
    }
    if (path.startsWith('/reports')) {
      if (!admin) return problem(route, 403, 'forbidden')
      if (path.endsWith('top-products')) return json(route, 200, { fromDate: q.get('fromDate'), toDate: q.get('toDate'), topN: 10, timeZone: 'UTC+7', currency: 'VND', metric: 'quantity', items: [] })
      return json(route, 200, { fromDate: q.get('fromDate'), toDate: q.get('toDate'), granularity: 'day', timeZone: 'UTC+7', currency: 'VND', recognition: 'Completed / CompletedAt', totalRevenue: 0, orderCount: 0, items: [] })
    }
    if (path === '/users') return admin ? json(route, 200, paged(state.users, url)) : problem(route, 403, 'forbidden')
    return problem(route, 404, 'not_found', `mock has no route for ${method} ${path}`)
  })
  return state
}

export async function login(page: Page, who: 'admin' | 'staff') {
  await page.goto('/')
  await page.getByLabel('Tên đăng nhập').fill(credentials[who].userName)
  await page.getByLabel('Mật khẩu').fill(credentials[who].password)
  await page.getByRole('button', { name: 'Đăng nhập' }).click()
  await page.getByRole('heading', { name: 'Tổng quan' }).waitFor()
}
