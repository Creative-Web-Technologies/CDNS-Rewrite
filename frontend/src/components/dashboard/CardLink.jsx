import { Link } from 'react-router-dom';
import { ArrowRight } from 'lucide-react';

// CardLink — the one link style on dashboard cards. It always sits at the bottom of the card.
export default function CardLink({ to, children }) {
  return (
    <div className="dash-foot">
      <Link className="dash-foot__link" to={to}>
        {children} <ArrowRight size={14} aria-hidden="true" />
      </Link>
    </div>
  );
}
