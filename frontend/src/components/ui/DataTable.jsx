import EmptyState from './EmptyState';

// The column heading beside a value when a table is stacked on phones. Hidden from screen
// readers, which read the real column heading instead.
export function StackLabel({ children }) {
  return <span className="ui-stack__label" aria-hidden="true">{children}</span>;
}

// DataTable: a simple, presentational table. On phones each row is a stacked block with one
// label and value per line (.ui-stack in ui.css). The roles keep it a table for screen readers
// there, because changing `display` can remove the table meaning.
// `columns` is [{ key, header, render?, align?, width? }]; `rows` is the data; `rowKey` maps a
// row to a stable key.
export default function DataTable({
  columns,
  rows,
  rowKey,
  empty,
  className = '',
}) {
  if (!rows || rows.length === 0) {
    return empty ?? <EmptyState title="No records" />;
  }

  return (
    <div className={`ui-table-scroll ${className}`}>
      <table className="ui-table ui-stack" role="table">
        <thead role="rowgroup">
          <tr role="row">
            {columns.map((col) => (
              <th
                key={col.key}
                style={{ textAlign: col.align || 'left', width: col.width }}
                scope="col"
                role="columnheader"
              >
                {col.header}
              </th>
            ))}
          </tr>
        </thead>
        <tbody role="rowgroup">
          {rows.map((row, i) => (
            <tr key={rowKey ? rowKey(row, i) : i} role="row">
              {columns.map((col) => (
                <td
                  key={col.key}
                  role="cell"
                  className={col.header ? undefined : 'ui-stack__bare'}
                  style={{ textAlign: col.align || 'left' }}
                >
                  {col.header && <StackLabel>{col.header}</StackLabel>}
                  {col.render ? col.render(row, i) : row[col.key]}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
