"""Deepfall office helpers for what python-docx and python-pptx leave out, and a bounded read-back; import, don't run."""
import os, re
from docx.oxml import OxmlElement, parse_xml
from docx.oxml.ns import nsdecls, qn
from docx.text.paragraph import Paragraph


def _el(tag, **attrs):
    e = OxmlElement('w:' + tag)
    for k, v in attrs.items(): e.set(qn('w:' + k), str(v))
    return e


def insert_after(par, *texts):
    """Insert paragraphs right after `par`, in order, with its style; returns them."""
    out = []
    for t in texts:
        (out[-1] if out else par)._p.addnext(_el('p'))
        p = Paragraph((out[-1] if out else par)._p.getnext(), par._parent)
        p.style = par.style; p.add_run(t); out.append(p)
    return out


def _numbering(doc):
    try: return doc.part.numbering_part.element
    except (KeyError, NotImplementedError):  # a file that never had a list carries no numbering.xml
        from docx.opc.constants import CONTENT_TYPE, RELATIONSHIP_TYPE
        from docx.opc.packuri import PackURI
        from docx.parts.numbering import NumberingPart
        part = NumberingPart(PackURI('/word/numbering.xml'), CONTENT_TYPE.WML_NUMBERING, parse_xml('<w:numbering %s/>' % nsdecls('w')), doc.part.package)
        doc.part.relate_to(part, RELATIONSHIP_TYPE.NUMBERING)
        return part.element


def set_list(doc, pars, ordered=True):
    """Make `pars` one fresh list that starts at 1 (1. 2. 3. or bullets)."""
    numbering = _numbering(doc)
    nid = 1 + max([int(x) for x in numbering.xpath('//w:abstractNum/@w:abstractNumId | //w:num/@w:numId')] or [0])
    lvl = _el('lvl', ilvl=0)
    for tag, val in (('start', 1), ('numFmt', 'decimal' if ordered else 'bullet'), ('lvlText', '%1.' if ordered else '•')):
        lvl.append(_el(tag, val=val))
    ppr = _el('pPr'); ppr.append(_el('ind', left=420, hanging=420)); lvl.append(ppr)
    absn = _el('abstractNum', abstractNumId=nid); absn.append(lvl)
    first = numbering.find(qn('w:num'))
    first.addprevious(absn) if first is not None else numbering.append(absn)  # schema: abstractNum before num
    num = _el('num', numId=nid); num.append(_el('abstractNumId', val=nid)); numbering.append(num)
    for p in pars:
        p_pr = p._p.get_or_add_pPr()
        for old in p_pr.findall(qn('w:numPr')): p_pr.remove(old)
        n = _el('numPr'); n.append(_el('ilvl', val=0)); n.append(_el('numId', val=nid))
        p_pr.insert(1 if p_pr.find(qn('w:pStyle')) is not None else 0, n)


def move_slide(prs, src, dst):
    """Move slide `src` of python-pptx's `prs` to position `dst` (both from 1), keeping the slide and its links."""
    ids = prs.slides._sldIdLst
    if not (0 < src <= len(ids) and 0 < dst <= len(ids)): raise IndexError(f'Slide positions must be between 1 and {len(ids)}: {src} -> {dst}')
    if src != dst: el = ids[src - 1]; ids.remove(el); ids.insert(dst - 1, el)


def replace(par, pattern, repl):
    """Replace `pattern` (text or compiled regex) by `repl` across the runs of the one Word paragraph `par`, keeping what is
    around each match; returns (count, skipped), skipping untouched a paragraph with a field, picture, link or revision."""
    runs = par._p.findall(qn('w:r')); ts = [t for r in runs for t in r.findall(qn('w:t'))]; plain = 'pPr r proofErr bookmarkStart bookmarkEnd rPr t lastRenderedPageBreak'
    if any(c.tag not in {qn('w:' + x) for x in plain.split()} for c in [*par._p, *(c for r in runs for c in r)]): return 0, True
    ms = [m for m in re.finditer(pattern if isinstance(pattern, re.Pattern) else re.escape(pattern), ''.join(t.text or '' for t in ts)) if m.end() > m.start()]
    for m in reversed(ms):
        pos = 0
        for t in ts:
            s, e = pos, pos + len(t.text or ''); pos = e
            if s < m.end() and e > m.start():
                t.text = t.text[:max(m.start() - s, 0)] + (repl if s <= m.start() else '') + t.text[min(m.end(), e) - s:]
                t.set(qn('xml:space'), 'preserve')
    return len(ms), False


def show(path, sheet=None, area=None, limit=60):
    """Print what is on disk now in at most `limit` lines: path, kind and counts; docx paragraphs with bold/numbering/style, pptx slides
    with font sizes (inherited if unset), pictures and notes, the xlsx `sheet` or `area` ('A1:D20') with formulas, pdf orientations."""
    path = os.path.abspath(str(path)); kind = path.lower().rsplit('.', 1)[-1]; out = []
    try:
        if kind == 'pptx':
            import pptx
            slides = pptx.Presentation(path).slides; head = f'pptx: {len(slides)} slides'
            for i, s in enumerate(slides, 1):
                texts = [f"{x.text_frame.text[:40]} ({'/'.join(sorted({f'{r.font.size.pt:g}' if r.font.size else 'inherited' for p in x.text_frame.paragraphs for r in p.runs})) or 'inherited'})" for x in s.shapes if x.has_text_frame and x.text_frame.text.strip()]
                out.append(f'{i} id{s.slide_id} {texts} images {sum(x.shape_type == 13 for x in s.shapes)}' + (f' notes {s.notes_slide.notes_text_frame.text[:40]}' if s.has_notes_slide and s.notes_slide.notes_text_frame else ''))
        elif kind == 'docx':
            import docx
            doc = docx.Document(path); ps = doc.paragraphs
            foot = {w for pt in doc.part.package.iter_parts() if 'footer' in str(pt.partname) for x in pt.element.xpath('.//w:instrText/text() | .//w:fldSimple/@w:instr') for w in x.split()[:1]}
            head = f'docx: {len(ps)} paragraphs, {len(doc.tables)} tables, {len(doc.inline_shapes)} images; footer fields {sorted(foot) or "none"}'
            for i, p in enumerate(ps):
                listed = p._p.find('.//' + qn('w:numId')) is not None or p.style.element.find('.//' + qn('w:numId')) is not None
                runs = [r for r in p.runs if r.text.strip()]
                bold = bool(runs) and all(r.bold or (r.bold is None and p.style.font.bold) for r in runs)
                out.append(f'{i} ' + '[numbered] ' * listed + '[bold] ' * bold + f'[{p.style.name}] ' * (p.style.name != 'Normal') + p.text)
        elif kind == 'pdf':
            from pypdf import PdfReader
            pages = PdfReader(path).pages; head = f'pdf: {len(pages)} pages'
            out = [f"{i} {'landscape' if (p.cropbox.width > p.cropbox.height) != (p.rotation % 180 == 90) else 'portrait'}, rotation {p.rotation}" for i, p in enumerate(pages, 1)]
        else:
            import openpyxl
            f, v = (openpyxl.load_workbook(path, data_only=d) for d in (False, True))
            ws = f[sheet] if sheet else f.active; head = f'xlsx sheets {f.sheetnames}; below is 「{ws.title}」 {area or ws.dimensions}; after each formula is its last-saved value (not recalculated)'
            left, top, right, bottom = openpyxl.utils.cell.range_boundaries(area) if area else (None,) * 4
            for row, vals in zip(*(w[ws.title].iter_rows(top, bottom, left, right) for w in (f, v))):
                out.append(f'{row[0].row} ' + str([c.value if not str(c.value).startswith('=') else f'{c.value}' + (f' (value {x.value})' if x.value is not None else '') for c, x in zip(row, vals)]))
    except Exception as e: return print(path, 'read failed:', repr(e))
    print(f'{path} {head}', *[x[:160] + '…' * (len(x) > 160) for x in out[:limit]], *[f'… {len(out) - limit} more lines not shown; increase limit or specify an area'] * (len(out) > limit), sep='\n')
