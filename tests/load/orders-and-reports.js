// k6 load test for QA-12: list products, list orders, a closed 30-day revenue report and order creation.
// Usage (see README): k6 run -e BASE_URL=... -e ADMIN_USER=... -e ADMIN_PASSWORD=... -e SEED=1 tests/load/orders-and-reports.js
// SEED=1 first creates 1,000 products and 10,000 two-line orders through the API (benchmark database only).
import http from 'k6/http'
import { check } from 'k6'

const base = __ENV.BASE_URL || 'http://localhost:8080'
const iterations = Number(__ENV.ITERATIONS || 100)
const vus = Number(__ENV.VUS || 10)
const scenario = (exec, startTime) => ({ executor: 'per-vu-iterations', vus, iterations, exec, startTime, maxDuration: '10m' })

export const options = {
  setupTimeout: '60m',
  scenarios: {
    products: scenario('listProducts', '0s'),
    orders: scenario('listOrders', '0s'),
    report: scenario('revenueReport', '0s'),
    create: scenario('createOrder', '0s'),
  },
  summaryTrendStats: ['med', 'p(95)', 'max'],
  // Per-endpoint thresholds also make k6 report each tagged latency separately. They are generous sanity
  // bounds, not SLAs (QA-12 targets are proposals).
  thresholds: {
    checks: ['rate>0.99'],
    'http_req_duration{name:products}': ['p(95)<2000'],
    'http_req_duration{name:orders}': ['p(95)<2000'],
    'http_req_duration{name:report}': ['p(95)<5000'],
    'http_req_duration{name:create}': ['p(95)<5000'],
  },
}

function login() {
  const res = http.post(`${base}/api/v1/auth/login`, JSON.stringify({ userName: __ENV.ADMIN_USER, password: __ENV.ADMIN_PASSWORD }), { headers: { 'Content-Type': 'application/json' } })
  if (res.status !== 200) throw new Error(`login failed with ${res.status}`)
  return res.json('accessToken')
}
const auth = (token) => ({ headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' } })
const day = (offset) => new Date(Date.now() + 7 * 3600_000 + offset * 86400_000).toISOString().slice(0, 10)

export function setup() {
  const token = login()
  const params = auth(token)
  if (__ENV.SEED === '1') {
    const category = http.post(`${base}/api/v1/categories`, JSON.stringify({ name: 'Bench' }), params).json('id')
    const customer = http.post(`${base}/api/v1/customers`, JSON.stringify({ name: 'Bench customer' }), params).json('id')
    const products = []
    for (let i = 0; i < 1000; i++) {
      const id = http.post(`${base}/api/v1/products`, JSON.stringify({ categoryId: category, sku: `BENCH-${i}`, name: `Bench product ${i}`, unitPrice: 1000 + i }), params).json('id')
      http.post(`${base}/api/v1/inventory/receipts`, JSON.stringify({ productId: id, quantity: 1000000 }), params)
      products.push(id)
    }
    for (let i = 0; i < 10000; i++) {
      const lines = [{ productId: products[i % 1000], quantity: 1 }, { productId: products[(i * 7 + 1) % 1000], quantity: 2 }]
      const order = http.post(`${base}/api/v1/orders`, JSON.stringify({ customerId: customer, lines }), params).json('id')
      if (i % 2 === 0) http.post(`${base}/api/v1/orders/${order}/complete`, null, params)
    }
  }
  const customer = http.get(`${base}/api/v1/customers?search=Bench&pageSize=1`, params).json('items.0.id')
  const product = http.get(`${base}/api/v1/products?search=BENCH-1&pageSize=1`, params).json('items.0.id')
  return { token, customer, product }
}

export function listProducts(data) {
  const res = http.get(`${base}/api/v1/products?page=${1 + (__ITER % 20)}&pageSize=20&sort=name`, { ...auth(data.token), tags: { name: 'products' } })
  check(res, { 'products 200': (r) => r.status === 200 })
}
export function listOrders(data) {
  const res = http.get(`${base}/api/v1/orders?page=${1 + (__ITER % 20)}&pageSize=20`, { ...auth(data.token), tags: { name: 'orders' } })
  check(res, { 'orders 200': (r) => r.status === 200 })
}
export function revenueReport(data) {
  // Closed range ending today (exclusive), so it is eligible for the report cache.
  const res = http.get(`${base}/api/v1/reports/revenue/daily?fromDate=${day(-30)}&toDate=${day(0)}`, { ...auth(data.token), tags: { name: 'report' } })
  check(res, { 'report 200': (r) => r.status === 200 })
}
export function createOrder(data) {
  const res = http.post(`${base}/api/v1/orders`, JSON.stringify({ customerId: data.customer, lines: [{ productId: data.product, quantity: 1 }] }), { ...auth(data.token), tags: { name: 'create' } })
  check(res, { 'create 201': (r) => r.status === 201 })
}
