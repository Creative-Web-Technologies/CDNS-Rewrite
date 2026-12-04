import {
  createContext,
  cloneElement,
  isValidElement,
  useContext,
  useEffect,
  useId,
  useRef,
  useState,
  type ReactNode,
  type ReactElement,
} from "react";
import { ChevronLeft, ChevronRight } from "lucide-react";
import assetsJson from "./design-assets.json";
import metadataJson from "./asset-metadata.json";

const assets = assetsJson as Record<string, Record<string, string>>;
const metadata = metadataJson as Record<
  string,
  Record<string, { width: number; height: number }>
>;
export const DesignScreen = createContext(163);
export function Asset({
  name,
  screen,
  alt = "",
  className = "",
}: {
  name: string;
  screen?: number;
  alt?: string;
  className?: string;
}) {
  const context = useContext(DesignScreen);
  const selected = screen ?? context;
  const source = assets[selected]?.[name] ?? assets[169]?.[name];
  const size = metadata[selected]?.[name] ?? metadata[169]?.[name];
  if (!source) throw Error(`Missing design asset: ${selected}/${name}`);
  return (
    <img
      src={source}
      alt={alt}
      className={`design-asset ${className}`}
      width={size?.width}
      height={size?.height}
      data-design-screen={selected}
      data-design-asset={name}
      draggable={false}
    />
  );
}
export function Button({
  children,
  tone = "default",
  className = "",
  ...props
}: React.ButtonHTMLAttributes<HTMLButtonElement> & { tone?: string }) {
  return (
    <button type="button" className={`button ${tone} ${className}`} {...props}>
      {children}
    </button>
  );
}
export function Field({
  label,
  required,
  children,
  className = "",
  selectArrow,
}: {
  label: string;
  required?: boolean;
  children: ReactNode;
  className?: string;
  selectArrow?: ReactNode;
}) {
  const id = useId();
  return (
    <div className={`field ${className}`}>
      <label htmlFor={id}>
        {label}
        {required && (
          <span className="required" aria-hidden="true">
            {" "}
            *
          </span>
        )}
      </label>
      <div id={id + "-wrapper"}>
        <FieldAssociation id={id} selectArrow={selectArrow}>
          {children}
        </FieldAssociation>
      </div>
    </div>
  );
}
function FieldAssociation({
  id,
  children,
  selectArrow,
}: {
  id: string;
  children: ReactNode;
  selectArrow?: ReactNode;
}) {
  const screen = useContext(DesignScreen);
  const isSelect = isValidElement(children) && children.type === "select";
  const control = isValidElement(children)
    ? cloneElement(children as ReactElement<{ id?: string }>, { id })
    : children;
  return (
    <div className={isSelect ? "select-control" : undefined}>
      {control}
      {isSelect && (
        <span className="select-arrow">
          {selectArrow ?? (
            <Asset
              name={
                screen === 168 || screen === 180 ? "imgContainer" : "imgImage"
              }
            />
          )}
        </span>
      )}
    </div>
  );
}
export function Detail({
  label,
  children,
}: {
  label: string;
  children: ReactNode;
}) {
  return (
    <div className="detail">
      <dt>{label}</dt>
      <dd>{children}</dd>
    </div>
  );
}
export function Status({
  active,
  inactive = "Suspended",
}: {
  active: boolean;
  inactive?: string;
}) {
  return (
    <span className={`status ${active ? "active" : "inactive"}`}>
      {active ? "Active" : inactive}
    </span>
  );
}
export function PageTitle({
  title,
  count,
  children,
}: {
  title: string;
  count?: number;
  children?: ReactNode;
}) {
  return (
    <div className="page-title">
      <div>
        <div className="title-line">
          <h1>{title}</h1>
          {count !== undefined && <span className="count">{count} total</span>}
        </div>
        <p>Check All the details</p>
      </div>
      {children}
    </div>
  );
}
const toolbarAssets: Record<number, string[]> = {
  164: ["imgSvg4", "imgSvg5", "imgSvg6", "imgVector"],
  165: ["imgSvg2", "imgSvg3", "imgSvg4", "imgVector"],
  166: ["imgSvg2", "imgSvg3", "imgSvg4", "imgVector"],
  167: ["imgSvg4", "imgSvg3", "imgSvg5", "imgVector"],
  169: ["imgSvg2", "imgSvg1", "imgSvg3", "imgVector"],
  170: ["imgSvg2", "imgSvg1", "imgSvg3", "imgVector"],
  171: ["imgSvg2", "imgSvg1", "imgSvg3", "imgVector"],
  172: ["imgSvg4", "imgSvg3", "imgSvg5", "imgVector1"],
  173: ["imgSvg4", "imgSvg3", "imgSvg5", "imgVector1"],
  174: ["imgSvg4", "imgSvg3", "imgSvg5", "imgVector1"],
  175: ["imgSvg2", "imgSvg1", "imgSvg3", "imgSvg4"],
  179: ["imgSvg5", "imgSvg6", "imgSvg7", "imgVector1"],
};
export function Toolbar({
  query,
  onQuery,
  onRefresh,
  onExport,
  canExport = true,
  exportOptions,
}: {
  query: string;
  onQuery: (s: string) => void;
  onRefresh: () => void;
  onExport: () => void;
  canExport?: boolean;
  exportOptions?: { label: string; onExport: () => void }[];
}) {
  const screen = useContext(DesignScreen);
  const names = toolbarAssets[screen] ?? toolbarAssets[169];
  return (
    <div className="toolbar">
      <label className="quick-search">
        <Asset name={names[0]} />
        <input
          type="search"
          aria-label="Quick search"
          placeholder="Quick search..."
          value={query}
          onChange={(e) => onQuery(e.target.value)}
        />
      </label>
      <Button
        className="icon-button"
        aria-label="Refresh results"
        onClick={onRefresh}
      >
        <Asset name={names[1]} />
      </Button>
      {exportOptions?.length ? (
        <details className="export-menu">
          <summary
            className="button export-menu-trigger"
            aria-label="Export options"
            aria-disabled={!canExport}
            onClick={(event) => {
              if (!canExport) event.preventDefault();
            }}
          >
            <Asset name={names[2]} />
            Export
            <Asset name={names[3]} />
          </summary>
          <div className="export-menu-options" aria-label="Export options">
            {exportOptions.map((option) => (
              <button
                type="button"
                className="export-menu-option"
                key={option.label}
                disabled={!canExport}
                onClick={(event) => {
                  event.currentTarget.closest("details")?.removeAttribute("open");
                  option.onExport();
                }}
              >
                {option.label}
              </button>
            ))}
          </div>
        </details>
      ) : (
        <Button onClick={onExport} disabled={!canExport}>
          <Asset name={names[2]} />
          Export
          <Asset name={names[3]} />
        </Button>
      )}
    </div>
  );
}
export function Pagination({
  count,
  page,
  size,
  setPage,
  setSize,
  disabled = false,
}: {
  count: number;
  page: number;
  size: number;
  setPage: (n: number) => void;
  setSize: (n: number) => void;
  disabled?: boolean;
}) {
  const total = Math.max(1, Math.ceil(count / size));
  const firstPage = Math.max(1, Math.min(page - 1, total - 2));
  const pages = Array.from({ length: Math.min(total, 3) }, (_, index) =>
    firstPage + index,
  );
  return (
    <div className="pagination">
      <span>
        Showing {count ? (page - 1) * size + 1 : 0} to{" "}
        {Math.min(page * size, count)} of {count} entries
      </span>
      <label>
        <span className="pagination-select">
          <select
            aria-label="Entries per page"
            value={size}
            disabled={disabled}
            onChange={(e) => {
              setSize(Number(e.target.value));
              setPage(1);
            }}
          >
            {[10, 25, 50].map((n) => (
              <option key={n}>{n}</option>
            ))}
          </select>
          <span className="select-arrow">
            <Asset name="imgImage" />
          </span>
        </span>
        entries per page
      </label>
      <nav className="page-buttons" aria-label="Report pages">
        <button
          type="button"
          className="pagination-arrow"
          aria-label="Previous page"
          disabled={disabled || page <= 1}
          onClick={() => setPage(page - 1)}
        >
          <ChevronLeft size={16} aria-hidden="true" />
        </button>
        {pages.map((pageNumber) => (
          <button
            type="button"
            className="page-number"
            aria-label={`Page ${pageNumber}`}
            aria-current={pageNumber === page ? "page" : undefined}
            disabled={disabled}
            key={pageNumber}
            onClick={() => setPage(pageNumber)}
          >
            {pageNumber}
          </button>
        ))}
        <button
          type="button"
          className="pagination-arrow"
          aria-label="Next page"
          disabled={disabled || page >= total}
          onClick={() => setPage(page + 1)}
        >
          <ChevronRight size={16} aria-hidden="true" />
        </button>
      </nav>
    </div>
  );
}
export function Modal({
  title,
  children,
  onClose,
  footer,
  wide = false,
  className = "",
  closeIcon,
  titleContent,
  headerActions,
}: {
  title: string;
  children: ReactNode;
  onClose: () => void;
  footer?: ReactNode;
  wide?: boolean;
  className?: string;
  closeIcon?: ReactNode;
  titleContent?: ReactNode;
  headerActions?: ReactNode;
}) {
  const id = useId();
  const screen = useContext(DesignScreen);
  const closeRef = useRef(onClose);
  closeRef.current = onClose;
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const old = document.activeElement as HTMLElement;
    const oldOverflow = document.body.style.overflow;
    document.body.style.overflow = "hidden";
    const targets = () =>
      Array.from(
        ref.current?.querySelectorAll<HTMLElement>(
          'input:not([disabled]),select:not([disabled]),button:not([disabled]),a[href],[tabindex="0"]',
        ) ?? [],
      );
    (
      ref.current?.querySelector<HTMLElement>("input,select") ?? targets()[0]
    )?.focus();
    const containFocus = (event: FocusEvent) => {
      if (ref.current && !ref.current.contains(event.target as Node)) {
        targets()[0]?.focus();
      }
    };
    const keyboard = (event: KeyboardEvent) => {
      if (event.key === "Escape") closeRef.current();
      if (event.key === "Tab") {
        const list = targets();
        const first = list[0],
          last = list.at(-1);
        if (!ref.current?.contains(document.activeElement)) {
          event.preventDefault();
          (event.shiftKey ? last : first)?.focus();
        } else if (event.shiftKey && document.activeElement === first) {
          event.preventDefault();
          last?.focus();
        } else if (!event.shiftKey && document.activeElement === last) {
          event.preventDefault();
          first?.focus();
        }
      }
    };
    document.addEventListener("keydown", keyboard);
    document.addEventListener("focusin", containFocus);
    return () => {
      document.body.style.overflow = oldOverflow;
      document.removeEventListener("keydown", keyboard);
      document.removeEventListener("focusin", containFocus);
      if (old?.isConnected) old.focus();
    };
  }, []);
  return (
    <div
      className="modal-backdrop"
      onMouseDown={(e) => {
        if (e.target === e.currentTarget) onClose();
      }}
    >
      <div
        ref={ref}
        role="dialog"
        aria-modal="true"
        aria-labelledby={id}
        className={`modal ${wide ? "wide" : ""} ${className}`}
      >
        <header>
          <h2 id={id}>{titleContent ?? title}</h2>
          {headerActions}
          <Button
            className="close-button"
            aria-label="Close dialog"
            onClick={onClose}
          >
            {closeIcon ??
              ([170, 171, 173, 174, 179].includes(screen) ? (
                <Asset name="imgSvg8" />
              ) : (
                "×"
              ))}
          </Button>
        </header>
        <div className="modal-body">{children}</div>
        {footer && <footer>{footer}</footer>}
      </div>
    </div>
  );
}
export function usePaging<T>(rows: T[], query: string) {
  const [page, setPage] = useState(1);
  const [size, setSize] = useState(10);
  const filtered = rows.filter((row) =>
    JSON.stringify(row).toLowerCase().includes(query.trim().toLowerCase()),
  );
  const actualPage = Math.min(
    page,
    Math.max(1, Math.ceil(filtered.length / size)),
  );
  useEffect(() => setPage(1), [query]);
  return {
    rows: filtered.slice((actualPage - 1) * size, actualPage * size),
    filtered,
    pagination: {
      count: filtered.length,
      page: actualPage,
      size,
      setPage,
      setSize,
    },
  };
}
