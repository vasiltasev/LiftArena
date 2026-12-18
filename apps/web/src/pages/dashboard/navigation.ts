import { ChartLine, CalendarDays, ConciergeBell, House, MessageSquare, Package, ScrollText, Settings, ShoppingCart, UserCog, UserRound, Users, type LucideIcon } from 'lucide-react';

/**
 * Dashboard sidebar (design/screens.md), filtered by what the person may do here (permissions from GET /gyms/{id}/me,
 * #25), so a front desk member doesn't see Settings and a manager doesn't see billing. Items of later phases (
 * Analytics, Audit log) joined as they were built, instead of leading to empty pages.
 */
export interface NavItem {
  section: string | null; // null = dashboard home
  labelKey: string;
  Icon: LucideIcon;
  /** Shown only with this permission; none = everyone who uses the dashboard. */
  permission?: string;
}

export const navItems: NavItem[] = [
  { section: null, labelKey: 'nav.home', Icon: House },
  { section: 'front-desk', labelKey: 'nav.frontDesk', Icon: ConciergeBell, permission: 'CheckIns.Scan' },
  { section: 'members', labelKey: 'nav.members', Icon: Users, permission: 'Members.Read' },
  { section: 'schedule', labelKey: 'nav.schedule', Icon: CalendarDays, permission: 'Schedule.Read' },
  { section: 'catalog', labelKey: 'nav.catalog', Icon: Package, permission: 'Catalog.Read' },
  { section: 'staff', labelKey: 'nav.staff', Icon: UserCog, permission: 'Staff.Read' },
  { section: 'sales', labelKey: 'nav.sales', Icon: ShoppingCart, permission: 'Sales.Use' },
  { section: 'communication', labelKey: 'nav.communication', Icon: MessageSquare, permission: 'Inbox.Answer' },
  { section: 'analytics', labelKey: 'nav.analytics', Icon: ChartLine, permission: 'Analytics.Read' },
  { section: 'audit-log', labelKey: 'nav.auditLog', Icon: ScrollText, permission: 'Audit.Read' },
  { section: 'settings', labelKey: 'nav.settings', Icon: Settings, permission: 'Settings.Manage' },
  { section: 'account', labelKey: 'nav.account', Icon: UserRound },
];

/**
 * Later sections: not in the menu yet, but a bookmarked link explains itself instead of a 404. Section → label key.
 * Empty since Phase 4 (#190): every planned section is built.
 */
export const laterSections: Record<string, string> = {};
