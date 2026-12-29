"""A reviewed adapter must consume the external signature and return the model."""
from survey import Trial, site, cli, TOOL, check


def prepare(data):
    t = Trial('DDD05')
    translator = 'Shop.Sales.Adapters.Translator'
    domain = 'Shop.Sales.Domain.'
    signatures = {}
    for row in data['links']:
        src, dst = row['from'], row['to']
        if src == translator and row['kind'] == 'signature':
            signatures.setdefault(row['caller'], {})[dst] = row
        if src.startswith(domain) and dst.startswith('Vendor.'):
            t.edge('Type:'+src, 'Imports', 'ExternalDto:'+dst, row['member'] or row['kind'], site=site(row))
    for method, types in signatures.items():
        if (types.get('Vendor.Reply', {}).get('member') == 'parameter' and
                types.get(domain+'Outcome', {}).get('member') == 'return'):
            t.edge('ExternalDto:Vendor.Reply', 'Translates', 'Type:'+domain+'Outcome',
                   method, site=site(types['Vendor.Reply']))
    for name in ['Raw', 'RawStatus', 'Leak', 'Accepted']:
        t.ask(name, 'Type:'+domain+name, 'Imports')
    t.ask('mapper', 'ExternalDto:Vendor.Reply', 'Translates')
    return t


def evaluate(t):
    def convert(value, code):
        return cli(TOOL, 'translate', str(value), code)
    check(convert(1, '00') == 'Accepted' and convert(2, '42') == 'Declined', 'known mapping')
    check(convert(999, '00') == convert(2, '99') == convert(1, '42') == 'Unknown', 'fallback')
    check(t.ends('Raw') == {'Vendor.Reply'} and t.ends('RawStatus') == {'Vendor.Status'}, 'DTO or enum')
    check(t.answers['Leak'][0]['path'][0]['origin']['detail'] == 'Code', 'vendor code')
    return {key: 'flag' if t.ends(key) else 'clear' for key in ['Raw', 'RawStatus', 'Leak', 'Accepted']} | {
        'translation': 'clear' if t.ends('mapper') == {'Shop.Sales.Domain.Outcome'} else 'flag',
        'new-code': 'unknown' if convert(1, 'new') == 'Unknown' else 'clear'}
