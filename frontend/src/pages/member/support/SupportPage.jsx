import { useState, useEffect, useCallback, useMemo } from 'react';
import { AlertCircle, RefreshCw, ChevronRight, ArrowLeft, RotateCcw, Search, X, Phone } from 'lucide-react';
import { Button, Card, EmptyState, PageTransition } from '../../../components/ui';
import { apiGet } from '../../../lib/api';
import { renderAnswer } from '../../../components/support/renderAnswer';
import './support.css';

// Flatten the tree into searchable leaves (options that carry an answer),
// keeping the chain of labels that leads to each one as context.
function collectLeaves(node, trail, out) {
  if (!node?.options) return;
  for (const opt of node.options) {
    if (opt.response) {
      out.push({ label: opt.label, response: opt.response, trail });
    }
    if (opt.nextNode) {
      collectLeaves(opt.nextNode, [...trail, opt.label], out);
    }
  }
}

export default function SupportPage({ portal = 'member' }) {
  const [tree, setTree] = useState(null);
  const [phone, setPhone] = useState(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(false);

  // Guided-flow navigation: a stack of visited nodes + a selected leaf answer.
  const [stack, setStack] = useState([]); // nodes above the current one
  const [current, setCurrent] = useState(null);
  const [answer, setAnswer] = useState(null); // { label, response }
  const [query, setQuery] = useState('');

  const load = useCallback(async () => {
    setLoading(true);
    setError(false);
    try {
      const data = await apiGet(`/api/${portal}/support`);
      setTree(data?.tree ?? null);
      setPhone(data?.phone ?? null);
      setCurrent(data?.tree ?? null);
      setStack([]);
      setAnswer(null);
    } catch {
      setError(true);
    } finally {
      setLoading(false);
    }
  }, [portal]);

  useEffect(() => { load(); }, [load]);

  const leaves = useMemo(() => {
    const out = [];
    collectLeaves(tree, [], out);
    return out;
  }, [tree]);

  const results = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return null;
    const plain = (s) => (s || '').replace(/<[^>]*>/g, ' ').toLowerCase();
    return leaves.filter((l) => plain(l.label).includes(q) || plain(l.response).includes(q));
  }, [leaves, query]);

  function choose(option) {
    if (option.response) {
      setAnswer({ label: option.label, response: option.response });
    } else if (option.nextNode) {
      setStack((s) => [...s, current]);
      setCurrent(option.nextNode);
      setAnswer(null);
    }
  }

  function back() {
    if (answer) { setAnswer(null); return; }
    setStack((s) => {
      if (s.length === 0) return s;
      const next = [...s];
      setCurrent(next.pop());
      return next;
    });
  }

  function restart() {
    setStack([]);
    setCurrent(tree);
    setAnswer(null);
  }

  function openLeaf(leaf) {
    setQuery('');
    setAnswer({ label: leaf.label, response: leaf.response });
    setStack([]);
    setCurrent(tree);
  }

  const canGoBack = answer != null || stack.length > 0;

  return (
    <PageTransition>
      <div className="support-stack">
        <div className="support-search">
          <Search size={16} className="support-search__icon" aria-hidden="true" />
          <input
            type="search"
            className="support-search__input"
            placeholder="Search help topics…"
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            aria-label="Search help topics"
          />
          {query && (
            <button type="button" className="support-search__clear" aria-label="Clear search" onClick={() => setQuery('')}>
              <X size={15} aria-hidden="true" />
            </button>
          )}
        </div>

        <Card padding={false}>
          {loading ? (
            <div className="support-skeletons">
              {[0, 1, 2, 3].map((i) => <div key={i} className="support-skeleton" />)}
            </div>
          ) : error ? (
            <div className="support-state">
              <EmptyState
                icon={AlertCircle}
                title="Couldn’t load help"
                message="Something went wrong while loading the help topics."
                action={<Button variant="secondary" size="sm" icon={RefreshCw} onClick={load}>Retry</Button>}
              />
            </div>
          ) : results ? (
            results.length === 0 ? (
              <div className="support-state">
                <EmptyState icon={Search} title="No matching topics" message={`Nothing matched “${query}”. Try different words.`} />
              </div>
            ) : (
              <div className="support-results">
                {results.map((leaf, i) => (
                  <button key={i} type="button" className="support-result" onClick={() => openLeaf(leaf)}>
                    <span className="support-result__label">{leaf.label}</span>
                    {leaf.trail.length > 0 && <span className="support-result__trail">{leaf.trail.join(' › ')}</span>}
                    <ChevronRight size={16} aria-hidden="true" className="support-result__chev" />
                  </button>
                ))}
              </div>
            )
          ) : (
            <div className="support-flow">
              {canGoBack && (
                <div className="support-flow__nav">
                  <button type="button" className="support-flow__navbtn" onClick={back}>
                    <ArrowLeft size={15} aria-hidden="true" /> Back
                  </button>
                  <button type="button" className="support-flow__navbtn" onClick={restart}>
                    <RotateCcw size={15} aria-hidden="true" /> Start over
                  </button>
                </div>
              )}

              {answer ? (
                <div className="support-answer">
                  <h3 className="support-answer__q">{answer.label}</h3>
                  <div className="support-answer__body">{renderAnswer(answer.response)}</div>
                </div>
              ) : (
                <>
                  <h3 className="support-flow__q">{renderAnswer(current?.question) || 'How can we help?'}</h3>
                  <div className="support-options">
                    {(current?.options ?? []).map((opt, i) => (
                      <button key={i} type="button" className="support-option" onClick={() => choose(opt)}>
                        <span>{opt.label}</span>
                        <ChevronRight size={16} aria-hidden="true" />
                      </button>
                    ))}
                  </div>
                </>
              )}
            </div>
          )}
        </Card>

        {phone && (
          <Card className="support-contact">
            <div className="support-contact__row">
              <span className="support-contact__icon" aria-hidden="true"><Phone size={18} /></span>
              <div>
                <div className="support-contact__title">Still need help?</div>
                <div className="support-contact__text">
                  Call Sri Lanka Customs on <a href={`tel:${phone.replace(/\s/g, '')}`}>{phone}</a>.
                </div>
              </div>
            </div>
          </Card>
        )}
      </div>
    </PageTransition>
  );
}
