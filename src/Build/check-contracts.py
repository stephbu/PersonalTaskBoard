#!/usr/bin/env python3
"""Conservative v1 baseline gate: additions allowed; existing shapes/semantics immutable.
Any intentional widening needing review updates a versioned baseline explicitly.
"""
import json,pathlib
root=pathlib.Path(__file__).resolve().parents[2]
def compatible(old,new,path):
    if isinstance(old,dict):
        assert isinstance(new,dict),path
        for key,value in old.items():
            assert key in new, f'{path}: removed {key}'
            compatible(value,new[key],f'{path}/{key}')
        # New required fields break callers even when properties are additive.
        if isinstance(new.get('required'),list): assert set(new['required'])<=set(old.get('required',[])),f'{path}: new required field'
    else: assert old==new, f'{path}: changed protected contract'
for name in ('openapi.json','mcp.json','semantics.json'):
    old=json.loads((root/'docs/contracts/baseline-v1'/name).read_text())
    new=json.loads((root/'docs/contracts/v1'/name).read_text())
    compatible(old,new,name)
    if name=='mcp.json':
        tools={t['name']:t for t in new['tools']}
        assert not any(x in tools for x in ('claim_recover','protected_override','settings','snapshots'))
        finish=tools['claim_finish']['inputSchema']
        assert 'expectedContentRevision' in finish['required']
        assert not any(x in finish['properties'] for x in ('expectedLeaseRevision','expectedMetadataRevision','expectedColumnOrderRevision'))
    print('PASS contract baseline '+name)
# Prove the checker catches required-field and semantic breakages.
try: compatible({'required':['a']},{'required':['a','b']},'negative-required')
except AssertionError: pass
else: raise AssertionError('checker missed breaking required field')
try: compatible({'ownership':'instance'},{'ownership':'name'},'negative-semantics')
except AssertionError: pass
else: raise AssertionError('checker missed semantic change')
print('PASS breaking-change checker negative cases')

# The initial v1 draft remains frozen; the implemented worker contract has its own route.
live_path=root/'docs/contracts/v2/mcp.json'
if live_path.exists():
    import hashlib
    live=json.loads(live_path.read_text())
    assert live['applicationContract']=='2' and live['endpoint']=='/mcp/v2'
    tools={t['name']:t for t in live['tools']}
    assert not any(name in tools for name in ('claim_recover','protected_override','settings','snapshots','card_move'))
    for name in ('card_tags','card_rank','claim_finish','claim_renew','claim_release','card_create','card_edit','session_resume','session_end','claim_next'):
        assert 'sessionHandle' in tools[name]['inputSchema']['required'],name
    finish=tools['claim_finish']['inputSchema']
    assert 'expectedContentRevision' in finish['required']
    assert not any(name in finish['properties'] for name in ('expectedLeaseRevision','expectedMetadataRevision','expectedColumnOrderRevision'))
    digest=hashlib.sha256(json.dumps(live,sort_keys=True,ensure_ascii=False,separators=(',',':')).encode()).hexdigest()
    assert ('SchemaSha256 = "'+digest+'"') in (root/'src/Kanban.Server/ContractManifest.cs').read_text()
    print('PASS live v2 tool allowlist, required handles and embedded schema digest')
