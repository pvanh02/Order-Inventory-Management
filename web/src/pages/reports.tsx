import { useState } from 'react'
import { ErrorAlert, Field, PageHeader } from '@/components/common'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Input, NativeSelect } from '@/components/ui/input'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { Tabs, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { formatMoney, formatNumber, isoDate } from '@/lib/format'
import { useGet } from '@/lib/hooks'
import type { RevenueBucket, RevenueReport, TopProductsReport } from '@/lib/types'

const addDays = (date: Date, days: number) => new Date(date.getFullYear(), date.getMonth(), date.getDate() + days)

function presets() {
  const today = new Date()
  const tomorrow = addDays(today, 1)
  return [
    { label: '7 ngày', from: addDays(tomorrow, -7), to: tomorrow },
    { label: '30 ngày', from: addDays(tomorrow, -30), to: tomorrow },
    { label: 'Tháng này', from: new Date(today.getFullYear(), today.getMonth(), 1), to: tomorrow },
    { label: 'Năm nay', from: new Date(today.getFullYear(), 0, 1), to: tomorrow },
  ]
}

function periodLabel(period: string, monthly: boolean) {
  const [y, m, d] = period.split('-')
  return monthly ? `${m}/${y}` : `${d}/${m}`
}

function RevenueChart({ items, monthly }: { items: RevenueBucket[]; monthly: boolean }) {
  const max = Math.max(1, ...items.map((i) => i.revenue))
  const showEvery = Math.ceil(items.length / 16)
  return (
    <div className="flex h-56 items-end gap-[2px] border-b pb-px" role="img" aria-label="Biểu đồ doanh thu theo kỳ; số liệu chi tiết ở bảng bên dưới">
      {items.map((item, index) => (
        <div key={item.period} className="group relative flex h-full min-w-0 flex-1 flex-col justify-end">
          <div
            className="w-full rounded-t-sm bg-primary/85 transition-colors group-hover:bg-primary"
            style={{ height: item.revenue ? `${Math.max(2, (item.revenue / max) * 100)}%` : '0' }}
          />
          <div className="pointer-events-none absolute bottom-full left-1/2 z-10 mb-1 hidden -translate-x-1/2 rounded-md border bg-popover px-2 py-1 text-xs whitespace-nowrap shadow-md group-hover:block">
            <p className="font-medium">{periodLabel(item.period, monthly)}</p>
            <p className="tabular">{formatMoney(item.revenue)} · {item.orderCount} đơn</p>
          </div>
          <span className="absolute top-full mt-1 w-full text-center text-[10px] text-muted-foreground tabular">{index % showEvery === 0 ? periodLabel(item.period, monthly) : ''}</span>
        </div>
      ))}
    </div>
  )
}

export function ReportsPage() {
  const initial = presets()[1]
  const [fromDate, setFromDate] = useState(isoDate(initial.from))
  const [toDate, setToDate] = useState(isoDate(initial.to))
  const [granularity, setGranularity] = useState<'daily' | 'monthly'>('daily')
  const [topN, setTopN] = useState('10')
  const valid = fromDate && toDate && fromDate < toDate
  const range = { fromDate, toDate }
  const revenue = useGet<RevenueReport>('reports', `/reports/revenue/${granularity}`, range, !!valid)
  const top = useGet<TopProductsReport>('reports', '/reports/top-products', { ...range, topN }, !!valid)
  const monthly = granularity === 'monthly'

  return (
    <>
      <PageHeader title="Báo cáo doanh thu" description="Chỉ tính đơn Hoàn tất theo thời điểm hoàn tất, giờ Việt Nam (UTC+7), VND." />
      <Card className="mb-6">
        <CardContent className="flex flex-wrap items-end gap-4">
          <Field label="Từ ngày (gồm)" htmlFor="r-from"><Input id="r-from" type="date" className="w-44" value={fromDate} onChange={(e) => setFromDate(e.target.value)} /></Field>
          <Field label="Đến ngày (không gồm)" htmlFor="r-to"><Input id="r-to" type="date" className="w-44" value={toDate} onChange={(e) => setToDate(e.target.value)} /></Field>
          <div className="flex flex-wrap gap-2">
            {presets().map((p) => (
              <Button key={p.label} variant="outline" size="sm" onClick={() => { setFromDate(isoDate(p.from)); setToDate(isoDate(p.to)) }}>{p.label}</Button>
            ))}
          </div>
          {!valid && <p className="text-sm text-destructive">Ngày bắt đầu phải trước ngày kết thúc.</p>}
        </CardContent>
      </Card>

      <ErrorAlert error={revenue.error ?? top.error} />

      <div className="mb-6 grid gap-4 sm:grid-cols-3">
        <Card><CardHeader><CardDescription>Doanh thu</CardDescription><CardTitle className="tabular text-2xl">{revenue.data ? formatMoney(revenue.data.totalRevenue) : '—'}</CardTitle></CardHeader><CardContent /></Card>
        <Card><CardHeader><CardDescription>Đơn hoàn tất</CardDescription><CardTitle className="tabular text-2xl">{revenue.data ? formatNumber(revenue.data.orderCount) : '—'}</CardTitle></CardHeader><CardContent /></Card>
        <Card><CardHeader><CardDescription>Giá trị trung bình / đơn</CardDescription><CardTitle className="tabular text-2xl">{revenue.data?.orderCount ? formatMoney(Math.round(revenue.data.totalRevenue / revenue.data.orderCount)) : '—'}</CardTitle></CardHeader><CardContent /></Card>
      </div>

      <div className="grid gap-6 xl:grid-cols-[1fr_26rem]">
        <Card>
          <CardHeader className="flex-row flex-wrap items-center justify-between">
            <CardTitle>Doanh thu theo {monthly ? 'tháng' : 'ngày'}</CardTitle>
            <Tabs value={granularity} onValueChange={(v) => setGranularity(v as 'daily' | 'monthly')}>
              <TabsList><TabsTrigger value="daily">Ngày</TabsTrigger><TabsTrigger value="monthly">Tháng</TabsTrigger></TabsList>
            </Tabs>
          </CardHeader>
          <CardContent className="space-y-8">
            {revenue.data && <RevenueChart items={revenue.data.items} monthly={monthly} />}
            <div className="max-h-72 overflow-y-auto rounded-lg border">
              <Table>
                <TableHeader><TableRow><TableHead>Kỳ</TableHead><TableHead className="text-right">Số đơn</TableHead><TableHead className="text-right">Doanh thu</TableHead></TableRow></TableHeader>
                <TableBody>
                  {revenue.data?.items.map((b) => (
                    <TableRow key={b.period}>
                      <TableCell className="tabular">{monthly ? periodLabel(b.period, true) : new Date(`${b.period}T00:00:00`).toLocaleDateString('vi-VN')}</TableCell>
                      <TableCell className="tabular text-right">{formatNumber(b.orderCount)}</TableCell>
                      <TableCell className="tabular text-right">{formatMoney(b.revenue)}</TableCell>
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
            </div>
          </CardContent>
        </Card>

        <Card>
          <CardHeader className="flex-row items-center justify-between">
            <div><CardTitle>Sản phẩm bán chạy</CardTitle><CardDescription>Theo số lượng, rồi doanh thu</CardDescription></div>
            <NativeSelect aria-label="Số sản phẩm" className="w-24" value={topN} onChange={(e) => setTopN(e.target.value)}>
              {['5', '10', '20', '50', '100'].map((n) => <option key={n} value={n}>Top {n}</option>)}
            </NativeSelect>
          </CardHeader>
          <CardContent className="px-0 pb-0">
            <Table>
              <TableHeader><TableRow><TableHead>#</TableHead><TableHead>Sản phẩm</TableHead><TableHead className="text-right">SL</TableHead><TableHead className="text-right">Doanh thu</TableHead></TableRow></TableHeader>
              <TableBody>
                {!top.data?.items.length ? (
                  <TableRow className="hover:bg-transparent"><TableCell colSpan={4} className="h-24 text-center text-muted-foreground">{top.isLoading ? 'Đang tải…' : 'Chưa có đơn hoàn tất trong khoảng này.'}</TableCell></TableRow>
                ) : top.data.items.map((p, i) => (
                  <TableRow key={p.productId}>
                    <TableCell className="tabular text-muted-foreground">{i + 1}</TableCell>
                    <TableCell className="max-w-48 truncate"><span className="font-mono text-xs">{p.sku}</span><br /><span className="text-muted-foreground">{p.name}</span></TableCell>
                    <TableCell className="tabular text-right font-medium">{formatNumber(p.quantity)}</TableCell>
                    <TableCell className="tabular text-right">{formatMoney(p.revenue)}</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </CardContent>
        </Card>
      </div>
    </>
  )
}
