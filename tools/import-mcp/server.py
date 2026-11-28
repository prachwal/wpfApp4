#!/usr/bin/env python3
"""MCP server (stdio) driving the wpf-app -> wpfApp4 import. Task state lives only in docs/import/tasks/*.md."""
import hashlib
import json
import os
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
TASKS = ROOT / 'docs' / 'import' / 'tasks'
SOURCE = Path(os.environ.get('WPF_APP_SOURCE', ROOT.parent / 'wpf-app'))
ITEM = re.compile(r'^- \[( |x)\] \*\*(T\d\d\.\d\d)\*\* (.*)$')
EVIDENCE = ' — _dowód: '
GATE = '(bramka)'
# No ROM and no font file may be tracked. The only thing tracked under roms/ is the checksum inventory.
FORBIDDEN = re.compile(
    r'((^|/)roms/|\.(rom|bin|chr|fnt|f08|f12|f14|f16|64c|ch8|psf|psfu|bdf|pcf|fon|ttf|otf|ttc|woff2?)$)',
    re.IGNORECASE)
INVENTORY = 'roms/manifest.json'
# Owner-approved exception: one open-source font (Spleen, BSD-2-Clause), pinned to these exact bytes.
ALLOWED = {'src/WpfApp4.Abstractions/Assets/Fonts/Spleen/spleen-8x16.psfu':
           'd7f35dcccbc070fbb4b214583140d5998f04d1356ddb850721d143cf76f47c85'}

# Source snapshot of the last green import_verify; a gate can be ticked only while it still matches.
_verified = None


class ToolError(Exception):
    pass


def load(directory=None):
    tasks = {}
    for path in sorted((directory or TASKS).glob('T*.md')):
        text = path.read_text(encoding='utf-8')
        head = re.search(r'^# (T\d\d) · (.+)$', text, re.M)
        if not head:
            raise ToolError(f'{path.name}: brak nagłówka "# Tnn · tytuł"')

        def field(name):
            match = re.search(rf'^- {name}: (.*)$', text, re.M)
            value = match.group(1).strip() if match else ''
            return '' if value == 'brak' else value

        items = [(m[2], m[1] == 'x', m[3]) for m in map(ITEM.match, text.splitlines()) if m]
        tasks[head[1]] = {
            'id': head[1], 'title': head[2].strip(), 'path': path, 'level': field('Poziom'),
            'deps': re.findall(r'T\d\d', field('Zależy od')), 'blocked': field('Blokada'), 'items': items,
        }
    return tasks


def is_done(task):
    return bool(task['items']) and all(done for _, done, _ in task['items'])


def waiting_on(tasks, task):
    return [d for d in task['deps'] if d not in tasks or not is_done(tasks[d])]


def summary(tasks, task):
    done = sum(1 for _, d, _ in task['items'] if d)
    if is_done(task):
        state = 'gotowe'
    elif task['blocked']:
        state = f'zablokowane: {task["blocked"]}'
    elif waiting_on(tasks, task):
        state = 'czeka na ' + ', '.join(waiting_on(tasks, task))
    else:
        state = 'w toku' if done else 'dostępne'
    return f'{task["id"]} [{done}/{len(task["items"])}] {task["title"]} ({task["level"]}) - {state}'


def get_task(tasks, task_id):
    if task_id not in tasks:
        raise ToolError(f'Nieznane zadanie: {task_id}')
    return tasks[task_id]


def rewrite(task, pattern, replacement):
    text = task['path'].read_text(encoding='utf-8')
    new, count = re.subn(pattern, lambda _: replacement, text, count=1, flags=re.M)
    if count != 1:
        raise ToolError(f'Nie znaleziono linii do zmiany w {task["path"].name}')
    task['path'].write_text(new, encoding='utf-8', newline='\n')


def one_line(value, name):
    value = ' '.join((value or '').split())
    if not value:
        raise ToolError(f'Parametr "{name}" nie może być pusty')
    return value


def source_snapshot():
    """Newest modification time and file count of everything that a build or test can depend on."""
    newest, count = 0, 0
    for top in ('src', 'tests'):
        for folder, dirs, files in os.walk(ROOT / top):
            dirs[:] = [d for d in dirs if d not in ('bin', 'obj')]
            for name in files:
                newest = max(newest, os.stat(os.path.join(folder, name)).st_mtime_ns)
                count += 1
    for name in ('WpfApp4.slnx', 'Directory.Packages.props', 'Directory.Build.props',
                 'docs/emulation/machine-capabilities-checklist.json'):
        if (ROOT / name).exists():
            newest = max(newest, (ROOT / name).stat().st_mtime_ns)
    return newest, count


def tool_status(_):
    tasks = load()
    return '\n'.join(summary(tasks, t) for t in tasks.values())


def tool_next(_):
    tasks = load()
    for task in tasks.values():
        if not is_done(task) and not task['blocked'] and not waiting_on(tasks, task):
            todo = [f'{i} {text}' for i, done, text in task['items'] if not done]
            return summary(tasks, task) + '\n\nDo zrobienia:\n' + '\n'.join(todo)
    return 'Brak dostępnych zadań (wszystko gotowe albo zablokowane).'


def tool_task(args):
    return get_task(load(), args.get('task'))['path'].read_text(encoding='utf-8')


def find_item(tasks, item_id):
    task = get_task(tasks, str(item_id).split('.')[0])
    for item in task['items']:
        if item[0] == item_id:
            return task, item
    raise ToolError(f'Nieznany punkt: {item_id}')


def tool_check(args):
    tasks = load()
    task, (item_id, done, text) = find_item(tasks, args.get('item'))
    evidence = one_line(args.get('evidence'), 'evidence')
    if done:
        raise ToolError(f'{item_id} jest już odhaczony')
    if task['blocked']:
        raise ToolError(f'{task["id"]} jest zablokowane: {task["blocked"]}')
    if waiting_on(tasks, task):
        raise ToolError(f'Najpierw ukończ: {", ".join(waiting_on(tasks, task))}')
    if text.startswith(GATE) and (_verified is None or _verified != source_snapshot()):
        raise ToolError('Bramka wymaga zielonego import_verify wykonanego po ostatniej zmianie w kodzie.')
    rewrite(task, rf'^- \[ \] \*\*{re.escape(item_id)}\*\* .*$',
            f'- [x] **{item_id}** {text}{EVIDENCE}{evidence}_')
    return summary(load(), load()[task['id']])


def tool_uncheck(args):
    task, (item_id, done, text) = find_item(load(), args.get('item'))
    reason = one_line(args.get('reason'), 'reason')
    if not done:
        raise ToolError(f'{item_id} nie jest odhaczony')
    text = text.split(EVIDENCE)[0]
    rewrite(task, rf'^- \[x\] \*\*{re.escape(item_id)}\*\* .*$',
            f'- [ ] **{item_id}** {text} (cofnięte: {reason})')
    return f'Cofnięto {item_id}'


def tool_block(args):
    task = get_task(load(), args.get('task'))
    reason = ' '.join(str(args.get('reason') or '').split())
    rewrite(task, r'^- Blokada: .*$', f'- Blokada: {reason or "brak"}')
    return f'{task["id"]}: ' + (f'zablokowane ({reason})' if reason else 'odblokowane')


def tool_add_item(args):
    task = get_task(load(), args.get('task'))
    text = one_line(args.get('text'), 'text')
    number = max((int(i.split('.')[1]) for i, _, _ in task['items']), default=0) + 1
    body = task['path'].read_text(encoding='utf-8').rstrip('\n')
    if '\n## Dodane w trakcie\n' not in body:
        body += '\n\n## Dodane w trakcie\n'
    item_id = f'{task["id"]}.{number:02d}'
    task['path'].write_text(f'{body}\n- [ ] **{item_id}** {text}\n', encoding='utf-8', newline='\n')
    return f'Dodano {item_id}'


def run(command, timeout=900):
    result = subprocess.run(command, cwd=ROOT, capture_output=True, text=True, encoding='utf-8',
                            errors='replace', timeout=timeout, stdin=subprocess.DEVNULL)
    return result.returncode, (result.stdout + result.stderr).strip()


def is_allowed(path):
    file = ROOT / path
    return path in ALLOWED and file.is_file() and hashlib.sha256(file.read_bytes()).hexdigest() == ALLOWED[path]


def forbidden_files(paths):
    return [p for p in paths if p != INVENTORY and not is_allowed(p) and FORBIDDEN.search(p.strip().replace('\\', '/'))]


def tool_verify(_):
    global _verified
    _verified = None
    before = source_snapshot()
    steps = [
        ('build', ['dotnet', 'build', 'WpfApp4.slnx', '--nologo', '-v', 'minimal', '-warnaserror']),
        ('test', ['dotnet', 'test', 'WpfApp4.slnx', '--no-build', '--nologo', '-v', 'minimal']),
        ('checklist', ['pwsh', '-NoProfile', '-File', 'scripts/emulation-checklist.ps1', 'validate']),
    ]
    report = []
    for name, command in steps:
        code, output = run(command)
        report.append(f'== {name}: {"OK" if code == 0 else "BŁĄD"}\n' + '\n'.join(output.splitlines()[-30:]))
        if code != 0:
            raise ToolError('\n'.join(report))
    code, output = run(['git', 'ls-files', '--cached', '--others', '--exclude-standard'])
    bad = forbidden_files(output.splitlines())
    if code != 0 or bad:
        raise ToolError('\n'.join(report) + '\n== ROM-y: BŁĄD\n' + ('\n'.join(bad) or output))
    report.append('== ROM-y: OK (brak w gicie i w plikach do dodania)')
    _verified = before
    return '\n'.join(report)


def code_files(root):
    for folder, dirs, files in os.walk(root):
        dirs[:] = [d for d in dirs if d not in ('bin', 'obj')]
        for name in files:
            if name.endswith('.cs'):
                yield name, Path(folder) / name


def normalized(path):
    text = path.read_text(encoding='utf-8-sig', errors='replace').replace('WpfApp4', 'WpfApp')
    return [s for s in (line.strip() for line in text.splitlines())
            if s and not s.startswith(('using ', 'namespace ', '//'))]


def tool_drift(args):
    ours, theirs = ROOT / 'src' / 'Emulation', SOURCE / 'src' / 'Emulation'
    if not theirs.is_dir():
        raise ToolError(f'Brak źródła: {theirs} (ustaw WPF_APP_SOURCE)')
    index = {}
    for name, path in code_files(theirs):
        index.setdefault(name, []).append(path)
    stats = {}
    for name, path in code_files(ours):
        project = path.relative_to(ours).parts[0]
        entry = stats.setdefault(project, {'same': 0, 'differs': [], 'only': 0})
        if name not in index:
            entry['only'] += 1
        elif any(normalized(path) == normalized(other) for other in index[name]):
            entry['same'] += 1
        else:
            entry['differs'].append(path.relative_to(ours).as_posix())
    wanted = args.get('project')
    lines = []
    for project, e in sorted(stats.items()):
        if wanted and wanted.lower() not in project.lower():
            continue
        lines.append(f'{project}: identyczne={e["same"]} różne={len(e["differs"])} tylko_wpfApp4={e["only"]}')
        if wanted:
            lines += [f'  {p}' for p in e['differs']]
    return '\n'.join(lines) or 'Brak pasującego projektu.'


def schema(**properties):
    required = [k for k, v in properties.items() if not v.pop('optional', False)]
    return {'type': 'object', 'properties': properties, 'required': required}


def text_arg(description, optional=False):
    return {'type': 'string', 'description': description, 'optional': optional}


TOOLS = {
    'import_status': (tool_status, 'Postęp wszystkich zadań importu.', lambda: schema()),
    'import_next': (tool_next, 'Najprostsze dostępne zadanie i jego otwarte punkty.', lambda: schema()),
    'import_task': (tool_task, 'Pełna treść zadania.', lambda: schema(task=text_arg('np. T02'))),
    'import_check': (tool_check, 'Odhacza punkt. Wymaga dowodu; bramki wymagają zielonego import_verify.',
                     lambda: schema(item=text_arg('np. T02.04'), evidence=text_arg('Co sprawdzono i z jakim wynikiem.'))),
    'import_uncheck': (tool_uncheck, 'Cofa odhaczenie, np. po regresji.',
                       lambda: schema(item=text_arg('np. T02.04'), reason=text_arg('Powód.'))),
    'import_block': (tool_block, 'Ustawia blokadę zadania; pusty reason ją zdejmuje.',
                     lambda: schema(task=text_arg('np. T08'), reason=text_arg('Powód.', optional=True))),
    'import_add_item': (tool_add_item, 'Dodaje punkt odkryty w trakcie pracy.',
                        lambda: schema(task=text_arg('np. T05'), text=text_arg('Treść punktu.'))),
    'import_verify': (tool_verify, 'Build bez ostrzeżeń, testy, checklista maszyn, brak ROM-ów w gicie. Trwa kilka minut.',
                      lambda: schema()),
    'import_drift': (tool_drift, 'Różnice współdzielonego kodu względem wpf-app (tylko odczyt).',
                     lambda: schema(project=text_arg('Fragment nazwy projektu; dodaje listę plików.', optional=True))),
}


def handle(request):
    """Returns a JSON-RPC response, or None for notifications."""
    method, request_id = request.get('method'), request.get('id')
    if request_id is None:
        return None
    params = request.get('params') or {}
    if method == 'initialize':
        result = {'protocolVersion': params.get('protocolVersion', '2025-06-18'),
                  'capabilities': {'tools': {}}, 'serverInfo': {'name': 'wpfapp4-import', 'version': '1.0.0'}}
    elif method == 'ping':
        result = {}
    elif method == 'tools/list':
        result = {'tools': [{'name': n, 'description': d, 'inputSchema': s()} for n, (_, d, s) in TOOLS.items()]}
    elif method == 'tools/call' and params.get('name') in TOOLS:
        try:
            text, failed = TOOLS[params['name']][0](params.get('arguments') or {}), False
        except (ToolError, OSError, subprocess.TimeoutExpired) as error:
            text, failed = str(error), True
        result = {'content': [{'type': 'text', 'text': text}], 'isError': failed}
    else:
        return {'jsonrpc': '2.0', 'id': request_id, 'error': {'code': -32601, 'message': f'Unknown: {method}'}}
    return {'jsonrpc': '2.0', 'id': request_id, 'result': result}


def main():
    sys.stdin.reconfigure(encoding='utf-8')
    sys.stdout.reconfigure(encoding='utf-8', newline='\n')
    for line in sys.stdin:
        if not line.strip():
            continue
        try:
            response = handle(json.loads(line))
        except json.JSONDecodeError as error:
            response = {'jsonrpc': '2.0', 'id': None, 'error': {'code': -32700, 'message': str(error)}}
        if response is not None:
            print(json.dumps(response, ensure_ascii=False), flush=True)


if __name__ == '__main__':
    main()
