import { useCallback, useEffect, useMemo, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { isAxiosError } from 'axios'
import GameShowShell from '../components/home/GameShowShell'
import { PRIMARY_CTA, SECONDARY_CTA } from '../components/home/gameShowClasses'
import { useSignIn } from '../game/SignInContext'
import { createShopOrder, getMyShopOrders, getShopProducts, getWallet } from '../api/shop'
import type { ShopOrder, ShopProduct, WalletSummary } from '../types/shop'

const STATUS_META: Record<ShopOrder['status'], { label: string; cls: string }> = {
  pending: { label: 'Gözləyir', cls: 'bg-sun/15 text-sun ring-sun/40' },
  fulfilled: { label: 'Təhvil verilib', cls: 'bg-ok/15 text-ok ring-ok/40' },
  cancelled: { label: 'Ləğv edilib', cls: 'bg-bad/15 text-bad ring-bad/40' },
}

function formatDateTime(iso: string): string {
  try {
    return new Intl.DateTimeFormat('az-Latn-AZ', {
      day: '2-digit',
      month: 'short',
      hour: '2-digit',
      minute: '2-digit',
    }).format(new Date(iso))
  } catch {
    return iso.slice(0, 16)
  }
}

export default function ShopPage() {
  const navigate = useNavigate()
  const { signedIn, playerToken, coinBalance, setCoinBalance } = useSignIn()

  const [tab, setTab] = useState<'catalog' | 'orders' | 'history'>('catalog')
  const [products, setProducts] = useState<ShopProduct[] | null>(null)
  const [orders, setOrders] = useState<ShopOrder[]>([])
  const [wallet, setWallet] = useState<WalletSummary | null>(null)
  const [category, setCategory] = useState<string>('Hamısı')
  const [error, setError] = useState<string | null>(null)

  const [selected, setSelected] = useState<ShopProduct | null>(null)
  const [size, setSize] = useState('')
  const [quantity, setQuantity] = useState(1)
  const [note, setNote] = useState('')
  const [buying, setBuying] = useState(false)
  const [buyError, setBuyError] = useState<string | null>(null)
  const [receipt, setReceipt] = useState<ShopOrder | null>(null)

  const auth = useMemo(
    () => ({ playerToken, signInTicket: signedIn?.signInTicket }),
    [playerToken, signedIn?.signInTicket],
  )
  const isAuthed = Boolean(auth.playerToken || auth.signInTicket)

  const loadAll = useCallback(async (signal?: AbortSignal) => {
    try {
      const list = await getShopProducts(signal)
      setProducts(list)
      setError(null)
    } catch {
      if (!signal?.aborted) setError('Mağaza məhsulları yüklənmədi.')
    }

    if (isAuthed) {
      try {
        const [w, o] = await Promise.all([getWallet(auth, signal), getMyShopOrders(auth, signal)])
        setWallet(w)
        setCoinBalance(w.coinBalance)
        setOrders(o)
      } catch {
        // Keep public catalogue visible even if wallet/orders fail.
      }
    }
  }, [auth, isAuthed, setCoinBalance])

  useEffect(() => {
    const controller = new AbortController()
    void loadAll(controller.signal)
    return () => controller.abort()
  }, [loadAll])

  const categories = useMemo(() => {
    if (!products) return ['Hamısı']
    const unique = Array.from(new Set(products.map((p) => p.category).filter(Boolean)))
    return ['Hamısı', ...unique]
  }, [products])

  const visibleProducts = useMemo(() => {
    if (!products) return []
    return category === 'Hamısı' ? products : products.filter((p) => p.category === category)
  }, [products, category])

  const balance = wallet?.coinBalance ?? coinBalance ?? 0

  function openBuy(product: ShopProduct) {
    setSelected(product)
    setSize(product.requiresSize ? product.availableSizes[0] ?? '' : '')
    setQuantity(1)
    setNote('')
    setBuyError(null)
  }

  async function confirmBuy() {
    if (!selected || !isAuthed || buying) return
    setBuying(true)
    setBuyError(null)
    try {
      const res = await createShopOrder(
        {
          productId: selected.id,
          quantity,
          selectedSize: selected.requiresSize ? size : null,
          note: note.trim() || null,
        },
        auth,
      )
      setCoinBalance(res.coinBalance)
      setReceipt(res.order)
      setSelected(null)
      await loadAll()
    } catch (err) {
      const detail = isAxiosError(err) ? (err.response?.data as { detail?: string } | undefined)?.detail : undefined
      setBuyError(detail || 'Sifariş yerinə yetirilmədi. Yenidən cəhd edin.')
    } finally {
      setBuying(false)
    }
  }

  const headerEnd = (
    <div className="flex items-center gap-2">
      {isAuthed && (
        <div
          data-testid="shop-balance-pill"
          className="inline-flex items-center gap-2 rounded-full bg-sun/15 px-4 py-1.5 font-display text-sm font-extrabold text-sun ring-1 ring-sun/40"
        >
          <span aria-hidden="true">✦</span>
          <span className="tabular-nums">{balance} koin</span>
        </div>
      )}
      <button type="button" onClick={() => navigate('/')} className="btn btn-secondary min-h-10 px-4 text-sm">
        ← Ana səhifə
      </button>
    </div>
  )

  return (
    <GameShowShell atmosphere headerEnd={headerEnd}>
      <section className="card card-glow rise rounded-[2rem] px-[clamp(1.2rem,3vw,2.6rem)] py-7 max-sm:rounded-3xl max-sm:px-4">
        <div className="flex flex-wrap items-end justify-between gap-4">
          <div>
            <p className="chip px-3.5 py-1 text-xs uppercase tracking-[0.18em] text-sun">✦ Koin Mağazası</p>
            <h1 className="mt-2 font-display text-[clamp(1.8rem,3.4vw,3rem)] font-extrabold leading-tight">
              Biliyini hədiyyəyə çevir
            </h1>
            <p className="mt-1 max-w-[54ch] text-sm font-medium text-fg-2">
              Yarışları uğurla keçərək koin topla — mayka, qələm, oxu bloknotu və yeni kitabxana hədiyyələri qazan.
            </p>
          </div>

          <div role="tablist" className="inline-flex gap-1 rounded-2xl bg-ink-950/60 p-1 ring-1 ring-white/10">
            {[
              { id: 'catalog' as const, label: 'Məhsullar' },
              { id: 'orders' as const, label: `Sifarişlərim (${orders.length})` },
              { id: 'history' as const, label: 'Koin tarixçəsi' },
            ].map((item) => (
              <button
                key={item.id}
                type="button"
                role="tab"
                aria-selected={tab === item.id}
                onClick={() => setTab(item.id)}
                className={`rounded-xl px-4 py-2 text-sm font-bold transition ${
                  tab === item.id ? 'bg-brand text-white shadow-[0_3px_0_#4a33c9]' : 'text-fg-2 hover:text-fg'
                }`}
              >
                {item.label}
              </button>
            ))}
          </div>
        </div>

        {!isAuthed && (
          <div className="mt-5 flex flex-wrap items-center justify-between gap-3 rounded-2xl bg-brand/15 px-4 py-3 ring-1 ring-brand/40">
            <p className="text-sm font-semibold text-fg">
              Koin balansınızı görmək və hədiyyə sifariş etmək üçün əvvəlcə daxil olun.
            </p>
            <button type="button" onClick={() => navigate('/')} className="btn btn-primary min-h-10 px-4 text-sm">
              Daxil ol
            </button>
          </div>
        )}

        {error && (
          <p role="alert" className="mt-5 rounded-2xl bg-bad/15 px-4 py-3 text-sm font-semibold ring-1 ring-bad/40">
            {error}
          </p>
        )}

        {tab === 'catalog' && (
          <div className="mt-6">
            {categories.length > 2 && (
              <div className="mb-5 flex flex-wrap gap-2">
                {categories.map((cat) => (
                  <button
                    key={cat}
                    type="button"
                    onClick={() => setCategory(cat)}
                    className={`rounded-full px-4 py-1.5 text-sm font-bold ring-1 transition ${
                      category === cat
                        ? 'bg-sun text-ink-950 ring-sun'
                        : 'bg-white/[0.04] text-fg-2 ring-white/10 hover:bg-white/[0.08]'
                    }`}
                  >
                    {cat}
                  </button>
                ))}
              </div>
            )}

            {!products ? (
              <p role="status" className="py-12 text-center text-fg-2">Məhsullar yüklənir…</p>
            ) : visibleProducts.length === 0 ? (
              <p className="py-12 text-center text-fg-2">Hazırda bu kateqoriyada məhsul yoxdur.</p>
            ) : (
              <ul className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3" data-testid="shop-product-grid">
                {visibleProducts.map((p) => {
                  const canAfford = !isAuthed || balance >= p.priceCoins
                  return (
                    <li
                      key={p.id}
                      data-testid={`shop-product-${p.id}`}
                      className="flex flex-col overflow-hidden rounded-3xl bg-white/[0.05] ring-1 ring-white/10 transition hover:ring-sun/40"
                    >
                      <div className="relative flex aspect-[4/3] items-center justify-center overflow-hidden bg-ink-950/70">
                        {p.imageUrl ? (
                          <img src={p.imageUrl} alt={p.name} className="h-full w-full object-cover" loading="lazy" />
                        ) : (
                          <div className="flex flex-col items-center gap-2 text-fg-3">
                            <span className="text-4xl" aria-hidden="true">
                              {p.category === 'Geyim' ? '👕' : p.category === 'Dəftərxana' ? '✒️' : '🎁'}
                            </span>
                            <span className="text-xs font-bold uppercase tracking-widest">{p.category}</span>
                          </div>
                        )}
                        <span className="absolute left-3 top-3 rounded-full bg-ink-950/80 px-3 py-1 text-xs font-bold text-fg-2 ring-1 ring-white/15 backdrop-blur">
                          {p.category}
                        </span>
                        <span className="absolute right-3 top-3 rounded-full bg-sun px-3 py-1 font-display text-sm font-extrabold tabular-nums text-ink-950 shadow">
                          ✦ {p.priceCoins}
                        </span>
                      </div>

                      <div className="flex flex-1 flex-col gap-2 p-4">
                        <h2 className="font-display text-lg font-bold leading-snug text-fg">{p.name}</h2>
                        {p.description && <p className="line-clamp-3 text-sm text-fg-2">{p.description}</p>}

                        <div className="mt-auto flex flex-wrap items-center justify-between gap-2 pt-3 text-xs font-semibold text-fg-3">
                          <span>
                            {p.stockQuantity === null
                              ? 'Mövcuddur'
                              : p.stockQuantity > 0
                                ? `Qalıq: ${p.stockQuantity} ədəd`
                                : 'Bitib'}
                          </span>
                          {p.requiresSize && p.availableSizes.length > 0 && (
                            <span>Ölçülər: {p.availableSizes.join(', ')}</span>
                          )}
                        </div>

                        <button
                          type="button"
                          disabled={!p.inStock || (isAuthed && !canAfford)}
                          onClick={() => (isAuthed ? openBuy(p) : navigate('/'))}
                          data-testid={`shop-buy-${p.id}`}
                          className={`mt-2 min-h-11 w-full rounded-2xl px-4 font-display text-sm font-bold transition ${
                            !p.inStock
                              ? 'cursor-not-allowed bg-white/5 text-fg-3'
                              : isAuthed && !canAfford
                                ? 'cursor-not-allowed bg-white/5 text-fg-3 ring-1 ring-white/10'
                                : 'btn btn-primary'
                          }`}
                        >
                          {!p.inStock
                            ? 'Anbarda bitib'
                            : !isAuthed
                              ? 'Almağa daxil ol'
                              : !canAfford
                                ? `Daha ${p.priceCoins - balance} koin lazımdır`
                                : `Əldə et · ${p.priceCoins} koin`}
                        </button>
                      </div>
                    </li>
                  )
                })}
              </ul>
            )}
          </div>
        )}

        {tab === 'orders' && (
          <div className="mt-6">
            {!isAuthed ? (
              <p className="py-10 text-center text-fg-2">Sifarişlərinizi görmək üçün daxil olun.</p>
            ) : orders.length === 0 ? (
              <p className="py-10 text-center text-fg-2">Hələ heç bir sifariş verməmisiniz.</p>
            ) : (
              <ul className="flex flex-col gap-3" data-testid="shop-orders-list">
                {orders.map((order) => {
                  const meta = STATUS_META[order.status] ?? STATUS_META.pending
                  return (
                    <li key={order.id} className="flex flex-wrap items-center justify-between gap-4 rounded-2xl bg-white/[0.04] px-4 py-3.5 ring-1 ring-white/10">
                      <div className="min-w-0">
                        <div className="flex flex-wrap items-center gap-2">
                          <span className="rounded-lg bg-sun/15 px-2.5 py-0.5 font-mono text-sm font-extrabold text-sun ring-1 ring-sun/40">
                            {order.orderCode}
                          </span>
                          <span className={`rounded-full px-2.5 py-0.5 text-xs font-bold ring-1 ${meta.cls}`}>
                            {meta.label}
                          </span>
                        </div>
                        <p className="mt-1.5 font-display text-base font-bold text-fg">
                          {order.productName} {order.quantity > 1 ? `×${order.quantity}` : ''}
                          {order.selectedSize ? ` · Ölçü: ${order.selectedSize}` : ''}
                        </p>
                        <p className="text-xs text-fg-3">{formatDateTime(order.createdAtUtc)}</p>
                      </div>
                      <p className="font-display text-lg font-extrabold tabular-nums text-sun">-{order.totalCoins} koin</p>
                    </li>
                  )
                })}
              </ul>
            )}
          </div>
        )}

        {tab === 'history' && (
          <div className="mt-6">
            {!isAuthed ? (
              <p className="py-10 text-center text-fg-2">Koin tarixçənizi görmək üçün daxil olun.</p>
            ) : !wallet || wallet.recentTransactions.length === 0 ? (
              <p className="py-10 text-center text-fg-2">Hələ koin əməliyyatı yoxdur. Yarış oynayaraq koin qazanın!</p>
            ) : (
              <ul className="flex flex-col gap-2">
                {wallet.recentTransactions.map((tx) => (
                  <li key={tx.id} className="flex items-center justify-between gap-4 rounded-2xl bg-white/[0.04] px-4 py-3 ring-1 ring-white/10">
                    <div className="min-w-0">
                      <p className="font-semibold text-fg">{tx.description}</p>
                      <p className="text-xs text-fg-3">{formatDateTime(tx.createdAtUtc)} · Qalıq: {tx.balanceAfter} koin</p>
                    </div>
                    <span className={`shrink-0 font-display text-base font-extrabold tabular-nums ${tx.amount >= 0 ? 'text-ok' : 'text-bad'}`}>
                      {tx.amount >= 0 ? `+${tx.amount}` : tx.amount} koin
                    </span>
                  </li>
                ))}
              </ul>
            )}
          </div>
        )}
      </section>

      {selected && (
        <div className="fixed inset-0 z-50 grid place-items-center bg-ink-950/80 px-4 backdrop-blur-sm">
          <div role="dialog" aria-modal="true" className="card pop w-full max-w-[28rem] rounded-[2rem] px-6 py-6">
            <h2 className="font-display text-xl font-extrabold text-fg">{selected.name}</h2>
            <p className="mt-1 text-sm text-fg-2">
              Qiymət: <strong className="text-sun">{selected.priceCoins} koin</strong> · Balansınız: <strong>{balance} koin</strong>
            </p>

            {selected.requiresSize && selected.availableSizes.length > 0 && (
              <div className="mt-4">
                <p className="text-xs font-bold uppercase tracking-wider text-fg-3">Ölçü seçin</p>
                <div className="mt-2 flex flex-wrap gap-2">
                  {selected.availableSizes.map((s) => (
                    <button
                      key={s}
                      type="button"
                      onClick={() => setSize(s)}
                      className={`min-w-12 rounded-xl px-3.5 py-2 text-sm font-extrabold ring-1 ${
                        size === s ? 'bg-sun text-ink-950 ring-sun' : 'bg-white/[0.05] text-fg ring-white/15'
                      }`}
                    >
                      {s}
                    </button>
                  ))}
                </div>
              </div>
            )}

            <div className="mt-4 flex items-center justify-between gap-3">
              <label htmlFor="shop-qty" className="text-xs font-bold uppercase tracking-wider text-fg-3">Miqdar</label>
              <div className="flex items-center gap-2">
                <button
                  type="button"
                  onClick={() => setQuantity((q) => Math.max(1, q - 1))}
                  className="btn btn-secondary size-10 p-0 text-lg"
                >−</button>
                <span id="shop-qty" className="min-w-8 text-center font-display text-lg font-extrabold tabular-nums">{quantity}</span>
                <button
                  type="button"
                  onClick={() => setQuantity((q) => Math.min(selected.stockQuantity ?? 10, 10, q + 1))}
                  className="btn btn-secondary size-10 p-0 text-lg"
                >+</button>
              </div>
            </div>

            <div className="mt-4">
              <label htmlFor="shop-note" className="block text-xs font-bold uppercase tracking-wider text-fg-3">Qeyd (istəyə bağlı)</label>
              <input
                id="shop-note"
                type="text"
                maxLength={300}
                value={note}
                onChange={(e) => setNote(e.target.value)}
                placeholder="Məs: rəng seçimi və ya əlavə qeyd"
                className="field mt-1.5 min-h-11 w-full rounded-xl px-3 text-sm"
              />
            </div>

            <div className="mt-4 rounded-2xl bg-white/[0.04] px-4 py-3 text-sm ring-1 ring-white/10">
              <div className="flex justify-between">
                <span className="text-fg-2">Cəmi məbləğ</span>
                <strong className="tabular-nums text-sun">{selected.priceCoins * quantity} koin</strong>
              </div>
              <div className="mt-1 flex justify-between">
                <span className="text-fg-2">Sifarişdən sonra qalıq</span>
                <strong className="tabular-nums text-fg">{balance - selected.priceCoins * quantity} koin</strong>
              </div>
            </div>

            {buyError && (
              <p role="alert" className="mt-3 rounded-xl bg-bad/15 px-3 py-2 text-sm font-semibold text-fg ring-1 ring-bad/40">
                {buyError}
              </p>
            )}

            <div className="mt-5 flex gap-3">
              <button type="button" onClick={() => setSelected(null)} className={`${SECONDARY_CTA} min-h-12! flex-1 text-sm`}>
                Ləğv et
              </button>
              <button
                type="button"
                disabled={buying || balance < selected.priceCoins * quantity}
                onClick={() => void confirmBuy()}
                data-testid="shop-confirm-buy"
                className={`${PRIMARY_CTA} min-h-12! flex-1 text-sm`}
              >
                {buying ? 'Göndərilir…' : 'Təsdiqlə'}
              </button>
            </div>
          </div>
        </div>
      )}

      {receipt && (
        <div className="fixed inset-0 z-50 grid place-items-center bg-ink-950/80 px-4 backdrop-blur-sm">
          <div role="dialog" aria-modal="true" className="card card-glow pop w-full max-w-[28rem] rounded-[2rem] px-6 py-7 text-center">
            <p className="text-xs font-bold uppercase tracking-[0.2em] text-ok">Sifariş qəbul olundu</p>
            <h2 className="mt-2 font-display text-2xl font-extrabold text-fg">{receipt.productName}</h2>
            <p className="mt-2 text-sm text-fg-2">
              Hədiyyənizi təhvil almaq üçün aşağıdakı kodu kitabxana əməkdaşına göstərin:
            </p>
            <div data-testid="shop-receipt-code" className="mt-4 rounded-2xl bg-sun/15 px-5 py-4 font-mono text-3xl font-extrabold tracking-widest text-sun ring-1 ring-sun/40">
              {receipt.orderCode}
            </div>
            <p className="mt-3 text-xs text-fg-3">
              {receipt.selectedSize ? `Ölçü: ${receipt.selectedSize} · ` : ''}Miqdar: {receipt.quantity} · -{receipt.totalCoins} koin
            </p>
            <button type="button" onClick={() => setReceipt(null)} className="btn btn-primary mt-6 min-h-12 w-full">
              Bağla
            </button>
          </div>
        </div>
      )}
    </GameShowShell>
  )
}
