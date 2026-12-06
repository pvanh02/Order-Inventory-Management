import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { expect, test, type Page } from '@playwright/test'

// Smoke checks against the running Docker API and its real local data. Credentials come from the
// repository's private .env (or SMOKE_* environment variables) and are never logged; traces and
// screenshots are disabled for this project so typed passwords are not recorded.
// Only mutation: one order for the seeded demo item, cancelled again so stock returns to its prior value.

function readEnv(): Record<string, string> {
  try {
    const text = readFileSync(resolve(import.meta.dirname, '../../.env'), 'utf8')
    return Object.fromEntries(text.split(/\r?\n/).flatMap((line) => {
      const match = line.match(/^\s*([A-Z0-9_]+)\s*=\s*(.*)\s*$/)
      return match ? [[match[1], match[2].replace(/^(['"])(.*)\1$/, '$2')]] : []
    }))
  } catch {
    return {}
  }
}
const env = { ...readEnv(), ...process.env }
const accounts = {
  admin: { userName: env.SMOKE_ADMIN_USER ?? env.BOOTSTRAP_ADMIN_LOGIN, password: env.SMOKE_ADMIN_PASSWORD ?? env.BOOTSTRAP_ADMIN_PASSWORD },
  staff: { userName: env.SMOKE_STAFF_USER ?? env.BOOTSTRAP_STAFF_LOGIN, password: env.SMOKE_STAFF_PASSWORD ?? env.BOOTSTRAP_STAFF_PASSWORD },
}

async function login(page: Page, who: 'admin' | 'staff') {
  const account = accounts[who]
  test.skip(!account.userName || !account.password, `Thiếu thông tin đăng nhập ${who} (.env hoặc SMOKE_*)`)
  await page.goto('/')
  await page.getByLabel('Tên đăng nhập').fill(account.userName!)
  await page.getByLabel('Mật khẩu').fill(account.password!)
  await page.getByRole('button', { name: 'Đăng nhập' }).click()
  await expect(page.getByRole('heading', { name: 'Tổng quan' })).toBeVisible()
}

async function expectNoError(page: Page) {
  await expect(page.getByRole('alert')).toHaveCount(0)
}

test('Admin: mọi trang tải được với dữ liệu thật', async ({ page }) => {
  await login(page, 'admin')
  await expect(page.getByText('Doanh thu hôm nay')).toBeVisible()
  await expectNoError(page)

  const pages: Array<[string, string, string]> = [
    ['/orders', 'Đơn hàng', 'Mã đơn'],
    ['/products', 'Sản phẩm', 'SKU'],
    ['/categories', 'Danh mục', 'Tên'],
    ['/inventory', 'Tồn kho', 'Tồn'],
    ['/customers', 'Khách hàng', 'Điện thoại'],
    ['/users', 'Tài khoản', 'Tên đăng nhập'],
  ]
  for (const [path, heading, column] of pages) {
    await page.goto(path)
    await expect(page.getByRole('heading', { name: heading, exact: true })).toBeVisible()
    await expect(page.getByRole('columnheader', { name: column, exact: true })).toBeVisible()
    await expect(page.getByRole('row').nth(1)).toBeVisible()
    await expectNoError(page)
  }
  await page.goto('/products?search=DEMO')
  await expect(page.getByRole('cell', { name: 'DEMO-ORDER-ITEM' })).toBeVisible()
  await page.goto('/inventory?tab=movements')
  await expect(page.getByRole('row').nth(1)).toBeVisible()
  await expectNoError(page)
})

test('Admin: báo cáo khớp oracle của dữ liệu mẫu revenue-demo', async ({ page }) => {
  await login(page, 'admin')
  await page.goto('/reports')
  await page.getByLabel('Từ ngày (gồm)').fill('2026-01-31')
  await page.getByLabel('Đến ngày (không gồm)').fill('2026-02-03')
  const kpi = (label: string) => page.locator('[data-slot=card-header]', { has: page.getByText(label, { exact: true }) })
  await expect(kpi('Doanh thu')).toContainText('220')
  await expect(kpi('Đơn hoàn tất')).toContainText('2')
  const top = page.getByRole('row').filter({ hasText: 'REPORT-' })
  await expect(top.first()).toContainText('REPORT-A')
  await expect(top.first()).toContainText('Report A latest')
  await expect(top.nth(1)).toContainText('REPORT-B')
  await page.getByRole('tab', { name: 'Tháng' }).click()
  await expect(page.getByRole('cell', { name: '01/2026' })).toBeVisible()
  await expect(page.getByRole('cell', { name: '02/2026' })).toBeVisible()
  await expectNoError(page)
})

test('Staff: tạo đơn thật cho sản phẩm demo rồi hủy, tồn kho trở về như cũ', async ({ page }) => {
  await login(page, 'staff')
  const nav = page.getByRole('navigation', { name: 'Điều hướng chính' })
  await expect(nav.getByRole('link', { name: 'Báo cáo' })).toHaveCount(0)
  await expect(nav.getByRole('link', { name: 'Tài khoản' })).toHaveCount(0)

  const stockOf = async () => {
    await page.goto('/inventory?search=DEMO-ORDER-ITEM')
    const row = page.getByRole('row').filter({ hasText: 'DEMO-ORDER-ITEM' })
    await expect(row).toBeVisible()
    return Number((await row.getByRole('cell').nth(2).innerText()).replace(/\D/g, ''))
  }
  const before = await stockOf()
  test.skip(before < 1, 'DEMO-ORDER-ITEM đã hết hàng; không tạo đơn để tránh đổi dữ liệu thật')

  await page.goto('/orders?new=1')
  const dialog = page.getByRole('dialog', { name: 'Tạo đơn hàng' })
  const customer = dialog.getByRole('combobox', { name: 'Khách hàng' })
  await customer.fill('Demo order customer')
  await expect(dialog.getByRole('option', { name: /Demo order customer/ }).first()).toBeVisible()
  await customer.press('Enter')
  const product = dialog.getByRole('combobox', { name: 'Thêm sản phẩm' })
  await product.fill('DEMO-ORDER-ITEM')
  await expect(dialog.getByRole('option', { name: /DEMO-ORDER-ITEM/ })).toBeVisible()
  await product.press('Enter')
  await dialog.getByRole('button', { name: 'Tạo đơn' }).click()

  await expect(page.getByRole('heading', { name: /^Đơn #\d+$/ })).toBeVisible()
  const orderId = page.url().split('/').pop()
  const reason = `Smoke test giao diện ${orderId}`
  let cancelled = false
  const cancel = async (reason: string) => {
    await page.goto(`/orders/${orderId}`)
    await page.getByRole('button', { name: 'Hủy đơn' }).click()
    const confirm = page.getByRole('dialog', { name: 'Hủy đơn?' })
    await confirm.getByLabel('Lý do (tùy chọn)').fill(reason)
    await confirm.getByRole('button', { name: 'Hủy đơn' }).click()
    await expect(page.getByText('Đã hủy', { exact: true })).toBeVisible()
    cancelled = true
  }
  try {
    await expect(page.getByText('Chờ xử lý', { exact: true })).toBeVisible()
    await expect(page.getByRole('cell', { name: 'DEMO-ORDER-ITEM' })).toBeVisible()
    await expect(page.getByText('Demo order customer')).toBeVisible()
    expect(await stockOf()).toBe(before - 1)
    await cancel(reason)
    expect(await stockOf()).toBe(before)
  } finally {
    // Never leave a real Pending order behind if an assertion above failed.
    if (!cancelled) await cancel('Dọn đơn smoke test bị lỗi giữa chừng')
  }

  await page.goto('/inventory?tab=movements')
  await expect(page.getByRole('row').filter({ hasText: reason })).toHaveCount(1)
  await expect(page.getByRole('row').filter({ hasText: 'Hoàn do hủy đơn' }).first()).toContainText('DEMO-ORDER-ITEM')
})
