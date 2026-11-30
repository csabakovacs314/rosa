#!/usr/bin/env python3
"""ROSA 0.16.0: languages.

  python3 tools/i18n.py xaml        marks the texts of every view for translation (idempotent):
                                    fixed texts become {l:T '...'}, texts from bindings get Converter={x:Static l:Tr.Ui},
                                    StringFormat texts become Converter={x:Static l:Tr.Format}, ConverterParameter='...'
  python3 tools/i18n.py keys        lists every English text of the views and the code (tools/i18n-keys.json)
  python3 tools/i18n.py missing     the keys that src/Rosa.Core/Text/spanish.json does not translate yet

English is the key. Texts the code builds at run time ($"Plant {n} named {x}.", "a" + b + "c") become keys with
numbered places ("Plant {0} named {1}."); Rosa.Core.Text.L matches them against the finished text.
"""
import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, 'src')
VIEWS = [os.path.join(SRC, 'Rosa.Desktop', 'Views'), os.path.join(SRC, 'Rosa.Desktop')]
TABLE = os.path.join(SRC, 'Rosa.Core', 'Text', 'spanish.json')
KEYS = os.path.join(ROOT, 'tools', 'i18n-keys.json')

TEXT_ATTRS = {'Text', 'Content', 'Header', 'Watermark', 'ToolTip.Tip', 'PlaceholderText', 'AutomationProperties.Name',
              'AutomationProperties.HelpText', 'Title', 'OnContent', 'OffContent'}
INPUTS = {'TextBox', 'AutoCompleteBox', 'NumericUpDown', 'MaskedTextBox', 'CalendarDatePicker', 'DatePicker'}
NS = 'xmlns:l="using:Rosa.Desktop.Loc"'


def letters(s):
    return sum(1 for c in s if c.isalpha())


def tags(text):
    """Start tags with their position: (start, end, name, attrs list of (name, value, vstart, vend))."""
    i = 0
    n = len(text)
    while True:
        i = text.find('<', i)
        if i < 0 or i + 1 >= n:
            return
        if text[i + 1] in '/!?':
            if text.startswith('<!--', i):
                j = text.find('-->', i)
                i = n if j < 0 else j + 3
            else:
                i += 1
            continue
        m = re.match(r'<([A-Za-z_][\w.:]*)', text[i:])
        if not m:
            i += 1
            continue
        name = m.group(1)
        j = i + m.end()
        attrs = []
        while j < n:
            while j < n and text[j].isspace():
                j += 1
            if text[j] == '>' or text.startswith('/>', j):
                end = j + (1 if text[j] == '>' else 2)
                break
            am = re.match(r'([\w.:\-]+)\s*=\s*(["\'])', text[j:])
            if not am:
                j += 1
                continue
            q = am.group(2)
            vs = j + am.end()
            ve = text.find(q, vs)
            attrs.append((am.group(1), text[vs:ve], vs, ve))
            j = ve + 1
        else:
            return
        yield i, end, name, attrs
        i = end


def convert_binding(value):
    """A binding of a shown text: through the translation converter. None when it should stay."""
    inner = value.strip()
    if not re.match(r'^\{(Binding|CompiledBinding|ReflectionBinding)\b', inner) or 'Converter=' in inner:
        return None
    if re.search(r'Mode\s*=\s*(TwoWay|OneWayToSource)', inner):
        return None
    sf = re.search(r",\s*StringFormat\s*=\s*('([^']*)'|[^,}]+)", inner)
    if sf:
        fmt = sf.group(2) if sf.group(2) is not None else sf.group(1)
        visible = re.sub(r'\{[^}]*\}', '', fmt)
        if letters(visible) < 2:
            return None
        if fmt.startswith('{}'):
            fmt = fmt[2:]
        rest = inner[:sf.start()] + inner[sf.end():]
        fmt = fmt.replace("'", '’')
        return rest[:-1] + ", Converter={x:Static l:Tr.Format}, ConverterParameter='" + ('{}' if fmt.startswith('{') else '') + fmt + "'}"
    return inner[:-1] + ', Converter={x:Static l:Tr.Ui}}'


def convert_xaml(path):
    text = open(path, encoding='utf-8').read()
    edits = []
    for _, _, name, attrs in tags(text):
        local = name.split(':')[-1]
        for an, av, vs, ve in attrs:
            if an == 'Binding' and local.startswith('DataGrid') and local.endswith('Column'):
                new = convert_binding(av)
                if new and 'StringFormat' not in av:
                    edits.append((vs, ve, new))
                continue
            if an not in TEXT_ATTRS:
                continue
            if an == 'Text' and local in INPUTS:
                continue
            if av.startswith('{'):
                if av.startswith('{l:T '):
                    continue
                new = convert_binding(av)
                if new:
                    edits.append((vs, ve, new))
                continue
            # texts in both languages ("Language · Idioma") stay as they are
            if letters(av) < 2 or '{' in av or '}' in av or '·' in av:
                continue
            edits.append((vs, ve, "{l:T '" + av.replace("'", '’') + "'}"))
    if not edits:
        return 0
    for vs, ve, new in sorted(edits, reverse=True):
        text = text[:vs] + new + text[ve:]
    if NS not in text:
        m = re.search(r'<[A-Za-z][\w.:]*\s', text[text.find('<', text.find('?>') + 1 if text.startswith('<?') else 0):])
        root = text.find('xmlns="https://github.com/avaloniaui"')
        text = text[:root] + NS + '\n             ' + text[root:]
    open(path, 'w', encoding='utf-8').write(text)
    return len(edits)


def xaml():
    total = 0
    for d in VIEWS:
        for f in sorted(os.listdir(d)):
            if f.endswith('.axaml'):
                n = convert_xaml(os.path.join(d, f))
                if n:
                    print(f'{n:5} {f}')
                total += n
    print(f'{total} texts marked')


# ----- keys from the code -----

class Lit:
    """A string literal of C#: its text as shown, with interpolations as numbered places."""
    def __init__(self, start, end, template, nested):
        self.start, self.end, self.template, self.nested = start, end, template, nested


def scan(code):
    """All string literals of a C# file (comments skipped), with the literals nested in interpolations."""
    out = []
    i = 0
    n = len(code)
    while i < n:
        c = code[i]
        if code.startswith('//', i):
            j = code.find('\n', i)
            i = n if j < 0 else j
            continue
        if code.startswith('/*', i):
            j = code.find('*/', i)
            i = n if j < 0 else j + 2
            continue
        if c == "'" :
            # a char literal
            j = i + 1
            if j < n and code[j] == '\\':
                j += 2
            else:
                j += 1
            if j < n and code[j] == "'":
                i = j + 1
                continue
            i += 1
            continue
        m = re.match(r'(\$+@?|@\$+|@)?("""|")', code[i:])
        if m and (m.group(1) or c == '"'):
            lit, i = read_literal(code, i, m)
            if lit:
                out.append(lit)
                out.extend(lit.nested)
            continue
        i += 1
    return out


def read_literal(code, i, m):
    pre = m.group(1) or ''
    quote = m.group(2)
    interp = '$' in pre
    verbatim = '@' in pre
    j = i + m.end()
    n = len(code)
    parts = []
    nested = []
    places = 0
    buf = []
    if quote == '"""':
        k = code.find('"""', j)
        k = n if k < 0 else k
        body = code[j:k]
        if interp:
            body = re.sub(r'\{[^{}]*\}', lambda mm: '{%d}' % 0, body)
        return Lit(i, k + 3, body.strip(), []), k + 3
    while j < n:
        ch = code[j]
        if ch == '"':
            if verbatim and code.startswith('""', j):
                buf.append('"')
                j += 2
                continue
            j += 1
            break
        if ch == '\\' and not verbatim:
            nx = code[j + 1] if j + 1 < n else ''
            buf.append({'n': '\n', 't': '\t', '"': '"', '\\': '\\', 'r': '', '0': ''}.get(nx, '\\' + nx))
            if nx == 'u':
                buf[-1] = chr(int(code[j + 2:j + 6], 16))
                j += 6
                continue
            j += 2
            continue
        if ch == '\n' and not verbatim:
            break
        if interp and ch == '{':
            if code.startswith('{{', j):
                buf.append('{')
                j += 2
                continue
            # an expression up to the matching brace; strings inside it are literals of their own
            depth = 1
            k = j + 1
            while k < n and depth:
                ck = code[k]
                mm = re.match(r'(\$+@?|@\$+|@)?(")', code[k:])
                if mm and (mm.group(1) or ck == '"'):
                    inner, k = read_literal(code, k, mm)
                    if inner:
                        nested.append(inner)
                        nested.extend(inner.nested)
                    continue
                if ck == "'":
                    k += 3 if code[k + 1] != '\\' else 4
                    continue
                if ck in '({[':
                    depth += 1
                elif ck in ')}]':
                    depth -= 1
                k += 1
            buf.append('{%d}' % places)
            places += 1
            j = k
            continue
        if interp and ch == '}' and code.startswith('}}', j):
            buf.append('}')
            j += 2
            continue
        buf.append(ch)
        j += 1
    return Lit(i, j, ''.join(buf), nested), j


DATEFMT = re.compile(r"^[dMyHhmsftzK\s,.:'/\-()]+$")
SQL = re.compile(r'^(SELECT|INSERT|UPDATE|DELETE|CREATE|ALTER|PRAGMA|DROP|WITH)\b')
NOT_UI = re.compile(r'''^https?://|^[\w.\-/\\]+\.(jpg|jpeg|png|gz|db|json|txt|csv|xlsx|pdf|svg|zip|exe|dll|onnx|tsv|kmz|kml|html|md|bin|heic|gpx)$|^[A-Za-z_][\w]*(\.[\w]+)+$|^\W*$''', re.I)


def ui_like(s):
    t = s.strip()
    if letters(t) < 2 or SQL.match(t) or NOT_UI.search(t) or DATEFMT.match(t):
        return False
    if '\\d' in t or '</' in t or re.match(r'^[NFCPX]\d?$', t) or t.startswith('<') or 'CultureInfo' in t or re.search(r'\b(var|new|return)\b.*[;=]', t):
        return False
    visible = re.sub(r'\{\d+\}', '', t)
    if letters(visible) < 2:
        return False
    if ' ' not in t:
        # single words: a capital and then lower case ("Use", "Leaf"), not identifiers (camelCase, snake_case, ALLCAPS)
        if not re.match(r'^[A-Z][a-zà-ÿ]+[.:…]*$', visible.strip()) and not re.match(r'^[A-Z][a-z]+ ?\(\w+\.?\)$', t):
            return False
    return True


def chains(code, lits):
    """"a" + x + "b": the text as shown, with the expressions between the literals as places."""
    found = []
    k = 0
    while k < len(lits):
        parts = [lits[k].template]
        cur = lits[k]
        j = k
        while True:
            plus = re.match(r'\s*\+\s*', code[cur.end:])
            if not plus:
                break
            pos = cur.end + plus.end()
            if j + 1 < len(lits) and lits[j + 1].start == pos:
                j += 1
                cur = lits[j]
                parts.append(cur.template)
                continue
            # an expression up to the next + at depth 0 that is followed by a literal
            depth = 0
            p = pos
            while p < len(code):
                ch = code[p]
                if ch in '([{':
                    depth += 1
                elif ch in ')]}':
                    if depth == 0:
                        break
                    depth -= 1
                elif depth == 0 and (ch in ',;+?' or ch == '"' or code.startswith('$"', p)):
                    break
                p += 1
            if p >= len(code) or code[p] != '+':
                parts.append(None)
                break
            nxt = re.match(r'\s*\+\s*', code[p:])
            q = p + nxt.end()
            idx = next((x for x in range(j + 1, min(j + 40, len(lits))) if lits[x].start == q), None)
            parts.append(None)
            if idx is None:
                break
            j = idx
            cur = lits[j]
            parts.append(cur.template)
        if len(parts) > 1:
            out = []
            n = 0
            for p in parts:
                if p is None:
                    out.append('{%d}' % n)
                    n += 1
                else:
                    cnt = len(re.findall(r'\{(\d+)\}', p))
                    out.append(re.sub(r'\{(\d+)\}', lambda mm, b=n: '{%d}' % (int(mm.group(1)) + b), p))
                    n += cnt
            t = ''.join(out)
            while t.endswith('{%d}' % (n - 1)) and n > 0 and False:
                pass
            found.append(t)
        k = j + 1
    return found


def keys():
    found = {}

    def add(s, where):
        if ui_like(s):
            found.setdefault(s, where)

    skip_dirs = {'bin', 'obj'}
    skip_files = {'SelfTest.cs', 'Evaluate.cs', 'EvaluateLibrary.cs', 'Program.cs', 'L.cs'}
    for base, dirs, files in os.walk(SRC):
        dirs[:] = [d for d in dirs if d not in skip_dirs]
        for f in files:
            p = os.path.join(base, f)
            rel = os.path.relpath(p, ROOT)
            if f.endswith('.cs') and f not in skip_files:
                code = open(p, encoding='utf-8').read()
                # no comments: /// and // lines
                lits = [x for x in scan(code)]
                top = sorted([x for x in lits], key=lambda x: x.start)
                for x in lits:
                    add(x.template, rel)
                for c in chains(code, top):
                    add(c, rel)
            elif f.endswith('.axaml'):
                x = open(p, encoding='utf-8').read()
                for m in re.finditer(r"\{l:T '([^']*)'\}", x):
                    add(m.group(1).replace('&amp;', '&').replace('&lt;', '<').replace('&gt;', '>').replace('&#x0a;', '\n').replace('&#10;', '\n').replace('&quot;', '"'), rel)
                for m in re.finditer(r"ConverterParameter='([^']*)'", x):
                    v = m.group(1)
                    add(v[2:] if v.startswith('{}') else v, rel)
    # pieces of a longer text put together with + (a line ending in a space, or starting in lower case) are never
    # shown alone: the whole text is the key
    by_file = {}
    for k, f in found.items():
        by_file.setdefault(f, []).append(k)
    for f, ks in by_file.items():
        for k in ks:
            if (k.endswith(' ') or k[:1].islower()) and any(k != o and k in o for o in ks):
                del found[k]
    json.dump(found, open(KEYS, 'w', encoding='utf-8'), ensure_ascii=False, indent=0, sort_keys=True)
    print(f'{len(found)} keys in {KEYS}')
    return found


def missing():
    found = keys()
    table = json.load(open(TABLE, encoding='utf-8')) if os.path.exists(TABLE) else {}
    miss = [k for k in found if k not in table]
    print(f'{len(miss)} without a translation')
    return miss


if __name__ == '__main__':
    cmd = sys.argv[1] if len(sys.argv) > 1 else 'missing'
    {'xaml': xaml, 'keys': keys, 'missing': missing}[cmd]()
