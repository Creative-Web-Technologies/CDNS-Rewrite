// Renders a support answer/question string to safe React nodes.
//
// Allowed tags become real elements: block <ul>/<ol>/<li>/<p> and inline
// <br>, <b>/<strong>, <i>/<em>. Attributes are always stripped. Every other
// tag (e.g. the legacy <a> ticket links) is dropped and its text is kept as
// plain text. Nothing is ever injected as raw HTML, so there is no
// dangerouslySetInnerHTML and no way for markup in the JSON to execute.

const BLOCK = { ul: 'ul', ol: 'ol', li: 'li', p: 'p' };
const INLINE = { b: 'strong', strong: 'strong', i: 'i', em: 'i' };
const ALLOWED = { ...BLOCK, ...INLINE };

export function renderAnswer(text) {
  if (!text) return null;

  // Build a lightweight node tree, then map it to React elements.
  const root = { tag: null, children: [] };
  const stack = [root];
  const top = () => stack[stack.length - 1];

  const tagRe = /<\s*(\/?)([a-zA-Z0-9]+)[^>]*>/g;
  let last = 0;
  let match;

  const pushText = (str) => { if (str) top().children.push(str); };

  while ((match = tagRe.exec(text)) !== null) {
    pushText(text.slice(last, match.index));
    last = tagRe.lastIndex;

    const closing = match[1] === '/';
    const name = match[2].toLowerCase();

    if (name === 'br') {
      top().children.push({ tag: 'br', children: [] });
      continue;
    }

    const mapped = ALLOWED[name];
    if (!mapped) continue; // drop unknown tag; its text is kept by pushText

    if (closing) {
      // Lenient close: unwind to the nearest matching open element.
      for (let i = stack.length - 1; i > 0; i--) {
        if (stack[i].tag === mapped) { stack.length = i; break; }
      }
    } else {
      const node = { tag: mapped, children: [] };
      top().children.push(node);
      stack.push(node);
    }
  }
  pushText(text.slice(last));

  const toReact = (nodes) => nodes.map((n, i) => {
    if (typeof n === 'string') return n;
    if (n.tag === 'br') return <br key={i} />;
    const Tag = n.tag;
    return <Tag key={i}>{toReact(n.children)}</Tag>;
  });

  return toReact(root.children);
}
