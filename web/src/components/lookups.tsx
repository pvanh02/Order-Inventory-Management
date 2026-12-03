import { NativeSelect } from '@/components/ui/input'
import { useCategories } from '@/lib/hooks'

export function CategorySelect({ value, onChange, id, allowAll, required }: { value: string; onChange: (value: string) => void; id: string; allowAll?: boolean; required?: boolean }) {
  const { data } = useCategories()
  return (
    <NativeSelect id={id} value={value} required={required} onChange={(e) => onChange(e.target.value)}>
      <option value="">{allowAll ? 'Tất cả danh mục' : 'Chọn danh mục…'}</option>
      {data?.items.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
    </NativeSelect>
  )
}
