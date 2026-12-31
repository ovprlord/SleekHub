#!/usr/bin/env python3
"""Lists the English texts SleekHub can show, taken from its source. Usage: texts.py <src folder>
Changing parts become {0}, {1}; {n} is a number. Log lines, keys and other things nobody sees are left out as far as that can be told."""
import glob, re, sys
root = sys.argv[1]
skip = ('/obj/', '/bin/', 'OwnFolder')
found = {}
def add(t, where):
    t = t.strip()
    if len(t) < 2 or not re.search(r'[A-Za-z]{2}', t): return
    found.setdefault(t, where)
for f in sorted(glob.glob(root + '/**/*.xaml', recursive=True)):
    if any(s in f for s in skip): continue
    s = open(f, encoding='utf-8-sig').read()
    for a, v in re.findall(r'\b(Text|Content|ToolTip|Title|Header|Subtitle|c:Ui\.Hint|AutomationProperties\.Name|FallbackValue|TargetNullValue)="([^"{][^"]*)"', s): add(v.replace('&#x0a;', '\\n').replace('&amp;', '&').replace('&quot;', '"'), 'x')
    for v in re.findall(r'Property="(?:Text|Content|ToolTip)" Value="([^"{][^"]*)"', s): add(v, 'x')
    for v in re.findall(r"StringFormat=(?:\{\}|')?([^}']*\{0[^}]*\}[^}',]*)", s): add(re.sub(r'\{0[^}]*\}', '{0}', v), 'x')

def strings(s):
    """Yields (text, interpolated) for every string literal, nested ones too."""
    i = 0
    while i < len(s):
        c = s[i]
        if s.startswith('//', i): i = s.find('\n', i); i = len(s) if i < 0 else i; continue
        if c == "'":
            m = re.compile(r"'(?:\\.[^']*|[^'\\])'").match(s, i); i = m.end() if m else i + 1; continue
        if s.startswith('"""', i):
            e = s.find('"""', i + 3); i = e + 3 if e > 0 else len(s); continue
        m = re.compile(r'(\$@|@\$|\$|@)?"').match(s, i)
        if not m: i += 1; continue
        pre = m[1] or ''; i = m.end(); out = ''; inner = []
        while i < len(s) and s[i] != '"':
            if s[i] == '\\' and '@' not in pre:
                e = s[i + 1]; out += {'n': '\\n', '"': '"', '\\': '\\', 't': ' '}.get(e, '')
                if e == 'u': out += chr(int(s[i + 2:i + 6], 16)); i += 4
                i += 2; continue
            if '$' in pre and s[i] == '{':
                if s[i + 1] == '{': out += '{'; i += 2; continue
                d = 1; j = i + 1; q = False
                while d:
                    if s[j] == '"': q = not q if s[j - 1] != '\\' else q
                    if not q or True: d += (s[j] == '{') - (s[j] == '}')
                    j += 1
                inner.append(s[i + 1:j - 1]); out += '\x00%d\x00' % (len(inner) - 1); i = j; continue
            if '$' in pre and s.startswith('}}', i): out += '}'; i += 2; continue
            out += s[i]; i += 1
        i += 1
        yield out, inner
        for x in inner: yield from strings(x)

def forms(t, inner):
    """A choice between two fixed texts inside a sentence gives two sentences."""
    outs = [t]; k = 0
    for i, x in enumerate(inner):
        mark = '\x00%d\x00' % i
        m = re.match(r'^\(?.*\? "([^"]*)" : "([^"]*)"\)?$', x.strip())
        c = re.match(r'^Format\.Count\([^"]*, "([^"]*)"(?:, "([^"]*)")?\)$', x.strip())
        if m and '{' not in x: outs = [o.replace(mark, a) for o in outs for a in m.groups()]
        elif c: outs = [o.replace(mark, a) for o in outs for a in ('1 ' + c[1], '{n%s} ' % (i or '') + (c[2] or c[1] + 's'))]
        else:
            num = re.search(r'\.Count\b|Count$|:0|:N0|\bn\b|Days|Minutes|Hours|Total', x) and not re.search('"', x)
            outs = [o.replace(mark, '{n%s}' % (i or '') if num else '{%d}' % i) for o in outs]
    return outs
for f in sorted(glob.glob(root + '/**/*.cs', recursive=True)):
    if any(s in f for s in skip): continue
    s = open(f, encoding='utf-8-sig').read()
    s = re.sub(r'(?:_?[lL]og|S\.Log|_s\.Log|log\?)\.(Info|Error|Warn)\((?:[^()]|\((?:[^()]|\([^()]*\))*\))*\)', '()', s)
    s = re.sub(r'\[(?:LibraryImport|DllImport|JsonPropertyName|GeneratedRegex|InlineData)[^\n]*?\]\s', '', s)
    for m in re.finditer(r'Format\.Count\([^"\n]*, "([^"]*)"(?:, "([^"]*)")?\)', s): add('1 ' + m[1], 'c'); add('{n} ' + (m[2] or m[1] + 's'), 'c')
    for t, inner in strings(s):
        for v in forms(t, inner):
            if re.search(r'^\s*(SELECT|INSERT|UPDATE [a-z]|DELETE|CREATE|ALTER|PRAGMA|https?:|SOFTWARE|HKEY|HKCU|HKLM|--)', v): continue
            letters = re.sub(r'\{[^}]*\}|\\n', '', v)
            if ' ' in v.strip() and re.search(r'[a-z]{2}', letters) and not re.search(r'[\\/=<>|_;$]|\.(exe|json|jar|cfg|txt|dll|log|png)\b(?!.* .* .* )', v): add(v, 'c')
            elif re.match(r"^[A-Z][a-z]+(-[a-z]+)?[.!?…:]?$", v): add(v, 'w')
for t, w in sorted(found.items(), key=lambda x: (x[1], x[0].lower())): print(w + '\t' + t)
