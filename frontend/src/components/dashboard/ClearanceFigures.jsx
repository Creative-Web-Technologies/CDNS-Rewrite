import Skeleton from './Skeleton';
import { formatHours } from './format';

// ClearanceFigures — the body of both "Average clearance time" cards: the average, what it
// is based on (`basis`, worded by each card), then the total of the same times. Both times
// use one format: hours under 48 h, otherwise days.
export default function ClearanceFigures({ avgHours, totalHours, basis, loading }) {
  if (loading) {
    return (
      <div className="dash-clear">
        <div className="dash-clear__part">
          <Skeleton h={38} w={130} />
          <Skeleton h={14} w={190} />
        </div>
        <div className="dash-clear__part dash-clear__part--total">
          <Skeleton h={14} w={130} />
          <Skeleton h={24} w={100} />
        </div>
      </div>
    );
  }

  return (
    <div className="dash-clear">
      <div className="dash-clear__part">
        <p className="dash-clear__num">{formatHours(avgHours)}</p>
        <p className="dash-clear__basis">Based on {basis}</p>
      </div>
      <div className="dash-clear__part dash-clear__part--total">
        <p className="dash-clear__basis">Total clearance time</p>
        <p className="dash-clear__total">{formatHours(totalHours)}</p>
      </div>
    </div>
  );
}
