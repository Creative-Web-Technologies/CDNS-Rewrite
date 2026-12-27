import { Pill } from '../../components/ui';

// The status badge, shared by the list row and the popup so both show the same words.
// It shows the Description, then the Status when there is no Description.
export default function StatusPill({ item }) {
  if (!item) return null;
  const { tab, state, currentStatus, currentDescription } = item;
  const label = currentDescription || currentStatus;
  if (tab === 'disclaimed') return <Pill tone="red">Disclaimed</Pill>;
  if (tab === 'completed') {
    const tone = currentStatus?.toLowerCase().includes('cancel') ? 'grey' : 'green';
    return <LabelPill tone={tone} label={label || 'Completed'} />;
  }
  if (state === 'new') return <Pill tone="amber">New</Pill>;
  return <LabelPill tone="blue" label={label || 'In progress'} />;
}

// Descriptions can be long: cut with an ellipsis, full text on hover.
function LabelPill({ tone, label }) {
  return (
    <Pill tone={tone} className="cd-status-pill">
      <span className="cd-status-pill__text" title={label}>{label}</span>
    </Pill>
  );
}
