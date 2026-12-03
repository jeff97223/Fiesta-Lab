"""Read-only lexical inventory of CN2012 scripts. Comments included; no Lua execution."""
from collections import Counter
from pathlib import Path
import hashlib, json, re, sys, zipfile

TERMS = ('SetAbstate', 'ResetAbstate', 'StaImmortal', 'StaMobImmortal', 'HPRegen', 'CanRecover')
EXT = {'lua', 'txt', 'ini', 'xml', 'cfg', 'py', 'sql'}

def audit(path):
    counts = Counter(); occurrences = Counter(); files = {t: set() for t in TERMS}
    lua_calls = Counter(); examples = []
    with zipfile.ZipFile(path) as z:
        for name in z.namelist():
            ext = name.rsplit('.',1)[-1].lower()
            if ext not in EXT: continue
            counts[ext] += 1
            b = z.read(name)
            for term in TERMS:
                # substring inventory, explicitly not a parser
                n = len(re.findall(re.escape(term.encode()), b, re.I))
                occurrences[term] += n
                if n: files[term].add(name)
            if ext != 'lua': continue
            for i, line in enumerate(b.decode('latin1').splitlines(),1):
                if line.lstrip().startswith('--'): continue
                for method, state in re.findall(r'\b(cSetAbstate|cResetAbstate)\s*\([^,]+,\s*["\'](StaImmortal|StaMobImmortal)["\']', line, re.I):
                    lua_calls[method.lower()+':'+state.lower()] += 1
                    examples.append({'file':name,'line':i,'method':method,'state':state})
    assert counts['lua'] == 51
    assert occurrences['StaMobImmortal'] == 0
    assert occurrences['HPRegen'] == 37
    return {'archive_sha256': hashlib.sha256(Path(path).read_bytes()).hexdigest(), 'text_files':dict(counts), 'substring_counts':dict(occurrences), 'files_per_term':{t:len(v) for t,v in files.items()},'literal_lua_calls':dict(lua_calls),'locations':examples}

if __name__ == '__main__': print(json.dumps(audit(sys.argv[1]), indent=2, sort_keys=True))
