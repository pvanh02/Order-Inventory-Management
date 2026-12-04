import { Search } from 'lucide-react'
import { useId, useState, type KeyboardEvent, type ReactNode } from 'react'
import { Label } from '@/components/ui/label'
import { Input } from '@/components/ui/input'
import { useDebounced, usePaged } from '@/lib/hooks'
import { cn } from '@/lib/utils'

/**
 * Searchable single-pick combobox (WAI-ARIA combobox + listbox pattern) backed by a paged API list.
 * Arrow keys move, Enter picks, Escape clears.
 */
export function Combobox<T extends { id: number }>({ id, label, placeholder, resource, path, sort = 'name', render, onPick, exclude = [] }: {
  id: string; label: string; placeholder: string; resource: string; path: string; sort?: string
  render: (item: T) => ReactNode; onPick: (item: T) => void; exclude?: number[]
}) {
  const listId = useId()
  const [search, setSearch] = useState('')
  const [active, setActive] = useState(0)
  const term = useDebounced(search.trim())
  const list = usePaged<T>(resource, path, { page: 1, pageSize: 8, search: term, sort }, term.length > 0)
  const items = list.data?.items.filter((item) => !exclude.includes(item.id)) ?? []
  const open = search.trim().length > 0
  const index = Math.min(active, Math.max(0, items.length - 1))

  const pick = (item: T) => { onPick(item); setSearch(''); setActive(0) }
  const onKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
    if (event.key === 'ArrowDown') { event.preventDefault(); setActive((i) => Math.min(i + 1, items.length - 1)) }
    else if (event.key === 'ArrowUp') { event.preventDefault(); setActive((i) => Math.max(i - 1, 0)) }
    else if (event.key === 'Enter') { event.preventDefault(); if (open && items[index]) pick(items[index]) }
    else if (event.key === 'Escape' && search) { event.preventDefault(); event.stopPropagation(); setSearch('') }
  }

  return (
    <div className="grid gap-1.5">
      <Label htmlFor={id}>{label}</Label>
      <div className="relative">
        <Search className="pointer-events-none absolute top-2.5 left-3 size-4 text-muted-foreground" />
        <Input
          id={id}
          role="combobox"
          aria-expanded={open}
          aria-controls={listId}
          aria-autocomplete="list"
          aria-activedescendant={open && items[index] ? `${listId}-${items[index].id}` : undefined}
          className="pl-9"
          placeholder={placeholder}
          autoComplete="off"
          value={search}
          onChange={(e) => { setSearch(e.target.value); setActive(0) }}
          onKeyDown={onKeyDown}
        />
      </div>
      {open && (
        <ul id={listId} role="listbox" aria-label={label} className="max-h-56 overflow-y-auto rounded-md border bg-card py-1 shadow-xs">
          {items.length === 0 && <li role="presentation" className="px-3 py-2 text-sm text-muted-foreground">{list.isFetching || term !== search.trim() ? 'Đang tìm…' : 'Không có kết quả.'}</li>}
          {items.map((item, i) => (
            <li
              key={item.id}
              id={`${listId}-${item.id}`}
              role="option"
              aria-selected={i === index}
              className={cn('flex min-h-10 cursor-pointer items-center justify-between gap-3 px-3 py-2 text-sm', i === index && 'bg-accent text-accent-foreground')}
              onMouseDown={(e) => e.preventDefault()}
              onMouseEnter={() => setActive(i)}
              onClick={() => pick(item)}
            >
              {render(item)}
            </li>
          ))}
        </ul>
      )}
      <span role="status" className="sr-only">{open && !list.isFetching ? `${items.length} kết quả` : ''}</span>
    </div>
  )
}
