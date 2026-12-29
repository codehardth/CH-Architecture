"""Offline scoring. Source names, module assignments, policies and witnesses stay local."""
import argparse
import hashlib
from collections import Counter, defaultdict
import json
from pathlib import Path
import re

RULES = ('DDD02', 'DDD03', 'DDD04', 'DDD05', 'DB05')


def pairs(counts):
    return sum(n*(n-1)//2 for n in counts.values())


def partitions(expected, predicted):
    """Evaluate co-membership, independent of predicted label spelling or cluster numbering."""
    known = {n: v for n, v in expected.items() if v is not None}
    comparable = predicted.keys() & known.keys()
    total = len(known)*(len(known)-1)//2
    resolved = len(comparable)*(len(comparable)-1)//2
    tp = pairs(Counter((known[n], predicted[n]) for n in comparable))
    positives = pairs(Counter(known[n] for n in comparable))
    flagged = pairs(Counter(predicted[n] for n in comparable))
    return dict(types=len(known), assigned=len(comparable), TP=tp, FP=flagged-tp, FN=positives-tp,
                TN=resolved-positives-flagged+tp, unresolved=total-resolved,
                coverage=resolved/total if total else None)


def modules(source):
    """Independent directory proxy for the pinned modular sample, used only after inference."""
    by_type = defaultdict(set)
    for row in source['types']:
        parts = row['file'].split('/')
        if len(parts) >= 4 and parts[0] == 'Modules' and parts[2] in ('Domain', 'Application', 'IntegrationEvents'):
            by_type[row['name']].add(parts[1])
    return {n: next(iter(keys)) for n, keys in by_type.items() if len(keys) == 1}


def inventory(source, mapping, assignment):
    """Reviewer inventory. Dependency observations are distinct from adjudicated violations."""
    domain, terms = set(), set()
    for row in source['types']:
        n = row['name']
        if 'Domain' in row['ns'].split('.'):
            domain.add(n)
        if n in assignment:
            for term in re.findall(r'[A-Z][a-z]+', n.split('.')[-1].split('<')[0]):
                terms.add((assignment[n], term, n))
    imports = {(r['from'], r['to']) for r in source['links']
               if r['from'] in domain and r['from'] != r['to']}
    deps = {(d['consumer'], d['provider']): d for d in mapping['dependencies']}
    return deps, terms, imports


def predict(source, mapping, assignment, rules, cases):
    deps, terms, imports = inventory(source, mapping, assignment)
    # True denotes a finding except in DDD03 where it means an observed direction.
    def one(rule, key):
        if rule == 'DDD03':
            return True if key in deps else False if rules.get('completePairs') else None
        if rule == 'DDD02':
            if 'allowed' not in rules:
                return None
            if key not in deps:
                return False if rules.get('completePairs') else None
            return list(key) not in rules['allowed']
        if rule == 'DDD04':
            context, term, name = key
            expected = rules.get('glossary', {}).get(context, {}).get(term)
            meaning = rules.get('senses', {}).get(name, {}).get(term)
            if key in terms and expected and meaning:
                return meaning != expected
        if rule == 'DDD05':
            if key not in imports:
                return False if rules.get('completeImports') and 'vendorTypes' in rules else None
            if 'vendorTypes' in rules:
                return key[1] in rules['vendorTypes'] and list(key) not in rules.get('translations', [])
        if rule == 'DB05':
            actor, operation, table = key
            owner = rules.get('owners', {}).get(table)
            if owner and operation in ('Reads', 'Writes') and list(key) in rules.get('executed', []):
                return actor != owner and list(key) not in rules.get('shares', [])
        return None

    output = {key: Counter(TP=0, TN=0, FP=0, FN=0, unresolved=0, unlabeled=0) for key in RULES}
    seen = set()
    for row in cases:
        rule, key, label = row['rule'], tuple(row['key']), row['label']
        if rule not in output or (rule, key) in seen or (label is not None and type(label) is not bool):
            raise ValueError('unknown rule, duplicate case or invalid label')
        if len(key) != (3 if rule in ('DDD04', 'DB05') else 2) or not all(isinstance(v, str) and v for v in key):
            raise ValueError('invalid case key')
        seen.add((rule, key))
        result = one(rule, key)
        bucket = ('unlabeled' if label is None else 'unresolved' if result is None else
                  ('T' if label == result else 'F') + ('P' if result else 'N'))
        output[rule][bucket] += 1
    return output


def revision(folder):
    fingerprint = hashlib.sha256()
    for name in ('source.json', 'map.json', 'partitions.json'):
        fingerprint.update(hashlib.sha256((folder/name).read_bytes()).digest())
    return fingerprint.hexdigest()


def evaluate(folder, labels=None, proxy=False):
    def read(file):
        return json.loads((folder/file).read_bytes())
    source, mapping, groups = read('source.json'), read('map.json'), read('partitions.json')
    if labels is not None and labels.get('revision') != revision(folder):
        raise ValueError('review belongs to a different revision')
    labels = labels or {}
    if labels and not (labels.get('reviewedBy') or '').strip():
        raise ValueError('missing reviewer provenance')
    if proxy and labels:
        raise ValueError('keep proxy and reviewed samples separate')
    expected = modules(source) if proxy else labels.get('types', {})
    if expected.keys() - {r['name'] for r in source['types']}:
        raise ValueError('unknown labeled type')
    deps, terms, imports = inventory(source, mapping, groups['hybrid'])
    rules = labels.get('rules', {})
    summary = dict(proxy=proxy, partitions={k: partitions(expected, v) for k, v in groups.items()},
                   reviewInventory=dict(pairs=len(deps), termUses=len(terms), domainImports=len(imports),
                                        executed=len(rules.get('executed', []))),
                   scores=predict(source, mapping, groups['hybrid'], rules, labels.get('cases', [])))
    if proxy:
        # A separate check of the documented event-only rule against resolved static references.
        paths = {r['name']: r['file'].split('/')[2] for r in source['types'] if r['name'] in expected}
        remote = [r for r in source['links'] if r['from'] in expected and r['to'] in expected
                  and expected[r['from']] != expected[r['to']]]
        summary['crossModuleReferences'] = len(remote)
        summary['outsideIntegrationEvents'] = sum(paths[r['to']] != 'IntegrationEvents' for r in remote)
    return summary


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('folder', type=Path)
    parser.add_argument('--labels', type=Path)
    parser.add_argument('--module-proxy', action='store_true')
    parser.add_argument('--review-pack', type=Path)
    args = parser.parse_args()
    labels = json.loads(args.labels.read_bytes()) if args.labels else None
    result = evaluate(args.folder, labels, args.module_proxy)
    if args.review_pack:
        src, mapping, groups = [json.loads((args.folder/file).read_bytes())
                                for file in ('source.json', 'map.json', 'partitions.json')]
        deps, terms, imports = inventory(src, mapping, groups['hybrid'])
        with args.review_pack.open('x') as f:
            json.dump(dict(reviewedBy=None, revision=revision(args.folder), types={r['name']: None for r in src['types']}, rules={},
                           cases=[dict(rule=rule, key=key, label=None) for rule, rows in
                                  [('DDD02', deps), ('DDD03', deps), ('DDD04', terms), ('DDD05', imports)]
                                  for key in sorted(rows)]), f, indent=2)
    print(json.dumps(result, indent=2))
