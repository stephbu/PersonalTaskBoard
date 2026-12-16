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
