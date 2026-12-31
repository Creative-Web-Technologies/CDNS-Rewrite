import { useEffect, useMemo, useRef, useState } from "react";
import { Link, useLocation, useNavigate } from "react-router-dom";
import { Building2, FileCheck2, FileText, FileX2, LogOut, Monitor, Moon, Settings, Sun, SunMoon, UsersRound, UserRound } from "lucide-react";
import { Asset, Button, DesignScreen, Detail, Field, Modal, Pagination, Status, Toolbar } from "../../components";
import { Card, StatTile } from "../../components/ui";
import BannerScene from "../../components/dashboard/BannerScene";
import { apiGet, apiGetBlob, apiMutation } from "../../lib/api.js";
import { useAuth } from "../../contexts/useAuth.js";
import "../../styles.css";
import SubscriptionPage, { exportAdminRows } from "./SubscriptionPage";
import SubscriptionDetailsPage from "./SubscriptionDetailsPage";
import SubscriptionMembersPage from "./SubscriptionMembersPage";
import SubscriptionMemberProfilePage from "./SubscriptionMemberProfilePage";
import GroupAccessControlPage from "./GroupAccessControlPage";
import MemberLoginDetailsPage from "./MemberLoginDetailsPage";
import DisclaimedCusDecsPage from "./DisclaimedCusDecsPage";
import MemberDetailsPage from "./MemberDetailsPage";
import CompanyDetailsPage from "./CompanyDetailsPage";
import AdminProfilePage, { AdminPageHeader } from "./AdminProfilePage";
import { getAdminPageIcon } from "./adminNavigationIcons";
import { formatDateTime, formatNumber } from "../../model";
import { useSubscriptionStatus, useMonthlyDisclaimed } from "./dashboard/queries";
import { MonthlyDisclaimedChart } from "./dashboard/charts/MonthlyDisclaimedChart";
import { SubscriptionStatusChart } from "./dashboard/charts/SubscriptionStatusChart";
import "./AdminPortal.css";
import "./dashboard/AdminDashboard.css";
import { jsx as _jsx, jsxs as _jsxs, Fragment as _Fragment } from "react/jsx-runtime";
function isPagedPortalResult(result) {
	return !Array.isArray(result) && typeof result === "object" && result !== null && Array.isArray(result.rows) && Number.isInteger(result.totalCount) && result.totalCount >= 0 && Number.isInteger(result.page) && result.page >= 1 && Number.isInteger(result.pageSize) && result.pageSize > 0;
}
function sameStringSet(left, right) {
	return left.length === right.length && new Set(left).size === left.length && left.every((value) => right.includes(value));
}
function getEmployeeAccountActionPrompt(action) {
	if (action.kind === "create") {
		return "Are you sure? Would you like to create a user account for this employee?";
	}
	if (action.kind === "reset") {
		const employeeName = [action.row.firstName, action.row.lastName].filter(Boolean).join(" ") || "this employee";
		return `Are you sure? Do you want to reset the password for ${employeeName}?`;
	}
	return "Are you sure? Would you like to resend the activation email?";
}
const themeOptions = [
	{
		value: "light",
		label: "Light theme",
		Icon: Sun
	},
	{
		value: "dark",
		label: "Dark theme",
		Icon: Moon
	},
	{
		value: "system",
		label: "System theme",
		Icon: Monitor
	}
];
const ADMIN_MOBILE_QUERY = "(max-width: 768px), (pointer: coarse)";
function readThemePreference() {
	const storedTheme = window.localStorage.getItem("cdns-admin-theme");
	return storedTheme === "light" || storedTheme === "dark" || storedTheme === "system" ? storedTheme : "system";
}
const resourcePages = {
	employees: {
		title: "Employee",
		endpoint: "/api/admin/portal/employees",
		columns: [
			{
				key: "firstName",
				label: "First name"
			},
			{
				key: "lastName",
				label: "Last name"
			},
			{
				key: "email",
				label: "Email address"
			},
			{
				key: "code",
				label: "Employee code"
			},
			{
				key: "department",
				label: "Directorate"
			},
			{
				key: "active",
				label: "Status"
			}
		],
		fields: [
			{
				key: "firstName",
				label: "First Name"
			},
			{
				key: "lastName",
				label: "Last Name"
			},
			{
				key: "email",
				label: "Email Address",
				type: "email"
			},
			{
				key: "code",
				label: "Employee Code"
			},
			{
				key: "departmentId",
				label: "Directorate",
				type: "department"
			}
		],
		statusAction: true,
		canCreate: true,
		canEdit: true,
		canDelete: true
	},
	"office-codes": {
		title: "Office Code",
		endpoint: "/api/admin/portal/office-codes",
		columns: [{
			key: "name",
			label: "Office Name"
		}, {
			key: "code",
			label: "Office Code"
		}],
		fields: [{
			key: "name",
			label: "Office Name"
		}, {
			key: "code",
			label: "Office Code"
		}],
		canCreate: true,
		canEdit: true,
		canDelete: true
	},
	rules: {
		title: "Ready to Process Setting",
		endpoint: "/api/admin/portal/rules",
		columns: [
			{
				key: "title",
				label: "Title"
			},
			{
				key: "office",
				label: "Office code"
			},
			{
				key: "items",
				label: "Item limit"
			},
			{
				key: "allItems",
				label: "All items"
			},
			{
				key: "allConsignees",
				label: "All consignees"
			}
		],
		fields: [
			{
				key: "title",
				label: "Title"
			},
			{
				key: "office",
				label: "Office Code",
				type: "office-code"
			},
			{
				key: "items",
				label: "No of Items",
				type: "number"
			},
			{
				key: "allItems",
				label: "All Items",
				type: "checkbox"
			},
			{
				key: "allConsignees",
				label: "All Consignees",
				type: "checkbox"
			},
			{
				key: "consignees",
				label: "Consignees"
			}
		],
		canCreate: true,
		canEdit: true,
		canDelete: true
	},
	declarations: {
		title: "Declaration (CusDec) Management",
		endpoint: "/api/admin/portal/declarations",
		columns: [
			{
				key: "number",
				label: "CusDec Number"
			},
			{
				key: "declarant",
				label: "Declarant Company"
			},
			{
				key: "consignee",
				label: "Consignee Company"
			},
			{
				key: "value",
				label: "Invoice Value (LKR)"
			},
			{
				key: "items",
				label: "No of Items"
			},
			{
				key: "bill",
				label: "B/L Number"
			}
		],
		readOnly: true,
		declarationAction: true
	},
	"subscription-requests": {
		title: "Subscription Requests",
		endpoint: "/api/admin/portal/subscription-requests",
		columns: [
			{
				key: "requestNumber",
				label: "Request number"
			},
			{
				key: "member",
				label: "Member"
			},
			{
				key: "company",
				label: "Company"
			},
			{
				key: "requestedDateTime",
				label: "Requested at"
			},
			{
				key: "status",
				label: "Status"
			}
		],
		readOnly: true,
		requestAction: true
	},
	members: {
		title: "Member Management",
		endpoint: "/api/admin/portal/members",
		columns: [
			{
				key: "name",
				label: "Member"
			},
			{
				key: "email",
				label: "Email address"
			},
			{
				key: "type",
				label: "Member type"
			},
			{
				key: "status",
				label: "Status"
			}
		],
		statusAction: true,
		statusActionLabels: ["Suspend", "Activate"]
	},
	"company-member-mappings": {
		title: "Company Member Mapping",
		endpoint: "/api/admin/portal/company-member-mappings",
		columns: [
			{
				key: "company",
				label: "Company"
			},
			{
				key: "member",
				label: "Member"
			},
			{
				key: "memberType",
				label: "Member type"
			},
			{
				key: "status",
				label: "Status"
			}
		],
		fields: [{
			key: "companyId",
			label: "Company",
			type: "company"
		}, {
			key: "memberId",
			label: "Member",
			type: "member"
		}],
		canCreate: true,
		canEdit: true,
		canDelete: true
	},
	"member-login-details": {
		title: "Member Login Details",
		endpoint: "/api/admin/portal/member-login-details",
		columns: [
			{
				key: "fullName",
				label: "Member Name"
			},
			{
				key: "email",
				label: "Email"
			},
			{
				key: "loginDateTime",
				label: "Login Date/Time"
			},
			{
				key: "ipAddress",
				label: "IP Address"
			},
			{
				key: "userAgent",
				label: "User Agent"
			}
		],
		readOnly: true
	},
	"audit-log": {
		title: "Audit Log",
		endpoint: "/api/admin/portal/audit-log",
		columns: [
			{
				key: "activity",
				label: "Activity"
			},
			{
				key: "employee",
				label: "Employee"
			},
			{
				key: "storedProcedureName",
				label: "Operation"
			},
			{
				key: "logDateTime",
				label: "Date and time"
			}
		],
		readOnly: true
	},
	notifications: {
		title: "Notifications",
		endpoint: "/api/admin/portal/notifications",
		columns: [
			{
				key: "title",
				label: "Notification"
			},
			{
				key: "message",
				label: "Message"
			},
			{
				key: "createdAt",
				label: "Created at"
			},
			{
				key: "status",
				label: "Status"
			}
		],
		readOnly: true,
		statusAction: true,
		statusActionLabels: ["Mark seen", "Mark unread"]
	},
	"task-scheduler": {
		title: "Task Scheduler / Data Sync",
		endpoint: "/api/admin/portal/task-scheduler",
		columns: [
			{
				key: "appName",
				label: "Application"
			},
			{
				key: "lastRunTime",
				label: "Last run"
			},
			{
				key: "successStatus",
				label: "Result"
			},
			{
				key: "errorText",
				label: "Error detail"
			}
		],
		readOnly: true
	},
	"roles-permissions": {
		title: "User Roles & Permissions",
		endpoint: "/api/admin/portal/roles-permissions",
		columns: [
			{
				key: "name",
				label: "Role"
			},
			{
				key: "userCount",
				label: "Users"
			},
			{
				key: "permissionCount",
				label: "Permissions"
			},
			{
				key: "permissions",
				label: "Assigned permissions"
			},
			{
				key: "permissionIds",
				label: "Permission IDs"
			}
		],
		fields: [{
			key: "name",
			label: "Role Name"
		}, {
			key: "permissionIds",
			label: "Permissions",
			type: "permission"
		}],
		canCreate: true,
		canEdit: true,
		canDelete: true
	},
	profile: {
		title: "Profile / Theme / Preferences",
		endpoint: "/api/admin/portal/profile",
		columns: [
			{
				key: "name",
				label: "Name"
			},
			{
				key: "email",
				label: "Email address"
			},
			{
				key: "employeeCode",
				label: "Employee code"
			},
			{
				key: "roles",
				label: "Roles"
			}
		],
		fields: [
			{
				key: "firstName",
				label: "First Name"
			},
			{
				key: "lastName",
				label: "Last Name"
			},
			{
				key: "theme",
				label: "Theme",
				type: "theme"
			}
		],
		canCreate: false,
		canEdit: true,
		canDelete: false
	},
	subscriptions: {
		title: "Subscription",
		endpoint: "/api/admin/portal/subscriptions",
		columns: [
			{
				key: "name",
				label: "Subscription"
			},
			{
				key: "action",
				label: "Action"
			},
			{
				key: "amount",
				label: "Amount"
			},
			{
				key: "duration",
				label: "Duration (days)"
			},
			{
				key: "type",
				label: "Type"
			},
			{
				key: "status",
				label: "Status"
			}
		],
		canCreate: true,
		canEdit: true,
		canDelete: true
	},
	departments: {
		title: "Directorate",
		endpoint: "/api/admin/portal/departments",
		columns: [{
			key: "name",
			label: "Directorate"
		}, {
			key: "employeeCount",
			label: "Assigned employees"
		}],
		fields: [{
			key: "name",
			label: "Directorate"
		}],
		canCreate: true,
		canEdit: true,
		canDelete: true
	},
	groups: {
		title: "Security Group",
		endpoint: "/api/admin/portal/groups",
		columns: [{
			key: "name",
			label: "Group name"
		}],
		fields: [{
			key: "name",
			label: "Group Name"
		}],
		canCreate: true,
		canEdit: true,
		canDelete: true
	},
	"user-group-mappings": {
		title: "User Group Mapping",
		endpoint: "/api/admin/portal/user-group-mappings",
		columns: [{
			key: "employee",
			label: "Employee"
		}, {
			key: "groups",
			label: "Groups"
		}],
		fields: [{
			key: "groupIds",
			label: "Security groups",
			type: "group"
		}],
		canCreate: false,
		canEdit: false,
		canDelete: false
	}
};
const navigation = [
	{
		id: "163",
		path: "/admin",
		label: "Home Dashboard",
		Icon: getAdminPageIcon("Home Dashboard")
	},
	{
		id: "164",
		path: "/processing/pending",
		label: "Ready to Process",
		Icon: getAdminPageIcon("Ready to Process")
	},
	{
		id: "165",
		path: "/admin/rules",
		label: "Ready to Process Setting",
		Icon: getAdminPageIcon("Ready to Process Setting")
	},
	{
		id: "166",
		path: "/directorates",
		label: "Directorate",
		Icon: getAdminPageIcon("Directorate")
	},
	{
		id: "172",
		path: "/employees",
		label: "Employee",
		Icon: getAdminPageIcon("Employee")
	},
	{
		id: "167",
		path: "/office-codes",
		label: "Office Code",
		Icon: getAdminPageIcon("Office Code")
	},
	{
		id: "175",
		path: "/admin/subscriptions",
		label: "Subscription",
		Icon: getAdminPageIcon("Subscription")
	},
	{
		id: "179",
		path: "/admin/security-groups",
		label: "Security Group",
		Icon: getAdminPageIcon("Security Group")
	},
	{
		id: "180",
		path: "/admin/user-group-mappings",
		label: "User Group Mapping",
		Icon: getAdminPageIcon("User Group Mapping")
	},
	{
		id: "181",
		path: "/admin/group-access",
		label: "Group Access Control",
		Icon: getAdminPageIcon("Group Access Control")
	},
	{
		id: "171",
		path: "/admin/reports/member-login",
		label: "Member Login Details",
		Icon: getAdminPageIcon("Member Login Details")
	},
	{
		id: "172",
		path: "/admin/reports/subscriptions",
		label: "Subscription Details",
		Icon: getAdminPageIcon("Subscription Details")
	},
	{
		id: "173",
		path: "/admin/reports/disclaimed",
		label: "Disclaimed CusDecs",
		Icon: getAdminPageIcon("Disclaimed CusDecs")
	},
	{
		id: "174",
		path: "/admin/reports/members",
		label: "Member Details",
		Icon: getAdminPageIcon("Member Details")
	},
	{
		id: "176",
		path: "/admin/companies",
		label: "Company Details",
		Icon: getAdminPageIcon("Company Details")
	}
];
const screenRoutes = {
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
	"181": "/group-access"
};
const routeAliases = [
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
	["/admin/user-group-mappings", "/user-group-mapping"]
];
function matchesPathPrefix(path, prefix) {
	return path === prefix || path.startsWith(`${prefix}/`);
}
function readRoute(pathname) {
	const screen = pathname.replace(/^\/screens\//, "");
	const route = screenRoutes[screen] ?? pathname;
	const alias = routeAliases.find(([publicPath]) => matchesPathPrefix(route, publicPath));
	return alias ? `${alias[1]}${route.slice(alias[0].length)}` : route;
}
function toPublicRoute(route) {
	const alias = routeAliases.find(([, internalPath]) => matchesPathPrefix(route, internalPath));
	return alias ? `${alias[0]}${route.slice(alias[1].length)}` : route;
}
function getScreen(route) {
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
	const navigationItem = navigation.find((item) => route === item.path || item.path !== "/admin" && route.startsWith(`${item.path}/`));
	if (navigationItem) return Number(navigationItem.id);
	return route === "/admin" ? 163 : 169;
}
function isNavigationActive(path, route) {
	if (path === "/processing/pending") return route.startsWith("/processing/");
	if (path === "/admin/subscriptions") return route.startsWith("/subscriptions");
	if (path === "/office-codes") return route.startsWith("/office-codes");
	if (path === "/employees") {
		return route.startsWith("/employees") || route.startsWith("/admin/employees");
	}
	if (route === path || path !== "/admin" && route.startsWith(`${path}/`)) {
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
function resolvePage(route) {
	if (route === "/admin/reports/member-login") {
		return {
			key: "member-login-details",
			definition: resourcePages["member-login-details"]
		};
	}
	if (route.startsWith("/processing/")) {
		const status = route.endsWith("in-progress") ? "in-progress" : route.endsWith("rejected") ? "rejected" : "pending";
		return {
			key: "declarations",
			definition: {
				...resourcePages.declarations,
				title: "Ready to Process",
				endpoint: `${resourcePages.declarations.endpoint}?status=${status}`
			}
		};
	}
	if (route.startsWith("/processing-settings")) {
		return {
			key: "rules",
			definition: resourcePages.rules
		};
	}
	if (route.startsWith("/directorates")) {
		return {
			key: "departments",
			definition: resourcePages.departments
		};
	}
	if (route.startsWith("/employees")) {
		return {
			key: "employees",
			definition: resourcePages.employees
		};
	}
	if (route.startsWith("/office-codes")) {
		return {
			key: "office-codes",
			definition: resourcePages["office-codes"]
		};
	}
	if (route.startsWith("/security-groups")) {
		return {
			key: "groups",
			definition: resourcePages.groups
		};
	}
	if (route === "/user-group-mapping") {
		return {
			key: "user-group-mappings",
			definition: resourcePages["user-group-mappings"]
		};
	}
	if (route.startsWith("/subscriptions")) {
		return {
			key: "subscriptions",
			definition: resourcePages.subscriptions
		};
	}
	const key = route.replace(/^\/admin\/?/, "").split("/")[0];
	if (key === "" || key === "admin") return null;
	const definition = resourcePages[key];
	return definition ? {
		key,
		definition
	} : null;
}
function displayValue(value, key) {
	if (value === null || value === undefined || value === "") return "—";
	if (typeof value === "boolean") return value ? "Active" : "Inactive";
	if (typeof value === "number") return formatNumber(value);
	if (typeof value === "string" && (key.toLowerCase().includes("datetime") || key.toLowerCase().includes("date") || key.toLowerCase().includes("time"))) {
		return formatDateTime(value);
	}
	if (Array.isArray(value)) return value.join(", ");
	if (typeof value === "object") return JSON.stringify(value);
	return String(value);
}
function modalTitle(pageKey, definition, isNew, route) {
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
function modalSubmitLabel(pageKey, isNew, route) {
	if (pageKey === "departments") return isNew ? "Save Directorate" : "Update Directorate";
	if (pageKey === "employees") return isNew ? "Save Employee" : "Update Employee";
	if (pageKey === "office-codes") return "Save Office Code";
	if (pageKey === "groups") return isNew ? "Save Group" : "Update Group";
	if (pageKey === "rules" && route.startsWith("/processing-settings")) return "Save Setting";
	return isNew ? "Save" : "Update";
}
function Sidebar({ route, profile, profileError }) {
	const { logout } = useAuth();
	const navigate = useNavigate();
	const [isMobile, setIsMobile] = useState(() => window.matchMedia(ADMIN_MOBILE_QUERY).matches);
	const [mobileMenuOpen, setMobileMenuOpen] = useState(false);
	const [menuOpen, setMenuOpen] = useState(false);
	const [themeMenuOpen, setThemeMenuOpen] = useState(false);
	const [theme, setTheme] = useState(readThemePreference);
	const [hoverOpen, setHoverOpen] = useState(false);
	const [focusOpen, setFocusOpen] = useState(false);
	const [hoverTarget, setHoverTarget] = useState(null);
	const [focusTarget, setFocusTarget] = useState(null);
	const menuRef = useRef(null);
	const menuTriggerRef = useRef(null);
	const themeMenuRef = useRef(null);
	const themeTriggerRef = useRef(null);
	const openTimer = useRef(null);
	const closeTimer = useRef(null);
	const [sidebarImage, setSidebarImage] = useState(null);
	const [sidebarImageError, setSidebarImageError] = useState(null);
	const profileImageUrl = profile?.profileImageUrl;
	const profileImageKey = profileImageUrl ? `${profileImageUrl}:${profile?.profileImageVersion ?? 0}` : "";
	const currentNavigationItem = navigation.find((item) => isNavigationActive(item.path, route));
	const currentTarget = currentNavigationItem?.path ?? (route.startsWith("/admin/profile") ? "settings" : null);
	const targetKey = hoverTarget ?? focusTarget ?? (themeMenuOpen ? "theme" : menuOpen ? "account" : null) ?? currentTarget;
	const railOpen = hoverOpen || focusOpen || menuOpen || themeMenuOpen;
	useEffect(() => {
		if (!profileImageUrl) return undefined;
		let active = true;
		let objectUrl = null;
		apiGetBlob(profileImageUrl).then((blob) => {
			if (!active) return;
			objectUrl = URL.createObjectURL(blob);
			setSidebarImage({
				key: profileImageKey,
				src: objectUrl
			});
			setSidebarImageError(null);
		}).catch((cause) => {
			if (!active) return;
			setSidebarImageError({
				key: profileImageKey,
				message: cause instanceof Error ? cause.message : "Could not load the profile image."
			});
		});
		return () => {
			active = false;
			if (objectUrl) URL.revokeObjectURL(objectUrl);
		};
	}, [profileImageKey, profileImageUrl]);
	useEffect(() => {
		const media = window.matchMedia(ADMIN_MOBILE_QUERY);
		const onChange = () => {
			setIsMobile(media.matches);
			setMobileMenuOpen(false);
			setMenuOpen(false);
			setThemeMenuOpen(false);
			setHoverOpen(false);
			setFocusOpen(false);
			setHoverTarget(null);
			setFocusTarget(null);
			clearTimeout(openTimer.current);
			clearTimeout(closeTimer.current);
		};
		media.addEventListener("change", onChange);
		return () => media.removeEventListener("change", onChange);
	}, []);
	useEffect(() => {
		setMobileMenuOpen(false);
		setMenuOpen(false);
		setThemeMenuOpen(false);
	}, [route]);
	useEffect(() => {
		if (isMobile || !currentNavigationItem) return;
		document.querySelector(".admin-sidebar .admin-sidebar__item[aria-current='page']")?.scrollIntoView({ block: "nearest" });
	}, [currentNavigationItem, isMobile, route]);
	useEffect(() => () => {
		clearTimeout(openTimer.current);
		clearTimeout(closeTimer.current);
	}, []);
	useEffect(() => {
		if (!railOpen) return undefined;
		const onDocumentKeyDown = (event) => {
			if (event.key !== "Escape") return;
			if (themeMenuOpen) {
				setThemeMenuOpen(false);
				themeTriggerRef.current?.focus();
				return;
			}
			if (menuOpen) {
				setMenuOpen(false);
				menuTriggerRef.current?.focus();
				return;
			}
			clearTimeout(openTimer.current);
			clearTimeout(closeTimer.current);
			setHoverOpen(false);
			setFocusOpen(false);
			setHoverTarget(null);
			setFocusTarget(null);
			setMenuOpen(false);
			setThemeMenuOpen(false);
		};
		document.addEventListener("keydown", onDocumentKeyDown);
		return () => document.removeEventListener("keydown", onDocumentKeyDown);
	}, [menuOpen, railOpen, themeMenuOpen]);
	useEffect(() => {
		if (!menuOpen && !themeMenuOpen) return undefined;
		const onDocumentMouseDown = (event) => {
			if (menuOpen && event.target instanceof Node && menuRef.current && !menuRef.current.contains(event.target)) {
				setMenuOpen(false);
			}
			if (themeMenuOpen && event.target instanceof Node && themeMenuRef.current && !themeMenuRef.current.contains(event.target)) {
				setThemeMenuOpen(false);
			}
		};
		document.addEventListener("mousedown", onDocumentMouseDown);
		return () => {
			document.removeEventListener("mousedown", onDocumentMouseDown);
		};
	}, [menuOpen, themeMenuOpen]);
	const profileName = profile?.name?.trim() || [profile?.firstName, profile?.lastName].filter(Boolean).join(" ").trim();
	const initials = profileName?.split(/\s+/).filter(Boolean).slice(0, 2).map((part) => part[0]).join("").toUpperCase() ?? "";
	const onRailPointerEnter = (event) => {
		if (event.pointerType !== "mouse") return;
		clearTimeout(closeTimer.current);
		clearTimeout(openTimer.current);
		openTimer.current = setTimeout(() => setHoverOpen(true), 100);
	};
	const onRailPointerLeave = (event) => {
		if (event.pointerType !== "mouse") return;
		setHoverTarget(null);
		clearTimeout(openTimer.current);
		clearTimeout(closeTimer.current);
		closeTimer.current = setTimeout(() => setHoverOpen(false), 200);
	};
	const onRailFocus = (event) => {
		if (!event.target.matches(":focus-visible")) return;
		setFocusOpen(true);
		const item = event.target.closest("[data-admin-rail-item]");
		setFocusTarget(item?.getAttribute("data-admin-rail-item") ?? null);
	};
	const onRailBlur = (event) => {
		if (event.currentTarget.contains(event.relatedTarget)) return;
		setFocusOpen(false);
		setFocusTarget(null);
	};
	const onItemPointerEnter = (event, target) => {
		if (event.pointerType === "mouse") setHoverTarget(target);
	};
	const onItemPointerLeave = (event) => {
		if (event.pointerType === "mouse") setHoverTarget(null);
	};
	const selectTheme = (nextTheme) => {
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
		try {
			await logout();
			navigate("/AdminLogin");
		} catch (cause) {
			window.alert(cause instanceof Error ? cause.message : "Could not end the admin session. Please try again.");
		}
	};
	if (isMobile) {
		return /* @__PURE__ */ _jsxs("header", {
			className: "pl-mobile-bar admin-mobile-bar",
			children: [/* @__PURE__ */ _jsx("div", {
				className: "pl-mobile-bar__left",
				children: /* @__PURE__ */ _jsx(Link, {
					to: "/admin",
					className: "pl-mobile-bar__logo",
					"aria-label": "CDNS dashboard",
					children: /* @__PURE__ */ _jsx(Asset, {
						name: "imgSriLankaCustomsLogo3",
						screen: 163,
						alt: ""
					})
				})
			}), /* @__PURE__ */ _jsxs("div", {
				className: "pl-mobile-nav-wrap",
				children: [/* @__PURE__ */ _jsx("button", {
					type: "button",
					className: "pl-iconbtn",
					"aria-label": "Menu",
					"aria-haspopup": "true",
					"aria-expanded": mobileMenuOpen,
					"aria-controls": mobileMenuOpen ? "pl-mobile-nav" : undefined,
					onClick: () => setMobileMenuOpen((open) => !open),
					children: /* @__PURE__ */ _jsx("span", {
						"aria-hidden": "true",
						children: "•••"
					})
				}), mobileMenuOpen && /* @__PURE__ */ _jsxs("nav", {
					id: "pl-mobile-nav",
					className: "pl-mobile-nav",
					"aria-label": "Navigation",
					children: [
						navigation.map((item) => {
							const Icon = item.Icon;
							return /* @__PURE__ */ _jsxs(Link, {
								to: toPublicRoute(item.path),
								className: `pl-mobile-nav__item${isNavigationActive(item.path, route) ? " is-active" : ""}`,
								"aria-current": isNavigationActive(item.path, route) ? "page" : undefined,
								onClick: () => setMobileMenuOpen(false),
								children: [/* @__PURE__ */ _jsx(Icon, {
									size: 18,
									"aria-hidden": "true"
								}), /* @__PURE__ */ _jsx("span", { children: item.label })]
							}, item.path);
						}),
						/* @__PURE__ */ _jsx("div", { className: "pl-mobile-nav__divider" }),
						/* @__PURE__ */ _jsxs("section", {
							className: "pl-mobile-nav__theme",
							"aria-label": "Theme preference",
							children: [/* @__PURE__ */ _jsxs("h2", { children: [/* @__PURE__ */ _jsx(SunMoon, {
								size: 18,
								"aria-hidden": "true"
							}), "Theme"] }), /* @__PURE__ */ _jsx("div", {
								className: "pl-mobile-nav__theme-options",
								children: themeOptions.map(({ value, label, Icon }) => /* @__PURE__ */ _jsxs("button", {
									type: "button",
									className: `pl-mobile-nav__item pl-mobile-nav__theme-option${theme === value ? " is-selected" : ""}`,
									"aria-pressed": theme === value,
									onClick: () => selectTheme(value),
									children: [/* @__PURE__ */ _jsx(Icon, {
										size: 18,
										"aria-hidden": "true"
									}), /* @__PURE__ */ _jsx("span", { children: label })]
								}, value))
							})]
						}),
						/* @__PURE__ */ _jsxs(Link, {
							className: "pl-mobile-nav__item",
							to: "/admin/profile",
							"aria-current": route.startsWith("/admin/profile") ? "page" : undefined,
							onClick: () => setMobileMenuOpen(false),
							children: [/* @__PURE__ */ _jsx(Settings, {
								size: 18,
								"aria-hidden": "true"
							}), /* @__PURE__ */ _jsx("span", { children: "Settings" })]
						}),
						/* @__PURE__ */ _jsx("div", { className: "pl-mobile-nav__divider" }),
						/* @__PURE__ */ _jsxs("div", {
							className: "pl-rail__menu-head",
							children: [/* @__PURE__ */ _jsx("span", {
								className: "pl-rail__menu-name",
								children: profileName || "Account"
							}), /* @__PURE__ */ _jsx("span", {
								className: "pl-rail__menu-sub",
								children: profile?.email || profileError || " "
							})]
						}),
						/* @__PURE__ */ _jsxs("button", {
							type: "button",
							className: "pl-mobile-nav__item",
							onClick: () => {
								setMobileMenuOpen(false);
								navigate("/admin/profile");
							},
							children: [/* @__PURE__ */ _jsx(UserRound, {
								size: 18,
								"aria-hidden": "true"
							}), /* @__PURE__ */ _jsx("span", { children: "Profile" })]
						}),
						/* @__PURE__ */ _jsxs("button", {
							type: "button",
							className: "pl-mobile-nav__item pl-mobile-nav__item--danger",
							onClick: handleLogout,
							children: [/* @__PURE__ */ _jsx(LogOut, {
								size: 18,
								"aria-hidden": "true"
							}), /* @__PURE__ */ _jsx("span", { children: "Log out" })]
						})
					]
				})]
			})]
		});
	}
	return /* @__PURE__ */ _jsxs("aside", {
		className: `sidebar admin-sidebar${railOpen ? " admin-sidebar--open" : ""}`,
		"aria-label": "Admin sidebar",
		onPointerEnter: onRailPointerEnter,
		onPointerLeave: onRailPointerLeave,
		onPointerDown: (event) => {
			if (event.pointerType !== "mouse") return;
			setFocusOpen(false);
			setFocusTarget(null);
		},
		onFocus: onRailFocus,
		onBlur: onRailBlur,
		children: [
			/* @__PURE__ */ _jsx(Link, {
				to: "/admin",
				className: "brand pl-rail__crest",
				"aria-label": "CDNS dashboard",
				children: /* @__PURE__ */ _jsx(Asset, {
					name: "imgSriLankaCustomsLogo3",
					screen: 163,
					alt: ""
				})
			}),
			/* @__PURE__ */ _jsx("nav", {
				className: "pl-rail__nav",
				"aria-label": "Main navigation",
				children: navigation.map((item) => {
					const Icon = item.Icon;
					const isCurrent = isNavigationActive(item.path, route);
					const isTarget = targetKey === item.path;
					return /* @__PURE__ */ _jsx(Link, {
						to: toPublicRoute(item.path),
						"data-admin-rail-item": item.path,
						className: `nav-item pl-rail__item admin-sidebar__item${isTarget ? " selected admin-sidebar__item--target" : ""}`,
						"aria-label": item.label,
						"aria-current": isCurrent ? "page" : undefined,
						onPointerEnter: (event) => onItemPointerEnter(event, item.path),
						onPointerLeave: onItemPointerLeave,
						children: [
							/* @__PURE__ */ _jsx("span", {
								className: "admin-sidebar__icon-slot",
								"aria-hidden": "true",
								children: /* @__PURE__ */ _jsx(Icon, {
									className: "nav-icon",
									size: 20
								})
							}),
							/* @__PURE__ */ _jsx("span", {
								className: "admin-sidebar__label",
								children: item.label
							})
						]
					}, item.path);
				})
			}),
			/* @__PURE__ */ _jsxs("div", {
				className: "pl-rail__bottom",
				children: [
					/* @__PURE__ */ _jsxs("div", {
						className: "pl-rail__theme-wrap",
						ref: themeMenuRef,
						children: [/* @__PURE__ */ _jsx("button", {
							ref: themeTriggerRef,
							type: "button",
							"data-admin-rail-item": "theme",
							className: `nav-item utility pl-rail__item admin-sidebar__item${targetKey === "theme" ? " selected admin-sidebar__item--target" : ""}`,
							"aria-label": "Theme options",
							"aria-haspopup": "menu",
							"aria-expanded": themeMenuOpen,
							"aria-pressed": themeMenuOpen,
							"aria-controls": themeMenuOpen ? "admin-theme-menu" : undefined,
							onClick: () => {
								setMenuOpen(false);
								setThemeMenuOpen((open) => !open);
							},
							onPointerEnter: (event) => onItemPointerEnter(event, "theme"),
							onPointerLeave: onItemPointerLeave,
							children: [
								/* @__PURE__ */ _jsx("span", {
									className: "admin-sidebar__icon-slot",
									"aria-hidden": "true",
									children: /* @__PURE__ */ _jsx(SunMoon, {
										size: 20
									})
								}),
								/* @__PURE__ */ _jsx("span", {
									className: "admin-sidebar__label",
									children: "Theme"
								})
							]
						}), themeMenuOpen && /* @__PURE__ */ _jsx("div", {
							id: "admin-theme-menu",
							className: "pl-rail__menu pl-rail__theme-menu",
							role: "menu",
							"aria-label": "Theme preference",
							children: themeOptions.map(({ value, label, Icon }) => /* @__PURE__ */ _jsxs("button", {
								type: "button",
								role: "menuitemradio",
								"aria-checked": theme === value,
								className: `pl-rail__menu-item pl-rail__theme-option${theme === value ? " is-selected" : ""}`,
								onClick: () => selectTheme(value),
								children: [/* @__PURE__ */ _jsx(Icon, {
									size: 16,
									"aria-hidden": "true"
								}), label]
							}, value))
						})]
					}),
					/* @__PURE__ */ _jsx(Link, {
						"data-admin-rail-item": "settings",
						className: `nav-item utility pl-rail__item admin-sidebar__item${targetKey === "settings" ? " selected admin-sidebar__item--target" : ""}`,
						to: "/admin/profile",
						"aria-label": "Settings",
						"aria-current": route.startsWith("/admin/profile") ? "page" : undefined,
						onPointerEnter: (event) => onItemPointerEnter(event, "settings"),
						onPointerLeave: onItemPointerLeave,
						children: [
							/* @__PURE__ */ _jsx("span", {
								className: "admin-sidebar__icon-slot",
								"aria-hidden": "true",
								children: /* @__PURE__ */ _jsx(Settings, {
									size: 20
								})
							}),
							/* @__PURE__ */ _jsx("span", {
								className: "admin-sidebar__label",
								children: "Settings"
							})
						]
					}),
					/* @__PURE__ */ _jsxs("div", {
						className: "pl-rail__avatar-wrap",
						ref: menuRef,
						children: [/* @__PURE__ */ _jsx("button", {
							ref: menuTriggerRef,
							type: "button",
							"data-admin-rail-item": "account",
							className: `avatar pl-rail__avatar admin-sidebar__account${targetKey === "account" ? " admin-sidebar__account--target" : ""}`,
							"aria-haspopup": "menu",
							"aria-expanded": menuOpen,
							"aria-controls": menuOpen ? "admin-account-menu" : undefined,
							"aria-label": profileName ? `Account menu for ${profileName}` : "Account menu",
							title: sidebarImageError?.key === profileImageKey ? `Profile image could not be loaded: ${sidebarImageError.message}` : undefined,
							onClick: () => {
								setThemeMenuOpen(false);
								setMenuOpen((open) => !open);
							},
							onPointerEnter: (event) => onItemPointerEnter(event, "account"),
							onPointerLeave: onItemPointerLeave,
							children: [
								/* @__PURE__ */ _jsx("span", {
									className: "admin-sidebar__account-icon",
									"aria-hidden": "true",
									children: sidebarImage?.key === profileImageKey ? /* @__PURE__ */ _jsx("img", {
										src: sidebarImage.src,
										alt: "",
										className: "pl-rail__avatar-img"
									}) : initials || (profileError ? "!" : "…")
								}),
								/* @__PURE__ */ _jsx("span", {
									className: "admin-sidebar__label",
									children: profileName || "Account"
								})
							]
						}), menuOpen && /* @__PURE__ */ _jsxs("div", {
							id: "admin-account-menu",
							className: "pl-rail__menu",
							role: "menu",
							children: [
								/* @__PURE__ */ _jsxs("div", {
									className: "pl-rail__menu-head",
									children: [/* @__PURE__ */ _jsx("span", {
										className: "pl-rail__menu-name",
										children: profileName || "Account"
									}), /* @__PURE__ */ _jsx("span", {
										className: "pl-rail__menu-sub",
										children: profile?.email || profileError || " "
									})]
								}),
								/* @__PURE__ */ _jsxs("button", {
									type: "button",
									role: "menuitem",
									className: "pl-rail__menu-item",
									onClick: () => {
										setMenuOpen(false);
										navigate("/admin/profile");
									},
									children: [/* @__PURE__ */ _jsx(UserRound, {
										size: 16,
										"aria-hidden": "true"
									}), "Profile"]
								}),
								/* @__PURE__ */ _jsxs("button", {
									type: "button",
									role: "menuitem",
									className: "pl-rail__menu-item pl-rail__menu-item--danger",
									onClick: handleLogout,
									children: [/* @__PURE__ */ _jsx(LogOut, {
										size: 16,
										"aria-hidden": "true"
									}), "Log out"]
								})
							]
						})]
					})
				]
			})
		]
	});
}
function DashboardOverviewState({ query }) {
	if (query.loading) {
		return /* @__PURE__ */ _jsx("div", {
			className: "dashboard-overview-state",
			"aria-live": "polite",
			children: "Loading overview…"
		});
	}
	return /* @__PURE__ */ _jsxs("div", {
		className: "dashboard-overview-state dashboard-overview-state--error",
		role: "alert",
		children: [/* @__PURE__ */ _jsx("span", { children: query.error ?? "The overview data is unavailable." }), /* @__PURE__ */ _jsx(Button, {
			onClick: query.refetch,
			children: "Retry"
		})]
	});
}
function Dashboard() {
	const [cusdecs, setCusdecs] = useState(null);
	const [members, setMembers] = useState(null);
	const [syncStatus, setSyncStatus] = useState(null);
	const [existingLoading, setExistingLoading] = useState(true);
	const [existingError, setExistingError] = useState("");
	const [existingRefreshKey, setExistingRefreshKey] = useState(0);
	const disclaimedTrendQuery = useMonthlyDisclaimed();
	const subscriptionStatusQuery = useSubscriptionStatus();
	useEffect(() => {
		let active = true;
		setExistingLoading(true);
		setExistingError("");
		Promise.all([
			apiGet("/api/admin/dashboard/cusdec-acknowledgement"),
			apiGet("/api/admin/dashboard/member-details"),
			apiGet("/api/admin/dashboard/sync-status")
		]).then(([cusDecData, memberData, syncData]) => {
			if (!active) return;
			setCusdecs(cusDecData);
			setMembers(memberData);
			setSyncStatus(Array.isArray(syncData) ? syncData : []);
		}).catch((cause) => {
			if (!active) return;
			setExistingError(cause instanceof Error ? cause.message : "Dashboard data could not be loaded.");
		}).finally(() => {
			if (active) setExistingLoading(false);
		});
		return () => {
			active = false;
		};
	}, [existingRefreshKey]);
	const existingRetry = () => setExistingRefreshKey((key) => key + 1);
	const isEmpty = cusdecs?.totalCusDecs === 0 && members?.totalMembers === 0 && syncStatus?.length === 0;
	return /* @__PURE__ */ _jsxs(_Fragment, { children: [
		/* @__PURE__ */ _jsxs("section", {
			className: "command-center",
			children: [/* @__PURE__ */ _jsx(BannerScene, {}), /* @__PURE__ */ _jsxs("div", {
				className: "command-copy",
				children: [
					/* @__PURE__ */ _jsx("p", {
						className: "eyebrow",
						children: "Workspace command center"
					}),
					/* @__PURE__ */ _jsxs("h2", { children: [
						"Everything important,",
						/* @__PURE__ */ _jsx("br", {}),
						/* @__PURE__ */ _jsx("span", { children: "in one clear view." })
					] }),
					/* @__PURE__ */ _jsx("p", { children: "Track declarations, subscriptions, and actions that need your attention." })
				]
			})]
		}),
		/* @__PURE__ */ _jsxs("div", {
			className: "section-title",
			children: [/* @__PURE__ */ _jsx("p", {
				className: "eyebrow",
				children: "Live performance"
			}), /* @__PURE__ */ _jsx("h2", { children: "Workspace activity" })]
		}),
		/* @__PURE__ */ _jsx("div", {
			className: "dashboard-overviews",
			children: /* @__PURE__ */ _jsx(Card, {
				className: "admin-dashboard-overview",
				children: /* @__PURE__ */ _jsxs("div", {
					className: "admin-dashboard-overview__content",
					children: [/* @__PURE__ */ _jsxs("section", {
						className: "admin-dashboard-overview__section",
						"aria-labelledby": "admin-cusdecs-overview-title",
						children: [/* @__PURE__ */ _jsx("h2", {
							className: "ui-card__title",
							id: "admin-cusdecs-overview-title",
							children: "CusDecs overview"
						}), cusdecs ? /* @__PURE__ */ _jsx("div", {
							className: "admin-dashboard-overview__tiles",
							children: [
								{
									label: "Total CusDecs",
									value: cusdecs.totalCusDecs,
									Icon: FileText,
									tone: "success"
								},
								{
									label: "Acknowledged CusDecs",
									value: cusdecs.acknowledgedCusDecs,
									Icon: FileCheck2,
									tone: "success"
								},
								{
									label: "Disclaimed CusDecs",
									value: cusdecs.disclaimedCusDecs,
									Icon: FileX2,
									tone: "success"
								}
							].map(({ label, value, Icon, tone }) => /* @__PURE__ */ _jsx(StatTile, {
								icon: Icon,
								value: formatNumber(value),
								label,
								tone,
								className: "admin-dashboard-overview__stat"
							}, label))
						}) : existingLoading ? /* @__PURE__ */ _jsx("div", {
							className: "dashboard-overview-state",
							"aria-live": "polite",
							children: "Loading overview…"
						}) : /* @__PURE__ */ _jsxs("div", {
							className: "dashboard-overview-state dashboard-overview-state--error",
							role: "alert",
							children: [/* @__PURE__ */ _jsx("span", { children: existingError || "The overview data is unavailable." }), /* @__PURE__ */ _jsx(Button, {
								onClick: existingRetry,
								children: "Retry"
							})]
						})]
					}), /* @__PURE__ */ _jsxs("section", {
						className: "admin-dashboard-overview__section",
						"aria-labelledby": "admin-members-overview-title",
						children: [/* @__PURE__ */ _jsx("h2", {
							className: "ui-card__title",
							id: "admin-members-overview-title",
							children: "Members overview"
						}), members ? /* @__PURE__ */ _jsx("div", {
							className: "admin-dashboard-overview__tiles",
							children: [
								{
									label: "Total Members",
									value: members.totalMembers,
									Icon: UsersRound,
									tone: "success"
								},
								{
									label: "Company Members",
									value: members.companyMembers,
									Icon: Building2,
									tone: "success"
								},
								{
									label: "Other Members",
									value: members.otherMembers,
									Icon: UserRound,
									tone: "success"
								}
							].map(({ label, value, Icon, tone }) => /* @__PURE__ */ _jsx(StatTile, {
								icon: Icon,
								value: formatNumber(value),
								label,
								tone,
								className: "admin-dashboard-overview__stat"
							}, label))
						}) : /* @__PURE__ */ _jsx(DashboardOverviewState, { query: {
							data: members,
							loading: existingLoading,
							error: existingError || null,
							refetch: existingRetry
						} })]
					})]
				})
			})
		}),
		/* @__PURE__ */ _jsxs("div", {
			className: "admin-dashboard-empty-cards",
			children: [/* @__PURE__ */ _jsx("div", {
				className: "admin-dashboard-empty-card",
				children: /* @__PURE__ */ _jsx(MonthlyDisclaimedChart, { ...disclaimedTrendQuery })
			}), /* @__PURE__ */ _jsx("div", {
				className: "admin-dashboard-empty-card",
				children: /* @__PURE__ */ _jsx(SubscriptionStatusChart, { ...subscriptionStatusQuery })
			})]
		}),
		/* @__PURE__ */ _jsx("div", {
			className: "dashboard-grid dashboard-grid--stream-only",
			children: /* @__PURE__ */ _jsxs("section", {
				className: "customs-stream card",
				"aria-label": "Priority Customs Stream",
				children: [/* @__PURE__ */ _jsxs("div", {
					className: "card-heading",
					children: [/* @__PURE__ */ _jsx("h3", { children: "Priority Customs Stream" }), /* @__PURE__ */ _jsx("span", {
						className: "live-badge",
						children: "Live alerts"
					})]
				}), existingLoading && !syncStatus ? /* @__PURE__ */ _jsx("p", {
					className: "admin-inline-empty",
					"aria-live": "polite",
					children: "Loading sync applications…"
				}) : !syncStatus ? /* @__PURE__ */ _jsxs("div", {
					className: "dashboard-overview-state dashboard-overview-state--error",
					role: "alert",
					children: [/* @__PURE__ */ _jsx("span", { children: existingError || "The sync status is unavailable." }), /* @__PURE__ */ _jsx(Button, {
						onClick: existingRetry,
						children: "Retry"
					})]
				}) : syncStatus.length === 0 ? /* @__PURE__ */ _jsx("p", {
					className: "admin-inline-empty",
					children: "No sync applications are configured."
				}) : syncStatus.map((item) => /* @__PURE__ */ _jsxs("article", {
					className: `stream-item ${item.successStatus ? "sync-item--success" : "sync-item--failure"}`,
					children: [/* @__PURE__ */ _jsx("span", {
						className: item.lastRunTime === null ? item.successStatus ? "neutral-dot" : "red-dot" : item.successStatus ? "green-dot" : "red-dot",
						"aria-hidden": "true"
					}), /* @__PURE__ */ _jsxs("div", { children: [
						/* @__PURE__ */ _jsx("h4", { children: item.appName }),
						/* @__PURE__ */ _jsxs("p", { children: [
							"Data was last sync on",
							" ",
							/* @__PURE__ */ _jsx("strong", { children: formatDateTime(item.lastRunTime) })
						] }),
						/* @__PURE__ */ _jsx("p", { children: item.successStatus ? "Synchronized successfully" : `Synchronization failed${item.errorText ? `; ${item.errorText}` : ""}` })
					] })]
				}, item.appName))]
			})
		}),
		isEmpty && /* @__PURE__ */ _jsx("p", {
			className: "admin-inline-empty",
			role: "status",
			children: "No dashboard records have been recorded yet."
		})
	] });
}
function ReadyToProcessConsigneePicker({ options, selected, onChange, onDirty }) {
	const [availableQuery, setAvailableQuery] = useState("");
	const [assignedQuery, setAssignedQuery] = useState("");
	const [selectedAvailable, setSelectedAvailable] = useState([]);
	const [selectedAssigned, setSelectedAssigned] = useState([]);
	const [searchedOptions, setSearchedOptions] = useState([]);
	const [searchLoading, setSearchLoading] = useState(false);
	const [searchError, setSearchError] = useState("");
	useEffect(() => {
		const search = availableQuery.trim();
		if (search.length < 4) return;
		let active = true;
		const timer = window.setTimeout(() => {
			setSearchLoading(true);
			void apiGet(`/api/admin/portal/consignee-options?search=${encodeURIComponent(search)}`).then((result) => {
				if (!Array.isArray(result)) {
					throw new Error("The server returned an invalid consignee list.");
				}
				if (active) setSearchedOptions(result);
			}).catch((cause) => {
				if (active) {
					setSearchError(cause instanceof Error ? cause.message : "Could not search consignee TINs.");
				}
			}).finally(() => {
				if (active) setSearchLoading(false);
			});
		}, 250);
		return () => {
			active = false;
			window.clearTimeout(timer);
		};
	}, [availableQuery]);
	function updateAvailableQuery(value) {
		setAvailableQuery(value);
		setSearchError("");
		setSearchedOptions([]);
		if (value.trim().length < 4) setSearchLoading(false);
	}
	const allOptions = useMemo(() => {
		const byId = new Map();
		for (const option of [...options, ...searchedOptions]) {
			const id = String(option.id);
			byId.set(id, {
				...option,
				id,
				name: option.name ?? id
			});
		}
		return Array.from(byId.values());
	}, [options, searchedOptions]);
	const unfilteredAvailableOptions = useMemo(() => allOptions.filter((option) => !selected.includes(String(option.id))), [allOptions, selected]);
	const availableOptions = useMemo(() => unfilteredAvailableOptions.filter((option) => String(option.name ?? option.id).toLowerCase().includes(availableQuery.trim().toLowerCase())), [availableQuery, unfilteredAvailableOptions]);
	const assignedOptions = useMemo(() => selected.map((id) => ({
		id,
		name: id
	})).filter((option) => String(option.name).toLowerCase().includes(assignedQuery.trim().toLowerCase())), [assignedQuery, selected]);
	function moveAvailable(all) {
		const source = all ? unfilteredAvailableOptions : availableOptions;
		const ids = source.filter((option) => all || selectedAvailable.includes(String(option.id))).map((option) => String(option.id));
		if (ids.length === 0) return;
		onChange(Array.from(new Set([...selected, ...ids])));
		onDirty();
		setSelectedAvailable([]);
		setSelectedAssigned([]);
	}
	function moveAssigned(all) {
		const source = all ? selected.map((id) => ({
			id,
			name: id
		})) : assignedOptions;
		const ids = source.filter((option) => all || selectedAssigned.includes(String(option.id))).map((option) => String(option.id));
		if (ids.length === 0) return;
		onChange(selected.filter((id) => !ids.includes(id)));
		onDirty();
		setSelectedAvailable([]);
		setSelectedAssigned([]);
	}
	return /* @__PURE__ */ _jsxs("div", {
		className: "ready-setting-picker",
		children: [
			/* @__PURE__ */ _jsxs("section", {
				className: "ready-setting-list",
				children: [
					/* @__PURE__ */ _jsxs("header", {
						className: "ready-setting-list-header",
						children: [/* @__PURE__ */ _jsxs("div", { children: [/* @__PURE__ */ _jsx("h3", { children: "UN-ASSIGNED" }), /* @__PURE__ */ _jsxs("p", { children: [
							"Available Consignees (",
							unfilteredAvailableOptions.length,
							")"
						] })] }), /* @__PURE__ */ _jsx(Button, {
							onClick: () => updateAvailableQuery(""),
							children: "Show All"
						})]
					}),
					/* @__PURE__ */ _jsx("label", {
						className: "ready-setting-search",
						children: /* @__PURE__ */ _jsx("input", {
							type: "search",
							"aria-label": "Filter unassigned consignees",
							placeholder: "Filter consignees...",
							value: availableQuery,
							onChange: (event) => updateAvailableQuery(event.target.value)
						})
					}),
					/* @__PURE__ */ _jsxs("div", {
						className: "ready-setting-options",
						role: "group",
						"aria-label": "Unassigned consignees",
						children: [
							availableOptions.map((option) => {
								const id = String(option.id);
								return /* @__PURE__ */ _jsxs("label", {
									className: "ready-setting-option",
									children: [/* @__PURE__ */ _jsx("input", {
										type: "checkbox",
										checked: selectedAvailable.includes(id),
										onChange: (event) => setSelectedAvailable((current) => event.target.checked ? [...current, id] : current.filter((value) => value !== id))
									}), /* @__PURE__ */ _jsx("span", { children: String(option.name ?? id) })]
								}, id);
							}),
							searchLoading && /* @__PURE__ */ _jsx("p", {
								className: "ready-setting-list-message",
								children: "Searching…"
							}),
							!searchLoading && availableOptions.length === 0 && /* @__PURE__ */ _jsx("p", {
								className: "ready-setting-list-message",
								children: availableQuery.trim().length > 0 && availableQuery.trim().length < 4 ? "Enter at least 4 characters to search all consignee TINs." : "No available consignee TINs."
							})
						]
					})
				]
			}),
			/* @__PURE__ */ _jsxs("div", {
				className: "ready-setting-transfer-controls",
				"aria-label": "Move consignee assignments",
				children: [
					/* @__PURE__ */ _jsx(Button, {
						className: "ready-setting-transfer-button",
						"aria-label": "Assign all unassigned consignees",
						disabled: unfilteredAvailableOptions.length === 0,
						onClick: () => moveAvailable(true),
						children: ">>"
					}),
					/* @__PURE__ */ _jsx(Button, {
						className: "ready-setting-transfer-button",
						"aria-label": "Assign selected consignees",
						disabled: selectedAvailable.length === 0,
						onClick: () => moveAvailable(false),
						children: ">"
					}),
					/* @__PURE__ */ _jsx(Button, {
						className: "ready-setting-transfer-button",
						"aria-label": "Unassign selected consignees",
						disabled: selectedAssigned.length === 0,
						onClick: () => moveAssigned(false),
						children: "<"
					}),
					/* @__PURE__ */ _jsx(Button, {
						className: "ready-setting-transfer-button",
						"aria-label": "Unassign all consignees",
						disabled: selected.length === 0,
						onClick: () => moveAssigned(true),
						children: "<<"
					})
				]
			}),
			/* @__PURE__ */ _jsxs("section", {
				className: "ready-setting-list",
				children: [
					/* @__PURE__ */ _jsxs("header", {
						className: "ready-setting-list-header",
						children: [/* @__PURE__ */ _jsxs("div", { children: [/* @__PURE__ */ _jsx("h3", { children: "ASSIGNED" }), /* @__PURE__ */ _jsxs("p", { children: [
							"Selected for this rule (",
							selected.length,
							")"
						] })] }), /* @__PURE__ */ _jsx(Button, {
							onClick: () => setAssignedQuery(""),
							children: "Show All"
						})]
					}),
					/* @__PURE__ */ _jsx("label", {
						className: "ready-setting-search",
						children: /* @__PURE__ */ _jsx("input", {
							type: "search",
							"aria-label": "Filter assigned consignees",
							placeholder: "Filter consignees...",
							value: assignedQuery,
							onChange: (event) => setAssignedQuery(event.target.value)
						})
					}),
					/* @__PURE__ */ _jsxs("div", {
						className: "ready-setting-options",
						role: "group",
						"aria-label": "Assigned consignees",
						children: [assignedOptions.map((option) => {
							const id = String(option.id);
							return /* @__PURE__ */ _jsxs("label", {
								className: "ready-setting-option",
								children: [/* @__PURE__ */ _jsx("input", {
									type: "checkbox",
									checked: selectedAssigned.includes(id),
									onChange: (event) => setSelectedAssigned((current) => event.target.checked ? [...current, id] : current.filter((value) => value !== id))
								}), /* @__PURE__ */ _jsx("span", { children: String(option.name ?? id) })]
							}, id);
						}), assignedOptions.length === 0 && /* @__PURE__ */ _jsx("p", {
							className: "ready-setting-list-message",
							children: "No consignees assigned."
						})]
					})
				]
			}),
			searchError && /* @__PURE__ */ _jsx("p", {
				className: "request-error-message ready-setting-search-error",
				role: "alert",
				children: searchError
			})
		]
	});
}
function UserGroupMappingPage({ canManage }) {
	const [employees, setEmployees] = useState([]);
	const [groups, setGroups] = useState([]);
	const [employeeId, setEmployeeId] = useState("");
	const [assignedGroupIds, setAssignedGroupIds] = useState([]);
	const [selectedAvailableIds, setSelectedAvailableIds] = useState([]);
	const [selectedAssignedIds, setSelectedAssignedIds] = useState([]);
	const [availableFilter, setAvailableFilter] = useState("");
	const [assignedFilter, setAssignedFilter] = useState("");
	const [showAllAvailable, setShowAllAvailable] = useState(false);
	const [showAllAssigned, setShowAllAssigned] = useState(false);
	const [pendingEmployeeId, setPendingEmployeeId] = useState(null);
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
		void Promise.all([apiGet("/api/admin/portal/user-group-mappings"), apiGet("/api/admin/portal/groups")]).then(([employeeRows, groupRows]) => {
			if (!Array.isArray(employeeRows) || !Array.isArray(groupRows)) {
				throw new Error("The server returned invalid mapping options.");
			}
			const nextEmployees = employeeRows.map((row) => {
				if (!row || typeof row !== "object" || !/^\d+$/.test(String(row.id))) {
					throw new Error("The server returned an invalid employee mapping.");
				}
				if (!Array.isArray(row.groupIds)) {
					throw new Error("The server returned invalid employee group assignments.");
				}
				const groupIds = row.groupIds.map((value) => {
					const id = String(value);
					if (!/^\d+$/.test(id)) {
						throw new Error("The server returned an invalid group assignment.");
					}
					return id;
				});
				return {
					id: String(row.id),
					employee: typeof row.employee === "string" ? row.employee.trim() : "",
					employeeCode: typeof row.employeeCode === "string" ? row.employeeCode.trim() : "",
					groupIds: Array.from(new Set(groupIds))
				};
			});
			const nextGroups = groupRows.map((row) => {
				if (!row || typeof row !== "object" || !/^\d+$/.test(String(row.id))) {
					throw new Error("The server returned an invalid security group.");
				}
				if (row.name !== null && typeof row.name !== "string") {
					throw new Error("The server returned an invalid security group name.");
				}
				const id = String(row.id);
				return {
					id,
					name: typeof row.name === "string" && row.name.trim() ? row.name.trim() : `Unnamed group (${id})`
				};
			});
			if (active) {
				setEmployees(nextEmployees);
				setGroups(nextGroups);
			}
		}).catch((cause) => {
			if (active) {
				setLoadError(cause instanceof Error ? cause.message : "Could not load employee group mappings.");
			}
		}).finally(() => {
			if (active) setLoading(false);
		});
		return () => {
			active = false;
		};
	}, [refreshKey]);
	const employee = employees.find((item) => item.id === employeeId);
	const originalGroupIds = employee?.groupIds ?? [];
	const mappingDirty = Boolean(employee) && !sameStringSet(assignedGroupIds, originalGroupIds);
	useEffect(() => {
		if (!mappingDirty) return;
		const warnBeforeUnload = (event) => {
			event.preventDefault();
			event.returnValue = "";
		};
		window.addEventListener("beforeunload", warnBeforeUnload);
		return () => window.removeEventListener("beforeunload", warnBeforeUnload);
	}, [mappingDirty]);
	const assignedIdSet = new Set(assignedGroupIds);
	const availableGroups = employee ? groups.filter((group) => !assignedIdSet.has(group.id) && group.name.toLowerCase().includes(availableFilter.trim().toLowerCase())) : [];
	const assignedGroups = employee ? groups.filter((group) => assignedIdSet.has(group.id) && group.name.toLowerCase().includes(assignedFilter.trim().toLowerCase())) : [];
	const visibleAvailableGroups = showAllAvailable ? availableGroups : availableGroups.slice(0, 2);
	const visibleAssignedGroups = showAllAssigned ? assignedGroups : assignedGroups.slice(0, 2);
	function applyEmployeeSelection(nextEmployeeId) {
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
	function requestEmployeeSelection(nextEmployeeId) {
		if (nextEmployeeId === employeeId) return;
		if (mappingDirty) {
			setPendingEmployeeId(nextEmployeeId);
			return;
		}
		applyEmployeeSelection(nextEmployeeId);
	}
	function transferGroups(direction, transferAll) {
		if (!canManage || !employee) return;
		const visibleGroups = direction === "assign" ? transferAll ? availableGroups : visibleAvailableGroups : transferAll ? assignedGroups : visibleAssignedGroups;
		const selectedIds = direction === "assign" ? selectedAvailableIds : selectedAssignedIds;
		const movedIds = visibleGroups.filter((group) => transferAll || selectedIds.includes(group.id)).map((group) => group.id);
		if (movedIds.length === 0) return;
		setAssignedGroupIds((current) => direction === "assign" ? Array.from(new Set([...current, ...movedIds])) : current.filter((id) => !movedIds.includes(id)));
		setSelectedAvailableIds([]);
		setSelectedAssignedIds([]);
		setSaveError("");
		setSaveMessage("");
	}
	async function saveAssignments(event) {
		event.preventDefault();
		if (!canManage || !employee || !mappingDirty || saving) return;
		const savedIds = Array.from(new Set(assignedGroupIds));
		setSaving(true);
		setSaveError("");
		setSaveMessage("");
		try {
			await apiMutation(`/api/admin/portal/user-group-mappings/${encodeURIComponent(employee.id)}`, "PUT", { groupIds: savedIds.join(",") });
			setEmployees((current) => current.map((item) => item.id === employee.id ? {
				...item,
				groupIds: savedIds
			} : item));
			setAssignedGroupIds(savedIds);
			setSelectedAvailableIds([]);
			setSelectedAssignedIds([]);
			setSaveMessage(`Assignments saved for ${employee.employee || "employee"}.`);
		} catch (cause) {
			setSaveError(cause instanceof Error ? cause.message : "Could not save group assignments.");
		} finally {
			setSaving(false);
		}
	}
	const pendingEmployee = employees.find((item) => item.id === pendingEmployeeId);
	return /* @__PURE__ */ _jsxs("div", {
		className: "user-group-mapping-page",
		children: [
			/* @__PURE__ */ _jsx(AdminPageHeader, {
				title: "User Group Mapping",
				count: employees.length
			}),
			loading ? /* @__PURE__ */ _jsx("section", {
				className: "card admin-state",
				"aria-live": "polite",
				children: "Loading employee group mappings…"
			}) : loadError ? /* @__PURE__ */ _jsxs("section", {
				className: "card admin-state request-error",
				role: "alert",
				children: [
					/* @__PURE__ */ _jsx("h2", { children: "Could not load user group mappings" }),
					/* @__PURE__ */ _jsx("p", { children: loadError }),
					/* @__PURE__ */ _jsx(Button, {
						onClick: () => setRefreshKey((key) => key + 1),
						children: "Retry"
					})
				]
			}) : /* @__PURE__ */ _jsxs("form", {
				className: "card user-group-mapping-card",
				onSubmit: (event) => void saveAssignments(event),
				children: [
					/* @__PURE__ */ _jsx(Field, {
						label: "Employee",
						required: true,
						selectArrow: /* @__PURE__ */ _jsx(Asset, {
							name: "imgVector1",
							screen: 179
						}),
						children: /* @__PURE__ */ _jsxs("select", {
							required: true,
							value: employeeId,
							onChange: (event) => requestEmployeeSelection(event.target.value),
							children: [/* @__PURE__ */ _jsx("option", {
								value: "",
								children: "Select Employee"
							}), employees.map((item) => /* @__PURE__ */ _jsxs("option", {
								value: item.id,
								children: [
									item.employee || `Employee ${item.id}`,
									item.employeeCode ? ` · ${item.employeeCode}` : "",
									` (${item.id})`
								]
							}, item.id))]
						})
					}),
					employees.length === 0 && /* @__PURE__ */ _jsx("p", {
						className: "user-group-empty-message",
						children: "No active employees are available for group mapping."
					}),
					/* @__PURE__ */ _jsxs("div", {
						className: `user-group-warning${mappingDirty ? " is-dirty" : ""}`,
						role: mappingDirty || !canManage ? "status" : "note",
						children: [/* @__PURE__ */ _jsx("span", {
							className: "user-group-warning-icon",
							"aria-hidden": "true",
							children: "i"
						}), /* @__PURE__ */ _jsx("p", { children: !canManage ? "This mapping is read-only. An administrator's save replaces the employee's complete group assignment set." : mappingDirty ? "You have unsaved changes. Saving replaces the employee's complete group assignment set; save or discard them before switching employees." : employee ? "Saving replaces this employee's complete group assignment set. Save changes before switching employees." : "Select an employee to view their group assignments. Saving replaces the complete assignment set." })]
					}),
					/* @__PURE__ */ _jsxs("div", {
						className: "user-group-dual-list",
						role: "group",
						"aria-label": "Employee group assignments",
						children: [
							/* @__PURE__ */ _jsxs("section", {
								className: "user-group-list-column",
								"aria-labelledby": "unassigned-groups-title",
								children: [
									/* @__PURE__ */ _jsxs("header", {
										className: "user-group-list-header",
										children: [/* @__PURE__ */ _jsxs("div", { children: [/* @__PURE__ */ _jsx("h2", {
											id: "unassigned-groups-title",
											children: "UN-ASSIGNED"
										}), /* @__PURE__ */ _jsxs("p", { children: [
											availableGroups.length,
											" available group",
											availableGroups.length === 1 ? "" : "s"
										] })] }), availableGroups.length > 2 && /* @__PURE__ */ _jsx(Button, {
											className: "user-group-show-all",
											onClick: () => {
												setShowAllAvailable((value) => !value);
												setSelectedAvailableIds([]);
											},
											children: showAllAvailable ? "Show Less" : "[Show All]"
										})]
									}),
									/* @__PURE__ */ _jsxs("label", {
										className: "user-group-filter",
										children: [/* @__PURE__ */ _jsx("span", {
											className: "visually-hidden",
											children: "Filter unassigned groups"
										}), /* @__PURE__ */ _jsx("input", {
											type: "search",
											placeholder: "Filter groups...",
											"aria-label": "Filter unassigned groups",
											value: availableFilter,
											onChange: (event) => {
												setAvailableFilter(event.target.value);
												setSelectedAvailableIds([]);
											}
										})]
									}),
									/* @__PURE__ */ _jsxs("div", {
										className: "user-group-options",
										role: "group",
										"aria-label": "Unassigned groups",
										children: [visibleAvailableGroups.map((group) => /* @__PURE__ */ _jsxs("label", {
											className: "user-group-option",
											children: [/* @__PURE__ */ _jsx("input", {
												type: "checkbox",
												checked: selectedAvailableIds.includes(group.id),
												disabled: !canManage || !employee,
												onChange: (event) => setSelectedAvailableIds((current) => event.target.checked ? [...current, group.id] : current.filter((id) => id !== group.id))
											}), /* @__PURE__ */ _jsx("span", { children: group.name })]
										}, group.id)), visibleAvailableGroups.length === 0 && /* @__PURE__ */ _jsx("p", {
											className: "user-group-list-empty",
											children: !employee ? "Select an employee to load groups." : availableFilter ? "No matching groups." : "No unassigned groups."
										})]
									})
								]
							}),
							/* @__PURE__ */ _jsxs("div", {
								className: "user-group-transfer-controls",
								role: "group",
								"aria-label": "Move groups",
								children: [
									/* @__PURE__ */ _jsx(Button, {
										className: "user-group-transfer-button",
										"aria-label": "Assign visible unassigned groups",
										title: "Assign visible unassigned groups",
										disabled: !canManage || !employee || visibleAvailableGroups.length === 0,
										onClick: () => transferGroups("assign", true),
										children: ">>"
									}),
									/* @__PURE__ */ _jsx(Button, {
										className: "user-group-transfer-button",
										"aria-label": "Assign selected groups",
										title: "Assign selected groups",
										disabled: !canManage || !employee || selectedAvailableIds.length === 0,
										onClick: () => transferGroups("assign", false),
										children: ">"
									}),
									/* @__PURE__ */ _jsx(Button, {
										className: "user-group-transfer-button",
										"aria-label": "Unassign selected groups",
										title: "Unassign selected groups",
										disabled: !canManage || !employee || selectedAssignedIds.length === 0,
										onClick: () => transferGroups("unassign", false),
										children: "<"
									}),
									/* @__PURE__ */ _jsx(Button, {
										className: "user-group-transfer-button",
										"aria-label": "Unassign visible assigned groups",
										title: "Unassign visible assigned groups",
										disabled: !canManage || !employee || visibleAssignedGroups.length === 0,
										onClick: () => transferGroups("unassign", true),
										children: "<<"
									})
								]
							}),
							/* @__PURE__ */ _jsxs("section", {
								className: "user-group-list-column",
								"aria-labelledby": "assigned-groups-title",
								children: [
									/* @__PURE__ */ _jsxs("header", {
										className: "user-group-list-header",
										children: [/* @__PURE__ */ _jsxs("div", { children: [/* @__PURE__ */ _jsx("h2", {
											id: "assigned-groups-title",
											children: "ASSIGNED"
										}), /* @__PURE__ */ _jsxs("p", { children: [
											assignedGroups.length,
											" assigned group",
											assignedGroups.length === 1 ? "" : "s"
										] })] }), assignedGroups.length > 2 && /* @__PURE__ */ _jsx(Button, {
											className: "user-group-show-all",
											onClick: () => {
												setShowAllAssigned((value) => !value);
												setSelectedAssignedIds([]);
											},
											children: showAllAssigned ? "Show Less" : "[Show All]"
										})]
									}),
									/* @__PURE__ */ _jsxs("label", {
										className: "user-group-filter",
										children: [/* @__PURE__ */ _jsx("span", {
											className: "visually-hidden",
											children: "Filter assigned groups"
										}), /* @__PURE__ */ _jsx("input", {
											type: "search",
											placeholder: "Filter groups...",
											"aria-label": "Filter assigned groups",
											value: assignedFilter,
											onChange: (event) => {
												setAssignedFilter(event.target.value);
												setSelectedAssignedIds([]);
											}
										})]
									}),
									/* @__PURE__ */ _jsxs("div", {
										className: "user-group-options",
										role: "group",
										"aria-label": "Assigned groups",
										children: [visibleAssignedGroups.map((group) => /* @__PURE__ */ _jsxs("label", {
											className: "user-group-option",
											children: [/* @__PURE__ */ _jsx("input", {
												type: "checkbox",
												checked: selectedAssignedIds.includes(group.id),
												disabled: !canManage || !employee,
												onChange: (event) => setSelectedAssignedIds((current) => event.target.checked ? [...current, group.id] : current.filter((id) => id !== group.id))
											}), /* @__PURE__ */ _jsx("span", { children: group.name })]
										}, group.id)), visibleAssignedGroups.length === 0 && /* @__PURE__ */ _jsx("p", {
											className: "user-group-list-empty",
											children: !employee ? "Select an employee to load groups." : assignedFilter ? "No matching groups." : "No groups assigned."
										})]
									})
								]
							})
						]
					}),
					saveError && /* @__PURE__ */ _jsx("p", {
						className: "request-error-message",
						role: "alert",
						children: saveError
					}),
					saveMessage && /* @__PURE__ */ _jsx("p", {
						className: "user-group-save-message",
						role: "status",
						children: saveMessage
					}),
					/* @__PURE__ */ _jsx("div", {
						className: "user-group-form-actions",
						children: /* @__PURE__ */ _jsx(Button, {
							type: "submit",
							tone: "primary",
							disabled: !canManage || !employee || !mappingDirty || saving,
							children: saving ? "Saving…" : "Save Setting"
						})
					})
				]
			}),
			pendingEmployeeId !== null && /* @__PURE__ */ _jsx(Modal, {
				title: "Discard unsaved assignments?",
				className: "user-group-confirm-modal",
				onClose: () => setPendingEmployeeId(null),
				footer: /* @__PURE__ */ _jsxs(_Fragment, { children: [/* @__PURE__ */ _jsx(Button, {
					onClick: () => setPendingEmployeeId(null),
					children: "Keep Editing"
				}), /* @__PURE__ */ _jsx(Button, {
					tone: "danger",
					onClick: () => {
						applyEmployeeSelection(pendingEmployeeId);
						setPendingEmployeeId(null);
					},
					children: "Discard and Switch"
				})] }),
				children: /* @__PURE__ */ _jsxs("p", { children: [
					"Unsaved assignments for ",
					employee?.employee || "this employee",
					" will be discarded",
					pendingEmployee ? ` before switching to ${pendingEmployee.employee || "another employee"}.` : " before clearing the employee selection."
				] })
			})
		]
	});
}
function ResourcePage({ route, pageKey, definition, canManage }) {
	const navigate = useNavigate();
	const [rows, setRows] = useState([]);
	const [processingCounts, setProcessingCounts] = useState(null);
	const [query, setQuery] = useState("");
	const [responsivePageSize, setResponsivePageSize] = useState(() => window.innerWidth >= 1e3 ? 10 : 5);
	const [clientPage, setClientPage] = useState(1);
	const [serverPage, setServerPage] = useState(1);
	const [serverPageSize, setServerPageSize] = useState(() => window.innerWidth >= 1e3 ? 10 : 5);
	const [serverTotalCount, setServerTotalCount] = useState(0);
	const [loading, setLoading] = useState(true);
	const [error, setError] = useState("");
	const [formError, setFormError] = useState("");
	const [saving, setSaving] = useState(false);
	const [formDirty, setFormDirty] = useState(false);
	const [refreshKey, setRefreshKey] = useState(0);
	const [toast, setToast] = useState("");
	const [toastType, setToastType] = useState("success");
	const [confirming, setConfirming] = useState(null);
	const [pendingAction, setPendingAction] = useState(null);
	const [actionReason, setActionReason] = useState("");
	const [actionError, setActionError] = useState("");
	const [actionSubmitting, setActionSubmitting] = useState(false);
	const [employeeAccountAction, setEmployeeAccountAction] = useState(null);
	const [employeeAccountActionSubmitting, setEmployeeAccountActionSubmitting] = useState(false);
	const [draft, setDraft] = useState({});
	const [choices, setChoices] = useState({});
	const [selectedConsignees, setSelectedConsignees] = useState([]);
	const [selectedOptionIds, setSelectedOptionIds] = useState([]);
	const [selectedGroupIds, setSelectedGroupIds] = useState([]);
	const [groupQuery, setGroupQuery] = useState("");
	const [selectedPermissionIds, setSelectedPermissionIds] = useState([]);
	const [permissionQuery, setPermissionQuery] = useState("");
	useEffect(() => {
		const breakpoint = window.matchMedia("(min-width: 1000px)");
		const handleBreakpointChange = (event) => {
			const nextPageSize = event.matches ? 10 : 5;
			setResponsivePageSize(nextPageSize);
			setClientPage(1);
			setServerPageSize(nextPageSize);
			setServerPage(1);
		};
		breakpoint.addEventListener("change", handleBreakpointChange);
		return () => breakpoint.removeEventListener("change", handleBreakpointChange);
	}, []);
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
	const canCreate = (definition.canCreate ?? (!definition.readOnly && Boolean(definition.fields))) && (!requiresManagePermission || canManage);
	const canEdit = (definition.canEdit ?? (!definition.readOnly && Boolean(definition.fields))) && (!requiresManagePermission || canManage);
	const canDelete = (definition.canDelete ?? !definition.readOnly) && (!requiresManagePermission || canManage);
	const showListTools = pageKey !== "user-group-mappings" && !(isReadySettingPage && editing);
	const filteredRows = useMemo(() => isServerPaged ? rows : rows.filter((row) => JSON.stringify(row).toLowerCase().includes(query.trim().toLowerCase())), [
		isServerPaged,
		query,
		rows
	]);
	const clientPageCount = Math.max(1, Math.ceil(filteredRows.length / responsivePageSize));
	const visibleClientPage = Math.min(clientPage, clientPageCount);
	const clientPagination = {
		count: filteredRows.length,
		page: visibleClientPage,
		size: responsivePageSize,
		setPage: setClientPage,
		setSize: (size) => {
			setResponsivePageSize(size);
			setClientPage(1);
		}
	};
	const visibleRows = isServerPaged ? rows : filteredRows.slice((visibleClientPage - 1) * responsivePageSize, visibleClientPage * responsivePageSize);
	const serverPagination = {
		count: serverTotalCount,
		page: serverPage,
		size: serverPageSize,
		setPage: setServerPage,
		setSize: (size) => {
			setServerPageSize(size);
			setServerPage(1);
		}
	};
	const pagination = isServerPaged ? serverPagination : clientPagination;
	const totalProcessingCount = processingCounts ? processingCounts.pending + processingCounts.inProgress + processingCounts.rejected : undefined;
	async function runExport(format, exportRows) {
		try {
			await exportAdminRows(format, pageKey, exportRows);
			if (format === "copy") {
				showToast("Copied to clipboard successfully");
			}
		} catch (cause) {
			showToast(cause instanceof Error ? cause.message : "The export could not be completed.");
		}
	}
	function showToast(message, type = "success") {
		setToastType(type);
		setToast(message);
	}
	useEffect(() => {
		let active = true;
		setLoading(true);
		setError("");
		const pagedSearchUrl = new URL(`${endpoint}/search`, window.location.origin);
		pagedSearchUrl.searchParams.set("page", String(serverPage));
		pagedSearchUrl.searchParams.set("pageSize", String(serverPageSize));
		pagedSearchUrl.searchParams.set("search", query.trim());
		const listRequest = isServerPaged ? apiGet(`${pagedSearchUrl.pathname}${pagedSearchUrl.search}`) : apiGet(endpoint);
		const countsRequest = isProcessing ? apiGet("/api/admin/portal/declarations/status-counts") : Promise.resolve(null);
		Promise.all([listRequest, countsRequest]).then(([result, counts]) => {
			if (isProcessing && (!counts || !Number.isInteger(counts.pending) || counts.pending < 0 || !Number.isInteger(counts.inProgress) || counts.inProgress < 0 || !Number.isInteger(counts.rejected) || counts.rejected < 0)) {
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
		}).catch((cause) => {
			if (active) {
				setError(cause instanceof Error ? cause.message : "The request failed.");
			}
		}).finally(() => {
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
		refreshKey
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
		const initial = {};
		for (const field of definition.fields ?? []) {
			const value = selected?.[field.key];
			initial[field.key] = field.type === "theme" ? window.localStorage.getItem("cdns-admin-theme") ?? "system" : field.type === "checkbox" ? Boolean(value) : field.key === "items" && value === undefined ? "10" : field.key === "consignees" && Array.isArray(value) ? value.join("\n") : value === null || value === undefined ? "" : String(value);
		}
		setSelectedConsignees(Array.isArray(selected?.consignees) ? selected.consignees.map(String) : []);
		setSelectedGroupIds(Array.isArray(selected?.groupIds) ? selected.groupIds.map(String) : typeof selected?.groupIds === "string" ? selected.groupIds.split(",").filter(Boolean) : []);
		setSelectedPermissionIds(Array.isArray(selected?.permissionIds) ? selected.permissionIds.map(String) : typeof selected?.permissionIds === "string" ? selected.permissionIds.split(",").filter(Boolean) : []);
		setSelectedOptionIds([]);
		setDraft(initial);
		setFormDirty(false);
	}, [
		definition.fields,
		editId,
		editing,
		rows
	]);
	useEffect(() => {
		setFormError("");
		setChoices({});
		const requiredChoices = new Set((definition.fields ?? []).map((field) => field.type).filter((type) => type === "department" || type === "office-code" || type === "company" || type === "member" || type === "group" || type === "permission" || pageKey === "rules" && type === "textarea"));
		if (requiredChoices.size === 0) {
			setChoices({});
			return;
		}
		let active = true;
		void (async () => {
			try {
				const requestTypes = Array.from(requiredChoices).filter((type) => type === "department" || type === "office-code");
				const entries = await Promise.all(requestTypes.map(async (type) => {
					const result = await apiGet(type === "department" ? "/api/admin/portal/departments" : "/api/admin/portal/master-data");
					if (!Array.isArray(result)) {
						throw new Error("The server returned an invalid choice list.");
					}
					return [type, type === "department" ? result : result.filter((item) => item.category === "Office code")];
				}));
				const next = Object.fromEntries(entries);
				if (requiredChoices.has("company") || requiredChoices.has("member")) {
					const options = await apiGet("/api/admin/portal/company-member-mappings/options");
					next.company = options.companies;
					next.member = options.members;
				}
				if (requiredChoices.has("group")) {
					next.group = await apiGet("/api/admin/portal/groups");
				}
				if (requiredChoices.has("permission")) {
					next.permission = await apiGet("/api/admin/portal/roles-permissions/functions");
				}
				if (pageKey === "rules") {
					next.consignees = await apiGet("/api/admin/portal/consignee-options");
				}
				if (active) setChoices(next);
			} catch (cause) {
				if (active) {
					setFormError(cause instanceof Error ? cause.message : "Could not load form options.");
				}
			}
		})();
		return () => {
			active = false;
		};
	}, [definition.fields, pageKey]);
	useEffect(() => {
		if (!toast) return;
		const duration = toast === "Copied to clipboard successfully" ? 3e3 : 4e3;
		const timer = window.setTimeout(() => setToast(""), duration);
		return () => window.clearTimeout(timer);
	}, [toast]);
	const refresh = () => {
		setQuery("");
		setServerPage(1);
		setRefreshKey((key) => key + 1);
	};
	const listToolbar = showListTools ? /* @__PURE__ */ _jsx(Toolbar, {
		query,
		onQuery: (value) => {
			setQuery(value);
			setClientPage(1);
			if (isServerPaged) setServerPage(1);
		},
		onRefresh: refresh,
		onExport: () => void runExport("csv", filteredRows),
		exportOptions: [...[
			"print",
			"csv",
			"excel",
			"pdf",
			"copy"
		].map((format) => ({
			label: format === "print" ? "Print" : format === "csv" ? "CSV" : format === "excel" ? "Excel" : format === "pdf" ? "PDF" : "Copy",
			onExport: () => void runExport(format, filteredRows)
		})), ...isProcessing ? [{
			label: "Export current page (CSV)",
			onExport: () => void runExport("csv", visibleRows)
		}] : []],
		canExport: filteredRows.length > 0
	}) : null;
	function closeForm() {
		if (saving) return;
		if (formDirty && !window.confirm("Discard your unsaved changes?")) {
			return;
		}
		navigate(toPublicRoute(baseRoute));
	}
	function updateDraft(key, value) {
		setFormDirty(true);
		setDraft((current) => ({
			...current,
			[key]: value
		}));
	}
	async function save(event) {
		event.preventDefault();
		if (saving) return;
		setSaving(true);
		setFormError("");
		const payload = {};
		for (const field of definition.fields ?? []) {
			const value = draft[field.key];
			if (field.type === "number" || field.type === "department" || field.type === "company" || field.type === "member") {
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
			await apiMutation(isNew ? endpoint : `${endpoint.split("?")[0]}/${encodeURIComponent(editId)}`, isNew ? "POST" : "PUT", payload);
			if (pageKey === "profile" && typeof draft.theme === "string") {
				window.localStorage.setItem("cdns-admin-theme", draft.theme);
				document.documentElement.dataset.theme = draft.theme;
			}
			setFormDirty(false);
			showToast(`${definition.title} saved`);
			navigate(toPublicRoute(baseRoute));
			setRefreshKey((key) => key + 1);
		} catch (cause) {
			setFormError(cause instanceof Error ? cause.message : "Save request failed.");
		} finally {
			setSaving(false);
		}
	}
	async function submitEmployeeAccountAction() {
		if (!employeeAccountAction || employeeAccountActionSubmitting) return;
		setEmployeeAccountActionSubmitting(true);
		const actionRoutes = {
			create: "account",
			reset: "password-reset-email",
			resend: "activation-email"
		};
		try {
			const action = employeeAccountAction;
			const result = await apiMutation(
				`${endpoint}/${encodeURIComponent(String(action.row.id))}/${actionRoutes[action.kind]}`,
				"POST"
			);
			if (!result || result.success !== true) {
				const error = new Error(result?.message || "The employee account action could not be completed.");
				error.title = result?.title;
				error.alertType = result?.alertType;
				throw error;
			}
			const alertType = ["success", "warning", "error"].includes(result.alertType) ? result.alertType : "success";
			showToast(`${result.title}: ${result.message}`, alertType);
			refresh();
		} catch (cause) {
			const title = cause instanceof Error && typeof cause.title === "string" ? `${cause.title}: ` : "";
			const alertType = cause instanceof Error && ["success", "warning", "error"].includes(cause.alertType)
				? cause.alertType
				: "error";
			showToast(`${title}${cause instanceof Error ? cause.message : "The employee account action could not be completed."}`, alertType);
		} finally {
			setEmployeeAccountAction(null);
			setEmployeeAccountActionSubmitting(false);
		}
	}
	async function remove(row) {
		try {
			await apiMutation(`${endpoint.split("?")[0]}/${encodeURIComponent(String(row.id))}`, "DELETE");
			setRows((current) => current.filter((item) => item.id !== row.id));
			if (isServerPaged) {
				setServerTotalCount((count) => Math.max(0, count - 1));
				setRefreshKey((key) => key + 1);
			}
			showToast(`${definition.title} deleted`);
			setConfirming(null);
		} catch (cause) {
			setError(cause instanceof Error ? cause.message : "Delete request failed.");
			setConfirming(null);
		}
	}
	async function toggleStatus(row) {
		try {
			const active = !Boolean(row.active);
			await apiMutation(`${endpoint.split("?")[0]}/${encodeURIComponent(String(row.id))}/status`, "PATCH", { active });
			setRows((current) => current.map((item) => item.id === row.id ? {
				...item,
				active,
				...pageKey === "members" ? { status: active ? "Active" : "Suspended" } : {},
				...pageKey === "notifications" ? { status: active ? "Unread" : "Seen" } : {}
			} : item));
			showToast(definition.statusActionLabels?.[row.active ? 0 : 1] ?? (Boolean(row.active) ? "Record suspended" : "Record activated"));
			return true;
		} catch (cause) {
			setActionError(cause instanceof Error ? cause.message : "Status update failed.");
			return false;
		}
	}
	async function setDeclarationStatus(row, status, reason) {
		try {
			await apiMutation(`${endpoint.split("?")[0]}/${encodeURIComponent(String(row.id))}/status`, "PATCH", {
				status,
				reason
			});
			setRows((current) => current.map((item) => item.id === row.id ? {
				...item,
				status
			} : item));
			setRefreshKey((key) => key + 1);
			showToast(status === "rejected" ? "Declaration rejected" : "Declaration moved to In Progress");
			return true;
		} catch (cause) {
			setActionError(cause instanceof Error ? cause.message : "Status update failed.");
			return false;
		}
	}
	async function reviewRequest(row, approved, comment) {
		try {
			await apiMutation(`${endpoint.split("?")[0]}/${encodeURIComponent(String(row.id))}/status`, "PATCH", {
				approved,
				comment
			});
			setRows((current) => current.map((item) => item.id === row.id ? {
				...item,
				status: approved ? "Approved" : "Rejected"
			} : item));
			showToast(approved ? "Subscription request approved" : "Subscription request rejected");
			return true;
		} catch (cause) {
			setActionError(cause instanceof Error ? cause.message : "Request review failed.");
			return false;
		}
	}
	function moveGroups(toAssigned, all) {
		const available = choices.group ?? [];
		const eligible = available.filter((item) => toAssigned ? !selectedGroupIds.includes(String(item.id)) : selectedGroupIds.includes(String(item.id)));
		const matching = eligible.filter((item) => (all || selectedOptionIds.includes(String(item.id))) && String(item.name ?? item.id).toLowerCase().includes(groupQuery.toLowerCase())).map((item) => String(item.id));
		setSelectedGroupIds((current) => toAssigned ? Array.from(new Set([...current, ...matching])) : current.filter((id) => !matching.includes(id)));
		if (matching.length > 0) setFormDirty(true);
		setSelectedOptionIds([]);
	}
	function movePermissions(toAssigned, all) {
		const available = choices.permission ?? [];
		const eligible = available.filter((item) => toAssigned ? !selectedPermissionIds.includes(String(item.id)) : selectedPermissionIds.includes(String(item.id)));
		const matching = eligible.filter((item) => (all || selectedOptionIds.includes(String(item.id))) && String(item.name ?? item.id).toLowerCase().includes(permissionQuery.toLowerCase())).map((item) => String(item.id));
		setSelectedPermissionIds((current) => toAssigned ? Array.from(new Set([...current, ...matching])) : current.filter((id) => !matching.includes(id)));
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
				succeeded = await setDeclarationStatus(pendingAction.row, "rejected", actionReason.trim());
			} else if (pendingAction.kind === "approve-request") {
				succeeded = await reviewRequest(pendingAction.row, true);
			} else {
				succeeded = await reviewRequest(pendingAction.row, false, actionReason.trim() || undefined);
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
	return /* @__PURE__ */ _jsxs(_Fragment, { children: [
		/* @__PURE__ */ _jsx(AdminPageHeader, {
			title: isReadySettingPage && editing ? `${isNew ? "Add" : "Edit"} Ready to Process Setting` : definition.title,
			count: editing || isSecurityGroupsPage ? undefined : isServerPaged ? serverTotalCount : isProcessing ? totalProcessingCount : rows.length,
			children: canCreate && definition.fields && !editing && !isSecurityGroupsPage && !isReadySettingPage && !isDepartmentsPage || !isProcessing && listToolbar ? /* @__PURE__ */ _jsxs("div", {
				className: "admin-title-actions",
				children: [
					canCreate && definition.fields && !editing && !isSecurityGroupsPage && !isReadySettingPage && !isDepartmentsPage && !isOfficeCodesPage && !isEmployeesPage && /* @__PURE__ */ _jsx(Button, {
						tone: "primary",
						onClick: () => {
							navigate(toPublicRoute(`${baseRoute}/new`));
						},
						children: `New ${definition.title.replace(/ Management| Requests/, "")}`
					}),
					pageKey === "rules" && !route.endsWith("/new") && !route.includes("/edit/") ? /* @__PURE__ */ _jsx(Button, {
						tone: "primary",
						className: "workspace-header-create-button",
						onClick: () => navigate(toPublicRoute("/processing-settings/new")),
						children: "+ New Setting"
					}) : isDepartmentsPage ? /* @__PURE__ */ _jsx(Button, {
						tone: "primary",
						className: "workspace-header-create-button",
						onClick: () => navigate(toPublicRoute("/directorates/new")),
						children: "+ New Directorate"
					}) : isEmployeesPage && canManage ? /* @__PURE__ */ _jsx(Button, {
						tone: "primary",
						className: "workspace-header-create-button",
						onClick: () => navigate(toPublicRoute("/employees/new")),
						children: "+ New Employee"
					}) : isOfficeCodesPage && canManage ? /* @__PURE__ */ _jsx(Button, {
						tone: "primary",
						className: "workspace-header-create-button",
						onClick: () => navigate(toPublicRoute("/office-codes/new")),
						children: "+ New Office Code"
					}) : isSecurityGroupsPage && !route.endsWith("/new") && !route.includes("/edit/") && canManage ? /* @__PURE__ */ _jsx(Button, {
						tone: "primary",
						className: "workspace-header-create-button",
						onClick: () => navigate(toPublicRoute("/security-groups/new")),
						children: "+ New Group"
					}) : null,
					!isProcessing && listToolbar
				]
			}) : null
		}),
		isProcessing && /* @__PURE__ */ _jsxs("div", {
			className: "processing-controls",
			children: [/* @__PURE__ */ _jsx("div", {
				className: "tabs processing-tabs",
				role: "tablist",
				"aria-label": "Processing status",
				children: [
					[
						"Pending",
						"/processing/pending",
						"pending"
					],
					[
						"In Progress",
						"/processing/in-progress",
						"inProgress"
					],
					[
						"Can't Process",
						"/processing/rejected",
						"rejected"
					]
				].map(([label, path, key]) => {
					const count = processingCounts?.[key];
					return /* @__PURE__ */ _jsxs(Link, {
						to: toPublicRoute(path),
						role: "tab",
						"aria-selected": route === path,
						"aria-label": `${label} declarations: ${count ?? "loading"}`,
						className: route === path ? "active" : "",
						children: [label, /* @__PURE__ */ _jsx("span", {
							"aria-hidden": "true",
							children: count ?? "…"
						})]
					}, path);
				})
			}), listToolbar]
		}),
		isReadySettingPage && editing ? !isNew && loading ? /* @__PURE__ */ _jsxs("section", {
			className: "card admin-state",
			"aria-live": "polite",
			children: [
				"Loading ",
				definition.title.toLowerCase(),
				"…"
			]
		}) : !isNew && error ? /* @__PURE__ */ _jsxs("section", {
			className: "card admin-state request-error",
			role: "alert",
			children: [
				/* @__PURE__ */ _jsx("h2", { children: "Request failed" }),
				/* @__PURE__ */ _jsx("p", { children: error }),
				/* @__PURE__ */ _jsx(Button, {
					onClick: refresh,
					children: "Retry"
				})
			]
		}) : null : loading ? /* @__PURE__ */ _jsxs("section", {
			className: "card admin-state",
			"aria-live": "polite",
			children: [
				"Loading ",
				definition.title.toLowerCase(),
				"…"
			]
		}) : error ? /* @__PURE__ */ _jsxs("section", {
			className: "card admin-state request-error",
			role: "alert",
			children: [
				/* @__PURE__ */ _jsx("h2", { children: "Request failed" }),
				/* @__PURE__ */ _jsx("p", { children: error }),
				/* @__PURE__ */ _jsx(Button, {
					onClick: refresh,
					children: "Retry"
				})
			]
		}) : visibleRows.length === 0 ? isReadySettingPage ? /* @__PURE__ */ _jsxs("section", {
			className: "card empty-state ready-setting-empty-state",
			children: [
				/* @__PURE__ */ _jsxs("div", {
					className: "ready-setting-folder-icon-wrap",
					"aria-hidden": "true",
					children: [/* @__PURE__ */ _jsxs("svg", {
						className: "ready-setting-folder-icon",
						viewBox: "0 0 48 48",
						children: [/* @__PURE__ */ _jsx("path", { d: "M7 13.5A3.5 3.5 0 0 1 10.5 10h9l4 4h14A3.5 3.5 0 0 1 41 17.5v17a3.5 3.5 0 0 1-3.5 3.5h-27A3.5 3.5 0 0 1 7 34.5z" }), /* @__PURE__ */ _jsx("path", { d: "M7.5 19h33" })]
					}), /* @__PURE__ */ _jsx("span", { children: "+" })]
				}),
				/* @__PURE__ */ _jsx("h2", { children: query ? "No results found" : "No Settings Configured" }),
				/* @__PURE__ */ _jsx("p", { children: query ? "Try another search or clear the search field." : "No data available" })
			]
		}) : isOfficeCodesPage ? /* @__PURE__ */ _jsxs("section", {
			className: "card empty-state",
			children: [/* @__PURE__ */ _jsx("h2", { children: query ? "No results found" : "No office codes available" }), /* @__PURE__ */ _jsx("p", { children: query ? "Try another search or clear the search field." : "Office codes will appear here when available from the server." })]
		}) : /* @__PURE__ */ _jsxs("section", {
			className: "card empty-state",
			children: [/* @__PURE__ */ _jsx("h2", { children: query ? "No results found" : "No records available" }), /* @__PURE__ */ _jsx("p", { children: query ? "Try another search or clear the search field." : "Records will appear here when available from the server." })]
		}) : isEmployeesPage ? /* @__PURE__ */ _jsx("div", {
			className: "employee-list",
			role: "list",
			"aria-label": "Employee records",
			children: visibleRows.map((row) => {
				const status = String(row.status ?? "No account");
				const statusClass = status === "Active" ? "active" : status === "Suspended" ? "suspended" : status === "No account" ? "no-account" : "pending";
				const renderEmployeeActionButtons = () => [
					canEdit && /* @__PURE__ */ _jsx(Button, {
						className: "employee-action-button employee-action-button--edit",
						onClick: () => {
							navigate(toPublicRoute(`${baseRoute}/edit/${encodeURIComponent(String(row.id))}`));
						},
						children: "Edit"
					}, "edit"),
					canManage && row.hasAccount === false && /* @__PURE__ */ _jsx(Button, {
						className: "employee-action-button employee-action-button--create",
						onClick: () => {
							setEmployeeAccountAction({ row, kind: "create" });
						},
						children: "Create User"
					}, "create-user"),
					canManage && row.hasAccount === true && row.active === true && /* @__PURE__ */ _jsx(Button, {
						className: "employee-action-button employee-action-button--reset",
						onClick: () => setEmployeeAccountAction({ row, kind: "reset" }),
						children: "Reset Password"
					}, "reset-password"),
					canManage && row.hasAccount === true && row.status === "Pending activation" && /* @__PURE__ */ _jsx(Button, {
						className: "employee-action-button employee-action-button--resend",
						onClick: () => setEmployeeAccountAction({ row, kind: "resend" }),
						children: "Resend Email"
					}, "resend-email"),
					canManage && row.hasAccount === true && (row.status === "Active" || row.status === "Suspended") && /* @__PURE__ */ _jsx(Button, {
						className: "employee-action-button employee-action-button--status",
						onClick: () => {
							setActionReason("");
							setActionError("");
							setPendingAction({
								row,
								kind: "toggle"
							});
						},
						children: row.active ? "Suspend" : "Activate"
					}, "toggle-status"),
					canDelete && /* @__PURE__ */ _jsx(Button, {
						className: "employee-action-button employee-action-button--delete",
						onClick: () => setConfirming(row),
						children: "Delete"
					}, "delete")
				];
				const employeeActionButtons = renderEmployeeActionButtons().filter(Boolean);
				return /* @__PURE__ */ _jsxs("article", {
					className: "record-card",
					role: "listitem",
					children: [/* @__PURE__ */ _jsxs("div", {
						className: "record-top employee-top",
						children: [/* @__PURE__ */ _jsxs("div", {
							className: "employee-names",
							children: [/* @__PURE__ */ _jsx(Detail, {
								label: "FIRST NAME",
								children: /* @__PURE__ */ _jsx("strong", {
									// RESPONSIVE: preserve the full value when compact mobile cards truncate it.
									title: row.firstName == null ? undefined : String(row.firstName),
									children: displayValue(row.firstName, "firstName")
								})
							}), /* @__PURE__ */ _jsx(Detail, {
								label: "LAST NAME",
								children: /* @__PURE__ */ _jsx("strong", {
									// RESPONSIVE: preserve the full value when compact mobile cards truncate it.
									title: row.lastName == null ? undefined : String(row.lastName),
									children: displayValue(row.lastName, "lastName")
								})
							})]
						}), /* @__PURE__ */ _jsx("div", {
							className: "record-actions employee-actions-desktop",
							children: employeeActionButtons
						}), /* RESPONSIVE: pair mobile employee name fields with their existing actions. */ /* @__PURE__ */ _jsxs("div", {
							className: `employee-mobile-actions-layout${employeeActionButtons.length === 3 ? " employee-mobile-actions-layout--three-actions" : ""}`,
							children: [
								_jsxs("div", {
									className: "employee-mobile-action-row",
									children: [
										_jsx(Detail, {
											label: "FIRST NAME",
											children: /* @__PURE__ */ _jsx("strong", {
												// RESPONSIVE: keep full employee name available when the mobile layout wraps.
												title: row.firstName == null ? undefined : String(row.firstName),
												children: displayValue(row.firstName, "firstName")
											})
										}),
										_jsx("div", {
											className: "record-actions employee-mobile-action-buttons",
											children: employeeActionButtons.slice(0, 2)
										})
									]
								}),
								_jsxs("div", {
									className: "employee-mobile-action-row",
									children: [
										_jsx(Detail, {
											label: "LAST NAME",
											children: /* @__PURE__ */ _jsx("strong", {
												// RESPONSIVE: keep full employee name available when the mobile layout wraps.
												title: row.lastName == null ? undefined : String(row.lastName),
												children: displayValue(row.lastName, "lastName")
											})
										}),
										_jsx("div", {
											className: "record-actions employee-mobile-action-buttons",
											children: employeeActionButtons.slice(2, 4)
										})
									]
								})
							]
						})]
					}), /* @__PURE__ */ _jsxs("div", {
						className: "record-details",
						children: [
							/* @__PURE__ */ _jsx(Detail, {
								label: "DIRECTORATE",
								children: /* @__PURE__ */ _jsx("strong", {
									// RESPONSIVE: preserve the full value when compact mobile cards truncate it.
									title: row.department == null ? undefined : String(row.department),
									children: displayValue(row.department, "department")
								})
							}),
							/* @__PURE__ */ _jsx(Detail, {
								label: "EMAIL ADDRESS",
								children: /* @__PURE__ */ _jsx("strong", {
									// RESPONSIVE: preserve the full value when compact mobile cards truncate it.
									title: row.email == null ? undefined : String(row.email),
									children: displayValue(row.email, "email")
								})
							}),
							/* @__PURE__ */ _jsx(Detail, {
								label: "EMPLOYEE CODE",
								children: /* @__PURE__ */ _jsx("strong", {
									// RESPONSIVE: preserve the full value when compact mobile cards truncate it.
									title: row.code == null ? undefined : String(row.code),
									children: displayValue(row.code, "code")
								})
							}),
							/* @__PURE__ */ _jsx(Detail, {
								label: "STATUS",
								children: /* @__PURE__ */ _jsx("span", {
									className: `employee-status ${statusClass}`,
									children: status
								})
							})
						]
					})]
				}, row.id);
			})
		}) : isOfficeCodesPage ? /* @__PURE__ */ _jsxs("table", {
				className: "office-code-table",
				"aria-label": "Office code records",
				tabIndex: 0,
				children: [/* @__PURE__ */ _jsx("thead", {
					className: "office-code-visually-hidden",
					children: /* @__PURE__ */ _jsxs("tr", { children: [
						/* @__PURE__ */ _jsx("th", {
							scope: "col",
							children: "Office name"
						}),
						/* @__PURE__ */ _jsx("th", {
							scope: "col",
							children: "Office code"
						}),
						/* @__PURE__ */ _jsx("th", {
							scope: "col",
							children: "Actions"
						})
					] })
				}), /* @__PURE__ */ _jsx("tbody", { children: visibleRows.map((row) => /* @__PURE__ */ _jsxs("tr", { children: [
					/* @__PURE__ */ _jsxs("td", { children: [/* @__PURE__ */ _jsx("span", {
						className: "office-code-field-label",
						children: "OFFICE NAME"
					}), /* @__PURE__ */ _jsx("strong", { children: displayValue(row.name, "name") })] }),
					/* @__PURE__ */ _jsxs("td", { children: [/* @__PURE__ */ _jsx("span", {
						className: "office-code-field-label",
						children: "OFFICE CODE"
					}), /* @__PURE__ */ _jsx("strong", { children: displayValue(row.code, "code") })] }),
					/* @__PURE__ */ _jsx("td", { children: /* @__PURE__ */ _jsxs("div", {
						className: "office-code-actions",
						children: [canEdit && /* @__PURE__ */ _jsx(Button, {
							tone: "blue",
							className: "admin-action-button",
							onClick: () => {
								navigate(toPublicRoute(`${baseRoute}/edit/${encodeURIComponent(String(row.id))}`));
							},
							children: "Edit"
						}), canDelete && /* @__PURE__ */ _jsx(Button, {
							tone: "danger",
							className: "admin-action-button",
							onClick: () => setConfirming(row),
							children: "Delete"
						})]
					}) })
				] }, row.id)) })]
		}) : /* @__PURE__ */ _jsx("div", {
			className: `record-list admin-record-list ${isDepartmentsPage ? "directorate-record-list" : ""} ${isSecurityGroupsPage ? "security-group-list" : ""}`,
			children: visibleRows.map((row) => /* @__PURE__ */ _jsx("article", {
				className: `record-card admin-record-card ${pageKey === "departments" ? "simple-record" : ""} ${isProcessing ? "processing-record" : ""} ${isSecurityGroupsPage ? "security-group-card" : ""}`,
				children: /* @__PURE__ */ _jsxs("div", {
					className: "record-top",
					children: [
						isProcessing && /* @__PURE__ */ _jsxs("div", {
							className: "processing-card-heading",
							children: [/* @__PURE__ */ _jsxs("div", {
								className: "processing-card-title",
								children: [/* @__PURE__ */ _jsx("span", {
									className: "processing-record-label",
									children: "CUSDEC NUMBER"
								}), /* @__PURE__ */ _jsx("h2", {
									className: "processing-record-number",
									children: displayValue(row.number, "number")
								})]
							}), row.status === "pending" && /* @__PURE__ */ _jsxs("div", {
								className: "record-actions",
								children: [/* @__PURE__ */ _jsx(Button, {
									tone: "blue",
									className: "admin-action-button",
									onClick: () => {
										setActionReason("");
										setActionError("");
										setPendingAction({
											row,
											kind: "process"
										});
									},
									children: "Process"
								}), /* @__PURE__ */ _jsx(Button, {
									tone: "danger",
									className: "admin-action-button",
									onClick: () => {
										setActionReason("");
										setActionError("");
										setPendingAction({
											row,
											kind: "reject-declaration"
										});
									},
									children: "Reject"
								})]
							})]
						}),
						isSecurityGroupsPage ? /* @__PURE__ */ _jsxs("div", {
							className: "security-group-details",
							children: [/* @__PURE__ */ _jsx("span", { children: "Group name" }), /* @__PURE__ */ _jsx("strong", { children: displayValue(row.name, "name") })]
						}) : isDepartmentsPage ? /* @__PURE__ */ _jsxs("div", {
							className: "directorate-card-details",
							children: [/* @__PURE__ */ _jsx("span", {
								className: "directorate-icon",
								"aria-hidden": "true",
								children: /* @__PURE__ */ _jsxs("svg", {
									viewBox: "0 0 24 24",
									fill: "none",
									stroke: "currentColor",
									strokeWidth: "1.6",
									strokeLinecap: "round",
									strokeLinejoin: "round",
									children: [/* @__PURE__ */ _jsx("circle", {
										cx: "12",
										cy: "8",
										r: "3"
									}), /* @__PURE__ */ _jsx("path", { d: "M6.5 19v-1.5a5.5 5.5 0 0 1 11 0V19z" })]
								})
							}), /* @__PURE__ */ _jsxs("div", {
								className: "simple-name",
								children: [
									/* @__PURE__ */ _jsx("span", { children: "Directorate" }),
									/* @__PURE__ */ _jsx("strong", { children: displayValue(row.name, "name") }),
									Number(row.employeeCount ?? 0) > 0 && /* @__PURE__ */ _jsxs("span", {
										className: "directorate-employee-count",
										children: [
											"Assigned to ",
											formatNumber(Number(row.employeeCount)),
											" employee(s)"
										]
									})
								]
							})]
						}) : /* @__PURE__ */ _jsx("dl", {
							className: `admin-record-fields ${isProcessing ? "processing-record-fields" : ""}`,
							children: definition.columns.filter((column) => !isProcessing || column.key !== "number").map((column) => /* @__PURE__ */ _jsx(Detail, {
								label: column.label,
								children: column.key === "successStatus" ? /* @__PURE__ */ _jsx("span", {
									className: `status ${row.lastRunTime !== null && row.successStatus ? "active" : "inactive"}`,
									children: row.lastRunTime === null ? row.successStatus ? "Not run" : "Failed · no run" : row.successStatus ? "Succeeded" : "Failed"
								}) : column.key === "active" ? /* @__PURE__ */ _jsx(Status, {
									active: Boolean(row[column.key]),
									inactive: pageKey === "members" ? String(row.status ?? "Suspended") : pageKey === "employees" && row.hasAccount === false ? "No account" : "Suspended"
								}) : displayValue(row[column.key], column.key)
							}, column.key))
						}),
						!isProcessing && /* @__PURE__ */ _jsxs("div", {
							className: "record-actions",
							children: [
								definition.statusAction && !(pageKey === "members" && row.status === "No account" || pageKey === "employees" && row.hasAccount === false) && /* @__PURE__ */ _jsx(Button, {
									tone: "amber",
									onClick: () => {
										setActionReason("");
										setActionError("");
										setPendingAction({
											row,
											kind: "toggle"
										});
									},
									children: definition.statusActionLabels?.[row.active ? 0 : 1] ?? (row.active ? "Suspend" : "Activate")
								}),
								definition.declarationAction && row.status === "pending" && /* @__PURE__ */ _jsxs(_Fragment, { children: [/* @__PURE__ */ _jsx(Button, {
									tone: "blue",
									onClick: () => {
										setActionReason("");
										setActionError("");
										setPendingAction({
											row,
											kind: "process"
										});
									},
									children: "Process"
								}), /* @__PURE__ */ _jsx(Button, {
									tone: "danger",
									onClick: () => {
										setActionReason("");
										setActionError("");
										setPendingAction({
											row,
											kind: "reject-declaration"
										});
									},
									children: "Reject"
								})] }),
								definition.requestAction && row.status === "Pending" && /* @__PURE__ */ _jsxs(_Fragment, { children: [/* @__PURE__ */ _jsx(Button, {
									tone: "blue",
									onClick: () => {
										setActionReason("");
										setActionError("");
										setPendingAction({
											row,
											kind: "approve-request"
										});
									},
									children: "Approve"
								}), /* @__PURE__ */ _jsx(Button, {
									tone: "danger",
									onClick: () => {
										setActionReason("");
										setActionError("");
										setPendingAction({
											row,
											kind: "reject-request"
										});
									},
									children: "Reject"
								})] }),
								canEdit && definition.fields && /* @__PURE__ */ _jsx(Button, {
									tone: "blue",
									className: isDepartmentsPage || isSecurityGroupsPage ? "admin-action-button" : undefined,
									onClick: () => {
										navigate(toPublicRoute(`${baseRoute}/edit/${encodeURIComponent(String(row.id))}`));
									},
									children: "Edit"
								}),
								canDelete && /* @__PURE__ */ _jsx(Button, {
									tone: "danger",
									className: isDepartmentsPage || isSecurityGroupsPage ? "admin-action-button" : undefined,
									onClick: () => setConfirming(row),
									children: "Delete"
								})
							]
						})
					]
				})
			}, row.id))
		}),
		!loading && !error && !editing && pageKey !== "user-group-mappings" && /* @__PURE__ */ _jsx(Pagination, { ...pagination }),
		editing && isReadySettingPage && (isNew || !loading && !error) && definition.fields && (isNew ? canCreate : canEdit) && /* @__PURE__ */ _jsxs("form", {
			id: "admin-record-form",
			className: "ready-setting-form",
			onSubmit: (event) => void save(event),
			children: [/* @__PURE__ */ _jsxs("section", {
				className: "card ready-setting-card",
				children: [/* @__PURE__ */ _jsxs("div", {
					className: "ready-setting-grid",
					children: [
						/* @__PURE__ */ _jsx(Field, {
							label: "Title",
							required: true,
							children: /* @__PURE__ */ _jsx("input", {
								type: "text",
								placeholder: "e.g. Colombo Port Fast-Track Consignments",
								required: true,
								value: String(draft.title ?? ""),
								onChange: (event) => updateDraft("title", event.target.value)
							})
						}),
						/* @__PURE__ */ _jsx(Field, {
							label: "Office Code",
							required: true,
							children: /* @__PURE__ */ _jsxs("select", {
								required: true,
								value: String(draft.office ?? ""),
								onChange: (event) => updateDraft("office", event.target.value),
								children: [/* @__PURE__ */ _jsx("option", {
									value: "",
									children: "Select Office Code..."
								}), (choices["office-code"] ?? []).map((choice) => /* @__PURE__ */ _jsx("option", {
									value: String(choice.code ?? ""),
									children: String(choice.code ?? choice.name ?? "")
								}, String(choice.id)))]
							})
						}),
						/* @__PURE__ */ _jsx(Field, {
							label: "No of Items",
							required: draft.allItems !== true,
							children: /* @__PURE__ */ _jsx("input", {
								type: "number",
								min: 1,
								disabled: draft.allItems === true,
								required: draft.allItems !== true,
								value: String(draft.items ?? ""),
								onChange: (event) => updateDraft("items", event.target.value)
							})
						}),
						/* @__PURE__ */ _jsxs("div", {
							className: "ready-setting-toggles",
							children: [/* @__PURE__ */ _jsxs("label", { children: [/* @__PURE__ */ _jsx("input", {
								type: "checkbox",
								checked: draft.allItems === true,
								onChange: (event) => updateDraft("allItems", event.target.checked)
							}), /* @__PURE__ */ _jsx("span", { children: "All Items" })] }), /* @__PURE__ */ _jsxs("label", { children: [/* @__PURE__ */ _jsx("input", {
								type: "checkbox",
								checked: draft.allConsignees === true,
								onChange: (event) => updateDraft("allConsignees", event.target.checked)
							}), /* @__PURE__ */ _jsx("span", { children: "All Consignees" })] })]
						}),
						!draft.allConsignees && /* @__PURE__ */ _jsxs(_Fragment, { children: [/* @__PURE__ */ _jsxs("div", {
							className: "ready-setting-guidance",
							role: "note",
							children: [/* @__PURE__ */ _jsx("span", {
								className: "ready-setting-info-icon",
								"aria-hidden": "true",
								children: "i"
							}), /* @__PURE__ */ _jsx("span", { children: "To retrieve consignee TIN numbers, apply the search filter on the Unassigned (left) side of the Dual Listbox. Enter at least 4 characters to search." })]
						}), /* @__PURE__ */ _jsx(ReadyToProcessConsigneePicker, {
							options: choices.consignees ?? [],
							selected: selectedConsignees,
							onChange: setSelectedConsignees,
							onDirty: () => setFormDirty(true)
						})] })
					]
				}), formError && /* @__PURE__ */ _jsx("p", {
					className: "request-error-message",
					role: "alert",
					children: formError
				})]
			}), /* @__PURE__ */ _jsxs("div", {
				className: "ready-setting-form-actions",
				children: [/* @__PURE__ */ _jsx(Button, {
					onClick: closeForm,
					disabled: saving,
					children: "Cancel"
				}), /* @__PURE__ */ _jsx(Button, {
					type: "submit",
					tone: "primary",
					disabled: saving,
					children: saving ? "Saving…" : "Save Setting"
				})]
			})]
		}),
		editing && !isReadySettingPage && definition.fields && (isNew ? canCreate : canEdit) && /* @__PURE__ */ _jsx(Modal, {
			title: modalTitle(pageKey, definition, isNew, route),
			className: isOfficeCodesPage ? "office-code-modal" : isEmployeesPage ? "employee-modal" : isDepartmentsPage ? "directorate-modal" : isSecurityGroupsPage ? "security-group-modal" : "",
			onClose: closeForm,
			footer: /* @__PURE__ */ _jsxs(_Fragment, { children: [/* @__PURE__ */ _jsx(Button, {
				onClick: closeForm,
				disabled: saving,
				children: "Cancel"
			}), /* @__PURE__ */ _jsx(Button, {
				type: "submit",
				form: "admin-record-form",
				tone: "primary",
				disabled: saving,
				children: saving ? "Saving…" : modalSubmitLabel(pageKey, isNew, route)
			})] }),
			children: /* @__PURE__ */ _jsxs("form", {
				id: "admin-record-form",
				onSubmit: (event) => void save(event),
				children: [definition.fields.map((field) => /* @__PURE__ */ _jsx(Field, {
					label: field.label,
					required: field.key !== "consignees" && field.type !== "group" && (field.key !== "code" || isOfficeCodesPage || draft.category === "Office code"),
					children: field.type === "checkbox" ? /* @__PURE__ */ _jsx("input", {
						type: "checkbox",
						checked: Boolean(draft[field.key]),
						onChange: (event) => updateDraft(field.key, event.target.checked)
					}) : field.type === "group" ? /* @__PURE__ */ _jsxs("div", {
						className: "admin-dual-list",
						children: [
							/* @__PURE__ */ _jsxs("label", { children: ["Search security groups", /* @__PURE__ */ _jsx("input", {
								type: "search",
								value: groupQuery,
								onChange: (event) => setGroupQuery(event.target.value)
							})] }),
							/* @__PURE__ */ _jsx("div", {
								className: "admin-dual-columns",
								children: [{
									title: "Available groups",
									options: (choices.group ?? []).filter((item) => !selectedGroupIds.includes(String(item.id)))
								}, {
									title: "Assigned groups",
									options: (choices.group ?? []).filter((item) => selectedGroupIds.includes(String(item.id)))
								}].map((list) => /* @__PURE__ */ _jsxs("section", {
									className: "admin-dual-column",
									children: [/* @__PURE__ */ _jsxs("h3", { children: [
										list.title,
										" (",
										list.options.length,
										")"
									] }), /* @__PURE__ */ _jsx("div", {
										role: "listbox",
										"aria-label": list.title,
										"aria-multiselectable": "true",
										children: list.options.filter((item) => String(item.name ?? item.id).toLowerCase().includes(groupQuery.toLowerCase())).map((item) => {
											const id = String(item.id);
											const chosen = selectedOptionIds.includes(id);
											return /* @__PURE__ */ _jsx("button", {
												type: "button",
												role: "option",
												"aria-selected": chosen,
												className: chosen ? "chosen" : "",
												onClick: () => setSelectedOptionIds((current) => chosen ? current.filter((value) => value !== id) : [...current, id]),
												children: String(item.name ?? id)
											}, id);
										})
									})]
								}, list.title))
							}),
							/* @__PURE__ */ _jsxs("div", {
								className: "admin-dual-actions",
								children: [/* @__PURE__ */ _jsx(Button, {
									disabled: selectedOptionIds.length === 0,
									onClick: () => moveGroups(true, false),
									children: "Assign selected groups"
								}), /* @__PURE__ */ _jsx(Button, {
									disabled: selectedGroupIds.length === 0,
									onClick: () => moveGroups(false, true),
									children: "Unassign visible groups"
								})]
							})
						]
					}) : field.type === "permission" ? /* @__PURE__ */ _jsxs("div", {
						className: "admin-dual-list",
						children: [
							/* @__PURE__ */ _jsxs("label", { children: ["Search permissions", /* @__PURE__ */ _jsx("input", {
								type: "search",
								value: permissionQuery,
								onChange: (event) => setPermissionQuery(event.target.value)
							})] }),
							/* @__PURE__ */ _jsx("div", {
								className: "admin-dual-columns",
								children: [{
									title: "Available permissions",
									options: (choices.permission ?? []).filter((item) => !selectedPermissionIds.includes(String(item.id)))
								}, {
									title: "Assigned permissions",
									options: (choices.permission ?? []).filter((item) => selectedPermissionIds.includes(String(item.id)))
								}].map((list) => /* @__PURE__ */ _jsxs("section", {
									className: "admin-dual-column",
									children: [/* @__PURE__ */ _jsxs("h3", { children: [
										list.title,
										" (",
										list.options.length,
										")"
									] }), /* @__PURE__ */ _jsx("div", {
										role: "listbox",
										"aria-label": list.title,
										"aria-multiselectable": "true",
										children: list.options.filter((item) => String(item.name ?? item.id).toLowerCase().includes(permissionQuery.toLowerCase())).map((item) => {
											const id = String(item.id);
											const chosen = selectedOptionIds.includes(id);
											return /* @__PURE__ */ _jsx("button", {
												type: "button",
												role: "option",
												"aria-selected": chosen,
												className: chosen ? "chosen" : "",
												onClick: () => setSelectedOptionIds((current) => chosen ? current.filter((value) => value !== id) : [...current, id]),
												children: String(item.name ?? id)
											}, id);
										})
									})]
								}, list.title))
							}),
							/* @__PURE__ */ _jsxs("div", {
								className: "admin-dual-actions",
								children: [/* @__PURE__ */ _jsx(Button, {
									disabled: selectedOptionIds.length === 0,
									onClick: () => movePermissions(true, false),
									children: "Assign selected permissions"
								}), /* @__PURE__ */ _jsx(Button, {
									disabled: selectedPermissionIds.length === 0,
									onClick: () => movePermissions(false, true),
									children: "Unassign visible permissions"
								})]
							})
						]
					}) : field.type === "textarea" ? /* @__PURE__ */ _jsx("textarea", {
						rows: 4,
						value: String(draft[field.key] ?? ""),
						onChange: (event) => updateDraft(field.key, event.target.value)
					}) : field.type === "department" || field.type === "office-code" || field.type === "company" || field.type === "member" || field.type === "theme" || field.key === "category" ? /* @__PURE__ */ _jsxs("select", {
						required: field.type !== "theme",
						value: String(draft[field.key] ?? ""),
						onChange: (event) => updateDraft(field.key, event.target.value),
						children: [/* @__PURE__ */ _jsxs("option", {
							value: "",
							children: ["Select ", field.label]
						}), (field.type === "department" ? choices.department ?? [] : field.type === "office-code" ? choices["office-code"] ?? [] : field.type === "company" ? choices.company ?? [] : field.type === "member" ? choices.member ?? [] : field.type === "theme" ? [
							"light",
							"dark",
							"system"
						].map((name) => ({
							id: name,
							name
						})) : ["Office code", "Directorate"].map((name) => ({
							id: name,
							name
						}))).map((choice) => /* @__PURE__ */ _jsx("option", {
							value: field.type === "office-code" ? String(choice.code ?? "") : String(choice.id),
							children: field.type === "office-code" ? String(choice.code ?? choice.name ?? "") : String(choice.name ?? choice.id)
						}, String(choice.id)))]
					}) : /* @__PURE__ */ _jsx("input", {
						type: field.type ?? "text",
						placeholder: isSecurityGroupsPage ? "Enter group name" : isOfficeCodesPage || isEmployeesPage ? field.label : isDepartmentsPage ? "Directorate" : undefined,
						maxLength: isSecurityGroupsPage && field.key === "name" || isOfficeCodesPage && (field.key === "name" || field.key === "code") ? 200 : undefined,
						min: field.key === "items" || field.key === "smtpPort" ? 1 : undefined,
						max: field.key === "smtpPort" ? 65535 : undefined,
						disabled: field.key === "items" && Boolean(draft.allItems),
						required: field.key !== "consignees" && !(field.type === "password" && !isNew) && (field.key !== "code" || isOfficeCodesPage || draft.category === "Office code"),
						value: String(draft[field.key] ?? ""),
						onChange: (event) => updateDraft(field.key, event.target.value)
					})
				}, field.key)), formError && /* @__PURE__ */ _jsx("p", {
					className: "request-error-message",
					role: "alert",
					children: formError
				})]
			})
		}),
		pendingAction && /* @__PURE__ */ _jsxs(Modal, {
			title: pendingAction.kind === "process" ? "Confirm processing" : pendingAction.kind === "reject-declaration" ? "Reject declaration" : pendingAction.kind === "approve-request" ? "Approve subscription request" : pendingAction.kind === "reject-request" ? "Reject subscription request" : "Confirm status change",
			onClose: () => {
				if (actionSubmitting) return;
				setPendingAction(null);
				setActionReason("");
				setActionError("");
			},
			footer: /* @__PURE__ */ _jsxs(_Fragment, { children: [/* @__PURE__ */ _jsx(Button, {
				disabled: actionSubmitting,
				onClick: () => {
					setPendingAction(null);
					setActionReason("");
					setActionError("");
				},
				children: "Cancel"
			}), /* @__PURE__ */ _jsx(Button, {
				tone: pendingAction.kind === "reject-declaration" || pendingAction.kind === "reject-request" ? "danger" : "primary",
				disabled: actionSubmitting || pendingAction.kind === "reject-declaration" && !actionReason.trim(),
				onClick: () => void confirmAction(),
				children: pendingAction.kind === "process" ? "Move to In Progress" : pendingAction.kind === "reject-declaration" ? "Reject declaration" : pendingAction.kind === "approve-request" ? "Approve request" : pendingAction.kind === "reject-request" ? "Reject request" : "Confirm"
			})] }),
			children: [
				/* @__PURE__ */ _jsx("p", { children: pendingAction.kind === "process" ? "Move this pending declaration to In Progress?" : pendingAction.kind === "reject-declaration" ? "Provide the reason for rejecting this declaration. The reason is retained with the record." : pendingAction.kind === "approve-request" ? "Approve this pending subscription request?" : pendingAction.kind === "reject-request" ? "Reject this pending subscription request?" : `${definition.statusActionLabels?.[pendingAction.row.active ? 0 : 1] ?? "Change the record status"}?` }),
				(pendingAction.kind === "reject-declaration" || pendingAction.kind === "reject-request") && /* @__PURE__ */ _jsx(Field, {
					label: pendingAction.kind === "reject-declaration" ? "Rejection reason" : "Comment (optional)",
					required: pendingAction.kind === "reject-declaration",
					children: /* @__PURE__ */ _jsx("textarea", {
						rows: 4,
						maxLength: 1e3,
						value: actionReason,
						onChange: (event) => setActionReason(event.target.value)
					})
				}),
				actionError && /* @__PURE__ */ _jsx("p", {
					className: "request-error-message",
					role: "alert",
					children: actionError
				})
			]
		}),
		confirming && /* @__PURE__ */ _jsx(Modal, {
			title: isSecurityGroupsPage ? "Delete security group?" : `Delete ${definition.title.toLowerCase()}?`,
			onClose: () => setConfirming(null),
			footer: /* @__PURE__ */ _jsxs(_Fragment, { children: [/* @__PURE__ */ _jsx(Button, {
				onClick: () => setConfirming(null),
				children: "Cancel"
			}), /* @__PURE__ */ _jsx(Button, {
				tone: "danger",
				disabled: (pageKey === "departments" || pageKey === "master-data" && confirming.category === "Directorate") && Number(confirming.employeeCount) > 0,
				onClick: () => void remove(confirming),
				children: "Confirm"
			})] }),
			children: /* @__PURE__ */ _jsx("p", { children: (pageKey === "departments" || pageKey === "master-data" && confirming.category === "Directorate") && Number(confirming.employeeCount) > 0 ? `This directorate is assigned to ${formatNumber(Number(confirming.employeeCount))} employee(s). The server will prevent deletion until those employees are reassigned.` : isSecurityGroupsPage ? String(confirming.name).toUpperCase() === "ADMIN" ? "This will soft-delete the ADMIN group and remove its permissions from every assigned employee. It may prevent administrators from accessing the portal. Assignment records will be retained." : "This group will be soft-deleted. Employees assigned to it will no longer receive its permissions, but their assignment records will be retained." : "This action will be applied by the server. You cannot undo the request after confirmation." })
		}),
		employeeAccountAction && /* @__PURE__ */ _jsx(Modal, {
			title: employeeAccountAction.kind === "create" ? "Create user account?" : employeeAccountAction.kind === "reset" ? "Reset password?" : "Resend activation email?",
			onClose: () => {
				if (!employeeAccountActionSubmitting) setEmployeeAccountAction(null);
			},
			footer: /* @__PURE__ */ _jsxs(_Fragment, { children: [/* @__PURE__ */ _jsx(Button, {
				disabled: employeeAccountActionSubmitting,
				onClick: () => setEmployeeAccountAction(null),
				children: "Cancel"
			}), /* @__PURE__ */ _jsx(Button, {
				tone: "primary",
				disabled: employeeAccountActionSubmitting,
				onClick: () => void submitEmployeeAccountAction(),
				children: employeeAccountActionSubmitting ? "Please wait! Process in progress" : employeeAccountAction.kind === "create" ? "Yes, Create" : employeeAccountAction.kind === "reset" ? "Yes, Reset" : "Yes, Resend"
			})] }),
			children: /* @__PURE__ */ _jsxs(_Fragment, { children: [
				/* @__PURE__ */ _jsx("p", { children: getEmployeeAccountActionPrompt(employeeAccountAction) }),
				employeeAccountActionSubmitting && /* @__PURE__ */ _jsx("p", { role: "status", children: "Please wait! Process in progress" })
			] })
		}),
		toast && /* @__PURE__ */ _jsxs("div", {
			className: `toast toast--${toastType}`,
			role: "status",
			children: [toast, /* @__PURE__ */ _jsx("button", {
				type: "button",
				"aria-label": "Dismiss notification",
				onClick: () => setToast(""),
				children: "×"
			})]
		})
	] });
}
export default function AdminPortal() {
	const location = useLocation();
	const route = readRoute(location.pathname);
	const [profile, setProfile] = useState(null);
	const [profileError, setProfileError] = useState("");
	const screen = getScreen(route);
	const page = resolvePage(route);
	const memberSubscriptionRoute = route.match(/^\/admin\/reports\/subscriptions\/(\d+)\/members(?:\/(\d+))?$/);
	const subscriptionId = memberSubscriptionRoute ? Number(memberSubscriptionRoute[1]) : null;
	const memberId = memberSubscriptionRoute?.[2] ? Number(memberSubscriptionRoute[2]) : null;
	const memberProfileRoute = route.match(/^\/admin\/reports\/members\/(\d+)$/);
	const standaloneMemberId = memberProfileRoute ? Number(memberProfileRoute[1]) : null;
	const isMemberDetailsReport = route === "/admin/reports/members";
	const isCompanyDetails = route === "/admin/companies";
	const isSubscriptionReport = route === "/admin/reports" || route === "/admin/reports/subscriptions";
	const isDisclaimedReport = route === "/admin/reports/disclaimed";
	const isDashboard = route === "/admin";
	const isGroupAccess = route === "/admin/group-access";
	useEffect(() => {
		let active = true;
		apiGet("/api/admin/portal/profile").then((profiles) => {
			if (!Array.isArray(profiles) || !profiles[0]) {
				throw new Error("The server returned an invalid profile response.");
			}
			if (active) setProfile(profiles[0]);
		}).catch((cause) => {
			if (active) {
				setProfileError(cause instanceof Error ? cause.message : "The profile request failed.");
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
		const title = route === "/subscriptions/new" ? "Add New Subscription" : isDashboard ? "Dashboard" : isGroupAccess ? "Group Access Control" : isSubscriptionReport ? "Subscription Details" : isDisclaimedReport ? "Disclaimed CusDecs" : isCompanyDetails ? "Company Details" : memberId !== null ? "MY profile" : subscriptionId !== null ? "Subscription Members" : page?.definition.title ?? "Admin";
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
		subscriptionId
	]);
	return /* @__PURE__ */ _jsxs(DesignScreen.Provider, {
		value: screen,
		children: [
			/* @__PURE__ */ _jsx("a", {
				className: "skip-link",
				href: "#main-content",
				onClick: (event) => {
					event.preventDefault();
					document.getElementById("main-content")?.focus();
				},
				children: "Skip to content"
			}),
			/* @__PURE__ */ _jsx(Sidebar, {
				route,
				profile,
				profileError
			}),
			/* @__PURE__ */ _jsxs("main", {
				id: "main-content",
				"data-route": route,
				className: isDashboard ? "workspace dashboard" : "workspace",
				tabIndex: -1,
				children: [isDashboard && /* @__PURE__ */ _jsx(AdminPageHeader, {
					title: "Dashboard",
					showIntro: true,
					greetingName: profile?.firstName?.trim() || profile?.name?.trim().split(/\s+/)[0] || "Admin",
					showPageHeading: false,
					children: profileError && /* @__PURE__ */ _jsxs("p", {
						className: "profile-error",
						role: "status",
						children: ["Profile details could not be loaded: ", profileError]
					})
				}), isDashboard ? /* @__PURE__ */ _jsx(Dashboard, {}) : isSubscriptionReport ? /* @__PURE__ */ _jsx(SubscriptionDetailsPage, {}, route) : isDisclaimedReport ? /* @__PURE__ */ _jsx(DisclaimedCusDecsPage, {}, route) : isMemberDetailsReport ? /* @__PURE__ */ _jsx(MemberDetailsPage, {}, route) : isCompanyDetails ? /* @__PURE__ */ _jsx(CompanyDetailsPage, {
					canActivateCompany: Boolean(profile?.permissions?.includes("Activate Company")),
					canSuspendCompany: Boolean(profile?.permissions?.includes("Suspend Company")),
					canResetPassword: Boolean(profile?.permissions?.includes("Reset Password"))
				}, route) : subscriptionId !== null && memberId !== null ? /* @__PURE__ */ _jsx(SubscriptionMemberProfilePage, {
					memberId,
					subscriptionId
				}, route) : standaloneMemberId !== null ? /* @__PURE__ */ _jsx(SubscriptionMemberProfilePage, { memberId: standaloneMemberId }, route) : subscriptionId !== null ? /* @__PURE__ */ _jsx(SubscriptionMembersPage, { subscriptionId }, route) : page?.key === "subscriptions" ? /* @__PURE__ */ _jsx(SubscriptionPage, {
					route,
					canManage: Boolean(profile?.permissions?.includes("CDNS.AdminPortal.Manage"))
				}, route) : isGroupAccess ? /* @__PURE__ */ _jsx(GroupAccessControlPage, { canManage: Boolean(profile?.permissions?.includes("CDNS.AdminPortal.Manage") || profile?.permissions?.includes("Security Group Access")) }, route) : page?.key === "user-group-mappings" ? /* @__PURE__ */ _jsx(UserGroupMappingPage, { canManage: Boolean(profile?.permissions?.includes("CDNS.AdminPortal.Manage")) }, route) : page?.key === "member-login-details" ? /* @__PURE__ */ _jsx(MemberLoginDetailsPage, {}, route) : page?.key === "profile" ? /* @__PURE__ */ _jsx(AdminProfilePage, {
					profile,
					profileError,
					canEditProfile: Boolean(profile?.permissions?.includes("CDNS.AdminPortal.Manage")),
					onProfileChange: (updatedProfile) => setProfile(updatedProfile),
					onProfileImageChange: () => {
						setProfile((current) => current ? {
							...current,
							profileImageUrl: "/api/admin/portal/profile/image",
							profileImageVersion: (current.profileImageVersion ?? 0) + 1
						} : current);
					},
				}) : page ? /* @__PURE__ */ _jsx(ResourcePage, {
					route,
					pageKey: page.key,
					definition: page.definition,
					canManage: Boolean(profile?.permissions?.includes("CDNS.AdminPortal.Manage"))
				}) : /* @__PURE__ */ _jsxs("section", {
					className: "card admin-state",
					children: [/* @__PURE__ */ _jsx("h1", { children: "Page not found" }), /* @__PURE__ */ _jsx("p", { children: "Select a page from the navigation." })]
				})]
			})
		]
	});
}
