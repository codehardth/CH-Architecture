"""Resolve command, event and type identifiers independently of supplied meanings."""
import json
from pathlib import Path
import re
from survey import Trial, TOOL, cli, check, site


def prepare():
    data = json.loads(Path(__file__).with_name('terms.json').read_text())
    t = Trial('DDD04')
    kinds = {'Commands': 'Command', 'Events': 'DomainEvent', 'Domain': 'Type'}
    senses = {(ctx, kind, name): (i, sense)
              for i, (ctx, kind, name, sense) in enumerate(data['uses'])}
    check(len(senses) == len(data['uses']), 'duplicate label')
    for row in cli(TOOL, 'scan', Path(__file__).parent.resolve())['types']:
        ctx, part = row['ns'].split('.')
        kind, name = kinds[part], row['name'].split('.')[-1]
        index, sense = senses.pop((ctx, kind, name), (None, None))
        terms = set(re.findall('[A-Z][a-z]*', name)) & data['glossary'].get(ctx, {}).keys()
        term = next(iter(terms)) if len(terms) == 1 else '?'
        label = kind+':'+ctx+'.'+name
        t.edge('BoundedContext:'+ctx, 'Contains', label, 'declaration', 'Inferred', site(row))
        t.edge(label, 'UsesTerm', 'Term:'+ctx+'.'+term, sense or 'unknown',
               'Inferred' if sense and term != '?' else 'Unresolved',
               ('poc-ddd04/terms.json', f'/uses/{index}') if index is not None else site(row))
        t.ask(ctx+'.'+name, label, 'UsesTerm')
    check(not senses, 'label without a declaration')
    return t, data['glossary']


def evaluate(t, glossary):
    suggestions = {}
    for key, (match,) in t.answers.items():
        context, term = match['end']['name'].split('.')
        expected = glossary.get(context, {}).get(term)
        origin = match['path'][0]['origin']
        suggestions[key] = ('unknown' if not expected or origin['status'] == 'Unresolved'
                            else 'clear' if origin['detail'] == expected else 'flag')
    return suggestions
