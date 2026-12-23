"""Add the two opt-in Codex hooks without replacing any existing entries."""
import json
import os
import pathlib
import shlex
import sys
import tempfile

def install(exe, home):
    exe = exe.resolve(strict=True)
    command = ('"' + str(exe) + '"' if os.name == 'nt' else shlex.quote(str(exe))) + ' --guide-hook'
    path = home / 'hooks.json'
    if path.is_symlink():
        raise ValueError('Please edit the linked hooks.json directly')
    original = path.read_bytes() if path.exists() else None
    current = json.loads(original) if original is not None else {}
    hooks = current.setdefault('hooks', {})
    changed = False
    for name in ('PostToolUse', 'Stop'):
        entries = hooks.setdefault(name, [])
        if not any(h.get('command') == command for entry in entries for h in entry['hooks']):
            entries.append({'hooks': [{'type':'command','command':command,'timeout':5}]})
            changed = True
    if not changed:
        return
    if original is not None:
        with tempfile.NamedTemporaryFile(dir=home, prefix='hooks.json.backup-', delete=False) as backup:
            backup.write(original)
    with tempfile.NamedTemporaryFile(dir=home, mode='w', encoding='utf8', delete=False) as f:
        json.dump(current, f, indent=2, ensure_ascii=False)
    if (path.read_bytes() if path.exists() else None) != original:
        os.unlink(f.name)
        raise RuntimeError('hooks.json changed, stopped')
    os.replace(f.name, path)

if __name__ == '__main__':
    install(pathlib.Path(sys.argv[1]), pathlib.Path(os.getenv('CODEX_HOME') or pathlib.Path.home()/'.codex'))
