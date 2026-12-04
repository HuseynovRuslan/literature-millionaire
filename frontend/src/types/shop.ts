export interface PlayerSessionResponse {
  playerToken: string
  expiresAtUtc: string
  participantId: number
  fullName: string
  maskedContact: string | null
  coinBalance: number
}

export interface CoinTransaction {
  id: number
  amount: number
  balanceAfter: number
  kind: 'quiz_reward' | 'shop_purchase' | 'order_refund' | 'admin_adjustment' | string
  description: string
  createdAtUtc: string
}

export interface WalletSummary {
  participantId: number
  fullName: string
  coinBalance: number
  recentTransactions: CoinTransaction[]
}

export interface ShopProduct {
  id: number
  name: string
  description: string
  category: string
  priceCoins: number
  stockQuantity: number | null
  inStock: boolean
  imageUrl: string | null
  requiresSize: boolean
  availableSizes: string[]
  displayOrder: number
}

export interface ShopOrder {
  id: number
  orderCode: string
  productId: number
  productName: string
  productImageUrl: string | null
  quantity: number
  unitPriceCoins: number
  totalCoins: number
  selectedSize: string | null
  note: string | null
  status: 'pending' | 'fulfilled' | 'cancelled'
  createdAtUtc: string
  resolvedAtUtc: string | null
}

export interface CreateShopOrderInput {
  productId: number
  quantity: number
  selectedSize?: string | null
  note?: string | null
}

export interface CreateShopOrderResponse {
  order: ShopOrder
  coinBalance: number
}
