import type { DealStatus } from '../deals/deal-api';

export type TrendGranularity = 'day' | 'week';

export interface AnalyticsFilters {
  from?: string;
  to?: string;
  status?: DealStatus;
  dealId?: string;
  granularity?: TrendGranularity;
  trendCurrency?: string;
}

export interface AnalyticsSales {
  currency: string;
  revenue: string;
  confirmedOrders: number;
}

export interface AnalyticsTrend {
  startsAt: string;
  reservations: number;
  revenue: string | null;
}

export interface AnalyticsReport {
  observedAt: string;
  period: { from: string; to: string; granularity: TrendGranularity };
  deal: {
    id: string;
    title: string;
    status: DealStatus;
    goLiveAt: string;
    firstSoldOutAt: string | null;
    minutesToFirstSellOut: number | null;
  } | null;
  totalDeals: number;
  totalReservations: number;
  confirmedOrders: number;
  reservationConversionRate: number | null;
  reservationExpirationRate: number | null;
  paymentFailureRate: number | null;
  inventoryUtilization: number | null;
  offerClaimConversionRate: number | null;
  dealStatuses: { status: DealStatus; count: number }[];
  reservationStatuses: { status: string; count: number }[];
  payments: { approved: number; declined: number; pending: number };
  waitlist: {
    totalEntries: number;
    offersIssued: number;
    offersClaimed: number;
    offersExpired: number;
  };
  inventory: {
    totalStock: number;
    availableStock: number;
    heldStock: number;
    soldStock: number;
  } | null;
  revenueByCurrency: AnalyticsSales[];
  trendCurrency: string | null;
  trends: AnalyticsTrend[];
  topDeals: {
    dealId: string;
    dealTitle: string;
    confirmedOrders: number;
    revenueByCurrency: AnalyticsSales[];
  }[];
}
