import { api } from './client'
import type {
  CreateShopOrderInput,
  CreateShopOrderResponse,
  PlayerSessionResponse,
  ShopOrder,
  ShopProduct,
  WalletSummary,
} from '../types/shop'

function playerHeaders(token?: string | null, signInTicket?: string | null): Record<string, string> {
  const headers: Record<string, string> = {}
  if (token) headers.Authorization = `Bearer ${token}`
  else if (signInTicket) headers['X-Sign-In-Ticket'] = signInTicket
  return headers
}

export async function createPlayerSession(
  input: { signInTicket?: string; fullName?: string; phoneNumber?: string },
  signal?: AbortSignal,
): Promise<PlayerSessionResponse> {
  const { data } = await api.post<PlayerSessionResponse>('/api/player/session', input, { signal })
  return data
}

export async function revokePlayerSession(playerToken: string): Promise<void> {
  try {
    await api.delete('/api/player/session', { headers: { Authorization: `Bearer ${playerToken}` } })
  } catch {
    // Best-effort cleanup on sign-out.
  }
}

export async function getWallet(
  auth: { playerToken?: string | null; signInTicket?: string | null },
  signal?: AbortSignal,
): Promise<WalletSummary> {
  const { data } = await api.get<WalletSummary>('/api/wallet/me', {
    headers: playerHeaders(auth.playerToken, auth.signInTicket),
    signal,
  })
  return data
}

export async function getShopProducts(signal?: AbortSignal): Promise<ShopProduct[]> {
  const { data } = await api.get<ShopProduct[]>('/api/shop/products', { signal })
  return data
}

export async function getMyShopOrders(
  auth: { playerToken?: string | null; signInTicket?: string | null },
  signal?: AbortSignal,
): Promise<ShopOrder[]> {
  const { data } = await api.get<ShopOrder[]>('/api/shop/orders/me', {
    headers: playerHeaders(auth.playerToken, auth.signInTicket),
    signal,
  })
  return data
}

export async function createShopOrder(
  input: CreateShopOrderInput,
  auth: { playerToken?: string | null; signInTicket?: string | null },
): Promise<CreateShopOrderResponse> {
  const { data } = await api.post<CreateShopOrderResponse>('/api/shop/orders', input, {
    headers: playerHeaders(auth.playerToken, auth.signInTicket),
  })
  return data
}
