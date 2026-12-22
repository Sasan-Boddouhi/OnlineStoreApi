export interface StoreSettings {
  storeMode: "SingleVendor" | "Marketplace";
  storeName: string;
  tagline?: string | null;
  logoUrl?: string | null;
  faviconUrl?: string | null;
  primaryColor?: string | null;
  secondaryColor?: string | null;
  supportPhone?: string | null;
  supportEmail?: string | null;
  address?: string | null;
  enamadHtml?: string | null;
  socialLinksJson?: string | null;
  seoTitle?: string | null;
  seoDescription?: string | null;
  freeShippingThresholdRial?: number | null;
  currencyLabel: string;
  enableCod: boolean;
  enableBankTransfer: boolean;
  bankTransferInstructions?: string | null;
  enableProxyOrders: boolean;
  updatedAtUtc: string;
}

export interface ExchangeRatePublic {
  currencyCode: string;
  displayNameFa: string;
  symbol: string;
  effectiveRateRial: number;
  source: string;
  isStale: boolean;
  updatedAtUtc: string;
}

export interface ExchangeRateAdmin extends ExchangeRatePublic {
  marketRateRial: number;
  spreadPercent: number;
  roundingStepRial: number;
  manualOverrideRateRial?: number | null;
  manualOverrideExpiresAtUtc?: string | null;
  isManualOverrideActive: boolean;
  minSafeRateRial: number;
  maxSafeRateRial: number;
  isActive: boolean;
  lastSyncedAtUtc?: string | null;
  lastAttemptAtUtc?: string | null;
  lastSyncError?: string | null;
}

export interface ProxyOrderConfig {
  enabled: boolean;
  allowedCurrencies: string[];
  defaultServiceFeePercent: number;
  minServiceFeeRial: number;
  estimatedShippingBaseRial: number;
  internationalShippingPerKgRial: number;
  cardToCardRoundingStepRial: number;
  quoteExpiryMinutes: number;
  enableUrlPriceDetection: boolean;
  allowedDomains: string[];
  estimatedDeliveryDaysMin: number;
  estimatedDeliveryDaysMax: number;
  termsAndDisclaimer?: string | null;
  bankTransferInstructions?: string | null;
  weightPresets: { label: string; grams: number }[];
  popularStores: string[];
}

export interface InspectUrlResult {
  detected: boolean;
  normalizedUrl: string;
  domain: string;
  storeName?: string | null;
  title?: string | null;
  imageUrl?: string | null;
  price?: number | null;
  currencyCode?: string | null;
  fallbackReason?: string | null;
  messageFa?: string | null;
}

export interface ProxyQuote {
  currencyCode: string;
  unitForeignPrice: number;
  quantity: number;
  foreignTotal: number;
  estimatedWeightGrams: number;
  effectiveRateRial: number;
  rateSource: string;
  rateIsStale: boolean;
  itemsRial: number;
  serviceFeePercent: number;
  serviceFeeRial: number;
  estimatedShippingRial: number;
  rawTotalRial: number;
  totalPayableRial: number;
  quotedAtUtc: string;
  quoteExpiresAtUtc: string;
}

export interface ProxyOrder {
  proxyOrderId: number;
  orderNumber: string;
  userId: number;
  status: string;
  productUrl: string;
  storeDomain: string;
  productTitle?: string | null;
  productImageUrl?: string | null;
  selectedSize?: string | null;
  selectedColor?: string | null;
  customerNotes?: string | null;
  quantity: number;
  estimatedWeightGrams: number;
  currencyCode: string;
  unitForeignPrice: number;
  lockedRateRial: number;
  rateSource: string;
  rateLockedAtUtc: string;
  quoteExpiresAtUtc: string;
  itemsRial: number;
  serviceFeeRial: number;
  estimatedShippingRial: number;
  totalPayableRial: number;
  finalTotalPayableRial?: number | null;
  effectivePayableRial: number;
  adjustmentReason?: string | null;
  paidAmountRial: number;
  remainingDueRial: number;
  refundedAmountRial: number;
  bankTransferReceiptReference?: string | null;
  bankTransferReceiptUrl?: string | null;
  receiptSubmittedAtUtc?: string | null;
  paymentConfirmedAtUtc?: string | null;
  bankTransferInstructions?: string | null;
  shippingFullName: string;
  shippingAddress: string;
  shippingPhoneNumber: string;
  shippingProvince?: string | null;
  shippingCity?: string | null;
  shippingPostalCode?: string | null;
  sourceOrderReference?: string | null;
  actualForeignCost?: number | null;
  internationalTrackingCode?: string | null;
  domesticCarrier?: string | null;
  domesticTrackingCode?: string | null;
  refundReference?: string | null;
  adminNotes?: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  history: { fromStatus: string; toStatus: string; note?: string | null; changedAtUtc: string }[];
}

export interface PagedResult<T> {
  items: T[];
  pageNumber: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
  hasPrevious: boolean;
  hasNext: boolean;
}

export interface ProductSummary {
  productId: number;
  name: string;
  slug: string;
  categoryId?: number | null;
  categoryName?: string | null;
  brandName?: string | null;
  minPrice?: number | null;
  minCompareAtPrice?: number | null;
  maxDiscountPercent?: number | null;
  inStock: boolean;
  primaryImageUrl?: string | null;
  shortDescription?: string | null;
  fullDescription?: string | null;
  description?: string | null;
  variants?: ProductVariant[];
  images?: { productImageId: number; url: string; alt?: string | null; isPrimary: boolean; variantId?: number | null }[];
  tags?: { tagId: number; name: string; slug: string }[];
}

export interface ProductVariant {
  variantId: number;
  productId: number;
  name?: string | null;
  sku?: string | null;
  isActive: boolean;
  weightGrams?: number | null;
  attributes: { attributeId: number; name: string; type: string; value: string }[];
  listings: {
    listingId: number;
    sellerId: number;
    sellerStoreName: string;
    price: number;
    compareAtPrice?: number | null;
    discountPercent?: number | null;
    availableQuantity: number;
  }[];
}

export interface CategoryTreeNode {
  categoryId: number;
  name: string;
  slug: string;
  imageUrl?: string | null;
  children: CategoryTreeNode[];
}

export interface CurrentUser {
  userId: number;
  phoneNumber: string;
  fullName: string;
  firstName?: string;
  lastName?: string;
  roles: string[];
  permissions: string[];
}

export interface ShippingMethod {
  shippingMethodId: number;
  name: string;
  slug: string;
  carrierName: string;
  baseCost: number;
  costPerKg: number;
  estimatedDays: number;
  isActive: boolean;
}

export interface CartDto {
  cartId: number;
  isAnonymous: boolean;
  totalItems: number;
  totalAmount: number;
  items: {
    cartItemId: number;
    listingId: number;
    sellerId?: number;
    sellerStoreName?: string | null;
    productName: string;
    variantName?: string | null;
    unitPrice: number;
    quantity: number;
    lineTotal: number;
    productImageUrl?: string | null;
  }[];
}

export interface OrderSummary {
  orderId: number;
  orderNumber: string;
  orderDate: string;
  totalAmount: number;
  status: string;
  paymentMethod: string;
  shippingFullName: string;
  shippingPhoneNumber: string;
  bankTransferReceiptReference?: string | null;
  bankTransferReceiptUrl?: string | null;
  paidAtUtc?: string | null;
}

export interface BannerItem {
  bannerId: number;
  title: string;
  subtitle?: string | null;
  imageUrl: string;
  targetUrl?: string | null;
  placement: string;
}

export interface ProductFacetsDto {
  totalMatchingProducts: number;
  minPrice?: number | null;
  maxPrice?: number | null;
  inStockCount: number;
  onSaleCount: number;
  brands: { brandId: number; name: string; slug: string; count: number }[];
  attributes: {
    attributeDefinitionId: number;
    code: string;
    displayName: string;
    dataType: string;
    unit?: string | null;
    options: { value: string; label?: string | null; count: number }[];
  }[];
}
