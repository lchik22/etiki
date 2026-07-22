// Response and request shapes of the admin API, mirrored field-for-field.

export interface AdminPlace {
  id: number;
  slug: string;
  nameEn: string;
  region: string;
  lat: number | null;
  lng: number | null;
  tags: string[];
  openMonthFrom: number | null;
  openMonthTo: number | null;
  hoursNote: string | null;
  fourWdRequired: boolean;
  descriptionEn: string | null;
  photos: string[];
  updatedAtUtc: string;
}

export type SavePlace = Omit<AdminPlace, 'id' | 'updatedAtUtc'>;

export interface AdminRouteSummary {
  id: number;
  slug: string;
  titleEn: string;
  type: string;
  durationHours: number;
  published: boolean;
  departurePlaceId: number;
  departurePlaceNameEn: string;
  stopCount: number;
  priceCount: number;
}

export interface AdminRouteStop {
  order: number;
  placeId: number;
  placeNameEn: string;
  stayMinutes: number;
  noteEn: string | null;
}

export interface AdminRoutePrice {
  vehicleClassId: number;
  vehicleClassCode: string;
  priceTetri: number;
}

export interface AdminRouteDetail {
  id: number;
  slug: string;
  titleEn: string;
  summaryEn: string;
  type: string;
  durationHours: number;
  activeMonthFrom: number | null;
  activeMonthTo: number | null;
  departurePlaceId: number;
  published: boolean;
  stops: AdminRouteStop[];
  prices: AdminRoutePrice[];
  updatedAtUtc: string;
}

export interface SaveRoute {
  slug: string;
  titleEn: string;
  summaryEn: string;
  type: string;
  durationHours: number;
  activeMonthFrom: number | null;
  activeMonthTo: number | null;
  departurePlaceId: number;
  published: boolean;
}

export interface VehicleClass {
  id: number;
  code: string;
  nameEn: string;
  minPax: number;
  maxPax: number;
}

export interface AdminAddOn {
  id: number;
  code: string;
  nameEn: string;
  priceTetri: number;
  active: boolean;
  updatedAtUtc: string;
}

export type SaveAddOn = Omit<AdminAddOn, 'id' | 'updatedAtUtc'>;

export interface PriceMatrixRow {
  routeId: number;
  routeSlug: string;
  titleEn: string;
  published: boolean;
  prices: { vehicleClassId: number; priceTetri: number }[];
}

export interface PriceMatrix {
  vehicleClasses: VehicleClass[];
  rows: PriceMatrixRow[];
}

export type DriverStatus = 'applied' | 'vetting' | 'active' | 'suspended' | 'offboarded';

export interface DriverSummary {
  id: number;
  displayName: string;
  status: DriverStatus;
  languages: string[];
  photo: string | null;
  vehicleCount: number;
  checklistComplete: boolean;
  updatedAtUtc: string;
}

export interface DriverChecklist {
  profilePhoto: boolean;
  identityDocument: boolean;
  drivingLicence: boolean;
  vehicleRegistration: boolean;
  vehicleInsurance: boolean;
  vehiclePhotos: boolean;
  interviewDone: boolean;
  agreementSigned: boolean;
  priceMatrixSignedOff: boolean;
  allPassed: boolean;
}

export interface DriverVehicle {
  id: number;
  vehicleClassId: number;
  vehicleClassCode: string;
  make: string;
  model: string;
  year: number;
  plate: string;
  seats: number;
  photos: string[];
}

export interface SaveVehicle {
  vehicleClassId: number;
  make: string;
  model: string;
  year: number;
  plate: string;
  seats: number;
  photos: string[];
}

export type DriverDocumentType =
  | 'identity_document'
  | 'driving_licence'
  | 'vehicle_registration'
  | 'vehicle_insurance'
  | 'vehicle_photo'
  | 'agreement';

export interface DriverDocument {
  id: number;
  type: DriverDocumentType;
  status: 'pending' | 'approved' | 'rejected';
  reviewedByEmail: string | null;
  reviewedAtUtc: string | null;
  createdAtUtc: string;
}

export interface DriverDetail {
  id: number;
  displayName: string;
  bioEn: string | null;
  languages: string[];
  photo: string | null;
  commissionPctOverride: number | null;
  status: DriverStatus;
  userId: number | null;
  userEmail: string | null;
  userPhone: string | null;
  telegramLinked: boolean;
  vehicles: DriverVehicle[];
  documents: DriverDocument[];
  checklist: DriverChecklist;
  updatedAtUtc: string;
}

export interface SaveDriver {
  displayName: string;
  bioEn: string | null;
  languages: string[];
  photo: string | null;
  commissionPctOverride: number | null;
}

export interface AuditEntry {
  id: number;
  adminUserId: number | null;
  adminEmail: string | null;
  action: 'Created' | 'Updated' | 'Deleted';
  entity: string;
  entityId: number;
  diffJson: string;
  atUtc: string;
}

export interface AuditList {
  total: number;
  page: number;
  pageSize: number;
  items: AuditEntry[];
}

export type AdminBookingStatus =
  | 'pending_payment'
  | 'pending_confirmation'
  | 'confirmed'
  | 'declined'
  | 'expired'
  | 'abandoned'
  | 'cancelled_by_traveler'
  | 'cancelled_by_driver'
  | 'completed';

export interface AdminBookingSummary {
  id: number;
  publicCode: string;
  status: AdminBookingStatus;
  source: 'web' | 'manual';
  routeTitle: string;
  travelDate: string;
  pickupTime: string;
  contactName: string;
  driverName: string | null;
  totalTetri: number;
}

export interface AdminBookingList {
  total: number;
  page: number;
  pageSize: number;
  items: AdminBookingSummary[];
}

export interface AdminBookingAddOn {
  id: number;
  code: string;
  name: string;
  priceTetri: number;
}

export interface AdminBookingDriver {
  id: number;
  displayName: string;
  phone: string | null;
  photo: string | null;
}

export interface AdminBookingTransition {
  id: number;
  fromStatus: AdminBookingStatus | null;
  toStatus: AdminBookingStatus;
  actorType: 'system' | 'traveler' | 'driver' | 'admin';
  actorId: number | null;
  actorName: string | null;
  note: string | null;
  refundTetri: number | null;
  atUtc: string;
}

export interface AdminBookingOffer {
  id: number;
  driverId: number;
  driverName: string;
  status: 'pending' | 'confirmed' | 'declined' | 'superseded' | 'expired' | 'send_failed';
  sentAtUtc: string;
  remindedAtUtc: string | null;
  respondedAtUtc: string | null;
  telegramMessageId: number | null;
  declineReason: string | null;
  note: string | null;
}

export interface AdminBookingDriverOption {
  id: number;
  displayName: string;
}

export type AdminPaymentStatus =
  'created' | 'pending' | 'authorized' | 'captured' | 'failed' | 'voided';

export interface AdminRefund {
  id: number;
  amountTetri: number;
  reason: string;
  status: 'initiated' | 'succeeded' | 'failed';
  providerReference: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface AdminRefundOverview {
  paymentId: number;
  paymentStatus: AdminPaymentStatus;
  paymentAmountTetri: number;
  refundableTetri: number;
  canRefund: boolean;
  refunds: AdminRefund[];
}

export interface AdminBookingDetail {
  id: number;
  publicCode: string;
  status: AdminBookingStatus;
  source: 'web' | 'manual';
  paymentMethod: 'online' | 'offline';
  collectedBy: 'platform' | 'driver';
  dispatchMode: 'direct' | 'broadcast';
  routeId: number;
  routeTitle: string;
  travelDate: string;
  pickupTime: string;
  pickupAtUtc: string;
  pickupText: string;
  dropoffText: string | null;
  vehicleClassId: number;
  vehicleClassCode: string;
  vehicleClassName: string;
  pax: number;
  flightNumber: string | null;
  notes: string | null;
  adminNotes: string | null;
  contactName: string;
  contactEmail: string;
  contactPhone: string;
  locale: string;
  totalTetri: number;
  commissionPct: number | null;
  statusChangedAtUtc: string;
  driver: AdminBookingDriver | null;
  addOns: AdminBookingAddOn[];
  transitions: AdminBookingTransition[];
  offers: AdminBookingOffer[];
  reassignmentDrivers: AdminBookingDriverOption[];
  canCancelAsTraveler: boolean;
  canCancelAsDriver: boolean;
  refundQuoteTetri: number | null;
}

export interface CreateManualBooking {
  routeSlug: string;
  travelDate: string;
  pickupTime: string;
  pickupText: string;
  dropoffText: string | null;
  vehicleClassCode: string;
  pax: number;
  addOnCodes: string[];
  flightNumber: string | null;
  notes: string | null;
  adminNotes: string | null;
  contactName: string;
  contactEmail: string;
  contactPhone: string;
  dispatchMode: 'direct' | 'broadcast';
  directDriverId: number | null;
}

export type ContentPageKind = 'page' | 'guide';

export type ContentPageStatus = 'draft' | 'published';

export interface AdminContentPageSummary {
  id: number;
  slug: string;
  locale: string;
  kind: ContentPageKind;
  title: string;
  status: ContentPageStatus;
  publishedAtUtc: string | null;
  updatedAtUtc: string;
}

export interface AdminContentPage extends AdminContentPageSummary {
  bodyMarkdown: string;
  seoTitle: string | null;
  seoDescription: string | null;
}

export interface SaveContentPage {
  slug: string;
  locale: string;
  kind: ContentPageKind;
  title: string;
  bodyMarkdown: string;
  seoTitle: string | null;
  seoDescription: string | null;
}
