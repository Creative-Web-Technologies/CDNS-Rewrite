import { useEffect, useMemo, useRef, useState } from "react";
import { ChevronDown, ChevronRight, RotateCcw, Save, ShieldCheck } from "lucide-react";
import { Button, Field } from "../../components";
import { apiGet, apiMutation } from "../../lib/api.js";
import { getAdminPageIcon } from "./adminNavigationIcons";
import { AdminPageHeader } from "./AdminProfilePage";
import { jsx as _jsx, jsxs as _jsxs, Fragment as _Fragment } from "react/jsx-runtime";
function isGroupAccessResponse(value) {
	if (!value || typeof value !== "object") return false;
	const response = value;
	return Array.isArray(response.groups) && Array.isArray(response.modules);
}
function sameIds(left, right) {
	return left.length === right.length && left.every((id) => right.includes(id)) && right.every((id) => left.includes(id));
}
function moduleIds(module) {
	return module.menus.flatMap((menu) => menu.items.flatMap((item) => item.functions.flatMap((permission) => permission.functionIds)));
}
function menuIds(menu) {
	return menu.items.flatMap((item) => item.functions.flatMap((permission) => permission.functionIds));
}
function itemIds(item) {
	return item.functions.flatMap((permission) => permission.functionIds);
}
function SelectionCheckbox({ label, checked, indeterminate, disabled, onChange }) {
	const inputRef = useRef(null);
	useEffect(() => {
		if (inputRef.current) inputRef.current.indeterminate = indeterminate;
	}, [indeterminate]);
	return /* @__PURE__ */ _jsxs("label", {
		className: "gac-tree__checkbox",
		children: [/* @__PURE__ */ _jsx("input", {
			ref: inputRef,
			type: "checkbox",
			checked,
			disabled,
			"aria-label": label,
			"aria-checked": indeterminate ? "mixed" : checked,
			onChange
		}), /* @__PURE__ */ _jsx("span", {
			className: "gac-tree__checkbox-mark",
			"aria-hidden": "true"
		})]
	});
}
export default function GroupAccessControlPage({ canManage }) {
	const [data, setData] = useState(null);
	const [selectedGroupId, setSelectedGroupId] = useState("");
	const [selectedIds, setSelectedIds] = useState([]);
	const [expanded, setExpanded] = useState({});
	const [pendingGroupId, setPendingGroupId] = useState("");
	const [loading, setLoading] = useState(true);
	const [saving, setSaving] = useState(false);
	const [error, setError] = useState("");
	const [status, setStatus] = useState("");
	const discardDialogRef = useRef(null);
	useEffect(() => {
		let active = true;
		apiGet("/api/admin/portal/group-access").then((response) => {
			if (!isGroupAccessResponse(response)) {
				throw new Error("The server returned an invalid group access response.");
			}
			if (!active) return;
			const firstGroup = response.groups[0];
			const initiallyExpanded = {};
			response.modules.forEach((module) => {
				initiallyExpanded[`module:${module.id}`] = true;
				module.menus.forEach((menu) => {
					initiallyExpanded[`menu:${menu.id}`] = true;
				});
			});
			setData(response);
			setSelectedGroupId(firstGroup ? String(firstGroup.id) : "");
			setSelectedIds(firstGroup?.permissionIds ?? []);
			setExpanded(initiallyExpanded);
		}).catch((cause) => {
			if (active) {
				setError(cause instanceof Error ? cause.message : "Could not load group access.");
			}
		}).finally(() => {
			if (active) setLoading(false);
		});
		return () => {
			active = false;
		};
	}, []);
	useEffect(() => {
		if (!pendingGroupId) return;
		discardDialogRef.current?.focus();
		const handleKeyDown = (event) => {
			if (event.key === "Escape") setPendingGroupId("");
		};
		window.addEventListener("keydown", handleKeyDown);
		return () => window.removeEventListener("keydown", handleKeyDown);
	}, [pendingGroupId]);
	const currentGroup = data?.groups.find((group) => String(group.id) === selectedGroupId);
	const savedIds = currentGroup?.permissionIds ?? [];
	const dirty = !sameIds(selectedIds, savedIds);
	const allIds = useMemo(() => [...new Set(data?.modules.flatMap(moduleIds) ?? [])], [data]);
	const selectedCount = selectedIds.filter((id) => allIds.includes(id)).length;
	const treeExpanded = Boolean(data?.modules.length) && data.modules.every((module) => expanded[`module:${module.id}`] && module.menus.every((menu) => expanded[`menu:${menu.id}`]));
	const pendingGroup = data?.groups.find((group) => String(group.id) === pendingGroupId);
	useEffect(() => {
		if (!dirty) return;
		const warnBeforeUnload = (event) => {
			event.preventDefault();
			event.returnValue = "";
		};
		window.addEventListener("beforeunload", warnBeforeUnload);
		return () => window.removeEventListener("beforeunload", warnBeforeUnload);
	}, [dirty]);
	function updateSelection(ids) {
		setSelectedIds((current) => {
			const next = new Set(current);
			const shouldSelect = !ids.every((id) => next.has(id));
			ids.forEach((id) => {
				if (shouldSelect) next.add(id);
				else next.delete(id);
			});
			return [...next];
		});
		setStatus("");
	}
	function changeGroup(nextGroupId) {
		if (nextGroupId === selectedGroupId) return;
		if (dirty) {
			setPendingGroupId(nextGroupId);
			return;
		}
		activateGroup(nextGroupId);
	}
	function activateGroup(nextGroupId) {
		const nextGroup = data?.groups.find((group) => String(group.id) === nextGroupId);
		setSelectedGroupId(nextGroupId);
		setSelectedIds(nextGroup?.permissionIds ?? []);
		setError("");
		setStatus("");
	}
	async function savePermissions() {
		if (!currentGroup || !canManage || !dirty || saving) return;
		setSaving(true);
		setError("");
		setStatus("");
		try {
			await apiMutation(`/api/admin/portal/group-access/${currentGroup.id}`, "PUT", { functionIds: selectedIds });
			setData((current) => current ? {
				...current,
				groups: current.groups.map((group) => group.id === currentGroup.id ? {
					...group,
					permissionIds: [...selectedIds]
				} : group)
			} : current);
			setStatus(`Permissions for ${currentGroup.name} have been saved.`);
		} catch (cause) {
			setError(cause instanceof Error ? cause.message : "Could not save group access.");
		} finally {
			setSaving(false);
		}
	}
	return /* @__PURE__ */ _jsxs("section", {
		className: "group-access-page",
		children: [
			/* @__PURE__ */ _jsx(AdminPageHeader, {
				title: "Group Access Control",
				count: data?.groups.length ?? 0
			}),
			/* @__PURE__ */ _jsxs("div", {
				className: "group-access-card",
				children: [
					/* @__PURE__ */ _jsxs("div", {
						className: "group-access-card__heading",
						children: [/* @__PURE__ */ _jsxs("div", {
							className: "group-access-card__title",
							children: [/* @__PURE__ */ _jsx("span", {
								className: "group-access-card__icon",
								"aria-hidden": "true",
								children: /* @__PURE__ */ _jsx(ShieldCheck, { size: 19 })
							}), /* @__PURE__ */ _jsxs("div", { children: [/* @__PURE__ */ _jsx("h2", { children: "Access permissions" }), /* @__PURE__ */ _jsx("p", { children: "Select the pages and actions available to each security group." })] })]
						}), /* @__PURE__ */ _jsx("div", {
							className: "group-access-card__selector",
							children: /* @__PURE__ */ _jsx(Field, {
								label: "Security group",
								children: /* @__PURE__ */ _jsx("select", {
									value: selectedGroupId,
									disabled: loading || saving || !data?.groups.length || Boolean(pendingGroupId),
									onChange: (event) => changeGroup(event.target.value),
									children: data?.groups.map((group) => /* @__PURE__ */ _jsx("option", {
										value: group.id,
										children: group.name
									}, group.id))
								})
							})
						})]
					}),
					error && /* @__PURE__ */ _jsx("p", {
						className: "group-access-message is-error",
						role: "alert",
						children: error
					}),
					status && /* @__PURE__ */ _jsx("p", {
						className: "group-access-message is-success",
						role: "status",
						children: status
					}),
					/* @__PURE__ */ _jsxs("div", {
						className: "group-access-toolbar",
						children: [/* @__PURE__ */ _jsx("p", {
							children: currentGroup ? /* @__PURE__ */ _jsxs("span", {
								className: "group-access-toolbar__summary-row",
								children: [
									/* @__PURE__ */ _jsxs("span", {
										className: "group-access-toolbar__summary-text",
										children: [
											/* @__PURE__ */ _jsx("strong", { children: currentGroup.name }),
											/* @__PURE__ */ _jsx("span", {
												"aria-hidden": "true",
												children: " · "
											}),
											selectedCount,
											" of ",
											allIds.length,
											" actions selected"
										]
									}),
									dirty && /* @__PURE__ */ _jsx("span", {
										className: "group-access-unsaved",
										role: "img",
										"aria-label": "Unsaved changes",
										title: "Unsaved changes",
										children: [
											/* @__PURE__ */ _jsx("span", {
												className: "group-access-unsaved__label",
												children: "Unsaved changes"
											}),
											/* @__PURE__ */ _jsx("span", {
												className: "group-access-unsaved__dot",
												"aria-hidden": "true"
											})
										]
									})
								]
							}) : "No security groups are available."
						}), /* @__PURE__ */ _jsxs("div", {
							className: "group-access-toolbar__actions",
							children: [
								/* @__PURE__ */ _jsxs("div", {
									className: "group-access-toolbar__selection-actions",
									children: [/* @__PURE__ */ _jsx(Button, {
									className: "group-access-action",
									disabled: !canManage || loading || saving || allIds.length === 0,
									onClick: () => {
										setSelectedIds([...allIds]);
										setStatus("");
									},
									children: "Select all"
								}),
								/* @__PURE__ */ _jsx(Button, {
									className: "group-access-action",
									disabled: !canManage || loading || saving || selectedIds.length === 0,
									onClick: () => {
										setSelectedIds([]);
										setStatus("");
									},
									children: "Clear all"
								}),
								/* @__PURE__ */ _jsx(Button, {
									className: "group-access-action",
									disabled: loading || saving || !data?.modules.length,
									onClick: () => setExpanded((current) => {
										const allExpanded = data?.modules.every((module) => current[`module:${module.id}`] && module.menus.every((menu) => current[`menu:${menu.id}`]));
										const next = {};
										data?.modules.forEach((module) => {
											next[`module:${module.id}`] = !allExpanded;
											module.menus.forEach((menu) => {
												next[`menu:${menu.id}`] = !allExpanded;
											});
										});
										return next;
									}),
									children: /* @__PURE__ */ _jsxs(_Fragment, { children: [
										/* @__PURE__ */ _jsx("span", {
											className: "group-access-action__full-label",
											children: "Expand / collapse"
										}),
										/* @__PURE__ */ _jsx("span", {
											className: "group-access-action__short-label",
											children: treeExpanded ? "Collapse" : "Expand"
										})
									] })
								})]
								}),
								canManage && /* @__PURE__ */ _jsxs("div", {
									className: "group-access-toolbar__commit-actions",
									children: [/* @__PURE__ */ _jsxs(Button, {
									className: "group-access-action",
									disabled: !dirty || saving,
									onClick: () => {
										setSelectedIds([...savedIds]);
										setStatus("");
									},
									children: [/* @__PURE__ */ _jsx(RotateCcw, {
										size: 14,
										"aria-hidden": "true"
									}), "Reset"]
								}), /* @__PURE__ */ _jsxs(Button, {
									tone: "primary",
									className: "group-access-save",
									disabled: !dirty || saving || loading,
									onClick: savePermissions,
									children: [/* @__PURE__ */ _jsx(Save, {
										size: 15,
										"aria-hidden": "true"
									}), saving ? "Saving…" : /* @__PURE__ */ _jsxs(_Fragment, { children: ["Save", /* @__PURE__ */ _jsx("span", {
										className: "group-access-save__suffix",
										children: " changes"
									})] })]
								})]
								})
							]
						})]
					}),
					loading ? /* @__PURE__ */ _jsx("div", {
						className: "group-access-state",
						"aria-live": "polite",
						children: "Loading permission groups…"
					}) : error ? /* @__PURE__ */ _jsx("div", {
						className: "group-access-state",
						role: "status",
						children: "Permission groups could not be displayed."
					}) : !data?.groups.length ? /* @__PURE__ */ _jsx("div", {
						className: "group-access-state",
						role: "status",
						children: "No active security groups are available."
					}) : !data.modules.length ? /* @__PURE__ */ _jsx("div", {
						className: "group-access-state",
						role: "status",
						children: "No active modules or permissions were found."
					}) : /* @__PURE__ */ _jsx("div", {
						className: "group-access-tree",
						"aria-label": "Permission hierarchy",
						children: data.modules.map((module) => {
							const ids = moduleIds(module);
							const chosen = ids.filter((id) => selectedIds.includes(id)).length;
							const isOpen = expanded[`module:${module.id}`] ?? true;
							return /* @__PURE__ */ _jsxs("section", {
								className: "gac-tree__module",
								children: [/* @__PURE__ */ _jsxs("div", {
									className: "gac-tree__row gac-tree__row--module",
									children: [
										/* @__PURE__ */ _jsx("button", {
											type: "button",
											className: "gac-tree__expand",
											"aria-label": `${isOpen ? "Collapse" : "Expand"} ${module.name}`,
											"aria-expanded": isOpen,
											onClick: () => setExpanded((current) => ({
												...current,
												[`module:${module.id}`]: !isOpen
											})),
											children: isOpen ? /* @__PURE__ */ _jsx(ChevronDown, { size: 16 }) : /* @__PURE__ */ _jsx(ChevronRight, { size: 16 })
										}),
										/* @__PURE__ */ _jsx(SelectionCheckbox, {
											label: `Select all permissions in ${module.name}`,
											checked: ids.length > 0 && chosen === ids.length,
											indeterminate: chosen > 0 && chosen < ids.length,
											disabled: !canManage || ids.length === 0 || saving,
											onChange: () => updateSelection(ids)
										}),
										/* @__PURE__ */ _jsx("span", {
											className: "gac-tree__kind gac-tree__kind--module",
											"aria-hidden": "true",
											children: /* @__PURE__ */ _jsx("i", { className: "fa-solid fa-users-gear gac-tree__fa-icon" })
										}),
										/* @__PURE__ */ _jsx("span", {
											className: "gac-tree__name",
											children: module.name
										}),
										/* @__PURE__ */ _jsxs("span", {
											className: "gac-tree__count",
											children: [
												chosen,
												"/",
												ids.length
											]
										})
									]
								}), isOpen && /* @__PURE__ */ _jsx("div", {
									className: "gac-tree__children",
									children: module.menus.map((menu) => {
										const menuPermissionIds = menuIds(menu);
										const menuChosen = menuPermissionIds.filter((id) => selectedIds.includes(id)).length;
										const menuIsOpen = expanded[`menu:${menu.id}`] ?? true;
										return /* @__PURE__ */ _jsxs("section", {
											className: "gac-tree__menu",
											children: [/* @__PURE__ */ _jsxs("div", {
												className: "gac-tree__row gac-tree__row--menu",
												children: [
													/* @__PURE__ */ _jsx("button", {
														type: "button",
														className: "gac-tree__expand",
														"aria-label": `${menuIsOpen ? "Collapse" : "Expand"} ${menu.name}`,
														"aria-expanded": menuIsOpen,
														onClick: () => setExpanded((current) => ({
															...current,
															[`menu:${menu.id}`]: !menuIsOpen
														})),
														children: menuIsOpen ? /* @__PURE__ */ _jsx(ChevronDown, { size: 15 }) : /* @__PURE__ */ _jsx(ChevronRight, { size: 15 })
													}),
													/* @__PURE__ */ _jsx(SelectionCheckbox, {
														label: `Select all permissions in ${menu.name}`,
														checked: menuPermissionIds.length > 0 && menuChosen === menuPermissionIds.length,
														indeterminate: menuChosen > 0 && menuChosen < menuPermissionIds.length,
														disabled: !canManage || menuPermissionIds.length === 0 || saving,
														onChange: () => updateSelection(menuPermissionIds)
													}),
													/* @__PURE__ */ _jsx("span", {
														className: "gac-tree__kind gac-tree__kind--menu",
														"aria-hidden": "true",
														children: /* @__PURE__ */ _jsx("i", { className: "fa-solid fa-bars gac-tree__fa-icon" })
													}),
													/* @__PURE__ */ _jsx("span", {
														className: "gac-tree__name",
														children: menu.name
													}),
													/* @__PURE__ */ _jsxs("span", {
														className: "gac-tree__count",
														children: [
															menuChosen,
															"/",
															menuPermissionIds.length
														]
													})
												]
											}), menuIsOpen && /* @__PURE__ */ _jsx("div", {
												className: "gac-tree__children",
												children: menu.items.map((item) => {
													const pagePermissionIds = itemIds(item);
													const PageIcon = getAdminPageIcon(item.name);
													const pageChosen = pagePermissionIds.filter((id) => selectedIds.includes(id)).length;
													return /* @__PURE__ */ _jsxs("div", {
														className: "gac-tree__page",
														children: [/* @__PURE__ */ _jsxs("div", {
															className: "gac-tree__row gac-tree__row--page",
															children: [
																/* @__PURE__ */ _jsx("span", { className: "gac-tree__spacer" }),
																/* @__PURE__ */ _jsx(SelectionCheckbox, {
																	label: `Select all permissions in ${item.name}`,
																	checked: pagePermissionIds.length > 0 && pageChosen === pagePermissionIds.length,
																	indeterminate: pageChosen > 0 && pageChosen < pagePermissionIds.length,
																	disabled: !canManage || pagePermissionIds.length === 0 || saving,
																	onChange: () => updateSelection(pagePermissionIds)
																}),
																/* @__PURE__ */ _jsx("span", {
																	className: "gac-tree__kind gac-tree__kind--page",
																	"aria-hidden": "true",
																	children: /* @__PURE__ */ _jsx(PageIcon, { size: 18 })
																}),
																/* @__PURE__ */ _jsx("span", {
																	className: "gac-tree__name",
																	children: item.name
																}),
																/* @__PURE__ */ _jsxs("span", {
																	className: "gac-tree__count",
																	children: [
																		pageChosen,
																		"/",
																		pagePermissionIds.length
																	]
																})
															]
														}), item.functions.map((permission) => {
															const permissionChosen = permission.functionIds.filter((id) => selectedIds.includes(id)).length;
															const permissionChecked = permissionChosen === permission.functionIds.length;
															return /* @__PURE__ */ _jsxs("div", {
																className: "gac-tree__row gac-tree__row--function",
																children: [
																	/* @__PURE__ */ _jsx("span", { className: "gac-tree__spacer" }),
																	/* @__PURE__ */ _jsx("span", { className: "gac-tree__spacer gac-tree__spacer--branch" }),
																	/* @__PURE__ */ _jsx(SelectionCheckbox, {
																		label: `Allow ${permission.name} on ${item.name}`,
																		checked: permissionChecked,
																		indeterminate: permissionChosen > 0 && !permissionChecked,
																		disabled: !canManage || saving,
																		onChange: () => updateSelection(permission.functionIds)
																	}),
																	/* @__PURE__ */ _jsx("span", {
																		className: "gac-tree__kind gac-tree__kind--action",
																		"aria-hidden": "true",
																		children: /* @__PURE__ */ _jsx(PageIcon, { size: 18 })
																	}),
																	/* @__PURE__ */ _jsx("span", {
																		className: "gac-tree__name",
																		children: permission.name
																	})
																]
															}, `${item.id}:${permission.name}`);
														})]
													}, item.id);
												})
											})]
										}, menu.id);
									})
								})]
							}, module.id);
						})
					}),
					!canManage && !loading && /* @__PURE__ */ _jsx("p", {
						className: "group-access-readonly",
						role: "note",
						children: "You have view-only access to this permission tree."
					})
				]
			}),
			pendingGroup && /* @__PURE__ */ _jsx("div", {
				className: "gac-dialog-backdrop",
				children: /* @__PURE__ */ _jsxs("section", {
					ref: discardDialogRef,
					className: "gac-dialog",
					role: "dialog",
					"aria-modal": "true",
					"aria-labelledby": "gac-dialog-title",
					"aria-describedby": "gac-dialog-description",
					tabIndex: -1,
					children: [
						/* @__PURE__ */ _jsx("span", {
							className: "gac-dialog__icon",
							"aria-hidden": "true",
							children: /* @__PURE__ */ _jsx(ShieldCheck, { size: 20 })
						}),
						/* @__PURE__ */ _jsx("h2", {
							id: "gac-dialog-title",
							children: "Discard unsaved changes?"
						}),
						/* @__PURE__ */ _jsxs("p", {
							id: "gac-dialog-description",
							children: [
								"Changes to ",
								currentGroup?.name ?? "this group",
								" have not been saved. Switching to ",
								pendingGroup.name,
								" will discard them."
							]
						}),
						/* @__PURE__ */ _jsxs("div", {
							className: "gac-dialog__actions",
							children: [/* @__PURE__ */ _jsx("button", {
								type: "button",
								className: "gac-dialog__button",
								onClick: () => setPendingGroupId(""),
								children: "Keep editing"
							}), /* @__PURE__ */ _jsx("button", {
								type: "button",
								className: "gac-dialog__button is-primary",
								onClick: () => {
									activateGroup(pendingGroupId);
									setPendingGroupId("");
								},
								children: "Discard and switch"
							})]
						})
					]
				})
			})
		]
	});
}
