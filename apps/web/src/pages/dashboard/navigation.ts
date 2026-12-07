import {
  BarChart3,
  ClipboardList,
  ConciergeBell,
  House,
  Megaphone,
  Package,
  Settings,
  ShoppingCart,
  UserCog,
  UserRound,
  Users,
  CalendarDays,
  type LucideIcon,
} from 'lucide-react';

/**
 * Dashboard sidebar from design/screens.md. Which items a person sees will depend on their role (FrontDesk lands on
 * Front desk; Manager has no billing) once roles reach the web app (#19+); for now everyone sees all of them.
 */
export interface NavItem {
  section: string | null; // null = dashboard home
  labelKey: string;
  Icon: LucideIcon;
}

export const navItems: NavItem[] = [
  { section: null, labelKey: 'nav.home', Icon: House },
  { section: 'front-desk', labelKey: 'nav.frontDesk', Icon: ConciergeBell },
  { section: 'members', labelKey: 'nav.members', Icon: Users },
  { section: 'schedule', labelKey: 'nav.schedule', Icon: CalendarDays },
  { section: 'catalog', labelKey: 'nav.catalog', Icon: Package },
  { section: 'staff', labelKey: 'nav.staff', Icon: UserCog },
  { section: 'sales', labelKey: 'nav.sales', Icon: ShoppingCart },
  { section: 'communication', labelKey: 'nav.communication', Icon: Megaphone },
  { section: 'analytics', labelKey: 'nav.analytics', Icon: BarChart3 },
  { section: 'audit-log', labelKey: 'nav.auditLog', Icon: ClipboardList },
  { section: 'settings', labelKey: 'nav.settings', Icon: Settings },
  { section: 'account', labelKey: 'nav.account', Icon: UserRound },
];
