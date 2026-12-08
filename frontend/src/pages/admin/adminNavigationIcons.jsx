import { Building2, ChartNoAxesCombined, ClipboardClock, ClipboardList, ContactRound, FileCode, KeyRound, Landmark, LayoutDashboard, LockKeyhole, Network, Newspaper, ShieldCheck, SlidersHorizontal, Tags } from "lucide-react";
const pageIcons = {
	home: LayoutDashboard,
	"home dashboard": LayoutDashboard,
	"ready to process": ClipboardClock,
	"ready to process setting": SlidersHorizontal,
	directorate: Landmark,
	employee: ContactRound,
	"office code": FileCode,
	subscription: Tags,
	"security group": ShieldCheck,
	"user group mapping": Network,
	"group access": LockKeyhole,
	"group access control": LockKeyhole,
	"member login details": KeyRound,
	"subscription details": Newspaper,
	"disclaimed cusdecs": ChartNoAxesCombined,
	"member details": ClipboardList,
	"company details": Building2
};
export function getAdminPageIcon(pageName) {
	return pageIcons[pageName.trim().toLocaleLowerCase()] ?? Building2;
}
