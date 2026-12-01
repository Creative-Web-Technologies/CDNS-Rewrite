import {
  useEffect,
  useMemo,
  useRef,
  useState,
  type FormEvent,
  type FocusEvent,
  type MouseEvent,
} from "react";
import { createPortal } from "react-dom";
import { Link, useLocation, useNavigate } from "react-router-dom";
import {
  LogOut,
  Monitor,
  Moon,
  Settings,
  Sun,
  SunMoon,
  UserRound,
} from "lucide-react";
import {
  Asset,
  Button,
  DesignScreen,
  Detail,
  Field,
  Modal,
  PageTitle,
  Pagination,
  Status,
  Toolbar,
  usePaging,
} from "../../components";
import BannerScene from "../../components/dashboard/BannerScene";
import { apiGet, apiMutation } from "../../lib/api.js";
import { useAuth } from "../../contexts/useAuth.js";
import "../../styles.css";
import SubscriptionPage from "./SubscriptionPage";
import SubscriptionDetailsPage from "./SubscriptionDetailsPage";
import SubscriptionMembersPage from "./SubscriptionMembersPage";
import SubscriptionMemberProfilePage from "./SubscriptionMemberProfilePage";
import GroupAccessControlPage from "./GroupAccessControlPage";
import MemberLoginDetailsPage from "./MemberLoginDetailsPage";
import DisclaimedCusDecsPage from "./DisclaimedCusDecsPage";
import MemberDetailsPage from "./MemberDetailsPage";
import CompanyDetailsPage from "./CompanyDetailsPage";
import AdminProfilePage from "./AdminProfilePage";
import {
  exportCsv,
  formatDateTime,
  formatNumber,
  type CusDecDashboard,
  type MemberDashboard,
  type SubscriptionStatus,
  type SyncStatusItem,
} from "../../model";
import "./AdminPortal.css";

type PortalRow = Record<string, unknown> & { id: string | number };
type UserGroupEmployee = {
  id: string;
  employee: string;
  employeeCode: string;
  groupIds: string[];
};
type UserGroupOption = {
  id: string;
  name: string;
};
type DeclarationStatusCounts = {
  pending: number;
  inProgress: number;
  rejected: number;
};
type PagedPortalResult = {
  rows: PortalRow[];
  totalCount: number;
  page: number;
  pageSize: number;
};

function isPagedPortalResult(
  result: PortalRow[] | PagedPortalResult,
): result is PagedPortalResult {
  return (
    !Array.isArray(result) &&
    typeof result === "object" &&
    result !== null &&
    Array.isArray(result.rows) &&
    Number.isInteger(result.totalCount) &&
    result.totalCount >= 0 &&
    Number.isInteger(result.page) &&
    result.page >= 1 &&
    Number.isInteger(result.pageSize) &&
    result.pageSize > 0
  );
}

function sameStringSet(left: string[], right: string[]): boolean {
  return (
    left.length === right.length &&
    new Set(left).size === left.length &&
    left.every((value) => right.includes(value))
  );
}

type AdminProfile = {
  id: string | number;
  name?: string;
  firstName?: string;
  lastName?: string;
  email?: string;
  employeeCode?: string;
  departmentName?: string | null;
  profileImageUrl?: string | null;
  permissions?: string[];
};
type ThemePreference = "light" | "dark" | "system";

const themeOptions = [
  { value: "light", label: "Light theme", Icon: Sun },
  { value: "dark", label: "Dark theme", Icon: Moon },
  { value: "system", label: "System theme", Icon: Monitor },
] as const;

function readThemePreference(): ThemePreference {
  const storedTheme = window.localStorage.getItem("cdns-admin-theme");
  return storedTheme === "light" || storedTheme === "dark" || storedTheme === "system"
    ? storedTheme
    : "system";
}
type FieldDefinition = {
  key: string;
  label: string;
  type?:
    | "email"
    | "number"
    | "checkbox"
    | "textarea"
    | "department"
    | "office-code"
    | "company"
    | "member"
    | "group"
    | "permission"
    | "theme"
    | "password";
  options?: string[];
};
type ResourceDefinition = {
  title: string;
  endpoint: string;
  columns: FieldDefinition[];
  fields?: FieldDefinition[];
  readOnly?: boolean;
  statusAction?: boolean;
  declarationAction?: boolean;
  requestAction?: boolean;
  canCreate?: boolean;
  canEdit?: boolean;
  canDelete?: boolean;
  statusActionLabels?: [string, string];
};
type PendingAction = {
  row: PortalRow;
  kind:
    | "toggle"
    | "process"
    | "reject-declaration"
    | "approve-request"
    | "reject-request";
};

const resourcePages: Record<string, ResourceDefinition> = {
  employees: {
    title: "Employee",
    endpoint: "/api/admin/portal/employees",
    columns: [
      { key: "firstName", label: "First name" },
      { key: "lastName", label: "Last name" },
      { key: "email", label: "Email address" },
      { key: "code", label: "Employee code" },
      { key: "department", label: "Directorate" },
      { key: "active", label: "Status" },
    ],
    fields: [
      { key: "firstName", label: "First Name" },
      { key: "lastName", label: "Last Name" },
      { key: "email", label: "Email Address", type: "email" },
      { key: "code", label: "Employee Code" },
      { key: "departmentId", label: "Directorate", type: "department" },
    ],
    statusAction: true,
    canCreate: true,
    canEdit: true,
    canDelete: true,
  },
  "office-codes": {
    title: "Office Code",
    endpoint: "/api/admin/portal/office-codes",
    columns: [
      { key: "name", label: "Office Name" },
      { key: "code", label: "Office Code" },
    ],
    fields: [
      { key: "name", label: "Office Name" },
      { key: "code", label: "Office Code" },
    ],
    canCreate: true,
    canEdit: true,
    canDelete: true,
  },
  rules: {
    title: "Ready to Process Setting",
    endpoint: "/api/admin/portal/rules",
    columns: [
      { key: "title", label: "Title" },
      { key: "office", label: "Office code" },
      { key: "items", label: "Item limit" },
      { key: "allItems", label: "All items" },
      { key: "allConsignees", label: "All consignees" },
    ],
    fields: [
      { key: "title", label: "Title" },
      { key: "office", label: "Office Code", type: "office-code" },
      { key: "items", label: "No of Items", type: "number" },
      { key: "allItems", label: "All Items", type: "checkbox" },
      { key: "allConsignees", label: "All Consignees", type: "checkbox" },
      { key: "consignees", label: "Consignees" },
    ],
    canCreate: true,
    canEdit: true,
    canDelete: true,
  },
  declarations: {
    title: "Declaration (CusDec) Management",
    endpoint: "/api/admin/portal/declarations",
    columns: [
      { key: "number", label: "CusDec Number" },
      { key: "declarant", label: "Declarant Company" },
      { key: "consignee", label: "Consignee Company" },
      { key: "value", label: "Invoice Value (LKR)" },
      { key: "items", label: "No of Items" },
      { key: "bill", label: "B/L Number" },
    ],
    readOnly: true,
    declarationAction: true,
  },
  "subscription-requests": {
    title: "Subscription Requests",
    endpoint: "/api/admin/portal/subscription-requests",
    columns: [
      { key: "requestNumber", label: "Request number" },
      { key: "member", label: "Member" },
      { key: "company", label: "Company" },
      { key: "requestedDateTime", label: "Requested at" },
      { key: "status", label: "Status" },
    ],
    readOnly: true,
    requestAction: true,
  },
  members: {
    title: "Member Management",
    endpoint: "/api/admin/portal/members",
    columns: [
      { key: "name", label: "Member" },
      { key: "email", label: "Email address" },
      { key: "type", label: "Member type" },
      { key: "status", label: "Status" },
    ],
    statusAction: true,
    statusActionLabels: ["Suspend", "Activate"],
  },
  "company-member-mappings": {
    title: "Company Member Mapping",
    endpoint: "/api/admin/portal/company-member-mappings",
    columns: [
      { key: "company", label: "Company" },
      { key: "member", label: "Member" },
      { key: "memberType", label: "Member type" },
      { key: "status", label: "Status" },
    ],
    fields: [
      { key: "companyId", label: "Company", type: "company" },
      { key: "memberId", label: "Member", type: "member" },
    ],
    canCreate: true,
    canEdit: true,
    canDelete: true,
  },
  "member-login-details": {
    title: "Member Login Details",
    endpoint: "/api/admin/portal/member-login-details",
    columns: [
      { key: "fullName", label: "Member Name" },
      { key: "email", label: "Email" },
      { key: "loginDateTime", label: "Login Date/Time" },
      { key: "ipAddress", label: "IP Address" },
      { key: "userAgent", label: "User Agent" },
    ],
    readOnly: true,
  },
  "audit-log": {
    title: "Audit Log",
    endpoint: "/api/admin/portal/audit-log",
    columns: [
      { key: "activity", label: "Activity" },
      { key: "employee", label: "Employee" },
      { key: "storedProcedureName", label: "Operation" },
      { key: "logDateTime", label: "Date and time" },
    ],
    readOnly: true,
  },
  notifications: {
    title: "Notifications",
    endpoint: "/api/admin/portal/notifications",
    columns: [
      { key: "title", label: "Notification" },
      { key: "message", label: "Message" },
      { key: "createdAt", label: "Created at" },
      { key: "status", label: "Status" },
    ],
    readOnly: true,
    statusAction: true,
    statusActionLabels: ["Mark seen", "Mark unread"],
  },
  "task-scheduler": {
    title: "Task Scheduler / Data Sync",
    endpoint: "/api/admin/portal/task-scheduler",
    columns: [
      { key: "appName", label: "Application" },
      { key: "lastRunTime", label: "Last run" },
      { key: "successStatus", label: "Result" },
      { key: "errorText", label: "Error detail" },
    ],
    readOnly: true,
  },
  "roles-permissions": {
    title: "User Roles & Permissions",
    endpoint: "/api/admin/portal/roles-permissions",
    columns: [
      { key: "name", label: "Role" },
      { key: "userCount", label: "Users" },
      { key: "permissionCount", label: "Permissions" },
      { key: "permissions", label: "Assigned permissions" },
      { key: "permissionIds", label: "Permission IDs" },
    ],
    fields: [
      { key: "name", label: "Role Name" },
      { key: "permissionIds", label: "Permissions", type: "permission" },
    ],
    canCreate: true,
    canEdit: true,
    canDelete: true,
  },
  settings: {
    title: "System Settings",
    endpoint: "/api/admin/portal/settings",
    columns: [
      { key: "code", label: "Setting" },
      { key: "fromName", label: "From name" },
      { key: "fromAddress", label: "From address" },
      { key: "smtpUri", label: "SMTP server" },
      { key: "smtpPort", label: "Port" },
    ],
    fields: [
      { key: "code", label: "Setting code" },
      { key: "fromName", label: "From name" },
      { key: "fromAddress", label: "From address", type: "email" },
      { key: "smtpUsername", label: "SMTP username" },
      { key: "smtpPassword", label: "SMTP password", type: "password" },
      { key: "smtpUri", label: "SMTP server" },
      { key: "smtpPort", label: "SMTP port", type: "number" },
    ],
    canCreate: true,
    canEdit: true,
    canDelete: false,
  },
  profile: {
    title: "Profile / Theme / Preferences",
    endpoint: "/api/admin/portal/profile",
    columns: [
      { key: "name", label: "Name" },
      { key: "email", label: "Email address" },
      { key: "employeeCode", label: "Employee code" },
      { key: "roles", label: "Roles" },
    ],
    fields: [
      { key: "firstName", label: "First Name" },
      { key: "lastName", label: "Last Name" },
      { key: "theme", label: "Theme", type: "theme" },
    ],
    canCreate: false,
    canEdit: true,
    canDelete: false,
  },
  subscriptions: {
    title: "Subscription",
    endpoint: "/api/admin/portal/subscriptions",
    columns: [
      { key: "name", label: "Subscription" },
      { key: "action", label: "Action" },
      { key: "amount", label: "Amount" },
      { key: "duration", label: "Duration (days)" },
      { key: "type", label: "Type" },
      { key: "status", label: "Status" },
    ],
    canCreate: true,
    canEdit: true,
    canDelete: true,
  },
  departments: {
    title: "Directorate",
    endpoint: "/api/admin/portal/departments",
    columns: [
      { key: "name", label: "Directorate" },
      { key: "employeeCount", label: "Assigned employees" },
    ],
    fields: [{ key: "name", label: "Directorate" }],
    canCreate: true,
    canEdit: true,
    canDelete: true,
  },
  groups: {
    title: "Security Group",
    endpoint: "/api/admin/portal/groups",
    columns: [{ key: "name", label: "Group name" }],
    fields: [{ key: "name", label: "Group Name" }],
    canCreate: true,
    canEdit: true,
    canDelete: true,
  },
  "user-group-mappings": {
    title: "User Group Mapping",
    endpoint: "/api/admin/portal/user-group-mappings",
    columns: [
      { key: "employee", label: "Employee" },
      { key: "groups", label: "Groups" },
    ],
    fields: [{ key: "groupIds", label: "Security groups", type: "group" }],
    canCreate: false,
    canEdit: false,
    canDelete: false,
  },
};

const navigation = [
  {
    id: "163",
    path: "/admin",
    label: "Home Dashboard",
    icon: "/assets/a6ed2441-b2cd-433d-a6cc-f57a7cea9c20.svg",
    iconAlt: "",
  },
  {
    id: "164",
    path: "/processing/pending",
    label: "Ready to Process",
    icon: "/assets/cf9a0ea1-92c5-4ec8-a31a-40d1a3b6da63.svg",
    iconAlt: "",
  },
  {
    id: "165",
    path: "/admin/rules",
    label: "Ready to Process Setting",
    icon: "/assets/72c024a6-ae3e-4bdc-8686-eee2a4eb1906.svg",
    iconAlt: "",
  },
  {
    id: "166",
    path: "/directorates",
    label: "Directorate",
    icon: "/assets/7cb3928f-a938-404b-b529-4b9a2dbcded7.svg",
    iconAlt: "",
  },
  {
    id: "172",
    path: "/employees",
    label: "Employee",
    icon: "/assets/37d106c9-436d-4445-a243-68bea6868c48.svg",
    iconAlt: "",
  },
  {
    id: "167",
    path: "/office-codes",
    label: "Office Code",
    icon: "/assets/395468bd-8b2d-4668-8d13-3c766dff2e46.svg",
    iconAlt: "",
  },
  {
    id: "175",
    path: "/admin/subscriptions",
    label: "Subscription",
    icon: "/assets/2ba02f2e-0424-4057-b52e-1535082a4e2e.svg",
    iconAlt: "",
  },
  {
    id: "179",
    path: "/admin/security-groups",
    label: "Security Group",
    icon: "/assets/4d4b1888-fec9-4e8f-bf43-692ee374a1a9.svg",
    iconAlt: "",
  },
  {
    id: "180",
    path: "/admin/user-group-mappings",
    label: "User Group Mapping",
    icon: "/assets/ab9ea131-c8b8-41b2-8fc3-d2d0d91234e7.svg",
    iconAlt: "",
  },
  {
    id: "181",
    path: "/admin/group-access",
    label: "Group Access Control",
    icon: "/assets/6581676d-d014-46e5-a473-15b5de7ced7c.svg",
    iconAlt: "",
  },
  {
    id: "171",
    path: "/admin/reports/member-login",
    label: "Member Login Details",
    icon: "/assets/bac203d0-ece7-4c71-9804-0fe13bcd1806.svg",
    iconAlt: "",
  },
  {
    id: "172",
    path: "/admin/reports/subscriptions",
    label: "Subscription Details",
    icon: "/assets/f3672330-fb90-44b9-8e7b-e63960cafa80.svg",
    iconAlt: "",
  },
  {
    id: "173",
    path: "/admin/reports/disclaimed",
    label: "Disclaimed CusDecs",
    icon: "/assets/35138c94-e27e-46c9-90ff-81f0d5ff9861.svg",
    iconAlt: "",
  },
  {
    id: "174",
    path: "/admin/reports/members",
    label: "Member Details",
    icon: "/assets/f30e802f-93a5-4836-a5a9-32471cb9129d.svg",
    iconAlt: "",
  },
  {
    id: "176",
    path: "/admin/companies",
    label: "Company Details",
    icon: "/assets/816499ab-12e8-4813-b3bf-da342dce890f.svg",
    iconAlt: "",
  },
  {
    id: "179",
    path: "/admin/settings",
    label: "System Settings",
    icon: "/assets/f30e802f-93a5-4836-a5a9-32471cb9129d.svg",
    iconAlt: "",
  },
];

const screenRoutes: Record<string, string> = {
  "163": "/admin",
  "164": "/processing/pending",
  "165": "/processing/in-progress",
  "166": "/processing/rejected",
  "167": "/processing-settings",
  "168": "/processing-settings/new",
  "169": "/directorates",
  "170": "/directorates/new",
  "171": "/directorates/edit/d1",
  "172": "/employees",
  "173": "/employees/new",
  "174": "/employees/edit/e1",
  "175": "/subscriptions",
  "176": "/admin/companies",
  "179": "/security-groups",
  "180": "/user-group-mapping",
  "181": "/group-access",
};

const routeAliases: Array<[string, string]> = [
  ["/group-access", "/admin/group-access"],
  ["/reports/member-login", "/admin/reports/member-login"],
  ["/reports/subscriptions", "/admin/reports/subscriptions"],
  ["/reports/disclaimed", "/admin/reports/disclaimed"],
  ["/reports/members", "/admin/reports/members"],
  ["/companies", "/admin/companies"],
  ["/company-details", "/admin/companies"],
  ["/admin/company-details", "/admin/companies"],
  ["/admin/notifications", "/admin/reports/disclaimed"],
  ["/admin/processing", "/processing"],
  ["/admin/rules", "/processing-settings"],
  ["/admin/directorates", "/directorates"],
  ["/admin/employees", "/employees"],
  ["/admin/office-codes", "/office-codes"],
  ["/admin/subscriptions", "/subscriptions"],
  ["/admin/security-groups", "/security-groups"],
  ["/admin/groups", "/security-groups"],
  ["/admin/user-group-mappings", "/user-group-mapping"],
];

function matchesPathPrefix(path: string, prefix: string): boolean {
  return path === prefix || path.startsWith(`${prefix}/`);
}

function readRoute(pathname: string): string {
  const screen = pathname.replace(/^\/screens\//, "");
  const route = screenRoutes[screen] ?? pathname;
  const alias = routeAliases.find(([publicPath]) =>
    matchesPathPrefix(route, publicPath),
  );
  return alias
    ? `${alias[1]}${route.slice(alias[0].length)}`
    : route;
}

function toPublicRoute(route: string): string {
  const alias = routeAliases.find(([, internalPath]) =>
    matchesPathPrefix(route, internalPath),
  );
  return alias
    ? `${alias[0]}${route.slice(alias[1].length)}`
    : route;
}

function getScreen(route: string): number {
  if (route.startsWith("/processing/")) {
    if (route.endsWith("in-progress")) return 165;
    if (route.endsWith("rejected")) return 166;
    return 164;
  }
  if (route.startsWith("/processing-settings")) {
    return route.endsWith("/new") ? 168 : 167;
  }
  if (route.startsWith("/directorates")) {
    return route.includes("/new") ? 170 : route.includes("/edit/") ? 171 : 169;
  }
  if (route.startsWith("/employees")) {
    return route.includes("/new") ? 173 : route.includes("/edit/") ? 174 : 172;
  }
  if (route.startsWith("/office-codes")) return 167;
  if (route.startsWith("/subscriptions")) return 175;
  if (route.startsWith("/security-groups")) return 179;
  if (route === "/user-group-mapping") return 180;
  if (route.startsWith("/admin/employees")) {
    return route.includes("/edit/") ? 174 : route.endsWith("/new") ? 173 : 172;
  }
  if (route.startsWith("/admin/rules")) {
    return route.endsWith("/new") || route.includes("/edit/") ? 168 : 167;
  }
  if (route.startsWith("/admin/departments")) {
    return route.includes("/edit/") ? 171 : route.endsWith("/new") ? 170 : 169;
  }
  if (route.startsWith("/admin/declarations")) return 164;
  if (route.startsWith("/admin/subscription-requests")) return 175;
  if (route.startsWith("/admin/subscriptions")) return 175;
  if (route.startsWith("/admin/roles-permissions")) return 175;
  if (route.startsWith("/admin/companies")) return 176;
  if (route.startsWith("/admin/groups")) return 179;
  if (route.startsWith("/admin/user-group-mappings")) return 180;
  if (route.startsWith("/admin/company-member-mappings")) return 169;
  if (route.startsWith("/admin/profile")) return 180;
  const navigationItem = navigation.find(
    (item) =>
      route === item.path ||
      (item.path !== "/admin" && route.startsWith(`${item.path}/`)),
  );
  if (navigationItem) return Number(navigationItem.id);
  return route === "/admin" ? 163 : 169;
}

function isNavigationActive(path: string, route: string): boolean {
  if (path === "/processing/pending") return route.startsWith("/processing/");
  if (path === "/admin/subscriptions") return route.startsWith("/subscriptions");
  if (path === "/office-codes") return route.startsWith("/office-codes");
  if (path === "/employees") {
    return route.startsWith("/employees") || route.startsWith("/admin/employees");
  }
  if (
    route === path ||
    (path !== "/admin" && route.startsWith(`${path}/`))
  ) {
    return true;
  }
  if (path === "/admin/rules") return route.startsWith("/processing-settings");
  if (path === "/admin/employees") return route.startsWith("/employees");
  if (path === "/admin/security-groups") return route.startsWith("/security-groups");
  if (path === "/admin/user-group-mappings") {
    return route === "/user-group-mapping";
  }
  return false;
}

function resolvePage(route: string): {
  key: string;
  definition: ResourceDefinition;
} | null {
  if (route === "/admin/reports/member-login") {
    return {
      key: "member-login-details",
      definition: resourcePages["member-login-details"],
    };
  }
  if (route.startsWith("/processing/")) {
    const status = route.endsWith("in-progress")
      ? "in-progress"
      : route.endsWith("rejected")
        ? "rejected"
        : "pending";
    return {
      key: "declarations",
      definition: {
        ...resourcePages.declarations,
        title: "Ready to Process",
        endpoint: `${resourcePages.declarations.endpoint}?status=${status}`,
      },
    };
  }
  if (route.startsWith("/processing-settings")) {
    return { key: "rules", definition: resourcePages.rules };
  }
  if (route.startsWith("/directorates")) {
    return { key: "departments", definition: resourcePages.departments };
  }
  if (route.startsWith("/employees")) {
    return { key: "employees", definition: resourcePages.employees };
  }
  if (route.startsWith("/office-codes")) {
    return { key: "office-codes", definition: resourcePages["office-codes"] };
  }
  if (route.startsWith("/security-groups")) {
    return { key: "groups", definition: resourcePages.groups };
  }
  if (route === "/user-group-mapping") {
    return {
      key: "user-group-mappings",
      definition: resourcePages["user-group-mappings"],
    };
  }
  if (route.startsWith("/subscriptions")) {
    return { key: "subscriptions", definition: resourcePages.subscriptions };
  }

  const key = route.replace(/^\/admin\/?/, "").split("/")[0];
  if (key === "" || key === "admin") return null;
  const definition = resourcePages[key];
  return definition ? { key, definition } : null;
}

function displayValue(value: unknown, key: string): string {
  if (value === null || value === undefined || value === "") return "—";
  if (typeof value === "boolean") return value ? "Active" : "Inactive";
  if (typeof value === "number") return formatNumber(value);
  if (
    typeof value === "string" &&
    (key.toLowerCase().includes("datetime") ||
      key.toLowerCase().includes("date") ||
      key.toLowerCase().includes("time"))
  ) {
    return formatDateTime(value);
  }
  if (Array.isArray(value)) return value.join(", ");
  if (typeof value === "object") return JSON.stringify(value);
  return String(value);
}

function modalTitle(
  pageKey: string,
  definition: ResourceDefinition,
  isNew: boolean,
  route: string,
): string {
  if (pageKey === "departments") return isNew ? "Add New Directorate" : "Edit Directorate";
  if (pageKey === "employees") return isNew ? "Add Employee" : "Update Employee";
  if (pageKey === "office-codes") return isNew ? "Add Office Code" : "Edit Office Code";
  if (pageKey === "groups") {
    return isNew ? "Add New Security Group" : "Edit Security Group";
  }
  if (pageKey === "rules" && route.startsWith("/processing-settings")) {
    return isNew ? "Add Ready to Process Setting" : "Edit Ready to Process Setting";
  }
  return `${isNew ? "Add" : "Update"} ${definition.title.replace(/ Management| Requests/, "")}`;
}

function modalSubmitLabel(pageKey: string, isNew: boolean, route: string): string {
  if (pageKey === "departments") return isNew ? "Save Directorate" : "Update Directorate";
  if (pageKey === "employees") return isNew ? "Save Employee" : "Update Employee";
  if (pageKey === "office-codes") return "Save Office Code";
  if (pageKey === "groups") return isNew ? "Save Group" : "Update Group";
  if (pageKey === "rules" && route.startsWith("/processing-settings")) return "Save Setting";
  return isNew ? "Save" : "Update";
}

function Sidebar({
  route,
  profile,
  profileError,
}: {
  route: string;
  profile: AdminProfile | null;
  profileError: string;
}) {
  const { logout } = useAuth();
  const navigate = useNavigate();
  const [isMobile, setIsMobile] = useState(() =>
    window.matchMedia("(max-width: 768px)").matches,
  );
  const [mobileMenuOpen, setMobileMenuOpen] = useState(false);
  const [menuOpen, setMenuOpen] = useState(false);
  const [themeMenuOpen, setThemeMenuOpen] = useState(false);
  const [theme, setTheme] = useState<ThemePreference>(readThemePreference);
  const menuRef = useRef<HTMLDivElement>(null);
  const menuTriggerRef = useRef<HTMLButtonElement>(null);
  const themeMenuRef = useRef<HTMLDivElement>(null);
  const themeTriggerRef = useRef<HTMLButtonElement>(null);
  const [tip, setTip] = useState<{ label: string; top: number; left: number } | null>(null);

  useEffect(() => {
    const media = window.matchMedia("(max-width: 768px)");
    const onChange = () => {
      setIsMobile(media.matches);
      setMobileMenuOpen(false);
      setMenuOpen(false);
      setThemeMenuOpen(false);
    };
    media.addEventListener("change", onChange);
    return () => media.removeEventListener("change", onChange);
  }, []);

  useEffect(() => {
    setMobileMenuOpen(false);
    setMenuOpen(false);
    setThemeMenuOpen(false);
    setTip(null);
  }, [route]);

  useEffect(() => {
    if (!menuOpen && !themeMenuOpen) return undefined;

    const onDocumentMouseDown = (event: globalThis.MouseEvent) => {
      if (menuOpen &&
        event.target instanceof Node &&
        menuRef.current &&
        !menuRef.current.contains(event.target)
      ) {
        setMenuOpen(false);
      }
      if (
        themeMenuOpen &&
        event.target instanceof Node &&
        themeMenuRef.current &&
        !themeMenuRef.current.contains(event.target)
      ) {
        setThemeMenuOpen(false);
      }
    };
    const onDocumentKeyDown = (event: KeyboardEvent) => {
      if (event.key === "Escape") {
        if (themeMenuOpen) {
          setThemeMenuOpen(false);
          themeTriggerRef.current?.focus();
        } else if (menuOpen) {
          setMenuOpen(false);
          menuTriggerRef.current?.focus();
        }
      }
    };

    document.addEventListener("mousedown", onDocumentMouseDown);
    document.addEventListener("keydown", onDocumentKeyDown);
    return () => {
      document.removeEventListener("mousedown", onDocumentMouseDown);
      document.removeEventListener("keydown", onDocumentKeyDown);
    };
  }, [menuOpen, themeMenuOpen]);

  const profileName =
    profile?.name?.trim() ||
    [profile?.firstName, profile?.lastName].filter(Boolean).join(" ").trim();
  const initials =
    profileName
      ?.split(/\s+/)
      .filter(Boolean)
      .slice(0, 2)
      .map((part) => part[0])
      .join("")
      .toUpperCase() ?? "";
  const profileLabel = profileName
    ? `Open profile and preferences for ${profileName}`
    : profileError
      ? `Profile details unavailable: ${profileError}`
      : "Profile details are loading";

  const showTip = (
    event: MouseEvent<HTMLElement> | FocusEvent<HTMLElement>,
    label: string,
  ) => {
    if (window.matchMedia("(max-width: 860px)").matches) return;
    const rect = event.currentTarget.getBoundingClientRect();
    setTip({ label, top: rect.top + rect.height / 2, left: rect.right + 12 });
  };
  const hideTip = () => setTip(null);

  const selectTheme = (nextTheme: ThemePreference) => {
    window.localStorage.setItem("cdns-admin-theme", nextTheme);
    document.documentElement.dataset.theme = nextTheme;
    setTheme(nextTheme);
    setThemeMenuOpen(false);
    setMobileMenuOpen(false);
  };

  const handleLogout = async () => {
    setMenuOpen(false);
    setThemeMenuOpen(false);
    setMobileMenuOpen(false);
    await logout();
    navigate("/login");
  };

  if (isMobile) {
    return (
      <header className="pl-mobile-bar">
        <div className="pl-mobile-bar__left">
          <Link to="/admin" className="pl-mobile-bar__logo" aria-label="CDNS dashboard">
            <Asset name="imgSriLankaCustomsLogo3" screen={163} alt="" />
          </Link>
        </div>
        <div className="pl-mobile-nav-wrap">
          <button
            type="button"
            className="pl-iconbtn"
            aria-label="Menu"
            aria-haspopup="true"
            aria-expanded={mobileMenuOpen}
            aria-controls={mobileMenuOpen ? "pl-mobile-nav" : undefined}
            onClick={() => setMobileMenuOpen((open) => !open)}
          >
            <span aria-hidden="true">•••</span>
          </button>
          {mobileMenuOpen && (
            <nav id="pl-mobile-nav" className="pl-mobile-nav" aria-label="Navigation">
              {navigation.map((item) => (
                <Link
                  key={item.path}
                  to={toPublicRoute(item.path)}
                  className={`pl-mobile-nav__item${isNavigationActive(item.path, route) ? " is-active" : ""}`}
                  onClick={() => setMobileMenuOpen(false)}
                >
                  <img src={item.icon} alt="" width={18} height={18} aria-hidden="true" />
                  <span>{item.label}</span>
                </Link>
              ))}
              <div className="pl-mobile-nav__divider" />
              <section className="pl-mobile-nav__theme" aria-label="Theme preference">
                <h2>
                  <SunMoon size={18} aria-hidden="true" />
                  Theme
                </h2>
                <div className="pl-mobile-nav__theme-options">
                  {themeOptions.map(({ value, label, Icon }) => (
                    <button
                      key={value}
                      type="button"
                      className={`pl-mobile-nav__item pl-mobile-nav__theme-option${theme === value ? " is-selected" : ""}`}
                      aria-pressed={theme === value}
                      onClick={() => selectTheme(value)}
                    >
                      <Icon size={18} aria-hidden="true" />
                      <span>{label}</span>
                    </button>
                  ))}
                </div>
              </section>
              <Link
                className="pl-mobile-nav__item"
                to="/admin/profile"
                onClick={() => setMobileMenuOpen(false)}
              >
                <Settings size={18} aria-hidden="true" />
                <span>Settings</span>
              </Link>
              <div className="pl-mobile-nav__divider" />
              <div className="pl-rail__menu-head">
                <span className="pl-rail__menu-name">{profileName || "Account"}</span>
                <span className="pl-rail__menu-sub">{profile?.email || profileError || " "}</span>
              </div>
              <button
                type="button"
                className="pl-mobile-nav__item"
                onClick={() => {
                  setMobileMenuOpen(false);
                  navigate("/admin/profile");
                }}
              >
                <UserRound size={18} aria-hidden="true" />
                <span>Profile</span>
              </button>
              <button
                type="button"
                className="pl-mobile-nav__item pl-mobile-nav__item--danger"
                onClick={handleLogout}
              >
                <LogOut size={18} aria-hidden="true" />
                <span>Log out</span>
              </button>
            </nav>
          )}
        </div>
      </header>
    );
  }

  return (
    <>
    <aside className="sidebar pl-rail" aria-label="Admin sidebar">
      <Link to="/admin" className="brand pl-rail__crest" aria-label="CDNS dashboard">
        <Asset name="imgSriLankaCustomsLogo3" screen={163} alt="" />
      </Link>
      <nav className="pl-rail__nav" aria-label="Main navigation">
        {navigation.map((item) => (
          <Link
            to={toPublicRoute(item.path)}
            key={item.path}
            className={`nav-item pl-rail__item ${isNavigationActive(item.path, route) ? "selected is-active" : ""}`}
            aria-label={item.label}
            aria-current={isNavigationActive(item.path, route) ? "page" : undefined}
            onMouseEnter={(event) => showTip(event, item.label)}
            onMouseLeave={hideTip}
            onFocus={(event) => showTip(event, item.label)}
            onBlur={hideTip}
            onClick={hideTip}
          >
            <img
              className="nav-icon"
              src={item.icon}
              alt={item.iconAlt}
              width={20}
              height={20}
              loading="lazy"
              decoding="async"
              aria-hidden="true"
              data-nav-icon
            />
          </Link>
        ))}
      </nav>
      <div className="sidebar-utilities">
        <div className="pl-rail__theme-wrap" ref={themeMenuRef}>
          <button
            ref={themeTriggerRef}
            type="button"
            className="nav-item utility pl-rail__item"
            aria-label="Theme options"
            aria-haspopup="menu"
            aria-expanded={themeMenuOpen}
            aria-controls={themeMenuOpen ? "admin-theme-menu" : undefined}
            onClick={() => {
              hideTip();
              setMenuOpen(false);
              setThemeMenuOpen((open) => !open);
            }}
            onMouseEnter={(event) =>
              showTip(
                event,
                `Theme: ${themeOptions.find((option) => option.value === theme)?.label ?? "System"}`,
              )
            }
            onMouseLeave={hideTip}
            onFocus={(event) =>
              showTip(
                event,
                `Theme: ${themeOptions.find((option) => option.value === theme)?.label ?? "System"}`,
              )
            }
            onBlur={hideTip}
          >
            <SunMoon size={20} aria-hidden="true" />
          </button>
          {themeMenuOpen && (
            <div
              id="admin-theme-menu"
              className="pl-rail__menu pl-rail__theme-menu"
              role="menu"
              aria-label="Theme preference"
            >
              {themeOptions.map(({ value, label, Icon }) => (
                <button
                  key={value}
                  type="button"
                  role="menuitemradio"
                  aria-checked={theme === value}
                  className={`pl-rail__menu-item pl-rail__theme-option${theme === value ? " is-selected" : ""}`}
                  onClick={() => selectTheme(value)}
                >
                  <Icon size={16} aria-hidden="true" />
                  {label}
                </button>
              ))}
            </div>
          )}
        </div>
        <Link
          className="nav-item utility pl-rail__item"
          to="/admin/profile"
          aria-label="Settings"
          onMouseEnter={(event) => showTip(event, "Settings")}
          onMouseLeave={hideTip}
          onFocus={(event) => showTip(event, "Settings")}
          onBlur={hideTip}
          onClick={hideTip}
        >
          <Settings size={20} aria-hidden="true" />
        </Link>
        <div className="pl-rail__avatar-wrap" ref={menuRef}>
          <button
            ref={menuTriggerRef}
            type="button"
            className="avatar pl-rail__avatar"
            aria-haspopup="menu"
            aria-expanded={menuOpen}
            aria-controls={menuOpen ? "admin-account-menu" : undefined}
            aria-label={profileName ? `Account menu for ${profileName}` : "Account menu"}
            onClick={() => {
              hideTip();
              setThemeMenuOpen(false);
              setMenuOpen((open) => !open);
            }}
            onMouseEnter={(event) => showTip(event, profileLabel)}
            onMouseLeave={hideTip}
            onFocus={(event) => showTip(event, profileLabel)}
            onBlur={hideTip}
          >
            {initials || (profileError ? "!" : "…")}
          </button>
          {menuOpen && (
            <div id="admin-account-menu" className="pl-rail__menu" role="menu">
              <div className="pl-rail__menu-head">
                <span className="pl-rail__menu-name">{profileName || "Account"}</span>
                <span className="pl-rail__menu-sub">{profile?.email || profileError || " "}</span>
              </div>
              <button
                type="button"
                role="menuitem"
                className="pl-rail__menu-item"
                onClick={() => {
                  setMenuOpen(false);
                  navigate("/admin/profile");
                }}
              >
                <UserRound size={16} aria-hidden="true" />
                Profile
              </button>
              <button
                type="button"
                role="menuitem"
                className="pl-rail__menu-item pl-rail__menu-item--danger"
                onClick={handleLogout}
              >
                <LogOut size={16} aria-hidden="true" />
                Log out
              </button>
            </div>
          )}
        </div>
      </div>
    </aside>
    {tip && createPortal(
      <div className="pl-tooltip" role="tooltip" style={{ top: tip.top, left: tip.left }}>
        {tip.label}
      </div>,
      document.body,
    )}
    </>
  );
}

function Dashboard() {
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [refreshKey, setRefreshKey] = useState(0);
  const [cusdecs, setCusdecs] = useState<CusDecDashboard | null>(null);
  const [members, setMembers] = useState<MemberDashboard | null>(null);
  const [subscriptions, setSubscriptions] =
    useState<SubscriptionStatus | null>(null);
  const [syncStatus, setSyncStatus] = useState<SyncStatusItem[] | null>(null);

  useEffect(() => {
    let active = true;
    setLoading(true);
    setError("");
    Promise.all([
      apiGet<CusDecDashboard>("/api/admin/dashboard/cusdec-acknowledgement"),
      apiGet<MemberDashboard>("/api/admin/dashboard/member-details"),
      apiGet<SubscriptionStatus>("/api/admin/dashboard/subscription-status"),
      apiGet<SyncStatusItem[]>("/api/admin/dashboard/sync-status"),
    ])
      .then(([cusDecData, memberData, subscriptionData, syncData]) => {
        if (!Array.isArray(syncData)) {
          throw new Error("The sync-status response was not a list.");
        }
        const numericValues = [
          cusDecData.totalCusDecs,
          cusDecData.acknowledgedCusDecs,
          cusDecData.disclaimedCusDecs,
          cusDecData.pendingCusDecs,
          memberData.totalMembers,
          memberData.companyMembers,
          memberData.otherMembers,
          subscriptionData.pending,
          subscriptionData.active,
          subscriptionData.expired,
          subscriptionData.pendingPercentage,
          subscriptionData.activePercentage,
          subscriptionData.expiredPercentage,
        ];
        if (!numericValues.every(Number.isFinite)) {
          throw new Error("The server returned incomplete dashboard metrics.");
        }
        if (!active) return;
        setCusdecs(cusDecData);
        setMembers(memberData);
        setSubscriptions(subscriptionData);
        setSyncStatus(syncData);
      })
      .catch((cause: unknown) => {
        if (active) {
          setError(
            cause instanceof Error
              ? cause.message
              : "The dashboard request failed.",
          );
        }
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [refreshKey]);

  if (loading) {
    return (
      <section className="card admin-state" aria-live="polite">
        <p>Loading dashboard data…</p>
      </section>
    );
  }
  if (error || !cusdecs || !members || !subscriptions || !syncStatus) {
    return (
      <section className="card admin-state request-error" role="alert">
        <h2>Dashboard request failed</h2>
        <p>{error || "The server returned an incomplete dashboard response."}</p>
        <Button onClick={() => setRefreshKey((key) => key + 1)}>Retry</Button>
      </section>
    );
  }

  const companyMembers =
    members.byStatus?.["Company Members"] ?? members.companyMembers;
  const otherMembers = members.byStatus?.["Other Members"] ?? members.otherMembers;
  const totalMembers =
    members.byStatus?.["Total Members"] ?? members.totalMembers;
  const totalSubscriptions =
    subscriptions.pending + subscriptions.active + subscriptions.expired;
  const totalCusdecs =
    cusdecs.totalCusDecs ||
    cusdecs.acknowledgedCusDecs +
      cusdecs.disclaimedCusDecs +
      cusdecs.pendingCusDecs;
  const isEmpty =
    totalCusdecs === 0 &&
    totalMembers === 0 &&
    totalSubscriptions === 0 &&
    syncStatus.length === 0;
  const pendingStop = totalSubscriptions
    ? (subscriptions.pending / totalSubscriptions) * 100
    : 0;
  const activeStop = totalSubscriptions
    ? pendingStop + (subscriptions.active / totalSubscriptions) * 100
    : 0;
  const donutLabels = totalSubscriptions
    ? [
        { label: "Pending", value: subscriptions.pending, start: 0, end: pendingStop },
        { label: "Active", value: subscriptions.active, start: pendingStop, end: activeStop },
        { label: "Expired", value: subscriptions.expired, start: activeStop, end: 100 },
      ]
        .filter((item) => item.value > 0)
        .map((item) => {
          const angle = (((item.start + item.end) / 2) * 3.6 - 90) * (Math.PI / 180);
          const radius = 88;
          return {
            ...item,
            left: `${50 + (Math.cos(angle) * radius * 100) / 252}%`,
            top: `${50 + (Math.sin(angle) * radius * 100) / 252}%`,
          };
        })
    : [];

  return (
    <>
      <section className="command-center">
        <BannerScene />
        <div className="command-copy">
          <p className="eyebrow">Workspace command center</p>
          <h2>
            Everything important,
            <br />
            <span>in one clear view.</span>
          </h2>
          <p>Track declarations, subscriptions, and actions that need your attention.</p>
        </div>
      </section>

      <div className="section-title">
        <p className="eyebrow">Live performance</p>
        <h2>Workspace activity</h2>
      </div>
      <div className="dashboard-grid">
        <section className="subscription-chart card">
          <div className="card-heading">
            <h3>Subscription</h3>
            <Button
              className="icon-button"
              aria-label="Refresh dashboard data"
              onClick={() => setRefreshKey((key) => key + 1)}
            >
              ↻
            </Button>
          </div>
          <div className="chart-layout">
            <div
              className={`admin-donut ${totalSubscriptions === 0 ? "empty" : ""}`}
              role="img"
              aria-label={
                totalSubscriptions === 0
                  ? "No subscription records"
                  : `Subscriptions: ${formatNumber(subscriptions.pending)} pending, ${formatNumber(subscriptions.active)} active, ${formatNumber(subscriptions.expired)} expired`
              }
              style={{
                background:
                  totalSubscriptions === 0
                    ? "#e2e8f0"
                    : `conic-gradient(#fbbf24 0 ${pendingStop}%, #06b6d4 ${pendingStop}% ${activeStop}%, #f43f5e ${activeStop}% 100%)`,
              }}
            >
              {donutLabels.map((item) => (
                <span
                  className="donut-segment-label"
                  key={item.label}
                  style={{ left: item.left, top: item.top }}
                  aria-hidden="true"
                >
                  {formatNumber(item.value)}
                </span>
              ))}
              <div className="donut-center">
                <span>All Subscription</span>
                <strong>{formatNumber(totalSubscriptions)}</strong>
              </div>
            </div>
            <div className="chart-legend">
              {[
                {
                  label: "Pending",
                  value: subscriptions.pending,
                  percent: subscriptions.pendingPercentage,
                  color: "#fbbf24",
                },
                {
                  label: "Active",
                  value: subscriptions.active,
                  percent: subscriptions.activePercentage,
                  color: "#06b6d4",
                },
                {
                  label: "Expired",
                  value: subscriptions.expired,
                  percent: subscriptions.expiredPercentage,
                  color: "#f43f5e",
                },
              ].map((item) => (
                <div className="legend-row" key={item.label}>
                  <span
                    className="legend-dot"
                    style={{ background: item.color }}
                    aria-hidden="true"
                  />
                  <div>
                    <span>{item.label}</span>
                    <p>
                      <strong>{formatNumber(item.value)}</strong>{" "}
                      <small>({item.percent.toFixed(1)}%)</small>
                    </p>
                  </div>
                </div>
              ))}
            </div>
          </div>
        </section>
        <section className="customs-stream card" aria-label="Priority Customs Stream">
          <div className="card-heading">
            <h3>Priority Customs Stream</h3>
            <span className="live-badge">Live alerts</span>
          </div>
          {syncStatus.length === 0 ? (
            <p className="admin-inline-empty">No sync applications are configured.</p>
          ) : (
            syncStatus.map((item) => (
              <article className="stream-item" key={item.appName}>
                <span
                  className={
                    item.lastRunTime === null
                      ? item.successStatus
                        ? "neutral-dot"
                        : "red-dot"
                      : item.successStatus
                        ? "green-dot"
                        : "red-dot"
                  }
                  aria-hidden="true"
                />
                <div>
                  <h4>{item.appName}</h4>
                  <p>
                    {item.lastRunTime === null
                      ? item.successStatus
                        ? "No synchronization recorded"
                        : "No successful synchronization recorded"
                      : item.successStatus
                        ? "Data was last synchronized successfully on"
                        : "Last synchronization failed on"}
                    {item.lastRunTime === null ? " · " : " "}
                    <strong>{formatDateTime(item.lastRunTime)}</strong>
                  </p>
                  {!item.successStatus && item.errorText && (
                    <p className="sync-error">{item.errorText}</p>
                  )}
                </div>
              </article>
            ))
          )}
        </section>
      </div>
      <div className="section-title glance">
        <div>
          <p className="eyebrow">At a glance</p>
          <h2>Key numbers</h2>
        </div>
        <div className="pending-summary" aria-label="Pending CusDecs">
          <span>Pending CusDecs</span>
          <strong>{formatNumber(cusdecs.pendingCusDecs)}</strong>
        </div>
      </div>
      <div className="dashboard-grid key-numbers">
        <section className="card">
          <h3>CusDecs</h3>
          <dl>
            {[
              ["Total CusDecs", cusdecs.totalCusDecs],
              ["Acknowledged CusDecs", cusdecs.acknowledgedCusDecs],
              ["Disclaimed CusDecs", cusdecs.disclaimedCusDecs],
            ].map(([label, value]) => (
              <div key={label}>
                <dt>{label}</dt>
                <dd>{formatNumber(Number(value))}</dd>
              </div>
            ))}
          </dl>
        </section>
        <section className="card">
          <h3>Members</h3>
          <dl>
            {[
              ["Total Members", totalMembers],
              ["Company Members", companyMembers],
              ["Other Members", otherMembers],
            ].map(([label, value]) => (
              <div key={label}>
                <dt>{label}</dt>
                <dd>{formatNumber(Number(value))}</dd>
              </div>
            ))}
          </dl>
        </section>
      </div>
      {isEmpty && (
        <p className="admin-inline-empty" role="status">
          No dashboard records have been recorded yet.
        </p>
      )}
    </>
  );
}

function ReadyToProcessConsigneePicker({
  options,
  selected,
  onChange,
  onDirty,
}: {
  options: PortalRow[];
  selected: string[];
  onChange: (values: string[]) => void;
  onDirty: () => void;
}) {
  const [availableQuery, setAvailableQuery] = useState("");
  const [assignedQuery, setAssignedQuery] = useState("");
  const [selectedAvailable, setSelectedAvailable] = useState<string[]>([]);
  const [selectedAssigned, setSelectedAssigned] = useState<string[]>([]);
  const [searchedOptions, setSearchedOptions] = useState<PortalRow[]>([]);
  const [searchLoading, setSearchLoading] = useState(false);
  const [searchError, setSearchError] = useState("");

  useEffect(() => {
    const search = availableQuery.trim();
    if (search.length < 4) return;

    let active = true;
    const timer = window.setTimeout(() => {
      setSearchLoading(true);
      void apiGet<PortalRow[]>(
        `/api/admin/portal/consignee-options?search=${encodeURIComponent(search)}`,
      )
        .then((result) => {
          if (!Array.isArray(result)) {
            throw new Error("The server returned an invalid consignee list.");
          }
          if (active) setSearchedOptions(result);
        })
        .catch((cause: unknown) => {
          if (active) {
            setSearchError(
              cause instanceof Error
                ? cause.message
                : "Could not search consignee TINs.",
            );
          }
        })
        .finally(() => {
          if (active) setSearchLoading(false);
        });
    }, 250);
    return () => {
      active = false;
      window.clearTimeout(timer);
    };
  }, [availableQuery]);

  function updateAvailableQuery(value: string) {
    setAvailableQuery(value);
    setSearchError("");
    setSearchedOptions([]);
    if (value.trim().length < 4) setSearchLoading(false);
  }

  const allOptions = useMemo(() => {
    const byId = new Map<string, PortalRow>();
    for (const option of [...options, ...searchedOptions]) {
      const id = String(option.id);
      byId.set(id, { ...option, id, name: option.name ?? id });
    }
    return Array.from(byId.values());
  }, [options, searchedOptions]);
  const unfilteredAvailableOptions = useMemo(
    () =>
      allOptions.filter(
        (option) => !selected.includes(String(option.id)),
      ),
    [allOptions, selected],
  );
  const availableOptions = useMemo(
    () =>
      unfilteredAvailableOptions.filter((option) =>
        String(option.name ?? option.id)
          .toLowerCase()
          .includes(availableQuery.trim().toLowerCase()),
      ),
    [availableQuery, unfilteredAvailableOptions],
  );
  const assignedOptions = useMemo(
    () =>
      selected
        .map((id): PortalRow => ({ id, name: id }))
        .filter((option) =>
          String(option.name)
            .toLowerCase()
            .includes(assignedQuery.trim().toLowerCase()),
        ),
    [assignedQuery, selected],
  );

  function moveAvailable(all: boolean) {
    const source = all ? unfilteredAvailableOptions : availableOptions;
    const ids = source
      .filter((option) => all || selectedAvailable.includes(String(option.id)))
      .map((option) => String(option.id));
    if (ids.length === 0) return;
    onChange(Array.from(new Set([...selected, ...ids])));
    onDirty();
    setSelectedAvailable([]);
    setSelectedAssigned([]);
  }

  function moveAssigned(all: boolean) {
    const source = all
      ? selected.map((id): PortalRow => ({ id, name: id }))
      : assignedOptions;
    const ids = source
      .filter((option) => all || selectedAssigned.includes(String(option.id)))
      .map((option) => String(option.id));
    if (ids.length === 0) return;
    onChange(selected.filter((id) => !ids.includes(id)));
    onDirty();
    setSelectedAvailable([]);
    setSelectedAssigned([]);
  }

  return (
    <div className="ready-setting-picker">
      <section className="ready-setting-list">
        <header className="ready-setting-list-header">
          <div>
            <h3>UN-ASSIGNED</h3>
            <p>Available Consignees ({unfilteredAvailableOptions.length})</p>
          </div>
          <Button onClick={() => updateAvailableQuery("")}>Show All</Button>
        </header>
        <label className="ready-setting-search">
          <input
            type="search"
            aria-label="Filter unassigned consignees"
            placeholder="Filter consignees..."
            value={availableQuery}
            onChange={(event) => updateAvailableQuery(event.target.value)}
          />
        </label>
        <div className="ready-setting-options" role="group" aria-label="Unassigned consignees">
          {availableOptions.map((option) => {
            const id = String(option.id);
            return (
              <label className="ready-setting-option" key={id}>
                <input
                  type="checkbox"
                  checked={selectedAvailable.includes(id)}
                  onChange={(event) =>
                    setSelectedAvailable((current) =>
                      event.target.checked
                        ? [...current, id]
                        : current.filter((value) => value !== id),
                    )
                  }
                />
                <span>{String(option.name ?? id)}</span>
              </label>
            );
          })}
          {searchLoading && <p className="ready-setting-list-message">Searching…</p>}
          {!searchLoading && availableOptions.length === 0 && (
            <p className="ready-setting-list-message">
              {availableQuery.trim().length > 0 &&
              availableQuery.trim().length < 4
                ? "Enter at least 4 characters to search all consignee TINs."
                : "No available consignee TINs."}
            </p>
          )}
        </div>
      </section>

      <div className="ready-setting-transfer-controls" aria-label="Move consignee assignments">
        <Button
          className="ready-setting-transfer-button"
          aria-label="Assign all unassigned consignees"
          disabled={unfilteredAvailableOptions.length === 0}
          onClick={() => moveAvailable(true)}
        >
          &gt;&gt;
        </Button>
        <Button
          className="ready-setting-transfer-button"
          aria-label="Assign selected consignees"
          disabled={selectedAvailable.length === 0}
          onClick={() => moveAvailable(false)}
        >
          &gt;
        </Button>
        <Button
          className="ready-setting-transfer-button"
          aria-label="Unassign selected consignees"
          disabled={selectedAssigned.length === 0}
          onClick={() => moveAssigned(false)}
        >
          &lt;
        </Button>
        <Button
          className="ready-setting-transfer-button"
          aria-label="Unassign all consignees"
          disabled={selected.length === 0}
          onClick={() => moveAssigned(true)}
        >
          &lt;&lt;
        </Button>
      </div>

      <section className="ready-setting-list">
        <header className="ready-setting-list-header">
          <div>
            <h3>ASSIGNED</h3>
            <p>Selected for this rule ({selected.length})</p>
          </div>
          <Button onClick={() => setAssignedQuery("")}>Show All</Button>
        </header>
        <label className="ready-setting-search">
          <input
            type="search"
            aria-label="Filter assigned consignees"
            placeholder="Filter consignees..."
            value={assignedQuery}
            onChange={(event) => setAssignedQuery(event.target.value)}
          />
        </label>
        <div className="ready-setting-options" role="group" aria-label="Assigned consignees">
          {assignedOptions.map((option) => {
            const id = String(option.id);
            return (
              <label className="ready-setting-option" key={id}>
                <input
                  type="checkbox"
                  checked={selectedAssigned.includes(id)}
                  onChange={(event) =>
                    setSelectedAssigned((current) =>
                      event.target.checked
                        ? [...current, id]
                        : current.filter((value) => value !== id),
                    )
                  }
                />
                <span>{String(option.name ?? id)}</span>
              </label>
            );
          })}
          {assignedOptions.length === 0 && (
            <p className="ready-setting-list-message">No consignees assigned.</p>
          )}
        </div>
      </section>

      {searchError && (
        <p className="request-error-message ready-setting-search-error" role="alert">
          {searchError}
        </p>
      )}
    </div>
  );
}

function UserGroupMappingPage({ canManage }: { canManage: boolean }) {
  const [employees, setEmployees] = useState<UserGroupEmployee[]>([]);
  const [groups, setGroups] = useState<UserGroupOption[]>([]);
  const [employeeId, setEmployeeId] = useState("");
  const [assignedGroupIds, setAssignedGroupIds] = useState<string[]>([]);
  const [selectedAvailableIds, setSelectedAvailableIds] = useState<string[]>([]);
  const [selectedAssignedIds, setSelectedAssignedIds] = useState<string[]>([]);
  const [availableFilter, setAvailableFilter] = useState("");
  const [assignedFilter, setAssignedFilter] = useState("");
  const [showAllAvailable, setShowAllAvailable] = useState(false);
  const [showAllAssigned, setShowAllAssigned] = useState(false);
  const [pendingEmployeeId, setPendingEmployeeId] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState("");
  const [saveError, setSaveError] = useState("");
  const [saveMessage, setSaveMessage] = useState("");
  const [saving, setSaving] = useState(false);
  const [refreshKey, setRefreshKey] = useState(0);

  useEffect(() => {
    let active = true;
    setLoading(true);
    setLoadError("");

    void Promise.all([
      apiGet<PortalRow[]>("/api/admin/portal/user-group-mappings"),
      apiGet<PortalRow[]>("/api/admin/portal/groups"),
    ])
      .then(([employeeRows, groupRows]) => {
        if (!Array.isArray(employeeRows) || !Array.isArray(groupRows)) {
          throw new Error("The server returned invalid mapping options.");
        }

        const nextEmployees = employeeRows.map((row): UserGroupEmployee => {
          if (!row || typeof row !== "object" || !/^\d+$/.test(String(row.id))) {
            throw new Error("The server returned an invalid employee mapping.");
          }
          if (!Array.isArray(row.groupIds)) {
            throw new Error("The server returned invalid employee group assignments.");
          }
          const groupIds = row.groupIds.map((value: unknown) => {
            const id = String(value);
            if (!/^\d+$/.test(id)) {
              throw new Error("The server returned an invalid group assignment.");
            }
            return id;
          });
          return {
            id: String(row.id),
            employee:
              typeof row.employee === "string" ? row.employee.trim() : "",
            employeeCode:
              typeof row.employeeCode === "string" ? row.employeeCode.trim() : "",
            groupIds: Array.from(new Set(groupIds)),
          };
        });

        const nextGroups = groupRows.map((row): UserGroupOption => {
          if (!row || typeof row !== "object" || !/^\d+$/.test(String(row.id))) {
            throw new Error("The server returned an invalid security group.");
          }
          if (row.name !== null && typeof row.name !== "string") {
            throw new Error("The server returned an invalid security group name.");
          }
          const id = String(row.id);
          return {
            id,
            name:
              typeof row.name === "string" && row.name.trim()
                ? row.name.trim()
                : `Unnamed group (${id})`,
          };
        });

        if (active) {
          setEmployees(nextEmployees);
          setGroups(nextGroups);
        }
      })
      .catch((cause: unknown) => {
        if (active) {
          setLoadError(
            cause instanceof Error
              ? cause.message
              : "Could not load employee group mappings.",
          );
        }
      })
      .finally(() => {
        if (active) setLoading(false);
      });

    return () => {
      active = false;
    };
  }, [refreshKey]);

  const employee = employees.find((item) => item.id === employeeId);
  const originalGroupIds = employee?.groupIds ?? [];
  const mappingDirty =
    Boolean(employee) && !sameStringSet(assignedGroupIds, originalGroupIds);

  useEffect(() => {
    if (!mappingDirty) return;
    const warnBeforeUnload = (event: BeforeUnloadEvent) => {
      event.preventDefault();
      event.returnValue = "";
    };
    window.addEventListener("beforeunload", warnBeforeUnload);
    return () => window.removeEventListener("beforeunload", warnBeforeUnload);
  }, [mappingDirty]);

  const assignedIdSet = new Set(assignedGroupIds);
  const availableGroups = employee
    ? groups.filter(
        (group) =>
          !assignedIdSet.has(group.id) &&
          group.name.toLowerCase().includes(availableFilter.trim().toLowerCase()),
      )
    : [];
  const assignedGroups = employee
    ? groups.filter(
        (group) =>
          assignedIdSet.has(group.id) &&
          group.name.toLowerCase().includes(assignedFilter.trim().toLowerCase()),
      )
    : [];
  const visibleAvailableGroups = showAllAvailable
    ? availableGroups
    : availableGroups.slice(0, 2);
  const visibleAssignedGroups = showAllAssigned
    ? assignedGroups
    : assignedGroups.slice(0, 2);

  function applyEmployeeSelection(nextEmployeeId: string) {
    const nextEmployee = employees.find((item) => item.id === nextEmployeeId);
    setEmployeeId(nextEmployeeId);
    setAssignedGroupIds(nextEmployee?.groupIds ?? []);
    setSelectedAvailableIds([]);
    setSelectedAssignedIds([]);
    setAvailableFilter("");
    setAssignedFilter("");
    setShowAllAvailable(false);
    setShowAllAssigned(false);
    setSaveError("");
    setSaveMessage("");
  }

  function requestEmployeeSelection(nextEmployeeId: string) {
    if (nextEmployeeId === employeeId) return;
    if (mappingDirty) {
      setPendingEmployeeId(nextEmployeeId);
      return;
    }
    applyEmployeeSelection(nextEmployeeId);
  }

  function transferGroups(direction: "assign" | "unassign", transferAll: boolean) {
    if (!canManage || !employee) return;
    const visibleGroups =
      direction === "assign"
        ? transferAll
          ? availableGroups
          : visibleAvailableGroups
        : transferAll
          ? assignedGroups
          : visibleAssignedGroups;
    const selectedIds =
      direction === "assign" ? selectedAvailableIds : selectedAssignedIds;
    const movedIds = visibleGroups
      .filter((group) => transferAll || selectedIds.includes(group.id))
      .map((group) => group.id);
    if (movedIds.length === 0) return;

    setAssignedGroupIds((current) =>
      direction === "assign"
        ? Array.from(new Set([...current, ...movedIds]))
        : current.filter((id) => !movedIds.includes(id)),
    );
    setSelectedAvailableIds([]);
    setSelectedAssignedIds([]);
    setSaveError("");
    setSaveMessage("");
  }

  async function saveAssignments(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!canManage || !employee || !mappingDirty || saving) return;

    const savedIds = Array.from(new Set(assignedGroupIds));
    setSaving(true);
    setSaveError("");
    setSaveMessage("");
    try {
      await apiMutation(
        `/api/admin/portal/user-group-mappings/${encodeURIComponent(employee.id)}`,
        "PUT",
        { groupIds: savedIds.join(",") },
      );
      setEmployees((current) =>
        current.map((item) =>
          item.id === employee.id ? { ...item, groupIds: savedIds } : item,
        ),
      );
      setAssignedGroupIds(savedIds);
      setSelectedAvailableIds([]);
      setSelectedAssignedIds([]);
      setSaveMessage(`Assignments saved for ${employee.employee || "employee"}.`);
    } catch (cause: unknown) {
      setSaveError(
        cause instanceof Error ? cause.message : "Could not save group assignments.",
      );
    } finally {
      setSaving(false);
    }
  }

  const pendingEmployee = employees.find(
    (item) => item.id === pendingEmployeeId,
  );

  return (
    <div className="user-group-mapping-page">
      <PageTitle title="User Group Mapping" />
      {loading ? (
        <section className="card admin-state" aria-live="polite">
          Loading employee group mappings…
        </section>
      ) : loadError ? (
        <section className="card admin-state request-error" role="alert">
          <h2>Could not load user group mappings</h2>
          <p>{loadError}</p>
          <Button onClick={() => setRefreshKey((key) => key + 1)}>Retry</Button>
        </section>
      ) : (
        <form className="card user-group-mapping-card" onSubmit={(event) => void saveAssignments(event)}>
          <Field
            label="Employee"
            required
            selectArrow={<Asset name="imgVector1" screen={179} />}
          >
            <select
              required
              value={employeeId}
              onChange={(event) => requestEmployeeSelection(event.target.value)}
            >
              <option value="">Select Employee</option>
              {employees.map((item) => (
                <option key={item.id} value={item.id}>
                  {item.employee || `Employee ${item.id}`}
                  {item.employeeCode ? ` · ${item.employeeCode}` : ""}
                  {` (${item.id})`}
                </option>
              ))}
            </select>
          </Field>
          {employees.length === 0 && (
            <p className="user-group-empty-message">
              No active employees are available for group mapping.
            </p>
          )}

          <div
            className={`user-group-warning${mappingDirty ? " is-dirty" : ""}`}
            role={mappingDirty || !canManage ? "status" : "note"}
          >
            <span className="user-group-warning-icon" aria-hidden="true">i</span>
            <p>
              {!canManage
                ? "This mapping is read-only. An administrator's save replaces the employee's complete group assignment set."
                : mappingDirty
                  ? "You have unsaved changes. Saving replaces the employee's complete group assignment set; save or discard them before switching employees."
                  : employee
                    ? "Saving replaces this employee's complete group assignment set. Save changes before switching employees."
                    : "Select an employee to view their group assignments. Saving replaces the complete assignment set."}
            </p>
          </div>

          <div
            className="user-group-dual-list"
            role="group"
            aria-label="Employee group assignments"
          >
            <section className="user-group-list-column" aria-labelledby="unassigned-groups-title">
              <header className="user-group-list-header">
                <div>
                  <h2 id="unassigned-groups-title">UN-ASSIGNED</h2>
                  <p>{availableGroups.length} available group{availableGroups.length === 1 ? "" : "s"}</p>
                </div>
                {availableGroups.length > 2 && (
                  <Button
                    className="user-group-show-all"
                    onClick={() => {
                      setShowAllAvailable((value) => !value);
                      setSelectedAvailableIds([]);
                    }}
                  >
                    {showAllAvailable ? "Show Less" : "[Show All]"}
                  </Button>
                )}
              </header>
              <label className="user-group-filter">
                <span className="visually-hidden">Filter unassigned groups</span>
                <input
                  type="search"
                  placeholder="Filter groups..."
                  aria-label="Filter unassigned groups"
                  value={availableFilter}
                  onChange={(event) => {
                    setAvailableFilter(event.target.value);
                    setSelectedAvailableIds([]);
                  }}
                />
              </label>
              <div className="user-group-options" role="group" aria-label="Unassigned groups">
                {visibleAvailableGroups.map((group) => (
                  <label className="user-group-option" key={group.id}>
                    <input
                      type="checkbox"
                      checked={selectedAvailableIds.includes(group.id)}
                      disabled={!canManage || !employee}
                      onChange={(event) =>
                        setSelectedAvailableIds((current) =>
                          event.target.checked
                            ? [...current, group.id]
                            : current.filter((id) => id !== group.id),
                        )
                      }
                    />
                    <span>{group.name}</span>
                  </label>
                ))}
                {visibleAvailableGroups.length === 0 && (
                  <p className="user-group-list-empty">
                    {!employee
                      ? "Select an employee to load groups."
                      : availableFilter
                        ? "No matching groups."
                        : "No unassigned groups."}
                  </p>
                )}
              </div>
            </section>

            <div
              className="user-group-transfer-controls"
              role="group"
              aria-label="Move groups"
            >
              <Button
                className="user-group-transfer-button"
                aria-label="Assign visible unassigned groups"
                title="Assign visible unassigned groups"
                disabled={!canManage || !employee || visibleAvailableGroups.length === 0}
                onClick={() => transferGroups("assign", true)}
              >
                &gt;&gt;
              </Button>
              <Button
                className="user-group-transfer-button"
                aria-label="Assign selected groups"
                title="Assign selected groups"
                disabled={!canManage || !employee || selectedAvailableIds.length === 0}
                onClick={() => transferGroups("assign", false)}
              >
                &gt;
              </Button>
              <Button
                className="user-group-transfer-button"
                aria-label="Unassign selected groups"
                title="Unassign selected groups"
                disabled={!canManage || !employee || selectedAssignedIds.length === 0}
                onClick={() => transferGroups("unassign", false)}
              >
                &lt;
              </Button>
              <Button
                className="user-group-transfer-button"
                aria-label="Unassign visible assigned groups"
                title="Unassign visible assigned groups"
                disabled={!canManage || !employee || visibleAssignedGroups.length === 0}
                onClick={() => transferGroups("unassign", true)}
              >
                &lt;&lt;
              </Button>
            </div>

            <section className="user-group-list-column" aria-labelledby="assigned-groups-title">
              <header className="user-group-list-header">
                <div>
                  <h2 id="assigned-groups-title">ASSIGNED</h2>
                  <p>{assignedGroups.length} assigned group{assignedGroups.length === 1 ? "" : "s"}</p>
                </div>
                {assignedGroups.length > 2 && (
                  <Button
                    className="user-group-show-all"
                    onClick={() => {
                      setShowAllAssigned((value) => !value);
                      setSelectedAssignedIds([]);
                    }}
                  >
                    {showAllAssigned ? "Show Less" : "[Show All]"}
                  </Button>
                )}
              </header>
              <label className="user-group-filter">
                <span className="visually-hidden">Filter assigned groups</span>
                <input
                  type="search"
                  placeholder="Filter groups..."
                  aria-label="Filter assigned groups"
                  value={assignedFilter}
                  onChange={(event) => {
                    setAssignedFilter(event.target.value);
                    setSelectedAssignedIds([]);
                  }}
                />
              </label>
              <div className="user-group-options" role="group" aria-label="Assigned groups">
                {visibleAssignedGroups.map((group) => (
                  <label className="user-group-option" key={group.id}>
                    <input
                      type="checkbox"
                      checked={selectedAssignedIds.includes(group.id)}
                      disabled={!canManage || !employee}
                      onChange={(event) =>
                        setSelectedAssignedIds((current) =>
                          event.target.checked
                            ? [...current, group.id]
                            : current.filter((id) => id !== group.id),
                        )
                      }
                    />
                    <span>{group.name}</span>
                  </label>
                ))}
                {visibleAssignedGroups.length === 0 && (
                  <p className="user-group-list-empty">
                    {!employee
                      ? "Select an employee to load groups."
                      : assignedFilter
                        ? "No matching groups."
                        : "No groups assigned."}
                  </p>
                )}
              </div>
            </section>
          </div>

          {saveError && (
            <p className="request-error-message" role="alert">{saveError}</p>
          )}
          {saveMessage && (
            <p className="user-group-save-message" role="status">{saveMessage}</p>
          )}
          <div className="user-group-form-actions">
            <Button
              type="submit"
              tone="primary"
              disabled={!canManage || !employee || !mappingDirty || saving}
            >
              {saving ? "Saving…" : "Save Setting"}
            </Button>
          </div>
        </form>
      )}

      {pendingEmployeeId !== null && (
        <Modal
          title="Discard unsaved assignments?"
          className="user-group-confirm-modal"
          onClose={() => setPendingEmployeeId(null)}
          footer={
            <>
              <Button onClick={() => setPendingEmployeeId(null)}>Keep Editing</Button>
              <Button
                tone="danger"
                onClick={() => {
                  applyEmployeeSelection(pendingEmployeeId);
                  setPendingEmployeeId(null);
                }}
              >
                Discard and Switch
              </Button>
            </>
          }
        >
          <p>
            Unsaved assignments for {employee?.employee || "this employee"} will
            be discarded
            {pendingEmployee
              ? ` before switching to ${pendingEmployee.employee || "another employee"}.`
              : " before clearing the employee selection."}
          </p>
        </Modal>
      )}
    </div>
  );
}

function ResourcePage({
  route,
  pageKey,
  definition,
  canManage,
}: {
  route: string;
  pageKey: string;
  definition: ResourceDefinition;
  canManage: boolean;
}) {
  const navigate = useNavigate();
  const [rows, setRows] = useState<PortalRow[]>([]);
  const [processingCounts, setProcessingCounts] =
    useState<DeclarationStatusCounts | null>(null);
  const [query, setQuery] = useState("");
  const [serverPage, setServerPage] = useState(1);
  const [serverPageSize, setServerPageSize] = useState(10);
  const [serverTotalCount, setServerTotalCount] = useState(0);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [formError, setFormError] = useState("");
  const [saving, setSaving] = useState(false);
  const [formDirty, setFormDirty] = useState(false);
  const [refreshKey, setRefreshKey] = useState(0);
  const [toast, setToast] = useState("");
  const [confirming, setConfirming] = useState<PortalRow | null>(null);
  const [pendingAction, setPendingAction] = useState<PendingAction | null>(null);
  const [actionReason, setActionReason] = useState("");
  const [actionError, setActionError] = useState("");
  const [actionSubmitting, setActionSubmitting] = useState(false);
  const [passwordResetTarget, setPasswordResetTarget] =
    useState<PortalRow | null>(null);
  const [resetPassword, setResetPassword] = useState("");
  const [resetPasswordError, setResetPasswordError] = useState("");
  const [resetPasswordSubmitting, setResetPasswordSubmitting] = useState(false);
  const [draft, setDraft] = useState<Record<string, string | boolean>>({});
  const [choices, setChoices] = useState<Record<string, PortalRow[]>>({});
  const [selectedConsignees, setSelectedConsignees] = useState<string[]>([]);
  const [selectedOptionIds, setSelectedOptionIds] = useState<string[]>([]);
  const [selectedGroupIds, setSelectedGroupIds] = useState<string[]>([]);
  const [groupQuery, setGroupQuery] = useState("");
  const [selectedPermissionIds, setSelectedPermissionIds] = useState<string[]>([]);
  const [permissionQuery, setPermissionQuery] = useState("");

  const endpoint = definition.endpoint;
  const isProcessing = route.startsWith("/processing/");
  const isEmployeesPage = pageKey === "employees";
  const isOfficeCodesPage = pageKey === "office-codes";
  const isServerPaged = isEmployeesPage || isOfficeCodesPage;
  const isReadySettingPage = pageKey === "rules";
  const isDepartmentsPage = pageKey === "departments";
  const isSecurityGroupsPage = pageKey === "groups";
  const isNew = route.endsWith("/new");
  const editId = route.includes("/edit/") ? route.split("/edit/")[1] : "";
  const editing = isNew || Boolean(editId);
  const baseRoute = route.replace(/\/new$/, "").replace(/\/edit\/[^/]+$/, "");
  const requiresManagePermission = isServerPaged || isSecurityGroupsPage;
  const canCreate =
    (definition.canCreate ?? (!definition.readOnly && Boolean(definition.fields))) &&
    (!requiresManagePermission || canManage);
  const canEdit =
    (definition.canEdit ?? (!definition.readOnly && Boolean(definition.fields))) &&
    (!requiresManagePermission || canManage);
  const canDelete =
    (definition.canDelete ?? !definition.readOnly) &&
    (!requiresManagePermission || canManage);
  const showListTools =
    pageKey !== "user-group-mappings" &&
    !(isReadySettingPage && editing);
  const filteredRows = useMemo(
    () => isServerPaged
      ? rows
      : rows.filter((row) =>
          JSON.stringify(row).toLowerCase().includes(query.trim().toLowerCase()),
        ),
    [isServerPaged, query, rows],
  );
  const paging = usePaging(filteredRows, isServerPaged ? "" : query);
  const visibleRows = isServerPaged ? rows : paging.rows;
  const serverPagination = {
    count: serverTotalCount,
    page: serverPage,
    size: serverPageSize,
    setPage: setServerPage,
    setSize: (size: number) => {
      setServerPageSize(size);
      setServerPage(1);
    },
  };
  const pagination = isServerPaged ? serverPagination : paging.pagination;
  const totalProcessingCount = processingCounts
    ? processingCounts.pending +
      processingCounts.inProgress +
      processingCounts.rejected
    : undefined;

  useEffect(() => {
    let active = true;
    setLoading(true);
    setError("");
    const pagedSearchUrl = new URL(
      `${endpoint}/search`,
      window.location.origin,
    );
    pagedSearchUrl.searchParams.set("page", String(serverPage));
    pagedSearchUrl.searchParams.set("pageSize", String(serverPageSize));
    pagedSearchUrl.searchParams.set("search", query.trim());
    const listRequest: Promise<PortalRow[] | PagedPortalResult> =
      isServerPaged
        ? apiGet<PagedPortalResult>(
            `${pagedSearchUrl.pathname}${pagedSearchUrl.search}`,
          )
        : apiGet<PortalRow[]>(endpoint);
    const countsRequest: Promise<DeclarationStatusCounts | null> = isProcessing
      ? apiGet<DeclarationStatusCounts>(
          "/api/admin/portal/declarations/status-counts",
        )
      : Promise.resolve(null);
    Promise.all([listRequest, countsRequest])
      .then(([result, counts]) => {
        if (
          isProcessing &&
          (!counts ||
            !Number.isInteger(counts.pending) ||
            counts.pending < 0 ||
            !Number.isInteger(counts.inProgress) ||
            counts.inProgress < 0 ||
            !Number.isInteger(counts.rejected) ||
            counts.rejected < 0)
        ) {
          throw new Error("The server returned invalid declaration status counts.");
        }
        if (isServerPaged) {
          if (!isPagedPortalResult(result)) {
            throw new Error("The server returned an invalid paginated list response.");
          }
          if (active) {
            setRows(result.rows);
            setServerTotalCount(result.totalCount);
            setServerPage(result.page);
            setProcessingCounts(counts);
          }
          return;
        }
        if (!Array.isArray(result)) {
          throw new Error("The server returned an invalid list response.");
        }
        if (active) {
          setRows(result);
          setProcessingCounts(counts);
        }
      })
      .catch((cause: unknown) => {
        if (active) {
          setError(
            cause instanceof Error ? cause.message : "The request failed.",
          );
        }
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [
    serverPage,
    serverPageSize,
    endpoint,
    isServerPaged,
    isProcessing,
    query,
    refreshKey,
  ]);

  useEffect(() => {
    setFormError("");
    if (!editing) {
      setDraft({});
      setSelectedConsignees([]);
      setSelectedGroupIds([]);
      setSelectedPermissionIds([]);
      setSelectedOptionIds([]);
      setFormDirty(false);
      return;
    }
    const selected = rows.find((row) => String(row.id) === editId);
    const initial: Record<string, string | boolean> = {};
    for (const field of definition.fields ?? []) {
      const value = selected?.[field.key];
      initial[field.key] =
        field.type === "theme"
          ? window.localStorage.getItem("cdns-admin-theme") ?? "system"
          : field.type === "checkbox"
          ? Boolean(value)
          : field.key === "items" && value === undefined
            ? "10"
          : field.key === "consignees" && Array.isArray(value)
            ? value.join("\n")
          : value === null || value === undefined
            ? ""
            : String(value);
    }
    setSelectedConsignees(
      Array.isArray(selected?.consignees)
        ? selected.consignees.map(String)
        : [],
    );
    setSelectedGroupIds(
      Array.isArray(selected?.groupIds)
        ? selected.groupIds.map(String)
        : typeof selected?.groupIds === "string"
          ? selected.groupIds.split(",").filter(Boolean)
          : [],
    );
    setSelectedPermissionIds(
      Array.isArray(selected?.permissionIds)
        ? selected.permissionIds.map(String)
        : typeof selected?.permissionIds === "string"
          ? selected.permissionIds.split(",").filter(Boolean)
          : [],
    );
    setSelectedOptionIds([]);
    setDraft(initial);
    setFormDirty(false);
  }, [definition.fields, editId, editing, rows]);

  useEffect(() => {
    setFormError("");
    setChoices({});
    const requiredChoices = new Set(
      (definition.fields ?? [])
        .map((field) => field.type)
        .filter(
          (type): type is NonNullable<FieldDefinition["type"]> =>
            type === "department" ||
            type === "office-code" ||
            type === "company" ||
            type === "member" ||
            type === "group" ||
            type === "permission" ||
            (pageKey === "rules" && type === "textarea"),
        ),
    );
    if (requiredChoices.size === 0) {
      setChoices({});
      return;
    }

    let active = true;
    void (async () => {
      try {
        const requestTypes = Array.from(requiredChoices).filter(
          (type) => type === "department" || type === "office-code",
        );
        const entries = await Promise.all(
          requestTypes.map(async (type) => {
            const result = await apiGet<PortalRow[]>(
              type === "department"
                ? "/api/admin/portal/departments"
                : "/api/admin/portal/master-data",
            );
            if (!Array.isArray(result)) {
              throw new Error("The server returned an invalid choice list.");
            }
            return [
              type,
              type === "department"
                ? result
                : result.filter((item) => item.category === "Office code"),
            ] as const;
          }),
        );
        const next = Object.fromEntries(entries);
        if (requiredChoices.has("company") || requiredChoices.has("member")) {
          const options = await apiGet<{
            companies: PortalRow[];
            members: PortalRow[];
          }>("/api/admin/portal/company-member-mappings/options");
          next.company = options.companies;
          next.member = options.members;
        }
        if (requiredChoices.has("group")) {
          next.group = await apiGet<PortalRow[]>("/api/admin/portal/groups");
        }
        if (requiredChoices.has("permission")) {
          next.permission = await apiGet<PortalRow[]>(
            "/api/admin/portal/roles-permissions/functions",
          );
        }
        if (pageKey === "rules") {
          next.consignees = await apiGet<PortalRow[]>(
            "/api/admin/portal/consignee-options",
          );
        }
        if (active) setChoices(next);
      } catch (cause: unknown) {
        if (active) {
          setFormError(
            cause instanceof Error ? cause.message : "Could not load form options.",
          );
        }
      }
    })();
    return () => {
      active = false;
    };
  }, [definition.fields, pageKey]);

  useEffect(() => {
    if (!toast) return;
    const timer = window.setTimeout(() => setToast(""), 4000);
    return () => window.clearTimeout(timer);
  }, [toast]);

  const refresh = () => {
    setQuery("");
    setServerPage(1);
    setRefreshKey((key) => key + 1);
  };

  const listToolbar = showListTools ? (
    <Toolbar
      query={query}
      onQuery={(value) => {
        setQuery(value);
        if (isServerPaged) setServerPage(1);
      }}
      onRefresh={refresh}
      onExport={() => exportCsv(pageKey, filteredRows)}
      exportOptions={
        isProcessing
          ? [
              {
                label: "Export filtered results",
                onExport: () => exportCsv(pageKey, filteredRows),
              },
              {
                label: "Export current page",
                onExport: () => exportCsv(pageKey, visibleRows),
              },
            ]
          : undefined
      }
      canExport={filteredRows.length > 0}
    />
  ) : null;

  function closeForm() {
    if (saving) return;
    if (
      formDirty &&
      !window.confirm("Discard your unsaved changes?")
    ) {
      return;
    }
    navigate(toPublicRoute(baseRoute));
  }

  function updateDraft(key: string, value: string | boolean) {
    setFormDirty(true);
    setDraft((current) => ({ ...current, [key]: value }));
  }

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (saving) return;
    setSaving(true);
    setFormError("");
    const payload: Record<string, unknown> = {};
    for (const field of definition.fields ?? []) {
      const value = draft[field.key];
      if (
        field.type === "number" ||
        field.type === "department" ||
        field.type === "company" ||
        field.type === "member"
      ) {
        payload[field.key] = value === "" || value === undefined ? null : Number(value);
      } else if (field.key === "consignees") {
        payload[field.key] = selectedConsignees;
      } else if (field.type === "group") {
        payload[field.key] = selectedGroupIds.join(",");
      } else if (field.type === "permission") {
        payload[field.key] = selectedPermissionIds.join(",");
      } else if (field.type !== "theme") {
        payload[field.key] = value ?? "";
      }
    }
    try {
      await apiMutation(
        isNew ? endpoint : `${endpoint.split("?")[0]}/${encodeURIComponent(editId)}`,
        isNew ? "POST" : "PUT",
        payload,
      );
      if (pageKey === "profile" && typeof draft.theme === "string") {
        window.localStorage.setItem("cdns-admin-theme", draft.theme);
        document.documentElement.dataset.theme = draft.theme;
      }
      setFormDirty(false);
      setToast(`${definition.title} saved`);
      navigate(toPublicRoute(baseRoute));
      setRefreshKey((key) => key + 1);
    } catch (cause) {
      setFormError(cause instanceof Error ? cause.message : "Save request failed.");
    } finally {
      setSaving(false);
    }
  }

  async function submitPasswordReset(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!passwordResetTarget || resetPasswordSubmitting) return;
    setResetPasswordError("");
    setResetPasswordSubmitting(true);
    try {
      await apiMutation(
        `${endpoint}/${encodeURIComponent(String(passwordResetTarget.id))}/password`,
        "POST",
        { password: resetPassword },
      );
      setPasswordResetTarget(null);
      setResetPassword("");
      setToast("Employee password reset");
    } catch (cause) {
      setResetPasswordError(
        cause instanceof Error ? cause.message : "Password reset failed.",
      );
    } finally {
      setResetPasswordSubmitting(false);
    }
  }

  async function remove(row: PortalRow) {
    try {
      await apiMutation(
        `${endpoint.split("?")[0]}/${encodeURIComponent(String(row.id))}`,
        "DELETE",
      );
      setRows((current) => current.filter((item) => item.id !== row.id));
      if (isServerPaged) {
        setServerTotalCount((count) => Math.max(0, count - 1));
        setRefreshKey((key) => key + 1);
      }
      setToast(`${definition.title} deleted`);
      setConfirming(null);
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Delete request failed.");
      setConfirming(null);
    }
  }

  async function toggleStatus(row: PortalRow): Promise<boolean> {
    try {
      const active = !Boolean(row.active);
      await apiMutation(
        `${endpoint.split("?")[0]}/${encodeURIComponent(String(row.id))}/status`,
        "PATCH",
        { active },
      );
      setRows((current) =>
        current.map((item) =>
          item.id === row.id
            ? {
                ...item,
                active,
                ...(pageKey === "members"
                  ? { status: active ? "Active" : "Suspended" }
                  : {}),
                ...(pageKey === "notifications"
                  ? { status: active ? "Unread" : "Seen" }
                  : {}),
              }
            : item,
        ),
      );
      setToast(
        definition.statusActionLabels?.[row.active ? 0 : 1] ??
          (Boolean(row.active) ? "Record suspended" : "Record activated"),
      );
      return true;
    } catch (cause) {
      setActionError(cause instanceof Error ? cause.message : "Status update failed.");
      return false;
    }
  }

  async function setDeclarationStatus(
    row: PortalRow,
    status: string,
    reason?: string,
  ): Promise<boolean> {
    try {
      await apiMutation(
        `${endpoint.split("?")[0]}/${encodeURIComponent(String(row.id))}/status`,
        "PATCH",
        { status, reason },
      );
      setRows((current) =>
        current.map((item) => (item.id === row.id ? { ...item, status } : item)),
      );
      setRefreshKey((key) => key + 1);
      setToast(status === "rejected" ? "Declaration rejected" : "Declaration moved to In Progress");
      return true;
    } catch (cause) {
      setActionError(cause instanceof Error ? cause.message : "Status update failed.");
      return false;
    }
  }

  async function reviewRequest(
    row: PortalRow,
    approved: boolean,
    comment?: string,
  ): Promise<boolean> {
    try {
      await apiMutation(
        `${endpoint.split("?")[0]}/${encodeURIComponent(String(row.id))}/status`,
        "PATCH",
        { approved, comment },
      );
      setRows((current) =>
        current.map((item) =>
          item.id === row.id
            ? { ...item, status: approved ? "Approved" : "Rejected" }
            : item,
        ),
      );
      setToast(approved ? "Subscription request approved" : "Subscription request rejected");
      return true;
    } catch (cause) {
      setActionError(cause instanceof Error ? cause.message : "Request review failed.");
      return false;
    }
  }

  function moveGroups(toAssigned: boolean, all: boolean) {
    const available = choices.group ?? [];
    const eligible = available.filter((item) =>
      toAssigned
        ? !selectedGroupIds.includes(String(item.id))
        : selectedGroupIds.includes(String(item.id)),
    );
    const matching = eligible
      .filter(
        (item) =>
          (all || selectedOptionIds.includes(String(item.id))) &&
          String(item.name ?? item.id)
            .toLowerCase()
            .includes(groupQuery.toLowerCase()),
      )
      .map((item) => String(item.id));
    setSelectedGroupIds((current) =>
      toAssigned
        ? Array.from(new Set([...current, ...matching]))
        : current.filter((id) => !matching.includes(id)),
    );
    if (matching.length > 0) setFormDirty(true);
    setSelectedOptionIds([]);
  }

  function movePermissions(toAssigned: boolean, all: boolean) {
    const available = choices.permission ?? [];
    const eligible = available.filter((item) =>
      toAssigned
        ? !selectedPermissionIds.includes(String(item.id))
        : selectedPermissionIds.includes(String(item.id)),
    );
    const matching = eligible
      .filter(
        (item) =>
          (all || selectedOptionIds.includes(String(item.id))) &&
          String(item.name ?? item.id)
            .toLowerCase()
            .includes(permissionQuery.toLowerCase()),
      )
      .map((item) => String(item.id));
    setSelectedPermissionIds((current) =>
      toAssigned
        ? Array.from(new Set([...current, ...matching]))
        : current.filter((id) => !matching.includes(id)),
    );
    if (matching.length > 0) setFormDirty(true);
    setSelectedOptionIds([]);
  }

  async function confirmAction() {
    if (!pendingAction || actionSubmitting) return;
    setActionError("");
    setActionSubmitting(true);
    let succeeded = false;
    try {
      if (pendingAction.kind === "toggle") {
        succeeded = await toggleStatus(pendingAction.row);
      } else if (pendingAction.kind === "process") {
        succeeded = await setDeclarationStatus(pendingAction.row, "in-progress");
      } else if (pendingAction.kind === "reject-declaration") {
        if (!actionReason.trim()) {
          setActionError("A rejection reason is required.");
          return;
        }
        succeeded = await setDeclarationStatus(
          pendingAction.row,
          "rejected",
          actionReason.trim(),
        );
      } else if (pendingAction.kind === "approve-request") {
        succeeded = await reviewRequest(pendingAction.row, true);
      } else {
        succeeded = await reviewRequest(
          pendingAction.row,
          false,
          actionReason.trim() || undefined,
        );
      }
    } finally {
      setActionSubmitting(false);
    }
    if (succeeded) {
      setPendingAction(null);
      setActionReason("");
      setActionError("");
    }
  }

  return (
    <>
      <PageTitle
        title={
          isReadySettingPage && editing
            ? `${isNew ? "Add" : "Edit"} Ready to Process Setting`
            : definition.title
        }
        count={
          editing || isSecurityGroupsPage
            ? undefined
            : isServerPaged
              ? serverTotalCount
              : isProcessing
              ? totalProcessingCount
              : rows.length
        }
      >
        {(canCreate &&
          definition.fields &&
          !editing &&
          !isSecurityGroupsPage &&
          !isReadySettingPage &&
          !isDepartmentsPage) ||
        (!isProcessing && listToolbar) ? (
          <div className="admin-title-actions">
            {canCreate &&
              definition.fields &&
              !editing &&
              !isSecurityGroupsPage &&
              !isReadySettingPage &&
              !isDepartmentsPage &&
              !isOfficeCodesPage &&
              !isEmployeesPage && (
              <Button
                tone="primary"
                onClick={() => {
                  navigate(toPublicRoute(`${baseRoute}/new`));
                }}
              >
                {`New ${definition.title.replace(/ Management| Requests/, "")}`}
              </Button>
            )}
            {!isProcessing && listToolbar}
          </div>
        ) : null}
      </PageTitle>

      {isProcessing && (
        <div className="processing-controls">
          <div className="tabs processing-tabs" role="tablist" aria-label="Processing status">
            {[
              ["Pending", "/processing/pending", "pending"],
              ["In Progress", "/processing/in-progress", "inProgress"],
              ["Can't Process", "/processing/rejected", "rejected"],
            ].map(([label, path, key]) => {
              const count =
                processingCounts?.[key as keyof DeclarationStatusCounts];
              return (
                <Link
                  to={toPublicRoute(path)}
                  key={path}
                  role="tab"
                  aria-selected={route === path}
                  aria-label={`${label} declarations: ${count ?? "loading"}`}
                  className={route === path ? "active" : ""}
                >
                  {label}
                  <span aria-hidden="true">{count ?? "…"}</span>
                </Link>
              );
            })}
          </div>
          {listToolbar}
        </div>
      )}

      {isReadySettingPage && editing ? (
        !isNew && loading ? (
          <section className="card admin-state" aria-live="polite">
            Loading {definition.title.toLowerCase()}…
          </section>
        ) : !isNew && error ? (
          <section className="card admin-state request-error" role="alert">
            <h2>Request failed</h2>
            <p>{error}</p>
            <Button onClick={refresh}>Retry</Button>
          </section>
        ) : null
      ) : loading ? (
        <section className="card admin-state" aria-live="polite">
          Loading {definition.title.toLowerCase()}…
        </section>
      ) : error ? (
        <section className="card admin-state request-error" role="alert">
          <h2>Request failed</h2>
          <p>{error}</p>
          <Button onClick={refresh}>Retry</Button>
        </section>
      ) : visibleRows.length === 0 ? (
        isReadySettingPage ? (
          <section className="card empty-state ready-setting-empty-state">
            <div className="ready-setting-folder-icon-wrap" aria-hidden="true">
              <svg className="ready-setting-folder-icon" viewBox="0 0 48 48">
                <path d="M7 13.5A3.5 3.5 0 0 1 10.5 10h9l4 4h14A3.5 3.5 0 0 1 41 17.5v17a3.5 3.5 0 0 1-3.5 3.5h-27A3.5 3.5 0 0 1 7 34.5z" />
                <path d="M7.5 19h33" />
              </svg>
              <span>+</span>
            </div>
            <h2>{query ? "No results found" : "No Settings Configured"}</h2>
            <p>
              {query
                ? "Try another search or clear the search field."
                : "No data available"}
            </p>
          </section>
        ) : isOfficeCodesPage ? (
          <section className="card empty-state">
            <h2>{query ? "No results found" : "No office codes available"}</h2>
            <p>
              {query
                ? "Try another search or clear the search field."
                : "Office codes will appear here when available from the server."}
            </p>
          </section>
        ) : (
          <section className="card empty-state">
            <h2>{query ? "No results found" : "No records available"}</h2>
            <p>
              {query
                ? "Try another search or clear the search field."
                : "Records will appear here when available from the server."}
            </p>
          </section>
        )
      ) : isEmployeesPage ? (
        <div
          className="employee-table-wrap card"
          role="region"
          aria-label="Employee records"
          tabIndex={0}
        >
          <table className="employee-table">
            <thead>
              <tr>
                <th scope="col">First name</th>
                <th scope="col">Last name</th>
                <th scope="col">Directorate</th>
                <th scope="col">Email address</th>
                <th scope="col">Employee code</th>
                <th scope="col">Status</th>
                <th scope="col">Actions</th>
              </tr>
            </thead>
            <tbody>
              {visibleRows.map((row) => {
                const status = String(row.status ?? "No account");
                const statusClass =
                  status === "Active"
                    ? "active"
                    : status === "Suspended"
                      ? "suspended"
                      : status === "No account"
                        ? "no-account"
                        : "pending";
                return (
                  <tr key={row.id}>
                    <td>{displayValue(row.firstName, "firstName")}</td>
                    <td>{displayValue(row.lastName, "lastName")}</td>
                    <td>{displayValue(row.department, "department")}</td>
                    <td>{displayValue(row.email, "email")}</td>
                    <td>{displayValue(row.code, "code")}</td>
                    <td>
                      <span className={`employee-status ${statusClass}`}>
                        {status}
                      </span>
                    </td>
                    <td>
                      <div className="employee-table-actions">
                        {canEdit && (
                          <Button
                            tone="blue"
                            onClick={() => {
                              navigate(
                                toPublicRoute(
                                  `${baseRoute}/edit/${encodeURIComponent(String(row.id))}`,
                                ),
                              );
                            }}
                          >
                            Edit
                          </Button>
                        )}
                        {canManage && row.hasAccount === true && (
                          <Button
                            className="employee-reset-button"
                            onClick={() => {
                              setResetPassword("");
                              setResetPasswordError("");
                              setPasswordResetTarget(row);
                            }}
                          >
                            Reset Password
                          </Button>
                        )}
                        {canManage && row.hasAccount === true && (
                          <Button
                            tone="amber"
                            onClick={() => {
                              setActionReason("");
                              setActionError("");
                              setPendingAction({ row, kind: "toggle" });
                            }}
                          >
                            {row.active ? "Suspend" : "Activate"}
                          </Button>
                        )}
                        {canDelete && (
                          <Button
                            tone="danger"
                            onClick={() => setConfirming(row)}
                          >
                            Delete
                          </Button>
                        )}
                      </div>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      ) : isOfficeCodesPage ? (
        <div
          className="office-code-table-wrap"
          role="region"
          aria-label="Office code records"
          tabIndex={0}
        >
          <table className="office-code-table">
            <thead className="office-code-visually-hidden">
              <tr>
                <th scope="col">Office name</th>
                <th scope="col">Office code</th>
                <th scope="col">Actions</th>
              </tr>
            </thead>
            <tbody>
              {visibleRows.map((row) => (
                <tr key={row.id}>
                  <td>
                    <span className="office-code-field-label">OFFICE NAME</span>
                    <strong>{displayValue(row.name, "name")}</strong>
                  </td>
                  <td>
                    <span className="office-code-field-label">OFFICE CODE</span>
                    <strong>{displayValue(row.code, "code")}</strong>
                  </td>
                  <td>
                    <div className="office-code-actions">
                      {canEdit && (
                        <Button
                          tone="blue"
                          onClick={() => {
                            navigate(
                              toPublicRoute(
                                `${baseRoute}/edit/${encodeURIComponent(String(row.id))}`,
                              ),
                            );
                          }}
                        >
                          Edit
                        </Button>
                      )}
                      {canDelete && (
                        <Button tone="danger" onClick={() => setConfirming(row)}>
                          Delete
                        </Button>
                      )}
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : (
        <div
          className={`record-list admin-record-list ${isDepartmentsPage ? "directorate-record-list" : ""} ${isSecurityGroupsPage ? "security-group-list" : ""}`}
        >
          {visibleRows.map((row) => (
            <article
              className={`record-card admin-record-card ${pageKey === "departments" ? "simple-record" : ""} ${isProcessing ? "processing-record" : ""} ${isSecurityGroupsPage ? "security-group-card" : ""}`}
              key={row.id}
            >
              <div className="record-top">
                {isProcessing && (
                  <div className="processing-card-heading">
                    <div className="processing-card-title">
                      <span className="processing-record-label">CUSDEC NUMBER</span>
                      <h2 className="processing-record-number">
                        {displayValue(row.number, "number")}
                      </h2>
                    </div>
                    {row.status === "pending" && (
                      <div className="record-actions">
                        <Button
                          tone="blue"
                          onClick={() => {
                            setActionReason("");
                            setActionError("");
                            setPendingAction({ row, kind: "process" });
                          }}
                        >
                          Process
                        </Button>
                        <Button
                          tone="danger"
                          onClick={() => {
                            setActionReason("");
                            setActionError("");
                            setPendingAction({ row, kind: "reject-declaration" });
                          }}
                        >
                          Reject
                        </Button>
                      </div>
                    )}
                  </div>
                )}
                {isSecurityGroupsPage ? (
                  <div className="security-group-details">
                    <span>Group name</span>
                    <strong>{displayValue(row.name, "name")}</strong>
                  </div>
                ) : isDepartmentsPage ? (
                  <div className="directorate-card-details">
                    <span className="directorate-icon" aria-hidden="true">
                      <svg
                        viewBox="0 0 24 24"
                        fill="none"
                        stroke="currentColor"
                        strokeWidth="1.6"
                        strokeLinecap="round"
                        strokeLinejoin="round"
                      >
                        <circle cx="12" cy="8" r="3" />
                        <path d="M6.5 19v-1.5a5.5 5.5 0 0 1 11 0V19z" />
                      </svg>
                    </span>
                    <div className="simple-name">
                      <span>Directorate</span>
                      <strong>{displayValue(row.name, "name")}</strong>
                      {Number(row.employeeCount ?? 0) > 0 && (
                        <span className="directorate-employee-count">
                          Assigned to {formatNumber(Number(row.employeeCount))} employee(s)
                        </span>
                      )}
                    </div>
                  </div>
                ) : (
                  <dl
                    className={`admin-record-fields ${isProcessing ? "processing-record-fields" : ""}`}
                  >
                    {definition.columns
                      .filter((column) => !isProcessing || column.key !== "number")
                      .map((column) => (
                        <Detail key={column.key} label={column.label}>
                          {column.key === "successStatus" ? (
                            <span
                              className={`status ${
                                row.lastRunTime !== null && row.successStatus
                                  ? "active"
                                  : "inactive"
                              }`}
                            >
                              {row.lastRunTime === null
                                ? row.successStatus
                                  ? "Not run"
                                  : "Failed · no run"
                                : row.successStatus
                                  ? "Succeeded"
                                  : "Failed"}
                            </span>
                          ) : column.key === "active" ? (
                            <Status
                              active={Boolean(row[column.key])}
                              inactive={
                                pageKey === "members"
                                  ? String(row.status ?? "Suspended")
                                  : pageKey === "employees" &&
                                      row.hasAccount === false
                                    ? "No account"
                                    : "Suspended"
                              }
                            />
                          ) : (
                            displayValue(row[column.key], column.key)
                          )}
                        </Detail>
                      ))}
                  </dl>
                )}
                {!isProcessing && (
                  <div className="record-actions">
                    {definition.statusAction &&
                      !(
                        (pageKey === "members" && row.status === "No account") ||
                        (pageKey === "employees" && row.hasAccount === false)
                      ) && (
                      <Button
                        tone="amber"
                        onClick={() => {
                          setActionReason("");
                          setActionError("");
                          setPendingAction({ row, kind: "toggle" });
                        }}
                      >
                        {definition.statusActionLabels?.[
                          row.active ? 0 : 1
                        ] ?? (row.active ? "Suspend" : "Activate")}
                      </Button>
                    )}
                    {definition.declarationAction && row.status === "pending" && (
                      <>
                        <Button
                          tone="blue"
                          onClick={() => {
                            setActionReason("");
                            setActionError("");
                            setPendingAction({ row, kind: "process" });
                          }}
                        >
                          Process
                        </Button>
                        <Button
                          tone="danger"
                          onClick={() => {
                            setActionReason("");
                            setActionError("");
                            setPendingAction({ row, kind: "reject-declaration" });
                          }}
                        >
                          Reject
                        </Button>
                      </>
                    )}
                    {definition.requestAction && row.status === "Pending" && (
                      <>
                        <Button
                          tone="blue"
                          onClick={() => {
                            setActionReason("");
                            setActionError("");
                            setPendingAction({ row, kind: "approve-request" });
                          }}
                        >
                          Approve
                        </Button>
                        <Button
                          tone="danger"
                          onClick={() => {
                            setActionReason("");
                            setActionError("");
                            setPendingAction({ row, kind: "reject-request" });
                          }}
                        >
                          Reject
                        </Button>
                      </>
                    )}
                    {canEdit && definition.fields && (
                      <Button
                        tone="blue"
                        onClick={() => {
                          navigate(
                            toPublicRoute(
                              `${baseRoute}/edit/${encodeURIComponent(String(row.id))}`,
                            ),
                          );
                        }}
                      >
                        Edit
                      </Button>
                    )}
                    {canDelete && (
                      <Button
                        tone="danger"
                        onClick={() => setConfirming(row)}
                      >
                        Delete
                      </Button>
                    )}
                  </div>
                )}
              </div>
            </article>
          ))}
        </div>
      )}

      {!loading &&
        !error &&
        !editing &&
        pageKey !== "user-group-mappings" && (
        <Pagination {...pagination} />
      )}

      {editing &&
        isReadySettingPage &&
        (isNew || (!loading && !error)) &&
        definition.fields &&
        (isNew ? canCreate : canEdit) && (
          <form
            id="admin-record-form"
            className="ready-setting-form"
            onSubmit={(event) => void save(event)}
          >
            <section className="card ready-setting-card">
              <div className="ready-setting-grid">
                <Field label="Title" required>
                  <input
                    type="text"
                    placeholder="e.g. Colombo Port Fast-Track Consignments"
                    required
                    value={String(draft.title ?? "")}
                    onChange={(event) => updateDraft("title", event.target.value)}
                  />
                </Field>
                <Field label="Office Code" required>
                  <select
                    required
                    value={String(draft.office ?? "")}
                    onChange={(event) => updateDraft("office", event.target.value)}
                  >
                    <option value="">Select Office Code...</option>
                    {(choices["office-code"] ?? []).map((choice) => (
                      <option key={String(choice.id)} value={String(choice.code ?? "")}>
                        {String(choice.code ?? choice.name ?? "")}
                      </option>
                    ))}
                  </select>
                </Field>
                <Field label="No of Items" required={draft.allItems !== true}>
                  <input
                    type="number"
                    min={1}
                    disabled={draft.allItems === true}
                    required={draft.allItems !== true}
                    value={String(draft.items ?? "")}
                    onChange={(event) => updateDraft("items", event.target.value)}
                  />
                </Field>
                <div className="ready-setting-toggles">
                  <label>
                    <input
                      type="checkbox"
                      checked={draft.allItems === true}
                      onChange={(event) =>
                        updateDraft("allItems", event.target.checked)
                      }
                    />
                    <span>All Items</span>
                  </label>
                  <label>
                    <input
                      type="checkbox"
                      checked={draft.allConsignees === true}
                      onChange={(event) =>
                        updateDraft("allConsignees", event.target.checked)
                      }
                    />
                    <span>All Consignees</span>
                  </label>
                </div>
                {!draft.allConsignees && (
                  <>
                    <div className="ready-setting-guidance" role="note">
                      <span className="ready-setting-info-icon" aria-hidden="true">
                        i
                      </span>
                      <span>
                        To retrieve consignee TIN numbers, apply the search filter
                        on the Unassigned (left) side of the Dual Listbox. Enter
                        at least 4 characters to search.
                      </span>
                    </div>
                    <ReadyToProcessConsigneePicker
                      options={choices.consignees ?? []}
                      selected={selectedConsignees}
                      onChange={setSelectedConsignees}
                      onDirty={() => setFormDirty(true)}
                    />
                  </>
                )}
              </div>
              {formError && (
                <p className="request-error-message" role="alert">
                  {formError}
                </p>
              )}
            </section>
            <div className="ready-setting-form-actions">
              <Button onClick={closeForm} disabled={saving}>
                Cancel
              </Button>
              <Button type="submit" tone="primary" disabled={saving}>
                {saving ? "Saving…" : "Save Setting"}
              </Button>
            </div>
          </form>
        )}

      {editing &&
        !isReadySettingPage &&
        definition.fields &&
        (isNew ? canCreate : canEdit) && (
        <Modal
          title={modalTitle(pageKey, definition, isNew, route)}
          className={
            isOfficeCodesPage
              ? "office-code-modal"
              : isEmployeesPage
              ? "employee-modal"
              : isDepartmentsPage
                ? "directorate-modal"
                : isSecurityGroupsPage
                  ? "security-group-modal"
                : ""
          }
          onClose={closeForm}
          footer={
            <>
              <Button onClick={closeForm} disabled={saving}>Cancel</Button>
              <Button
                type="submit"
                form="admin-record-form"
                tone="primary"
                disabled={saving}
              >
                {saving ? "Saving…" : modalSubmitLabel(pageKey, isNew, route)}
              </Button>
            </>
          }
        >
          <form id="admin-record-form" onSubmit={(event) => void save(event)}>
            {definition.fields.map((field) => (
              <Field
                key={field.key}
                label={field.label}
                required={
                  field.key !== "consignees" &&
                  field.type !== "group" &&
                  (field.key !== "code" ||
                    isOfficeCodesPage ||
                    draft.category === "Office code")
                }
              >
                {field.type === "checkbox" ? (
                  <input
                    type="checkbox"
                    checked={Boolean(draft[field.key])}
                    onChange={(event) =>
                      updateDraft(field.key, event.target.checked)
                    }
                  />
                ) : field.type === "group" ? (
                  <div className="admin-dual-list">
                    <label>
                      Search security groups
                      <input
                        type="search"
                        value={groupQuery}
                        onChange={(event) => setGroupQuery(event.target.value)}
                      />
                    </label>
                    <div className="admin-dual-columns">
                      {[
                        {
                          title: "Available groups",
                          options: (choices.group ?? []).filter(
                            (item) => !selectedGroupIds.includes(String(item.id)),
                          ),
                        },
                        {
                          title: "Assigned groups",
                          options: (choices.group ?? []).filter((item) =>
                            selectedGroupIds.includes(String(item.id)),
                          ),
                        },
                      ].map((list) => (
                        <section className="admin-dual-column" key={list.title}>
                          <h3>
                            {list.title} ({list.options.length})
                          </h3>
                          <div role="listbox" aria-label={list.title} aria-multiselectable="true">
                            {list.options
                              .filter((item) =>
                                String(item.name ?? item.id)
                                  .toLowerCase()
                                  .includes(groupQuery.toLowerCase()),
                              )
                              .map((item) => {
                                const id = String(item.id);
                                const chosen = selectedOptionIds.includes(id);
                                return (
                                  <button
                                    type="button"
                                    role="option"
                                    aria-selected={chosen}
                                    className={chosen ? "chosen" : ""}
                                    key={id}
                                    onClick={() =>
                                      setSelectedOptionIds((current) =>
                                        chosen
                                          ? current.filter((value) => value !== id)
                                          : [...current, id],
                                      )
                                    }
                                  >
                                    {String(item.name ?? id)}
                                  </button>
                                );
                              })}
                          </div>
                        </section>
                      ))}
                    </div>
                    <div className="admin-dual-actions">
                      <Button
                        disabled={selectedOptionIds.length === 0}
                        onClick={() => moveGroups(true, false)}
                      >
                        Assign selected groups
                      </Button>
                      <Button
                        disabled={selectedGroupIds.length === 0}
                        onClick={() => moveGroups(false, true)}
                      >
                        Unassign visible groups
                      </Button>
                    </div>
                  </div>
                ) : field.type === "permission" ? (
                  <div className="admin-dual-list">
                    <label>
                      Search permissions
                      <input
                        type="search"
                        value={permissionQuery}
                        onChange={(event) => setPermissionQuery(event.target.value)}
                      />
                    </label>
                    <div className="admin-dual-columns">
                      {[
                        {
                          title: "Available permissions",
                          options: (choices.permission ?? []).filter(
                            (item) => !selectedPermissionIds.includes(String(item.id)),
                          ),
                        },
                        {
                          title: "Assigned permissions",
                          options: (choices.permission ?? []).filter((item) =>
                            selectedPermissionIds.includes(String(item.id)),
                          ),
                        },
                      ].map((list) => (
                        <section className="admin-dual-column" key={list.title}>
                          <h3>
                            {list.title} ({list.options.length})
                          </h3>
                          <div role="listbox" aria-label={list.title} aria-multiselectable="true">
                            {list.options
                              .filter((item) =>
                                String(item.name ?? item.id)
                                  .toLowerCase()
                                  .includes(permissionQuery.toLowerCase()),
                              )
                              .map((item) => {
                                const id = String(item.id);
                                const chosen = selectedOptionIds.includes(id);
                                return (
                                  <button
                                    type="button"
                                    role="option"
                                    aria-selected={chosen}
                                    className={chosen ? "chosen" : ""}
                                    key={id}
                                    onClick={() =>
                                      setSelectedOptionIds((current) =>
                                        chosen
                                          ? current.filter((value) => value !== id)
                                          : [...current, id],
                                      )
                                    }
                                  >
                                    {String(item.name ?? id)}
                                  </button>
                                );
                              })}
                          </div>
                        </section>
                      ))}
                    </div>
                    <div className="admin-dual-actions">
                      <Button
                        disabled={selectedOptionIds.length === 0}
                        onClick={() => movePermissions(true, false)}
                      >
                        Assign selected permissions
                      </Button>
                      <Button
                        disabled={selectedPermissionIds.length === 0}
                        onClick={() => movePermissions(false, true)}
                      >
                        Unassign visible permissions
                      </Button>
                    </div>
                  </div>
                ) : field.type === "textarea" ? (
                  <textarea
                    rows={4}
                    value={String(draft[field.key] ?? "")}
                    onChange={(event) =>
                      updateDraft(field.key, event.target.value)
                    }
                  />
                ) : field.type === "department" ||
                  field.type === "office-code" ||
                  field.type === "company" ||
                  field.type === "member" ||
                  field.type === "theme" ||
                  field.key === "category" ? (
                  <select
                    required={field.type !== "theme"}
                    value={String(draft[field.key] ?? "")}
                    onChange={(event) =>
                      updateDraft(field.key, event.target.value)
                    }
                  >
                    <option value="">Select {field.label}</option>
                    {(field.type === "department"
                      ? choices.department ?? []
                      : field.type === "office-code"
                        ? choices["office-code"] ?? []
                        : field.type === "company"
                          ? choices.company ?? []
                          : field.type === "member"
                            ? choices.member ?? []
                        : field.type === "theme"
                            ? ["light", "dark", "system"].map(
                                (name): PortalRow => ({ id: name, name }),
                              )
                            : ["Office code", "Directorate"].map(
                                (name): PortalRow => ({ id: name, name }),
                              )
                    ).map((choice) => (
                      <option
                        key={String(choice.id)}
                        value={
                          field.type === "office-code"
                            ? String(choice.code ?? "")
                            : String(choice.id)
                        }
                      >
                        {field.type === "office-code"
                          ? String(choice.code ?? choice.name ?? "")
                          : String(choice.name ?? choice.id)}
                      </option>
                    ))}
                  </select>
                ) : (
                  <input
                    type={field.type ?? "text"}
                    placeholder={
                      isSecurityGroupsPage
                        ? "Enter group name"
                        : isOfficeCodesPage || isEmployeesPage
                          ? field.label
                          : isDepartmentsPage
                            ? "Directorate"
                            : undefined
                    }
                    maxLength={
                      (isSecurityGroupsPage && field.key === "name") ||
                      (isOfficeCodesPage &&
                        (field.key === "name" || field.key === "code"))
                        ? 200
                        : undefined
                    }
                    min={
                      field.key === "items" || field.key === "smtpPort" ? 1 : undefined
                    }
                    max={field.key === "smtpPort" ? 65535 : undefined}
                    disabled={field.key === "items" && Boolean(draft.allItems)}
                    required={
                      field.key !== "consignees" &&
                      !(field.type === "password" && !isNew) &&
                      (field.key !== "code" ||
                        isOfficeCodesPage ||
                        draft.category === "Office code")
                    }
                    value={String(draft[field.key] ?? "")}
                    onChange={(event) =>
                      updateDraft(field.key, event.target.value)
                    }
                  />
                )}
              </Field>
            ))}
            {formError && (
              <p className="request-error-message" role="alert">
                {formError}
              </p>
            )}
          </form>
        </Modal>
      )}

      {pendingAction && (
        <Modal
          title={
            pendingAction.kind === "process"
              ? "Confirm processing"
              : pendingAction.kind === "reject-declaration"
                ? "Reject declaration"
                : pendingAction.kind === "approve-request"
                  ? "Approve subscription request"
                  : pendingAction.kind === "reject-request"
                    ? "Reject subscription request"
                    : "Confirm status change"
          }
          onClose={() => {
            if (actionSubmitting) return;
            setPendingAction(null);
            setActionReason("");
            setActionError("");
          }}
          footer={
            <>
              <Button
                disabled={actionSubmitting}
                onClick={() => {
                  setPendingAction(null);
                  setActionReason("");
                  setActionError("");
                }}
              >
                Cancel
              </Button>
              <Button
                tone={
                  pendingAction.kind === "reject-declaration" ||
                  pendingAction.kind === "reject-request"
                    ? "danger"
                    : "primary"
                }
                disabled={
                  actionSubmitting ||
                  (pendingAction.kind === "reject-declaration" &&
                    !actionReason.trim())
                }
                onClick={() => void confirmAction()}
              >
                {pendingAction.kind === "process"
                  ? "Move to In Progress"
                  : pendingAction.kind === "reject-declaration"
                    ? "Reject declaration"
                    : pendingAction.kind === "approve-request"
                      ? "Approve request"
                      : pendingAction.kind === "reject-request"
                        ? "Reject request"
                        : "Confirm"}
              </Button>
            </>
          }
        >
          <p>
            {pendingAction.kind === "process"
              ? "Move this pending declaration to In Progress?"
              : pendingAction.kind === "reject-declaration"
                ? "Provide the reason for rejecting this declaration. The reason is retained with the record."
                : pendingAction.kind === "approve-request"
                  ? "Approve this pending subscription request?"
                  : pendingAction.kind === "reject-request"
                    ? "Reject this pending subscription request?"
                    : `${definition.statusActionLabels?.[
                        pendingAction.row.active ? 0 : 1
                      ] ?? "Change the record status"}?`}
          </p>
          {(pendingAction.kind === "reject-declaration" ||
            pendingAction.kind === "reject-request") && (
            <Field
              label={
                pendingAction.kind === "reject-declaration"
                  ? "Rejection reason"
                  : "Comment (optional)"
              }
              required={pendingAction.kind === "reject-declaration"}
            >
              <textarea
                rows={4}
                maxLength={1000}
                value={actionReason}
                onChange={(event) => setActionReason(event.target.value)}
              />
            </Field>
          )}
          {actionError && (
            <p className="request-error-message" role="alert">
              {actionError}
            </p>
          )}
        </Modal>
      )}

      {confirming && (
        <Modal
          title={
            isSecurityGroupsPage
              ? "Delete security group?"
              : `Delete ${definition.title.toLowerCase()}?`
          }
          onClose={() => setConfirming(null)}
          footer={
            <>
              <Button onClick={() => setConfirming(null)}>Cancel</Button>
              <Button
                tone="danger"
                disabled={
                  (pageKey === "departments" ||
                    (pageKey === "master-data" &&
                      confirming.category === "Directorate")) &&
                  Number(confirming.employeeCount) > 0
                }
                onClick={() => void remove(confirming)}
              >
                Confirm
              </Button>
            </>
          }
        >
          <p>
            {(pageKey === "departments" ||
              (pageKey === "master-data" &&
                confirming.category === "Directorate")) &&
            Number(confirming.employeeCount) > 0
              ? `This directorate is assigned to ${formatNumber(Number(confirming.employeeCount))} employee(s). The server will prevent deletion until those employees are reassigned.`
              : isSecurityGroupsPage
                ? String(confirming.name).toUpperCase() === "ADMIN"
                  ? "This will soft-delete the ADMIN group and remove its permissions from every assigned employee. It may prevent administrators from accessing the portal. Assignment records will be retained."
                  : "This group will be soft-deleted. Employees assigned to it will no longer receive its permissions, but their assignment records will be retained."
                : "This action will be applied by the server. You cannot undo the request after confirmation."}
          </p>
        </Modal>
      )}
      {passwordResetTarget && (
        <Modal
          title={`Reset password for ${String(passwordResetTarget.firstName ?? "employee")}`}
          onClose={() => {
            if (resetPasswordSubmitting) return;
            setPasswordResetTarget(null);
            setResetPassword("");
            setResetPasswordError("");
          }}
          className="employee-modal"
          footer={
            <>
              <Button
                disabled={resetPasswordSubmitting}
                onClick={() => {
                  setPasswordResetTarget(null);
                  setResetPassword("");
                  setResetPasswordError("");
                }}
              >
                Cancel
              </Button>
              <Button
                type="submit"
                form="employee-password-reset-form"
                tone="primary"
                disabled={resetPasswordSubmitting}
              >
                {resetPasswordSubmitting ? "Resetting…" : "Reset Password"}
              </Button>
            </>
          }
        >
          <form
            id="employee-password-reset-form"
            className="employee-form"
            onSubmit={(event) => void submitPasswordReset(event)}
          >
            <p>
              Enter a temporary password with at least 12 characters. Share it
              with the employee using a secure channel.
            </p>
            <Field label="Temporary password" required>
              <input
                type="password"
                autoComplete="new-password"
                minLength={12}
                maxLength={100}
                required
                value={resetPassword}
                onChange={(event) => setResetPassword(event.target.value)}
              />
            </Field>
            {resetPasswordError && (
              <p className="request-error-message" role="alert">
                {resetPasswordError}
              </p>
            )}
          </form>
        </Modal>
      )}
      {toast && (
        <div className="toast" role="status">
          {toast}
          <button type="button" aria-label="Dismiss notification" onClick={() => setToast("")}>
            ×
          </button>
        </div>
      )}
    </>
  );
}

export default function AdminPortal() {
  const location = useLocation();
  const navigate = useNavigate();
  const route = readRoute(location.pathname);
  const [profile, setProfile] = useState<AdminProfile | null>(null);
  const [profileError, setProfileError] = useState("");
  const screen = getScreen(route);
  const page = resolvePage(route);
  const memberSubscriptionRoute = route.match(
    /^\/admin\/reports\/subscriptions\/(\d+)\/members(?:\/(\d+))?$/,
  );
  const subscriptionId = memberSubscriptionRoute
    ? Number(memberSubscriptionRoute[1])
    : null;
  const memberId = memberSubscriptionRoute?.[2]
    ? Number(memberSubscriptionRoute[2])
    : null;
  const memberProfileRoute = route.match(/^\/admin\/reports\/members\/(\d+)$/);
  const standaloneMemberId = memberProfileRoute
    ? Number(memberProfileRoute[1])
    : null;
  const isMemberDetailsReport = route === "/admin/reports/members";
  const isCompanyDetails = route === "/admin/companies";
  const isSubscriptionReport =
    route === "/admin/reports" || route === "/admin/reports/subscriptions";
  const isDisclaimedReport = route === "/admin/reports/disclaimed";
  const isDashboard = route === "/admin";
  const isGroupAccess = route === "/admin/group-access";
  const showGreeting =
    isDashboard ||
    isGroupAccess ||
    route.startsWith("/processing/") ||
    page?.key === "rules" ||
    page?.key === "departments" ||
    page?.key === "employees" ||
    page?.key === "office-codes" ||
    page?.key === "groups" ||
    page?.key === "subscriptions" ||
    page?.key === "user-group-mappings" ||
    page?.key === "member-login-details" ||
    isSubscriptionReport ||
    isDisclaimedReport ||
    subscriptionId !== null ||
    isMemberDetailsReport ||
    isCompanyDetails ||
    standaloneMemberId !== null ||
    page?.key === "profile";
  const greeting = useMemo(() => {
    const now = new Date();
    return {
      date: new Intl.DateTimeFormat("en-GB", {
        weekday: "long",
        day: "numeric",
        month: "long",
        year: "numeric",
      })
        .format(now)
        .toUpperCase(),
      timeOfDay:
        now.getHours() < 12
          ? "morning"
          : now.getHours() < 18
            ? "afternoon"
            : "evening",
    };
  }, []);

  useEffect(() => {
    let active = true;
    apiGet<AdminProfile[]>("/api/admin/portal/profile")
      .then((profiles) => {
        if (!Array.isArray(profiles) || !profiles[0]) {
          throw new Error("The server returned an invalid profile response.");
        }
        if (active) setProfile(profiles[0]);
      })
      .catch((cause: unknown) => {
        if (active) {
          setProfileError(
            cause instanceof Error ? cause.message : "The profile request failed.",
          );
        }
      });
    return () => {
      active = false;
    };
  }, []);

  useEffect(() => {
    document.documentElement.dataset.theme = readThemePreference();
  }, []);

  useEffect(() => {
    const title =
      route === "/subscriptions/new"
        ? "Add New Subscription"
        : isDashboard
          ? "Dashboard"
          : isGroupAccess
            ? "Group Access Control"
            : isSubscriptionReport
              ? "Subscription Details"
              : isDisclaimedReport
                ? "Disclaimed CusDecs"
                : isCompanyDetails
                  ? "Company Details"
                  : memberId !== null
                    ? "MY profile"
                    : subscriptionId !== null
                      ? "Subscription Members"
                      : page?.definition.title ?? "Admin";
    document.title = `${title} · CDNS Admin`;
  }, [
    isDashboard,
    isDisclaimedReport,
    isCompanyDetails,
    isGroupAccess,
    isSubscriptionReport,
    memberId,
    page,
    route,
    subscriptionId,
  ]);

  return (
    <DesignScreen.Provider value={screen}>
      <a
        className="skip-link"
        href="#main-content"
        onClick={(event) => {
          event.preventDefault();
          document.getElementById("main-content")?.focus();
        }}
      >
        Skip to content
      </a>
      <Sidebar
        route={route}
        profile={profile}
        profileError={profileError}
      />
      <main
        id="main-content"
        data-route={route}
        className={isDashboard ? "workspace dashboard" : "workspace"}
        tabIndex={-1}
      >
        <header className="workspace-header">
          <div>
            <p className="eyebrow">{greeting.date}</p>
            {showGreeting ? (
              <>
                <h2>
                  Good {greeting.timeOfDay}
                  {profile?.firstName?.trim()
                    ? `, ${profile.firstName.trim()}`
                    : profile?.name?.trim()
                      ? `, ${profile.name.trim().split(/\s+/)[0]}`
                      : ""}
                </h2>
                <p>Here&apos;s what&apos;s happening with your workspace today.</p>
              </>
            ) : (
              <>
                <h2>CDNS Admin workspace</h2>
                <p>Manage declarations, members, subscriptions, and operations.</p>
              </>
            )}
            {isDashboard && profileError && (
              <p className="profile-error" role="status">
                Profile details could not be loaded: {profileError}
              </p>
            )}
          </div>
          {page?.key === "rules" &&
          !route.endsWith("/new") &&
          !route.includes("/edit/") ? (
              <Button
                tone="primary"
                className="workspace-header-create-button"
                onClick={() => {
                  navigate(toPublicRoute("/processing-settings/new"));
                }}
              >
                + New Setting
              </Button>
          ) : page?.key === "departments" ? (
            <Button
              tone="primary"
              className="workspace-header-create-button"
              onClick={() => {
                navigate(toPublicRoute("/directorates/new"));
              }}
            >
              + New Directorate
            </Button>
          ) : page?.key === "employees" &&
            profile?.permissions?.includes("CDNS.AdminPortal.Manage") ? (
            <Button
              tone="primary"
              className="workspace-header-create-button"
              onClick={() => {
                navigate(toPublicRoute("/employees/new"));
              }}
            >
              + New Employee
            </Button>
          ) : page?.key === "office-codes" &&
            profile?.permissions?.includes("CDNS.AdminPortal.Manage") ? (
            <Button
              tone="primary"
              className="workspace-header-create-button"
              onClick={() => {
                navigate(toPublicRoute("/office-codes/new"));
              }}
            >
              + New Office Code
            </Button>
          ) : page?.key === "groups" &&
            !route.endsWith("/new") &&
            !route.includes("/edit/") &&
            profile?.permissions?.includes("CDNS.AdminPortal.Manage") ? (
            <Button
              tone="primary"
              className="workspace-header-create-button"
              onClick={() => {
                navigate(toPublicRoute("/security-groups/new"));
              }}
            >
              + New Group
            </Button>
          ) : page?.key === "subscriptions" &&
            !route.endsWith("/new") &&
            profile?.permissions?.includes("CDNS.AdminPortal.Manage") ? (
            <Button
              tone="primary"
              className="workspace-header-create-button"
              onClick={() => {
                navigate(toPublicRoute("/subscriptions/new"));
              }}
            >
              + New Subscription
            </Button>
          ) : null}
        </header>
        {isDashboard ? (
          <Dashboard />
        ) : isSubscriptionReport ? (
          <SubscriptionDetailsPage key={route} />
        ) : isDisclaimedReport ? (
          <DisclaimedCusDecsPage key={route} />
        ) : isMemberDetailsReport ? (
          <MemberDetailsPage key={route} />
        ) : isCompanyDetails ? (
          <CompanyDetailsPage
            key={route}
            canActivateCompany={Boolean(
              profile?.permissions?.includes("Activate Company"),
            )}
            canSuspendCompany={Boolean(
              profile?.permissions?.includes("Suspend Company"),
            )}
            canResetPassword={Boolean(
              profile?.permissions?.includes("Reset Password"),
            )}
          />
        ) : subscriptionId !== null && memberId !== null ? (
          <SubscriptionMemberProfilePage
            key={route}
            memberId={memberId}
            subscriptionId={subscriptionId}
          />
        ) : standaloneMemberId !== null ? (
          <SubscriptionMemberProfilePage
            key={route}
            memberId={standaloneMemberId}
          />
        ) : subscriptionId !== null ? (
          <SubscriptionMembersPage
            key={route}
            subscriptionId={subscriptionId}
          />
        ) : page?.key === "subscriptions" ? (
          <SubscriptionPage
            key={route}
            route={route}
            canManage={Boolean(
              profile?.permissions?.includes("CDNS.AdminPortal.Manage"),
            )}
          />
        ) : isGroupAccess ? (
          <GroupAccessControlPage
            key={route}
            canManage={Boolean(
              profile?.permissions?.includes("CDNS.AdminPortal.Manage") ||
                profile?.permissions?.includes("Security Group Access"),
            )}
          />
        ) : page?.key === "user-group-mappings" ? (
          <UserGroupMappingPage
            key={route}
            canManage={Boolean(
              profile?.permissions?.includes("CDNS.AdminPortal.Manage"),
            )}
          />
        ) : page?.key === "member-login-details" ? (
          <MemberLoginDetailsPage key={route} />
        ) : page?.key === "profile" ? (
          <AdminProfilePage
            profile={profile}
            profileError={profileError}
            canChangePassword={Boolean(
              profile?.permissions?.includes("CDNS.AdminPortal.Manage"),
            )}
          />
        ) : page ? (
          <ResourcePage
            route={route}
            pageKey={page.key}
            definition={page.definition}
            canManage={Boolean(
              profile?.permissions?.includes("CDNS.AdminPortal.Manage"),
            )}
          />
        ) : (
          <section className="card admin-state">
            <h1>Page not found</h1>
            <p>Select a page from the navigation.</p>
          </section>
        )}
      </main>
    </DesignScreen.Provider>
  );
}
