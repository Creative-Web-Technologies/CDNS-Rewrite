import { useEffect, useState, type FormEvent } from "react";
import { useNavigate } from "react-router-dom";
import {
  Button,
  Asset,
  DesignScreen,
  Field,
  Modal,
  PageTitle,
  Pagination,
  Toolbar,
} from "../../components";
import { apiGet, apiMutation } from "../../lib/api.js";
import { exportCsv } from "../../model";
import "./SubscriptionPage.css";

type SubscriptionPlan = {
  id: number;
  name: string;
  description: string;
  action: number;
  actionName: string;
  amount: number;
  duration: number;
  durationType: number | null;
  type: number | null;
  typeName: string;
  status: number;
  statusName: string;
  isDefault: boolean;
};

type PlanDraft = {
  name: string;
  description: string;
  amount: string;
  duration: string;
  durationType: string;
  action: string;
  type: string;
};

type ConfirmAction = { plan: SubscriptionPlan; active: boolean };

const EMPTY_DRAFT: PlanDraft = {
  name: "",
  description: "",
  amount: "",
  duration: "",
  durationType: "1",
  action: "0",
  type: "1",
};

function formatAmount(amount: number) {
  return amount === 0 ? "FREE" : `Rs ${amount.toFixed(2)}`;
}

function formatDuration(duration: number, durationType: number | null) {
  const units: Record<number, string> = {
    1: "Day(s)",
    2: "Month(s)",
    3: "Year(s)",
  };
  return `${duration} ${units[durationType ?? 1] ?? "Day(s)"}`;
}

export default function SubscriptionPage({
  canManage,
  route,
}: {
  canManage: boolean;
  route: string;
}) {
  const navigate = useNavigate();
  const [plans, setPlans] = useState<SubscriptionPlan[]>([]);
  const [loading, setLoading] = useState(route !== "/subscriptions/new");
  const [error, setError] = useState("");
  const [query, setQuery] = useState("");
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(10);
  const [refreshKey, setRefreshKey] = useState(0);
  const [draft, setDraft] = useState<PlanDraft>(EMPTY_DRAFT);
  const [formError, setFormError] = useState("");
  const [saving, setSaving] = useState(false);
  const [confirmAction, setConfirmAction] = useState<ConfirmAction | null>(null);
  const [confirmError, setConfirmError] = useState("");
  const [confirming, setConfirming] = useState(false);

  const isNewRoute = route === "/subscriptions/new";

  useEffect(() => {
    if (isNewRoute) return;

    let active = true;
    setLoading(true);
    setError("");
    apiGet("/api/admin/portal/subscriptions")
      .then((result: unknown) => {
        if (!Array.isArray(result)) {
          throw new Error("The server returned an invalid subscription list.");
        }
        if (active) setPlans(result as SubscriptionPlan[]);
      })
      .catch((cause: unknown) => {
        if (active) {
          setError(cause instanceof Error ? cause.message : "The request failed.");
        }
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [isNewRoute, refreshKey]);

  const normalizedQuery = query.trim().toLowerCase();
  const filteredPlans = plans.filter((plan) =>
    [
      plan.name,
      plan.actionName,
      formatAmount(plan.amount),
      String(plan.amount),
      formatDuration(plan.duration, plan.durationType),
      plan.typeName,
      plan.statusName || (plan.status === 1 ? "Active" : "Inactive"),
    ]
      .join(" ")
      .toLowerCase()
      .includes(normalizedQuery),
  );
  const pageCount = Math.max(1, Math.ceil(filteredPlans.length / pageSize));
  const visiblePlans = filteredPlans.slice((page - 1) * pageSize, page * pageSize);

  useEffect(() => {
    if (page > pageCount) setPage(pageCount);
  }, [page, pageCount]);

  function cancelCreate() {
    navigate("/admin/subscriptions");
  }

  function refreshPlans() {
    setQuery("");
    setPage(1);
    setRefreshKey((value) => value + 1);
  }

  function exportPlans() {
    exportCsv(
      "subscriptions",
      filteredPlans.map((plan) => ({
        "Subscription Name": plan.name,
        "Subscription Action": plan.actionName,
        Amount: formatAmount(plan.amount),
        "No. of Active Duration": formatDuration(plan.duration, plan.durationType),
        "Subscription Type": plan.typeName || "",
        "Subscription Status":
          plan.statusName || (plan.status === 1 ? "Active" : "Inactive"),
      })),
    );
  }

  async function savePlan(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setFormError("");
    setSaving(true);
    try {
      const requestBody = {
        name: draft.name.trim(),
        description: draft.description.trim(),
        amount: Number(draft.amount),
        duration: Number(draft.duration),
        durationType: Number(draft.durationType),
        action: Number(draft.action),
        type: Number(draft.type),
      };
      await apiMutation("/api/admin/portal/subscriptions", "POST", requestBody);
      navigate("/admin/subscriptions");
    } catch (cause) {
      setFormError(cause instanceof Error ? cause.message : "The subscription could not be saved.");
    } finally {
      setSaving(false);
    }
  }

  async function runConfirmedAction() {
    if (!confirmAction) return;
    setConfirmError("");
    setConfirming(true);
    try {
      const { plan, active } = confirmAction;
      await apiMutation(
        `/api/admin/portal/subscriptions/${plan.id}/status`,
        "PATCH",
        { active },
      );
      setConfirmAction(null);
      setRefreshKey((value) => value + 1);
    } catch (cause) {
      setConfirmError(cause instanceof Error ? cause.message : "The action failed.");
    } finally {
      setConfirming(false);
    }
  }

  if (isNewRoute) {
    if (!canManage) {
      return (
        <section className="card admin-state request-error" role="alert">
          <h2>Permission required</h2>
          <p>You do not have permission to create subscription plans.</p>
        </section>
      );
    }

    return (
      <>
        <PageTitle title="Add New Subscription" />
        <section className="subscription-create-card">
          <form className="subscription-create-form" onSubmit={savePlan}>
            {formError && (
              <p className="subscription-form-error" role="alert">{formError}</p>
            )}
            <div className="subscription-create-grid">
              <Field label="Subscription Name" required>
                <input
                  required
                  maxLength={200}
                  value={draft.name}
                  onChange={(event) => setDraft({ ...draft, name: event.target.value })}
                  placeholder="e.g. Colombo Port Fast-Track Consignments"
                />
              </Field>
              <Field label="Amount" required>
                <input
                  required
                  type="number"
                  min="0"
                  max="99999999999999.9999"
                  step="0.01"
                  value={draft.amount}
                  onChange={(event) => setDraft({ ...draft, amount: event.target.value })}
                  placeholder="1000"
                />
              </Field>
              <Field label="Description" required className="subscription-description-field">
                <textarea
                  required
                  maxLength={5000}
                  value={draft.description}
                  onChange={(event) => setDraft({ ...draft, description: event.target.value })}
                  placeholder="Description"
                  rows={4}
                />
              </Field>
              <Field label="Subscription Action" required>
                <select
                  required
                  value={draft.action}
                  onChange={(event) => setDraft({ ...draft, action: event.target.value })}
                >
                  <option value="0">General</option>
                  <option value="1">Only For Acknowledgement</option>
                </select>
              </Field>
              <Field label="Subscription Type" required>
                <select
                  required
                  value={draft.type}
                  onChange={(event) => setDraft({ ...draft, type: event.target.value })}
                >
                  <option value="1">CHA Agent (Declarant)</option>
                  <option value="2">Importer/Exporter (Consignee)</option>
                </select>
              </Field>
              <Field label="Subscription Duration" required className="subscription-duration-field">
                <div className="subscription-duration-inputs">
                  <input
                    required
                    type="number"
                    min="1"
                    step="1"
                    value={draft.duration}
                    onChange={(event) => setDraft({ ...draft, duration: event.target.value })}
                    placeholder="No Of Active Duration"
                  />
                  <div className="select-control subscription-duration-unit">
                    <select
                      aria-label="Duration unit"
                      value={draft.durationType}
                      onChange={(event) =>
                        setDraft({ ...draft, durationType: event.target.value })
                      }
                    >
                      <option value="1">Day(s)</option>
                      <option value="2">Month(s)</option>
                      <option value="3">Year(s)</option>
                    </select>
                    <span className="select-arrow">
                      <Asset name="imgImage" screen={175} />
                    </span>
                  </div>
                </div>
              </Field>
            </div>
            <footer className="subscription-create-footer">
              <Button onClick={cancelCreate} disabled={saving}>Cancel</Button>
              <Button type="submit" tone="primary" disabled={saving}>
                {saving ? "Saving…" : "Save Subscription"}
              </Button>
            </footer>
          </form>
        </section>
      </>
    );
  }

  return (
    <>
      <div className="subscription-page-heading">
        <PageTitle title="Subscription" count={plans.length}>
          <DesignScreen.Provider value={167}>
            <Toolbar
              query={query}
              onQuery={(value) => {
                setQuery(value);
                setPage(1);
              }}
              onRefresh={refreshPlans}
              onExport={exportPlans}
              canExport={filteredPlans.length > 0}
            />
          </DesignScreen.Provider>
        </PageTitle>
      </div>

      {error && (
        <section className="card admin-state request-error" role="alert">
          <h2>Subscription request failed</h2>
          <p>{error}</p>
          <Button onClick={() => setRefreshKey((value) => value + 1)}>Retry</Button>
        </section>
      )}
      {!error && loading && (
        <section className="card admin-state" aria-live="polite">
          Loading subscriptions…
        </section>
      )}
      {!error && !loading && plans.length === 0 && (
        <section className="card empty-state">
          <h2>No subscription plans available</h2>
          <p>Subscription plans will appear here when available from the server.</p>
        </section>
      )}
      {!error && !loading && plans.length > 0 && filteredPlans.length === 0 && (
        <section className="card empty-state">
          <h2>No subscriptions match your search</h2>
          <p>Try a different name, action, amount, duration, type, or status.</p>
        </section>
      )}
      {!error && !loading && visiblePlans.length > 0 && (
        <>
          <div className="subscription-plan-list">
            {visiblePlans.map((plan) => {
              const isActive = plan.status === 1;
              return (
                <article className="subscription-plan-card" key={plan.id}>
                  <div className="subscription-plan-main">
                    <div className="subscription-plan-field">
                      <span>Subscription Name</span>
                      <strong>{plan.name}</strong>
                    </div>
                    <div className="subscription-plan-field">
                      <span>Subscription Action</span>
                      <strong>{plan.actionName}</strong>
                    </div>
                    {canManage && (
                      <Button
                        tone="amber"
                        className="subscription-status-action"
                        onClick={() =>
                          setConfirmAction({ plan, active: !isActive })
                        }
                      >
                        {isActive ? "Suspend" : "Active"}
                      </Button>
                    )}
                  </div>

                  <div className="subscription-plan-details">
                    <div className="subscription-plan-field">
                      <span>Amount</span>
                      <strong>{formatAmount(plan.amount)}</strong>
                    </div>
                    <div className="subscription-plan-field">
                      <span>No. of Active Duration</span>
                      <strong>{formatDuration(plan.duration, plan.durationType)}</strong>
                    </div>
                    <div className="subscription-plan-field">
                      <span>Subscription Type</span>
                      <strong>{plan.typeName || "—"}</strong>
                    </div>
                    <div className="subscription-plan-field">
                      <span>Subscription Status</span>
                      <strong className={`subscription-status ${isActive ? "is-active" : "is-inactive"}`}>
                        {plan.statusName || (isActive ? "Active" : "Inactive")}
                      </strong>
                    </div>
                  </div>
                </article>
              );
            })}
          </div>
          <Pagination
            count={filteredPlans.length}
            page={page}
            size={pageSize}
            setPage={setPage}
            setSize={setPageSize}
          />
        </>
      )}

      {confirmAction && (
        <Modal
          title={confirmAction.active ? "Activate Subscription" : "Suspend Subscription"}
          onClose={() => setConfirmAction(null)}
          className="subscription-modal"
          footer={
            <>
              <Button onClick={() => setConfirmAction(null)} disabled={confirming}>Cancel</Button>
              <Button
                tone="primary"
                onClick={runConfirmedAction}
                disabled={confirming}
              >
                {confirming ? "Saving…" : "Confirm"}
              </Button>
            </>
          }
        >
          <p className="subscription-confirm-copy">
            Are you sure you want to {confirmAction.active ? "activate" : "suspend"} “{confirmAction.plan.name}”?
          </p>
          {confirmError && <p className="subscription-form-error" role="alert">{confirmError}</p>}
        </Modal>
      )}
    </>
  );
}
