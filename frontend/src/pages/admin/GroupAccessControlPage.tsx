import { useEffect, useMemo, useRef, useState } from "react";
import {
  ChevronDown,
  ChevronRight,
  RotateCcw,
  Save,
  ShieldCheck,
} from "lucide-react";
import { Button, Field, PageTitle } from "../../components";
import { apiGet, apiMutation } from "../../lib/api.js";

type PermissionFunction = {
  functionIds: number[];
  name: string;
  order: number;
};
type AccessPage = {
  id: number;
  name: string;
  order: number;
  functions: PermissionFunction[];
};
type AccessMenu = {
  id: number;
  name: string;
  order: number;
  items: AccessPage[];
};
type AccessModule = {
  id: number;
  name: string;
  order: number;
  menus: AccessMenu[];
};
type AccessGroup = {
  id: number;
  name: string;
  permissionIds: number[];
};
type GroupAccessResponse = {
  groups: AccessGroup[];
  modules: AccessModule[];
};

const sidebarIconByPage: Record<string, string> = {
  home: "/assets/a6ed2441-b2cd-433d-a6cc-f57a7cea9c20.svg",
  "ready to process": "/assets/cf9a0ea1-92c5-4ec8-a31a-40d1a3b6da63.svg",
  "ready to process setting": "/assets/72c024a6-ae3e-4bdc-8686-eee2a4eb1906.svg",
  directorate: "/assets/7cb3928f-a938-404b-b529-4b9a2dbcded7.svg",
  employee: "/assets/37d106c9-436d-4445-a243-68bea6868c48.svg",
  "office code": "/assets/395468bd-8b2d-4668-8d13-3c766dff2e46.svg",
  subscription: "/assets/2ba02f2e-0424-4057-b52e-1535082a4e2e.svg",
  "security group": "/assets/4d4b1888-fec9-4e8f-bf43-692ee374a1a9.svg",
  "user group mapping": "/assets/ab9ea131-c8b8-41b2-8fc3-d2d0d91234e7.svg",
  "group access": "/assets/6581676d-d014-46e5-a473-15b5de7ced7c.svg",
  "member login details": "/assets/bac203d0-ece7-4c71-9804-0fe13bcd1806.svg",
  "subscription details": "/assets/816499ab-12e8-4813-b3bf-da342dce890f.svg",
  "disclaimed cusdecs": "/assets/816499ab-12e8-4813-b3bf-da342dce890f.svg",
  "company details": "/assets/ab9ea131-c8b8-41b2-8fc3-d2d0d91234e7.svg",
  "member details": "/assets/ab9ea131-c8b8-41b2-8fc3-d2d0d91234e7.svg",
};

function getSidebarIcon(pageName: string): string {
  return (
    sidebarIconByPage[pageName.trim().toLocaleLowerCase()] ??
    "/assets/816499ab-12e8-4813-b3bf-da342dce890f.svg"
  );
}

function isGroupAccessResponse(value: unknown): value is GroupAccessResponse {
  if (!value || typeof value !== "object") return false;
  const response = value as Partial<GroupAccessResponse>;
  return Array.isArray(response.groups) && Array.isArray(response.modules);
}

function sameIds(left: number[], right: number[]): boolean {
  return (
    left.length === right.length &&
    left.every((id) => right.includes(id)) &&
    right.every((id) => left.includes(id))
  );
}

function moduleIds(module: AccessModule): number[] {
  return module.menus.flatMap((menu) =>
    menu.items.flatMap((item) =>
      item.functions.flatMap((permission) => permission.functionIds),
    ),
  );
}

function menuIds(menu: AccessMenu): number[] {
  return menu.items.flatMap((item) =>
    item.functions.flatMap((permission) => permission.functionIds),
  );
}

function itemIds(item: AccessPage): number[] {
  return item.functions.flatMap((permission) => permission.functionIds);
}

function SelectionCheckbox({
  label,
  checked,
  indeterminate,
  disabled,
  onChange,
}: {
  label: string;
  checked: boolean;
  indeterminate: boolean;
  disabled: boolean;
  onChange: () => void;
}) {
  const inputRef = useRef<HTMLInputElement>(null);

  useEffect(() => {
    if (inputRef.current) inputRef.current.indeterminate = indeterminate;
  }, [indeterminate]);

  return (
    <label className="gac-tree__checkbox">
      <input
        ref={inputRef}
        type="checkbox"
        checked={checked}
        disabled={disabled}
        aria-label={label}
        aria-checked={indeterminate ? "mixed" : checked}
        onChange={onChange}
      />
      <span className="gac-tree__checkbox-mark" aria-hidden="true" />
    </label>
  );
}

export default function GroupAccessControlPage({
  canManage,
}: {
  canManage: boolean;
}) {
  const [data, setData] = useState<GroupAccessResponse | null>(null);
  const [selectedGroupId, setSelectedGroupId] = useState("");
  const [selectedIds, setSelectedIds] = useState<number[]>([]);
  const [expanded, setExpanded] = useState<Record<string, boolean>>({});
  const [pendingGroupId, setPendingGroupId] = useState("");
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");
  const [status, setStatus] = useState("");
  const discardDialogRef = useRef<HTMLElement>(null);

  useEffect(() => {
    let active = true;
    apiGet<GroupAccessResponse>("/api/admin/portal/group-access")
      .then((response) => {
        if (!isGroupAccessResponse(response)) {
          throw new Error("The server returned an invalid group access response.");
        }
        if (!active) return;
        const firstGroup = response.groups[0];
        const initiallyExpanded: Record<string, boolean> = {};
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
      })
      .catch((cause: unknown) => {
        if (active) {
          setError(cause instanceof Error ? cause.message : "Could not load group access.");
        }
      })
      .finally(() => {
        if (active) setLoading(false);
      });

    return () => {
      active = false;
    };
  }, []);

  useEffect(() => {
    if (!pendingGroupId) return;
    discardDialogRef.current?.focus();
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === "Escape") setPendingGroupId("");
    };
    window.addEventListener("keydown", handleKeyDown);
    return () => window.removeEventListener("keydown", handleKeyDown);
  }, [pendingGroupId]);

  const currentGroup = data?.groups.find(
    (group) => String(group.id) === selectedGroupId,
  );
  const savedIds = currentGroup?.permissionIds ?? [];
  const dirty = !sameIds(selectedIds, savedIds);
  const allIds = useMemo(
    () => [...new Set(data?.modules.flatMap(moduleIds) ?? [])],
    [data],
  );
  const selectedCount = selectedIds.filter((id) => allIds.includes(id)).length;
  const pendingGroup = data?.groups.find(
    (group) => String(group.id) === pendingGroupId,
  );

  useEffect(() => {
    if (!dirty) return;
    const warnBeforeUnload = (event: BeforeUnloadEvent) => {
      event.preventDefault();
      event.returnValue = "";
    };
    window.addEventListener("beforeunload", warnBeforeUnload);
    return () => window.removeEventListener("beforeunload", warnBeforeUnload);
  }, [dirty]);

  function updateSelection(ids: number[]) {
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

  function changeGroup(nextGroupId: string) {
    if (nextGroupId === selectedGroupId) return;
    if (dirty) {
      setPendingGroupId(nextGroupId);
      return;
    }
    activateGroup(nextGroupId);
  }

  function activateGroup(nextGroupId: string) {
    const nextGroup = data?.groups.find(
      (group) => String(group.id) === nextGroupId,
    );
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
      await apiMutation(
        `/api/admin/portal/group-access/${currentGroup.id}`,
        "PUT",
        { functionIds: selectedIds },
      );
      setData((current) =>
        current
          ? {
              ...current,
              groups: current.groups.map((group) =>
                group.id === currentGroup.id
                  ? { ...group, permissionIds: [...selectedIds] }
                  : group,
              ),
            }
          : current,
      );
      setStatus(`Permissions for ${currentGroup.name} have been saved.`);
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Could not save group access.");
    } finally {
      setSaving(false);
    }
  }

  return (
    <section className="group-access-page">
      <PageTitle title="Group Access Control" />
      <div className="group-access-card">
        <div className="group-access-card__heading">
          <div className="group-access-card__title">
            <span className="group-access-card__icon" aria-hidden="true">
              <ShieldCheck size={19} />
            </span>
            <div>
              <h2>Access permissions</h2>
              <p>Select the pages and actions available to each security group.</p>
            </div>
          </div>
          <div className="group-access-card__selector">
            <Field label="Security group">
              <select
                value={selectedGroupId}
                disabled={loading || saving || !data?.groups.length || Boolean(pendingGroupId)}
                onChange={(event) => changeGroup(event.target.value)}
              >
                {data?.groups.map((group) => (
                  <option key={group.id} value={group.id}>
                    {group.name}
                  </option>
                ))}
              </select>
            </Field>
          </div>
        </div>

        {error && (
          <p className="group-access-message is-error" role="alert">
            {error}
          </p>
        )}
        {status && (
          <p className="group-access-message is-success" role="status">
            {status}
          </p>
        )}

        <div className="group-access-toolbar">
          <p>
            {currentGroup ? (
              <>
                <strong>{currentGroup.name}</strong>
                <span aria-hidden="true"> · </span>
                {selectedCount} of {allIds.length} actions selected
                {dirty && <span className="group-access-unsaved">Unsaved changes</span>}
              </>
            ) : (
              "No security groups are available."
            )}
          </p>
          <div className="group-access-toolbar__actions">
            <Button
              className="group-access-action"
              disabled={!canManage || loading || saving || allIds.length === 0}
              onClick={() => {
                setSelectedIds([...allIds]);
                setStatus("");
              }}
            >
              Select all
            </Button>
            <Button
              className="group-access-action"
              disabled={!canManage || loading || saving || selectedIds.length === 0}
              onClick={() => {
                setSelectedIds([]);
                setStatus("");
              }}
            >
              Clear all
            </Button>
            <Button
              className="group-access-action"
              disabled={loading || saving || !data?.modules.length}
              onClick={() =>
                setExpanded((current) => {
                  const allExpanded = data?.modules.every(
                    (module) =>
                      current[`module:${module.id}`] &&
                      module.menus.every((menu) => current[`menu:${menu.id}`]),
                  );
                  const next: Record<string, boolean> = {};
                  data?.modules.forEach((module) => {
                    next[`module:${module.id}`] = !allExpanded;
                    module.menus.forEach((menu) => {
                      next[`menu:${menu.id}`] = !allExpanded;
                    });
                  });
                  return next;
                })
              }
            >
              Expand / collapse
            </Button>
            {canManage && (
              <>
                <Button
                  className="group-access-action"
                  disabled={!dirty || saving}
                  onClick={() => {
                    setSelectedIds([...savedIds]);
                    setStatus("");
                  }}
                >
                  <RotateCcw size={14} aria-hidden="true" />
                  Reset
                </Button>
                <Button
                  tone="primary"
                  className="group-access-save"
                  disabled={!dirty || saving || loading}
                  onClick={savePermissions}
                >
                  <Save size={15} aria-hidden="true" />
                  {saving ? "Saving…" : "Save changes"}
                </Button>
              </>
            )}
          </div>
        </div>

        {loading ? (
          <div className="group-access-state" aria-live="polite">
            Loading permission groups…
          </div>
        ) : error ? (
          <div className="group-access-state" role="status">
            Permission groups could not be displayed.
          </div>
        ) : !data?.groups.length ? (
          <div className="group-access-state" role="status">
            No active security groups are available.
          </div>
        ) : !data.modules.length ? (
          <div className="group-access-state" role="status">
            No active modules or permissions were found.
          </div>
        ) : (
          <div className="group-access-tree" aria-label="Permission hierarchy">
            {data.modules.map((module) => {
              const ids = moduleIds(module);
              const chosen = ids.filter((id) => selectedIds.includes(id)).length;
              const isOpen = expanded[`module:${module.id}`] ?? true;
              return (
                <section className="gac-tree__module" key={module.id}>
                  <div className="gac-tree__row gac-tree__row--module">
                    <button
                      type="button"
                      className="gac-tree__expand"
                      aria-label={`${isOpen ? "Collapse" : "Expand"} ${module.name}`}
                      aria-expanded={isOpen}
                      onClick={() =>
                        setExpanded((current) => ({
                          ...current,
                          [`module:${module.id}`]: !isOpen,
                        }))
                      }
                    >
                      {isOpen ? <ChevronDown size={16} /> : <ChevronRight size={16} />}
                    </button>
                    <SelectionCheckbox
                      label={`Select all permissions in ${module.name}`}
                      checked={ids.length > 0 && chosen === ids.length}
                      indeterminate={chosen > 0 && chosen < ids.length}
                      disabled={!canManage || ids.length === 0 || saving}
                      onChange={() => updateSelection(ids)}
                    />
                    <span className="gac-tree__kind gac-tree__kind--module" aria-hidden="true">
                      <i className="fa-solid fa-users-gear gac-tree__fa-icon" />
                    </span>
                    <span className="gac-tree__name">{module.name}</span>
                    <span className="gac-tree__count">{chosen}/{ids.length}</span>
                  </div>
                  {isOpen && (
                    <div className="gac-tree__children">
                      {module.menus.map((menu) => {
                        const menuPermissionIds = menuIds(menu);
                        const menuChosen = menuPermissionIds.filter((id) =>
                          selectedIds.includes(id),
                        ).length;
                        const menuIsOpen = expanded[`menu:${menu.id}`] ?? true;
                        return (
                          <section className="gac-tree__menu" key={menu.id}>
                            <div className="gac-tree__row gac-tree__row--menu">
                              <button
                                type="button"
                                className="gac-tree__expand"
                                aria-label={`${menuIsOpen ? "Collapse" : "Expand"} ${menu.name}`}
                                aria-expanded={menuIsOpen}
                                onClick={() =>
                                  setExpanded((current) => ({
                                    ...current,
                                    [`menu:${menu.id}`]: !menuIsOpen,
                                  }))
                                }
                              >
                                {menuIsOpen ? (
                                  <ChevronDown size={15} />
                                ) : (
                                  <ChevronRight size={15} />
                                )}
                              </button>
                              <SelectionCheckbox
                                label={`Select all permissions in ${menu.name}`}
                                checked={
                                  menuPermissionIds.length > 0 &&
                                  menuChosen === menuPermissionIds.length
                                }
                                indeterminate={
                                  menuChosen > 0 && menuChosen < menuPermissionIds.length
                                }
                                disabled={!canManage || menuPermissionIds.length === 0 || saving}
                                onChange={() => updateSelection(menuPermissionIds)}
                              />
                              <span className="gac-tree__kind gac-tree__kind--menu" aria-hidden="true">
                                <i className="fa-solid fa-bars gac-tree__fa-icon" />
                              </span>
                              <span className="gac-tree__name">{menu.name}</span>
                              <span className="gac-tree__count">
                                {menuChosen}/{menuPermissionIds.length}
                              </span>
                            </div>
                            {menuIsOpen && (
                              <div className="gac-tree__children">
                                {menu.items.map((item) => {
                                  const pagePermissionIds = itemIds(item);
                                  const pageChosen = pagePermissionIds.filter((id) =>
                                    selectedIds.includes(id),
                                  ).length;
                                  return (
                                    <div className="gac-tree__page" key={item.id}>
                                      <div className="gac-tree__row gac-tree__row--page">
                                        <span className="gac-tree__spacer" />
                                        <SelectionCheckbox
                                          label={`Select all permissions in ${item.name}`}
                                          checked={
                                            pagePermissionIds.length > 0 &&
                                            pageChosen === pagePermissionIds.length
                                          }
                                          indeterminate={
                                            pageChosen > 0 &&
                                            pageChosen < pagePermissionIds.length
                                          }
                                          disabled={
                                            !canManage ||
                                            pagePermissionIds.length === 0 ||
                                            saving
                                          }
                                          onChange={() => updateSelection(pagePermissionIds)}
                                        />
                                        <span className="gac-tree__kind gac-tree__kind--page" aria-hidden="true">
                                          <img
                                            src={getSidebarIcon(item.name)}
                                            alt=""
                                            width={18}
                                            height={18}
                                          />
                                        </span>
                                        <span className="gac-tree__name">{item.name}</span>
                                        <span className="gac-tree__count">
                                          {pageChosen}/{pagePermissionIds.length}
                                        </span>
                                      </div>
                                      {item.functions.map((permission) => {
                                        const permissionChosen =
                                          permission.functionIds.filter((id) =>
                                            selectedIds.includes(id),
                                          ).length;
                                        const permissionChecked =
                                          permissionChosen === permission.functionIds.length;
                                        return (
                                          <div
                                            className="gac-tree__row gac-tree__row--function"
                                            key={`${item.id}:${permission.name}`}
                                          >
                                            <span className="gac-tree__spacer" />
                                            <span className="gac-tree__spacer gac-tree__spacer--branch" />
                                            <SelectionCheckbox
                                              label={`Allow ${permission.name} on ${item.name}`}
                                              checked={permissionChecked}
                                              indeterminate={
                                                permissionChosen > 0 && !permissionChecked
                                              }
                                              disabled={!canManage || saving}
                                              onChange={() =>
                                                updateSelection(permission.functionIds)
                                              }
                                            />
                                            <span className="gac-tree__kind gac-tree__kind--action" aria-hidden="true">
                                              <img
                                                src={getSidebarIcon(item.name)}
                                                alt=""
                                                width={18}
                                                height={18}
                                              />
                                            </span>
                                            <span className="gac-tree__name">
                                              {permission.name}
                                            </span>
                                          </div>
                                        );
                                      })}
                                    </div>
                                  );
                                })}
                              </div>
                            )}
                          </section>
                        );
                      })}
                    </div>
                  )}
                </section>
              );
            })}
          </div>
        )}

        {!canManage && !loading && (
          <p className="group-access-readonly" role="note">
            You have view-only access to this permission tree.
          </p>
        )}
      </div>

      {pendingGroup && (
        <div className="gac-dialog-backdrop">
          <section
            ref={discardDialogRef}
            className="gac-dialog"
            role="dialog"
            aria-modal="true"
            aria-labelledby="gac-dialog-title"
            aria-describedby="gac-dialog-description"
            tabIndex={-1}
          >
            <span className="gac-dialog__icon" aria-hidden="true">
              <ShieldCheck size={20} />
            </span>
            <h2 id="gac-dialog-title">Discard unsaved changes?</h2>
            <p id="gac-dialog-description">
              Changes to {currentGroup?.name ?? "this group"} have not been saved.
              Switching to {pendingGroup.name} will discard them.
            </p>
            <div className="gac-dialog__actions">
              <button
                type="button"
                className="gac-dialog__button"
                onClick={() => setPendingGroupId("")}
              >
                Keep editing
              </button>
              <button
                type="button"
                className="gac-dialog__button is-primary"
                onClick={() => {
                  activateGroup(pendingGroupId);
                  setPendingGroupId("");
                }}
              >
                Discard and switch
              </button>
            </div>
          </section>
        </div>
      )}
    </section>
  );
}
