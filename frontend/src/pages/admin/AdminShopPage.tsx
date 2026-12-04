import { useCallback, useEffect, useState } from 'react'
import {
  adminFailure,
  cancelAdminShopOrder,
  createAdminShopProduct,
  deleteAdminShopProduct,
  fulfillAdminShopOrder,
  getAdminShopOrders,
  getAdminShopProducts,
  refusalMessage,
  shopProductErrors,
  updateAdminShopProduct,
  type AdminShopOrder,
  type AdminShopProduct,
  type AdminShopProductInput,
} from '../../api/admin'
import ImagePicker from '../../components/admin/ImagePicker'
import { useAdmin } from './adminContext'

const EMPTY_FORM: AdminShopProductInput = {
  name: '',
  description: '',
  category: 'Geyim',
  priceCoins: 100,
  stockQuantity: 20,
  imageUrl: null,
  requiresSize: false,
  availableSizes: 'S,M,L,XL',
  isActive: true,
  displayOrder: 50,
}

const ORDER_STATUS_LABEL: Record<AdminShopOrder['status'], { text: string; cls: string }> = {
  pending: { text: 'Gözləyir', cls: 'bg-sun/15 text-sun ring-sun/40' },
  fulfilled: { text: 'Təhvil verilib', cls: 'bg-ok/15 text-ok ring-ok/40' },
  cancelled: { text: 'Ləğv edilib', cls: 'bg-bad/15 text-bad ring-bad/40' },
}

export default function AdminShopPage() {
  const { onSignedOut } = useAdmin()
  const [tab, setTab] = useState<'products' | 'orders'>('products')
  const [products, setProducts] = useState<AdminShopProduct[] | null>(null)
  const [orders, setOrders] = useState<AdminShopOrder[] | null>(null)
  const [orderStatusFilter, setOrderStatusFilter] = useState<string>('')
  const [orderSearch, setOrderSearch] = useState('')
  const [notice, setNotice] = useState<{ tone: 'ok' | 'bad'; text: string } | null>(null)

  const [editing, setEditing] = useState<AdminShopProduct | 'new' | null>(null)
  const [form, setForm] = useState<AdminShopProductInput>(EMPTY_FORM)
  const [unlimitedStock, setUnlimitedStock] = useState(false)
  const [errors, setErrors] = useState<Record<string, string[]>>({})
  const [saving, setSaving] = useState(false)
  const [busyOrderId, setBusyOrderId] = useState<number | null>(null)

  const handleFailure = useCallback((err: unknown, fallback: string) => {
    const kind = adminFailure(err)
    if (kind === 'signed-out' || kind === 'not-an-admin') {
      onSignedOut()
      return
    }
    setNotice({ tone: 'bad', text: refusalMessage(err) ?? fallback })
  }, [onSignedOut])

  const loadProducts = useCallback(async (signal?: AbortSignal) => {
    try {
      setProducts(await getAdminShopProducts(signal))
    } catch (err) {
      if (!signal?.aborted) handleFailure(err, 'Məhsulları yükləmək alınmadı.')
    }
  }, [handleFailure])

  const loadOrders = useCallback(async (signal?: AbortSignal) => {
    try {
      setOrders(await getAdminShopOrders(orderStatusFilter, orderSearch, signal))
    } catch (err) {
      if (!signal?.aborted) handleFailure(err, 'Sifarişləri yükləmək alınmadı.')
    }
  }, [handleFailure, orderStatusFilter, orderSearch])

  useEffect(() => {
    const controller = new AbortController()
    void loadProducts(controller.signal)
    return () => controller.abort()
  }, [loadProducts])

  useEffect(() => {
    const controller = new AbortController()
    void loadOrders(controller.signal)
    return () => controller.abort()
  }, [loadOrders])

  function openNew() {
    setEditing('new')
    setForm(EMPTY_FORM)
    setUnlimitedStock(false)
    setErrors({})
  }

  function openEdit(product: AdminShopProduct) {
    setEditing(product)
    setForm({
      name: product.name,
      description: product.description,
      category: product.category,
      priceCoins: product.priceCoins,
      stockQuantity: product.stockQuantity,
      imageUrl: product.imageUrl,
      requiresSize: product.requiresSize,
      availableSizes: product.availableSizes.join(','),
      isActive: product.isActive,
      displayOrder: product.displayOrder,
    })
    setUnlimitedStock(product.stockQuantity === null)
    setErrors({})
  }

  async function saveProduct(event: React.FormEvent) {
    event.preventDefault()
    setSaving(true)
    setErrors({})
    setNotice(null)
    const payload: AdminShopProductInput = {
      ...form,
      stockQuantity: unlimitedStock ? null : Math.max(0, Number(form.stockQuantity ?? 0)),
    }
    try {
      if (editing === 'new') {
        const created = await createAdminShopProduct(payload)
        setNotice({ tone: 'ok', text: `Məhsul əlavə edildi: ${created.name}` })
      } else if (editing) {
        const updated = await updateAdminShopProduct(editing.id, payload)
        setNotice({ tone: 'ok', text: `Məhsul yeniləndi: ${updated.name}` })
      }
      setEditing(null)
      await loadProducts()
    } catch (err) {
      const fieldErrs = shopProductErrors(err)
      if (fieldErrs) setErrors(fieldErrs)
      else handleFailure(err, 'Məhsulu yadda saxlamaq alınmadı.')
    } finally {
      setSaving(false)
    }
  }

  async function removeProduct(product: AdminShopProduct) {
    if (!window.confirm(`"${product.name}" məhsulunu silmək / deaktiv etmək istəyirsiniz?`)) return
    setNotice(null)
    try {
      await deleteAdminShopProduct(product.id)
      setNotice({ tone: 'ok', text: `"${product.name}" silindi və ya arxivləndi.` })
      await loadProducts()
    } catch (err) {
      handleFailure(err, 'Əməliyyat alınmadı.')
    }
  }

  async function handleFulfill(order: AdminShopOrder) {
    setBusyOrderId(order.id)
    setNotice(null)
    try {
      await fulfillAdminShopOrder(order.id)
      setNotice({ tone: 'ok', text: `${order.orderCode} təhvil verildi.` })
      await Promise.all([loadOrders(), loadProducts()])
    } catch (err) {
      handleFailure(err, 'Sifarişi təsdiqləmək alınmadı.')
    } finally {
      setBusyOrderId(null)
    }
  }

  async function handleCancel(order: AdminShopOrder) {
    if (!window.confirm(`${order.orderCode} sifarişini ləğv edib ${order.totalCoins} koini geri qaytarmaq istəyirsiniz?`)) return
    setBusyOrderId(order.id)
    setNotice(null)
    try {
      await cancelAdminShopOrder(order.id)
      setNotice({ tone: 'ok', text: `${order.orderCode} ləğv edildi və ${order.totalCoins} koin geri qaytarıldı.` })
      await Promise.all([loadOrders(), loadProducts()])
    } catch (err) {
      handleFailure(err, 'Sifarişi ləğv etmək alınmadı.')
    } finally {
      setBusyOrderId(null)
    }
  }

  const pendingCount = orders?.filter((o) => o.status === 'pending').length ?? 0

  return (
    <section className="card rounded-3xl px-6 py-6 max-sm:px-3" aria-labelledby="admin-shop-title">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div>
          <h1 id="admin-shop-title" className="font-display text-2xl font-bold">Koin Mağazası</h1>
          <p className="mt-1 text-sm text-fg-2">Məhsulları (mayka, qələm və s.) idarə edin və oyunçuların sifarişlərini təhvil verin.</p>
        </div>
        <div className="flex flex-wrap gap-2">
          <button
            type="button"
            onClick={() => setTab('products')}
            className={`rounded-xl px-4 py-2 text-sm font-bold ring-1 ${tab === 'products' ? 'bg-brand text-white ring-brand' : 'bg-white/[0.04] text-fg-2 ring-white/10'}`}
          >
            Məhsullar ({products?.length ?? 0})
          </button>
          <button
            type="button"
            onClick={() => setTab('orders')}
            className={`rounded-xl px-4 py-2 text-sm font-bold ring-1 ${tab === 'orders' ? 'bg-brand text-white ring-brand' : 'bg-white/[0.04] text-fg-2 ring-white/10'}`}
          >
            Sifarişlər {pendingCount > 0 ? `(${pendingCount} gözləyir)` : ''}
          </button>
          {tab === 'products' && (
            <button type="button" onClick={openNew} className="btn btn-primary min-h-10 px-4 text-sm" data-testid="admin-shop-add">
              + Yeni məhsul
            </button>
          )}
        </div>
      </div>

      {notice && (
        <p
          role={notice.tone === 'bad' ? 'alert' : 'status'}
          className={`mt-4 rounded-2xl px-4 py-3 text-sm font-semibold ring-1 ${
            notice.tone === 'bad' ? 'bg-bad/10 text-fg ring-bad/40' : 'bg-ok/10 text-fg ring-ok/30'
          }`}
        >
          {notice.text}
        </p>
      )}

      {editing && (
        <form onSubmit={(e) => void saveProduct(e)} className="mt-6 rounded-2xl bg-white/[0.04] p-5 ring-1 ring-white/15" data-testid="admin-shop-form">
          <h2 className="font-display text-lg font-bold">{editing === 'new' ? 'Yeni məhsul' : `Məhsulu redaktə et: ${editing.name}`}</h2>
          <div className="mt-4 grid gap-4 sm:grid-cols-2">
            <div>
              <label htmlFor="prod-name" className="block text-xs font-bold uppercase tracking-wider text-fg-3">Ad</label>
              <input id="prod-name" className="field mt-1 min-h-11 w-full rounded-xl px-3" value={form.name}
                onChange={(e) => setForm({ ...form, name: e.target.value })} />
              {errors.name?.map((m) => <p key={m} className="mt-1 text-xs font-semibold text-bad">{m}</p>)}
            </div>
            <div>
              <label htmlFor="prod-category" className="block text-xs font-bold uppercase tracking-wider text-fg-3">Kateqoriya</label>
              <input id="prod-category" className="field mt-1 min-h-11 w-full rounded-xl px-3" value={form.category}
                placeholder="Geyim, Dəftərxana, Aksesuar, Kitab"
                onChange={(e) => setForm({ ...form, category: e.target.value })} />
            </div>
            <div>
              <label htmlFor="prod-price" className="block text-xs font-bold uppercase tracking-wider text-fg-3">Qiymət (koin)</label>
              <input id="prod-price" type="number" min={1} max={100000} className="field mt-1 min-h-11 w-full rounded-xl px-3"
                value={form.priceCoins} onChange={(e) => setForm({ ...form, priceCoins: Number(e.target.value) || 0 })} />
              {errors.priceCoins?.map((m) => <p key={m} className="mt-1 text-xs font-semibold text-bad">{m}</p>)}
            </div>
            <div>
              <label htmlFor="prod-stock" className="block text-xs font-bold uppercase tracking-wider text-fg-3">Anbar sayı</label>
              <div className="mt-1 flex items-center gap-3">
                <input id="prod-stock" type="number" min={0} disabled={unlimitedStock}
                  className="field min-h-11 flex-1 rounded-xl px-3 disabled:opacity-40"
                  value={unlimitedStock ? '' : (form.stockQuantity ?? 0)}
                  onChange={(e) => setForm({ ...form, stockQuantity: Number(e.target.value) || 0 })} />
                <label className="flex shrink-0 items-center gap-1.5 text-xs font-bold text-fg-2">
                  <input type="checkbox" checked={unlimitedStock} onChange={(e) => setUnlimitedStock(e.target.checked)} />
                  Limitsiz
                </label>
              </div>
            </div>
          </div>

          <div className="mt-4">
            <label htmlFor="prod-desc" className="block text-xs font-bold uppercase tracking-wider text-fg-3">Təsvir</label>
            <textarea id="prod-desc" rows={2} className="field mt-1 w-full rounded-xl px-3 py-2 text-sm" value={form.description}
              onChange={(e) => setForm({ ...form, description: e.target.value })} />
          </div>

          <div className="mt-4 grid gap-4 sm:grid-cols-2">
            <div className="rounded-xl bg-white/[0.03] p-3 ring-1 ring-white/10">
              <label className="flex items-center gap-2 text-sm font-bold text-fg">
                <input type="checkbox" checked={form.requiresSize}
                  onChange={(e) => setForm({ ...form, requiresSize: e.target.checked })} />
                Ölçü seçimi tələb olunur (məs. maykalar üçün)
              </label>
              {form.requiresSize && (
                <input className="field mt-2 min-h-10 w-full rounded-xl px-3 text-sm" value={form.availableSizes}
                  placeholder="S,M,L,XL" onChange={(e) => setForm({ ...form, availableSizes: e.target.value })} />
              )}
              {errors.availableSizes?.map((m) => <p key={m} className="mt-1 text-xs font-semibold text-bad">{m}</p>)}
            </div>

            <div className="grid grid-cols-2 gap-3">
              <div>
                <label htmlFor="prod-order" className="block text-xs font-bold uppercase tracking-wider text-fg-3">Sıra</label>
                <input id="prod-order" type="number" className="field mt-1 min-h-11 w-full rounded-xl px-3"
                  value={form.displayOrder} onChange={(e) => setForm({ ...form, displayOrder: Number(e.target.value) || 0 })} />
              </div>
              <label className="mt-6 flex items-center gap-2 text-sm font-bold text-fg">
                <input type="checkbox" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} />
                Satışda aktivdir
              </label>
            </div>
          </div>

          <div className="mt-4">
            <p className="mb-1.5 text-xs font-bold uppercase tracking-wider text-fg-3">Məhsul şəkli</p>
            <ImagePicker
              kind="product"
              value={form.imageUrl ?? ''}
              onChange={(url) => setForm({ ...form, imageUrl: url || null })}
              onSignedOut={onSignedOut}
              invalid={Boolean(errors.imageUrl)}
            />
          </div>

          <div className="mt-5 flex gap-3">
            <button type="submit" disabled={saving} className="btn btn-primary min-h-11 px-6 text-sm" data-testid="admin-shop-save">
              {saving ? 'Yadda saxlanılır…' : 'Yadda saxla'}
            </button>
            <button type="button" onClick={() => setEditing(null)} className="btn btn-secondary min-h-11 px-5 text-sm">
              Ləğv et
            </button>
          </div>
        </form>
      )}

      {tab === 'products' && (
        <div className="mt-6">
          {!products ? (
            <p className="text-fg-2">Yüklənir…</p>
          ) : products.length === 0 ? (
            <p className="text-fg-2">Hələ məhsul əlavə edilməyib.</p>
          ) : (
            <ul className="grid gap-4 md:grid-cols-2" data-testid="admin-shop-products">
              {products.map((p) => (
                <li key={p.id} className={`flex gap-4 rounded-2xl p-4 ring-1 ${p.isActive ? 'bg-white/[0.04] ring-white/10' : 'bg-white/[0.02] opacity-70 ring-white/5'}`}>
                  <div className="size-20 shrink-0 overflow-hidden rounded-xl bg-ink-950 ring-1 ring-white/10">
                    {p.imageUrl ? (
                      <img src={p.imageUrl} alt={p.name} className="h-full w-full object-cover" />
                    ) : (
                      <span className="grid h-full w-full place-items-center text-2xl">🎁</span>
                    )}
                  </div>
                  <div className="min-w-0 flex-1">
                    <div className="flex items-start justify-between gap-2">
                      <h3 className="truncate font-display text-base font-bold text-fg">{p.name}</h3>
                      <span className="shrink-0 rounded-full bg-sun/15 px-2.5 py-0.5 text-xs font-extrabold tabular-nums text-sun ring-1 ring-sun/30">
                        {p.priceCoins} koin
                      </span>
                    </div>
                    <p className="mt-0.5 text-xs text-fg-3">
                      {p.category} · {p.stockQuantity === null ? 'Limitsiz stok' : `Qalıq: ${p.stockQuantity}`} · Sifariş: {p.totalOrders} ({p.pendingOrders} gözləyir)
                    </p>
                    <div className="mt-3 flex flex-wrap gap-2">
                      <button type="button" onClick={() => openEdit(p)} className="btn btn-secondary min-h-9 px-3 text-xs">
                        Redaktə et
                      </button>
                      <button type="button" onClick={() => void removeProduct(p)} className="btn btn-secondary min-h-9 px-3 text-xs text-bad">
                        {p.totalOrders > 0 ? 'Arxivlə' : 'Sil'}
                      </button>
                    </div>
                  </div>
                </li>
              ))}
            </ul>
          )}
        </div>
      )}

      {tab === 'orders' && (
        <div className="mt-6">
          <div className="flex flex-wrap gap-3">
            <select
              value={orderStatusFilter}
              onChange={(e) => setOrderStatusFilter(e.target.value)}
              className="field min-h-10 rounded-xl px-3 text-sm"
            >
              <option value="">Bütün statuslar</option>
              <option value="pending">Gözləyir</option>
              <option value="fulfilled">Təhvil verilib</option>
              <option value="cancelled">Ləğv edilib</option>
            </select>
            <input
              type="search"
              value={orderSearch}
              onChange={(e) => setOrderSearch(e.target.value)}
              placeholder="Kod (KTB-...), ad və ya məhsul axtar…"
              className="field min-h-10 flex-1 rounded-xl px-3 text-sm"
            />
          </div>

          {!orders ? (
            <p className="mt-5 text-fg-2">Sifarişlər yüklənir…</p>
          ) : orders.length === 0 ? (
            <p className="mt-5 text-fg-2">Uyğun sifariş tapılmadı.</p>
          ) : (
            <ul className="mt-4 flex flex-col gap-3" data-testid="admin-shop-orders">
              {orders.map((o) => {
                const st = ORDER_STATUS_LABEL[o.status]
                return (
                  <li key={o.id} className="flex flex-wrap items-center justify-between gap-4 rounded-2xl bg-white/[0.04] px-4 py-3.5 ring-1 ring-white/10">
                    <div className="min-w-0">
                      <div className="flex flex-wrap items-center gap-2">
                        <span className="rounded-lg bg-sun/15 px-2.5 py-0.5 font-mono text-sm font-extrabold text-sun ring-1 ring-sun/30">
                          {o.orderCode}
                        </span>
                        <span className={`rounded-full px-2.5 py-0.5 text-xs font-bold ring-1 ${st.cls}`}>{st.text}</span>
                      </div>
                      <p className="mt-1 font-display text-base font-bold text-fg">
                        {o.productName} {o.quantity > 1 ? `×${o.quantity}` : ''}
                        {o.selectedSize ? ` · Ölçü: ${o.selectedSize}` : ''} · <span className="text-sun">{o.totalCoins} koin</span>
                      </p>
                      <p className="text-xs text-fg-2">
                        {o.participantName} ({o.participantContact})
                        {o.note ? ` · Qeyd: ${o.note}` : ''}
                      </p>
                    </div>

                    {o.status === 'pending' && (
                      <div className="flex flex-wrap gap-2">
                        <button
                          type="button"
                          disabled={busyOrderId === o.id}
                          onClick={() => void handleFulfill(o)}
                          className="btn btn-primary min-h-9 px-3.5 text-xs"
                        >
                          Təhvil verildi
                        </button>
                        <button
                          type="button"
                          disabled={busyOrderId === o.id}
                          onClick={() => void handleCancel(o)}
                          className="btn btn-secondary min-h-9 px-3.5 text-xs text-bad"
                        >
                          Ləğv et (koini qaytar)
                        </button>
                      </div>
                    )}
                  </li>
                )
              })}
            </ul>
          )}
        </div>
      )}
    </section>
  )
}
