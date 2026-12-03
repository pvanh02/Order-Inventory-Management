import { keepPreviousData, useMutation, useQueries, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { useSearchParams } from 'react-router'
import { api } from './api'
import type { Category, Customer, Paged } from './types'

type Query = Record<string, string | number | boolean | null | undefined>

/** Paged list read; the first query-key segment is the resource used for invalidation. */
export function usePaged<T>(resource: string, path: string, query: Query, enabled = true) {
  return useQuery({
    queryKey: [resource, path, query],
    queryFn: () => api<Paged<T>>(path, { query }),
    placeholderData: keepPreviousData,
    enabled,
  })
}

export function useGet<T>(resource: string, path: string, query?: Query, enabled = true) {
  return useQuery({ queryKey: [resource, path, query], queryFn: () => api<T>(path, { query }), enabled })
}

/** Mutation that refreshes the listed resources after success. */
export function useAction<TInput, TResult = unknown>(run: (input: TInput) => Promise<TResult>, resources: string[]) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: run,
    onSuccess: () => Promise.all(resources.map((resource) => client.invalidateQueries({ queryKey: [resource] }))),
  })
}

export function useDebounced<T>(value: T, delay = 300) {
  const [current, setCurrent] = useState(value)
  useEffect(() => {
    const timer = setTimeout(() => setCurrent(value), delay)
    return () => clearTimeout(timer)
  }, [value, delay])
  return current
}

// The API caps page size at 100; enough for a small shop's category list.
export function useCategories() {
  return usePaged<Category>('categories', '/categories', { page: 1, pageSize: 100, sort: 'name' })
}

export function useCategoryNames() {
  const { data } = useCategories()
  return new Map(data?.items.map((c) => [c.id, c.name]))
}

/**
 * List filters kept in the URL query string so links can be shared and Back restores them.
 * Changing any non-page key resets `page` to 1.
 */
export function useUrlFilters<T extends Record<string, string>>(defaults: T) {
  const [params, setParams] = useSearchParams()
  const values = Object.fromEntries(Object.keys(defaults).map((key) => [key, params.get(key) ?? defaults[key]])) as T
  const page = Math.max(1, Number(params.get('page')) || 1)
  const update = (changes: Partial<T> & { page?: number }) => {
    setParams((current) => {
      const next = new URLSearchParams(current)
      for (const [key, value] of Object.entries(changes)) {
        const text = value === undefined || value === null ? '' : String(value)
        if (text === '' || text === (key === 'page' ? '1' : defaults[key])) next.delete(key)
        else next.set(key, text)
      }
      if (!('page' in changes)) next.delete('page')
      return next
    }, { replace: true })
  }
  return { values, page, set: (key: keyof T, value: string) => update({ [key]: value } as Partial<T>), setPage: (p: number) => update({ page: p } as Partial<T> & { page: number }) }
}

/**
 * Customer names for the ids on screen. The order list API returns only CustomerId, so this looks
 * each one up (cached); deleted customers answer 404 and stay as "#id".
 */
export function useCustomerNames(ids: number[]) {
  const unique = [...new Set(ids)]
  const results = useQueries({
    queries: unique.map((id) => ({
      queryKey: ['customers', `/customers/${id}`, undefined],
      queryFn: () => api<Customer>(`/customers/${id}`),
      staleTime: 60_000,
    })),
  })
  return new Map(unique.flatMap((id, i) => (results[i].data ? [[id, results[i].data.name] as const] : [])))
}
