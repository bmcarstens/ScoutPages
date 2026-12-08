/**
 * Pasted formatted text (from a web page, Word, Google Docs, an email…) as the Markdown the editor supports: bold,
 * italic, links, headings, bulleted and numbered lists (nested too), quotes, code and line breaks. Everything else
 * (fonts, colors, sizes, images, layout) is dropped; table rows become lines with their cells separated by "|".
 */
type Ctx = { bold: boolean; italic: boolean };

const SKIP = new Set(['script', 'style', 'head', 'meta', 'title', 'link', 'img', 'svg', 'button', 'input', 'select', 'textarea',
  'noscript', 'template', 'iframe', 'object', 'video', 'audio', 'canvas']);
const BLOCK = new Set(['p', 'div', 'section', 'article', 'header', 'footer', 'main', 'aside', 'nav', 'table', 'tbody', 'thead',
  'tfoot', 'dl', 'dt', 'dd', 'figure', 'figcaption', 'address', 'center']);

const BOLD_STYLE = /font-weight\s*:\s*(bold|bolder|[6-9]00)/i, NOT_BOLD = /font-weight\s*:\s*(normal|lighter|[1-5]00)/i;
const ITALIC_STYLE = /font-style\s*:\s*(italic|oblique)/i, NOT_ITALIC = /font-style\s*:\s*normal/i;

/** Lines without trailing spaces, without the single space left at a line's start by collapsed whitespace, no more than one blank line. */
function tidy(s: string): string {
  return s.split('\n').map(l => l.replace(/\s+$/, '').replace(/^ (?=\S)/, '')).join('\n')
    .replace(/\n{3,}/g, '\n\n').replace(/^\n+|\n+$/g, '');
}

const oneLine = (s: string) => s.replace(/\s*\n\s*/g, ' ').trim();

/** Puts a marker around text, keeping its outer spaces outside ("** bold **" isn't Markdown). */
function mark(s: string, m: string): string {
  if (!s.trim() || s.includes('\n\n')) return s;
  const lead = s.match(/^\s*/)![0], trail = s.match(/\s*$/)![0];
  return lead + m + s.trim() + m + trail;
}

function list(el: Element, c: Ctx): string {
  const ordered = el.tagName.toLowerCase() === 'ol';
  let n = Number(el.getAttribute('start')) || 1;
  const lines: string[] = [];
  for (const child of Array.from(el.children)) {
    const tag = child.tagName.toLowerCase();
    if (tag === 'ul' || tag === 'ol') { // a nested list directly inside the list
      lines.push(tidy(list(child, c)).split('\n').map(l => '  ' + l).join('\n'));
      continue;
    }
    if (tag !== 'li') continue;
    const marker = ordered ? `${n++}. ` : '- ';
    const pad = ' '.repeat(marker.length);
    const body = tidy(Array.from(child.childNodes).map(k => conv(k, c)).join('')).split('\n').filter(l => l.trim());
    if (body.length) lines.push(marker + body.map((l, i) => (i ? pad + l : l)).join('\n'));
  }
  return lines.length ? `\n\n${lines.join('\n')}\n\n` : '';
}

function conv(n: Node, c: Ctx): string {
  if (n.nodeType === Node.TEXT_NODE) {
    const raw = n.textContent ?? '';
    if (!raw.trim() && raw.includes('\n')) return ''; // the HTML's own indentation between tags
    return raw.replace(/[\s ]+/g, ' ').replace(/([\\*_`])/g, '\\$1');
  }
  if (n.nodeType !== Node.ELEMENT_NODE) return '';
  const el = n as HTMLElement;
  const tag = el.tagName.toLowerCase();
  if (SKIP.has(tag)) return '';
  const style = el.getAttribute('style') ?? '';
  if (/mso-list\s*:\s*ignore/i.test(style)) return ''; // Word's bullet characters (see the list paragraphs below)
  const kids = (cc: Ctx = c) => Array.from(el.childNodes).map(k => conv(k, cc)).join('');

  switch (tag) {
    case 'br': return '\n';
    case 'hr': return '\n\n---\n\n';
    case 'h1': case 'h2': case 'h3': case 'h4': case 'h5': case 'h6': {
      const t = oneLine(kids({ bold: true, italic: c.italic }));
      return t ? `\n\n${'#'.repeat(Math.min(3, Number(tag[1])))} ${t}\n\n` : '';
    }
    case 'ul': case 'ol': return list(el, c);
    case 'li': return `- ${oneLine(kids())}\n`; // outside a list
    case 'blockquote': {
      const t = tidy(kids());
      return t ? `\n\n${t.split('\n').map(l => '> ' + l).join('\n')}\n\n` : '';
    }
    case 'pre': {
      const t = (el.textContent ?? '').replace(/\n$/, '');
      return t.trim() ? '\n\n```\n' + t + '\n```\n\n' : '';
    }
    case 'code': return el.closest('pre') ? kids() : (el.textContent?.trim() ? '`' + (el.textContent ?? '').replace(/`/g, '') + '`' : '');
    case 'a': {
      const href = (el.getAttribute('href') ?? '').trim();
      const t = oneLine(kids());
      if (!/^(https?:|mailto:)/i.test(href) || !t) return kids();
      return t === href ? href : `[${t}](${href.replace(/ /g, '%20').replace(/\)/g, '%29')})`;
    }
    case 'tr': {
      const cells = Array.from(el.children).filter(x => /^t[dh]$/i.test(x.tagName)).map(x => oneLine(conv(x, c))).filter(Boolean);
      return cells.length ? `${cells.join(' | ')}\n` : ''; // one line per row: no blank line between them
    }
    case 'p': {
      // Word pastes list items as paragraphs: keep them as list items (numbered when Word numbered them).
      if (/MsoList/i.test(el.className)) {
        const num = Array.from(el.querySelectorAll('span')).find(s => /mso-list\s*:\s*ignore/i.test(s.getAttribute('style') ?? ''))
          ?.textContent?.replace(/[\s ]+/g, '') ?? '';
        const marker = /^\d+[.)]$/.test(num) ? num.replace(')', '.') + ' ' : '- ';
        const t = oneLine(kids());
        return t ? `${marker}${t}\n` : ''; // consecutive items stay one list
      }
      return `\n\n${kids()}\n\n`;
    }
  }
  if (BLOCK.has(tag)) return `\n\n${kids()}\n\n`;

  // Inline: bold and italic from the tag or its style (Google Docs wraps everything in a <b> that isn't bold).
  const bold = !c.bold && (tag === 'b' || tag === 'strong' || BOLD_STYLE.test(style)) && !NOT_BOLD.test(style);
  const italic = !c.italic && (tag === 'i' || tag === 'em' || ITALIC_STYLE.test(style)) && !NOT_ITALIC.test(style);
  let inner = kids({ bold: c.bold || bold, italic: c.italic || italic });
  if (italic) inner = mark(inner, '*');
  if (bold) inner = mark(inner, '**');
  return inner;
}

/** Markdown for pasted HTML; empty when there's nothing in it. */
export function htmlToMarkdown(html: string): string {
  const doc = new DOMParser().parseFromString(html, 'text/html');
  return tidy(conv(doc.body, { bold: false, italic: false }));
}
